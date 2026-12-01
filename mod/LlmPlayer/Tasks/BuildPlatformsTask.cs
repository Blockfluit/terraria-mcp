using LlmPlayer.Control;
using LlmPlayer.Core.Build;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using LlmPlayer.Safety;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>What build_platforms reports in the task's <c>result</c>.</summary>
public sealed record BuildResult(string Item, int Placed, int Remaining, int Skipped, Dictionary<string, int> SkippedReasons,
    List<SkippedTile> SkippedTiles, int SupportPlaced = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? TunnelMined = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? ProtectedAbove = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? TipRetreats = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? GuardsPlaced = null,
    int Misplaced = 0, int PlacedRunning = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? CorridorLeft = null);

/// <summary>
/// build_platforms: place one or more horizontal rows of platforms (or blocks) — bridges, floors, stairs-free
/// platform rows — the way a player does it: walk, hold the item, aim at each tile and use it. Nothing is set
/// directly; vanilla ItemCheck/PlaceThing decides every placement (reach, anchoring, items consumed).
/// <list type="bullet">
/// <item>Order and standing spots come from <see cref="PlatformPlan"/>: bottom row first; each row swept from the end
/// nearest the player; the next tile is the first one in sweep order with something to attach to (vanilla's rule:
/// a solid tile, beam, rope or wall next to it, or a wall behind it); the player stands where it reaches that
/// tile and the most of the following ones (it walks on what it just built), via a <see cref="MoveToTask"/> with
/// digging and building allowed. No such spot (start of a bridge over a chasm, an upper row) → it walks toward the
/// tile itself and lets the pathfinder build its way up.</item>
/// <item>A single row the body stands on is built RUNNING (<see cref="BridgeRun"/>, <c>run</c> default true): the
/// player keeps moving along the row, the cursor on the front tile, a block every item use, and only slows where the
/// body would step past what is built (over danger it trails the front by as much as reach allows); clear_above mines
/// the corridor ahead in the same flow. User: "usually a player is able to place and walk at the same time" (it took
/// 72 game s per 200 tiles in the open, stopping every 3 tiles; now ~33).</item>
/// <item>Otherwise every tile within reach is placed before moving on: after a placement, the next tile is aimed at in
/// the same tick, still holding "use".</item>
/// <item>Nothing is ever built in the rows above a single row (<see cref="AboveZone"/>: the walks' NoBuild zone);
/// blocks of ours found there are reported as <c>misplaced</c> and in the play metrics.</item>
/// <item>A row with nothing to attach to anywhere (an upper row in the open sky) gets a support column first: from the
/// row's end nearest the player straight down to the first tile (the row below, the ground; at most
/// <see cref="MaxSupport"/> tiles), placed bottom-up with the same item, the way a player pillars up to it. Reported as
/// supportPlaced. Without one the row is skipped ("nothing to attach to").</item>
/// <item>Skipped (reported, not fatal): tiles already occupied, inside a housed town NPC's room, with nothing to attach
/// to, refused by the game after <see cref="MaxAttempts"/> attempts, or out of reach after <see cref="MaxMoves"/>
/// walks. Three unreachable tiles in a row fail the task (the rest is probably unreachable too).</item>
/// <item>Fails cleanly when the item runs out, with placed/remaining counts.</item>
/// <item>The walks build with the requested item only (<see cref="MoveToTask.BuildOnly"/>; any platform without an
/// item): a walk along the row bridges ahead on the row itself, so those tiles are the requested item too and count as
/// placed. Seen in game: build_platforms with Stone Block in the open sky placed 2 blocks, the walk bridged the rest
/// of the row with Wood Platforms and every later tile was skipped as "occupied".</item>
/// </list>
/// </summary>
public sealed class BuildPlatformsTask : IGameTask<GameCtx>
{
    public const int MaxSupport = 50;
    public const int MaxAttempts = 3, AttemptTicks = 20, MaxMoves = 3, MaxUnreachableInARow = 3, HoldTimeoutTicks = 300;

    private readonly int _itemType;
    private readonly bool _anyPlatform;
    private readonly string _itemName;
    private readonly int _x1, _x2;
    private readonly List<int> _rowYs;
    private readonly int _total;
    private readonly HeldItemLease _lease = new();
    private readonly SkipReport _skips = new();

    private int _rowIdx;
    private List<TilePoint>? _remaining;
    private TilePoint? _target;
    private MoveToTask? _move;
    private int _moves, _attempts, _attemptTick, _holdTicks, _placed, _unreachableInARow;
    private bool _attempting;
    /// <summary>Row tiles that held a tile before the task started: only those are "occupied"; one of ours that
    /// appears later was placed by a walk of this task.</summary>
    private HashSet<TilePoint>? _preOccupied;
    /// <summary>Support column tiles still to place (bottom first), the current target being one, and how many were.</summary>
    private readonly Queue<TilePoint> _support = new();
    private bool _targetIsSupport;
    private int _supportPlaced, _supportTriedRow = -1;
    /// <summary>clear_above (<see cref="BridgeCorridor"/>): rows above the bridge row to tunnel through, the mining walk
    /// under way, the last column cleared, and how many tiles were mined.</summary>
    private readonly int _clearAbove;
    private MineTask? _clear;
    /// <summary>clear_above: the sweep over the whole span once the row is built (<see cref="BridgeCorridor.Leftover"/>),
    /// and what it could not clear (protected tiles, tiles the mining gave up on), for the result.</summary>
    private MineTask? _sweep;
    private bool _swept;
    private string? _corridorLeft;
    private int? _lastClearedX;
    private int _cleared;
    private readonly HashSet<TilePoint> _protectedAbove = new();
    /// <summary>Times the player stepped back from the bridge's tip before placing over danger (<see cref="BridgeTip"/>).</summary>
    private int _tipRetreats;
    /// <summary>Row tiles left unattachable after the row had started: the bridge is cut off (fails the task).</summary>
    private int _cutOff;
    /// <summary>tip_guard (<see cref="BridgeTip"/>): a block on the row above the newest tile over danger, moved along
    /// as the bridge grows, so a knockback toward the open end stops against it.</summary>
    private readonly bool _tipGuard;
    private TilePoint? _guard, _guardNext;
    private bool _targetIsGuard;
    private MineTask? _unguard;
    private int _guardsPlaced;

    /// <summary>Running build (<see cref="BridgeRun"/>): the pickaxe was used last tick (a mining batch), the corridor tile
    /// aimed at, the stall watch (no tile placed or mined and no headway for <see cref="FlowPatience"/> ticks hands the
    /// next few tiles to the stop-and-place way), and how many tiles were placed while running.</summary>
    private bool _flowMining;
    private TilePoint? _flowDig;
    private int _flowIdle, _flowSig = -1, _flowOffUntil = -1, _flowPlaced;
    private float _flowBest = float.MinValue;
    private readonly bool _run;
    /// <summary>Blocks of ours found above a single row (its body rows / clear_above corridor) where none stood at the
    /// start: placed off the row (user: "it often places a block too high, which it then has to destroy"). Guard
    /// blocks (tip_guard) are meant to be there and don't count.</summary>
    private readonly HashSet<TilePoint> _misplaced = new();
    private HashSet<TilePoint>? _preAbove;
    private readonly HashSet<TilePoint> _guardTiles = new();
    public const int AboveRows = 3;
    public const int FlowPatience = 90, FlowOffTiles = 4, MaxFlowApproach = 30;

    /// <summary>seal_liquid: solid blocks may go on tiles right above water or honey (default: skipped).</summary>
    private readonly bool _sealLiquid;

    /// <summary>Skip reason for a solid block on (x, y) right above liquid the player can see: it would close the
    /// surface. Seen in play: build_platforms ran out of platforms over a lake and the row was finished with Stone
    /// Block, which sealed the surface over the Life Crystals below; the player drowned under it (the platforms beside
    /// still let a swimmer up through them).</summary>
    public const string OverLiquid = "over liquid: a solid block would seal it (use platforms, or seal_liquid: true)";

    public static bool AboveLiquid(Player p, int x, int y)
    {
        if (!WorldGen.InWorld(x, y + 1, 10)) return false;
        var t = new Observe.GameTileGrid(p).Get(x, y + 1);
        // Water/honey only: a hellbridge of blocks over lava is wanted (nobody swims up through lava).
        return t.Kind is Core.Grid.TileKind.Water or Core.Grid.TileKind.Honey || t.ThinLiquid;
    }

    private bool Seals(Player p, TilePoint t) =>
        !_sealLiquid && !_anyPlatform && TileSolidBlock(_itemType) && !_targetIsSupport && AboveLiquid(p, t.X, t.Y);

    public string Name => "build_platforms";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }

    public object? Result => new BuildResult(_itemName, _placed, Math.Max(0, _total - _placed - _skips.Count), _skips.Count,
        _skips.ByReason, _skips.Examples, _supportPlaced, _clearAbove > 0 ? _cleared : null,
        _protectedAbove.Count > 0 ? _protectedAbove.Count : null, _tipRetreats > 0 ? _tipRetreats : null,
        _guardsPlaced > 0 ? _guardsPlaced : null, _misplaced.Count, _flowPlaced, _corridorLeft);

    /// <param name="anyPlatform">Use any platform item (the first found) rather than only <paramref name="itemType"/>.</param>
    /// <param name="clearAbove">Tunnel through: mine the known terrain in this many rows above the (single) row before
    /// building each column, and replace hot row tiles (hellstone) (<see cref="BridgeCorridor"/>); 0 = off.</param>
    public BuildPlatformsTask(int itemType, bool anyPlatform, string itemName, int x1, int x2, int y, int rows, int spacing,
        int clearAbove = 0, bool tipGuard = false, bool sealLiquid = false, bool run = true)
    {
        _run = run;
        _sealLiquid = sealLiquid;
        _tipGuard = tipGuard && rows == 1;
        _clearAbove = rows == 1 ? Math.Clamp(clearAbove, 0, BridgeCorridor.MaxRows) : 0;
        _itemType = itemType;
        _anyPlatform = anyPlatform;
        _itemName = itemName;
        _x1 = Math.Min(x1, x2);
        _x2 = Math.Max(x1, x2);
        _rowYs = PlatformPlan.RowYs(y, rows, spacing);
        _total = (int)PlatformPlan.TileCount(x1, x2, rows);
        Progress = $"placed 0/{_total}";
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (p.noBuilding) return Finish(ctx, GameTaskStatus.Failed, "building isn't possible here (noBuilding)");
        if (_preOccupied == null)
        {
            _preOccupied = new HashSet<TilePoint>();
            foreach (int ry in _rowYs)
                for (int x = _x1; x <= _x2; x++)
                    if (WorldGen.InWorld(x, ry, 10) && Main.tile[x, ry].HasTile && !Main.tileCut[Main.tile[x, ry].TileType]) _preOccupied.Add(new TilePoint(x, ry));
            _preAbove = new HashSet<TilePoint>();
            if (_rowYs.Count == 1)
                for (int y = _rowYs[0] - Math.Max(AboveRows, _clearAbove); y < _rowYs[0]; y++)
                    for (int x = _x1 - 3; x <= _x2 + 3; x++)
                        if (WorldGen.InWorld(x, y, 10) && Main.tile[x, y].HasTile) _preAbove.Add(new TilePoint(x, y));
        }

        WatchAbove();

        // A few passes per tick: a placement (or skip) moves straight on to the next tile.
        for (int pass = 0; pass < 4; pass++)
        {
            // tip_guard: mine the guard block the new one replaced before going on (the body steps into its column).
            if (_unguard != null)
            {
                var us = _unguard.Tick(ctx);
                Progress = $"placed {_placed}/{_total}, moving the tip guard";
                if (us == GameTaskStatus.Running) return GameTaskStatus.Running;
                _unguard = null;
                ControlState.Pending = default;
            }
            if (_target == null && _guardNext is { } gn)
            {
                _guardNext = null;
                _target = gn;
                _targetIsGuard = true;
                _targetIsSupport = false;
                _moves = _attempts = _attemptTick = _holdTicks = 0;
                _attempting = false;
            }
            if (_target == null && !PickTarget(p))
            {
                if (_cutOff > 0)
                {
                    var (fx, fy) = StateReader.StandingTile(p);
                    return Finish(ctx, GameTaskStatus.Failed, (_placed > 0
                        ? $"the row is cut off: {_cutOff} tiles left with nothing to attach to"
                        : $"nothing to attach to: none of the row's {_cutOff} open tiles touches a block, platform or wall")
                        + $" (you are at ({fx},{fy}); knocked off the bridge?): " + Summary("stopped"));
                }
                if (_clearAbove > 0 && SweepCorridor(ctx) is { } sweeping) return sweeping;
                return Finish(ctx, GameTaskStatus.Succeeded, Summary("done")
                    + (_corridorLeft != null ? $"; CORRIDOR NOT CLEAR: {_corridorLeft}" : ""));
            }
            var t = _target!.Value;

            // A long single row is built running (BridgeRun); anything else (support columns, upper rows, the first
            // approach from off the row, a stall) the stop-and-place way below.
            int flowDir = FlowDir(ctx, p, t);
            if (flowDir == 0 && _clearAbove > 0 && !_targetIsSupport && !_targetIsGuard && ClearCorridor(ctx, p, t) is { } clearing) return clearing;
            bool hotFront = flowDir != 0 && _clearAbove > 0 && IsHot(p, t.X, t.Y);

            var tile = Main.tile[t.X, t.Y];
            if (tile.HasTile && !Main.tileCut[tile.TileType] && !hotFront)
            {
                if (_targetIsGuard)
                {
                    if (IsOurTile(tile.TileType) && _attempting) GuardPlaced(ctx, t);
                }
                else if (_targetIsSupport) { if (IsOurTile(tile.TileType)) _supportPlaced++; }
                else if (PlacedByUs(t, tile.TileType))
                {
                    _placed++;
                    if (_flowPlacing) _flowPlaced++;
                    if (_tipGuard && !_anyPlatform && TileSolidBlock(_itemType) && TipGap(ctx, p, t) > 0 && SkipReason(t.X, t.Y - 1) == null) _guardNext = new TilePoint(t.X, t.Y - 1);
                }
                else _skips.Add(t, "occupied");
                NextTarget(ctx);
                continue;
            }

            int slot = FindItemSlot(p);
            if (slot < 0)
                return Finish(ctx, GameTaskStatus.Failed, $"out of {_itemName}: " + Summary("stopped"));
            var item = p.inventory[slot];
            bool solid = item.createTile >= 0 && Main.tileSolid[item.createTile] && !Main.tileSolidTop[item.createTile];

            if (flowDir != 0) return FlowTick(ctx, p, t, flowDir, slot, item);

            if (_move != null)
            {
                var st = _move.Tick(ctx);
                if (st == GameTaskStatus.Running)
                {
                    Progress = $"placed {_placed}/{_total}, walking to {t} ({_move.Progress})";
                    return GameTaskStatus.Running;
                }
                _move = null; // finished cleanly on its own
                ControlState.Pending = default;
                // Succeeded or failed: the reach check below decides (a failed walk may still have got close enough).
            }

            bool inReach = ReachMath.InItemRange(p.position.X, p.position.Y, p.width, p.height,
                Player.tileRangeX + p.blockRange, Player.tileRangeY + p.blockRange, item.tileBoost, t.X, t.Y);
            bool overlaps = solid && ReachMath.OverlapsBody(p.position.X, p.position.Y, p.width, p.height, t.X, t.Y);
            // Over lava / a deadly drop (BridgeTip): never place from the bridge's newest tiles; step back first (at most
            // twice per tile; if no such stand exists, e.g. the first tile off a cliff, place from where it is).
            int minGap = TipGap(ctx, p, t);
            if (inReach && !overlaps && minGap > 0 && _moves < 2 && p.velocity.Y == 0f && !_attempting
                && BridgeTip.Gap(StandingAt(ctx, p), t) < minGap && MarginStand(ctx, p, t, item, solid, minGap) is { } back)
            {
                if (p.itemAnimation > 0) return Aim(t, use: false);
                _moves++;
                _tipRetreats++;
                StartMoveTo(back, tolerance: 0);
                Progress = $"placed {_placed}/{_total}, stepping back from the bridge's tip to {back}";
                return GameTaskStatus.Running;
            }
            if (!inReach || overlaps)
            {
                if (p.itemAnimation > 0) return Aim(t, use: false); // finish the swing before walking
                if (_moves >= MaxMoves)
                {
                    if (AbandonGuard(ctx) || AbandonSupport(ctx)) continue;
                    _skips.Add(t, "out of reach");
                    if (++_unreachableInARow >= MaxUnreachableInARow)
                        return Finish(ctx, GameTaskStatus.Failed, $"couldn't get within reach of {MaxUnreachableInARow} tiles in a row (last {t}): " + Summary("stopped"));
                    NextTarget(ctx);
                    continue;
                }
                _moves++;
                _attempting = false;
                StartMove(ctx, p, t, item, solid);
                Progress = $"placed {_placed}/{_total}, walking to {t}";
                return GameTaskStatus.Running;
            }

            if (!_lease.HoldNow(p, slot))
            {
                if (++_holdTicks > HoldTimeoutTicks) return Finish(ctx, GameTaskStatus.Failed, "couldn't switch to the building item (busy using another item)");
                Progress = "waiting to switch items";
                return Aim(t, use: false);
            }

            // Attempt cycle: hold "use" for AttemptTicks, then release one tick (re-triggers non-autoReuse items).
            _attempting = true;
            if (_attemptTick >= AttemptTicks)
            {
                _attemptTick = 0;
                if (++_attempts >= MaxAttempts)
                {
                    if (AbandonGuard(ctx) || AbandonSupport(ctx)) continue;
                    _skips.Add(t, "game refused to place");
                    NextTarget(ctx);
                    continue;
                }
                return Aim(t, use: false);
            }
            _attemptTick++;
            _unreachableInARow = 0;
            Progress = $"placed {_placed}/{_total}" + (_skips.Count > 0 ? $" (skipped {_skips.Count})" : "");
            return Aim(t, use: true);
        }
        return GameTaskStatus.Running;
    }

    // ---- running build (BridgeRun) ------------------------------------------------------------------------------

    /// <summary>The direction to build <paramref name="t"/> running (+1 / -1), or 0 for the stop-and-place way: a single
    /// row (no tip guard), a row tile (not a support or guard tile), the body at the row's level (standing on it, or in
    /// the air above it), ahead of it at least a body's width, and every row tile from under the body up to the one
    /// before <paramref name="t"/> already standable (fair grid): the body runs on what is built.</summary>
    private int FlowDir(GameCtx ctx, Player p, TilePoint t)
    {
        if (!_run || _rowYs.Count != 1 || _targetIsSupport || _targetIsGuard || _tipGuard || _placed < _flowOffUntil) return 0;
        var k = Kin(p);
        int rowY = _rowYs[0];
        float feet = rowY - 1;
        if (k.OnGround ? Math.Abs(k.Y - feet) > 0.2f : k.Y > feet + 0.1f || k.Y < feet - 4f) return 0;
        float centre = k.X + PlayerPhysics.HitboxWidth / 2f;
        float ahead = t.X + 0.5f - centre;
        if (Math.Abs(ahead) < 1.5f) return 0;
        int dir = ahead > 0 ? 1 : -1;
        int rear = dir > 0 ? (int)MathF.Floor(k.X) : (int)MathF.Floor(k.X + PlayerPhysics.HitboxWidth - 0.001f);
        if (Math.Abs(t.X - rear) > MaxFlowApproach) return 0;
        for (int x = rear; x != t.X; x += dir)
            if (!ctx.Grid.Get(x, rowY).IsStandable) return 0;
        return dir;
    }

    /// <summary>One tick of the running build at front tile <paramref name="t"/>: move toward the stop line, place the
    /// front tile whenever it is in reach, mine the corridor ahead (clear_above) in batches (<see cref="BridgeRun"/>).</summary>
    private GameTaskStatus FlowTick(GameCtx ctx, Player p, TilePoint t, int dir, int slot, Item item)
    {
        _move?.OnCancel(ctx);
        _move = null;
        _clear?.OnCancel(ctx);
        _clear = null;
        var k = Kin(p);
        // Over danger: never past BridgeTip's margin, and trail the front by as much as reach allows (BridgeRun.TrailX).
        int margin = TipGap(ctx, p, t) > 0 ? BridgeTip.Margin : 0;
        int pick = _clearAbove > 0 ? HeldItemLease.BestPickaxe(p) : -1;
        if (_flowDig is { } fd && !Main.tile[fd.X, fd.Y].HasTile)
        {
            _cleared++;
            _flowDig = null;
        }
        var s = BridgeRun.Decide(ctx.Grid, k, t.Y, t.X, dir, margin, _clearAbove, Reach(p, item),
            pick >= 0 ? Reach(p, p.inventory[pick]) : Reach(p, item), _flowMining, pick >= 0,
            Math.Max(0.05f, p.runSlowdown) / PlayerPhysics.TilePx, (x, y) => IsHot(p, x, y), trail: margin > 0);
        if (s.Blocked is { } bx)
            foreach (var pt in BridgeCorridor.Column(ctx.Grid, bx, t.Y, _clearAbove, (_, _) => false).Protected) _protectedAbove.Add(pt);

        // Stall watch: nothing placed or mined and no headway → the next few tiles go the stop-and-place way.
        int sig = _placed + _cleared + _skips.Count;
        float along = k.X * dir;
        if (sig != _flowSig || along > _flowBest + 0.25f)
        {
            _flowSig = sig;
            _flowBest = Math.Max(_flowBest, along);
            _flowIdle = 0;
        }
        else if (++_flowIdle > FlowPatience && p.itemAnimation == 0)
        {
            _flowIdle = 0;
            _flowOffUntil = _placed + FlowOffTiles;
            _flowMining = false;
            ControlState.Pending = default;
            Progress = $"placed {_placed}/{_total}, stopped running (no headway): placing the next tiles from a stand";
            return GameTaskStatus.Running;
        }

        if (s.Act == BridgeAct.Mine && s.Tile is { } dig)
        {
            if (!_lease.HoldNow(p, pick))
            {
                if (++_holdTicks > HoldTimeoutTicks) return Finish(ctx, GameTaskStatus.Failed, "couldn't switch to the pickaxe (busy using another item)");
                return Aim(dig, use: false, s.Key);
            }
            _holdTicks = 0;
            _flowMining = true;
            _flowDig = dig;
            NoteIfMisplaced(dig);
            Progress = $"placed {_placed}/{_total}, running, tunnelling ahead ({s.ToMine} tiles to mine in view)";
            return Aim(dig, use: true, s.Key);
        }
        if (s.Act != BridgeAct.Place)
        {
            Progress = $"placed {_placed}/{_total}, running to {t}";
            return Aim(t, use: false, s.Key);
        }
        if (!_lease.HoldNow(p, slot))
        {
            if (++_holdTicks > HoldTimeoutTicks) return Finish(ctx, GameTaskStatus.Failed, "couldn't switch to the building item (busy using another item)");
            Progress = "waiting to switch items";
            return Aim(t, use: false, s.Key);
        }
        _holdTicks = 0;
        _flowMining = false;
        _attempting = true;
        if (_attemptTick >= AttemptTicks)
        {
            _attemptTick = 0;
            if (++_attempts >= MaxAttempts)
            {
                _skips.Add(t, "game refused to place");
                NextTarget(ctx);
                return Aim(t, use: false, s.Key);
            }
            return Aim(t, use: false, s.Key);
        }
        _attemptTick++;
        _unreachableInARow = 0;
        _flowPlacing = true;
        Progress = $"placed {_placed}/{_total}, running" + (_skips.Count > 0 ? $" (skipped {_skips.Count})" : "");
        return Aim(t, use: true, s.Key);
    }

    private bool _flowPlacing;

    private static PlayerKinematics Kin(Player p) =>
        NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);

    public void OnCancel(GameCtx ctx)
    {
        _clear?.OnCancel(ctx);
        _clear = null;
        _sweep?.OnCancel(ctx);
        _sweep = null;
        _unguard?.OnCancel(ctx);
        _unguard = null;
        _move?.OnCancel(ctx);
        _move = null;
        ControlState.Pending = default;
        _lease.Restore(ctx.Player);
    }

    // ---- planning glue -----------------------------------------------------------------------------------------

    /// <summary>clear_above: before building at <paramref name="t"/>, mine what stands in the corridor of every column
    /// from the last one cleared up to <paramref name="t"/> (fair vision: known tiles only). Running while a mining walk
    /// is under way; null when the way is clear.</summary>
    private GameTaskStatus? ClearCorridor(GameCtx ctx, Player p, TilePoint t)
    {
        if (_clear != null)
        {
            var st = _clear.Tick(ctx);
            Progress = $"placed {_placed}/{_total}, tunnelling ({_clear.Progress})";
            if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
            _clear = null;
            ControlState.Pending = default;
            return null;
        }
        if (_lastClearedX == t.X) return null;
        var (px, _) = StateReader.StandingTile(p);
        var mine = new List<TilePoint>();
        foreach (int x in BridgeCorridor.ColumnsUpTo(_lastClearedX, Math.Clamp(px, _x1, _x2), t.X))
        {
            var c = BridgeCorridor.Column(ctx.Grid, x, t.Y, _clearAbove, (cx, cy) => IsHot(p, cx, cy));
            mine.AddRange(c.Mine);
            foreach (var pt in c.Protected) _protectedAbove.Add(pt);
        }
        _lastClearedX = t.X;
        foreach (var m in mine) NoteIfMisplaced(m);
        if (mine.Count == 0) return null;
        _cleared += mine.Count;
        _move?.OnCancel(ctx);
        _move = null;
        _clear = new MineTask(mine, Name, noBuildZones: AboveZone());
        Progress = $"placed {_placed}/{_total}, tunnelling {mine.Count} tiles";
        return GameTaskStatus.Running;
    }

    /// <summary>
    /// clear_above, after the last tile: one mining pass over everything still standing in the corridor of the whole span
    /// (the build only clears the columns it builds past: stretches whose row already existed kept walls and bumps), then
    /// the report of what is left (protected tiles are never touched). Returns Running while the pass goes on.
    /// </summary>
    private GameTaskStatus? SweepCorridor(GameCtx ctx)
    {
        int rowY = _rowYs[0];
        if (_sweep != null)
        {
            var st = _sweep.Tick(ctx);
            Progress = $"placed {_placed}/{_total}, clearing the corridor ({_sweep.Progress})";
            if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
            _sweep = null;
            ControlState.Pending = default;
        }
        else if (!_swept)
        {
            _swept = true;
            var todo = BridgeCorridor.Leftover(ctx.Grid, _x1, _x2, rowY, _clearAbove).Mine;
            if (todo.Count > 0)
            {
                _move?.OnCancel(ctx);
                _move = null;
                _sweep = new MineTask(todo, Name, noBuildZones: AboveZone());
                Progress = $"placed {_placed}/{_total}, clearing {todo.Count} tiles left in the corridor";
                return GameTaskStatus.Running;
            }
        }
        var left = BridgeCorridor.Leftover(ctx.Grid, _x1, _x2, rowY, _clearAbove);
        foreach (var pt in left.Protected) _protectedAbove.Add(pt);
        var parts = new List<string>();
        if (left.Protected.Count > 0)
            parts.Add($"protected (a door, furniture or a block holding one up: inspect, then open / remove by hand) at {BridgeCorridor.Ranges(left.Protected)}");
        if (left.Mine.Count > 0) parts.Add($"not mined (out of reach or too hard for the pickaxe) at {BridgeCorridor.Ranges(left.Mine)}");
        _corridorLeft = parts.Count > 0
            ? $"rows y{rowY - _clearAbove}-{rowY - 1} still hold {string.Join("; ", parts)} (x (tiles); check_bridge lists what stops a run)" : null;
        return null;
    }

    /// <summary>Hot to stand on without fire immunity (hellstone, meteorite): replaced by the bridge item.</summary>
    private static bool IsHot(Player p, int x, int y)
    {
        var tile = Main.tile[x, y];
        return tile.HasTile && TileID.Sets.TouchDamageHot[tile.TileType] && !p.fireWalk;
    }

    /// <summary>Choose the next tile (rows bottom-first, sweep order, anchored first); false when all rows are done.</summary>
    private bool PickTarget(Player p)
    {
        while (_rowIdx < _rowYs.Count)
        {
            if (_remaining == null)
            {
                var (px, _) = StateReader.StandingTile(p);
                _remaining = new List<TilePoint>();
                foreach (var t in PlatformPlan.SweepRow(_x1, _x2, _rowYs[_rowIdx], px))
                {
                    if (SkipReason(t.X, t.Y) is null && Seals(p, t)) _skips.Add(t, OverLiquid);
                    else if (SkipReason(t.X, t.Y) is not { } why || (_clearAbove > 0 && IsHot(p, t.X, t.Y))) _remaining.Add(t);
                    else if (Main.tile[t.X, t.Y].HasTile && PlacedByUs(t, Main.tile[t.X, t.Y].TileType)) _placed++;
                    else _skips.Add(t, why);
                }
            }
            if (_remaining.Count == 0)
            {
                _rowIdx++;
                _remaining = null;
                continue;
            }
            if (_support.Count > 0)
            {
                _target = _support.Dequeue();
                _targetIsSupport = true;
                _moves = _attempts = _attemptTick = _holdTicks = 0;
                _attempting = false;
                return true;
            }
            int i = PlatformPlan.NextIndex(_remaining, t => IsAnchored(t.X, t.Y));
            if (i < 0 && _supportTriedRow != _rowIdx)
            {
                _supportTriedRow = _rowIdx;
                if (SupportColumn(_remaining[0]) is { } col0 && (_remaining.Count == 1 || SupportColumn(_remaining[^1]) is not { } col1 || col0.Count <= col1.Count))
                    foreach (var c in col0) _support.Enqueue(c);
                else if (_remaining.Count > 1 && SupportColumn(_remaining[^1]) is { } col)
                    foreach (var c in col) _support.Enqueue(c);
                if (_support.Count > 0) continue;
            }
            if (i < 0)
            {
                // A single row that already has tiles of ours but whose rest can't attach: the row is cut off (a tile out
                // of reach left a gap, e.g. the player was knocked off the bridge). Seen in the engine (46): three later
                // pieces "succeeded" with 0 placed while the player sat in the lava below.
                // A single row with nothing to attach to from its first tile fails too: never "succeeded, 0 placed".
                if (_rowYs.Count == 1) _cutOff = _remaining.Count;
                foreach (var t in _remaining) _skips.Add(t, "nothing to attach to");
                _remaining.Clear();
                continue;
            }
            _target = _remaining[i];
            _targetIsSupport = false;
            _remaining.RemoveAt(i);
            _moves = _attempts = _attemptTick = _holdTicks = 0;
            _attempting = false;
            return true;
        }
        return false;
    }

    /// <summary>The support column under row tile <paramref name="t"/>, bottom first: the empty cells from right under it
    /// down to the first one that can be placed (a tile below, beside or a wall behind); null if there is none within
    /// <see cref="MaxSupport"/> rows or a cell on the way is occupied by something that doesn't anchor.</summary>
    private static List<TilePoint>? SupportColumn(TilePoint t)
    {
        for (int d = 1; d <= MaxSupport; d++)
        {
            int y = t.Y + d;
            if (!WorldGen.InWorld(t.X, y, 10)) return null;
            if (SkipReason(t.X, y) != null)
            {
                if (d == 1 || !Anchors(t.X, y)) return null;
                return Column(t.X, t.Y + 1, y - 1);
            }
            if (IsAnchored(t.X, y)) return Column(t.X, t.Y + 1, y);
        }
        return null;
    }

    private static List<TilePoint> Column(int x, int top, int bottom)
    {
        var list = new List<TilePoint>();
        for (int y = bottom; y >= top; y--) list.Add(new TilePoint(x, y));
        return list;
    }

    /// <summary>The support tile can't be placed or reached: drop the rest of the column (the row then has nothing to
    /// attach to). True when the target was a support tile.</summary>
    private bool AbandonSupport(GameCtx ctx)
    {
        if (!_targetIsSupport) return false;
        _support.Clear();
        NextTarget(ctx);
        return true;
    }

    /// <summary>tip_guard: the new guard block is down; the one it replaces (one column back) is mined next.</summary>
    private void GuardPlaced(GameCtx ctx, TilePoint g)
    {
        _guardsPlaced++;
        _guardTiles.Add(g);
        var old = _guard;
        _guard = g;
        if (old is { } o && o != g && Main.tile[o.X, o.Y].HasTile && IsOurTile(Main.tile[o.X, o.Y].TileType))
            _unguard = new MineTask(new List<TilePoint> { o }, Name);
    }

    private static bool TileSolidBlock(int itemType)
    {
        int ct = new Item(itemType).createTile;
        return ct >= 0 && Main.tileSolid[ct] && !Main.tileSolidTop[ct];
    }

    /// <summary>The guard block can't be placed or reached: go on without it. True when the target was the guard.</summary>
    private bool AbandonGuard(GameCtx ctx)
    {
        if (!_targetIsGuard) return false;
        NextTarget(ctx);
        return true;
    }

    private void NextTarget(GameCtx ctx)
    {
        _move?.OnCancel(ctx); // a walk toward the old tile's stand is no use for the next one
        _move = null;
        _target = null;
        _targetIsGuard = false;
        _attempting = false;
        _flowPlacing = false;
    }

    private void StartMove(GameCtx ctx, Player p, TilePoint t, Item item, bool solid)
    {
        // Over danger, a stand that keeps the bridge's tip ahead of the body (BridgeTip); else the usual best stand.
        int minGap = TipGap(ctx, p, t);
        if (minGap > 0 && MarginStand(ctx, p, t, item, solid, minGap) is { } safe)
        {
            StartMoveTo(safe, tolerance: 0);
            return;
        }
        var stand = PlatformPlan.BestStand(ctx.Grid, StandingAt(ctx, p), Upcoming(t), Reach(p, item), solid, preferFeetY: RowFeet);
        if (stand is { } s) StartMoveTo(s, tolerance: 1);
        else StartMoveTo(t, tolerance: 3);
    }

    private void StartMoveTo(TilePoint goal, int tolerance)
    {
        // The walk builds with the requested item only, so where it bridges along the row the row is that item.
        bool platforms = _anyPlatform || TileID.Sets.Platforms[Math.Max(0, new Item(_itemType).createTile)];
        _move = new MoveToTask(goal, allowDig: true, allowBuild: true, tolerance: tolerance, name: Name)
            { BuildOnly = Qualifies, BuildOnlyPlatforms = platforms, SealLiquid = _sealLiquid,
              NoBuildZones = AboveZone() };
        ControlState.Pending = default;
    }

    private List<TilePoint> Upcoming(TilePoint t)
    {
        var upcoming = new List<TilePoint> { t };
        if (_targetIsSupport) upcoming.AddRange(_support);
        else if (_remaining != null) upcoming.AddRange(_remaining);
        return upcoming;
    }

    private static ReachSpec Reach(Player p, Item item) =>
        new(Player.tileRangeX + p.blockRange, Player.tileRangeY + p.blockRange, item.tileBoost);

    private static TilePoint StandingAt(GameCtx ctx, Player p)
    {
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        return NavMath.StandingTile(k, ctx.Grid);
    }

    /// <summary><see cref="BridgeTip.Margin"/> when row tile <paramref name="t"/> hangs over lava or a deadly drop
    /// (a support column tile never: it is placed from below), else 0.</summary>
    private int TipGap(GameCtx ctx, Player p, TilePoint t) =>
        !_targetIsSupport && !_targetIsGuard && !p.noFallDmg && BridgeTip.Dangerous(ctx.Grid, t.X, t.Y, FallBreak.SafeFallRows(p.extraFall) - 4) ? BridgeTip.Margin : 0;

    private TilePoint? MarginStand(GameCtx ctx, Player p, TilePoint t, Item item, bool solid, int minGap) =>
        PlatformPlan.BestStand(ctx.Grid, StandingAt(ctx, p), Upcoming(t), Reach(p, item), solid, minGap: minGap, preferFeetY: RowFeet);

    /// <summary>A single row's standing level (feet on the row) for row tiles; null for support / guard tiles and floors.</summary>
    private int? RowFeet => _rowYs.Count == 1 && !_targetIsSupport && !_targetIsGuard ? _rowYs[0] - 1 : null;

    private GameTaskStatus Aim(TilePoint t, bool use, int key = 0)
    {
        ControlState.Pending = default(ControlIntent) with { UseItem = use, CursorTile = t, Left = key < 0, Right = key > 0 };
        return GameTaskStatus.Running;
    }

    /// <summary>A tile about to be mined above the row: one of ours that wasn't there at the start → misplaced.</summary>
    private void NoteIfMisplaced(TilePoint t)
    {
        if (_preAbove == null || _rowYs.Count != 1 || t.Y >= _rowYs[0] || _preAbove.Contains(t) || _guardTiles.Contains(t)) return;
        var tile = Main.tile[t.X, t.Y];
        if (!tile.HasTile || !IsOurTile(tile.TileType)) return;
        if (_misplaced.Add(t))
        {
            Observe.PlayMetricsHost.M.NoteMisplaced();
            LlmPlayerMod.Log($"build_platforms: a block of ours above the row at {t} (row {_rowYs[0]}), mined again");
        }
    }

    /// <summary>Every 10 ticks: blocks of ours that appeared above the row (by a walk's climb, a stray aim) are watched;
    /// one that disappears was mined again (by a walk's dig too) → misplaced.</summary>
    private void WatchAbove(bool final = false)
    {
        if (_preAbove == null || _rowYs.Count != 1) return;
        if (!final && ++_watchTick % 10 != 0) return;
        var now = new HashSet<TilePoint>();
        for (int y = _rowYs[0] - Math.Max(AboveRows, _clearAbove); y < _rowYs[0]; y++)
            for (int x = _x1 - 3; x <= _x2 + 3; x++)
            {
                var pt = new TilePoint(x, y);
                if (!WorldGen.InWorld(x, y, 10) || _preAbove.Contains(pt) || _guardTiles.Contains(pt)) continue;
                var tile = Main.tile[x, y];
                if (tile.HasTile && IsOurTile(tile.TileType)) now.Add(pt);
            }
        foreach (var pt in _oursAbove)
            if (!now.Contains(pt) && _misplaced.Add(pt))
            {
                Observe.PlayMetricsHost.M.NoteMisplaced();
                LlmPlayerMod.Log($"build_platforms: a block of ours above the row at {pt} (row {_rowYs[0]}) was mined again");
            }
        _oursAbove.Clear();
        _oursAbove.UnionWith(now);
    }

    private int _watchTick;

    /// <summary>The rows above a single row (the body's rows / the clear_above corridor) over the row's span: no walk of
    /// this task (its own, or a corridor-mining one) ever builds there. Seen in play: "it often places a block too high,
    /// which it then has to destroy" (a walk's climb with the bridge item; clear_above then mined it).</summary>
    private TileRect[]? AboveZone() => _rowYs.Count == 1
        ? new[] { new TileRect(_x1 - 3, _rowYs[0] - Math.Max(AboveRows, _clearAbove), _x2 + 3, _rowYs[0] - 1) } : null;
    private readonly HashSet<TilePoint> _oursAbove = new();

    /// <summary>At the end: blocks of ours left standing above the row also count as misplaced.</summary>
    private void ScanAbove()
    {
        WatchAbove(final: true);
        if (_preAbove == null || _rowYs.Count != 1) return;
        for (int y = _rowYs[0] - Math.Max(AboveRows, _clearAbove); y < _rowYs[0]; y++)
            for (int x = _x1 - 3; x <= _x2 + 3; x++)
            {
                var pt = new TilePoint(x, y);
                if (!WorldGen.InWorld(x, y, 10) || _preAbove.Contains(pt) || _guardTiles.Contains(pt)) continue;
                var tile = Main.tile[x, y];
                if (tile.HasTile && IsOurTile(tile.TileType) && _misplaced.Add(pt))
                {
                    Observe.PlayMetricsHost.M.NoteMisplaced();
                    LlmPlayerMod.Log($"build_platforms: a block of ours left above the row at {pt} (row {_rowYs[0]})");
                }
            }
    }

    private string Summary(string verb) =>
        $"{verb}: placed {_placed}/{_total}, {Math.Max(0, _total - _placed - _skips.Count)} remaining" +
        (_supportPlaced > 0 ? $", {_supportPlaced} support tiles" : "") +
        (_skips.Count > 0 ? $", skipped {_skips.Count} ({_skips.Summary()})" : "");

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string reason)
    {
        ScanAbove();
        Reason = reason;
        Progress = $"placed {_placed}/{_total}";
        OnCancel(ctx);
        return status;
    }

    // ---- game facts --------------------------------------------------------------------------------------------

    /// <summary>The tile at <paramref name="t"/> is the requested kind and was placed during this task (by the attempt
    /// at it, or by a walk bridging along the row).</summary>
    private bool PlacedByUs(TilePoint t, int type) =>
        IsOurTile(type) && (_attempting && _target == t || _preOccupied?.Contains(t) == false);

    private bool IsOurTile(int type) =>
        _anyPlatform ? TileID.Sets.Platforms[type] : new Item(_itemType).createTile == type;

    /// <summary>The held item if it qualifies, else the first qualifying inventory slot; -1 if none left.</summary>
    private int FindItemSlot(Player p)
    {
        if (Qualifies(p.inventory[p.selectedItem])) return p.selectedItem;
        for (int i = 0; i < 58; i++)
            if (Qualifies(p.inventory[i])) return i;
        return -1;
    }

    private bool Qualifies(Item it) => !it.IsAir && (_anyPlatform ? HeldItemLease.IsPlatform(it) : it.type == _itemType);

    /// <summary>Why a tile can't be built on right now (null = it can): occupied by a tile (cuttable plants don't count:
    /// placing replaces them), or inside a housed town NPC's room (Protection.HouseRooms: building there could wall
    /// the NPC in or break its housing).</summary>
    public static string? SkipReason(int x, int y)
    {
        if (!WorldGen.InWorld(x, y, 10)) return "outside the world";
        var tile = Main.tile[x, y];
        if (tile.HasTile && !Main.tileCut[tile.TileType])
            return TileClass.IsProtectedType(tile.TileType) ? "protected object" : "occupied";
        if (Protection.RoomAt(x, y) is { } room) return $"protected ({room.Owner}'s house)";
        return null;
    }

    /// <summary>
    /// Vanilla's anchor rule for blocks and platforms (Player.PlaceThing_Tiles_BlockPlacementForAssortedThings, generic
    /// branch): a neighbour (left/right/up/down) that is an active solid tile (platforms count), beam, rope or minecart
    /// track, or has a wall; or a wall behind the target itself.
    /// </summary>
    public static bool IsAnchored(int x, int y)
    {
        if (!WorldGen.InWorld(x, y, 2)) return false;
        if (Main.tile[x, y].WallType > 0) return true;
        return Anchors(x + 1, y) || Anchors(x - 1, y) || Anchors(x, y + 1) || Anchors(x, y - 1);
    }

    private static bool Anchors(int x, int y)
    {
        var t = Main.tile[x, y];
        if (t.WallType > 0) return true;
        if (!t.HasTile) return false;
        int type = t.TileType;
        return Main.tileSolid[type] || TileID.Sets.IsBeam[type] || Main.tileRope[type] || type == TileID.MinecartTrack;
    }
}
