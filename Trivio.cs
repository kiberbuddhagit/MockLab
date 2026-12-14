using System.Security.Cryptography;
using System.Text.Json.Nodes;

record Session(string Token, string Login, DateTimeOffset Expires, int Ttl, bool Once, int Calls = 0);

class Trivio : IProvider
{
    public const string Path = "/api/clientapi/json";
    public static readonly string[] Methods = ["getSession", "getCountryList", "groupsList", "setUser", "getUser"];
    public string[] Operations => Methods;
    readonly Dictionary<int, JsonObject> users = new();
    int sequence;
    public IEnumerable<Session> Active() { Expire(); return Sessions.Values; }
    public void Revoke(string token) { if (token == "*") Sessions.Clear(); else Sessions.Remove(token); }
    public readonly Dictionary<string, Session> Sessions = new();

    public void Expire()
    {
        foreach (var s in Sessions.Values.Where(s => s.Expires <= DateTimeOffset.UtcNow).ToArray())
            Sessions.Remove(s.Token);
    }

    // Called inside the engine lock. No network or asynchronous work here.
    public Answer Execute(string method, JsonObject request, Reply reply, string host, JsonObject data, List<string> trace)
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
                return Result(new(), "AUTH_FAILED", "Неверный логин или пароль");
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            var session = new Session(token, Field("login"), DateTimeOffset.UtcNow.AddSeconds(reply.Ttl),
                reply.Ttl, reply.Mode == "once");
            trace.Add(reply.Mode == "invalid" ? "Токен выдан без регистрации" : $"Сессия создана, TTL {reply.Ttl} с");
            if (reply.Mode != "invalid") Sessions[token] = session;
            return Result(new()
            {
                ["route_host"] = host,
                ["has_two_step_auth"] = false,
                ["session"] = new JsonObject
                {
                    ["session_id"] = token,
                    ["session_user_id"] = 1,
                    ["session_expire"] = session.Expires.ToString("O")
                }
            });
        }

        var id = Field("sessionId");
        if (reply.Mode == "invalid") { Sessions.Remove(id); trace.Add("Правило принудительно отзывает сессию"); }
        trace.Add(Sessions.ContainsKey(id) ? "Сессия активна" : id == "" ? "Не передан params.sessionId" : "Сессия отсутствует, истекла или отозвана");
        if (!Sessions.TryGetValue(id, out var current))
            return Result(new(), "INVALID_SESSION", "Сессия недействительна");
        if (current.Once) Sessions.Remove(id);
        else Sessions[id] = current with
        {
            Calls = current.Calls + 1,
            Expires = DateTimeOffset.UtcNow.AddSeconds(current.Ttl)
        };

        trace.Add(current.Once ? "Одноразовый токен погашен" : $"TTL продлён на {current.Ttl} с");
        if (method == "setUser")
        {
            if (p?["user"] is not JsonObject user) return Result(new(), "BAD_USER", "Ожидается params.user");
            if (!int.TryParse(user["user_id"]?.ToString() ?? "0", out var uid) || uid < 0)
                return Result(new(), "BAD_USER", "Некорректный user_id");
            if (uid == 0) uid = ++sequence;
            else if (!users.ContainsKey(uid)) return Result(new(), "USER_NOT_FOUND", "Нет сотрудника");
            var saved = users.GetValueOrDefault(uid) ?? new JsonObject();
            foreach (var pair in user) saved[pair.Key] = pair.Value?.DeepClone();
            saved["user_id"] = uid;
            users[uid] = saved;
            trace.Add($"Записан сотрудник #{uid}");
            return Result(new() { ["user"] = saved.DeepClone() });
        }
        if (method == "getUser")
        {
            if (!int.TryParse(p?["userId"]?.ToString(), out var uid) || !users.TryGetValue(uid, out var saved))
                return Result(new(), "USER_NOT_FOUND", "Нет сотрудника");
            return Result(new() { ["user"] = saved.DeepClone() });
        }
        var collection = method == "groupsList" ? "groups" : "countries";
        if (data[collection] is JsonArray rows)
        {
            trace.Add($"Коллекция {collection}, строк {rows.Count}");
            return Result(new() { [collection] = rows.DeepClone() });
        }
        if (method == "groupsList") return Result(new() { ["groups"] = new JsonArray() });
        return Result(new()
        {
            ["countries"] = new JsonArray(new JsonObject
            {
                ["country_id"] = 1,
                ["country_code"] = "RU",
                ["country_code_iso3"] = "RUS",
                ["country_name"] = "Россия"
            })
        });
    }
}
