using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>
/// Stops the surfacing ping-pong (pure): the surfacing reflex pauses a task, hands back without having got the body to
/// a stand in air (its hold limits ran out with the head still under) or the task takes the body straight back under,
/// and surfacing starts again, for ever. Seen in play (fixture wedge_pocket_real): in a flooded pocket every task was
/// paused on "surfacing for air" for 60-130 s, resumed and sank again (306 s of surfacing in 10 min) while the LLM only
/// saw a task "running". A surfacing start counts as a failed cycle when the one before ended without the head out
/// on a stand, or less than <see cref="QuickTicks"/> before, while the same task runs within <see cref="Radius"/>
/// tiles of where the series began; at <see cref="MaxCycles"/> the task is stopped with a "stuck in water" reason so
/// the caller can pick another way. A clean surfacing (head out, standing) followed by a dive that takes its time
/// (mining on a lake floor, crossing a flooded tunnel) never counts; another task or another spot starts over.
/// </summary>
public sealed class SurfaceLoopGuard
{
    /// <summary>Failed surfacing cycles at one spot for one task before it is stopped.</summary>
    public const int MaxCycles = 3;

    /// <summary>Chebyshev tiles from the series' first start that still count as "the same spot".</summary>
    public const int Radius = 4;

    /// <summary>Surfacing again this soon (game ticks) after a hand-back counts as a failed cycle (the task went
    /// straight back under).</summary>
    public const int QuickTicks = 5 * 60;

    /// <summary>A series older than this (game ticks from its first start) is forgotten.</summary>
    public const int WindowTicks = 5 * 60 * 60;

    private object? _task;
    private TilePoint _at;
    private long _since, _endTick = long.MinValue;
    private bool _endClean = true;

    /// <summary>Failed cycles in the current series.</summary>
    public int Cycles { get; private set; }

    /// <summary>Where the current series started.</summary>
    public TilePoint At => _at;

    /// <summary>Surfacing handed back; <paramref name="clean"/>: with the head out and the body standing.</summary>
    public void OnSurfaceEnd(bool clean, long tick)
    {
        _endClean = clean;
        _endTick = tick;
    }

    /// <summary>Surfacing started with <paramref name="task"/> paused (null: no task, never stopped) and the body at
    /// <paramref name="body"/>. True when the task should be stopped (<see cref="MaxCycles"/> failed cycles); the guard
    /// then starts over.</summary>
    public bool OnSurfaceStart(object? task, TilePoint body, long tick)
    {
        bool failed = _endTick != long.MinValue && (!_endClean || tick - _endTick <= QuickTicks);
        _endTick = long.MinValue;
        if (task == null)
        {
            Reset();
            return false;
        }
        bool same = ReferenceEquals(task, _task) && tick - _since <= WindowTicks
                    && Math.Max(Math.Abs(body.X - _at.X), Math.Abs(body.Y - _at.Y)) <= Radius;
        if (!same)
        {
            _task = task;
            _at = body;
            _since = tick;
            Cycles = 0;
            return false; // the first surfacing for this task here: nothing failed yet
        }
        if (!failed || ++Cycles < MaxCycles) return false;
        Reset();
        return true;
    }

    public void Reset()
    {
        _task = null;
        Cycles = 0;
        _endTick = long.MinValue;
        _endClean = true;
    }

    /// <summary>The task's failure reason (LLM-facing).</summary>
    public static string Reason(string task, TilePoint at, int breath, int breathMax) =>
        $"stuck in water at ({at.X},{at.Y}): surfacing for air paused {task} {MaxCycles + 1} times here without getting it " +
        $"out of the water for good (breath {breath}/{breathMax}); get out of the water first (move_to a dry stand above or " +
        "beside it, place a platform or block at the surface to stand on, or dig a way out), or pick a route that stays dry";
}
