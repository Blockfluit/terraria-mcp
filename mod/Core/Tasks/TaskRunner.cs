using System.Text.Json.Serialization;

namespace LlmPlayer.Core.Tasks;

/// <summary>Paused: only a run_plan paused by pause_on or a step guard (resume_plan continues it); no task pauses.</summary>
public enum GameTaskStatus { Running, Succeeded, Failed, Cancelled, Paused }

/// <param name="Result">Optional structured outcome of the task (e.g. talk_to_npc's chat and shop), serialized as
/// <c>result</c> only when set. Reaches the LLM via get_task / wait_for_task and the <c>task_finished</c> event.</param>
public sealed record TaskReport(string Name, GameTaskStatus Status, string? Reason, string? Progress,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Result = null);

public interface IGameTask<TCtx>
{
    string Name { get; }
    GameTaskStatus Tick(TCtx ctx);
    string? Reason { get; }
    string? Progress { get; }
    void OnCancel(TCtx ctx);

    /// <summary>Structured outcome for the report (null for most tasks). Read after every tick and on finish.</summary>
    object? Result => null;
}

/// <summary>Runs at most one task. <c>Finished</c> fires exactly once per started task.</summary>
public sealed class TaskRunner<TCtx>
{
    private IGameTask<TCtx>? _task;

    public TaskReport? LastFinished { get; private set; }
    public bool IsIdle => _task == null;

    /// <summary>The running task object (null when idle), e.g. for reflexes to see what kind of task runs.</summary>
    public IGameTask<TCtx>? CurrentTask => _task;
    public event Action<TaskReport>? Finished;

    /// <summary>Optional: a note appended to every finished task's reason ("reason; note", or just the note), e.g. items
    /// left behind because the inventory was full. Called once per finish; null/empty = nothing to add.</summary>
    public Func<string?>? FinishNote { get; set; }

    /// <summary>Optional: what a running task's progress shows (get_task, get_state, the indicator), given the task's own
    /// progress, e.g. "paused: auto-defend vs Eater of Souls (12 s) | walking: 30 tiles remaining" while a reflex
    /// pauses it. Null/returning the input = the task's own progress. Finished reports always keep the task's own.</summary>
    public Func<string?, string?>? ProgressView { get; set; }

    public TaskReport? Current => _task == null
        ? null
        : new TaskReport(_task.Name, GameTaskStatus.Running, _task.Reason, View(_task.Progress), _task.Result);

    private string? View(string? progress)
    {
        if (ProgressView == null) return progress;
        try { return ProgressView(progress); }
        catch { return progress; }
    }

    public void Start(IGameTask<TCtx> task, TCtx ctx)
    {
        Cancel("replaced", ctx);
        _task = task;
        _deathsAtStart = Deaths;
    }

    /// <summary>The reason every task ends with when the player dies (the respawn plan starts its own tasks after).</summary>
    public const string DiedReason = "player_died";

    /// <summary>Deaths seen so far (<see cref="NoteDeath"/>). A task belongs to the life it was started in.</summary>
    public int Deaths { get; private set; }
    private int _deathsAtStart;

    /// <summary>The player died: the running task (whatever it is, sub-walks included) ends, cancelled with
    /// <see cref="DiedReason"/>.</summary>
    public void NoteDeath(TCtx ctx)
    {
        Deaths++;
        Cancel(DiedReason, ctx);
    }

    /// <summary>
    /// Every tick before the task ticks: a task never runs while the player is dead, nor into a later life (a death
    /// that <see cref="NoteDeath"/> missed, or a task started while dead: seen in game, a place sent while dead walked
    /// the respawned bot back toward its target). Cancels with <see cref="DiedReason"/>; returns whether it did.
    /// </summary>
    public bool EndIfDead(bool dead, TCtx ctx)
    {
        if (_task == null || (!dead && Deaths == _deathsAtStart)) return false;
        Cancel(DiedReason, ctx);
        return true;
    }

    public void Tick(TCtx ctx)
    {
        var task = _task;
        if (task == null) return;

        GameTaskStatus status;
        try
        {
            status = task.Tick(ctx);
        }
        catch (Exception ex)
        {
            Finish(task, GameTaskStatus.Failed, "internal: " + ex.Message);
            return;
        }

        if (status != GameTaskStatus.Running)
            Finish(task, status, task.Reason);
    }

    /// <summary>Cancels the running task; no-op when idle.</summary>
    public void Cancel(string reason, TCtx ctx)
    {
        var task = _task;
        if (task == null) return;
        try { task.OnCancel(ctx); }
        catch { /* a failing cleanup must not block cancellation */ }
        Finish(task, GameTaskStatus.Cancelled, reason);
    }

    private void Finish(IGameTask<TCtx> task, GameTaskStatus status, string? reason)
    {
        _task = null;
        string? note = null;
        try { note = FinishNote?.Invoke(); }
        catch { /* a failing note must not lose the report */ }
        if (!string.IsNullOrEmpty(note)) reason = string.IsNullOrEmpty(reason) ? note : reason + "; " + note;
        var report = new TaskReport(task.Name, status, reason, task.Progress, task.Result);
        LastFinished = report;
        Finished?.Invoke(report);
    }
}
