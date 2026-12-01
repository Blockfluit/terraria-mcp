using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class UnderFireTests
{
    // A spike from the right every 50 ticks (a Spiked Jungle Slime's cadence), the player at column 100.
    private static FireInputs Calm(int x = 100) => new(false, 0, false, false, CanLight: true, X: x);
    private static FireInputs Spike(int x = 100) => Calm(x) with { RangedHit = true, FromDir = 1 };

    [Fact]
    public void OneHit_DoesNothing()
    {
        var g = new UnderFire();
        Assert.Equal(FireAction.None, g.Tick(Spike()).Action);
        for (int t = 0; t < 300; t++) Assert.Equal(FireAction.None, g.Tick(Calm()).Action);
        Assert.False(g.Active);
    }

    [Fact]
    public void SecondHit_AlertsAndLightsTowardTheShooter_ThenTheNextHitRetreatsAway()
    {
        var g = new UnderFire();
        g.Tick(Spike());
        for (int t = 0; t < 49; t++) g.Tick(Calm());
        var d = g.Tick(Spike());
        Assert.True(d.Alert);
        Assert.Equal(FireAction.Light, d.Action);
        Assert.Equal(1, d.Dir);
        Assert.Equal(FireAction.Light, g.Tick(Calm()).Action);
        Assert.Equal(FireAction.None, g.Tick(Calm() with { LightDone = true }).Action);
        for (int t = 0; t < 30; t++) Assert.Equal(FireAction.None, g.Tick(Calm()).Action);
        var r = g.Tick(Spike());
        Assert.Equal(FireAction.Retreat, r.Action);
        Assert.True(r.RetreatStarted);
        Assert.Equal(-1, r.Dir);
        // Walks until RetreatTiles from where it started.
        Assert.Equal(FireAction.Retreat, g.Tick(Calm(95)).Action);
        var e = g.Tick(Calm(100 - UnderFire.RetreatTiles));
        Assert.True(e.RetreatEnded);
        Assert.Equal(FireAction.None, e.Action);
        Assert.False(g.Retreating);
    }

    [Fact]
    public void SparseArrows_HalfAMinuteApart_StillReact()
    {
        // A Skeleton Archer's Flaming Arrows every ~30 s (instance 0: six hits in ~6 minutes, nothing reacted).
        var g = new UnderFire();
        g.Tick(Spike() with { CanLight = false });
        for (int t = 0; t < 30 * 60; t++) g.Tick(Calm() with { CanLight = false });
        var d = g.Tick(Spike() with { CanLight = false });
        Assert.True(d.Alert);
        Assert.Equal(FireAction.Retreat, d.Action);
    }

    [Fact]
    public void WithoutATorch_RetreatsOnTheSecondHit()
    {
        var g = new UnderFire();
        g.Tick(Spike() with { CanLight = false });
        var d = g.Tick(Spike() with { CanLight = false });
        Assert.True(d.Alert);
        Assert.Equal(FireAction.Retreat, d.Action);
        Assert.Equal(-1, d.Dir);
    }

    [Fact]
    public void HittingBack_EndsTheEpisode()
    {
        var g = new UnderFire();
        g.Tick(Spike());
        g.Tick(Spike());
        g.Tick(Calm() with { LightDone = true });
        g.Tick(Calm() with { HitLanded = true });
        Assert.False(g.Active);
        // A hit after hitting back starts counting again from zero.
        Assert.Equal(FireAction.None, g.Tick(Spike()).Action);
    }

    [Fact]
    public void HitsSpreadBeyondTheWindow_NeverReact()
    {
        var g = new UnderFire();
        for (int k = 0; k < 5; k++)
        {
            Assert.Equal(FireAction.None, g.Tick(Spike()).Action);
            for (int t = 0; t < UnderFire.WindowTicks + 1; t++) g.Tick(Calm());
        }
        Assert.False(g.Active);
    }

    [Fact]
    public void WhileAutoDefendShoots_RetreatWaitsForTheGrace()
    {
        var g = new UnderFire();
        var aim = Spike() with { Targeting = true };
        g.Tick(aim);
        var d = g.Tick(aim);
        Assert.True(d.Alert);
        Assert.Equal(FireAction.None, d.Action); // a target: no light, no retreat yet
        Assert.Equal(FireAction.None, g.Tick(aim).Action);
        for (int t = 0; t < UnderFire.DefendGraceTicks; t++) g.Tick(Calm() with { Targeting = true });
        Assert.Equal(FireAction.Retreat, g.Tick(aim).Action); // still nothing hit back: get out
    }

    [Fact]
    public void BlockedRetreat_Ends_AndRetreatsAreCapped()
    {
        var g = new UnderFire();
        g.Tick(Spike() with { CanLight = false });
        for (int k = 0; k < UnderFire.MaxRetreats + 2; k++)
        {
            var d = g.Tick(Spike() with { CanLight = false });
            if (k < UnderFire.MaxRetreats) Assert.Equal(FireAction.Retreat, d.Action);
            else Assert.Equal(FireAction.None, d.Action);
            g.Tick(Calm() with { RetreatBlocked = true, CanLight = false });
            Assert.False(g.Retreating);
        }
        Assert.Equal(UnderFire.MaxRetreats, g.Retreats);
    }

    [Fact]
    public void RetreatTimesOut()
    {
        var g = new UnderFire();
        g.Tick(Spike() with { CanLight = false });
        g.Tick(Spike() with { CanLight = false });
        int t = 0;
        while (g.Tick(Calm()).Action == FireAction.Retreat && t < 10_000) t++;
        Assert.InRange(t, UnderFire.RetreatMaxTicks - 3, UnderFire.RetreatMaxTicks + 1);
    }

    [Fact]
    public void QuietEndsTheEpisode()
    {
        var g = new UnderFire();
        g.Tick(Spike());
        g.Tick(Spike());
        g.Tick(Calm() with { LightDone = true });
        for (int t = 0; t < UnderFire.QuietEndTicks + 1; t++) g.Tick(Calm());
        Assert.False(g.Active);
    }

    [Fact]
    public void UnknownSide_AlertsButNeverMoves()
    {
        var g = new UnderFire();
        var down = Spike() with { FromDir = 0 };
        g.Tick(down);
        var d = g.Tick(down);
        Assert.True(d.Alert);
        Assert.Equal(FireAction.None, d.Action);
        Assert.Equal(FireAction.None, g.Tick(down).Action);
    }

    [Fact]
    public void WithABowAndNoTorch_ShootsBackBlind_AndLandedHitsKeepItGoing()
    {
        var g = new UnderFire();
        var hit = Spike() with { CanLight = false, CanShoot = true };
        g.Tick(hit);
        var d = g.Tick(hit);
        Assert.True(d.Alert);
        Assert.Equal(FireAction.Shoot, d.Action);
        Assert.Equal(1, d.Dir);
        // Landing a hit every 2 s keeps it shooting well past ShootNoHitTicks, and doesn't end the episode.
        for (int t = 1; t <= UnderFire.ShootNoHitTicks * 2; t++)
            Assert.Equal(FireAction.Shoot, g.Tick(Calm() with { CanLight = false, CanShoot = true, HitLanded = t % 120 == 0, RangedHit = t % 100 == 0, FromDir = 1 }).Action);
        Assert.True(g.Active);
        Assert.True(g.BlindHits > 0);
        // The shooter died: quiet for ShootQuietTicks stops the fire, no retreat.
        int k = 0;
        while (g.Tick(Calm() with { CanLight = false, CanShoot = true }).Action == FireAction.Shoot) k++;
        Assert.InRange(k, UnderFire.ShootQuietTicks - 125, UnderFire.ShootQuietTicks);
        Assert.False(g.Retreating);
    }

    [Fact]
    public void BlindFireThatNeverLands_GivesWayToARetreat()
    {
        var g = new UnderFire();
        var hit = Spike() with { CanLight = false, CanShoot = true };
        g.Tick(hit);
        Assert.Equal(FireAction.Shoot, g.Tick(hit).Action);
        FireDecision d = default;
        for (int t = 1; t <= UnderFire.ShootNoHitTicks; t++)
            d = g.Tick(Calm() with { CanLight = false, CanShoot = true, RangedHit = t % 50 == 0, FromDir = 1 });
        Assert.Equal(FireAction.Retreat, d.Action);
        Assert.Equal(-1, d.Dir);
        Assert.True(d.RetreatStarted);
        Assert.False(g.Shooting);
    }

    [Fact]
    public void AfterTheTorch_StillDark_ShootsBlind()
    {
        var g = new UnderFire();
        g.Tick(Spike() with { CanShoot = true });
        Assert.Equal(FireAction.Light, g.Tick(Spike() with { CanShoot = true }).Action);
        g.Tick(Calm() with { LightDone = true, CanShoot = true });
        Assert.Equal(FireAction.Shoot, g.Tick(Spike() with { CanShoot = true }).Action);
        // auto-defend sees it now: it takes over.
        Assert.Equal(FireAction.None, g.Tick(Calm() with { CanShoot = true, Targeting = true }).Action);
        Assert.False(g.Shooting);
    }

    [Fact]
    public void AfterARetreat_BlindFireMayTryAgain()
    {
        var g = new UnderFire();
        var hit = Spike() with { CanLight = false, CanShoot = true };
        g.Tick(hit);
        g.Tick(hit);
        for (int t = 1; t <= UnderFire.ShootNoHitTicks; t++) g.Tick(Calm() with { CanLight = false, CanShoot = true, RangedHit = t % 50 == 0, FromDir = 1 });
        Assert.True(g.Retreating);
        g.Tick(Calm() with { CanLight = false, CanShoot = true, RetreatBlocked = true });
        Assert.Equal(FireAction.Shoot, g.Tick(hit).Action);
    }
}
