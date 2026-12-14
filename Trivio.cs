using System.Security.Cryptography;
using System.Text.Json.Nodes;

record Session(string Token, string Login, DateTimeOffset Expires, int Ttl, bool Once, int Calls = 0);

class Trivio
{
    public const string Path = "/api/clientapi/json";
    public static readonly string[] Methods = ["getSession","getCountryList","groupsList"];
    public readonly Dictionary<string,Session> Sessions = new();

    public void Expire()
    {
        foreach (var s in Sessions.Values.Where(s => s.Expires <= DateTimeOffset.UtcNow).ToArray())
            Sessions.Remove(s.Token);
    }

    // Called inside the engine lock. No network or asynchronous work here.
    public Answer Execute(string method, JsonObject request, Reply reply, string host)
    {
        Expire();
        var p = request["params"] as JsonObject;
        string Field(string key) => p?[key] is JsonValue v && v.TryGetValue<string>(out var value) ? value : "";
        Answer Result(JsonObject data, string code = "", string error = "")
        {
            data["result"] = code == "";
            data["error"] = error;
            data["error_code"] = code;
            data["locale"] = "ru";
            data["currency_code"] = "RUB";
            return new(new JsonObject { ["id"] = request["id"]?.DeepClone(), ["result"] = data }.ToJsonString(),
                code == "" ? "OK" : code);
        }

        if (method == "getSession")
        {
            if (reply.Mode == "deny" || Field("login") == "" || Field("password") == "")
                return Result(new(),"AUTH_FAILED","Неверный логин или пароль");
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            var session = new Session(token, Field("login"), DateTimeOffset.UtcNow.AddSeconds(reply.Ttl),
                reply.Ttl, reply.Mode == "once");
            if (reply.Mode != "invalid") Sessions[token] = session;
            return Result(new() {
                ["route_host"] = host, ["has_two_step_auth"] = false,
                ["session"] = new JsonObject {
                    ["session_id"] = token, ["session_user_id"] = 1,
                    ["session_expire"] = session.Expires.ToString("O")
                }
            });
        }

        var id = Field("sessionId");
        if (reply.Mode == "invalid") Sessions.Remove(id);
        if (!Sessions.TryGetValue(id, out var current))
            return Result(new(),"INVALID_SESSION","Сессия недействительна");
        if (current.Once) Sessions.Remove(id);
        else Sessions[id] = current with {
            Calls = current.Calls + 1, Expires = DateTimeOffset.UtcNow.AddSeconds(current.Ttl)
        };

        if (method == "groupsList") return Result(new() { ["groups"] = new JsonArray() });
        return Result(new() { ["countries"] = new JsonArray(new JsonObject {
            ["country_id"] = 1, ["country_code"] = "RU", ["country_code_iso3"] = "RUS",
            ["country_name"] = "Россия"
        }) });
    }
}
