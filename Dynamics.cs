using System.Text.Json.Nodes;
using System.Xml.Linq;

record Condition(string Source, string Field, string EqualsValue);
record Rule(string Name, Condition[] When, Reply Response);
record Profile(Service Service, Command[] Commands, JsonObject Data, int Version = 1, bool ExactCommands = false);

interface IProvider
{
    string[] Operations { get; }
    Answer Execute(string method, JsonObject request, Reply reply, string host, JsonObject data, List<string> trace);
    IEnumerable<Session> Active();
    IProvider Copy();
    void Revoke(string token);
}

class Input(HttpRequest req, string raw, JsonNode? json, JsonObject data)
{
    XDocument? xml;
    public JsonNode? Read(string source, string field)
    {
        if (source == "path") return JsonValue.Create(req.RouteValues[field]?.ToString());
        if (source == "header") return req.Headers.TryGetValue(field, out var h) ? JsonValue.Create(h.ToString()) : null;
        if (source == "query") return req.Query.TryGetValue(field, out var q) ? JsonValue.Create(q.ToString()) : null;
        if (source == "xml")
        {
            if (raw.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)) return null;
            xml ??= XDocument.Parse(raw);
            return JsonValue.Create(xml.Descendants().FirstOrDefault(e => e.Name.LocalName == field)?.Value);
        }
        if (source is not ("body" or "data")) return null;
        var node = source == "body" ? json : data;
        if (field == "") return node;
        foreach (var key in field.Split('.'))
            node = node switch
            {
                JsonObject obj => obj[key],
                JsonArray arr when int.TryParse(key, out var i) && i >= 0 && i < arr.Count => arr[i],
                _ => null
            };
        return node;
    }

    // Only a whole string value is a placeholder. Never evaluate substituted text.
    public JsonNode? Render(JsonNode? node)
    {
        if (node is JsonObject obj)
            foreach (var key in obj.Select(x => x.Key).ToArray()) obj[key] = Render(obj[key]);
        if (node is JsonArray arr)
            for (var i = 0; i < arr.Count; i++) arr[i] = Render(arr[i]);
        if (node is JsonValue v && v.TryGetValue<string>(out var text) &&
            text.StartsWith("{{") && text.EndsWith("}}"))
        {
            var key = text[2..^2].Trim();
            if (key == "guid") return Guid.NewGuid().ToString();
            if (key == "now") return DateTimeOffset.UtcNow.ToString("O");
            var parts = key.Split('.', 2);
            return Read(parts[0], parts.Length == 2 ? parts[1] : "")?.DeepClone();
        }
        return node;
    }
}
