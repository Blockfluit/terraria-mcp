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
    public void ReachingSafeFloor_EndsIt()
    {
        var g = new RimBackOffGate();
        g.Tick(new RimGateInputs(1, 0, false, false));
        var d = g.Tick(new RimGateInputs(0, 0, false, false));
        Assert.Equal(0, d.Dir);
        Assert.False(d.Aborted);
        Assert.False(g.Active);
        // Knocked back to the rim later: it may back off again at once.
        Assert.True(g.Tick(new RimGateInputs(1, 0, false, false)).Started);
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
