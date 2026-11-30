using LlmPlayer.Core.Control;
using LlmPlayer.Core.Observe;
using LlmPlayer.Core.Tasks;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Thinking ahead: wait_for_task's wake on a running plan, appends that chain on while the last step runs, the
/// grace window that continues a plan that just ended, and the gap metrics that show whether it works.</summary>
public class PlanThinkAheadTests
{
    private static readonly PlanStep W1 = new("wait", "{\"seconds\":1}"), M = new("move_to", "{\"x\":1,\"y\":2}"),
        C = new("craft", "{\"item\":\"Torch\"}");

    private static CommandPlan Plan(params PlanStep[] steps)
    {
        var p = new CommandPlan(null, steps);
        p.Begin(new PlanSignals(), 0);
        return p;
    }

    /// <summary>Run the step that is due as a task until <paramref name="end"/>.</summary>
    private static void RunTask(CommandPlan p, long start, long end)
    {
        Assert.NotNull(p.Next(start));
        p.StartedTask(start);
        p.TaskEnded(GameTaskStatus.Succeeded, null, null, end);
    }

    private static string[] Statuses(CommandPlan p) => p.Outcomes.Select(o => $"{o.Status}:{o.Method}").ToArray();

    [Fact]
    public void AppendWhileTheLastStepRuns_ChainsOnWithoutAStop()
    {
        var p = Plan(W1, M, W1);
        RunTask(p, 0, 60);
        RunTask(p, 61, 200);
        Assert.Equal(W1, p.Next(201)); // the last step starts
        p.StartedTask(201);
        Assert.Null(p.Edit(new PlanEdit(1, Append: new[] { C, M }), 230, out bool dropped));
        Assert.False(dropped);              // the running step goes on
        Assert.True(p.WaitingForTask);
        Assert.Equal(PlanState.Running, p.State);
        p.TaskEnded(GameTaskStatus.Succeeded, null, null, 260);
        Assert.Equal(C, p.Next(261));       // straight on: no end, no gap
        Assert.Equal(PlanState.Running, p.State);
        p.Instant(null, 261);
        RunTask(p, 261, 400);
        Assert.Null(p.Next(401));
        Assert.Equal(PlanState.Succeeded, p.State);
        Assert.Equal(new[] { "done:wait", "done:move_to", "done:wait", "done:craft", "done:move_to" }, Statuses(p));
        var v = p.View();
        Assert.Equal(4.4, v.Steps[3].At);   // started 261 ticks after the plan began
        Assert.Equal(3.4, v.Steps[2].At);
    }

    [Fact]
    public void AppendToAPendingTail_NeverInterruptsTheRunningStep()
    {
        var p = Plan(M, W1);
        Assert.Equal(M, p.Next(0));
        p.StartedTask(0);
        Assert.Null(p.Edit(new PlanEdit(1, Append: new[] { C }), 10, out bool dropped));
        Assert.False(dropped);
        Assert.True(p.WaitingForTask);
        Assert.Equal("running", p.Outcomes[0].Status);
        Assert.Equal(3, p.Count);
    }

    [Fact]
    public void GraceWindow_AnAppendJustAfterTheEnd_ContinuesTheSamePlan()
    {
        var p = Plan(W1, W1);
        RunTask(p, 0, 60);
        RunTask(p, 61, 120);
        Assert.Null(p.Next(121));
        Assert.Equal(PlanState.Succeeded, p.State);
        Assert.True(p.CanContinue(121 + CommandPlan.GraceTicks));
        Assert.False(p.CanContinue(122 + CommandPlan.GraceTicks));

        Assert.Null(p.Continue(new PlanEdit(1, Append: new[] { M }), 200, new PlanSignals(Hits: 5)));
        Assert.Equal(PlanState.Running, p.State);
        Assert.Equal(2, p.Version);
        Assert.Equal(1, p.Continued);
        Assert.Equal(M, p.Next(200));
        p.StartedTask(200);
        // the edge-triggered conditions start from the continue: 5 hits before it don't count
        Assert.Null(new StopCondition(StopCondition.Hit).Check(new PlanSignals(Hits: 5), new PlanSignals(Hits: 5)));
        p.TaskEnded(GameTaskStatus.Succeeded, null, null, 300);
        Assert.Null(p.Next(301));
        Assert.Equal(PlanState.Succeeded, p.State);
        Assert.Equal(new[] { "done:wait", "done:wait", "done:move_to" }, Statuses(p));
    }

    [Fact]
    public void GraceWindow_RefusesLateOrFailedPlansAndEditsThatAddNothing()
    {
        var late = Plan(W1);
        RunTask(late, 0, 60);
        late.Next(61);
        Assert.Contains("append continues it within 5 s", late.Continue(new PlanEdit(1, Append: new[] { M }), 61 + CommandPlan.GraceTicks + 1, new PlanSignals()));
        Assert.Equal(PlanState.Succeeded, late.State);

        var failed = Plan(W1, M);
        failed.Next(0);
        failed.Refused("bad_params", "nope", 0);
        Assert.Equal("the plan has ended", failed.Continue(new PlanEdit(1, Append: new[] { M }), 10, new PlanSignals()));

        var nothing = Plan(W1);
        RunTask(nothing, 0, 60);
        nothing.Next(61);
        Assert.NotNull(nothing.Continue(new PlanEdit(1, StopOn: Array.Empty<StopCondition>()), 70, new PlanSignals()));
        Assert.Equal(PlanState.Succeeded, nothing.State);

        // a bad edit (version conflict) leaves the plan ended, as it was
        var conflict = Plan(W1);
        RunTask(conflict, 0, 60);
        conflict.Next(61);
        string? reason = conflict.Reason;
        Assert.StartsWith("version_conflict", conflict.Continue(new PlanEdit(7, Append: new[] { M }), 70, new PlanSignals()));
        Assert.Equal(PlanState.Succeeded, conflict.State);
        Assert.Equal(reason, conflict.Reason);
        Assert.True(conflict.CanContinue(70));
    }

    [Fact]
    public void Marks_CountFinishedAndPendingSteps()
    {
        var p = Plan(W1, M, W1);
        Assert.Equal(new PlanMarks(0, 0, 3), p.Marks());
        RunTask(p, 0, 60);
        Assert.Equal(new PlanMarks(0, 1, 2), p.Marks());
        p.Next(61);
        p.StartedTask(61);
        Assert.Equal(new PlanMarks(0, 1, 1), p.Marks()); // step 2 runs, step 3 left to start
    }

    [Theory]
    [InlineData(null, "task_done")]
    [InlineData("", "task_done")]
    [InlineData("step_done", "step_done")]
    [InlineData("Steps_Left:1", "steps_left:1")]
    [InlineData("plan_paused", "plan_paused")]
    public void Wake_Parses(string? text, string want)
    {
        Assert.Equal(want, PlanWake.Parse(text, out var err)!.ToString());
        Assert.Null(err);
    }

    [Theory]
    [InlineData("steps_left")]
    [InlineData("steps_left:-1")]
    [InlineData("steps_left:99")]
    [InlineData("step_done:2")]
    [InlineData("soon")]
    public void Wake_RefusesNonsense(string text)
    {
        Assert.Null(PlanWake.Parse(text, out var err));
        Assert.NotNull(err);
    }

    [Fact]
    public void Wake_StepsLeft_WhenTheQueueRunsLow_ThenOnlyOnTheNextStep()
    {
        var w = PlanWake.Parse("steps_left:1", out _)!;
        var start = new PlanMarks(7, 0, 2); // step 1 of 3 runs
        Assert.Null(w.Check(start, start));
        Assert.Contains("1 step(s) left", w.Check(new PlanMarks(7, 1, 1), start)); // step 2 started: 1 left
        // A second wait that starts with 1 left (no append in between) doesn't return at once ...
        var again = new PlanMarks(7, 1, 1);
        Assert.Null(w.Check(again, again));
        // ... but after the next step finished.
        Assert.NotNull(w.Check(new PlanMarks(7, 2, 0), again));
        // After an append the queue is long again: wait until it runs low.
        var appended = new PlanMarks(7, 1, 4);
        Assert.Null(w.Check(appended, appended));
        Assert.Null(w.Check(new PlanMarks(7, 2, 3), appended));
        Assert.NotNull(w.Check(new PlanMarks(7, 4, 1), appended));
        // A new plan counts from its own start.
        Assert.NotNull(w.Check(new PlanMarks(9, 0, 1), again));
    }

    [Fact]
    public void Wake_StepDone_AfterEachFinishedStep_TaskDoneNeverEarly()
    {
        var s = PlanWake.Parse("step_done", out _)!;
        var start = new PlanMarks(1, 2, 3);
        Assert.Null(s.Check(start, start));
        Assert.NotNull(s.Check(new PlanMarks(1, 3, 2), start));
        Assert.Null(s.Check(new PlanMarks(2, 3, 2), start)); // another plan: nothing of it finished since
        var t = PlanWake.Default;
        Assert.Null(t.Check(new PlanMarks(1, 5, 0), start));
        Assert.Null(PlanWake.Parse("plan_paused", out _)!.Check(new PlanMarks(1, 5, 0), start));
    }

    [Fact]
    public void Gaps_PlanAndTaskGaps_MedianTotalAndChained()
    {
        var m = new PlayMetrics();
        long t = 1000;
        m.Sample(new MetricSample { Kind = "idle" }, t);
        m.NoteTopLevelEnd(plan: true, t);
        m.NoteTaskActive(t + 300);          // 5 s of thinking after a plan
        m.NoteTopLevelEnd(plan: true, t + 400);
        m.NoteTaskActive(t + 520);          // 2 s
        m.NoteTopLevelEnd(plan: true, t + 600);
        m.NoteTaskActive(t + 601);          // replaced at once: no gap
        m.NoteTopLevelEnd(plan: false, t + 700);
        m.NoteTaskActive(t + 1060);         // 6 s after a single task
        m.NoteTopLevelEnd(plan: false, t + 1100);
        m.NoteGapAbort();                   // died / the user took over
        m.NoteTaskActive(t + 5000);
        m.NoteTaskActive(t + 6000);         // no gap open
        m.NotePlanChained(t + 6000);
        m.NotePlanChained(t + 6100);
        m.Sample(new MetricSample { Kind = "idle" }, t + 6200);
        var g = m.Report().Gaps;
        Assert.Equal(new GapSeries(2, 3.5, 7.0), g.Plan);
        Assert.Equal(new GapSeries(1, 6.0, 6.0), g.Task);
        Assert.Equal(2, g.Chained);
        Assert.Contains("gaps: plan 2 (median 3.5 s, total 7.0 s), task 1 (median 6.0 s, total 6.0 s), chained 2", m.LogLine("session"));
        m.Reset();
        Assert.Equal(0, m.Report().Gaps.Plan.Count);
    }
}
