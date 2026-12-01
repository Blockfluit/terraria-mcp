namespace LlmPlayer.Core.Grid;

/// <summary>
/// Test instances only (dev_setup <c>sync_jobs</c>): the game thread waits for a background search (path plans, cave
/// surveys) instead of polling it next tick. At max time scale (~20 game updates per wall frame) a 50 ms search costs
/// ~60 game ticks of the player holding still, where instance 0 at 60 updates/s loses ~3: walk and explore metrics
/// (full stops, still time, distance per minute) measured in a fast instance were dominated by that. Off by default;
/// never set in instance 0 (dev_setup refuses there).
/// </summary>
public static class BackgroundWait
{
    /// <summary>Longest wait per poll (a runaway search can't freeze the instance).</summary>
    public const int MaxWaitMs = 2000;

    public static volatile bool Enabled;

    /// <summary>Is the task done (after waiting for it when <see cref="Enabled"/>)?</summary>
    public static bool Done(Task t)
    {
        if (t.IsCompleted) return true;
        if (!Enabled) return false;
        try { t.Wait(MaxWaitMs); } catch (AggregateException) { /* faulted: the caller reads it */ }
        return t.IsCompleted;
    }
}
