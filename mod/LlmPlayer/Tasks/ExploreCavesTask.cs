using System.Text.Json.Serialization;
using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Control;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Observe;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>Something explore_caves saw that wasn't visible when it started. Kind: a <see cref="Valuables.Key"/>.</summary>
public sealed record FoundThing(string Kind, string Name, int X, int Y);

/// <summary>explore_caves' result. RevealedTiles: tiles that became visible around the player during the task
/// (approximate: counted in a window around the player). Descended: tiles dug getting below the surface layer;
/// Tunnels/Tunnelled: tunnels started and tiles dug in them once a pocket was exhausted. LifeCrystals: every Life
/// Crystal seen (also ones already in view at the start). Tunnels only counts tunnels that dug or moved; FailedTunnels:
/// attempts that couldn't start (start unreachable, first dig refused). Relocations: trips to a far unexplored region
/// once the neighbourhood was exhausted; Relocated: tiles travelled on them (their digging is in Tunnelled).</summary>
public sealed record ExploreCavesResult(int RevealedTiles, List<FoundThing> Found, int TorchesPlaced, int PotsBroken,
    int Legs, int Descended, int Tunnels, int Tunnelled, List<FoundThing> LifeCrystals, string StoppedBecause,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FoundThing? StoppedAt = null,
    int FailedTunnels = 0, int Relocations = 0, int Relocated = 0,
    int PlatformsUsed = 0, int BlocksUsed = 0, int PlatformsLeft = 0, int MaxPlatforms = 0, BuiltFor? Built = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PlatformNote = null, int Deferred = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SteerReport? Steer = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<FoundThing>? Hazards = null, int DamageTaken = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<string>? Avoided = null);

/// <summary>How a steered explore_caves went: Direction/Bias/Bounds as asked; LegsToward/LegsAway: walks that ended at
/// least 2 tiles farther that way / back; TunnelsToward: tunnels and relocations dug that way; Progress: tiles the
/// player is now from the start along the direction (negative = went the other way).</summary>
public sealed record SteerReport(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Direction,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Bias,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Bounds,
    int LegsToward, int LegsAway, int TunnelsToward, int Progress);

/// <summary>Build items explore_caves' walks placed, by use: bridges over gaps, climbs (pillars/stairs up to a ledge),
/// descents (platform by platform down a deep drop).</summary>
public sealed record BuiltFor(int BridgePlatforms, int ClimbPlatforms, int DescentPlatforms, int BridgeBlocks, int ClimbBlocks, int DescentBlocks);

/// <summary>
/// Explore caves through their open space, frontier by frontier (<see cref="CaveFrontier"/>): walk (a
/// <see cref="MoveToTask"/>, which may dig a tile or two where that's shorter) to the nearest spot under known open
/// space that touches unknown tiles, light it, look, repeat. Fair vision throughout: only what the player could see.
/// <list type="bullet">
/// <item>Torches (<c>torches</c>, default on): underground, whenever the body is dark and no torch is within
/// <see cref="TorchPlanner.SpacingTiles"/> (also mid-walk), like explore; and once more where no frontier is left,
/// to reveal the dark around the player before giving up.</item>
/// <item>Safety: the frontier search never enters lava, spikes or honey and skips frontiers within 3 tiles of lava;
/// stands must be on a known floor away from lava; the pathfinder's own fall/lava rules apply to every walk.</item>
/// <item>Every <see cref="ScanTicks"/> ticks it scans for valuables (<see cref="ValuableScan"/>, radius
/// <see cref="ScanRadius"/>). Anything not visible at the start goes into <c>found</c>; a kind in <c>stop_on</c> stops
/// the task (succeeded) with what and where — once: a thing that already stopped a call (remembered across calls in
/// <see cref="Memory"/>), a rigged Dead Man's Chest, or a chest the player opened before and that is empty now is only
/// listed. With <c>collect_pots</c>, visible pots within
/// <see cref="PotReach"/> tiles are broken on the way (<see cref="CollectTask"/>).</item>
/// <item>Underground first: started in the surface layer (above <c>Main.worldSurface</c>) it first goes down
/// (<see cref="ExploreTask"/> down: walking, or a 2-wide shaft) to <see cref="CaveTunnel.DescentDistance"/> below it.
/// Frontiers in the surface layer are never picked.</item>
/// <item>Tunnelling: when no reachable frontier is left (the pocket is exhausted), it digs toward the nearest large
/// unrevealed region (<see cref="CaveTunnel.Choose"/>: down preferred, else sideways; never toward known lava, through
/// liquid, protected/too-hard rock): walk to the start, then an <see cref="ExploreTask"/> of at most
/// <see cref="CaveTunnel.MaxTiles"/> tiles (DigPlanner's safety rules, torches in the dark). It stops as soon as a
/// frontier outside its own corridor appears (it broke into a cave) and exploring resumes, <c>radius</c> now counted
/// from there. At most <see cref="MaxTunnels"/> tunnels per area; a tunnel that dug nothing and moved nobody doesn't
/// count (<see cref="TunnelTally"/>): it is remembered and another direction/stand is tried.</item>
/// <item>Memory across calls (<see cref="Memory"/>, per world, expiring): failed walks (stand + frontier) and failed
/// tunnel/relocation starts aren't retried by the next call.</item>
/// <item>Relocation: when no frontier and no tunnel is left (or the tunnel limit is reached, or
/// <see cref="MaxStalls"/> walks in a row failed or revealed nothing), it travels to the nearest large unexplored
/// region (<see cref="CaveRelocate"/>: a long tunnel left/right at the current depth or a shaft down, through known
/// caves where they lie on the way, torches in the dark, DigPlanner's safety rules) and explores again there; it
/// stops early when a frontier well along the way appears. At most <see cref="MaxRelocations"/> per task.</item>
/// <item>Game-thread budget: every decision's searches (frontier flood, tunnel and relocation scans: tens of
/// thousands of tile reads) run on the thread pool against a <see cref="GridSnapshot"/> that is filled
/// <see cref="SurveyTilesPerTick"/> tiles per tick and kept between decisions (only what was on screen since is copied
/// again): <see cref="CaveSurvey"/>. The reveal count is spread over ticks (<see cref="RevealRowsPerTick"/>). Seen in
/// game: 255 "[perf] slow: task:explore_caves" lines in 10 minutes, ticks of 14-70 ms.</item>
/// <item>Torches on a walk are the walk's own (<see cref="MoveToTask.Torches"/>): the leg and its target are kept.</item>
/// <item>Full inventory (<see cref="LlmPlayer.Inventory.IFullInventoryPolicy"/>): <c>ignore_junk</c> (default on) leaves
/// the common dug blocks and Cobweb lying without a note; a valuable drop that still doesn't fit after the
/// trash_when_full list had its go fails the task with the cheapest stacks.</item>
/// <item>Traps and retreat: visible pressure plates, Explosives, traps, boulders and Land Mines are listed
/// (<c>hazards</c>) and kept away from (<see cref="CaveHazards"/>; wire is never looked at); <c>avoid</c> biomes are
/// left as soon as the player stands in one; <c>max_damage</c> ends the call once that much life was lost.</item>
/// <item>Ends (succeeded) on the time limit or when nothing of the above is left; fails when walks keep failing and
/// no tunnel or relocation is possible either.</item>
/// </list>
/// </summary>
public sealed class ExploreCavesTask : IGameTask<GameCtx>, LlmPlayer.Inventory.IFullInventoryPolicy
{
    /// <summary>Full inventory: leave the common dug blocks and Cobweb (<see cref="Core.Inventory.DigJunk"/>) lying
    /// without a note (explore_caves ignore_junk, default on).</summary>
    public bool IgnoreJunk { get; init; } = true;
    /// <summary>A valuable drop that doesn't fit stops the task (<see cref="LlmPlayer.Inventory.InventorySpace.PauseReason"/>).</summary>
    public bool PauseWhenFull => true;
    public string TaskName => "explore_caves";

    /// <summary>Biomes to keep out of (<see cref="StateReader.Biome"/> names with underscores, e.g. underground_desert):
    /// on entering one the walk is dropped and the area around is kept away from.</summary>
    public IReadOnlyCollection<string> Avoid { get; init; } = Array.Empty<string>();
    /// <summary>Stop when the life lost during the call passes this (explore_caves max_damage); 0: no limit; -1: 40 % of
    /// the maximum life.</summary>
    public int MaxDamage { get; init; } = -1;
    /// <summary>stop_on "ore:Cobalt,..." / "ore:hardmode": only these ores stop the call or are listed in found
    /// (<see cref="OreStopFilter"/>); null: every ore (plain "ore").</summary>
    public OreStopFilter? OreFilter { get; init; }
    public const int AvoidRadius = 30;

    private readonly List<FoundThing> _hazards = new();
    private readonly List<KeepAway> _keepAway = new();
    private readonly List<string> _avoided = new();
    private int _damage, _lastLife = -1;

    public const int ScanTicks = 30, ScanRadius = 35, RevealRadius = 30, SeedRadius = 50, PotReach = 12;
    public const int MaxStalls = 6, LegTimeoutTicks = 30 * 60, LegStallTicks = 8 * 60, MaxFound = 30;
    private int _legBest = int.MaxValue, _legStallTicks, _legPlanDigs, _legPlanSteps, _legCost;
    private string? _legWhy;
    private const int TorchCheckTicks = 60, LightSettleTicks = 20, MaxTorchFailures = 4;
    public const int MaxTunnels = 10, BreakCheckTicks = 45, MaxRelocations = 4;

    /// <summary>Failed walks/tunnels, kept across calls (per world, expiring).</summary>
    public static readonly ExploreMemory Memory = new();
    private static long Now => Main.GameUpdateCount;

    private readonly int _radius, _maxTicks;
    private readonly HashSet<ValuableKind> _stopOn;
    private readonly bool _collectPots, _torches;
    private readonly bool _wantOre;

    private TilePoint? _origin;
    private int _elapsed;
    private bool _seeded;

    private MoveToTask? _leg;
    private TilePoint _legStand, _legFrontier;
    private int _legTicks, _revealedAtLegStart, _legs;
    private PlaceTask? _torch;
    private TilePoint _torchSpot;
    private CollectTask? _collect;

    private readonly List<TilePoint> _rejected = new(), _visited = new(), _failedFrontiers = new();
    private readonly HashSet<TilePoint> _badTorchSpots = new(), _potsTried = new();
    private readonly HashSet<long> _known = new(1 << 15); // sized up front: growing it re-hashes every entry in one tick
    private readonly HashSet<(int, int)> _initial = new();
    private readonly List<FoundThing> _found = new();
    private List<ValuableHit> _lastHits = new();
    private int _revealed, _torchesPlaced, _potsBroken, _stalls, _scanIn, _torchCheckIn, _settle, _torchFailures;
    private TilePoint? _darkFixAt;

    // Getting underground and tunnelling out of exhausted pockets.
    private ExploreTask? _descend, _tunnel, _relocTask;
    private MoveToTask? _outWalk; // out of a pocket of water to the nearest dry stand (Decide)
    private bool _outTried;
    private MoveToTask? _tunnelWalk;
    private TunnelChoice? _tunnelChoice;
    private RelocateChoice? _reloc;
    private bool _descendTried, _pocketExhausted;
    private int _descended, _tunnelTicks, _breakCheckIn, _relocations, _relocated;
    private readonly TunnelTally _tally = new();
    private readonly List<(TilePoint Start, TunnelDir Dir, int Length)> _corridors = new();
    private readonly List<(TilePoint Start, TunnelDir Dir)> _triedTunnels = new(), _triedRelocs = new();
    private string? _stallNote;
    private readonly List<FoundThing> _lifeCrystals = new();
    private string? _lastTunnelStop;
    private FoundThing? _stopHit;
    private string _mode = "starting";
    private string? _stopped;

    public string Name => "explore_caves";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result
    {
        get
        {
            var p = Main.LocalPlayer;
            int plat = p != null ? HeldItemLease.PlatformCount(p) : 0, blocks = p != null ? HeldItemLease.BlockCount(p) : 0;
            var b = MoveToTask.Builds.Since(_buildsAtStart ?? MoveToTask.Builds);
            return new ExploreCavesResult(_revealed, _found, _torchesPlaced, _potsBroken, _legs,
                _descended, _tally.Counted, _tally.Tiles, _lifeCrystals, _stopped ?? "running", _stopHit,
                _tally.Wasted, _relocations, _relocated,
                _startPlatforms < 0 ? 0 : Math.Max(0, _startPlatforms - plat), _startPlatforms < 0 ? 0 : Math.Max(0, _startBlocks - blocks),
                plat, _budget.Limit,
                new BuiltFor(b.BridgePlatforms, b.ClimbPlatforms, b.DescentPlatforms, b.BridgeBlocks, b.ClimbBlocks, b.DescentBlocks),
                _budget.Exhausted ? $"platform budget used up ({_budget.Limit}, max_platforms): walks built with blocks only after that; "
                                    + "openings that need platforms were skipped" : null, _deferrals, SteerResult(p),
                _hazards.Count > 0 ? _hazards : null, _damage, _avoided.Count > 0 ? _avoided : null);
        }
    }

    /// <summary>Default max_platforms: platforms one call may place.</summary>
    public const int DefaultMaxPlatforms = 30;
    private readonly Core.Build.PlatformBudget _budget;
    private int _startPlatforms = -1, _startBlocks;
    private Core.Build.BuildTally? _buildsAtStart;

    /// <summary>A walk of this task: under the call's platform budget, blocks before platforms for bridges and climbs; it
    /// shoots at what auto-defend would shoot at while walking, as move_to does by default (passing fire; instance 0:
    /// "explore_caves: attack uptime 0% (hittable 553 ticks)").</summary>
    private MoveToTask Walk(TilePoint to, int tolerance, float digPenalty = 1f) =>
        new(to, allowDig: true, allowBuild: true, tolerance: tolerance, name: Name) { Budget = _budget, PreferBlocks = true, Torches = _torches, DigPenalty = digPenalty, PassingFire = true, NoGo = NoGo };

    /// <summary>Cells every walk of this call keeps out of: the avoided biomes as the last survey saw them
    /// (<see cref="BiomeMask"/>) and the lava the player touched (<see cref="NoteLava"/>).</summary>
    private CellMask? NoGo => CellMask.Union(_avoidMask, _lavaMask);
    private CellMask? _avoidMask, _lavaMask;

    /// <summary>Dig cost multiplier of the walks to openings (<see cref="PathOptions.DigPenalty"/>): around through the
    /// cave rather than through the rock (engine runs on real cave terrain: 45% of the time stood digging at 1).</summary>
    public const float LegDigPenalty = 3f;

    private ExploreTask Explore(ExploreDirection dir, int distance) =>
        new(dir, distance, allowDig: true, torches: _torches) { Budget = _budget, PreferBlocks = true, NoGo = NoGo };

    /// <summary>direction/bias/bounds (<see cref="ExploreSteer"/>); <see cref="ExploreSteer.None"/>-like when not asked.</summary>
    private readonly ExploreSteer _steer;
    private TilePoint? _start;
    private int _legStartAlong, _legsToward, _legsAway, _tunnelsToward;

    private SteerReport? SteerResult(Player? p)
    {
        if (_steer.IsNone) return null;
        int progress = 0;
        if (_steer.Direction != null && _start is { } st && p != null) progress = _steer.Along(Here(p)) - _steer.Along(st);
        return new SteerReport(_steer.Direction?.ToString().ToLowerInvariant(), _steer.Direction != null ? _steer.Bias : null,
            _steer.Bounds?.ToString(), _legsToward, _legsAway, _tunnelsToward, progress);
    }

    public ExploreCavesTask(int radius, int maxSeconds, IEnumerable<ValuableKind> stopOn, bool collectPots, bool torches,
        int maxPlatforms = DefaultMaxPlatforms, ExploreSteer? steer = null)
    {
        _steer = steer ?? new ExploreSteer();
        _budget = new Core.Build.PlatformBudget(maxPlatforms);
        _radius = radius;
        _maxTicks = maxSeconds * 60;
        _stopOn = stopOn.ToHashSet();
        _collectPots = collectPots;
        _torches = torches;
        _wantOre = _stopOn.Contains(ValuableKind.Ore);
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        var here = Here(p);
        _origin ??= here;
        _start ??= here;
        _steer.Advance(here);
        if (_startPlatforms < 0)
        {
            _startPlatforms = HeldItemLease.PlatformCount(p);
            _startBlocks = HeldItemLease.BlockCount(p);
            _buildsAtStart = MoveToTask.Builds;
        }
        _budget.Used = Math.Max(0, _startPlatforms - HeldItemLease.PlatformCount(p));
        if (!_seeded)
        {
            _seeded = true;
            Memory.UseWorld(WorldKey);
            Seed(p, here);
        }
        _elapsed++;
        // Everything on screen may have become known since the last survey copy.
        var sr = Visibility.Screen;
        _dirty = _dirty.Union(new GridRect(sr.Left, sr.Top, sr.Right, sr.Bottom));
        using (Perf.Measure("caves.reveal_count")) CountRevealed(p, here);
        if (--_scanIn <= 0)
        {
            _scanIn = ScanTicks;
            using (Perf.Measure("caves.scan")) Scan(p, here);
            if (_stopHit is { } hit)
                return Finish(ctx, GameTaskStatus.Succeeded, hit.Kind == Valuables.Key(ValuableKind.LifeCrystal)
                    ? $"found a Life Crystal at ({hit.X},{hit.Y}): collect it for +20 max life"
                    : $"found {hit.Name} at ({hit.X},{hit.Y})");
        }
        UpdateProgress();
        if (_elapsed > _maxTicks)
            return Finish(ctx, GameTaskStatus.Succeeded, $"time limit ({_maxTicks / 60} s) reached");
        // A valuable drop doesn't fit (the trash_when_full list had its go): stop on solid ground, the LLM decides.
        if (LlmPlayer.Inventory.InventorySpace.PauseReason is { } full && p.velocity.Y == 0f)
            return Finish(ctx, GameTaskStatus.Failed, $"paused at {here}: {full}");
        NoteWeb(p);
        NoteLava(ctx, p, here);
        // Retreat rule: the damage taken during this call (seen in game: 365 damage in 3 minutes wandering on through
        // an Underground Desert).
        if (_lastLife >= 0 && p.statLife < _lastLife) _damage += _lastLife - p.statLife;
        _lastLife = p.statLife;
        int limit = MaxDamage < 0 ? p.statLifeMax2 * 2 / 5 : MaxDamage;
        if (limit > 0 && _damage >= limit && p.velocity.Y == 0f)
            return Finish(ctx, GameTaskStatus.Failed, $"took {_damage} damage during this call (max_damage {limit}), life {p.statLife}/{p.statLifeMax2} at {here}"
                + $" in the {StateReader.Biome(p)}: stopped instead of wandering on; heal or leave, steer away (direction/bounds/avoid), or raise max_damage");

        NoteStill(p);
        if (_descend != null) { using (Perf.Measure("caves.descend")) return TickDescend(ctx, here); }
        if (_tunnelWalk != null || _tunnel != null) { using (Perf.Measure("caves.tunnel")) return TickTunnel(ctx, here); }
        if (_relocTask != null) { using (Perf.Measure("caves.relocate")) return TickRelocate(ctx, here); }
        if (_outWalk != null)
        {
            var os = _outWalk.Tick(ctx);
            if (os == GameTaskStatus.Running) return os;
            if (os != GameTaskStatus.Succeeded)
                return Finish(ctx, GameTaskStatus.Failed, StuckInWater(here, $"the walk out to {_outWalk.Goal} failed: {_outWalk.Reason}"));
            _torchesPlaced += _outWalk.TorchesPlaced;
            _outWalk = null;
            _outTried = false; // out: a later pocket gets its own try
        }
        if (!_descendTried)
        {
            _descendTried = true;
            int down = CaveTunnel.DescentDistance(here.Y, Main.worldSurface);
            if (down > 0)
            {
                _descend = Explore(ExploreDirection.Down, down);
                _corridors.Add((here, TunnelDir.Down, down));
                _mode = $"going underground ({down} tiles down)";
                return GameTaskStatus.Running;
            }
        }

        if (_torch != null) { using (Perf.Measure("caves.torch_place")) return TickTorch(ctx); }
        if (_collect != null) { using (Perf.Measure("caves.pot")) return TickCollect(ctx); }
        if (_leg != null)
        {
            using var legScope = Perf.Measure("caves.leg");
            if (TickLeg(ctx, here) is { } st) return st;
        }
        if (_leg != null) return GameTaskStatus.Running;
        if (_settle > 0)
        {
            _settle--; // let a new torch's light spread before looking for frontiers
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        if (_torches && --_torchCheckIn <= 0)
        {
            _torchCheckIn = TorchCheckTicks;
            if (WantsAutoTorch(ctx, here, out int slot, out var spot))
            {
                StartTorch(ctx.Player, slot, spot);
                return GameTaskStatus.Running;
            }
        }
        if (_collectPots && TryStartPot(ctx, here)) return GameTaskStatus.Running;
        using (Perf.Measure("caves.decide")) return Decide(ctx, here);
    }

    public void OnCancel(GameCtx ctx)
    {
        CancelSubTasks(ctx);
        LogWeb();
    }

    // ---- decisions ---------------------------------------------------------------------------------------------

    private GameTaskStatus Decide(GameCtx ctx, TilePoint here)
    {
        int power = HeldItemLease.PickPower(ctx.Player);
        // The searches behind a decision read tens of thousands of tiles: they run off the game thread on a copy that
        // is filled a few thousand tiles per tick (CaveSurvey), while the player holds still for those few ticks.
        if (_survey == null)
        {
            StartSurvey(here, power, _wantDeep);
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        bool done;
        using (Perf.Measure("caves.survey_step")) done = _survey.Step(ctx.Grid, SurveyTilesPerTick);
        if (!done)
        {
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        var res = _survey.Result;
        _survey = null;
        _wantDeep = false;
        if (res.Avoided != null || _avoidMask != null) NoteAvoided(res.Avoided, here);
        // Moved, lit a torch or broke a pot meanwhile: what was copied is out of date, look again.
        if (_surveyStale || CaveFrontier.Chebyshev(res.Request.Here, here) > 1 || res.Request.PickPower != power
            || res.Request.Origin != _origin!.Value || res.Request.Pick == _pocketExhausted)
        {
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        var pick = res.Pick;
        if (pick == null && _deferred.Count > 0 && !_buildTolerant && !_pocketExhausted)
        {
            _buildTolerant = true; // only openings that need building are left: take them now
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        if (pick == null && Reflexes.HeadInLiquid(ctx.Player))
        {
            // Nothing to walk to and the head under water: tunnels and relocations can't start here (they'd flood), and
            // each surfacing hands back to a task that sinks again. Seen in play: a deep glowing-mushroom pocket, 30 s of
            // underwater tunnel tries and surfacing until the loop guard stopped the task. Walk out first, else stop.
            if (!_outTried && AirEscape.NearestDry(new GameTileGrid(ctx.Player, breathView: true, fillLiquid: true), here) is { } dry)
            {
                _outTried = true;
                _outWalk = new MoveToTask(dry, allowDig: true, allowBuild: true, tolerance: 1, name: Name) { Budget = _budget, PassingFire = true };
                _mode = $"getting out of the water to {dry}";
                Note($"no opening to walk to with the head under water at {here}: walking out to the dry stand {dry}");
                return GameTaskStatus.Running;
            }
            return Finish(ctx, GameTaskStatus.Failed, StuckInWater(here, _outTried ? "no dry stand reached" : "no dry stand in view"));
        }
        if (pick == null)
        {
            if (!_pocketExhausted)
                Note($"no opening to walk to (nearest frontier {res.Nearest?.ToString() ?? "none"}, put off {_deferred.Count}, failed {_failedFrontiers.Count}, visited {_visited.Count}, rejected {_rejected.Count})");
            // Nothing known to walk to: light up where we stand once (toward the nearest dark opening, if any), then
            // look again.
            var focus = _torches && !_pocketExhausted && _darkFixAt != here ? res.Nearest : null;
            if (_torches && !_pocketExhausted && _darkFixAt != here && ExploreTask.TorchSlot(ctx.Player) is var slot and >= 0
                && ExploreTask.NearestTorch(here, 3) == null && TorchSpot(ctx, here, slot, focus) is { } spot)
            {
                _darkFixAt = here;
                StartTorch(ctx.Player, slot, spot);
                return GameTaskStatus.Running;
            }
            // The pocket is exhausted: tunnel toward unexplored space, else relocate to a far unexplored region.
            string where = _tally.Counted > 0 || _relocations > 0 ? "of the last tunnel's end" : "of the start";
            string nothing = _stallNote != null
                ? $"no progress after {MaxStalls} walks in a row ({_stallNote})"
                : $"nothing left to explore: no reachable unexplored opening within {_radius} tiles {where}"
                  + (_steer.Bounds != null ? $" inside the bounds ({_steer.Bounds})" : "");
            var status = _stallNote != null ? GameTaskStatus.Failed : GameTaskStatus.Succeeded;
            if (power <= 0)
                return Finish(ctx, status, $"{nothing}, and no pickaxe to tunnel with");
            if (!res.Request.Deep && (!_tally.LimitReached(MaxTunnels) || _relocations < MaxRelocations))
            {
                _wantDeep = true; // the tunnel and relocation scans read farther out: one more survey
                ControlState.Pending = default;
                return GameTaskStatus.Running;
            }
            string tunnelWhy;
            if (_tally.LimitReached(MaxTunnels))
                tunnelWhy = $"tunnel limit reached ({_tally.CountedHere} tunnels, {_tally.WastedHere} failed starts here)";
            else
            {
                var decision = res.Tunnel!;
                if (decision.Choice is { } choice)
                {
                    StartTunnel(choice, here);
                    return GameTaskStatus.Running;
                }
                tunnelWhy = $"no safe tunnel ({decision.Summary})";
            }
            string relocWhy;
            if (_relocations >= MaxRelocations) relocWhy = $"relocation limit ({MaxRelocations}) reached";
            else
            {
                var reloc = res.Reloc!;
                if (reloc.Choice is { } r)
                {
                    StartRelocate(r);
                    return GameTaskStatus.Running;
                }
                relocWhy = $"no way to a large unexplored region ({reloc.Summary})";
            }
            return Finish(ctx, status, $"{nothing}; {tunnelWhy}; {relocWhy}"
                + (_lastTunnelStop != null ? $"; last tunnel: {_lastTunnelStop}" : ""));
        }
        _legStand = pick.Stand;
        _legFrontier = pick.Frontier;
        _legCost = pick.Distance;
        _legTicks = 0;
        _revealedAtLegStart = _revealed;
        _legStartAlong = _steer.Along(here);
        _legs++;
        _leg = Walk(pick.Stand, tolerance: 1, LegDigPenalty);
        _legBest = int.MaxValue;
        _legStallTicks = 0;
        _legChecked = false;
        _legDanger = false;
        _legDangerWhy = null;
        _mode = $"walking to {pick.Stand}";
        return GameTaskStatus.Running;
    }




    private static string StuckInWater(TilePoint at, string why) =>
        $"stuck in water at {at}: no opening to walk to and tunnels can't start under water ({why}); get out of the water first "
        + "(move_to a dry stand, place platforms/blocks at the surface to stand on, or dig out), then explore_caves again";

    private void StartRelocate(RelocateChoice r)
    {
        _reloc = r;
        _tunnelTicks = 0;
        _breakCheckIn = BreakCheckTicks;
        _breakJob = null;
        _triedRelocs.Add((r.Start, r.Dir));
        _corridors.Add((r.Start, r.Dir, r.Distance));
        _relocTask = Explore(ToExplore(r.Dir), r.Distance);
        Note($"relocating {DirName(r.Dir)} {r.Distance} tiles from {r.Start}");
        _mode = $"relocating {DirName(r.Dir)} {r.Distance} tiles from {r.Start} (unexplored region {r.RegionAt} tiles away, {r.UnknownShare}% unknown)";
    }

    private GameTaskStatus TickRelocate(GameCtx ctx, TilePoint here)
    {
        var r = _reloc!;
        string? stop = null;
        if (BrokeThrough(ctx, here, c => CaveRelocate.Beyond(r, c))) stop = "reached unexplored caves";
        else if (EnteredAvoided(here, r.Start)) stop = "reached an avoided biome";
        else
        {
            var st = _relocTask!.Tick(ctx);
            if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
            stop = st == GameTaskStatus.Succeeded ? "arrived" : _relocTask.Reason ?? "stopped";
        }
        int dug = Dug(_relocTask!), covered = Covered(_relocTask!);
        _relocTask!.OnCancel(ctx);
        _relocTask = null;
        _reloc = null;
        ControlState.Pending = default;
        bool counted = _tally.Record(dug, covered);
        if (counted)
        {
            _relocations++;
            _relocated += covered;
            if (_steer.IsToward(r.Dir)) _tunnelsToward++;
            _tally.NewArea();
            _lastTunnelStop = $"relocation {DirName(r.Dir)} from {r.Start}: {stop} after {covered} tiles ({dug} dug)";
            return Resume(here, "exploring a new area");
        }
        Memory.TunnelFailed(r.Dir, r.Start, Now);
        _lastTunnelStop = $"relocation {DirName(r.Dir)} from {r.Start} went nowhere: {stop}";
        _mode = "looking around";
        return GameTaskStatus.Running;
    }

    private void StartTunnel(TunnelChoice choice, TilePoint here)
    {
        _tunnelChoice = choice;
        _tunnelTicks = 0;
        _breakCheckIn = BreakCheckTicks;
        _breakJob = null;
        _triedTunnels.Add((choice.Start, choice.Dir));
        _corridors.Add((choice.Start, choice.Dir, choice.Length));
        Note($"tunnel {DirName(choice.Dir)} from {choice.Start} (at {here}): {_stallNote ?? "no opening left"}");
        if (choice.Start != here)
        {
            _tunnelWalk = Walk(choice.Start, tolerance: 0);
            _mode = $"walking to {choice.Start} to tunnel {DirName(choice.Dir)}";
        }
        else BeginDigging(choice);
    }

    private void BeginDigging(TunnelChoice choice)
    {
        _tunnel = Explore(ToExplore(choice.Dir), choice.Length);
        if (_steer.IsToward(choice.Dir)) _tunnelsToward++;
        _mode = $"tunnelling {DirName(choice.Dir)} from {choice.Start} (unexplored space ~{choice.ToUnknown + 1} tiles away)";
    }

    private static ExploreDirection ToExplore(TunnelDir d) => d switch
    {
        TunnelDir.Down => ExploreDirection.Down,
        TunnelDir.Left => ExploreDirection.Left,
        _ => ExploreDirection.Right,
    };

    private static string DirName(TunnelDir d) => d.ToString().ToLowerInvariant();

    /// <summary>A frontier outside our own shafts/tunnels within reach (and passing <paramref name="accept"/>): we
    /// broke into a cave.</summary>
    private bool BrokeThrough(GameCtx ctx, TilePoint here, Func<TilePoint, bool>? accept = null)
    {
        if (here.Y <= Main.worldSurface) return false;
        if (_breakJob != null)
        {
            bool done;
            using (Perf.Measure("caves.break_check")) done = _breakJob.Step(ctx.Grid, SurveyTilesPerTick);
            if (!done) return false;
            bool found = _breakJob.Result.Pick != null;
            // What a tunnel uncovers counts for the avoided biomes too (EnteredAvoided reads it).
            if (_breakJob.Result.Avoided is { } seen) _avoidMask = CellMask.Union(_avoidMask, seen);
            _breakJob = null;
            return found;
        }
        if (--_breakCheckIn > 0) return false;
        _breakCheckIn = BreakCheckTicks;
        // A frontier within BreakRadius of the player is enough to say "this is a cave": the copy stays small.
        int radius = Math.Min(_radius, BreakRadius);
        var snap = new GridSnapshot();
        snap.Cover(CaveSurvey.Region(here, radius));
        var req = Request(here, here, radius, HeldItemLease.PickPower(ctx.Player)) with { Accept = accept };
        _breakJob = new SnapshotJob<SurveyResult>(() => CaveSurvey.Run(snap, req), snap);
        return false;
    }

    /// <summary>Tiles copied per tick for a survey (1-2 ms of tile reads).</summary>
    public const int SurveyTilesPerTick = 2000;
    /// <summary>How far around the player a tunnel looks for a cave it broke into.</summary>
    public const int BreakRadius = 48;

    private SnapshotJob<SurveyResult>? _survey, _breakJob;
    private GridSnapshot? _snap;
    private TilePoint _snapOrigin;
    private GridRect _dirty = GridRect.Empty;
    private bool _wantDeep, _surveyStale, _snapDeep;

    /// <summary>This decision's inputs, copied (the search runs on another thread).</summary>
    private SurveyRequest Request(TilePoint here, TilePoint origin, int radius, int power) => new(here, origin, radius, power)
    {
        Rejected = _rejected.Concat(_visited).ToArray(),
        Deferred = _buildTolerant || _deferred.Count == 0 ? null : _deferred.ToArray(),
        DeferredFrontiers = _buildTolerant || _deferredFrontiers.Count == 0 ? null : _deferredFrontiers.ToArray(),
        FailedFrontiers = _failedFrontiers.Count == 0 ? null : _failedFrontiers.ToArray(),
        Memory = Memory.View(Now),
        Corridors = _corridors.ToArray(),
        WorldSurface = Main.worldSurface,
        Steer = _steer.Snapshot(),
        KeepAway = _keepAway.ToArray(),
        AvoidBiomes = BiomeMask.For(Avoid),
    };

    private void StartSurvey(TilePoint here, int power, bool deep)
    {
        var origin = _origin!.Value;
        if (_snap == null || _snapOrigin != origin)
        {
            _snap = new GridSnapshot();
            _snapOrigin = origin;
            _snapDeep = false;
            _snap.Cover(CaveSurvey.Region(origin, _radius));
        }
        else if (!_dirty.IsEmpty) _snap.Refresh(_dirty); // only what the player saw since the last copy
        _dirty = GridRect.Empty;
        if (deep && !_snapDeep)
        {
            _snapDeep = true;
            foreach (var r in CaveSurvey.DeepFrame(origin, _radius)) _snap.Cover(r);
        }
        var req = Request(here, origin, _radius, power) with
        {
            Pick = !_pocketExhausted, Deep = deep, TunnelLimit = _tally.LimitReached(MaxTunnels), RelocLimit = _relocations >= MaxRelocations,
            TriedTunnels = _triedTunnels.ToArray(), TriedRelocs = _triedRelocs.ToArray(),
        };
        var snap = _snap;
        _surveyStale = false;
        if (deep && !req.RelocLimit)
        {
            var far = new GridSnapshot();
            foreach (var r in CaveSurvey.RelocStrips(here)) far.Cover(r);
            _survey = new SnapshotJob<SurveyResult>(() => CaveSurvey.Run(snap, req, far), snap, far);
        }
        else _survey = new SnapshotJob<SurveyResult>(() => CaveSurvey.Run(snap, req), snap);
        _mode = deep ? "looking for a way on (tunnel or relocation)" : "looking for the next opening";
    }

    private GameTaskStatus TickDescend(GameCtx ctx, TilePoint here)
    {
        if (BrokeThrough(ctx, here))
        {
            _descended += Dug(_descend!);
            _descend!.OnCancel(ctx);
            _descend = null;
            _sidestep = false;
            return Resume(here, "broke into a cave");
        }
        var st = _descend!.Tick(ctx);
        if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
        _descended += Dug(_descend);
        string? why = _descend.Reason;
        _descend = null;
        ControlState.Pending = default;
        if (_sidestep)
        {
            // A sideways leg ended (dug through or stopped): try the way down again from where it got to.
            _sidestep = false;
            _sideNotes.Add($"{_sideDir.ToString().ToLowerInvariant()} {(st == GameTaskStatus.Succeeded ? "ok" : $"failed ({why})")}");
            _descendTried = false;
            return GameTaskStatus.Running;
        }
        if (st != GameTaskStatus.Succeeded && here.Y <= Main.worldSurface)
        {
            _downFails.Add(why ?? "explore down failed");
            // No column down from here (a lake or a deep drop under the pocket): dig a leg sideways and try again from
            // its end, the steered side first, before giving up.
            var order = CaveTunnel.SidestepOrder(_steer.Direction);
            if (_sideTries < order.Count)
            {
                _sideDir = order[_sideTries++];
                _sidestep = true;
                // The second leg goes the other way from the start, past where the first one turned back from.
                int legTiles = CaveTunnel.SidestepTiles + Math.Abs(here.X - _start!.Value.X);
                _descend = Explore(_sideDir == SteerDir.Right ? ExploreDirection.Right : ExploreDirection.Left, legTiles);
                _mode = $"the way down failed ({why}): digging {legTiles} tiles {_sideDir.ToString().ToLowerInvariant()} to try again";
                RecentEvents.Add($"explore_caves: couldn't get underground at {here} ({why}); trying again {legTiles} tiles {_sideDir.ToString().ToLowerInvariant()}", sticky: true);
                return GameTaskStatus.Running;
            }
            return Finish(ctx, GameTaskStatus.Failed, $"couldn't get underground: {_downFails[0]}"
                + (_sideNotes.Count > 0 ? $"; sideways legs then the way down again: {string.Join(", ", _sideNotes)}; last: {_downFails[^1]}" : "")
                + " (dig_shaft at another x, or explore left/right first)");
        }
        return Resume(here, "looking around");
    }

    private bool _sidestep;
    private int _sideTries;
    private SteerDir _sideDir;
    private readonly List<string> _sideNotes = new(), _downFails = new();

    private GameTaskStatus TickTunnel(GameCtx ctx, TilePoint here)
    {
        var choice = _tunnelChoice!;
        if (_tunnelWalk != null)
        {
            var ws = ++_tunnelTicks > LegTimeoutTicks ? GameTaskStatus.Failed : _tunnelWalk.Tick(ctx);
            if (ws == GameTaskStatus.Running) return GameTaskStatus.Running;
            if (_tunnelTicks > LegTimeoutTicks) _tunnelWalk.OnCancel(ctx);
            string? why = _tunnelWalk.Reason;
            _torchesPlaced += _tunnelWalk.TorchesPlaced;
            _tunnelWalk = null;
            ControlState.Pending = default;
            if (ws != GameTaskStatus.Succeeded)
            {
                // Nothing dug, nobody moved toward it: doesn't count; remembered so the next pick is another start.
                _tally.Record(0, 0);
                Memory.TunnelFailed(choice.Dir, choice.Start, Now);
                _lastTunnelStop = $"couldn't reach {choice.Start} to tunnel {DirName(choice.Dir)}" + (why != null ? $": {why}" : "");
                _tunnelChoice = null;
                _mode = "looking around";
                return GameTaskStatus.Running;
            }
            BeginDigging(choice);
            return GameTaskStatus.Running;
        }
        if (EnteredAvoided(here, choice.Start))
        {
            if (!_tally.Record(Dug(_tunnel!), Covered(_tunnel!))) Memory.TunnelFailed(choice.Dir, choice.Start, Now);
            _lastTunnelStop = $"{DirName(choice.Dir)} from {choice.Start} stopped at {here}: reached an avoided biome";
            _tunnel!.OnCancel(ctx);
            _tunnel = null;
            _tunnelChoice = null;
            return Resume(here, "turning back from an avoided biome");
        }
        if (BrokeThrough(ctx, here))
        {
            _tally.Record(Dug(_tunnel!), Covered(_tunnel!));
            _tunnel!.OnCancel(ctx);
            _tunnel = null;
            _tunnelChoice = null;
            return Resume(here, "broke into open space");
        }
        var st = _tunnel!.Tick(ctx);
        if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
        int dug = Dug(_tunnel);
        if (!_tally.Record(dug, Covered(_tunnel))) Memory.TunnelFailed(choice.Dir, choice.Start, Now);
        _lastTunnelStop = st == GameTaskStatus.Succeeded
            ? $"dug {DirName(choice.Dir)} {choice.Length} tiles without reaching a cave"
            : $"{DirName(choice.Dir)} from {choice.Start} stopped: {_tunnel.Reason}";
        _tunnel = null;
        _tunnelChoice = null;
        ControlState.Pending = default;
        return Resume(here, "looking around");
    }

    /// <summary>Back to frontier exploration from here (radius now counts from here).</summary>
    private GameTaskStatus Resume(TilePoint here, string mode)
    {
        _origin = here;
        _breakJob = null;
        _deferred.Clear();
        _deferredFrontiers.Clear();
        _buildTolerant = false;
        _stalls = 0;
        _darkFixAt = null;
        _pocketExhausted = false;
        _stallNote = null;
        _mode = mode;
        ControlState.Pending = default;
        return GameTaskStatus.Running;
    }

    /// <summary>A tunnel or relocation that started outside the avoided biomes has brought the player into one (a tunnel
    /// down that met rock it can't dig goes sideways; seen in an engine run, 43 tiles into the avoided desert).</summary>
    private bool EnteredAvoided(TilePoint here, TilePoint start) =>
        _avoidMask is { } m && m.HasBody(here.X, here.Y) && !m.HasBody(start.X, start.Y);

    private static int Dug(ExploreTask t) => (t.Result as ExploreResult)?.Dug ?? 0;
    private static int Covered(ExploreTask t) => (t.Result as ExploreResult)?.Covered ?? 0;


    /// <summary>Openings whose walk needs more than <see cref="FreeBuilds"/> platforms/blocks are put off while openings
    /// that need no building are left (seen in game: 200 Wood Platforms to 18 in about a game day of explore_caves);
    /// when none is left they are taken after all (<see cref="_buildTolerant"/>).</summary>
    public const int FreeBuilds = 8;
    /// <summary>Likewise openings whose walk digs more than this many tiles (a 2x3 body through a 3-thick wall is 9): a
    /// tile takes ~10x as long to dig as to walk, and the flood that picks openings counts flooded caves as open, which
    /// the walk (breath) then tunnels around (seen in engine runs on real cave terrain: 45% of explore_caves' time stood
    /// digging, two walks of 26-30 s planned 450+ dig steps each and never arrived).</summary>
    public const int FreeDigs = 12;
    /// <summary>Likewise openings whose walk keeps the head under water for more than this many steps in a row (a dive:
    /// it needs no building or digging, so it was always tried first; seen in play, jungle explores kept routing into
    /// lakes and spent long stretches surfacing).</summary>
    public const int FreeDive = 3;
    private readonly HashSet<TilePoint> _deferred = new();
    private readonly List<TilePoint> _deferredFrontiers = new();
    private bool _buildTolerant, _legChecked;
    private int _deferrals;

    private bool TryStartPot(GameCtx ctx, TilePoint here)
    {
        var pot = _lastHits
            .Where(h => h.Kind == ValuableKind.Pot && !_potsTried.Contains(new TilePoint(h.X, h.Y))
                        && Math.Abs(h.X - here.X) <= PotReach && Math.Abs(h.Y - here.Y) <= PotReach)
            .OrderBy(h => Math.Abs(h.X - here.X) + Math.Abs(h.Y - here.Y))
            .FirstOrDefault();
        if (pot.Name == null) return false;
        var at = new TilePoint(pot.X, pot.Y);
        _potsTried.Add(at);
        try
        {
            var target = CollectTask.Resolve(ctx.Player, pot.X, pot.Y);
            _collect = new CollectTask(target, Name);
            _surveyStale = true;
            _mode = $"breaking a pot at {at}";
            return true;
        }
        catch (CommandError)
        {
            return false; // protected, no pickaxe, gone: walk on
        }
    }

    // ---- sub-tasks ---------------------------------------------------------------------------------------------

    /// <summary>Null: the leg finished; decide next tick.</summary>
    private GameTaskStatus? TickLeg(GameCtx ctx, TilePoint here)
    {
        // Torches on the way are the walk's own (MoveToTask.Torches): it places one and goes on to the same stand. This
        // task used to drop the leg for every torch and pick a target again (seen in game: "1 route oscillation A→B→A,
        // 14 switches in 21 replans", a new search and plan per torch).
        // A walk that stops getting closer for LegStallTicks is abandoned (that spot is rejected) so the exploration
        // goes on; before, it ran into the task-wide stall watchdog, which cancelled the whole explore_caves (seen in
        // game at a cave pool).
        int dist = Math.Max(Math.Abs(here.X - _legStand.X), Math.Abs(here.Y - _legStand.Y));
        if (dist < _legBest) { _legBest = dist; _legStallTicks = 0; }
        else _legStallTicks++;
        bool giveUp = ++_legTicks > LegTimeoutTicks || _legStallTicks > LegStallTicks || _legDanger;
        var st = giveUp ? GameTaskStatus.Failed : _leg!.Tick(ctx);
        if (st == GameTaskStatus.Running && !_legChecked && _leg!.PlannedBuilds is { } builds)
        {
            _legChecked = true;
            int digs = _leg.PlannedDigTiles ?? 0, dive = _leg.PlannedDive ?? 0;
            if ((builds > FreeBuilds || digs > FreeDigs || dive > FreeDive) && !_buildTolerant)
            {
                // Put this opening off while others need no building (picked again once none of those is left).
                _leg.OnCancel(ctx);
                PlayMetricsHost.M.NoteRouteUnwalked(); // planned only to count its builds: not a route switch
                _torchesPlaced += _leg.TorchesPlaced;
                _leg = null;
                _legs--;
                _deferred.Add(_legStand);
                _deferredFrontiers.Add(_legFrontier);
                _deferrals++;
                Note($"put off {_legStand} (opening {_legFrontier}): its walk needs {builds} platforms/blocks and digs {digs} tiles"
                     + (dive > FreeDive ? $", {dive} steps under water" : ""));
                ControlState.Pending = default;
                return null;
            }
        }
        if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
        _legPlanDigs = _leg!.PlannedDigs;
        _legPlanSteps = _leg.PlannedSteps;
        _legWhy = _legDanger ? _legDangerWhy ?? "its stand is too close to a trap or an avoided biome" : giveUp ? $"{_legBest} tiles away, {_leg!.Progress}; last failure: {_leg.LastFailure ?? "none"}" : _leg!.Reason;
        if (giveUp) _leg!.OnCancel(ctx);
        _torchesPlaced += _leg!.TorchesPlaced;
        _leg = null;
        if (_steer.Direction != null)
        {
            int moved = _steer.Along(here) - _legStartAlong;
            if (moved >= 2) _legsToward++;
            else if (moved <= -2) _legsAway++;
        }
        ControlState.Pending = default;
        bool revealedSomething = _revealed > _revealedAtLegStart;
        Note($"leg {_legs} to {_legStand} (opening {_legFrontier}): {(giveUp ? "gave up" : st.ToString().ToLowerInvariant())}"
             + $" after {_legTicks} ticks, revealed +{_revealed - _revealedAtLegStart}, planned {_legPlanDigs}/{_legPlanSteps} dig steps, reach cost {_legCost}" + (st != GameTaskStatus.Succeeded ? $" ({_legWhy})" : ""));
        // New openings may need no building: back to putting off the ones that do (those already put off stay so
        // until nothing else is left; re-planning them after every reveal cost more time than it saved).
        if (revealedSomething) _buildTolerant = false;
        if (st == GameTaskStatus.Succeeded) _visited.Add(_legStand);
        else
        {
            _rejected.Add(_legStand);
            _failedFrontiers.Add(_legFrontier);
            Memory.WalkFailed(_legStand, _legFrontier, Now);
        }
        // Arrived next to a dark opening (often a cave whose floor isn't known yet): light it from here.
        if (st == GameTaskStatus.Succeeded && _torches && Lighting.Brightness(_legFrontier.X, _legFrontier.Y) < TorchPlanner.DarkBrightness
            && ExploreTask.NearestTorch(here, 4) == null && ExploreTask.TorchSlot(ctx.Player) is var tslot and >= 0
            && TorchSpot(ctx, here, tslot, _legFrontier) is { } tspot)
        {
            _stalls = revealedSomething ? 0 : _stalls; // judged after the torch, on the next walk
            StartTorch(ctx.Player, tslot, tspot);
            return GameTaskStatus.Running;
        }
        if (st == GameTaskStatus.Succeeded || revealedSomething) _mode = "looking around";
        _stalls = revealedSomething ? 0 : _stalls + 1;
        if (_stalls >= MaxStalls)
        {
            // The openings left here are out of reach: stop picking them and tunnel/relocate instead (Decide fails
            // the task only when neither is possible).
            _stallNote = $"last: {(st == GameTaskStatus.Succeeded ? "revealed nothing new" : "couldn't reach " + _legStand)}";
            _pocketExhausted = true;
            _stalls = 0;
            _mode = "openings here are out of reach";
        }
        return null;
    }

    private GameTaskStatus TickTorch(GameCtx ctx)
    {
        var st = _torch!.Tick(ctx);
        if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
        _torch = null;
        ControlState.Pending = default;
        if (st == GameTaskStatus.Succeeded)
        {
            _torchesPlaced++;
            _torchFailures = 0;
            _settle = LightSettleTicks;
        }
        else
        {
            _badTorchSpots.Add(_torchSpot);
            if (++_torchFailures >= MaxTorchFailures) _torchCheckIn = TorchCheckTicks * 10; // stop trying for a while
        }
        _mode = "looking around";
        return GameTaskStatus.Running;
    }

    /// <summary>A pot gets this long (walk + swing); then it is skipped (seen in game: a pot behind rock held the task
    /// at "breaking a pot" for the whole 300 s).</summary>
    private const int MaxPotTicks = 10 * 60;
    private int _potTicks;

    private GameTaskStatus TickCollect(GameCtx ctx)
    {
        var st = _collect!.Tick(ctx);
        if (st == GameTaskStatus.Running && ++_potTicks < MaxPotTicks) return GameTaskStatus.Running;
        if (st == GameTaskStatus.Running) _collect.OnCancel(ctx); // gave up on this pot (it stays in _potsTried)
        _potTicks = 0;
        if (st == GameTaskStatus.Succeeded) _potsBroken++;
        _collect = null;
        ControlState.Pending = default;
        _mode = "looking around";
        return GameTaskStatus.Running;
    }

    private void StartTorch(Player p, int slot, TilePoint spot)
    {
        _surveyStale = true; // the light changes what is known
        _torch = new PlaceTask(p, slot, spot);
        _torchSpot = spot;
        _mode = "placing a torch";
    }

    private bool WantsAutoTorch(GameCtx ctx, TilePoint here, out int slot, out TilePoint spot)
    {
        slot = -1;
        spot = default;
        if (here.Y <= Main.worldSurface) return false;
        using var scope = Perf.Measure("caves.torch_check");
        if (!TorchPlanner.ShouldPlace(ExploreTask.BodyBrightness(here), ExploreTask.NearestTorch(here, TorchPlanner.SpacingTiles))) return false;
        slot = ExploreTask.TorchSlot(ctx.Player);
        if (slot < 0) return false;
        if (TorchSpot(ctx, here, slot, null) is not { } s) return false;
        spot = s;
        return true;
    }

    private TilePoint? TorchSpot(GameCtx ctx, TilePoint here, int slot, TilePoint? focus)
    {
        var reach = new ReachSpec(Player.tileRangeX, Player.tileRangeY, ctx.Player.inventory[slot].tileBoost);
        return TorchPlanner.BestSpot(ctx.Grid, TorchCellAt, here, reach, focus);
    }

    private TorchCell TorchCellAt(TilePoint t)
    {
        if (!WorldGen.InWorld(t.X, t.Y, 2) || _badTorchSpots.Contains(t)) return new TorchCell(false, false);
        var tile = Main.tile[t.X, t.Y];
        bool free = (!tile.HasTile || Main.tileCut[tile.TileType]) && tile.LiquidAmount == 0;
        return new TorchCell(free, tile.WallType != WallID.None);
    }

    // ---- looking -----------------------------------------------------------------------------------------------

    /// <summary>What's visible at the start: not reported as found, not counted as revealed.</summary>
    private void Seed(Player p, TilePoint here)
    {
        foreach (var h in ValuableScan.Scan(p, here.X, here.Y - 1, ScanRadius, _wantOre))
        {
            _initial.Add((h.X, h.Y));
            if (h.Kind == ValuableKind.LifeCrystal) _lifeCrystals.Add(new FoundThing(Valuables.Key(h.Kind), h.Name, h.X, h.Y));
        }
        var screen = Visibility.Screen;
        for (int y = here.Y - SeedRadius; y <= here.Y + SeedRadius; y++)
            for (int x = here.X - SeedRadius; x <= here.X + SeedRadius; x++)
                if (Visibility.IsTileVisible(x, y, screen, p)) _known.Add(Key(x, y));
    }

    /// <summary>Rows of the reveal window counted per tick (the whole window every ~20 ticks; it used to be counted
    /// in one go every <see cref="ScanTicks"/> ticks: 3721 visibility checks in one tick).</summary>
    public const int RevealRowsPerTick = 3;
    private int _revealRow;

    /// <summary>Count newly visible tiles around the player, a few rows of the window per tick.</summary>
    private void CountRevealed(Player p, TilePoint here)
    {
        var screen = Visibility.Screen;
        var origin = _origin!.Value;
        for (int i = 0; i < RevealRowsPerTick; i++)
        {
            int y = here.Y - RevealRadius + _revealRow;
            _revealRow = (_revealRow + 1) % (2 * RevealRadius + 1);
            if (Math.Abs(y - origin.Y) > _radius + RevealRadius) continue;
            for (int x = here.X - RevealRadius; x <= here.X + RevealRadius; x++)
                if (Math.Abs(x - origin.X) <= _radius + RevealRadius && Visibility.IsTileVisible(x, y, screen, p) && _known.Add(Key(x, y)))
                    _revealed++;
        }
    }

    private static string? HazardKind(int type) => type switch
    {
        TileID.PressurePlates or TileID.WeightedPressurePlate or TileID.ProjectilePressurePad => CaveHazards.PressurePlate,
        TileID.Explosives => CaveHazards.Explosives,
        TileID.Traps => CaveHazards.Trap,
        TileID.Boulder or TileID.RollingCactus => CaveHazards.Boulder,
        TileID.LandMine => CaveHazards.LandMine,
        _ => null,
    };

    /// <summary>Visible traps around the player (fair vision; wire is never looked at) and the biome it stands in: new
    /// ones are listed (<c>hazards</c>), kept away from, and a walk heading into one is dropped.</summary>
    private void ScanHazards(Player p, TilePoint here)
    {
        using var scope = Perf.Measure("caves.scan_hazards");
        var screen = Visibility.Screen;
        int before = _keepAway.Count;
        for (int y = here.Y - ScanRadius; y <= here.Y + ScanRadius; y++)
        for (int x = here.X - ScanRadius; x <= here.X + ScanRadius; x++)
        {
            if (!WorldGen.InWorld(x, y)) continue;
            var tile = Main.tile[x, y];
            if (!tile.HasTile || HazardKind(tile.TileType) is not { } kind || !Visibility.IsTileVisible(x, y, screen, p)) continue;
            int hx = x, hy = y;
            if (kind == CaveHazards.Boulder) (hx, hy) = (x - tile.TileFrameX / 18 % 2, y - tile.TileFrameY / 18 % 2); // one entry per boulder
            if (_keepAway.Any(k => k.At.X == hx && k.At.Y == hy)) continue;
            _keepAway.Add(new KeepAway(new TilePoint(hx, hy), CaveHazards.Radius(kind), kind));
            if (_hazards.Count < CaveHazards.MaxListed) _hazards.Add(new FoundThing(kind, TileClass.Name(tile.TileType), hx, hy));
            if (kind == CaveHazards.Explosives) Note($"Explosives at ({hx},{hy}): keeping {CaveHazards.ExplosivesRadius} tiles away");
        }
        string biome = StateReader.Biome(p).Replace(' ', '_');
        if (_leaving != null && biome != _leaving)
        {
            Note($"left the {_leaving} at {here}");
            _leaving = null;
        }
        if (!_startChecked)
        {
            // Started inside a biome the call avoids: lead out. Of the openings near the start only those leading out
            // count (not deeper, not back toward the start: KeepAway.FrontiersOnly); the walks may cross the biome (a
            // keep-away on stands too would leave nothing to walk to); no ordinary keep-aways for it until it is left.
            _startChecked = true;
            if (Avoid.Contains(biome))
            {
                _leaving = biome;
                _keepAway.Add(new KeepAway(here, AvoidRadius, "biome:" + biome, FrontiersOnly: true));
                _avoided.Add($"{biome} at ({here.X},{here.Y}) (started inside: leading out)");
                Note($"started inside the {biome} (avoid): leading out (no openings deeper or back toward {here})");
            }
        }
        else if (biome == _leaving && !_keepAway.Any(k => k.FrontiersOnly && CaveFrontier.Chebyshev(k.At, here) <= AvoidRadius / 2))
            _keepAway.Add(new KeepAway(here, AvoidRadius, "biome:" + biome, FrontiersOnly: true)); // still inside: openings here don't count either
        else if (Avoid.Contains(biome) && biome != _leaving && !_keepAway.Any(k => k.Why == "biome:" + biome && CaveFrontier.Chebyshev(k.At, here) <= AvoidRadius / 2))
        {
            _keepAway.Add(new KeepAway(here, AvoidRadius, "biome:" + biome));
            _avoided.Add($"{biome} at ({here.X},{here.Y})");
            Note($"entered the {biome} at {here} (avoid): turning back");
        }
        if (_keepAway.Count == before) return;
        _surveyStale = true;
        // A walk heading into what was just seen is dropped (its stand is rejected).
        if (_leg != null && InKeepAway(_legStand)) _legDanger = true;
    }

    private bool _legDanger, _startChecked;
    private string? _legDangerWhy;

    /// <summary>Rows and columns around the spot where the player touched lava that <see cref="NoteLava"/> reads for
    /// the lava it then keeps walks out of.</summary>
    public const int LavaScan = 12;
    /// <summary>Stands and openings within this many tiles of a spot where the player touched lava don't count for the
    /// rest of the call.</summary>
    public const int LavaKeepAway = 6;

    /// <summary>
    /// The player is in lava (a fall or a slip; seen in game: explore_caves fell into an unseen lava lake twice in one
    /// call, the grapple reflex climbed out each time and the next walk went back to the same lake). The lava now in
    /// view around that spot (and a tile around it) becomes a no-go for every walk of this call (<see cref="NoGo"/>),
    /// stands and openings near the spot don't count any more, and the walk that led there is dropped (its stand and
    /// opening rejected, as a failed walk).
    /// </summary>
    private void NoteLava(GameCtx ctx, Player p, TilePoint here)
    {
        if (!p.lavaWet || p.lavaImmune) return;
        if (_keepAway.Any(k => k.Why == "lava" && CaveFrontier.Chebyshev(k.At, here) <= 2)) return;
        _keepAway.Add(new KeepAway(here, LavaKeepAway, "lava"));
        if (_hazards.Count < CaveHazards.MaxListed) _hazards.Add(new FoundThing("lava", "Lava", here.X, here.Y - 1));
        var mask = new CellMask(here.X - LavaScan - 1, here.Y - LavaScan - 1, 2 * LavaScan + 4, 2 * LavaScan + 4);
        int cells = 0;
        for (int y = here.Y - LavaScan; y <= here.Y + LavaScan; y++)
        for (int x = here.X - LavaScan; x <= here.X + LavaScan; x++)
        {
            if (ctx.Grid.Get(x, y).Kind != TileKind.Lava) continue;
            cells++;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                mask.Set(x + dx, y + dy);
        }
        // The body's own cells too (a film the grid may not show as lava).
        for (int y = here.Y - 2; y <= here.Y; y++) { mask.Set(here.X, y); mask.Set(here.X + 1, y); }
        _lavaMask = CellMask.Union(_lavaMask, mask);
        if (_leg != null)
        {
            _legDanger = true;
            _legDangerWhy = $"touched lava at {here}";
            _leg.NoGo = NoGo;
        }
        _surveyStale = true;
        Note($"touched lava at {here} ({cells} lava tiles in view): kept out of it for the rest of the call");
        RecentEvents.Add($"explore_caves: touched lava at {here}; that lava and the walk that led there are off limits for this call", sticky: true);
    }

    /// <summary>The last survey's avoided-biome cells become the walks' no-go (<see cref="NoGo"/>); a walk heading
    /// into them is dropped (its stand inside, or the player only now finds itself at their edge).</summary>
    private void NoteAvoided(CellMask? mask, TilePoint here)
    {
        bool first = _avoidMask == null && mask != null;
        _avoidMask = mask;
        if (first)
        {
            string names = string.Join(", ", Avoid);
            bool inside = mask!.HasBody(here.X, here.Y);
            _avoided.Add($"{names}: {mask.Count} cells seen around ({here.X},{here.Y})" + (inside ? " (standing in them: leading out)" : ""));
            Note($"avoid {names}: {mask.Count} cells of it in view; walks keep out of them" + (inside ? " (standing in them: leading out)" : ""));
        }
    }
    private string? _leaving;

    private bool InKeepAway(TilePoint c) => _keepAway.Any(k => !k.FrontiersOnly && CaveFrontier.Chebyshev(k.At, c) <= k.Radius);

    private void Scan(Player p, TilePoint here)
    {
        ScanHazards(p, here);
        using (Perf.Measure("caves.scan_valuables")) _lastHits = ValuableScan.Scan(p, here.X, here.Y - 1, ScanRadius, _wantOre);
        foreach (var h in _lastHits)
        {
            if (_initial.Contains((h.X, h.Y))) continue;
            if (h.Kind == ValuableKind.Ore && OreFilter != null && !OreFilter.Matches(h.Name)) continue; // not an ore asked for
            // One entry per object; one per vein for ores (same name within 3 tiles); pots only once each.
            if (_found.Any(f => f.Name == h.Name && Math.Abs(f.X - h.X) <= (h.Kind == ValuableKind.Ore ? 3 : 0)
                                                 && Math.Abs(f.Y - h.Y) <= (h.Kind == ValuableKind.Ore ? 3 : 0)))
                continue;
            if (h.Kind == ValuableKind.Pot && _potsTried.Contains(new TilePoint(h.X, h.Y))) continue;
            var thing = new FoundThing(Valuables.Key(h.Kind), h.Name, h.X, h.Y);
            if (_found.Count < MaxFound) _found.Add(thing);
            if (h.Kind == ValuableKind.LifeCrystal && !_lifeCrystals.Any(c => c.X == h.X && c.Y == h.Y)) _lifeCrystals.Add(thing);
            // A pot we're about to break on the way isn't a reason to stop.
            if (_stopOn.Contains(h.Kind) && !(h.Kind == ValuableKind.Pot && _collectPots) && _stopHit == null
                && StopSkip(h, thing) == null)
            {
                _stopHit = thing;
                Memory.StopReported(thing.Kind, new TilePoint(h.X, h.Y), Now);
            }
        }
    }

    /// <summary>ignore: valuables (within <see cref="IgnoreTiles"/> of one of these) that never stop the call.</summary>
    public IReadOnlyList<TilePoint> Ignore { get; init; } = Array.Empty<TilePoint>();
    public const int IgnoreTiles = 2;

    /// <summary>Why this stop_on hit must not end the call (<see cref="ExploreMemory.SkipStop"/>), or null.</summary>
    private string? StopSkip(ValuableHit h, FoundThing thing)
    {
        var at = new TilePoint(h.X, h.Y);
        foreach (var i in Ignore)
            if (Math.Abs(i.X - h.X) <= IgnoreTiles && Math.Abs(i.Y - h.Y) <= IgnoreTiles) return "ignored";
        bool chest = h.Kind == ValuableKind.Chest;
        bool opened = chest && Memory.ChestSeenOpened(at);
        return ExploreMemory.SkipStop(Memory.WasReported(thing.Kind, at, Now), chest,
            rigged: chest && WorldGen.IsChestRigged(h.X, h.Y), openedBefore: opened, emptyNow: opened && ChestEmpty(h.X, h.Y));
    }

    private static bool ChestEmpty(int x, int y)
    {
        int idx = Chest.FindChest(x, y);
        if (idx < 0 || Main.chest[idx]?.item == null) return false;
        foreach (var it in Main.chest[idx].item)
            if (it != null && !it.IsAir) return false;
        return true;
    }

    /// <summary>Memory's world key (see <see cref="ExploreMemory.UseWorld"/>).</summary>
    public static string WorldKey => $"{Main.worldID}:{Main.worldName}";

    private static long Key(int x, int y) => ((long)x << 32) | (uint)y;

    // ---- bookkeeping -------------------------------------------------------------------------------------------

    private void UpdateProgress()
    {
        Progress = $"{_mode}; {_elapsed / 60}/{_maxTicks / 60} s, revealed {_revealed}, found {_found.Count}"
                   + (_torchesPlaced > 0 ? $", torches {_torchesPlaced}" : "")
                   + (_tally.Counted > 0 ? $", tunnels {_tally.Counted} ({_tally.Tiles} dug)" : "")
                   + (_relocations > 0 ? $", relocations {_relocations} ({_relocated} tiles)" : "")
                   + (_potsBroken > 0 ? $", pots {_potsBroken}" : "");
    }

    /// <summary>Ticks standing still on the ground, by what the task was doing (logged at the end: where the time without
    /// moving goes).</summary>
    private readonly Dictionary<string, int> _stillBy = new();

    private void NoteStill(Player p)
    {
        if (Math.Abs(p.velocity.X) >= 0.05f || p.velocity.Y != 0f) return;
        string phase = _descend != null ? "descend" : _tunnelWalk != null || _tunnel != null ? "tunnel" : _relocTask != null ? "relocate"
            : _torch != null ? "torch" : _collect != null ? "pot" : _leg != null ? (_leg.PlanningStill ? "leg-plan" : "leg-walk")
            : _settle > 0 ? "light-settle" : "decide";
        if (phase == "leg-walk") phase += ":" + (PathOverlayState.Follower?.CurrentStep?.Kind.ToString() ?? "none");
        _stillBy[phase] = _stillBy.TryGetValue(phase, out int n) ? n + 1 : 1;
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string reason)
    {
        CancelSubTasks(ctx);
        LogWeb();
        if (_stillBy.Count > 0)
            LlmPlayerMod.Log($"[caves] still ticks by phase (of {_elapsed}): " + string.Join(", ", _stillBy.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
        Reason = reason;
        _stopped = reason;
        UpdateProgress();
        return status;
    }

    private void CancelSubTasks(GameCtx ctx)
    {
        _leg?.OnCancel(ctx);
        if (_leg != null) _torchesPlaced += _leg.TorchesPlaced;
        _outWalk?.OnCancel(ctx);
        if (_tunnelWalk != null) _torchesPlaced += _tunnelWalk.TorchesPlaced;
        _torch?.OnCancel(ctx);
        _collect?.OnCancel(ctx);
        if (_descend != null) { _descended += Dug(_descend); _descend.OnCancel(ctx); }
        if (_tunnel != null) { _tally.Record(Dug(_tunnel), Covered(_tunnel)); _tunnel.OnCancel(ctx); }
        if (_relocTask != null)
        {
            int dug = Dug(_relocTask), covered = Covered(_relocTask);
            if (_tally.Record(dug, covered)) { _relocations++; _relocated += covered; }
            _relocTask.OnCancel(ctx);
        }
        _tunnelWalk?.OnCancel(ctx);
        _descend = null;
        _tunnel = null;
        _relocTask = null;
        _tunnelWalk = null;
        _leg = null;
        _torch = null;
        _collect = null;
        _survey = null;
        _breakJob = null;
        ControlState.Pending = default;
    }

    // ---- cobwebs: where the task's web ticks come from (one log line at the end) ------------------------------------

    private readonly Dictionary<string, int> _webTicks = new();

    /// <summary>Count a tick with a cobweb on the body under what the task is doing (a walk: its step kind).</summary>
    private void NoteWeb(Player p)
    {
        if (!PlayMetricsHost.TouchesWeb(p)) return;
        var walk = _leg ?? _tunnelWalk;
        string phase = _torch != null ? "torch" : _collect != null ? "pot" : _descend != null ? "descend" : _tunnel != null ? "tunnel"
            : _relocTask != null ? "relocate" : walk != null ? "walk:" + (walk.CurrentStep?.ToString() ?? "planning") : _survey != null ? "survey" : "other";
        _webTicks[phase] = _webTicks.GetValueOrDefault(phase) + 1;
    }

    /// <summary>One client-log line per decision (legs, deferrals, tunnels): what the hourly review reads to see why a
    /// run switched targets or stood still.</summary>
    private void Note(string what) => LlmPlayerMod.Log($"[caves] {_elapsed / 60}s {what}");

    private void LogWeb()
    {
        if (_webTicks.Count == 0) return;
        LlmPlayerMod.Log("[caves] web ticks: " + string.Join(", ", _webTicks.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
        _webTicks.Clear();
    }

    private static TilePoint Here(Player p) =>
        NavMath.StandingTile(NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height));
}
