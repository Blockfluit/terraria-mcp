namespace LlmPlayer.Core.Control;

/// <summary>One command of an <see cref="RespawnPlan"/>: a bridge method and its params (raw JSON text).</summary>
public sealed record PlanStep(string Method, string ParamsJson);

/// <summary>
/// set_reflexes <c>on_respawn</c>: commands the LLM chose in advance, run by the mod the moment the player respawns,
/// one after another (a step that starts a task runs until that task ends, then the next one is sent). The LLM is
/// seconds slow; a camped spawn bed kills the bot before its first call lands (instance 0: a Goblin Army at the spawn
/// house killed it on every respawn). The mod only sequences; the plan (where to run, what to build, which weapon) is
/// the LLM's. Pure state machine; the mod dispatches the steps.
/// </summary>
public sealed class RespawnPlan
{
    public const int MaxSteps = 8;

    /// <summary>Methods a plan may use: actions with real controls, no dev commands and no nested plans.</summary>
    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        "set_reflexes", "move_to", "shelter", "attack", "wait", "use_item", "build_platforms", "place", "mine",
        "equip", "select_hotbar", "cancel_task",
    };

    private IReadOnlyList<PlanStep> _steps = Array.Empty<PlanStep>();
    private int _next = -1; // -1 = not running
    private bool _wasDead, _waitingForTask;

    public IReadOnlyList<PlanStep> Steps => _steps;
    public bool Running => _next >= 0;

    /// <summary>The refusal for a plan, or null when it is fine.</summary>
    public static string? Validate(IReadOnlyList<PlanStep> steps)
    {
        if (steps.Count > MaxSteps) return $"on_respawn: at most {MaxSteps} steps";
        foreach (var s in steps)
            if (!Allowed.Contains(s.Method))
                return $"on_respawn: {s.Method} is not allowed (allowed: {string.Join(", ", Allowed.OrderBy(x => x))})";
        return null;
    }

    public void Set(IReadOnlyList<PlanStep> steps)
    {
        _steps = steps;
        _next = -1;
        _waitingForTask = false;
    }

    /// <summary>The user took control or the world changed: drop a plan in progress (the plan itself stays set).</summary>
    public void Abort()
    {
        _next = -1;
        _waitingForTask = false;
    }

    /// <summary>Each tick while the AI drives: the step to send now, or null. <paramref name="taskRunning"/>: a task is
    /// running (the step before started it).</summary>
    public PlanStep? Tick(bool dead, bool taskRunning)
    {
        if (dead)
        {
            _wasDead = true;
            _next = -1;
            return null;
        }
        if (_wasDead)
        {
            _wasDead = false;
            if (_steps.Count > 0) { _next = 0; _waitingForTask = false; }
        }
        if (_next < 0) return null;
        if (_waitingForTask)
        {
            if (taskRunning) return null;
            _waitingForTask = false;
        }
        if (_next >= _steps.Count) { _next = -1; return null; }
        return _steps[_next++];
    }

    /// <summary>What the step just sent did: started a task (the next step waits for it to end) or not.</summary>
    public void Sent(bool startedTask) => _waitingForTask = startedTask;
}
