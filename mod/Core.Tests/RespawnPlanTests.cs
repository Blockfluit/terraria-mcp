using LlmPlayer.Core.Control;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class RespawnPlanTests
{
    private static readonly PlanStep A = new("set_reflexes", "{}"), B = new("move_to", "{\"x\":1,\"y\":2}"), C = new("shelter", "{}");

    [Fact]
    public void Idle_UntilARespawn_ThenStepsInOrder_WaitingForEachTask()
    {
        var p = new RespawnPlan();
        p.Set(new[] { A, B, C });
        Assert.Null(p.Tick(dead: false, taskRunning: false)); // alive all along: nothing
        Assert.Null(p.Tick(dead: true, taskRunning: false));
        Assert.Equal(A, p.Tick(false, false));
        p.Sent(startedTask: false);
        Assert.Equal(B, p.Tick(false, false));
        p.Sent(startedTask: true);
        Assert.Null(p.Tick(false, true)); // move_to still running
        Assert.Equal(C, p.Tick(false, false));
        p.Sent(true);
        Assert.Null(p.Tick(false, false));
        Assert.False(p.Running);
    }

    [Fact]
    public void DyingAgain_RestartsFromTheTop()
    {
        var p = new RespawnPlan();
        p.Set(new[] { A, B });
        p.Tick(true, false);
        Assert.Equal(A, p.Tick(false, false));
        p.Sent(true);
        p.Tick(true, false);
        Assert.Equal(A, p.Tick(false, false));
    }

    [Fact]
    public void Abort_StopsAPlanInProgress()
    {
        var p = new RespawnPlan();
        p.Set(new[] { A, B });
        p.Tick(true, false);
        Assert.Equal(A, p.Tick(false, false));
        p.Abort();
        Assert.Null(p.Tick(false, false));
    }

    [Fact]
    public void Validate_RefusesDevCommandsNestedPlansAndLongPlans()
    {
        Assert.Null(RespawnPlan.Validate(new[] { A, B, C }));
        Assert.NotNull(RespawnPlan.Validate(new[] { new PlanStep("dev_setup", "{}") }));
        Assert.NotNull(RespawnPlan.Validate(Enumerable.Repeat(A, RespawnPlan.MaxSteps + 1).ToList()));
    }
}
