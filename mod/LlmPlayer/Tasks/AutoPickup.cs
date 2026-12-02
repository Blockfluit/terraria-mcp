using LlmPlayer.Bridge;
using LlmPlayer.Control;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Inventory;
using LlmPlayer.Observe;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// The auto-pickup reflex (set_reflexes <c>auto_pickup</c>, default off with an empty list): the LLM's standing order
/// for drops worth a short detour, e.g. coins and hearts. Decisions in Core's <see cref="DropRules"/>:
/// <list type="bullet">
/// <item>Only while a walking/working task runs (<see cref="DropRules.PausableTasks"/>), at a natural pause: standing on
/// the ground, no swing in progress, no other reflex driving (a fight's end is the usual moment). Never during a boss
/// fight, with a visible hostile within <see cref="DropRules.HostileClearTiles"/>, within 3 s of a hit or below half
/// life.</item>
/// <item>Only visible drops on the list (<see cref="DropRules.Wanted"/>), within the radius, that fit (it never trashes
/// anything; a wanted drop that doesn't fit is reported), not thrown away on purpose, and not already in vanilla's grab
/// range.</item>
/// <item>Only with a safe route there AND back (<see cref="Drops.Route"/>: no digging/building, Pathfinder safety)
/// estimated at most max_detour_s; a task spends at most <see cref="DropRules.TaskBudgetDetours"/> × that in all.</item>
/// <item>The detour pauses the task like auto-defend does (it isn't ticked), walks to the item, waits for vanilla's
/// grab, walks back to the tile it left, then lets the task resume. A reflex that takes over meanwhile (a fight) ends
/// the detour. Hard time cap: 2 × max_detour_s + 2 s.</item>
/// </list>
/// Emits <c>reflex {kind: "auto_pickup"}</c> / <c>"auto_pickup_skip"</c>, recent events, and the task's finish note
/// "auto-picked up: …". Main thread only.
/// </summary>
public static class AutoPickup
{
    public static AutoPickupSettings Settings { get; set; } = new();

    private const int CheckEveryTicks = 20, GrabWaitTicks = 90, MaxRouteChecks = 3;

    private static object? _task;
    private static double _secondsUsed;
    private static readonly List<string> Picked = new(), Skipped = new();
    private static readonly Dictionary<int, int> SkipMemory = new(); // item index -> type, never retried this task
    private static int _checkIn;

    // The running detour.
    private static bool _active, _back, _wasClose;
    private static int _target = -1, _targetType, _ticks, _waitTicks, _deadline;
    private static string _targetName = "";
    private static int _targetStack;
    private static TilePoint _origin;
    private static MoveToTask? _move;

    /// <summary>True while a detour owns the controls.</summary>
    public static bool Active => _active;

    /// <summary>One tick (TaskHost, after the other reflexes). <paramref name="reflexOwns"/>: another reflex drives
    /// this tick (a detour in progress ends). Returns true when the detour owns the controls (skip the task).</summary>
    public static bool Tick(Player p, IGameTask<GameCtx>? task, bool reflexOwns)
    {
        if (!ReferenceEquals(task, _task))
        {
            if (_active) End(p, null);
            _task = task;
            _secondsUsed = 0;
            Picked.Clear();
            Skipped.Clear();
            _skipCount = 0;
            SkipMemory.Clear();
            _checkIn = CheckEveryTicks;
        }
        if (reflexOwns)
        {
            // The other reflex has set this tick's controls already: keep them (an emergency item's "use").
            if (_active) End(p, "interrupted by another reflex", keepControls: true);
            return false;
        }
        if (_active) return Continue(p);
        if (!Settings.Active || task == null) return false;
        if (--_checkIn > 0) return false;
        _checkIn = CheckEveryTicks;

        var ctx = new DetourContext(task.Name, TaskPhases.Of(task) == TaskPhase.Busy, AnyBoss(), Reflexes.Defending || Reflexes.Surfacing,
            HostileNear(p), CombatKit.TicksSinceHurt, p.statLifeMax2 > 0 ? (double)p.statLife / p.statLifeMax2 : 0,
            Standing(p), _secondsUsed);
        var gate = DropRules.MayDetour(Settings, ctx);
        if (gate != null) return false;

        var drops = Drops.Visible(p, Settings.Radius)
            .Where(d => !(SkipMemory.TryGetValue(d.Index, out int t) && t == Main.item[d.Index].type))
            .Where(d => !Main.item[d.Index].beingGrabbed && !Drops.InGrabRange(p, Main.item[d.Index]))
            .ToList();
        if (!p.lavaImmune && drops.Count > 0)
        {
            // Never into lava for a drop (seen in play: coins in a small pool, ~8 climb-outs, 400 -> 102 life).
            var grid = new GameTileGrid(p);
            foreach (var (i, f) in drops.Where(d => DropRules.InLava(grid, d.Facts.X, d.Facts.Y)).ToList())
            {
                if (DropRules.Wanted(Settings, f)) Skip(i, f, "lies in or next to lava (no lava immunity)");
                drops.RemoveAll(d => d.Index == i);
            }
        }
        foreach (var (i, f) in drops)
            if (!f.Fits && DropRules.Wanted(Settings, f)) Skip(i, f, "inventory full (free a slot with drop_item trash, or pick_up_items with trash)");
        var byId = drops.ToDictionary(d => d.Facts.Id, d => d.Index);
        int checks = 0;
        bool waiting = false;
        foreach (var f in DropRules.Candidates(Settings, drops.Select(d => d.Facts)))
        {
            if (checks++ >= MaxRouteChecks) break;
            int i = byId[f.Id];
            // Checked off the game thread (Drops.TryRoute): queue every candidate's check, decide in order once known.
            if (Drops.TryRoute(p, i) is not { } route)
            {
                waiting = true;
                continue;
            }
            if (waiting) continue; // a better candidate is still being checked
            if (DropRules.RouteVerdict(Settings, route) is { } why)
            {
                Skip(i, f, why);
                continue;
            }
            Start(p, i, f, route);
            return Continue(p);
        }
        if (waiting) _checkIn = 2;
        return false;
    }

    private static void Start(Player p, int i, DropFacts f, DropRoute route)
    {
        var it = Main.item[i];
        _active = true;
        _back = false;
        _wasClose = false;
        _target = i;
        _targetType = it.type;
        _targetName = it.Name;
        _targetStack = it.stack;
        _ticks = _waitTicks = 0;
        _deadline = (int)((2 * Settings.MaxDetourSeconds + 2) * 60);
        _origin = Drops.Here(p);
        var (x, y) = EntityReader.TileOf(it);
        _move = new MoveToTask(new TilePoint(x, y), allowDig: false, allowBuild: false, tolerance: 0, name: "auto_pickup")
        {
            GoalSet = Drops.GrabStands(p, it),
        };
        ControlState.Pending = default;
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "auto_pickup_start", Item = f.Name, f.Stack, f.X, f.Y, Estimate = Math.Round(route.Seconds, 1), Paused = TaskHost.Runner.Current?.Name });
    }

    private static bool Continue(Player p)
    {
        var ctx = GameCtx.ForLocalPlayer();
        _ticks++;
        bool there = Main.item[_target].active && Main.item[_target].type == _targetType;
        if (!_back)
        {
            if (!there)
            {
                if (_wasClose) NotePicked(p);
                else SkipMemory[_target] = _targetType; // despawned or merged: nothing to report
                GoBack(ctx);
            }
            else if (Main.item[_target].beingGrabbed || Drops.InGrabRange(p, Main.item[_target]))
            {
                _wasClose = true;
                StopMove(ctx);
                ControlState.Pending = default;
                if (++_waitTicks > GrabWaitTicks) { SkipCurrent("it didn't come in"); GoBack(ctx); }
                return true;
            }
            else if (_ticks > _deadline / 2 + 60)
            {
                SkipCurrent($"not reached within {(_deadline / 2 + 60) / 60} s");
                GoBack(ctx);
            }
            else if (_move != null && _move.Tick(ctx) != GameTaskStatus.Running)
            {
                string why = _move.Reason ?? "walk ended short";
                _move = null;
                if (!Drops.InGrabRange(p, Main.item[_target])) { SkipCurrent(why); GoBack(ctx); }
            }
            return true;
        }
        if (_ticks > _deadline || _move == null || _move.Tick(ctx) != GameTaskStatus.Running)
        {
            End(p, null);
            return false;
        }
        return true;
    }

    private static void GoBack(GameCtx ctx)
    {
        StopMove(ctx);
        _back = true;
        _move = new MoveToTask(_origin, allowDig: false, allowBuild: false, tolerance: 0, name: "auto_pickup");
    }

    private static void NotePicked(Player p)
    {
        string what = _targetStack > 1 ? $"{_targetName} x{_targetStack}" : _targetName;
        Picked.Add(what);
        double s = Math.Round(_ticks / 60.0, 1);
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "auto_pickup", Item = _targetName, Stack = _targetStack, Seconds = s, Paused = TaskHost.Runner.Current?.Name });
        RecentEvents.Add($"auto-pickup: picked up {what} ({s:0.#} s out)");
    }

    private static void SkipCurrent(string why)
    {
        var (x, y) = Main.item[_target].active ? EntityReader.TileOf(Main.item[_target]) : (0, 0);
        SkipMemory[_target] = _targetType;
        Report(_targetName, x, y, why);
    }

    private static void Skip(int i, DropFacts f, string why)
    {
        SkipMemory[i] = Main.item[i].type;
        Report(f.Stack > 1 ? $"{f.Name} x{f.Stack}" : f.Name, f.X, f.Y, why);
    }

    private static void Report(string name, int x, int y, string why)
    {
        string line = $"{name} at ({x},{y}): {why}";
        if (Skipped.Count < 8) Skipped.Add(line);
        _skipCount++;
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "auto_pickup_skip", Item = name, X = x, Y = y, Why = why });
        RecentEvents.Add($"auto-pickup skipped {line}");
    }

    /// <summary>End the detour (the task resumes next tick).</summary>
    /// <summary>End a detour now (the emergency item takes the hand before it presses "use").</summary>
    public static void Interrupt(Player p, string why)
    {
        if (_active) End(p, $"interrupted by {why}");
    }

    private static void End(Player p, string? why, bool keepControls = false)
    {
        var ctx = GameCtx.ForLocalPlayer();
        if (!_back && why != null && _target >= 0) SkipCurrent(why);
        StopMove(ctx);
        _secondsUsed += _ticks / 60.0;
        _active = false;
        _target = -1;
        if (!keepControls) ControlState.Pending = default;
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "auto_pickup_end", Seconds = Math.Round(_ticks / 60.0, 1), Resumed = TaskHost.Runner.Current?.Name });
    }

    private static void StopMove(GameCtx ctx)
    {
        _move?.OnCancel(ctx);
        _move = null;
    }

    /// <summary>Forget everything (driver change, world unload).</summary>
    public static void Reset()
    {
        if (_active && Main.LocalPlayer is { active: true } p) End(p, null);
        _active = false;
        _task = null;
        Picked.Clear();
        Skipped.Clear();
        _skipCount = 0;
        SkipMemory.Clear();
    }

    /// <summary>The finished task's note: "auto-picked up: …; auto-pickup skipped: …". Null when nothing happened.
    /// <paramref name="skips"/>: how many skips there were (a run_plan step folds them into one short drop line and
    /// passes <paramref name="listSkips"/> false).</summary>
    public static string? FinishNote(out int skips, bool listSkips = true)
    {
        var parts = new List<string>();
        skips = _skipCount;
        if (Picked.Count > 0) parts.Add($"auto-picked up: {string.Join(", ", Picked)} ({_secondsUsed:0.#} s of detours)");
        if (listSkips && Skipped.Count > 0) parts.Add($"auto-pickup skipped: {string.Join("; ", Skipped.Take(4))}");
        Picked.Clear();
        Skipped.Clear();
        _skipCount = 0;
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    private static int _skipCount;

    /// <summary>The paused task's progress while a detour runs.</summary>
    public static string? ProgressView(string? progress) =>
        _active ? PauseNote.Format($"auto-pickup ({_targetName})", null, _ticks, progress) : progress;

    private static bool Standing(Player p) =>
        p.velocity.Y == 0f && !p.wet && p.itemAnimation == 0 && p.grappling[0] < 0;

    private static bool AnyBoss()
    {
        foreach (var n in Main.npc)
            if (n.active && n.life > 0 && EntityReader.IsBoss(n)) return true;
        return false;
    }

    private static bool HostileNear(Player p) =>
        EntityReader.ReadAll(p, DropRules.HostileClearTiles).Any(e => e.Kind == EntityKind.Hostile);
}
