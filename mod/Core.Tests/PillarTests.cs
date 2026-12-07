using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class PillarTests
{
    [Fact]
    public void Pillars_ByNpcType()
    {
        Assert.Equal(Pillar.Solar, PillarRules.PillarOf(517));
        Assert.Equal(Pillar.Vortex, PillarRules.PillarOf(422));
        Assert.Equal(Pillar.Nebula, PillarRules.PillarOf(507));
        Assert.Equal(Pillar.Stardust, PillarRules.PillarOf(493));
        Assert.Null(PillarRules.PillarOf(439));
        Assert.Equal("Vortex Pillar", PillarRules.Name(Pillar.Vortex));
    }

    [Fact]
    public void Step_ShieldFirstThenThePillar()
    {
        Assert.Equal(PillarRules.Step.ClearShield, PillarRules.StepFor(100));
        Assert.Equal(PillarRules.Step.ClearShield, PillarRules.StepFor(1));
        Assert.Equal(PillarRules.Step.FightPillar, PillarRules.StepFor(0));
    }

    [Fact]
    public void Nearest_PillarOnly()
    {
        var npcs = new[] { (1, 439, 0f, 0f), (2, 517, 500f, 0f), (3, 422, -200f, 10f) };
        Assert.Equal((3, Pillar.Vortex), PillarRules.Nearest(npcs, 0, 0));
        Assert.Null(PillarRules.Nearest(new[] { (1, 439, 0f, 0f) }, 0, 0));
    }

    [Fact]
    public void PickEnemy_NearestInSightAndRange()
    {
        var e = new[] { new PillarRules.Enemy(1, 5f, false, 100), new PillarRules.Enemy(2, 12f, true, 100),
            new PillarRules.Enemy(3, 8f, true, 100), new PillarRules.Enemy(4, 60f, true, 100) };
        Assert.Equal(3, PillarRules.PickEnemy(e, 50f));
        Assert.Null(PillarRules.PickEnemy(new[] { new PillarRules.Enemy(4, 60f, true, 100) }, 50f));
        // A shooter in range first; a rolling Selenian never.
        var f = new[] { new PillarRules.Enemy(1, 5f, true, 100), new PillarRules.Enemy(2, 30f, true, 100, Shooter: true),
            new PillarRules.Enemy(3, 2f, true, 100, Reflecting: true) };
        Assert.Equal(2, PillarRules.PickEnemy(f, 50f));
        Assert.Equal(1, PillarRules.PickEnemy(f.Where(x => !x.Shooter), 50f));

    }

    [Fact]
    public void PickEnemy_StraysOnlyClose()
    {
        // A jungle Derpling 20 tiles off is no shield kill: left alone; one at 8 tiles is about to hit: shot.
        Assert.Null(PillarRules.PickEnemy(new[] { new PillarRules.Enemy(1, 20f, true, 100, Stray: true) }, 50f));
        Assert.Equal(1, PillarRules.PickEnemy(new[] { new PillarRules.Enemy(1, 8f, true, 100, Stray: true) }, 50f));
        Assert.Equal(2, PillarRules.PickEnemy(new[] { new PillarRules.Enemy(1, 20f, true, 100, Stray: true), new PillarRules.Enemy(2, 40f, true, 100) }, 50f));
        Assert.True(PillarRules.IsCelestialEnemy(420)); // Nebula Floater
        Assert.True(PillarRules.IsCelestialEnemy(518)); // Drakanian
        Assert.False(PillarRules.IsCelestialEnemy(PillarRules.Vortex));
        Assert.False(PillarRules.IsCelestialEnemy(PillarRules.Nebula));
        Assert.False(PillarRules.IsCelestialEnemy(1));
    }

    [Fact]
    public void Approach_ShieldUpFarAndNoEnemy()
    {
        Assert.True(PillarRules.Approach(234f, shieldDown: false, enemyInRange: false, approaching: false));
        Assert.False(PillarRules.Approach(234f, shieldDown: false, enemyInRange: true, approaching: false));
        Assert.True(PillarRules.Approach(234f, shieldDown: true, enemyInRange: true, approaching: false));  // shield down: walk in anyway
        Assert.False(PillarRules.Approach(100f, shieldDown: true, enemyInRange: false, approaching: false));
        Assert.True(PillarRules.Approach(55f, shieldDown: true, enemyInRange: false, approaching: true));
        Assert.False(PillarRules.Approach(44f, shieldDown: true, enemyInRange: false, approaching: true));
        Assert.True(PillarRules.ApproachTolerance(true) < PillarRules.DownApproachStopTiles);
        // Hysteresis: starts beyond 110, keeps going down to 90.
        Assert.False(PillarRules.Approach(100f, false, false, approaching: false));
        Assert.True(PillarRules.Approach(100f, false, false, approaching: true));
        Assert.False(PillarRules.Approach(85f, false, false, approaching: true));
    }

    [Fact]
    public void Reflectors_InTheLineOfFireBlockTheShot()
    {
        Assert.True(PillarRules.InLineOfFire(0, 0, 20, 0, 10, 1.5f));
        Assert.False(PillarRules.InLineOfFire(0, 0, 20, 0, 10, 5f));
        Assert.False(PillarRules.InLineOfFire(0, 0, 20, 0, 30, 0)); // behind the target
        var e = new[] { new PillarRules.Enemy(1, 5f, true, 100, Blocked: true), new PillarRules.Enemy(2, 9f, true, 100) };
        Assert.Equal(2, PillarRules.PickEnemy(e, 50f));
    }

    [Fact]
    public void Status_Text()
    {
        Assert.Contains("37 kills left", PillarRules.Status(Pillar.Solar, 37, 20000, 20000));
        Assert.Contains("shield down: 12000/20000", PillarRules.Status(Pillar.Nebula, 0, 12000, 20000));
    }

    [Fact]
    public void FightArena_ShieldDownKeepsNearThePillar()
    {
        var a = new ArenaBounds(-190, 190);
        Assert.Equal(a, PillarRules.FightArena(a, 70f, shieldDown: false));
        Assert.Equal(new ArenaBounds(40, 100), PillarRules.FightArena(a, 70f, shieldDown: true));
        Assert.Equal(new ArenaBounds(150, 190), PillarRules.FightArena(a, 180f, shieldDown: true)); // clipped by the arena end
        Assert.Equal(new ArenaBounds(270, 330), PillarRules.FightArena(a, 300f, shieldDown: true)); // pillar beyond the arena
        Assert.Null(PillarRules.FightArena(null, 70f, shieldDown: true));
    }

    [Fact]
    public void Selenian_ReflectsOnlyWhileSpinningOrAboutTo()
    {
        Assert.True(PillarRules.SelenianReflects(spinning: true, 40, 10));
        Assert.False(PillarRules.SelenianReflects(spinning: false, 40, 10));   // landed, walking: the arrow lands first
        Assert.True(PillarRules.SelenianReflects(spinning: false, 12, 10));    // cooldown ends before the shot arrives
        Assert.True(PillarRules.SelenianReflects(spinning: false, 0, 5));      // ready (or winding up: ai[2] < 0)
        Assert.True(PillarRules.SelenianReflects(spinning: false, -3, 5));
        Assert.Equal(20f, PillarRules.FlightTicks(20f, 16f));
        Assert.Equal(40f, PillarRules.FlightTicks(20f, 0f));                   // unknown speed: 8 px/tick
    }

    [Fact]
    public void Walk_InAPillarZoneAutoDefendNeverPausesIt()
    {
        Assert.False(PillarRules.WalkUninterruptible(defend: true, inPillarZone: false));
        Assert.True(PillarRules.WalkUninterruptible(defend: true, inPillarZone: true));
        Assert.True(PillarRules.WalkUninterruptible(defend: false, inPillarZone: false));
    }

    [Fact]
    public void SelenianAndSroller_LungeTiming_FromTheirAiState()
    {
        Assert.Null(PillarRules.SelenianLungeIn(-7f));            // spinning: its real motion is the forecast
        Assert.Equal(1, PillarRules.SelenianLungeIn(-6f));        // leaps on the next tick
        Assert.Equal(6, PillarRules.SelenianLungeIn(-1f));
        Assert.Equal(7, PillarRules.SelenianLungeIn(0f));
        Assert.Equal(26, PillarRules.SelenianLungeIn(20f));       // walking after a landing: cooldown + windup
        Assert.Equal(31, PillarRules.SrollerRollIn(1f, 0f));
        Assert.Equal(1, PillarRules.SrollerRollIn(1f, 30f));
        Assert.Null(PillarRules.SrollerRollIn(0f, 300f));         // walking: its curl is the telegraph
    }

    // Player standing on a floor whose top edge is row 10 (feet row 9), the Selenian (22 x 56 px) on it to the right.
    private static PlayerKinematics Standing(float x) => new(x + 0.375f, 9f, 0f, 0f, true);
    private static EnemyMotion Selenian(float cx, int? at) =>
        new(cx, 10f - 1.75f, 11f / 16f, 1.75f, 0f, 0f, Gravity: 0.3f / 16f, Lunge: at is { } t ? PillarRules.SelenianLunge(t) : null);

    [Fact]
    public void SelenianLeap_ForecastHitsAStandingPlayer_ThatItsWalkNeverReaches()
    {
        var still = ContactPredictor.Forecast(Standing(10), Selenian(19f, null), new Maneuver(0, false), 10f, PlayerPhysics.Vanilla, 36);
        var leap = ContactPredictor.Forecast(Standing(10), Selenian(19f, 3), new Maneuver(0, false), 10f, PlayerPhysics.Vanilla, 36);
        Assert.False(still.Contact);
        Assert.True(leap.Contact);
        Assert.InRange(leap.FirstContactTick!.Value, 8, 16);       // 3 ticks + ~8 tiles at 1 tile/tick
    }

    [Fact]
    public void SelenianLeap_FromFarFallsShortOfAStandingPlayer()
    {
        // 25 tiles: gravity brings it down on the floor before it gets there (it slides on, braking).
        var f = ContactPredictor.Forecast(Standing(10), Selenian(36f, 1), new Maneuver(0, false), 10f, PlayerPhysics.Vanilla, 36);
        Assert.False(f.Contact);
    }

    [Fact]
    public void Lunge_AimsAtThePlayerWhereItIsAtTheLeap()
    {
        var lg = PillarRules.SelenianLunge(1);
        var (vx, vy) = lg.Aim(0f, 0f, 10f, 0f);                    // level target 10 tiles right: aimed 30 px over its top
        Assert.True(vx > 0.98f && vy < 0f);
        Assert.Equal(1f, MathF.Sqrt(vx * vx + vy * vy), 3);
        var (rx, ry) = PillarRules.SrollerRoll(1).Aim(0f, 0f, -10f, 0f);
        Assert.True(rx < 0f);
        Assert.Equal(-0.2f, ry / MathF.Abs(rx), 3);                // the lob: 0.2 × dx higher
    }

    [Fact]
    public void GoopForecastMatchesStraightThenFallingPath()
    {
        // A goop 5 ticks old (ai[0] = 5): 10 more straight ticks, then 0.1 px/tick² (game order: velocity, then move).
        float y = 0f, vy = -3f / 16f;
        var (fy, fvy, g) = PillarRules.GoopForecast(5f, y, vy);
        for (int t = 1; t <= 60; t++)
        {
            if (t > 10) vy += 0.1f / 16f;
            y += vy;
            fvy += g;
            fy += fvy;
            if (t >= 10) Assert.InRange(fy - y, -0.1f, 0.1f);
        }
        // Old enough to fall already: no shift.
        Assert.Equal((2f, 0.5f, 0.1f / 16f), PillarRules.GoopForecast(15f, 2f, 0.5f));
    }

    [Fact]
    public void StormDiverFiresWhenTheChargeEnds()
    {
        Assert.Equal(10, PillarRules.StormDiverFireIn(20f, 300f, -100f, true));
        Assert.Null(PillarRules.StormDiverFireIn(20f, 100f, -300f, true));   // over 45° above: no aim
        Assert.Null(PillarRules.StormDiverFireIn(20f, 300f, 0f, false));     // no clear line
        Assert.Null(PillarRules.StormDiverFireIn(20f, 900f, 0f, true));      // beyond 800 px
        Assert.Null(PillarRules.StormDiverFireIn(-100f, 300f, 0f, true));    // cooling down
        // The laser flies at the player's centre at 30 px/tick.
        var (vx, vy) = PillarRules.StormDiverLaser(5).Aim(0f, 0f, 10f, -PlayerPhysics.HitboxHeightPx / 32f);
        Assert.Equal(30f / 16f, vx, 3);
        Assert.Equal(0f, vy, 3);
    }

    [Fact]
    public void ChargingLaserCountsAsIncomingWithinTheHorizon()
    {
        var soon = new EnemyMotion(20f, 0f, 0.5f, 0.5f, 0f, 0f, Lunge: PillarRules.StormDiverLaser(8));
        var late = soon with { Lunge = PillarRules.StormDiverLaser(ProjectileThreats.HorizonTicks + 1) };
        Assert.Single(ProjectileThreats.Select(new[] { soon, late }, 0f, 0f));
    }

    [Fact]
    public void DistortedPlayerFloatsWithThePull()
    {
        // Centre at 60 px into the 120 px wave: pulled up at 5 px/tick. A shot hangs 3 tiles over the head.
        var me = new PlayerKinematics(3.75f - PlayerPhysics.HitboxWidth / 2f, 10f, 0f, 0f, false);
        var shot = new EnemyMotion(3.75f, 11f - PlayerPhysics.HitboxHeightPx / 16f - 3f, 0.25f, 0.25f, 0f, 0f);
        var distorted = PlayerPhysics.Vanilla with { Distorted = true };
        Assert.True(ContactPredictor.Forecast(me, shot, new Maneuver(0, false), 40f, distorted, 36).Contact);
        Assert.False(ContactPredictor.Forecast(me, shot, new Maneuver(0, false), 40f, PlayerPhysics.Vanilla, 36).Contact);
        Assert.Equal(-5f / 16f, PlayerPhysics.DistortedPull(3.75f), 4);
        Assert.Equal(5f / 16f, PlayerPhysics.DistortedPull(0f), 4);
    }
}

