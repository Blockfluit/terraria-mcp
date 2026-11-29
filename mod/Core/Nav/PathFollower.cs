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
/// ClearWeb: the UseItem swing is at a cobweb on the way (CursorTile): any swung tool breaks it, the walk goes on.</summary>
public record struct ControlIntent(bool Left, bool Right, bool Jump, bool Down, bool UseItem, TilePoint? CursorTile, bool Up = false,
    TilePoint? Interact = null, bool Hook = false, bool ClearWeb = false);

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
    /// <summary>A running jump taken off before its source step was reached: the Jump step's index.</summary>
    private int _earlyJump = -1;
    /// <summary>Planned running takeoff: for step <see cref="_tkStep"/>, at tick <see cref="_tkTick"/> with
    /// <see cref="_tkPlan"/>; <see cref="_tkNone"/> = no running jump works (until <see cref="_tkRetry"/>).</summary>
    private int _tkStep = -1, _tkTick, _tkRetry;
    private bool _tkNone;
    private RunningArc.JumpPlan _tkPlan;
    private int _tick;
    private int? _ceiling;
    /// <summary>Jump out of a shaft: feet level the body must reach before moving sideways (0 = none), see
    /// <see cref="ShaftLaunch"/>.</summary>
    private int? _shaft;
    private bool _shaftCleared;
    private TilePoint? _prev;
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
    /// <param name="clearWebs">Swing at cobwebs on the way (<see cref="WebAhead"/>; the caller holds a tool for
    /// <see cref="ControlIntent.ClearWeb"/>).</param>
    public PathFollower(IReadOnlyList<PathStep> steps, int stuckTicks = 90, TilePoint? start = null, PlayerPhysics? physics = null,
        bool canSwim = false, bool waterWalk = false, bool lavaWalk = false, ReachSpec? digReach = null, ReachSpec? cutReach = null,
        ReachSpec? ropeReach = null, bool clearWebs = true)
    {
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

    public int RemainingSteps => _steps.Count - _index;

    /// <summary>The step being followed (null when done) and where the path ends (play metrics: planned waits, braking
    /// near the end).</summary>
    public PathStep? CurrentStep => _index < _steps.Count ? _steps[_index] : null;
    public TilePoint? FinalPos => _steps.Count > 0 ? _steps[^1].Pos : null;

    /// <summary>Where the current step starts (the previous step's stand, or the start): the failing move's source when
    /// the follower stops Stuck / NeedsReplan (<see cref="FailedMoves.Of"/>).</summary>
    public TilePoint? StepFrom => _prev;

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
        if (PathInvalidated(grid)) return Finish(FollowerStatus.NeedsReplan);
        Resync(k, grid);
        if (_index >= _steps.Count) return Finish(FollowerStatus.Arrived);

        var step = _steps[_index];
        var intent = new ControlIntent();
        var fail = Control(step, k, grid, ref intent);
        if (fail is { } f) return Finish(f);

        if (_clearWebs && !intent.UseItem && intent.Interact == null && step.Kind is MoveKind.Walk or MoveKind.StepUp or MoveKind.Jump
                or MoveKind.Fall or MoveKind.DropThrough or MoveKind.Swim or MoveKind.BuildPlatform or MoveKind.BuildDown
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

    private FollowerOutput Finish(FollowerStatus status)
    {
        _terminal = status;
        return new(default, status, Current);
    }

    private void Advance()
    {
        _prev = _steps[_index].Pos;
        _index++;
        _bestDist = float.MaxValue;
        _noProgress = 0;
        _working = false;
        _airborne = false;
        _walkRest = false;
        _attempts = 0;
        _ceiling = null;
        _shaft = null;
        _shaftCleared = false;
        _closeTicks = 0;
        _outOfReach = 0;
        _rope = null;
        _carryJump = null;
        _ride = null;
        _rideDone = false;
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
            MoveKind.Dig => !t.IsSolid && !t.IsCactus, // a cactus (cut with an axe) is a hazard, not solid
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
        MoveKind.BuildPlatform or MoveKind.BuildDown => WorkDone(s, grid) && StandingAt(s.Pos, k),
        MoveKind.Swim => SwimReached(s.Pos, k),
        // Hanging still on the rope reads as "on the ground" (velocity 0): only the ride itself says it got off.
        MoveKind.Climb => _rideDone || (_ride == null && StandingAt(s.Pos, k) && RopeRide.Floored(k, grid)),
        // Falling/jumping into water: the player sinks (no swimming without Flippers), so anywhere at or below
        // the planned entry point counts; the Swim steps that follow lift it back up.
        _ when BodyInLiquid(grid, s.Pos) => Math.Abs(k.X - Tx(s.Pos)) <= ArriveTolerance && k.Y >= s.Pos.Y - ArriveTolerance,
        MoveKind.Jump or MoveKind.Fall when _airborne && Overshot(s, k) => true,
        _ => StandingAt(s.Pos, k),
    };

    /// <summary>Landed from this jump / drop on its row but carried a little past it (up to 2.5 tiles, the run's way):
    /// done. (A carried landing a few pixels beyond the arrival window used to be "not arrived" while the walk ran on
    /// to the next jump's edge and off it.)</summary>
    private bool Overshot(PathStep s, PlayerKinematics k)
    {
        if (!k.OnGround || _prev is not { } p) return false;
        int dir = Math.Sign(s.Pos.X - p.X);
        if (dir == 0 || MathF.Abs(k.Y - s.Pos.Y) > 0.05f) return false;
        float past = (k.X - Tx(s.Pos)) * dir;
        if (past < 0f || past > 2.5f) return false;
        // Only when the walk goes on the same way at speed: a short hop or a turn next needs the stand itself.
        int i = _index + 1;
        if (i >= _steps.Count) return false;
        var n = _steps[i];
        int nd = Math.Sign(n.Pos.X - s.Pos.X);
        return nd == dir && Flowing(n, s.Pos) && !(n.Kind == MoveKind.Jump && Math.Abs(n.Pos.X - s.Pos.X) <= 1);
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
        if (!RopeRide.Floored(k, grid) && k.OnGround && _index < _steps.Count && _steps[_index].Kind == MoveKind.Climb) return;
        int end = Math.Min(_steps.Count, _index + ResyncWindow);
        for (int j = end - 1; j > _index; j--)
        {
            var s = _steps[j];
            if (IsWork(s.Kind) || s.Kind == MoveKind.CloseDoor) continue;
            bool there = s.Kind == MoveKind.Swim ? Math.Abs(k.X - Tx(s.Pos)) <= ArriveTolerance && Math.Abs(k.Y - s.Pos.Y) <= ArriveTolerance
                : StandingAt(s.Pos, k);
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
        switch (step.Kind)
        {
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
                    int fd = Math.Sign(step.Pos.X - prev.X);
                    if (Carries(k, grid, fd, RunningArc.JumpPlan.None)) Press(fd, ref intent);
                    else SteerInto(step.Pos, k, ref intent);
                }
                else Flow(k, ref intent);
                return null;

            case MoveKind.DropThrough:
                if (k.OnGround && k.Y < step.Pos.Y - ArriveTolerance)
                {
                    if (Aligned(Tx(prev), k)) intent.Down = true;
                    else Steer(Tx(prev), k, ref intent);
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
            intent.Jump = _jumpHeld && k.VelY < 0 && !ApexAbove(k, s, _ceiling.Value);
            var arc = ArcPlan(s, _ceiling.Value);
            if (_carryJump != null)
                intent.Jump &= _sustain > 0 && !RunningArc.Release(arc, (k.Y + 1f) * PlayerPhysics.TilePx, k.VelY * PlayerPhysics.TilePx, _gravityPx);
            _shaft ??= ShaftLaunch(grid, s, t, dir);
            // Out of a shaft: stay inside the source columns (pressed toward the exit side) until the feet clear the
            // shaft's lip, or the head bonks on the overhang beside it.
            // (Only on the way up to that level: afterwards the hitbox is over the target, maybe settling on a slope.)
            if (_shaft > 0 && k.Y <= s.Y - _shaft.Value + 0.05f) _shaftCleared = true;
            if (_shaft > 0 && !_shaftCleared && k.VelY < 0) Steer(EdgeX(s, dir), k, ref intent);
            // Keep the speed when the arc (predicted, key held) lands on the path ahead and can stop before the run's
            // end; otherwise aim for this jump's own landing spot: carrying speed past it lands wherever the arc ends
            // (e.g. on a platform above the planned row).
            else if (dir != 0 && (_carryJump != null || _phys.Flight?.CanFly != true)
                     && Carries(k, grid, dir, arc with { Sustain = _sustain, Held = _jumpHeld })) Press(dir, ref intent);
            else SteerInto(t, k, ref intent);
            return null;
        }

        if (_airborne)
        {
            // Landed, but Satisfied() didn't accept it: back on the source (retry), a little short of the target on
            // its row (an obstacle on the way ate some air time: walk the rest), or somewhere else (off the path).
            _airborne = false;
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
            if (Aligned(edge, k) && inside && !_jumpHeld) intent.Jump = true;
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
            ready = along >= -0.25f
                    && (along >= 0.375f || LosingSupport(k, grid, s.Y + 1) || Blocked(next, grid, dir));
        }
        if (ready && !_jumpHeld) intent.Jump = true;

        if (dir == 0) Steer(txs, k, ref intent);
        else Flow(k, ref intent);
        return null;
    }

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
            intent.Jump = _jumpHeld && k.VelY < 0 && !done && !ApexAbove(k, s, _ceiling.Value);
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
                : new RopeClimb(w.X, s.Y, s.Y - 2, Math.Min(s.Y + 3, w.Y), w.Y, w.Y - s.Y + 2,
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
        var from = NavMath.StandingTile(k);
        Check(from);
        int end = Math.Min(_steps.Count, _index + WebLookahead);
        for (int i = _index; i < end; i++)
        {
            var to = _steps[i].Pos;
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

    /// <summary>A Climb step (<see cref="RopeRide"/>): grab the rope hanging there, ride it to the hang row, get off at Pos.</summary>
    private FollowerStatus? Climb(PathStep step, PlayerKinematics k, ITileGrid grid, ref ControlIntent intent)
    {
        if (step.WorkTile is not { } w) return FollowerStatus.NeedsReplan;
        _ride ??= new RopeRide(RopeRide.RopeColumn(grid, w.X, w.Y), w.X, w.Y, step.Pos) { SafeFall = SafeFall };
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
    private bool ApexAbove(PlayerKinematics k, TilePoint s, int levels)
    {
        if (levels == int.MaxValue) return false;
        float risePx = (s.Y - k.Y) * PlayerPhysics.TilePx, v = -k.VelY * PlayerPhysics.TilePx;
        float apex = risePx + (v > 0 ? v * v / (2f * _gravityPx) + v / 2f : 0f);
        return apex >= levels * PlayerPhysics.TilePx - 2f;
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
        return RunsOff(Cached(_grid), k, dir, drop, runEnd);
    }

    /// <summary>The landing stands on a step of the run between <paramref name="from"/> (the jump / drop being carried)
    /// and <paramref name="runEnd"/> (and within the resync window) on the planned landing's own row, with room to brake to
    /// a stop before the run's end. Never for a planned landing in liquid: the planner may count on the water to break a
    /// fall that the same drop onto ground beside it would make deadly (seen in the fuzz: carried past a 45-tile drop into
    /// a pool onto its rim).</summary>
    private bool LandsOnRun(RunningArc.Landing l, int from, int runEnd, int dir)
    {
        var lk = l.Kinematics;
        var target = _steps[from].Pos;
        if (_grid != null && BodyInLiquidOrLava(_grid, target)) return false;
        if (MathF.Abs(lk.Y - target.Y) > 0.01f) return false;
        int last = Math.Min(runEnd, from + ResyncWindow - 1);
        float stopX = lk.X + dir * (l.VelX * l.VelX) / (2f * _brake);
        if ((stopX - Tx(_steps[runEnd].Pos)) * dir > 0.3f) return false;
        // Sliding on after touchdown must not run into a step or wall (vanilla would lift the body onto it: seen in the
        // fuzz, a carried landing a third of a tile from a 1-tile step ended one row up, "path changed at Jump").
        if (_grid != null)
        {
            float a0 = Math.Min(lk.X, stopX) - 0.2f, a1 = Math.Max(lk.X, stopX) + PlayerPhysics.HitboxWidth + 0.2f;
            if (!RunningArc.StandClear(Cached(_grid), a0, a1, (int)MathF.Round(lk.Y))) return false;
        }
        // On the stretch of the landing row the run walks from the planned landing on (one tile per step), well inside
        // its ends: a prediction a few pixels off must still land on it.
        int end = from;
        while (end < last && _steps[end + 1].Pos.Y == target.Y && _steps[end + 1].Pos.X - _steps[end].Pos.X == dir
               && _steps[end + 1].Kind is MoveKind.Walk) end++;
        float along = (lk.X - Tx(target)) * dir, span = (Tx(_steps[end].Pos) - Tx(target)) * dir;
        const float margin = ArriveTolerance - 0.15f;
        return along >= -margin && along <= span + margin;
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
        int ceiling = Pathfinder.JumpPlatformCeiling(grid, s, t, 30);
        float ceilPx = ceiling == int.MaxValue ? float.MaxValue : ceiling * PlayerPhysics.TilePx - 2f;
        float need = NeedRisePx(grid, s, t, dir);
        int horizon = Math.Min(TakeoffHorizon, (int)MathF.Ceiling(ticksToEdge) + 2);
        float refBottom = (s.Y + 1) * PlayerPhysics.TilePx;
        foreach (float extra in new[] { 4f, 8f, 12f, 18f, 26f, 40f, float.MaxValue })
        {
            float rel = extra == float.MaxValue ? ceilPx : Math.Min(ceilPx, need + extra);
            var plan = new RunningArc.JumpPlan(0, rel, refBottom);
            int bestLo = -1, bestLen = 0, lo = -1;
            for (int d = 0; d <= horizon + 1; d++)
            {
                bool ok = d <= horizon && RunningArc.Predict(cg, k, dir, _phys, plan with { Delay = d }, RunningArc.MaxTicks + d) is
                    { Jumped: true } l && LandsOnRun(l, j, runEnd, dir);
                if (ok && lo < 0) lo = d;
                if (!ok && lo >= 0)
                {
                    if (d - lo > bestLen) (bestLo, bestLen) = (lo, d - lo);
                    lo = -1;
                    break; // the first window: later ones lie past the edge (falling first)
                }
            }
            if (bestLen < MinWindow) continue;
            _tkStep = j;
            _tkNone = false;
            _tkPlan = plan;
            _tkTick = _tick + bestLo + (bestLen - 1) / 2;
            return _tick >= _tkTick ? Takeoff.Now : Takeoff.Wait;
        }
        _tkStep = j;
        _tkNone = true;
        _tkRetry = _tick + 6;
        return Takeoff.Fallback;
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
    /// still allows stopping before the window's far side (planned with the conservative RunSlowdown), then centre.
    /// </summary>
    private void SteerInto(TilePoint t, PlayerKinematics k, ref ControlIntent intent)
    {
        float lo = t.X, hi = t.X + 2f - PlayerPhysics.HitboxWidth;
        if (k.X >= lo && k.X <= hi)
        {
            Steer(Tx(t), k, ref intent);
            return;
        }
        int dir = k.X < lo ? 1 : -1;
        float room = dir > 0 ? hi - k.X : k.X - lo; // distance to the far side of the window
        float allowed = MathF.Sqrt(2f * _brake * Math.Max(0f, room - 0.15f));
        float toward = k.VelX * dir;
        intent.Right = toward < allowed ? dir > 0 : dir < 0;
        intent.Left = toward < allowed ? dir < 0 : dir > 0;
    }

    /// <summary>
    /// Bang-bang horizontal control with a braking-distance speed limit: the speed toward the target may not exceed
    /// sqrt(2·a·d), with a = RunSlowdown (pressing the opposite key brakes harder, 0.28 px/tick², so this stops short
    /// rather than past). Settles within <see cref="SettleDistance"/>.
    /// </summary>
    private void Steer(float target, PlayerKinematics k, ref ControlIntent intent)
    {
        float d = target - k.X;
        if (Math.Abs(d) <= SettleDistance && Math.Abs(k.VelX) <= StillSpeed) return;
        int dir = d > 0 ? 1 : d < 0 ? -1 : -Math.Sign(k.VelX);
        float toward = k.VelX * dir;
        float allowed = MathF.Sqrt(2f * _brake * Math.Max(0f, Math.Abs(d) - 0.04f));
        const float band = 0.004f;
        if (toward > allowed + band)
        {
            intent.Right = dir < 0;
            intent.Left = dir > 0;
        }
        else if (toward < allowed - band)
        {
            intent.Right = dir > 0;
            intent.Left = dir < 0;
        }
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
        if (s.Kind == MoveKind.Climb && _ride != null)
        {
            _noProgress = 0; // RopeRide has its own stall limits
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

    /// <summary>True if one of the next <see cref="ValidateWindow"/> standing positions lost its support or got its
    /// body blocked (later ones are checked as they come closer; the live grid isn't free to read).
    /// Unknown tiles and tiles the path itself will dig/build don't count.</summary>
    private bool PathInvalidated(ITileGrid grid)
    {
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
                        return true;
                }

            bool inLiquid = false, supported = false;
            for (int bx = p.X; bx <= p.X + 1; bx++)
            {
                var below = new TilePoint(bx, p.Y + 1);
                var t = grid.Get(below);
                if (t.IsStandable || t.Kind == TileKind.Unknown || IsPlannedWork(below, MoveKind.BuildPlatform, i)
                    || ((_waterWalk || _lavaWalk) && LiquidWalk.IsSurface(grid, bx, p.Y + 1, _waterWalk, _lavaWalk))
                    || IsPlannedWork(below, MoveKind.BuildDown, i))
                    supported = true;
                if (grid.Get(bx, p.Y).Kind is TileKind.Water or TileKind.Honey or TileKind.Lava) inLiquid = true;
            }
            if (!supported && !inLiquid) return true;
        }
        return false;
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
