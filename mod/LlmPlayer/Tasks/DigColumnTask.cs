using LlmPlayer.Bridge;
using LlmPlayer.Control;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Nav;
using LlmPlayer.Observe;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>Why dig_column stopped (null: it reached to_y) and what it found there.</summary>
public sealed record ColumnStopReport(string Kind, int X, int Y, string Detail, int? LiquidTiles, bool? LiquidOpenEdge,
    int? LiquidTop, int? LiquidBottom, int? FloorY, string Next);

public sealed record DigColumnResult(int X, int Width, int Top, int Bottom, bool Reached, int RowsDug, int Dug, int TorchesPlaced,
    int BlocksPlaced, int RopesPlaced, int RopeDescents, int BodyMinX, int BodyMaxX, int MaxFallRows, ColumnStopReport? Stopped, string Note);

/// <summary>
/// dig_column: a strictly straight column (a hellevator: docs/playbooks/hellevator.md) at x..x+width-1, mined top-down
/// while the body descends inside it (it walks/falls only within the column, never sidesteps). The decisions are the
/// LLM's: <see cref="ColumnPlanner"/> stops before liquid in or flowing into the column, lava within lava_margin, a
/// cave drop deeper than a safe fall, protected/too hard tiles, darkness without torches, a full inventory; the task
/// then succeeds with <c>stopped</c> {kind, x, y, detail, …, next} and the LLM drains / walls / ropes and calls it again
/// (it resumes from where the body stands).
/// <list type="bullet">
/// <item>Options the LLM decides: <c>wall_liquid</c> (blocks into water/honey side cells instead of stopping),
/// <c>drops: "rope"</c> (a cave drop is descended on a rope hung in the column's left column, <see cref="RopeClimb"/>),
/// <c>rope_bottom</c> (a rope segment hung in the left column over the last N rows, to catch the fall later),
/// <c>torches_every</c> (a torch at least every N rows, besides the ones needed to see what is ahead).</item>
/// <item>Safety: the shaft lid (<see cref="ShaftGuard"/>, as explore down: a hostile about to fall in gets two blocks
/// placed over the head).</item>
/// </list>
/// </summary>
public sealed class DigColumnTask : IGameTask<GameCtx>
{
    private readonly int _x, _w, _toY, _torchesEvery, _ropeBottom, _lavaMargin;
    private readonly int? _fromY;
    private readonly bool _wallLiquid, _ropeDrops;

    private MoveToTask? _walk;
    private IGameTask<GameCtx>? _work;
    private string _workKind = "";
    private TilePoint _workAt;
    private TilePoint? _start;
    private int _dug, _torches, _blocks, _ropes, _ropeDescents, _bodyMin = int.MaxValue, _bodyMax = int.MinValue, _maxFall;
    private int _fallFrom = -1, _lastTorchY = int.MinValue, _lightTries, _workFailures;
    private TilePoint? _lightAt;
    private ColumnStopReport? _stopped;
    private bool _reached;
    private readonly HashSet<TilePoint> _badTorch = new(), _badRope = new();

    public string Name => "dig_column";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }

    public DigColumnTask(int x, int width, int? fromY, int toY, int torchesEvery, bool wallLiquid, bool ropeDrops, int ropeBottom, int lavaMargin)
    {
        _x = x; _w = width; _fromY = fromY; _toY = toY; _torchesEvery = torchesEvery; _wallLiquid = wallLiquid; _ropeDrops = ropeDrops;
        _ropeBottom = ropeBottom; _lavaMargin = lavaMargin;
    }

    public object? Result
    {
        get
        {
            if (_start is not { } s) return null;
            var here = Here(Main.LocalPlayer, new GameTileGrid(Main.LocalPlayer));
            return new DigColumnResult(_x, _w, s.Y, here.Y, _reached, Math.Max(0, here.Y - s.Y), _dug, _torches, _blocks, _ropes, _ropeDescents,
                _bodyMin, _bodyMax, _maxFall, _stopped,
                _reached ? $"note it: column x={_x}..{_x + _w - 1} from y={s.Y} to y={here.Y}" + (_ropes > 0 ? $", rope in x={_x} over the last rows" : "")
                    : $"stopped at y={here.Y} ({_stopped?.Kind ?? "?"}): decide (docs/playbooks/hellevator.md, get_playbook hellevator), then call dig_column again with the same x/width/to_y");
        }
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        var here = Here(p, ctx.Grid);
        if (_walk != null) return TickWalk(ctx, here);
        if (_start == null)
        {
            if (!InColumn(here))
            {
                if (p.velocity.Y != 0f) return Hold();
                int y = _fromY ?? StandIn(ctx.Grid, _x, here.Y) ?? here.Y;
                _walk = new MoveToTask(new TilePoint(_x, y), allowDig: true, tolerance: 0, name: "dig_column");
                Progress = $"walking to the column's top at ({_x},{y})";
                return GameTaskStatus.Running;
            }
            if (p.velocity.Y != 0f) return Hold();
            if (_toY <= here.Y) return Fail($"to_y {_toY} is not below the feet row {here.Y}");
            _start = here;
        }
        // Falls (a dug floor, a cave within a safe fall): the longest one is reported.
        if (p.velocity.Y > 0.5f && _fallFrom < 0) _fallFrom = here.Y;
        else if (p.velocity.Y == 0f && _fallFrom >= 0) { _maxFall = Math.Max(_maxFall, here.Y - _fallFrom); _fallFrom = -1; }
        if (_rope != null) return TickRope(ctx, here);
        if (_work != null) return TickWork(ctx, here);
        if (_lidQueue != null) return TickLid(ctx);

        if (_letGoTicks > 0)
        {
            _letGoTicks--;
            ControlState.Pending = new ControlIntent { Down = true };
            return GameTaskStatus.Running;
        }
        // Falling inside the column: no input, the walls keep it straight.
        if (p.velocity.Y != 0f) return Hold();
        if (!InColumn(here)) return Fail($"the body left the column x={_x}..{_x + _w - 1} (at {here})");
        _bodyMin = Math.Min(_bodyMin, here.X);
        _bodyMax = Math.Max(_bodyMax, here.X + 1);
        Progress = $"column x={_x}: {here.Y - _start.Value.Y} rows down (to y={_toY})";

        if (--_lidCheckIn <= 0) { _lidCheckIn = 10; if (TryLid(ctx, here)) return GameTaskStatus.Running; }
        if (RopeBottomJob(ctx, here)) return GameTaskStatus.Running;
        if (_torchesEvery > 0 && here.Y - _lastTorchY >= _torchesEvery && here.Y > _start.Value.Y + 2 && StartTorch(ctx, here, null))
            return GameTaskStatus.Running;

        int power = HeldItemLease.PickPower(p);
        if (power <= 0) return Fail("no pickaxe");
        var profile = ProfileBuilder.From(p);
        int safeFall = profile.NoFallDamage ? 1000 : profile.SafeFallTiles;
        var spec = new ColumnSpec(_x, _w, _toY, power, safeFall, _lavaMargin, ExploreTask.TorchSlot(p) >= 0, _wallLiquid);
        var step = ColumnPlanner.Next(ctx.Grid, spec, here);
        switch (step.Kind)
        {
            case ColumnStepKind.Done:
                if (RopeBottomJob(ctx, here)) return GameTaskStatus.Running;
                _reached = true;
                return Succeed();
            case ColumnStepKind.Dig when step.Tiles.Count == 0:
                // Hanging on a rope / standing on a platform over the open column: let go downward.
                if (++_letGo > 8) return Stop("dark", new TilePoint(_x, here.Y + 1), "can't get down the open column below", null, null, "move_to the bottom of the open part, then call again");
                _letGoTicks = 30;
                return GameTaskStatus.Running;
            case ColumnStepKind.Dig:
                _letGo = 0;
                if (FreeSlots(p) == 0)
                    return Stop("inventory_full", step.Tiles[0], "the inventory is full: mined blocks would be lost", null, null, "make room (trash / chest_deposit) and call dig_column again");
                _lightTries = 0;
                _work = new MineTask(step.Tiles.ToList(), name: "dig_column", noWalk: true);
                _workKind = "dig";
                _workAt = step.Tiles[0];
                _pendingDig = step.Tiles.Count;
                return GameTaskStatus.Running;
            case ColumnStepKind.Light:
            {
                // Open air under the floor whose bottom is dark: a drop of unknown depth (a rope finds the floor).
                bool darkDrop = step.At!.Value.Y > here.Y + 1
                    && (ctx.Grid.Get(here.X, here.Y + 2).Kind == TileKind.Air || ctx.Grid.Get(here.X + 1, here.Y + 2).Kind == TileKind.Air);
                if (darkDrop && _ropeDrops && TryRopeDown(ctx, here)) return GameTaskStatus.Running;
                bool again = _lightAt == step.At && ++_lightTries > 2;
                _lightAt = step.At;
                if (!again && StartTorch(ctx, here, step.At)) return GameTaskStatus.Running;
                if (darkDrop)
                    return Stop("drop", step.At.Value, $"open air under the floor at y {here.Y + 1}; its bottom is out of view (dark)", null, null,
                        "dig_column drops:\"rope\" (the rope finds the floor), or light it");
                return Stop("dark", step.At.Value, again ? $"{step.At} stays out of view after placing torches" : $"{step.At} is not in view and no spot for a torch is in reach",
                    null, null, "light it (place a torch nearer) or check what is there with inspect");
            }
            case ColumnStepKind.Wall:
            {
                int slot = HeldItemLease.BlockSlot(p);
                if (slot < 0) return Stop("liquid", step.Tiles[0], $"water beside the column at {step.Tiles[0]} and no blocks to wall it off", null, null, "get blocks (mine stone) or drain it");
                _workAt = step.Tiles[0];
                _work = new PlaceTask(p, slot, _workAt);
                _workKind = "wall";
                return GameTaskStatus.Running;
            }
            default:
                if (step.Stop == ColumnStop.Drop && _ropeDrops && TryRopeDown(ctx, here)) return GameTaskStatus.Running;
                return Stop(Kind(step.Stop!.Value), step.At ?? here, step.Detail ?? "", step.Body, step.FloorY, NextFor(step));
        }
    }

    private int _pendingDig, _letGo, _letGoTicks;

    private static string Kind(ColumnStop s) => s switch
    {
        ColumnStop.Liquid => "liquid", ColumnStop.Lava => "lava", ColumnStop.Drop => "drop", ColumnStop.Protected => "protected",
        ColumnStop.TooHard => "too_hard", ColumnStop.Hazard => "hazard", _ => "dark",
    };

    private string NextFor(ColumnStep s) => s.Stop switch
    {
        ColumnStop.Liquid when s.Body is { } b && b.Cells.All(c => c.X < _x || c.X > _x + _w - 1)
            => $"drain it (drain x={s.At!.Value.X} y={s.At.Value.Y}), or wall it off (dig_column wall_liquid:true)",
        ColumnStop.Liquid => $"drain it (drain x={s.At!.Value.X} y={s.At.Value.Y} column_x={_x} column_width={_w}): it is in the column",
        ColumnStop.Lava => $"remove it (drain x={s.At!.Value.X} y={s.At.Value.Y} method:bucket, or a Water Bucket on it); a 1-tile rock wall to lava 2 columns away is enough: lava_margin:1",
        ColumnStop.Drop => $"cross the cave: dig_column drops:\"rope\" (a rope down the column), or a fall onto water/rope you place; floor at y {s.FloorY}",
        ColumnStop.Dark => "carry torches, or place one by hand",
        _ => "choose another x",
    };

    private GameTaskStatus Stop(string kind, TilePoint at, string detail, LiquidBody? body, int? floor, string next)
    {
        _stopped = new ColumnStopReport(kind, at.X, at.Y, detail, body?.Tiles, body?.OpenEdge, body?.Top, body?.Bottom, floor, next);
        RecentEvents.Add($"dig_column: stopped ({kind}) at {at}: {detail}");
        return Succeed();
    }

    private GameTaskStatus Succeed()
    {
        _lease.Restore(Main.LocalPlayer);
        ControlState.Pending = default;
        Reason = null;
        return GameTaskStatus.Succeeded;
    }

    private bool InColumn(TilePoint here) => here.X >= _x && here.X + 1 <= _x + _w - 1;

    private static int FreeSlots(Player p)
    {
        int n = 0;
        for (int i = 0; i < 50; i++) if (p.inventory[i].IsAir) n++;
        return n;
    }

    private GameTaskStatus TickWork(GameCtx ctx, TilePoint here)
    {
        var st = _work!.Tick(ctx);
        if (st == GameTaskStatus.Running) return st;
        string? why = _work.Reason;
        _work = null;
        ControlState.Pending = default;
        switch (_workKind)
        {
            case "dig":
                if (st == GameTaskStatus.Succeeded) { _dug += _pendingDig; _workFailures = 0; }
                else if (why?.StartsWith(TileWorker.LavaRiskReason) == true)
                {
                    // Point at the lava itself (the nearest seen lava cell around the tile), so drain can take it.
                    TilePoint? lava = null;
                    for (int d = 1; d <= 3 && lava == null; d++)
                        for (int dy = -d; dy <= d && lava == null; dy++)
                            for (int dx = -d; dx <= d && lava == null; dx++)
                                if (ctx.Grid.Get(_workAt.X + dx, _workAt.Y + dy).Kind == TileKind.Lava) lava = new TilePoint(_workAt.X + dx, _workAt.Y + dy);
                    var body = lava is { } lv ? LiquidBody.Measure(ctx.Grid, lv) : null;
                    return Stop("lava", lava ?? _workAt, $"mining {_workAt} could let {(body != null ? body.Describe() : "lava")} loose onto the stand", body, null,
                        lava is { } l2 ? $"remove it first: drain x={l2.X} y={l2.Y} method:bucket (from here, above it), or another x" : "remove the lava first, or another x");
                }
                else if (++_workFailures >= 3)
                    return Stop("stuck", _workAt, $"couldn't dig the column at {_workAt}: {why}", null, null, "look at it (inspect / get_map) and decide");
                break;
            case "torch":
                if (st == GameTaskStatus.Succeeded) { _torches++; _lastTorchY = here.Y; }
                else _badTorch.Add(_workAt);
                break;
            case "wall":
                if (st == GameTaskStatus.Succeeded) { _blocks++; ExploreCavesTask.Memory.Sealed(_workAt); }
                else if (++_workFailures >= 3) return Stop("liquid", _workAt, $"couldn't wall off the liquid at {_workAt}: {why}", null, null, "drain it instead");
                break;
            case "rope":
                if (st == GameTaskStatus.Succeeded) _ropes++;
                else _badRope.Add(_workAt);
                break;
            case "lid":
                break;
        }
        return GameTaskStatus.Running;
    }

    /// <summary>A torch near the focus (or the body), never in the left column (the bottom rope goes there) and never in
    /// a cell still to be dug.</summary>
    private bool StartTorch(GameCtx ctx, TilePoint here, TilePoint? focus)
    {
        var p = ctx.Player;
        int slot = ExploreTask.TorchSlot(p);
        if (slot < 0) return false;
        var reach = new ReachSpec(Player.tileRangeX, Player.tileRangeY, p.inventory[slot].tileBoost);
        var pending = new HashSet<TilePoint>();
        for (int y = here.Y + 1; y <= here.Y + 8; y++)
            for (int c = _x; c < _x + _w; c++) pending.Add(new TilePoint(c, y));
        var keep = new HashSet<TilePoint>();
        for (int y = here.Y - 8; y <= here.Y + 8; y++) keep.Add(new TilePoint(RopeCol(ctx.Grid, here), y));
        var spot = TorchPlanner.BestSpot(ctx.Grid, TorchCellAt, here, reach, focus, pending, keep);
        if (spot is not { } s) return false;
        _work = new PlaceTask(p, slot, s);
        _workKind = "torch";
        _workAt = s;
        if (focus == null) _lastTorchY = here.Y; // a failed periodic torch is not retried every tick
        return true;
    }

    /// <summary>The column kept free for the rope: the one that already holds a rope (RopeLookup; an older shaft's rope in
    /// the column's right half), else the left one. Torches never go there.</summary>
    private int? _ropeCol;
    private int RopeCol(ITileGrid g, TilePoint here)
    {
        if (RopeLookup.InBody(g, here) is { } f) _ropeCol = f.Col;
        return _ropeCol ?? _x;
    }

    private TorchCell TorchCellAt(TilePoint t)
    {
        if (!WorldGen.InWorld(t.X, t.Y, 2) || _badTorch.Contains(t) || t.X == (_ropeCol ?? _x)) return new TorchCell(false, false);
        var tile = Main.tile[t.X, t.Y];
        bool free = (!tile.HasTile || Main.tileCut[tile.TileType]) && tile.LiquidAmount == 0;
        return new TorchCell(free, tile.WallType != WallID.None);
    }

    /// <summary>rope_bottom: rope in the left column over the last N rows above to_y, placed from the chain down as the
    /// body passes them (vanilla: a rope needs a tile or rope beside it; the column's left wall holds the first one).</summary>
    private bool RopeBottomJob(GameCtx ctx, TilePoint here)
    {
        if (_ropeBottom <= 0) return false;
        int top = _toY - _ropeBottom;
        if (here.Y < top) return false;
        var p = ctx.Player;
        int slot = HeldItemLease.RopeSlot(p);
        if (slot < 0) return false;
        int boost = p.inventory[slot].tileBoost;
        for (int r = top; r <= here.Y; r++)
        {
            var at = new TilePoint(_x, r);
            var t = ctx.Grid.Get(at);
            if (t.Rope) continue;
            if (_badRope.Contains(at)) continue;
            if (t.Kind != TileKind.Air || t.Occupied) { if (t.IsSolid && r < here.Y - 2) continue; return false; }
            bool anchored = ctx.Grid.Get(_x - 1, r).IsSolid || ctx.Grid.Get(_x, r - 1).Rope || ctx.Grid.Get(_x, r - 1).IsSolid;
            if (!anchored) { _badRope.Add(at); continue; }
            if (!ReachMath.InItemRange(p.position.X, p.position.Y, p.width, p.height, Player.tileRangeX, Player.tileRangeY, boost, at.X, at.Y)) return false;
            _work = new PlaceTask(p, slot, at);
            _workKind = "rope";
            _workAt = at;
            Progress = $"hanging the bottom rope: {at}";
            return true;
        }
        return false;
    }

    // ---- a cave drop on a rope down the column's left column (as explore down's rope descent) ----------------------

    private RopeClimb? _rope;
    private TilePoint _ropeFrom;
    private readonly HeldItemLease _lease = new();

    private bool TryRopeDown(GameCtx ctx, TilePoint here)
    {
        var p = ctx.Player;
        int ropes = HeldItemLease.RopeCount(p);
        if (ropes < 8) return false;
        int power = HeldItemLease.PickPower(p);
        var floor = new[] { new TilePoint(here.X, here.Y + 1), new TilePoint(here.X + 1, here.Y + 1) };
        foreach (var t in floor)
        {
            var info = ctx.Grid.Get(t);
            if (info.Kind == TileKind.Platform) continue;
            if (info.Kind != TileKind.Solid || info.Protected || info.PickPowerRequired > power) return false;
        }
        // A rope already in one of the column's two columns is the drop's rope (RopeLookup): never a new one beside it.
        var found = RopeLookup.InBody(ctx.Grid, here);
        int col = found?.Col ?? here.X;
        if (found == null && (!ctx.Grid.Get(here.X - 1, here.Y).IsSolid || !ctx.Grid.Get(here.X - 1, here.Y - 1).IsSolid)) return false;
        bool Free(int x, int y) => ctx.Grid.Get(x, y) is { Kind: TileKind.Air, Occupied: false } or { Rope: true };
        for (int y = here.Y - 2; y <= here.Y; y++) if (!Free(col, y)) return false;
        int top = Free(col, here.Y - 3) ? here.Y - 3 : here.Y - 2;
        int maxRows = Math.Min(ropes - (here.Y - top + 1), _toY - here.Y + 40);
        int slot = HeldItemLease.RopeSlot(p);
        _rope = new RopeClimb(col, here.Y, top, here.Y, null, maxRows, col == here.X ? here.X + 0.15f : here.X + 0.6f, grabWithUp: true,
            ToolReach.Of(p, slot) ?? ReachSpec.Vanilla(0), floor) { PlatformsOk = HeldItemLease.PlatformCount(p) >= 2 };
        _ropeFrom = here;
        _ropesBefore = ropes;
        return true;
    }

    private int _ropesBefore;

    private GameTaskStatus TickRope(GameCtx ctx, TilePoint here)
    {
        var p = ctx.Player;
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        var intent = default(ControlIntent);
        var st = _rope!.Tick(k, ctx.Grid, ref intent);
        if (st == RopeStatus.Running)
        {
            if (intent.UseItem)
            {
                int slot = _rope.WantsPickaxe ? HeldItemLease.BestPickaxe(p)
                    : _rope.WantsPlatform ? HeldItemLease.BuildItemFor(p, buildDown: true, 0)
                    : HeldItemLease.RopeSlot(p);
                if (slot < 0 || !_lease.HoldNow(p, slot) || (_rope.WantsPickaxe && p.HeldItem.pick <= 0)) intent.UseItem = false;
            }
            ControlState.Pending = intent;
            Progress = $"{_rope.Phase} from {_ropeFrom} (cave in the column)";
            return GameTaskStatus.Running;
        }
        ControlState.Pending = default;
        _lease.Restore(p);
        _ropes += Math.Max(0, _ropesBefore - HeldItemLease.RopeCount(p));
        string? why = _rope.Failure;
        _rope = null;
        if (st == RopeStatus.Landed)
        {
            _ropeDescents++;
            _dug += 2;
            return GameTaskStatus.Running;
        }
        return Fail($"rope descent from {_ropeFrom} stopped at {here}: {why}");
    }

    // ---- shaft lid (explore down's, ShaftGuard) ------------------------------------------------------------------

    private List<TilePoint>? _lidQueue;
    private PlaceTask? _lidPlace;
    private int _lids, _lidCheckIn;

    private bool TryLid(GameCtx ctx, TilePoint here)
    {
        var p = ctx.Player;
        if (_lids >= 6 || _start is not { } top) return false;
        int slot = HeldItemLease.BlockSlot(p);
        if (slot < 0 || p.inventory[slot].stack < _w) return false;
        var view = new ShaftView(here.X, top.Y + 1, here.Y);
        if (view.FeetRow - view.TopRow < ShaftGuard.MinDepth) return false;
        for (int y = view.HeadRow; y <= view.FeetRow; y++)
            for (int c = _x; c < _x + _w; c++)
                if (ctx.Grid.Get(c, y).IsSolid) return false;
        if (ShaftGuard.Predict(ctx.Grid, view, CombatKit.ShaftIntruders(p)) is not { } t) return false;
        int boost = p.inventory[slot].tileBoost;
        var row = ShaftGuard.LidRow(ctx.Grid, view, (x, y) =>
            ReachMath.InItemRange(p.position.X, p.position.Y, p.width, p.height, Player.tileRangeX, Player.tileRangeY, boost, x, y));
        if (row is not { } r) return false;
        _lidQueue = Enumerable.Range(_x, _w).Select(c => new TilePoint(c, r)).ToList();
        _lids++;
        Progress = $"covering the column at row {r} ({t.Who.Name ?? "a hostile"} coming)";
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "shaft_lid", Row = r, X = here.X, Threat = t.Who.Name, EtaTicks = t.Ticks });
        RecentEvents.Add($"dig_column: covering the column above the head at row {r} ({t.Who.Name ?? "a hostile"} would fall in)");
        ControlState.Pending = default;
        return true;
    }

    private GameTaskStatus TickLid(GameCtx ctx)
    {
        var p = ctx.Player;
        if (_lidPlace != null)
        {
            var st = _lidPlace.Tick(ctx);
            if (st == GameTaskStatus.Running) return st;
            _lidPlace = null;
            ControlState.Pending = default;
            if (st == GameTaskStatus.Succeeded) _blocks++;
        }
        while (_lidQueue!.Count > 0)
        {
            var t = _lidQueue[0];
            _lidQueue.RemoveAt(0);
            var tile = Main.tile[t.X, t.Y];
            if (tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]) continue;
            int slot = HeldItemLease.BlockSlot(p);
            if (slot < 0) break;
            _lidPlace = new PlaceTask(p, slot, t);
            return GameTaskStatus.Running;
        }
        _lidQueue = null;
        return GameTaskStatus.Running;
    }

    // ---- helpers ------------------------------------------------------------------------------------------------

    private GameTaskStatus TickWalk(GameCtx ctx, TilePoint here)
    {
        var st = _walk!.Tick(ctx);
        Progress = _walk.Progress;
        if (st == GameTaskStatus.Running) return st;
        string? why = _walk.Reason;
        _walk = null;
        ControlState.Pending = default;
        if (st != GameTaskStatus.Succeeded) return Fail($"couldn't walk to the column's top: {why}");
        if (!InColumn(Here(ctx.Player, ctx.Grid))) return Fail($"couldn't stand in the column x={_x}..{_x + _w - 1} (at {here})");
        return GameTaskStatus.Running;
    }

    private static int? StandIn(ITileGrid g, int x, int y0)
    {
        for (int y = y0 - 40; y <= y0 + 40; y++)
            if (Pathfinder.CanStand(g, new TilePoint(x, y))) return y;
        return null;
    }

    private static GameTaskStatus Hold()
    {
        ControlState.Pending = default;
        return GameTaskStatus.Running;
    }

    private static TilePoint Here(Player p, ITileGrid g) =>
        NavMath.StandingTile(NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height), g);

    public void OnCancel(GameCtx ctx)
    {
        _walk?.OnCancel(ctx);
        _work?.OnCancel(ctx);
        _lidPlace?.OnCancel(ctx);
        _lease.Restore(ctx.Player);
        ControlState.Pending = default;
    }

    private GameTaskStatus Fail(string why)
    {
        _lease.Restore(Main.LocalPlayer);
        Reason = why;
        ControlState.Pending = default;
        return GameTaskStatus.Failed;
    }
}
