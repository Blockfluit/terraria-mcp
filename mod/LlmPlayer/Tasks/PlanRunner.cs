using System.Text.Json;
using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Control;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// Glue for <see cref="CommandPlan"/>: run_plan / edit_plan / cancel_plan / resume_plan / get_plan, and set_reflexes
/// on_respawn (the same plan, started by a respawn). Ticked by <see cref="TaskHost"/> while the AI drives, before the
/// reflexes. Sends each step through the normal command table (same validation and control gates as an MCP call); a
/// step that starts a task becomes the runner's task as usual (reflexes, the stall watchdog and play metrics see the
/// real task), and the plan waits for its report. While a plan runs, get_task / get_state / the indicator show the
/// plan ("step k/n: move_to (…)") and the step tasks' task_finished events go out as plan_step events; the plan's
/// end (or pause) is the task_finished event.
/// A running plan ends on its first refused/failed step (unless that step's on_fail is "skip" or "pause"), a stop_on condition, a new task call (any task-starting
/// command or cancel_task from a client), cancel_plan, the user taking control, a death (the respawn plan restarts on
/// the next respawn) or leaving the world. A pause_on condition or a failed step guard pauses it instead: it stays
/// (get_plan, edit_plan) until resume_plan, cancel_plan, a new run_plan, the user taking control, a death or leaving
/// the world; other task calls meanwhile don't touch it (e.g. attack the zombie that paused it, then resume).
/// </summary>
public static class PlanRunner
{
    /// <summary>Step results longer than this (serialized) are left out of the report (e.g. set_reflexes' settings).</summary>
    private const int MaxResultChars = 600;

    private static CommandPlan? _plan;   // running or paused
    private static CommandPlan? _last;   // the last plan that ended (get_plan when none is active)
    private static bool _stopping;
    /// <summary>The last plan ran to its end and nothing started since: edit_plan append may continue it
    /// (<see cref="CommandPlan.GraceTicks"/>).</summary>
    private static bool _graceOpen;
    private static readonly RespawnWatch Watch = new();

    /// <summary>set_reflexes on_respawn: the steps run on every respawn ([] = none).</summary>
    public static IReadOnlyList<PlanStep> RespawnSteps { get; set; } = Array.Empty<PlanStep>();

    /// <summary>A plan is running (not paused).</summary>
    /// <summary>The running or paused plan (null when none): the on-screen queue list reads it.</summary>
    public static CommandPlan? Active => _plan;
    public static bool Running => _plan is { Running: true };
    public static bool Paused => _plan is { Paused: true };

    /// <summary>The plan is sending a step right now: a task it starts is the plan's, not a new task call.</summary>
    public static bool Dispatching { get; private set; }

    private static long Now => Main.GameUpdateCount;

    /// <summary>Where the running plan stands (wait_for_task's wake), or null when no plan runs.</summary>
    public static PlanMarks? Marks => _plan is { Running: true } a ? a.Marks() : null;

    /// <summary>The running plan as a task report (get_task current), or null.</summary>
    public static TaskReport? Report => _plan is { Running: true } a ? ReportOf(a) : null;

    /// <summary>get_plan: the active (running or paused) plan, else the last one, else null.</summary>
    public static object? View() => (_plan ?? _last) is { } a ? ViewOf(a, active: _plan != null) : null;

    private static object ViewOf(CommandPlan a, bool active) => new { Active = active, Plan = a.View(Brief), Progress = a.Progress(TaskHost.Runner.Current?.Progress) };

    private static TaskReport ReportOf(CommandPlan a) =>
        new(CommandPlan.DefaultName, a.Status, a.Running ? null : a.Reason, a.Progress(a.Running ? TaskHost.Runner.Current?.Progress : null), a.View(Brief));

    /// <summary>run_plan: replaces an active plan and a running task, sends the first steps now (instant ones run at
    /// once, up to the first that starts a task). Returns the plan's report when it already ended or paused.</summary>
    public static TaskReport? Start(CommandPlan plan, Player p)
    {
        if (_plan != null) Stop($"replaced by a new {plan.Name}");
        _graceOpen = false;
        if (!TaskHost.Runner.IsIdle) TaskHost.Cancel($"replaced by {CommandPlan.DefaultName}");
        plan.Begin(Signals(p, plan), Now);
        _plan = plan;
        LlmPlayerMod.Log($"plan {plan.Name}: {plan.Count} steps ({string.Join(", ", plan.Outcomes.Select(s => s.Method))})"
            + (plan.Stops.Count > 0 ? $", stop_on {string.Join(", ", plan.Stops)}" : "") + (plan.Pauses.Count > 0 ? $", pause_on {string.Join(", ", plan.Pauses)}" : ""));
        Advance(p);
        return _plan is { Running: true } ? null : ReportOf(plan);
    }

    /// <summary>Each tick while the AI drives (before reflexes and the task): the respawn plan, the conditions, then
    /// the next steps once the previous step's task has ended.</summary>
    internal static void Tick(Player p)
    {
        if (Watch.Tick(p.dead) && RespawnSteps.Count > 0)
            Start(new CommandPlan(null, RespawnSteps, null, respawn: true), p);
        if (_plan == null) return;
        if (p.dead)
        {
            Stop("player_died");
            return;
        }
        if (!_plan.Running) return;
        var a = _plan;
        a.Observe(Now);
        if (a.Stops.Count + a.Pauses.Count > 0 && a.CheckConditions(Signals(p, a)) is { } c)
        {
            string at = $"step {a.Current + 1}/{a.Count} {a.CurrentMethod}";
            if (c.Pause) PauseNow($"{c.Reason} (at {at})");
            else
            {
                a.MarkStoppedBy(c.Kind);
                Stop($"stopped at {at}: {c.Reason}");
            }
            return;
        }
        Advance(p);
    }

    /// <summary>End the active plan (no-op without one): a running step's task is cancelled with the same reason.</summary>
    public static void Stop(string reason)
    {
        if (_plan is not { } a) return;
        CancelStepTask(a, reason);
        a.Stop(reason, Now);
        Complete(a);
    }

    /// <summary>cancel_plan: now (cancel the step's task) or after the current step. Returns what happened.</summary>
    public static string CancelPlan(bool afterStep)
    {
        if (_plan is not { } a) throw new CommandError("no_plan", "no plan is running or paused");
        if (afterStep && a.Running && a.WaitingForTask)
        {
            a.CancelAfterCurrent(Now);
            return $"the plan ends after step {a.Current + 1}/{a.Count} ({a.CurrentMethod}) finishes";
        }
        Stop("cancel_plan");
        return "plan cancelled";
    }

    /// <summary>resume_plan: run a paused plan again from its paused step.</summary>
    public static object Resume(Player p)
    {
        if (_plan is not { Paused: true } a)
            throw new CommandError("no_plan", _plan != null ? "the plan is not paused (it is running)" : "no paused plan (get_plan shows the last one)");
        if (!TaskHost.Runner.IsIdle) TaskHost.Cancel($"replaced by {CommandPlan.DefaultName} (resume_plan)");
        a.Resume(Signals(p, a), Now);
        LlmPlayerMod.Log($"plan {a.Name} resumed at step {a.Current + 1}/{a.Count}");
        Advance(p);
        return new { Resumed = true, Task = CommandPlan.DefaultName, a.Version, Report = _plan is { Running: true } ? null : ReportOf(a) };
    }

    /// <summary>edit_plan on the active plan. A dropped running step's task is cancelled and the plan goes on. A plan
    /// that ran to its end within <see cref="CommandPlan.GraceTicks"/> with nothing started since is continued by an
    /// edit that adds steps (an append that was on its way while the last step finished).</summary>
    public static object Edit(PlanEdit edit, Player p)
    {
        if (_plan == null && _graceOpen && _last is { } ended && ended.CanContinue(Now))
            return Continue(ended, edit, p);
        if (_plan is not { } a)
            throw new CommandError("no_plan", "no plan is running or paused (get_plan shows the last one)"
                + (_last is { State: PlanState.Succeeded } l ? $"; the last one ended {Math.Round((Now - l.EndTick) / 60.0, 1)} s ago: start a new run_plan (append continues a plan only within {CommandPlan.GraceTicks / 60} s of its end, with no task started since)" : ""));
        bool chained = a.Running && (edit.Append?.Count > 0 || edit.Steps?.Count > 0);
        if (a.Edit(edit, Now, out bool dropped) is { } why)
        {
            if (why.StartsWith("version_conflict", StringComparison.Ordinal))
                throw new CommandError("version_conflict", $"{why}; the plan now: {WireProtocol.Serialize(ViewOf(a, true))}");
            throw new CommandError(ErrorCodes.BadParams, $"edit_plan: {why}");
        }
        LlmPlayerMod.Log($"plan {a.Name} edited -> version {a.Version}: {string.Join(", ", a.Outcomes.Select(o => $"{o.Method}:{o.Status}"))}");
        if (chained) PlayMetricsHost.M.NotePlanChained(Now); // steps queued before the plan ran dry (get_metrics gaps.chained)
        if (dropped)
        {
            CancelStepTask(a, $"edit_plan replaced step {a.Current + 1}", force: true);
            if (a.Running) Advance(p);
        }
        return new { Edited = true, a.Version, View = a.View(Brief) };
    }

    /// <summary>edit_plan on a plan that just ran to its end: it runs on as the same plan from the added steps.</summary>
    private static object Continue(CommandPlan a, PlanEdit edit, Player p)
    {
        long endedAgo = Now - a.EndTick;
        if (a.Continue(edit, Now, Signals(p, a)) is { } why)
        {
            if (why.StartsWith("version_conflict", StringComparison.Ordinal))
                throw new CommandError("version_conflict", $"{why}; the plan now: {WireProtocol.Serialize(ViewOf(a, false))}");
            throw new CommandError(ErrorCodes.BadParams, $"edit_plan: {why}");
        }
        if (!TaskHost.Runner.IsIdle) TaskHost.Cancel($"replaced by {CommandPlan.DefaultName} (edit_plan continued it)");
        _plan = a;
        _last = null;
        _graceOpen = false;
        string note = $"the plan had ended {Math.Round(endedAgo / 60.0, 1)} s ago: continued with the added steps";
        LlmPlayerMod.Log($"plan {a.Name} continued -> version {a.Version} ({note}): {string.Join(", ", a.Outcomes.Select(o => $"{o.Method}:{o.Status}"))}");
        Advance(p);
        return new { Edited = true, a.Version, Continued = note, View = a.View(Brief) };
    }

    /// <summary>A client started a task (not a plan step): a running plan gives way to it (a paused one stays).</summary>
    internal static void OnNewTask(string taskName)
    {
        if (!Dispatching) _graceOpen = false; // a task of its own: the ended plan is history
        if (!Running || Dispatching) return;
        // The new task replaces the step's task itself (TaskRunner.Start: "replaced"); end the plan first so that
        // report isn't taken as the step's outcome.
        var a = _plan!;
        a.Stop($"replaced by {taskName}", Now);
        Complete(a);
    }

    /// <summary>TaskHost's Finished handler: true when the report is a plan step's (sent as a plan_step event).</summary>
    internal static bool OnTaskFinished(TaskReport report)
    {
        if (_plan is not { } a || !(_stopping || a is { Running: true, WaitingForTask: true })) return false;
        int step = a.Current + 1;
        BridgeSystem.Emit("plan_step", new { Plan = a.Name, Step = step, Of = a.Count, Method = a.CurrentMethod, report.Name, report.Status, report.Reason });
        if (_stopping) return true;
        // A death fails or cancels the step's task: the plan ends with it (Tick: player_died), on_fail doesn't apply.
        var status = report.Status == GameTaskStatus.Failed && Main.LocalPlayer.dead ? GameTaskStatus.Cancelled : report.Status;
        a.TaskEnded(status, report.Reason, report.Result, Now);
        if (a.Done) Complete(a); // the step failed: the plan ends with it (a success sends the next step next tick)
        else NotePausedOnce(a);  // on_fail "pause"
        return true;
    }

    internal static void Reset()
    {
        _plan = null;
        Dispatching = _stopping = _graceOpen = false;
    }

    private static void CancelStepTask(CommandPlan a, string reason, bool force = false)
    {
        if (TaskHost.Runner.IsIdle || !(a.WaitingForTask || force)) return;
        _stopping = true;
        try { TaskHost.Cancel(reason); }
        finally { _stopping = false; }
    }

    private static void PauseNow(string reason)
    {
        if (_plan is not { Running: true } a) return;
        CancelStepTask(a, $"plan paused: {reason}");
        a.Pause(reason, Now);
        LlmPlayerMod.Log($"plan {a.Name} paused: {reason}");
        RecentEvents.Add($"{a.Name} paused: {reason} - edit_plan / resume_plan / cancel_plan", sticky: true);
        TaskHost.NotePlanFinished(ReportOf(a));
    }

    /// <summary>Send steps until one starts a task, one fails, a guard pauses the plan, or the plan is done.</summary>
    private static void Advance(Player p)
    {
        // Dead (a plan sent in the moment of a death): no step is sent (task tools refuse with player_dead); the next
        // tick ends the plan with player_died, like a death while it runs.
        if (p.dead) return;
        while (_plan is { Running: true, WaitingForTask: false } a)
        {
            if (a.Next(Now, (g, age) => g.Check(GuardViewOf(p, age))) is not { } step) break;
            Dispatch(a, step);
        }
        if (_plan is { Done: true } done) Complete(done);
        else if (_plan is { } paused) NotePausedOnce(paused); // a guard paused it inside Next, or a refused step with on_fail "pause"
    }

    /// <summary>The plan paused itself (a guard, a step's on_fail "pause"): log, recent event and the report, once per pause.</summary>
    private static void NotePausedOnce(CommandPlan paused)
    {
        if (!paused.Paused || _pauseNoted.Equals((paused, paused.Version, paused.PausedBy, paused.PauseCount))) return;
        _pauseNoted = (paused, paused.Version, paused.PausedBy, paused.PauseCount);
        LlmPlayerMod.Log($"plan {paused.Name} paused: {paused.PausedBy}");
        RecentEvents.Add($"{paused.Name} paused: {paused.PausedBy} - edit_plan / resume_plan / cancel_plan", sticky: true);
        TaskHost.NotePlanFinished(ReportOf(paused));
    }

    private static (CommandPlan?, int, string?, int) _pauseNoted;

    private static void Dispatch(CommandPlan a, PlanStep step)
    {
        var before = TaskHost.Runner.CurrentTask;
        object? result;
        Dispatching = true;
        try
        {
            using var doc = JsonDocument.Parse(step.ParamsJson);
            result = CommandRouter.Dispatch(step.Method, doc.RootElement.Clone());
        }
        catch (CommandError e)
        {
            a.Refused(e.Code, e.Message, Now);
            return;
        }
        catch (Exception e)
        {
            a.Refused("internal", $"{e.GetType().Name}: {e.Message}", Now);
            return;
        }
        finally { Dispatching = false; }
        var now = TaskHost.Runner.CurrentTask;
        if (now != null && !ReferenceEquals(now, before)) a.StartedTask(Now);
        else a.Instant(result, Now);
        if (a.IsRespawn) RecentEvents.Add($"on_respawn: {step.Method} {(a.WaitingForTask ? "started" : "done")}");
    }

    private static object? Brief(object? result)
    {
        if (result == null) return null;
        try
        {
            var text = WireProtocol.Serialize(result);
            return text.Length <= MaxResultChars ? result : $"({text.Length} chars, left out)";
        }
        catch (Exception) { return null; }
    }

    /// <summary>The plan ended: the report becomes get_task's lastFinished and the task_finished event.</summary>
    private static void Complete(CommandPlan a)
    {
        if (!ReferenceEquals(_plan, a)) return;
        _plan = null;
        _last = a;
        _graceOpen = a.Status == GameTaskStatus.Succeeded && !a.IsRespawn;
        RestoreAutoDefend(a);
        var report = ReportOf(a);
        LlmPlayerMod.Log($"plan {a.Name} {a.Status.ToString().ToLowerInvariant()}: {a.Reason}");
        if (a.IsRespawn || a.Status != GameTaskStatus.Succeeded)
            RecentEvents.Add($"{a.Name} {a.Status.ToString().ToLowerInvariant()}: {a.Reason}", sticky: a.Status == GameTaskStatus.Failed);
        TaskHost.NotePlanFinished(report);
    }

    /// <summary>A plan that switched auto-defend off itself and did not run to its end
    /// (<see cref="CommandPlan.LeftAutoDefendOff"/>): on again, with a sticky recent event.</summary>
    private static void RestoreAutoDefend(CommandPlan a)
    {
        var cfg = LlmPlayer.Config.LlmConfig.Current;
        if (a.Status == GameTaskStatus.Succeeded || cfg.AutoDefend || !a.LeftAutoDefendOff()) return;
        cfg.AutoDefend = true;
        string note = $"auto-defend switched back ON: {a.Name} turned it off and ended early ({a.Status.ToString().ToLowerInvariant()}); set_reflexes auto_defend:false outside a plan keeps it off";
        LlmPlayerMod.Log($"plan {a.Name}: {note}");
        RecentEvents.Add(note, sticky: true);
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "auto_defend_restored", Plan = a.Name, Message = note });
    }

    private static GuardView GuardViewOf(Player p, double ageS)
    {
        var (x, y) = StateReader.StandingTile(p);
        return new GuardView(p.statLifeMax2 > 0 ? (float)p.statLife / p.statLifeMax2 : 1, x, y, name => CountItem(p, name),
            WorldEventNames(), ageS);
    }

    private static int CountItem(Player p, string name)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
        {
            var it = p.inventory[i];
            if (!it.IsAir && string.Equals(it.Name, name, StringComparison.OrdinalIgnoreCase)) n += it.stack;
        }
        return n;
    }

    private static HashSet<string> WorldEventNames() =>
        StateReader.WorldEvents().Where(e => e != "rain").Select(e => e.Split(" (")[0]).ToHashSet();

    /// <summary>What the conditions see now (fair: own life and hits, the boss bars, world-event messages, the
    /// player's own inventory and hostiles on screen).</summary>
    /// <remarks>hostile_near counts only hostiles that can get at the player (<see cref="CombatKit.CanReach"/>: its
    /// body can reach it, it can shoot it, or it touched it lately), as auto-defend does: the real player's plans paused
    /// "for every slime or worm" behind a wall. Only hostiles within the plan's widest hostile_near are checked.</remarks>
    private static PlanSignals Signals(Player p, CommandPlan plan)
    {
        var bosses = new HashSet<string>();
        float? nearest = null;
        string? nearestName = null;
        float nearR = 0;
        foreach (var c in plan.Stops) if (c.Kind == StopCondition.HostileNear) nearR = Math.Max(nearR, c.Value);
        foreach (var c in plan.Pauses) if (c.Kind == StopCondition.HostileNear) nearR = Math.Max(nearR, c.Value);
        var screen = Visibility.Screen;
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0) continue;
            if (EntityReader.IsBoss(n)) bosses.Add(n.GivenOrTypeName); // the health bar shows every living boss
            if (nearR <= 0 || p.dead) continue;
            if (EntityReader.KindOf(n) != EntityKind.Hostile || !Visibility.IsEntityVisible(n, screen, p)) continue;
            float d = (n.Center - p.Center).Length() / 16f;
            if (d > nearR || (nearest is { } best && d >= best)) continue;
            if (!CombatKit.CanReach(p, n)) continue;
            nearest = d;
            nearestName = n.GivenOrTypeName;
        }
        return new PlanSignals(RecentEvents.HitCount, RecentEvents.LastHit, p.statLifeMax2 > 0 ? (float)p.statLife / p.statLifeMax2 : 1,
            bosses, WorldEventNames(), LlmPlayer.Inventory.InventorySpace.FullDrops, LlmPlayer.Inventory.InventorySpace.FreeSlots(p),
            nearest, nearestName, p.dead, !Main.dayTime, RecentEvents.DamageTaken);
    }
}
