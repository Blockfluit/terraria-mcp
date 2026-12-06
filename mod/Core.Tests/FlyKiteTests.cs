using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class FlyKiteTests
{
    private static readonly FlightStats Angel = new(100, 0, 6.25f, 3f, 0.032f, true);
    private static readonly PlayerPhysics Phys = new(Flight: Angel);

    private static PlayerKinematics Air(float x, float feetY, float vx = 0f, float vy = 0f) => new(x, feetY, vx, vy, false);

    [Fact]
    public void OnTheGround_TakesOff()
    {
        var k = new FlyKite();
        Assert.Equal((true, false), k.Plan(new PlayerKinematics(10, 49, 0, 0, true), 0f, new FlightNow(100, 0, false)));
    }

    [Theory]
    [InlineData(3f, true, false)]   // below the band: climb
    [InlineData(10f, false, true)]  // in the band: hover
    [InlineData(20f, false, false)] // above: let go
    public void HeightBand(float height, bool hold, bool hover)
    {
        var k = new FlyKite();
        Assert.Equal((hold, hover), k.Plan(Air(10, 40), height, new FlightNow(80, 0, false)));
    }

    [Fact]
    public void LowOnWingTime_DropsToTheFloor_UntilItLands()
    {
        var k = new FlyKite();
        Assert.Equal((false, false), k.Plan(Air(10, 40), 3f, new FlightNow(FlyKite.ReserveTicks, 0, false)));
        Assert.True(k.Dropping);
        // Still dropping even though the wings would let it climb (no refill yet).
        Assert.Equal((false, false), k.Plan(Air(10, 45), 2f, new FlightNow(FlyKite.ReserveTicks, 0, false)));
        k.Plan(new PlayerKinematics(10, 49, 0, 0, true), 0f, new FlightNow(100, 0, false));
        Assert.False(k.Dropping);
    }

    [Fact]
    public void GroundBelow_IgnoresPlatformRows()
    {
        var g = new GridBuilder(30, 60).Fill(0, 50, 29, 59, '#').Fill(0, 42, 29, 42, '=').Parse().Grid;
        Assert.Equal(20f, FlyKite.GroundBelow(g, Air(10, 29)), 3);
    }

    [Fact]
    public void DashThreat_AimsAtThePlayer_SkipsFarAndDashingOnes()
    {
        var me = Air(10, 40);
        float pcx = 10 + PlayerPhysics.HitboxWidth / 2f;
        var hover = new EnemyMotion(pcx - 10f, 39.6875f, 2.5f, 2.5f, 0f, 0f);
        var far = new EnemyMotion(pcx + 40f, 39.6875f, 2.5f, 2.5f, 0f, 0f);
        var dashing = new EnemyMotion(pcx + 10f, 39.6875f, 2.5f, 2.5f, -0.8f, 0f);
        var v = DashThreat.Virtual(me, new[] { hover, far, dashing });
        var only = Assert.Single(v);
        Assert.True(only.VX > 0.79f && MathF.Abs(only.VY) < 0.05f);
        Assert.Equal(DashThreat.Ticks, only.MoveTicks);
    }

    /// <summary>A dash coming level at the player hovering in the air: on foot (no flight) the only answer is sideways
    /// (too slow), with wings evasion climbs or drops out of its line and the forecast is contact-free.</summary>
    [Fact]
    public void FlightEvasion_LeavesTheDashLine_Vertically()
    {
        var me = Air(50, 30, 0f, 0f);
        float pcx = 50 + PlayerPhysics.HitboxWidth / 2f, pcy = 30 + 1f - PlayerPhysics.HitboxHeightPx / 32f;
        var dash = new EnemyMotion(pcx - 16f, pcy, 2.5f, 2.5f, 0.8f, 0f, MoveTicks: 14);
        var ev = new Evasion(Phys);
        var d = ev.Tick(new EvasionInputs(me, dash, WeaponStyle.Ranged, 0, false, float.PositiveInfinity, true, true,
            Flight: new FlightNow(80, 0, false), PlanHover: true));
        Assert.True(d.Evading);
        var m = new Maneuver(d.Dir, d.Jump, d.Drop, d.Hover);
        var f = ContactPredictor.Forecast(me, dash, m, float.PositiveInfinity, Phys, Evasion.RangedHorizon, flight: new FlightNow(80, 0, false));
        Assert.False(f.Contact, $"chose {m}: contact at {f.FirstContactTick}");
        Assert.False(d.Hover); // hovering stays in the line
    }

    /// <summary>The same dash with a floor 12 tiles under the feet and a 10-tile cap (Solar: Crawltipedes dive at a player
    /// with no ground within 15 rows): the dodge never climbs.</summary>
    [Fact]
    public void FlightEvasion_OverTheHeightCap_NeverClimbs()
    {
        var me = Air(50, 30, 0f, 0f);
        float pcx = 50 + PlayerPhysics.HitboxWidth / 2f, pcy = 30 + 1f - PlayerPhysics.HitboxHeightPx / 32f;
        var dash = new EnemyMotion(pcx - 16f, pcy, 2.5f, 2.5f, 0.8f, 0f, MoveTicks: 14);
        var free = new Evasion(Phys).Tick(new EvasionInputs(me, dash, WeaponStyle.Ranged, 0, false, 43f, true, true,
            Flight: new FlightNow(80, 0, false), PlanHover: true));
        var capped = new Evasion(Phys).Tick(new EvasionInputs(me, dash, WeaponStyle.Ranged, 0, false, 43f, true, true,
            Flight: new FlightNow(80, 0, false), PlanHover: true, MaxFlyHeight: PillarRules.CrawltipedeSafeHeight));
        Assert.True(capped.Evading);
        Assert.False(capped.Jump);
        Assert.True(free.Jump || !free.Evading || free.Dir != 0); // uncapped: free to climb
    }

    [Fact]
    public void FlyKiteStrategy_ParsesAndNeedsARangedWeapon()
    {
        Assert.True(Strategies.TryParse("fly_kite", out var s));
        Assert.Equal(AttackStrategy.FlyKite, s);
        Assert.Equal(WeaponStyle.Ranged, Strategies.RequiredStyle(s));
        Assert.True(Strategies.KeepsMoving(s));
        Assert.Equal(Strategies.Band(AttackStrategy.Kite, 20f), Strategies.Band(s, 20f));
    }

    /// <summary>Without flight left given (no wings), fly_kite falls back to the ground kite: no flight semantics.</summary>
    [Fact]
    public void FlyKite_WithoutWings_RunsAsKite()
    {
        var g = new GridBuilder(120, 60).Fill(0, 50, 119, 59, '#').Parse().Grid;
        var me = new PlayerKinematics(60, 49, 0, 0, true);
        var boss = new EnemyMotion(70, 35, 2.5f, 2.5f, 0f, 0f);
        var d = new BossMovement(PlayerPhysics.Vanilla).Tick(new BossMoveInputs(me, g, new ArenaBounds(5, 115), boss, null,
            WeaponStyle.Ranged, 20f, true, true, AttackStrategy.FlyKite, 20f));
        Assert.False(d.Flying);
        var f = new BossMovement(Phys).Tick(new BossMoveInputs(me, g, new ArenaBounds(5, 115), boss, null,
            WeaponStyle.Ranged, 20f, true, true, AttackStrategy.FlyKite, 20f, Flight: new FlightNow(100, 0, false)));
        Assert.True(f.Flying);
        Assert.True(f.Jump); // takes off
    }

    [Fact]
    public void Breakout_PinnedAtAnEnd_FliesPastTheBoss_OverItWhenLevel()
    {
        var b = new Breakout();
        var arena = new ArenaBounds(0, 300);
        var level = new EnemyMotion(16f, 40f, 2.5f, 2.5f, 0f, 0f);
        Assert.Equal((1, true), b.Plan(arena, 5f, 40f, level));
        // Keeps going until the boss is behind.
        Assert.Equal((1, true), b.Plan(arena, 12f, 34f, level));
        Assert.Null(b.Plan(arena, 21f, 30f, level));
        Assert.False(b.Active);
    }

    [Fact]
    public void Breakout_BossWellAbove_GoesUnder_AndNotWithRoomBehind()
    {
        var b = new Breakout();
        var arena = new ArenaBounds(0, 300);
        var high = new EnemyMotion(290f, 25f, 2.5f, 2.5f, 0f, 0f);
        Assert.Equal((-1, false), b.Plan(arena, 296f, 40f, high));
        var b2 = new Breakout();
        Assert.Null(b2.Plan(arena, 150f, 40f, new EnemyMotion(160f, 40f, 2.5f, 2.5f, 0f, 0f)));
    }
}
