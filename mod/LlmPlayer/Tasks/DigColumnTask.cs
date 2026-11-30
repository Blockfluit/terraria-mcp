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
using LlmPlayer.Safety;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>Why dig_column stopped (null: it reached to_y) and what it found there.</summary>
public sealed record ColumnStopReport(string Kind, int X, int Y, string Detail, int? LiquidTiles, bool? LiquidOpenEdge,
    int? LiquidTop, int? LiquidBottom, int? FloorY, string Next, bool? LiquidCrossesColumn = null, ColumnEstimate? Estimate = null);

/// <summary>Numbers for the liquid decision: what a caisson (liquid:"caisson") and a bucket drain (liquid:"drain")
/// would cost here, and what is carried.</summary>
public sealed record ColumnEstimate(int Rows, int CaissonBlocks, int CaissonSeconds, int? DrainSeconds, int EmptyBuckets, int Blocks, string Recommended);

public sealed record DigColumnResult(int X, int Width, int Top, int Bottom, bool Reached, int RowsDug, int Dug, int TorchesPlaced,
    int BlocksPlaced, int RopesPlaced, int RopeDescents, int BodyMinX, int BodyMaxX, int MaxFallRows, ColumnStopReport? Stopped, string Note,
    int WallBlocks = 0, int Scooped = 0, int BucketUses = 0, int Cleared = 0, int LeftInColumn = 0);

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
    private readonly bool _ropeDrops, _clear;
    private readonly LiquidMode _liquid;
    private readonly int _maxDrain;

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

    public string Name => TaskName;
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }

    /// <param name="clear">clear_column: an existing column is made fallable again — platforms and blocks in it are
    /// mined (as always) and so are ropes above the bottom rope_bottom rows; nothing new is dug below to_y.</param>
    public DigColumnTask(int x, int width, int? fromY, int toY, int torchesEvery, LiquidMode liquid, bool ropeDrops, int ropeBottom, int lavaMargin,
        int maxDrain = 40, bool clear = false)
    {
        _x = x; _w = width; _fromY = fromY; _toY = toY; _torchesEvery = torchesEvery; _liquid = liquid; _ropeDrops = ropeDrops;
        _ropeBottom = ropeBottom; _lavaMargin = lavaMargin; _maxDrain = maxDrain; _clear = clear;
    }

    public string TaskName { get; init; } = "dig_column";

    public object? Result
    {
        get
        {
            if (_start is not { } s) return null;
            var here = Here(Main.LocalPlayer, new GameTileGrid(Main.LocalPlayer));
            return new DigColumnResult(_x, _w, s.Y, here.Y, _reached, Math.Max(0, here.Y - s.Y), _dug, _torches, _blocks, _ropes, _ropeDescents,
                _bodyMin, _bodyMax, _maxFall, _stopped,
                _reached ? $"note it: column x={_x}..{_x + _w - 1} from y={s.Y} to y={here.Y}" + (_ropes > 0 ? $", rope in x={_x} over the last rows" : "")
                    : $"stopped at y={here.Y} ({_stopped?.Kind ?? "?"}): decide (docs/playbooks/hellevator.md, get_playbook hellevator), then call dig_column again with the same x/width/to_y",
                _wallBlocks, _scooped, _bucketUses, _cleared, LeftInColumn(s.Y, here.Y));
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
                // An existing open shaft has no stand near its top: go to its floor (a fall onto its rope, a ride).
                int? y = _fromY is int fy
                    ? (Pathfinder.CanStand(ctx.Grid, new TilePoint(_x, fy)) ? fy : StandBelow(ctx.Grid, fy) ?? ColumnFloor(ctx.Grid, fy))
                    : StandIn(ctx.Grid, _x, here.Y) ?? ColumnFloor(ctx.Grid, here.Y);
                if (y == null)
                    return Fail($"no stand in the column x={_x}..{_x + _w - 1} near y {here.Y} and its floor is not known: hang on its rope or move_to its bottom, then call again (or give from_y)");
                StartWalk(new TilePoint(_x, y.Value));
                Progress = $"walking to the column at ({_x},{y})";
                return GameTaskStatus.Running;
            }
            if (p.velocity.Y != 0f) return Hold();
            if (_toY <= here.Y) return _clear ? Finished() : Fail($"to_y {_toY} is not below the feet row {here.Y}");
            _start = here;
            ShaftColumns.Note(_x, _w, here.Y - 2, here.Y);
        }
        // Falls (a dug floor, a cave within a safe fall): the longest one is reported.
        if (p.velocity.Y > 0.5f && _fallFrom < 0) _fallFrom = here.Y;
        else if (p.velocity.Y == 0f && _fallFrom >= 0) { _maxFall = Math.Max(_maxFall, here.Y - _fallFrom); _fallFrom = -1; }
        if (_rope != null) return TickRope(ctx, here);
        if (_work != null) return TickWork(ctx, here);
        if (_bail != null) return TickBail(ctx, here);
        if (_lidQueue != null) return TickLid(ctx);

        if (_hopTicks > 0)
        {
            RopeLeaveUntil = Main.GameUpdateCount + 8;
            ControlState.Pending = new ControlIntent { Jump = _hopTicks > 38 };
            _hopTicks--;
            if (_hopTicks < 30 && !p.pulley && p.velocity.Y == 0f) _hopTicks = 0;
            return GameTaskStatus.Running;
        }
        if (_letGoTicks > 0)
        {
            _letGoTicks--;
            ControlState.Pending = new ControlIntent { Down = true };
            return GameTaskStatus.Running;
        }
        // Falling inside the column: no input, the walls keep it straight.
        if (p.velocity.Y != 0f) return Hold();
        if (!InColumn(here))
        {
            // Half a tile off (landed from a rope hanging on the column's outer side): a step back in.
            if (_nudge < 45 && (here.X == _x - 1 || here.X == _x + _w - 1))
            {
                _nudge++;
                ControlState.Pending = new ControlIntent { Right = here.X < _x, Left = here.X > _x };
                return GameTaskStatus.Running;
            }
            // Pushed out (water in a cave beside the column, a knock): back in, without building.
            LlmPlayerMod.Log($"[dig_column] body out of the column x={_x}: at {here} px {p.position.X / 16f:0.00},{p.position.Y / 16f:0.00} (dug {_dug})");
            if (++_returns > 4) return Fail($"the body left the column x={_x}..{_x + _w - 1} (at {here})");
            StartWalk(new TilePoint(_x, StandIn(ctx.Grid, _x, here.Y) ?? here.Y));
            return GameTaskStatus.Running;
        }
        _nudge = 0;
        _bodyMin = Math.Min(_bodyMin, here.X);
        _bodyMax = Math.Max(_bodyMax, here.X + 1);
        Progress = $"column x={_x}: {here.Y - _start.Value.Y} rows down (to y={_toY})";
        ShaftColumns.Note(_x, _w, _start.Value.Y - 2, here.Y);

        if (--_lidCheckIn <= 0) { _lidCheckIn = 10; if (TryLid(ctx, here)) return GameTaskStatus.Running; }
        if (RopeBottomJob(ctx, here)) return GameTaskStatus.Running;
        if (_clear && ClearRopeJob(ctx, here)) return GameTaskStatus.Running;
        if (_torchesEvery > 0 && here.Y - _lastTorchY >= _torchesEvery && here.Y > _start.Value.Y + 2 && StartTorch(ctx, here, null))
            return GameTaskStatus.Running;

        int power = HeldItemLease.PickPower(p);
        if (power <= 0) return Fail("no pickaxe");
        var profile = ProfileBuilder.From(p);
        int safeFall = profile.NoFallDamage ? 1000 : profile.SafeFallTiles;
        // In the water: blocks were put into the rows right below. Cells there that are out of view get one too.
        // Rows a block reaches from this stand (vanilla: 3 under the feet; one less when the body rests a hair high).
        int placeRows = 3;
        while (placeRows > 1 && !ReachMath.InItemRange(p.position.X, p.position.Y, p.width, p.height, Player.tileRangeX, Player.tileRangeY, 0, _x, here.Y + placeRows)) placeRows--;
        bool inWater = _placed.Any(t => t.Y >= here.Y + 1 && t.Y <= here.Y + 3);
        var spec = new ColumnSpec(_x, _w, _toY, power, safeFall, _lavaMargin, ExploreTask.TorchSlot(p) >= 0, false, _liquid, placeRows,
            BucketBailer.Count(p, ItemID.EmptyBucket) + BucketBailer.Count(p, ItemID.WaterBucket) >= 2 ? _maxDrain : 0, inWater,
            _idleBails >= 2 && _idleBailRow == here.Y, _wetWalls);
        var grid = new OwnKnowledge(ctx.Grid, _ownSolid);
        var step = ColumnPlanner.Next(grid, spec, here);
        if (Debug) LlmPlayerMod.Log($"[dig_column] at {here} {step.Kind} {step.Stop} at {step.At} tiles [{string.Join(" ", step.Tiles.Take(4))}] {step.Detail} inWater {inWater} rows {placeRows}");
        switch (step.Kind)
        {
            case ColumnStepKind.Done:
                if (RopeBottomJob(ctx, here)) return GameTaskStatus.Running;
                // The puddle that followed the digger down goes into the buckets: the landing floor is dry.
                _mop ??= new BucketBailer(LiquidID.Water);
                if (_mop.Mop(ctx, Enumerable.Range(_x, _w).SelectMany(c => new[] { new TilePoint(c, here.Y), new TilePoint(c, here.Y - 1) }).ToList()))
                {
                    Progress = "scooping up the puddle at the bottom";
                    return GameTaskStatus.Running;
                }
                _lease.Restore(p);
                return Finished();
            case ColumnStepKind.Dig when step.Tiles.Count == 0:
                // Hanging on a rope / standing on a platform over the open column: let go downward (down a rope: ride it).
                if (++_letGo > 8) return Stop("dark", new TilePoint(_x, here.Y + 1), "can't get down the open column below", null, null, "move_to the bottom of the open part, then call again");
                _letGoTicks = 30;
                return GameTaskStatus.Running;
            case ColumnStepKind.Dig:
            {
                _letGo = 0;
                if (FreeSlots(p) == 0)
                    return Stop("inventory_full", step.Tiles[0], "the inventory is full: mined blocks would be lost", null, null, "make room (trash / chest_deposit) and call dig_column again");
                _lightTries = 0;
                // Blocks this column put into water still hold it: scooped dry through the block before they are mined.
                var wetPlugs = step.Tiles.Where(t => PlugLiquid(t) is int).ToList();
                if (wetPlugs.Count > 0)
                {
                    StartBail(wetPlugs, PlugLiquid(wetPlugs[0])!.Value, refill: false, step.Tiles[0]);
                    return GameTaskStatus.Running;
                }
                _work = new MineTask(step.Tiles.ToList(), name: Name, noWalk: true);
                _workKind = "dig";
                _workAt = step.Tiles[0];
                _pendingDig = step.Tiles.Count;
                return GameTaskStatus.Running;
            }
            case ColumnStepKind.Light:
            {
                // Open air under the floor whose bottom is dark: a drop of unknown depth (a rope finds the floor).
                bool darkDrop = step.At!.Value.Y > here.Y + 1
                    && (ctx.Grid.Get(here.X, here.Y + 2).Kind == TileKind.Air || ctx.Grid.Get(here.X + 1, here.Y + 2).Kind == TileKind.Air);
                string noRope = "";
                // Hanging on the rope's end one row over a hole whose floor can't be felt from here (the floor just
                // dug, a puddle in it): let go — one row down the feet touch it.
                var kin = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
                if (step.At!.Value.Y == here.Y + 2 && RopeRide.Hanging(kin, ctx.Grid) && !ctx.Grid.Get(here.X, here.Y + 1).IsStandable
                    && !ctx.Grid.Get(here.X + 1, here.Y + 1).IsStandable && ++_letGo <= 3)
                {
                    _letGoTicks = 30;
                    return GameTaskStatus.Running;
                }
                if (darkDrop && _ropeDrops && TryRopeDown(ctx, here, out noRope)) return GameTaskStatus.Running;
                bool again = _lightAt == step.At && ++_lightTries > 2;
                _lightAt = step.At;
                if (!again && StartTorch(ctx, here, step.At)) return GameTaskStatus.Running;
                // No torch lights it (water at the feet, nothing to hang one on): feel for the floor instead — a block
                // into the cell under the floor. Rock refuses it, anything else now holds a block: a floor either way.
                if (!darkDrop && Probe(ctx, here)) return GameTaskStatus.Running;
                if (darkDrop)
                    return Stop("drop", step.At.Value, $"open air under the floor at y {here.Y + 1}; its bottom is out of view (dark)", null, null,
                        _ropeDrops ? $"the rope can't start here ({noRope}); light the drop (a torch thrown/placed lower) or fix that" : "dig_column drops:\"rope\" (the rope finds the floor), or light it");
                return Stop("dark", step.At.Value, again ? $"{step.At} stays out of view after placing torches" : $"{step.At} is not in view and no spot for a torch is in reach",
                    null, null, "light it (place a torch nearer) or check what is there with inspect");
            }
            case ColumnStepKind.Wall:
            {
                var at = step.Tiles[0];
                int slot = HeldItemLease.BlockSlot(p);
                if (slot < 0) return Stop("liquid", at, $"liquid at {at} and no blocks to wall it off", null, null, "get blocks (mine stone) or drain it");
                if (_wallFails.TryGetValue(at, out int fails) && fails >= 3)
                    return Stop("liquid", at, $"couldn't place a block into {at}: {_wallWhy}", LiquidBody.Measure(ctx.Grid, at), null, "look at it (inspect), drain it with buckets (drain method:bucket), or another x");
                _workAt = at;
                // A stalactite, a pot, rubble in the wet cell: broken first (it blocks the block).
                var tile = Main.tile[at.X, at.Y];
                if (tile.HasTile && !(Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]) && !_cleared1.Contains(at) && !Protection.IsProtected(at.X, at.Y))
                {
                    _cleared1.Add(at);
                    _work = new MineTask(new List<TilePoint> { at }, name: Name, noWalk: true);
                    _workKind = "unblock";
                    return GameTaskStatus.Running;
                }
                _work = new PlaceTask(p, slot, at);
                _workBlind = ctx.Grid.Get(at).Kind == TileKind.Unknown;
                _workWet = ctx.Grid.Get(at) is { Kind: TileKind.Water or TileKind.Honey } or { ThinLiquid: true };
                _blocksBefore = HeldItemLease.BlockCount(p);
                _workKind = "wall";
                Progress = $"walling out the liquid: a block into {at}";
                return GameTaskStatus.Running;
            }
            case ColumnStepKind.Scoop:
            {
                // Water still falling after a row was opened reads as standing in the column for a moment: let it settle.
                if (++_scoopSeen < 40) return Hold();
                _scoopSeen = 0;
                var kind = ctx.Grid.Get(step.Tiles[0]).Kind;
                if (_scooped >= _maxDrain * 3 + 20 && _scooped > 400)
                    return Stop("liquid", step.Tiles[0], $"drained {_scooped} tiles with buckets and it still flows in ({step.Body?.Describe() ?? "liquid"})", step.Body, null,
                        "look at it (get_map): water keeps coming in from somewhere");
                StartBail(step.Tiles.ToList(), kind == TileKind.Honey ? LiquidID.Honey : LiquidID.Water, refill: true, step.Tiles[0]);
                return GameTaskStatus.Running;
            }
            default:
            {
                string noRope = "";
                if (step.Stop == ColumnStop.Drop && _ropeDrops && TryRopeDown(ctx, here, out noRope, step.FloorY, step.Body != null)) return GameTaskStatus.Running;
                string next = step.Stop == ColumnStop.Drop && _ropeDrops ? $"the rope can't start here: {noRope}" : NextFor(step, p);
                return Stop(Kind(step.Stop!.Value), step.At ?? here, step.Detail ?? "", step.Body, step.FloorY, next, Estimate(step, p));
            }
        }
    }

    private GameTaskStatus Finished()
    {
        _reached = true;
        return Succeed();
    }

    private void StartWalk(TilePoint to)
    {
        // Never platforms or blocks: what a walk builds inside the column stops every later fall.
        _walk = new MoveToTask(to, allowDig: true, allowBuild: false, tolerance: 0, name: Name);
    }

    public static bool Debug;

    private string ColumnWater()
    {
        var here = Here(Main.LocalPlayer, new GameTileGrid(Main.LocalPlayer));
        return string.Join(" | ", Enumerable.Range(here.Y - 3, 8).Select(y => $"{y}:" + string.Join(",", Enumerable.Range(_x - 1, _w + 2).Select(c => (Main.tile[c, y].HasTile && Main.tileSolid[Main.tile[c, y].TileType] ? "#" : "") + Main.tile[c, y].LiquidAmount))));
    }
    private int _hopTicks;
    private int _scoopSeen, _nudge, _idleBails, _idleBailRow;
    private bool _workBlind, _workWet;
    private readonly HashSet<TilePoint> _wetWalls = new();
    private int _blocksBefore;
    /// <summary>Blocks this task placed (the caisson), and cells it knows to be solid without seeing them (its own
    /// blocks; cells where the game refused a block).</summary>
    private readonly HashSet<TilePoint> _placed = new(), _ownSolid = new();

    /// <summary>The fair grid plus what the task knows from its own placements: a cell out of view where it put a
    /// block (or the game refused one) reads as solid.</summary>
    private sealed class OwnKnowledge : ITileGrid
    {
        private readonly ITileGrid _inner;
        private readonly HashSet<TilePoint> _solid;
        public OwnKnowledge(ITileGrid inner, HashSet<TilePoint> solid) { _inner = inner; _solid = solid; }
        public TileInfo Get(int x, int y)
        {
            var t = _inner.Get(x, y);
            return t.Kind == TileKind.Unknown && _solid.Contains(new TilePoint(x, y)) ? new TileInfo(TileKind.Solid) : t;
        }
    }
    private int _returns, _wallBlocks, _scooped, _bucketUses, _cleared;
    private string? _wallWhy;
    private readonly Dictionary<TilePoint, int> _wallFails = new();
    private readonly HashSet<TilePoint> _cleared1 = new();

    /// <summary>The liquid a solid column cell holds (a block this task placed into water: vanilla keeps the liquid
    /// inside the block), or null.</summary>
    private int? PlugLiquid(TilePoint t)
    {
        if (t.X < _x || t.X > _x + _w - 1) return null;
        var tile = Main.tile[t.X, t.Y];
        // Under half a tile is left in it: released, it only adds to the puddle (a scoop would make a full bucket of it).
        if (!tile.HasTile || !Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType] || tile.LiquidAmount < 128 || tile.LiquidType == LiquidID.Lava) return null;
        return tile.LiquidType;
    }

    // ---- buckets: the evaporator (BucketBailer) ------------------------------------------------------------------

    private BucketBailer? _bail, _mop;
    private List<TilePoint> _bailTargets = new();
    private bool _bailRefill;
    private TilePoint _bailAt;
    private int _bailScooped0;

    private void StartBail(List<TilePoint> targets, int liquidId, bool refill, TilePoint at)
    {
        _bail = new BucketBailer(liquidId);
        if (Debug) LlmPlayerMod.Log($"[dig_column] bail start targets [{string.Join(" ", targets.Select(t => $"{t}={Main.tile[t.X, t.Y].LiquidAmount}"))}] refill {refill} column {ColumnWater()}");
        _bailTargets = targets;
        _bailRefill = refill;
        _bailAt = at;
        _bailScooped0 = _scooped;
    }

    private GameTaskStatus TickBail(GameCtx ctx, TilePoint here)
    {
        // The basin: the column's cells from the floor that holds water (under a platform stand the poured water falls
        // through to the blocks below) up to the head, floor row first.
        static bool Holds(int c, int y) => Main.tile[c, y] is var t && t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
        int floorRow = here.Y;
        while (floorRow < here.Y + 3 && !Enumerable.Range(_x, _w).All(c => Holds(c, floorRow + 1))) floorRow++;
        var basin = new List<TilePoint>();
        for (int y = floorRow; y >= here.Y - 2; y--)
            for (int c = _x; c < _x + _w; c++) basin.Add(new TilePoint(c, y));
        var st = _bail!.Tick(ctx, _bailTargets, basin, _bailRefill);
        _scooped = _bailScooped0 + _bail.Scooped;
        Progress = $"buckets: {_bail.Doing} ({_scooped} tiles scooped)";
        if (st == BailStatus.Running)
        {
            // A drain that never ends (an open body keeps flowing in where no block could be attached): stop with numbers.
            if (_bail.Scooped > _maxDrain + 12)
            {
                _bucketUses += _bail.Uses;
                _bail.Cancel(ctx);
                _bail = null;
                _lease.Restore(ctx.Player);
                return Stop("liquid", _bailAt, $"scooped {_scooped} tiles with buckets and it still flows in", LiquidBody.Measure(ctx.Grid, _bailAt), null,
                    "look at it (get_map): the water comes in where no block could be placed; plug that by hand (place) or drain it by a channel");
            }
            return GameTaskStatus.Running;
        }
        if (Debug) LlmPlayerMod.Log($"[dig_column] bail end {st} uses {_bail.Uses} scooped {_bail.Scooped} stuck {_bail.Stuck} column {ColumnWater()}");
        _bucketUses += _bail.Uses;
        // Bails that found nothing a bucket can take (thin water): after two at one stand the column's own water is left.
        if (_bail.Uses == 0 && st == BailStatus.Dry) { _idleBails = _idleBailRow == here.Y ? _idleBails + 1 : 1; _idleBailRow = here.Y; }
        else _idleBails = 0;
        string? stuck = _bail.Stuck;
        _bail = null;
        ControlState.Pending = default;
        _lease.Restore(ctx.Player);
        if (st == BailStatus.Stuck)
        {
            int buckets = BucketBailer.Count(ctx.Player, ItemID.EmptyBucket);
            return Stop("liquid", _bailAt, $"buckets: {stuck}", LiquidBody.Measure(ctx.Grid, _bailAt), null,
                buckets < 2 ? "carry 2+ Empty Buckets (3 Iron/Lead Bars each at an Anvil), then call again" : "look at it (inspect / get_map) and decide; drain method:bucket carries it away");
        }
        return GameTaskStatus.Running;
    }

    /// <summary>The column's floor below <paramref name="from"/> as far as it is known (an existing open shaft), as a
    /// feet row to walk to; null when the way down isn't known.</summary>
    private int? ColumnFloor(ITileGrid g, int from)
    {
        for (int y = from; y < from + 3000; y++)
        {
            var a = g.Get(_x, y + 1);
            var b = g.Get(_x + 1, y + 1);
            if (a.Kind == TileKind.Unknown || b.Kind == TileKind.Unknown) return null;
            if (a.IsStandable || b.IsStandable) return y;
        }
        return null;
    }

    /// <summary>Feel for the floor under the floor: a block placed (without seeing the cell) into the right column's
    /// cell two rows under the feet. Refused = rock is there; placed = it was open or wet and is a block now. Both make
    /// it a known floor for the next row (<see cref="OwnKnowledge"/>).</summary>
    private bool Probe(GameCtx ctx, TilePoint here)
    {
        var p = ctx.Player;
        var at = new TilePoint(_x + _w - 1, here.Y + 2);
        if (_ownSolid.Contains(at) || _blindFails.Contains(at) || ctx.Grid.Get(at).Kind != TileKind.Unknown) return false;
        int slot = HeldItemLease.BlockSlot(p);
        if (slot < 0) return false;
        _work = new PlaceTask(p, slot, at);
        _workKind = "wall";
        _workAt = at;
        _workBlind = true;
        _blocksBefore = HeldItemLease.BlockCount(p);
        _probes++;
        Progress = $"feeling for the floor at {at} (dark)";
        return true;
    }

    private int _probes;
    private readonly HashSet<TilePoint> _blindFails = new();

    /// <summary>clear_column: rope tiles in the column within reach above the bottom rope are mined (standing).</summary>
    private bool ClearRopeJob(GameCtx ctx, TilePoint here)
    {
        int keepFrom = _ropeBottom > 0 ? _toY - _ropeBottom : int.MaxValue;
        for (int y = here.Y - 6; y <= here.Y; y++)
            for (int c = _x; c < _x + _w; c++)
            {
                var at = new TilePoint(c, y);
                if (y >= keepFrom || !ctx.Grid.Get(at).Rope || _badRope.Contains(at)) continue;
                _work = new MineTask(new List<TilePoint> { at }, name: Name, noWalk: true);
                _workKind = "unrope";
                _workAt = at;
                return true;
            }
        return false;
    }

    /// <summary>Platforms and blocks still inside the column between two rows (they stop a fall).</summary>
    private int LeftInColumn(int top, int bottom)
    {
        int n = 0;
        for (int y = top - 2; y <= bottom; y++)
            for (int c = _x; c < _x + _w; c++)
            {
                if (!WorldGen.InWorld(c, y, 2)) continue;
                var t = Main.tile[c, y];
                if (t.HasTile && Main.tileSolid[t.TileType]) n++;
            }
        return n;
    }

    private ColumnEstimate? Estimate(ColumnStep s, Player p)
    {
        if (s.Stop != ColumnStop.Liquid || s.Body is not { } b) return null;
        int rows = b.Bottom - Math.Max(b.Top, s.At?.Y ?? b.Top) + 1;
        int buckets = BucketBailer.Count(p, ItemID.EmptyBucket), blocks = HeldItemLease.BlockCount(p);
        bool crosses = b.Cells.Any(c => c.X >= _x && c.X <= _x + _w - 1);
        return new ColumnEstimate(rows, rows * 2 + _w * 3, rows * (crosses ? CaissonSecondsPerRow : WallSecondsPerRow), null, buckets, blocks,
            "caisson" + (crosses && buckets < 2 ? " (needs 2 Empty Buckets: the column's own water is scooped)" : ""));
    }

    /// <summary>Measured in the engine (scripts/engine-test/flows/hellevator.mjs, Nightmare Pickaxe).</summary>
    public const int CaissonSecondsPerRow = 4, WallSecondsPerRow = 2;

    private int _pendingDig, _letGo, _letGoTicks;

    private static string Kind(ColumnStop s) => s switch
    {
        ColumnStop.Liquid => "liquid", ColumnStop.Lava => "lava", ColumnStop.Drop => "drop", ColumnStop.Protected => "protected",
        ColumnStop.TooHard => "too_hard", ColumnStop.Hazard => "hazard", _ => "dark",
    };

    private string NextFor(ColumnStep s, Player p)
    {
        switch (s.Stop)
        {
            case ColumnStop.Liquid when s.Body is { } b:
            {
                bool crosses = b.Cells.Any(c => c.X >= _x && c.X <= _x + _w - 1);
                int rows = b.Bottom - b.Top + 1;
                int buckets = BucketBailer.Count(p, ItemID.EmptyBucket);
                string size = $"{(b.OpenEdge ? "at least " : "")}{b.Tiles} tiles over {rows} rows";
                string caisson = $"wall it out: dig_column liquid:\"caisson\" (blocks into the wet cells from above, row by row: ~{rows * 2} blocks stay as the shaft wall, ~{rows * (crosses ? CaissonSecondsPerRow : WallSecondsPerRow)} s more than dry rock"
                    + (crosses ? $"; the column's own water is scooped with 2 Empty Buckets{(buckets < 2 ? $" - you carry {buckets}: get them first (3 Iron/Lead Bars each at an Anvil)" : "")})" : "; no buckets needed: it is beside the column)");
                string drain = b.OpenEdge ? "it runs on into unseen tiles: a channel can't be judged"
                    : $"or remove it first when a cave below it is in view: drain x={s.At!.Value.X} y={s.At.Value.Y} column_x={_x} column_width={_w} (channel, ~1 s per tile)";
                return $"{size}. {caisson}; {drain}";
            }
            case ColumnStop.Liquid: return "dig_column liquid:\"caisson\"";
            case ColumnStop.Lava:
                return $"remove it (drain x={s.At!.Value.X} y={s.At.Value.Y} method:bucket scoops it through the rock from here; a Water Bucket on it makes obsidian); lava 2 columns away behind a 1-tile rock wall may stay: lava_margin:1";
            case ColumnStop.Drop:
                return $"cross the cave: dig_column drops:\"rope\" (a rope down the column from here), floor at y {s.FloorY}";
            case ColumnStop.Dark: return "carry torches, or place one by hand";
            default: return "choose another x";
        }
    }

    private GameTaskStatus Stop(string kind, TilePoint at, string detail, LiquidBody? body, int? floor, string next, ColumnEstimate? est = null)
    {
        _stopped = new ColumnStopReport(kind, at.X, at.Y, detail, body?.Tiles, body?.OpenEdge, body?.Top, body?.Bottom, floor, next,
            body == null ? null : body.Cells.Any(c => c.X >= _x && c.X <= _x + _w - 1), est);
        RecentEvents.Add($"{Name}: stopped ({kind}) at {at}: {detail}");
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
                // What was dug is no longer a block of ours (own knowledge of cells out of view).
                _ownSolid.RemoveWhere(t => t.X >= _x && t.X <= _x + _w - 1 && !(Main.tile[t.X, t.Y].HasTile && Main.tileSolid[Main.tile[t.X, t.Y].TileType]));
                _placed.RemoveWhere(t => t.X >= _x && t.X <= _x + _w - 1 && !(Main.tile[t.X, t.Y].HasTile && Main.tileSolid[Main.tile[t.X, t.Y].TileType]));
                if (st == GameTaskStatus.Succeeded) { _dug += _pendingDig; _workFailures = 0; if (_clear) _cleared += _pendingDig; }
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
            {
                // PlaceTask counts the stack: a mined block picked up in the same moment makes a real placement look
                // unused ("none was used"), and a blind block into rock of the same kind reads "already holds".
                bool solidNow = Main.tile[_workAt.X, _workAt.Y] is { HasTile: true } tl && Main.tileSolid[tl.TileType] && !Main.tileSolidTop[tl.TileType];
                bool already = why?.Contains("already holds") == true || why?.Contains("occupied") == true;
                bool placed = solidNow && !already && (st == GameTaskStatus.Succeeded || why?.Contains("none was used") == true);
                if (placed)
                {
                    _blocks++;
                    _placed.Add(_workAt);
                    _ownSolid.Add(_workAt);
                    if (_workAt.X < _x || _workAt.X > _x + _w - 1)
                    {
                        _wallBlocks++;
                        ExploreCavesTask.Memory.Sealed(_workAt);
                        if (_workWet) _wetWalls.Add(_workAt);
                    }
                }
                // A block into a cell out of view that the game refused because something is there: rock.
                else if (_workBlind && (already || solidNow)) _ownSolid.Add(_workAt);
                else if (_workBlind) { _blindFails.Add(_workAt); _wallFails[_workAt] = _wallFails.GetValueOrDefault(_workAt) + 3; _wallWhy = why; }
                else { _wallFails[_workAt] = _wallFails.GetValueOrDefault(_workAt) + 1; _wallWhy = why; }
                break;
            }
            case "unblock":
                break;
            case "unrope":
                if (st == GameTaskStatus.Succeeded) _cleared++;
                else _badRope.Add(_workAt);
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

    /// <summary>The column of a rope hanging in the shaft at the body (an old rope, the one being hung on):
    /// <see cref="RopeLookup"/>, the same rule every rope descent uses.</summary>
    private int? RopeIn(ITileGrid g, TilePoint here) =>
        RopeLookup.InBody(g, here) is { } f && f.Col >= _x && f.Col <= _x + _w - 1 ? f.Col : null;

    /// <summary>A rope down the column from the stand, across a drop: hung in the column's left cell from the floor the
    /// body stands on (a rope tile holds on any tile beside, above or below it and stays when that tile goes: no wall
    /// is needed, so it works in a cave and in the column's own open width), or on down a rope already hanging here.</summary>
    private bool TryRopeDown(GameCtx ctx, TilePoint here, out string why, int? floorY = null, bool wet = false)
    {
        var p = ctx.Player;
        int ropes = HeldItemLease.RopeCount(p);
        int? old = RopeIn(ctx.Grid, here);
        if (ropes < 8 && old == null) { why = $"8+ Rope needed, {ropes} carried"; return false; }
        // The floor is known: enough rope to get there, or don't start (it would end hanging in mid-air).
        if (wet && HeldItemLease.PlatformCount(p) < 2) { why = "2 platforms needed for the stand over the water at the rope's end (blocks don't hold on a rope)"; return false; }
        if (old == null && floorY is int fl && ropes < fl - here.Y + 3) { why = $"{fl - here.Y + 3} Rope needed down to the floor at y {fl}, {ropes} carried"; return false; }
        int power = HeldItemLease.PickPower(p);
        var floor = new List<TilePoint>();
        for (int c = here.X; c <= here.X + 1; c++)
        {
            var t = new TilePoint(c, here.Y + 1);
            var info = ctx.Grid.Get(t);
            if (info.Kind == TileKind.Platform) { floor.Add(t); continue; }
            if (info.Kind != TileKind.Solid) continue; // open (hanging, or half the floor is gone)
            if (info.Protected || info.PickPowerRequired > power) { why = $"the floor tile {t} can't be mined"; return false; }
            floor.Add(t);
        }
        // A rope already in one of the column's columns is the drop's rope (RopeLookup: one rope per drop).
        int col = old ?? here.X;
        bool Free(int x, int y) => ctx.Grid.Get(x, y) is { Kind: TileKind.Air or TileKind.Water or TileKind.Honey, Occupied: false } or { Rope: true };
        for (int y = here.Y - 2; y <= here.Y; y++)
            if (!Free(col, y)) { why = $"({col},{y}) is not free for the rope"; return false; }
        if (old == null && floor.Count == 0) { why = "nothing to hang the rope from (no floor under the feet)"; return false; }
        int top = Free(col, here.Y - 3) ? here.Y - 3 : here.Y - 2;
        int maxRows = Math.Min(ropes + (old != null ? 400 : -(here.Y - top + 1)), _toY - here.Y + 40);
        int slot = HeldItemLease.RopeSlot(p);
        float hangX = col == here.X ? here.X + 0.15f : here.X + 0.6f;
        _rope = new RopeClimb(col, here.Y, top, here.Y, null, maxRows, hangX, grabWithUp: true,
            ToolReach.Of(p, slot >= 0 ? slot : HeldItemLease.BestPickaxe(p)) ?? ReachSpec.Vanilla(0), floor) { PlatformsOk = HeldItemLease.PlatformCount(p) >= 2, LandOnPlatforms = true, StandCols = (_x, _x + _w - 1) };
        _ropeFrom = here;
        _ropesBefore = ropes;
        why = "";
        return true;
    }

    private int _ropesBefore;

    /// <summary>Game tick until which the body is getting off its rope onto a stand right below it (the fall-rescue
    /// reflexes leave that alone: in a dark cave the drop reads as fatal and the rope catch grabbed the rope again,
    /// two rows higher each time).</summary>
    public static uint RopeLeaveUntil { get; private set; }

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
            if (_rope.Leaving) RopeLeaveUntil = Main.GameUpdateCount + 8;
            ControlState.Pending = intent;
            Progress = $"{_rope.Phase} from {_ropeFrom} (cave in the column)";
            return GameTaskStatus.Running;
        }
        ControlState.Pending = default;
        _lease.Restore(p);
        _ropes += Math.Max(0, _ropesBefore - HeldItemLease.RopeCount(p));
        string? why = _rope.Failure;
        LlmPlayerMod.Log($"[dig_column] rope from {_ropeFrom} ended {st} at {here}: {why}");
        _rope = null;
        if (st == RopeStatus.Landed)
        {
            _ropeDescents++;
            _dug += 2;
            // Still holding the rope with the feet on the floor (vanilla keeps the hang): a hop lets go, so the body
            // falls with the floor when it is dug (it stayed hanging over the opened rows and poured its buckets
            // down the hole).
            if (p.pulley) _hopTicks = 40;
            return GameTaskStatus.Running;
        }
        // Hanging over water with nothing to stand on (a stand over liquid is two platforms hung beside the rope: blocks
        // don't hold on a rope): a stop the LLM can fix, not a failure.
        if (why?.Contains("liquid at") == true || why?.Contains("(Water)") == true || why?.Contains("(Honey)") == true)
            return Stop("liquid", here, $"hanging on the rope at {here} over water: {why}", null, null,
                HeldItemLease.PlatformCount(p) < 2 ? "carry 2+ platforms (any kind: the stand over the water is built from them and mined again), then call dig_column again from here"
                    : "look at it (get_map); call dig_column again from here");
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
        if (!InColumn(Here(ctx.Player, ctx.Grid))) return Fail($"couldn't stand in the column x={_x}..{_x + _w - 1} (at {here}); in an open shaft hang on its rope or stand on its floor, then call again");
        return GameTaskStatus.Running;
    }

    /// <summary>The first stand in the column at or below <paramref name="y0"/> (a platform left in it, a ledge).</summary>
    private int? StandBelow(ITileGrid g, int y0)
    {
        for (int y = y0; y <= y0 + 60; y++)
            if (Pathfinder.CanStand(g, new TilePoint(_x, y))) return y;
        return null;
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

    /// <summary>The standing tile; hanging on a rope inside the column, the body's column is taken as the column's
    /// (the hang sits half a tile off the rope).</summary>
    private TilePoint Here(Player p, ITileGrid g)
    {
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        var t = NavMath.StandingTile(k, g);
        // Standing in the puddle at the feet reads as standing ON water one row up (the water-walking rule): inside
        // the column the plain feet row is the true one.
        var plain = NavMath.StandingTile(k);
        if (plain != t && k.OnGround && plain.X >= _x && plain.X + 1 <= _x + _w - 1 && LiquidBody.IsLiquid(g.Get(plain).Kind)) t = plain;
        if (RopeRide.Hanging(k, g) && RopeClimb.CentreColumn(k) is var c && c >= _x && c <= _x + _w - 1)
            t = new TilePoint(Math.Clamp(t.X, _x, _x + _w - 2), t.Y);
        return t;
    }

    public void OnCancel(GameCtx ctx)
    {
        _walk?.OnCancel(ctx);
        _work?.OnCancel(ctx);
        _bail?.Cancel(ctx);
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
