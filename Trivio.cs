using System.Security.Cryptography;
using System.Text.Json.Nodes;

record Session(string Token, string Login, DateTimeOffset Expires, int Ttl, bool Once, int Calls = 0);

partial class Trivio : IProvider
{
    public const string Path = "/api/clientapi/json";
    public static readonly string[] Methods = ["getSession", "setUser", "sendSetPasswordEmail", "cloneUser", "attachUser", "getCountryList", "getTravelPolicyList", "setGroup", "groupsList", "addUserToGroup", "detachUser", "getDocumentList", "setDocument", "setCard", "setCompanyAnalytic", "setAnalyticMass", "setApprovalScheme", "setOrderWithCityRestrictions", "closeOrder", "setOrderPassengers", "setOrderApprove", "isPreApprovalNeeded", "getOrderApprovalStatus", "getApprovalSchemesList", "getUser", "getUsers", "getUserList", "getAirlineList", "getCompanyAnalyticsList", "getOrders", "getOrdersApprovalInfo", "printOrderZip", "printServiceZip", "getUsersByTabNum", "getOrder"];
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
            if (reply.OverrideBody is string custom)
            {
                trace.Add("Тело заменено после выполнения · " + (code == "" ? "OK" : code));
                return TrivioExamples.Override(method, custom, request, data, code == "" ? "OK" : code);
            }
            if (code == "" && reply.Mode == "happy")
                return TrivioExamples.Render(method, reply, request, data, trace);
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
            var answer = Result(new()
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
            if (reply.Mode == "happy" || reply.OverrideBody != null)
            {
                JsonObject? result = null;
                try { result = (JsonNode.Parse(answer.Body) as JsonObject)?["result"] as JsonObject; }
                catch (System.Text.Json.JsonException) { /* Raw HTML or malformed JSON cannot issue a token. */ }
                if (result?["result"]?.GetValueKind() != System.Text.Json.JsonValueKind.True ||
                    result["session"] is not JsonObject fields ||
                    fields["session_id"] is not JsonValue key || !key.TryGetValue<string>(out var issued) ||
                    string.IsNullOrEmpty(issued))
                {
                    trace.Add("Сессия не создана: в ответе нет успешного результата с токеном");
                    return answer;
                }
                session = session with { Token = issued };
            }
            trace.Add(reply.Mode == "invalid" ? "Токен выдан без регистрации" : $"Сессия создана, TTL {reply.Ttl} с");
            if (reply.Mode != "invalid") Sessions[session.Token] = session;
            return answer;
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
        try
        {
            if (reply.Mode == "happy" && method is not ("printOrderZip" or "printServiceZip"))
            {
                trace.Add("Сессия проверена, бизнес-данные не изменяются");
                return Result(new());
            }
            return Result(Dispatch(method, p!, reply.Mode == "happy" ? new JsonObject() : data, trace));
        }
        catch (BusinessError e) { return Result(new(), e.Code, e.Message); }
    }
}
