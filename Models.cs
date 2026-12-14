using Microsoft.Data.Sqlite;
using System.Text.Json;

record Service(string Name, int Port, bool Lan = false, bool Enabled = true, string RouteHost = "");
record Reply(string Mode = "normal", int Status = 200, string Body = "{}", int Delay = 0,
    string Type = "application/json", int Ttl = 1800);
record Command(int Port, string Verb, string Path, string Method, Reply Default, Reply? Next = null)
{
    public string Key => $"{Port} {Verb} {Path} {Method}";
}
record Entry(DateTimeOffset Time, int Port, string Command, string Mode, int Status, string Outcome, long Ms);
record Answer(string Body, string Outcome = "OK", int Status = 200, string Type = "application/json");

class Configuration
{
    public List<Service> Services { get; set; } = [new("Trivio",8501),new("HTTP",8502)];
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
        connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = Path.Combine(dir,"mocklab.db") }.ToString());
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS config(id INTEGER PRIMARY KEY, payload TEXT NOT NULL)";
        cmd.ExecuteNonQuery();
    }

    public Configuration Load()
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT payload FROM config WHERE id=1";
        return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<Configuration>(json)! : new();
    }

    public void Save(Configuration config)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO config VALUES(1,$json)";
        cmd.Parameters.AddWithValue("$json",JsonSerializer.Serialize(config));
        cmd.ExecuteNonQuery();
    }
}
