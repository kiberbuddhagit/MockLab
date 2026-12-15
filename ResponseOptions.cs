using System.Text.Json;
using System.Text.Json.Nodes;

record ResponseHeader(string Name, string Value)
{
    // Framing is owned by Kestrel. Other values are deliberately opaque, including Retry-After.
    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "Content-Length","Transfer-Encoding","Connection","Keep-Alive","Upgrade","Trailer","Content-Type"
    };
    public static bool Valid(ResponseHeader[]? headers) => headers == null ||
        (headers.Length <= 100 && headers.All(h => h != null && !string.IsNullOrEmpty(h.Name)
            && !Reserved.Contains(h.Name) && h.Name.All(c => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c))
            && h.Value != null && h.Value.All(c => c is >= ' ' and <= '~' or '\t'))
            && headers.Sum(h => (long)h.Name.Length + h.Value.Length + 4) <= 32768);
}

static class TrivioExamples
{
    static readonly Dictionary<string, string> templates = Load();

    static Dictionary<string, string> Load()
    {
        using var stream = typeof(TrivioExamples).Assembly.GetManifestResourceStream("TrivioExamples.json")!;
        using var json = JsonDocument.Parse(stream);
        return json.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetRawText());
    }

    public static string? Read(string method) => templates.GetValueOrDefault(method);

    public static bool Valid(string? body)
    {
        if (body == null) return true;
        try
        {
            var obj = JsonNode.Parse(body) as JsonObject;
            return obj != null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException) { return false; }
    }

    public static Answer Render(string method, Reply reply, JsonObject request, JsonObject? live, List<string> trace)
    {
        var envelope = JsonNode.Parse(reply.HappyBody ?? templates[method])!.AsObject();
        trace.Add("Trivio · ответ по контракту · " + (reply.HappyBody == null ? "пример из профиля" : "изменённый пример"));
        Expand(method, envelope, request, live);
        return new(envelope.ToJsonString());
    }

    public static Answer Override(string method, string body, JsonObject request, JsonObject live, string outcome)
    {
        if (body.Contains("{{"))
        {
            try
            {
                if (JsonNode.Parse(body) is JsonObject obj)
                {
                    Expand(method, obj, request, live);
                    body = obj.ToJsonString();
                }
            }
            catch (JsonException) { /* An intentionally invalid payload is literal. */ }
        }
        return new(body, outcome);
    }

    static void Expand(string method, JsonObject envelope, JsonObject request, JsonObject? live)
    {
        if (envelope["id"]?.ToString() == "{{body.id}}")
            envelope["id"] = request["id"]?.DeepClone();
        if (envelope["result"] is JsonObject result)
        {
            if (method == "getSession")
            {
                if (result["session"] is JsonObject session)
                {
                    if (session["session_id"]?.ToString() == "{{session.id}}")
                        session["session_id"] = live?["session"]?["session_id"]?.DeepClone();
                    if (session["session_expire"]?.ToString() == "{{session.expire}}")
                        session["session_expire"] = live?["session"]?["session_expire"]?.DeepClone();
                }
                if (result["route_host"]?.ToString() == "{{route_host}}")
                    result["route_host"] = live!["route_host"]?.DeepClone();
            }
            if (method is "printServiceZip" or "printOrderZip" && result["data"]?.ToString() == "{{zip}}")
                result["data"] = live!["data"]?.DeepClone();
        }
    }
}
