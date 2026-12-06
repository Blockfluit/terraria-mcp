using LlmPlayer.Core.Build;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class ShelterPlanTests
{
    private static (ArrayTileGrid G, TilePoint Stand) Scene(params string[] rows)
    {
        var (g, m) = ArrayTileGrid.Parse(rows);
        return (g, m['S']);
    }

    [Fact]
    public void Box_OnFlatGround_NeedsEightBlocksPlusACorner_BottomUp()
    {
        var (g, s) = Scene(
            "........",
            "........",
            "........",
            "........",
            "...S....",
            "########");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Null(l.Refusal);
        Assert.Empty(l.Unanchored);
        Assert.Equal(9, l.ToPlace.Count); // 3 + 3 sides, 2 roof, 1 corner for the roof to hang on
        Assert.Equal(new TilePoint(2, 4), l.ToPlace[0]);
        Assert.Contains(new TilePoint(2, 1), l.ToPlace);
        Assert.DoesNotContain(new TilePoint(5, 1), l.ToPlace); // one corner is enough
        int corner = l.ToPlace.ToList().IndexOf(new TilePoint(2, 1));
        Assert.True(corner < l.ToPlace.ToList().IndexOf(new TilePoint(3, 1)));
    }

    [Fact]
    public void Box_UnderACeiling_NeedsNoCorner()
    {
        var (g, s) = Scene(
            "########",
            "........",
            "........",
            "...S....",
            "########");
        Assert.Equal(6, ShelterPlan.Enclose(g, s).ToPlace.Count);
    }

    [Fact]
    public void Box_AgainstAWall_SkipsSolidSides()
    {
        var (g, s) = Scene(
            "..####",
            "..#...",
            "..#...",
            "..#S..",
            "######");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Equal(3, l.ToPlace.Count); // right column only; roof and left wall already there
        Assert.All(l.ToPlace, t => Assert.Equal(5, t.X));
    }

    [Fact]
    public void Box_OnAPlatformBridge_SealsUnderThePlatformToo()
    {
        var (g, s) = Scene(
            "........",
            "........",
            "........",
            "........",
            "...S....",
            "========",
            "~~~~~~~~",
            "~~~~~~~~",
            "########");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Null(l.Refusal);
        Assert.Empty(l.Unanchored);
        Assert.Contains(new TilePoint(3, 5), l.Cavity);
        Assert.DoesNotContain(new TilePoint(3, 6), l.Cavity);
        Assert.Contains(new TilePoint(3, 6), l.ToPlace); // blocks in the water under the platform
        Assert.Contains(new TilePoint(4, 6), l.ToPlace);
        Assert.Contains(new TilePoint(2, 5), l.ToPlace); // the bridge's next platform must go
        Assert.Contains(new TilePoint(5, 5), l.ToPlace);
    }

    [Fact]
    public void Box_NoFloor_IsRefused()
    {
        var (g, s) = Scene("....", "....", "....", ".S..", "....", "####");
        Assert.Contains("no floor", ShelterPlan.Enclose(g, s).Refusal);
    }

    [Fact]
    public void Box_InAProtectedArea_IsRefused()
    {
        var (g, s) = Scene("......", "......", "......", "..S...", "######");
        var l = ShelterPlan.Enclose(g, s, _ => true);
        Assert.Contains("protected", l.Refusal);
    }

    [Fact]
    public void Box_OnATwoWidePillar_AddsFootBlocksForTheSides()
    {
        var (g, s) = Scene(
            "......",
            "......",
            "......",
            "......",
            "..S...",
            "..##..",
            "......");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Null(l.Refusal);
        // A 2-wide pillar: the side walls touch no tile; a block beside the pillar's top carries each of them.
        Assert.Empty(l.Unanchored);
        Assert.True(l.ToPlace.Count >= 10);
    }

    [Fact]
    public void Box_OnAWiderFloor_EverySideBlockHangsOnTheFloor()
    {
        var (g, s) = Scene("......", "......", "......", "......", "..S...", ".####.", "......");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Empty(l.Unanchored);
        Assert.Equal(9, l.ToPlace.Count);
    }

    [Fact]
    public void Closed_WhenNothingIsMissing()
    {
        var (g, s) = Scene(
            "####",
            "#..#",
            "#..#",
            "#S.#",
            "####");
        Assert.True(ShelterPlan.Enclose(g, s).Closed);
    }

    [Fact]
    public void Hole_DigsEightTilesTopRowFirst()
    {
        var (g, s) = Scene(
            "......",
            "......",
            "..S...",
            "######",
            "######",
            "######",
            "######",
            "######");
        var (dig, why) = ShelterPlan.HoleDig(g, s, 35);
        Assert.Null(why);
        Assert.Equal(8, dig.Count);
        Assert.Equal(new TilePoint(2, 3), dig[0]);
        Assert.Equal(new TilePoint(3, 6), dig[^1]);
    }

    [Fact]
    public void Hole_RefusesWithoutPickaxe_OverLiquid_OrTooHard()
    {
        var (g, s) = Scene("....", "....", ".S..", "####", "####", "####", "####");
        Assert.Contains("no pickaxe", ShelterPlan.HoleDig(g, s, 0).Refusal);
        var (g2, s2) = Scene("....", "....", ".S..", "####", "~~~~", "####", "####");
        Assert.Contains("liquid", ShelterPlan.HoleDig(g2, s2, 35).Refusal);
        var (g3, s3) = Scene("....", "....", ".S..", "XXXX", "####", "####", "####");
        Assert.Contains("unbreakable", ShelterPlan.HoleDig(g3, s3, 35).Refusal);
    }

    [Fact]
    public void Hole_UnknownRowsAreDugAnyway()
    {
        var (g, s) = Scene("....", "....", ".S..", "####", "????", "????", "????");
        var (dig, why) = ShelterPlan.HoleDig(g, s, 35);
        Assert.Null(why);
        Assert.Equal(8, dig.Count);
    }

    [Fact]
    public void Hole_ThenEnclose_OnlyTheRoofIsMissing()
    {
        var (g, s) = Scene(
            "......",
            "......",
            "......",
            "######",
            "#..###",
            "#..###",
            "#S.###",
            "######");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Empty(l.ToPlace); // already a closed pocket: rows 4-6 dug, roof row 3 still there
    }

    [Fact]
    public void Hole_PlannedRoof_IsTwoBlocks()
    {
        var (g, s) = Scene("......", "......", "..S...", "######", "######", "######", "######", "######");
        var (dig, _) = ShelterPlan.HoleDig(g, s, 35);
        var l = ShelterPlan.Enclose(ShelterPlan.AfterDig(g, dig), ShelterPlan.HoleBottom(s));
        Assert.Empty(l.Unanchored);
        Assert.Equal(new[] { new TilePoint(2, 3), new TilePoint(3, 3) }, l.ToPlace);
    }

    /// <summary>Every cell of the order touches an anchor (solid, platform not being replaced, wall) or a cell placed
    /// before it, exactly as vanilla checks one placement at a time.</summary>
    private static void AssertChain(ArrayTileGrid g, ShelterLayout l)
    {
        var placed = new HashSet<TilePoint>();
        var toClose = new HashSet<TilePoint>(l.ToPlace);
        bool Anchor(TilePoint p)
        {
            if (placed.Contains(p)) return true;
            var t = g.Get(p);
            return t.Kind == TileKind.Solid || (t.Kind == TileKind.Platform && !toClose.Contains(p));
        }
        foreach (var c in l.ToPlace)
        {
            Assert.DoesNotContain(c, l.Cavity);
            Assert.False(g.Get(c).IsSolid, $"{c} is solid already");
            bool ok = Anchor(new TilePoint(c.X - 1, c.Y)) || Anchor(new TilePoint(c.X + 1, c.Y))
                || Anchor(new TilePoint(c.X, c.Y - 1)) || Anchor(new TilePoint(c.X, c.Y + 1));
            Assert.True(ok, $"{c} has nothing to attach to when it is placed");
            placed.Add(c);
        }
    }

    /// <summary>The finished box (existing solids plus the placed cells) seals every orthogonal neighbour of the cavity.</summary>
    private static void AssertSealed(ArrayTileGrid g, ShelterLayout l)
    {
        var placed = new HashSet<TilePoint>(l.ToPlace);
        var cav = new HashSet<TilePoint>(l.Cavity);
        foreach (var c in l.Cavity)
            foreach (var n in new[] { new TilePoint(c.X - 1, c.Y), new TilePoint(c.X + 1, c.Y), new TilePoint(c.X, c.Y - 1), new TilePoint(c.X, c.Y + 1) })
                if (!cav.Contains(n)) Assert.True(placed.Contains(n) || g.Get(n).IsSolid, $"{n} stays open");
    }

    [Fact]
    public void Box_OnAOneWidePillar_UnderOneFoot_BuildsAFootingFirst()
    {
        // Seen in game (5767..5771, 1092..1095): the left foot over air, the right one on a 1-wide stone pillar;
        // "nothing for blocks to attach to" because the helper blocks went next to other unanchored cells.
        var (g, s) = Scene(
            "..........",
            "..........",
            "..........",
            "..........",
            "...S......",
            "....#.....",
            "....#.....",
            "....#.....",
            "..........");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Null(l.Refusal);
        Assert.Empty(l.Unanchored);
        Assert.Contains(new TilePoint(3, 5), l.Cavity); // the air floor cell joins the cavity
        AssertChain(g, l);
        AssertSealed(g, l);
        Assert.InRange(l.ToPlace.Count, 11, 16);
    }

    [Fact]
    public void Box_OnAOneWidePillar_UnderTheLeftFoot_HoleRefusesButAutoBuildsABox()
    {
        var (g, s) = Scene(
            "..........",
            "..........",
            "..........",
            "..........",
            "...S......",
            "...#......",
            "...#......",
            "...#......",
            "...#......",
            "..........");
        Assert.Contains("gap under the feet", ShelterPlan.HoleDig(g, s, 35).Refusal);
        var c = ShelterPlan.Choose(g, s, ShelterMode.Auto, 35, 100);
        Assert.True(c.Ok, c.Refusal);
        Assert.Equal(ShelterMode.Box, c.Mode);
        AssertChain(g, c.Layout!);
        AssertSealed(g, c.Layout!);
    }

    [Fact]
    public void Box_OnANarrowLedgeOverAGap_HangsTheSidesOnTheLedge()
    {
        var (g, s) = Scene(
            "........",
            "........",
            "........",
            "........",
            "...S....",
            "...##...",
            "........",
            "........",
            "........");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Null(l.Refusal);
        Assert.Empty(l.Unanchored);
        AssertChain(g, l);
        AssertSealed(g, l);
        // The first blocks go beside the ledge (the supporting floor), the walls after them.
        Assert.Contains(l.ToPlace[0], new[] { new TilePoint(2, 5), new TilePoint(5, 5) });
    }

    [Fact]
    public void Box_OnAPlatformBridgeInTheAir_MinesNeighboursAndHangsOnThePlatform()
    {
        var (g, s) = Scene(
            "..........",
            "..........",
            "..........",
            "..........",
            "....S.....",
            "==========",
            "..........",
            "..........",
            "..........");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Null(l.Refusal);
        Assert.Empty(l.Unanchored);
        Assert.Contains(new TilePoint(4, 5), l.Cavity);
        Assert.Contains(new TilePoint(3, 5), l.ToPlace); // the bridge's platforms beside the feet become blocks
        Assert.Contains(new TilePoint(6, 5), l.ToPlace);
        AssertChain(g, l);
        AssertSealed(g, l);
    }

    [Fact]
    public void Box_OnALonePlatformPairInTheAir_UsesThePlatformAsAnchor()
    {
        var (g, s) = Scene(
            "........",
            "........",
            "........",
            "........",
            "...S....",
            "...==...",
            "........",
            "........",
            "........");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Null(l.Refusal);
        Assert.Empty(l.Unanchored);
        AssertChain(g, l);
        AssertSealed(g, l);
    }

    [Fact]
    public void Box_OnACaveLedgeAgainstAWall_NeedsOnlyTheOpenSide()
    {
        var (g, s) = Scene(
            "#.......",
            "#.......",
            "#.......",
            "#.......",
            "#S......",
            "###.....",
            "#.......",
            "#.......");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Null(l.Refusal);
        Assert.Empty(l.Unanchored);
        AssertChain(g, l);
        AssertSealed(g, l);
        Assert.DoesNotContain(l.ToPlace, t => t.X == 0);
        Assert.Contains(new TilePoint(3, 5), l.ToPlace); // footing beside the ledge for the right wall
    }

    [Fact]
    public void Auto_PrefersBox_ThenHole_WhenTooFewBlocksForABox()
    {
        var (g, s) = Scene("......", "......", "......", "..S...", "######", "######", "######", "######", "######");
        var box = ShelterPlan.Choose(g, s, ShelterMode.Auto, 35, 50);
        Assert.Equal(ShelterMode.Box, box.Mode);
        Assert.Null(box.Fallback);
        var hole = ShelterPlan.Choose(g, s, ShelterMode.Auto, 35, 3);
        Assert.True(hole.Ok, hole.Refusal);
        Assert.Equal(ShelterMode.Hole, hole.Mode);
        Assert.Equal(8, hole.Dig.Count);
        Assert.Contains("box:", hole.Fallback);
    }

    [Fact]
    public void Auto_FallsBackToAPillbox_RoofFirst_WithTooFewBlocksAndNoPickaxe()
    {
        var (g, s) = Scene("......", "......", "......", "......", "..S...", "######");
        // A box needs 9 (3 + 3 sides, corner, 2 roof); 6 is the shortest chain that still covers the roof.
        var c = ShelterPlan.Choose(g, s, ShelterMode.Auto, 0, 6);
        Assert.True(c.Ok, c.Refusal);
        Assert.Equal(ShelterMode.Pillbox, c.Mode);
        Assert.Contains("box:", c.Fallback);
        Assert.Contains("hole:", c.Fallback);
        var l = c.Layout!;
        Assert.Equal(6, l.ToPlace.Count);
        AssertChain(g, l);
        Assert.Contains(new TilePoint(2, 1), l.ToPlace); // roof
        Assert.Contains(new TilePoint(3, 1), l.ToPlace);
        Assert.Equal(new[] { new TilePoint(4, 2), new TilePoint(4, 3), new TilePoint(4, 4) }, l.Open.OrderBy(t => t.Y));
    }

    [Fact]
    public void Pillbox_LeavesProtectedCellsOpen_WhereABoxRefuses()
    {
        var (g, s) = Scene("......", "......", "......", "......", "..S...", "######");
        bool Prot(TilePoint t) => t.X == 4; // e.g. an NPC house wall on the right
        Assert.Contains("protected", ShelterPlan.Enclose(g, s, Prot).Refusal);
        var c = ShelterPlan.Choose(g, s, ShelterMode.Auto, 0, 50, Prot);
        Assert.True(c.Ok, c.Refusal);
        Assert.Equal(ShelterMode.Pillbox, c.Mode);
        Assert.All(c.Layout!.ToPlace, t => Assert.NotEqual(4, t.X));
        Assert.Contains(new TilePoint(4, 3), c.Layout.Open);
        AssertChain(g, c.Layout);
    }

    [Fact]
    public void Auto_RefusesWithEveryReason_InTheAirWithNoFloor()
    {
        var (g, s) = Scene("....", "....", "....", ".S..", "....", "....");
        var c = ShelterPlan.Choose(g, s, ShelterMode.Auto, 35, 50);
        Assert.False(c.Ok);
        Assert.Contains("box: no floor", c.Refusal);
        Assert.Contains("hole:", c.Refusal);
        Assert.Contains("pillbox:", c.Refusal);
    }

    [Fact]
    public void Box_Explicit_RefusesTooFewBlocks_AsMissingItem()
    {
        var (g, s) = Scene("......", "......", "......", "......", "..S...", "######");
        var c = ShelterPlan.Choose(g, s, ShelterMode.Box, 35, 4);
        Assert.False(c.Ok);
        Assert.Equal(ShelterRefusalKind.MissingItem, c.Kind);
        Assert.Contains("needs 9 blocks", c.Refusal);
    }

    [Fact]
    public void Box_PlatformNeighboursWithoutAPickaxe_IsRefused()
    {
        var (g, s) = Scene("........", "........", "........", "........", "...S....", "========");
        var c = ShelterPlan.Choose(g, s, ShelterMode.Box, 0, 50);
        Assert.False(c.Ok);
        Assert.Contains("no pickaxe", c.Refusal);
    }

    [Fact]
    public void LandingWait_PlansOnceSettled()
    {
        var w = new LandingWait();
        Assert.Equal(LandingStep.Wait, w.Step(false));
        Assert.Equal(LandingStep.Wait, w.Step(true));
        Assert.Equal(LandingStep.Wait, w.Step(false)); // apex of a jump: not settled
        Assert.Equal(LandingStep.Wait, w.Step(true));
        Assert.Equal(LandingStep.Wait, w.Step(true));
        Assert.Equal(LandingStep.Landed, w.Step(true));
    }

    [Fact]
    public void LandingWait_GivesUpAfterAboutOneAndAHalfSeconds()
    {
        var w = new LandingWait();
        for (int i = 1; i < LandingWait.MaxTicks; i++) Assert.Equal(LandingStep.Wait, w.Step(false));
        Assert.Equal(LandingStep.GaveUp, w.Step(false));
        Assert.Contains("in the air", LandingWait.GaveUpReason(false));
        Assert.Contains("grappling hook", LandingWait.GaveUpReason(true));
    }

    [Fact]
    public void Window_Down_IsTheFloorUnderTheLeftColumn_AtAShaftBottomOnARoof()
    {
        // A 2-wide shaft whose floor (row 4) is a cave's roof: the window is (3,4), the body stays on (4,4).
        var (g, s) = Scene(
            "##..##",
            "##..##",
            "##..##",
            "##S.##",
            "######",
            "......",
            "......");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Null(l.Refusal);
        Assert.Equal(new TilePoint(2, 4), ShelterPlan.WindowCell(l.Cavity, s, ShelterWindow.Down));
        Assert.Null(ShelterPlan.WindowRefusal(g, new TilePoint(2, 4), 65));
        Assert.Equal(new TilePoint(2, 0), ShelterPlan.WindowCell(l.Cavity, s, ShelterWindow.Up));
        Assert.Equal(new TilePoint(1, 2), ShelterPlan.WindowCell(l.Cavity, s, ShelterWindow.Left));
        Assert.Equal(new TilePoint(4, 2), ShelterPlan.WindowCell(l.Cavity, s, ShelterWindow.Right));
        Assert.Null(ShelterPlan.WindowCell(l.Cavity, s, ShelterWindow.None));
    }

    [Fact]
    public void WindowSides_OpensLeftAndRightAtTheMiddleRow()
    {
        var (g, s) = Scene(
            "##..##",
            "##..##",
            "##S.##",
            "######");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Equal(new TilePoint(1, 1), ShelterPlan.WindowCell(l.Cavity, s, ShelterWindow.Sides));
        Assert.Equal(new[] { ShelterWindow.Left, ShelterWindow.Right }, ShelterPlan.Openings(ShelterWindow.Sides));
        Assert.Empty(ShelterPlan.Openings(ShelterWindow.None));
        // Each side is dug through the 2-thick wall: (1,1),(0,1) then (4,1),(5,1).
        Assert.Equal(new[] { new TilePoint(1, 1), new TilePoint(0, 1), new TilePoint(4, 1), new TilePoint(5, 1) },
            ShelterPlan.WindowCells(g, l.Cavity, s, ShelterWindow.Sides, 65));
    }

    [Fact]
    public void Box_NearTheSpawn_PlacesIntoProtectedEmptyTiles_ButNotOverAProtectedPlatform()
    {
        var (g, s) = Scene("......", "......", "......", "..S...", "######");
        for (int x = 0; x < 6; x++)
            for (int y = 0; y < 4; y++)
                g.Set(x, y, new TileInfo(TileKind.Air, Protected: true)); // the spawn area: empty but protected
        var l = ShelterPlan.Enclose(g, s);
        Assert.Null(l.Refusal);
        Assert.Empty(l.Unanchored); // the roof's corner helper goes into protected air too
        Assert.Null(ShelterPlan.WindowRefusal(g, new TilePoint(1, 2), 65));
        g.Set(4, 2, new TileInfo(TileKind.Platform, Protected: true));
        Assert.Contains("protected", ShelterPlan.Enclose(g, s).Refusal);
    }

    [Fact]
    public void ClearWindowStand_ShiftsAwayFromAWallBesideTheWindow()
    {
        var (g, s) = Scene(
            "........................#.....",
            "........................#.....",
            "....................S...#.....",
            "##############################");
        var l = ShelterPlan.Enclose(g, s);
        Assert.NotNull(ShelterPlan.WindowFacesWall(g, ShelterPlan.WindowCells(g, l.Cavity, s, ShelterWindow.Sides, 65), ShelterWindow.Sides));
        Assert.Equal(new TilePoint(15, 2), ShelterPlan.ClearWindowStand(g, s, ShelterWindow.Sides, 65, 50));
        Assert.Null(ShelterPlan.ClearWindowStand(g, s, ShelterWindow.Sides, 65, 50, _ => true)); // nowhere to build
    }

    [Fact]
    public void WindowFacesWall_WarnsForASideWindowWithAWallWithinSixTiles()
    {
        var (g, s) = Scene(
            ".......##..##....#..",
            ".......##..##....#..",
            ".......##S.##....#..",
            "####################");
        var l = ShelterPlan.Enclose(g, s);
        var cells = ShelterPlan.WindowCells(g, l.Cavity, s, ShelterWindow.Sides, 65);
        // Right side: the wall at x 17 is 5 tiles past the hole's outer cell (12,1); left: 6 open tiles.
        Assert.Equal("window right faces a wall at x 17 (5 tiles out): no line of fire; try 'up'",
            ShelterPlan.WindowFacesWall(g, cells, ShelterWindow.Sides));
        Assert.Null(ShelterPlan.WindowFacesWall(g, ShelterPlan.WindowCells(g, l.Cavity, s, ShelterWindow.Left, 65), ShelterWindow.Left));
        Assert.Null(ShelterPlan.WindowFacesWall(g, ShelterPlan.WindowCells(g, l.Cavity, s, ShelterWindow.Up, 65), ShelterWindow.Up));
    }

    [Fact]
    public void Window_OnAPlatformFloor_IsUnderThePlatformRow()
    {
        var (g, s) = Scene(
            "......",
            "......",
            "......",
            "..S...",
            "======",
            "......");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Equal(new TilePoint(2, 5), ShelterPlan.WindowCell(l.Cavity, s, ShelterWindow.Down));
    }

    [Fact]
    public void Window_Refused_ForLavaUnseenOrTooHard()
    {
        var (g, _) = ArrayTileGrid.Parse("L?X#", "....");
        Assert.Contains("liquid", ShelterPlan.WindowRefusal(g, new TilePoint(0, 0), 65));
        Assert.Contains("isn't seen", ShelterPlan.WindowRefusal(g, new TilePoint(1, 0), 65));
        Assert.Contains("unbreakable", ShelterPlan.WindowRefusal(g, new TilePoint(2, 0), 65));
        Assert.Contains("no pickaxe", ShelterPlan.WindowRefusal(g, new TilePoint(3, 0), 0));
        Assert.Null(ShelterPlan.WindowRefusal(g, new TilePoint(3, 0), 65));
    }

    [Fact]
    public void WindowCells_GoThroughAThickFloor_UpToThreeDeep()
    {
        var (g, s) = Scene(
            "##..##",
            "##..##",
            "##S.##",
            "######",
            "######",
            "......");
        var l = ShelterPlan.Enclose(g, s);
        Assert.Equal(new[] { new TilePoint(2, 3), new TilePoint(2, 4) },
            ShelterPlan.WindowCells(g, l.Cavity, s, ShelterWindow.Down, 65));
        Assert.Empty(ShelterPlan.WindowCells(g, l.Cavity, s, ShelterWindow.None, 65));
    }
}
