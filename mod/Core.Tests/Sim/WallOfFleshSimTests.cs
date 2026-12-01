using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// A Wall-of-Flesh-like boss for <see cref="MiniPhysics"/>, from the engine (Classic, test instance; dev_npcs samples):
/// the mouth's hitbox is 120x120 px; it sweeps toward the player at 1.5 px/tick at full life and, as the wiki says, at
/// 9/11/14/17 mph below 75/50/25/10% (×1.125/1.375/1.75/2.125). Touching its front edge: 50 damage. One Hungry
/// lunges out of it toward the player, up to <see cref="HungryReach"/> px ahead of the front edge and back every
/// <see cref="HungryPeriod"/> ticks (contact 30). The player's shots land at <see cref="StandDps"/> per tick while it
/// stands within 70 tiles, <see cref="RunDps"/> while it runs.
/// </summary>
public sealed class WallOfFleshSim
{
    public const float BaseSpeed = 1.5f, HalfPx = 60f, HungryReach = 22 * 16f, HungryHalf = 15f;
    public const int HungryPeriod = 150;
    public float StandDps = 70f / 60f, RunDps = 45f / 60f;

    public float X, Y; // mouth centre, px
    public int Dir;
    public float Life = 8000f;
    public int T;

    public WallOfFleshSim(float x, float y, int dir)
    {
        X = x;
        Y = y;
        Dir = dir;
    }

    public float Speed => Life switch
    {
        < 800f => BaseSpeed * 17f / 8f,
        < 2000f => BaseSpeed * 14f / 8f,
        < 4000f => BaseSpeed * 11f / 8f,
        < 6000f => BaseSpeed * 9f / 8f,
        _ => BaseSpeed,
    };

    public float Front => X + Dir * HalfPx;

    public EnemyMotion Motion => new(X / 16f, Y / 16f, HalfPx / 16f, HalfPx / 16f, Dir * Speed / 16f, 0f, 0f, 0f, 0f);

    /// <summary>The Hungry: ahead of the front edge at the player's height, swinging out and back.</summary>
    public (float X, float Y, float VX) Hungry(float pcy)
    {
        float phase = (T % HungryPeriod) / (float)HungryPeriod;
        float reach = HungryReach * (phase < 0.5f ? phase * 2f : 2f - phase * 2f);
        float vx = Dir * (HungryReach * 2f / HungryPeriod) * (phase < 0.5f ? 1f : -1f) + Dir * Speed;
        return (Front + Dir * reach, pcy, vx);
    }

    public void Step(bool playerStanding, float playerCx)
    {
        T++;
        X += Dir * Speed;
        if (MathF.Abs(playerCx - X) <= 70 * 16f) Life -= playerStanding ? StandDps : RunDps;
    }
}

/// <summary>
/// <see cref="BossMovement"/> with <c>Wall</c> on (<see cref="WallRunner"/>) against <see cref="WallOfFleshSim"/> on a
/// long flat bridge: the player stays ahead of the wall until it dies, and the bridge length it needs is about what the
/// docs plan (~1000-1200 tiles at ~70 standing DPS).
/// </summary>
public class WallOfFleshSimTests(ITestOutputHelper output)
{
    private const int Ground = 20, ImmunityTicks = 40;

    public sealed record Outcome(bool Killed, int WallHits, int HungryHits, int Ticks, float Travelled, bool Cornered,
        float MinGap, float InSight = 1f, float MaxGap = 0f);

    private static ArrayTileGrid Bridge(int width) =>
        new GridBuilder(width, Ground + 4).Fill(0, Ground, width - 1, Ground + 3, '#').Parse().Grid;

    private Outcome Fight(int bridge, AttackStrategy strategy = AttackStrategy.Auto, float keep = WallRunner.DefaultGap,
        int startX = 100, int maxTicks = 60 * 400, bool hungry = true, float? sight = null)
    {
        var g = Bridge(bridge);
        var arena = new ArenaBounds(2, bridge - 3);
        var sim = new MiniPhysics(g, new TilePoint(startX, Ground - 1));
        var wall = new WallOfFleshSim((startX - 75) * 16f, (Ground - 10) * 16f, 1);
        var m = new BossMovement();
        bool lastJump = false, cornered = false;
        int wallHits = 0, hungryHits = 0, immune = 0, t;
        float minGap = float.MaxValue, maxGap = 0f, x0 = sim.X;
        int seenTicks = 0;
        for (t = 0; t < maxTicks && wall.Life > 0; t++)
        {
            var k = sim.Kinematics;
            float pcx = sim.X + MiniPhysics.W / 2f, pcy = sim.Y + MiniPhysics.H / 2f;
            var others = new List<EnemyMotion>();
            var h = wall.Hungry(pcy);
            if (hungry) others.Add(new EnemyMotion(h.X / 16f, h.Y / 16f, WallOfFleshSim.HungryHalf / 16f,
                WallOfFleshSim.HungryHalf / 16f, h.VX / 16f, 0f, 0f, 0f, 0f));
            // With a view limit: the wall is in sight while its front edge is within it (the sim moves by its true
            // position either way; the real task carries the last sighting, which is the same for a steady wall).
            bool seen = sight is not { } sv || (pcx - wall.Front) / 16f <= sv;
            if (seen) seenTicks++;
            var d = m.Tick(new BossMoveInputs(k, g, arena, wall.Motion, others, WeaponStyle.Ranged, 40f, seen, true,
                strategy, keep, Wall: true, SightLeft: sight, SightRight: sight));
            cornered |= d.Cornered;
            bool blocked = k.OnGround && d.Dir != 0 && MathF.Abs(k.VelX) < 0.005f && t > 0;
            bool jump = JumpPulse.Next(d.Jump || blocked, k.OnGround, k.VelY, ref lastJump);
            sim.Step(new ControlIntent(d.Dir < 0, d.Dir > 0, jump, d.Drop, false, null));
            pcx = sim.X + MiniPhysics.W / 2f;
            wall.Step(MathF.Abs(sim.VX) < 0.5f, pcx);
            minGap = MathF.Min(minGap, (pcx - wall.Front) / 16f);
            if (seenTicks > 0) maxGap = MathF.Max(maxGap, (pcx - wall.Front) / 16f); // once it came into view

            if (immune > 0)
            {
                immune--;
                continue;
            }
            if (sim.X < wall.Front)
            {
                wallHits++;
                output.WriteLine($"  wall hit t={t} life={wall.Life:0} speed={wall.Speed} evading={d.Evading} dir={d.Dir} vx={sim.VX:0.00} hungry={hungryHits}");
                immune = ImmunityTicks;
                sim.VX = 6f; // knocked forward, as in the game
            }
            else if (hungry && MathF.Abs(h.X - pcx) < WallOfFleshSim.HungryHalf + MiniPhysics.W / 2f
                     && MathF.Abs(h.Y - pcy) < WallOfFleshSim.HungryHalf + MiniPhysics.H / 2f)
            {
                hungryHits++;
                if (hungryHits < 12) output.WriteLine($"  hungry hit t={t} life={wall.Life:0} gap={(pcx - wall.Front) / 16f:0.0} evading={d.Evading} dir={d.Dir} jump={d.Jump}");
                immune = ImmunityTicks;
            }
        }
        var o = new Outcome(wall.Life <= 0, wallHits, hungryHits, t, (sim.X - x0) / 16f, cornered, minGap,
            t > 0 ? seenTicks / (float)t : 1f, maxGap);
        output.WriteLine($"bridge {bridge} {strategy} keep {keep}: {o}");
        return o;
    }

    [Fact]
    public void Keeps_ahead_of_the_wall_on_a_long_bridge_until_it_dies()
    {
        var o = Fight(1500);
        Assert.True(o.Killed);
        Assert.Equal(0, o.WallHits);
        Assert.False(o.Cornered);
        Assert.True(o.MinGap > 0f, $"min gap {o.MinGap}");
        // 44 tiles (+ a second of its travel) keeps the Hungry out of reach until the last 10%, when the wall is
        // faster than the player and closes in whatever it does.
        Assert.InRange(o.HungryHits, 0, 10);
        Assert.InRange(o.Travelled, 800f, 1400f);
    }

    [Fact]
    public void Kite_keeps_moving_and_still_stays_ahead()
    {
        var o = Fight(1500, AttackStrategy.Kite);
        Assert.True(o.Killed);
        Assert.Equal(0, o.WallHits);
        Assert.True(o.MinGap > 0f, $"min gap {o.MinGap}");
    }

    [Fact]
    public void Holding_still_lets_the_wall_run_over_the_player()
    {
        var o = Fight(1500, AttackStrategy.Hold, maxTicks: 60 * 60);
        Assert.True(o.WallHits > 0);
    }

    [Fact]
    public void A_short_bridge_corners_the_player()
    {
        var o = Fight(400, maxTicks: 60 * 200);
        Assert.True(o.Cornered);
        Assert.True(o.WallHits > 0);
    }

    [Fact]
    public void With_instance_0s_view_the_wall_stays_in_sight()
    {
        // 1363x1360 window at zoom 1.133: ±37.6 tiles + the 4-tile margin of fair vision.
        var o = Fight(1500, sight: 41.6f, startX: 60);
        Assert.True(o.Killed);
        Assert.Equal(0, o.WallHits);
        Assert.True(o.InSight > 0.95f, $"in sight {o.InSight:P0}");
        Assert.True(o.MaxGap <= 41.6f, $"max gap {o.MaxGap}");
    }

    [Fact]
    public void A_gap_inside_the_hungry_reach_gets_bitten()
    {
        var o = Fight(1500, keep: 8f);
        Assert.True(o.HungryHits > 0);
    }
}

public class WallRunnerTests
{
    private static EnemyMotion Wall(float cx, float vx) => new(cx, 10f, 3.75f, 3.75f, vx, 0f);

    [Fact]
    public void Runs_when_the_gap_is_short_and_stands_once_it_is_wide_again()
    {
        var r = new WallRunner(28f); // speed 0.1 tiles/tick: starts running below 28 + 6 = 34, stands from 42
        Assert.Equal(1, r.Plan(Wall(100f, 0.1f), 120f, true)); // gap 16.25
        Assert.Equal(1, r.Plan(Wall(100f, 0.1f), 140f, true)); // 36.25: still running (band)
        Assert.Equal(0, r.Plan(Wall(100f, 0.1f), 146f, true)); // 42.25 >= 42: stand
        Assert.Equal(0, r.Plan(Wall(100f, 0.1f), 140f, true)); // inside the band: keep standing
        Assert.Equal(1, r.Plan(Wall(100f, 0.1f), 137f, true)); // 33.25 < 34: run
        Assert.Equal(1, r.Plan(Wall(100f, 0.19f), 300f, true)); // as fast as the player: always run
        // Hermes Boots (6 px/tick): the wall at 17 mph (0.206 tiles/tick) is still slower, so stand when the gap is wide
        var h = new WallRunner(28f);
        Assert.Equal(0, h.Plan(Wall(100f, 0.206f), 300f, true, playerSpeed: 6f / 16f));
        Assert.Equal(1, h.Plan(Wall(100f, 0.206f), 130f, true, playerSpeed: 6f / 16f)); // 26.25 < 28 + 12.4: run
        Assert.Equal(1, h.Plan(Wall(100f, 0.36f), 300f, true, playerSpeed: 6f / 16f));  // a wall as fast as the boots
        var k = new WallRunner(28f);
        Assert.Equal(-1, k.Plan(Wall(100f, 0.1f), 160f, true, keepMoving: true)); // wide gap: walk back toward it
        Assert.Equal(0, k.Plan(Wall(100f, 0.1f), 160f, true, keepMoving: true, canToward: false));
        Assert.Equal(1, k.Plan(Wall(100f, 0.1f), 130f, true, keepMoving: true)); // short: run
    }

    [Fact]
    public void Keeps_the_wall_inside_the_view_and_waits_for_it_out_of_sight()
    {
        var r = new WallRunner(44f); // without a view: starts below 44 + 6 = 50
        Assert.Equal(1, r.Plan(Wall(100f, 0.1f), 148f, true)); // gap 44.25
        var v = new WallRunner(44f);
        // A view of 41.6 tiles: the start gap is capped (41.6 - 2 - 4 - slide 1.4 = ~34), so a gap of 36 stands.
        Assert.InRange(v.StartGapIn(0.1f, 41.6f), 33f, 35f);
        Assert.Equal(0, v.Plan(Wall(100f, 0.1f), 140f, true, sight: 41.6f));
        Assert.Equal(1, v.Plan(Wall(100f, 0.1f), 130f, true, sight: 41.6f)); // 26: run
        // Running fast near the view's edge: stop now, the slide carries the rest.
        Assert.Equal(0, v.Plan(Wall(100f, 0.1f), 139f, true, sight: 41.6f, playerVx: 0.375f));
        // Out of sight (its last sighting carried along): wait for it, unless it would be inside the Hungry's reach.
        var o = new WallRunner(44f);
        Assert.Equal(0, o.Plan(Wall(100f, 0.1f), 130f, true, sight: 41.6f, seen: false));
        Assert.Equal(1, o.Plan(Wall(100f, 0.1f), 115f, true, sight: 41.6f, seen: false)); // 11 < 16
    }

    [Fact]
    public void Direction_comes_from_its_motion_else_from_where_the_player_is_and_never_flips()
    {
        var r = new WallRunner();
        Assert.Equal(-1, r.Direction(Wall(100f, 0f), 50f));
        Assert.Equal(-1, r.Direction(Wall(100f, 0.2f), 150f));
        var r2 = new WallRunner();
        Assert.Equal(1, r2.Direction(Wall(100f, 0.09f), 50f));
    }

    [Fact]
    public void Never_steps_when_the_way_ahead_is_closed_and_reports_cornered()
    {
        var r = new WallRunner(28f);
        var w = Wall(100f, 0.1f);
        Assert.Equal(0, r.Plan(w, 110f, canAway: false));
        Assert.True(r.Cornered(new ArenaBounds(0, 112), w, 110f));
        Assert.False(r.Cornered(new ArenaBounds(0, 400), w, 110f));
        Assert.Equal(3f, r.RoomAhead(new ArenaBounds(0, 112), 110f));
    }

    [Fact]
    public void Shoots_an_eye_before_the_mouth_and_only_what_it_can_see()
    {
        var parts = new[]
        {
            new WallTarget.Part(1, 12, 20f, true, true), new WallTarget.Part(2, 0, 30f, true, true),
            new WallTarget.Part(3, 0, 25f, true, false),
        };
        Assert.Equal(2, WallTarget.Pick(parts));
        Assert.Equal(1, WallTarget.Pick(parts.Where(p => p.Id != 2)));
        Assert.Null(WallTarget.Pick(new[] { new WallTarget.Part(1, 12, 20f, false, true) }));
    }
}

public class VoodooGuardTests
{
    [Fact]
    public void Holds_fire_over_lava_and_unknown_depths_not_over_ground()
    {
        var g = new GridBuilder(10, 30).Fill(0, 20, 4, 29, 'L').Fill(5, 20, 9, 29, '#').Parse().Grid;
        Assert.True(VoodooGuard.LavaBelow(g, 2, 5));
        Assert.False(VoodooGuard.LavaBelow(g, 8, 5, drift: 3)); // columns 5..11: ground (past the grid's edge too)
        Assert.True(VoodooGuard.LavaBelow(g, 7, 5));             // column 4 (lava) is within the drift
        Assert.False(VoodooGuard.LavaBelow(g, 7, 5, drift: 0));
        Assert.True(VoodooGuard.HoldFire(true, guideAlive: true, lavaBelow: true));
        Assert.False(VoodooGuard.HoldFire(true, guideAlive: false, lavaBelow: true)); // no Guide: no summon
        Assert.False(VoodooGuard.HoldFire(false, guideAlive: true, lavaBelow: true));
    }
}
