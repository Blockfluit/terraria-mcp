using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Observe;
using LlmPlayer.Core.Tasks;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>How a simulated move_to ended.</summary>
public enum MoveOutcome { Arrived, Failed, Hurt, Drowning, TimedOut }

/// <summary>
/// A test-side copy of MoveToTask's control loop (mod/LlmPlayer/Tasks/MoveToTask.cs) driving <see cref="MiniPhysics"/>:
/// plans with a real <see cref="PlanJob"/> (snapshot window, partial plans), holds still while the job copies tiles
/// (one tick per <see cref="PlanJob.TilesPerTick"/> tiles, like in game), follows with a fresh
/// <see cref="PathFollower"/> per plan, replans on Stuck/NeedsReplan and at the end of partial plans, gives up after
/// <see cref="MaxConsecutiveFailures"/> failed replans or a <see cref="ProgressGuard"/> stall, replans every
/// <see cref="UnknownReplanTicks"/> while the path crosses Unknown tiles ("learned" replans when it changed because they
/// came into view), keeps partial targets with a <see cref="RouteCommitment"/>, and stops like the host's
/// <see cref="StallWatchdog"/>. With a <see cref="FogGrid"/> the planner and follower only see revealed tiles while
/// physics uses the true grid. Keep it in step with MoveToTask: the real-terrain fuzz measures exactly this loop.
/// </summary>
public sealed class MoveToSim
{
    public const int MaxConsecutiveFailures = 5, RetryDelayTicks = 20, MaxLearnedReplans = 15, MaxSandReplans = 200, UnknownReplanTicks = 120;

    private readonly ArrayTileGrid _g;
    /// <summary>What the planner and follower see: the fog view, or the true grid.</summary>
    private readonly ITileGrid _view;
    private readonly FogGrid? _fog;
    private readonly MiniPhysics _sim;
    private readonly TilePoint _goal;
    private readonly MovementProfile _profile;
    private readonly PathOptions _options;
    private readonly int _tolerance;
    private readonly Action<string>? _log;

    private ProgressGuard _progress = new(maxStalls: 3);
    private TrailLeg? _leg;
    private int _progressEpoch;
    private TrailLeg Leg => _leg ??= new TrailLeg(Trail);

    /// <summary>Travel memory for this walk (MoveToTask: the world's <c>TravelMemory</c>); null = none, as before.</summary>
    public TrailGraph? Trail { get; init; }
    /// <summary>Trail routes the walk used (far-goal start and rescues).</summary>
    public int TrailRoutes => _leg?.Routes ?? 0;
    private readonly ReplanGuard _repeats = new();
    private readonly RouteCommitment _route = new();
    /// <summary>Failed-move memory (MoveToTask.Failures): pass one to several walks to share it, like explore's legs.</summary>
    public FailedMoves Failures { get; init; } = new();
    private FailedMoves _failedMoves => Failures;
    private TilePoint _planTarget;
    /// <summary>Periodic replans whose path wasn't taken: the current one still worked and wasn't clearly worse.</summary>
    public int KeptRoutes { get; private set; }
    /// <summary>Off: every periodic replan's path is taken and failed moves aren't remembered (the old behaviour, to
    /// measure what <see cref="ReplanPolicy"/> / <see cref="FailedMoves"/> change).</summary>
    public bool Keep { get; init; } = true;

    /// <summary>Moves (from, to) the player can't make in this world (what the sim's physics can't show: a jump the real
    /// game lands short, a ledge it slides off): while the follower is on one the player holds still, so the follower
    /// reports Stuck like in game. Digging and building on the way still work.</summary>
    public Func<TilePoint, TilePoint, bool>? Blocked { get; init; }
    private readonly StallWatchdog _watchdog = new();
    private PathFollower? _follower;
    private bool _partial, _pathCrossesUnknown;
    private TilePoint? _resolvedGoal;
    private int _failures, _stepsAtPlan, _retryIn, _ticksSincePlan, _learnedReplans, _sandReplans;

    /// <summary>Every successful plan's start and target (the requested goal, or a partial target), in order.</summary>
    public readonly List<(TilePoint Start, TilePoint Target, bool Partial)> PlanLog = new();
    /// <summary>The route commitment saw a plan come back to an earlier start without progress.</summary>
    public bool Oscillated => _route.Oscillating;

    public string? Reason { get; private set; }
    public int Plans { get; private set; }
    public int FailedPlans { get; private set; }
    public int Replans { get; private set; }
    /// <summary>The first plan's failure reason (null when it succeeded).</summary>
    public string? FirstPlanFailure { get; private set; }
    public bool FirstPlanDone { get; private set; }
    public int MaxSubmergedTicks { get; private set; }
    /// <summary>Every Stuck/NeedsReplan/plan failure, in order (for the summary).</summary>
    public readonly List<string> Events = new();
    public readonly Queue<string> Trace = new();

    /// <summary>Plans adopted while the previous one was unfinished (a periodic replan replacing a path that still
    /// worked, or a replan after Stuck/NeedsReplan): route switches. <see cref="PeriodicSwitches"/>: the first kind.</summary>
    public int Switches { get; private set; }
    public int PeriodicSwitches { get; private set; }
    private bool _abandoned;
    /// <summary>Standing tiles walked, in order (consecutive duplicates dropped).</summary>
    private readonly List<TilePoint> _walked = new();

    /// <summary>Tiles walked that aren't on the loop-erased walk (the route as it would have been without the detours
    /// that came back to a tile already stood on): distance wasted on abandoned routes and back-and-forth.</summary>
    public int WastedTiles
    {
        get
        {
            var path = new List<TilePoint>();
            var at = new Dictionary<TilePoint, int>();
            foreach (var t in _walked)
            {
                if (at.TryGetValue(t, out int i))
                {
                    for (int k = i + 1; k < path.Count; k++) at.Remove(path[k]);
                    path.RemoveRange(i + 1, path.Count - i - 1);
                    continue;
                }
                at[t] = path.Count;
                path.Add(t);
            }
            return Length(_walked) - Length(path);
        }
    }

    private static int Length(List<TilePoint> l)
    {
        int n = 0;
        for (int i = 1; i < l.Count; i++) n += Chebyshev(l[i - 1], l[i]);
        return n;
    }

    public MoveToSim(ArrayTileGrid g, MiniPhysics sim, TilePoint goal, MovementProfile profile, PathOptions options,
        int tolerance = 1, Action<string>? log = null, FogGrid? fog = null)
    {
        _g = g;
        _fog = fog;
        _view = (ITileGrid?)fog ?? g;
        _sim = sim;
        _goal = goal;
        _profile = profile;
        _options = options;
        _tolerance = tolerance;
        _log = log;
    }

    public static int StopsAll, PathTicksAll;
    public static readonly Dictionary<string, int> StopCausesAll = new();
    private bool _wasRunning, _stopped, _armed;
    private int _stillRun;
    private const int LlmStopDwell = 1;
    private bool _prevAir;
    private int _sinceWork = 100000;
    private MoveKind? _stepKindWas;
    private TilePoint? _stepPosWas;
    private string _dbgPrev = "-", _dbgCur = "-";
    private TilePoint _dbgCurPos;
    private float _prevSpeed;

    public MoveOutcome Run(int maxTicks)
    {
        Failures.NewGoal();
        int submerged = 0;
        while (_sim.Ticks < maxTicks)
        {
            var r = Tick();
            if (r is { } done) return done;
            if (_sim.Hurt != null)
            {
                Reason = _sim.Hurt;
                return MoveOutcome.Hurt;
            }
            submerged = HeadSubmerged() ? submerged + 1 : 0;
            MaxSubmergedTicks = Math.Max(MaxSubmergedTicks, submerged);
            if (submerged > DrownTicks)
            {
                Reason = $"head under water for {submerged} ticks at {_sim.StandingTile}";
                return MoveOutcome.Drowning;
            }
        }
        Reason = $"timed out after {maxTicks} ticks at {_sim.StandingTile}";
        return MoveOutcome.TimedOut;
    }

    /// <summary>Vanilla breath: 200, one point lost every 7 ticks with the head under, then damage.</summary>
    public const int DrownTicks = 1400;

    private bool HeadSubmerged()
    {
        int c0 = (int)MathF.Floor((_sim.X + 0.01f) / 16f), c1 = (int)MathF.Floor((_sim.X + MiniPhysics.W - 0.01f) / 16f);
        int row = (int)MathF.Floor((_sim.Y + 0.01f) / 16f);
        for (int c = c0; c <= c1; c++)
            if (_g.Get(c, row).Kind is TileKind.Water or TileKind.Honey) return true;
        return false;
    }

    private void Step(ControlIntent intent, SimTool tool = SimTool.None)
    {
        float pvx = _sim.VX, pvy = _sim.VY;
        _sim.Step(intent, tool);
        if (!_sim.OnRope && PlayMetrics.BumpKind(pvx, pvy, _sim.VX, _sim.VY) is { } bump)
        {
            AirBumps++;
            AirBumpsAll++;
            string key = $"{bump}, {_follower?.AirMode ?? "no path"}";
            lock (BumpKindsAll) BumpKindsAll[key] = BumpKindsAll.GetValueOrDefault(key) + 1;
            if (Environment.GetEnvironmentVariable("BUMP_TRACE") != null) _log?.Invoke($"BUMP {key} v {pvx:0.00},{pvy:0.00}->{_sim.VX:0.00},{_sim.VY:0.00} rope {_sim.OnRope} at {_sim.Kinematics.X:0.0},{_sim.Kinematics.Y:0.0} from {_follower?.StepFrom} step {_follower?.CurrentStep}");
        }
        bool touch = !_sim.Kinematics.OnGround && Touching(_sim.X, _sim.Y);
        if (touch) AirTouchTicks++;
        if (touch && !_touching) AirTouches++;
        _touching = touch;
        var k = _sim.Kinematics;
        if (!k.OnGround)
        {
            _airFrom ??= k.Y;
            _airPeak = Math.Min(_airPeak, k.Y);
        }
        else if (_airFrom is { } from)
        {
            // An airborne stretch peaking more than a plain jump (5.8 tiles) above both its ends: wing time spent climbing.
            if (_airPeak < Math.Min(from, k.Y) - 6f) { Overshoots++; OvershootsAll++; }
            _airFrom = null;
            _airPeak = float.MaxValue;
        }
    }

    private int _lastKey;
    /// <summary>Left/Right reversals pressed while airborne (each turns the sprite), and ticks airborne.</summary>
    public int AirFlips { get; private set; }
    public int AirTicks { get; private set; }
    /// <summary>Airborne ticks a wall or ceiling stopped the body (<see cref="PlayMetrics.AirBump"/>; all sims: AirBumpsAll).</summary>
    public int AirBumps { get; private set; }
    public static int AirBumpsAll;
    /// <summary>All sims: bumps by kind and follower air mode ("ceiling, carry jump" ...).</summary>
    public static readonly Dictionary<string, int> BumpKindsAll = new();
    /// <summary>Airborne contacts with a block's side or underside (episodes, and ticks), however slow.</summary>
    public int AirTouches { get; private set; }
    public int AirTouchTicks { get; private set; }
    private bool _touching;

    private bool Touching(float x, float y)
    {
        const float W = MiniPhysics.W, H = MiniPhysics.H, T = 16f;
        bool Solid(float px, float py) => _g.Get((int)MathF.Floor(px / T), (int)MathF.Floor(py / T)).BlocksBody;
        for (float py = y + 1f; py < y + H - 3f; py += 8f)
            if (Solid(x - 0.5f, py) || Solid(x + W + 0.5f, py)) return true;
        return Solid(x + 1f, y - 0.5f) || Solid(x + W - 1f, y - 0.5f);
    }

    private float? _airFrom;
    private float _airPeak = float.MaxValue;
    /// <summary>Airborne stretches that rose more than 6 tiles above both takeoff and landing (all sims: OvershootsAll).</summary>
    public int Overshoots { get; private set; }
    public static int OvershootsAll;

    /// <summary>One game tick of the task. Non-null = finished.</summary>
    private MoveOutcome? Tick()
    {
        var k = _sim.Kinematics;
        var here = NavMath.StandingTile(k, _view);
        _fog?.Reveal(here);
        if (k.OnGround && (_walked.Count == 0 || _walked[^1] != here)) _walked.Add(here);
        int dist = Chebyshev(here, _goal);
        if (dist <= _tolerance && k.OnGround) return MoveOutcome.Arrived;
        // The host's stall watchdog (no new tile, no new progress text for 20 s); the sim has no inventory to change.
        if (_watchdog.Tick(this, $"{dist} tiles remaining", here.X, here.Y, 0, paused: false))
            return Fail($"stuck: no progress for {_watchdog.IdleSeconds} s");

        if (_follower == null)
        {
            if (_retryIn > 0)
            {
                _retryIn--;
                Step(default);
                return null;
            }
            return Plan(here);
        }

        _ticksSincePlan++;
        if (_pathCrossesUnknown && _ticksSincePlan >= UnknownReplanTicks)
        {
            // In game the player keeps following the old path while the job copies its window.
            var replanned = Plan(here, holdStill: false);
            if (replanned != null) return replanned;
            if (_follower == null) return null;
        }

        _follower.Hook = _sim.HookState;
        var o = _follower.Tick(k, _view);
        // The play metric's "full stop mid-path" (PlayMetrics): from running or airborne to standing still within a tick,
        // on the ground, in a walk / jump / fall step.
        {
            float sp = MathF.Abs(k.VelX) * 16f;
            bool walkStep = o.Status == FollowerStatus.Running && o.Current is { Kind: MoveKind.Walk or MoveKind.Jump or MoveKind.StepUp or MoveKind.Fall or MoveKind.DropThrough };
            if (_stepPosWas is { } wp && o.Current?.Pos != wp && _stepKindWas is { } wk && LlmPlayer.Core.Observe.PlannedStop.IsWork(wk)) _sinceWork = 0; else _sinceWork++;
            _stepKindWas = o.Current?.Kind;
            _stepPosWas = o.Current?.Pos;
            bool planned = o.Current is { } cs && cs.Pos.X == here.X && (cs.Pos.Y != here.Y || cs.Kind == MoveKind.DropThrough)
                           || _follower.FinalPos is { } fin && Chebyshev(here, fin) <= 3
                           || LlmPlayer.Core.Observe.PlannedStop.BeforeWork(_follower.Remaining, here.X, here.Y)
                           || _sinceWork <= LlmPlayer.Core.Observe.PlannedStop.AfterWorkTicks;

            if (walkStep && k.OnGround && !planned)
            {
                Interlocked.Increment(ref PathTicksAll);
                if (sp < 0.05f)
                {
                    if (_wasRunning && !_stopped) _stillRun = 0;
                    if ((_wasRunning && !_stopped) || _stillRun > 0 || _armed) { _armed = true; _stillRun++; }
                    if (_armed && _stillRun == LlmStopDwell)
                    {
                        Interlocked.Increment(ref StopsAll);
                        if (Environment.GetEnvironmentVariable("STOP_TRACE") != null)
                            _log?.Invoke($"STOP at {here} cause {LlmPlayer.Core.Observe.StopCause.Of(_ticksSincePlan, 100000, false, _follower.Remaining)} next {string.Join(" ", _follower.Remaining.Take(4).Select(s => $"{s.Kind}{s.Pos}"))} from {_follower.StepFrom}\n  " + string.Join("\n  ", Trace.TakeLast(14)));
                        lock (StopCausesAll)
                        {
                            string c = LlmPlayer.Core.Observe.StopCause.Of(_ticksSincePlan, 100000, false, _follower.Remaining);
                            if (Environment.GetEnvironmentVariable("STOP_DEBUG") != null)
                            {
                                var rem = _follower.Remaining.Take(3).ToList();
                                var src0 = _follower.StepFrom ?? here;
                                c = $"prev={_dbgPrev} | {rem[0].Kind}(d{rem[0].Pos.X - src0.X},{rem[0].Pos.Y - src0.Y}) {(here == src0 ? "atSrc" : "")}";
                            }
                            StopCausesAll[c] = StopCausesAll.GetValueOrDefault(c) + 1;
                        }
                    }
                    _stopped = true;
                }
                else { _stopped = false; _armed = false; _stillRun = 0; }
            }
            else { _stopped = false; _armed = false; _stillRun = 0; }
            _wasRunning = sp >= 1f || !k.OnGround;
            if (o.Current is { } dc && _follower.StepFrom is { } df && (dc.Pos != _dbgCurPos)) { _dbgPrev = _dbgCur; _dbgCur = $"{dc.Kind}(d{Math.Sign(dc.Pos.X - df.X)},{Math.Clamp(dc.Pos.Y - df.Y, -3, 3)})"; _dbgCurPos = dc.Pos; }
            _prevAir = !k.OnGround;
            _prevSpeed = sp;
        }
        // Facing flips in the air: vanilla turns the sprite with every Left/Right press (user: "if it flies straight up
        // it goes from left to right very fast").
        int key = o.Intent.Left ? -1 : o.Intent.Right ? 1 : 0;
        if (!k.OnGround) AirTicks++;
        if (key != 0)
        {
            if (!k.OnGround && _lastKey != 0 && key != _lastKey) AirFlips++;
            _lastKey = key;
        }
        Remember($"{_sim} | {o.Status} {o.Current?.Kind}{o.Current?.Pos} L{o.Intent.Left} R{o.Intent.Right} J{o.Intent.Jump}");
        switch (o.Status)
        {
            case FollowerStatus.Arrived:
                _failures = 0;
                _follower = null;
                _route.OnArrived();
                _failedMoves.Progress(Leg.Distance(here, _goal));
                Leg.OnArrived(here);
                if (!_partial && _resolvedGoal is { } rg && Chebyshev(here, rg) <= _tolerance && k.OnGround)
                    return MoveOutcome.Arrived;
                SyncProgress();
                if (_progress.RecordArrival(Leg.Distance(here, _goal)))
                {
                    // Like MoveToTask: a trail route from here instead of failing.
                    if (Leg.TryRescue(here, _goal))
                    {
                        Events.Add($"trail rescue from {here}");
                        SyncProgress();
                        return Plan(here);
                    }
                    return Fail($"unreachable: no progress toward {_goal}");
                }
                if (_partial || Chebyshev(here, _goal) > _tolerance) return Plan(here);
                Step(default);
                return null;
            case FollowerStatus.Stuck:
            case FollowerStatus.NeedsReplan:
                bool progressed = _stepsAtPlan - _follower.RemainingSteps > 0;
                string what = o.Status == FollowerStatus.Stuck ? "stuck" : "path changed";
                string failure = $"{what} at {o.Current?.Kind} {o.Current?.Pos}" + (_follower.RideFailure is { } ride ? $" ({ride})" : "") + (_follower.HookFailure is { } hf ? $" ({hf})" : "");
                Events.Add($"{failure} (player {here})");
                _log?.Invoke($"t={_sim.Ticks} {failure} from {here}");
                bool sandRefill = _follower.SandRefill;
                var failedMove = FailedMoves.Of(_follower.StepFrom, _follower.Remaining);
                _follower = null;
                _abandoned = true;
                Reason = failure;
                bool learned = o.Status == FollowerStatus.NeedsReplan && _pathCrossesUnknown && ++_learnedReplans <= MaxLearnedReplans;
                // Sand beside a dug tunnel fell back in: dig it again (the stack runs out), not a repeat failure. Capped.
                learned |= o.Status == FollowerStatus.NeedsReplan && sandRefill && ++_sandReplans <= MaxSandReplans;
                // Like MoveToTask: the failed move is remembered (later plans avoid it); failing again and again without
                // getting closer ends the walk with what failed, instead of alternating routes until the watchdog.
                if (Keep && o.Status == FollowerStatus.Stuck && failedMove is { } fm && _failedMoves.Record(fm.From, fm.Move, failure, Leg.Distance(here, _goal)))
                    return Fail($"{failure}: routes keep failing ({_failedMoves.Summary()})");
                if (!progressed && !learned && ++_failures >= MaxConsecutiveFailures) return Fail(failure);
                if (!learned && _repeats.Record(here, failure)) return Fail($"{failure} (repeatedly)");
                if (progressed) _failures = 0;
                Replans++;
                return Plan(here);
        }

        if (Blocked != null && o.Current is { Kind: not (MoveKind.Dig or MoveKind.BuildPlatform or MoveKind.BuildDown or MoveKind.OpenDoor
                or MoveKind.CloseDoor) } cur && _follower.StepFrom is { } from && Blocked(from, cur.Pos))
        {
            Step(default);
            return null;
        }
        var tool = o.Current?.Kind switch
        {
            MoveKind.Dig => o.Current?.WorkTile is { } w && _g.Get(w).IsCactus ? SimTool.Axe : SimTool.Pickaxe,
            // Like BuildReserve.Pick (no reserve here): platforms first, then blocks.
            MoveKind.BuildPlatform or MoveKind.BuildDown => _sim.Platforms > 0 || _sim.Blocks <= 0 ? SimTool.Platform : SimTool.Block,
            MoveKind.RopeDown => _follower.RopeWantsPickaxe ? SimTool.Pickaxe : SimTool.Rope,
            MoveKind.Climb when _follower.RideWantsRope => SimTool.Rope,
            _ => SimTool.None,
        };
        ProbeRescue(k, o);
        Step(o.Intent, tool);
        return null;
    }

    /// <summary>Ticks the fall-rescue reflexes (grapple / rope catch, Reflexes.FatalFall) would have taken the controls
    /// from the walk: a fall the reflex model calls fatal that the walk's own plan doesn't cover.</summary>
    public int RescueTicks { get; private set; }
    /// <summary>Separate falls the reflexes would have stepped into (one per airborne stretch).</summary>
    public int Rescues { get; private set; }
    private bool _rescueOn;

    private void ProbeRescue(PlayerKinematics k, FollowerOutput o)
    {
        bool fire = false;
        // (A hook latched or flying keeps both rescues out, as Reflexes.GrappleTick / FallRescueChoice do.)
        if (k.VelY > 0f && !_sim.OnRope && !_profile.NoFallDamage && !GrabbingRope(k, o.Intent) && !_sim.HookState.Latched && !o.Intent.Hook
            && !_sim.HookState.Flying)
        {
            float fallStartRow = LlmPlayer.Core.Combat.RimGuard.FeetRowOfFallStart(_sim.FallStart);
            fire = LlmPlayer.Core.Combat.RimGuard.FatalWhateverSteering(_view, k, _profile.Physics ?? PlayerPhysics.Vanilla, _profile.SafeFallTiles, fallStartRow)
                   && !(_follower?.PlannedFall is { } pf && pf.Covers(k));
        }
        if (fire)
        {
            RescueTicks++;
            if (!_rescueOn)
            {
                Rescues++;
                Events.Add($"rescue reflex would fire at {NavMath.StandingTile(k, _view)} vy {k.VelY:F2} fallStart {_sim.FallStart} step {o.Current?.Kind} {o.Current?.Pos}");
            }
        }
        _rescueOn = fire || (_rescueOn && !k.OnGround);
    }

    /// <summary>Reflexes.GrabbingRope: Up or Down held with rope at or just under the grab row of the centre column.</summary>
    private bool GrabbingRope(PlayerKinematics k, ControlIntent c)
    {
        if (!(c.Down || c.Up)) return false;
        int col = RopeClimb.CentreColumn(k), grab = RopeClimb.GrabRow(k);
        for (int r = grab; r <= grab + 4; r++)
            if (_view.Get(col, r).Rope) return true;
        return false;
    }

    /// <summary>StartPlan + PollPlan: hold still while the job copies its window, then search.</summary>
    private MoveOutcome? Plan(TilePoint here, bool holdStill = true)
    {
        // Like ProfileBuilder: the platforms actually left in the inventory.
        // Water walking as the sim has it now (the buff counts down like ProfileBuilder's buff time).
        var profile = _profile with
        {
            BuildItemCount = Math.Min(_profile.BuildItemCount, _sim.Platforms + _sim.Blocks),
            BuildPlatformCount = Math.Min(_profile.BuildPlatformCount, _sim.Platforms),
            WaterWalk = _profile.WaterWalk && _sim.WaterWalk,
            LavaWalk = _profile.LavaWalk && _sim.LavaWalk,
            WaterWalkTicks = Math.Min(_profile.WaterWalkTicks, _sim.WaterWalkTicks),
        };
        // Like MoveToTask.StartPlan: the next trail waypoint while travelling on the trail, else the goal.
        var target = Leg.PlanGoal(here, _goal);
        bool onTrail = Leg.Target != null;
        var hint = _route.BeforePlan(here, target);
        if (!Commit) hint = null;
        // Like MoveToTask: hanging on the hook, the plan starts from the hang.
        var opts = _sim.HookState.Tile is { } latched
            ? _options with { StartHook = latched, StartLeftPx = _sim.X, StartTopPx = _sim.Y } : _options;
        var job = new PlanJob(here, target, profile,
            opts with { GoalTolerance = onTrail ? TrailTravel.ReachedRadius : _tolerance, GoalSet = onTrail ? null : _options.GoalSet,
                AvoidMoves = Keep ? _failedMoves.Penalties() : null, AvoidStands = Keep ? _failedMoves.StandPenalties() : null,
                AvoidLatches = Keep ? _failedMoves.BadLatches() : null, AllowHook = _options.AllowHook && !(Keep && _failedMoves.HooksOff) }, hint);
        Plans++;
        while (!job.Step(_view)) Thread.Yield();
        // In game the job copies its window over several ticks (the player holds still), then the result is picked up
        // a tick or two later: deterministic stand-in for that wait.
        if (holdStill)
            for (int i = 0; i < job.CopyTicks + 2; i++) Step(default);
        var r = job.Result!;
        if (!FirstPlanDone)
        {
            FirstPlanDone = true;
            FirstPlanFailure = r.Success ? null : r.FailureReason;
        }
        bool periodic = _follower != null;
        if (!r.Success && periodic && Keep)
        {
            // Like MoveToTask: a periodic replan that finds nothing leaves the path being followed alone (it still works:
            // the follower reports NeedsReplan / Stuck when it doesn't).
            _ticksSincePlan = 0;
            Events.Add($"periodic plan failed, kept the path: {r.FailureReason} (from {here})");
            return null;
        }
        if (r.Success && periodic && Keep
            && !ReplanPolicy.Adopt(_view, here, _follower!.Remaining, _planTarget, _partial, r.Steps, job.PlannedGoal, job.IsPartial || onTrail))
        {
            KeptRoutes++;
            _ticksSincePlan = 0;
            return null;
        }
        if (!r.Success)
        {
            _follower = null;
            FailedPlans++;
            Events.Add($"plan failed: {r.FailureReason} (from {here})");
            _log?.Invoke($"t={_sim.Ticks} plan failed from {here}: {r.FailureReason}");
            Reason = r.FailureReason;
            // A plan to a trail waypoint failed: back to normal planning at once (not a failure).
            if (Leg.OnPlanFailed())
            {
                _retryIn = 0;
                return null;
            }
            bool deterministic = r.FailureReason?.StartsWith("goal_not_standable") == true;
            if (deterministic || ++_failures >= MaxConsecutiveFailures)
            {
                if (!deterministic && Leg.TryRescue(here, _goal))
                {
                    Events.Add($"trail rescue from {here}");
                    _failures = 0;
                    _retryIn = 0;
                    return null;
                }
                return Fail(r.FailureReason);
            }
            _retryIn = RetryDelayTicks;
            return null;
        }
        if (_follower != null) { Switches++; PeriodicSwitches++; }
        else if (_abandoned) Switches++;
        _abandoned = false;
        _partial = job.IsPartial || onTrail;
        _planTarget = job.PlannedGoal;
        _resolvedGoal = r.ResolvedGoal;
        _route.OnPlanned(job.PlannedGoal, job.IsPartial);
        PlanLog.Add((job.Start, job.PlannedGoal, _partial));
        _follower = new PathFollower(r.Steps, start: Pathfinder.NormalizeStart(_view, job.Start), physics: profile.Physics,
            waterWalk: profile.WaterWalk, lavaWalk: profile.LavaWalk, hook: profile.Hook) { RopeItems = _options.AllowBuild ? profile.RopeCount : 0 };
        _stepsAtPlan = _follower.RemainingSteps;
        _pathCrossesUnknown = CrossesUnknown(_view, r.Steps);
        _ticksSincePlan = 0;
        _log?.Invoke($"t={_sim.Ticks} plan from {job.Start}{(job.IsPartial ? " (partial)" : "")} ({r.Steps.Count}): " +
                     string.Join(" ", r.Steps.Select(s => $"{s.Kind}{s.Pos}{(s.WorkTile is { } w ? "w" + w : "")}")));
        return null;
    }

    /// <summary>The trail started or ended: the progress measure changed meaning, start a fresh guard.</summary>
    private void SyncProgress()
    {
        if (Leg.Epoch == _progressEpoch) return;
        _progressEpoch = Leg.Epoch;
        _progress = new ProgressGuard(maxStalls: 3);
    }

    private MoveOutcome Fail(string? why)
    {
        Reason = why;
        return MoveOutcome.Failed;
    }

    /// <summary>Off: replans ignore the route commitment (to measure what it changes).</summary>
    public bool Commit { get; init; } = true;

    /// <summary>Log every tick too (debugging one case).</summary>
    public bool LogTicks { get; init; }

    private void Remember(string line)
    {
        if (LogTicks) _log?.Invoke(line);
        Trace.Enqueue(line);
        if (Trace.Count > 80) Trace.Dequeue();
    }

    private static bool CrossesUnknown(ITileGrid g, IReadOnlyList<PathStep> steps)
    {
        foreach (var s in steps)
            for (int y = s.Pos.Y - 2; y <= s.Pos.Y + 1; y++)
                for (int x = s.Pos.X; x <= s.Pos.X + 1; x++)
                    if (g.Get(x, y).Kind == TileKind.Unknown) return true;
        return false;
    }

    private static int Chebyshev(TilePoint a, TilePoint b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}
