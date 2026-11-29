using LlmPlayer.Control;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Interact;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>What the altar summon reports in the task's <c>result</c>.</summary>
public sealed record AltarResult(string Summoned, int AltarX, int AltarY, int PowerCellsLeft);

/// <summary>
/// collect {x, y, allow_boss_summon} on a Lihzahrd Altar: walk within vanilla interaction reach of the altar (3x2)
/// and right-click it with a Lihzahrd Power Cell (<see cref="AltarAccess.TrySummon"/>): Golem appears over the altar.
/// Fails with the game's condition (Hardmode, Plantera dead, no Golem alive, a cell) or when the altar can't be reached
/// after <see cref="MaxWalks"/> walks.
/// </summary>
public sealed class LihzahrdAltarTask : IGameTask<GameCtx>
{
    public const int MaxWalks = 3;
    private readonly TilePoint _origin;
    private MoveToTask? _move;
    private int _walks;

    public string Name => "collect";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }

    /// <param name="origin">The altar's top-left tile.</param>
    public LihzahrdAltarTask(TilePoint origin) => _origin = origin;

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (!AltarAccess.IsLihzahrdAltar(_origin.X, _origin.Y)) return Finish(ctx, GameTaskStatus.Failed, $"the Lihzahrd Altar at {_origin} is gone");
        if (AltarAccess.Refusal(p) is { } why) return Finish(ctx, GameTaskStatus.Failed, why);
        if (ClickTile(p) is { } click)
        {
            StopMove(ctx);
            ControlState.Pending = default;
            if (AltarAccess.TrySummon(p, click.X, click.Y) is { } fail) return Finish(ctx, GameTaskStatus.Failed, fail);
            Result = new AltarResult("Golem", _origin.X, _origin.Y, AltarAccess.PowerCells(p));
            Progress = "Golem summoned";
            Reason = "used a Lihzahrd Power Cell on the Lihzahrd Altar: Golem has awoken over the altar (attack target \"boss\": the head first, the body after)";
            return GameTaskStatus.Succeeded;
        }
        if (_move == null)
        {
            if (_walks >= MaxWalks) return Finish(ctx, GameTaskStatus.Failed, $"still out of reach of the Lihzahrd Altar at {_origin} after {_walks} walks");
            _walks++;
            _move = new MoveToTask(new TilePoint(_origin.X + 1, _origin.Y + 1), tolerance: 2, name: Name);
        }
        var s = _move.Tick(ctx);
        Progress = "walking to the Lihzahrd Altar" + (_move.Progress is { } mp ? $": {mp}" : "");
        if (s == GameTaskStatus.Running) return GameTaskStatus.Running;
        var mwhy = _move.Reason;
        _move = null;
        ControlState.Pending = default;
        if (s != GameTaskStatus.Succeeded) return Finish(ctx, GameTaskStatus.Failed, $"couldn't reach the Lihzahrd Altar: {mwhy}");
        return GameTaskStatus.Running;
    }

    /// <summary>An altar tile within interaction reach, or null.</summary>
    private TilePoint? ClickTile(Player p)
    {
        for (int y = _origin.Y; y < _origin.Y + 2; y++)
            for (int x = _origin.X; x < _origin.X + 3; x++)
                if (Main.tile[x, y] is { HasTile: true } t && t.TileType == TileID.LihzahrdAltar && AltarAccess.InReach(p, x, y))
                    return new TilePoint(x, y);
        return null;
    }

    public void OnCancel(GameCtx ctx)
    {
        StopMove(ctx);
        ControlState.Pending = default;
    }

    private void StopMove(GameCtx ctx)
    {
        _move?.OnCancel(ctx);
        _move = null;
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string reason)
    {
        Reason = reason;
        OnCancel(ctx);
        return status;
    }
}
