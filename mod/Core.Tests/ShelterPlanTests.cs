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
}
