using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Server.Kestrel.Core;

// Only the management app owns the local control routes. Each profile can be rebound independently.
sealed class ProfileServers(Engine engine, string machine, bool adminOnly, Action<ListenOptions> secure,
    Action<Service[]> updateCertificate, Func<X509Certificate2> certificate) : IAsyncDisposable
{
    readonly SemaphoreSlim changes = new(1);
    readonly Dictionary<int, WebApplication> servers = new();
    volatile Service[] active = [];
    public Service[] Active => active;
    string Host(Service s) => !s.Lan ? "localhost" : s.HostName == "" ? machine : s.HostName;

    async Task<WebApplication> Start(Service s)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            void Listen(int port, bool tls)
            {
                void Configure(ListenOptions o)
                {
                    if (tls) secure(o);
                    WireStatus.Install(o);
                }
                if (s.Lan) k.ListenAnyIP(port, Configure);
                else k.Listen(IPAddress.Loopback, port, Configure);
            }
            Listen(s.Port, false);
            Listen(s.TlsPort, true);
        });
        var server = builder.Build();
        server.Run(async ctx =>
        {
            if (!active.Any(x => x.Port == s.Port))
            {
                ctx.Response.StatusCode = 503;
                return;
            }
            ctx.Items["profilePort"] = s.Port;
            if (s.Lan) ctx.Items["authority"] = new HostString(Host(s), ctx.Connection.LocalPort).Value;
            await engine.Handle(ctx);
        });
        try
        {
            await server.StartAsync();
            Console.WriteLine($"{s.Name}  https://{Host(s)}:{s.TlsPort}  HTTP :{s.Port}");
            return server;
        }
        catch { await server.DisposeAsync(); throw; }
    }

    async Task Stop(int port)
    {
        if (!servers.Remove(port, out var server)) return;
        try { await server.StopAsync(TimeSpan.FromSeconds(2)); }
        finally { await server.DisposeAsync(); }
    }

    public async Task Initialize()
    {
        if (adminOnly) return;
        foreach (var s in engine.Listeners.Where(s => s.Enabled))
        {
            try { servers.Add(s.Port, await Start(s)); active = [.. active, s]; }
            catch (Exception ex) { Console.Error.WriteLine($"{s.Name}: {ex.Message}"); }
        }
    }

    public async Task<IResult> Apply(Service s, Profile? import = null)
    {
        await changes.WaitAsync();
        try
        {
            if (!engine.Configure(s, import, validateOnly: true)) return Results.BadRequest();
            if (import != null) s = s with { Lan = false, RouteHost = "", HostName = "" };
            var old = active.FirstOrDefault(x => x.Port == s.Port);
            var remaining = active.Where(x => x.Port != s.Port).ToArray();
            Service[] next = s.Enabled && !adminOnly ? [.. remaining, s] : remaining;
            bool rebind = !adminOnly && (old == null ? s.Enabled :
                !s.Enabled || s.Lan != old.Lan || s.TlsPort != old.TlsPort || s.HostName != old.HostName);
            try
            {
                if (rebind)
                {
                    active = remaining;
                    await Stop(s.Port);
                    if (s.Enabled) servers.Add(s.Port, await Start(s));
                    updateCertificate(next);
                }
                if (!engine.Configure(s, import)) throw new InvalidOperationException();
                active = next;
                return Results.Ok();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                if (rebind)
                {
                    await Stop(s.Port);
                    if (old != null)
                    {
                        try { servers.Add(old.Port, await Start(old)); active = [.. remaining, old]; }
                        catch { return Results.Conflict("Не удалось восстановить профиль. Проверьте порты и повторите запуск."); }
                    }
                }
                return Results.Conflict($"Настройки не применены. Проверьте порты {s.Port} и {s.TlsPort}, права и сертификат.");
            }
        }
        finally { changes.Release(); }
    }

    // No outgoing HTTP request, no consumption of rules. Only connect to local addresses on this profile.
    public async Task<IResult> Check(int port, bool tls)
    {
        var s = active.SingleOrDefault(x => x.Port == port);
        if (s == null) return Results.Ok(new { ok = false, message = "Профиль не запущен." });
        var name = Host(s);
        int target = tls ? s.TlsPort : s.Port;
        string stage = "DNS";
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(name, limit.Token);
            var local = s.Lan ? HttpsSetup.CurrentAddresses() : [];
            var ip = addresses.FirstOrDefault(a => local.Contains(a.ToString())) ??
                addresses.FirstOrDefault(a => a.Equals(IPAddress.Loopback) && (!s.Lan || name == "localhost"));
            if (ip == null) return Results.Ok(new { ok = false, message = $"DNS · {name} не указывает на доступный адрес этой машины." });
            stage = $"TCP · {ip}:{target}";
            using var client = new TcpClient(ip.AddressFamily);
            await client.ConnectAsync(ip, target, limit.Token);
            if (tls)
            {
                stage = "TLS · проверьте имя и срок действия сертификата";
                var expected = certificate();
                using var stream = new SslStream(client.GetStream(), false, (_, cert, _, errors) =>
                    cert != null && cert.Equals(expected) && expected.NotBefore <= DateTime.Now &&
                    expected.NotAfter > DateTime.Now && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0);
                await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = name }, limit.Token);
            }
            return Results.Ok(new { ok = true, message = $"{name} → {ip}:{target} · TCP{(tls ? " и TLS" : "")} работают на этой машине. Доступ и доверие со стороны RX проверяются отдельно." });
        }
        catch (Exception e) when (e is IOException or AuthenticationException or SocketException or OperationCanceledException or ArgumentException)
        { return Results.Ok(new { ok = false, message = $"Ошибка проверки {name}:{target} · {stage}." }); }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var port in servers.Keys.ToArray()) await Stop(port);
    }
}
