using LlmPlayer.Control;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;

namespace LlmPlayer.Tasks;

/// <summary>
/// A task on a tile the player has seen before but can't see now (<see cref="SeenTiles.Remembered"/>): walk until the
/// tile is in sight (or, with <c>near</c>, until the walk arrives beside it), then build the real task, which checks the
/// tile as it is now and refuses or runs as usual. Used by mine, loot_chest / open_chest and use_item with a target,
/// so a plan needs no move_to in front of them. The task keeps the command's name (auto-defend phases, plan steps
/// and metrics go by name) and hands the inner task's progress, reason and result through.
/// </summary>
public sealed class SightFirstTask : IGameTask<GameCtx>, IUninterruptibleTask
{
    /// <summary>The walk stops this close to the tile when it never comes into sight (dark, behind rock).</summary>
    public const int NearTolerance = 2;

    private readonly TilePoint _target;
    private readonly Func<IGameTask<GameCtx>> _make;
    private readonly bool _near;
    private MoveToTask? _move;
    private IGameTask<GameCtx>? _inner;

    public string Name { get; }
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result => _inner?.Result;
    public bool Uninterruptible => _inner is IUninterruptibleTask { Uninterruptible: true };

    /// <summary>True once the tile came into sight and the real task took over.</summary>
    public bool Acting => _inner != null;

    /// <param name="make">Builds the real task once the tile is in sight; a <see cref="CommandError"/> it throws (the
    /// command's own validation) fails the task with that reason.</param>
    /// <param name="near">Keep walking until beside the tile even when it is already in sight (use_item: tools and
    /// buckets need it in reach).</param>
    public SightFirstTask(string name, TilePoint target, Func<IGameTask<GameCtx>> make, bool near = false)
    {
        Name = name;
        _target = target;
        _make = make;
        _near = near;
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        if (_inner != null)
        {
            var s = _inner.Tick(ctx);
            Progress = _inner.Progress;
            Reason = _inner.Reason;
            return s;
        }
        bool visible = Visibility.IsTileVisible(_target.X, _target.Y);
        if (visible && !_near) return Begin(ctx);
        _move ??= new MoveToTask(_target, tolerance: NearTolerance, name: Name);
        var ws = _move.Tick(ctx);
        Progress = $"walking within sight of {_target} (seen before, not in view)" + (_move.Progress is { } mp ? $": {mp}" : "");
        if (ws == GameTaskStatus.Running) return GameTaskStatus.Running;
        string? why = _move.Reason;
        _move = null;
        ControlState.Pending = default;
        if (Visibility.IsTileVisible(_target.X, _target.Y)) return Begin(ctx);
        Reason = ws == GameTaskStatus.Succeeded
            ? $"walked up to {_target} but it is still not visible (dark: place a torch there, or it is behind rock)"
            : $"couldn't get within sight of {_target} (seen before, not in view now): {why}";
        return GameTaskStatus.Failed;
    }

    private GameTaskStatus Begin(GameCtx ctx)
    {
        _move?.OnCancel(ctx);
        _move = null;
        ControlState.Pending = default;
        try
        {
            _inner = _make();
        }
        catch (CommandError e)
        {
            Reason = $"{e.Code}: {e.Message} (checked once {_target} came into sight)";
            return GameTaskStatus.Failed;
        }
        Progress = _inner.Progress;
        return GameTaskStatus.Running;
    }

    public void OnCancel(GameCtx ctx)
    {
        _move?.OnCancel(ctx);
        _move = null;
        _inner?.OnCancel(ctx);
        ControlState.Pending = default;
    }
}
