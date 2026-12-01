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

public enum ExploreDirection { Left, Right, Down, Up }

/// <summary>
/// Travel <c>distance</c> tiles in a direction. Succeeds once the distance is covered (within 1 tile).
/// <list type="bullet">
/// <item><b>Walking</b>: each leg is a <see cref="MoveToTask"/> to the visible standable tile farthest along the
/// direction (fair vision: Unknown tiles are never picked) within a window ahead.</item>
/// <item><b>Digging up</b> (<c>allowDig</c>, a pickaxe): when no visible ground above exists or the last leg made no
/// progress, a walk to the spot <see cref="ExploreTargets.DigUpChunk"/> rows straight above that may dig to a goal in
/// rock (<see cref="MoveToTask.DigToGoal"/>): the planner digs a staircase or a platform pillar, builds through open air,
/// and counts unseen tiles as rock when nothing known leads up.</item>
/// <item><b>Digging</b> (<c>allowDig</c>, needs a pickaxe; down, left, right): when no visible ground ahead exists or the
/// last leg made no progress, dig a chunk planned by <see cref="DigPlanner"/>: a 2-wide shaft under the body (down;
/// the player drops as the floor goes, after lining its hitbox up over the two columns) or a 3-tall tunnel (left/right,
/// walked into by the next leg). Tiles are broken by <see cref="MineTask"/> (real swings, vanilla reach and pick
/// power). Stops with the planner's reason: lava/liquid next to the hole, protected, too hard, unsafe drop.</item>
/// <item><b>Shaft column</b> (down): <see cref="ShaftSite.Choose"/> picks it: the body's column, else the closest one
/// within <see cref="ShaftSite.Reach"/> tiles the player can walk to whose shaft (looked at
/// <see cref="ShaftSite.LookRows"/> deep) has no liquid in or next to it (a 1-tile wall to a pond is kept); the player
/// walks there first. Stands that failed (walk or dig) are remembered across calls
/// (<see cref="ExploreMemory.ShaftFailed"/>, shared with explore_caves) and not picked again. Nothing in reach: fails
/// with the own column's stop and the nearest liquid-free column rejected. Liquid that only came into view down the
/// shaft (it was dark when chosen): climbs back to the shaft's top (at most <see cref="MaxClimbOuts"/> times, up to
/// <see cref="MaxClimbOut"/> rows) and chooses again without that column.</item>
/// <item><b>Sidestep</b> (down, inside a shaft or a pocket): when every column is out because of liquid (or a tile no
/// shaft gets past: protected, too hard) and none is walkable, <see cref="ShaftSite.Sidestep"/> digs a 3-tall tunnel
/// 2..<see cref="ShaftSite.SidestepMax"/> columns away through dry rock and the shaft goes on from its end (a hellevator
/// past a lava pocket).</item>
/// <item><b>Walling water off</b> (down): a column whose only problem is water/honey beside the shaft or the stand is
/// taken when cheap blocks placed into those tiles make it clean (<see cref="ShaftChoice.Seal"/>, at most
/// <see cref="MaxSealBlocks"/> per call, counted in blocksUsed): the player places them from its dry stand (vanilla item
/// reach, top-down, real placement), then digs on. Never into the shaft's own columns (checked in the engine: a block
/// placed into water only hides it; mining the block lets it out again), never lava (vanilla refuses). A stand that
/// failed only for liquid (<see cref="ExploreMemory.ShaftFailed"/> with liquid) is taken again once blocks fix it.</item>
/// <item><b>Breakthrough</b> (down): the next row would open a drop longer than a safe fall (the Underworld's roof):
/// the two tiles under the feet are mined and replaced with platforms one at a time (2 platforms), and the walk goes on
/// from them (move_to descends with platforms, never digs them out).</item>
/// <item><b>Light</b>: a dig target that's Unknown because it's dark gets a torch placed near it (<see cref="PlaceTask"/>)
/// and is planned again; no torch → "too dark: no torches". With <c>torches</c>, also places one whenever the body is
/// dark underground (or while digging) and no torch is within <see cref="TorchPlanner.SpacingTiles"/>.</item>
/// <item><b>Surface mode</b> (<c>surface</c>, left/right): legs go to the farthest visible point of the ground's surface
/// (<see cref="ExploreTargets.Surface"/>: up hills, down valleys) and never tunnel; when the stretch ahead is Unknown the
/// leg ends at the farthest known surface point and the next one looks again.</item>
/// <item>Tunnel mode in the surface layer: when a leg made no progress, it first tries one surface-mode leg (the farthest
/// known surface point) before digging a tunnel at the current height (user feedback: it dug under trees, cacti and
/// hills it could have walked or jumped over). Surface targets never lie in a chasm or narrow pit
/// (<see cref="ExploreTargets.Surface"/>).</item>
/// <item>Fails after <see cref="MaxStalls"/> sub-tasks in a row without progress (3 when it can't dig).</item>
/// <item><b>Water walking</b> (potion / boots): a lake's surface is floor (<see cref="Pathfinder.CanStand(ITileGrid, TilePoint, MovementProfile)"/>:
/// with gear legs may end on it; with the potion's limited buff only the far shore is a target, legs reach
/// <see cref="WaterWalkLegReach"/> tiles and the planner refuses crossings longer than the buff lasts).</item>
/// </list>
/// Result: <see cref="ExploreResult"/> {covered, dug, torchesPlaced, stoppedBecause?, platformsUsed, blocksUsed,
/// platformsLeft} (what the walks built with: summed over the legs' <see cref="MoveToResult"/>s).
/// </summary>
public sealed class ExploreTask : IGameTask<GameCtx>, LlmPlayer.Inventory.IFullInventoryPolicy
{
    /// <summary>Leave the common dug blocks lying when the inventory is full, without a note (explore ignore_junk).</summary>
    public bool IgnoreJunk { get; init; }
    /// <summary>Down: pause when a valuable drop doesn't fit (the descent would leave ore and gems behind).</summary>
    public bool PauseWhenFull => _dir == ExploreDirection.Down;
    public string TaskName => $"explore {DirName}";

    private const int MaxStalls = 5, MaxWalkStalls = 3, LegReach = 40, LateralReach = 15, ArrivalTolerance = 1;
    private const int MaxDigFailures = 3, MaxTorchFailures = 3, TorchCheckTicks = 60, LightSettleTicks = 15, AlignTimeoutTicks = 180;
    private const int TunnelScanMax = 12;
    /// <summary>Leg reach while water walking: far enough to see a lake's far shore as the leg's target (with a
    /// time-limited potion buff legs never end on the water, so the whole lake has to fit in one leg).</summary>
    private const int WaterWalkLegReach = 100;

    private readonly ExploreDirection _dir;
    private readonly int _distance;
    private readonly bool _allowDig, _torches, _surface;
    /// <summary>Surface mode: follow the ground's surface (left/right only), never tunnel.</summary>
    private bool Surface => _surface && _dir is ExploreDirection.Left or ExploreDirection.Right;
    private TilePoint? _origin;
    private int _bestAlong, _stallBest, _stalls, _covered;

    private MoveToTask? _leg;
    private MineTask? _mine;
    private List<TilePoint>? _mineTiles;
    private PlaceTask? _torch;
    private TilePoint _torchSpot;
    private bool _torchForDark;
    private TilePoint? _alignTo; // line the hitbox up over this stand's two columns before digging a shaft chunk
    private int _alignTicks;

    private bool _digNext;
    private int _dug, _torchesPlaced, _digFailures, _torchFailures, _torchCheckIn, _settle;
    private TilePoint? _darkFixAt;
    private readonly HashSet<TilePoint> _badTorchSpots = new();
    private string _mode = "walking";
    private string? _stopped, _lastDigStop;
    private string LastDigStop => _lastDigStop != null ? $" (digging stopped: {_lastDigStop})" : "";

    public string Name => "explore";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result => new ExploreResult(_covered, _dug, _torchesPlaced, _stopped, _platformsUsed + LegUsed().Platforms,
        _blocksUsed + LegUsed().Blocks, HeldItemLease.PlatformCount(Main.LocalPlayer),
        _ropesAtStart is int r0 && r0 > HeldItemLease.RopeCount(Main.LocalPlayer) ? r0 - HeldItemLease.RopeCount(Main.LocalPlayer) : null,
        _darkTorches > 0 ? _darkTorches : null);

    /// <summary>Torches placed with torches off because a dig target was too dark to see (instance 0: dig_shaft with
    /// torches:false stopped at once with "too dark"; touch alone doesn't show the row under the next one).</summary>
    private int _darkTorches;

    /// <summary>Build items placed by the legs that finished; the running leg's come from <see cref="LegUsed"/>.</summary>
    private int _platformsUsed, _blocksUsed;

    private (int Platforms, int Blocks) LegUsed() =>
        _leg?.Result is MoveToResult r ? (r.PlatformsUsed, r.BlocksUsed) : (0, 0);

    /// <summary>Add the leg's build items to the totals (before the leg is dropped).</summary>
    private void CountLeg()
    {
        var (p, b) = LegUsed();
        _platformsUsed += p;
        _blocksUsed += b;
    }

    /// <summary>explore_caves' platform cap and blocks-first rule, handed to every walk of this task
    /// (<see cref="MoveToTask.Budget"/>, <see cref="MoveToTask.PreferBlocks"/>).</summary>
    public Core.Build.PlatformBudget? Budget { get; init; }

    /// <summary>Called between sub-tasks while standing (dig_shaft's lining); true = it is busy, skip this tick.</summary>
    public Func<GameCtx, TilePoint, bool>? Between { get; init; }
    /// <summary>Columns sideways a walking leg may end (down/up: <see cref="LateralReach"/>; dig_shaft: 0, straight).</summary>
    public int Lateral { get; init; } = LateralReach;
    /// <summary>A column torches never go into (dig_shaft's rope column: a torch there breaks the rope).</summary>
    public int? NoTorchColumn { get; init; }
    public bool PreferBlocks { get; init; }
    /// <summary>Cells its walks keep out of (<see cref="MoveToTask.NoGo"/>: explore_caves' avoided biomes and touched lava;
    /// seen in an engine run, a tunnel down that met an unbreakable floor walked sideways into the avoided desert).</summary>
    public CellMask? NoGo { get; init; }

    private MoveToTask Walk(TilePoint to, bool allowDig, int tolerance = 1) =>
        new(to, allowDig: allowDig, tolerance: tolerance, name: "explore") { Budget = Budget, PreferBlocks = PreferBlocks, Failures = _walkFailures, NoGo = NoGo };

    /// <summary>Moves that failed in any of this call's walks: later legs avoid them too (seen in game: each leg went back
    /// to the jump the last one got stuck at, five explore calls in a row).</summary>
    private readonly Core.Nav.FailedMoves _walkFailures = new();

    public ExploreTask(ExploreDirection dir, int distance, bool allowDig = true, bool torches = true, bool surface = false)
    {
        _surface = surface;
        _dir = dir;
        _distance = Math.Clamp(distance, 1, 500);
        _allowDig = allowDig;
        _torches = torches;
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var here = Here(ctx);
        if (_origin == null) Memory.UseWorld(ExploreCavesTask.WorldKey);
        _origin ??= here;
        int along = Along(here - _origin.Value);
        _bestAlong = Math.Max(_bestAlong, along);
        _covered = Math.Max(0, along);
        UpdateProgress();
        _ropesAtStart ??= HeldItemLease.RopeCount(ctx.Player);
        // On a rope: get down to a floor first (a success mid-rope would leave the player hanging over the drop).
        if (_rope != null) return TickRope(ctx, here);
        // explore down on its own (dig_shaft handles its own): a valuable drop doesn't fit, stop on solid ground.
        if (LlmPlayer.Inventory.InventorySpace.PauseReason is { } full && ReferenceEquals(TaskHost.Runner.CurrentTask, this)
            && ctx.Player.velocity.Y == 0f)
        {
            CancelSubTasks(ctx);
            Reason = _stopped = $"paused at {here}: {full}";
            return GameTaskStatus.Failed;
        }
        // Legs are MoveToTasks with tolerance 1, so the last one may stop a tile short: that counts as covered.
        if (along >= _distance - ArrivalTolerance)
        {
            CancelSubTasks(ctx);
            return GameTaskStatus.Succeeded;
        }

        if (_torch != null) return TickTorch(ctx);
        if (_lidQueue != null) return TickLid(ctx);
        if (_sealQueue != null) return TickSeal(ctx);
        if (_breakStep >= 0) return TickBreakThrough(ctx, here);
        if (_shaftWalk != null) return TickShaftWalk(ctx);
        if (_dir == ExploreDirection.Down && --_lidCheckIn <= 0)
        {
            _lidCheckIn = LidCheckTicks;
            if (TryLid(ctx, here)) return GameTaskStatus.Running;
        }
        if (_alignTo != null) return TickAlign(ctx, here);
        if (_mine != null) return TickMine(ctx, here);
        if (_leg != null)
        {
            if (TickLeg(ctx, here) is { } st) return st;
        }
        if (_settle > 0)
        {
            _settle--; // let the light from a new torch spread before planning against it
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }

        if (_torches && --_torchCheckIn <= 0)
        {
            _torchCheckIn = TorchCheckTicks;
            if (TryAutoTorch(ctx, here)) return GameTaskStatus.Running;
        }
        // The caller's work between dig chunks (dig_shaft lines the shaft with rope here): true = busy this tick.
        if (Between != null && Between(ctx, here)) return GameTaskStatus.Running;
        return Decide(ctx, here);
    }

    public void OnCancel(GameCtx ctx) => CancelSubTasks(ctx);

    // ---- decisions ---------------------------------------------------------------------------------------------

    private GameTaskStatus Decide(GameCtx ctx, TilePoint here)
    {
        // Hanging on a rope (the walk here ended on it, or it ends over a drop): a valid start, never a stand to dig from.
        if (_dir == ExploreDirection.Down && FromHang(ctx, here) is { } hung) return hung;
        if (_dir == ExploreDirection.Down && _hangFloor is { } hf)
        {
            if (SolidUnder(ctx, here) || here.Y >= hf.Y || ++_hangLegs > MaxHangLegs) _hangFloor = null;
            else return StartLeg(hf, Along(here - _origin!.Value));
        }
        bool hasTarget = PickTarget(ctx, here, out var target);
        int power = HeldItemLease.PickPower(ctx.Player);
        bool canDig = _allowDig && power > 0 && !Surface;

        // Standing on a cave's roof (the Underworld's): a thin floor over a drop whose landing isn't a safe fall (too
        // deep, out of sight, lava at its bottom). A rope goes down it now, before any walking leg or shaft choice: the
        // choice saw "lava below" in its own column and climbed back out, or "drop 25" everywhere (seen in play at
        // three spots); a leg toward the floor in view would have to fall. RopeClimb stops 3 rows above lava.
        if (_dir == ExploreDirection.Down && canDig && _breakStand == null && ctx.Player.velocity.Y == 0f
            && (!hasTarget || target.Y > here.Y + 1)
            && DigPlanner.RoofOverDrop(ctx.Grid, here, power, ProfileBuilder.From(ctx.Player).SafeFallTiles,
                ProfileBuilder.From(ctx.Player).NoFallDamage) is { } roof
            // Lava at the bottom: only near the Underworld (higher up another column or a sidestep may avoid the pool);
            // water at the bottom keeps the old handling (other columns, walling off).
            && (roof.Kind is DigStopKind.Drop or DigStopKind.Dark
                || roof.Kind == DigStopKind.Lava && here.Y >= Main.UnderworldLayer - UnderworldRoofRows)
            && TryRopeDown(ctx, here))
        {
            _lastDigStop = roof.Describe(power);
            return GameTaskStatus.Running;
        }
        if (hasTarget && (!_digNext || !canDig)) return StartLeg(target, Along(here - _origin!.Value));
        // Below a breakthrough, over the open drop: never dig the platforms out (that is the long fall). Ground in view:
        // walk there (above); none yet: go down one platform at a time (a leg one row down: move_to places a platform
        // under the one it stands on and drops through) until the floor comes into view.
        if (_dir == ExploreDirection.Down && _breakStand != null)
        {
            if (SolidUnder(ctx, here)) _breakStand = null;
            else
            {
                if (hasTarget && _stalls < MaxStalls - 1) return StartLeg(target, Along(here - _origin!.Value));
                if (OpenBelow(ctx, here))
                {
                    _descentLegs++;
                    return StartLeg(new TilePoint(here.X, here.Y + 1), Along(here - _origin!.Value), tolerance: 0);
                }
                string under = LiquidUnder(ctx, here) is { } lq
                    ? $": {lq} a few rows below and no dry ground in view (stand on the platforms; explore left/right or build_platforms toward ground)"
                    : " but found no way down to visible ground";
                return Fail($"descended from a breakthrough at {_breakStand} to {here}{under}{LastDigStop}");
            }
        }
        // Up: no visible ground above, or walking there made no progress: a walk that digs its way up.
        if (canDig && _dir == ExploreDirection.Up) return StartDigUp(here);
        // Tunnel mode on the surface: before digging a tunnel at this height (through every hill, under trees and
        // cacti: user feedback), try once per stall to walk on over the visible surface.
        if (canDig && _digNext && !_surfaceTried && _dir is ExploreDirection.Left or ExploreDirection.Right
            && here.Y < Main.worldSurface && SurfaceTarget(ctx, here) is { } over)
        {
            _surfaceTried = true;
            return StartLeg(over, Along(here - _origin!.Value));
        }
        if (!canDig)
        {
            string why = Surface ? " (surface mode follows the visible ground and doesn't tunnel; without surface it digs a tunnel)"
                : !_allowDig ? " (allow_dig is off)"
                : " and no pickaxe to dig with";
            return Fail($"no visible {(Surface ? "surface" : "ground")} further {DirName} (covered {_covered}/{_distance} tiles){why}");
        }

        var plan = Plan(ctx, here, power, out var shaft);
        if (plan.HasWork && shaft is { Walk: true })
        {
            // A drier column elsewhere (ShaftSite): walk over there first, then plan again from its stand.
            if (++_shaftWalks > MaxShaftWalks) return Fail($"walked to {MaxShaftWalks} shaft columns without getting down{LastDigStop}");
            _shaftWalkTo = plan.Stand;
            _shaftWalk = Walk(plan.Stand, allowDig: false, tolerance: 0);
            _mode = $"walking to a shaft column at {plan.Stand}";
            return GameTaskStatus.Running;
        }
        if (shaft is { Walk: false, Seal.Count: > 0 })
        {
            // Water beside the shaft or the stand: wall it off with blocks first (never into the shaft's own columns:
            // a block only hides water, mining it lets the water out again), then choose again. The tiles were picked in
            // reach of the stand: line up over it first when it's a step aside.
            if (plan.Stand != here && ++_sealAligns <= 3)
            {
                _alignTo = plan.Stand;
                _alignTicks = 0;
                _mode = $"lining up at {plan.Stand} to wall off water";
                return GameTaskStatus.Running;
            }
            _sealQueue = shaft.Seal.ToList();
            _sealPlacedRound = 0;
            _mode = $"walling off water beside the shaft at {plan.Stand} ({shaft.SealCost} blocks)";
            return GameTaskStatus.Running;
        }
        if (plan.HasWork && shaft?.SidestepTo is { } side)
        {
            // Liquid beside/under a shaft in rock: dig a short tunnel sideways, walk into it, shaft on from there.
            if (++_sidesteps > MaxSidesteps) return Fail($"sidestepped {MaxSidesteps} times around liquid without getting clear{LastDigStop}");
            _digNext = false;
            _sidestepTo = side;
            _mineTiles = plan.Tiles.ToList();
            _mine = new MineTask(_mineTiles, name: "explore");
            _mode = $"sidestepping to {side} (liquid in the way of the shaft)";
            return GameTaskStatus.Running;
        }
        if (plan.HasWork)
        {
            _digNext = false;
            if (_dir == ExploreDirection.Down)
            {
                _alignTo = plan.Stand;
                _alignTicks = 0;
                if (_shaftTop is not { } top || top.X != plan.Stand.X) _shaftTop = plan.Stand;
                _shaftStand = plan.Stand;
            }
            _mineTiles = plan.Tiles.ToList();
            _mine = new MineTask(_mineTiles, name: "explore");
            _mode = "digging";
            return GameTaskStatus.Running;
        }

        if (plan.Stop is not { } stop)
        {
            if (shaft?.Why is { } none) return Fail(none);
            // Everything ahead within the scan is already open: walking has to do it.
            if (hasTarget) return StartLeg(target, Along(here - _origin!.Value));
            return Fail($"stuck at {_covered}/{_distance} tiles: the way {DirName} is open but can't be walked{LastDigStop}");
        }
        // The floor is a thin crust over an open space whose bottom is out of sight (dark, or below the screen): a rope
        // goes down it and finds the floor on the way (the shaft would only stop at "too dark" / a drop).
        if (stop.Kind == DigStopKind.Dark && _dir == ExploreDirection.Down && stop.At.Y >= here.Y + 2
            && OpenUnderFloor(ctx, here) && TryRopeDown(ctx, here)) return GameTaskStatus.Running;
        if (stop.Kind == DigStopKind.Dark) return HandleDark(ctx, here, stop);
        // Digging down inside the protected spawn/NPC-house area: walk out of it and dig there instead (seen in game:
        // explore down / explore_caves from spawn failed at once with "protected tile at (4191,553)").
        if (stop.Kind == DigStopKind.Protected && _dir == ExploreDirection.Down && _leftProtected < 2
            && Safety.Protection.IsProtectedArea(stop.At.X, stop.At.Y) && OutsideProtected(ctx, here) is { } outside)
        {
            _leftProtected++;
            return StartLeg(outside, Along(here - _origin!.Value));
        }
        // The shaft reached the ceiling of a deep open space (the Underworld's roof, a big cavern): swap the two tiles
        // under the feet for platforms, then walk down from them (move_to builds a platform descent, never a long fall).
        // With rope: hang one from the shaft's floor and climb down it to the first floor that comes into view (any
        // depth, no fall); the Underworld's roof too (it stops 3 rows above lava).
        if (_dir == ExploreDirection.Down && stop.Kind == DigStopKind.Drop && TryRopeDown(ctx, here)) return GameTaskStatus.Running;
        if (_dir == ExploreDirection.Down && stop.Kind == DigStopKind.Drop && _breakStand == null
            && TryBreakThrough(ctx, here)) return GameTaskStatus.Running;
        _lastDigStop = shaft?.Why ?? stop.Describe(power); // Why names the own column's stop too
        _lastDigStopKind = stop.Kind;
        // Liquid came into view down our own shaft (it was dark when the column was chosen) and no other column is
        // reachable from in here: climb back to where this shaft started and choose again without it (seen in a test:
        // a shaft one column from a pond's unlit edge).
        if (_dir == ExploreDirection.Down && shaft?.Why != null && stop.Kind is DigStopKind.Liquid or DigStopKind.Lava
            && _shaftTop is { } shaftTop && shaftTop != here && here.Y - shaftTop.Y <= MaxClimbOut && _climbOuts < MaxClimbOuts)
        {
            _climbOuts++;
            long now = Main.GameUpdateCount;
            // The top for good (its own look may not reach the water down there); the spot where the water showed up
            // only for liquid: once blocks are in the inventory (mined stone) it may be walled off from there
            // (engine 37-shaft-wet-cavern-retry: the hard block left "a shaft there failed before" at the only column).
            _badShafts.Add(shaftTop);
            Memory.ShaftFailed(shaftTop, now);
            bool water = stop.Kind == DigStopKind.Liquid;
            if (water) _softShafts.Add(here);
            else _badShafts.Add(here);
            Memory.ShaftFailed(here, now, liquid: water);
            // Never a walking leg's target again: the bottom of this shaft is the deepest standable spot in view, and
            // a leg there dropped the player back in (engine 37-shaft-wet-cavern-shifted-field).
            _failedTargets.Add(here);
            _shaftTop = _shaftStand = null;
            _shaftWalkTo = shaftTop;
            // A lid this call put over the shaft is dug through on the way up.
            _shaftWalk = Walk(shaftTop, allowDig: _lidBlocks > 0, tolerance: 0);
            _mode = $"climbing out of the shaft to {shaftTop}";
            return GameTaskStatus.Running;
        }
        if (hasTarget && _stalls < MaxStalls - 1) return StartLeg(target, Along(here - _origin!.Value)); // walking may still help
        return Fail(_lastDigStop);
    }

    private int _leftProtected;
    private DigStopKind? _lastDigStopKind;

    // ---- walling water off: blocks into the water/honey tiles beside the shaft (ShaftChoice.Seal) -------------------

    /// <summary>Blocks one explore call may place to wall water off, and refusals before it stops trying.</summary>
    public const int MaxSealBlocks = 60, MaxSealRefusals = 4;
    private List<TilePoint>? _sealQueue;
    private PlaceTask? _sealPlace;
    private TilePoint _sealAt;
    private int _sealed, _sealRefusals, _sealPlacedRound, _sealAligns;
    private readonly HashSet<TilePoint> _sealRefused = new();

    /// <summary>What <see cref="ShaftSite.Choose"/> may seal with: cheap blocks (<see cref="HeldItemLease.BlockSlot"/>)
    /// up to <see cref="MaxSealBlocks"/> per call, vanilla item reach with the block's tileBoost.</summary>
    private SealSpec SealSpecFor(Player p)
    {
        int slot = HeldItemLease.BlockSlot(p);
        int budget = Math.Max(0, MaxSealBlocks - _sealed);
        int blocks = slot < 0 || _sealRefusals >= MaxSealRefusals ? 0 : Math.Min(HeldItemLease.BlockCount(p), budget);
        int boost = slot >= 0 ? p.inventory[slot].tileBoost : 0;
        return new SealSpec(blocks, new ReachSpec(Player.tileRangeX, Player.tileRangeY, boost), _sealRefused, budget);
    }

    /// <summary>Place a block into each queued tile that still holds water/honey and is in reach from where the player
    /// stands (never walking: the stand is dry, the water is beside it), then plan again. A refused tile is never planned
    /// again; a round that placed nothing counts as a stall.</summary>
    private GameTaskStatus TickSeal(GameCtx ctx)
    {
        var p = ctx.Player;
        if (_sealPlace != null)
        {
            var st = _sealPlace.Tick(ctx);
            if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
            ControlState.Pending = default;
            _sealPlace = null;
            if (st == GameTaskStatus.Succeeded)
            {
                Memory.Sealed(_sealAt); // never dug again: the water is still in there
                _sealed++;
                _blocksUsed++;
                _sealPlacedRound++;
            }
            else
            {
                _sealRefused.Add(_sealAt);
                _sealRefusals++;
            }
        }
        while (_sealQueue!.Count > 0 && _sealRefusals < MaxSealRefusals && _sealed < MaxSealBlocks)
        {
            var t = _sealQueue[0];
            _sealQueue.RemoveAt(0);
            if (!WorldGen.InWorld(t.X, t.Y)) continue;
            var tile = Main.tile[t.X, t.Y];
            if (tile.HasTile && Main.tileSolid[tile.TileType]) continue; // already walled
            if (tile.LiquidAmount == 0 || tile.LiquidType == LiquidID.Lava) continue; // gone (or lava: vanilla refuses)
            int slot = HeldItemLease.BlockSlot(p);
            if (slot < 0) break;
            if (!ReachMath.InItemRange(p.position.X, p.position.Y, p.width, p.height, Player.tileRangeX, Player.tileRangeY,
                    p.inventory[slot].tileBoost, t.X, t.Y)) continue;
            _sealAt = t;
            _sealPlace = new PlaceTask(p, slot, t);
            _mode = $"walling off water at {t}";
            return GameTaskStatus.Running;
        }
        _sealQueue = null;
        _mode = "walking";
        _digNext = true; // plan the shaft again with the walls in
        if (_sealPlacedRound == 0 && RecordStall(false) is { } fail) return Fail($"{fail}: couldn't wall off the water beside the shaft");
        return GameTaskStatus.Running;
    }

    // ---- shaft lid: a row of blocks over the head when a walker is about to fall in (ShaftGuard) ---------------------

    /// <summary>Lids (rows of 2 blocks) one explore call may place, and refused placements before it stops trying.</summary>
    public const int MaxLids = 6, MaxLidRefusals = 3, LidCheckTicks = 10;
    private List<TilePoint>? _lidQueue;
    private PlaceTask? _lidPlace;
    private int _lids, _lidRefusals, _lidCheckIn, _lidBlocks;
    private string? _lidFor;

    /// <summary>Blocks placed as shaft lids (counted in blocksUsed too).</summary>
    public int LidBlocks => _lidBlocks;

    /// <summary>
    /// Down a shaft (at least <see cref="ShaftGuard.MinDepth"/> rows in, standing): when a visible hostile that walks,
    /// hops or flies (not through tiles) is predicted to reach the open shaft above the head soon
    /// (<see cref="ShaftGuard.Predict"/> over the fair-vision grid), stop the dig and close the shaft above the head with
    /// two cheap blocks (<see cref="ShaftGuard.LidRow"/>, in vanilla reach). Fighters and slimes drop through platforms
    /// toward a player below, so never platforms. The lid stays: the shaft below goes on.
    /// </summary>
    private bool TryLid(GameCtx ctx, TilePoint here)
    {
        var p = ctx.Player;
        if (_lids >= MaxLids || _lidRefusals >= MaxLidRefusals || _shaftTop is not { } top || _rope != null) return false;
        if (p.velocity.Y != 0f || _sidestepTo != null) return false;
        int slot = HeldItemLease.BlockSlot(p);
        if (slot < 0 || p.inventory[slot].stack < 2) return false;
        var view = new ShaftView(here.X, top.Y + 1, here.Y);
        if (view.FeetRow - view.TopRow < ShaftGuard.MinDepth) return false;
        // Our own shaft columns, open above the head.
        for (int y = view.HeadRow; y <= view.FeetRow; y++)
            if (ctx.Grid.Get(here.X, y).IsSolid || ctx.Grid.Get(here.X + 1, y).IsSolid) return false;
        var threat = ShaftGuard.Predict(ctx.Grid, view, CombatKit.ShaftIntruders(p));
        if (threat is not { } t) return false;
        int boost = p.inventory[slot].tileBoost;
        var row = ShaftGuard.LidRow(ctx.Grid, view, (x, y) =>
            ReachMath.InItemRange(p.position.X, p.position.Y, p.width, p.height, Player.tileRangeX, Player.tileRangeY, boost, x, y));
        if (row is not { } r) return false;
        // Stop the dig (it is planned again under the lid).
        if (_mine != null)
        {
            _mine.OnCancel(ctx);
            if (_mineTiles != null) _dug += _mineTiles.Count(m => !MineTask.HasMinableTile(m.X, m.Y));
            _mine = null;
            _mineTiles = null;
        }
        _alignTo = null;
        _digNext = true;
        _lidQueue = new List<TilePoint> { new(here.X, r), new(here.X + 1, r) };
        _lidFor = t.Who.Name;
        _mode = $"covering the shaft at row {r} ({t.Who.Name ?? "a hostile"} coming in ~{t.Ticks / 60f:0.0} s)";
        Bridge.BridgeSystem.Emit(Bridge.EventNames.Reflex, new { Kind = "shaft_lid", Row = r, X = here.X, Threat = t.Who.Name, EtaTicks = t.Ticks });
        RecentEvents.Add($"explore: covering the shaft above the head at row {r} ({t.Who.Name ?? "a hostile"} would fall in)");
        ControlState.Pending = default;
        return true;
    }

    private GameTaskStatus TickLid(GameCtx ctx)
    {
        var p = ctx.Player;
        if (_lidPlace != null)
        {
            var st = _lidPlace.Tick(ctx);
            if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
            _lidPlace = null;
            ControlState.Pending = default;
            if (st == GameTaskStatus.Succeeded) { _blocksUsed++; _lidBlocks++; }
            else _lidRefusals++;
        }
        while (_lidQueue!.Count > 0 && _lidRefusals < MaxLidRefusals)
        {
            var t = _lidQueue[0];
            _lidQueue.RemoveAt(0);
            if (!WorldGen.InWorld(t.X, t.Y)) continue;
            var tile = Main.tile[t.X, t.Y];
            if (tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]) continue;
            int slot = HeldItemLease.BlockSlot(p);
            if (slot < 0) break;
            _lidPlace = new PlaceTask(p, slot, t);
            return GameTaskStatus.Running;
        }
        _lidQueue = null;
        _lids++;
        _mode = "digging";
        _digNext = true;
        return GameTaskStatus.Running;
    }

    // ---- rope descent: a rope from the shaft's floor down a drop of any depth (RopeClimb) ----------------------------

    /// <summary>Rows above <c>Main.UnderworldLayer</c> where a roof over lava counts as the Underworld's (rope down it).</summary>
    public const int UnderworldRoofRows = 40;

    /// <summary>Ropes kept back (not hung by a descent) and the fewest a descent starts with.</summary>
    public const int RopeReserve = 4, MinRopes = 12, MaxRopeDescents = 8;
    private RopeClimb? _rope;
    private TilePoint _ropeFrom;
    private int _ropeDescents, _ropeFailures, _ropePlatforms;
    private int? _ropesAtStart;
    private readonly HeldItemLease _ropeLease = new();

    /// <summary>
    /// Standing in a shaft (or anywhere) whose floor opens into a drop longer than a safe fall: a rope in the body
    /// column beside a wall (it holds the rope once the floor is gone), rows y-3..y rigged from the stand, grabbed with
    /// Up, the two floor tiles mined while hanging, then down tile by tile (<see cref="RopeClimb"/>, fair: only cells
    /// seen or touching). Needs <see cref="MinRopes"/> ropes; the floor tiles must be diggable or platforms.
    /// </summary>
    private bool TryRopeDown(GameCtx ctx, TilePoint here)
    {
        var p = ctx.Player;
        int ropes = HeldItemLease.RopeCount(p);
        if (ropes < MinRopes || _ropeDescents >= MaxRopeDescents || _ropeFailures >= 2 || p.velocity.Y != 0f) return false;
        int power = HeldItemLease.PickPower(p);
        var floor = new[] { new TilePoint(here.X, here.Y + 1), new TilePoint(here.X + 1, here.Y + 1) };
        foreach (var t in floor)
        {
            var info = ctx.Grid.Get(t);
            if (info.Kind == TileKind.Platform) continue;
            if (info.Kind != TileKind.Solid || info.Protected || info.PickPowerRequired > power) return false;
        }
        bool Free(int x, int y) => ctx.Grid.Get(x, y) is { Kind: TileKind.Air, Occupied: false } or { Rope: true };
        bool Wall(int x) => ctx.Grid.Get(x, here.Y).IsSolid && ctx.Grid.Get(x, here.Y - 1).IsSolid;
        int col;
        float hang;
        // A rope already in one of the body's columns (here or in the hole under the floor) is the drop's rope: its
        // column, never a new one beside it (RopeLookup; seen in play in a 2-wide shaft with the rope on the left).
        if (RopeLookup.InBody(ctx.Grid, here) is { } old) { col = old.Col; hang = col == here.X ? here.X + 0.15f : here.X + 0.6f; }
        else if (Wall(here.X - 1)) { col = here.X; hang = here.X + 0.15f; }
        else if (Wall(here.X + 2)) { col = here.X + 1; hang = here.X + 0.6f; }
        else return false;
        for (int y = here.Y - 2; y <= here.Y; y++)
            if (!Free(col, y)) return false;
        int top = Free(col, here.Y - 3) ? here.Y - 3 : here.Y - 2;
        int remaining = Math.Max(1, _distance - _covered);
        int maxRows = Math.Min(ropes - RopeReserve - (here.Y - top + 1), remaining + 40);
        var slot = HeldItemLease.RopeSlot(p);
        _rope = new RopeClimb(col, here.Y, top, here.Y, null, maxRows, hang, grabWithUp: true,
            ToolReach.Of(p, slot) ?? ReachSpec.Vanilla(0), floor) { PlatformsOk = HeldItemLease.PlatformCount(p) >= 2 };
        _ropeFrom = here;
        _ropePlatforms = HeldItemLease.PlatformCount(p);
        _shaftTop = _shaftStand = null;
        _mode = $"hanging a rope at {here} over the drop";
        return true;
    }

    private int _hangTries, _hangLegs;
    private TilePoint? _hangFloor;
    private const int MaxHangTries = 3, MaxHangLegs = 8;

    /// <summary>
    /// The player hangs still on a rope (<see cref="RopeHang"/>): go on down from the hang. The rope reaches a floor or
    /// ends within a safe fall of one: a leg rides it. Else, with rope in the inventory: hang it on below the rope's end
    /// and slide down (<see cref="RopeClimb.StartHanging"/>). Else, with a known floor and platforms/blocks: a leg builds
    /// down. Else fail with the way out. Seen in play: "no shaft column within 20 tiles works (… would drop 25 tiles)"
    /// from a hang over a cave, for explore down and dig_shaft alike. Null: not hanging (or tried enough).
    /// </summary>
    private GameTaskStatus? FromHang(GameCtx ctx, TilePoint here)
    {
        var p = ctx.Player;
        if (_hangTries >= MaxHangTries || p.velocity.Y != 0f) return null;
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        if (RopeHang.Look(ctx.Grid, k) is not { } v) return null;
        _hangTries++;
        var profile = ProfileBuilder.From(p);
        int ropes = HeldItemLease.RopeCount(p);
        switch (RopeHang.Choose(v, profile.SafeFallTiles, profile.NoFallDamage, ropes, HeldItemLease.BuildItemCount(p)))
        {
            case HangWay.Extend:
                int slot = HeldItemLease.RopeSlot(p);
                _rope = new RopeClimb(v.Col, here.Y, RopeClimb.GrabRow(k), here.Y, null, v.RopeBottom - here.Y + ropes, k.X, grabWithUp: true,
                    ToolReach.Of(p, slot) ?? ReachSpec.Vanilla(0)) { StartHanging = true, PlatformsOk = HeldItemLease.PlatformCount(p) >= 2 };
                _ropeFrom = here;
                _ropePlatforms = HeldItemLease.PlatformCount(p);
                _shaftTop = _shaftStand = null;
                _mode = $"hanging on the rope at {here}: hanging more rope below its end (y={v.RopeBottom})";
                RecentEvents.Add($"explore: started hanging on a rope that ends at y={v.RopeBottom}"
                    + (v.Drop is int d ? $", {d} rows over the floor" : " over a drop") + ": hanging more rope below it");
                return GameTaskStatus.Running;
            case HangWay.Ride:
            case HangWay.Build:
                // A leg cut short (a torch placed on the way) leaves the body on its platforms over the drop: the next
                // legs go on to the same floor (Decide), never dig the platforms out.
                _hangFloor = new TilePoint(v.Hang, v.FloorFeet!.Value);
                return StartLeg(new TilePoint(v.Hang, v.FloorFeet!.Value), Along(here - _origin!.Value));
            default:
                return Fail(RopeHang.StuckReason(v));
        }
    }

    /// <summary>The row under the body's floor is known open air in both columns (a 1-tile floor over a cave).</summary>
    private static bool OpenUnderFloor(GameCtx ctx, TilePoint here) =>
        ctx.Grid.Get(here.X, here.Y + 2).Kind == TileKind.Air && ctx.Grid.Get(here.X + 1, here.Y + 2).Kind == TileKind.Air;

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
                if (slot < 0) intent.UseItem = false;
                else if (!_ropeLease.HoldNow(p, slot) || (_rope.WantsPickaxe && p.HeldItem.pick <= 0)) intent.UseItem = false;
                if (slot < 0 && !_rope.WantsPickaxe && !_rope.WantsPlatform)
                {
                    _rope = null;
                    _ropeLease.Restore(p);
                    ControlState.Pending = default;
                    return Fail($"ran out of rope going down from {_ropeFrom} (hanging at {here})");
                }
            }
            ControlState.Pending = intent;
            _mode = $"{_rope.Phase} from {_ropeFrom}";
            return GameTaskStatus.Running;
        }
        ControlState.Pending = default;
        _ropeLease.Restore(p);
        _platformsUsed += Math.Max(0, _ropePlatforms - HeldItemLease.PlatformCount(p)); // a stand over lava
        string? why = _rope.Failure;
        _rope = null;
        if (st == RopeStatus.Landed)
        {
            _ropeDescents++;
            // Landed on the platforms the rope built over lava/water: no digging or walking down from here (both lead
            // into it); the LLM chooses the way to dry ground.
            if (_dir == ExploreDirection.Down && ctx.Grid.Get(here.X, here.Y + 1).Kind != TileKind.Solid
                && ctx.Grid.Get(here.X + 1, here.Y + 1).Kind != TileKind.Solid && LiquidUnder(ctx, here) is { } under)
            {
                _dug += 2;
                return Fail($"went down a rope from {_ropeFrom} to {here} and stand on platforms: {under} right below "
                    + "and no dry ground under the rope (get_map, then explore left/right or build_platforms toward ground; "
                    + "never fight on the platforms: knockback into the lava; the rope above is the way back up)");
            }
            _dug += 2;
            _stalls = 0;
            _digNext = true;
            _mode = "walking";
            return GameTaskStatus.Running;
        }
        _ropeFailures++;
        return Fail($"rope descent from {_ropeFrom} stopped at {here}: {why}");
    }

    // ---- breakthrough: replace the floor of the shaft's last stand with platforms over a deep drop -----------------

    /// <summary>-1 = none; 0/2 mine tile 0/1, 1/3 place a platform there.</summary>
    private int _breakStep = -1;
    private TilePoint[] _breakTiles = Array.Empty<TilePoint>();
    private TilePoint? _breakStand;
    private IGameTask<GameCtx>? _breakTask;

    private int _descentLegs;

    /// <summary>A solid block (not a platform) under either foot.</summary>
    private static bool SolidUnder(GameCtx ctx, TilePoint here) =>
        ctx.Grid.Get(here.X, here.Y + 1).Kind == TileKind.Solid || ctx.Grid.Get(here.X + 1, here.Y + 1).Kind == TileKind.Solid;

    /// <summary>The next 3 rows under the floor are known, dry and open for the body: one more platform step down.</summary>
    private static bool OpenBelow(GameCtx ctx, TilePoint here)
    {
        for (int y = here.Y + 2; y <= here.Y + 4; y++)
            for (int x = here.X; x <= here.X + 1; x++)
                if (ctx.Grid.Get(x, y).Kind != TileKind.Air) return false;
        return true;
    }

    /// <summary>"lava at (x,y)" / "liquid at (x,y)": the first liquid in the 6 rows under the body's columns.</summary>
    private static string? LiquidUnder(GameCtx ctx, TilePoint here)
    {
        for (int y = here.Y + 1; y <= here.Y + 6; y++)
            for (int x = here.X; x <= here.X + 1; x++)
            {
                var k = ctx.Grid.Get(x, y).Kind;
                if (k == TileKind.Lava) return $"lava at ({x},{y})";
                if (k is TileKind.Water or TileKind.Honey) return $"liquid at ({x},{y})";
            }
        return null;
    }

    /// <summary>Two platforms in the inventory, both floor tiles solid and diggable: start the swap.</summary>
    private bool TryBreakThrough(GameCtx ctx, TilePoint here)
    {
        if (HeldItemLease.PlatformCount(ctx.Player) < 2) return false;
        var tiles = new[] { new TilePoint(here.X, here.Y + 1), new TilePoint(here.X + 1, here.Y + 1) };
        int power = HeldItemLease.PickPower(ctx.Player);
        foreach (var t in tiles)
        {
            var info = ctx.Grid.Get(t);
            if (info.Kind == TileKind.Platform) continue;
            if (info.Kind != TileKind.Solid || info.Protected || info.PickPowerRequired > power) return false;
        }
        _breakTiles = tiles;
        _breakStand = here;
        _breakStep = 0;
        _breakTask = null;
        _mode = $"breaking through the floor at {here}: platforms over the drop";
        return true;
    }

    private GameTaskStatus TickBreakThrough(GameCtx ctx, TilePoint here)
    {
        if (_breakTask == null)
        {
            if (_breakStep >= 4) { _breakStep = -1; return GameTaskStatus.Running; }
            var t = _breakTiles[_breakStep / 2];
            bool platformThere = ctx.Grid.Get(t).Kind == TileKind.Platform;
            if (_breakStep % 2 == 0)
            {
                if (platformThere) { _breakStep += 2; return GameTaskStatus.Running; }
                _breakTask = new MineTask(new List<TilePoint> { t }, name: "explore");
            }
            else
            {
                int slot = -1;
                for (int i = 0; i < 58 && slot < 0; i++)
                    if (HeldItemLease.IsPlatform(ctx.Player.inventory[i])) slot = i;
                if (slot < 0) return Fail($"ran out of platforms while breaking through at {here}");
                _breakTask = new PlaceTask(ctx.Player, slot, t);
            }
        }
        var st = _breakTask.Tick(ctx);
        if (st == GameTaskStatus.Running)
        {
            KeepCentred(ctx.Player, _breakStand!.Value);
            return GameTaskStatus.Running;
        }
        string? why = _breakTask.Reason;
        _breakTask = null;
        ControlState.Pending = default;
        if (st != GameTaskStatus.Succeeded)
        {
            _breakStep = -1;
            return Fail($"breaking through at {_breakStand}: {(why ?? "step failed")}");
        }
        if (_breakStep % 2 == 0) _dug++;
        else _platformsUsed++;
        _breakStep++;
        return GameTaskStatus.Running;
    }
    /// <summary>A sidestep tunnel being dug (<see cref="ShaftChoice.SidestepTo"/>): walk to this stand once it's open.</summary>
    private TilePoint? _sidestepTo;
    private int _sidesteps;
    private const int MaxSidesteps = 30;

    /// <summary>Failed shaft stands, shared with explore_caves (per world, expiring): a repeated call digs elsewhere.</summary>
    private static ExploreMemory Memory => ExploreCavesTask.Memory;
    private const int MaxShaftWalks = 4, MaxClimbOuts = 2, MaxClimbOut = 30;
    private int _climbOuts;
    private MoveToTask? _shaftWalk;
    private TilePoint _shaftWalkTo;
    private int _shaftWalks;
    /// <summary>This task's failed shaft stands (walks there failed); <see cref="Memory"/> keeps them for later calls.</summary>
    private readonly List<TilePoint> _badShafts = new();
    /// <summary>Stands whose shaft met water (a climb-out): taken again only when blocks wall the water off.</summary>
    private readonly List<TilePoint> _softShafts = new();
    /// <summary>The current shaft's first stand and the last one dug from: remembered as failed when the task fails on a
    /// dig stop.</summary>
    private TilePoint? _shaftTop, _shaftStand;
    /// <summary>Tunnel mode: a surface leg was tried since the last progress (see Decide).</summary>
    private bool _surfaceTried;

    /// <summary>The farthest known surface point ahead (<see cref="ExploreTargets.Surface"/>), as in surface mode.</summary>
    private TilePoint? SurfaceTarget(GameCtx ctx, TilePoint here)
    {
        int remaining = _distance - Along(here - _origin!.Value);
        var ww = ProfileBuilder.WaterWalkState(ctx.Player);
        var stand = new MovementProfile(WaterWalk: ww.Water, LavaWalk: ww.Lava, WaterWalkTicks: ww.Ticks);
        int sign = _dir == ExploreDirection.Left ? -1 : 1;
        return ExploreTargets.Surface(ctx.Grid, here, sign, Math.Min(LegReach, Math.Max(1, remaining)), stand, _failedTargets);
    }

    /// <summary>Nearest visible standable spot (within 60 tiles sideways, ±10 rows) whose shaft below isn't in a
    /// protected area.</summary>
    private static TilePoint? OutsideProtected(GameCtx ctx, TilePoint here)
    {
        for (int d = 1; d <= 60; d++)
            foreach (int sx in new[] { here.X + d, here.X - d })
                for (int dy = -10; dy <= 10; dy++)
                {
                    var c = new TilePoint(sx, here.Y + dy);
                    if (!Pathfinder.CanStand(ctx.Grid, c)) continue;
                    if (Safety.Protection.IsProtectedArea(c.X, c.Y + 1) || Safety.Protection.IsProtectedArea(c.X + 1, c.Y + 1)) continue;
                    if (Safety.Protection.IsProtectedArea(c.X, c.Y + 4)) continue;
                    return c;
                }
        return null;
    }

    private DigPlan Plan(GameCtx ctx, TilePoint here, int power, out ShaftChoice? shaft)
    {
        shaft = null;
        int remaining = Math.Max(1, _distance - _covered);
        if (_dir == ExploreDirection.Down)
        {
            var profile = ProfileBuilder.From(ctx.Player);
            long now = Main.GameUpdateCount;
            // Liquid under the body: another column within ShaftSite.Reach (walked to), never one that already failed.
            shaft = ShaftSite.Choose(ctx.Grid, here, Math.Min(DigPlanner.ShaftChunk, remaining),
                Math.Min(ShaftSite.LookRows, remaining), power, profile.SafeFallTiles, profile.NoFallDamage,
                blocked: s => _badShafts.Any(b => Math.Abs(b.X - s.X) <= 1 && Math.Abs(b.Y - s.Y) <= ExploreMemory.ShaftRows)
                              || Memory.ShaftBlockedHard(s, now),
                seal: SealSpecFor(ctx.Player),
                // Failed earlier only for liquid: again when blocks wall it off now (or it's fully seen and dry).
                softBlocked: s => _softShafts.Any(b => Math.Abs(b.X - s.X) <= 1 && Math.Abs(b.Y - s.Y) <= ExploreMemory.ShaftRows)
                                  || Memory.ShaftBlocked(s, now),
                lavaRoofFromY: Main.UnderworldLayer - UnderworldRoofRows);
            return shaft.Plan;
        }
        int sign = _dir == ExploreDirection.Left ? -1 : 1;
        return DigPlanner.Tunnel(ctx.Grid, here, sign, DigPlanner.TunnelChunk, Math.Min(TunnelScanMax, remaining), power);
    }

    private GameTaskStatus HandleDark(GameCtx ctx, TilePoint here, DigStop stop)
    {
        // torches:false only turns the routine lighting off: a tile that must be dug or fallen past and can't be seen
        // still gets a torch (counted in darkTorches), the way a player lights the next bit of a dark shaft.
        int slot = TorchSlot(ctx.Player);
        if (slot < 0) return Fail($"too dark: no torches (can't see {stop.At})");
        if (_darkFixAt == here) return Fail($"too dark: can't see {stop.At} even after placing a torch");
        var spot = TorchSpot(ctx, here, slot, stop.At);
        if (spot == null) return Fail($"too dark: no spot to place a torch near {here} (can't see {stop.At})");
        _darkFixAt = here;
        StartTorch(ctx.Player, slot, spot.Value, forDark: true);
        return GameTaskStatus.Running;
    }

    /// <summary>Leg targets that a walk failed to reach: not picked again (seen in game: explore kept choosing the same
    /// unreachable spot across a gap and gave up with "no floor to walk on", while move_to crossed it).</summary>
    private readonly HashSet<TilePoint> _failedTargets = new();
    private TilePoint _legTarget;

    /// <summary>explore up's digging leg: a walk to the spot <see cref="ExploreTargets.DigUp"/> rows straight above, which
    /// may dig to a goal inside rock (the planner climbs with a staircase or a platform pillar, unseen tiles as rock).</summary>
    private GameTaskStatus StartDigUp(TilePoint here)
    {
        int remaining = Math.Max(1, _distance - Along(here - _origin!.Value));
        var goal = ExploreTargets.DigUp(here, remaining);
        _digNext = false;
        _legTarget = goal;
        _stallBest = Math.Max(_stallBest, _bestAlong);
        _leg = new MoveToTask(goal, allowDig: true, tolerance: ArrivalTolerance, name: "explore")
        {
            Budget = Budget, PreferBlocks = PreferBlocks, DigToGoal = true, Failures = _walkFailures, NoGo = NoGo,
        };
        _mode = "digging up";
        return GameTaskStatus.Running;
    }

    private GameTaskStatus StartLeg(TilePoint target, int along, int tolerance = 1)
    {
        _legTarget = target;
        _stallBest = Math.Max(_stallBest, _bestAlong);
        _leg = Walk(target, allowDig: _allowDig, tolerance: tolerance);
        _mode = "walking";
        return GameTaskStatus.Running;
    }

    // ---- sub-tasks ---------------------------------------------------------------------------------------------

    /// <summary>Null: the leg finished and the caller should decide what's next.</summary>
    private GameTaskStatus? TickLeg(GameCtx ctx, TilePoint here)
    {
        // Lighting the way mid-leg (on the ground only): cancel, place, and pick a new leg afterwards.
        if (_torches && ctx.Player.velocity.Y == 0f && --_torchCheckIn <= 0)
        {
            _torchCheckIn = TorchCheckTicks;
            if (WantsAutoTorch(ctx, here, out int slot, out var spot))
            {
                _leg!.OnCancel(ctx);
                CountLeg();
                _leg = null;
                StartTorch(ctx.Player, slot, spot, forDark: false);
                return GameTaskStatus.Running;
            }
        }
        var st = _leg!.Tick(ctx);
        if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
        string? legReason = _leg.Reason;
        if (st == GameTaskStatus.Failed) _failedTargets.Add(_legTarget);
        CountLeg();
        _leg = null;
        bool progressed = _bestAlong > _stallBest;
        if (!progressed) _digNext = true;
        if (RecordStall(progressed) is { } fail) return Fail(fail + (legReason != null ? ": " + legReason : ""));
        return null;
    }

    private GameTaskStatus TickShaftWalk(GameCtx ctx)
    {
        var st = _shaftWalk!.Tick(ctx);
        if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
        if (_shaftWalk.Result is MoveToResult r) { _platformsUsed += r.PlatformsUsed; _blocksUsed += r.BlocksUsed; }
        string? why = _shaftWalk.Reason;
        _shaftWalk = null;
        ControlState.Pending = default;
        _mode = "walking";
        if (st != GameTaskStatus.Succeeded)
        {
            _badShafts.Add(_shaftWalkTo);
            Memory.ShaftFailed(_shaftWalkTo, Main.GameUpdateCount);
            _lastDigStop = $"couldn't walk to the shaft column at {_shaftWalkTo}" + (why != null ? $": {why}" : "");
        }
        _digNext = true; // plan the shaft from where the walk ended
        return GameTaskStatus.Running;
    }

    private GameTaskStatus TickMine(GameCtx ctx, TilePoint here)
    {
        var st = _mine!.Tick(ctx);
        if (st == GameTaskStatus.Running)
        {
            // Not while digging a sidestep tunnel: its far columns are dug walking in (the mine's own walks), and
            // centring held the player over its old column ("stuck at Walk", engine 38-drown-shaft-flood-explore-cave).
            if (_dir == ExploreDirection.Down && _sidestepTo == null) KeepCentred(ctx.Player, here);
            return GameTaskStatus.Running;
        }
        string? why = _mine.Reason;
        _dug += _mineTiles!.Count(t => !MineTask.HasMinableTile(t.X, t.Y));
        _mine = null;
        _mineTiles = null;
        ControlState.Pending = default;
        if (_sidestepTo is { } to)
        {
            _sidestepTo = null;
            if (st == GameTaskStatus.Succeeded)
            {
                _shaftWalkTo = to;
                _shaftWalk = Walk(to, allowDig: false, tolerance: 0);
                _mode = $"walking into the sidestep to {to}";
                return GameTaskStatus.Running;
            }
        }
        if (st == GameTaskStatus.Failed)
        {
            if (++_digFailures >= MaxDigFailures) return Fail($"digging failed: {why}");
        }
        else _digFailures = 0;
        bool progressed = _bestAlong > _stallBest;
        _stallBest = Math.Max(_stallBest, _bestAlong);
        // A tunnel chunk moves nobody (the next leg walks in), so only a shaft chunk counts toward stalls.
        if (_dir == ExploreDirection.Down && RecordStall(progressed) is { } fail) return Fail(fail + (why != null ? ": " + why : ""));
        return GameTaskStatus.Running;
    }

    /// <summary>Hold left/right until the hitbox lies within the stand's two columns, so digging both drops it.</summary>
    private GameTaskStatus TickAlign(GameCtx ctx, TilePoint here)
    {
        var p = ctx.Player;
        var stand = _alignTo!.Value;
        float left = p.position.X, min = stand.X * 16f + 1f, max = (stand.X + 2) * 16f - p.width - 1f;
        if (left >= min && left <= max && p.velocity.Y == 0f && Math.Abs(p.velocity.X) < 0.5f)
        {
            _alignTo = null;
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        if (++_alignTicks > AlignTimeoutTicks)
        {
            _alignTo = null;
            _mine?.OnCancel(ctx);
            _mine = null;
            _mineTiles = null;
            ControlState.Pending = default;
            if (RecordStall(false) is { } fail) return Fail($"{fail}: couldn't line up over the shaft at {stand}");
            return GameTaskStatus.Running;
        }
        // Steer to the window's middle; release once friction alone would stop the player there.
        float d = (min + max) / 2f - left, v = p.velocity.X;
        float stopDist = v * v / (2f * Math.Max(p.runSlowdown, 0.05f));
        bool release = Math.Abs(d) < 2f || (Math.Sign(v) == Math.Sign(d) && stopDist >= Math.Abs(d));
        ControlState.Pending = default(ControlIntent) with { Left = !release && d < 0f, Right = !release && d > 0f };
        return GameTaskStatus.Running;
    }

    /// <summary>While swinging at a shaft, nudge the hitbox back inside the body columns if it drifted.</summary>
    private static void KeepCentred(Player p, TilePoint here)
    {
        float left = p.position.X, min = here.X * 16f + 1f, max = (here.X + 2) * 16f - p.width - 1f;
        if (p.velocity.Y != 0f || (left >= min && left <= max)) return;
        ControlState.Pending = ControlState.Pending with { Left = left > max, Right = left < min };
    }

    private GameTaskStatus TickTorch(GameCtx ctx)
    {
        var st = _torch!.Tick(ctx);
        if (st == GameTaskStatus.Running)
        {
            _mode = "placing a torch";
            return GameTaskStatus.Running;
        }
        string? why = _torch.Reason;
        _torch = null;
        ControlState.Pending = default;
        _mode = "walking";
        if (st == GameTaskStatus.Succeeded)
        {
            _torchesPlaced++;
            if (_torchForDark && !_torches) _darkTorches++;
            _torchFailures = 0;
            _settle = LightSettleTicks;
            return GameTaskStatus.Running;
        }
        _badTorchSpots.Add(_torchSpot);
        if (_torchForDark)
        {
            _darkFixAt = null; // the torch never went up: allow another spot
            if (++_torchFailures >= MaxTorchFailures) return Fail($"too dark: couldn't place a torch ({why})");
        }
        return GameTaskStatus.Running;
    }

    private void StartTorch(Player p, int slot, TilePoint spot, bool forDark)
    {
        _torch = new PlaceTask(p, slot, spot);
        _torchSpot = spot;
        _torchForDark = forDark;
        _mode = "placing a torch";
    }

    private bool TryAutoTorch(GameCtx ctx, TilePoint here)
    {
        if (!WantsAutoTorch(ctx, here, out int slot, out var spot)) return false;
        StartTorch(ctx.Player, slot, spot, forDark: false);
        return true;
    }

    /// <summary>Dark body underground (or while digging), no torch within the spacing, a torch in the inventory and a
    /// valid spot within reach.</summary>
    private bool WantsAutoTorch(GameCtx ctx, TilePoint here, out int slot, out TilePoint spot)
    {
        slot = -1;
        spot = default;
        bool underground = here.Y > Main.worldSurface;
        if (!underground && _mode != "digging" && _dug == 0) return false;
        if (!TorchPlanner.ShouldPlace(BodyBrightness(here), NearestTorch(here, TorchPlanner.SpacingTiles))) return false;
        slot = TorchSlot(ctx.Player);
        if (slot < 0) return false;
        var s = TorchSpot(ctx, here, slot, focus: null);
        if (s == null) return false;
        spot = s.Value;
        return true;
    }

    private TilePoint? TorchSpot(GameCtx ctx, TilePoint here, int slot, TilePoint? focus)
    {
        var reach = new ReachSpec(Player.tileRangeX, Player.tileRangeY, ctx.Player.inventory[slot].tileBoost);
        HashSet<TilePoint>? keepClear = null;
        if (_dir == ExploreDirection.Down)
        {
            // Torches in the shaft block the platforms move_to builds to climb back out: prefer the shaft walls' alcoves.
            keepClear = new HashSet<TilePoint>();
            for (int y = here.Y - 8; y <= here.Y; y++) { keepClear.Add(new TilePoint(here.X, y)); keepClear.Add(new TilePoint(here.X + 1, y)); }
        }
        // Blocks still to be dug can't anchor a torch (it would drop): this chunk, and the way ahead.
        var pending = _mineTiles?.ToHashSet() ?? new HashSet<TilePoint>();
        if (_allowDig && _dir == ExploreDirection.Down)
            for (int y = here.Y + 1; y <= here.Y + DigPlanner.ShaftChunk * 2; y++) { pending.Add(new TilePoint(here.X, y)); pending.Add(new TilePoint(here.X + 1, y)); }
        else if (_allowDig && _dir is ExploreDirection.Left or ExploreDirection.Right)
            for (int i = 0; i < TunnelScanMax; i++)
                for (int y = here.Y - 2; y <= here.Y; y++)
                    pending.Add(new TilePoint(_dir == ExploreDirection.Right ? here.X + 2 + i : here.X - 1 - i, y));
        return TorchPlanner.BestSpot(ctx.Grid, TorchCellAt, here, reach, focus, pending, keepClear);
    }

    private TorchCell TorchCellAt(TilePoint t)
    {
        if (!WorldGen.InWorld(t.X, t.Y, 2) || _badTorchSpots.Contains(t) || t.X == NoTorchColumn) return new TorchCell(false, false);
        var tile = Main.tile[t.X, t.Y];
        bool free = (!tile.HasTile || Main.tileCut[tile.TileType]) && tile.LiquidAmount == 0;
        return new TorchCell(free, tile.WallType != WallID.None);
    }

    /// <summary>Inventory slot of a torch (plain torches first), or -1.</summary>
    internal static int TorchSlot(Player p)
    {
        int any = -1;
        for (int i = 0; i < 58; i++)
        {
            var it = p.inventory[i];
            if (it.IsAir || it.createTile != TileID.Torches) continue;
            if (it.type == ItemID.Torch) return i;
            if (any < 0) any = i;
        }
        return any;
    }

    internal static float BodyBrightness(TilePoint here)
    {
        float sum = 0f;
        for (int y = here.Y - 2; y <= here.Y; y++)
            for (int x = here.X; x <= here.X + 1; x++)
                sum += WorldGen.InWorld(x, y) ? Lighting.Brightness(x, y) : 0f;
        return sum / 6f;
    }

    /// <summary>Chebyshev distance from the body to the nearest torch tile within <paramref name="radius"/>, or null.</summary>
    internal static int? NearestTorch(TilePoint here, int radius)
    {
        int? best = null;
        for (int y = here.Y - 1 - radius; y <= here.Y - 1 + radius; y++)
            for (int x = here.X - radius; x <= here.X + 1 + radius; x++)
            {
                if (!WorldGen.InWorld(x, y)) continue;
                var t = Main.tile[x, y];
                if (!t.HasTile || t.TileType != TileID.Torches) continue;
                int d = Math.Max(Math.Abs(x - here.X), Math.Abs(y - (here.Y - 1)));
                if (best == null || d < best) best = d;
            }
        return best;
    }

    // ---- bookkeeping -------------------------------------------------------------------------------------------

    /// <summary>Counts sub-tasks in a row that ended without new progress; returns a failure message at the limit.</summary>
    private string? RecordStall(bool progressed)
    {
        if (progressed)
        {
            _stalls = 0;
            _surfaceTried = false;
            return null;
        }
        int limit = _allowDig ? MaxStalls : MaxWalkStalls;
        return ++_stalls >= limit ? $"no progress after {limit} attempts at {_covered}/{_distance} tiles{LastDigStop}" : null;
    }

    private void UpdateProgress()
    {
        var s = $"{_mode}: {_covered}/{_distance} tiles";
        if (_dug > 0) s += $", dug {_dug}";
        if (_torchesPlaced > 0) s += $", torches {_torchesPlaced}";
        if (_darkTorches > 0) s += $" ({_darkTorches} only because it was too dark to dig on: torches are off)";
        Progress = s;
    }

    private void CancelSubTasks(GameCtx ctx)
    {
        _leg?.OnCancel(ctx);
        CountLeg();
        _mine?.OnCancel(ctx);
        _torch?.OnCancel(ctx);
        _sealPlace?.OnCancel(ctx);
        _sealPlace = null;
        _sealQueue = null;
        _lidPlace?.OnCancel(ctx);
        _lidPlace = null;
        _lidQueue = null;
        _breakTask?.OnCancel(ctx);
        _breakTask = null;
        _rope = null;
        _ropeLease.Restore(ctx.Player);
        _breakStep = -1;
        if (_shaftWalk != null)
        {
            _shaftWalk.OnCancel(ctx);
            if (_shaftWalk.Result is MoveToResult r) { _platformsUsed += r.PlatformsUsed; _blocksUsed += r.BlocksUsed; }
            _shaftWalk = null;
        }
        if (_mineTiles != null) _dug += _mineTiles.Count(t => !MineTask.HasMinableTile(t.X, t.Y));
        _leg = null;
        _mine = null;
        _mineTiles = null;
        _torch = null;
        _alignTo = null;
        ControlState.Pending = default;
    }

    private GameTaskStatus Fail(string reason)
    {
        // A shaft that ended on a dig stop (liquid, too hard, …) isn't dug again by the next call: it picks another column.
        if (_dir == ExploreDirection.Down && _lastDigStop != null)
        {
            // Stopped for liquid: remembered softly (a later call may wall it off), except a shaft's top when it was dug
            // deeper (its own look from up there may not reach the water down the shaft).
            long now = Main.GameUpdateCount;
            bool liquid = _lastDigStopKind is DigStopKind.Liquid or DigStopKind.Lava;
            if (_shaftTop is { } top) Memory.ShaftFailed(top, now, liquid && top == _shaftStand);
            if (_shaftStand is { } cur) Memory.ShaftFailed(cur, now, liquid);
        }
        Reason = reason;
        _stopped = reason;
        return GameTaskStatus.Failed;
    }

    private string DirName => _dir.ToString().ToLowerInvariant();

    private static TilePoint Here(GameCtx ctx)
    {
        var p = ctx.Player;
        return NavMath.StandingTile(NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height), ctx.Grid);
    }

    private int Along(TilePoint d) => _dir switch
    {
        ExploreDirection.Left => -d.X,
        ExploreDirection.Right => d.X,
        ExploreDirection.Down => d.Y,
        _ => -d.Y,
    };

    /// <summary>The next leg's target (<see cref="ExploreTargets"/>): the visible standable cell ahead with the most
    /// progress, or in surface mode the farthest known point of the ground's surface; not beyond the remaining distance.</summary>
    private bool PickTarget(GameCtx ctx, TilePoint here, out TilePoint best)
    {
        int remaining = _distance - Along(here - _origin!.Value);
        var ww = ProfileBuilder.WaterWalkState(ctx.Player);
        var stand = new MovementProfile(WaterWalk: ww.Water, LavaWalk: ww.Lava, WaterWalkTicks: ww.Ticks);
        int reach = Math.Min(ww.Water ? WaterWalkLegReach : LegReach, Math.Max(1, remaining));
        bool horizontal = _dir is ExploreDirection.Left or ExploreDirection.Right;
        int sign = _dir is ExploreDirection.Left or ExploreDirection.Up ? -1 : 1;
        var t = Surface
            ? ExploreTargets.Surface(ctx.Grid, here, sign, reach, stand, _failedTargets)
            : ExploreTargets.Ahead(ctx.Grid, here, sign, horizontal, reach, horizontal ? LateralReach : Lateral, stand, _failedTargets);
        best = t ?? default;
        return t != null;
    }
}
