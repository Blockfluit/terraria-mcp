using System.Globalization;
using System.Text;
using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Observe;

/// <summary>What <see cref="PlayMetrics"/> counts, per task kind. Ticks are game updates (60 per second of play).</summary>
public enum Metric
{
    /// <summary>Ticks the AI had control with this kind acting (the task, or the reflex that paused it).</summary>
    Ticks,
    /// <summary>Wall-clock time of those ticks, in microseconds.</summary>
    WallUs,
    /// <summary>Task runs that ended (a reflex pausing a task doesn't end it).</summary>
    Runs, Succeeded, Failed, Cancelled,
    /// <summary>Tasks the 20 s stall watchdog cancelled ("stuck: no progress").</summary>
    StuckCancels,

    // ---- movement (only while a planned path with steps left is followed) ----
    /// <summary>Ticks following a path, standing on flat ground, not working a tile / at a door / on a rope, not near the end.</summary>
    PathTicks,
    /// <summary>Of <see cref="PathTicks"/>: slower than half the top running speed (after the start-up acceleration).</summary>
    SlowTicks,
    /// <summary>Running → standing still mid-path (not at a planned wait, not near the path's end).</summary>
    Stops,
    /// <summary>Ticks standing still mid-path (as <see cref="Stops"/>).</summary>
    StoppedTicks,
    /// <summary>Ticks with a cobweb touching the body (speed clamped to ~1 px/tick).</summary>
    WebTicks,
    /// <summary>Airborne stretches on a path that peaked more than <see cref="PlayMetrics.OvershootTiles"/> above both
    /// their takeoff and landing (wings held past the needed height: user "it jumps forward and flies up").</summary>
    Overshoots,
    /// <summary>Ticks airborne on a path, and Left/Right reversals pressed in them (each turns the sprite; user: "if it
    /// flies straight up it goes from left to right very fast").</summary>
    AirTicks, AirFlips,
    /// <summary>Airborne on a path, a wall or ceiling stopped the body (<see cref="PlayMetrics.AirBump"/>; user: "the bot
    /// keeps flying into walls").</summary>
    AirBumps,
    /// <summary>Plans after a run's first one.</summary>
    Replans,
    /// <summary>Replans whose new route mostly leaves the route still ahead (a route switch a few tiles in).</summary>
    RouteSwitches,
    /// <summary>Route switches back onto a route abandoned at the previous switch (A → B → A).</summary>
    Oscillations,
    /// <summary>Distance moved during task runs, the straight line start → end, and the first planned route's length
    /// (centi-tiles; only runs that ended at least <see cref="PlayMetrics.MinStraightTiles"/> from their start).</summary>
    WalkedCt, StraightCt, RouteCt,

    // ---- combat ----
    /// <summary>Ticks a visible hostile was in the weapon's reach (melee) / range with line of sight (ranged).</summary>
    HittableTicks,
    /// <summary>Of <see cref="HittableTicks"/>: a weapon was swung / fired.</summary>
    AttackTicks,
    /// <summary>Ticks a weapon was swung / fired at all.</summary>
    WeaponTicks,
    /// <summary>Dodges started (auto-defend's or attack's evasion).</summary>
    Dodges,
    /// <summary>Ticks evading.</summary>
    DodgeTicks,
    /// <summary>Of <see cref="DodgeTicks"/>: a hostile was hittable but no weapon was used.</summary>
    DodgeNoAttackTicks,
    /// <summary>Dodges followed by a hit within <see cref="PlayMetrics.DodgeHitTicks"/> ticks of their start.</summary>
    DodgeHits,
    /// <summary>Dodge jumps pressed from the ground with a ceiling 1-2 tiles above the head (the jump goes nowhere).</summary>
    CeilingJumps,
    Hits, ContactHits, ProjectileHits, OtherHits, Damage, Kills,

    // ---- work ----
    /// <summary>Tool swings (pickaxe, axe, hammer) at a tile.</summary>
    ToolSwings,
    /// <summary>Of <see cref="ToolSwings"/>: no damage, no change to the tile.</summary>
    DeadSwings,
    /// <summary>Swings with a placeable item in hand at a tile holding a solid block (meant to break it).</summary>
    PlaceableSwings,
    /// <summary>Ticks a task ran with no key pressed, no item in use and the body standing still.</summary>
    StillTicks,

    // ---- items ----
    /// <summary>Dropped items left on the ground because the inventory was full.</summary>
    DroppedFull,
    /// <summary>Tasks that ended with notable drops lying within 12 tiles, not picked up.</summary>
    LeftBehind,
    /// <summary>Crafted items dropped at the feet (inventory full).</summary>
    CraftDropped,
    /// <summary>Blocks a build placed off its row (above it: the body's rows / the clear_above corridor) and mined
    /// again (user: "it often places a block too high, which it then has to destroy").</summary>
    Misplaced,

    /// <summary>Hits taken with walls on both sides of the body (a shaft or a 2-3 wide tunnel down).</summary>
    ShaftHits,
    Deaths,
    Count,
}

/// <summary>Where a hit came from.</summary>
public enum HitSource { Contact, Projectile, Other }

/// <summary>One tick of the bot's own play, as the mod observed it (fair: the player's own body, controls and the
/// tiles touching it; hostiles only when visible). Filled by the glue (PlayMetricsSystem) every tick the AI drives.</summary>
public struct MetricSample
{
    /// <summary>Who acts this tick: the task's name ("move_to", "mine", …), a reflex owning the controls
    /// ("auto-defend", "auto-pickup", "surfacing", "reflex") or "idle" (AI has control, nothing runs).</summary>
    public string Kind;
    /// <summary>Changes whenever a new task starts; 0 = no task.</summary>
    public int RunId;
    /// <summary>The running task's name (null = <see cref="Kind"/>): the run's walk, route and replans belong to the task
    /// even when its first tick is paused by a reflex. Seen in game: "auto-defend: walked 7.2x the first planned route"
    /// was an attack run whose first tick auto-defend still owned.</summary>
    public string? RunKind;
    /// <summary>Body position (tiles, fractional) and standing tile (for examples).</summary>
    public float X, Y;
    public int TileX, TileY;
    /// <summary>Velocity, px/tick.</summary>
    public float VelX, VelY;
    /// <summary>Top running speed (px/tick, boots included) and the run acceleration (px/tick²).</summary>
    public float MaxSpeed, RunAccel;
    /// <summary>A planned path with steps left is being followed by the acting kind.</summary>
    public bool OnPath;
    /// <summary>Stopping is expected now: the current step works a tile, a door, a rope, goes straight up/down, an
    /// item is in use, or the path's end is within a few tiles.</summary>
    public bool PlannedWait;
    /// <summary>What a full stop right now would be about (see <see cref="StopCause"/>); null = unknown.</summary>
    public string? StopCause;
    /// <summary>What the follower is doing in the air (<c>PathFollower.AirMode</c>: "carry jump", "flight" ...), for the
    /// bump metric's example; null = unknown.</summary>
    public string? AirMode;
    /// <summary>Hanging on a rope (vanilla's pulley): the grab snaps the speed to 0 and the top stops the climb, no bumps.</summary>
    public bool OnRope;
    /// <summary>Standing on flat ground (no slope or half block under the feet, not in liquid).</summary>
    public bool Flat;
    public bool InWeb;
    public bool Hittable;
    public bool WeaponUse;
    /// <summary>The player is dead (waiting to respawn): nothing is measured, it isn't the bot's play.</summary>
    public bool Dead;
    public bool JumpHeld;
    /// <summary>Solid tiles 1-2 rows above the head (only read while evading).</summary>
    public bool LowCeiling;
    /// <summary>The AI pressed nothing this tick and no item is in use.</summary>
    public bool NoInput;
    /// <summary>The move key pressed: -1 Left, +1 Right, 0 none.</summary>
    public int MoveKey;
    /// <summary>New swings this tick with a placeable item at a solid block.</summary>
    public int PlaceableSwings;
    /// <summary>Wall-clock milliseconds since the previous sample.</summary>
    public double WallMs;
}

/// <summary>
/// Self-measurement of the bot's play efficiency: counters per task kind over the session (since the last reset) and
/// the last ~10 minutes of play (whole-minute buckets of game ticks), turned into a short list of flags (the worst
/// anomalies over fixed thresholds, each with an example position). Only the bot's own behaviour is measured, so it is
/// fair in the real playthrough. Pure; no allocations per <see cref="Sample"/> once every kind has been seen.
/// </summary>
public sealed class PlayMetrics
{
    public const int BucketTicks = 3600, WindowBuckets = 10, MaxKinds = 32;
    public const int DodgeHitTicks = 45, MinStraightTiles = 8, RouteHeadSteps = 12;
    private const int M = (int)Metric.Count, Ring = WindowBuckets + 1;

    private readonly long[] _session = new long[MaxKinds * M];
    private readonly long[][] _ring = new long[Ring][];
    private readonly long[] _ringBucket = new long[Ring];
    private readonly int[] _exX = new int[MaxKinds * M], _exY = new int[MaxKinds * M];
    private readonly string?[] _exNote = new string?[MaxKinds * M];
    private readonly long[] _exTick = new long[MaxKinds * M];
    private readonly string[] _kinds = new string[MaxKinds];
    private readonly Dictionary<string, int> _kindIndex = new();
    private readonly List<string> _deaths = new();
    private long _now = -1, _sessionStart = -1;
    private string? _lastKindName;
    private int _lastKind = -1;

    // per tick (set by Note* before the sample, consumed by it)
    private bool _evading, _dodgeStarted;
    // movement state
    private int _sinceLegit;
    private bool _wasRunning, _stopped, _prevJump;
    private float _airFrom = float.NaN, _airPeak;
    private bool _airOnPath;
    private int _lastKey;
    private float _prevVx, _prevVy;

    /// <summary>A tick in the air whose speed a block took away: running into a wall (|vx| from 1+ to ~0 in a tick; an
    /// air brake takes 0.28) or rising into a ceiling (vy from under -1 to ~0).</summary>
    public static bool AirBump(float pvx, float pvy, float vx, float vy) => BumpKind(pvx, pvy, vx, vy) != null;

    /// <summary><see cref="AirBump"/>'s kind: "ceiling", "wall" (or "wall going up/down"), null for none.</summary>
    public static string? BumpKind(float pvx, float pvy, float vx, float vy)
    {
        if (pvy == 0f) return null;
        if (pvy < -1f && Math.Abs(vy) < 0.05f) return "ceiling";
        if (vy != 0f && Math.Abs(pvx) >= 1f && Math.Abs(vx) < 0.1f) return vy < 0f ? "wall going up" : "wall going down";
        return null;
    }
    /// <summary>A plain jump rises 5.8 tiles: more than this above both ends of an airborne stretch is a wasted climb.</summary>
    public const float OvershootTiles = 6f;
    private long _lastDodgeTick = -1_000_000, _lastHitTick = -1_000_000;
    /// <summary>Ticks after a hit whose knockback slowdown isn't the walk's doing.</summary>
    public const int KnockbackTicks = 40;
    private bool _dodgeHitCounted = true;
    private int _x, _y;
    // the task run
    private int _runId, _runKind = -1, _plansInRun;
    private float _runStartX, _runStartY, _prevX, _prevY;
    private double _walked, _route;
    private readonly HashSet<long> _ahead = new(), _abandoned = new(), _head = new();
    private bool _haveAhead;

    public PlayMetrics()
    {
        for (int i = 0; i < Ring; i++)
        {
            _ring[i] = new long[MaxKinds * M];
            _ringBucket[i] = -1;
        }
    }

    /// <summary>Kinds seen so far (index = position).</summary>
    public IReadOnlyList<string> Kinds => _kinds.TakeWhile(k => k != null).ToList();

    public void Reset()
    {
        Array.Clear(_session);
        foreach (var r in _ring) Array.Clear(r);
        Array.Fill(_ringBucket, -1);
        Array.Clear(_exTick);
        Array.Clear(_exNote);
        _deaths.Clear();
        _gaps.Clear();
        _chained.Clear();
        _gapStart = -1;
        _sessionStart = _now;
        _runKind = -1;
        _runId = 0;
        _plansInRun = 0;
        _haveAhead = false;
        _walked = _route = 0;
    }

    // ---- notes from the game (one call at an existing point each) ----------------------------------------------------

    /// <summary>The evasion (auto-defend's or attack's) ticked: evading now, and whether a dodge started.</summary>
    public void NoteEvasion(bool started, bool evading)
    {
        _evading |= evading;
        _dodgeStarted |= started;
    }

    /// <summary>A path was adopted. <paramref name="aheadOfOld"/>: the steps the previous path still had ahead (empty
    /// when it was completed or there was none). Positions are standing tiles. <paramref name="newWalk"/>: the first plan
    /// of a new walk of the run (a task that walks to one item, then the next; attack's walk to a new target): its length
    /// adds to the run's route instead of counting as a replan, so walked/route compares the walk with the routes to every
    /// goal, not just the first (pick_up_items to five drops "walked 5.1x the first planned route").</summary>
    public void NotePlan(IEnumerable<TilePoint> steps, IEnumerable<TilePoint>? aheadOfOld, bool newWalk = false)
    {
        if (_runKind < 0) return;
        int k = _runKind;
        _head.Clear();
        double len = 0;
        int i = 0;
        TilePoint? prev = null;
        foreach (var s in steps)
        {
            if (prev is { } pv) len += Math.Max(Math.Abs(s.X - pv.X), Math.Abs(s.Y - pv.Y));
            prev = s;
            if (i >= 1 && i <= RouteHeadSteps) _head.Add(Cell(s));
            i++;
        }
        if (aheadOfOld != null)
        {
            _ahead.Clear();
            foreach (var s in aheadOfOld) _ahead.Add(Cell(s));
            _haveAhead = _ahead.Count > 0;
        }
        if (_plansInRun++ == 0)
        {
            _route = len;
            return;
        }
        if (newWalk) _route += len;
        else Add(k, Metric.Replans, 1);
        if (_haveAhead && _head.Count >= 4 && _ahead.Count >= 4 && Overlap(_head, _ahead) < 0.5)
        {
            Add(k, Metric.RouteSwitches, 1, example: true);
            if (_abandoned.Count >= 4 && Overlap(_head, _abandoned) >= 0.6) Add(k, Metric.Oscillations, 1, example: true);
            _abandoned.Clear();
            _abandoned.UnionWith(_ahead);
        }
        _haveAhead = false;
    }

    /// <summary>The path being followed was dropped (stuck, changed, arrived) with these steps still ahead.</summary>
    public void NoteRouteDropped(IEnumerable<TilePoint> ahead)
    {
        _ahead.Clear();
        foreach (var s in ahead) _ahead.Add(Cell(s));
        _haveAhead = _ahead.Count > 0;
    }

    /// <summary>The route just dropped was never walked (a plan made only to learn what it needs, then put off): the next
    /// plan to another goal is no route switch.</summary>
    public void NoteRouteUnwalked()
    {
        _ahead.Clear();
        _haveAhead = false;
    }

    public void NoteHit(int damage, HitSource source, bool inShaft, long tick)
    {
        int k = Math.Max(0, _lastKind);
        _lastHitTick = tick;
        Add(k, Metric.Hits, 1, example: true);
        Add(k, source switch { HitSource.Contact => Metric.ContactHits, HitSource.Projectile => Metric.ProjectileHits, _ => Metric.OtherHits }, 1);
        Add(k, Metric.Damage, Math.Max(0, damage));
        if (inShaft) Add(k, Metric.ShaftHits, 1, example: true);
        if (!_dodgeHitCounted && tick - _lastDodgeTick <= DodgeHitTicks)
        {
            _dodgeHitCounted = true;
            Add(k, Metric.DodgeHits, 1, example: true);
        }
    }

    public void NoteKill() => Add(Math.Max(0, _lastKind), Metric.Kills, 1);

    public void NoteDeath(string cause, int x, int y)
    {
        _x = x;
        _y = y;
        Add(Math.Max(0, _lastKind), Metric.Deaths, 1, example: true);
        _deaths.Add($"{cause} at ({x},{y})");
        if (_deaths.Count > 5) _deaths.RemoveAt(0);
    }

    /// <summary>The stall watchdog cancelled the running task.</summary>
    public void NoteStuck() => Add(RunOrLast(), Metric.StuckCancels, 1, example: true);

    /// <summary>A task ended: 0 succeeded, 1 failed, 2 cancelled.</summary>
    public void NoteFinished(string kind, int status)
    {
        int k = KindIndex(kind);
        Add(k, Metric.Runs, 1);
        Add(k, status == 0 ? Metric.Succeeded : status == 1 ? Metric.Failed : Metric.Cancelled, 1);
        EndRun();
    }

    /// <summary>A tool swing at a tile ended: did it damage / change the tile? Counted for <paramref name="kind"/>
    /// (who started the swing; null = the kind of the last sample).</summary>
    public void NoteToolSwing(bool effective, string? kind = null)
    {
        int k = kind != null ? KindIndex(kind) : Math.Max(0, _lastKind);
        Add(k, Metric.ToolSwings, 1);
        if (!effective) Add(k, Metric.DeadSwings, 1, example: true);
    }

    /// <summary>A dropped item was left lying because the inventory was full.</summary>
    public void NoteDroppedFull() => Add(RunOrLast(), Metric.DroppedFull, 1, example: true);

    /// <summary>A task ended with notable drops lying near, not picked up.</summary>
    public void NoteLeftBehind() => Add(RunOrLast(), Metric.LeftBehind, 1, example: true);

    public void NoteCraftDropped(int count) => Add(KindIndex("craft"), Metric.CraftDropped, count, example: true);

    /// <summary>A build mined (or left) a block of its own above its row.</summary>
    public void NoteMisplaced(int count = 1) => Add(RunOrLast(), Metric.Misplaced, count, example: true);

    private int RunOrLast() => _runKind >= 0 ? _runKind : Math.Max(0, _lastKind);

    // ---- gaps: no task between the end of what the LLM asked for and its next task (the LLM thinking) -------------

    /// <summary>Gaps shorter than this are a task replaced by the next call, not a wait for the LLM.</summary>
    public const int MinGapTicks = 3;
    private const int MaxGaps = 4000;
    private readonly List<(long Tick, int Ticks, bool Plan)> _gaps = new();
    private readonly List<long> _chained = new();
    private long _gapStart = -1;
    private bool _gapAfterPlan;

    /// <summary>What the LLM asked for ended or paused with nothing queued after it: a plan (<paramref name="plan"/>) or
    /// a task called on its own (not a plan step). The gap runs until the next task starts (<see cref="NoteTaskActive"/>).</summary>
    public void NoteTopLevelEnd(bool plan, long tick)
    {
        _gapStart = tick;
        _gapAfterPlan = plan;
    }

    /// <summary>A task runs this tick: an open gap ends here.</summary>
    public void NoteTaskActive(long tick)
    {
        if (_gapStart < 0) return;
        long ticks = tick - _gapStart;
        _gapStart = -1;
        if (ticks < MinGapTicks) return;
        if (_gaps.Count >= MaxGaps) _gaps.RemoveRange(0, MaxGaps / 4);
        _gaps.Add((tick, (int)Math.Min(int.MaxValue, ticks), _gapAfterPlan));
    }

    /// <summary>The open gap doesn't count: the player died (the respawn wait is no thinking) or the user took control.</summary>
    public void NoteGapAbort() => _gapStart = -1;

    /// <summary>edit_plan added steps while the plan was still running: the queue never ran dry (thinking ahead worked).</summary>
    public void NotePlanChained(long tick)
    {
        if (_chained.Count >= MaxGaps) _chained.RemoveRange(0, MaxGaps / 4);
        _chained.Add(tick);
    }

    /// <summary>The gaps of a window: after plans and after single tasks, and the appends that chained on in time.</summary>
    public GapStats Gaps(bool recent)
    {
        long since = recent ? _now - (long)WindowBuckets * BucketTicks : long.MinValue;
        var g = _gaps.Where(x => x.Tick >= since).ToList();
        return new GapStats(GapSeries.Of(g.Where(x => x.Plan).Select(x => x.Ticks)), GapSeries.Of(g.Where(x => !x.Plan).Select(x => x.Ticks)),
            _chained.Count(t => t >= since));
    }

    // ---- the tick sample --------------------------------------------------------------------------------------------

    public void Sample(in MetricSample s, long tick)
    {
        Advance(tick);
        if (_sessionStart < 0) _sessionStart = tick;
        // While dead the reflexes still "defend" the corpse (no weapon can be used): instance 0 near the Vortex Pillar
        // flagged "auto-defend: attack uptime 1%", almost all of it respawn time at the death spots.
        if (s.Dead)
        {
            _evading = _dodgeStarted = false;
            return;
        }
        int k = ReferenceEquals(s.Kind, _lastKindName) && _lastKind >= 0 ? _lastKind : KindIndex(s.Kind);
        _lastKindName = s.Kind;
        _lastKind = k;
        _x = s.TileX;
        _y = s.TileY;

        // The task run (walk distance, route): a pausing reflex doesn't end it.
        if (s.RunId != _runId)
        {
            EndRun();
            _runId = s.RunId;
            if (s.RunId != 0)
            {
                _runKind = s.RunKind is { } rk ? KindIndex(rk) : k;
                _runStartX = _prevX = s.X;
                _runStartY = _prevY = s.Y;
            }
        }
        if (_runKind >= 0)
        {
            float dx = s.X - _prevX, dy = s.Y - _prevY;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < 3) _walked += d; // a respawn / teleport jump is no walk
            _prevX = s.X;
            _prevY = s.Y;
        }

        Add(k, Metric.Ticks, 1);
        Add(k, Metric.WallUs, (long)(Math.Clamp(s.WallMs, 0, 250) * 1000));

        // Movement along a path.
        float speed = Math.Abs(s.VelX);
        bool grounded = s.Flat && s.VelY == 0f;
        bool legit = !s.OnPath || s.PlannedWait || s.InWeb || _evading || tick - _lastHitTick < KnockbackTicks;
        if (legit) _sinceLegit = 0;
        else _sinceLegit++;
        if (s.OnPath && grounded && !s.PlannedWait && !s.InWeb && !_evading && tick - _lastHitTick >= KnockbackTicks)
        {
            Add(k, Metric.PathTicks, 1);
            int grace = (int)(0.5f * s.MaxSpeed / Math.Max(0.01f, s.RunAccel)) + 6;
            if (speed < 0.5f * s.MaxSpeed && _sinceLegit > grace) Add(k, Metric.SlowTicks, 1, example: true);
            bool still = speed < 0.05f;
            if (still)
            {
                Add(k, Metric.StoppedTicks, 1);
                if (_wasRunning && !_stopped)
                {
                    Add(k, Metric.Stops, 1, example: true);
                    NoteStopCause(k, s.StopCause ?? "unknown");
                }
                _stopped = true;
            }
            else _stopped = false;
        }
        else _stopped = false;
        _wasRunning = speed >= 1f || s.VelY != 0f;
        if (s.VelY != 0f && s.OnPath)
        {
            Add(k, Metric.AirTicks, 1);
            if (s.MoveKey != 0 && _lastKey != 0 && s.MoveKey != _lastKey) Add(k, Metric.AirFlips, 1, example: true);
            if (!s.OnRope && BumpKind(_prevVx, _prevVy, s.VelX, s.VelY) is { } bump)
                Add(k, Metric.AirBumps, 1, example: true, note: s.AirMode is { } am ? $"{bump}, {am}" : bump);
        }
        _prevVx = s.VelX;
        _prevVy = s.VelY;
        if (s.MoveKey != 0) _lastKey = s.MoveKey;
        if (s.VelY != 0f)
        {
            if (float.IsNaN(_airFrom)) _airFrom = _airPeak = s.Y;
            _airPeak = Math.Min(_airPeak, s.Y);
            _airOnPath |= s.OnPath;
        }
        else if (!float.IsNaN(_airFrom))
        {
            if (_airOnPath && _airPeak < Math.Min(_airFrom, s.Y) - OvershootTiles) Add(k, Metric.Overshoots, 1, example: true);
            _airFrom = float.NaN;
            _airOnPath = false;
        }
        if (s.InWeb) Add(k, Metric.WebTicks, 1, example: true);

        // Combat.
        if (s.WeaponUse) Add(k, Metric.WeaponTicks, 1);
        if (s.Hittable)
        {
            Add(k, Metric.HittableTicks, 1, example: !s.WeaponUse);
            if (s.WeaponUse) Add(k, Metric.AttackTicks, 1);
        }
        if (_dodgeStarted)
        {
            Add(k, Metric.Dodges, 1);
            _lastDodgeTick = tick;
            _dodgeHitCounted = false;
        }
        if (_evading)
        {
            Add(k, Metric.DodgeTicks, 1);
            if (s.Hittable && !s.WeaponUse) Add(k, Metric.DodgeNoAttackTicks, 1, example: true);
            if (s.JumpHeld && !_prevJump && s.LowCeiling && s.VelY == 0f) Add(k, Metric.CeilingJumps, 1, example: true);
        }
        _prevJump = s.JumpHeld;
        _evading = _dodgeStarted = false;

        // Work.
        if (s.PlaceableSwings > 0) Add(k, Metric.PlaceableSwings, s.PlaceableSwings, example: true);
        if (s.NoInput && s.RunId != 0 && speed < 0.05f && s.VelY == 0f && s.Kind is not ("wait" or "idle"))
            Add(k, Metric.StillTicks, 1, example: true);
    }

    private void EndRun()
    {
        if (_runKind >= 0 && _runId != 0)
        {
            float dx = _prevX - _runStartX, dy = _prevY - _runStartY;
            double straight = Math.Sqrt(dx * dx + dy * dy);
            if (straight >= MinStraightTiles)
            {
                Add(_runKind, Metric.WalkedCt, (long)(_walked * 100));
                Add(_runKind, Metric.StraightCt, (long)(straight * 100));
                if (_route > 0) Add(_runKind, Metric.RouteCt, (long)(Math.Max(_route, straight) * 100)); // a partial plan: the line
            }
        }
        _runKind = -1;
        _runId = 0;
        _walked = _route = 0;
        _plansInRun = 0;
        _haveAhead = false;
        _abandoned.Clear();
    }

    // ---- storage ----------------------------------------------------------------------------------------------------

    private static long Cell(TilePoint t) => ((long)(t.X >> 1) << 32) ^ (uint)(t.Y >> 1);

    private static double Overlap(HashSet<long> part, HashSet<long> whole)
    {
        int n = 0;
        foreach (var c in part) if (whole.Contains(c)) n++;
        return part.Count == 0 ? 0 : (double)n / part.Count;
    }

    private int KindIndex(string? kind)
    {
        kind ??= "idle";
        if (_kindIndex.TryGetValue(kind, out int i)) return i;
        int n = _kindIndex.Count;
        if (n >= MaxKinds - 1)
        {
            if (_kindIndex.TryGetValue("other", out int o)) return o;
            kind = "other";
        }
        _kinds[n] = kind;
        _kindIndex[kind] = n;
        return n;
    }

    private void Advance(long tick)
    {
        if (tick < _now)
        {
            // The tick counter went back (another world loaded): the window starts over, the session stays.
            foreach (var r in _ring) Array.Clear(r);
            Array.Fill(_ringBucket, -1);
        }
        _now = tick;
        long b = tick / BucketTicks;
        int slot = (int)(b % Ring);
        if (_ringBucket[slot] != b)
        {
            Array.Clear(_ring[slot]);
            _ringBucket[slot] = b;
        }
    }

    private void Add(int kind, Metric m, long v, bool example = false, string? note = null)
    {
        if (kind < 0 || v == 0) return;
        int i = kind * M + (int)m;
        _session[i] += v;
        if (_now >= 0)
        {
            long b = _now / BucketTicks;
            int slot = (int)(b % Ring);
            if (_ringBucket[slot] != b)
            {
                Array.Clear(_ring[slot]);
                _ringBucket[slot] = b;
            }
            _ring[slot][i] += v;
        }
        if (example)
        {
            _exX[i] = _x;
            _exY[i] = _y;
            _exTick[i] = Math.Max(1, _now);
            _exNote[i] = note;
        }
    }

    /// <summary>The counter for a kind over a window ("10m" or "session"); 0 for an unknown kind.</summary>
    public long Get(string kind, Metric m, string window = "session")
    {
        if (!_kindIndex.TryGetValue(kind, out int k)) return 0;
        return Sum(k, m, window == "10m");
    }

    private long Sum(int k, Metric m, bool recent)
    {
        int i = k * M + (int)m;
        if (!recent) return _session[i];
        long cur = _now / BucketTicks, v = 0;
        for (int s = 0; s < Ring; s++)
            if (_ringBucket[s] >= 0 && cur - _ringBucket[s] < Ring) v += _ring[s][i];
        return v;
    }

    // ---- why the walk stopped -----------------------------------------------------------------------------------------

    private const int MaxStopCauses = 4000;
    private readonly List<(long Tick, int Kind, string Cause)> _stopCauses = new(MaxStopCauses);

    private void NoteStopCause(int kind, string cause)
    {
        if (_stopCauses.Count >= MaxStopCauses) _stopCauses.RemoveRange(0, MaxStopCauses / 4);
        _stopCauses.Add((_now, kind, cause));
    }

    /// <summary>Full stops by cause for a kind (-1: all kinds) in the window, most frequent first.</summary>
    public List<(string Cause, int Count)> StopCauses(int kind, bool recent)
    {
        long since = recent ? _now - (long)WindowBuckets * BucketTicks : long.MinValue;
        return _stopCauses.Where(c => c.Tick >= since && (kind < 0 || c.Kind == kind)).GroupBy(c => c.Cause)
            .Select(g => (g.Key, g.Count())).OrderByDescending(g => g.Item2).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
    }

    // ---- the report -------------------------------------------------------------------------------------------------

    /// <summary>The numbers for one window: per kind (non-zero counters plus derived percentages), the total, the
    /// flags (worst first) and the last deaths.</summary>
    public MetricsReport Report(string window = "session")
    {
        bool recent = window == "10m";
        var kinds = new Dictionary<string, Dictionary<string, double>>();
        var total = new long[M];
        var flags = new List<(double Score, string Text)>();
        long allTicks = 0;
        for (int k = 0; k < MaxKinds && _kinds[k] != null; k++)
        {
            var v = new long[M];
            for (int m = 0; m < M; m++)
            {
                v[m] = Sum(k, (Metric)m, recent);
                total[m] += v[m];
            }
            if (v.All(x => x == 0)) continue;
            allTicks += v[(int)Metric.Ticks];
            kinds[_kinds[k]] = View(v);
            Flag(_kinds[k], k, v, flags, recent);
        }
        long idle = _kindIndex.TryGetValue("idle", out int ik) ? Sum(ik, Metric.Ticks, recent) : 0;
        if (allTicks >= 3600 && idle >= 1800 && idle * 100 / allTicks >= 25)
            flags.Add((idle * 100.0 / allTicks / 25, $"idle: {Pct(idle, allTicks):0}% of AI-control time with no task running ({idle / 60} s)"));
        long deaths = total[(int)Metric.Deaths];
        if (deaths > 0) flags.Add((1000 + deaths, $"{deaths} death(s): {string.Join("; ", _deaths)}"));
        long span = recent ? Math.Min(_now - _sessionStart, (long)WindowBuckets * BucketTicks) : _now - _sessionStart;
        return new MetricsReport(window, Math.Round(Math.Max(0, span) / 60.0, 1), Math.Round(total[(int)Metric.WallUs] / 1e6, 1),
            flags.OrderByDescending(f => f.Score).Take(10).Select(f => f.Text).ToList(), View(total), kinds, _deaths.ToList())
        {
            StopCauses = StopCauses(-1, recent).ToDictionary(c => c.Cause, c => c.Count),
            Gaps = Gaps(recent),
        };
    }

    /// <summary>One compact line for the client log: the window's totals and its flags.</summary>
    public string LogLine(string window = "10m")
    {
        var r = Report(window);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"[metrics] {window}: {r.Total.GetValueOrDefault("seconds"):0} s under AI control");
        foreach (var (kind, v) in r.Kinds.OrderByDescending(kv => kv.Value.GetValueOrDefault("ticks")).Take(6))
            sb.Append(CultureInfo.InvariantCulture, $"; {kind} {v.GetValueOrDefault("seconds"):0}s");
        sb.Append(" | gaps: ").Append(r.Gaps.LogText());
        sb.Append(" | flags: ").Append(r.Flags.Count == 0 ? "none" : string.Join(" | ", r.Flags));
        return sb.ToString();
    }

    private static readonly string[] Names = Enum.GetNames<Metric>().Select(n => char.ToLowerInvariant(n[0]) + n[1..]).ToArray();

    private static Dictionary<string, double> View(long[] v)
    {
        var d = new Dictionary<string, double>();
        for (int m = 0; m < M; m++)
        {
            if (v[m] == 0) continue;
            var metric = (Metric)m;
            switch (metric)
            {
                case Metric.WallUs: d["wallS"] = Math.Round(v[m] / 1e6, 1); break;
                case Metric.WalkedCt: d["walked"] = Math.Round(v[m] / 100.0); break;
                case Metric.StraightCt: d["straight"] = Math.Round(v[m] / 100.0); break;
                case Metric.RouteCt: d["route"] = Math.Round(v[m] / 100.0); break;
                default: d[Names[m]] = v[m]; break;
            }
        }
        long t = v[(int)Metric.Ticks];
        if (t > 0) d["seconds"] = Math.Round(t / 60.0, 1);
        Ratio(d, "slowPct", v[(int)Metric.SlowTicks], v[(int)Metric.PathTicks]);
        Ratio(d, "uptimePct", v[(int)Metric.AttackTicks], v[(int)Metric.HittableTicks]);
        Ratio(d, "dodgeNoAttackPct", v[(int)Metric.DodgeNoAttackTicks], v[(int)Metric.DodgeTicks]);
        Ratio(d, "dodgeHitPct", v[(int)Metric.DodgeHits], v[(int)Metric.Dodges]);
        Ratio(d, "deadSwingPct", v[(int)Metric.DeadSwings], v[(int)Metric.ToolSwings]);
        Ratio(d, "stillPct", v[(int)Metric.StillTicks], t);
        if (v[(int)Metric.StraightCt] > 0) d["walkPerStraight"] = Math.Round((double)v[(int)Metric.WalkedCt] / v[(int)Metric.StraightCt], 2);
        if (v[(int)Metric.RouteCt] > 0) d["walkPerRoute"] = Math.Round((double)v[(int)Metric.WalkedCt] / v[(int)Metric.RouteCt], 2);
        if (v[(int)Metric.PathTicks] >= 600) d["stopsPerMin"] = Math.Round(v[(int)Metric.Stops] * 3600.0 / v[(int)Metric.PathTicks], 1);
        return d;
    }

    private static void Ratio(Dictionary<string, double> d, string key, long part, long whole)
    {
        if (whole > 0) d[key] = Math.Round(Pct(part, whole), 1);
    }

    private static double Pct(long part, long whole) => whole <= 0 ? 0 : part * 100.0 / whole;

    // ---- flags: thresholds (tuned on engine scenarios; docs/FAST-DEV.md "Play metrics") ---------------------------

    public const double SlowPctFlag = 5, StopsPerMinFlag = 3, UptimePctFlag = 60, DodgeNoAttackPctFlag = 40,
        DodgeHitPctFlag = 40, DeadSwingPctFlag = 15, StillPctFlag = 30, WalkPerRouteFlag = 1.5,
        AirFlipsPerSFlag = 2;

    private void Flag(string kind, int k, long[] v, List<(double, string)> flags, bool recent = false)
    {
        long V(Metric m) => v[(int)m];
        void F(double score, string text, Metric ex) => flags.Add((score, text + Example(k, ex)));
        bool combatKind = kind is "attack" or "auto-defend";

        long path = V(Metric.PathTicks), slow = V(Metric.SlowTicks);
        if (path >= 300 && Pct(slow, path) >= SlowPctFlag)
            F(Pct(slow, path) / SlowPctFlag, $"{kind}: {Pct(slow, path):0}% of path ticks below half speed on flat ground ({slow} of {path})", Metric.SlowTicks);
        long stops = V(Metric.Stops);
        if (path >= 600 && stops >= 3 && stops * 3600.0 / path >= StopsPerMinFlag)
        {
            // The top two causes (StopCause): which step or event the walk stopped for.
            var causes = StopCauses(k, recent);
            string why = causes.Count == 0 ? "" : "; mostly " + string.Join(", ", causes.Take(2).Select(c => $"{c.Cause} {c.Count}"));
            F(stops * 3600.0 / path / StopsPerMinFlag, $"{kind}: {stops} full stops mid-path ({stops * 3600.0 / path:0.0} per minute of walking{why})", Metric.Stops);
        }
        long web = V(Metric.WebTicks);
        if (web >= 30) F(web / 30.0, $"{kind}: {web} ticks wading through cobwebs (speed ~1/3; any swing breaks one)", Metric.WebTicks);
        long over = V(Metric.Overshoots);
        if (over >= 2) F(over / 2.0, $"{kind}: {over} jumps climbed more than {OvershootTiles:0} tiles above both ends (wing time spent going up)", Metric.Overshoots);
        long air = V(Metric.AirTicks), flips = V(Metric.AirFlips);
        if (flips >= 10 && flips * 60.0 / Math.Max(1, air) >= AirFlipsPerSFlag)
            F(flips * 60.0 / air / AirFlipsPerSFlag, $"{kind}: {flips} Left/Right reversals in {air / 60.0:0} s airborne on paths (the sprite flutters)", Metric.AirFlips);
        long bumps = V(Metric.AirBumps);
        if (bumps >= 5) F(bumps / 5.0, $"{kind}: {bumps} wall/ceiling bumps in flight on paths", Metric.AirBumps);
        long sw = V(Metric.RouteSwitches), osc = V(Metric.Oscillations);
        if (osc >= 1) F(1.5 + osc, $"{kind}: {osc} route oscillation(s) A→B→A ({sw} switches in {V(Metric.Replans)} replans)", Metric.Oscillations);
        else if (sw >= 3) F(sw / 3.0, $"{kind}: {sw} route switches a few tiles in ({V(Metric.Replans)} replans)", Metric.RouteSwitches);
        long walked = V(Metric.WalkedCt), route = V(Metric.RouteCt);
        // Not for fights: attack's (and the defence's) dodging and strafing for minutes is no detour (seen in instance 0:
        // "attack: walked 12.8x the first planned route (3480 vs 272 tiles)" after a 4-minute pillar fight).
        if (!combatKind && route >= 3000 && (double)walked / route >= WalkPerRouteFlag)
            F((double)walked / route / WalkPerRouteFlag, $"{kind}: walked {(double)walked / route:0.0}x the first planned route ({walked / 100} vs {route / 100} tiles)", Metric.Replans);
        long stuck = V(Metric.StuckCancels);
        if (stuck >= 1) F(1 + stuck, $"{kind}: {stuck} task(s) cancelled as stuck (20 s without progress)", Metric.StuckCancels);

        long hit = V(Metric.HittableTicks), att = V(Metric.AttackTicks);
        if (hit >= 120 && Pct(att, hit) < UptimePctFlag)
            F(UptimePctFlag / Math.Max(5, Pct(att, hit)), $"{kind}: attack uptime {Pct(att, hit):0}% (hittable {hit} ticks, weapon used {att})", Metric.HittableTicks);
        long dodge = V(Metric.DodgeTicks), dna = V(Metric.DodgeNoAttackTicks);
        if (dodge >= 60 && dna >= 30 && Pct(dna, dodge) >= DodgeNoAttackPctFlag)
            F(Pct(dna, dodge) / DodgeNoAttackPctFlag, $"{kind}: {Pct(dna, dodge):0}% of dodge ticks without attacking a hittable enemy ({dna} of {dodge})", Metric.DodgeNoAttackTicks);
        long dodges = V(Metric.Dodges), dh = V(Metric.DodgeHits);
        if (dodges >= 3 && Pct(dh, dodges) >= DodgeHitPctFlag)
            F(Pct(dh, dodges) / DodgeHitPctFlag, $"{kind}: {dh} of {dodges} dodges still ended in a hit", Metric.DodgeHits);
        long cj = V(Metric.CeilingJumps);
        if (cj >= 3) F(cj / 3.0, $"{kind}: {cj} dodge jumps under a low ceiling (1-2 tiles above the head)", Metric.CeilingJumps);
        long hits = V(Metric.Hits);
        if (!combatKind && hits >= 3) F(hits / 3.0, $"{kind}: {hits} hits taken while not fighting ({V(Metric.ContactHits)} contact, {V(Metric.ProjectileHits)} projectile, {V(Metric.Damage)} damage)", Metric.Hits);
        long shaft = V(Metric.ShaftHits);
        if (shaft >= 2) F(shaft / 2.0, $"{kind}: {shaft} hits taken in a shaft (enemies dropping in?)", Metric.ShaftHits);

        long swings = V(Metric.ToolSwings), dead = V(Metric.DeadSwings);
        if (dead >= 6 && Pct(dead, swings) >= DeadSwingPctFlag)
            F(Pct(dead, swings) / DeadSwingPctFlag, $"{kind}: {dead} of {swings} tool swings did no damage", Metric.DeadSwings);
        long pl = V(Metric.PlaceableSwings);
        if (pl >= 1) F(1 + pl, $"{kind}: {pl} swing(s) with a placeable item at a solid block (not the pickaxe)", Metric.PlaceableSwings);
        long t = V(Metric.Ticks), still = V(Metric.StillTicks);
        if (still >= 600 && Pct(still, t) >= StillPctFlag)
            F(Pct(still, t) / StillPctFlag, $"{kind}: {Pct(still, t):0}% of ticks standing still with no input ({still / 60} s)", Metric.StillTicks);

        long full = V(Metric.DroppedFull);
        if (full >= 1) F(1 + full, $"{kind}: {full} item(s) left on the ground (inventory full)", Metric.DroppedFull);
        long left = V(Metric.LeftBehind);
        if (left >= 2) F(left / 2.0, $"{kind}: {left} task(s) ended with notable drops left lying near", Metric.LeftBehind);
        long cd = V(Metric.CraftDropped);
        if (cd >= 1) F(1 + cd, $"{kind}: {cd} crafted result(s) dropped (inventory full)", Metric.CraftDropped);
        long mp = V(Metric.Misplaced);
        if (mp >= 1) F(1 + mp, $"{kind}: {mp} block(s) placed above the row and mined again", Metric.Misplaced);
    }

    private string Example(int k, Metric m)
    {
        int i = k * M + (int)m;
        if (_exTick[i] <= 0) return "";
        long ago = Math.Max(0, _now - _exTick[i]) / 60;
        return $" (e.g. at ({_exX[i]},{_exY[i]}){(_exNote[i] is { } n ? " " + n : "")}, {(ago >= 60 ? $"{ago / 60}m{ago % 60:00}s" : $"{ago}s")} ago)";
    }
}

/// <param name="Window">"10m" (the last 10 minutes of play) or "session" (since the last reset).</param>
/// <param name="GameSeconds">Play time the window spans.</param>
/// <param name="WallSeconds">Wall-clock time of the sampled ticks (test instances run faster).</param>
/// <param name="Flags">The worst anomalies, worst first, each with an example position and when.</param>
/// <param name="Total">All kinds summed (derived percentages from the sums).</param>
/// <param name="Kinds">Per kind: the non-zero counters (camelCase <see cref="Metric"/> names; walked/straight/route in
/// tiles, wallS in seconds) plus derived values: seconds, slowPct, uptimePct, dodgeNoAttackPct, dodgeHitPct,
/// deadSwingPct, stillPct, walkPerStraight, walkPerRoute, stopsPerMin.</param>
public sealed record MetricsReport(string Window, double GameSeconds, double WallSeconds, List<string> Flags,
    Dictionary<string, double> Total, Dictionary<string, Dictionary<string, double>> Kinds, List<string> Deaths)
{
    /// <summary>Full stops mid-path by cause (all kinds): "replan" (a new path took over within the last half second),
    /// "after reflex" (a reflex had the controls just before), "torch" (the walk pauses to place one), "before Dig" /
    /// "before BuildPlatform" / ... (the next steps work a tile, a door, a rope, a hook), "Walk→Jump" (the step it
    /// stopped in and the next move of another kind), "path end" (the last steps of the path).</summary>
    public Dictionary<string, int> StopCauses { get; init; } = new();

    /// <summary>Gaps with no task between the end (or pause) of a plan / a single task and the next task start: the
    /// character waiting while the LLM thinks. chained = edit_plan appends that arrived while the plan still ran.</summary>
    public GapStats Gaps { get; init; } = new(new(0, 0, 0), new(0, 0, 0), 0);
}

/// <summary>Plan gaps (after a plan ended or paused), task gaps (after a task called on its own) and chained appends.</summary>
public sealed record GapStats(GapSeries Plan, GapSeries Task, int Chained)
{
    /// <summary>"plan 3 (median 4.2 s, total 13.1 s), task 20 (median 6.0 s, total 130.0 s), chained 5".</summary>
    public string LogText() => $"plan {Plan.Text()}, task {Task.Text()}, chained {Chained}";
}

/// <summary>A set of gaps: how many, their median and their total, in game seconds.</summary>
public sealed record GapSeries(int Count, double MedianS, double TotalS)
{
    public static GapSeries Of(IEnumerable<int> ticks)
    {
        var t = ticks.OrderBy(x => x).ToList();
        if (t.Count == 0) return new GapSeries(0, 0, 0);
        double median = t.Count % 2 == 1 ? t[t.Count / 2] : (t[t.Count / 2 - 1] + t[t.Count / 2]) / 2.0;
        return new GapSeries(t.Count, Math.Round(median / 60.0, 1), Math.Round(t.Sum(x => (long)x) / 60.0, 1));
    }

    public string Text() => Count == 0 ? "0" : string.Create(CultureInfo.InvariantCulture, $"{Count} (median {MedianS:0.0} s, total {TotalS:0.0} s)");
}

/// <summary>Stops the walk has to make (not counted as full stops mid-path).</summary>
public static class PlannedStop
{
    /// <summary>The body stands at (or within a tile of) the stand the next step works from: a dig, a build, a door, a
    /// rope or a hook starts from a standstill there, so coming to rest is the plan. (The stop used to be counted while
    /// the last walk step before the work was still the current one: in the real-terrain fuzz a quarter of all "full
    /// stops" were these.)</summary>
    /// <summary>Ticks after a work step ended during which a stop still belongs to it (the landing on the platform a
    /// climb just placed: a third of the "full stops" in the real-terrain fuzz).</summary>
    public const int AfterWorkTicks = 12;

    public static bool IsWork(Nav.MoveKind k) =>
        k is not (Nav.MoveKind.Walk or Nav.MoveKind.StepUp or Nav.MoveKind.Jump or Nav.MoveKind.Fall or Nav.MoveKind.DropThrough or Nav.MoveKind.Swim);

    public static bool BeforeWork(IEnumerable<Nav.PathStep> steps, int tx, int ty)
    {
        Nav.PathStep? cur = null;
        foreach (var s in steps)
        {
            if (cur == null)
            {
                cur = s;
                continue;
            }
            bool work = s.Kind is not (Nav.MoveKind.Walk or Nav.MoveKind.StepUp or Nav.MoveKind.Jump or Nav.MoveKind.Fall or Nav.MoveKind.DropThrough or Nav.MoveKind.Swim);
            return work && Math.Abs(cur.Value.Pos.X - tx) <= 1 && Math.Abs(cur.Value.Pos.Y - ty) <= 1;
        }
        return false;
    }
}

/// <summary>Names what a full stop mid-path is about, from the walk's state (pure; the host fills the inputs).</summary>
public static class StopCause
{
    public const int ReplanTicks = 30, ReflexTicks = 45, Lookahead = 3;

    /// <param name="ticksSincePlan">Ticks since the path being followed took over.</param>
    /// <param name="ticksSinceReflex">Ticks since a reflex last owned the controls.</param>
    /// <param name="torch">The walk is pausing to place a torch.</param>
    /// <param name="steps">The steps not yet done, the current one first.</param>
    public static string Of(int ticksSincePlan, int ticksSinceReflex, bool torch, IEnumerable<Nav.PathStep> steps)
    {
        if (torch) return "torch";
        if (ticksSinceReflex <= ReflexTicks) return "after reflex";
        if (ticksSincePlan <= ReplanTicks) return "replan";
        Nav.MoveKind? cur = null;
        int n = 0, left = 0;
        string? next = null;
        foreach (var s in steps)
        {
            left++;
            if (n == 0) cur = s.Kind;
            if (n++ > Lookahead) continue;
            if (next != null) continue;
            if (s.Kind is not (Nav.MoveKind.Walk or Nav.MoveKind.StepUp or Nav.MoveKind.Jump or Nav.MoveKind.Fall or Nav.MoveKind.DropThrough or Nav.MoveKind.Swim))
                next = "before " + s.Kind;
            else if (n > 1 && s.Kind != cur && s.Kind is not (Nav.MoveKind.Walk or Nav.MoveKind.StepUp)) next = $"{cur}→{s.Kind}";
        }
        if (cur == null) return "no path";
        if (next != null) return next;
        return left <= Lookahead + 1 ? "path end" : cur.Value.ToString();
    }
}

/// <summary>
/// Judges each tool swing, for <see cref="PlayMetrics.NoteToolSwing(bool, string?)"/>: a swing starts when the item
/// animation goes up with a tool in hand aimed at a tile, and is judged at the next swing's start (or
/// <see cref="JudgeTicks"/> later): effective when any update during it changed the tile under the cursor (recorded
/// damage up, the tile changed or vanished). Vanilla hits every <c>useTime</c> ticks at the cursor of that update,
/// independent of the animation (Nightmare Pickaxe: a hit every 15 ticks, an animation every 19), so the tile under
/// the cursor when the animation started is not the one to watch: seen in engine traces, a swing that started on the
/// update that broke the tile above and then hit the tile below was counted dead, once per dug tile at that phase.
/// A swing a reflex took over before it hit anything (auto-defend released "use", so vanilla's remaining hits never
/// come) is cut, not dead: no verdict. So is one whose hand another item took before it hit (passing fire inside a
/// digging task: a Musket shot is not a tool swing; instance 0: "dead tool swing (dig_column): Musket at (...) tile -1"):
/// only items with pickaxe / axe / hammer power are judged. A swing is counted for the kind that started it. Fed every tick. Pure.
/// </summary>
public sealed class SwingJudge
{
    public const int JudgeTicks = 40;
    private bool _open, _hit;
    private int _prevAnim, _age;
    private string? _owner;

    /// <summary>Is a swing being judged?</summary>
    public bool Open => _open;

    /// <summary>Who drove the swing of the last verdict (the kind it is counted for).</summary>
    public string? JudgedOwner { get; private set; }

    /// <summary>One tick, after a game update.</summary>
    /// <param name="itemAnimation">The player's item animation now.</param>
    /// <param name="tool">A pickaxe / axe / hammer is held.</param>
    /// <param name="target">The cursor tile the update used (null: none).</param>
    /// <param name="landed">That update changed the tile at <paramref name="target"/> (damage up, type changed,
    /// broken), compared with the same tile right before the update.</param>
    /// <param name="owner">Who drives the controls (the task kind, "auto-defend", ...).</param>
    /// <param name="reflex">A reflex (auto-defend, surfacing, ...) drives them, not a task.</param>
    /// <returns>The verdict of a swing that ended this tick (true = it did something), or null (none ended, or the
    /// one that ended was cut by a change of driver).</returns>
    /// <param name="weapon">A weapon without tool power is in the hand now (auto-defend's or passing fire's Musket).</param>
    public bool? Observe(int itemAnimation, bool tool, TilePoint? target, bool landed, string? owner, bool reflex = false,
        bool weapon = false)
    {
        bool started = tool && target != null && itemAnimation > _prevAnim;
        // Something that is not a tool was used (a weapon fired in passing): the tool swing under way was put away.
        bool otherUse = !tool && (weapon || itemAnimation > _prevAnim);
        _prevAnim = itemAnimation;
        bool? verdict = null;
        if (_open)
        {
            // A change seen on the update that restarted the animation belongs to the swing that is ending.
            if (landed && target != null) _hit = true;
            bool cut = !_hit && (otherUse || (reflex && !string.Equals(owner, _owner, StringComparison.Ordinal)));
            if (cut || started || ++_age > JudgeTicks)
            {
                _open = false;
                JudgedOwner = _owner;
                verdict = cut ? null : _hit;
                if (started) Start(landed: false, owner);
                return verdict;
            }
            return null;
        }
        // A fresh swing's first hit lands on its first update (toolTime was 0).
        if (started) Start(landed, owner);
        return null;
    }

    private void Start(bool landed, string? owner)
    {
        _open = true;
        _hit = landed;
        _age = 0;
        _owner = owner;
    }

    public void Reset()
    {
        _open = false;
        _prevAnim = 0;
    }
}

/// <summary>
/// "Hit in a shaft (enemies dropping in?)" for <see cref="PlayMetrics.NoteHit"/>: the body stands in a vertical passage
/// that is open above, and the hit came from above. Seen in game: the flag fired at surface town spots (between two
/// houses' closed doors, under a roof), where walls happened to stand on both sides of the body and goblins walked in on
/// the same level. Now all of these must hold:
/// <list type="bullet">
/// <item>walls on both sides of the body: at least 2 of the 3 body rows solid within 2 columns, left and right;</item>
/// <item>the walls go on above the head (at least 2 of the 3 rows above it, both sides): a passage, not a dip;</item>
/// <item>open above: nothing solid over the body within <see cref="OpenRows"/> rows (a roof stops anything dropping in);</item>
/// <item>the hitter was above the head (<c>fromAbove</c>: an NPC whose centre is above the body's top, a shot falling
/// from above).</item>
/// </list>
/// </summary>
public static class ShaftShape
{
    public const int OpenRows = 4;

    /// <param name="solid">Solid (not platform) tile at (x, y).</param>
    /// <param name="x">Feet-left column (the body is x..x+1).</param>
    /// <param name="y">Feet row (the body is y-2..y).</param>
    public static bool IsShaft(Func<int, int, bool> solid, int x, int y)
    {
        if (!Side(solid, x - 1, x - 2, y - 2, y) || !Side(solid, x + 2, x + 3, y - 2, y)) return false;
        if (!Side(solid, x - 1, x - 2, y - 5, y - 3) || !Side(solid, x + 2, x + 3, y - 5, y - 3)) return false;
        for (int r = y - 3; r >= y - 2 - OpenRows; r--)
            if (solid(x, r) || solid(x + 1, r)) return false;
        return true;
    }

    public static bool HitInShaft(Func<int, int, bool> solid, int x, int y, bool fromAbove) => fromAbove && IsShaft(solid, x, y);

    private static bool Side(Func<int, int, bool> solid, int a, int b, int top, int bottom)
    {
        int n = 0;
        for (int r = top; r <= bottom; r++)
            if (solid(a, r) || solid(b, r)) n++;
        return n >= 2;
    }
}
