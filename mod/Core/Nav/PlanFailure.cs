namespace LlmPlayer.Core.Nav;

/// <summary>Is a failed plan final, or worth retrying (MoveToTask retries up to 5 times, a pause before each)?</summary>
public static class PlanFailure
{
    /// <summary>A fixed goal inside rock won't improve by retrying. With <paramref name="unreachableFinal"/> (the goal is
    /// at rest: a dropped item lying still) "unreachable" is final too: the planner searched everything it could get to.
    /// Seen in instance 0 (Chlorophyte in the Jungle): ore mine_vein mined through a wall lay in a sealed pocket, and each
    /// pick_up_items stood still through 5 failed plans to it plus 5 to its grab stands ("99% of ticks standing still").</summary>
    public static bool IsFinal(string? reason, bool entityGoal, bool unreachableFinal) =>
        (!entityGoal && reason?.StartsWith("goal_not_standable") == true)
        || (unreachableFinal && reason?.StartsWith("unreachable") == true);
}
