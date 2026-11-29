using System.Globalization;
using System.Text.Json;
using LlmPlayer.Core.Tasks;

namespace LlmPlayer.Core.Control;

/// <summary>A step guard (<c>when</c>): checked right before the step starts; a guard that fails skips the step or
/// pauses the plan (<see cref="PlanStep.SkipOnGuardFail"/>), so a step planned for a game state that has changed a lot
/// doesn't run blindly.</summary>
public sealed record StepGuard(float? LifeAbove = null, string? HasItem = null, int HasItemCount = 1, int? NearX = null,
    int? NearY = null, int NearR = 0, string? NotEvent = null, double? MaxAgeS = null)
{
    public static StepGuard? Parse(JsonElement w, string what, out string? error)
    {
        error = null;
        if (w.ValueKind != JsonValueKind.Object) { error = $"{what}: when must be an object"; return null; }
        float? life = null; string? item = null; int count = 1; int? nx = null, ny = null; int nr = 0; string? notEvent = null; double? age = null;
        foreach (var prop in w.EnumerateObject())
        {
            var v = prop.Value;
            switch (prop.Name)
            {
                case "life_above":
                    if (v.ValueKind != JsonValueKind.Number || v.GetSingle() <= 0 || v.GetSingle() >= 1)
                    { error = $"{what}: when.life_above must be a life fraction between 0 and 1"; return null; }
                    life = v.GetSingle();
                    break;
                case "has_item":
                    if (v.ValueKind == JsonValueKind.String) item = v.GetString();
                    else if (v.ValueKind == JsonValueKind.Object && v.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                    {
                        item = n.GetString();
                        if (v.TryGetProperty("count", out var c) && (c.ValueKind != JsonValueKind.Number || !c.TryGetInt32(out count) || count < 1))
                        { error = $"{what}: when.has_item.count must be a positive integer"; return null; }
                    }
                    if (string.IsNullOrWhiteSpace(item)) { error = $"{what}: when.has_item needs {{name, count?}}"; return null; }
                    break;
                case "near":
                    if (v.ValueKind != JsonValueKind.Object || !v.TryGetProperty("x", out var x) || x.ValueKind != JsonValueKind.Number
                        || !x.TryGetInt32(out var xi) || !v.TryGetProperty("y", out var y) || y.ValueKind != JsonValueKind.Number || !y.TryGetInt32(out var yi))
                    { error = $"{what}: when.near needs {{x, y, r}}"; return null; }
                    nx = xi; ny = yi; nr = 5;
                    if (v.TryGetProperty("r", out var r) && (r.ValueKind != JsonValueKind.Number || !r.TryGetInt32(out nr) || nr < 0 || nr > 500))
                    { error = $"{what}: when.near.r must be 0..500 tiles"; return null; }
                    break;
                case "not_event":
                    if (v.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(v.GetString()))
                    { error = $"{what}: when.not_event must be an event name, e.g. \"blood moon\" (or \"any\")"; return null; }
                    notEvent = v.GetString()!.Trim().ToLowerInvariant();
                    break;
                case "max_age_s":
                    if (v.ValueKind != JsonValueKind.Number || v.GetDouble() <= 0)
                    { error = $"{what}: when.max_age_s must be a positive number of seconds"; return null; }
                    age = v.GetDouble();
                    break;
                default:
                    error = $"{what}: when.{prop.Name} is unknown (known: life_above, has_item, near, not_event, max_age_s)";
                    return null;
            }
        }
        return new StepGuard(life, item, count, nx, ny, nr, notEvent, age);
    }

    /// <summary>Why the guard fails now, or null when the step may run.</summary>
    public string? Check(GuardView v)
    {
        if (MaxAgeS is { } maxAge && v.AgeS > maxAge)
            return $"stale: planned {Math.Round(v.AgeS)} s ago (max_age_s {maxAge.ToString(CultureInfo.InvariantCulture)})";
        if (LifeAbove is { } la && v.LifeFraction <= la)
            return $"life {Math.Round(v.LifeFraction * 100)}% not above {Math.Round(la * 100)}%";
        if (HasItem != null && v.CountItem(HasItem) is var have && have < HasItemCount)
            return $"has {have} {HasItem}, needs {HasItemCount}";
        if (NearX is { } x && NearY is { } y)
        {
            int d = Math.Max(Math.Abs(v.X - x), Math.Abs(v.Y - y));
            if (d > NearR) return $"at ({v.X},{v.Y}), {d} tiles from ({x},{y}) (r {NearR})";
        }
        if (NotEvent != null)
        {
            var hit = NotEvent == "any" ? v.Events.FirstOrDefault() : v.Events.FirstOrDefault(e => e.Contains(NotEvent, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return $"event {hit} is on";
        }
        return null;
    }
}

/// <summary>What a step guard looks at: own life, position (feet-left tile), inventory, world events, and the step's
/// age (seconds since it was planned: the plan's start or the edit that added it).</summary>
public sealed record GuardView(float LifeFraction, int X, int Y, Func<string, int> CountItem, IReadOnlyCollection<string> Events, double AgeS);

/// <summary>One command of a <see cref="CommandPlan"/>: a bridge method, its params (raw JSON text) and an optional guard.</summary>
public sealed record PlanStep(string Method, string ParamsJson, StepGuard? When = null, bool SkipOnGuardFail = false);

/// <summary>
/// A run_plan stop condition (stop_on / pause_on): checked every tick while the plan runs. Edge-triggered ones compare
/// with the moment the plan started or resumed (a boss already alive, an event already running or night already
/// fallen don't fire); level-triggered ones (life_below, hostile_near, death) hold whenever their condition does.
/// </summary>
public sealed record StopCondition(string Kind, float Value = 0)
{
    public const string Hit = "hit", LifeBelow = "life_below", Boss = "boss", Event = "event", InventoryFull = "inventory_full",
        HostileNear = "hostile_near", Death = "death", Night = "night", Day = "day";

    public static readonly IReadOnlyList<string> Kinds = new[]
    {
        Hit, LifeBelow + ":F", Boss, Event, InventoryFull, HostileNear + ":N", Death, Night, Day,
    };

    /// <summary>"hit", "life_below:0.5", "hostile_near:10", …; null with <paramref name="error"/> when it is not one.</summary>
    public static StopCondition? Parse(string text, out string? error)
    {
        error = null;
        var s = (text ?? "").Trim().ToLowerInvariant();
        int colon = s.IndexOf(':');
        string kind = colon < 0 ? s : s[..colon].Trim();
        string? arg = colon < 0 ? null : s[(colon + 1)..].Trim();
        switch (kind)
        {
            case Hit or Boss or Event or InventoryFull or Death or Night or Day:
                if (arg != null) { error = $"'{text}': {kind} takes no value"; return null; }
                return new StopCondition(kind);
            case LifeBelow:
                if (!float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) || f <= 0 || f >= 1)
                { error = $"'{text}': life_below needs a life fraction between 0 and 1, e.g. life_below:0.5"; return null; }
                return new StopCondition(kind, f);
            case HostileNear:
                if (!int.TryParse(arg, out var n) || n < 1 || n > 100)
                { error = $"'{text}': hostile_near needs a distance of 1..100 tiles, e.g. hostile_near:12"; return null; }
                return new StopCondition(kind, n);
            default:
                error = $"'{text}' is unknown (known: {string.Join(", ", Kinds)})";
                return null;
        }
    }

    /// <summary>Why this condition holds now ("hit: 12 damage from Zombie"), or null.</summary>
    public string? Check(PlanSignals now, PlanSignals baseline) => Kind switch
    {
        Hit when now.Hits > baseline.Hits => "hit" + (now.LastHit != null ? $": {now.LastHit}" : ""),
        LifeBelow when now.LifeFraction < Value && !now.Dead => $"life_below: life {Math.Round(now.LifeFraction * 100)}% < {Math.Round(Value * 100)}%",
        Boss when now.BossNames.FirstOrDefault(b => !baseline.BossNames.Contains(b)) is { } boss => $"boss: {boss} appeared",
        Event when now.EventNames.FirstOrDefault(e => !baseline.EventNames.Contains(e)) is { } ev => $"event: {ev} started",
        InventoryFull when now.FullDrops > baseline.FullDrops => "inventory_full: a drop didn't fit",
        InventoryFull when now.FreeSlots == 0 && baseline.FreeSlots > 0 => "inventory_full: no free slot left",
        HostileNear when now.NearestHostile is { } d && d <= Value =>
            $"hostile_near: {now.NearestHostileName ?? "a hostile"} {Math.Round(d)} tiles away (<= {(int)Value})",
        Death when now.Dead => "death",
        Night when now.Night && !baseline.Night => "night: night fell",
        Day when !now.Night && baseline.Night => "day: the sun rose",
        _ => null,
    };

    public override string ToString() => Kind switch
    {
        LifeBelow => $"{Kind}:{Value.ToString(CultureInfo.InvariantCulture)}",
        HostileNear => $"{Kind}:{(int)Value}",
        _ => Kind,
    };
}

/// <summary>What the stop conditions look at, read by the mod each tick (fair: only what the player sees or feels).
/// <paramref name="Hits"/> / <paramref name="FullDrops"/> are running counters (hits taken, drops that didn't fit);
/// <paramref name="NearestHostile"/>: tiles to the nearest visible hostile (null = none in sight).</summary>
public sealed record PlanSignals(int Hits = 0, string? LastHit = null, float LifeFraction = 1,
    IReadOnlyCollection<string>? Bosses = null, IReadOnlyCollection<string>? Events = null, int FullDrops = 0, int FreeSlots = 50,
    float? NearestHostile = null, string? NearestHostileName = null, bool Dead = false, bool Night = false)
{
    public IReadOnlyCollection<string> BossNames => Bosses ?? Array.Empty<string>();
    public IReadOnlyCollection<string> EventNames => Events ?? Array.Empty<string>();
}

/// <summary>One step of a plan with its outcome: status pending | running | done | failed | stopped | skipped | not_run.</summary>
public sealed class PlanStepOutcome
{
    public int Step { get; internal set; }
    public string Method { get; init; } = "";
    public string Status { get; internal set; } = "pending";
    /// <summary>"task" (it started a task the plan waited for) or "instant"; null before it ran.</summary>
    public string? Kind { get; internal set; }
    public string? Reason { get; internal set; }
    public object? Result { get; internal set; }
    public double? Seconds { get; internal set; }
    public PlanStep Source { get; init; } = null!;
    internal long StartTick, AddedTick;
}

/// <summary>An edit_plan request. Positions are 1-based, in the plan as it is at <see cref="IfVersion"/>; only the
/// current step and later ones can change.</summary>
public sealed record PlanEdit(int IfVersion, int? ReplaceFrom = null, int? InsertAt = null, IReadOnlyList<PlanStep>? Steps = null,
    IReadOnlyList<int>? Remove = null, IReadOnlyList<PlanStep>? Append = null, IReadOnlyList<StopCondition>? StopOn = null,
    IReadOnlyList<StopCondition>? PauseOn = null);

public enum PlanState { Running, Paused, Succeeded, Failed, Cancelled }

/// <summary>
/// run_plan: commands the LLM chose in advance, run by the mod one after another with no LLM round trip between them.
/// A step that starts a task runs until that task ends (succeeded: the next step is sent; failed or cancelled: the
/// plan fails there); an instant command just runs. The first refused or failed step fails the plan; a stop_on
/// condition stops it (cancelled), a pause_on condition or a step guard with on_guard_fail "pause" pauses it (the step
/// goes back to pending; resume_plan runs it again). The LLM can edit the steps not yet done while it runs or is
/// paused (<see cref="Edit"/>), guarded by <see cref="Version"/>. set_reflexes on_respawn is the same plan, started by
/// a respawn. Pure state machine: the mod dispatches the steps, reads the signals and cancels the step's task.
/// </summary>
public sealed class CommandPlan
{
    public const int MaxSteps = 20, MaxTotalSteps = 40, MaxStops = 8;
    public const string DefaultName = "run_plan";

    /// <summary>Methods a plan may use: actions with real controls. No dev commands, no control switching, no reads
    /// (a plan doesn't look at their answers) and no nested plans or plan edits.</summary>
    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        "move_to", "explore", "explore_caves", "dig_shaft", "mine", "mine_area", "mine_vein", "chop_tree", "collect",
        "pick_up_items", "place", "plant", "blast", "build_platforms", "build_house", "shelter", "attack", "wait",
        "use_item", "craft", "equip", "unequip", "select_hotbar", "swap_slots", "drop_item", "open_chest", "close_chest",
        "chest_deposit", "chest_withdraw", "loot_chest", "door", "use_bed", "talk_to_npc", "buy", "sell", "nurse_heal",
        "set_reflexes", "cancel_task",
    };

    private static readonly HashSet<string> PlanMethods = new(StringComparer.Ordinal)
        { "run_plan", "edit_plan", "cancel_plan", "resume_plan", "get_plan" };

    private readonly List<PlanStepOutcome> _list;
    private PlanSignals _baseline = new();
    private int _cur; // index of the running / next step
    private long _startTick, _endTick, _lastTick;
    private bool _stopAfterCurrent;

    public string Name { get; }
    public IReadOnlyList<StopCondition> Stops { get; private set; }
    public IReadOnlyList<StopCondition> Pauses { get; private set; }
    /// <summary>The set_reflexes on_respawn plan: started by a respawn, restarted by the next one.</summary>
    public bool IsRespawn { get; }

    public PlanState State { get; private set; } = PlanState.Running;
    public string? Reason { get; private set; }
    /// <summary>1 at the start; every accepted edit adds one. edit_plan must name the version it was based on.</summary>
    public int Version { get; private set; } = 1;
    public bool Done => State is PlanState.Succeeded or PlanState.Failed or PlanState.Cancelled;
    public bool Running => State == PlanState.Running;
    public bool Paused => State == PlanState.Paused;
    /// <summary>The current step started a task: nothing is sent until <see cref="TaskEnded"/>.</summary>
    public bool WaitingForTask { get; private set; }
    /// <summary>0-based index of the step running (or about to run); clamped to the last step.</summary>
    public int Current => Math.Clamp(_cur, 0, Math.Max(0, _list.Count - 1));
    public IReadOnlyList<PlanStepOutcome> Outcomes => _list;
    public int Count => _list.Count;
    public string CurrentMethod => _list.Count == 0 ? "" : _list[Current].Method;
    public string? StoppedBy { get; private set; }
    public string? PausedBy { get; private set; }

    public GameTaskStatus Status => State switch
    {
        PlanState.Running => GameTaskStatus.Running,
        PlanState.Paused => GameTaskStatus.Paused,
        PlanState.Succeeded => GameTaskStatus.Succeeded,
        PlanState.Failed => GameTaskStatus.Failed,
        _ => GameTaskStatus.Cancelled,
    };

    public CommandPlan(string? name, IReadOnlyList<PlanStep> steps, IReadOnlyList<StopCondition>? stops = null, bool respawn = false,
        IReadOnlyList<StopCondition>? pauses = null)
    {
        Name = string.IsNullOrWhiteSpace(name) ? (respawn ? "on_respawn" : DefaultName) : name.Trim();
        Stops = stops ?? Array.Empty<StopCondition>();
        Pauses = pauses ?? Array.Empty<StopCondition>();
        IsRespawn = respawn;
        _list = steps.Select(s => Entry(s, 0)).ToList();
        Renumber();
    }

    private static PlanStepOutcome Entry(PlanStep s, long tick) => new() { Method = s.Method, Source = s, AddedTick = tick };

    /// <summary>The refusal for a plan's steps, or null when they are fine.</summary>
    public static string? Validate(IReadOnlyList<PlanStep> steps, string what = "run_plan", bool allowEmpty = false)
    {
        if (steps.Count == 0 && !allowEmpty) return $"{what}: no steps";
        if (steps.Count > MaxSteps) return $"{what}: at most {MaxSteps} steps (got {steps.Count})";
        for (int i = 0; i < steps.Count; i++)
        {
            var m = steps[i].Method;
            if (PlanMethods.Contains(m)) return $"{what}: step {i + 1} is {m}: plans can't be nested or edit themselves";
            if (!Allowed.Contains(m))
                return $"{what}: step {i + 1} {m} is not allowed in a plan (allowed: {string.Join(", ", Allowed.OrderBy(x => x))})";
        }
        return null;
    }

    /// <summary>Parse a JSON array of {method, params?, when?, on_guard_fail?} into steps and <see cref="Validate"/>
    /// them; null with the error. A set_reflexes step may not set on_respawn.</summary>
    public static List<PlanStep>? ParseSteps(JsonElement v, string what, out string? error, bool allowEmpty = false)
    {
        error = null;
        if (v.ValueKind != JsonValueKind.Array) { error = $"{what} must be an array of {{method, params}}"; return null; }
        var steps = new List<PlanStep>();
        foreach (var e in v.EnumerateArray())
        {
            int n = steps.Count + 1;
            string sw = $"{what}: step {n}";
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("method", out var m) || m.ValueKind != JsonValueKind.String
                || string.IsNullOrEmpty(m.GetString()))
            { error = $"{sw} ({Short(e)}) is not {{method, params}}"; return null; }
            string ps = "{}";
            if (e.TryGetProperty("params", out var pv) && pv.ValueKind != JsonValueKind.Null)
            {
                if (pv.ValueKind != JsonValueKind.Object) { error = $"{sw} params must be an object"; return null; }
                if (m.GetString() == "set_reflexes" && pv.TryGetProperty("on_respawn", out _))
                { error = $"{sw}: a step may not set on_respawn"; return null; }
                ps = pv.GetRawText();
            }
            StepGuard? when = null;
            if (e.TryGetProperty("when", out var wv) && wv.ValueKind != JsonValueKind.Null)
                if ((when = StepGuard.Parse(wv, sw, out error)) == null) return null;
            bool skip = false;
            if (e.TryGetProperty("on_guard_fail", out var gf) && gf.ValueKind != JsonValueKind.Null)
            {
                var g = gf.ValueKind == JsonValueKind.String ? gf.GetString() : null;
                if (g is not ("skip" or "pause")) { error = $"{sw}: on_guard_fail must be \"skip\" or \"pause\""; return null; }
                skip = g == "skip";
            }
            steps.Add(new PlanStep(m.GetString()!, ps, when, skip));
        }
        error = Validate(steps, what, allowEmpty);
        return error == null ? steps : null;
    }

    private static string Short(JsonElement e)
    {
        var t = e.GetRawText();
        return t.Length <= 60 ? t : t[..57] + "...";
    }

    /// <summary>Parse stop_on / pause_on strings; null with the error for the first bad one.</summary>
    public static List<StopCondition>? ParseStops(IEnumerable<string> texts, string what, out string? error)
    {
        error = null;
        var list = new List<StopCondition>();
        foreach (var t in texts)
        {
            if (StopCondition.Parse(t, out var why) is not { } c) { error = $"{what}: {why}"; return null; }
            if (!list.Contains(c)) list.Add(c);
        }
        if (list.Count > MaxStops) { error = $"{what}: at most {MaxStops} conditions"; return null; }
        return list;
    }

    /// <summary>Start: the signals now are the baseline the edge-triggered conditions compare with.</summary>
    public void Begin(PlanSignals baseline, long tick)
    {
        _baseline = baseline;
        _startTick = _lastTick = tick;
        foreach (var o in _list) o.AddedTick = tick;
    }

    /// <summary>The step to send now (marked running), or null while a step's task runs, while paused, or when the
    /// plan is over (past the last step it succeeds). A step whose guard fails is skipped or pauses the plan;
    /// <paramref name="guard"/> checks a guard (given the step's age in seconds) and returns why it fails.</summary>
    public PlanStep? Next(long tick, Func<StepGuard, double, string?>? guard = null)
    {
        while (Running && !WaitingForTask)
        {
            if (_stopAfterCurrent)
            {
                Finish(PlanState.Cancelled, $"cancel_plan: stopped after step {_cur}/{_list.Count}", tick);
                return null;
            }
            if (_cur >= _list.Count)
            {
                Finish(PlanState.Succeeded, $"all {_list.Count} steps done", tick);
                return null;
            }
            var o = _list[_cur];
            if (o.Source.When is { } when && guard?.Invoke(when, Secs(tick - o.AddedTick)) is { } why)
            {
                o.Reason = $"guard: {why}";
                if (o.Source.SkipOnGuardFail)
                {
                    o.Status = "skipped";
                    _cur++;
                    continue;
                }
                Pause($"step {o.Step}/{_list.Count} {o.Method} guard failed: {why}", tick);
                return null;
            }
            o.Status = "running";
            o.Reason = null;
            o.StartTick = tick;
            return o.Source;
        }
        return null;
    }

    /// <summary>The step just sent was an instant command: done.</summary>
    public void Instant(object? result, long tick)
    {
        if (RunningEntry() is not { } o) return;
        o.Kind = "instant";
        o.Status = "done";
        o.Result = result;
        o.Seconds = Secs(tick - o.StartTick);
        _cur++;
    }

    /// <summary>The step just sent started a task: wait for <see cref="TaskEnded"/>.</summary>
    public void StartedTask(long tick)
    {
        if (RunningEntry() is not { } o) return;
        o.Kind = "task";
        WaitingForTask = true;
    }

    /// <summary>The step just sent was refused (bad params, missing item, …): the plan fails there.</summary>
    public void Refused(string code, string message, long tick)
    {
        if (RunningEntry() is not { } o) return;
        o.Kind ??= "instant";
        o.Status = "failed";
        o.Reason = $"{code}: {message}";
        o.Seconds = Secs(tick - o.StartTick);
        Finish(PlanState.Failed, $"step {o.Step}/{_list.Count} {o.Method} refused: {code}: {message}", tick);
    }

    /// <summary>The task the current step started ended. Succeeded: on to the next step; anything else fails the plan.</summary>
    public void TaskEnded(GameTaskStatus status, string? reason, object? result, long tick)
    {
        if (!WaitingForTask) return;
        WaitingForTask = false;
        if (RunningEntry() is not { } o) return;
        o.Seconds = Secs(tick - o.StartTick);
        o.Reason = reason;
        o.Result = result;
        if (status == GameTaskStatus.Succeeded)
        {
            o.Status = "done";
            _cur++;
            return;
        }
        o.Status = "failed";
        string what = status == GameTaskStatus.Cancelled ? "was cancelled" : "failed";
        Finish(PlanState.Failed, $"step {o.Step}/{_list.Count} {o.Method} {what}: {reason ?? "no reason"}", tick);
    }

    /// <summary>The first stop_on (Pause false) or pause_on (Pause true) condition that holds now, or null.</summary>
    public (string Reason, string Kind, bool Pause)? CheckConditions(PlanSignals now)
    {
        if (!Running) return null;
        foreach (var c in Stops)
            if (c.Check(now, _baseline) is { } why) return (why, c.Kind, false);
        foreach (var c in Pauses)
            if (c.Check(now, _baseline) is { } why) return (why, c.Kind, true);
        return null;
    }

    /// <summary>Pause: the running step goes back to pending (resume_plan runs it again from its start).</summary>
    public void Pause(string reason, long tick)
    {
        if (!Running) return;
        if (RunningEntry() is { } o)
        {
            o.Status = "pending";
            o.Kind = null;
            o.Reason = $"paused: {reason}";
            o.Seconds = null;
        }
        WaitingForTask = false;
        State = PlanState.Paused;
        PausedBy = reason;
        Reason = $"paused: {reason}";
        _endTick = tick;
    }

    /// <summary>resume_plan: run again from the paused step, with a new baseline for the edge-triggered conditions.</summary>
    public bool Resume(PlanSignals baseline, long tick)
    {
        if (!Paused) return false;
        State = PlanState.Running;
        Reason = null;
        PausedBy = null;
        _baseline = baseline;
        _lastTick = tick;
        return true;
    }

    /// <summary>cancel_plan after the current step: the step's task finishes, then the plan ends (cancelled). True
    /// when the plan ended at once (no step running).</summary>
    public bool CancelAfterCurrent(long tick)
    {
        if (Done) return true;
        if (WaitingForTask && Running)
        {
            _stopAfterCurrent = true;
            return false;
        }
        Stop("cancel_plan", tick);
        return true;
    }

    /// <summary>Stop the plan (a stop condition, a new task call, cancel_plan, the user taking control, a death): the
    /// running step is marked stopped, the rest not_run. Status cancelled unless given.</summary>
    public void Stop(string reason, long tick, PlanState state = PlanState.Cancelled)
    {
        if (Done) return;
        if (RunningEntry() is { } o)
        {
            o.Status = "stopped";
            o.Reason ??= reason;
            o.Seconds = Secs(tick - o.StartTick);
        }
        WaitingForTask = false;
        Finish(state, reason, tick);
    }

    /// <summary>Record the stop condition that stopped the plan (shown as stoppedBy).</summary>
    public void MarkStoppedBy(string condition) => StoppedBy = condition;

    /// <summary>
    /// edit_plan: change the steps not yet done. Positions refer to the plan at <see cref="PlanEdit.IfVersion"/>:
    /// <c>remove</c> drops steps, <c>replace_from k</c> replaces step k and everything after it with <c>steps</c>,
    /// <c>insert_at k</c> puts <c>steps</c> before step k (k = count + 1: at the end), <c>append</c> adds at the end,
    /// <c>stop_on</c> / <c>pause_on</c> replace the conditions. Returns the error, or null. <paramref name="currentDropped"/>
    /// is true when the running step was removed or replaced (the mod cancels its task; the plan goes on with whatever
    /// now stands at that position).
    /// </summary>
    public string? Edit(PlanEdit e, long tick, out bool currentDropped)
    {
        currentDropped = false;
        if (Done) return "the plan has ended";
        if (e.IfVersion != Version) return $"version_conflict: the plan is at version {Version}, the edit was based on version {e.IfVersion}";
        int n = _list.Count, first = _cur + 1; // 1-based first editable position (the current step)
        if (e.ReplaceFrom != null && e.InsertAt != null) return "give replace_from or insert_at, not both";
        if ((e.ReplaceFrom != null || e.InsertAt != null) != (e.Steps != null))
            return e.Steps != null ? "steps needs replace_from or insert_at (or use append)" : "replace_from / insert_at need steps";
        bool running = WaitingForTask;
        if (e.ReplaceFrom is { } rf && (rf < first || rf > n))
            return $"replace_from {rf} is outside {first}..{n} (steps before {first} are done)";
        int minInsert = running ? first + 1 : first; // can't insert before a step that is already running
        if (e.InsertAt is { } ia && (ia < minInsert || ia > n + 1))
            return $"insert_at {ia} is outside {minInsert}..{n + 1}" + (running ? $" (step {first} is running: replace it or insert after it)" : "");
        var remove = new HashSet<int>(e.Remove ?? Array.Empty<int>());
        foreach (var r in remove)
            if (r < first || r > n) return $"remove {r} is outside {first}..{n} (steps before {first} are done)";
        foreach (var (list, what) in new[] { (e.Steps, "steps"), (e.Append, "append") })
            if (list != null && Validate(list, $"edit_plan {what}", allowEmpty: true) is { } bad) return bad;

        var added = e.Steps ?? Array.Empty<PlanStep>();
        var next = _list.Take(_cur).ToList();
        for (int pos = first; pos <= n; pos++)
        {
            if (e.InsertAt == pos || e.ReplaceFrom == pos) next.AddRange(added.Select(s => Entry(s, tick)));
            if (e.ReplaceFrom is { } from && pos >= from) continue;
            if (remove.Contains(pos)) continue;
            next.Add(_list[pos - 1]);
        }
        if (e.InsertAt == n + 1) next.AddRange(added.Select(s => Entry(s, tick)));
        if (e.Append != null) next.AddRange(e.Append.Select(s => Entry(s, tick)));
        int pending = next.Count - _cur;
        if (pending > MaxSteps) return $"the edit leaves {pending} steps to run (at most {MaxSteps})";
        if (next.Count > MaxTotalSteps) return $"the edit makes {next.Count} steps in all (at most {MaxTotalSteps})";

        var currentEntry = _cur < n ? _list[_cur] : null;
        currentDropped = running && currentEntry != null && !next.Contains(currentEntry);
        if (currentDropped) WaitingForTask = false;
        _list.Clear();
        _list.AddRange(next);
        Renumber();
        if (e.StopOn != null) Stops = e.StopOn;
        if (e.PauseOn != null) Pauses = e.PauseOn;
        Version++;
        return null;
    }

    /// <summary>Progress line: "step 2/6: move_to (walking: 30 tiles remaining)"; a named plan is prefixed with its name.</summary>
    public string Progress(string? taskProgress)
    {
        string head = Name == DefaultName ? "" : $"{Name}: ";
        int done = _list.Count(o => o.Status == "done");
        if (Done) return $"{head}{done}/{_list.Count} steps done";
        if (_list.Count == 0) return $"{head}no steps";
        if (Paused) return $"{head}PAUSED at step {Current + 1}/{_list.Count}: {CurrentMethod} ({PausedBy})";
        string tail = WaitingForTask && !string.IsNullOrEmpty(taskProgress) ? $" ({taskProgress})" : "";
        return $"{head}step {Current + 1}/{_list.Count}: {CurrentMethod}{tail}" + (_stopAfterCurrent ? " [cancel_plan: last step]" : "");
    }

    /// <summary>The plan view (get_plan, and the report's result): every step's outcome and what stopped it.
    /// <paramref name="brief"/> shortens step results (the mod drops long ones).</summary>
    public PlanView View(Func<object?, object?>? brief = null) => new(Name, Version, State, Math.Min(_cur + 1, _list.Count), _list.Count,
        _list.Count(o => o.Status == "done"),
        _list.Select(o => new PlanStepView(o.Step, o.Method, o.Status, o.Kind, o.Reason, brief != null ? brief(o.Result) : o.Result, o.Seconds,
            o.Source.When, o.Source.When != null ? (o.Source.SkipOnGuardFail ? "skip" : "pause") : null)).ToList(),
        Stops.Select(s => s.ToString()).ToList(), Pauses.Select(s => s.ToString()).ToList(), StoppedBy, PausedBy,
        State == PlanState.Failed ? _list.FirstOrDefault(o => o.Status == "failed")?.Step : null,
        Secs((Done || Paused ? _endTick : _lastTick) - _startTick), IsRespawn ? true : null);

    /// <summary>The tick of the latest observation, for the running plan's elapsed time.</summary>
    public void Observe(long tick) => _lastTick = tick;

    private PlanStepOutcome? RunningEntry() => _cur < _list.Count && _list[_cur].Status == "running" ? _list[_cur] : null;

    private void Renumber()
    {
        for (int i = 0; i < _list.Count; i++) _list[i].Step = i + 1;
    }

    private void Finish(PlanState state, string reason, long tick)
    {
        State = state;
        Reason = reason;
        _endTick = tick;
        foreach (var o in _list)
            if (o.Status == "pending") o.Status = "not_run";
    }

    private static double Secs(long ticks) => Math.Round(Math.Max(0, ticks) / 60.0, 1);
}

public sealed record PlanStepView(int Step, string Method, string Status, string? Kind, string? Reason, object? Result, double? Seconds,
    StepGuard? When, string? OnGuardFail);

/// <summary>get_plan / run_plan's report.result. <c>current</c> is 1-based.</summary>
public sealed record PlanView(string Name, int Version, PlanState State, int Current, int Total, int Done, IReadOnlyList<PlanStepView> Steps,
    IReadOnlyList<string> StopOn, IReadOnlyList<string> PauseOn, string? StoppedBy, string? PausedBy, int? FailedStep, double Seconds,
    bool? OnRespawn);

/// <summary>Edge detector for the respawn plan: true on the first alive tick after being dead.</summary>
public sealed class RespawnWatch
{
    private bool _wasDead;

    public bool Tick(bool dead)
    {
        if (dead) { _wasDead = true; return false; }
        if (!_wasDead) return false;
        _wasDead = false;
        return true;
    }
}
