using LlmPlayer.Core.Combat;
using LlmPlayer.Control;
using LlmPlayer.Core.Build;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Interact;
using LlmPlayer.Nav;
using LlmPlayer.Observe;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>
/// Walk (jump, dig, build, swim) to a tile or to an entity. Plans off the main thread (<see cref="PlanJob"/>; the
/// player holds still meanwhile), follows with a <see cref="PathFollower"/> and writes
/// <see cref="ControlState.Pending"/> every tick.
/// <list type="bullet">
/// <item>Replans when the follower reports Stuck/NeedsReplan (a fresh follower each time: those states are
/// sticky), every 120 ticks while the remaining path crosses Unknown tiles, every 60 ticks for an entity goal
/// that moved, and on reaching the end of a partial plan (goal beyond the planning window).</item>
/// <item>Replans keep the current partial target (<see cref="RouteCommitment"/>): each plan used to choose one from
/// scratch, and plans from either end of a pool flipped between two (seen in game, until the stall watchdog).</item>
/// <item>A periodic replan's path replaces the one being followed only when it reaches the goal where the current one is
/// partial, or heads for the same target and is clearly cheaper on what's left (<see cref="ReplanPolicy"/>); one that
/// finds nothing leaves the current path alone. Seen in game: walks switched routes a few tiles in, again and again.</item>
/// <item>Moves the follower gets stuck on (Stuck: a NeedsReplan is the path changing, not failing) cost more in later plans and are
/// left out after two failures; <see cref="FailedMoves.MaxFailures"/> of them without getting closer ends the walk with
/// the moves and reasons (<see cref="FailedMoves"/>). Seen in game: route A stuck, B taken, A again, until the 20 s
/// watchdog, five explore calls in a row.</item>
/// <item>Fails after 5 consecutive failed replans (a plan that fails, or a follower that gets stuck/derailed
/// without completing any step), with the last reason, and after the same Stuck/NeedsReplan from the same tile
/// <see cref="ReplanGuard"/> times however much the plans in between progressed.</item>
/// <item>Dig steps hold the best pickaxe (the best axe for a cactus), build steps a platform or a cheap block (<see cref="BuildReserve"/>: the
/// plan keeps <see cref="PlatformReserve"/> platforms unless no route fits without them, bridges/climbs switch to blocks
/// at the reserve, descents take platforms); the previously held item comes back when the task ends
/// (<see cref="HeldItemLease"/>). Result: platforms/blocks used, platforms left.</item>
/// <item>Doors: when the follower asks to interact with a door (OpenDoor / CloseDoor steps) it is opened or closed
/// like a right-click (<see cref="DoorActions"/>, vanilla reach), at most every <see cref="DoorRetryTicks"/> ticks.</item>
/// <item>Travel memory (<see cref="TrailLeg"/> over <see cref="TravelMemory"/>, tile goals only): a goal beyond the
/// planning window first follows the trail of tiles the player stood on before, hop by hop (each plan heads for a trail
/// waypoint); a walk that stops making progress, or whose plans keep failing, tries a trail route from where it is
/// instead of failing. A waypoint that can't be planned to drops the trail (normal planning resumes).</item>
/// <item>Torches (<see cref="Torches"/>, move_to's <c>torches</c>): in the dark underground or in a dug tunnel, with no
/// torch within 10 tiles, it stops between steps, places one within reach (<see cref="PlaceTask"/>: real controls,
/// vanilla rules) and replans, so the way is revealed for this and later trips (<see cref="WalkTorch"/> decides when
/// and where). Never in protected areas. Result: <see cref="MoveToResult"/> {torchesPlaced}.</item>
/// </list>
/// As a sub-task: construct it, call <see cref="Tick"/> from the parent's Tick until it returns non-Running, and
/// call <see cref="OnCancel"/> if the parent is cancelled or abandons it. It finishes cleanly on its own
/// (keys released, item restored) when it returns Succeeded/Failed.
/// </summary>
public sealed class MoveToTask : IGameTask<GameCtx>, IUninterruptibleTask, LlmPlayer.Inventory.IFullInventoryPolicy
{
    /// <summary>A top-level move_to digs through blocks: its dug junk never takes the last free slots (ignore_junk).</summary>
    public bool IgnoreJunk => true;
    public bool PauseWhenFull => false;
    string LlmPlayer.Inventory.IFullInventoryPolicy.TaskName => "move_to";

    /// <summary>false (move_to defend: false): auto-defend never pauses this walk to fight (a breakout through a crowd:
    /// in the Goblin Army engine scenario move_to with auto-defend on stalled 20+ s at the door, fighting each goblin).
    /// Quick-heal still works.</summary>
    public bool Defend { get; init; } = true;
    /// <summary>Inside a Celestial Pillar's zone auto-defend never pauses the walk either (<see cref="PillarRules.WalkUninterruptible"/>);
    /// passing fire still shoots.</summary>
    public bool Uninterruptible => PillarRules.WalkUninterruptible(Defend, Main.LocalPlayer is { } lp && CombatKit.InPillarZone(lp));

    /// <summary>move_to passing_fire (default on): with auto-defend on, a hostile auto-defend would shoot at
    /// (<see cref="Reflexes.PassingTarget"/>) is shot at while walking, on plain walking steps only, without slowing the walk
    /// (the use/aim keys are separate from the run keys). Off: the walk never uses a weapon.</summary>
    public bool PassingFire { get; init; }
    private readonly Ballistics _passShots = new();
    private bool _passLastUse;
    private string? _passNote;
    private bool _suspended;

    /// <summary>The parent doesn't tick this walk for a moment (attack dodging, or kiting between legs of its walk): the
    /// path overlay and the play metrics see no path until the next <see cref="Tick"/>, which resumes the same path.</summary>
    public void Suspend()
    {
        if (_suspended) return;
        _suspended = true;
        if (_follower != null) PathOverlayState.Suspend(_follower);
    }

    public const int MaxConsecutiveFailures = 5, MaxLearnedReplans = 15, MaxSandReplans = 200;
    private int _learnedReplans, _sandReplans;
    private const int UnknownReplanTicks = 120, EntityReplanTicks = 60, RetryDelayTicks = 20, DoorRetryTicks = 10;
    private int _doorCooldown;

    private TilePoint _goal;
    private readonly int? _entityId;
    private readonly bool _allowDig, _allowBuild;

    /// <summary>Light the way with torches from the inventory (see the class summary). Off for sub-walks of tasks
    /// that place their own (explore) and for the torch's own placement.</summary>
    public bool Torches { get; init; }

    /// <summary>Torches placed so far.</summary>
    public int TorchesPlaced => _torchPacer.Placed;

    public object? Result
    {
        get
        {
            if (_startPlatforms < 0) return Torches ? new MoveToResult(TorchesPlaced) : null;
            var p = Main.LocalPlayer;
            int platforms = HeldItemLease.PlatformCount(p), blocks = HeldItemLease.BlockCount(p);
            return new MoveToResult(TorchesPlaced, Math.Max(0, _startPlatforms - platforms), Math.Max(0, _startBlocks - blocks),
                platforms, _reserveReleased,
                _allowBuild && (_startPlatforms != platforms || _reserveReleased) ? BuildReserve.Note(platforms, PlatformReserve, _reserveReleased) : null,
                RopeRides > 0 ? RopeRides : null, ShaftFalls > 0 ? ShaftFalls : null, HooksUsed > 0 ? HooksUsed : null,
                Math.Max(0, _startRopes - HeldItemLease.RopeCount(p)),
                _chained + (_follower?.ChainedDrops ?? 0) is > 0 and var ch ? ch : null,
                WebShots > 0 ? WebShots : null);
        }
    }

    /// <summary>Platforms walks keep for later descents (set_reflexes <c>platform_reserve</c>; in memory only).</summary>
    public static int DefaultPlatformReserve = BuildReserve.DefaultPlatforms;

    /// <summary>Platforms this walk keeps unless no route fits without them (<see cref="BuildReserve"/>).</summary>
    public int PlatformReserve { get; init; } = DefaultPlatformReserve;

    /// <summary>Build with nothing but the items this accepts (build_platforms with an item: the walk's bridges along
    /// the row become that item instead of platforms that then "occupy" the row), whether they are platforms or blocks;
    /// null = the usual platforms-then-cheap-blocks pick with the reserve. <see cref="BuildOnlyPlatforms"/> tells the
    /// planner which.</summary>
    public Func<Item, bool>? BuildOnly { get; init; }
    public bool BuildOnlyPlatforms { get; init; }

    /// <summary>Plan as if breath were no limit (<see cref="BreathMath.MaxSteps"/> submerged steps in a row): the
    /// surfacing reflex's walk out of water that can't be swum out of (<see cref="AirEscape"/>), where any way out
    /// beats none.</summary>
    public bool EscapeBreath { get; init; }

    /// <summary>The walk may place blocks right above water/honey (<see cref="Core.Nav.MovementProfile.SealLiquid"/>;
    /// build_platforms seal_liquid). Off: when only blocks are left there, the route fails ("out of platforms").</summary>
    public bool SealLiquid { get; init; }

    /// <summary>Extra rectangles the walk never builds in (build_platforms: the rows above its single row, so a walk's
    /// climb never puts a block where the body runs or clear_above then mines it again).</summary>
    public IReadOnlyList<TileRect>? NoBuildZones { get; init; }

    /// <summary>Node budget of an <see cref="EscapeBreath"/> plan.</summary>
    public const int EscapeMaxNodes = 60000;

    /// <summary>A cap on the platforms this walk may place, shared with the other walks of one call (explore_caves'
    /// max_platforms). At 0 bridges, climbs and descents use blocks only.</summary>
    public PlatformBudget? Budget { get; init; }

    /// <summary>Bridges and climbs use cheap blocks (dirt, stone … dug on the way) before any platform; platforms only
    /// when no route fits with blocks alone (then as usual). explore_caves' walks: platforms are what descents need.</summary>
    public bool PreferBlocks { get; init; }
    private bool _blocksFirstReleased;
    private bool BlocksFirst => PreferBlocks && !_blocksFirstReleased && BuildOnly == null;

    /// <summary>Every walk's build items by use since the game started (explore_caves reports its share).</summary>
    public static BuildTally Builds { get; private set; } = new();
    private int _tallyPlatforms = -1, _tallyBlocks;
    private BuildUse? _buildUse;
    private PathStep? _tallyStep;
    private int _tallyStepFromY;

    private bool _reserveReleased;
    private int _startPlatforms = -1, _startBlocks, _startRopes;
    private int EffectiveReserve => _reserveReleased ? 0 : PlatformReserve;

    private const int LightSettleTicks = 10;
    private readonly WalkTorch _torchPacer = new();
    private readonly HashSet<TilePoint> _badTorchSpots = new();
    private PlaceTask? _torch;
    private TilePoint _torchSpot;
    private bool _dug;

    /// <summary>Keep a goal inside diggable rock and dig to it (PathOptions.DigToGoal) instead of snapping.</summary>
    public bool DigToGoal { get; init; }
    private readonly int _tolerance;
    private readonly HeldItemLease _lease = new();

    private PlanJob? _job;
    private PathFollower? _follower;
    /// <summary>Dig/cut tiles this walk's swings did nothing to (out of the real reach, or tougher than planned):
    /// later plans leave them alone (<see cref="PathOptions.NoWork"/>).</summary>
    private readonly HashSet<TilePoint> _noWork = new();
    private readonly SwingProgress _swings = new();
    public const int MaxNoWorkTiles = 32;
    private bool _partial, _pathCrossesUnknown;
    /// <summary>Where a move planned through unseen tiles got stuck (they were rock in the dark, not air): plans near there
    /// take unseen tiles as rock to dig (<see cref="PathOptions.DigUnknown"/>). Seen in instance 0: in an unlit dug pocket
    /// in the Hallow the walk planned wing flights through an unseen blob of rock, bumped its ceiling 46 times, failed
    /// three move_to ("stuck at Jump (2459,475)") and needed a Recall.</summary>
    private TilePoint? _unknownRockAt;
    public const int UnknownRockRadius = 30;
    private TilePoint? _resolvedGoal;
    private ProgressGuard _progress = new(maxStalls: 3);
    private TrailLeg? _trail;
    private int _progressEpoch;
    /// <summary>The trail part of this walk (none for entity goals: they move).</summary>
    private TrailLeg Trail => _trail ??= new TrailLeg(_entityId == null ? TravelMemory.Current : null);
    private readonly ReplanGuard _repeats = new();
    private readonly RouteCommitment _route = new();
    /// <summary>Moves that failed while followed: later plans avoid them; failing on and on without getting closer ends
    /// the walk with what failed (<see cref="FailedMoves"/>). A task's walks may share one (explore's legs).</summary>
    public FailedMoves Failures { get; init; } = new();
    private FailedMoves _failedMoves => Failures;
    /// <summary>Where the followed plan heads (goal or partial target), and whether the job in flight is a periodic
    /// replan (unseen tiles on the path): its path is only taken when clearly better (<see cref="ReplanPolicy"/>).</summary>
    private TilePoint _planTarget, _goalAtPlan;
    private bool _jobPeriodic;
    /// <summary>The replan in flight was started because a step ahead stopped working (<see cref="PathFollower.AheadInvalid"/>):
    /// its path replaces the current one whatever <see cref="ReplanPolicy"/> says (the old one leads into rock).</summary>
    private bool _jobMustAdopt;
    private int _softReplanWait;
    /// <summary>Ticks between two replans for a step ahead that stopped working, when one finds no way.</summary>
    private const int SoftReplanGapTicks = 20;
    private int _ticksSincePlan, _retryIn, _failures, _stepsAtPlan, _adopted;
    private string? _lastFailure;

    public string Name { get; }
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }

    /// <param name="tolerance">Done when standing within this Chebyshev distance of the goal. 0 = exactly on it
    /// (TileWorker's stand spots, which may sit at the very edge of tool reach).</param>
    public MoveToTask(TilePoint goal, bool allowDig = true, bool allowBuild = true, int tolerance = 1, string name = "move_to")
    {
        _goal = goal;
        _allowDig = allowDig;
        _allowBuild = allowBuild;
        _tolerance = Math.Max(0, tolerance);
        Name = name;
    }

    /// <summary>Follow an entity from <see cref="EntityReader"/> (NPC index or 1000 + item index).</summary>
    public MoveToTask(int entityId, bool allowDig = true, bool allowBuild = true, int tolerance = 1, string name = "move_to")
        : this(default(TilePoint), allowDig, allowBuild, tolerance, name)
    {
        _entityId = entityId;
    }

    public TilePoint Goal => _goal;

    /// <summary>A plan is being made with no path to follow meanwhile (the player holds still).</summary>
    public bool PlanningStill => _follower == null;
    /// <summary>Dig steps / steps of all plans this walk adopted (diagnostics).</summary>
    public int PlannedDigs { get; private set; }
    public int PlannedSteps { get; private set; }

    /// <summary>Why the last plan or path of this walk failed (null: none did).</summary>
    public string? LastFailure => _lastFailure;

    /// <summary>The kind of the step being followed (null: planning, or no path).</summary>
    public MoveKind? CurrentStep => _follower?.Remaining.Select(st => (MoveKind?)st.Kind).FirstOrDefault();

    /// <summary>Build steps (platforms/blocks to place) in the first plan, once it is made; null before.</summary>
    /// <summary>Multiplies the plan's cost per dug tile (<see cref="PathOptions.DigPenalty"/>); 1 = move_to's own.</summary>
    public float DigPenalty { get; init; } = 1f;
    /// <summary>Cells the walk keeps out of (<see cref="PathOptions.NoGo"/>: explore_caves' avoided biomes and lava it
    /// touched); a walk that starts inside leaves by the shortest way. Settable: the caller widens it as it learns more.</summary>
    public CellMask? NoGo { get; set; }

    public int? PlannedBuilds { get; private set; }

    /// <summary>Known solid tiles the first adopted plan digs (null until then), e.g. for explore_caves to put off walks that
    /// tunnel.</summary>
    public int? PlannedDigTiles { get; private set; }

    /// <summary>The first adopted plan's longest run of steps with the head under water/honey (null until then).</summary>
    public int? PlannedDive { get; private set; }

    private IReadOnlySet<TilePoint>? _goalSet;
    private bool _retarget;

    /// <summary>Standing positions that count as arrived as well as the goal (<see cref="PathOptions.GoalSet"/>): the
    /// plan heads for the cheapest one to reach, the goal only steers it. E.g. every stand within talk range of an NPC.</summary>
    public IReadOnlySet<TilePoint>? GoalSet { get => _goalSet; init => _goalSet = value is { Count: > 0 } ? value : null; }

    /// <summary>Move the goal (and goal set) of a tile walk, e.g. after the NPC it is about moved: replans at once while
    /// the current path is followed in the meantime.</summary>
    public void Retarget(TilePoint goal, IReadOnlySet<TilePoint>? goalSet)
    {
        _goal = goal;
        _goalSet = goalSet is { Count: > 0 } ? goalSet : null;
        _retarget = true;
        _ropeScanned = false;
        _ropeScan = null;
        SetRopeWay(null);
    }

    /// <summary><see cref="PathOptions.EndSubmergedOk"/>: a goal-set stand may be under water (item pickup).</summary>
    public bool EndSubmergedOk { get; init; }

    /// <summary>The goal is at rest (a dropped item lying still): a plan that fails "unreachable" ends the walk at once
    /// instead of retrying (<see cref="PlanFailure.IsFinal"/>).</summary>
    public bool UnreachableFinal { get; init; }

    private bool InGoalSet(TilePoint t) => _goalSet != null && _goalSet.Contains(t);

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        PublishPlannedFall();
        if (_suspended)
        {
            _suspended = false;
            if (_follower != null) PathOverlayState.Resume(_follower);
            // Resumed after a dodge or a hold: the water and the breath may have changed meanwhile; re-check at once.
            _breathTicks = BreathWatch.IntervalTicks;
        }
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        var here = NavMath.StandingTile(k, ctx.Grid);
        if (_startPlatforms < 0)
        {
            Failures.NewGoal();
            _startPlatforms = HeldItemLease.PlatformCount(p);
            _startBlocks = HeldItemLease.BlockCount(p);
            _startRopes = HeldItemLease.RopeCount(p);
        }
        TallyBuilds(p);

        if (_entityId is { } id && !UpdateEntityGoal(id, here, out var why)) return Finish(ctx, GameTaskStatus.Failed, why);

        int dist = Chebyshev(here, _goal);
        Progress = $"{dist} tiles remaining" + (_trail?.Active == true ? " (following a known trail)" : "")
            + (_ropeWay is { } rw ? $" (heading for the rope shaft at {rw})" : "")
            + (_follower?.HookPhase is { } hp ? $" ({hp})" : "")
            + (_passNote != null ? $", {_passNote}" : "");
        _passNote = null;
        if ((dist <= _tolerance || InGoalSet(here)) && k.OnGround && _express == null && !RopeRide.Hanging(k, ctx.Grid))
            return Finish(ctx, GameTaskStatus.Succeeded, null);

        if (_express != null) return TickExpress(ctx, k, here);
        if (_shaftFall != null) return TickShaftFall(ctx, k, here);
        if (_torch != null) return TickTorch(ctx, here);
        if (Torches && _follower != null && TryStartTorch(ctx, k, here)) return GameTaskStatus.Running;

        if (_retarget)
        {
            _retarget = false;
            if (_follower != null || _job != null) StartPlan(p, here); // (re)plan to the new goal; keep following meanwhile
        }
        if (_ropeScan != null) return TickRopeScan(ctx, here);
        if (_job != null) { using (Observe.Perf.Measure("move.poll_plan")) return PollPlan(ctx, k, here); }
        if (_follower == null)
        {
            ControlState.Pending = default;
            if (_retryIn > 0)
            {
                _retryIn--;
                return GameTaskStatus.Running;
            }
            using (Observe.Perf.Measure("move.start_plan")) StartPlan(p, here);
            return GameTaskStatus.Running;
        }

        _ticksSincePlan++;
        // Never while on a rope: a plan from mid-rope sees only the unsafe fall (it would fail and drop the follower).
        bool onRope = _follower.Remaining.FirstOrDefault().Kind is MoveKind.RopeDown or MoveKind.Climb or MoveKind.Hook or MoveKind.HookHang;
        if (!onRope && ((_pathCrossesUnknown && _ticksSincePlan >= UnknownReplanTicks)
            || (_entityId != null && _ticksSincePlan >= EntityReplanTicks && _goal != _goalAtPlan)))
        {
            StartPlan(p, here, periodic: true); // keep following the old path until the new one is ready
        }

        // Breath: the path ahead re-counted on the live tiles with the breath left now (BreathWatch). Water that
        // flowed in since the plan (a lake floor mined open) or a dive that runs slow: replan before it drowns.
        if (!onRope && ++_breathTicks >= BreathWatch.IntervalTicks)
        {
            _breathTicks = 0;
            if (BreathShort(p, ctx.Grid, here, _follower.Remaining) is { } bs)
            {
                _lastFailure = bs.Describe();
                BreathReplans++;
                DropFollower();
                ControlState.Pending = default;
                if (++_failures >= MaxConsecutiveFailures) return Finish(ctx, GameTaskStatus.Failed, _lastFailure);
                StartPlan(p, here);
                return GameTaskStatus.Running;
            }
        }

        FollowerOutput o;
        _follower.Hook = HookGear.State(p);
        _follower.CanShootWebs = WebGun.Slot(p) >= 0;
        using (Observe.Perf.Measure("move.follower")) o = _follower.Tick(k, ctx.Grid);
        switch (o.Status)
        {
            case FollowerStatus.Arrived:
                _failures = 0;
                DropFollower();
                _route.OnArrived();
                _failedMoves.Progress(Trail.Distance(here, ProgressGoal));
                Trail.OnArrived(here);
                // A complete plan whose goal was snapped (the requested tile wasn't standable) ends within tolerance
                // of the snapped goal, maybe 2-4 tiles from _goal: that's as close as the body can get, so done.
                // Without this the task replanned the same path forever ("2 tiles remaining").
                if (!_partial && _resolvedGoal is { } rg && (Chebyshev(here, rg) <= _tolerance || InGoalSet(here)) && k.OnGround)
                    return Finish(ctx, GameTaskStatus.Succeeded, null);
                // Any plan (partial or not) that keeps ending no closer to the goal: give up instead of looping.
                SyncProgress();
                if (_progress.RecordArrival(Trail.Distance(here, ProgressGoal)))
                {
                    // A trail the player walked before may lead on from here.
                    if (Trail.TryRescue(here, _goal))
                    {
                        SyncProgress();
                        StartPlan(p, here);
                        ControlState.Pending = default;
                        return GameTaskStatus.Running;
                    }
                    // The route within the platform reserve leads nowhere: try once more with every build item.
                    if (TryReleaseReserve(p, "no progress"))
                    {
                        StartPlan(p, here);
                        ControlState.Pending = default;
                        return GameTaskStatus.Running;
                    }
                    return Finish(ctx, GameTaskStatus.Failed, $"unreachable: no progress toward {_goal}");
                }
                if (_partial || Chebyshev(here, _goal) > _tolerance) StartPlan(p, here);
                ControlState.Pending = default;
                return GameTaskStatus.Running;
            case FollowerStatus.Stuck:
            case FollowerStatus.NeedsReplan:
                bool progressed = _stepsAtPlan - _follower.RemainingSteps > 0;
                bool sandRefill = _follower.SandRefill;
                string what = o.Status == FollowerStatus.Stuck ? "stuck" : "path changed";
                if (_follower.UnreachableWork is { } far)
                {
                    // The plan counted on working a tile from a stand the tool doesn't reach it from.
                    NoteNoWork(far);
                    what = $"{far} out of tool reach";
                }
                _lastFailure = $"{what} at {o.Current?.Kind} {o.Current?.Pos}" + (_follower.RideFailure is { } ride ? $" ({ride})" : "")
                    + (_follower.HookFailure is { } hf ? $" ({hf})" : "");
                var failedMove = FailedMoves.Of(_follower.StepFrom, _follower.Remaining);
                if (_follower.RopeFailure is { } rf)
                {
                    // Hanging on the rope above lava / water / the dark: stay there, the caller decides (a replan from
                    // mid-rope only finds the unsafe fall).
                    _lastFailure = $"rope descent stopped: {rf}";
                    DropFollower();
                    return Finish(ctx, GameTaskStatus.Failed, _lastFailure);
                }
                DropFollower();
                ControlState.Pending = default;
                // A path through unknown tiles that changes because those tiles came into view isn't a failure: the
                // next plan knows more (seen in game: 5 such replans in a row ended move_to at a cave pool). Capped so
                // it can't replan forever.
                bool learned = o.Status == FollowerStatus.NeedsReplan && _pathCrossesUnknown && ++_learnedReplans <= MaxLearnedReplans;
                // Sand beside a dug tunnel fell back in: dig it again (the stack runs out), not a repeat failure. Capped.
                learned |= o.Status == FollowerStatus.NeedsReplan && sandRefill && ++_sandReplans <= MaxSandReplans;
                // Remember the move that failed (the next plans avoid it); failing again and again without getting closer:
                // stop with what failed instead of alternating between routes until the stall watchdog.
                // Stuck on a route through unseen tiles: they are rock (the dark underground), not open air. Once per spot:
                // the next plans dig through them instead of flying into them again.
                bool unknownRock = o.Status == FollowerStatus.Stuck && _pathCrossesUnknown && _allowDig && !EscapeBreath && _unknownRockAt == null;
                if (unknownRock) _unknownRockAt = here;
                learned |= unknownRock;
                if (o.Status == FollowerStatus.Stuck && failedMove is { } fm && _failedMoves.Record(fm.From, fm.Move, _lastFailure, Trail.Distance(here, ProgressGoal)) && !unknownRock)
                    return Finish(ctx, GameTaskStatus.Failed, $"{_lastFailure}: routes keep failing ({_failedMoves.Summary()})");
                if (!progressed && !learned && ++_failures >= MaxConsecutiveFailures) return Finish(ctx, GameTaskStatus.Failed, _lastFailure);
                // The same failure from the same spot over and over (each plan in between walking a step or two, so the
                // count above keeps resetting): give up instead of looping until cancelled.
                if (!learned && _repeats.Record(here, _lastFailure))
                {
                    // Remembered for walks sharing Failures (explore's legs, the surfacing escapes): the next one avoids it.
                    if (failedMove is { } rm) _failedMoves.Record(rm.From, rm.Move, _lastFailure, Trail.Distance(here, ProgressGoal));
                    return Finish(ctx, GameTaskStatus.Failed, _lastFailure + " (repeatedly)");
                }
                // The same move "path changed" twice from here: the next plans avoid it (instance 0: Jump (4167,659) from a
                // 1-deep puddle under a 3-row ceiling hopped back onto the platform it dropped from, repeatedly; walking
                // and stepping up under the ceiling works). Engine 311-crop-4184-real.
                if (o.Status == FollowerStatus.NeedsReplan && !learned && failedMove is { } pm && _repeats.Seen(here, _lastFailure) >= 2
                    && _failedMoves.Record(pm.From, pm.Move, _lastFailure, Trail.Distance(here, ProgressGoal)))
                    return Finish(ctx, GameTaskStatus.Failed, $"{_lastFailure}: routes keep failing ({_failedMoves.Summary()})");
                if (progressed) _failures = 0;
                StartPlan(p, here);
                return GameTaskStatus.Running;
        }

        // A step farther ahead stopped working (tiles came into view): plan again while walking the steps before it.
        if (_follower.AheadInvalid && !onRope && _job == null)
        {
            if (_softReplanWait > 0) _softReplanWait--;
            else
            {
                _softReplanWait = SoftReplanGapTicks;
                StartPlan(p, here, periodic: true, mustAdopt: true);
            }
        }
        var intent = o.Intent;
        if (intent.ShootWeb) intent = ShootWeb(p, intent);
        else if (!HoldToolFor(p, o.Current, intent.ClearWeb)) intent.UseItem = false; // wait for the right item before swinging
        if (SwingsDoNothing(p, o.Current, intent))
        {
            // Swinging at a tile that takes no damage (seen in game: a cactus out of the axe's real reach, swung at
            // until the 20 s stall watchdog): plan again without working that tile.
            var w = o.Current!.Value.WorkTile!.Value;
            NoteNoWork(w);
            _lastFailure = $"swings did nothing to {w}";
            DropFollower();
            ControlState.Pending = default;
            if (++_failures >= MaxConsecutiveFailures) return Finish(ctx, GameTaskStatus.Failed, _lastFailure);
            StartPlan(p, here);
            return GameTaskStatus.Running;
        }
        UseDoor(p, intent, o.Current);
        ControlState.Pending = PassFire(p, intent, o.Current);
        return GameTaskStatus.Running;
    }

    private bool _webShotLastUse;
    /// <summary>Webs shot clear on the way (<see cref="WebGun"/>), for the result.</summary>
    public int WebShots { get; private set; }

    /// <summary>The follower asks for a shot down a column of cobwebs (<see cref="ControlIntent.ShootWeb"/>): hold the
    /// gun or bow (<see cref="WebGun"/>) and fire at the aim tile; a weapon without autoReuse gets the button released
    /// for a tick between shots. No shot with a critter near the line (or no weapon any more).</summary>
    private ControlIntent ShootWeb(Player p, ControlIntent intent)
    {
        int slot = WebGun.Slot(p);
        if (slot < 0 || intent.CursorTile is not { } aim || WebGun.CritterOnLine(p, aim))
        {
            _webShotLastUse = false;
            return intent with { UseItem = false, ShootWeb = false, CursorTile = null };
        }
        if (!_lease.HoldNow(p, slot) || p.selectedItem != slot)
        {
            _webShotLastUse = false;
            return intent with { UseItem = false };
        }
        bool ready = p.itemAnimation == 0 && p.itemTime == 0;
        if (_webShotLastUse && ready && !p.HeldItem.autoReuse)
        {
            _webShotLastUse = false;
            return intent with { UseItem = false };
        }
        if (ready)
        {
            _follower?.WebShotFired(aim);
            WebShots++;
        }
        _webShotLastUse = true;
        return intent;
    }

    /// <summary>Passing fire (<see cref="PassingFire"/>): aim and shoot at auto-defend's target on a plain walking step.</summary>
    private ControlIntent PassFire(Player p, ControlIntent intent, PathStep? step)
    {
        if (!PassingFire) return intent;
        if (intent.UseItem || intent.CursorTile != null || intent.Interact != null || intent.Hook) return intent;
        // Climbing a rope leaves the hand free too (vanilla lets you use items on a rope): a Black Recluse or a Skeleton
        // Archer on the way down a shaft is shot at (instance 0 died on a rope descent to both, never firing back).
        if (step is { } st && st.Kind is not (MoveKind.Walk or MoveKind.Jump or MoveKind.StepUp or MoveKind.Fall
                or MoveKind.DropThrough or MoveKind.Swim or MoveKind.Climb)) return intent;
        if (Reflexes.PassingTarget(p) is not { } t)
        {
            _passLastUse = false;
            return intent;
        }
        CombatKit.ObserveOwnShots(p, _passShots);
        bool held = _lease.HoldNow(p, t.W.Slot);
        _passNote = $"firing at {t.Npc.GivenOrTypeName} on the way" + (held ? "" : " (switching weapon)");
        return CombatKit.Aim(intent, p, t.W, t.Npc, fire: held, ref _passLastUse, ballistics: _passShots);
    }

    /// <summary>Open (or, on a CloseDoor step, close) the door the follower asks for.</summary>
    private void UseDoor(Player p, ControlIntent intent, PathStep? step)
    {
        if (_doorCooldown > 0) _doorCooldown--;
        if (intent.Interact is not { } door || _doorCooldown > 0) return;
        bool done = step?.Kind == MoveKind.CloseDoor ? DoorActions.TryClose(p, door.X, door.Y) : DoorActions.TryOpen(p, door.X, door.Y);
        if (!done && DoorActions.InReach(p, door.X, door.Y)) _doorCooldown = DoorRetryTicks;
    }

    public void OnCancel(GameCtx ctx) => Cleanup(ctx);

    // ---- torches ----------------------------------------------------------------------------------------------

    /// <summary>Dark and due: drop the path, place a torch, then replan from where the player stands.</summary>
    private bool TryStartTorch(GameCtx ctx, PlayerKinematics k, TilePoint here)
    {
        var step = _follower!.Remaining.Select(s => (PathStep?)s).FirstOrDefault();
        if (step?.Kind == MoveKind.Dig) _dug = true;
        // Dropping down a known shaft (through the platforms left in it): no torch stops, the column is on the map and
        // every torch pause drops the path and lands the body on the next platform.
        if (step?.Kind is MoveKind.DropThrough or MoveKind.Fall && _keptColumns is { Count: > 0 } kept
            && kept.Any(r => r.Contains(here.X, here.Y) || r.Contains(here.X + 1, here.Y))) return false;
        if (!_torchPacer.Due()) return false;
        var p = ctx.Player;
        int slot = ExploreTask.TorchSlot(p);
        var sense = new WalkTorchSense(slot >= 0, k.OnGround, p.wet, step?.Kind, here.Y > Main.worldSurface, _dug,
            ExploreTask.BodyBrightness(here), ExploreTask.NearestTorch(here, TorchPlanner.SpacingTiles),
            Safety.Protection.IsProtectedArea(here.X, here.Y));
        if (WalkTorch.Blocker(sense) != null) return false;
        var reach = new ReachSpec(Player.tileRangeX, Player.tileRangeY, p.inventory[slot].tileBoost);
        if (WalkTorch.Spot(ctx.Grid, TorchCellAt, here, reach, _follower.Remaining) is not { } spot) return false;
        _job?.Cancel();
        _job = null;
        DropFollower();
        ControlState.Pending = default;
        _torch = new PlaceTask(p, slot, spot);
        _torchSpot = spot;
        Progress = "placing a torch";
        return true;
    }

    private GameTaskStatus TickTorch(GameCtx ctx, TilePoint here)
    {
        var st = _torch!.Tick(ctx);
        if (st == GameTaskStatus.Running)
        {
            Progress = "placing a torch";
            return GameTaskStatus.Running;
        }
        _torch = null;
        ControlState.Pending = default;
        if (st == GameTaskStatus.Succeeded) _torchPacer.OnPlaced();
        else
        {
            _badTorchSpots.Add(_torchSpot);
            _torchPacer.OnFailed();
        }
        // Let the new light spread, then plan again from here (the follower was dropped: it can't resume mid-step).
        _retryIn = LightSettleTicks;
        return GameTaskStatus.Running;
    }

    /// <summary>Vanilla torch rules the planner can't see: empty (or cuttable plants), dry, a wall behind; never a
    /// protected tile or a spot the game already refused.</summary>
    private TorchCell TorchCellAt(TilePoint t)
    {
        if (!WorldGen.InWorld(t.X, t.Y, 2) || _badTorchSpots.Contains(t) || Safety.Protection.IsProtected(t.X, t.Y))
            return new TorchCell(false, false);
        var tile = Main.tile[t.X, t.Y];
        bool free = (!tile.HasTile || Main.tileCut[tile.TileType]) && tile.LiquidAmount == 0;
        return new TorchCell(free, tile.WallType != WallID.None);
    }

    private GameTaskStatus PollPlan(GameCtx ctx, PlayerKinematics k, TilePoint here)
    {
        if (_follower == null) ControlState.Pending = default; // hold still while planning
        var job = _job!;
        bool planned;
        using (Observe.Perf.Measure("move.plan_step")) planned = job.Step(ctx.Grid);
        if (!planned)
        {
            if (_follower != null) FollowWhilePlanning(ctx, k);
            return GameTaskStatus.Running;
        }
        _job = null;
        var r = job.Result!;
        bool periodic = _jobPeriodic && _follower != null;
        if (!r.Success && periodic)
        {
            // The path being followed still works (else the follower says so): keep it.
            _ticksSincePlan = 0;
            FollowWhilePlanning(ctx, k);
            return GameTaskStatus.Running;
        }
        // An entity walk's replan (the goal moved): the same way extended, or clearly better (ReplanPolicy.AdoptMovedGoal).
        if (periodic && !_jobMustAdopt && (_entityId != null
                ? !ReplanPolicy.AdoptMovedGoal(ctx.Grid, here, _follower!.Remaining.ToList(), r.Steps, _goal)
                : !ReplanPolicy.Adopt(ctx.Grid, here, _follower!.Remaining, _planTarget, _partial, r.Steps, job.PlannedGoal,
                    job.IsPartial || job.RequestedGoal != _goal)))
        {
            _ticksSincePlan = 0;
            FollowWhilePlanning(ctx, k);
            return GameTaskStatus.Running;
        }
        if (!r.Success)
        {
            _lastFailure = r.FailureReason;
            DropFollower();
            ControlState.Pending = default;
            // A fixed goal inside rock won't improve by retrying; other failures may (tiles revealed, player moved,
            // a moving target).
            bool deterministic = PlanFailure.IsFinal(r.FailureReason, _entityId != null, UnreachableFinal);
            // No route within the platform reserve: replan at once with every build item (not counted as a failure).
            if (TryReleaseReserve(ctx.Player, r.FailureReason))
            {
                _retryIn = 0;
                return GameTaskStatus.Running;
            }
            // A plan to a rope shaft's stand failed: plan to the goal itself at once (not counted).
            if (_ropeWay != null && job.RequestedGoal == _ropeWay.Value)
            {
                SetRopeWay(null);
                _retryIn = 0;
                return GameTaskStatus.Running;
            }
            // A plan to a trail waypoint failed: plan normally at once (not counted).
            if (Trail.OnPlanFailed())
            {
                _retryIn = 0;
                return GameTaskStatus.Running;
            }
            // The walk out of water has no time for retries: the reflex digs up or swims instead.
            if (deterministic || EscapeBreath || ++_failures >= MaxConsecutiveFailures)
            {
                if (!deterministic && Trail.TryRescue(here, _goal))
                {
                    _failures = 0;
                    _retryIn = 0;
                    return GameTaskStatus.Running;
                }
                return Finish(ctx, GameTaskStatus.Failed, r.FailureReason);
            }
            _retryIn = RetryDelayTicks;
            return GameTaskStatus.Running;
        }
        if (BreathShort(ctx.Player, ctx.Grid, Pathfinder.NormalizeStart(ctx.Grid, job.Start), r.Steps) is { } wet)
        {
            // Planned on tiles copied a few ticks ago: on the live ones it already stays under too long (water still
            // flowing in). Not taken; a periodic replan keeps the current path, any other counts as a failed plan.
            _lastFailure = wet.Describe();
            BreathReplans++;
            if (periodic)
            {
                _ticksSincePlan = 0;
                FollowWhilePlanning(ctx, k);
                return GameTaskStatus.Running;
            }
            DropFollower();
            ControlState.Pending = default;
            if (++_failures >= MaxConsecutiveFailures) return Finish(ctx, GameTaskStatus.Failed, _lastFailure);
            _retryIn = RetryDelayTicks;
            return GameTaskStatus.Running;
        }
        PlannedBuilds ??= r.Steps.Count(st => st.Kind is MoveKind.BuildPlatform or MoveKind.BuildDown);
        PlannedDive ??= r.MaxSubmergedRun;
        // Known rock only: a plan through unseen tiles (the DigUnknown fallback) "digs" every one of them, most of them air.
        PlannedDigTiles ??= r.Steps.Where(st => st.Kind == MoveKind.Dig && st.WorkTile != null).Select(st => st.WorkTile!.Value).Distinct()
            .Count(w => ctx.Grid.Get(w).Kind != TileKind.Unknown);
        PlannedDigs += r.Steps.Count(st => st.Kind == MoveKind.Dig);
        PlannedSteps += r.Steps.Count;
        _partial = job.IsPartial || job.RequestedGoal != _goal; // a trail waypoint is an intermediate target too
        _planTarget = job.PlannedGoal;
        _resolvedGoal = r.ResolvedGoal;
        _route.OnPlanned(job.PlannedGoal, job.IsPartial);
        // The search started from the normalized start (FindPath): the follower's first "previous position" must match.
        _hooksDone += _follower?.HookThrows ?? 0;
        _chained += _follower?.ChainedDrops ?? 0;
        _follower = new PathFollower(r.Steps, start: Pathfinder.NormalizeStart(ctx.Grid, job.Start), physics: ProfileBuilder.Physics(ctx.Player),
            canSwim: ProfileBuilder.CanSwim(ctx.Player), waterWalk: job.Profile.WaterWalk, lavaWalk: job.Profile.LavaWalk,
            digReach: ToolReach.Of(ctx.Player, HeldItemLease.BestPickaxe(ctx.Player)),
            cutReach: ToolReach.Of(ctx.Player, ChopTreeTask.BestAxe(ctx.Player)),
            ropeReach: ToolReach.Of(ctx.Player, HeldItemLease.RopeSlot(ctx.Player)), hook: job.Profile.Hook)
        {
            SafeFall = job.Profile.NoFallDamage ? null : job.Profile.SafeFallTiles,
            RopeItems = job.Options.AllowBuild ? job.Profile.RopeCount : 0,
            SoftInvalidation = true,
        };
        _softReplanWait = 0;
        _swings.Reset();
        _stepsAtPlan = _follower.RemainingSteps;
        _pathCrossesUnknown = CrossesUnknown(ctx.Grid, r.Steps);
        _ticksSincePlan = 0;
        PathOverlayState.Set(_follower, newWalk: _adopted++ == 0);
        return GameTaskStatus.Running;
    }

    /// <summary>A periodic replan is in flight: keep following the current path in the meantime.</summary>
    private void FollowWhilePlanning(GameCtx ctx, PlayerKinematics k)
    {
        // The breath re-check runs here too (a periodic replan can take a few ticks): water ahead drops the old path
        // and the plan in flight; the next tick plans afresh from here.
        if (++_breathTicks >= BreathWatch.IntervalTicks)
        {
            _breathTicks = 0;
            var here = NavMath.StandingTile(k, ctx.Grid);
            if (_follower!.Remaining.FirstOrDefault().Kind is not (MoveKind.RopeDown or MoveKind.Climb or MoveKind.Hook or MoveKind.HookHang)
                && BreathShort(ctx.Player, ctx.Grid, here, _follower.Remaining) is { } bs)
            {
                _lastFailure = bs.Describe();
                BreathReplans++;
                _failures++;
                _job?.Cancel();
                _job = null;
                DropFollower();
                ControlState.Pending = default;
                _retryIn = 0;
                return;
            }
        }
        FollowerOutput o;
        _follower!.Hook = HookGear.State(ctx.Player);
        _follower.CanShootWebs = WebGun.Slot(ctx.Player) >= 0;
        using (Observe.Perf.Measure("move.follower")) o = _follower!.Tick(k, ctx.Grid);
        if (o.Status != FollowerStatus.Running)
        {
            ControlState.Pending = default;
            return;
        }
        var intent = o.Intent;
        if (intent.ShootWeb) intent = ShootWeb(ctx.Player, intent);
        else if (!HoldToolFor(ctx.Player, o.Current, intent.ClearWeb)) intent.UseItem = false;
        UseDoor(ctx.Player, intent, o.Current);
        ControlState.Pending = PassFire(ctx.Player, intent, o.Current);
    }

    private void StartPlan(Player p, TilePoint here, bool periodic = false, bool mustAdopt = false)
    {
        if (TryExpress(p, here)) return;
        if (TryShaftFall(p, here)) return;
        // At (or next to) the rope shaft's stand and the ride didn't start from here: plan to the goal itself.
        if (_ropeWay is { } way && Chebyshev(here, way) <= 2) SetRopeWay(null);
        if (!periodic && _follower == null && TryColumnWay(p, here)) return;
        if (!periodic && _follower == null && TryStartRopeScan(p, here)) return;
        _job?.Cancel();
        _goalAtPlan = _goal;
        _jobPeriodic = periodic;
        _jobMustAdopt = periodic && mustAdopt;
        var profile = ProfileBuilder.From(p, _allowDig, _allowBuild, EffectiveReserve,
            BuildOnly != null ? (OnlyCount(p), BuildOnlyPlatforms) : null);
        if (EscapeBreath) profile = profile with { MaxSubmergedSteps = BreathMath.MaxSteps };
        // Never a block right on a water/honey surface unless asked (or getting out of the water: survival first).
        if (SealLiquid || EscapeBreath) profile = profile with { SealLiquid = true };
        if (_allowBuild && BuildOnly == null && (Budget != null || BlocksFirst))
        {
            // Platforms the plan may place: none while blocks go first, at most what the call's budget has left.
            int plat = Math.Min(profile.BuildPlatformCount, profile.BuildItemCount);
            int capped = BlocksFirst ? 0 : Budget?.Cap(plat) ?? plat;
            profile = profile with { BuildItemCount = profile.BuildItemCount - (plat - capped), BuildPlatformCount = capped };
        }
        // Far goals hop along the travel memory's trail while there is one (Core TrailLeg decides); a known rope shaft
        // worth riding (RopeShaftScan) is walked to first.
        var target = Trail.PlanGoal(here, _ropeWay ?? _goal);
        bool onTrail = Trail.Target != null;
        // Replans stick to the current partial target unless a clearly better one appears (no ping-pong between two).
        var hint = _route.BeforePlan(here, target);
        var options = onTrail
            ? new PathOptions(_allowDig, _allowBuild, GoalTolerance: TrailTravel.ReachedRadius)
            : _ropeWay is { } stand && target == stand
            ? new PathOptions(_allowDig, _allowBuild, GoalTolerance: 0) // the express starts from that exact stand
            : new PathOptions(_allowDig, _allowBuild, GoalTolerance: _tolerance, DigToGoal: DigToGoal && _allowDig, GoalSet: _goalSet,
                EndSubmergedOk: EndSubmergedOk && _goalSet != null,
                // The walk out of water: unseen tiles are rock to dig (likely: a pit's walls), never open water or air to
                // sink through toward a stand below (seen in a test: the route swam down through the unseen floor).
                DigUnknown: (EscapeBreath || NearUnknownRock(here)) && _allowDig,
                // Out of a deep pit the search holds many states per water cell (breath run, water-jump rise): a wide
                // flooded pit under a ceiling needed more than the usual 20000 nodes (engine test, dark walls unseen).
                MaxNodes: EscapeBreath ? EscapeMaxNodes : 20000);
        // Tiles a swing was seen to do nothing to: the plan finds another way (a copy: the search runs off the main thread).
        if (_noWork.Count > 0) options = options with { NoWork = new HashSet<TilePoint>(_noWork) };
        if (DigPenalty > 1f) options = options with { DigPenalty = DigPenalty };
        if (NoGo != null) options = options with { NoGo = NoGo };
        // Moves that failed while followed: dearer, or left out (a fresh copy each plan).
        options = options with { AvoidMoves = _failedMoves.Penalties(), AvoidStands = _failedMoves.StandPenalties(), AllowHook = AllowHook && !_failedMoves.HooksOff,
            AvoidLatches = _failedMoves.BadLatches() };
        // Nothing is built inside a hellevator column (the ones dig_column made, and an open column under the stand).
        if (_allowBuild && !EscapeBreath)
        {
            var keep = new List<TileRect>(ShaftColumns.All);
            if (NoBuildZones != null) keep.AddRange(NoBuildZones);
            if (_goal.Y - here.Y >= ShaftFall.MinGoalRows && ShaftFall.OpenColumn(new GameTileGrid(p), here) is { } col) keep.Add(col);
            _keptColumns = keep;
            if (keep.Count > 0) options = options with { NoBuild = keep };
        }
        // Hanging on the hook (a hook move that latched somewhere else than planned): the plan goes on from the hang.
        if (HookGear.State(p).Tile is { } latched)
            options = options with { StartHook = latched, StartLeftPx = p.position.X, StartTopPx = p.position.Y };
        _job = new PlanJob(here, target, profile, options, hint);
    }

    // ---- a known hellevator column that the goal lies down: walk to its edge first, then fall it ---------------------

    private bool _columnWayTried;
    private List<TileRect>? _keptColumns;

    /// <summary>The goal is far down a known open column (one dig_column made, or open on the map at the goal's x) and
    /// the stand is not at its edge (a side tunnel that meets it, a cave it crosses): walk to the stand right beside the
    /// column on this level first; from there the shaft fall starts (<see cref="TryShaftFall"/>). Without this the plan
    /// went looking for a way down window by window (seen in the engine: 90-130 s wandering instead of a 20 s fall).</summary>
    private bool TryColumnWay(Player p, TilePoint here)
    {
        if (_columnWayTried || _entityId != null || EscapeBreath || _goalSet != null || _ropeWay != null) return false;
        if (_goal.Y - here.Y < ShaftFall.MinGoalRows || Math.Abs(_goal.X - here.X) > 60) return false;
        _columnWayTried = true;
        var grid = new GameTileGrid(p);
        TileRect? col = null;
        foreach (var r in ShaftColumns.All)
            if (_goal.X >= r.X0 - 1 && _goal.X <= r.X1 + 1 && r.Y0 <= here.Y && r.Y1 >= here.Y + ShaftFall.MinGoalRows) col = r;
        col ??= ShaftFall.OpenColumn(grid, new TilePoint(_goal.X, here.Y));
        if (col is not { } c || (here.X >= c.X0 - ShaftFall.MaxAside && here.X <= c.X0 + ShaftFall.MaxAside)) return false;
        bool right = here.X > c.X0;
        for (int d = 0; d <= 4; d++)
            foreach (int dy in d == 0 ? new[] { 0 } : new[] { -d, d })
                foreach (int x in right ? new[] { c.X1 + 1, c.X1 + 2 } : new[] { c.X0 - 2, c.X0 - 3 })
                {
                    var stand = new TilePoint(x, here.Y + dy);
                    if (!Pathfinder.CanStand(grid, stand)) continue;
                    // Only when the fall really starts from there (a rope to ride from the top is the planner's way).
                    if (ShaftFall.Pick(grid, stand, _goal, ProfileBuilder.From(p).SafeFallTiles) == null) return false;
                    SetRopeWay(stand);
                    LlmPlayerMod.Log($"[move] column: walking to {stand} beside the column x={c.X0}..{c.X1} to fall it toward {_goal}");
                    return false; // the plan below goes there
                }
        return false;
    }

    // ---- long trips: walk to a known rope shaft and ride it (RopeShaftScan) ------------------------------------------

    private RopeShaftScan? _ropeScan;
    private bool _ropeScanned;
    /// <summary>Rope shaft rides this walk headed for already (column, exit): never chosen twice.</summary>
    private readonly HashSet<(int Col, TilePoint Exit)> _waysTaken = new();
    private TilePoint? _ropeWay;

    /// <summary>The rope shaft stand this walk heads for first (null: none).</summary>
    public TilePoint? RopeWaypoint => _ropeWay;

    /// <summary>What progress is measured against: the rope shaft's stand while heading there (the walk along the
    /// surface to it gets no closer to a goal far below), else the goal.</summary>
    private TilePoint ProgressGoal => _ropeWay ?? _goal;

    private void SetRopeWay(TilePoint? way)
    {
        if (_ropeWay == way) return;
        _ropeWay = way;
        // The progress measure changes meaning (ProgressGoal): fresh guards, as for a new goal.
        _progress = new ProgressGuard(maxStalls: 3);
        _failedMoves.NewGoal();
    }

    /// <summary>Once per walk (and after each express ride), for a far tile goal: scan the known map for a rope shaft
    /// to ride (<see cref="RopeShaftScan"/>; holds still meanwhile, a few ticks).</summary>
    private bool TryStartRopeScan(Player p, TilePoint here)
    {
        if (_ropeScanned || _entityId != null || EscapeBreath || _goalSet != null || _ropeWay != null) return false;
        _ropeScanned = true;
        if (!RopeShaftScan.Wanted(here, _goal)) return false;
        _job?.Cancel();
        _job = null;
        long now = Main.GameUpdateCount;
        _ropeScan = new RopeShaftScan(here, _goal, ProfileBuilder.From(p).SafeFallTiles)
        {
            Ropes = _allowBuild ? ProfileBuilder.From(p).RopeCount : 0,
            // A rope shaft is walked to once per walk; rides that failed lately (this walk's or an earlier move_to's)
            // are not chosen again (seen in play: the same ride chosen nine times in eleven minutes).
            Skip = (col, exit) => _waysTaken.Contains((col, exit)) || RopeRideMemory.Current.RecentlyFailed(col, exit, now),
        };
        Progress = "looking for a known rope shaft toward the goal";
        return true;
    }

    private GameTaskStatus TickRopeScan(GameCtx ctx, TilePoint here)
    {
        ControlState.Pending = default;
        bool done;
        using (Observe.Perf.Measure("move.rope_scan")) done = _ropeScan!.Step(ctx.Grid);
        if (!done) return GameTaskStatus.Running;
        var best = _ropeScan.Best;
        _ropeScan = null;
        if (best != null)
        {
            _waysTaken.Add((best.Ride.Col, best.Ride.Exit));
            SetRopeWay(best.Stand);
            LlmPlayerMod.Log($"[move] rope shaft: walking to {best.Stand} to ride column {best.Ride.Col} to {best.Ride.Exit} ({best.Ride.Rows} rows) toward {_goal}");
        }
        StartPlan(ctx.Player, here);
        return GameTaskStatus.Running;
    }

    // ---- breath --------------------------------------------------------------------------------------------------

    private int _breathTicks;

    /// <summary>Paths dropped or refused because they would keep the head under too long on the live tiles.</summary>
    public int BreathReplans { get; private set; }

    /// <summary>Where <paramref name="steps"/> from <paramref name="here"/> would outlast the breath (<see cref="BreathWatch"/>),
    /// or null. Never for the surfacing reflex's walk out (<see cref="EscapeBreath"/>: any way out beats none).</summary>
    private BreathShortfall? BreathShort(Player p, ITileGrid grid, TilePoint here, IEnumerable<PathStep> steps)
    {
        if (EscapeBreath) return null;
        using var _ = Observe.Perf.Measure("move.breath_watch");
        return BreathWatch.Check(grid, here, steps, BreathMath.MaxSubmergedSteps(p.breathMax, p.breathCDMax),
            BreathMath.UsedSteps(p.breath, p.breathMax, p.breathCDMax), Reflexes.CanBreatheInLiquid(p));
    }

    // ---- main-shaft express: a long rope ride in one go (RopeExpress) -------------------------------------------

    private RopeRide? _express;
    private TilePoint _expressFrom;
    private readonly HashSet<TilePoint> _expressTried = new();

    /// <summary>Rope rides taken by this walk (the shaft express), for the result.</summary>
    public int RopeRides { get; private set; }

    /// <summary>May plan grappling-hook moves (an equipped single hook: pulls up ledges, across gaps, up shafts).</summary>
    public bool AllowHook { get; init; } = true;
    /// <summary>Hooks thrown by this walk's hook moves.</summary>
    public int HooksUsed => _hooksDone + (_follower?.HookThrows ?? 0);
    private int _hooksDone, _chained;

    /// <summary>Not following anything: the goal is far above / below and a rope here leads much closer to it (a main
    /// shaft): ride it in one go instead of planning window by window (<see cref="RopeExpress"/>). Once per stand.</summary>
    private bool TryExpress(Player p, TilePoint here)
    {
        if (_follower != null || _express != null || _entityId != null || p.velocity.Y != 0f) return false;
        if (Math.Abs(_goal.Y - here.Y) < RopeExpress.MinGoalRows || !_expressTried.Add(here)) return false;
        var grid = new GameTileGrid(p);
        if (RopeExpress.Pick(grid, here, _goal, ProfileBuilder.From(p).SafeFallTiles, _allowBuild ? ProfileBuilder.From(p).RopeCount : 0) is not { } r) return false;
        if (_failedMoves.Penalties() is { } failed && failed.ContainsKey((here, r.Exit))) return false; // that ride failed before
        if (RopeRideMemory.Current.RecentlyFailed(r.Col, r.Exit, Main.GameUpdateCount)) return false; // an earlier move_to's
        _job?.Cancel();
        _job = null;
        var profile = ProfileBuilder.From(p);
        _express = new RopeRide(r.Col, r.Hang, r.HangFeet, r.Exit)
        {
            SafeFall = profile.NoFallDamage ? null : profile.SafeFallTiles,
            // Gaps in an old rope are filled on the way (RopeExpress.Pick counted on it with the same rope).
            RopeItems = _allowBuild ? profile.RopeCount : 0,
            RopeReach = ToolReach.Of(p, HeldItemLease.RopeSlot(p)) ?? LlmPlayer.Core.Gather.ReachSpec.Vanilla(0),
        };
        SetRopeWay(null);
        _expressFrom = here;
        RopeRides++;
        Progress = $"riding the rope in column {r.Col} to {r.Exit} ({r.Rows} rows)";
        return true;
    }

    private GameTaskStatus TickExpress(GameCtx ctx, PlayerKinematics k, TilePoint here)
    {
        var intent = default(ControlIntent);
        var st = _express!.Tick(k, ctx.Grid, ref intent);
        if (st == RideStatus.Running)
        {
            Progress = $"{_express.Phase} to {_express.Exit} ({Math.Abs(_express.Exit.Y - here.Y)} rows left)";
            if (_express.WantsRope && !HoldToolFor(ctx.Player, null)) intent.UseItem = false; // a gap in the rope: hang rope into it
            ControlState.Pending = intent;
            return GameTaskStatus.Running;
        }
        if (st == RideStatus.Failed)
        {
            _lastFailure = $"rope ride: {_express.Failure}";
            RopeRideMemory.Current.Failed(_express.Column, _express.Exit, Main.GameUpdateCount);
            // Remembered like a stuck path step: later plans of this walk avoid that ride (RouteKeeper).
            if (_failedMoves.Record(_expressFrom, new PathStep(_express.Exit, MoveKind.Climb), _lastFailure, Trail.Distance(here, ProgressGoal)))
            {
                _express = null;
                return Finish(ctx, GameTaskStatus.Failed, $"{_lastFailure}: routes keep failing ({_failedMoves.Summary()})");
            }
        }
        _express = null;
        _ropeScanned = false; // another shaft may lead on from here
        ControlState.Pending = default;
        StartPlan(ctx.Player, here); // plan on from wherever it ended (hanging: the planner can ride on)
        return GameTaskStatus.Running;
    }

    // ---- hellevator fall: straight down an open column, caught by the rope at its bottom (ShaftFall) --------------

    private ShaftFallPlan? _shaftFallPlan;
    private ShaftFallPlan? _shaftFall
    {
        get => _shaftFallPlan;
        set { _shaftFallPlan = value; ActiveShaftFall = value; }
    }

    /// <summary>The shaft fall under way (any walk): the grapple rescue leaves such a fall alone while the body is above
    /// the rope that will catch it (it hooked the shaft walls on the way down and the rope was missed).</summary>
    public static ShaftFallPlan? ActiveShaftFall { get; private set; }
    private int _shaftFallFrom;

    // ---- the planned fall (PlannedFall): what the fall rescues leave alone --------------------------------------

    private static PlannedFall? _plannedFall;
    private static uint _plannedFallTick;

    /// <summary>The fall this walk takes on purpose right now (the follower's step, or the shaft fall), refreshed every
    /// tick the walk runs: the grapple rescue and the rope catch stand down while the body stays on it
    /// (<see cref="PlannedFall.Covers"/>). Null when no walk ticked in the last 2 ticks (paused, ended).</summary>
    public static PlannedFall? ActivePlannedFall => Main.GameUpdateCount <= _plannedFallTick + 2 ? _plannedFall : null;

    private void PublishPlannedFall()
    {
        _plannedFall = _shaftFall is { } sf ? PlannedFall.Shaft(sf, _shaftFallFrom) : _follower?.PlannedFall;
        _plannedFallTick = (uint)Main.GameUpdateCount;
    }
    private int _shaftFallTicks, _caughtTicks;
    private bool _shaftFallen;
    private readonly HashSet<TilePoint> _shaftFallTried = new();

    /// <summary>Shaft falls taken by this walk.</summary>
    public int ShaftFalls { get; private set; }

    /// <summary>Standing over (or beside) a known open column far down to the goal with a rope near its bottom (or water):
    /// step in and fall, holding Up as the grab row passes that rope (<see cref="ShaftFall"/>). Once per stand.</summary>
    private bool TryShaftFall(Player p, TilePoint here)
    {
        if (_follower != null || _shaftFall != null || _entityId != null || p.velocity.Y != 0f) return false;
        if (_goal.Y - here.Y < ShaftFall.MinGoalRows || !_shaftFallTried.Add(here)) return false;
        // Hanging on a rope (caught on it, a ride that stopped): the plan rides it. Seen in the engine: caught on the
        // shaft's rope at its top, the fall was picked again from the hang, over and over ("stuck: no progress").
        if (RopeRide.Hanging(NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height), new GameTileGrid(p))) return false;
        // Hanging on a latched hook (a rescue's, a hook move's): the plan starts from the hook hang; a "fall" from it never
        // starts (seen in the engine: the body hung on its hook while the shaft fall waited to fall, 20 s, "stuck").
        if (HookGear.State(p) is { Latched: true } or { Flying: true }) return false;
        var profile = ProfileBuilder.From(p);
        if (profile.NoFallDamage) return false; // the planner falls freely then
        if (ShaftFall.Pick(new GameTileGrid(p), here, _goal, profile.SafeFallTiles, out string why) is not { } f)
        {
            if (why != "" && _shaftFallTried.Count == 1) RecentEvents.Add($"move_to: no shaft fall from {here}: {why}");
            if (why != "") LlmPlayerMod.Log($"[move] no shaft fall from {here} toward {_goal}: {why}");
            return false;
        }
        _job?.Cancel();
        _job = null;
        _shaftFall = f;
        _shaftFallFrom = here.Y;
        _shaftFallTicks = 0;
        _shaftFallen = false;
        _caughtTicks = 0;
        ShaftFalls++;
        Progress = $"falling down the shaft in column {f.Col} ({f.Rows} rows) to catch the rope at {f.RopeCol},{f.RopeTop}..{f.RopeBottom}";
        return true;
    }

    private GameTaskStatus TickShaftFall(GameCtx ctx, PlayerKinematics k, TilePoint here)
    {
        var f = _shaftFall!;
        var p = ctx.Player;
        bool falling = p.velocity.Y != 0f;
        if (falling) _shaftFallen = true;
        int grabRow = RopeClimb.GrabRow(k);
        // Caught = hanging still on the catching rope for a few ticks (Up held until then): ending on the first tick the
        // centre crossed a rope cell let the body fall on before vanilla had caught it (fallStart not reset: died).
        // The catching rope may go on above the rows the plan saw (it starts above the hole's mouth): the same rope.
        // Seen in the engine: caught 2 rows above the planned top, the fall slid down (Down) and climbed back (Up) for good.
        int catchTop = f.RopeTop;
        while (catchTop > f.RopeTop - 4096 && ctx.Grid.Get(f.RopeCol, catchTop - 1).Rope) catchTop--;
        bool onCatch = _shaftFallen && RopeRide.OnRope(k, ctx.Grid, f.RopeCol) && grabRow >= catchTop - 1 && grabRow <= f.RopeBottom;
        _caughtTicks = onCatch && p.velocity.Y == 0f ? _caughtTicks + 1 : 0;
        bool caught = _caughtTicks >= 5;
        if (_shaftFallen && !onCatch && p.velocity.Y == 0f && RopeRide.Hanging(k, ctx.Grid) && ++_shaftFallTicks < 60 * 60) { ControlState.Pending = new ControlIntent { Down = true }; return GameTaskStatus.Running; } // a higher rope: slide on
        bool landed = _shaftFallen && !falling && !onCatch;
        // Hooked on the way (a rescue throw latched): the fall is over; plan on from the hook hang.
        bool hooked = HookGear.State(p).Latched;
        if (caught || landed || hooked || ++_shaftFallTicks > 60 * 60)
        {
            _shaftFall = null;
            ControlState.Pending = default;
            StartPlan(p, here); // ride the rope down / walk on from where it ended
            return GameTaskStatus.Running;
        }
        var intent = default(ControlIntent);
        // Steer the hitbox so its centre is over the rope's column (left column: hug the left; right column: the right).
        float target = f.RopeCol == f.Col ? f.Col + 0.1f : f.Col + 0.65f;
        // A speed toward the target, braking near it: momentum from walking in would carry the falling body out of the
        // column where a cave has no walls (seen in the engine: it landed on a cave floor beside the column).
        var (left, right) = ShaftFall.Steer(k, target);
        intent.Left = left;
        intent.Right = right;
        // Up until vanilla has the body on the rope (pulley), then nothing: it hangs still and counts as caught. Up held
        // on climbed the rope instead (a rope that goes on far above the catch rows: up it, out of the rows, Down, back).
        intent.Up = _shaftFallen && (ShaftFall.WantsUp(f, k) || onCatch) && !(onCatch && p.pulley);
        intent.Down = !intent.Up && ShaftFall.WantsDown(f, k, ctx.Grid);
        Progress = $"falling down the shaft (row {here.Y}, rope at {f.RopeTop}..{f.RopeBottom})";
        ControlState.Pending = intent;
        return GameTaskStatus.Running;
    }

    /// <summary>The trail started or ended: the progress measure changed meaning, so start a fresh guard.</summary>
    private void SyncProgress()
    {
        if (Trail.Epoch == _progressEpoch) return;
        _progressEpoch = Trail.Epoch;
        _progress = new ProgressGuard(maxStalls: 3);
    }

    private void DropFollower()
    {
        _hooksDone += _follower?.HookThrows ?? 0;
        _chained += _follower?.ChainedDrops ?? 0;
        _follower = null;
        PathOverlayState.Clear();
    }

    private bool UpdateEntityGoal(int id, TilePoint here, out string? why)
    {
        why = null;
        if (!EntityReader.TryResolve(id, out var e) || !Visibility.IsEntityVisible(e))
        {
            why = $"target {id} is gone or no longer visible";
            return false;
        }
        var (x, y) = EntityReader.TileOf(e);
        var t = new TilePoint(x, y);
        if (_goal == default(TilePoint) && _follower == null && _job == null) _goal = t;
        else if (Chebyshev(t, _goal) > 2 && _ticksSincePlan >= EntityReplanTicks) _goal = t;
        return true;
    }

    private void NoteNoWork(TilePoint t)
    {
        if (_noWork.Count < MaxNoWorkTiles) _noWork.Add(t);
    }

    /// <summary>A Dig step's swings (the tool held, "use" pressed) have done no damage to its tile for
    /// <see cref="SwingProgress.MaxIdleSwings"/> whole swings.</summary>
    private bool SwingsDoNothing(Player p, PathStep? step, ControlIntent intent)
    {
        if (step is not { Kind: MoveKind.Dig, WorkTile: { } w } || !intent.UseItem)
        {
            _swings.Reset();
            return false;
        }
        // Count only real swings: the tool for this tile in hand and the tile within its reach. Seen in game: walks
        // failed "swings did nothing" on plain Mud / Jungle Grass while the held item or the stand wasn't right yet.
        var held = p.HeldItem;
        if (held == null || (held.pick <= 0 && held.axe <= 0) || !ToolReach.InReach(p, p.selectedItem, w.X, w.Y))
        {
            _swings.Reset();
            return false;
        }
        return _swings.Observe(w, p.itemAnimation, ToolReach.TileDamage(p, w.X, w.Y), ToolReach.TileKey(w.X, w.Y));
    }

    /// <param name="clearWeb">The swing is at a cobweb on the way (<see cref="ControlIntent.ClearWeb"/>): any swung tool
    /// breaks it (wiki: Cobweb), the pickaxe (else the axe) does; without either the walk wades through.</param>
    private bool HoldToolFor(Player p, PathStep? step, bool clearWeb = false)
    {
        // ToolRule: a breaking swing holds the tool for the tile (pickaxe; axe for a cactus), never a placeable; the
        // rope climb mining a floor tile takes the pickaxe too (it used to keep the rope in hand).
        var need = step is { } st0
            ? ToolRule.ForStep(st0.Kind, st0.WorkTile is { } w0 && ChopTreeTask.IsCactusTile(w0.X, w0.Y), _follower?.RopeWantsPickaxe == true,
                _follower?.RideWantsRope == true)
            : _express?.WantsRope == true ? ToolNeed.Rope : ToolNeed.None;
        if (clearWeb) need = HeldItemLease.BestPickaxe(p) >= 0 ? ToolNeed.Pickaxe : ToolNeed.Axe;
        int slot = need switch
        {
            ToolNeed.Pickaxe => HeldItemLease.BestPickaxe(p),
            ToolNeed.Axe => ChopTreeTask.BestAxe(p),
            ToolNeed.Build => BuildOnly != null ? OnlySlot(p) : BuildSlot(p, step!.Value.Kind == MoveKind.BuildDown),
            ToolNeed.Rope => HeldItemLease.RopeSlot(p),
            _ => -2,
        };
        if (step != _tallyStep)
        {
            // Where the body stood when this step began: a climb's stand is above it, a bridge's level with it.
            _tallyStep = step;
            _tallyStepFromY = StateReader.StandingTile(p).Y;
        }
        if (step is { Kind: MoveKind.BuildPlatform or MoveKind.BuildDown } s)
            _buildUse = BuildTally.Classify(s.Kind == MoveKind.BuildDown, s.Pos.Y, _tallyStepFromY);
        if (slot == -2) return true;
        if (slot < 0 || !_lease.HoldNow(p, slot)) return false;
        var held = p.HeldItem;
        return ToolRule.MaySwing(need, held.pick, held.axe, held.hammer, held.createTile >= 0 || held.createWall >= 0);
    }

    /// <summary>The build item for a step: the usual reserve pick (<see cref="BuildReserve.Pick"/>), except that with
    /// blocks first (<see cref="PreferBlocks"/>) bridges and climbs take a block while there is one, and with the call's
    /// <see cref="Budget"/> used up no platform at all.</summary>
    private int BuildSlot(Player p, bool buildDown)
    {
        bool platformsOk = Budget is not { Exhausted: true };
        if (!platformsOk || (BlocksFirst && !buildDown))
        {
            int block = HeldItemLease.BlockSlot(p);
            if (block >= 0 || !platformsOk) return block;
        }
        return HeldItemLease.BuildItemFor(p, buildDown, EffectiveReserve);
    }

    /// <summary>Count platforms/blocks that left the inventory since the last tick toward the build step being held
    /// (<see cref="Builds"/>). Pickups in between hide some; good enough for a report.</summary>
    private void TallyBuilds(Player p)
    {
        int plat = HeldItemLease.PlatformCount(p), blocks = HeldItemLease.BlockCount(p);
        if (_tallyPlatforms >= 0 && _buildUse is { } use && (plat < _tallyPlatforms || blocks < _tallyBlocks))
            Builds = Builds.Add(use, Math.Max(0, _tallyPlatforms - plat), Math.Max(0, _tallyBlocks - blocks));
        _tallyPlatforms = plat;
        _tallyBlocks = blocks;
    }

    private int OnlyCount(Player p)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (!p.inventory[i].IsAir && BuildOnly!(p.inventory[i])) n += p.inventory[i].stack;
        return n;
    }

    private int OnlySlot(Player p)
    {
        if (!p.inventory[p.selectedItem].IsAir && BuildOnly!(p.inventory[p.selectedItem])) return p.selectedItem;
        for (int i = 0; i < 58; i++)
            if (!p.inventory[i].IsAir && BuildOnly!(p.inventory[i])) return i;
        return -1;
    }

    private bool TryReleaseReserve(Player p, string? failure)
    {
        if (BuildOnly != null) return false; // no reserve: it builds with the given items only
        if (BlocksFirst && _allowBuild && HeldItemLease.PlatformCount(p) > 0 && Budget is not { Exhausted: true }
            && failure?.StartsWith("goal_not_standable") != true)
        {
            _blocksFirstReleased = true; // no route with blocks alone: platforms too (reserve and budget still apply)
            _progress = new ProgressGuard(maxStalls: 3);
            return true;
        }
        if (!BuildReserve.ShouldRelease(_reserveReleased, _allowBuild, HeldItemLease.PlatformCount(p), HeldItemLease.BlockCount(p),
                PlatformReserve, failure))
            return false;
        _reserveReleased = true;
        _progress = new ProgressGuard(maxStalls: 3);
        return true;
    }

    /// <summary>Within <see cref="UnknownRockRadius"/> of where unseen tiles proved rock (<see cref="_unknownRockAt"/>);
    /// farther on, unseen tiles are open again (the surface's unseen air).</summary>
    private bool NearUnknownRock(TilePoint here)
    {
        if (_unknownRockAt is not { } at) return false;
        if (Chebyshev(here, at) <= UnknownRockRadius) return true;
        _unknownRockAt = null;
        return false;
    }

    private static bool CrossesUnknown(ITileGrid g, IReadOnlyList<PathStep> steps)
    {
        foreach (var s in steps)
            for (int y = s.Pos.Y - 2; y <= s.Pos.Y + 1; y++)
                for (int x = s.Pos.X; x <= s.Pos.X + 1; x++)
                    if (g.Get(x, y).Kind == TileKind.Unknown) return true;
        return false;
    }

    /// <summary>Rewrites the reason of a failed walk (e.g. a chest's "goal_not_standable" into advice).</summary>
    public Func<string?, string?>? ExplainFailure { get; init; }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string? reason)
    {
        Reason = status == GameTaskStatus.Failed && ExplainFailure != null ? ExplainFailure(reason) : reason;
        // Failed while hanging on a rope: say where and what works from there (seen in play: taken for a dead end).
        if (status == GameTaskStatus.Failed && !ctx.Player.dead && ctx.Player.velocity.Y == 0f)
        {
            var hp = ctx.Player;
            if (RopeHang.Look(ctx.Grid, NavMath.FromPixels(hp.position.X, hp.position.Y, hp.velocity.X, hp.velocity.Y, hp.height)) is { } hv)
                Reason = $"{Reason} | {RopeHang.Note(hv, HeldItemLease.RopeCount(hp))}";
        }
        Cleanup(ctx);
        return status;
    }

    private void Cleanup(GameCtx ctx)
    {
        if (_shaftFall != null) _shaftFall = null;
        _plannedFall = null;
        _torch?.OnCancel(ctx);
        _torch = null;
        _job?.Cancel();
        _job = null;
        DropFollower();
        ControlState.Pending = default;
        _lease.Restore(ctx.Player);
        if (PassingFire) Reflexes.EndPassingFire(ctx.Player);
    }

    private static int Chebyshev(TilePoint a, TilePoint b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}
