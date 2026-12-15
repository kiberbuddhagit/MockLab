using Microsoft.Data.Sqlite;
using System.Text.Json;

record Service(string Name, int Port, bool Lan = false, bool Enabled = true, string RouteHost = "", string Provider = "http", bool HappyPath = false, string HostName = "", int? HttpsPort = null)
{
    public int TlsPort => HttpsPort ?? (Port<=64535 ? Port+1000 : Port-1000);
}
record Reply(string Mode = "normal", [property: System.Text.Json.Serialization.JsonConverter(typeof(StatusText))] string Status = "200", string Body = "{}", int Delay = 0,
    string Type = "application/json", int Ttl = 1800, ResponseHeader[]? Headers = null, string? HappyBody = null, string? OverrideBody = null);
record Command(int Port, string Verb, string Path, string Method, Reply Default, Reply? Next = null, Rule[]? Rules = null, string? Title = null, string? RequestExample = null, bool TrivioContract = false, Reply? Success = null)
{
    public string Key => $"{Port} {Verb} {Path} {Method}";
}
record Entry(long Id, DateTimeOffset Time, int Port, string Command, string Mode, object Status, string Outcome, long Ms, string Client, string Protocol, string Reason, string Scheme);
record Answer(string Body, string Outcome = "OK", int Status = 200, string Type = "application/json");

class Configuration
{
    public List<Scenario> Plans { get; set; } = new();
    public int Version { get; set; }
    public Dictionary<int, System.Text.Json.Nodes.JsonObject> Data { get; set; } = new();
    public List<Service> Services { get; set; } = [new("Trivio", 8501, Provider: "trivio"), new("HTTP", 8502)];
    public List<Command> Commands { get; set; } = [
        .. Trivio.Methods.Select(m => new Command(8501,"POST",Trivio.Path,m,new())),
        new(8502,"GET","/ping","",new("static","200","{\"ok\":true}"))
    ];
}

class Store
{
    readonly SqliteConnection connection;
    public Store(string dir)
    {
        Directory.CreateDirectory(dir);
        connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dir, "mocklab.db")
        }.ToString());
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS config(id INTEGER PRIMARY KEY, payload TEXT NOT NULL)";
        cmd.ExecuteNonQuery();
    }

    public Configuration Load()
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT payload FROM config WHERE id=1";
        var cfg = cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<Configuration>(json)! : new();
        if (cfg.Version == 0)
        {
            cfg.Services = cfg.Services.Select(s => s.Port == 8501 ? s with { Provider = "trivio" } : s).ToList();
        }
        if (cfg.Version < 2)
        {
            foreach (var port in cfg.Services.Where(s => s.Provider == "trivio").Select(s => s.Port))
                foreach (var c in Engine.Seeds(port))
                    if (!cfg.Commands.Any(x => x.Key == c.Key)) cfg.Commands.Add(c);
            cfg.Version = 2;
            Save(cfg);
        }
        // Older profiles only reserved HTTP ports. Keep them intact and move conflicting TLS defaults.
        var reserved = cfg.Services.Select(s => s.Port).Concat([8500, 9500]).ToHashSet();
        foreach (var s in cfg.Services.Where(s => s.HttpsPort.HasValue)) reserved.Add(s.TlsPort);
        for (int i = 0; i < cfg.Services.Count; i++)
        {
            var service = cfg.Services[i];
            if (service.HttpsPort.HasValue || reserved.Add(service.TlsPort)) continue;
            var free = Enumerable.Range(9501,65535-9500).First(p => reserved.Add(p));
            cfg.Services[i] = service with { HttpsPort = free };
        }
        return cfg;
    }

    public void Save(Configuration config)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO config VALUES(1,$json)";
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(config));
        cmd.ExecuteNonQuery();
    }
}
