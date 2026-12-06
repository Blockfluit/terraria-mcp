using System.Text.Json;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Control;
using LlmPlayer.Core.Tasks;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class CommandPlanTests
{
    private static readonly PlanStep A = new("set_reflexes", "{}"), B = new("move_to", "{\"x\":1,\"y\":2}"), C = new("mine", "{}"),
        D = new("wait", "{\"seconds\":1}");

    private static CommandPlan Plan(params PlanStep[] steps) => Plan(steps, null, null);

    private static CommandPlan Plan(PlanStep[] steps, string[]? stop, string[]? pause)
    {
        var p = new CommandPlan(null, steps, stop == null ? null : CommandPlan.ParseStops(stop, "stop_on", out _),
            pauses: pause == null ? null : CommandPlan.ParseStops(pause, "pause_on", out _));
        p.Begin(new PlanSignals(), 0);
        return p;
    }

    private static string[] Statuses(CommandPlan p) => p.Outcomes.Select(o => $"{o.Status}:{o.Method}").ToArray();

    [Fact]
    public void Steps_RunInOrder_InstantAtOnce_TasksUntilTheyEnd()
    {
        var p = Plan(A, B, C);
        Assert.Equal(A, p.Next(0));
        p.Instant(new { ok = 1 }, 0);
        Assert.Equal(B, p.Next(1));
        p.StartedTask(1);
        Assert.Null(p.Next(2)); // move_to still running
        Assert.Equal("step 2/3: move_to (walking)", p.Progress("walking"));
        p.TaskEnded(GameTaskStatus.Succeeded, null, null, 120);
        Assert.Equal(C, p.Next(121));
        p.StartedTask(121);
        p.TaskEnded(GameTaskStatus.Succeeded, "mined 3", null, 200);
        Assert.Null(p.Next(201));
        Assert.Equal(PlanState.Succeeded, p.State);
        Assert.Equal(new[] { "done:set_reflexes", "done:move_to", "done:mine" }, Statuses(p));
        Assert.Equal(2.0, p.Outcomes[1].Seconds);
    }

    [Fact]
    public void ARefusedOrFailedStep_FailsThePlanThere()
    {
        var p = Plan(A, B, C);
        p.Next(0);
        p.Instant(null, 0);
        p.Next(0);
        p.Refused("missing_item", "no Rope", 0);
        Assert.Equal(PlanState.Failed, p.State);
        Assert.Contains("step 2/3 move_to refused: missing_item: no Rope", p.Reason);
        Assert.Equal(new[] { "done:set_reflexes", "failed:move_to", "not_run:mine" }, Statuses(p));
        Assert.Equal(2, p.View().FailedStep);

        var q = Plan(B, C);
        q.Next(0);
        q.StartedTask(0);
        q.TaskEnded(GameTaskStatus.Failed, "unreachable", null, 10);
        Assert.Equal(PlanState.Failed, q.State);
        Assert.Contains("step 1/2 move_to failed: unreachable", q.Reason);
    }

    [Fact]
    public void Validate_RefusesNestingDevCommandsReadsAndLongPlans()
    {
        Assert.Null(CommandPlan.Validate(new[] { A, B, C }));
        Assert.NotNull(CommandPlan.Validate(new[] { new PlanStep("dev_setup", "{}") }));
        Assert.NotNull(CommandPlan.Validate(new[] { new PlanStep("run_plan", "{}") }));
        Assert.NotNull(CommandPlan.Validate(new[] { new PlanStep("get_state", "{}") }));
        Assert.NotNull(CommandPlan.Validate(Enumerable.Repeat(A, CommandPlan.MaxSteps + 1).ToList()));
        Assert.NotNull(CommandPlan.Validate(Array.Empty<PlanStep>()));
    }

    [Fact]
    public void ParseSteps_ReadsParamsGuardsAndRefusesBadShapes()
    {
        var json = JsonDocument.Parse("""
            [{"method":"move_to","params":{"x":3,"y":4},"when":{"life_above":0.5,"has_item":{"name":"Rope","count":20},"near":{"x":1,"y":2,"r":10},"max_age_s":60},"on_guard_fail":"skip"},
             {"method":"wait","params":{"seconds":2}}]
            """).RootElement;
        var steps = CommandPlan.ParseSteps(json, "run_plan", out var err);
        Assert.Null(err);
        Assert.Equal(2, steps!.Count);
        Assert.Equal("{\"x\":3,\"y\":4}", steps[0].ParamsJson);
        Assert.True(steps[0].SkipOnGuardFail);
        Assert.Equal(new StepGuard(0.5f, "Rope", 20, 1, 2, 10, null, 60), steps[0].When);
        Assert.Null(CommandPlan.ParseSteps(JsonDocument.Parse("[{\"params\":{}}]").RootElement, "run_plan", out err));
        Assert.Null(CommandPlan.ParseSteps(JsonDocument.Parse("[{\"method\":\"set_reflexes\",\"params\":{\"on_respawn\":[]}}]").RootElement, "x", out err));
        Assert.Contains("on_respawn", err);
        Assert.Null(CommandPlan.ParseSteps(JsonDocument.Parse("[{\"method\":\"wait\",\"when\":{\"bogus\":1}}]").RootElement, "x", out err));
        Assert.Contains("bogus", err);
        Assert.Null(CommandPlan.ParseSteps(JsonDocument.Parse("[{\"method\":\"wait\",\"on_guard_fail\":\"maybe\"}]").RootElement, "x", out err));
        // Unknown keys: in a step's params (checked against the tool's accepted list) and beside them (x/y outside params).
        Assert.Null(CommandPlan.ParseSteps(JsonDocument.Parse("[{\"method\":\"wait\",\"params\":{\"seconds\":1}},{\"method\":\"dig_shaft\",\"params\":{\"depth\":70}}]").RootElement, "run_plan", out err));
        Assert.StartsWith("run_plan: step 2 dig_shaft: unknown param(s) depth; dig_shaft accepts: ", err);
        Assert.Null(CommandPlan.ParseSteps(JsonDocument.Parse("[{\"method\":\"move_to\",\"x\":3,\"y\":4}]").RootElement, "run_plan", out err));
        Assert.Contains("unknown key 'x'", err);
    }

    [Fact]
    public void OnFailSkip_ARefusedInstantStepIsSkippedWithItsReason_AndThePlanGoesOn()
    {
        // The real case: a 12-step sell list where one item is "worth nothing" failed the whole plan.
        var sell = new PlanStep("sell", "{\"item\":\"Dirt Block\"}", OnFail: StepFail.Skip);
        var p = Plan(sell, sell with { ParamsJson = "{\"item\":\"Gel\"}" }, D);
        p.Next(0);
        p.Refused("nothing_to_sell", "Dirt Block is worth nothing", 0);
        Assert.Equal(PlanState.Running, p.State);
        Assert.NotNull(p.Next(0));
        p.Instant(new { sold = 3 }, 0);
        Assert.Equal(D, p.Next(0));
        p.StartedTask(0);
        p.TaskEnded(GameTaskStatus.Succeeded, null, null, 60);
        Assert.Null(p.Next(61));
        Assert.Equal(PlanState.Succeeded, p.State);
        Assert.Equal(new[] { "skipped:sell", "done:sell", "done:wait" }, Statuses(p));
        Assert.Equal("refused: nothing_to_sell: Dirt Block is worth nothing", p.Outcomes[0].Reason);
        Assert.Equal("2 of 3 steps done, 1 skipped (step 1 sell: refused: nothing_to_sell: Dirt Block is worth nothing)", p.Reason);
        var view = p.View();
        Assert.Null(view.FailedStep);
        Assert.Equal(new SkippedStep(1, "sell", "refused: nothing_to_sell: Dirt Block is worth nothing"), Assert.Single(view.Skipped!));
        Assert.Equal("skip", view.Steps[0].OnFail);
        Assert.Null(view.Steps[2].OnFail);
        Assert.Contains("\"skipped\":[{\"step\":1", WireProtocol.Serialize(view));
    }

    [Fact]
    public void OnFailSkip_AFailedTaskIsSkipped_ACancelledOneStillEndsThePlan()
    {
        var walk = B with { OnFail = StepFail.Skip };
        var p = Plan(walk, C);
        p.Next(0);
        p.StartedTask(0);
        p.TaskEnded(GameTaskStatus.Failed, "unreachable", null, 30);
        Assert.Equal("skipped:move_to", Statuses(p)[0]);
        Assert.Equal("failed: unreachable", p.Outcomes[0].Reason);
        Assert.Equal(C, p.Next(31));

        var q = Plan(walk, C);
        q.Next(0);
        q.StartedTask(0);
        q.TaskEnded(GameTaskStatus.Cancelled, "player_died", null, 30);
        Assert.Equal(PlanState.Failed, q.State);
        Assert.Equal(new[] { "failed:move_to", "not_run:mine" }, Statuses(q));
    }

    [Fact]
    public void OnFailPause_PausesAtTheStep_ResumeRunsItAgain()
    {
        var p = Plan(A, C with { OnFail = StepFail.Pause }, D);
        p.Next(0); p.Instant(null, 0);
        p.Next(0);
        p.Refused("not_visible", "tile (5,5) is not on screen", 0);
        Assert.Equal(PlanState.Paused, p.State);
        Assert.Contains("step 2/3 mine refused: not_visible", p.PausedBy);
        Assert.Equal(new[] { "done:set_reflexes", "pending:mine", "pending:wait" }, Statuses(p));
        Assert.True(p.Resume(new PlanSignals(), 10));
        Assert.Equal("mine", p.Next(10)!.Method);
        p.StartedTask(10);
        p.TaskEnded(GameTaskStatus.Failed, "no pickaxe", null, 20);
        Assert.Equal(PlanState.Paused, p.State);
        Assert.Equal(2, p.PauseCount);
        Assert.Contains("step 2/3 mine failed: no pickaxe", p.PausedBy);
    }

    [Fact]
    public void OnFail_DefaultStop_AndParse()
    {
        var steps = CommandPlan.ParseSteps(JsonDocument.Parse(
            "[{\"method\":\"sell\",\"on_fail\":\"skip\"},{\"method\":\"wait\"},{\"method\":\"craft\",\"on_fail\":\"pause\"},{\"method\":\"mine\",\"on_fail\":\"stop\"}]").RootElement,
            "run_plan", out var err);
        Assert.Null(err);
        Assert.Equal(new[] { StepFail.Skip, StepFail.Stop, StepFail.Pause, StepFail.Stop }, steps!.Select(s => s.OnFail));
        // The plan-level default applies to steps without their own.
        steps = CommandPlan.ParseSteps(JsonDocument.Parse("[{\"method\":\"sell\"},{\"method\":\"sell\",\"on_fail\":\"stop\"}]").RootElement,
            "run_plan", out _, defaultOnFail: StepFail.Skip);
        Assert.Equal(new[] { StepFail.Skip, StepFail.Stop }, steps!.Select(s => s.OnFail));
        Assert.Null(CommandPlan.ParseSteps(JsonDocument.Parse("[{\"method\":\"sell\",\"on_fail\":\"ignore\"}]").RootElement, "run_plan", out err));
        Assert.Contains("on_fail must be", err);
    }

    [Fact]
    public void ManySkippedSteps_TheReasonListsTheFirstFew()
    {
        var sell = new PlanStep("sell", "{}", OnFail: StepFail.Skip);
        var p = Plan(Enumerable.Repeat(sell, 6).ToArray());
        for (int i = 0; i < 6; i++) { p.Next(0); p.Refused("missing_item", "none", 0); }
        Assert.Null(p.Next(0));
        Assert.Equal(PlanState.Succeeded, p.State);
        Assert.StartsWith("0 of 6 steps done, 6 skipped (step 1 sell: refused: missing_item: none; ", p.Reason);
        Assert.EndsWith("; +2 more)", p.Reason);
        Assert.Equal(6, p.View().Skipped!.Count);
    }

    [Fact]
    public void LeftAutoDefendOff_WhenThePlanEndsBeforeItsOwnSwitchBackOn()
    {
        // The real case: on_respawn [auto_defend off, move_to, auto_defend on] replaced by a new plan after step 1.
        var off = new PlanStep("set_reflexes", "{\"auto_defend\":false}");
        var on = new PlanStep("set_reflexes", "{\"auto_defend\":true,\"weapon\":\"Musket\"}");
        var p = Plan(off, B, on);
        Assert.False(p.LeftAutoDefendOff()); // nothing ran yet
        p.Next(0); p.Instant(null, 0);
        p.Next(0); p.StartedTask(0);
        Assert.True(p.LeftAutoDefendOff());
        p.Stop("replaced by a new run_plan", 10);
        Assert.True(p.LeftAutoDefendOff());

        var done = Plan(off, on);
        done.Next(0); done.Instant(null, 0);
        done.Next(0); done.Instant(null, 0);
        Assert.False(done.LeftAutoDefendOff()); // switched back on by itself

        var failed = Plan(off, B); // the walk fails: the plan ended abnormally with the defence off
        failed.Next(0); failed.Instant(null, 0);
        failed.Next(0); failed.StartedTask(0);
        failed.TaskEnded(GameTaskStatus.Failed, "unreachable", null, 5);
        Assert.Equal(PlanState.Failed, failed.State);
        Assert.True(failed.LeftAutoDefendOff());

        var other = Plan(new PlanStep("set_reflexes", "{\"quick_heal_threshold\":0.5}"), B, on);
        other.Next(0); other.Instant(null, 0);
        other.Stop("cancel_plan", 5);
        Assert.False(other.LeftAutoDefendOff()); // it never switched it off
    }

    [Fact]
    public void DamageAboveAndHitsAbove_CountFromTheStartOrResume()
    {
        var p = Plan(new[] { B, C }, null, new[] { "damage_above:50", "hits_above:3" });
        p.Begin(new PlanSignals(Hits: 10, Damage: 400), 0);
        p.Next(0);
        p.StartedTask(0);
        Assert.Null(p.CheckConditions(new PlanSignals(Hits: 13, Damage: 450))); // 3 hits, 50 damage: not above
        var hits = p.CheckConditions(new PlanSignals(Hits: 14, Damage: 420, LastHit: "5 damage from Blue Slime"));
        Assert.Equal("hits_above", hits?.Kind);
        Assert.Contains("4 hits taken (> 3)", hits?.Reason);
        var dmg = p.CheckConditions(new PlanSignals(Hits: 11, Damage: 451));
        Assert.Equal("damage_above", dmg?.Kind);
        Assert.Contains("51 damage taken (> 50)", dmg?.Reason);
        Assert.True(dmg?.Pause);
        p.Pause(dmg!.Value.Reason, 10);
        p.Resume(new PlanSignals(Hits: 11, Damage: 451), 20);
        Assert.Null(p.CheckConditions(new PlanSignals(Hits: 12, Damage: 480))); // counts again from the resume
        Assert.Equal(new[] { "damage_above:50", "hits_above:3" }, p.View().PauseOn);
    }

    [Theory]
    [InlineData("damage_above:80", true)]
    [InlineData("hits_above:5", true)]
    [InlineData("damage_above", false)]
    [InlineData("damage_above:0", false)]
    [InlineData("hits_above:x", false)]
    [InlineData("hit", true)]
    [InlineData("life_below:0.5", true)]
    [InlineData("hostile_near:12", true)]
    [InlineData("boss", true)]
    [InlineData("life_below:2", false)]
    [InlineData("hostile_near:0", false)]
    [InlineData("hit:3", false)]
    [InlineData("sneeze", false)]
    public void StopConditions_Parse(string text, bool ok) => Assert.Equal(ok, StopCondition.Parse(text, out _) != null);

    [Fact]
    public void StopConditions_EdgeTriggeredOnesCompareWithTheStart()
    {
        var p = new CommandPlan(null, new[] { B }, CommandPlan.ParseStops(new[] { "hit", "boss", "event", "night", "hostile_near:10", "life_below:0.5", "inventory_full" }, "s", out _));
        p.Begin(new PlanSignals(Hits: 3, Bosses: new[] { "King Slime" }, Events: new[] { "blood moon" }, Night: true), 0);
        var calm = new PlanSignals(Hits: 3, Bosses: new[] { "King Slime" }, Events: new[] { "blood moon" }, Night: true, NearestHostile: 20);
        Assert.Null(p.CheckConditions(calm));
        Assert.Equal("hit", p.CheckConditions(calm with { Hits = 4 })?.Kind);
        Assert.Contains("12 damage", p.CheckConditions(calm with { Hits = 4, LastHit = "12 damage from Zombie" })?.Reason);
        Assert.Contains("Eye of Cthulhu", p.CheckConditions(calm with { Bosses = new[] { "King Slime", "Eye of Cthulhu" } })?.Reason);
        Assert.Contains("goblin army", p.CheckConditions(calm with { Events = new[] { "blood moon", "goblin army" } })?.Reason);
        Assert.Equal("hostile_near", p.CheckConditions(calm with { NearestHostile = 7, NearestHostileName = "Zombie" })?.Kind);
        Assert.Equal("life_below", p.CheckConditions(calm with { LifeFraction = 0.4f })?.Kind);
        Assert.Equal("inventory_full", p.CheckConditions(calm with { FullDrops = 1 })?.Kind);
        Assert.Null(p.CheckConditions(calm with { Night = true }));
    }

    [Fact]
    public void PauseCondition_PausesAndTheStepRunsAgainOnResume()
    {
        var p = Plan(new[] { B, C }, null, new[] { "hit" });
        p.Next(0);
        p.StartedTask(0);
        var c = p.CheckConditions(new PlanSignals(Hits: 1));
        Assert.True(c?.Pause);
        p.Pause(c!.Value.Reason, 30);
        Assert.Equal(PlanState.Paused, p.State);
        Assert.Equal(GameTaskStatus.Paused, p.Status);
        Assert.Equal("pending:move_to", Statuses(p)[0]);
        Assert.Null(p.Next(31));
        Assert.True(p.Resume(new PlanSignals(Hits: 1), 40));
        Assert.Null(p.CheckConditions(new PlanSignals(Hits: 1))); // the new baseline: the old hit doesn't count
        Assert.Equal(B, p.Next(41));
    }

    [Fact]
    public void StopRunningStep_MarksStoppedAndTheRestNotRun()
    {
        var p = Plan(B, C);
        p.Next(0);
        p.StartedTask(0);
        p.Stop("replaced by attack", 5);
        Assert.Equal(PlanState.Cancelled, p.State);
        Assert.Equal(new[] { "stopped:move_to", "not_run:mine" }, Statuses(p));
    }

    [Fact]
    public void Guards_SkipOrPause()
    {
        var stale = new PlanStep("mine", "{}", new StepGuard(MaxAgeS: 10), SkipOnGuardFail: true);
        var needsRope = new PlanStep("move_to", "{}", new StepGuard(HasItem: "Rope", HasItemCount: 5));
        var p = Plan(B, stale, needsRope, D);
        string? Check(StepGuard g, double age) => g.Check(new GuardView(1, 0, 0, _ => 2, Array.Empty<string>(), age));
        p.Next(0, Check);
        p.StartedTask(0);
        p.TaskEnded(GameTaskStatus.Succeeded, null, null, 900); // 15 s later: mine is stale
        Assert.Null(p.Next(900, Check));
        Assert.Equal(PlanState.Paused, p.State); // skipped mine, then the rope guard paused it
        Assert.Equal(new[] { "done:move_to", "skipped:mine", "pending:move_to", "pending:wait" }, Statuses(p));
        Assert.Contains("stale", p.Outcomes[1].Reason);
        Assert.Contains("has 2 Rope, needs 5", p.PausedBy);
    }

    [Fact]
    public void GuardChecks()
    {
        var v = new GuardView(0.4f, 10, 20, n => n == "Rope" ? 30 : 0, new[] { "blood moon" }, 5);
        Assert.NotNull(new StepGuard(LifeAbove: 0.5f).Check(v));
        Assert.Null(new StepGuard(HasItem: "Rope", HasItemCount: 30).Check(v));
        Assert.NotNull(new StepGuard(NearX: 30, NearY: 20, NearR: 5).Check(v));
        Assert.Null(new StepGuard(NearX: 14, NearY: 22, NearR: 5).Check(v));
        Assert.NotNull(new StepGuard(NotEvent: "blood").Check(v));
        Assert.NotNull(new StepGuard(NotEvent: "any").Check(v));
        Assert.Null(new StepGuard(MaxAgeS: 5).Check(v));
    }

    [Fact]
    public void Edit_PendingStepsWhileAStepRuns_KeepsTheRunningStep()
    {
        var p = Plan(A, B, C);
        p.Next(0); p.Instant(null, 0);
        p.Next(0); p.StartedTask(0); // step 2 running
        Assert.Null(p.Edit(new PlanEdit(1, ReplaceFrom: 3, Steps: new[] { D, D }), 10, out bool dropped));
        Assert.False(dropped);
        Assert.True(p.WaitingForTask);
        Assert.Equal(2, p.Version);
        Assert.Equal(new[] { "done:set_reflexes", "running:move_to", "pending:wait", "pending:wait" }, Statuses(p));
        Assert.Equal(new[] { 1, 2, 3, 4 }, p.Outcomes.Select(o => o.Step));
    }

    [Fact]
    public void Edit_ReplacingTheRunningStep_DropsIt()
    {
        var p = Plan(B, C);
        p.Next(0); p.StartedTask(0);
        Assert.Null(p.Edit(new PlanEdit(1, ReplaceFrom: 1, Steps: new[] { D }), 10, out bool dropped));
        Assert.True(dropped);
        Assert.False(p.WaitingForTask);
        Assert.Equal(new[] { "pending:wait" }, Statuses(p));
        Assert.Equal(D, p.Next(11));
    }

    [Fact]
    public void Edit_RemoveInsertAppendAndConditions()
    {
        var p = Plan(A, B, C, D);
        p.Next(0); p.Instant(null, 0); // at step 2, not running
        Assert.Null(p.Edit(new PlanEdit(1, InsertAt: 2, Steps: new[] { D }, Remove: new[] { 3 }, Append: new[] { A },
            StopOn: CommandPlan.ParseStops(new[] { "hit" }, "s", out _)), 0, out _));
        Assert.Equal(new[] { "set_reflexes", "wait", "move_to", "wait", "set_reflexes" }, p.Outcomes.Select(o => o.Method));
        Assert.Equal("hit", p.Stops.Single().Kind);
    }

    [Fact]
    public void Edit_RefusesStaleVersionsDoneStepsAndBadCombos()
    {
        var p = Plan(A, B, C);
        p.Next(0); p.Instant(null, 0);
        p.Next(0); p.StartedTask(0);
        Assert.StartsWith("version_conflict", p.Edit(new PlanEdit(7, Append: new[] { D }), 0, out _));
        Assert.Contains("outside", p.Edit(new PlanEdit(1, Remove: new[] { 1 }), 0, out _));
        Assert.Contains("outside", p.Edit(new PlanEdit(1, InsertAt: 2, Steps: new[] { D }), 0, out _)); // before the running step
        Assert.Contains("not both", p.Edit(new PlanEdit(1, ReplaceFrom: 3, InsertAt: 3, Steps: new[] { D }), 0, out _));
        Assert.Contains("need steps", p.Edit(new PlanEdit(1, ReplaceFrom: 3), 0, out _));
        Assert.NotNull(p.Edit(new PlanEdit(1, Append: new[] { new PlanStep("dev_setup", "{}") }), 0, out _));
        Assert.Equal(1, p.Version);
        p.Stop("x", 0);
        Assert.NotNull(p.Edit(new PlanEdit(1, Append: new[] { D }), 0, out _));
    }

    [Fact]
    public void Edit_AppendAfterTheLastStepFinished_KeepsThePlanGoing()
    {
        var p = Plan(B);
        p.Next(0); p.StartedTask(0);
        p.TaskEnded(GameTaskStatus.Succeeded, null, null, 5); // not yet noticed by Next
        Assert.Null(p.Edit(new PlanEdit(1, Append: new[] { D }), 5, out _));
        Assert.Equal(D, p.Next(6));
    }

    [Fact]
    public void CancelAfterCurrent_EndsOnceTheStepIsDone()
    {
        var p = Plan(B, C);
        p.Next(0); p.StartedTask(0);
        Assert.False(p.CancelAfterCurrent(1));
        Assert.Contains("[cancel_plan", p.Progress(null));
        p.TaskEnded(GameTaskStatus.Succeeded, null, null, 10);
        Assert.Null(p.Next(11));
        Assert.Equal(PlanState.Cancelled, p.State);
        Assert.Equal(new[] { "done:move_to", "not_run:mine" }, Statuses(p));
    }

    [Fact]
    public void RespawnWatch_FiresOnTheFirstAliveTickAfterDeath()
    {
        var w = new RespawnWatch();
        Assert.False(w.Tick(false));
        Assert.False(w.Tick(true));
        Assert.True(w.Tick(false));
        Assert.False(w.Tick(false));
    }

    [Fact]
    public void View_SerializesStepsAndState()
    {
        var p = Plan(A, B);
        p.Next(0); p.Instant(new { started = false }, 0);
        var json = LlmPlayer.Core.Bridge.WireProtocol.Serialize(p.View());
        Assert.Contains("\"state\":\"running\"", json);
        Assert.Contains("\"version\":1", json);
        Assert.Contains("\"status\":\"done\"", json);
        Assert.DoesNotContain("source", json, StringComparison.OrdinalIgnoreCase);
    }
}

public class ClientPolicyTests
{
    [Theory]
    [InlineData(true, ClientRole.Unknown, "move_to", ClientVerdict.Allow)]
    [InlineData(false, ClientRole.Read, "get_state", ClientVerdict.Allow)]
    [InlineData(false, ClientRole.Read, "check_biome", ClientVerdict.Allow)]
    [InlineData(false, ClientRole.Read, "check_bridge", ClientVerdict.Allow)]
    [InlineData(false, ClientRole.Read, "move_to", ClientVerdict.Refuse)]
    [InlineData(false, ClientRole.Read, "dev_setup", ClientVerdict.Refuse)]
    [InlineData(false, ClientRole.Unknown, "get_task", ClientVerdict.Allow)]
    [InlineData(false, ClientRole.Unknown, "request_control", ClientVerdict.Promote)]
    [InlineData(false, ClientRole.Control, "move_to", ClientVerdict.Promote)]
    public void Decide(bool controller, ClientRole role, string method, ClientVerdict want) =>
        Assert.Equal(want, ClientPolicy.Decide(controller, role, method));

    [Fact]
    public void ParseHello()
    {
        Assert.Equal(ClientRole.Read, ClientPolicy.ParseHello(JsonDocument.Parse("{\"role\":\"read\"}").RootElement, out _));
        Assert.Equal(ClientRole.Control, ClientPolicy.ParseHello(JsonDocument.Parse("{\"role\":\"control\"}").RootElement, out _));
        Assert.Null(ClientPolicy.ParseHello(JsonDocument.Parse("{}").RootElement, out var err));
        Assert.NotNull(err);
    }
}
