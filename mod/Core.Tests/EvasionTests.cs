using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class ContactPredictorTests
{
    // Player standing on a floor whose top edge is row 10: feet row 9, hitbox left at x + 0.375.
    private static PlayerKinematics Standing(float x, float velX = 0f) => new(x + 0.375f, 9f, velX, 0f, true);
    private const float Floor = 10f;
    private static float PlayerCX(float x) => x + 1f;

    /// <summary>A 1.25 x 2.5 tile walker on the floor.</summary>
    private static EnemyMotion Walker(float cx, float vx) => new(cx, Floor - 1.25f, 0.6f, 1.25f, vx, 0f, Gravity: 0.3f / 16f);

    [Fact]
    public void ApproachingWalker_PredictsContact_WhenStandingStill()
    {
        var f = ContactPredictor.Forecast(Standing(10), Walker(PlayerCX(10) + 3f, -2f / 16f), new Maneuver(0, false), Floor,
            PlayerPhysics.Vanilla, 36);
        Assert.True(f.Contact);
        Assert.InRange(f.FirstContactTick!.Value, 10, 25);
    }

    [Fact]
    public void ApproachingWalker_RunningAwayAtFullSpeed_AvoidsContact()
    {
        var f = ContactPredictor.Forecast(Standing(10, velX: -3f / 16f), Walker(PlayerCX(10) + 3f, -1.5f / 16f),
            new Maneuver(-1, false), Floor, PlayerPhysics.Vanilla, 36);
        Assert.False(f.Contact);
    }

    [Fact]
    public void RecedingEnemy_NoContact()
    {
        var f = ContactPredictor.Forecast(Standing(10), Walker(PlayerCX(10) + 3f, 2f / 16f), new Maneuver(0, false), Floor,
            PlayerPhysics.Vanilla, 36);
        Assert.False(f.Contact);
        Assert.True(f.MinGap > 1f);
    }

    [Fact]
    public void AlreadyOverlapping_IsContactAtTickZero()
    {
        var f = ContactPredictor.Forecast(Standing(10), Walker(PlayerCX(10), 0f), new Maneuver(0, false), Floor, PlayerPhysics.Vanilla, 36);
        Assert.Equal(0, f.FirstContactTick);
    }

    [Fact]
    public void LowFlyerSkimmingTheFloor_IsJumpedOver()
    {
        // A small flyer gliding along at knee height straight at the player: standing gets hit, a jump clears it.
        var flyer = new EnemyMotion(PlayerCX(10) + 4f, Floor - 0.5f, 0.5f, 0.5f, -5f / 16f, 0f);
        var stand = ContactPredictor.Forecast(Standing(10), flyer, new Maneuver(0, false), Floor, PlayerPhysics.Vanilla, 36);
        var jump = ContactPredictor.Forecast(Standing(10), flyer, new Maneuver(0, true), Floor, PlayerPhysics.Vanilla, 36);
        Assert.True(stand.Contact);
        Assert.False(jump.Contact);
    }

    [Fact]
    public void FallingEnemy_DoesNotSinkThroughTheFloor()
    {
        // A slime dropping onto the floor 4 tiles beside the player must not be predicted to slide under it.
        var slime = new EnemyMotion(PlayerCX(10) + 4f, Floor - 6f, 1f, 0.75f, 0f, 2f / 16f, Gravity: 0.3f / 16f);
        var f = ContactPredictor.Forecast(Standing(10), slime, new Maneuver(0, false), Floor, PlayerPhysics.Vanilla, 60);
        Assert.False(f.Contact);
    }

    [Fact]
    public void FloorBelow_FindsPlatformOrGround()
    {
        var (g, _) = new GridBuilder(10, 20).Fill(0, 15, 9, 15, '#').Fill(0, 8, 9, 8, '=').Parse();
        Assert.Equal(8f, ContactPredictor.FloorBelow(g, new PlayerKinematics(3.375f, 5f, 0, 0.1f, false)));
        Assert.Equal(15f, ContactPredictor.FloorBelow(g, new PlayerKinematics(3.375f, 10f, 0, 0.1f, false)));
        Assert.Equal(float.PositiveInfinity, ContactPredictor.FloorBelow(g, new PlayerKinematics(3.375f, 16f, 0, 0.1f, false), 2));
    }

    [Fact]
    public void LowCeiling_CutsTheJumpShort_SoALowFlyerStillHits()
    {
        // The same knee-height flyer as above, but under a 3-high ceiling (air rows 7-9, solid row 6: its bottom edge
        // is y 7): the head bumps at once and the jump can't clear it.
        var flyer = new EnemyMotion(PlayerCX(10) + 4f, Floor - 0.5f, 0.5f, 0.5f, -5f / 16f, 0f);
        var room = new BodySpace(7f, float.NegativeInfinity, float.PositiveInfinity);
        var jump = ContactPredictor.Forecast(Standing(10), flyer, new Maneuver(0, true), Floor, PlayerPhysics.Vanilla, 36,
            space: room);
        Assert.True(jump.Contact);
        var open = ContactPredictor.Forecast(Standing(10), flyer, new Maneuver(0, true), Floor, PlayerPhysics.Vanilla, 36,
            space: BodySpace.Open);
        Assert.False(open.Contact);
    }

    [Fact]
    public void Wall_StopsTheStepBack()
    {
        // A walker coming from the right; running left gets away in the open but not with a wall 1 tile behind.
        var me = Standing(10, velX: -3f / 16f);
        var w = Walker(PlayerCX(10) + 3f, -1.5f / 16f);
        Assert.False(ContactPredictor.Forecast(me, w, new Maneuver(-1, false), Floor, PlayerPhysics.Vanilla, 36).Contact);
        var walled = new BodySpace(float.NegativeInfinity, 9.5f, float.PositiveInfinity);
        Assert.True(ContactPredictor.Forecast(me, w, new Maneuver(-1, false), Floor, PlayerPhysics.Vanilla, 36, space: walled).Contact);
    }

    [Fact]
    public void Scan_FindsCeilingAndWalls()
    {
        // Floor row 10, a 3-high corridor (rows 7-9 air, ceiling row 6), walls at x 2 and x 14; player feet-left (5, 9).
        var (g, _) = new GridBuilder(20, 14).Fill(0, 10, 19, 13, '#').Fill(0, 0, 19, 6, '#').Fill(2, 7, 2, 9, '#')
            .Fill(14, 7, 14, 9, '#').Parse();
        var s = BodySpace.Scan(g, new PlayerKinematics(5.375f, 9f, 0f, 0f, true));
        Assert.Equal(7f, s.Ceiling);
        Assert.Equal(3f, s.MinLeft);
        Assert.Equal(14f, s.MaxRight);
        // A 1-tile step (only the feet row solid) is no wall.
        var (g2, _) = new GridBuilder(20, 24).Fill(0, 20, 19, 23, '#').Fill(8, 19, 8, 19, '#').Parse();
        var s2 = BodySpace.Scan(g2, new PlayerKinematics(5.375f, 19f, 0f, 0f, true));
        Assert.Equal(float.PositiveInfinity, s2.MaxRight);
        Assert.Equal(float.NegativeInfinity, s2.Ceiling);
    }

    [Theory]
    [InlineData(0f, 1, 0.005f)]
    [InlineData(0f, -1, -0.005f)]
    public void Run_AcceleratesTowardDir(float vx, int dir, float expected) =>
        Assert.Equal(expected, ContactPredictor.Run(vx, dir, true, 0.005f, 0.1875f, 0.0125f), 4);

    [Fact]
    public void Run_NoKeySlowsToStop()
    {
        Assert.Equal(0f, ContactPredictor.Run(0.01f, 0, true, 0.005f, 0.1875f, 0.0125f));
        Assert.Equal(0.1f - 0.0125f, ContactPredictor.Run(0.1f, 0, true, 0.005f, 0.1875f, 0.0125f), 4);
    }
}

public class EvasionTests
{
    private const float Floor = 10f;
    private static PlayerKinematics Standing(float x, float velX = 0f) => new(x + 0.375f, 9f, velX, 0f, true);
    private static EnemyMotion Walker(float cx, float vx) => new(cx, Floor - 1.25f, 0.6f, 1.25f, vx, 0f, Gravity: 0.3f / 16f);

    private static EvasionInputs In(PlayerKinematics me, EnemyMotion e, WeaponStyle style = WeaponStyle.Ranged, int planDir = 0,
        bool safeLeft = true, bool safeRight = true) =>
        new(me, e, style, planDir, false, Floor, safeLeft, safeRight);

    [Fact]
    public void NoThreat_FollowsPlan()
    {
        var d = new Evasion().Tick(In(Standing(10), Walker(40, 0f), planDir: 1));
        Assert.False(d.Evading);
        Assert.Equal(1, d.Dir);
        Assert.False(d.Started);
    }

    [Fact]
    public void ChargingEnemy_BacksAway()
    {
        // Enemy 3 tiles to the right charging left: run left.
        var d = new Evasion().Tick(In(Standing(10), Walker(14, -3f / 16f), planDir: 1));
        Assert.True(d.Evading);
        Assert.True(d.Started);
        Assert.Equal(-1, d.Dir);
    }

    [Fact]
    public void ChargingEnemy_UnsafeBehind_JumpsOverInstead()
    {
        // A hole to the left: can't back off, so jump (over a low flyer) rather than stand and take it.
        var flyer = new EnemyMotion(15f, Floor - 0.5f, 0.5f, 0.5f, -5f / 16f, 0f);
        var d = new Evasion().Tick(In(Standing(10), flyer, safeLeft: false));
        Assert.True(d.Evading);
        Assert.NotEqual(-1, d.Dir);
        Assert.True(d.Jump);
    }

    [Fact]
    public void Corridor_DoesNotJumpUnderALowCeiling()
    {
        // A crowd walker closing in from the right in a 3-high corridor with room behind: back off (or stand), never jump
        // (the jump is cut short at once and changes nothing but the swing timing).
        var room = new BodySpace(7f, 0f, float.PositiveInfinity);
        var d = new Evasion().Tick(In(Standing(10), Walker(14, -2f / 16f)) with { Space = room });
        Assert.True(d.Evading);
        Assert.False(d.Jump);
        Assert.Equal(-1, d.Dir);
    }

    [Fact]
    public void SixHighCorridor_StepsBackOrStands_AHopIsTheLastChoice()
    {
        // A 6-high cave corridor (3 free rows above the head): a hop ends at the ceiling and comes down among the rest of
        // the crowd. With room behind the dodge is a step back, never a hop.
        var low = new EnemyMotion(13f, Floor - 0.6f, 0.9f, 0.6f, -3f / 16f, 0f);
        var corridor = new BodySpace(Floor - PlayerPhysics.HitboxHeightPx / 16f - 3f, float.NegativeInfinity, float.PositiveInfinity);
        Assert.InRange(corridor.Headroom(Floor)!.Value, 2.9f, 3.1f);
        Assert.True(corridor.Headroom(Floor) < Evasion.LowCeilingRows);
        var back = new Evasion().Tick(In(Standing(10), low) with { Space = corridor });
        Assert.True(back.Evading && !back.Jump && back.Dir == -1, $"{back}");
        // Two crowd walkers closing in from both sides (every move ends in contact): in the open the pick may be a hop
        // that touches a few ticks later; under the low ceiling it is not worth it unless it buys LowCeilingHopTicks.
        var others = new[] { Walker(6.5f, 2f / 16f) };
        var open = new Evasion().Tick(In(Standing(10), Walker(14f, -2f / 16f)) with { Others = others });
        var d = new Evasion().Tick(In(Standing(10), Walker(14f, -2f / 16f)) with { Others = others, Space = corridor });
        Assert.True(open.Evading && d.Evading);
        Assert.False(d.Jump, $"open {open}, corridor {d}");
    }

    [Fact]
    public void LowFlyer_UnderLowCeiling_WithWallBehind_StandsInsteadOfJumping()
    {
        // Can't back off (wall), can't jump over (ceiling): the open-air pick would be a jump; here every move hits, and
        // the jump buys nothing, so it must not be the choice that only looks better on paper.
        var flyer = new EnemyMotion(15f, Floor - 0.5f, 0.5f, 0.5f, -5f / 16f, 0f);
        var open = new Evasion().Tick(In(Standing(10), flyer, safeLeft: false));
        Assert.True(open.Jump);
        var room = new BodySpace(7f, 10.375f, float.PositiveInfinity);
        var d = new Evasion().Tick(In(Standing(10), flyer, safeLeft: false) with { Space = room });
        Assert.True(d.Evading);
        Assert.False(d.Jump);
    }

    [Fact]
    public void NeverPicksAnUnsafeDirection()
    {
        var d = new Evasion().Tick(In(Standing(10), Walker(14, -3f / 16f), safeLeft: false, safeRight: false));
        Assert.Equal(0, d.Dir);
    }

    [Fact]
    public void UnsafePlanDirection_IsDroppedEvenWithoutThreat()
    {
        var d = new Evasion().Tick(In(Standing(10), Walker(40, 0f), planDir: 1, safeRight: false));
        Assert.Equal(0, d.Dir);
    }

    [Fact]
    public void Melee_StillClosesInWhenEnemyIsNotComing()
    {
        // Idle enemy 4 tiles away: melee plan (step toward) isn't overridden.
        var d = new Evasion().Tick(In(Standing(10), Walker(15, 0f), WeaponStyle.Melee, planDir: 1));
        Assert.False(d.Evading);
        Assert.Equal(1, d.Dir);
    }

    [Fact]
    public void Melee_LooksLessFarAheadThanRanged()
    {
        // A slow walker 3 tiles off: ranged already backs off, melee keeps its ground to swing.
        var e = Walker(14.5f, -1.2f / 16f);
        Assert.True(new Evasion().Tick(In(Standing(10), e, WeaponStyle.Ranged)).Evading);
        Assert.False(new Evasion().Tick(In(Standing(10), e, WeaponStyle.Melee)).Evading);
    }

    [Fact]
    public void Dodge_StaysOnForReleaseTicks_ThenReturnsToPlan()
    {
        var ev = new Evasion();
        Assert.True(ev.Tick(In(Standing(10), Walker(14, -3f / 16f))).Started);
        var calm = In(Standing(10), Walker(40, 0f), planDir: 1);
        for (int t = 1; t < Evasion.ReleaseTicks; t++)
        {
            var d = ev.Tick(calm);
            Assert.True(d.Evading);
            Assert.False(d.Started);
        }
        Assert.False(ev.Tick(calm).Evading);
        Assert.True(ev.Tick(In(Standing(10), Walker(14, -3f / 16f))).Started); // a new dodge counts again
    }
}

public class JumpPulseTests
{
    [Fact]
    public void PressesOnGround_HoldsWhileRising_ReleasesBeforeNextJump()
    {
        bool last = false;
        Assert.True(JumpPulse.Next(true, onGround: true, 0f, ref last));
        Assert.True(JumpPulse.Next(true, onGround: false, -0.3f, ref last));  // rising: hold
        Assert.False(JumpPulse.Next(true, onGround: false, 0.2f, ref last));  // falling: release
        Assert.False(JumpPulse.Next(true, onGround: false, 0.2f, ref last));
        Assert.True(JumpPulse.Next(true, onGround: true, 0f, ref last));      // landed: jump again
        Assert.False(JumpPulse.Next(true, onGround: true, 0f, ref last));     // still on ground while held: release first
    }

    [Fact]
    public void LetsGo_WhenTheJumpStopsLifting()
    {
        // Wings: held past the jump's own lift the body flies on up; a plain dodge hop lets go there.
        bool last = false;
        Assert.True(JumpPulse.Next(true, onGround: true, 0f, ref last));
        Assert.True(JumpPulse.Next(true, onGround: false, -5f, ref last, sustain: true));
        Assert.False(JumpPulse.Next(true, onGround: false, -5f, ref last, sustain: false));
        Assert.False(JumpPulse.Next(true, onGround: false, -4f, ref last, sustain: true)); // no re-press in the air
    }

    [Fact]
    public void NotWanted_NeverPresses()
    {
        bool last = true;
        Assert.False(JumpPulse.Next(false, true, 0f, ref last));
        Assert.False(last);
    }
}

public class RetreatTests
{
    [Theory]
    [InlineData(25, 100, 0.3f, false, true)]
    [InlineData(25, 100, 0.3f, true, false)]   // can heal: keep fighting (quick-heal handles it)
    [InlineData(35, 100, 0.3f, false, false)]  // above threshold
    [InlineData(0, 100, 0.3f, false, false)]   // dead: nothing to do
    [InlineData(10, 100, 0f, false, false)]    // disabled
    public void ShouldRetreat(int life, int max, float threshold, bool canHeal, bool expected) =>
        Assert.Equal(expected, Retreat.ShouldRetreat(life, max, threshold, canHeal));

    [Fact]
    public void DefendFlee_LowSickAndCrowded_RunsAway()
    {
        var pack = new[] { (2f, 2.5f), (3f, 3.5f), (-4f, 4.5f) };
        Assert.Equal((-1, false), Retreat.DefendFlee(245, 500, 0.6f, false, pack, 16, 16));
        Assert.Equal((0, false), Retreat.DefendFlee(245, 500, 0.6f, true, pack, 16, 16));   // a heal is possible: quick heal
        Assert.Equal((0, false), Retreat.DefendFlee(400, 500, 0.6f, false, pack, 16, 16));  // not low
        Assert.Equal((0, false), Retreat.DefendFlee(245, 500, 0.6f, false, new[] { (12f, 12f) }, 16, 16)); // nothing close
        Assert.Equal((1, true), Retreat.DefendFlee(245, 500, 0.6f, false, pack, 3, 16));   // cornered: over the pack
        Assert.Equal((-1, false), Retreat.DefendFlee(245, 500, 0.6f, false, pack, 3, 2));  // both short: the away side
        Assert.Equal((0, false), Retreat.DefendFlee(245, 500, 0.6f, false, pack, 0, 0));   // nowhere: fight
    }

    [Fact]
    public void RunRoom_StopsAtWallsAndDrops()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "#..........#",
            "#..........#",
            "#....S.....#",
            "############");
        Assert.Equal(4, Retreat.RunRoom(g, m['S'], -1));
        Assert.Equal(4, Retreat.RunRoom(g, m['S'], +1));
        var (g2, m2) = ArrayTileGrid.Parse(
            "...........",
            "......#....",
            ".S...##...#",
            "#####.#####",
            "#####.#####",
            "#####.#####",
            "#####.#####");
        Assert.Equal(2, Retreat.RunRoom(g2, m2['S'], +1)); // a pit with no floor in reach ends the run
        var (g3, m3) = ArrayTileGrid.Parse(
            "..........#",
            "..........#",
            "..........#",
            ".S...#....#",
            "##########");
        Assert.Equal(7, Retreat.RunRoom(g3, m3['S'], +1)); // up the 1-tile step and down again, to the wall
    }

    [Fact]
    public void Direction_AwayFromNearerThreats()
    {
        Assert.Equal(-1, Retreat.Direction(new[] { 3f }, true, true));
        Assert.Equal(1, Retreat.Direction(new[] { -3f }, true, true));
        // A close one on the right outweighs a far one on the left.
        Assert.Equal(-1, Retreat.Direction(new[] { 2f, -20f }, true, true));
    }

    [Fact]
    public void Direction_RespectsSafety()
    {
        Assert.Equal(1, Retreat.Direction(new[] { 3f }, safeLeft: false, safeRight: true));
        Assert.Equal(0, Retreat.Direction(new[] { 3f }, false, false));
        Assert.Equal(1, Retreat.Direction(Array.Empty<float>(), true, true));
    }
}

public class AttackStatsTests
{
    [Fact]
    public void CountsOnlyLifeLost_AndKills()
    {
        var s = new AttackStats(startTick: 100);
        s.ObserveLife(100);
        s.ObserveLife(90);
        s.ObserveLife(120); // healed
        s.ObserveLife(100);
        s.AddKill("Zombie");
        s.AddKill("Demon Eye");
        s.AddDodge();
        var r = s.Result(nowTick: 100 + 150);
        Assert.Equal(30, r.DamageTaken);
        Assert.Equal(2, r.Killed);
        Assert.Equal(new[] { "Zombie", "Demon Eye" }, r.Kills);
        Assert.Equal(2.5f, r.DurationS);
        Assert.Equal(1, r.Dodges);
        Assert.False(r.Retreated);
    }
}
