using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

record Exchange(Entry Entry, string Verb, string Target, Dictionary<string, string[]> RequestHeaders,
    string RequestBody, Dictionary<string, string[]> ResponseHeaders, string ResponseBody,
    string[] Trace, bool Base64, bool Replay)
{
    static readonly Regex Sensitive = new("pass|pwd|token|secret|auth|cookie|session[_-]?id|key|credential|signature|bearer|парол|email|phone|passport|user_.*name|user_login|document_no|documentno|user_birthdate|cardnumber|user_tab_num|^login$|referer",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static string HideCredentials(string text) => Regex.Replace(text, @"(?i)(https?://)[^/\s?#]*@", "$1•••@");
    static Dictionary<string, string[]> Filter(Dictionary<string, string[]> headers) =>
        headers.ToDictionary(x => x.Key, x => Sensitive.IsMatch(x.Key) ? new[] { "•••" } : x.Value.Select(HideCredentials).ToArray());

    static void Mask(JsonNode? n)
    {
        if (n is JsonValue scalar && scalar.TryGetValue<string>(out var text) && text.Contains('@'))
        {
            var safe = HideCredentials(text);
            if (safe != text) scalar.ReplaceWith(safe);
        }
        if (n is JsonObject obj)
            foreach (var key in obj.Select(x => x.Key).ToArray())
                if (Sensitive.IsMatch(key)) obj[key] = "•••";
                else Mask(obj[key]);
        if (n is JsonArray a) foreach (var item in a.ToArray()) Mask(item);
    }
    static string SafeBody(string body)
    {
        if (body == "") return "";
        try
        {
            var n = JsonNode.Parse(body);
            if (n is JsonObject or JsonArray)
            {
                Mask(n);
                return n.ToJsonString(new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
            }
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { }
        return "Скрыто: откройте оригинал";
    }
    public Exchange Safe() => this with
    {
        Target = HideCredentials(Target.Split('?')[0]) + (Target.Contains('?') ? "?•••" : ""),
        RequestHeaders = Filter(RequestHeaders),
        ResponseHeaders = Filter(ResponseHeaders),
        RequestBody = Base64 ? "[binary]" : SafeBody(RequestBody),
        ResponseBody = SafeBody(ResponseBody)
    };
    public static Dictionary<string, string[]> Headers(IHeaderDictionary h) =>
        h.ToDictionary(x => x.Key, x => x.Value.Select(v => v ?? "").ToArray());
    public long Size => 2L * (RequestBody.Length + ResponseBody.Length + Target.Length +
        RequestHeaders.Concat(ResponseHeaders).Sum(x => x.Key.Length + x.Value.Sum(v => v.Length)) + Trace.Sum(t => t.Length));

    // Run the same engine locally. No URI from the captured request is ever dialled.
    public DefaultHttpContext Context(CancellationToken ct)
    {
        var ctx = new DefaultHttpContext { RequestAborted = ct };
        ctx.Connection.LocalPort = Entry.Port;
        var req = ctx.Request;
        req.Scheme = Entry.Scheme;
        req.Method = Verb;
        req.Protocol = Entry.Protocol;
        var parts = Target.Split('?', 2);
        req.Path = PathString.FromUriComponent(parts[0]);
        if (parts.Length == 2) req.QueryString = new QueryString("?" + parts[1]);
        foreach (var pair in RequestHeaders) req.Headers[pair.Key] = pair.Value;
        req.Body = new MemoryStream(Base64 ? Convert.FromBase64String(RequestBody) : Encoding.UTF8.GetBytes(RequestBody));
        ctx.Response.Body = new MemoryStream();
        return ctx;
    }
}

class Journal
{
    readonly Queue<Exchange> events = new();
    long bytes;
    public Entry[] List() { lock (events) return events.Reverse().Select(x => x.Entry).ToArray(); }
    public Exchange? Get(long id) { lock (events) return events.FirstOrDefault(e => e.Entry.Id == id); }
    public void Clear() { lock (events) { events.Clear(); bytes = 0; } }
    public void Add(Exchange item)
    {
        lock (events)
        {
            events.Enqueue(item);
            bytes += item.Size;
            while (events.Count > 200 || (bytes > 64 * 1024 * 1024 && events.Count > 1)) bytes -= events.Dequeue().Size;
        }
    }
}
