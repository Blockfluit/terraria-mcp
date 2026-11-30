using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class OpportunisticFireTests
{
    private const float Reach = 3f, Range = 20f;

    [Fact]
    public void Melee_HitsWhateverIsInReach_WhenTheTargetIsFar()
    {
        var cs = new[] { new FireCandidate(1, 25f, true, 60), new FireCandidate(2, 2.5f, true, 60) };
        Assert.Equal(2, OpportunisticFire.Pick(cs, WeaponStyle.Melee, Reach, Range, preferred: 1));
    }

    [Fact]
    public void PreferredTarget_WinsWhenHittable()
    {
        var cs = new[] { new FireCandidate(1, 2.8f, true, 60), new FireCandidate(2, 1f, true, 10) };
        Assert.Equal(1, OpportunisticFire.Pick(cs, WeaponStyle.Melee, Reach, Range, preferred: 1, hitDamage: 20));
    }

    [Fact]
    public void Melee_NeedsAClearSwing_AndReach()
    {
        var cs = new[] { new FireCandidate(1, 2f, false, 60), new FireCandidate(2, 3.6f, true, 60) };
        Assert.Null(OpportunisticFire.Pick(cs, WeaponStyle.Melee, Reach, Range));
    }

    [Fact]
    public void Melee_ClosingHostile_CountsAStepBeyondReach()
    {
        var c = new FireCandidate(1, 3.6f, true, 60, Closing: 0.1f);
        Assert.True(OpportunisticFire.Hittable(c, WeaponStyle.Melee, Reach, Range));
        Assert.False(OpportunisticFire.Hittable(c with { Closing = -0.1f }, WeaponStyle.Melee, Reach, Range));
    }

    [Fact]
    public void Ranged_NeedsLineOfSight_WithinRange()
    {
        var cs = new[] { new FireCandidate(1, 10f, false, 60), new FireCandidate(2, 21f, true, 60), new FireCandidate(3, 18f, true, 60) };
        Assert.Equal(3, OpportunisticFire.Pick(cs, WeaponStyle.Ranged, Reach, Range));
    }

    [Fact]
    public void CasterAndShooter_ComeBeforeANearerWalker()
    {
        var cs = new[]
        {
            new FireCandidate(1, 6f, true, 60),
            new FireCandidate(2, 14f, true, 60, Shooter: true),
            new FireCandidate(3, 19f, true, 40, Shooter: true, Caster: true),
        };
        Assert.Equal(3, OpportunisticFire.Pick(cs, WeaponStyle.Ranged, Reach, Range));
        Assert.Equal(2, OpportunisticFire.Pick(cs[..2], WeaponStyle.Ranged, Reach, Range));
    }

    [Fact]
    public void OneHitKill_BreaksANearTie()
    {
        var cs = new[] { new FireCandidate(1, 8f, true, 60), new FireCandidate(2, 10f, true, 15) };
        Assert.Equal(2, OpportunisticFire.Pick(cs, WeaponStyle.Ranged, Reach, Range, hitDamage: 20));
        Assert.Equal(1, OpportunisticFire.Pick(cs, WeaponStyle.Ranged, Reach, Range, hitDamage: 10));
    }

    [Fact]
    public void Switch_ToAHittableOther_AfterItHeld()
    {
        var s = new TargetSwitch();
        for (int i = 1; i < TargetSwitch.HittableTicks; i++) Assert.Null(s.Tick(false, 30f, 5, (5, 3f)));
        Assert.Equal(5, s.Tick(false, 30f, 5, (5, 3f)));
    }

    [Fact]
    public void Switch_NeverWhileTheTargetIsHittable()
    {
        var s = new TargetSwitch();
        for (int i = 0; i < 100; i++) Assert.Null(s.Tick(true, 2f, 5, (5, 1f)));
    }

    [Fact]
    public void Switch_HittableTarget_ResetsTheCount()
    {
        var s = new TargetSwitch();
        for (int i = 1; i < TargetSwitch.HittableTicks; i++) s.Tick(false, 30f, 5, null);
        s.Tick(true, 2f, 5, null);
        Assert.Null(s.Tick(false, 30f, 5, null));
    }

    [Fact]
    public void Switch_ToAMuchNearerOne_AfterALongerWhile()
    {
        var s = new TargetSwitch();
        for (int i = 1; i < TargetSwitch.NearerTicks; i++) Assert.Null(s.Tick(false, 30f, null, (7, 10f)));
        Assert.Equal(7, s.Tick(false, 30f, null, (7, 10f)));
    }

    [Fact]
    public void Switch_NotForASlightlyNearerOne()
    {
        var s = new TargetSwitch();
        for (int i = 0; i < 200; i++) Assert.Null(s.Tick(false, 15f, null, (7, 10f)));
    }
}

public class TargetHoldTests
{
    [Fact]
    public void KeepsTheTarget_WhileAnotherIsOnlySlightlyBetter()
    {
        var h = new TargetHold();
        Assert.Equal(7, h.Tick(1, false, 0f, 7, 5f));
        // Two melee enemies shuffling: the best score flips every few ticks; the target doesn't.
        for (uint t = 2; t < 200; t++)
            Assert.Equal(7, h.Tick(t, heldValid: true, heldScore: 5f + (t % 3), bestId: t % 2 == 0 ? 9 : 7, bestScore: 4.5f));
    }

    [Fact]
    public void Switches_WhenTheTargetDiesOrLeavesReach_AtOnce()
    {
        var h = new TargetHold();
        Assert.Equal(7, h.Tick(1, false, 0f, 7, 5f));
        Assert.Equal(9, h.Tick(2, heldValid: false, heldScore: float.MaxValue, bestId: 9, bestScore: 8f));
        Assert.Equal(9, h.HeldId);
        Assert.Null(h.Tick(3, false, float.MaxValue, null, float.MaxValue));
        Assert.Equal(-1, h.HeldId);
    }

    [Fact]
    public void Switches_WhenAnotherIsClearlyMoreDangerousForAWhile()
    {
        var h = new TargetHold();
        Assert.Equal(7, h.Tick(1, false, 0f, 7, 10f));
        uint t = 2;
        // A diving flyer / a caster: clearly better (by ClearlyTiles) for SwitchTicks in a row.
        for (int i = 0; i < TargetHold.SwitchTicks - 1; i++) Assert.Equal(7, h.Tick(t++, true, 10f, 9, 10f - TargetHold.ClearlyTiles));
        Assert.Equal(9, h.Tick(t++, true, 10f, 9, 10f - TargetHold.ClearlyTiles));
        // A blip of a clearly better one doesn't switch: the count starts over.
        for (int i = 0; i < TargetHold.SwitchTicks - 1; i++) Assert.Equal(9, h.Tick(t++, true, 10f, 7, 1f));
        Assert.Equal(9, h.Tick(t++, true, 10f, 7, 9f));
        for (int i = 0; i < TargetHold.SwitchTicks - 1; i++) Assert.Equal(9, h.Tick(t++, true, 10f, 7, 1f));
    }

    [Fact]
    public void TheOneThatJustHitThePlayer_TakesOverAtOnce()
    {
        var h = new TargetHold();
        Assert.Equal(7, h.Tick(1, false, 0f, 7, 5f));
        Assert.Equal(9, h.Tick(2, heldValid: true, heldScore: 5f, bestId: 9, bestScore: 4f, bestHitUs: true));
        Assert.Equal(9, h.Tick(3, true, 4f, 7, 3.5f)); // and is kept in turn
    }

    [Fact]
    public void OneDecisionPerTick()
    {
        var h = new TargetHold();
        Assert.Equal(7, h.Tick(5, false, 0f, 7, 5f));
        Assert.Equal(7, h.Tick(5, false, 0f, 9, 1f)); // a second scan in the same tick gets the same answer
    }
}

