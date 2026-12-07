using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>Player state in tiles. X is the hitbox's left edge (the hitbox is <see cref="PlayerPhysics.HitboxWidth"/>
/// = 1.25 tiles wide, centred in the 2-wide body at <c>x + 0.375</c>); Y is the feet row (exact when standing:
/// bottom / 16 - 1). Velocities are in tiles per tick; VelY &lt; 0 means rising. OnGround = vanilla's
/// <c>velocity.Y == 0</c>. Build with <see cref="NavMath.FromPixels"/>.</summary>
public readonly record struct PlayerKinematics(float X, float Y, float VelX, float VelY, bool OnGround);

/// <summary>Controls to apply for one tick. CursorTile, when set, is where to aim the cursor. Up is only used to
/// step up onto platforms (vanilla's Collision.StepUp needs it held for those). Interact, when set, asks the game
/// glue to interact with that tile the way a right-click does (open/close a door); it is not a key press. Hook presses
/// the grapple key (vanilla QuickGrapple: the equipped hook is thrown toward the cursor, so set CursorTile too).
/// ClearWeb: the UseItem swing is at a cobweb on the way (CursorTile): any swung tool breaks it, the walk goes on.
/// ShootWeb: the UseItem is a shot (a gun or bow, <see cref="PathFollower.CanShootWebs"/>) down a column of cobwebs the
/// body is about to sink through, aimed at CursorTile: the projectile cuts every web on its line.</summary>
public record struct ControlIntent(bool Left, bool Right, bool Jump, bool Down, bool UseItem, TilePoint? CursorTile, bool Up = false,
    TilePoint? Interact = null, bool Hook = false, bool ClearWeb = false, bool ShootWeb = false);

public enum FollowerStatus { Running, Arrived, Stuck, NeedsReplan }

public readonly record struct FollowerOutput(ControlIntent Intent, FollowerStatus Status, PathStep? Current);

/// <summary>
/// Turns a <see cref="Pathfinder"/> path into per-tick control intents. Call Tick once per game tick.
/// Once Stuck or NeedsReplan is reported the follower stays in that state; build a new one from a fresh path.
///
/// How each step is executed (validated end-to-end against a vanilla-physics sim, FollowerIntegrationTests):
/// <list type="bullet">
/// <item>Horizontal motion steers the hitbox centre to the body centre with a braking-distance speed limit, so the
/// player stops on a waypoint instead of sliding ~1.4 tiles past it. Consecutive same-direction Walk/StepUp/1-tile
/// Fall/Jump steps flow at full speed; the run's last waypoint is the stop point.</item>
/// <item>Running jumps and drops (<see cref="RunningArc"/>, user report "it slows down when going over an edge"): a
/// ledge, gap or lip ahead is taken with a running jump timed by prediction (the middle of the takeoff window, released
/// once high enough), a drop is run off at speed, and in the air the key stays held while the predicted landing is on
/// the path ahead (same row, room to stop). Only when no such arc is clean (touches nothing, lands on full blocks) the
/// careful way below is used.</item>
/// <item>Landings flow into the next move (user report: "it knows where it is going to land and it stops at that block
/// for a fraction of a second"): a carried arc may land on any stand of the path ahead, on the approach of the next
/// jump or short of its stand on the same floor, and chains of drops and jumps are run through
/// (<see cref="LandsOnRun"/>, <see cref="FlowsOn"/>); a careful landing comes down anywhere on the stands the path walks
/// on from (<see cref="Window"/>) and settles on the side the next step leaves by (<see cref="LandingAim"/>); a drop
/// with such a landing zone is run off at speed (<see cref="DropHasRoom"/>); a stand run past on its own row counts
/// as done.</item>
/// <item>Hook / HookHang: the grappling hook (<see cref="HookRide"/>, <see cref="HookSim"/>).</item>
/// <item>Jump (|dx| ≥ 2): run to the support edge (or a wall) and take off there, hold jump to the apex, steer and
/// brake in the air. |dx| ≤ 1: take off near the source. Landing back on the source retries (3 attempts); landing
/// anywhere else reports NeedsReplan.</item>
/// <item>Cobwebs in the bodies of the next steps are broken with a swing on the way (<see cref="ControlIntent.ClearWeb"/>).</item>
/// <item>Dig: hold the centred stance (so a dug-out floor drops the whole hitbox) and mine WorkTile. With the tools'
/// reach given (<c>digReach</c> / <c>cutReach</c>), it swings only while the real hitbox reaches WorkTile
/// (<see cref="Reach.FromKinematics"/>); standing centred and still out of reach for <see cref="OutOfReachPatience"/>
/// ticks it reports NeedsReplan with <see cref="UnreachableWork"/> set (it used to swing at air until the stall
/// watchdog, seen in game at a cactus 3 rows below the feet).</item>
/// <item>BuildPlatform bridging: stop at the source, place, walk on. Climbing: stand centred, jump, place WorkTile
/// once the feet are fully above it (a block can't overlap the hitbox), land on it.</item>
/// <item>BuildDown: stand still at the source and place WorkTile (below the feet), then drop through the platform
/// underfoot (centred, Down for a tick) or walk off the edge, and land on it.</item>
/// <item>DropThrough / straight-down Fall: centre first, then hold Down for a tick (or wait for the dig).</item>
/// <item>Swim (vanilla has no swimming without Flippers): jump off the bottom, holding while rising. With
/// <c>canSwim</c> (Flippers etc.) jump is also pressed again in mid-water whenever the player stops rising.</item>
/// <item>OpenDoor: asks for the door (Interact) already while walking up to it (within
/// <see cref="DoorLookahead"/> steps), so an opened door doesn't break the run; otherwise stops and interacts.
/// CloseDoor: stands still and interacts; given up after <see cref="CloseDoorPatience"/> ticks (someone in the
/// doorway) so a door never strands the path.</item>
/// <item>Water walking (<c>waterWalk</c> / <c>lavaWalk</c>): a walkable liquid surface counts as support like a
/// platform top. Down is only pressed on DropThrough / BuildDown steps, which the planner never puts on a liquid surface
/// (holding Down there sinks).</item>
/// </list>
/// </summary>
public sealed class PathFollower
{
    private const float ArriveTolerance = 0.5f;
    /// <summary>How far below a waypoint's feet row the feet may be when its support is a floor slope or half block:
    /// the hitbox rides the block's surface, up to (almost) a tile under its top (a 45° slope with the hitbox off
    /// centre by <see cref="ArriveTolerance"/>: 0.875). Landing a full row lower (1.0) still doesn't count.</summary>
    private const float LowTopTolerance = 0.95f;
    private const float AlignTolerance = 0.2f;
    private const float StillSpeed = 0.04f;      // tiles/tick (~0.6 px)
    private const float SettleDistance = 0.08f;
    private const float ProgressEpsilon = 0.1f;
    private const int WorkStuckMultiplier = 4;
    private const int MaxJumpAttempts = 3;
    private const int MaxLookahead = 64;
    private const int ResyncWindow = 12, ValidateWindow = 48;
    public const int CloseDoorPatience = 30, DoorLookahead = 4;

    private readonly IReadOnlyList<PathStep> _steps;
    private readonly int _stuckTicks;
    private readonly float _brake, _gravityPx;
    private readonly PlayerPhysics _phys;
    private readonly bool _clearWebs;
    /// <summary>Jump sustain ticks the physics has left (tracked from the intents: a press sets JumpHeight, every held
    /// airborne tick uses one, a release clears it), for <see cref="RunningArc"/> predictions in mid-air.</summary>
    private int _sustain;
    /// <summary>The running jump under way (taken off by <see cref="RunningTakeoff"/>): its release rule.</summary>
    private RunningArc.JumpPlan? _carryJump;
    /// <summary>Consecutive ticks on the ground (0: airborne).</summary>
    private int _grounded;
    /// <summary>A running jump taken off before its source step was reached: the Jump step's index.</summary>
    private int _earlyJump = -1;
    /// <summary>Planned running takeoff: for step <see cref="_tkStep"/>, at tick <see cref="_tkTick"/> with
    /// <see cref="_tkPlan"/>; <see cref="_tkNone"/> = no running jump works (until <see cref="_tkRetry"/>).</summary>
    private int _tkStep = -1, _tkTick, _tkRetry;
    private bool _tkNone;
    private RunningArc.JumpPlan _tkPlan;
    private int _tick;
    private int? _ceiling;
    /// <summary>Flight: the feet level (tiles above the source) a winged jump holds while crossing (<see cref="FlyLevel"/>).</summary>
    private int? _flyLevel;
    private bool _airRising;
    /// <summary>The winged jump has been over its target: the rest is the drop onto it, no climb back to the level.</summary>
    private bool _flyOver;
    private bool? _flyTight;
    /// <summary>A hover aims this far above its level: the bang-bang dips about a pixel under the aim, and a body dipping
    /// under its crossing row catches the obstacle's top (seen in the jungle sim: stopped mid-flight against a ledge).</summary>
    internal const float HoverAbovePx = 3f;
    /// <summary>The hover's aim (after one more held tick) under a ceiling right over the crossing level: under its 6 px.</summary>
    internal const float TightHoverPx = 5f;
    /// <summary>Jump out of a shaft: feet level the body must reach before moving sideways (0 = none), see
    /// <see cref="ShaftLaunch"/>.</summary>
    private int? _shaft;
    private bool _shaftCleared;
    private TilePoint? _prev;
    private bool _flyProgress;
    private int _index;
    private FollowerStatus _terminal = FollowerStatus.Running;

    private float _bestDist = float.MaxValue;
    private int _noProgress;
    private bool _working;
    private bool _airborne, _walkRest;
    private int _attempts;
    private bool _jumpHeld;
    private int _closeTicks;
    private ITileGrid? _grid;
    private readonly bool _canSwim, _waterWalk, _lavaWalk;
    private readonly ReachSpec? _digReach, _cutReach;
    private int _outOfReach;
    private readonly ReachSpec _ropeReach;
    /// <summary>The running RopeDown step's controller (null otherwise).</summary>
    private RopeClimb? _rope;
    private bool _ropeWorking;

    private readonly HookStats? _hookStats;
    /// <summary>The running Hook / HookHang step's controller (null otherwise) and whether it ended where planned.</summary>
    private HookRide? _hookRide;
    private bool _hookDone;
    private int _rideThrows;

    /// <summary>The player's grappling hook as the game reports it; set before every <see cref="Tick"/> (default: none).</summary>
    public HookState Hook { get; set; }

    /// <summary>Set with Stuck when a Hook / HookHang step gave up (the hook didn't latch …).</summary>
    public string? HookFailure { get; private set; }
    /// <summary>The running hook step's phase ("pulled by the hook" …), for progress; hooks thrown so far.</summary>
    public string? HookPhase => _hookRide?.PhaseName;
    public int HookThrows { get; private set; }

    /// <summary>Set when a RopeDown step gave up (lava / water below, rope gone, too dark …), with Stuck.</summary>
    public string? RopeFailure { get; private set; }

    /// <summary>The running RopeDown step wants the pickaxe in hand (never for planned steps; kept for symmetry).</summary>
    public bool RopeWantsPickaxe => _rope?.WantsPickaxe == true;

    /// <summary>Ticks standing centred at a Dig step with its WorkTile out of the tool's reach before giving up on the
    /// step (NeedsReplan, <see cref="UnreachableWork"/>).</summary>
    public const int OutOfReachPatience = 20;

    /// <summary>Set with NeedsReplan when a Dig step's WorkTile was out of the tool's real reach from its stand: the
    /// next plan should not count on working it from there (<see cref="PathOptions.NoWork"/>).</summary>
    public TilePoint? UnreachableWork { get; private set; }

    /// <param name="start">Where the path starts (the planner's start); defaults to the standing tile on the first tick.</param>
    /// <param name="physics">Run constants; braking distances are planned with RunSlowdown.</param>
    /// <param name="canSwim">The player can swim up in mid-water (<see cref="MovementProfile.CanSwim"/>).</param>
    /// <param name="waterWalk">Liquid surfaces of water/honey hold the player (<see cref="MovementProfile.WaterWalk"/>).</param>
    /// <param name="lavaWalk">The lava surface holds the player (<see cref="MovementProfile.LavaWalk"/>).</param>
    /// <param name="digReach">The pickaxe's reach (null: not checked, every Dig step swings).</param>
    /// <param name="cutReach">The axe's reach, for Dig steps at a cactus (null: not checked).</param>
    /// <param name="hook">The equipped grappling hook (Hook / HookHang steps; the caller reports its state every tick
    /// in <see cref="Hook"/>).</param>
    /// <param name="clearWebs">Swing at cobwebs on the way (<see cref="WebAhead"/>; the caller holds a tool for
    /// <see cref="ControlIntent.ClearWeb"/>).</param>
    public PathFollower(IReadOnlyList<PathStep> steps, int stuckTicks = 90, TilePoint? start = null, PlayerPhysics? physics = null,
        bool canSwim = false, bool waterWalk = false, bool lavaWalk = false, ReachSpec? digReach = null, ReachSpec? cutReach = null,
        ReachSpec? ropeReach = null, bool clearWebs = true, HookStats? hook = null)
    {
        _hookStats = hook;
        _clearWebs = clearWebs;
        _ropeReach = ropeReach ?? ReachSpec.Vanilla(0);
        _digReach = digReach;
        _cutReach = cutReach;
        _canSwim = canSwim;
        _waterWalk = waterWalk;
        _lavaWalk = lavaWalk;
        _steps = steps;
        _stuckTicks = stuckTicks;
        _prev = start;
        var phys = physics ?? PlayerPhysics.Vanilla;
        _phys = phys;
        _brake = phys.RunSlowdown / PlayerPhysics.TilePx;
        _gravityPx = phys.Gravity;
    }

    /// <summary>Rows the player falls unhurt (<see cref="MovementProfile.SafeFallTiles"/>; null with no fall damage):
    /// rope rides never let the body drop further (<see cref="RopeRide.SafeFall"/>).</summary>
    public int? SafeFall { get; init; } = 20;

    /// <summary>Rope items carried (<see cref="MovementProfile.RopeCount"/>): a Climb step fills a gap in an old rope on the
    /// way down (<see cref="RopeRide.RopeItems"/>).</summary>
    public int RopeItems { get; init; }

    /// <summary>The caller can shoot (a gun or bow with cheap ammo in the inventory, set every tick): webs hung in a
    /// drop or beside a rope the body is about to sink through are shot clear first (<see cref="WebShotAhead"/>,
    /// <see cref="ControlIntent.ShootWeb"/>).</summary>
    public bool CanShootWebs { get; set; }

    /// <summary>Opt-in: a step that stopped working (a tile came into view as rock, a floor turned out missing) at least
    /// <see cref="SoftInvalidSteps"/> steps and tiles ahead doesn't stop the walk: <see cref="AheadInvalid"/> is set and
    /// the follower keeps going over the steps before it while the owner plans again (it reports NeedsReplan once the
    /// broken step is nearer). Seen in game (dark caves): every reveal up to 48 steps ahead dropped the path and the
    /// player stood still while the next plan was made ("443 replans, 56 full stops" in one explore_caves session).</summary>
    public bool SoftInvalidation { get; init; }
    public const int SoftInvalidSteps = 8;

    /// <summary>With <see cref="SoftInvalidation"/>: a step ahead no longer works (see there); replan now.</summary>
    public bool AheadInvalid { get; private set; }

    /// <summary>The running Climb step hangs rope into a gap right now: hold a rope item.</summary>
    public bool RideWantsRope => _ride?.WantsRope == true;

    public int RemainingSteps => _steps.Count - _index;

    /// <summary>The step being followed (null when done) and where the path ends (play metrics: planned waits, braking
    /// near the end).</summary>
    public PathStep? CurrentStep => _index < _steps.Count ? _steps[_index] : null;

    /// <summary>What the body does in the air on this step, for the bump metric: "carry jump" (a running jump that keeps
    /// its speed), "plain jump", "flight rising" / "flight across" (a winged L, below / at its crossing level), "flight, no
    /// level"; otherwise the step kind.</summary>
    public string? AirMode => CurrentStep is not { } st ? null
        : _carryJump != null ? "carry jump"
        : st.Kind != MoveKind.Jump ? st.Kind.ToString()
        : _phys.Flight?.CanFly != true ? "plain jump"
        : _flyLevel > 0 ? (_airRising ? "flight rising" : "flight across")
        : "flight, no level";
    public TilePoint? FinalPos => _steps.Count > 0 ? _steps[^1].Pos : null;

    /// <summary>Where the current step starts (the previous step's stand, or the start): the failing move's source when
    /// the follower stops Stuck / NeedsReplan (<see cref="FailedMoves.Of"/>).</summary>
    public TilePoint? StepFrom => _prev;

    /// <summary>
    /// The fall the current step takes on purpose (null: none), for the fall rescues (<see cref="Nav.PlannedFall"/>):
    /// a Fall / Jump / DropThrough down to its stand (a DropThrough chain down to the chain's end), safe by distance or
    /// because it ends in liquid; a RopeDown / Climb grab of a rope (a walk off an edge onto it, a slide across its gaps)
    /// down to the rope's lowest row the grid shows now (rope placed on the way extends it).
    /// </summary>
    public PlannedFall? PlannedFall
    {
        get
        {
            if (_terminal != FollowerStatus.Running || _index >= _steps.Count || _prev is not { } from || _grid is not { } g) return null;
            var s = _steps[_index];
            switch (s.Kind)
            {
                case MoveKind.Fall:
                case MoveKind.Jump:
                case MoveKind.DropThrough:
                {
                    var to = s.Kind == MoveKind.DropThrough && _index < _chainEnd && _chainEnd < _steps.Count ? _steps[_chainEnd].Pos : s.Pos;
                    if (to.Y <= from.Y) return null;
                    static bool Wet(TileInfo t) => t.Kind is TileKind.Water or TileKind.Honey;
                    bool wet = Wet(g.Get(to.X, to.Y)) || Wet(g.Get(to.X + 1, to.Y)) || Wet(g.Get(to.X, to.Y + 1)) || Wet(g.Get(to.X + 1, to.Y + 1));
                    return Nav.PlannedFall.Between(from, to, wet ? FallSafety.Liquid : FallSafety.SafeDrop);
                }
                case MoveKind.RopeDown when s.WorkTile is { } w:
                    return RopeBottom(g, w.X, from.Y - 2) is { } rb ? Nav.PlannedFall.OntoRope(from, w.X, rb) : null;
                case MoveKind.Climb when s.WorkTile is { } w:
                {
                    int col = RopeRide.RopeColumn(g, w.X, w.Y);
                    return RopeBottom(g, col, Math.Min(from.Y - 2, w.Y - 2)) is { } cb ? Nav.PlannedFall.OntoRope(from, col, cb) : null;
                }
            }
            return null;
        }
    }

    /// <summary>Gaps of plain air this many rows or fewer in a rope column are slid across (RopeRide / RopeClimb keep Down
    /// held and catch again below).</summary>
    public const int RopeGapRows = 3;

    /// <summary>The lowest rope row in column <paramref name="col"/> reached from row <paramref name="top"/> down
    /// (the first rope at or below it, then on across gaps of up to <see cref="RopeGapRows"/> rows). Null: no rope within
    /// <see cref="RopeClimb.LiquidStopRows"/>+8 rows under <paramref name="top"/>.</summary>
    private static int? RopeBottom(ITileGrid g, int col, int top)
    {
        int r = top;
        while (!g.Get(col, r).Rope)
            if (++r > top + 12 || g.Get(col, r).IsSolid) return null;
        int bottom = r, gap = 0;
        for (int y = r + 1; y < r + 4000 && gap <= RopeGapRows; y++)
        {
            var t = g.Get(col, y);
            if (t.Rope) { bottom = y; gap = 0; }
            else if (t.IsSolid) break;
            else gap++;
        }
        return bottom;
    }

    /// <summary>The steps not yet completed (for overlays).</summary>
    public IEnumerable<PathStep> Remaining
    {
        get
        {
            for (int i = _index; i < _steps.Count; i++) yield return _steps[i];
        }
    }

    public FollowerOutput Tick(PlayerKinematics k, ITileGrid grid)
    {
        if (_terminal != FollowerStatus.Running) return new(default, _terminal, Current);
        _grid = grid;
        _prev ??= Pathfinder.NormalizeStart(grid, NavMath.StandingTile(k, grid));

        // Steps already done count first: a replan when tiles ahead came into view then keeps the progress made (a
        // platform bridge over a pool in an unlit cave replanned at the end of every platform and, the finished step not
        // counted, gave up as "no progress": CrystalClimbTests in the dark).
        for (int guard = 0; _index < _steps.Count && guard < MaxLookahead; guard++)
        {
            if (!Satisfied(_steps[_index], k, grid)) break;
            Advance();
        }
        _tick++;
        _grounded = k.OnGround ? _grounded + 1 : 0;
        if (_earlyJump >= 0)
        {
            // A running jump left the ground before its source step: it is that Jump step now.
            if (!k.OnGround && _earlyJump > _index && _earlyJump < _steps.Count)
            {
                var carry = _carryJump;
                while (_index < _earlyJump) Advance();
                _carryJump = carry;
                _airborne = true;
            }
            _earlyJump = -1;
        }
        int broken = FirstInvalidStep(grid);
        if (broken >= 0 && !(SoftInvalidation && broken - _index >= SoftInvalidSteps
                             && Math.Max(Math.Abs(_steps[broken].Pos.X - _steps[_index].Pos.X), Math.Abs(_steps[broken].Pos.Y - _steps[_index].Pos.Y)) >= SoftInvalidSteps))
            return Finish(FollowerStatus.NeedsReplan);
        AheadInvalid = broken >= 0;
        Resync(k, grid);
        if (_index >= _steps.Count) return Finish(FollowerStatus.Arrived);

        var step = _steps[_index];
        var intent = new ControlIntent();
        var fail = Control(step, k, grid, ref intent);
        if (fail is { } f) return Finish(f);

        if (_clearWebs && CanShootWebs && !intent.UseItem && intent.Interact == null && !intent.Hook && WebShotAhead(k, grid) is { } aim)
        {
            intent.UseItem = true;
            intent.CursorTile = aim;
            intent.ShootWeb = true;
        }
        else if (_clearWebs && !intent.UseItem && intent.Interact == null && step.Kind is MoveKind.Walk or MoveKind.StepUp or MoveKind.Jump
                or MoveKind.Fall or MoveKind.DropThrough or MoveKind.Swim or MoveKind.BuildPlatform or MoveKind.BuildDown or MoveKind.Climb
            && WebAhead(k, grid) is { } web)
        {
            intent.UseItem = true;
            intent.CursorTile = web;
            intent.ClearWeb = true;
        }
        // A build step whose tile holds a cobweb: nothing can be placed into it, so the swing cuts it first (the caller
        // takes a tool for ClearWeb). Before, the step waited until the web tore by itself (seen in the engine: ~90 web
        // ticks per platform descent through a cobweb pocket).
        else if (_clearWebs && intent.UseItem && intent.CursorTile is { } bw && step.Kind is MoveKind.BuildPlatform or MoveKind.BuildDown
                 && grid.Get(bw) is { Web: true, Protected: false })
            intent.ClearWeb = true;
        if (intent.Jump && !_jumpHeld && k.OnGround) _sustain = _phys.JumpHeight;
        else if (intent.Jump && !k.OnGround) _sustain = Math.Max(0, _sustain - 1);
        else if (!intent.Jump) _sustain = 0;
        _jumpHeld = intent.Jump;
        if (UpdateStuck(step, k, IsWork(step.Kind) && !WorkDone(step, grid))) return Finish(FollowerStatus.Stuck);
        return new(intent, FollowerStatus.Running, step);
    }

    private PathStep? Current => _index < _steps.Count ? _steps[_index] : null;

    private int _chainEnd = -1;

    /// <summary>Step <paramref name="i"/> is a climbing BuildPlatform and the next one climbs on straight above it.</summary>
    private bool ChainsUp(int i) =>
        i + 1 < _steps.Count && _prev is { } p && _steps[i].Pos.Y < p.Y && _steps[i + 1] is { Kind: MoveKind.BuildPlatform } n
        && n.Pos.X == _steps[i].Pos.X && n.Pos.Y < _steps[i].Pos.Y;

    /// <summary>Drop-throughs passed in the air by a chained drop (for metrics/tests).</summary>
    public int ChainedDrops { get; private set; }

    /// <summary>The last DropThrough step of the run of DropThrough steps straight down from step <paramref name="i"/>
    /// (same column, each at least 2 rows below the one before) that still ends within a safe fall of
    /// <paramref name="fromY"/>: the body holds Down through the platforms between and lands on that one.</summary>
    private int ChainEnd(int i, float fromY)
    {
        int limit = (SafeFall ?? 1000) - 1;
        int j = i;
        while (j + 1 < _steps.Count && _steps[j + 1].Kind == MoveKind.DropThrough && _steps[j + 1].Pos.X == _steps[j].Pos.X
               && _steps[j + 1].Pos.Y - _steps[j].Pos.Y >= 1 && _steps[j + 1].Pos.Y - fromY <= limit)
            j++;
        return j;
    }

    private FollowerOutput Finish(FollowerStatus status)
    {
        _terminal = status;
        return new(default, status, Current);
    }

    private void Advance()
    {
        if (_index < _chainEnd && _steps[_index].Kind == MoveKind.DropThrough) ChainedDrops++;
        _prev = _steps[_index].Pos;
        _index++;
        _bestDist = float.MaxValue;
        _noProgress = 0;
        _working = false;
        _airborne = false;
        _walkRest = false;
        _attempts = 0;
        _ceiling = null;
        _flyLevel = null;
        _flyOver = false;
        _flyTight = null;
        _shaft = null;
        _shaftCleared = false;
        _closeTicks = 0;
        _outOfReach = 0;
        _rope = null;
        _carryJump = null;
        _ride = null;
        _rideDone = false;
        _winStep = -1;
        _hookRide = null;
        _hookDone = false;
        _rideThrows = 0;
    }

    private static float Tx(TilePoint p) => p.X + PlayerPhysics.CenterOffset;
    private static bool IsWork(MoveKind kind) => kind is MoveKind.Dig or MoveKind.BuildPlatform or MoveKind.BuildDown or MoveKind.OpenDoor;
    private static bool IsDoor(MoveKind kind) => kind is MoveKind.OpenDoor or MoveKind.CloseDoor;

    /// <summary>The reach of the tool a Dig step at <paramref name="w"/> uses (an axe for a cactus), null if unknown.</summary>
    private ReachSpec? WorkReach(ITileGrid grid, TilePoint w) => grid.Get(w).IsCactus ? _cutReach : _digReach;

    private static bool WorkDone(PathStep s, ITileGrid grid)
    {
        if (s.WorkTile is not { } w) return true;
        var t = grid.Get(w);
        return s.Kind switch
        {
            MoveKind.Dig => !t.IsSolid && t.Kind != TileKind.Hazard, // a cactus or thorns (cut) is a hazard, not solid
            MoveKind.OpenDoor => !t.BlocksBody,
            MoveKind.CloseDoor => t.BlocksBody,
            _ => t.IsStandable,
        };
    }

    // ---- completion --------------------------------------------------------------------------------------------

    private bool Satisfied(PathStep s, PlayerKinematics k, ITileGrid grid) => s.Kind switch
    {
        MoveKind.Dig or MoveKind.OpenDoor => WorkDone(s, grid),
        MoveKind.CloseDoor => WorkDone(s, grid) || _closeTicks >= CloseDoorPatience,
        // Pillaring: this block is in and the feet are over it in mid-jump; the next one goes under them on the same
        // jump (a human holds jump and places a block whenever the feet clear a row). Landing on each block first
        // cost a whole jump per row (~1.8 rows/s in the engine).
        MoveKind.BuildPlatform when !k.OnGround && ChainsUp(_index) && WorkDone(s, grid) && k.Y <= s.Pos.Y + ArriveTolerance => true,
        MoveKind.BuildPlatform or MoveKind.BuildDown => WorkDone(s, grid) && StandingAt(s.Pos, k),
        MoveKind.Swim => SwimReached(s.Pos, k),
        // Hanging still on the rope reads as "on the ground" (velocity 0): only the ride itself says it got off.
        MoveKind.Climb => _rideDone || (_ride == null && StandingAt(s.Pos, k) && RopeRide.Floored(k, grid)),
        MoveKind.Hook or MoveKind.HookHang => _hookDone,
        // Falling/jumping into water: the player sinks (no swimming without Flippers), so anywhere at or below
        // the planned entry point counts; the Swim steps that follow lift it back up.
        _ when BodyInLiquid(grid, s.Pos) => Math.Abs(k.X - Tx(s.Pos)) <= ArriveTolerance && k.Y >= s.Pos.Y - ArriveTolerance,
        // A chained drop (ChainEnd): fallen through this step's platform with Down held, on the way to the next.
        MoveKind.DropThrough when _index < _chainEnd && !k.OnGround && k.Y > s.Pos.Y + 0.25f && Math.Abs(k.X - Tx(s.Pos)) <= 0.75f => true,
        MoveKind.Jump or MoveKind.Fall when _airborne && Overshot(s, k) => true,
        // A stand run past on its own row (a carried landing beyond it, on the approach of the jump that follows).
        MoveKind.Walk or MoveKind.StepUp when Overshot(s, k) => true,
        _ => StandingAt(s.Pos, k),
    };

    /// <summary>Landed from this jump / drop on its row but carried a little past it (up to 2.5 tiles, the run's way;
    /// before a jump on, as far as its approach goes: <see cref="ApproachExt"/>): done. (A carried
    /// landing a few pixels beyond the arrival window used to be "not arrived" while the walk ran on to the next jump's
    /// edge and off it.)</summary>
    private bool Overshot(PathStep s, PlayerKinematics k) => _prev is { } p && OvershotAt(_index, p, k);

    private bool OvershotAt(int i, TilePoint p, PlayerKinematics k)
    {
        var s = _steps[i];
        if (!k.OnGround) return false;
        int dir = Math.Sign(s.Pos.X - p.X);
        if (dir == 0 || MathF.Abs(k.Y - s.Pos.Y) > 0.05f) return false;
        float past = (k.X - Tx(s.Pos)) * dir;
        if (past < 0f) return false;
        // Only when the walk goes on the same way at speed: a short hop or a turn next needs the stand itself.
        if (i + 1 >= _steps.Count) return false;
        var n = _steps[i + 1];
        int nd = Math.Sign(n.Pos.X - s.Pos.X);
        if (nd != dir || !Flowing(n, s.Pos) || (n.Kind == MoveKind.Jump && Math.Abs(n.Pos.X - s.Pos.X) <= 1)) return false;
        float lim = 2.5f;
        if (n.Kind == MoveKind.Jump && _grid != null) lim = Math.Max(lim, ApproachExt(_grid, s.Pos, n.Pos, dir) + ArriveTolerance);
        return past <= lim;
    }

    private static bool BodyInLiquidOrLava(ITileGrid grid, TilePoint p)
    {
        for (int y = p.Y - 2; y <= p.Y + 1; y++)
            for (int x = p.X; x <= p.X + 1; x++)
                if (grid.Get(x, y).Kind is TileKind.Water or TileKind.Honey or TileKind.Lava) return true;
        return false;
    }

    private static bool BodyInLiquid(ITileGrid grid, TilePoint p)
    {
        for (int y = p.Y - 2; y <= p.Y; y++)
            for (int x = p.X; x <= p.X + 1; x++)
                if (grid.Get(x, y).Kind is TileKind.Water or TileKind.Honey) return true;
        return false;
    }

    /// <summary>On the ground at p: within <see cref="ArriveTolerance"/> sideways and of its feet row, or up to
    /// <see cref="LowTopTolerance"/> lower when p stands on a floor slope / half block (the feet sink into its row; on
    /// a slope how far depends on where the hitbox is, so a fixed half-tile window flickered on and off).</summary>
    private bool StandingAt(TilePoint p, PlayerKinematics k)
    {
        if (!k.OnGround || Math.Abs(k.X - Tx(p)) > ArriveTolerance) return false;
        float dy = k.Y - p.Y;
        float below = _grid != null && LowTopSupport(_grid, p) ? LowTopTolerance : ArriveTolerance;
        return dy >= -ArriveTolerance && dy <= below;
    }

    private static bool LowTopSupport(ITileGrid grid, TilePoint p) =>
        grid.Get(p.X, p.Y + 1).IsLowTop || grid.Get(p.X + 1, p.Y + 1).IsLowTop;

    private bool SwimReached(TilePoint p, PlayerKinematics k)
    {
        if (Math.Abs(k.X - Tx(p)) > ArriveTolerance) return false;
        // Rising off the bottom overshoots upward waypoints; being at or above one counts.
        bool upward = _prev is { } prev && p.Y < prev.Y;
        return upward ? k.Y <= p.Y + ArriveTolerance : Math.Abs(k.Y - p.Y) <= ArriveTolerance;
    }

    /// <summary>Landed or drifted onto a later waypoint (e.g. carried past by momentum): skip ahead to it.</summary>
    private void Resync(PlayerKinematics k, ITileGrid grid)
    {
        if (_ride != null && !_rideDone) return; // on the rope: "standing" by the velocity only
        if (Hook.Latched || Hook.Flying || (_hookRide != null && !_hookDone)) return; // on the hook: the same
        if (!RopeRide.Floored(k, grid) && k.OnGround && _index < _steps.Count && _steps[_index].Kind == MoveKind.Climb) return;
        int end = Math.Min(_steps.Count, _index + ResyncWindow);
        for (int j = end - 1; j > _index; j--)
        {
            var s = _steps[j];
            if (IsWork(s.Kind) || s.Kind == MoveKind.CloseDoor) continue;
            bool there = s.Kind == MoveKind.Swim ? Math.Abs(k.X - Tx(s.Pos)) <= ArriveTolerance && Math.Abs(k.Y - s.Pos.Y) <= ArriveTolerance
                : StandingAt(s.Pos, k) || (s.Kind is MoveKind.Jump or MoveKind.Fall or MoveKind.Walk or MoveKind.StepUp && OvershotAt(j, _steps[j - 1].Pos, k));
            if (!there) continue;
            bool workPending = false;
            for (int i = _index; i < j; i++)
                if (IsWork(_steps[i].Kind) && !WorkDone(_steps[i], grid)) workPending = true;
            if (workPending) continue;
            while (_index <= j) Advance();
            return;
        }
    }

    // ---- control -----------------------------------------------------------------------------------------------

    private FollowerStatus? Control(PathStep step, PlayerKinematics k, ITileGrid grid, ref ControlIntent intent)
    {
        var prev = _prev!.Value;
        if (Hook.Latched && step.Kind is not (MoveKind.Hook or MoveKind.HookHang))
        {
            // Hanging on the hook and the path goes on without it (a drop the planner found safe): jump lets go.
            intent.Jump = !_jumpHeld;
            return null;
        }
        switch (step.Kind)
        {
            case MoveKind.Hook:
            case MoveKind.HookHang:
                return HookStep(step, prev, k, ref intent);

            case MoveKind.Walk:
                Flow(k, ref intent);
                intent.Interact = UpcomingDoor(grid);
                return null;

            case MoveKind.OpenDoor:
            case MoveKind.CloseDoor:
                if (step.Kind == MoveKind.CloseDoor) _closeTicks++;
                Steer(Tx(prev), k, ref intent);
                intent.Interact = step.WorkTile;
                return null;

            case MoveKind.StepUp:
                Flow(k, ref intent);
                intent.Up = !grid.Get(step.Pos.X, step.Pos.Y + 1).IsSolid && !grid.Get(step.Pos.X + 1, step.Pos.Y + 1).IsSolid;
                return null;

            case MoveKind.Fall:
                if (step.Pos.X == prev.X) Steer(Tx(step.Pos), k, ref intent); // dig-down or mid-air start
                else if (!k.OnGround && step.Pos.Y - prev.Y > 1)
                {
                    // Ran off the edge at speed: keep running if the arc lands on the path ahead, else land right here.
                    _airborne = true;
                    int fd = Math.Sign(step.Pos.X - prev.X);
                    if (Carries(k, grid, fd, RunningArc.JumpPlan.None)) Press(fd, ref intent);
                    else Land(_index, prev, k, grid, ref intent);
                }
                else Flow(k, ref intent);
                return null;

            case MoveKind.DropThrough:
                // A stack of platforms straight below (left in a shaft): one fall with Down held through all of them
                // while the whole drop stays a safe fall, instead of landing and stopping on each (ChainEnd).
                if (k.OnGround && _chainEnd < _index && step.Pos.X == prev.X) _chainEnd = ChainEnd(_index, k.Y);
                if (k.OnGround && k.Y < step.Pos.Y - ArriveTolerance)
                {
                    if (Aligned(Tx(prev), k)) intent.Down = true;
                    else Steer(Tx(prev), k, ref intent);
                }
                else if (_index < _chainEnd)
                {
                    // Vanilla lands on every platform even with Down held (measured in the engine: a stack 1-3 rows apart,
                    // velocity 0 for a tick on each) and drops on through with Down still held: keep it held on the
                    // landing too, so the next row starts at once.
                    intent.Down = true;
                    Steer(Tx(step.Pos), k, ref intent);
                }
                else SteerInto(step.Pos, k, ref intent);
                return null;

            case MoveKind.Dig:
                Steer(Tx(prev), k, ref intent);
                if (step.WorkTile is { } w && WorkReach(grid, w) is { } reach && !Reach.FromKinematics(k, w, reach))
                {
                    // A swing from here would do nothing (vanilla IsTargetTileInItemRange): get centred, and if the tile
                    // is still out of reach there, the plan was wrong about it.
                    if (k.OnGround && Aligned(Tx(prev), k) && ++_outOfReach >= OutOfReachPatience)
                    {
                        UnreachableWork = w;
                        return FollowerStatus.NeedsReplan;
                    }
                    return null;
                }
                _outOfReach = 0;
                intent.UseItem = true;
                intent.CursorTile = step.WorkTile;
                return null;

            case MoveKind.BuildPlatform:
                return Build(step, prev, k, grid, ref intent);

            case MoveKind.BuildDown:
                BuildDown(step, prev, k, grid, ref intent);
                return null;

            case MoveKind.Jump:
                return Jump(step, prev, k, grid, ref intent);

            case MoveKind.RopeDown:
                return RopeDown(step, prev, k, grid, ref intent);

            case MoveKind.Climb:
                return Climb(step, k, grid, ref intent);

            case MoveKind.Swim:
                Steer(Tx(step.Pos), k, ref intent);
                if (step.Pos.Y < k.Y - 0.3f)
                    intent.Jump = k.OnGround ? !_jumpHeld
                        : k.VelY < 0 ? _jumpHeld
                        : _canSwim && !_jumpHeld; // a swimmer strokes again; a non-swimmer waits for the bottom
                return null;
        }
        return null;
    }

    private FollowerStatus? Jump(PathStep step, TilePoint s, PlayerKinematics k, ITileGrid grid, ref ControlIntent intent)
    {
        var t = step.Pos;
        int dx = t.X - s.X, dir = Math.Sign(dx);

        if (!k.OnGround)
        {
            _airborne = true;
            // Hold to the apex (maximum height and air time), unless that would rise past a platform overhead
            // that the descent would then land on.
            _ceiling ??= Pathfinder.JumpPlatformCeiling(grid, s, t, 30);
            bool ballistic = _phys.Flight?.CanFly != true; // the arc RunningArc predicts (no flight to come)
            if (_phys.Flight?.CanFly == true && _carryJump == null && (_flyLevel ??= FlyLevel(grid, s, t, Pathfinder.JumpPlatformCeiling(grid, s, t, 30, spikes: false))) > 0)
            {
                // Wings: climb only to the crossing level, keep that height (the key held only while the ballistic apex
                // is below it: hover), then let go over the target. Held to the apex instead, the wings kept climbing
                // until the flight time ran out (user: "it jumps forward and flies up").
                // Latched: a drop that drifted back past the target (a landing steered onto it) climbed to the level again
                // (town sim: back up into a house wall beside the target).
                bool over = _flyOver |= (k.X - Tx(t)) * dir >= -0.5f;
                // No row of headroom over the level (6 px over the 2.625-row body): one more held tick can lift the apex
                // ~6 px past the aim, into the ceiling (real play: "14 bumps (5662,618) ceiling, flight across", flying
                // into a 3-row pocket under an overhang). There, hold only while the apex after one more held tick (the
                // speed up to 0.5 px/tick faster) stays under the ceiling; under the level the feet catch its floor.
                _flyTight ??= !LevelClear(grid, s, t, _flyLevel.Value + 1, _ceiling.Value - 1);
                intent.Jump = over ? k.Y > t.Y + 1f
                    : _flyTight.Value ? !ApexAbove(k with { VelY = k.VelY - 0.5f / PlayerPhysics.TilePx }, s, _flyLevel.Value, TightHoverPx)
                    : !ApexAbove(k, s, _flyLevel.Value, HoverAbovePx);
                // Let go over the target: the rest is a plain fall, so a landing that keeps the speed into the next jump
                // can be predicted (it used to brake to a standstill on every stand between two flights: engine 205
                // "14 full stops, mostly Jump").
                ballistic = over && !intent.Jump;
            }
            // With wings and no clear crossing level (a crooked way up, a low roof over the source): no higher than a row
            // over the higher end. Held while rising, the wings climbed until the ceiling or the flight time ran out
            // (instance 0, jungle: "move_to: 10 jumps climbed more than 6 tiles above both ends").
            else intent.Jump = _jumpHeld && k.VelY < 0 && !ApexAbove(k, s, _phys.Flight?.CanFly == true && _carryJump == null
                ? Math.Min(_ceiling.Value, Math.Max(0, s.Y - t.Y) + 2) : _ceiling.Value);
            _airRising = _flyLevel is > 0 && k.Y > s.Y - _flyLevel.Value + 0.05f;
            var arc = ArcPlan(s, _ceiling.Value);
            if (_carryJump != null)
                intent.Jump &= _sustain > 0 && !RunningArc.Release(arc, (k.Y + 1f) * PlayerPhysics.TilePx, k.VelY * PlayerPhysics.TilePx, _gravityPx);
            _shaft ??= ShaftLaunch(grid, s, t, dir);
            // Out of a shaft: stay inside the source columns (pressed toward the exit side) until the feet clear the
            // shaft's lip, or the head bonks on the overhang beside it.
            // (Only on the way up to that level: afterwards the hitbox is over the target, maybe settling on a slope.)
            if (_shaft > 0 && k.Y <= s.Y - _shaft.Value + 0.05f) _shaftCleared = true;
            if (_shaft > 0 && !_shaftCleared && k.VelY < 0) Steer(EdgeX(s, dir), k, ref intent);
            // Wings below the crossing level: drift only as far as the body stays clear up to that level. The flight is an
            // L (FlyLevel), but steered at the target from takeoff the body cut the corner of the ledge / hole on the way
            // (user: "the bot keeps flying into walls"; sim: up through a hole beside the stand, stuck under the slab).
            else if (_flyLevel > 0 && _carryJump == null && dir != 0 && WingLimit(s, t, k, grid, k.VelY) is { } e)
                Press(LimitKey(e, dir, k.X, k.VelX, _brake), ref intent);
            // Keep the speed when the arc (predicted, key held) lands on the path ahead and can stop before the run's
            // end; otherwise aim for this jump's own landing spot: carrying speed past it lands wherever the arc ends
            // (e.g. on a platform above the planned row).
            else if (dir != 0 && (_carryJump != null || ballistic)
                     && Carries(k, grid, dir, arc with { Sustain = _sustain, Held = _jumpHeld })) Press(dir, ref intent);
            else Land(_index, s, k, grid, ref intent);
            return null;
        }

        if (_airborne)
        {
            // Landed, but Satisfied() didn't accept it: back on the source (retry), a little short of the target on
            // its row (an obstacle on the way ate some air time: walk the rest), or somewhere else (off the path).
            _airborne = false;
            _flyOver = false;
            var here = Pathfinder.NormalizeStart(grid, NavMath.StandingTile(k, grid));
            if (StandingAt(s, k)) here = s;
            if (here.Y == t.Y && Math.Abs(here.X - t.X) <= 2) _walkRest = true;
            else if (here != s) return FollowerStatus.NeedsReplan;
            else if (++_attempts >= MaxJumpAttempts) return FollowerStatus.Stuck;
        }
        if (_walkRest)
        {
            Flow(k, ref intent);
            return null;
        }

        float txs = Tx(s);
        bool ready;
        _shaft ??= ShaftLaunch(grid, s, t, dir);
        if (_shaft <= 0 && dir != 0 && !_walkRest && _attempts == 0)
        {
            var go = RunningTakeoff(_index, s, k, grid);
            if (go != Takeoff.Fallback)
            {
                if (go == Takeoff.Now && !_jumpHeld)
                {
                    intent.Jump = true;
                    _carryJump = _tkPlan;
                    _tkStep = -1;
                }
                Flow(k, ref intent);
                return null;
            }
        }
        if (_shaft != 0)
        {
            // A run-up would carry the hitbox under the overhang / into the hazard: take off standing at the edge.
            _shaftCleared = false; // (a retry after landing back on the source starts over)
            float edge = EdgeX(s, dir);
            // Aligned, and the hitbox still inside the source columns: AlignTolerance (0.2) is more than EdgeX's margin
            // (0.15), and a hitbox a pixel into the next column bonks on the overhang (seen in the fuzz after a faster
            // approach: takeoff at 1/16 px over the column line, head into the rock, "path changed at Jump").
            bool inside = dir > 0 ? k.X + PlayerPhysics.HitboxWidth <= s.X + 2f - 0.02f : k.X >= s.X + 0.02f;
            if (Aligned(edge, k) && inside && !_jumpHeld && WingsRefilled) intent.Jump = true;
            Steer(edge, k, ref intent);
            return null;
        }
        if (Math.Abs(dx) <= 1)
            ready = dx == 0 ? Aligned(txs, k) : Math.Abs(k.X - txs) <= 0.6f;
        else
        {
            // Judge by where the hitbox will be next tick: at running speed (0.19 tiles/tick) the takeoff window
            // is only a couple of ticks wide, and running into a 1-tile bump would auto-step us off the source.
            var next = k with { X = k.X + k.VelX };
            float along = (next.X - txs) * dir;
            // (Or held at a winged L's drift limit short of the window: it waited there for good, "stuck at Jump", in a
            // 2-wide pit and under a ledge's lip in the town / corrupt sims.)
            ready = along >= -0.25f
                    && (along >= 0.375f || LosingSupport(k, grid, s.Y + 1) || Blocked(next, grid, dir)
                        || _phys.Flight?.CanFly == true && WingLimit(s, t, k, grid, -_phys.JumpSpeed / PlayerPhysics.TilePx) is { } lim
                        && (k.X - lim) * dir >= -0.05f);
        }
        if (ready && !_jumpHeld && WingsRefilled) intent.Jump = true;

        if (dir == 0) Steer(txs, k, ref intent);
        // A winged L whose rise must stay near the source (a hole beside it, an overhang): no faster at takeoff than stops
        // by the drift limit (at a full run the body sailed past a 3-wide hole and stuck under the slab beside it).
        else if (_phys.Flight?.CanFly == true && WingLimit(s, t, k, grid, -_phys.JumpSpeed / PlayerPhysics.TilePx) is { } e
                 && (e - k.X) * dir < k.VelX * dir * k.VelX * dir / (2f * _brake)) Steer(e, k, ref intent);
        else Flow(k, ref intent);
        return null;
    }

    /// <summary>The hitbox x a winged jump from s to t may drift to while rising at vy (<see cref="RiseLimit"/>), if limited.</summary>
    private float? WingLimit(TilePoint s, TilePoint t, PlayerKinematics k, ITileGrid grid, float vy)
    {
        int dir = Math.Sign(t.X - s.X);
        _ceiling ??= Pathfinder.JumpPlatformCeiling(grid, s, t, 30);
        if ((_flyLevel ??= FlyLevel(grid, s, t, Pathfinder.JumpPlatformCeiling(grid, s, t, 30, spikes: false))) <= 0) return null;
        return RiseLimit(grid, k.X, k.Y, k.VelX, vy, _phys.RunAcceleration / PlayerPhysics.TilePx, s, s.Y - _flyLevel.Value, dir, t.X)
            is { } lim ? EdgeX(new TilePoint(lim, s.Y), dir) : null;
    }

    /// <summary>A winged takeoff waits for one update on the ground: vanilla refills the flight time only in an update
    /// that starts standing and doesn't jump (engine 218: a jump pressed on the touchdown tick flew on with 6 ticks of
    /// flight left and fell into the pit it was crossing).</summary>
    private bool WingsRefilled => _phys.Flight?.CanFly != true || _grounded > 1;

    private FollowerStatus? Build(PathStep step, TilePoint s, PlayerKinematics k, ITileGrid grid, ref ControlIntent intent)
    {
        bool done = WorkDone(step, grid);
        var w = step.WorkTile ?? step.Pos + new TilePoint(0, 1);
        bool climbing = step.Pos.Y < s.Y;

        if (!climbing)
        {
            if (done)
            {
                Flow(k, ref intent);
                return null;
            }
            Steer(Tx(s), k, ref intent); // stop at the edge first: momentum would carry us off it
            intent.UseItem = true;
            intent.CursorTile = w;
            return null;
        }

        float txs = Tx(s);
        if (!k.OnGround)
        {
            _airborne = true;
            _ceiling ??= Pathfinder.JumpPlatformCeiling(grid, s, step.Pos, 30);
            // Placed: let go (the rest of the rise is overshoot to fall back from). Holding on, a water jump carried the
            // body ~8 tiles up whatever the climb needed and the slow sink back onto the new tile outlasted the
            // follower's no-progress limit: "stuck at BuildPlatform" over and over (seen in the real-terrain fuzz
            // building with blocks in a flooded cave).
            // Nor rise past placing reach: vanilla places at most 2 rows under the feet (tileRangeY 4), so a full jump
            // outran the column after one block and only placed the next one falling back (~2.6 rows/s with chaining).
            // Capping the apex there places two blocks a hop, ~24 ticks: ~5 rows/s (engine: 2 before; the use time, 10
            // ticks, caps it at 6).
            int reach = s.Y - w.Y + 3;
            intent.Jump = _jumpHeld && k.VelY < 0 && !done && !ApexAbove(k, s, Math.Min(_ceiling.Value, reach));
            Steer(txs, k, ref intent);
            // Place it once the feet are above the work tile, then land on it. Clear of its top even after this tick's
            // move: a block (dirt, stone; unlike a platform) isn't placed where it would overlap the hitbox.
            if (!done && k.Y + Math.Max(0f, k.VelY) <= w.Y - 1 - 0.01f)
            {
                intent.UseItem = true;
                intent.CursorTile = w;
            }
            return null;
        }

        if (_airborne)
        {
            _airborne = false;
            if (++_attempts >= MaxJumpAttempts) return FollowerStatus.Stuck;
        }
        Steer(txs, k, ref intent);
        if (Aligned(txs, k) && !_jumpHeld && k.Y > step.Pos.Y + ArriveTolerance) intent.Jump = true;
        return null;
    }

    private void BuildDown(PathStep step, TilePoint s, PlayerKinematics k, ITileGrid grid, ref ControlIntent intent)
    {
        bool onSource = k.OnGround && k.Y < step.Pos.Y - ArriveTolerance;
        if (!WorkDone(step, grid))
        {
            // Place it from the source; never leave before it exists (the drop below isn't safe).
            if (onSource) Steer(Tx(s), k, ref intent);
            else SteerInto(step.Pos, k, ref intent);
            intent.UseItem = onSource;
            intent.CursorTile = step.WorkTile;
            return;
        }
        if (!onSource)
        {
            SteerInto(step.Pos, k, ref intent);
            return;
        }
        if (step.Pos.X == s.X)
        {
            // Through the platform underfoot: centre over the new one first, then Down for a tick.
            if (Aligned(Tx(s), k)) intent.Down = true;
            else Steer(Tx(s), k, ref intent);
        }
        else Steer(Tx(step.Pos), k, ref intent); // walk off the edge (slowly: the landing is right below)
    }

    /// <summary>Last row rigged from the stand: 3 under the feet, or down to an existing rope's top a little lower (the
    /// rig then joins it: rows above a rope are held by it, placed from its top up).</summary>
    private static int RigBottom(ITileGrid g, int col, int feet)
    {
        for (int r = feet + 4; r <= feet + 5; r++)
            if (g.Get(col, r).Rope) return r - 1;
        return feet + 3;
    }

    /// <summary>A RopeDown step (<see cref="RopeClimb"/>): rig the rope from the source (rows from the head down to 3 under
    /// the feet), walk off holding Down to grab it, then hang the rest tile by tile while climbing down to the landing.</summary>
    private FollowerStatus? RopeDown(PathStep step, TilePoint s, PlayerKinematics k, ITileGrid grid, ref ControlIntent intent)
    {
        if (step.WorkTile is not { } w) return FollowerStatus.NeedsReplan;
        if (_rope == null)
        {
            int dir = Math.Sign(step.Pos.X - s.X);
            // Already hanging on the rope (the walk started on it): hang it on below its end from here.
            _rope = RopeRide.Hanging(k, grid) && RopeClimb.CentreColumn(k) == w.X
                ? new RopeClimb(w.X, s.Y, RopeClimb.GrabRow(k), s.Y, w.Y, w.Y - s.Y + 2, k.X, grabWithUp: true, _ropeReach) { StartHanging = true }
                : new RopeClimb(w.X, s.Y, s.Y - 2, Math.Min(RigBottom(grid, w.X, s.Y), w.Y), w.Y, w.Y - s.Y + 2,
                    dir > 0 ? w.X + 0.15f : w.X - 0.4f, grabWithUp: false, _ropeReach);
        }
        var st = _rope.Tick(k, grid, ref intent);
        _ropeWorking = _rope.Working;
        if (st == RopeStatus.Failed)
        {
            RopeFailure = _rope.Failure;
            return FollowerStatus.Stuck;
        }
        // Landed somewhere else than planned (a ledge in the other body column): plan on from there.
        if (st == RopeStatus.Landed && !StandingAt(step.Pos, k)) return FollowerStatus.NeedsReplan;
        return null;
    }

    /// <summary>Steps ahead whose bodies are checked for cobwebs to break (<see cref="WebAhead"/>).</summary>
    public const int WebLookahead = 4;
    /// <summary>Rows of a drop checked for cobwebs between its two stands.</summary>
    public const int WebDropRows = 12;

    /// <summary>
    /// A cobweb in the body the player stands in or in the bodies of the next <see cref="WebLookahead"/> steps, within the
    /// pickaxe's reach (any reach when unknown): the nearest one. Walking into a web clamps the speed to about 1 px/tick
    /// until it tears; one swing of any tool breaks it, so the walk swings at it while it keeps moving (user report: "you
    /// walk through it without removing which is very slow"). Webs beside the route are left alone.
    /// </summary>
    private TilePoint? WebAhead(PlayerKinematics k, ITileGrid grid)
    {
        TilePoint? best = null;
        float bestD = float.MaxValue;
        float cx = k.X + PlayerPhysics.HitboxWidth / 2f, cy = k.Y - 0.3f;
        void Check(TilePoint body, bool bottomRowOnly = false)
        {
            for (int r = bottomRowOnly ? body.Y : body.Y - 2; r <= body.Y; r++)
                for (int c = body.X; c <= body.X + 1; c++)
                {
                    if (grid.Get(c, r) is not { Web: true, Protected: false }) continue;
                    var w = new TilePoint(c, r);
                    if (_digReach is { } reach && !Reach.FromKinematics(k, w, reach)) continue;
                    float d = MathF.Abs(c + 0.5f - cx) + MathF.Abs(r + 0.5f - cy);
                    if (d < bestD) (best, bestD) = (w, d);
                }
        }
        void CheckCell(int c, int r)
        {
            if (grid.Get(c, r) is not { Web: true, Protected: false }) return;
            var w = new TilePoint(c, r);
            if (_digReach is { } reach && !Reach.FromKinematics(k, w, reach)) return;
            float d = MathF.Abs(c + 0.5f - cx) + MathF.Abs(r + 0.5f - cy);
            if (d < bestD) (best, bestD) = (w, d);
        }
        // The cells the hitbox really overlaps (a body hanging on a rope is centred on the rope column and touches
        // the columns on both sides, which the 2x3 standing body doesn't cover).
        int hc0 = (int)MathF.Floor(k.X + 0.01f), hc1 = (int)MathF.Floor(k.X + PlayerPhysics.HitboxWidth - 0.01f);
        int hBottom = (int)MathF.Floor(k.Y + 1f - 0.01f);
        int hTop = (int)MathF.Floor(k.Y + 1f - PlayerPhysics.HitboxHeightPx / (float)PlayerPhysics.TilePx + 0.01f);
        for (int r = hTop; r <= hBottom; r++)
            for (int c = hc0; c <= hc1; c++) CheckCell(c, r);
        var from = NavMath.StandingTile(k);
        Check(from);
        int end = Math.Min(_steps.Count, _index + WebLookahead);
        for (int i = _index; i < end; i++)
        {
            var to = _steps[i].Pos;
            if (_steps[i].Kind == MoveKind.Climb && _steps[i].WorkTile is { } rope)
            {
                // A rope ride: the body slides along the rope column, centred on it, so it brushes the webs in the
                // columns on both sides too (seen in game: 121 web ticks per trip down the town shaft's rope; the
                // engine scene 152-web-rope-down: 126 -> 69). Cut the ones in the rows the body is about to pass.
                int dir = to.Y >= hBottom ? 1 : -1;
                int r0 = dir > 0 ? hBottom + 1 : hTop - 1;
                int rEnd = dir > 0 ? to.Y : to.Y - 2;
                for (int r = r0, n = 0; (dir > 0 ? r <= rEnd : r >= rEnd) && n < WebDropRows; r += dir, n++)
                    for (int c = rope.X - 1; c <= rope.X + 1; c++) CheckCell(c, r);
                Check(to);
                from = to;
                continue;
            }
            // A drop: the body also passes the rows between the two stands (a pit hung with webs). Only the landing was
            // checked, so the webs were met one by one in mid-fall.
            for (int r = from.Y + 1, n = 0; r <= to.Y - 3 && n < WebDropRows; r++, n++) Check(new TilePoint(to.X, r), bottomRowOnly: true);
            // A rise (a jump, a climb onto a ledge): the head passes the rows above the source stand and beside the
            // target before it gets there; a web in them clamps the jump (seen in the engine: 40-70 web ticks on Jump
            // steps per explore_caves run).
            for (int r = from.Y - 3, n = 0; r >= to.Y - 2 && n < WebDropRows; r--, n++)
            {
                Check(new TilePoint(from.X, r), bottomRowOnly: true);
                if (to.X != from.X) Check(new TilePoint(to.X, r), bottomRowOnly: true);
            }
            Check(to);
            from = to;
        }
        return best;
    }

    /// <summary>Webs in one column below the body that make a shot worth it (one shot clears the column; a pickaxe
    /// cuts one web per use, about as slow as sinking through it: engine 152-web-shaft-fall, ~210 web ticks either way).</summary>
    public const int MinShotWebs = 3;
    /// <summary>Rows below the feet a shot is aimed through.</summary>
    public const int WebShotRows = 30;
    /// <summary>Ticks before the same column is shot at again (the projectile still flying, or a miss).</summary>
    public const int WebShotRetryTicks = 60;
    private readonly Dictionary<int, int> _shotAt = new();

    /// <summary>The caller fired the <see cref="ControlIntent.ShootWeb"/> shot at <paramref name="aim"/>: that column
    /// waits <see cref="WebShotRetryTicks"/> before another.</summary>
    public void WebShotFired(TilePoint aim) => _shotAt[aim.X] = _tick;

    /// <summary>
    /// A column of cobwebs the body is about to sink through (a drop of the next steps, or beside the rope of a Climb
    /// down): where to aim a shot that clears it, or null. Webs slow a falling body to about 1 px/tick and a pickaxe
    /// breaks one per use (the swing's arc cuts webs level with the body, never below the feet), so a web-hung drop was
    /// waded whatever was cut (seen in game: 121-268 web ticks in shafts). A bullet or arrow cuts every web on its line
    /// (measured in the engine: one Musket Ball down a 2-wide shaft cleared its column through two clumps). The aim is
    /// the column's lowest web of the run below the feet (the line stops at the first solid tile), one shot per
    /// column every <see cref="WebShotRetryTicks"/> ticks, only for <see cref="MinShotWebs"/> or more webs.
    /// </summary>
    private TilePoint? WebShotAhead(PlayerKinematics k, ITileGrid grid)
    {
        int hc0 = (int)MathF.Floor(k.X + 0.01f), hc1 = (int)MathF.Floor(k.X + PlayerPhysics.HitboxWidth - 0.01f);
        int feet = (int)MathF.Floor(k.Y + 1f - 0.01f);
        TilePoint? best = null;
        int bestN = 0;
        void Column(int c, int r0, int r1)
        {
            if (_shotAt.TryGetValue(c, out int at) && _tick - at < WebShotRetryTicks) return;
            int n = 0, low = -1;
            for (int r = r0; r <= r1 && r <= feet + WebShotRows; r++)
            {
                var t = grid.Get(c, r);
                if (t.Web && !t.Protected) { n++; low = r; continue; }
                if (t.Kind is not (TileKind.Air or TileKind.Platform)) break;
            }
            if (n >= MinShotWebs && n > bestN) (best, bestN) = (new TilePoint(c, low), n);
        }
        int end = Math.Min(_steps.Count, _index + WebLookahead);
        var from = NavMath.StandingTile(k);
        for (int i = _index; i < end; i++)
        {
            var st = _steps[i];
            // (A Jump down: with wings the planner jumps into a shaft from a few tiles away; it ends in the same drop.)
            if (st.Kind is MoveKind.Fall or MoveKind.DropThrough or MoveKind.Jump && st.Pos.Y > from.Y + 2)
            {
                // The drop's columns, from the body's feet (or the stand's row) down to the landing.
                int r0 = Math.Max(feet - 2, from.Y - 2);
                for (int c = st.Pos.X; c <= st.Pos.X + 1; c++)
                    if (c >= hc0 - 2 && c <= hc1 + 2) Column(c, r0, st.Pos.Y);
            }
            else if (st.Kind == MoveKind.Climb && st.WorkTile is { } rope && st.Pos.Y > feet + 2)
            {
                for (int c = rope.X - 1; c <= rope.X + 1; c += 2) Column(c, feet - 2, st.Pos.Y);
            }
            else if (st.Kind is not (MoveKind.Walk or MoveKind.Fall or MoveKind.DropThrough)) break;
            from = st.Pos;
        }
        return best;
    }

    /// <summary>A Climb step (<see cref="RopeRide"/>): grab the rope hanging there, ride it to the hang row, get off at Pos.</summary>
    private FollowerStatus? Climb(PathStep step, PlayerKinematics k, ITileGrid grid, ref ControlIntent intent)
    {
        if (step.WorkTile is not { } w) return FollowerStatus.NeedsReplan;
        _ride ??= new RopeRide(RopeRide.RopeColumn(grid, w.X, w.Y), w.X, w.Y, step.Pos) { SafeFall = SafeFall, RopeItems = RopeItems, RopeReach = _ropeReach };
        var st = _ride.Tick(k, grid, ref intent);
        switch (st)
        {
            case RideStatus.Arrived:
                _rideDone = true;
                return null;
            case RideStatus.Failed:
                // A real failure (couldn't grab, stalled, missed the exit 3 times): Stuck, so the walk's failed-move
                // memory (RouteKeeper) avoids this ride next time.
                RideFailure = _ride.Failure;
                return FollowerStatus.Stuck;
            case RideStatus.LandedElsewhere:
                return FollowerStatus.NeedsReplan;
        }
        return null;
    }

    /// <summary>A Hook / HookHang step (<see cref="HookRide"/>).</summary>
    private FollowerStatus? HookStep(PathStep step, TilePoint from, PlayerKinematics k, ref ControlIntent intent)
    {
        if (step.WorkTile is not { } latch || _hookStats == null) return FollowerStatus.NeedsReplan;
        _hookRide ??= new HookRide(from, latch, step.Pos, step.Kind == MoveKind.Hook, _phys, step.Aim, _hookStats);
        var st = _hookRide.Tick(k, Hook, _grid!, ref intent);
        HookThrows += _hookRide.Throws - _rideThrows;
        _rideThrows = _hookRide.Throws;
        switch (st)
        {
            case HookRideStatus.Done:
                _hookDone = true;
                return null;
            case HookRideStatus.Failed:
                HookFailure = _hookRide.Failure;
                return FollowerStatus.Stuck;
            case HookRideStatus.Elsewhere:
                // A hook move that latched another tile than planned failed as planned (the walk plans on from the hang):
                // reported as Stuck so the walk remembers it (FailedMoves; seen in game: the same mispredicted throw
                // replanned and thrown again until "path changed at HookHang (4404,1390) (repeatedly)").
                HookFailure = "latched another tile than planned";
                return FollowerStatus.Stuck;
        }
        return null;
    }

    /// <summary>Set with NeedsReplan when a Climb step gave up (couldn't grab, stalled on the rope ...).</summary>
    public string? RideFailure { get; private set; }

    /// <summary>The running Climb step's controller (null otherwise) and whether it got off at the step's stand.</summary>
    private RopeRide? _ride;
    private bool _rideDone;
    /// <summary>The running Climb step's phase ("riding the rope" ...), for progress.</summary>
    public string? RidePhase => _ride?.Phase;

    /// <summary>Hitbox left edge pressed toward the dir side of the body at s, without entering the next column.</summary>
    private static float EdgeX(TilePoint s, int dir) => dir > 0 ? s.X + 2f - PlayerPhysics.HitboxWidth - 0.15f : s.X + 0.15f;

    /// <summary>
    /// A jump from s to t whose arc must not drift sideways before the feet reach the launch level (the lowest level from
    /// which the body crosses the whole span; below it something is in the way). Usually that something is a wall that
    /// simply stops the hitbox, but two cases hurt (both seen in the real-terrain fuzz):
    /// <list type="bullet">
    /// <item>A shaft: the column beside the source on t's side is open at the source body's height but blocked higher,
    /// below the launch level. A hitbox that drifts into it while rising bonks on that overhang, and the jump fails
    /// (running to the edge of a 2-wide shaft, jumping, head into the rock beside it, into the pit below).</item>
    /// <item>Cactus / lava / spikes below the launch level between source and target: the run-up carried the hitbox
    /// into them before the feet had risen above them.</item>
    /// </list>
    /// Returns that launch level (feet tiles above s.Y) for such a jump, <see cref="ArcTakeoff"/> for a jump over an obstacle to a target no higher, else 0. The follower then takes off standing and
    /// keeps the hitbox inside the source columns until the feet are up there.
    /// </summary>
    /// <summary><see cref="ShaftLaunch"/>: a jump over an obstacle along the standing arc (take off standing at the edge,
    /// steer toward the target from the first tick).</summary>
    public const int ArcTakeoff = -1;

    public static int ShaftLaunch(ITileGrid grid, TilePoint s, TilePoint t, int dir)
    {
        if (dir == 0) return 0;
        static bool Deadly(TileInfo i) => i.Kind is TileKind.Lava or TileKind.Hazard;
        int x0 = Math.Min(s.X, t.X), x1 = Math.Max(s.X, t.X) + 1;
        // As the planner (Pathfinder.Jumps): the crossing level, then down while every lower level is clear across.
        bool ClearAt(int a)
        {
            for (int x = x0; x <= x1; x++)
                for (int r = s.Y - a - 2; r <= s.Y - a; r++)
                {
                    var i = grid.Get(x, r);
                    if (i.BlocksBody || Deadly(i)) return false;
                }
            return true;
        }
        int launch = s.Y - Math.Min(s.Y, t.Y) + 1;
        if (t.Y >= s.Y && !ClearAt(1))
        {
            // Over something taller than a tile to a target no higher: the planner checked the standing arc
            // (Pathfinder.ArcClear), so take off standing at the edge and steer at once.
            return ArcTakeoff;
        }
        while (launch > 0 && ClearAt(launch - 1)) launch--;
        if (launch <= 0) return 0;
        int c = dir > 0 ? s.X + 2 : s.X - 1;
        // Hazards anywhere the hitbox could drift through below the launch level.
        int cx0 = dir > 0 ? s.X + 2 : x0, cx1 = dir > 0 ? x1 : s.X - 1;
        for (int x = cx0; x <= cx1; x++)
            for (int r = s.Y - launch - 2; r <= s.Y; r++)
                if (Deadly(grid.Get(x, r))) return launch;
        // A wall right beside: the hitbox can't drift into it. Not a ceiling slope: its open lower corner lets the
        // hitbox in, and rising there the head bonks on its underside (seen in game: "stuck at Jump (4174,721)
        // (repeatedly)" in a narrow V shaft, the jump clipping a 'slope up-right (ceiling)' beside the head).
        for (int r = s.Y - 2; r <= s.Y; r++)
            if (grid.Get(c, r) is { BlocksBody: true } w && w.Slope is not (TileSlope.UpLeft or TileSlope.UpRight)) return 0;
        for (int r = s.Y - launch - 2; r <= s.Y - 3; r++)
            if (grid.Get(c, r).BlocksBody) return launch;
        return 0;
    }

    /// <summary>Would releasing jump now still carry the feet above `levels` tiles over the source feet row?</summary>
    private bool ApexAbove(PlayerKinematics k, TilePoint s, int levels, float marginPx = -2f)
    {
        if (levels == int.MaxValue) return false;
        float risePx = (s.Y - k.Y) * PlayerPhysics.TilePx, v = -k.VelY * PlayerPhysics.TilePx;
        float apex = risePx + (v > 0 ? v * v / (2f * _gravityPx) + v / 2f : 0f);
        return apex >= levels * PlayerPhysics.TilePx + marginPx;
    }

    /// <summary>
    /// The feet level (tiles above s) a winged jump from s to t crosses at: the lowest level at which the body clears every
    /// column from the source to the target (a higher target: at least one row above its feet), plus a row of margin when
    /// that is clear too and under a platform ceiling (hovering dips a few pixels). 0 when none up to 30 levels.
    /// </summary>
    internal static int FlyLevel(ITileGrid grid, TilePoint s, TilePoint t, int ceiling)
    {
        bool Clear(int a) => LevelClear(grid, s, t, a, ceiling);
        for (int a = t.Y < s.Y ? s.Y - t.Y + 1 : 1; a <= 30; a++)
            // The margin row only with a row of headroom over it: the hover overshoots its level by a few px, and right
            // under a roof the head hit it (jungle sim: a stalactite tip, ~20 of 40 bumps in 60 winged walks).
            if (Clear(a)) return Clear(a + 1) && Clear(a + 2) ? a + 1 : a;
        return 0;
    }

    /// <summary>The body clears the L from s up <paramref name="a"/> rows (under the platform ceiling), then across to t.</summary>
    private static bool LevelClear(ITileGrid grid, TilePoint s, TilePoint t, int a, int ceiling)
    {
        int dir = Math.Sign(t.X - s.X);
        // At the ceiling is allowed, as JumpModel flies it (spike / thorn cap: head just under them); strict, a jump under a
        // thorn row one level up hopped instead and fell short (instance 0: "path changed at Jump (5861,577) (repeatedly)").
        if (a > ceiling) return false;
        for (int r = s.Y - a; r < s.Y; r++) // the rise in the source column
            if (!Free(grid, s.X, r)) return false;
        for (int x = s.X; ; x += dir) // then across
        {
            if (!Free(grid, x, s.Y - a)) return false;
            if (x == t.X || dir == 0) return true;
        }
    }

    /// <summary>
    /// Rising from source <paramref name="s"/> to feet row <paramref name="levelRow"/> (feet-left at x, y, moving vx, vy
    /// tiles a tick): the last body column (feet-left) from s toward <paramref name="tx"/> the body can drift into, when it
    /// is short of tx; null when there is no limit (already up there, the way to tx is clear, or the source column isn't:
    /// nothing to hold the body in). A column counts when the body there is clear from the level down to the feet row it
    /// would have by the time it got there at the current speeds (the rise is the L of <see cref="FlyLevel"/>, cut
    /// diagonally only where nothing is in the way).
    /// </summary>
    public static int? RiseLimit(ITileGrid grid, float x, float y, float vx, float vy, float accel, TilePoint s, int levelRow, int dir, int tx)
    {
        int low = (int)MathF.Ceiling(y - 0.01f);
        if (low <= levelRow) return null;
        // The lowest feet row from which the body at column c is clear up to the level (levelRow - 1: not even there).
        int ClearFrom(int c)
        {
            int r = levelRow;
            while (r <= low && Free(grid, c, r)) r++;
            return r - 1;
        }
        int col = s.X;
        if (ClearFrom(col) < low) return null;
        float v0 = Math.Max(0f, vx * dir);
        for (; (tx - col) * dir > 0; col += dir)
        {
            int next = col + dir, from = ClearFrom(next);
            if (from >= low) continue;
            // Ticks until the hitbox enters the next body column's far tile, pressing on all the way (at the current speed
            // alone a slow body looked late and was let go, then braked once it sped up: Left/Right flutter), and the feet
            // row then.
            float d = Math.Max(0f, dir > 0 ? next + 1 - (x + PlayerPhysics.HitboxWidth) : x - (next + 1));
            float n = (MathF.Sqrt(v0 * v0 + 2f * accel * d) - v0) / accel;
            float feet = y + Math.Min(0f, vy) * n;
            if (from < levelRow || (int)MathF.Ceiling(feet - 0.01f) > from) return col;
        }
        return null;
    }

    /// <summary>The key that drifts toward <paramref name="dir"/> no further than <paramref name="edge"/>: on while coasting
    /// (vanilla's air drag, half of <paramref name="brake"/>) still stops short of it, the other key only when coasting
    /// would not; every reversal turns the sprite, and resting against the edge a bang-bang pressed Left and Right on
    /// alternate ticks.</summary>
    internal static int LimitKey(float edge, int dir, float x, float vx, float brake)
    {
        float room = (edge - x) * dir, toward = vx * dir, drag = brake / 2f;
        // (Slower than a px a tick, coasting into the edge only grazes it: no reversal for that.)
        if (room < -0.2f || toward >= 1f / PlayerPhysics.TilePx && toward * toward / (2f * drag) > room + 0.1f) return -dir;
        return room > 0.3f && toward < MathF.Sqrt(2f * drag * (room - 0.3f)) ? dir : 0;
    }

    /// <summary>The 2x3 body with its feet at row r of feet-left column x is clear of blocks and hazards.</summary>
    private static bool Free(ITileGrid grid, int x, int r)
    {
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                var c = grid.Get(x + dx, r - dy);
                if (c.BlocksBody || c.Kind is TileKind.Hazard or TileKind.Lava) return false;
            }
        return true;
    }

    private static bool Aligned(float target, PlayerKinematics k) =>
        Math.Abs(k.X - target) <= AlignTolerance && Math.Abs(k.VelX) <= StillSpeed;

    /// <summary>Would the hitbox be off its support row two ticks from now?</summary>
    private bool LosingSupport(PlayerKinematics k, ITileGrid grid, int supportRow)
    {
        float x = k.X + 2 * k.VelX;
        int c0 = (int)MathF.Floor(x + 0.01f), c1 = (int)MathF.Floor(x + PlayerPhysics.HitboxWidth - 0.01f);
        for (int c = c0; c <= c1; c++)
            if (HoldsFeet(grid, c, supportRow)) return false;
        return true;
    }

    /// <summary>A block or platform, or (water walking) a walkable liquid surface.</summary>
    private bool HoldsFeet(ITileGrid grid, int x, int y) =>
        _waterWalk || _lavaWalk ? LiquidWalk.Holds(grid, x, y, _waterWalk, _lavaWalk) : grid.Get(x, y).IsStandable;

    /// <summary>A solid tile right in front of the hitbox at body height.</summary>
    private static bool Blocked(PlayerKinematics k, ITileGrid grid, int dir)
    {
        int col = dir > 0 ? (int)MathF.Floor(k.X + PlayerPhysics.HitboxWidth + 0.05f) : (int)MathF.Floor(k.X - 0.05f);
        int feet = (int)MathF.Floor(k.Y + 1f - 1f / 16f);
        for (int r = feet - 2; r <= feet; r++)
            if (grid.Get(col, r).BlocksBody) return true;
        return false;
    }

    /// <summary>The door of an OpenDoor step coming up within <see cref="DoorLookahead"/> steps (only plain walks in
    /// between), still closed: ask for it early so the walk can flow through.</summary>
    private TilePoint? UpcomingDoor(ITileGrid grid)
    {
        int end = Math.Min(_steps.Count, _index + 1 + DoorLookahead);
        for (int j = _index + 1; j < end; j++)
        {
            var s = _steps[j];
            if (s.Kind == MoveKind.OpenDoor) return WorkDone(s, grid) ? null : s.WorkTile;
            if (s.Kind != MoveKind.Walk) return null;
        }
        return null;
    }

    /// <summary>Steer toward the stop point of the run of same-direction flowing steps starting here. On the ground, a
    /// running jump coming up in the run takes off where <see cref="RunningTakeoff"/> times it (possibly a few steps
    /// before its source), and a drop that the body can run off at speed (<see cref="RunningArc"/>) doesn't end the
    /// run (it used to: stop at the edge, then step off).</summary>
    private void Flow(PlayerKinematics k, ref ControlIntent intent)
    {
        var run = FlowRun(_index, k, extendDrops: true);
        Steer(Tx(_steps[run.End].Pos), k, ref intent);
        if (!k.OnGround || _jumpHeld || run.FirstJump <= _index || _grid == null) return;
        var j = _steps[run.FirstJump];
        var src = _steps[run.FirstJump - 1].Pos;
        int dir = Math.Sign(j.Pos.X - src.X);
        if (dir == 0 || ShaftLaunch(_grid, src, j.Pos, dir) > 0) return;
        if (RunningTakeoff(run.FirstJump, src, k, _grid) != Takeoff.Now) return;
        intent.Jump = true;
        _carryJump = _tkPlan;
        _earlyJump = run.FirstJump;
        _tkStep = -1;
    }

    private readonly record struct Run(int End, int FirstJump, int Dir);

    /// <summary>The run of same-direction flowing steps from <paramref name="from"/>: its last step, the first Jump in it
    /// (-1: none), its direction. extendDrops: a drop of more than a row (not flowing by itself) joins the run when the
    /// body can run off the edge at speed and land on the path (checked once the edge is within braking range).</summary>
    private Run FlowRun(int from, PlayerKinematics k, bool extendDrops)
    {
        var prev = from == _index ? _prev!.Value : _steps[from - 1].Pos;
        int endIdx = from, firstJump = -1, drop = -1;
        int dir0 = 0;
        bool airborneStep = false; // at most one jump/fall per run: where it lands must stay under control
        int end = Math.Min(_steps.Count, from + MaxLookahead);
        for (int j = from; j < end; j++)
        {
            var s = _steps[j];
            // A door that is already open (or shut) behind us doesn't stop the run.
            if (j > from && IsDoor(s.Kind) && _grid != null && WorkDone(s, _grid)) continue;
            int d = Math.Sign(s.Pos.X - prev.X);
            bool air = s.Kind is MoveKind.Jump or MoveKind.Fall;
            if (j > from)
            {
                if (d == 0 || (dir0 != 0 && d != dir0)) break;
                // A second drop ends the run at its edge (its landing is checked once it's the first). A second jump
                // doesn't: its step becomes current at its source (the walk there is passed step by step) and its takeoff
                // is timed then, like the first one's.
                // (Nor a short hop, |dx| <= 1: it takes off from near the source's centre, so the run brakes there.)
                if (air && airborneStep && (s.Kind != MoveKind.Jump || Math.Abs(s.Pos.X - prev.X) <= 1)) break;
                if (!Flowing(s, prev))
                {
                    bool bigDrop = s.Kind == MoveKind.Fall && s.Pos.Y - prev.Y > 1;
                    if (!extendDrops || !bigDrop || drop >= 0) break;
                    drop = j;
                }
                if (s.Kind == MoveKind.Jump && firstJump < 0) firstJump = j;
            }
            airborneStep |= air;
            if (d != 0) dir0 = d;
            endIdx = j;
            prev = s.Pos;
        }
        if (drop >= 0 && !DropCarries(drop, endIdx, dir0, k)) endIdx = drop - 1;
        if (firstJump > endIdx) firstJump = -1;
        return new Run(endIdx, firstJump, dir0);
    }

    /// <summary>Running off the edge into the drop at step <paramref name="drop"/> lands on the run (up to
    /// <paramref name="runEnd"/>), also a little slower or faster than now; true while the edge is still farther than
    /// the braking distance (decided again on the way).</summary>
    private bool DropCarries(int drop, int runEnd, int dir, PlayerKinematics k)
    {
        if (_grid == null || dir == 0) return false;
        var src = _steps[drop - 1].Pos;
        float top = RunningArc.TopSpeedPx(_phys) / PlayerPhysics.TilePx;
        float dist = (Tx(src) - k.X) * dir;
        if (dist > top * top / (2f * _brake) + 2f) return true;
        if (!k.OnGround || k.VelX * dir < 0.5f / PlayerPhysics.TilePx) return false;
        return RunsOff(Cached(_grid), k, dir, drop, runEnd) || DropHasRoom(drop, src, dir, top);
    }

    /// <summary>
    /// A drop run off at speed without a predicted landing (slopes or half blocks below: <see cref="RunningArc"/>
    /// declines): the landing window of the drop (<see cref="Window"/>: its stand and the stands the path walks on
    /// from it, with open air above them up to the edge's height) is long enough for the whole flight at top speed plus
    /// the room to stop. The body can then come down anywhere in it and is on the path. (The walk used to brake to a
    /// standstill at the edge of every such 2-3 row drop: in the real-terrain fuzz ~250 of 1700 full stops.)
    /// </summary>
    private bool DropHasRoom(int drop, TilePoint src, int dir, float top)
    {
        var t = _steps[drop].Pos;
        int rows = t.Y - src.Y;
        if (rows < 2 || rows > MaxCarryFall || t.X - src.X != dir) return false;
        var w = Window(drop, src, _grid!, cache: false);
        if (w.Run != dir) return false;
        float ticks = MathF.Sqrt(2f * (rows + 1) * PlayerPhysics.TilePx / _gravityPx) + 2f;
        return w.Hi - w.Lo >= top * ticks + top * top / (2f * _brake) + 0.5f;
    }

    /// <summary>Carried landings checked ahead of one (a chain of drops / jumps run through without stopping).</summary>
    private const int ChainDepth = 3;
    /// <summary>The longest fall (apex to landing, tiles) of a carried arc: far below vanilla's fall damage (25 tiles),
    /// whatever stands the arc skips.</summary>
    private const float MaxCarryFall = 12f;
    private const float LandMargin = ArriveTolerance - 0.15f;
    /// <summary>Tiles past its stand a body may land on the approach of the jump that follows (<see cref="ApproachExt"/>).</summary>
    private const int MaxApproach = 6;

    /// <summary>
    /// The predicted landing is on the path and the walk can go on from it (user report: "it knows where it is going to
    /// land and it stops at that block for a fraction of a second"; it used to accept only a landing on the planned
    /// landing's own flat stretch with room to brake to a stop):
    /// <list type="bullet">
    /// <item>On the path: at the stand of step <paramref name="from"/> (the jump / drop being carried) or of a later step
    /// within the resync window, flying only over plain moves the same way (never over a planned landing in liquid: the
    /// planner may count on the water to break a fall that the same drop onto ground beside it would make deadly, seen
    /// in the fuzz: carried past a 45-tile drop into a pool onto its rim); on the flat walked on from that stand, or on
    /// the approach of the jump that follows it (<see cref="Stretch"/>). The arc falls at most
    /// <see cref="MaxCarryFall"/> tiles.</item>
    /// <item>Going on (<see cref="ContinuesFrom"/>): there is room to brake to a stop on the flat, or what comes next is
    /// run through as well: a step up, a drop whose run-off lands on the path again (checked
    /// <see cref="ChainDepth"/> landings deep), the next jump from its planned stand. Where the chain's depth ends, the
    /// careful fallback itself is predicted with the follower's own steering (<see cref="BrakeFallLands"/>,
    /// <see cref="CarefulJumpLands"/>): whatever the next decision finds, there is a way on that touches nothing.</item>
    /// </list>
    /// </summary>
    private bool LandsOnRun(RunningArc.Landing l, int from, int runEnd, int dir) => LandsOnPath(l, from, dir, ChainDepth);

    private bool LandsOnPath(RunningArc.Landing l, int from, int dir, int depth)
    {
        if (_grid == null) return false;
        var g = Cached(_grid);
        int i = LandingStand(g, l, from, dir);
        return i >= 0 && ContinuesFrom(g, l.X, l.VelX, i, dir, depth);
    }

    /// <summary>The step whose stand (or stretch) the landing stands on, -1 when it is off the path.</summary>
    private int LandingStand(ITileGrid g, RunningArc.Landing l, int from, int dir)
    {
        if (dir == 0 || l.FallTiles > MaxCarryFall) return -1;
        var lk = l.Kinematics;
        int last = Math.Min(_steps.Count - 1, from + ResyncWindow - 1);
        for (int i = from; i <= last; i++)
        {
            var s = _steps[i];
            if (i > from)
            {
                // Stands the arc flies over: only plain moves the same way.
                if (s.Kind is not (MoveKind.Walk or MoveKind.StepUp or MoveKind.Fall or MoveKind.Jump)) return -1;
                if ((s.Pos.X - _steps[i - 1].Pos.X) * dir <= 0) return -1;
            }
            if (BodyInLiquidOrLava(g, s.Pos)) return -1;
            if (MathF.Abs(lk.Y - s.Pos.Y) > 0.01f) continue;
            float along = (lk.X - Tx(s.Pos)) * dir;
            if (along < -LandMargin)
            {
                // Short of the planned landing on its own floor: the rest is walked (as after a jump an obstacle cut short).
                return i == from && s.Kind is MoveKind.Jump or MoveKind.Fall && along >= -(ShortExt(g, s.Pos, dir) + LandMargin) ? i : -1;
            }
            if (along > Stretch(g, i, dir) + LandMargin) continue;
            return i;
        }
        return -1;
    }

    /// <summary>
    /// The landing keeps the run's speed over what comes next (a quality, not a safety check: <see cref="LandsOnRun"/>
    /// already holds): the next jump has a running takeoff from where the body lands (or simply runs off its edge), the
    /// next drop is run off. A landing a tile from the next ledge's wall is safe but loses all speed against it (the
    /// careful jump there starts from a standstill), so among the takeoffs that work <see cref="RunningTakeoff"/>
    /// prefers one that lands where the next one works too.
    /// </summary>
    private bool FlowsOn(ITileGrid g, RunningArc.Landing l, int from, int dir)
    {
        int i = LandingStand(g, l, from, dir);
        if (i < 0) return false;
        float x = l.X, v = l.VelX;
        for (int guard = 0; guard < MaxLookahead; guard++)
        {
            int feet = _steps[i].Pos.Y;
            int n = i + 1;
            while (n < _steps.Count && n < i + MaxLookahead && IsFlatWalk(n, dir)) n++;
            if (n >= _steps.Count) return true;
            var next = _steps[n];
            var src = _steps[n - 1].Pos;
            int dx = next.Pos.X - src.X, dy = next.Pos.Y - src.Y;
            if (Math.Sign(dx) != dir) return true; // a turn, a stop: nothing to keep
            // Far enough before it that the takeoff is looked for on the way, at full speed.
            if ((Tx(src) - x) * dir > 4f) return true;
            switch (next.Kind)
            {
                case MoveKind.Jump when Math.Abs(dx) >= 2:
                {
                    var k = new PlayerKinematics(x, feet, v, 0f, true);
                    if (dy >= 0 && RunningArc.Predict(g, k, dir, _phys, RunningArc.JumpPlan.None) is { } off
                        && LandsOnPath(off, n, dir, 0)) return true;
                    return FindTakeoff(g, k, n, src, dir, 0, false, out _, out _);
                }
                case MoveKind.Fall when dy > 1:
                    return RunOffLands(g, x, v, feet, n, dir, 0);
                case MoveKind.StepUp when Math.Abs(dx) == 1 && dy == -1:
                case MoveKind.Fall when Math.Abs(dx) == 1 && dy == 1:
                    x = Tx(next.Pos) - dir * ArriveTolerance;
                    i = n;
                    continue;
                default:
                    return true;
            }
        }
        return true;
    }

    /// <summary>How far past the stand of step <paramref name="i"/> (tiles, the run's way) a landing still stands on the
    /// path: up to the next stand of a walk on the same row, or along the approach of the jump that follows.</summary>
    private float Stretch(ITileGrid g, int i, int dir)
    {
        if (i + 1 >= _steps.Count) return 0f;
        var s = _steps[i].Pos;
        var n = _steps[i + 1];
        int dx = n.Pos.X - s.X;
        if (Math.Sign(dx) != dir) return 0f;
        if (n.Kind == MoveKind.Walk && n.Pos.Y == s.Y && Math.Abs(dx) == 1) return 1f;
        if (n.Kind == MoveKind.Jump && Math.Abs(dx) >= 2) return ApproachExt(g, s, n.Pos, dir);
        return 0f;
    }

    /// <summary>Whole tiles past the jump source <paramref name="s"/> toward its target <paramref name="t"/> the body
    /// can stand on the source's row (clear body; a full block or platform under the leading column, or under the
    /// trailing one at the floor's end), short of the target's stand: the jump's approach (the follower runs it anyway: it takes off at the support's edge).</summary>
    private int ApproachExt(ITileGrid g, TilePoint s, TilePoint t, int dir)
    {
        int max = Math.Min(MaxApproach, Math.Abs(t.X - s.X) - 1), a = 0;
        for (; a < max; a++)
        {
            int lead = dir > 0 ? s.X + a + 2 : s.X - a - 1;
            for (int r = s.Y - 2; r <= s.Y; r++)
            {
                var b = g.Get(lead, r);
                if (b.Kind is not (TileKind.Air or TileKind.Platform) || b.Web) return a;
            }
            var f = g.Get(lead, s.Y + 1);
            // Past the floor's end the body still stands with its trailing column on the last tile.
            if (!f.IsStandable || f.IsLowTop) return a + 1;
        }
        return a;
    }

    /// <summary>Whole tiles short of the landing stand <paramref name="t"/> (coming from -dir) the body can stand on
    /// its row with clear body and a full block or platform under its trailing column: at most 2, what the Jump step
    /// walks after a short landing.</summary>
    private static int ShortExt(ITileGrid g, TilePoint t, int dir)
    {
        int a = 0;
        for (; a < 2; a++)
        {
            int trail = dir > 0 ? t.X - a - 1 : t.X + a + 2;
            for (int r = t.Y - 2; r <= t.Y; r++)
            {
                var b = g.Get(trail, r);
                if (b.Kind is not (TileKind.Air or TileKind.Platform) || b.Web) return a;
            }
            var f = g.Get(trail, t.Y + 1);
            if (!f.IsStandable || f.IsLowTop) return a;
        }
        return a;
    }

    /// <summary>Step n walks on the same way from the stand before it: a walk on the level or a row up / down (a slope,
    /// a half block), or a step up. Every such stand is on the path, so a careful landing may come down on any of them
    /// (<see cref="Window"/>).</summary>
    private bool WalksOn(int n, int dir) =>
        _steps[n].Kind is MoveKind.Walk or MoveKind.StepUp && _steps[n].Pos.X - _steps[n - 1].Pos.X == dir
        && Math.Abs(_steps[n].Pos.Y - _steps[n - 1].Pos.Y) <= 1 && (_grid == null || !BodyInLiquidOrLava(_grid, _steps[n].Pos));

    private bool IsFlatWalk(int n, int dir) =>
        _steps[n].Kind == MoveKind.Walk && _steps[n].Pos.Y == _steps[n - 1].Pos.Y && _steps[n].Pos.X - _steps[n - 1].Pos.X == dir;

    /// <summary>Standing at hitbox x (tiles) on the row of step <paramref name="i"/>'s stand, moving at v (tiles/tick):
    /// the walk can go on (see <see cref="LandsOnRun"/>).</summary>
    private bool ContinuesFrom(ITileGrid g, float x, float v, int i, int dir, int depth)
    {
        for (int guard = 0; guard < MaxLookahead; guard++)
        {
            int feet = _steps[i].Pos.Y;
            float limit = Tx(_steps[i].Pos);
            int n = i + 1;
            while (n < _steps.Count && n < i + MaxLookahead && IsFlatWalk(n, dir)) limit = Tx(_steps[n++].Pos);
            float stopX = x + dir * (v * v) / (2f * _brake);
            // Sliding on after touchdown must not run into a step or wall (vanilla would lift the body onto it: seen in
            // the fuzz, a carried landing a third of a tile from a 1-tile step ended one row up, "path changed at Jump").
            if (v * dir <= 0f || (stopX - limit) * dir <= 0.3f)
                return RunningArc.StandClear(g, Math.Min(x, stopX) - 0.2f, Math.Max(x, stopX) + PlayerPhysics.HitboxWidth + 0.2f, feet);
            // No room to stop on the flat: what comes next must be run through.
            if (n >= _steps.Count) return false;
            var next = _steps[n];
            var src = _steps[n - 1].Pos;
            int dx = next.Pos.X - src.X, dy = next.Pos.Y - src.Y;
            if (Math.Sign(dx) != dir || BodyInLiquidOrLava(g, next.Pos)) return false;
            float far = (limit - x) * dir > 0f ? limit : x;
            if (!RunningArc.StandClear(g, Math.Min(x, far), Math.Max(x, far) + PlayerPhysics.HitboxWidth, feet)) return false;
            switch (next.Kind)
            {
                case MoveKind.Jump when Math.Abs(dx) >= 2:
                    // Out from under an overhang it takes off standing at the edge: sliding on past it is no good (seen in
                    // the jungle sim: a carried landing slid under the ledge, bonked, "stuck at Jump").
                    if (ShaftLaunch(g, src, next.Pos, dir) != 0) return false;
                    // From its planned stand the next jump takes off as ever (running, or the careful way at the edge).
                    if ((x - Tx(src)) * dir <= ArriveTolerance) return true;
                    // From farther along its approach: only when running off the edge lands on the path again, or the
                    // careful jump from right here does.
                    if (dy >= 0 && depth > 0 && RunOffLands(g, x, v, feet, n, dir, depth - 1)) return true;
                    return CarefulJumpLands(g, x, v, feet, src, next.Pos, n, dir);
                case MoveKind.Fall when dy > 1:
                    if (depth > 0 && RunOffLands(g, x, v, feet, n, dir, depth - 1)) return true;
                    return BrakeFallLands(g, x, v, feet, src, next.Pos, n, dir);
                case MoveKind.StepUp when Math.Abs(dx) == 1 && dy == -1:
                case MoveKind.Fall when Math.Abs(dx) == 1 && dy == 1:
                {
                    // A step up / a row down in the run: onto its stand at the same speed, and on from there. The
                    // landing itself must be well clear of a step's wall (falling against it lifts the body at once).
                    float wall = dir > 0 ? next.Pos.X + 1 - PlayerPhysics.HitboxWidth : next.Pos.X + 1;
                    if (next.Kind == MoveKind.StepUp && (wall - x) * dir < 0.4f) return false;
                    x = Tx(next.Pos) - dir * ArriveTolerance;
                    i = n;
                    continue;
                }
                default:
                    return false;
            }
        }
        return false;
    }

    /// <summary>Running on from hitbox x on feet row <paramref name="feet"/> at v without jumping leaves the ground and
    /// lands on the path again (from step <paramref name="n"/>, the drop / jump down run off).</summary>
    private bool RunOffLands(ITileGrid g, float x, float v, int feet, int n, int dir, int depth) =>
        RunningArc.Predict(g, new PlayerKinematics(x, feet, v, 0f, true), dir, _phys, RunningArc.JumpPlan.None) is { } l
        && LandsOnPath(l, n, dir, depth);

    /// <summary>A predicted careful landing (<see cref="BrakeFallLands"/>, <see cref="CarefulJumpLands"/>) stands in t's
    /// landing window (<see cref="Window"/>), slow enough to stop before its far side.</summary>
    private bool LandsAt(ITileGrid g, RunningArc.Landing? landing, TilePoint t, LandWindow win)
    {
        if (landing is not { } l || l.FallTiles > MaxCarryFall || BodyInLiquidOrLava(g, t)) return false;
        if (MathF.Abs(l.Y - t.Y) > 0.01f || l.X < win.Lo - 0.03f || l.X > win.Hi + 0.03f) return false;
        float stopX = l.X + Math.Sign(l.VelX) * l.VelX * l.VelX / (2f * _brake);
        if (stopX < win.Lo - 0.3f || stopX > win.Hi + 0.3f) return false;
        return RunningArc.StandClear(g, Math.Min(l.X, stopX) - 0.2f, Math.Max(l.X, stopX) + PlayerPhysics.HitboxWidth + 0.2f, t.Y);
    }

    /// <summary>What the follower does at a drop it can't run through, predicted with its own steering: brake on the
    /// ground (toward the drop's source stand, then toward the landing column), slide off the edge, steer into the planned
    /// landing in the air. True when that touches nothing and stands at the planned landing.</summary>
    private bool BrakeFallLands(ITileGrid g, float x, float v, int feet, TilePoint src, TilePoint t, int n, int dir)
    {
        float brake = _brake, srcX = Tx(src);
        var win = Window(n, src, g, cache: false);
        int Key(float px, float pv, bool ground) =>
            !ground ? WindowKey(win, px, pv, brake)
            : SteerKey((px - srcX) * dir < ArriveTolerance ? srcX : Tx(t), px, pv, brake);
        return LandsAt(g, RunningArc.Predict(g, new PlayerKinematics(x, feet, v, 0f, true), dir, _phys, RunningArc.JumpPlan.None,
            RunningArc.MaxTicks, Key), t, win);
    }

    /// <summary>The careful jump (pressed now, held to the apex or the platform ceiling, steered into the target in the
    /// air) from hitbox x on the jump's approach, predicted with the follower's own steering: touches nothing and stands
    /// at the target.</summary>
    private bool CarefulJumpLands(ITileGrid g, float x, float v, int feet, TilePoint src, TilePoint t, int n, int dir)
    {
        if (_phys.Flight?.CanFly == true || ShaftLaunch(g, src, t, dir) != 0) return false;
        int ceiling = Pathfinder.JumpPlatformCeiling(g, src, t, 30);
        float rel = ceiling == int.MaxValue ? float.MaxValue : ceiling * PlayerPhysics.TilePx - 2f;
        float brake = _brake;
        var win = Window(n, src, g, cache: false);
        int Key(float px, float pv, bool ground) => ground ? dir : WindowKey(win, px, pv, brake);
        return LandsAt(g, RunningArc.Predict(g, new PlayerKinematics(x, feet, v, 0f, true), dir, _phys,
            new RunningArc.JumpPlan(0, rel, (src.Y + 1) * PlayerPhysics.TilePx), RunningArc.MaxTicks, Key), t, win);
    }

    /// <summary>In mid-air (or about to leave the ground) on step _index: holding the key toward dir lands on the run.</summary>
    private bool Carries(PlayerKinematics k, ITileGrid grid, int dir, RunningArc.JumpPlan arc)
    {
        if (dir == 0) return false;
        var run = FlowRun(_index, k, extendDrops: false);
        if (run.Dir != 0 && run.Dir != dir) return false;
        return RunningArc.Predict(Cached(grid), k, dir, _phys, arc) is { } l && LandsOnRun(l, _index, run.End, dir);
    }

    /// <summary>The release rule of a jump from s under a platform ceiling (as <see cref="ApexAbove"/>), and of a running
    /// jump's planned release height.</summary>
    private RunningArc.JumpPlan ArcPlan(TilePoint s, int ceiling)
    {
        float rel = ceiling == int.MaxValue ? float.MaxValue : ceiling * PlayerPhysics.TilePx - 2f;
        if (_carryJump is { } cj) rel = Math.Min(rel, cj.ReleaseRisePx);
        return new RunningArc.JumpPlan(-1, rel, (s.Y + 1) * PlayerPhysics.TilePx);
    }

    private static void Press(int dir, ref ControlIntent intent)
    {
        intent.Right = dir > 0;
        intent.Left = dir < 0;
    }

    private enum Takeoff { Fallback, Wait, Now }

    /// <summary>Most ticks ahead a running takeoff is planned (and looked for).</summary>
    private const int TakeoffHorizon = 30;
    private const int MinWindow = 3;

    /// <summary>
    /// A running jump for Jump step <paramref name="j"/> (source <paramref name="s"/>): instead of running into the step
    /// (losing all speed against it) or stopping at the edge, take off while running, early enough that the arc clears
    /// the ledge, and let go once it is high enough (less air time: run boots lose their sprint in the air). Every
    /// takeoff tick in the next <see cref="TakeoffHorizon"/> is tried with <see cref="RunningArc"/>, for a few release
    /// heights (lowest first); the takeoff is the middle of the first window of at least 3 working ticks, so a tick of
    /// timing error either way still lands. Fallback: no running jump works (or standing / too slow): the old way.
    /// </summary>
    private Takeoff RunningTakeoff(int j, TilePoint s, PlayerKinematics k, ITileGrid grid)
    {
        var t = _steps[j].Pos;
        int dir = Math.Sign(t.X - s.X);
        float speed = k.VelX * dir * PlayerPhysics.TilePx;
        if (!k.OnGround || speed < 1f) return Takeoff.Fallback;
        if (_tkStep == j && !_tkNone)
        {
            if (_tick < _tkTick) return Takeoff.Wait;
            var g = Cached(grid);
            if (RunningArc.Predict(g, k, dir, _phys, _tkPlan with { Delay = 0 }) is { Jumped: true } l
                && LandsOnRun(l, j, FlowRun(j, k, false).End, dir)) return Takeoff.Now;
            _tkStep = -1; // off the plan: look again
        }
        if (_tkStep == j && _tkNone && _tick < _tkRetry) return Takeoff.Fallback;
        // Not yet in range: the run-up goes on (the window is looked for once the source is near).
        float ticksToEdge = ((Tx(s) - k.X) * dir + 1f) * PlayerPhysics.TilePx / speed;
        if (ticksToEdge > TakeoffHorizon - 6) return Takeoff.Wait;

        var cg = Cached(grid);
        int runEnd = FlowRun(j, k, false).End;
        if (t.Y >= s.Y && RunsOff(cg, k, dir, j, runEnd))
        {
            // Down (or level) and simply running off the edge lands on the path: no jump at all (less air time).
            _tkStep = j;
            _tkNone = false;
            _tkTick = int.MaxValue;
            return Takeoff.Wait;
        }
        if (FindTakeoff(cg, k, j, s, dir, ChainDepth, true, out var best, out int delay, ticksToEdge))
        {
            _tkStep = j;
            _tkNone = false;
            _tkPlan = best;
            _tkTick = _tick + delay;
            return _tick >= _tkTick ? Takeoff.Now : Takeoff.Wait;
        }
        _tkStep = j;
        _tkNone = true;
        _tkRetry = _tick + 6;
        return Takeoff.Fallback;
    }

    /// <summary>
    /// The running jump for Jump step <paramref name="j"/> from <paramref name="k"/> (on the ground, moving toward it):
    /// for a few release heights (lowest first) the first window of at least <see cref="MinWindow"/> takeoff ticks
    /// whose arcs land on the path (<see cref="LandsOnPath"/>, chain depth <paramref name="depth"/>); the takeoff is the
    /// window's middle. With <paramref name="preferFlow"/> the first such window whose landing also keeps the speed over
    /// what follows (<see cref="FlowsOn"/>) wins; without one, the first window.
    /// </summary>
    private bool FindTakeoff(ITileGrid cg, PlayerKinematics k, int j, TilePoint s, int dir, int depth, bool preferFlow,
        out RunningArc.JumpPlan best, out int delay, float ticksToEdge = -1f)
    {
        best = default;
        delay = 0;
        var t = _steps[j].Pos;
        float speed = k.VelX * dir * PlayerPhysics.TilePx;
        if (speed < 1f) return false;
        if (ticksToEdge < 0f) ticksToEdge = ((Tx(s) - k.X) * dir + 1f) * PlayerPhysics.TilePx / speed;
        int ceiling = Pathfinder.JumpPlatformCeiling(cg, s, t, 30);
        float ceilPx = ceiling == int.MaxValue ? float.MaxValue : ceiling * PlayerPhysics.TilePx - 2f;
        float need = NeedRisePx(cg, s, t, dir);
        int horizon = Math.Clamp((int)MathF.Ceiling(ticksToEdge) + 2, 2, TakeoffHorizon);
        float refBottom = (s.Y + 1) * PlayerPhysics.TilePx;
        bool found = false;
        Span<RunningArc.Landing> lands = stackalloc RunningArc.Landing[TakeoffHorizon + 2];
        float lastRel = float.NaN;
        foreach (float extra in new[] { 4f, 8f, 12f, 18f, 26f, 40f, float.MaxValue })
        {
            float rel = extra == float.MaxValue ? ceilPx : Math.Min(ceilPx, need + extra);
            if (rel == lastRel) continue;
            lastRel = rel;
            var plan = new RunningArc.JumpPlan(0, rel, refBottom);
            int bestLo = -1, bestLen = 0, lo = -1;
            for (int d = 0; d <= horizon + 1; d++)
            {
                bool ok = false;
                if (d <= horizon && RunningArc.Predict(cg, k, dir, _phys, plan with { Delay = d }, RunningArc.MaxTicks + d) is
                        { Jumped: true } l && LandsOnPath(l, j, dir, depth))
                {
                    ok = true;
                    lands[d] = l;
                }
                if (ok && lo < 0) lo = d;
                if (!ok && lo >= 0)
                {
                    if (d - lo > bestLen) (bestLo, bestLen) = (lo, d - lo);
                    lo = -1;
                    break; // the first window: later ones lie past the edge (falling first)
                }
            }
            if (bestLen < MinWindow) continue;
            int mid = bestLo + (bestLen - 1) / 2;
            if (!found)
            {
                found = true;
                best = plan;
                delay = mid;
            }
            if (!preferFlow) return true;
            if (FlowsOn(cg, lands[mid], j, dir))
            {
                best = plan;
                delay = mid;
                return true;
            }
        }
        return found;
    }

    /// <summary>Running on without jumping (a little slower or faster than now too) lands on the run.</summary>
    private bool RunsOff(ITileGrid grid, PlayerKinematics k, int dir, int from, int runEnd)
    {
        foreach (float dv in new[] { 0f, -0.4f, 0.4f })
        {
            var kk = k with { VelX = k.VelX + dir * dv / PlayerPhysics.TilePx };
            if (RunningArc.Predict(grid, kk, dir, _phys, RunningArc.JumpPlan.None) is not { } l || !LandsOnRun(l, from, runEnd, dir))
                return false;
        }
        return true;
    }

    /// <summary>How high (px over the source's floor) the feet must get: the target's step up, or the tallest blocking
    /// stack between source and target.</summary>
    private static float NeedRisePx(ITileGrid grid, TilePoint s, TilePoint t, int dir)
    {
        int rise = Math.Max(0, s.Y - t.Y);
        int x0 = dir > 0 ? s.X + 2 : t.X, x1 = dir > 0 ? t.X + 1 : s.X - 1;
        for (int x = x0; x <= x1; x++)
            for (int r = s.Y; r >= s.Y - 12 && grid.Get(x, r).BlocksBody; r--)
                rise = Math.Max(rise, s.Y - r + 1);
        return rise * PlayerPhysics.TilePx;
    }

    private CachedGrid? _cache;
    private int _cacheTick = -1;

    /// <summary>The live grid behind a per-tick memo (predictions read the same few hundred tiles many times).</summary>
    private ITileGrid Cached(ITileGrid grid)
    {
        if (_cache == null || _cacheTick != _tick || !ReferenceEquals(_cache.Inner, grid)) _cache = new CachedGrid(grid);
        _cacheTick = _tick;
        return _cache;
    }

    private sealed class CachedGrid(ITileGrid inner) : ITileGrid
    {
        public readonly ITileGrid Inner = inner;
        private readonly Dictionary<long, TileInfo> _m = new();

        public TileInfo Get(int x, int y)
        {
            long key = ((long)x << 32) | (uint)y;
            if (!_m.TryGetValue(key, out var t)) _m[key] = t = Inner.Get(x, y);
            return t;
        }
    }

    /// <summary>Steps that can be entered at running speed without overshooting into trouble.</summary>
    private static bool Flowing(PathStep s, TilePoint prev) => s.Kind switch
    {
        MoveKind.Walk or MoveKind.StepUp => true,
        MoveKind.Fall => s.Pos.X != prev.X && s.Pos.Y - prev.Y <= 1,
        MoveKind.Jump => s.Pos.X != prev.X,
        _ => false,
    };

    /// <summary>
    /// In the air, landing matters more than stopping precisely: get the whole hitbox over the target body's two
    /// columns ([t.X, t.X + 0.75] for the left edge; a neighbouring bump would otherwise catch it) as fast as
    /// still allows stopping before the window's far side (planned with the conservative RunSlowdown), then settle at
    /// <paramref name="aim"/> (the centred stance, or <see cref="LandingAim"/>).
    /// </summary>
    private void SteerInto(TilePoint t, PlayerKinematics k, ref ControlIntent intent, float? aim = null) =>
        Press(SteerIntoKey(t, k.X, k.VelX, _brake, aim ?? Tx(t)), ref intent);

    internal static int SteerIntoKey(TilePoint t, float x, float vx, float brake, float aim) =>
        WindowKey(new LandWindow(t.X, t.X + 2f - PlayerPhysics.HitboxWidth, aim, 0), x, vx, brake);

    /// <summary>Where a careful landing may touch down (hitbox left edge between Lo and Hi) and where it settles (Aim);
    /// Run != 0: the window goes on that way over the flat the path walks next (<see cref="Window"/>), so the landing
    /// only has to be able to stop before its far side.</summary>
    internal readonly record struct LandWindow(float Lo, float Hi, float Aim, int Run);

    /// <summary>The move key of a careful landing into <paramref name="w"/>: -1 left, +1 right, 0 none.</summary>
    internal static int WindowKey(in LandWindow w, float x, float vx, float brake)
    {
        bool inside = x >= w.Lo && x <= w.Hi;
        if (inside && w.Run == 0) return SteerKey(w.Aim, x, vx, brake);
        int dir = inside ? w.Run : x < w.Lo ? 1 : -1;
        float room = dir > 0 ? w.Hi - x : x - w.Lo; // distance to the far side of the window
        float allowed = MathF.Sqrt(2f * brake * Math.Max(0f, room - 0.15f));
        float toward = vx * dir;
        // Well over the limit: brake, unless coasting (vx² / brake) still stops inside the window; just over it: coast.
        if (toward > allowed + AirCoastBand) return inside && toward * toward / brake <= room ? 0 : -dir;
        return toward > allowed ? 0 : dir;
    }

    /// <summary>A landing coasts (no key: vanilla's air drag, half of RunSlowdown) while its speed is at most this much
    /// over the braking limit instead of pressing either key: bang-bang on the limit reversed Left/Right every tick, and
    /// every press turns the sprite (user: "if it flies straight up it goes from left to right very fast"); braking now
    /// alternates with coasting, not with the other key. 0.3 px/tick: more than a brake press changes it (0.28); over the
    /// limit, not under it, as the planned brake (0.2) is under the real one (0.28): a band under it landed slower and
    /// stopped more (real-terrain fuzz 33.9 → 38.6 full stops a minute).</summary>
    private const float AirCoastBand = 0.3f / PlayerPhysics.TilePx;

    /// <summary>Most flat tiles a landing window is extended over.</summary>
    private const int MaxLandRun = 12;
    private LandWindow _win;
    private int _winStep = -1;

    /// <summary>
    /// The landing window of step <paramref name="i"/> (reached from <paramref name="from"/>). When the path walks on
    /// the same way over walkable ground (Walk steps on the level or a row up / down, step-ups) the window goes on over those stands, as far
    /// as the air above them is open up to the highest a jump from here gets: landing anywhere on that flat is on the
    /// path (every stand there was planned), nothing can catch the body on the way down, and the speed limit of
    /// <see cref="WindowKey"/> leaves room to stop before the flat's end. So a careful landing no longer brakes to a
    /// stop on its exact tile when the walk goes on (user report: "it knows where it is going to land and it stops at that
    /// block for a fraction of a second"); this is what keeps the speed where <see cref="RunningArc"/> declines to
    /// predict (slopes and half blocks under the landing: most natural terrain).
    /// </summary>
    private LandWindow Window(int i, TilePoint from, ITileGrid grid, bool cache = true)
    {
        if (cache && _winStep == i) return _win;
        var t = _steps[i].Pos;
        float lo = t.X, hi = t.X + 2f - PlayerPhysics.HitboxWidth;
        int dir = Math.Sign(t.X - from.X), n = 0;
        if (dir != 0 && !BodyInLiquidOrLava(grid, t))
        {
            int top = Math.Min(from.Y, t.Y) - 10;
            while (n < MaxLandRun && i + n + 1 < _steps.Count && WalksOn(i + n + 1, dir))
            {
                int col = dir > 0 ? t.X + n + 2 : t.X - n - 1; // the column the window grows into
                bool clear = true;
                for (int r = top; r <= _steps[i + n + 1].Pos.Y && clear; r++) clear = grid.Get(col, r) is { Kind: TileKind.Air, Web: false };
                if (!clear) break;
                n++;
            }
        }
        if (dir > 0) hi += n;
        else lo -= n;
        // No flat to go on over, but the path goes on the same way with a move that is run into (a step up, a walk down
        // a slope, the next jump's run-up): no braking to a standstill inside the stand's own two columns either, only
        // slow enough to stop before their far side. (Natural terrain is mostly this: in the real-terrain fuzz the walk
        // came to a full stop on landing ~45 times per minute of walking, as in instance 0's play metrics.)
        bool on = n == 0 && dir != 0 && i + 1 < _steps.Count && Math.Sign(_steps[i + 1].Pos.X - t.X) == dir
                  && Flowing(_steps[i + 1], t) && !(_steps[i + 1].Kind == MoveKind.Jump && Math.Abs(_steps[i + 1].Pos.X - t.X) <= 1)
                  && !BodyInLiquidOrLava(grid, t) && ShaftLaunch(grid, t, _steps[i + 1].Pos, dir) == 0;
        // A winged jump next: it takes off from anywhere on its approach (the hitbox past the takeoff point), so the
        // landing may run on over the approach instead of stopping short of the takeoff point and starting again from
        // a standstill (engine 205: "full stops, mostly Jump" since winged jumps fly from stand to stand).
        if (on && _phys.Flight?.CanFly == true && _steps[i + 1].Kind == MoveKind.Jump)
        {
            int ext = ApproachExt(grid, t, _steps[i + 1].Pos, dir);
            // Only over floor: past its end (ApproachExt's last tile) a fast touchdown can miss the stand (jungle sim:
            // fell past a 1-column ledge into the pool below).
            var lead = grid.Get(dir > 0 ? t.X + ext + 1 : t.X - ext, t.Y + 1);
            if (ext > 0 && (!lead.IsStandable || lead.IsLowTop)) ext--;
            if (dir > 0) hi += ext;
            else lo -= ext;
        }
        var w = new LandWindow(lo, hi, n > 0 || on ? Tx(t) : LandingAim(i, grid), n > 0 || on ? dir : 0);
        if (cache)
        {
            _win = w;
            _winStep = i;
        }
        return w;
    }

    /// <summary>Steer a careful landing of step <paramref name="i"/> into its <see cref="Window"/>.</summary>
    private void Land(int i, TilePoint from, PlayerKinematics k, ITileGrid grid, ref ControlIntent intent) =>
        Press(WindowKey(Window(i, from, grid), k.X, k.VelX, _brake), ref intent);

    /// <summary>
    /// Where in the landing window of step <paramref name="i"/> a careful landing settles: the side the next step leaves
    /// by, when that is a jump taking off there or a turn back (the body used to settle in the middle, stand still, then
    /// walk to the edge: user report "it stops at that block for a fraction of a second"). Only when the floor under that
    /// side of the body holds it; otherwise the centred stance.
    /// </summary>
    private float LandingAim(int i, ITileGrid grid)
    {
        var t = _steps[i].Pos;
        float centre = Tx(t);
        if (i + 1 >= _steps.Count) return centre;
        var n = _steps[i + 1];
        int nd = Math.Sign(n.Pos.X - t.X);
        if (nd == 0 || n.Kind is not (MoveKind.Jump or MoveKind.Walk or MoveKind.StepUp or MoveKind.Fall)) return centre;
        var floor = grid.Get(nd > 0 ? t.X + 1 : t.X, t.Y + 1);
        if (!floor.IsStandable || floor.IsLowTop || grid.Get(nd > 0 ? t.X : t.X + 1, t.Y + 1).IsLowTop) return centre;
        if (n.Kind == MoveKind.Jump && ShaftLaunch(grid, t, n.Pos, nd) != 0) return EdgeX(t, nd);
        // (A jump of 2+ tiles takes off 0.375 past the centred stance: JumpModel's takeoff point.)
        return centre + nd * (n.Kind == MoveKind.Jump && Math.Abs(n.Pos.X - t.X) >= 2 ? 0.36f : 0.25f);
    }

    /// <summary>
    /// Bang-bang horizontal control with a braking-distance speed limit: the speed toward the target may not exceed
    /// sqrt(2·a·d), with a = RunSlowdown (pressing the opposite key brakes harder, 0.28 px/tick², so this stops short
    /// rather than past). Settles within <see cref="SettleDistance"/>.
    /// </summary>
    private void Steer(float target, PlayerKinematics k, ref ControlIntent intent) =>
        Press(SteerKey(target, k.X, k.VelX, _brake), ref intent);

    /// <summary><see cref="Steer"/>'s key: -1 left, +1 right, 0 none.</summary>
    internal static int SteerKey(float target, float x, float vx, float brake)
    {
        float d = target - x;
        if (Math.Abs(d) <= SettleDistance && Math.Abs(vx) <= StillSpeed) return 0;
        int dir = d > 0 ? 1 : d < 0 ? -1 : -Math.Sign(vx);
        float toward = vx * dir;
        float allowed = MathF.Sqrt(2f * brake * Math.Max(0f, Math.Abs(d) - 0.04f));
        const float band = 0.004f;
        if (toward > allowed + band) return -dir;
        if (toward < allowed - band) return dir;
        return 0;
    }

    // ---- stuck / invalidation ----------------------------------------------------------------------------------

    private bool UpdateStuck(PathStep s, PlayerKinematics k, bool working)
    {
        if (working != _working)
        {
            _working = working;
            _bestDist = float.MaxValue;
            _noProgress = 0;
        }
        float dist = Math.Abs(Tx(s.Pos) - k.X) + Math.Abs(s.Pos.Y - k.Y);
        // A winged jump flies an L (up to its crossing level, across, down): progress is the way left along it. Straight
        // to the target, a rise over a wall as high as the gap is wide counted as no progress (instance 0, thorns above
        // a mud pillar: "stuck at Jump (5727,616)" mid-flight, 90 ticks in).
        bool fly = s.Kind == MoveKind.Jump && _flyLevel is > 0 && _prev != null;
        if (fly)
        {
            float row = _prev!.Value.Y - _flyLevel!.Value;
            dist = Math.Abs(Tx(s.Pos) - k.X) + Math.Abs(k.Y - row) + Math.Abs(s.Pos.Y - row);
        }
        if (fly != _flyProgress)
        {
            _flyProgress = fly; // (the level is known from takeoff on: the best distance so far was the other measure)
            _bestDist = float.MaxValue;
        }
        if (s.Kind == MoveKind.Climb && _ride != null)
        {
            _noProgress = 0; // RopeRide has its own stall limits
            return false;
        }
        if (s.Kind is MoveKind.Hook or MoveKind.HookHang && _hookRide != null)
        {
            _noProgress = 0; // HookRide has its own limits
            return false;
        }
        if (_ropeWorking && s.Kind == MoveKind.RopeDown)
        {
            // Hanging rope tiles (no motion meanwhile): RopeClimb has its own stall limit.
            _ropeWorking = false;
            _noProgress = 0;
            return false;
        }
        if (working || _bestDist == float.MaxValue || dist >= _bestDist - ProgressEpsilon)
        {
            if (_bestDist == float.MaxValue) _bestDist = dist;
            _noProgress++;
        }
        else
        {
            _bestDist = dist;
            _noProgress = 0;
        }
        int limit = working ? _stuckTicks * WorkStuckMultiplier : _stuckTicks;
        return _noProgress >= limit;
    }

    /// <summary>The index of the first of the next <see cref="ValidateWindow"/> standing positions that lost its support or got its
    /// body blocked (later ones are checked as they come closer; the live grid isn't free to read).
    /// Unknown tiles and tiles the path itself will dig/build don't count. -1: none.</summary>
    /// <summary>Set with NeedsReplan when the step that broke is blocked by sand/silt/slush (<see cref="TileInfo.Falling"/>):
    /// a stack beside a dug tunnel refilled it. The plan is still right and the stack runs out as it is mined again, so the
    /// owner replans without counting it as a repeat failure. Seen in play: collect on a Life Crystal behind Ebonsand
    /// failed "path changed at Dig … (repeatedly)" after 4 refills.</summary>
    public bool SandRefill { get; private set; }

    private int FirstInvalidStep(ITileGrid grid)
    {
        SandRefill = false;
        int end = Math.Min(_steps.Count, _index + ValidateWindow);
        for (int i = _index; i < end; i++)
        {
            var s = _steps[i];
            if (s.Kind is MoveKind.Swim or MoveKind.Dig or MoveKind.OpenDoor or MoveKind.CloseDoor) continue;
            var p = s.Pos;

            for (int bx = p.X; bx <= p.X + 1; bx++)
                for (int by = p.Y - 2; by <= p.Y; by++)
                {
                    var t = grid.Get(bx, by);
                    // A floor slope / half block in the feet row is walked over (the hitbox rides its surface);
                    // the start body can overlap one (the plain feet row of a hitbox sunk into a slope).
                    if (by == p.Y && t.IsLowTop) continue;
                    if (t.BlocksBody && !IsPlannedWork(new TilePoint(bx, by), MoveKind.Dig, i)
                        && !(t.IsClosedDoor && IsPlannedDoor(bx, by, i)))
                    {
                        SandRefill = t.Falling;
                        return i;
                    }
                }

            if (s.Kind == MoveKind.HookHang) continue; // hangs on its hook: nothing under it by design
            bool inLiquid = false, supported = false;
            for (int bx = p.X; bx <= p.X + 1; bx++)
            {
                var below = new TilePoint(bx, p.Y + 1);
                var t = grid.Get(below);
                // (Spikes hold the body too: the planner crosses them at a cost when there is no other way.)
                if (t.IsStandable || t.Kind == TileKind.Unknown || Gather.HotRisk.IsSpike(t) && !t.Thorns && !t.Cactus || IsPlannedWork(below, MoveKind.BuildPlatform, i)
                    || ((_waterWalk || _lavaWalk) && LiquidWalk.IsSurface(grid, bx, p.Y + 1, _waterWalk, _lavaWalk))
                    || IsPlannedWork(below, MoveKind.BuildDown, i))
                    supported = true;
                if (grid.Get(bx, p.Y).Kind is TileKind.Water or TileKind.Honey or TileKind.Lava) inLiquid = true;
            }
            if (!supported && !inLiquid) return i;
        }
        return -1;
    }

    /// <summary>Does an OpenDoor step at or before `upTo` open the door that (x,y) belongs to (same column, a door is
    /// 3 tall)?</summary>
    private bool IsPlannedDoor(int x, int y, int upTo)
    {
        for (int j = _index; j <= upTo; j++)
            if (_steps[j].Kind == MoveKind.OpenDoor && _steps[j].WorkTile is { } w && w.X == x && Math.Abs(w.Y - y) <= 2)
                return true;
        return false;
    }

    /// <summary>Is p the WorkTile of a step of this kind at or before step `upTo`?</summary>
    private bool IsPlannedWork(TilePoint p, MoveKind kind, int upTo)
    {
        for (int j = _index; j <= upTo; j++)
            if (_steps[j].Kind == kind && _steps[j].WorkTile == p) return true;
        return false;
    }
}
