using LlmPlayer.Control;
using LlmPlayer.Inventory;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>dig_shaft's result: where the shaft is (for the LLM's own notes) and what lining it got.</summary>
public sealed record DigShaftResult(int X, int Top, int Bottom, int RopeColumn, int? RopeTop, int? RopeBottom, int RopesPlaced,
    int PlatformsPlaced, int Dug, int TorchesPlaced, int Segments, bool Reached, string? StoppedBecause, string Note);

/// <summary>
/// A main shaft (a hellevator), the way players build one: straight down from a chosen spot, 2 wide, lined with rope all
/// the way so it is climbed both ways, a platform stop every N rows if asked, torches on the way, stopping above the
/// Underworld (<see cref="DefaultAboveUnderworld"/> rows above it unless told otherwise). Afterwards move_to into or
/// along the shaft rides the rope (the pathfinder's Climb step; long rides in one go: <see cref="RopeExpress"/>).
/// <list type="bullet">
/// <item>Digging is explore down's (<see cref="ExploreTask"/>: liquid checks and sidesteps, walling water off,
/// rope descents through caves, torches), with walking legs kept in the shaft's own column and no torch in the rope's
/// column; between dig chunks this task lines the shaft (<see cref="ShaftLining"/>: rope rows from 3 above the start
/// down to the feet, platforms placed from below, real placement with vanilla reach).</item>
/// <item>Extending a shaft: stand at its bottom (move_to there rides the rope) and call it again without x; the rope
/// goes on from the existing one in the same column.</item>
/// <item>Full inventory (<see cref="IFullInventoryPolicy"/>): set_reflexes trash_when_full keeps a slot free as for
/// every task; with <c>ignore_junk</c> (default on) the shaft's own Dirt/Mud/Sand/Silt/Ash/Stone/Cobweb… that doesn't fit
/// is left lying without a note; a valuable drop (ore, gems, …) that still doesn't fit pauses the shaft (the rope is
/// finished down to the feet first) with the cheapest stacks in the reason: the LLM frees a slot and calls it again.</item>
/// <item>Fair: nothing is remembered; the result reports x / top / bottom for the LLM's notes.</item>
/// </list>
/// </summary>
public sealed class DigShaftTask : IGameTask<GameCtx>, IFullInventoryPolicy
{
    public bool IgnoreJunk { get; }
    public bool PauseWhenFull => true;
    public string TaskName => "dig_shaft";

    public const int DefaultAboveUnderworld = 20, MaxLiningFailures = 12;

    private readonly int? _x, _y;
    private readonly int? _toY;
    private readonly bool _rope, _torches;
    private readonly int _platformsEvery;

    private MoveToTask? _walk;
    private ExploreTask? _explore;
    private ShaftLining? _lining;
    private IGameTask<GameCtx>? _work;
    private LiningJob _job;
    private int _targetY, _ropesPlaced, _platformsPlaced, _dug, _torchesPlaced, _liningFailures, _explores;
    private TilePoint? _start;
    private string? _stopped;
    private bool _reached, _finishing;

    public string Name => "dig_shaft";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }

    public DigShaftTask(int? x, int? y, int? toY, bool rope, int platformsEvery, bool torches, bool ignoreJunk = true)
    {
        IgnoreJunk = ignoreJunk;
        _x = x;
        _y = y;
        _toY = toY;
        _rope = rope;
        _platformsEvery = platformsEvery;
        _torches = torches;
    }

    public object? Result
    {
        get
        {
            if (_start is not { } s || _lining is not { } l) return null;
            var p = Main.LocalPlayer;
            var grid = new GameTileGrid(p);
            var here = Here(p, grid);
            int rb = l.RopeBottom(grid);
            int bottom = Math.Max(s.Y, here.Y);
            return new DigShaftResult(s.X, s.Y, bottom, l.Col, _rope && rb >= l.Top ? l.Top : null, _rope && rb >= l.Top ? rb : null,
                _ropesPlaced, _platformsPlaced, _dug + ExploreUsed().Dug, _torchesPlaced + ExploreUsed().Torches, l.Segments, _reached, _stopped,
                $"note it: shaft at x={s.X} from y={s.Y} to y={bottom}" + (_rope ? $", rope in column {l.Col}" : "")
                + $"; move_to ({s.X},{s.Y}) / ({l.Col},{bottom}) rides it"
                + (DarkTorches > 0 ? $"; {DarkTorches} torch(es) placed although torches:false: the tiles ahead were too dark to dig" : ""));
        }
    }

    private (int Dug, int Torches) ExploreUsed() => _explore?.Result is ExploreResult r ? (r.Dug, r.TorchesPlaced) : (0, 0);

    /// <summary>With torches off: torches the digging placed anyway because the next tiles were too dark to see.</summary>
    private int _darkTorches;
    private int DarkTorches => _darkTorches + (_explore?.Result is ExploreResult { DarkTorches: int n } ? n : 0);

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        var here = Here(p, ctx.Grid);
        if (_walk != null) return TickWalk(ctx, here);
        if (_start == null)
        {
            if (_x is int x && x != here.X)
            {
                var goal = new TilePoint(x, _y ?? StandIn(ctx.Grid, x, here.Y) ?? here.Y);
                _walk = new MoveToTask(goal, allowDig: true, tolerance: 0, name: "dig_shaft");
                Progress = $"walking to the shaft's top at {goal}";
                return GameTaskStatus.Running;
            }
            if (p.velocity.Y != 0f) return Hold();
            _start = here;
            _targetY = _toY ?? Main.UnderworldLayer - DefaultAboveUnderworld;
            if (_targetY <= here.Y + 2) return Fail($"to_y {_targetY} is not below the start {here}");
            // The rope column: one of the body's two columns that already holds a rope (an older shaft's: seen in play,
            // a second rope went into the column beside it), else the left one.
            _lining = new ShaftLining(RopeLookup.Column(ctx.Grid, here, here.X), here.Y, _rope, _platformsEvery);
            if (_rope && HeldItemLease.RopeSlot(p) < 0) return Fail("no rope in the inventory (Rope / Vine / Silk / Web Rope); dig_shaft with rope:false digs without it");
        }

        if (_work != null)
        {
            TickWork(ctx, here);
            return GameTaskStatus.Running;
        }
        if (_finishing) return Finish(ctx, here);
        // A valuable drop doesn't fit (InventorySpace): stop digging, finish the rope to here, report (the LLM decides).
        if (InventorySpace.PauseReason is { } full && p.velocity.Y == 0f)
        {
            if (_explore != null)
            {
                _explore.OnCancel(ctx);
                var (d, t) = ExploreUsed();
                _darkTorches = DarkTorches;
                _dug += d;
                _torchesPlaced += t;
                _explore = null;
                ControlState.Pending = default;
            }
            _stopped = full;
            return Finish(ctx, here);
        }
        if (_explore == null)
        {
            // The top first (rope rows above the start, from the surface), then dig.
            if (here.Y <= _start!.Value.Y && Line(ctx, here)) return GameTaskStatus.Running;
            if (here.Y >= _targetY - 1) return Finish(ctx, here);
            int rows = Math.Clamp(_targetY - here.Y, 1, 500);
            _explores++;
            _explore = new ExploreTask(ExploreDirection.Down, rows, allowDig: true, torches: _torches)
            {
                Between = (c, h) => Line(c, h),
                Lateral = 0,
                NoTorchColumn = _rope ? _lining!.Col : null,
            };
        }
        var st = _explore.Tick(ctx);
        Progress = $"shaft at x={_start!.Value.X}: {here.Y - _start.Value.Y} rows down (to y={_targetY}); {_explore.Progress}";
        if (st == GameTaskStatus.Running) return st;
        var (dug, torches) = ExploreUsed();
        _darkTorches = DarkTorches;
        _dug += dug;
        _torchesPlaced += torches;
        string? why = _explore.Reason;
        _explore = null;
        ControlState.Pending = default;
        if (st == GameTaskStatus.Succeeded && here.Y < _targetY - 1 && _explores < 12) return GameTaskStatus.Running;
        if (st != GameTaskStatus.Succeeded) _stopped = why;
        return Finish(ctx, here);
    }

    /// <summary>Line the rest (rope down to the floor) from where the digging stopped, then report.</summary>
    private GameTaskStatus Finish(GameCtx ctx, TilePoint here)
    {
        _finishing = true;
        if (Line(ctx, here)) return GameTaskStatus.Running;
        _reached = here.Y >= _targetY - 1;
        StopPlacing(ctx.Player);
        if (_stopped != null && InventorySpace.PauseReason == _stopped)
            return Fail($"paused at {here}, {here.Y - _start!.Value.Y} rows down: {_stopped}");
        if (_reached || _stopped == null)
        {
            Reason = null;
            return GameTaskStatus.Succeeded;
        }
        return Fail($"stopped at {here}, {here.Y - _start!.Value.Y} rows down: {_stopped}");
    }

    private GameTaskStatus Hold()
    {
        ControlState.Pending = default;
        return GameTaskStatus.Running;
    }

    private GameTaskStatus TickWalk(GameCtx ctx, TilePoint here)
    {
        var st = _walk!.Tick(ctx);
        Progress = _walk.Progress;
        if (st == GameTaskStatus.Running) return st;
        string? why = _walk.Reason;
        _walk = null;
        ControlState.Pending = default;
        if (st != GameTaskStatus.Succeeded) return Fail($"couldn't walk to the shaft's top: {why}");
        if (_x is int x && here.X != x) return Fail($"couldn't stand at column {x} (at {here})");
        return GameTaskStatus.Running;
    }

    /// <summary>The topmost known stand in column x within 40 rows of row y0 (the surface spot to start from).</summary>
    private static int? StandIn(ITileGrid g, int x, int y0)
    {
        for (int y = y0 - 40; y <= y0 + 40; y++)
            if (Pathfinder.CanStand(g, new TilePoint(x, y))) return y;
        return null;
    }

    /// <summary>One lining step (true = busy): place the next rope / platform, or clear a torch out of the rope's column.</summary>
    private bool Line(GameCtx ctx, TilePoint here)
    {
        if (_work != null) return TickWork(ctx, here) == null;
        var p = ctx.Player;
        if (_lining == null || p.velocity.Y != 0f || Math.Abs(p.velocity.X) > 0.5f || _liningFailures >= MaxLiningFailures)
        {
            StopPlacing(p);
            return false;
        }
        int ropeSlot = HeldItemLease.RopeSlot(p), platSlot = PlatformSlot(p);
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        if (_placeAt is { } at)
        {
            // Placing directly (the item's own use time, ~6 ropes a second; a PlaceTask per tile took ~0.6 s each).
            var t = ctx.Grid.Get(at);
            bool done = _job.Kind == LiningKind.Rope ? t.Rope : t.Kind == TileKind.Platform;
            if (done)
            {
                if (_job.Kind == LiningKind.Rope) _ropesPlaced++;
                else _platformsPlaced++;
                _placeAt = null;
                // Let go for a tick: a fresh press for the next one (whether or not the item auto-reuses).
                ControlState.Pending = default;
                return true;
            }
            else if (++_placeTicks > PlaceTicks)
            {
                _lining.Refused(at);
                _liningFailures++;
                _placeAt = null;
            }
            else return Press(p, _job.Kind == LiningKind.Rope ? ropeSlot : platSlot, at);
        }
        var ropeReach = ToolReach.Of(p, ropeSlot);
        var platReach = ToolReach.Of(p, platSlot);
        var pick = HeldItemLease.BestPickaxe(p);
        var job = _lining.Next(ctx.Grid, here,
            t => ropeReach is { } r && Reach.FromKinematics(k, t, r),
            t => platReach is { } r && Reach.FromKinematics(k, t, r));
        if (job is not { } j || (j.Kind == LiningKind.Rope && ropeSlot < 0) || (j.Kind == LiningKind.Platform && platSlot < 0)
            || (j.Kind == LiningKind.Clear && pick < 0))
        {
            StopPlacing(p);
            return false;
        }
        _job = j;
        Progress = $"lining the shaft: {(j.Kind == LiningKind.Clear ? "clearing" : "placing a " + j.Kind.ToString().ToLowerInvariant() + " at")} {j.At}";
        if (j.Kind == LiningKind.Clear)
        {
            StopPlacing(p);
            _work = new MineTask(new List<TilePoint> { j.At }, name: "dig_shaft");
            return TickWork(ctx, here) == null;
        }
        _placeAt = j.At;
        _placeTicks = 0;
        return Press(p, j.Kind == LiningKind.Rope ? ropeSlot : platSlot, j.At);
    }

    public const int PlaceTicks = 90;
    private TilePoint? _placeAt;
    private int _placeTicks;
    private readonly HeldItemLease _lease = new();

    /// <summary>Hold the item and use it at the cell, standing still.</summary>
    private bool Press(Player p, int slot, TilePoint at)
    {
        var intent = default(ControlIntent);
        intent.CursorTile = at;
        intent.UseItem = _lease.HoldNow(p, slot); // the slot is a fresh scan every tick
        ControlState.Pending = intent;
        return true;
    }

    private void StopPlacing(Player p)
    {
        _placeAt = null;
        if (_lease.Active) _lease.Restore(p);
    }

    /// <summary>Tick the lining sub-task; null while it runs.</summary>
    private GameTaskStatus? TickWork(GameCtx ctx, TilePoint here)
    {
        var st = _work!.Tick(ctx);
        if (st == GameTaskStatus.Running) return null;
        _work = null;
        ControlState.Pending = default;
        if (st == GameTaskStatus.Succeeded)
        {
            if (_job.Kind == LiningKind.Rope) _ropesPlaced++;
            else if (_job.Kind == LiningKind.Platform) _platformsPlaced++;
        }
        else
        {
            _lining!.Refused(_job.At);
            _liningFailures++;
        }
        return st;
    }

    private static TilePoint Here(Player p, ITileGrid g) =>
        NavMath.StandingTile(NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height), g);

    private static int PlatformSlot(Player p)
    {
        for (int i = 0; i < 58; i++)
            if (HeldItemLease.IsPlatform(p.inventory[i])) return i;
        return -1;
    }

    public void OnCancel(GameCtx ctx)
    {
        StopPlacing(ctx.Player);
        _walk?.OnCancel(ctx);
        _explore?.OnCancel(ctx);
        _work?.OnCancel(ctx);
        ControlState.Pending = default;
    }

    private GameTaskStatus Fail(string why)
    {
        StopPlacing(Main.LocalPlayer);
        Reason = why;
        ControlState.Pending = default;
        return GameTaskStatus.Failed;
    }
}
