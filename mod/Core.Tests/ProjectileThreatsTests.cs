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

public class ProjectileGrowthTests
{
    [Fact]
    public void EstimateGrowth_SpeedingUpAlongItsLine_IsTheRatio()
    {
        Assert.Equal(1.06f, ProjectileThreats.EstimateGrowth(0.106f, 0f, 0.1f, 0f), 3);
        Assert.Equal(1f, ProjectileThreats.EstimateGrowth(0.09f, 0f, 0.1f, 0f));      // slowing down
        Assert.Equal(1f, ProjectileThreats.EstimateGrowth(0f, 0.106f, 0.1f, 0f));     // turned
        Assert.Equal(1f, ProjectileThreats.EstimateGrowth(0.2f, 0f, 0.1f, 0f));       // doubled: not a steady speed-up
        Assert.Equal(1f, ProjectileThreats.EstimateGrowth(0.1f, 0f, 0f, 0f));         // fresh from rest
        // Flying down at 60° and speeding up: growth, not gravity (both components scale).
        Assert.Equal(1.06f, ProjectileThreats.EstimateGrowth(0.053f, 0.0918f, 0.05f, 0.0866f), 2);
        // An arrow falling: vx unchanged, vy grows by gravity: not a speed-up along its line.
        Assert.Equal(1f, ProjectileThreats.EstimateGrowth(0.5f, 0.1f + 0.2f / 16f, 0.5f, 0.1f));
    }

    [Fact]
    public void Select_ASlowSickleThatSpeedsUp_IsCaughtOnlyWithItsGrowth()
    {
        // A Demon Sickle 6 tiles left at 0.05 tiles/tick (0.8 px/tick), speeding up 6 % a tick, aimed at the player:
        // steady it would arrive in ~120 ticks (beyond the horizon), growing it arrives in ~30.
        var steady = new EnemyMotion(94f, 20f, 0.6f, 0.6f, 0.05f, 0f);
        Assert.Empty(ProjectileThreats.Select(new[] { steady }, 100f, 20f));
        var growing = steady with { Growth = 1.06f };
        var got = ProjectileThreats.Select(new[] { growing }, 100f, 20f);
        Assert.Single(got);
        var (t, miss) = ProjectileThreats.ClosestApproach(growing, 100f, 20f);
        Assert.True(t < ProjectileThreats.HorizonTicks && miss < 1f, $"t {t} miss {miss}");
    }

    [Fact]
    public void Grow_CapsAtTheMaxSpeed_AndNeverSlowsAFastShot()
    {
        var (vx, _) = EnemyMotion.Grow(0.98f, 0f, 1.06f);
        Assert.Equal(EnemyMotion.MaxSpeedTiles, vx, 3);
        var (fx, _) = EnemyMotion.Grow(1.5f, 0f, 1.06f);
        Assert.Equal(1.5f, fx, 3);
    }

    [Fact]
    public void Evasion_DodgesAGrowingSickleThatLooksParked()
    {
        // Standing still, a sickle 6 tiles right at chest height barely moving yet: steady it is harmless within the
        // horizon; growing 6 %/tick it arrives in ~30 ticks, so the defence moves (jump or step).
        var me = new Nav.PlayerKinematics(50f, 39f, 0f, 0f, true);
        var sickle = new EnemyMotion(57.5f, 38.3f, 0.6f, 0.6f, -0.05f, 0f);
        var steady = new Evasion().Tick(new EvasionInputs(me, sickle, WeaponStyle.Ranged, 0, false, 40f, true, true));
        Assert.False(steady.Evading);
        var d = new Evasion().Tick(new EvasionInputs(me, sickle with { Growth = 1.06f }, WeaponStyle.Ranged, 0, false, 40f, true, true));
        Assert.True(d.Evading);
        Assert.True(d.Jump || d.Dir != 0);
    }
}

public class NoHopTests
{
    [Fact]
    public void NoHop_NeverHops_StepsAwayInstead()
    {
        // A Burning Sphere coming level at chest height from the right: with hops allowed the dodge may hop; with NoHop
        // (a bridge's tip) it steps left or stands, never jumps.
        var me = new Nav.PlayerKinematics(50f, 39f, 0f, 0f, true);
        var sphere = new EnemyMotion(58f, 38.3f, 0.5f, 0.5f, -0.31f, 0f);
        for (int t = 0; t < 3; t++)
        {
            var d = new Evasion().Tick(new EvasionInputs(me, sphere, WeaponStyle.Ranged, 0, false, 40f, true, false,
                RightOk: false, Shots: new[] { sphere }, NoHop: true));
            Assert.False(d.Jump);
        }
    }
}

public class BouncingShotTests
{
    // Plantera's Thorn Ball (38x38 px): 0.2 px/tick² gravity, bounces off the floor at 0.9, rolls at 0.97 a tick.
    private static EnemyMotion Ball(float cx, float cy, float vx, float vy, float bounce = 0.9f) =>
        new(cx, cy, 1.19f, 1.19f, vx, vy, 0.2f / 16f, MaxFall: 1f, GroundFriction: bounce > 0f ? 0.97f : 0f, Bounce: bounce);

    [Fact]
    public void Select_ABallBouncingOffTheFloorUpIntoThePlayer_IsCaughtOnlyWithTheFloor()
    {
        // Coming down-right from 12 tiles left, landing ~9 tiles short: through the floor it passes ~6 tiles from the
        // player's centre; bouncing it comes on at chest height (~3.6).
        var ball = Ball(88f, 18.5f, 0.6f, 0.35f);
        Assert.Empty(ProjectileThreats.Select(new[] { ball }, 100f, 20f));
        Assert.Single(ProjectileThreats.Select(new[] { ball }, 100f, 20f, floorBottom: 21.5f));
        // A shot that doesn't bounce is not moved by the floor.
        Assert.Empty(ProjectileThreats.Select(new[] { ball with { Bounce = 0f } }, 100f, 20f, floorBottom: 21.5f));
    }

    [Fact]
    public void Land_BouncesOnlyFastFalls()
    {
        Assert.Equal(-0.45f, EnemyMotion.Land(0.5f, 0.9f), 4);
        Assert.Equal(0f, EnemyMotion.Land(0.1f, 0.9f));   // slower than 3 px/tick: rolls
        Assert.Equal(0f, EnemyMotion.Land(0.5f, 0f));     // not a bouncer: lands
    }

    [Fact]
    public void Forecast_ABouncingBallReachesAStandingPlayer_AStoppingShotDoesNot()
    {
        var me = new Nav.PlayerKinematics(50f, 39f, 0f, 0f, true);
        var stand = new Maneuver(0, false);
        var bouncing = ContactPredictor.Forecast(me, Ball(42f, 35f, 0.6f, 0.6f), stand, 40f, Nav.PlayerPhysics.Vanilla, 36);
        var stopping = ContactPredictor.Forecast(me, Ball(42f, 35f, 0.6f, 0.6f, bounce: 0f), stand, 40f, Nav.PlayerPhysics.Vanilla, 36);
        Assert.True(bouncing.Contact, $"gap {bouncing.MinGap}");
        Assert.False(stopping.Contact, $"gap {stopping.MinGap}");
    }

    [Fact]
    public void Select_WithThePlayersVelocity_KeepsAMistItRunsInto()
    {
        var mist = new EnemyMotion(115f, 20f, 1.9f, 1.9f, -1f / 16f, 0f); // Ice Mist 15 tiles ahead, drifting 1 px/tick
        Assert.Empty(ProjectileThreats.Select(new[] { mist }, 100f, 20f));
        Assert.Single(ProjectileThreats.Select(new[] { mist }, 100f, 20f, playerVx: 6f / 16f));
        Assert.Empty(ProjectileThreats.Select(new[] { mist }, 100f, 20f, playerVx: -6f / 16f)); // running away
    }

    // The Evolution Beast's Nebula Sphere (1.4.4 AI 107): 5 px/tick, turns toward the player with inertia 10.
    private static EnemyMotion Sphere(float cx, float cy, float vx, float vy) =>
        new(cx, cy, 0.75f, 0.75f, vx, vy, Homing: 5f / 16f, HomingInertia: 10);

    [Fact]
    public void Select_AHomingSphereFiredPast_Counts_AStraightShotDoesNot()
    {
        // Fired straight up 6 tiles to the left of the player: flying on it misses, homing it turns in.
        Assert.Empty(ProjectileThreats.Select(new[] { new EnemyMotion(94f, 20f, 0.75f, 0.75f, 0f, -7f / 16f) }, 100f, 20f));
        Assert.Single(ProjectileThreats.Select(new[] { Sphere(94f, 20f, 0f, -7f / 16f) }, 100f, 20f));
    }

    [Fact]
    public void Home_TurnsTowardThePlayer_StopsTurningClose()
    {
        var s = Sphere(0f, 0f, 0f, 0f);
        var (vx, vy) = s.Home(0f, 0f, 0f, 0f, 10f, 0f);
        Assert.Equal(0.5f / 16f, vx, 5);  // (0 × 9 + 5 px/tick) / 10
        Assert.Equal(0f, vy, 5);
        Assert.Equal((0.1f, 0.2f), s.Home(0.1f, 0.2f, 0f, 0f, 2f, 0f)); // within 40 px: flies on
        Assert.Equal((0.1f, 0.2f), new EnemyMotion(0f, 0f, 0.4f, 0.4f, 0f, 0f).Home(0.1f, 0.2f, 0f, 0f, 10f, 0f)); // not homing
    }

    [Fact]
    public void Forecast_AHomingSphere_CatchesAStandingPlayer_NotOneRunningAwayFasterThanIt()
    {
        var me = new Nav.PlayerKinematics(50f, 39f, 0f, 0f, true);
        var sphere = Sphere(40f, 36f, 7f / 16f, 0f); // 10 tiles left, a bit above, fired at 7 px/tick
        var fast = Nav.PlayerPhysics.Vanilla with { MaxRunSpeed = 7f, RunAcceleration = 0.3f }; // Hermes Boots + Swiftness
        var stand = ContactPredictor.Forecast(me, sphere, new Maneuver(0, false), 40f, fast, 120);
        var away = ContactPredictor.Forecast(me, sphere, new Maneuver(1, false), 40f, fast, 120);
        var toward = ContactPredictor.Forecast(me, sphere, new Maneuver(-1, false), 40f, fast, 120);
        Assert.True(stand.Contact);
        Assert.True(toward.Contact);
        Assert.False(away.Contact, $"gap {away.MinGap}");
        Assert.True(toward.FirstContactTick < stand.FirstContactTick);
    }
}
