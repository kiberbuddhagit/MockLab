using Microsoft.AspNetCore.Routing.Template;

record ReplaceRequest(string Original, Command Command);

partial class Engine
{
    static bool ValidRoute(string path)
    {
        if (!path.StartsWith('/') || path.Any(char.IsWhiteSpace) || path.Contains('?') || path.Contains('#')) return false;
        try
        {
            var template = TemplateParser.Parse(path);
            return template.Parameters.All(p => !p.IsCatchAll && !p.IsOptional && p.InlineConstraints?.Any() != true && p.DefaultValue == null);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or RouteCreationException) { return false; }
    }

    static string Shape(string path) => System.Text.RegularExpressions.Regex.Replace(path, @"\{[^{}]+\}", "{}");
    static bool Collides(Command a, Command b) => a.Port == b.Port && a.Verb == b.Verb && a.Method == b.Method &&
        string.Equals(Shape(a.Path), Shape(b.Path), StringComparison.OrdinalIgnoreCase);

    static bool Match(Command c, HttpRequest req, out RouteValueDictionary values)
    {
        values = new();
        if (c.Path == req.Path.Value) return true;
        if (!c.Path.Contains('{')) return false;
        return new TemplateMatcher(TemplateParser.Parse(c.Path), new()).TryMatch(req.Path, values);
    }

    public bool Import(Command[] commands)
    {
        lock (gate)
        {
            if (commands.Length is 0 or > 2000 || commands[0] == null) return false;
            var service = config.Services.Find(s => s.Port == commands[0].Port);
            if (service == null) return false;
            var keys = new HashSet<string>(config.Commands.Where(c => c.Port == service.Port).Select(RouteKey));
            foreach (var c in commands)
                if (c == null || c.Port != service.Port || !Valid(c, service) || !keys.Add(RouteKey(c))) return false;
            config.Commands.AddRange(commands.Select(c => c with { Next = null }));
            store.Save(config);
            return true;
        }
    }
    static string RouteKey(Command c) => c.Verb + " " + Shape(c.Path).ToUpperInvariant() + " " + c.Method;
    public bool Replace(ReplaceRequest change)
    {
        lock (gate)
        {
            var c = change.Command;
            if (c == null) return false;
            var service = config.Services.Find(s => s.Port == c.Port);
            var index = config.Commands.FindIndex(x => x.Port == c.Port && x.Key == change.Original);
            if (service == null || index < 0 || !Valid(c, service) || config.Commands.Any(x => x.Key != change.Original && Collides(x, c))) return false;
            if (change.Original != c.Key && config.Plans.Any(p => p.Steps.Any(s => s.Key == change.Original))) return false;
            config.Commands[index] = c with { Next = null };
            store.Save(config);
            return true;
        }
    }
}
