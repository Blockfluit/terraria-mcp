namespace LlmPlayer.Core.Control;

/// <summary>Where a running plan stands, for <see cref="PlanWake"/>: <paramref name="Plan"/> identifies the plan (its
/// start tick), <paramref name="Finished"/> counts the steps that are over (done, skipped, failed), <paramref name="Pending"/>
/// the steps not started yet (after the running one).</summary>
public readonly record struct PlanMarks(long Plan, int Finished, int Pending);

/// <summary>
/// wait_for_task's <c>wake</c>: when a wait on a RUNNING plan returns early, so the LLM thinks while the plan still runs
/// and appends the next steps (edit_plan append) before the queue runs dry, instead of thinking while the character
/// stands still after the plan ended. Every wait also returns when the task or plan ends or pauses.
/// <list type="bullet">
/// <item><c>task_done</c> (default): only then.</item>
/// <item><c>plan_paused</c>: the same (a plan's pause already ends a wait); named for clarity.</item>
/// <item><c>step_done</c>: also after each finished plan step.</item>
/// <item><c>steps_left:N</c>: also once at most N steps are left to start (steps_left:0 = the last step has started).
/// When that already holds as the wait begins (a second wait without an append), it waits for the next step to finish
/// instead, so calling it again never spins.</item>
/// </list>
/// </summary>
public sealed record PlanWake(string Kind, int N = 0)
{
    public const string TaskDone = "task_done", StepDone = "step_done", StepsLeft = "steps_left", PlanPaused = "plan_paused";
    public const int MaxN = 20;
    public static readonly PlanWake Default = new(TaskDone);

    /// <summary>"task_done" | "plan_paused" | "step_done" | "steps_left:N" (null or "" = task_done); null with the error.</summary>
    public static PlanWake? Parse(string? text, out string? error)
    {
        error = null;
        var s = (text ?? "").Trim().ToLowerInvariant();
        if (s.Length == 0) return Default;
        int colon = s.IndexOf(':');
        string kind = colon < 0 ? s : s[..colon].Trim();
        string? arg = colon < 0 ? null : s[(colon + 1)..].Trim();
        switch (kind)
        {
            case TaskDone or StepDone or PlanPaused:
                if (arg != null) { error = $"wake '{text}': {kind} takes no value"; return null; }
                return new PlanWake(kind);
            case StepsLeft:
                if (!int.TryParse(arg, out int n) || n < 0 || n > MaxN)
                { error = $"wake '{text}': steps_left needs a step count 0..{MaxN}, e.g. steps_left:1"; return null; }
                return new PlanWake(kind, n);
            default:
                error = $"wake '{text}' is unknown (known: task_done, step_done, steps_left:N, plan_paused)";
                return null;
        }
    }

    /// <summary>Why a wait on a running plan should return now (<paramref name="now"/>, compared with the marks when the
    /// wait began), or null to keep waiting. A different plan than at the start counts as a fresh start.</summary>
    public string? Check(PlanMarks now, PlanMarks start)
    {
        bool samePlan = now.Plan == start.Plan;
        int finishedSince = samePlan ? now.Finished - start.Finished : 0;
        switch (Kind)
        {
            case StepDone when finishedSince > 0:
                return $"step_done: {finishedSince} step(s) finished, {now.Pending} left to start";
            case StepsLeft when now.Pending <= N:
                bool heldAtStart = samePlan && start.Pending <= N;
                if (!heldAtStart) return $"steps_left: {now.Pending} step(s) left to start (<= {N})";
                if (finishedSince > 0) return $"steps_left: {now.Pending} step(s) left to start (<= {N}), another step finished";
                return null;
            default:
                return null;
        }
    }

    public override string ToString() => Kind == StepsLeft ? $"{Kind}:{N}" : Kind;
}
