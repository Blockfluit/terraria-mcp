using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class RimBackOffGateTests
{
    [Fact]
    public void BacksOffOnce_ThenHandsBack_WithCooldown()
    {
        var g = new RimBackOffGate();
        var want = new RimGateInputs(WantDir: 1, ThreatSide: -1, ThreatClose: false, Hurt: false);
        var d = g.Tick(want);
        Assert.True(d.Started);
        Assert.Equal(1, d.Dir);
        // A hit alone doesn't end it; the attacker right on that side does: the fight owns the movement.
        Assert.Equal(1, g.Tick(want with { Hurt = true }).Dir);
        d = g.Tick(want with { ThreatSide = 1, ThreatClose = true });
        Assert.Equal(0, d.Dir);
        Assert.True(d.Aborted);
        // Still near the rim afterwards: no new back-off during the cooldown.
        int starts = 0;
        for (int t = 0; t < RimBackOffGate.CooldownTicks - 1; t++)
            if (g.Tick(want).Started) starts++;
        Assert.Equal(0, starts);
        Assert.True(g.Tick(want).Started);
    }

    [Fact]
    public void LastsAtMostMaxTicks()
    {
        var g = new RimBackOffGate();
        var want = new RimGateInputs(-1, 1, false, false);
        int walked = 0;
        for (int t = 0; t < 400; t++)
            if (g.Tick(want).Dir != 0) walked++;
        // One back-off of MaxTicks + 1, then a second after the cooldown.
        Assert.InRange(walked, RimBackOffGate.MaxTicks, 2 * (RimBackOffGate.MaxTicks + 1));
    }

    [Fact]
    public void NeverWalksIntoAHostileOnThatSide()
    {
        var g = new RimBackOffGate();
        Assert.Equal(0, g.Tick(new RimGateInputs(1, 1, ThreatClose: true, Hurt: false)).Dir);
        Assert.True(g.Tick(new RimGateInputs(1, 1, ThreatClose: false, Hurt: false)).Started);
        var d = g.Tick(new RimGateInputs(1, 1, ThreatClose: true, Hurt: false));
        Assert.Equal(0, d.Dir);
        Assert.True(d.Aborted);
    }

    [Fact]
    public void ReachingSafeFloor_WalksAFewTicksMore_ThenEnds_AndRests()
    {
        var g = new RimBackOffGate();
        g.Tick(new RimGateInputs(1, 0, false, false));
        // Safe floor: a few steps more (hysteresis), then done.
        for (int t = 0; t < RimBackOffGate.ExtraTicks; t++)
            Assert.Equal(1, g.Tick(new RimGateInputs(0, 0, false, false)).Dir);
        var d = g.Tick(new RimGateInputs(0, 0, false, false));
        Assert.Equal(0, d.Dir);
        Assert.False(d.Aborted);
        Assert.False(g.Active);
        // Back in the rim zone right away (the standing tile flipping on the boundary): no new back-off yet...
        int starts = 0;
        for (int t = 0; t < RimBackOffGate.RestTicks - 1; t++)
            if (g.Tick(new RimGateInputs(1, 0, false, false)).Dir != 0) starts++;
        Assert.Equal(0, starts);
        // ...then it may back off again (knocked back to the rim later).
        Assert.True(g.Tick(new RimGateInputs(1, 0, false, false)).Started);
    }

    /// <summary>Engine scenario 119-rim-loop-desert-antlion before the fix: the want flipped between "back off" and
    /// "safe" every few ticks on the zone's boundary and each flip started (and reported) a new back-off, 244 in 13 s.</summary>
    [Fact]
    public void WantFlippingOnTheBoundary_StartsOneBackOff_NotOnePerFlip()
    {
        var g = new RimBackOffGate();
        int starts = 0;
        for (int t = 0; t < 60; t++)
            if (g.Tick(new RimGateInputs(t % 4 < 2 ? 1 : 0, 0, false, false)).Started) starts++;
        Assert.Equal(1, starts);
    }

    [Fact]
    public void RightAtTheEdge_TheRestDoesNotHoldIt()
    {
        var g = new RimBackOffGate();
        g.Tick(new RimGateInputs(1, 0, false, false));
        for (int t = 0; t <= RimBackOffGate.ExtraTicks; t++) g.Tick(new RimGateInputs(0, 0, false, false));
        var d = g.Tick(new RimGateInputs(1, 0, false, false, Critical: true));
        Assert.Equal(1, d.Dir);
        Assert.False(d.Started); // the same episode: no new report
    }

    // ---- RimLoopGuard -----------------------------------------------------------------------------------------

    [Fact]
    public void LoopGuard_ThreeBackOffsWhileATaskIsPaused_GivesUpForAWhile()
    {
        var l = new RimLoopGuard();
        Assert.False(l.Tick(new RimLoopInputs(Started: true, Holding: false, TaskPaused: true)).Suppress);
        for (int t = 0; t < 100; t++) l.Tick(new RimLoopInputs(false, false, true));
        Assert.False(l.Tick(new RimLoopInputs(true, false, true)).Suppress);
        var d = l.Tick(new RimLoopInputs(true, false, true));
        Assert.True(d.Suppress);
        Assert.True(d.GaveUp);
        // Suppressed for SuppressTicks, reported once.
        for (int t = 0; t < RimLoopGuard.SuppressTicks; t++)
        {
            var s = l.Tick(new RimLoopInputs(true, true, true));
            Assert.True(s.Suppress);
            Assert.False(s.GaveUp);
        }
        Assert.False(l.Tick(new RimLoopInputs(false, false, true)).Suppress);
    }

    [Fact]
    public void LoopGuard_TheRimAlertHoldingATaskForSeconds_GivesUp()
    {
        var l = new RimLoopGuard();
        RimLoopDecision d = default;
        int t = 0;
        for (; t < 10 * 60 && !d.GaveUp; t++) d = l.Tick(new RimLoopInputs(false, Holding: true, TaskPaused: true));
        Assert.True(d.GaveUp);
        Assert.Equal(RimLoopGuard.MaxHoldTicks, t);
    }

    [Fact]
    public void LoopGuard_BackOffsFarApart_NeverGiveUp()
    {
        var l = new RimLoopGuard();
        for (int i = 0; i < 10; i++)
        {
            Assert.False(l.Tick(new RimLoopInputs(true, false, true)).Suppress);
            for (int t = 0; t < RimLoopGuard.WindowTicks; t++) Assert.False(l.Tick(new RimLoopInputs(false, false, true)).Suppress);
        }
    }

    [Fact]
    public void LoopGuard_Idle_NeverGivesUp()
    {
        // No task is held up: standing off the rim is right, however often.
        var l = new RimLoopGuard();
        for (int t = 0; t < 2000; t++)
            Assert.False(l.Tick(new RimLoopInputs(Started: t % 50 == 0, Holding: true, TaskPaused: false)).Suppress);
    }

    [Fact]
    public void RightAtTheEdge_TheCooldownDoesNotHoldIt_ButAHostileInTheWayDoes()
    {
        var g = new RimBackOffGate();
        var want = new RimGateInputs(WantDir: 1, ThreatSide: 1, ThreatClose: false, Hurt: false);
        Assert.True(g.Tick(want).Started);
        Assert.True(g.Tick(want with { ThreatClose = true }).Aborted);
        // Cooldown: nothing, unless the drop is right there and the way is free; that restart is not a new report.
        Assert.Equal(0, g.Tick(want).Dir);
        Assert.Equal(0, g.Tick(want with { Critical = true, ThreatClose = true }).Dir);
        var d = g.Tick(want with { Critical = true });
        Assert.Equal(1, d.Dir);
        Assert.False(d.Started);
        d = g.Tick(want with { Critical = true, ThreatClose = true });
        Assert.Equal(0, d.Dir);
        Assert.False(d.Aborted);
    }
}
