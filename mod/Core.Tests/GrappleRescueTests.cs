using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Tests;

public class GrappleRescueTests
{
    /// <summary>Bridge row 10 from x 0 to 20 over lava (rows 30+).</summary>
    private static ArrayTileGrid Bridge() =>
        new GridBuilder(60, 40).Fill(0, 10, 20, 10, '#').Fill(0, 30, 59, 39, 'L').Parse().Grid;

    [Fact]
    public void Target_IsTheBridgesEndTile_WhenFallingBesideIt()
    {
        var t = GrappleRescue.ChooseTarget(Bridge(), cx: 24f, cy: 18f, reach: 18f);
        Assert.Equal(new TilePoint(20, 10), t);
    }

    [Fact]
    public void Target_None_OutOfReach()
    {
        Assert.Null(GrappleRescue.ChooseTarget(Bridge(), cx: 30f, cy: 34f, reach: 18f));
    }

    [Fact]
    public void Target_UnderTheBridge_TakesABridgeTileWithAClearLine()
    {
        var t = GrappleRescue.ChooseTarget(Bridge(), cx: 10f, cy: 20f, reach: 18f);
        Assert.NotNull(t);
        Assert.Equal(10, t!.Value.Y);
    }

    [Fact]
    public void StateMachine_FiresThenWaitsForThePull_ThenJumpsOutAndLands()
    {
        var g = Bridge();
        var r = new GrappleRescue();
        var s = r.Tick(g, 24f, 18f, 23, 19, onGround: false, inLava: false, attached: false, need: true, reach: 18f);
        Assert.True(s.Active && s.Hook);
        Assert.Equal(new TilePoint(20, 10), s.Aim);
        s = r.Tick(g, 24f, 17f, 23, 18, false, false, attached: true, need: true, reach: 18f);
        Assert.Equal(GrappleRescue.Phase.Pulled, r.State);
        s = r.Tick(g, 21.5f, 11.5f, 21, 12, false, false, attached: true, need: true, reach: 18f);
        Assert.Equal(GrappleRescue.Phase.Climbing, r.State);
        Assert.True(s.Jump);
        Assert.Equal(1, s.Dir); // the end is open to the right
        for (int i = 0; i < 3; i++) s = r.Tick(g, 20.5f, 8.5f, 20, 9, false, false, false, false, 18f);
        s = r.Tick(g, 20.5f, 8.5f, 20, 9, onGround: true, inLava: false, attached: false, need: false, reach: 18f);
        Assert.True(s.Done);
        Assert.Equal(GrappleRescue.Phase.Idle, r.State);
    }

    [Fact]
    public void NoAttach_RetriesLater()
    {
        var g = Bridge();
        var r = new GrappleRescue();
        r.Tick(g, 24f, 18f, 23, 19, false, false, false, true, 18f);
        for (int i = 0; i <= GrappleRescue.AttachTicks; i++) r.Tick(g, 24f, 18f, 23, 19, false, false, false, true, 18f);
        Assert.Equal(GrappleRescue.Phase.Idle, r.State);
        Assert.False(r.Tick(g, 24f, 18f, 23, 19, false, false, false, true, 18f).Hook);
    }
}

public class UntouchableHazardTests
{
    [Fact]
    public void InvulnerableHostileWithContactDamage_IsAHazard_NotATarget()
    {
        var soul = new LlmPlayer.Core.Combat.NpcTraits(1, false, false, false, DontTakeDamage: true, false, 100, 0, 0);
        Assert.False(LlmPlayer.Core.Combat.TargetRules.IsAttackable(soul));
        Assert.True(LlmPlayer.Core.Combat.TargetRules.IsUntouchableHazard(soul, 10));
        Assert.False(LlmPlayer.Core.Combat.TargetRules.IsUntouchableHazard(soul, 0));
        var critter = new LlmPlayer.Core.Combat.NpcTraits(2, false, false, Critter: true, false, false, 5, 0, 0);
        Assert.False(LlmPlayer.Core.Combat.TargetRules.IsUntouchableHazard(critter, 10));
    }
}
