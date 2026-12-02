using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>
/// Stops the lava ping-pong (pure): the lava climb-out / grapple reflex pulls the body out of a pool, the paused task
/// resumes and walks straight back in, again and again. Seen in play: pick_up_items after coins that fell into a small
/// lava pool, ~8 climb-outs at 59 life each (400 → 102) before the emergency Magic Mirror. Each entry into lava (after
/// at least <see cref="OutTicks"/> out of it) while one task runs counts; the entry after <see cref="MaxClimbOuts"/>
/// climb-outs for the same task within <see cref="WindowTicks"/> and <see cref="Radius"/> tiles stops the task.
/// </summary>
public sealed class LavaLoopGuard
{
    public const int MaxClimbOuts = 2, WindowTicks = 20 * 60, Radius = 6;

    /// <summary>Out of the lava at least this long (ticks) before going in counts as a new entry (a climb bobbing at
    /// the surface is one entry).</summary>
    public const int OutTicks = 60;

    private object? _task;
    private TilePoint _at;
    private long _lastIn = long.MinValue;
    private readonly List<long> _entries = new();

    /// <summary>Where the current series started.</summary>
    public TilePoint At => _at;

    /// <summary>Called every tick the body is in lava (without immunity) with <paramref name="task"/> running. True
    /// when that task should be stopped; the guard then starts over.</summary>
    public bool OnInLava(object? task, TilePoint body, long tick)
    {
        bool entry = _lastIn == long.MinValue || tick - _lastIn > OutTicks;
        _lastIn = tick;
        if (!entry) return false;
        if (task == null || !ReferenceEquals(task, _task) || Math.Max(Math.Abs(body.X - _at.X), Math.Abs(body.Y - _at.Y)) > Radius)
        {
            _task = task;
            _at = body;
            _entries.Clear();
        }
        if (task == null) return false;
        _entries.RemoveAll(t => tick - t > WindowTicks);
        _entries.Add(tick);
        if (_entries.Count <= MaxClimbOuts) return false;
        _task = null;
        _entries.Clear();
        return true;
    }

    /// <summary>The task's failure reason (LLM-facing).</summary>
    public static string Reason(string task, TilePoint at) =>
        $"{task} kept walking into lava at ({at.X},{at.Y}): stopped after {MaxClimbOuts} climb-outs in {WindowTicks / 60} s; " +
        "keep away from that lava (anything lying in it is lost without lava immunity: Obsidian Skin potion or Lava Charm)";
}
