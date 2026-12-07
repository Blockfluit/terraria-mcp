using LlmPlayer.Bridge;
using LlmPlayer.Control;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Control;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;
using Terraria.ModLoader;

namespace LlmPlayer.Tasks;

/// <summary>What a task sees each tick. Rebuilt every tick (the grid snapshots the screen rect for fair vision).</summary>
public sealed class GameCtx
{
    public required Player Player { get; init; }
    public required GameTileGrid Grid { get; init; }

    public static GameCtx ForLocalPlayer()
    {
        var p = Main.LocalPlayer;
        return new GameCtx { Player = p, Grid = new GameTileGrid(p) };
    }
}

/// <summary>
/// Runs at most one task (Core <see cref="TaskRunner{TCtx}"/>) on the main thread:
/// <list type="bullet">
/// <item>Ticks once per game update (BridgeSystem.Tick) and only while the AI drives.</item>
/// <item>Resets <see cref="ControlState.Pending"/> whenever no task runs, so a finished task never leaves keys held.</item>
/// <item>Cancels the task when the driver changes (reason = the change's reason, e.g. "user_input", "left_world") and
/// on world unload.</item>
/// <item>Death ends every task (reason "player_died"): the Kill hook (<see cref="NoteDeath"/>), and each tick a task
/// that runs while dead or was started in an earlier life is cancelled (<see cref="TaskRunner{TCtx}.EndIfDead"/>);
/// <see cref="Start"/> refuses while dead (player_dead).</item>
/// <item>Emits <c>task_finished</c> with the report; the indicator shows "&lt;name&gt; (&lt;progress&gt;)".</item>
/// </list>
/// Tasks write <see cref="ControlState.Pending"/> themselves; a task can run another as a sub-task by calling its
/// Tick/OnCancel directly (see <see cref="MoveToTask"/>).
/// </summary>
public sealed class TaskHost : ModSystem
{
    public static TaskRunner<GameCtx> Runner { get; private set; } = new();

    /// <summary>Start a task, cancelling the running one with reason "replaced". Main thread only. Any other task than
    /// open_chest closes an open chest first (vanilla would close it anyway once the player walks out of reach).</summary>
    /// <exception cref="CommandError">player_dead: the player is dead (a task started now would run on into the next
    /// life and walk the respawned body back; the on_respawn plan starts its steps after the respawn).</exception>
    public static void Start(IGameTask<GameCtx> task)
    {
        if (Main.LocalPlayer is { dead: true })
            throw new CommandError(ErrorCodes.PlayerDead, "the player is dead: wait for the respawn (get_state life > 0), then decide again " +
                "from where the player respawned (set_reflexes on_respawn runs steps right after a respawn)");
        if (task is not OpenChestTask && Main.LocalPlayer is { } p) Interact.ChestAccess.Close(p);
        PlanRunner.OnNewTask(task.Name); // a client's task call ends a running plan (a plan's own steps don't)
        Runner.Start(task, GameCtx.ForLocalPlayer()); // finishes the old task first (its full-inventory note included)
        LlmPlayer.Inventory.InventorySpace.BeginTask();
    }

    /// <summary>The local player died: whatever task runs (sub-walks included) ends, cancelled with "player_died".</summary>
    public static void NoteDeath() => Runner.NoteDeath(GameCtx.ForLocalPlayer());

    /// <summary>Cancel the running task (no-op when idle). Returns the cancelled task's name, or null.</summary>
    public static string? Cancel(string reason)
    {
        var name = Runner.Current?.Name;
        if (name != null) Runner.Cancel(reason, GameCtx.ForLocalPlayer());
        ControlState.Pending = default;
        return name;
    }

    /// <summary>The last finished task or plan (get_task lastFinished): a plan's report once it ends or pauses.</summary>
    public static TaskReport? LastFinished { get; private set; }

    /// <summary>What runs now: the running plan (its progress shows the step's task), else the task.</summary>
    public static TaskReport? CurrentReport => PlanRunner.Report ?? Runner.Current;

    /// <summary>The last action call that started no task (sell, craft, equip, drop_item, set_reflexes, …), while it is
    /// newer than <see cref="LastFinished"/>; null otherwise. Seen in the real game: "wait_for_task after an instant
    /// action returned the previous task's stale report" as if it were that action's. get_task reports it and
    /// wait_for_task then answers "no task running" with the earlier report marked as such.</summary>
    public static string? InstantSinceFinished { get; private set; }

    private static readonly HashSet<string> PlanCalls = new(StringComparer.Ordinal) { "run_plan", "resume_plan", "edit_plan", "cancel_plan", "cancel_task" };

    /// <summary>An action command returned (CommandRouter). <paramref name="before"/>: the task running before it.</summary>
    internal static void NoteAction(string method, object? before)
    {
        if (PlanRunner.Dispatching || PlanCalls.Contains(method)) return; // plan steps and plan calls report through the plan
        var now = Runner.CurrentTask;
        bool started = now != null && !ReferenceEquals(now, before);
        if (started || now != null) InstantSinceFinished = null; // a task runs: its report comes next
        else InstantSinceFinished = method;
    }

    /// <summary>A plan ended or paused: its report is the last finished one and the task_finished event.</summary>
    internal static void NotePlanFinished(TaskReport report)
    {
        InstantSinceFinished = null;
        LastFinished = report;
        PlayMetricsHost.M.NoteTopLevelEnd(plan: true, Main.GameUpdateCount); // plan gaps (get_metrics gaps)
        BridgeSystem.Emit("task_finished", report);
    }

    public override void Load()
    {
        Runner = new TaskRunner<GameCtx>();
        Runner.Finished += OnFinished;
        Runner.FinishNote = FinishNote; // "inventory full: … not picked up", "left behind: …", "auto-picked up: …"
        Runner.ProgressView = pr => LacewingNote(AutoPickup.ProgressView(Reflexes.ProgressView(pr))); // "paused: auto-defend vs Eater of Souls (12 s) | …" 
        ControlState.Changed += OnDriverChanged;
        ControlState.TaskLabel = Label;
        BridgeSystem.Tick += OnTick;
    }

    public override void Unload()
    {
        Runner = new TaskRunner<GameCtx>();
        PlanRunner.Reset();
        LastFinished = null;
        PathOverlayState.Clear();
    }

    public override void OnWorldUnload()
    {
        if (Main.LocalPlayer != null) PlanRunner.Stop("left_world");
        PlanRunner.Reset();
        if (!Runner.IsIdle && Main.LocalPlayer != null) Cancel("left_world");
        Reflexes.Reset(null);
        AutoPickup.Reset();
        PathOverlayState.Clear();
    }

    /// <summary>What every finished task's reason ends with: items left because the inventory is full, other notable
    /// drops left lying within 12 tiles (the LLM decides whether to fetch them), and the auto-pickup reflex's doings.</summary>
    /// A run_plan step gets one short drop line instead (counts and the top 2: the full notes in every step made each
    /// plan reply ~2.5k tokens in real play).
    private static string? FinishNote()
    {
        bool step = PlanRunner.Running;
        string? full = LlmPlayer.Inventory.InventorySpace.FinishNote();
        string? auto = AutoPickup.FinishNote(out int skips, listSkips: !step);
        var notes = new[]
        {
            full,
            LeftBehind(step ? LlmPlayer.Inventory.Drops.StepDropLine(skips) : LlmPlayer.Inventory.Drops.LeftBehindNote()),
            auto,
        }.Where(n => !string.IsNullOrEmpty(n)).ToList();
        return notes.Count == 0 ? null : string.Join("; ", notes);
    }

    private static string? LeftBehind(string? note)
    {
        if (note != null) PlayMetricsHost.M.NoteLeftBehind();
        return note;
    }

    /// <summary>
    /// One writer of <see cref="ControlState.Pending"/> per tick: <see cref="Reflexes"/> run first (quick-heal never
    /// touches controls); if auto-defend owns the controls the task is not ticked this tick (paused, not cancelled),
    /// otherwise the task ticks; with neither, keys are released.
    /// </summary>
    private static void OnTick()
    {
        if (Main.gameMenu || Main.LocalPlayer is not { active: true } p) return;
        if (ControlState.Driver != Driver.Ai) { PlanRunner.Stop("user_input"); return; }
        using (Perf.Measure("host.play_metrics")) PlayMetricsHost.Sample(p, Runner.CurrentTask, _reflexOwned); // what the last update did (get_metrics)
        // Structural: no task outlives its life (a death the Kill hook missed, a task started while dead).
        if (Runner.EndIfDead(p.dead, GameCtx.ForLocalPlayer())) ControlState.Pending = default;
        using (Perf.Measure("host.plan")) PlanRunner.Tick(p); // run_plan / on_respawn: conditions, next steps
        bool reflexOwnsControls;
        using (Perf.Measure("host.reflexes")) reflexOwnsControls = Reflexes.Tick(p, Runner.CurrentTask);
        // Auto-pickup detours (set_reflexes auto_pickup) pause the task like auto-defend; any other reflex ends one.
        using (Perf.Measure("host.auto_pickup"))
            if (AutoPickup.Tick(p, Runner.CurrentTask, reflexOwnsControls)) reflexOwnsControls = true;
        if (!reflexOwnsControls && !Runner.IsIdle)
        {
            using var s = Perf.Measure(Perf.Name("task:", Runner.CurrentTask?.Name ?? "?"));
            Runner.Tick(GameCtx.ForLocalPlayer());
        }
        // A wait whose time is up ends even while a reflex holds it (it touches no controls then): defending nonstop
        // from a bunker kept a 30 s wait running for 10+ minutes.
        else if (Runner.CurrentTask is WaitTask { Expired: true }) Runner.Tick(GameCtx.ForLocalPlayer());
        if (!reflexOwnsControls && !Runner.IsIdle) CutWebOnBody(p);
        using (Perf.Measure("host.inventory_space"))
            if (!Runner.IsIdle) LlmPlayer.Inventory.InventorySpace.Tick(p);
        using (Perf.Measure("host.stall_check")) CheckStalled(p, reflexOwnsControls);
        _reflexOwned = reflexOwnsControls;
        if (Runner.IsIdle && !reflexOwnsControls)
        {
            ControlState.Pending = default;
            PathOverlayState.Clear();
        }
        using (Perf.Measure("host.play_metrics_after")) PlayMetricsHost.AfterControls(p); // the cursor tile before the update (get_metrics)
    }

    /// <summary>
    /// A cobweb on the body while the task's controls leave the hand free (waiting for a plan, looking around, walking a
    /// step that doesn't swing) and a pickaxe or axe is in hand: swing at it. The walk's own look-ahead
    /// (<see cref="Core.Nav.PathFollower"/>) cuts the webs on its way; this covers every phase without a path. Seen in
    /// game: "explore_caves: 416 ticks wading through cobwebs", most of them not on a walk step that swings. The held
    /// item is only switched after <see cref="WebIdleTicks"/> idle ticks in a web (a task that holds a torch or a
    /// platform is about to use it).
    /// </summary>
    public const int WebIdleTicks = 8;
    private static int _webIdle;

    private static void CutWebOnBody(Player p)
    {
        var intent = ControlState.Pending;
        if (intent.UseItem || intent.Interact != null || intent.Hook)
        {
            _webIdle = 0;
            return;
        }
        var held = p.HeldItem;
        bool tool = held != null && !held.IsAir && (held.pick > 0 || held.axe > 0);
        if (!tool && (!Observe.PlayMetricsHost.TouchesWeb(p) || ++_webIdle < WebIdleTicks || p.itemAnimation > 0 || p.itemTime > 0)) return;
        if (!tool)
        {
            // Hands idle in a web for a while with something else held (a torch after placing one, the weapon after a
            // fight): take the pickaxe. Not at once: a task that just selected an item uses it within a tick or two.
            int slot = HeldItemLease.BestPickaxe(p);
            if (slot < 0) return;
            p.selectedItem = slot;
            return;
        }
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        int y0 = (int)(p.position.Y / 16f), y1 = (int)((p.position.Y + p.height - 1) / 16f);
        for (int y = y1; y >= y0; y--)
            for (int x = x0; x <= x1; x++)
            {
                if (!WorldGen.InWorld(x, y) || Main.tile[x, y] is not { HasTile: true } t || t.TileType != Terraria.ID.TileID.Cobweb) continue;
                if (Safety.Protection.IsProtected(x, y) || !ToolReach.InReach(p, p.selectedItem, x, y)) continue;
                intent.UseItem = true;
                intent.CursorTile = new Core.Grid.TilePoint(x, y);
                intent.ClearWeb = true;
                ControlState.Pending = intent;
                return;
            }
    }

    private static readonly StallWatchdog Watchdog = new();
    private static bool _reflexOwned;

    /// <summary>
    /// Stop a task that has made no progress for 20 s (<see cref="StallWatchdog"/>): no new progress message, no new
    /// tile stood on, no inventory change. wait and fish are exempt. The report's reason starts with "stuck:".
    /// </summary>
    private static void CheckStalled(Player p, bool paused)
    {
        if (Runner.CurrentTask is not { } task || task is WaitTask or FishTask) // fish: bites can take 20+ s; max_seconds bounds it
        {
            Watchdog.Reset();
            return;
        }
        var (x, y) = StateReader.StandingTile(p);
        if (!Watchdog.Tick(task, task.Progress, x, y, InventorySignature(p), paused)) return;
        string at = task.Progress is { } pr ? $" (at \"{pr}\")" : "";
        LlmPlayerMod.Log($"watchdog: {task.Name} stuck{at}");
        PlayMetricsHost.M.NoteStuck();
        Cancel($"stuck: no progress for {Watchdog.IdleSeconds} s{at}; try another approach or target");
        Watchdog.Reset();
    }

    private static long InventorySignature(Player p)
    {
        long h = 17;
        for (int i = 0; i < 58; i++)
        {
            var it = p.inventory[i];
            h = h * 31 + (it.IsAir ? 0 : it.type * 1000L + it.stack);
        }
        return h;
    }

    private static void OnDriverChanged(Driver d, string reason)
    {
        if (d != Driver.User) return;
        PlanRunner.Stop(reason);
        Cancel(reason);
        PlayMetricsHost.M.NoteGapAbort(); // the user plays now: no gap to measure
        if (Main.LocalPlayer is { active: true } pl) Interact.ChestAccess.Close(pl); // hand back with no chest left open
        Reflexes.Reset(Main.LocalPlayer is { active: true } p ? p : null);
        AutoPickup.Reset();
    }

    private static void OnFinished(TaskReport report)
    {
        PlayMetricsHost.NoteFinished(report);
        InstantSinceFinished = null;
        LastFinished = report;
        if (PlanRunner.OnTaskFinished(report)) return; // plan steps: plan_step events
        PlayMetricsHost.M.NoteTopLevelEnd(plan: false, Main.GameUpdateCount); // task gaps (get_metrics gaps)
        BridgeSystem.Emit("task_finished", report);
    }

    /// <summary>Every task's progress warns while a Prismatic Lacewing is in view (killing it summons the Empress).</summary>
    private static string? LacewingNote(string? progress) =>
        CombatKit.VisibleLacewing(Main.LocalPlayer) is { } l
            ? (progress != null ? progress + "; " : "") + Core.Combat.LacewingGuard.Warning(l.X, l.Y) : progress;

    private static string? Label() =>
        CurrentReport is { } c ? (c.Progress is { } p ? $"{c.Name} ({p})" : c.Name) : null;
}

/// <summary>The path the overlay draws (main thread only; set by the movement task that owns the follower).</summary>
public static class PathOverlayState
{
    public static Core.Nav.PathFollower? Follower { get; private set; }

    /// <param name="newWalk">The first plan of a walk (a new goal): adds to the run's route instead of counting as a
    /// replan (play metrics).</param>
    public static void Set(Core.Nav.PathFollower? follower, bool newWalk = false)
    {
        if (follower != null && !ReferenceEquals(follower, Follower)) PlayMetricsHost.NotePlan(follower, Follower, newWalk); // route switches
        Follower = follower;
    }

    /// <summary>A walk set aside for a moment (attack dodging or kiting between legs of its walk): the overlay and the
    /// play metrics see no path meanwhile; <see cref="Resume"/> puts the same follower back without counting a plan.</summary>
    public static void Suspend(Core.Nav.PathFollower follower)
    {
        if (ReferenceEquals(Follower, follower)) Follower = null;
    }

    public static void Resume(Core.Nav.PathFollower follower) => Follower = follower;

    public static void Clear()
    {
        if (Follower != null) PlayMetricsHost.NoteDropped(Follower);
        Follower = null;
    }
}
