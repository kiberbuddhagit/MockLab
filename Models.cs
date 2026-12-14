using Microsoft.Data.Sqlite;
using System.Text.Json;

record Service(string Name, int Port, bool Lan = false, bool Enabled = true, string RouteHost = "", string Provider = "http", bool HappyPath = false);
record Reply(string Mode = "normal", int Status = 200, string Body = "{}", int Delay = 0,
    string Type = "application/json", int Ttl = 1800, ResponseHeader[]? Headers = null, string? HappyBody = null);
record Command(int Port, string Verb, string Path, string Method, Reply Default, Reply? Next = null, Rule[]? Rules = null, string? Title = null, string? RequestExample = null, bool TrivioContract = false)
{
    public string Key => $"{Port} {Verb} {Path} {Method}";
}
record Entry(long Id, DateTimeOffset Time, int Port, string Command, string Mode, int Status, string Outcome, long Ms, string Client, string Protocol, string Reason);
record Answer(string Body, string Outcome = "OK", int Status = 200, string Type = "application/json");

class Configuration
{
    public List<Scenario> Plans { get; set; } = new();
    public int Version { get; set; }
    public Dictionary<int, System.Text.Json.Nodes.JsonObject> Data { get; set; } = new();
    public List<Service> Services { get; set; } = [new("Trivio", 8501, Provider: "trivio"), new("HTTP", 8502)];
    public List<Command> Commands { get; set; } = [
        .. Trivio.Methods.Select(m => new Command(8501,"POST",Trivio.Path,m,new())),
        new(8502,"GET","/ping","",new("static",200,"{\"ok\":true}"))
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
