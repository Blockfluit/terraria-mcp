using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class ProjectileThreatsTests
{
    private static EnemyMotion Shot(float cx, float cy, float vx, float vy) => new(cx, cy, 0.4f, 0.4f, vx, vy);

    [Fact]
    public void ClosestApproach_StraightAtThePlayer_IsAHit()
    {
        var (t, miss) = ProjectileThreats.ClosestApproach(-10f, 0f, 0.5f, 0f);
        Assert.Equal(20f, t, 3);
        Assert.Equal(0f, miss, 3);
    }

    [Fact]
    public void Select_KeepsIncoming_DropsMissesAwayAndFarFuture()
    {
        var aimed = Shot(110f, 20f, -0.6f, 0f);          // 10 tiles right, coming straight in: ~17 ticks
        var above = Shot(100f, 10f, 0.5f, 0f);           // passes 10 tiles above: no
        var away = Shot(95f, 20f, -0.6f, 0f);            // 5 tiles left, flying further left: no
        var slow = Shot(140f, 20f, -0.3f, 0f);           // arrives in ~133 ticks: beyond the horizon
        var diving = Shot(100f, 8f, 0f, 0.8f);           // straight down onto the player: ~15 ticks
        var got = ProjectileThreats.Select(new[] { aimed, above, away, slow, diving }, 100f, 20f);
        Assert.Equal(new[] { diving, aimed }, got);
    }

    [Fact]
    public void Select_CapsTheCount_SoonestFirst()
    {
        var many = Enumerable.Range(1, 10).Select(i => Shot(100f + 2f * i, 20f, -0.5f, 0f)).ToList();
        var got = ProjectileThreats.Select(many, 100f, 20f);
        Assert.Equal(ProjectileThreats.MaxThreats, got.Count);
        Assert.Equal(many[0], got[0]);
    }

    [Fact]
    public void Evasion_StepsOutOfAStingersLine()
    {
        // Standing still with a stinger coming level at chest height: the plan (stand) touches it, so evasion moves.
        var me = new Nav.PlayerKinematics(50f, 39f, 0f, 0f, true);
        var boss = new EnemyMotion(50f, 20f, 2f, 2f, 0f, 0f); // hovering far above, harmless right now
        var stinger = Shot(60f, 38.3f, -0.6f, 0f);
        var ev = new Evasion();
        var d = ev.Tick(new EvasionInputs(me, boss, WeaponStyle.Ranged, 0, false, 40f, true, true,
            Others: new[] { stinger }));
        Assert.True(d.Evading);
        Assert.True(d.Jump || d.Dir != 0);
    }
}

public class ProjectileGravityTests
{
    [Fact]
    public void FallingStinger_FiredOverhead_IsCaughtOnlyWithItsGravity()
    {
        // Fired level from 12 tiles left, 4 tiles above: straight it passes 4 tiles over the head, with gravity
        // (0.1 px/tick²) it comes down onto the player.
        var straight = new EnemyMotion(88f, 16f, 0.4f, 0.4f, 0.5f, 0f);
        var falling = straight with { Gravity = 0.0125f, MaxFall = 1f };
        Assert.Empty(ProjectileThreats.Select(new[] { straight }, 100f, 20f));
        Assert.Single(ProjectileThreats.Select(new[] { falling }, 100f, 20f));
    }

    [Theory]
    [InlineData(0.30f, 0.29375f, 0.00625f)] // +0.1 px/tick²
    [InlineData(0.30f, 0.30f, 0f)]          // straight
    [InlineData(0.30f, 0.50f, 0f)]          // slowed down (bounced)
    [InlineData(0.80f, 0.30f, 0f)]          // a homing turn, not gravity
    public void EstimateGravity(float now, float last, float g) =>
        Assert.Equal(g, ProjectileThreats.EstimateGravity(now, last), 4);
}
