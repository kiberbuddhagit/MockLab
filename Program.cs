using System.Diagnostics;
using System.Net;
using System.Reflection;

var dataDirectory = Environment.GetEnvironmentVariable("MOCKLAB_DATA") ?? Path.Combine(AppContext.BaseDirectory, "data");
var engine = new Engine(new Store(dataDirectory));
var adminOnly = args.Contains("--admin-only");
var temporary = !Path.GetRelativePath(Path.GetTempPath(), Path.GetFullPath(dataDirectory)).StartsWith("..") &&
    Path.GetPathRoot(Path.GetFullPath(dataDirectory)) == Path.GetPathRoot(Path.GetTempPath());
if (temporary) Console.Error.WriteLine("Temporary data directory. Extract MockLab before running.");
// Keep a legacy profile that was already listening on 9500 isolated from the console.
var secureConsole = !engine.Listeners.Any(s => s.Port == 9500);
var machine = HttpsSetup.MachineName();
string Host(Service s) => s.HostName.Length > 0 ? s.HostName : machine;
string[] Names(Service[] services) => services.Select(Host).Append(machine).Append("localhost").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
var names = Names(engine.Listeners.Where(s => s.Enabled).ToArray());
var external = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MOCKLAB_PFX"));
var certLock = new object();
var certPath = Path.Combine(dataDirectory, "MockLab.cer");
var certificate = HttpsSetup.Load(dataDirectory, names, HttpsSetup.CurrentAddresses());
File.WriteAllBytes(certPath, certificate.RawData);
void Secure(Microsoft.AspNetCore.Server.Kestrel.Core.ListenOptions o)
{
    o.UseHttps(options => options.ServerCertificateSelector = (_, _) => Volatile.Read(ref certificate));
}
void UpdateCertificate(Service[] services)
{
    lock (certLock)
    {
        names = Names(services);
        if (external || names.All(n => certificate.MatchesHostname(n))) return;
        var next = HttpsSetup.Load(dataDirectory, names, HttpsSetup.CurrentAddresses());
        File.WriteAllBytes(certPath, next.RawData);
        Volatile.Write(ref certificate, next);
    }
}
await using var profiles = new ProfileServers(engine, machine, adminOnly, Secure, UpdateCertificate, () => Volatile.Read(ref certificate));
var builder = WebApplication.CreateBuilder();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.ConfigureKestrel(k =>
{
    k.Listen(IPAddress.Loopback, 8500);
    if (secureConsole) k.Listen(IPAddress.Loopback, 9500, Secure);
});
var app = builder.Build();
app.Use(async (ctx, next) =>
{
    var req = ctx.Request;
    if (req.Host.Host is not ("127.0.0.1" or "localhost") ||
        (req.Method != "GET" && req.Headers["X-MockLab"] != "1"))
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    await next();
});
app.MapPost("/api/scenarios", (Scenario plan) => engine.Plan(plan) ? Results.Ok() : Results.BadRequest());
app.MapPost("/api/scenarios/{port:int}/{action}", (int port, string action, string name) =>
    engine.Control(port, name, action) ? Results.Ok() : Results.BadRequest());
app.MapGet("/api/trivio/examples/{method}", (string method) =>
    TrivioExamples.Read(method) is string body ? Results.Text(body, "application/json") : Results.NotFound());
app.MapGet("/api/state", () =>
{
    var cert = Volatile.Read(ref certificate);
    var san = cert.Extensions.OfType<System.Security.Cryptography.X509Certificates.X509SubjectAlternativeNameExtension>().FirstOrDefault();
    var hosts = san?.EnumerateDnsNames().Concat(san.EnumerateIPAddresses().Select(x => x.ToString())).ToArray() ?? [];
    return new { state = engine.Snapshot(), active = profiles.Active, temporary, adminOnly, machine, hosts, external, fingerprint = cert.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256) };
});
app.MapGet("/api/certificate", () => Results.File(Volatile.Read(ref certificate).RawData, "application/pkix-cert", "MockLab.cer"));
app.MapPost("/api/certificate/renew", () =>
{
    if (external) return Results.Conflict();
    lock (certLock)
    {
        var next = HttpsSetup.Load(dataDirectory, names, HttpsSetup.CurrentAddresses(), true);
        File.WriteAllBytes(certPath, next.RawData);
        // Existing TLS handshakes can still reference the previous certificate.
        Volatile.Write(ref certificate, next);
    }
    return Results.Ok();
});
app.MapPost("/api/network/{port:int}", (int port, bool tls) => profiles.Check(port, tls));
app.MapPost("/api/services", (Service s) => profiles.Apply(s));
app.MapPost("/api/import", (Command[] batch) => engine.Import(batch) ? Results.Ok() : Results.BadRequest());
app.MapPost("/api/replace", (ReplaceRequest change) => engine.Replace(change) ? Results.Ok() : Results.BadRequest());
app.MapPost("/api/commands/{action}", (Command cmd, string action) =>
    engine.Edit(cmd, action) ? Results.Ok() : Results.BadRequest());
app.MapPost("/api/revoke/{token}", (string token, int? port) => engine.Revoke(port ?? 8501, token));
app.MapGet("/api/profile/{port:int}", (int port) => engine.Export(port) is Profile profile ? Results.Ok(profile) : Results.NotFound());
app.MapPost("/api/profile", (Profile p) => profiles.Apply(p.Service, p));
app.MapPost("/api/data/{port:int}", (int port, System.Text.Json.Nodes.JsonObject data) => engine.Data(port, data) ? Results.Ok() : Results.BadRequest());
app.MapGet("/api/log/{id:long}", (long id) => engine.Journal.Get(id) is Exchange e ? Results.Ok(e.Safe()) : Results.NotFound());
app.MapPost("/api/log/{id:long}/raw", (long id) => engine.Journal.Get(id) is Exchange e ? Results.Ok(e) : Results.NotFound());
app.MapPost("/api/log/clear", () => engine.Journal.Clear());
app.MapPost("/api/log/{id:long}/repeat", async (long id, CancellationToken ct) =>
{
    if (engine.Journal.Get(id) is not Exchange e) return Results.NotFound();
    var next = await engine.Handle(e.Context(ct), true);
    return Results.Ok(new { id = next });
});
app.MapGet("/{**file}", (string? file) =>
{
    file ??= "index.html";
    var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui/" + file);
    if (stream == null) return Results.NotFound();
    return Results.Stream(stream, Path.GetExtension(file) switch
    {
        ".js" => "text/javascript",
        ".css" => "text/css",
        _ => "text/html"
    });
});
await profiles.Initialize();
await app.StartAsync();
const string url = "http://127.0.0.1:8500/";
Console.WriteLine("MockLab  " + url);
if (secureConsole) Console.WriteLine("Local HTTPS console https://localhost:9500/");
if (!args.Contains("--no-browser") && (OperatingSystem.IsWindows() ||
    Environment.GetEnvironmentVariable("DISPLAY") != null || Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") != null))
{
    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
    catch (Exception e) { Console.WriteLine(e.Message); }
}
await app.WaitForShutdownAsync();
