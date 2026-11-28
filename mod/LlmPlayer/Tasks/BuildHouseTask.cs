using LlmPlayer.Control;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Inventory;
using LlmPlayer.Core.Build;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Interact;
using LlmPlayer.Observe;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>Crafts to do at the work bench build_house placed itself (step <see cref="HousePart.Bench"/>), and the
/// house's frame/wall counts and the parts already standing to re-check the bill of materials with afterwards.</summary>
public sealed record BenchCrafting(IReadOnlyList<CraftOrder> Orders, int FrameBlocks, int BackWalls, HouseHave? Have = null);

/// <summary>What build_house reports in the task's <c>result</c>.</summary>
/// <param name="SpawnSet">place_bed: whether the spawn point was set at the new bed (null without place_bed).</param>
/// <param name="Spawn">place_bed: vanilla's message, or why the spawn wasn't set.</param>
/// <param name="Hint">A next step worth knowing (e.g. you carry a Bed: rerun with place_bed).</param>
public sealed record HouseResult(int X, int Y, int Width, int Height, string Door, bool Valid, string? Reason,
    Dictionary<string, int> Placed, int Skipped, Dictionary<string, int> SkippedReasons, bool ExitedThroughDoor, HousingVerdict? Housing,
    bool? SpawnSet = null, string? Spawn = null, string? Hint = null);

/// <summary>
/// build_house: place a whole house the way a player builds one: walk inside the plot, hold each item, aim at each
/// tile and use it. Every tile, wall and piece of furniture goes through vanilla ItemCheck/PlaceThing (reach, anchors,
/// item consumed); nothing is set directly.
/// <list type="bullet">
/// <item>First, natural bumps inside the plot, decoration and platforms in the way (or in frame positions, to be
/// replaced by blocks) are mined (<see cref="HouseSite"/>).</item>
/// <item>Without a Work Bench in range, a work bench is placed beside the house first (<see cref="HousePart.Bench"/>);
/// the player then walks next to it and crafts the rest (<see cref="BenchCrafting"/>) with the real recipes.</item>
/// <item>Order from <see cref="HousePlan.Steps"/>: frame (floor, far wall, ceiling, door-side wall hanging from it),
/// flatten (half blocks / slopes in the frame hammered to full blocks with the best hammer: the game refuses a door or
/// furniture on a shaped block), door, background walls, table, chair, torch. The command checked the site and the bill of materials and did any
/// crafting before starting.</item>
/// <item>The player stands inside on the floor (<see cref="HousePlan.InsideStand"/>), on the spot that reaches the next
/// tile and the most following ones; the first walk there may dig/build, every later walk may not (it would break or
/// clutter the house). The door gap stays open until the door goes in, then <see cref="MoveToTask"/> opens and closes
/// the door itself.</item>
/// <item>A frame tile, the door or a piece of furniture that can't be placed fails the task (the house couldn't be valid);
/// a background wall or the bed that can't be placed is skipped and reported.</item>
/// <item>Flattening (<see cref="FlattenPolicy"/>): one hammer swing per press of the use button, released in between
/// (vanilla pounds once per press); a block that doesn't get flat within a shape cycle is mined and replaced by a full
/// block (a frame step inserted right after).</item>
/// <item>place_bed: the bed goes in last; while still inside with the door shut, if vanilla calls the house valid, the
/// bed is right-clicked to set the spawn point (<see cref="BedAccess.SetSpawn"/>).</item>
/// <item>Finally the player walks out through the door (closing it behind) and vanilla's housing query
/// (<see cref="Housing.Query"/>) decides: Succeeded when the house is valid, else Failed with vanilla's reason. The
/// result carries the counts either way.</item>
/// </list>
/// </summary>
public sealed class BuildHouseTask : IGameTask<GameCtx>
{
    public const int MaxAttempts = 3, AttemptTicks = 20, MaxMoves = 3, HoldTimeoutTicks = 300;

    private enum Phase { Build, Spawn, Exit, Done }

    private readonly HouseLayout _l;
    private readonly List<HouseStep> _steps;
    private readonly bool _canExit;
    private readonly HeldItemLease _lease = new();
    private readonly SkipReport _skips = new();
    private readonly Dictionary<string, int> _placed = new();

    private Phase _phase = Phase.Build;
    private int _idx, _moves, _attempts, _attemptTick, _holdTicks, _placedTotal;
    private bool _attempting, _exited;
    private MoveToTask? _move;
    private HousingVerdict? _verdict;

    public string Name => "build_house";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }

    public object? Result => new HouseResult(_l.X, _l.FloorY, _l.Width, _l.Height, _l.Door == DoorSide.Left ? "left" : "right",
        _verdict?.Valid ?? false, _verdict is { Valid: false } v ? v.Message : null, new Dictionary<string, int>(_placed),
        _skips.Count, _skips.ByReason, _exited, _verdict, _placeBed ? _spawnSet ?? false : null, _spawnNote,
        _verdict is { Valid: true } ? _hint : null);

    private MineTask? _clear;
    private BenchCrafting? _benchCrafts;
    private int _benchMoves;

    private readonly bool _placeBed;
    private readonly string? _hint;
    private bool? _spawnSet;
    private string? _spawnNote;
    private int _spawnWalks;

    // Flattening one block (FlattenPolicy): swings, swings that changed nothing, the current swing/release, the
    // shape before the swing; _replace mines a block that won't get flat.
    private int _swings, _deadSwings, _swingTicks, _releasedTicks = FlattenPolicy.ReleaseTicks, _pressTicks, _shapeBefore;
    private MineTask? _replace;

    /// <param name="clearFirst">Natural decoration (rock piles, dye plants), small ground bumps and platforms in the
    /// plot to mine before building, top-down.</param>
    /// <param name="benchCrafts">Crafts to do right after the <see cref="HousePart.Bench"/> step.</param>
    /// <param name="placeBed">A bed step is in <paramref name="steps"/>: set the spawn there once the house is valid.</param>
    /// <param name="hint">Reported in the result when the house is valid.</param>
    /// <param name="rerun">Much of the house already stands (an earlier partial build): no walk may dig or build,
    /// the first one included (it would cut through the walls instead of using the door).</param>
    public BuildHouseTask(HouseLayout layout, List<HouseStep> steps, bool canExit, List<TilePoint>? clearFirst = null,
        BenchCrafting? benchCrafts = null, bool placeBed = false, string? hint = null, bool rerun = false)
    {
        if (rerun) _placedTotal = 1;
        _placeBed = placeBed;
        _hint = hint;
        _benchCrafts = benchCrafts;
        if (clearFirst is { Count: > 0 }) _clear = new MineTask(clearFirst, "build_house");
        _l = layout;
        _steps = steps;
        _canExit = canExit;
        Progress = $"0/{_steps.Count} steps";
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (p.noBuilding) return Finish(ctx, GameTaskStatus.Failed, "building isn't possible here (noBuilding)");
        if (_clear != null)
        {
            var cs = _clear.Tick(ctx);
            Progress = $"clearing the plot ({_clear.Progress})";
            if (cs == GameTaskStatus.Running) return GameTaskStatus.Running;
            string? why = _clear.Reason;
            _clear = null;
            if (cs == GameTaskStatus.Failed) return Finish(ctx, GameTaskStatus.Failed, $"couldn't clear the plot: {why}");
        }
        if (_replace != null)
        {
            var rs = _replace.Tick(ctx);
            Progress = $"{_idx}/{_steps.Count} steps: mining {_steps[_idx].Target} to replace it with a full block ({_replace.Progress})";
            if (rs == GameTaskStatus.Running) return GameTaskStatus.Running;
            string? why = _replace.Reason;
            _replace = null;
            ControlState.Pending = default;
            if (rs == GameTaskStatus.Failed)
                return Finish(ctx, GameTaskStatus.Failed, $"couldn't hammer {_steps[_idx].Target} flat and mining it to replace it failed: {why} (placed {Summary()})");
            var t = _steps[_idx].Target;
            _placed["replaced shaped block"] = _placed.GetValueOrDefault("replaced shaped block") + 1;
            _attempting = false;
            NextStep(ctx);
            _steps.Insert(_idx, new HouseStep(HousePart.Frame, t)); // a full block in its place, right away
        }
        return _phase switch
        {
            Phase.Build => TickBuild(ctx, p),
            Phase.Spawn => TickSpawn(ctx, p),
            Phase.Exit => TickExit(ctx),
            _ => Conclude(ctx),
        };
    }

    // ---- building ----------------------------------------------------------------------------------------------

    private GameTaskStatus TickBuild(GameCtx ctx, Player p)
    {
        for (int pass = 0; pass < 4; pass++)
        {
            if (_idx >= _steps.Count)
            {
                _lease.Restore(p);
                ControlState.Pending = default;
                _phase = _placeBed ? Phase.Spawn : _canExit ? Phase.Exit : Phase.Done;
                return GameTaskStatus.Running;
            }
            var step = _steps[_idx];
            if (IsDone(step))
            {
                if (_attempting)
                {
                    string key = PartName(step.Part);
                    _placed[key] = _placed.GetValueOrDefault(key) + 1;
                    if (step.Part != HousePart.Bench) _placedTotal++; // the bench is outside: the first walk in may still dig
                    _attempting = false;
                }
                if (step.Part == HousePart.Bench && _benchCrafts != null)
                {
                    var bs = CraftAtBench(ctx, p, step.Target);
                    if (bs != null) return bs.Value;
                }
                NextStep(ctx);
                continue;
            }
            if (BlockedBy(step) is { } what)
            {
                if (step.Part is HousePart.BackWall or HousePart.Bed) { _skips.Add(step.Target, what); NextStep(ctx); continue; }
                return Finish(ctx, GameTaskStatus.Failed, $"{PartName(step.Part)} at {step.Target} is blocked by {what}");
            }

            int slot = HouseItems.SlotFor(p, step.Part);
            if (slot < 0) return Finish(ctx, GameTaskStatus.Failed, $"out of {Needed(step.Part)} (placed {Summary()})");
            var item = p.inventory[slot];
            bool solid = step.Part == HousePart.Frame;
            bool tool = step.Part == HousePart.Flatten;
            var aim = Aim(step);

            if (_move != null)
            {
                var st = _move.Tick(ctx);
                if (st == GameTaskStatus.Running)
                {
                    Progress = $"{_idx}/{_steps.Count} steps, walking ({_move.Progress})";
                    return GameTaskStatus.Running;
                }
                _move = null;
                ControlState.Pending = default;
            }

            int range = tool ? 0 : p.blockRange; // vanilla adds blockRange for every item that places a tile or wall
            bool inReach = ReachMath.InItemRange(p.position.X, p.position.Y, p.width, p.height,
                Player.tileRangeX + range, Player.tileRangeY + range, item.tileBoost, aim.X, aim.Y);
            bool overlaps = solid && ReachMath.OverlapsBody(p.position.X, p.position.Y, p.width, p.height, aim.X, aim.Y);
            if (!inReach || overlaps)
            {
                if (p.itemAnimation > 0) return AimAt(aim, use: false);
                if (_moves >= MaxMoves)
                {
                    if (step.Part is HousePart.BackWall or HousePart.Bed) { _skips.Add(step.Target, "out of reach"); NextStep(ctx); continue; }
                    return Finish(ctx, GameTaskStatus.Failed, $"couldn't get within reach of the {PartName(step.Part)} at {aim} (placed {Summary()})");
                }
                _moves++;
                _attempting = false;
                StartMove(ctx, p, item, solid, range);
                Progress = $"{_idx}/{_steps.Count} steps, walking to place the {PartName(step.Part)} at {aim}";
                return GameTaskStatus.Running;
            }

            if (!_lease.Hold(p, slot))
            {
                if (++_holdTicks > HoldTimeoutTicks) return Finish(ctx, GameTaskStatus.Failed, "couldn't switch to the building item (busy using another item)");
                Progress = "waiting to switch items";
                return AimAt(aim, use: false);
            }

            _attempting = true;
            if (tool)
            {
                if (TickFlatten(ctx, p, aim) is { } fs) return fs;
                continue;
            }
            if (_attemptTick >= AttemptTicks)
            {
                _attemptTick = 0;
                if (++_attempts >= MaxAttempts)
                {
                    if (step.Part is HousePart.BackWall or HousePart.Bed) { _skips.Add(step.Target, "game refused to place"); NextStep(ctx); continue; }
                    string why = ShapedFloorUnder(step) is { } sh
                        ? $"the floor block at {sh} is a half block or slope: furniture and doors need full blocks"
                        : step.Part == HousePart.Door && PlatformAnchor() is { } pa
                        ? $"the tile at {pa} next to the doorway is a platform: doors need solid blocks above and below"
                        : "something in the way, or nothing to attach to";
                    return Finish(ctx, GameTaskStatus.Failed,
                        $"the game refused to place the {PartName(step.Part)} ({item.Name}) at {aim} after {MaxAttempts} attempts " +
                        $"({why}); placed {Summary()}");
                }
                return AimAt(Aim(step), use: false);
            }
            _attemptTick++;
            Progress = $"{_idx}/{_steps.Count} steps: placing the {PartName(step.Part)}";
            return AimAt(aim, use: true);
        }
        return GameTaskStatus.Running;
    }

    /// <summary>
    /// One tick of hammering the shaped block at <paramref name="aim"/> (the hammer is held, in reach): press for one
    /// swing, release until it's over, count swings and whether they changed the shape (<see cref="FlattenPolicy"/>).
    /// Null when the step is over (skipped) and the caller goes on with the next one.
    /// </summary>
    private GameTaskStatus? TickFlatten(GameCtx ctx, Player p, TilePoint aim)
    {
        var tile = Main.tile[aim.X, aim.Y];
        int shape = tile.IsHalfBlock ? 5 : (int)tile.Slope;
        if (p.itemAnimation > 0)
        {
            _swingTicks++;
            _pressTicks = 0;
        }
        else if (_swingTicks > 0)
        {
            _swings++;
            _deadSwings = shape == _shapeBefore ? _deadSwings + 1 : 0;
            _swingTicks = 0;
            _releasedTicks = 0;
        }
        var act = FlattenPolicy.Next(!tile.HasTile || (!tile.IsHalfBlock && tile.Slope == SlopeType.Solid), _swings, _deadSwings,
            _swingTicks, _releasedTicks, HeldItemLease.BestPickaxe(p) >= 0);
        Progress = $"{_idx}/{_steps.Count} steps: hammering {aim} flat (swing {_swings + 1})";
        switch (act)
        {
            case FlattenAction.Swing:
                if (_swingTicks == 0)
                {
                    if (_pressTicks == 0) _shapeBefore = shape;
                    if (++_pressTicks > FlattenPolicy.PressTicks)
                    {
                        // The swing never started: count it as a swing that changed nothing.
                        _swings++;
                        _deadSwings++;
                        _pressTicks = _releasedTicks = 0;
                        return AimAt(aim, use: false);
                    }
                }
                return AimAt(aim, use: true);
            case FlattenAction.Release:
                if (_swingTicks == 0) _releasedTicks++;
                return AimAt(aim, use: false);
            case FlattenAction.Replace:
                ControlState.Pending = default;
                _lease.Restore(p);
                _replace = new MineTask(new List<TilePoint> { aim }, Name);
                Progress = $"{_idx}/{_steps.Count} steps: {aim} won't hammer flat ({_swings} swings), mining it to put a full block there";
                return GameTaskStatus.Running;
            case FlattenAction.GiveUp:
                // Not fatal by itself; a door or furniture on it fails later, with the reason.
                _skips.Add(aim, "couldn't hammer flat (and no pickaxe to replace it)");
                NextStep(ctx);
                return null;
            default:
                return GameTaskStatus.Running; // flat: the next tick's IsDone moves on
        }
    }

    private void NextStep(GameCtx ctx)
    {
        _move?.OnCancel(ctx);
        _move = null;
        _idx++;
        _moves = _attempts = _attemptTick = _holdTicks = 0;
        _attempting = false;
        _swings = _deadSwings = _swingTicks = _pressTicks = 0;
        _releasedTicks = FlattenPolicy.ReleaseTicks;
    }

    /// <summary>The tile to aim at. A door is tried at its middle tile first, then the top and the bottom (vanilla
    /// picks the door's origin row from the cursor and its anchors). A bed is tried at its second column, then its
    /// third (in case the game anchors a bed facing the other way on its other middle column).</summary>
    private TilePoint Aim(HouseStep step) => step.Part switch
    {
        HousePart.Door => _l.DoorTiles[new[] { 1, 0, 2 }[_attempts % 3]],
        HousePart.Bed => new TilePoint(step.Target.X + (_attempts % 2), step.Target.Y),
        _ => step.Target,
    };

    private void StartMove(GameCtx ctx, Player p, Item item, bool solid, int range)
    {
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        var here = NavMath.StandingTile(k, ctx.Grid);
        var upcoming = new List<TilePoint> { Aim(_steps[_idx]) };
        for (int i = _idx + 1; i < _steps.Count && upcoming.Count < 8; i++)
            if (_steps[i].Part == _steps[_idx].Part) upcoming.Add(_steps[i].Target);
        var reach = new ReachSpec(Player.tileRangeX + range, Player.tileRangeY + range, item.tileBoost);
        var stand = HousePlan.InsideStand(_l, here, upcoming, reach, solid, s => Pathfinder.CanStand(ctx.Grid, s))
                    ?? (upcoming[0].Y == _l.FloorY || _steps[_idx].Part == HousePart.Bench
                        ? PlatformPlan.BestStand(ctx.Grid, here, upcoming, reach, solid) : null);
        // Before anything is placed the walk may dig and build to get to the plot; afterwards it must not touch the house.
        bool free = _placedTotal == 0;
        _move = stand is { } s
            ? new MoveToTask(s, allowDig: free, allowBuild: free, tolerance: 0, name: Name)
            : new MoveToTask(_l.CheckTile, allowDig: free, allowBuild: free, tolerance: 1, name: Name);
        ControlState.Pending = default;
    }

    private GameTaskStatus AimAt(TilePoint t, bool use)
    {
        ControlState.Pending = default(ControlIntent) with { UseItem = use, CursorTile = t };
        return GameTaskStatus.Running;
    }

    /// <summary>
    /// Right after the work bench is placed: walk next to it if it isn't in crafting range (vanilla AdjTiles), craft
    /// the bench crafts, re-check the bill. Null when done (go on with the next step), else the status to return.
    /// </summary>
    private GameTaskStatus? CraftAtBench(GameCtx ctx, Player p, TilePoint bench)
    {
        if (_move != null)
        {
            var st = _move.Tick(ctx);
            if (st == GameTaskStatus.Running)
            {
                Progress = $"walking to the work bench at {bench} to craft ({_move.Progress})";
                return GameTaskStatus.Running;
            }
            _move = null;
            ControlState.Pending = default;
        }
        _lease.Restore(p);
        p.AdjTiles();
        if (!p.adjTile[TileID.WorkBenches])
        {
            if (_benchMoves++ >= MaxMoves)
                return Finish(ctx, GameTaskStatus.Failed, $"placed a work bench at {bench} but couldn't get within crafting range of it");
            _move = new MoveToTask(bench, allowDig: false, allowBuild: false, tolerance: 1, name: Name);
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        var orders = _benchCrafts!.Orders;
        var crafted = new List<string>();
        try
        {
            foreach (var order in orders)
            {
                var r = Crafting.Craft(p, order.Item, order.Times);
                crafted.Add($"{r.Item} x{r.Crafted}");
                if (r.Reason != null)
                    return Finish(ctx, GameTaskStatus.Failed, $"crafting {order.Item} x{order.Times} at the new work bench stopped: {r.Reason} " +
                        $"(crafted: {string.Join(", ", crafted)})");
            }
        }
        catch (CommandError e)
        {
            return Finish(ctx, GameTaskStatus.Failed, $"crafting at the new work bench failed: {e.Message} (crafted: {(crafted.Count == 0 ? "nothing" : string.Join(", ", crafted))})");
        }
        var after = HouseMaterials.Plan(_benchCrafts.FrameBlocks, _benchCrafts.BackWalls, HouseItems.Stock(p), _benchCrafts.Have);
        if (!after.Ok || after.Crafts.Count > 0 || after.BenchCrafts.Count > 0)
            return Finish(ctx, GameTaskStatus.Failed, $"still short after crafting at the new work bench ({string.Join(", ", crafted)}): " +
                (after.Ok ? string.Join(", ", after.Crafts.Concat(after.BenchCrafts).Select(c => $"{c.Item} x{c.Times}")) : after.MissingText()));
        _benchCrafts = null;
        return null;
    }

    // ---- spawn at the new bed ----------------------------------------------------------------------------------

    /// <summary>place_bed: still inside with the door shut, right-click the bed if vanilla calls the house valid (a
    /// bed only sets the spawn in valid housing). Never fails the house: the outcome goes into the result.</summary>
    private GameTaskStatus TickSpawn(GameCtx ctx, Player p)
    {
        if (_move != null)
        {
            var st = _move.Tick(ctx);
            if (st == GameTaskStatus.Running)
            {
                Progress = $"walking to the bed to set the spawn ({_move.Progress})";
                return GameTaskStatus.Running;
            }
            _move = null;
            ControlState.Pending = default;
        }
        BedRef? bed = null;
        foreach (var t in _l.InteriorTiles())
            if (BedAccess.Resolve(t.X, t.Y) is { } b) { bed = b; break; }
        if (bed is not { } bd) return SpawnDone(false, "no bed in the house (it couldn't be placed)");
        var verdict = Housing.Query(_l.CheckTile.X, _l.CheckTile.Y);
        if (!verdict.Valid) return SpawnDone(false, $"spawn not set: the house isn't valid yet ({verdict.Message})");
        if (BedAccess.ClickTile(p, bd) is { } click)
        {
            var (ok, msg, _, _) = BedAccess.SetSpawn(p, click.X, click.Y);
            return SpawnDone(ok, ok ? msg : $"spawn not set: {msg}");
        }
        if (_spawnWalks++ >= 2) return SpawnDone(false, $"spawn not set: couldn't get within reach of the bed at ({bd.X},{bd.Y}); use_bed it");
        _move = new MoveToTask(new TilePoint(bd.X + 1, bd.Y + 1), allowDig: false, allowBuild: false, tolerance: 1, name: Name);
        return GameTaskStatus.Running;
    }

    private GameTaskStatus SpawnDone(bool ok, string note)
    {
        _spawnSet = ok;
        _spawnNote = note;
        ControlState.Pending = default;
        _phase = _canExit ? Phase.Exit : Phase.Done;
        return GameTaskStatus.Running;
    }

    // ---- leaving and checking ----------------------------------------------------------------------------------

    private GameTaskStatus TickExit(GameCtx ctx)
    {
        _move ??= new MoveToTask(_l.OutsideStand, allowDig: false, allowBuild: false, tolerance: 0, name: Name);
        var st = _move.Tick(ctx);
        if (st == GameTaskStatus.Running)
        {
            Progress = $"walking out through the door ({_move.Progress})";
            return GameTaskStatus.Running;
        }
        _exited = st == GameTaskStatus.Succeeded;
        _move = null;
        ControlState.Pending = default;
        CloseDoorIfOpen(ctx.Player);
        _phase = Phase.Done;
        return GameTaskStatus.Running;
    }

    /// <summary>An open door lets the room check leak out: close it like a right-click if the walk left it open.</summary>
    private void CloseDoorIfOpen(Player p)
    {
        foreach (var t in _l.DoorTiles)
        {
            var tile = Main.tile[t.X, t.Y];
            if (tile.HasTile && TileID.Sets.CloseDoorID[tile.TileType] != -1 && DoorActions.InReach(p, t.X, t.Y))
            {
                DoorActions.TryClose(p, t.X, t.Y);
                return;
            }
        }
    }

    private GameTaskStatus Conclude(GameCtx ctx)
    {
        _verdict = Housing.Query(_l.CheckTile.X, _l.CheckTile.Y);
        string exit = _canExit ? (_exited ? "" : " (couldn't walk out through the door)") : " (no room to stand outside the door)";
        string skipped = _skips.Count > 0 ? $"; skipped {_skips.Count} ({_skips.Summary()})" : "";
        string spawn = _spawnNote != null ? $"; bed: {_spawnNote}" : "";
        string hint = _hint != null ? $". Tip: {_hint}" : "";
        return _verdict.Valid
            ? Finish(ctx, GameTaskStatus.Succeeded, $"house built at ({_l.X},{_l.FloorY}): {_verdict.Message}{exit}{skipped}{spawn}{hint}")
            : Finish(ctx, GameTaskStatus.Failed, $"house built at ({_l.X},{_l.FloorY}) but vanilla says: {_verdict.Message}{exit}{skipped}");
    }

    public void OnCancel(GameCtx ctx)
    {
        _clear?.OnCancel(ctx);
        _replace?.OnCancel(ctx);
        _replace = null;
        _move?.OnCancel(ctx);
        _move = null;
        ControlState.Pending = default;
        _lease.Restore(ctx.Player);
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string reason)
    {
        Reason = reason;
        Progress = $"{Math.Min(_idx, _steps.Count)}/{_steps.Count} steps";
        OnCancel(ctx);
        return status;
    }

    // ---- game facts --------------------------------------------------------------------------------------------

    private bool IsDone(HouseStep s)
    {
        if (s.Part == HousePart.Door)
            return _l.DoorTiles.Any(t => Main.tile[t.X, t.Y] is { HasTile: true } tile && IsIn(TileID.Sets.RoomNeeds.CountsAsDoor, tile.TileType));
        var tile = Main.tile[s.Target.X, s.Target.Y];
        return s.Part switch
        {
            // A platform is "solid" too but isn't frame: it's mined and replaced (doors don't anchor to it).
            HousePart.Frame => tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType],
            HousePart.Bench => IsBenchAt(s.Target) || IsBenchAt(new TilePoint(s.Target.X + 1, s.Target.Y)),
            HousePart.BackWall => tile.WallType != WallID.None && Main.wallHouse[tile.WallType],
            HousePart.Table => tile.HasTile && IsIn(TileID.Sets.RoomNeeds.CountsAsTable, tile.TileType),
            HousePart.Chair => tile.HasTile && IsIn(TileID.Sets.RoomNeeds.CountsAsChair, tile.TileType),
            HousePart.Torch => tile.HasTile && IsIn(TileID.Sets.RoomNeeds.CountsAsTorch, tile.TileType),
            HousePart.Flatten => !tile.HasTile || (!tile.IsHalfBlock && tile.Slope == SlopeType.Solid),
            HousePart.Bed => _l.InteriorTiles().Any(t => Main.tile[t.X, t.Y] is { HasTile: true } bt && BedAccess.IsBed(bt.TileType)),
            _ => false,
        };
    }

    private static bool IsBenchAt(TilePoint t) => Main.tile[t.X, t.Y] is { HasTile: true } tile && tile.TileType == TileID.WorkBenches;

    /// <summary>Something else took the spot since the site check (cuttable plants don't count: placing replaces them).</summary>
    private string? BlockedBy(HouseStep s)
    {
        if (s.Part == HousePart.BackWall)
        {
            var w = Main.tile[s.Target.X, s.Target.Y];
            return w.WallType != WallID.None && !Main.wallHouse[w.WallType] ? "a natural wall" : null;
        }
        if (s.Part is HousePart.Door or HousePart.Flatten) return null; // door: its own tiles are checked by IsDone; vanilla decides the rest
        var t = Main.tile[s.Target.X, s.Target.Y];
        return t.HasTile && !Main.tileCut[t.TileType] ? TileClass.Name(t.TileType) : null;
    }

    private static bool IsIn(int[] set, int type) => Array.IndexOf(set, type) >= 0;

    /// <summary>A door anchor (above / below the doorway) that is a platform rather than a solid block, or null.</summary>
    private TilePoint? PlatformAnchor()
    {
        foreach (var a in HousePlan.DoorAnchors(_l))
        {
            var t = Main.tile[a.X, a.Y];
            if (t.HasTile && Main.tileSolidTop[t.TileType]) return a;
        }
        return null;
    }

    /// <summary>A half block / slope in the floor under a table, chair or door (why the game refused it), or null.</summary>
    private TilePoint? ShapedFloorUnder(HouseStep s)
    {
        IEnumerable<int> xs = s.Part switch
        {
            HousePart.Table => new[] { s.Target.X - 1, s.Target.X, s.Target.X + 1 },
            HousePart.Chair or HousePart.Door => new[] { s.Target.X },
            _ => Array.Empty<int>(),
        };
        foreach (int x in xs)
        {
            var t = Main.tile[x, _l.FloorY];
            if (t.HasTile && (t.IsHalfBlock || t.Slope != SlopeType.Solid)) return new TilePoint(x, _l.FloorY);
        }
        return null;
    }

    private static string PartName(HousePart part) => part switch
    {
        HousePart.Frame => "frame block",
        HousePart.Door => "door",
        HousePart.BackWall => "background wall",
        HousePart.Table => "table",
        HousePart.Chair => "chair",
        HousePart.Flatten => "flattened block",
        HousePart.Bench => "work bench",
        HousePart.Bed => "bed",
        _ => "torch",
    };

    private static string Needed(HousePart part) => part switch
    {
        HousePart.Frame => "blocks for the frame",
        HousePart.Door => "doors",
        HousePart.BackWall => "background walls",
        HousePart.Table => "tables/work benches",
        HousePart.Chair => "chairs",
        HousePart.Flatten => "a hammer",
        HousePart.Bench => "work benches",
        HousePart.Bed => "beds",
        _ => "torches",
    };

    private string Summary() => _placed.Count == 0 ? "nothing" : string.Join(", ", _placed.Select(kv => $"{kv.Value} {kv.Key}"));
}
