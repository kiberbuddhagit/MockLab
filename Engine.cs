using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Features;

partial class Engine
{
    public static int LogicalPort(HttpContext ctx)=> ctx.Items["profilePort"] is int port ? port : ctx.Connection.LocalPort;
    readonly Store store;
    readonly object gate = new();
    readonly Configuration config;
    readonly Dictionary<int, IProvider> providers = new();
    public readonly Journal Journal = new();
    long serial;
    public Engine(Store store)
    {
        this.store = store;
        config = store.Load();
        foreach (var s in config.Services) providers[s.Port] = new Trivio();
    }
    public static IEnumerable<Command> Seeds(int port) =>
        Trivio.Methods.Select(m => new Command(port, "POST", Trivio.Path, m, new()));
    public Service[] Listeners { get { lock (gate) return config.Services.ToArray(); } }
    public object Snapshot()
    {
        lock (gate) return new
        {
            services = Listeners,
            operations = Trivio.Methods,
            plans = config.Plans.ToArray(),
            runs = runs.Values.ToArray(),
            snapshots = snapshots.Keys.Select(k => new { port = k.Item1, name = k.Item2 }).ToArray(),
            commands = config.Commands.ToArray(),
            history = Journal.List(),
            sessions = providers.SelectMany(x => x.Value.Active().Select(s => new { port = x.Key, s.Token, s.Login, s.Expires, s.Once, s.Calls })).ToArray()
        };
    }
    public void Revoke(int port, string token)
    {
        lock (gate) providers.GetValueOrDefault(port)?.Revoke(token);
    }
    public Profile? Export(int port)
    {
        lock (gate) return config.Services.Find(s => s.Port == port) is Service service ?
            new(service, config.Commands.Where(c => c.Port == port).Select(c => c with { Next = null }).ToArray(),
                config.Data.GetValueOrDefault(port) ?? new(), ExactCommands: true) : null;
    }
    public bool Data(int port, JsonObject data)
    {
        lock (gate)
        {
            if (!config.Services.Any(s => s.Port == port)) return false;
            config.Data[port] = data;
            store.Save(config);
            return true;
        }
    }

    public bool Configure(Service s, Profile? import = null, bool validateOnly = false)
    {
        if (s == null || s.Provider is not ("http" or "trivio") || s.Port is < 1024 or > 65535 or 8500 ||
            s.TlsPort is < 1 or > 65535 or 8500 or 9500 || s.TlsPort==s.Port ||
            s.HostName==null || (s.HostName!="" && Uri.CheckHostName(s.HostName)!=UriHostNameType.Dns) ||
            string.IsNullOrWhiteSpace(s.Name) || s.RouteHost is null || (s.RouteHost != "" &&
            (!Uri.TryCreate("http://" + s.RouteHost, UriKind.Absolute, out var uri) || uri.Authority != s.RouteHost)))
            return false;
        lock (gate)
        {
            if(config.Services.Any(x=>x.Port!=s.Port && (x.TlsPort==s.Port || x.Port==s.TlsPort || x.TlsPort==s.TlsPort)))return false;
            var old = config.Services.Find(x => x.Port == s.Port);
            if (old == null && s.Port == 9500) return false;
            if (old != null && (import != null || old.Provider != s.Provider)) return false;
            var seeds = s.Provider == "trivio" ? Seeds(s.Port).ToList() : new List<Command>();
            if (import != null)
            {
                if (import.Version != 1 || import.Data == null || import.Commands == null || import.Commands.Any(c => c == null)) return false;
                var cmds = import.Commands.Select(c => c with { Port = s.Port, Next = null }).ToList();
                if (cmds.Any(c => !Valid(c, s)) || cmds.DistinctBy(c => c.Key).Count() != cmds.Count) return false;
                seeds = import.ExactCommands ? cmds : cmds.Concat(seeds).DistinctBy(c => c.Key).ToList();
                if (!validateOnly) config.Data[s.Port] = import.Data;
                s = s with { Lan = false, RouteHost = "", HostName = "" };
            }
            if (validateOnly) return true;
            if (old == null)
            {
                config.Commands.AddRange(seeds);
                providers[s.Port] = new Trivio();
            }
            config.Services.RemoveAll(x => x.Port == s.Port);
            config.Services.Add(s);
            store.Save(config);
            return true;
        }
    }
    static bool BuiltIn(Command c, Service s) => (c.TrivioContract || (s.Provider == "trivio" && c.Path == Trivio.Path)) && Trivio.Methods.Contains(c.Method);
    static bool Valid(Command c, Service s)
    {
        static bool ValidTemplate(string body)
        {
            try { using var document = JsonDocument.Parse(body); return true; }
            catch (JsonException) { return false; }
        }
        bool ReplyOk(Reply r) => r != null && r.Status != null && !r.Status.Any(ch=>ch is '\r' or '\n') && r.Delay is >= 0 and <= 600000 &&
            r.Ttl is >= 1 and <= 86400 && r.Body != null && !string.IsNullOrEmpty(r.Type) &&
            ResponseHeader.Valid(r.Headers) && (r.OverrideBody != null || r.Mode is not ("normal" or "happy") || TrivioExamples.Valid(r.HappyBody)) && r.Type.All(ch => ch >= 32 && ch < 127) && (r.Mode switch
            {
                "static" or "abort" or "timeout" => true,
                "template" => ValidTemplate(r.Body),
                "happy" or "normal" or "invalid" => BuiltIn(c, s),
                "once" or "deny" => BuiltIn(c, s) && c.Method == "getSession",
                _ => false
            });
        return c.Path != null && ValidRoute(c.Path) && (!c.TrivioContract || Trivio.Methods.Contains(c.Method)) &&
            !string.IsNullOrWhiteSpace(c.Verb) && c.Verb.All(char.IsAsciiLetterUpper) && c.Method != null &&
            (c.Success == null || (c.Success.Mode is "static" or "template" && ReplyOk(c.Success) &&
                StatusText.Standard(c.Success.Status, out var success) && success < 300)) &&
            ReplyOk(c.Default) && (c.Rules ?? []).All(r => r != null && !string.IsNullOrWhiteSpace(r.Name) &&
                ReplyOk(r.Response) && r.When is { Length: > 0 } && r.When.All(w => w != null &&
                w.Source is ("path" or "query" or "header" or "body" or "xml" or "data") &&
                !string.IsNullOrEmpty(w.Field) && w.EqualsValue != null));
    }
    public bool Edit(Command c, string action)
    {
        lock (gate)
        {
            var service = config.Services.Find(s => s.Port == c.Port);
            if (service == null || !Valid(c, service)) return false;
            var index = config.Commands.FindIndex(x => x.Key == c.Key);
            switch (action)
            {
                case "delete" when index >= 0 && !config.Plans.Any(p => p.Steps.Any(s => s.Key == c.Key)): config.Commands.RemoveAt(index); break;
                case "next" when index >= 0: config.Commands[index] = config.Commands[index] with { Next = service.HappyPath && c.Default.Mode == "normal" ? c.Default with { Mode = "happy" } : c.Default }; break;
                case "save" when index >= 0: config.Commands[index] = c with { Next = null }; break;
                case "add" when index < 0 && !config.Commands.Any(x => Collides(x, c)): config.Commands.Add(c with { Next = null }); break;
                default: return false;
            }
            store.Save(config);
            return true;
        }
    }
    (Reply, Answer, string, string) Select(HttpRequest req, string raw, JsonNode? json, List<string> trace)
    {
        var port = LogicalPort(req.HttpContext);
        var service = config.Services.Single(s => s.Port == port);
        trace.Add($"{service.Name} · {service.Provider} · :{port}");
        var method = json is JsonObject obj && obj["method"] is JsonValue v && v.TryGetValue<string>(out var m) ? m : "";
        var candidates = config.Commands.Where(c => c.Port == port && c.Verb == req.Method && Match(c, req, out _))
            .OrderByDescending(c => c.Path == req.Path.Value).ThenBy(c => c.Path.Count(ch => ch == '{')).ToList();
        trace.Add($"Совпадений глагола и пути: {candidates.Count}");
        var cmd = candidates.Where(c => c.Method == method || c.Method == "").OrderByDescending(c => c.Path == req.Path.Value)
            .ThenByDescending(c => c.Method == method).FirstOrDefault();
        if (cmd == null)
        {
            var reason = candidates.Count == 0 ? "Не совпали глагол или путь" : "Нет команды для поля method";
            trace.Add(reason);
            return (new(), new("{}", "Нет команды", 404), req.Method + " " + req.Path, reason);
        }
        Match(cmd, req, out var routeValues);
        req.RouteValues = routeValues;
        if (routeValues.Count > 0) trace.Add("Шаблон пути: " + cmd.Path);
        trace.Add(cmd.Method == "" ? "Общий маршрут без ограничения method" : "Совпало JSON method = " + cmd.Method);
        var data = config.Data.GetValueOrDefault(port) ?? new();
        var input = new Input(req, raw, json, data);
        var r = cmd.Default;
        var why = "Постоянный ответ";
        bool disconnect = false;
        if (cmd.Next != null)
        {
            why = "Разовое правило погашено, условия пропущены";
            r = cmd.Next;
            config.Commands[config.Commands.IndexOf(cmd)] = cmd with { Next = null };
            store.Save(config);
        }
        else if (Advance(cmd, req, trace, out var label) is Step step)
        {
            r = step.Response;
            why = label;
            disconnect = step.Disconnect;
        }
        else foreach (var rule in cmd.Rules ?? [])
        {
            bool match = true;
            foreach (var w in rule.When)
            {
                JsonNode? value;
                try { value = input.Read(w.Source, w.Field); }
                catch (System.Xml.XmlException) { value = null; trace.Add("Невалидный XML"); }
                var ok = value?.ToString() == w.EqualsValue;
                trace.Add($"{rule.Name} · {w.Source}.{w.Field} · {(ok ? "совпало" : value == null ? "нет значения" : "не совпало")}");
                match &= ok;
            }
            if (match) { r = rule.Response; why = "Первое совпадение: " + rule.Name; break; }
        }
        if (service.HappyPath && ReferenceEquals(r, cmd.Default) && r.Mode == "normal" && BuiltIn(cmd, service))
            r = r with { Mode = "happy" };
        trace.Add($"{why} → {r.Mode}");
        if (r.Headers is { Length: > 0 } && r.Mode is not ("abort" or "timeout")) trace.Add("Заголовки ответа: " + string.Join(", ", r.Headers.Select(h => h.Name)));
        if (service.Provider == "trivio" && r.Mode is "static" or "template" or "abort" or "timeout")
            trace.Add("Провайдер пропущен: сессия и сотрудники не изменяются");
        var host=service.RouteHost!="" ? service.RouteHost :
            ctxHost(req);
        static string ctxHost(HttpRequest req)=>req.HttpContext.Items["authority"] as string ?? req.Host.Value ?? "localhost";
        var answer = r.Mode switch
        {
            "abort" or "timeout" => new Answer("", r.Mode, 0),
            "static" => new Answer(r.Body, "HTTP " + r.Status, 200, r.Type),
            "template" => new Answer(input.Render(JsonNode.Parse(r.Body))?.ToJsonString() ?? "null", "Шаблон", 200, r.Type),
            _ => providers[port].Execute(method, (JsonObject)json!, r, host, data, trace)
        };
        if (disconnect && answer.Outcome == "OK")
        {
            trace.Add("Операция выполнена, ответ отброшен по сценарию");
            answer = new Answer("", "Разрыв после выполнения", 0);
        }
        return (r, answer, cmd.Method == "" ? cmd.Key : cmd.Method, why);
    }

    public async Task<long> Handle(HttpContext ctx, bool replay = false)
    {
        var clock = Stopwatch.StartNew();
        var req = ctx.Request;
        var trace = new List<string>();
        var headers = Exchange.Headers(req.Headers);
        var target = ctx.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if (string.IsNullOrEmpty(target)) target = req.Path.ToUriComponent() + req.QueryString;
        using var buffer = new MemoryStream();
        await req.Body.CopyToAsync(buffer, ctx.RequestAborted);
        string raw;
        bool binary = false;
        try { raw = new UTF8Encoding(false, true).GetString(buffer.GetBuffer(), 0, (int)buffer.Length); }
        catch (DecoderFallbackException) { binary = true; raw = Convert.ToBase64String(buffer.GetBuffer(), 0, (int)buffer.Length); }
        JsonNode? json = null;
        if (raw.Length > 0 && !binary)
        {
            try { json = JsonNode.Parse(raw.TrimStart('\uFEFF')); }
            catch (JsonException) { trace.Add("Тело не распознано как JSON"); }
        }
        Reply reply;
        Answer answer;
        string name, reason;
        try { lock (gate) (reply, answer, name, reason) = Select(req, raw, json, trace); }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or System.Xml.XmlException)
        {
            reason = "Ошибка разбора запроса или шаблона";
            trace.Add(reason + " · " + ex.GetType().Name);
            reply = new(); answer = new("{}", reason, 500); name = req.Method + " " + req.Path;
        }
        var outcome = answer.Outcome;
        var id = Interlocked.Increment(ref serial);
        object status = 0;
        var body = "";
        try
        {
            var delay = reply.Mode == "timeout" && reply.Delay == 0 ? 60000 : reply.Delay;
            if (delay > 0) trace.Add($"Задержка {delay} мс");
            await Task.Delay(delay, ctx.RequestAborted);
            if (answer.Status == 0) { if (!replay) ctx.Abort(); return id; }
            var token=answer.Status==200 ? reply.Status : answer.Status.ToString();
            var standard=StatusText.Standard(token,out var code);
            if(!standard)
            {
                trace.Add("Нестандартная строка HTTP/1.1 · код «"+token+"»");
                if(!replay) WireStatus.Set(ctx,token);
            }
            ctx.Response.StatusCode = standard ? code : 200;
            ctx.Response.ContentType = answer.Status == 200 ? reply.Type : answer.Type;
            foreach (var field in reply.Headers ?? [])
                ctx.Response.Headers.Append(field.Name, field.Value);
            if (req.Method != "HEAD" && ctx.Response.StatusCode is not (204 or 205 or 304))
            {
                body = answer.Body;
                ctx.Response.ContentLength = Encoding.UTF8.GetByteCount(body);
                await ctx.Response.WriteAsync(body, ctx.RequestAborted);
            }
            await ctx.Response.CompleteAsync();
            status = standard ? code : token;
        }
        catch (OperationCanceledException) { outcome = "Клиент отключился"; }
        catch (IOException) { outcome = "Ошибка передачи"; }
        finally
        {
            trace.Add(outcome);
            var entry = new Entry(id, DateTimeOffset.UtcNow, LogicalPort(ctx), name, reply.Mode, status,
                outcome, clock.ElapsedMilliseconds, replay ? "Повтор" : ctx.Connection.RemoteIpAddress?.ToString() ?? "", req.Protocol, reason, req.Scheme);
            Journal.Add(new(entry, req.Method, target, headers, raw, Exchange.Headers(ctx.Response.Headers), body, trace.ToArray(), binary, replay));
        }
        return id;
    }
}
