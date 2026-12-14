using System.Text.Json.Nodes;

record Step(string Key, Reply Response, int Count = 1, int Chance = 100, int Jitter = 0, bool Disconnect = false);
record Scenario(int Port, string Name, Step[] Steps, bool Loop = false, string Tester = "");
record Run(Scenario Plan, int Index = 0, int Used = 0, string Status = "running");
record Checkpoint(Command[] Commands, JsonObject Data, IProvider? Provider, Run[] Runs);

partial class Engine
{
    readonly Dictionary<(int, string), Run> runs = new();
    readonly Dictionary<(int, string), Checkpoint> snapshots = new();

    public bool Plan(Scenario plan)
    {
        lock (gate)
        {
            var service = config.Services.Find(s => s.Port == plan.Port);
            if (service == null || string.IsNullOrWhiteSpace(plan.Name) || plan.Tester == null ||
                plan.Steps is not { Length: > 0 and <= 100 }) return false;
            foreach (var step in plan.Steps)
            {
                if (step == null || step.Count is < 1 or > 100000 || step.Chance is < 0 or > 100 ||
                    step.Jitter is < 0 or > 600000 || step.Response == null) return false;
                var cmd = config.Commands.Find(c => c.Port == plan.Port && c.Key == step.Key);
                if (cmd == null || !Valid(cmd with { Default = step.Response }, service) ||
                   (step.Disconnect && step.Response.Mode != "normal")) return false;
            }
            config.Plans.RemoveAll(p => p.Port == plan.Port && p.Name == plan.Name);
            config.Plans.Add(plan);
            runs.Remove((plan.Port, plan.Name));
            store.Save(config);
            return true;
        }
    }

    public bool Control(int port, string name, string action)
    {
        lock (gate)
        {
            var key = (port, name);
            if (!config.Services.Any(s => s.Port == port) || string.IsNullOrWhiteSpace(name)) return false;
            if (action == "capture")
            {
                snapshots[key] = new(config.Commands.Where(c => c.Port == port).ToArray(),
                    config.Data.GetValueOrDefault(port)?.DeepClone().AsObject() ?? new(),
                    providers.GetValueOrDefault(port)?.Copy(), runs.Values.Where(r => r.Plan.Port == port).ToArray());
                return true;
            }
            if (action == "forget") return snapshots.Remove(key);
            if (action == "restore" && snapshots.TryGetValue(key, out var snap))
            {
                config.Commands.RemoveAll(c => c.Port == port);
                config.Commands.AddRange(snap.Commands);
                config.Data[port] = snap.Data.DeepClone().AsObject();
                if (snap.Provider != null) providers[port] = snap.Provider.Copy();
                foreach (var k in runs.Keys.Where(k => k.Item1 == port).ToArray()) runs.Remove(k);
                foreach (var run in snap.Runs)
                    if (config.Plans.Contains(run.Plan)) runs[(port, run.Plan.Name)] = run;
                store.Save(config);
                return true;
            }
            var plan = config.Plans.Find(p => p.Port == port && p.Name == name);
            if (plan == null) return false;
            var current = runs.GetValueOrDefault(key);
            switch (action)
            {
                case "start":
                case "resume" when current?.Status == "paused":
                    if (plan.Steps.Any(step => !config.Commands.Any(c => c.Key == step.Key))) return false;
                    foreach (var pair in runs.Where(k => k.Key.Item1 == port && k.Value.Plan.Tester == plan.Tester &&
                        k.Value.Status == "running").ToArray()) runs[pair.Key] = pair.Value with { Status = "paused" };
                    runs[key] = action == "start" ? new(plan) : current! with { Status = "running" };
                    return true;
                case "pause" when current?.Status == "running": runs[key] = current with { Status = "paused" }; return true;
                case "stop": runs.Remove(key); return true;
                case "delete": runs.Remove(key); config.Plans.Remove(plan); store.Save(config); return true;
                default: return false;
            }
        }
    }

    // Called while holding gate. Requests for other commands never advance the cursor.
    Step? Advance(Command cmd, HttpRequest req, List<string> trace, out string label)
    {
        label = "";
        var tester = req.Headers["X-MockLab-Tester"].ToString();
        var run = runs.Values.Where(r => r.Plan.Port == cmd.Port && r.Status == "running" &&
            (r.Plan.Tester == "" || r.Plan.Tester == tester)).OrderByDescending(r => r.Plan.Tester.Length).FirstOrDefault();
        if (run == null) return null;
        var p = run.Plan;
        var step = p.Steps[run.Index];
        if (step.Key != cmd.Key) { trace.Add($"{p.Name}: ожидается {step.Key}"); return null; }
        label = $"{p.Name} · шаг {run.Index + 1}/{p.Steps.Length} · вызов {run.Used + 1}/{step.Count}";
        var next = run with { Used = run.Used + 1 };
        if (next.Used == step.Count)
            next = run.Index + 1 < p.Steps.Length ? new(p, run.Index + 1) :
                p.Loop ? new(p) : next with { Status = "finished" };
        runs[(cmd.Port, p.Name)] = next;
        if (Random.Shared.Next(100) >= step.Chance)
        {
            trace.Add($"{label}: пропуск по вероятности {step.Chance}%");
            return null;
        }
        var extra = Random.Shared.Next(step.Jitter + 1);
        trace.Add($"{label}: вероятность {step.Chance}%, добавлено {extra} мс");
        var delay = step.Response.Mode == "timeout" && step.Response.Delay == 0 ? 60000 : step.Response.Delay;
        return step with { Response = step.Response with { Delay = delay + extra } };
    }
}
