using System.Diagnostics;
using System.Net;
using System.Reflection;

var engine = new Engine(new Store(Environment.GetEnvironmentVariable("MOCKLAB_DATA")
    ?? Path.Combine(AppContext.BaseDirectory, "data")));
string[] addresses = [];
try
{
    addresses = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
    .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
    .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
    .Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
    .Select(a => a.ToString()).Distinct().ToArray();
}
catch (System.Net.NetworkInformation.NetworkInformationException)
{
    Console.Error.WriteLine("Network adapter discovery unavailable. Use the host IP manually.");
}
var active = args.Contains("--admin-only") ? Array.Empty<Service>() : engine.Listeners.Where(s => s.Enabled).ToArray();
var builder = WebApplication.CreateBuilder();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.ConfigureKestrel(k =>
{
    k.Listen(IPAddress.Loopback, 8500);
    foreach (var s in active) k.Listen(s.Lan ? IPAddress.Any : IPAddress.Loopback, s.Port);
});
var app = builder.Build();
app.Use(async (ctx, next) =>
{
    if (ctx.Connection.LocalPort != 8500) { await engine.Handle(ctx); return; }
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
app.MapGet("/api/state", () => new { state = engine.Snapshot(), active, addresses });
app.MapPost("/api/services", (Service s) => engine.Configure(s) ? Results.Ok() : Results.BadRequest());
app.MapPost("/api/import", (Command[] batch) => engine.Import(batch) ? Results.Ok() : Results.BadRequest());
app.MapPost("/api/replace", (ReplaceRequest change) => engine.Replace(change) ? Results.Ok() : Results.BadRequest());
app.MapPost("/api/commands/{action}", (Command cmd, string action) =>
    engine.Edit(cmd, action) ? Results.Ok() : Results.BadRequest());
app.MapPost("/api/revoke/{token}", (string token, int? port) => engine.Revoke(port ?? 8501, token));
app.MapGet("/api/profile/{port:int}", (int port) => engine.Export(port) is Profile profile ? Results.Ok(profile) : Results.NotFound());
app.MapPost("/api/profile", (Profile p) => engine.Configure(p.Service, p) ? Results.Ok() : Results.BadRequest());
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
await app.StartAsync();
const string url = "http://127.0.0.1:8500/";
Console.WriteLine("MockLab  " + url);
foreach (var s in active) Console.WriteLine($"{s.Name}  {(s.Lan ? "LAN" : "local")} :{s.Port}");
if (!args.Contains("--no-browser") && (OperatingSystem.IsWindows() ||
    Environment.GetEnvironmentVariable("DISPLAY") != null || Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") != null))
{
    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
    catch (Exception e) { Console.WriteLine(e.Message); }
}
await app.WaitForShutdownAsync();
