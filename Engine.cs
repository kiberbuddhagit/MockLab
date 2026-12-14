using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

class Engine(Store store)
{
    readonly object gate = new();
    readonly Configuration config = store.Load();
    readonly Trivio provider = new();
    readonly Queue<Entry> history = new();
    public Service[] Listeners => config.Services.ToArray();

    public object Snapshot()
    {
        lock (gate)
        {
            provider.Expire();
            return new { services = Listeners, commands = config.Commands.ToArray(),
                sessions = provider.Sessions.Values.ToArray(), history = history.Reverse().ToArray() };
        }
    }

    public void Revoke(string token)
    {
        lock (gate)
        {
            if (token == "*") provider.Sessions.Clear();
            else provider.Sessions.Remove(token);
        }
    }

    public bool Configure(Service s)
    {
        if (s.Port is < 1024 or > 65535 or 8500 || string.IsNullOrWhiteSpace(s.Name) ||
            s.RouteHost is null || (s.RouteHost != "" &&
            (!Uri.TryCreate("http://" + s.RouteHost,UriKind.Absolute,out var uri) || uri.Authority != s.RouteHost)))
            return false;
        lock (gate)
        {
            config.Services.RemoveAll(x => x.Port == s.Port);
            config.Services.Add(s);
            store.Save(config);
            return true;
        }
    }

    static bool BuiltIn(Command c) => c.Port == 8501 && c.Verb == "POST" &&
        c.Path == Trivio.Path && Trivio.Methods.Contains(c.Method);

    public bool Edit(Command c, string action)
    {
        bool Valid(Reply r) => r.Status is >= 200 and <= 599 && r.Delay is >= 0 and <= 600000 &&
            r.Ttl is >= 1 and <= 86400 && r.Body != null && !string.IsNullOrEmpty(r.Type) &&
            r.Type.All(ch => ch >= 32 && ch < 127) && (r.Mode switch {
                "static" or "abort" or "timeout" => true,
                "normal" or "invalid" => BuiltIn(c),
                "once" or "deny" => BuiltIn(c) && c.Method == "getSession",
                _ => false
            });
        lock (gate)
        {
            if (!config.Services.Any(s => s.Port == c.Port) || c.Path?.StartsWith('/') != true ||
                c.Path.Any(char.IsWhiteSpace) || string.IsNullOrWhiteSpace(c.Verb) || !c.Verb.All(char.IsAsciiLetterUpper)
                || c.Method == null || c.Default == null || !Valid(c.Default)) return false;
            var index = config.Commands.FindIndex(x => x.Key == c.Key);
            switch (action)
            {
                case "delete" when index >= 0 && !BuiltIn(c): config.Commands.RemoveAt(index); break;
                case "next" when index >= 0: config.Commands[index] = config.Commands[index] with { Next = c.Default }; break;
                case "save" when index >= 0: config.Commands[index] = c with { Next = null }; break;
                case "add" when index < 0: config.Commands.Add(c with { Next = null }); break;
                default: return false;
            }
            store.Save(config);
            return true;
        }
    }

    (Reply,Answer,string) Select(HttpRequest req, JsonObject? json)
    {
        var port = req.HttpContext.Connection.LocalPort;
        var method = json?["method"] is JsonValue v && v.TryGetValue<string>(out var m) ? m : "";
        var candidates = config.Commands.Where(c => c.Port == port && c.Verb == req.Method && c.Path == req.Path.Value);
        var cmd = candidates.FirstOrDefault(c => c.Method == method) ?? candidates.FirstOrDefault(c => c.Method == "");
        if (cmd == null) return (new(),new("{}","Нет команды",404),req.Method + " " + req.Path);
        var r = cmd.Next ?? cmd.Default;
        if (cmd.Next != null)
        {
            config.Commands[config.Commands.IndexOf(cmd)] = cmd with { Next = null };
            store.Save(config);
        }
        var host = config.Services.First(s => s.Port == port).RouteHost;
        var answer = r.Mode switch {
            "abort" or "timeout" => new Answer("",r.Mode,0),
            "static" => new Answer(r.Body,"HTTP " + r.Status,r.Status,r.Type),
            _ => provider.Execute(method,json!,r,host == "" ? req.Host.Value ?? "127.0.0.1:8501" : host)
        };
        return (r,answer,cmd.Method == "" ? cmd.Key : cmd.Method);
    }

    public async Task Handle(HttpContext ctx)
    {
        var clock = Stopwatch.StartNew();
        JsonObject? json = null;
        if (ctx.Request.ContentLength != 0)
        {
            try { json = await JsonNode.ParseAsync(ctx.Request.Body,cancellationToken:ctx.RequestAborted) as JsonObject; }
            catch (JsonException) { /* Raw HTTP commands also accept non-JSON input. */ }
        }
        Reply reply;
        Answer answer;
        string name;
        lock (gate) (reply,answer,name) = Select(ctx.Request,json);
        var outcome = answer.Outcome;
        try
        {
            var delay = reply.Mode == "timeout" && reply.Delay == 0 ? 60000 : reply.Delay;
            await Task.Delay(delay,ctx.RequestAborted);
            if (answer.Status == 0) { ctx.Abort(); return; }
            ctx.Response.StatusCode = answer.Status;
            ctx.Response.ContentType = answer.Type;
            if (ctx.Request.Method != "HEAD" && answer.Status is not (204 or 205 or 304))
                await ctx.Response.WriteAsync(answer.Body,ctx.RequestAborted);
        }
        catch (OperationCanceledException) { outcome = "Клиент отключился"; }
        finally
        {
            lock (gate)
            {
                history.Enqueue(new(DateTimeOffset.UtcNow,ctx.Connection.LocalPort,name,reply.Mode,
                    ctx.RequestAborted.IsCancellationRequested ? 0 : answer.Status,outcome,clock.ElapsedMilliseconds));
                if (history.Count > 200) history.Dequeue();
            }
        }
    }
}
