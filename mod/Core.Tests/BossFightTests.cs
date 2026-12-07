using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Tests;

public class ArenaTests
{
    [Fact]
    public void Bounds_RefuseStepsOut_WithSlack_AndAllowStepsBackIn()
    {
        var a = new ArenaBounds(10, 30);
        Assert.True(a.Contains(10));
        Assert.True(a.Contains(29));
        Assert.False(a.Contains(30)); // body x..x+1 would reach column 31
        Assert.True(a.Allows(20, -1));
        Assert.False(a.Allows(11, -1));
        Assert.True(a.Allows(12, -1));
        Assert.False(a.Allows(28, 1));
        Assert.True(a.Allows(27, 1));
        Assert.True(a.Allows(5, 1));  // outside left: back in only
        Assert.False(a.Allows(5, -1));
        Assert.True(a.Allows(40, -1));
        Assert.False(a.Allows(40, 1));
        Assert.Equal(new ArenaBounds(3, 9), ArenaBounds.Of(9, 3));
    }

    [Fact]
    public void DefaultScan_StopsAtLavaHolesAndWalls()
    {
        //            0         1         2         3
        //            0123456789012345678901234567890123
        var g = ArrayTileGrid.Parse(
            "..................................",
            "..................................",
            "......#...........................",
            "......#...........................",
            "......#...........................",
            "##################LL#....#########",
            "##################################").Grid;
        var a = ArenaScan.Default(g, new TilePoint(12, 4));
        Assert.Equal(7, a.X1);  // the wall at x=6
        Assert.Equal(17, a.X2); // lava at x=18
        var b = ArenaScan.Default(g, new TilePoint(30, 4));
        Assert.Equal(20, b.X1); // the 1-deep dip at x=21..24 is walkable; the lava at x=18..19 is not
    }

    [Fact]
    public void DefaultScan_FollowsOneTileSteps_AndPlatformRows_AndCapsTheSpan()
    {
        var g = ArrayTileGrid.Parse(
            "........................................",
            "........................................",
            "........................................",
            "....................####################",
            "########################################").Grid;
        var a = ArenaScan.Default(g, new TilePoint(10, 3), maxSpan: 50);
        Assert.Equal(0, a.X1);
        Assert.Equal(39, a.X2);
        var capped = ArenaScan.Default(g, new TilePoint(10, 3), maxSpan: 5);
        Assert.Equal(5, capped.X1);
        Assert.Equal(16, capped.X2);

        var p = ArrayTileGrid.Parse(
            "....................",
            "....................",
            "....................",
            "...==========.......",
            "....................",
            "....................",
            "....................",
            "....................",
            "####################").Grid;
        var row = ArenaScan.Default(p, new TilePoint(6, 2));
        Assert.Equal(3, row.X1);
        Assert.Equal(12, row.X2); // the row ends: a 5-tile drop isn't a safe step
    }
}

public class DropThroughTests
{
    private static PlayerKinematics Standing(int x, int feetY) => new(x + PlayerPhysics.CenterOffset, feetY, 0f, 0f, true);

    [Fact]
    public void OnAPlatform_LandsOnTheNextFloor()
    {
        var g = ArrayTileGrid.Parse(
            "..........",
            "..........",
            "..........",
            "..======..",
            "..........",
            "..........",
            "..........",
            "..========",
            "##########").Grid;
        Assert.Equal(7f, DropThrough.FloorBelow(g, Standing(3, 2)));
        Assert.Equal(8f, DropThrough.FloorBelow(g, Standing(3, 6)));
        Assert.True(float.IsPositiveInfinity(DropThrough.FloorBelow(g, Standing(3, 7)))); // solid ground
        Assert.True(float.IsPositiveInfinity(DropThrough.FloorBelow(g, Standing(3, 2) with { OnGround = false })));
    }

    [Fact]
    public void NeverIntoLavaWaterOrTheUnknown_OrTooFar()
    {
        var lava = ArrayTileGrid.Parse("......", "......", "..==..", "......", "..LL..", "######").Grid;
        Assert.True(float.IsPositiveInfinity(DropThrough.FloorBelow(lava, Standing(2, 1))));
        var unknown = ArrayTileGrid.Parse("......", "......", "..==..", "..??..", "......", "######").Grid;
        Assert.True(float.IsPositiveInfinity(DropThrough.FloorBelow(unknown, Standing(2, 1))));
        var rows = new List<string> { "......", "......", "..==.." };
        for (int i = 0; i < 20; i++) rows.Add("......");
        rows.Add("######");
        Assert.True(float.IsPositiveInfinity(DropThrough.FloorBelow(ArrayTileGrid.Parse(rows.ToArray()).Grid, Standing(2, 1))));
    }
}

public class ArenaFloorTests
{
    private static PlayerKinematics Standing(int x, int feetY) => new(x + PlayerPhysics.CenterOffset, feetY, 0f, 0f, true);

    /// <summary>A platform floor at row 20 (feet 19) with holes at 30-32 and 40-46 (instance 0's attempt 2: holes 3 and
    /// 7 wide, the stand between them); under each hole a pit 2 deep, 2 columns wider than the hole (or water, or the dark).</summary>
    private static ArrayTileGrid Holed(char under = '.') =>
        new GridBuilder(80, 30).Fill(0, 21, 79, 29, '#').Fill(0, 20, 79, 20, '=')
            .Fill(29, 21, 33, 22, under).Fill(39, 21, 47, 22, under)
            .Fill(30, 20, 32, 20, '.').Fill(40, 20, 46, 20, '.').Parse().Grid;

    [Fact]
    public void Holes_AreTheGapsInTheFloorLeftAndRightOfTheStand()
    {
        var g = Holed();
        var holes = ArenaFloor.Holes(g, new TilePoint(35, 19), new ArenaBounds(5, 75));
        Assert.Equal(new[] { new FloorHole(30, 32), new FloorHole(40, 46) }, holes.OrderBy(h => h.X1).ToArray());
        Assert.Equal(new ArenaBounds(33, 39), ArenaFloor.Clip(new ArenaBounds(5, 75), new TilePoint(35, 19), holes));
        // Over water the same, and over the dark under a platform floor (never lit: unknown tiles); an arena that ends
        // before a hole doesn't list it.
        Assert.Equal(2, ArenaFloor.Holes(Holed('~'), new TilePoint(35, 19), new ArenaBounds(5, 75)).Count);
        Assert.Equal(2, ArenaFloor.Holes(Holed('?'), new TilePoint(35, 19), new ArenaBounds(5, 75)).Count);
        Assert.Equal(new[] { new FloorHole(30, 32) }, ArenaFloor.Holes(g, new TilePoint(35, 19), new ArenaBounds(5, 39)).ToArray());
        // From the far side of the wide hole only the holes on the way are found, nearest first.
        var east = ArenaFloor.Holes(g, new TilePoint(60, 19), new ArenaBounds(5, 75));
        Assert.Equal(new[] { new FloorHole(40, 46), new FloorHole(30, 32) }, east.ToArray());
        Assert.Equal(new ArenaBounds(47, 75), ArenaFloor.Clip(new ArenaBounds(5, 75), new TilePoint(60, 19), east));
    }

    [Fact]
    public void NoHoles_OnAnUnbrokenFloor_AOneWideGap_AStepOrTheFloorsEnd()
    {
        var flat = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Parse().Grid;
        Assert.Empty(ArenaFloor.Holes(flat, new TilePoint(40, 24), new ArenaBounds(5, 75)));
        // A 1-wide gap is walked over; a step down and up again is terrain; a 20-wide gap is the floor's end.
        var g = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Fill(30, 25, 30, 27, '.').Fill(50, 25, 55, 25, '.')
            .Fill(8, 25, 27, 29, '.').Parse().Grid;
        Assert.Empty(ArenaFloor.Holes(g, new TilePoint(40, 24), new ArenaBounds(1, 78)));
        Assert.Null(ArenaFloor.Warning(new List<FloorHole>(), new ArenaBounds(5, 75)));
        // A break in a platform row over a wide open floor is a way down, not a hole (multi-row arenas).
        var rows = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Fill(0, 20, 79, 20, '=').Fill(30, 20, 34, 20, '.').Parse().Grid;
        Assert.Empty(ArenaFloor.Holes(rows, new TilePoint(40, 19), new ArenaBounds(1, 78)));
        // A wall across the pit (the floor goes on behind a wall): not a hole either.
        var wall = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Fill(30, 25, 33, 27, '.').Fill(29, 20, 29, 24, '#').Parse().Grid;
        Assert.Empty(ArenaFloor.Holes(wall, new TilePoint(40, 24), new ArenaBounds(1, 78)));
    }

    [Fact]
    public void BetterStand_OffANarrowStretchBetweenHoles_OntoTheWidestOne()
    {
        var g = Holed('~');
        var arena = new ArenaBounds(5, 75);
        var scan = ArenaFloor.Scan(g, new TilePoint(35, 19), arena);
        Assert.Equal((5, 75), (scan.Left, scan.Right));
        Assert.Equal(new[] { new ArenaBounds(5, 29), new ArenaBounds(33, 39), new ArenaBounds(47, 75) }, ArenaFloor.Stretches(scan).ToArray());
        // 7 columns between the holes: over to the 29-wide stretch east of the wide hole, 8 columns in from it.
        Assert.Equal(47 + ArenaFloor.StandInset, ArenaFloor.BetterStand(scan, new TilePoint(35, 19)));
        // Already on a wide stretch, or no holes: stay.
        Assert.Null(ArenaFloor.BetterStand(ArenaFloor.Scan(g, new TilePoint(60, 19), arena), new TilePoint(60, 19)));
        var flat = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Parse().Grid;
        Assert.Null(ArenaFloor.BetterStand(ArenaFloor.Scan(flat, new TilePoint(40, 24), arena), new TilePoint(40, 24)));
        // An arena whose other stretches are no wider than MinFightWidth: nowhere better to go.
        var tight = new ArenaBounds(20, 55);
        Assert.Null(ArenaFloor.BetterStand(ArenaFloor.Scan(g, new TilePoint(35, 19), tight), new TilePoint(35, 19)));
        // West of the narrow stretch the wider one is to the left: 8 columns in from the hole's west edge.
        var west = new ArenaBounds(1, 45);
        Assert.Equal(29 - ArenaFloor.StandInset - 1, ArenaFloor.BetterStand(ArenaFloor.Scan(g, new TilePoint(35, 19), west), new TilePoint(35, 19)));
    }

    [Fact]
    public void Warning_NamesTheHolesAndTheStretchLeft()
    {
        var holes = new List<FloorHole> { new(6046, 6052), new(6036, 6038) };
        string w = ArenaFloor.Warning(holes, new ArenaBounds(6039, 6045))!;
        Assert.Contains("HOLES in the arena floor at x6036-6038, x6046-6052", w);
        Assert.Contains("x6039-6045 only (7 columns, little room to dodge)", w);
        Assert.Contains("build_platforms", w);
    }

    [Fact]
    public void OpenSpot_IsAWideFloorWithHeadRoom_NotAPitOrANook()
    {
        var flat = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Parse().Grid;
        Assert.True(ArenaFloor.OpenSpot(flat, 40, 24));
        // A 9-wide pit is no place to fight either; a 3-wide pit 2 deep: walls on both sides.
        var wide = new GridBuilder(80, 30).Fill(0, 23, 79, 29, '#').Fill(36, 23, 44, 24, '.').Parse().Grid;
        Assert.False(ArenaFloor.OpenSpot(wide, 40, 24));
        var pit = new GridBuilder(80, 30).Fill(0, 23, 79, 29, '#').Fill(40, 23, 42, 24, '.').Parse().Grid;
        Assert.False(ArenaFloor.OpenSpot(pit, 40, 24));
        // A wide nook under a solid ceiling 1 row above the head.
        var nook = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Fill(0, 0, 79, 20, '#').Parse().Grid;
        Assert.False(ArenaFloor.OpenSpot(nook, 40, 24));
        // Under a platform floor (not solid) on a wide floor: open.
        var rows = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Fill(0, 20, 79, 20, '=').Parse().Grid;
        Assert.True(ArenaFloor.OpenSpot(rows, 40, 24));
    }

    [Fact]
    public void WallClip_CutsTheArenaAtAPillarOnTheRow()
    {
        // Instance 0's Cultist row: a platform row over open air (row 20), a 1-wide mud pillar 5 tall on it at x 30 with
        // a cap at 31, a 1-wide gap at 10, a 1-tile step at 60. The arena 5..75 spans the pillar.
        var g = new GridBuilder(80, 30).Fill(0, 20, 79, 20, '=').Fill(10, 20, 10, 20, '.')
            .Fill(30, 15, 30, 19, '#').Fill(31, 15, 31, 15, '#').Fill(60, 19, 60, 19, '#').Parse().Grid;
        var arena = new ArenaBounds(5, 75);
        Assert.Equal(new ArenaBounds(31, 75), ArenaFloor.WallClip(g, new TilePoint(40, 19), arena)); // east of it
        // West of it, the narrow side (25 columns vs 45): no cut, the fight crosses over; the wider side: cut, over the gap.
        Assert.Equal(arena, ArenaFloor.WallClip(g, new TilePoint(20, 19), arena));
        Assert.Equal(new ArenaBounds(5, 29), ArenaFloor.WallClip(g, new TilePoint(20, 19), new ArenaBounds(5, 45)));
        Assert.Equal(new ArenaBounds(31, 75), ArenaFloor.WallClip(g, new TilePoint(31, 19), arena)); // pressed against it
        // No pillar: the arena as given (the step and the gap are no walls); outside the arena: unchanged.
        var open = new GridBuilder(80, 30).Fill(0, 20, 79, 20, '=').Fill(60, 19, 60, 19, '#').Parse().Grid;
        Assert.Equal(arena, ArenaFloor.WallClip(open, new TilePoint(40, 19), arena));
        Assert.Equal(arena, ArenaFloor.WallClip(g, new TilePoint(78, 19), arena));
        // The kite with the clipped arena turns 4 columns before the pillar instead of running into it.
        var k = new Kiter();
        Assert.Equal(-1, k.Plan(40, ArenaFloor.WallClip(g, new TilePoint(40, 19), arena), 10f, true, true));
        Assert.Equal(1, k.Plan(34, ArenaFloor.WallClip(g, new TilePoint(34, 19), arena), 10f, true, true));
    }

    [Fact]
    public void DropFloor_OnlyOntoAnOpenSpot()
    {
        // A platform row over a wide floor: the drop is a way out. Over a 4-wide pit under the platforms: it is not.
        var rows = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Fill(0, 20, 79, 20, '=').Parse().Grid;
        Assert.Equal(25f, ArenaFloor.DropFloor(rows, Standing(40, 19)));
        var nook = new GridBuilder(80, 30).Fill(0, 21, 79, 29, '#').Fill(0, 20, 79, 20, '=').Fill(39, 21, 42, 23, '.').Parse().Grid;
        Assert.Equal(24f, DropThrough.FloorBelow(nook, Standing(40, 19)));
        Assert.True(float.IsPositiveInfinity(ArenaFloor.DropFloor(nook, Standing(40, 19))));
    }

    [Fact]
    public void BossFight_DoesNotDropIntoANookUnderThePlatforms_AndStaysOffAHole()
    {
        // A dive from above: on a row over a wide floor the dodge may drop; over a nook it never does.
        var boss = new EnemyMotion(41f, 9f, 3f, 3.4f, 0f, 10f / 16f);
        var nook = new GridBuilder(80, 30).Fill(0, 21, 79, 29, '#').Fill(0, 20, 79, 20, '=').Fill(39, 21, 42, 23, '.').Parse().Grid;
        var d = new BossMovement().Tick(new BossMoveInputs(Standing(40, 19), nook, null, boss, null, WeaponStyle.Ranged, 15f, true, true));
        Assert.True(d.Evading);
        Assert.False(d.Drop, $"{d}");
        // A level charge from the right, a hole 3 columns to the left: with the arena cut to the hole-free stretch the
        // dodge doesn't run left into it.
        var g = new GridBuilder(80, 30).Fill(0, 21, 79, 29, '#').Fill(0, 20, 79, 20, '=').Fill(29, 21, 33, 22, '~')
            .Fill(39, 21, 47, 22, '~').Fill(30, 20, 32, 20, '.').Fill(40, 20, 46, 20, '.').Parse().Grid;
        var stand = new TilePoint(35, 19);
        var fight = ArenaFloor.Clip(new ArenaBounds(5, 75), stand, ArenaFloor.Holes(g, stand, new ArenaBounds(5, 75)));
        var charge = new EnemyMotion(52f, 18.5f, 2f, 2f, -12f / 16f, 0f);
        var m = new BossMovement();
        var me = Standing(34, 19);
        var dd = m.Tick(new BossMoveInputs(me, g, fight, charge, null, WeaponStyle.Ranged, 15f, true, true, Strategy: AttackStrategy.Hold));
        Assert.True(dd.Evading);
        Assert.True(dd.Dir >= 0, $"{dd}"); // standX 34: a step left would reach the hole's edge (33)
    }
}

public class DashDetectorTests
{
    private static readonly PlayerKinematics Me = new(10f, 20f, 0f, 0f, true); // centre ≈ (10.6, 19.7)

    [Fact]
    public void FastAndHeadedAtThePlayer_IsADash()
    {
        Assert.True(DashDetector.IsDash(Me, new EnemyMotion(10.6f, 8f, 3f, 3f, 0f, 0.6f)));      // straight down
        Assert.True(DashDetector.IsDash(Me, new EnemyMotion(0f, 19.7f, 3f, 3f, 0.6f, 0.05f)));   // from the side
        Assert.False(DashDetector.IsDash(Me, new EnemyMotion(10.6f, 8f, 3f, 3f, 0f, 0.1f)));     // slow hover
        Assert.False(DashDetector.IsDash(Me, new EnemyMotion(10.6f, 8f, 3f, 3f, 0.6f, 0f)));     // fast but sideways
        Assert.False(DashDetector.IsDash(Me, new EnemyMotion(10.6f, 8f, 3f, 3f, 0f, -0.6f)));    // flying away
    }
}

public class KiterTests
{
    [Fact]
    public void RunsAwayFromTheBoss_TurnsNearTheEnds()
    {
        var k = new Kiter();
        var a = new ArenaBounds(0, 60);
        Assert.Equal(-1, k.Plan(30, a, bossDx: 5f, true, true)); // boss to the right → run left
        Assert.Equal(-1, k.Plan(10, a, bossDx: -5f, true, true)); // keeps going even when the boss passes
        Assert.Equal(1, k.Plan(3, a, bossDx: -5f, true, true));   // within the edge margin → turn
        Assert.Equal(1, k.Plan(40, a, bossDx: 5f, true, true));
        Assert.Equal(-1, k.Plan(56, a, bossDx: 5f, true, true));
    }

    [Fact]
    public void TurnsAtUnsafeSteps_HeadsBackIntoTheArena_AndHoldsWhenBoxedIn()
    {
        var k = new Kiter();
        Assert.Equal(-1, k.Plan(30, null, 5f, true, true));
        Assert.Equal(1, k.Plan(30, null, 5f, canLeft: false, canRight: true));
        Assert.Equal(0, k.Plan(30, null, 5f, false, false));
        var a = new ArenaBounds(20, 40);
        Assert.Equal(1, new Kiter().Plan(10, a, 5f, true, true));
        Assert.Equal(-1, new Kiter().Plan(45, a, -5f, true, true));
        // Narrow arena: both directions inside the margin → keep going while the step is allowed.
        var narrow = new ArenaBounds(20, 26);
        var n = new Kiter();
        Assert.Equal(-1, n.Plan(22, narrow, 5f, true, true));
    }
}

public class MinionFocusTests
{
    [Fact]
    public void PicksTheMinionThatArrivesFirst_OnlyWhenItThreatens()
    {
        var f = new MinionFocus();
        Assert.Null(f.Tick(new[] { new Contender(1, 8f, 0f, 0.1f, 0f) }));        // 8 tiles, flying away
        Assert.Null(f.Tick(new[] { new Contender(1, 20f, 0f, -0.3f, 0f) }));      // beyond range
        Assert.Equal(2, f.Tick(new[]
        {
            new Contender(1, 10f, 0f, -0.1f, 0f), // eta 100
            new Contender(2, 6f, 0f, -0.2f, 0f),  // eta 30
        }));
    }

    [Fact]
    public void CloseMinions_CountEvenWhenNotClosing_AndFocusSticksUntilGone()
    {
        var f = new MinionFocus();
        Assert.Equal(3, f.Tick(new[] { new Contender(3, 2f, 1f, 0f, 0f) }));
        // A faster one appears, but the focus stays on 3 while it's within KeepRange.
        Assert.Equal(3, f.Tick(new[] { new Contender(3, 14f, 0f, 0f, 0f), new Contender(4, 3f, 0f, -0.5f, 0f) }));
        Assert.Equal(4, f.Tick(new[] { new Contender(4, 3f, 0f, -0.5f, 0f) })); // 3 died
        Assert.Null(f.Tick(Array.Empty<Contender>()));
    }
}

public class BossMovementTests
{
    private static ArrayTileGrid Flat(int w = 80) =>
        new GridBuilder(w, 30).Fill(0, 25, w - 1, 29, '#').Parse().Grid;

    private static PlayerKinematics Standing(int x, int feetY, float vx = 0f) =>
        new(x + PlayerPhysics.CenterOffset, feetY, vx, 0f, true);

    [Fact]
    public void Ranged_KitesAwayFromAHoveringBoss_AndFiresWhenItCanSeeIt()
    {
        var g = Flat();
        var m = new BossMovement();
        var boss = new EnemyMotion(44f, 12f, 3f, 3.4f, 0f, 0f); // hovering up and to the right
        var d = m.Tick(new BossMoveInputs(Standing(40, 24), g, new ArenaBounds(5, 75), boss, null, WeaponStyle.Ranged, 15f, true, true));
        Assert.Equal(-1, d.Dir);
        Assert.False(d.Evading);
        Assert.True(d.Fire);
        var hidden = m.Tick(new BossMoveInputs(Standing(40, 24), g, new ArenaBounds(5, 75), boss, null, WeaponStyle.Ranged, 15f, false, true));
        Assert.False(hidden.Fire);
        var far = m.Tick(new BossMoveInputs(Standing(40, 24), g, null, boss with { CY = -20f }, null, WeaponStyle.Ranged, 15f, true, true));
        Assert.False(far.Fire); // beyond FireTiles
    }

    [Fact]
    public void ADashOverhead_IsDodged_ByDroppingThroughThePlatform()
    {
        var g = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Fill(10, 20, 70, 20, '=').Parse().Grid;
        var m = new BossMovement();
        // Standing on the platform row (feet y=19), boss right above diving at 10 px/tick.
        var boss = new EnemyMotion(41f, 9f, 3f, 3.4f, 0f, 10f / 16f);
        var d = m.Tick(new BossMoveInputs(Standing(40, 19), g, null, boss, null, WeaponStyle.Ranged, 15f, true, true));
        Assert.True(d.Evading);
        Assert.True(d.DodgeStarted);
        Assert.True(d.Drop || d.Dir != 0, $"{d}");
    }

    [Fact]
    public void Hold_JumpsALevelCharge_ButNotUnderALowCeiling()
    {
        // Queen Bee's charge: level with the player, 12 px/tick. Open air: the dodge is a jump.
        var boss = new EnemyMotion(58f, 23.7f, 2f, 2f, -12f / 16f, 0f);
        var open = new BossMovement().Tick(new BossMoveInputs(Standing(40, 24), Flat(), null, boss, null, WeaponStyle.Ranged, 15f, true, true,
            Strategy: AttackStrategy.Hold));
        Assert.True(open.Evading && open.Jump, $"{open}");
        // A 4-tall nook (ceiling 1 row above the head): a jump only bumps the head, so the forecast doesn't count on it.
        var low = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Fill(0, 0, 79, 20, '#').Parse().Grid;
        var d = new BossMovement().Tick(new BossMoveInputs(Standing(40, 24), low, null, boss, null, WeaponStyle.Ranged, 15f, true, true,
            Strategy: AttackStrategy.Hold));
        Assert.False(d.Jump, $"{d}");
        Assert.InRange(BodySpace.Scan(low, Standing(40, 24)).Headroom(25f)!.Value, 1f, 1.5f);
        Assert.Null(BodySpace.Scan(Flat(), Standing(40, 24)).Headroom(25f));
    }

    [Fact]
    public void CrampedSpot_WarnsUnderALowCeilingWithoutADropPlatform()
    {
        Assert.Null(BossFacts.CrampedSpot(null, false));          // open air above
        Assert.Null(BossFacts.CrampedSpot(5.4f, false));          // room for a full jump
        Assert.Null(BossFacts.CrampedSpot(1.4f, true));           // a platform to drop through
        Assert.Contains("CRAMPED", BossFacts.CrampedSpot(1.4f, false));
        Assert.Contains("1 rows above", BossFacts.CrampedSpot(1.4f, false));
        Assert.DoesNotContain("her ", BossFacts.CrampedSpot(1.4f, false)); // every ground boss fight, not only Queen Bee
    }

    [Fact]
    public void Brakes_BeforeSlidingPastAnArenaEdge()
    {
        var a = new ArenaBounds(10, 40);
        Assert.Equal(1, BossMovement.BrakeFor(a, Standing(11, 24, vx: -3f / 16f)));
        Assert.Equal(0, BossMovement.BrakeFor(a, Standing(25, 24, vx: -3f / 16f)));
        Assert.Equal(-1, BossMovement.BrakeFor(a, Standing(38, 24, vx: 3f / 16f)));
        Assert.Equal(0, BossMovement.BrakeFor(a, Standing(38, 24, vx: -3f / 16f)));
    }

    [Fact]
    public void ClimbsOntoAPlatformRowAbove_WhenNothingThreatens()
    {
        var g = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Fill(10, 20, 70, 20, '=').Parse().Grid;
        Assert.True(BossMovement.PlatformAbove(g, Standing(40, 24)));
        Assert.False(BossMovement.PlatformAbove(g, Standing(5, 24)));
        var low = new GridBuilder(80, 30).Fill(0, 25, 79, 29, '#').Fill(10, 23, 70, 23, '=').Parse().Grid;
        Assert.False(BossMovement.PlatformAbove(low, Standing(40, 24))); // 1 row up: not a row to fight on
        var m = new BossMovement();
        var boss = new EnemyMotion(60f, 5f, 3f, 3.4f, 0f, 0f);
        var d = m.Tick(new BossMoveInputs(Standing(40, 24), g, null, boss, null, WeaponStyle.Ranged, 15f, true, true));
        Assert.True(d.Jump);
    }

    [Fact]
    public void Melee_StepsTowardTheBoss_WithinTheArena()
    {
        var g = Flat();
        var m = new BossMovement();
        var boss = new EnemyMotion(30f, 20f, 3f, 3.4f, 0f, 0f);
        var d = m.Tick(new BossMoveInputs(Standing(40, 24), g, new ArenaBounds(5, 75), boss, null, WeaponStyle.Melee, 3f, true, true));
        Assert.Equal(-1, d.Dir);
        var edge = m.Tick(new BossMoveInputs(Standing(40, 24), g, new ArenaBounds(39, 75), boss, null, WeaponStyle.Melee, 3f, true, true));
        Assert.Equal(0, edge.Dir);
    }
}

public class EvasionOthersAndDropTests
{
    [Fact]
    public void AMinionOnCollisionCourse_TriggersADodge_EvenWhenTheTargetIsFar()
    {
        var g = new GridBuilder(60, 30).Fill(0, 25, 59, 29, '#').Parse().Grid;
        var me = new PlayerKinematics(30 + PlayerPhysics.CenterOffset, 24, 0f, 0f, true);
        var far = new EnemyMotion(30f, 0f, 3f, 3f, 0f, 0f);
        var minion = new EnemyMotion(36f, 23.5f, 0.6f, 0.6f, -0.25f, 0f);
        var floor = ContactPredictor.FloorBelow(g, me);
        var alone = new Evasion().Tick(new EvasionInputs(me, far, WeaponStyle.Ranged, 0, false, floor, true, true));
        Assert.False(alone.Evading);
        var withMinion = new Evasion().Tick(new EvasionInputs(me, far, WeaponStyle.Ranged, 0, false, floor, true, true,
            Others: new[] { minion }));
        Assert.True(withMinion.Evading);
    }

    [Fact]
    public void NoMoveIsClear_KeepsOutOfTheHeavyBeam_RatherThanTheLatestContact()
    {
        var g = new GridBuilder(60, 30).Fill(0, 25, 59, 29, '#').Parse().Grid;
        var me = new PlayerKinematics(30 + PlayerPhysics.CenterOffset, 24, 0f, 0f, true);
        var far = new EnemyMotion(30f, 0f, 3f, 3f, 0f, 0f);
        var floor = ContactPredictor.FloorBelow(g, me);
        // A tall hostile closing from the left (no hop clears it) and a Deathray sweeping in from the right.
        var wall = new EnemyMotion(25f, 20f, 0.6f, 6f, 0.3f, 0f);
        EnemyMotion[] Beam(bool heavy) => Enumerable.Range(0, 6)
            .Select(k => new EnemyMotion(37f, 14f + 2f * k, 2f, 2f, -0.15f, 0f, Heavy: heavy)).ToArray();
        var light = new Evasion().Tick(new EvasionInputs(me, far, WeaponStyle.Ranged, 0, false, floor, true, true,
            Others: Beam(false).Append(wall).ToArray()));
        var heavy = new Evasion().Tick(new EvasionInputs(me, far, WeaponStyle.Ranged, 0, false, floor, true, true,
            Others: Beam(true).Append(wall).ToArray()));
        Assert.True(heavy.Evading);
        Assert.NotEqual(-1, light.Dir); // latest contact: wait for the beam
        Assert.Equal(-1, heavy.Dir); // take the light hit, keep out of the beam
    }

    [Fact]
    public void LeftOkRightOk_BlockMovesEvenInTheAir()
    {
        var me = new PlayerKinematics(30f, 20f, 0f, 0.2f, false);
        var enemy = new EnemyMotion(28f, 19.5f, 1f, 1f, 0.3f, 0f); // closing from the left
        var d = new Evasion().Tick(new EvasionInputs(me, enemy, WeaponStyle.Ranged, 0, false, 25f, true, true, RightOk: false));
        Assert.True(d.Evading);
        Assert.NotEqual(1, d.Dir);
    }
}

public class BossStatsTests
{
    [Fact]
    public void BossFields_OnlyForBossFights()
    {
        var plain = new AttackStats(0).Result(60);
        Assert.Null(plain.Boss);
        Assert.Null(plain.BossKilled);
        Assert.Null(plain.BossLifeLeftPct);

        var s = new AttackStats(0) { PotionsUsed = 2, AmmoLeft = 140 };
        s.ObserveBoss("Eye of Cthulhu", 1401, 2800);
        var r = s.Result(600);
        Assert.Equal("Eye of Cthulhu", r.Boss);
        Assert.False(r.BossKilled);
        Assert.Equal(51, r.BossLifeLeftPct);
        Assert.Equal(2, r.PotionsUsed);
        Assert.Equal(140, r.AmmoLeft);

        s.ObserveBoss("Eye of Cthulhu", 1, 2800);
        Assert.Equal(1, s.Result(600).BossLifeLeftPct); // a sliver never reads 0
        s.BossKilled = true;
        Assert.True(s.Result(600).BossKilled);
        Assert.Null(s.Result(600).BossLifeLeftPct);
    }

    [Fact]
    public void BossResult_SerializesWithoutNullFields()
    {
        string json = System.Text.Json.JsonSerializer.Serialize(new AttackStats(0).Result(60), LlmPlayer.Core.Bridge.WireProtocol.Json);
        Assert.DoesNotContain("boss", json);
        Assert.Contains("\"potionsUsed\":0", json);
    }
}

public class BossFactsTests
{
    [Theory]
    [InlineData("eye_of_cthulhu", "Eye of Cthulhu")]
    [InlineData("Eye of Cthulhu", "Eye of Cthulhu")]
    [InlineData("EoC", "Eye of Cthulhu")]
    [InlineData("king slime", "King Slime")]
    [InlineData("KING_SLIME", "King Slime")]
    [InlineData("queen bee", "Queen Bee")]
    [InlineData("QB", "Queen Bee")]
    public void Find(string q, string name) => Assert.Equal(name, BossFacts.Find(q)?.Name);

    [Fact]
    public void UnknownBoss_IsNull() => Assert.Null(BossFacts.Find("Queen Bee Overlord"));

    [Theory]
    [InlineData("skeletron")]
    [InlineData("Skeletron Head")]
    [InlineData("old man")]
    public void FindSkeletron(string q) => Assert.Equal("Skeletron", BossFacts.Find(q)?.Name);

    [Fact]
    public void SkeletronFacts_NameTheOldManCurseNightAndDawnEnrage()
    {
        var s = BossFacts.Skeletron;
        Assert.Contains("Old Man", s.Summon);
        Assert.Contains("option \"curse\"", s.Summon);
        Assert.Contains("night", s.SummonWhen);
        Assert.Contains("enrage", s.Leaves);
        Assert.Contains("4400", s.Stats);
        Assert.Contains(s.Tips, t => t.Contains("hands_first"));
    }

    [Fact]
    public void QueenBeeFacts_NameTheRecipeAndTheUndergroundJungle()
    {
        var q = BossFacts.QueenBee;
        Assert.Contains("5 Honey Block + 1 Stinger + 5 Hive + 1 Bottled Honey", q.Recipe);
        Assert.Contains("Jungle", q.SummonWhen);
        Assert.Contains("ENRAGED outside the Underground Jungle", q.Stats);
        Assert.Contains(q.Tips, t => t.Contains("UNDERGROUND"));
        Assert.Contains(BossFacts.QueenBee, BossFacts.All);
    }

    [Fact]
    public void WallOfFleshFacts_NameTheDollTheBridgeAndTheTongue()
    {
        var w = BossFacts.WallOfFlesh;
        Assert.Contains("Guide Voodoo Doll", w.Summon);
        Assert.Contains("Voodoo Demon", w.Recipe);
        Assert.Contains("Underworld", w.SummonWhen);
        Assert.Contains("Tongue", w.Leaves);
        Assert.Contains("8000", w.Stats);
        Assert.Contains(w.Tips, t => t.Contains("Hellbridge"));
        Assert.Same(w, BossFacts.Find("wof"));
        Assert.Same(w, BossFacts.Find("Wall of Flesh"));
        Assert.Contains(w, BossFacts.All);
    }

    [Fact]
    public void EyeFacts_NameTheSummonAndTheDawnFlee()
    {
        var e = BossFacts.EyeOfCthulhu;
        Assert.Contains("6 Lens", e.Recipe);
        Assert.Contains("Demon Altar", e.Recipe);
        Assert.Contains("night", e.SummonWhen);
        Assert.Contains("dawn", e.Leaves);
        Assert.Contains("200", e.NaturalSpawn);
    }

    [Fact]
    public void QueenBeeEnrage_WarnsOutsideTheUndergroundJungle()
    {
        Assert.Null(BossFacts.QueenBeeEnrage(inJungle: true, aboveSurface: false, "jungle"));
        Assert.Contains("biome is caverns", BossFacts.QueenBeeEnrage(false, false, "caverns"));
        Assert.Contains("above the surface layer", BossFacts.QueenBeeEnrage(true, true, "jungle"));
    }
}
