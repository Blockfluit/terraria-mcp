using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Observe;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class CaveFrontierTests
{
    // A tunnel running right into the unknown. Player 'S' feet-left at (1,3).
    private static readonly string[] Tunnel =
    {
        "##############",
        "#...........??",
        "#...........??",
        "#S..........??",
        "##############",
    };

    private static (ArrayTileGrid G, TilePoint S) Parse(params string[] rows)
    {
        var (g, m) = ArrayTileGrid.Parse(rows);
        return (g, m['S']);
    }

    [Fact]
    public void WalksToTheEndOfATunnelThatRunsIntoTheUnknown()
    {
        var (g, s) = Parse(Tunnel);
        var pick = CaveFrontier.Pick(g, s, s, 60);
        Assert.NotNull(pick);
        // The body can't stand half in the unknown column, so one left of the last open column, on the floor.
        Assert.Equal(new TilePoint(10, 3), pick!.Stand);
        Assert.Equal(11, pick.Frontier.X);
        Assert.True(pick.Unknown >= CaveFrontier.MinUnknown);
    }

    [Fact]
    public void NothingWhenTheCaveIsFullyKnown()
    {
        var (g, s) = Parse(
            "##########",
            "#........#",
            "#........#",
            "#S.......#",
            "##########");
        Assert.Null(CaveFrontier.Pick(g, s, s, 60));
    }

    [Fact]
    public void RadiusLimitsHowFarItLooks()
    {
        var (g, s) = Parse(Tunnel);
        Assert.Null(CaveFrontier.Pick(g, s, s, 5));
    }

    private static readonly string[] TwoWays =
    {
        "######################",
        "?....................?",
        "?....................?",
        "?.......S............?",
        "######################",
    };

    [Fact]
    public void NearestFrontierWins()
    {
        var (g, s) = Parse(TwoWays);
        var pick = CaveFrontier.Pick(g, s, s, 60);
        Assert.Equal(new TilePoint(1, 3), pick!.Stand);
    }

    [Fact]
    public void FrontiersNearLavaAreSkipped()
    {
        var rows = (string[])TwoWays.Clone();
        rows[4] = "##L###################";
        var (g, s) = Parse(rows);
        var pick = CaveFrontier.Pick(g, s, s, 60);
        Assert.Equal(new TilePoint(19, 3), pick!.Stand);
    }

    [Fact]
    public void DryWayBeatsAFloodedTunnel()
    {
        // Right: a frontier 17 tiles away past a tunnel flooded to the ceiling (a dive); left: one 23 tiles away, dry.
        string open = new('.', 29), water = new('~', 10);
        var (g, s) = Parse(
            new string('#', 49),
            "??" + open + water + "...." + "???",
            "??" + open + water + "...." + "???",
            "??" + new string('.', 25) + "S..." + water + "...." + "???",
            new string('#', 49));
        Assert.True(CaveFrontier.Pick(g, s, s, 60)!.Stand.X < s.X);
    }

    [Fact]
    public void RejectedStandsAreSkipped()
    {
        var (g, s) = Parse(TwoWays);
        var pick = CaveFrontier.Pick(g, s, s, 60, t => t.X < 8);
        Assert.Equal(new TilePoint(19, 3), pick!.Stand);
        Assert.Null(CaveFrontier.Pick(g, s, s, 60, _ => true));
    }

    [Fact]
    public void UnknownBehindAWallIsNotAFrontier()
    {
        // Unknown just above a 1-thick ceiling, right over the player: not reachable through open space.
        var (g, s) = Parse(
            "??????????????",
            "##############",
            "#...........??",
            "#...........??",
            "#S..........??",
            "##############");
        var pick = CaveFrontier.Pick(g, s, s, 60);
        Assert.Equal(new TilePoint(10, 4), pick!.Stand);
    }

    [Fact]
    public void FrontierRightNextToThePlayerIsSkipped()
    {
        // The dark corner beside the player: a torch reveals it, walking doesn't.
        var (g, s) = Parse(
            "#######",
            "#....??",
            "#....??",
            "#S...??",
            "#######");
        Assert.Null(CaveFrontier.Pick(g, s, s, 60));
    }

    [Fact]
    public void ASingleDarkTileIsNotWorthAWalk()
    {
        var (g, s) = Parse(
            "##############",
            "#............#",
            "#............?",
            "#S...........#",
            "##############");
        Assert.Null(CaveFrontier.Pick(g, s, s, 60));
    }

    [Fact]
    public void StandsOnTheFloorBelowAnOpeningInTheCeiling()
    {
        // A chimney going up into the unknown at columns 9..10: the stand is on the floor under it.
        var (g, s) = Parse(
            "########????##",
            "#########..###",
            "#########..###",
            "#............#",
            "#............#",
            "#S...........#",
            "##############");
        var pick = CaveFrontier.Pick(g, s, s, 60);
        Assert.NotNull(pick);
        Assert.Equal(5, pick!.Stand.Y);
        Assert.InRange(pick.Stand.X, 8, 10);
    }

    [Fact]
    public void DoesNotWalkThroughLava()
    {
        // The only way to the unknown crosses a lava pool on the floor: the flood doesn't enter lava cells, and the
        // frontier beyond is out of reach.
        var (g, s) = Parse(
            "################",
            "#######.......??",
            "#######.......??",
            "#S....LLL.....??",
            "################");
        // Lava blocks rows 3 only; rows 1-2 at columns 1..6 are solid, so the only connection is through lava.
        Assert.Null(CaveFrontier.Pick(g, s, s, 60));
    }
}

public class CaveFrontierDarkCaveTests
{
    private const int Power = 35;

    // Seen in game: the player's cavern (right) is fully known; a big dark cave (left) lies behind a 2-thick wall.
    // Its floor isn't known (it runs into the unknown on the left), only a staircase wall on its right side is.
    private static readonly string[] DarkCaveBehindWall =
    {
        "########################",
        "???.......##...........#",
        "??........##...........#",
        "?.........##...........#",
        "?.........##.......S...#",
        "??........##############",
        "???......###############",
        "????....################",
        "?????..#################",
        "??????##################",
    };

    [Fact]
    public void CrossesAThinWallIntoADarkCaveAndStandsOnItsLedge()
    {
        var (g, m) = ArrayTileGrid.Parse(DarkCaveBehindWall);
        var s = m['S'];
        var pick = CaveFrontier.Pick(g, s, s, 80, pickPower: Power);
        Assert.NotNull(pick);
        Assert.True(pick!.Stand.X <= 9, $"stand {pick.Stand} should be in the left cave");
        Assert.True(pick.Frontier.X < 10);
        Assert.True(CaveFrontier.IsStand(g, pick.Stand));
    }

    [Fact]
    public void WithoutAPickaxeTheWallSeparatesTheCaves()
    {
        var (g, m) = ArrayTileGrid.Parse(DarkCaveBehindWall);
        var s = m['S'];
        Assert.Null(CaveFrontier.Pick(g, s, s, 80, pickPower: 0));
    }

    [Fact]
    public void ThickRockIsNotDugThrough()
    {
        var rows = (string[])DarkCaveBehindWall.Clone();
        for (int y = 1; y <= 4; y++) rows[y] = rows[y][..10] + "####" + rows[y][14..]; // wall cols 10..13: 4 thick
        var (g, m) = ArrayTileGrid.Parse(rows);
        var s = m['S'];
        Assert.Null(CaveFrontier.Pick(g, s, s, 80, pickPower: Power));
    }

    [Fact]
    public void ProtectedWallsAreNotDugThrough()
    {
        var rows = (string[])DarkCaveBehindWall.Clone();
        for (int y = 1; y <= 4; y++) rows[y] = rows[y][..10] + "PP" + rows[y][12..];
        var (g, m) = ArrayTileGrid.Parse(rows);
        var s = m['S'];
        Assert.Null(CaveFrontier.Pick(g, s, s, 80, pickPower: Power));
    }

    [Fact]
    public void OpenSpaceDroppingIntoTheUnknownIsExploredFromTheEdge()
    {
        // No floor is known beyond the ledge at column 6: the open area falls away into the unknown. The pick is a
        // known spot at the edge, within view of the frontier, so a torch from there lights the drop.
        var (g, m) = ArrayTileGrid.Parse(
            "###############",
            "#.............#",
            "#.............#",
            "#S............#",
            "#######.......#",
            "??????#.......#",
            "??????#.......#",
            "??????#???????#");
        var s = m['S'];
        var pick = CaveFrontier.Pick(g, s, s, 80);
        Assert.NotNull(pick);
        Assert.Equal(3, pick!.Stand.Y);
        Assert.InRange(pick.Stand.X, 5, 6);
        Assert.Equal(6, pick.Frontier.Y);
        Assert.NotNull(CaveFrontier.NearestFrontier(g, s, s, 80));
    }

    [Fact]
    public void NearestFrontierIsNullWhenEverythingIsKnown()
    {
        var (g, m) = ArrayTileGrid.Parse("######", "#....#", "#....#", "#S...#", "######");
        Assert.Null(CaveFrontier.NearestFrontier(g, m['S'], m['S'], 80));
    }
}

public class ValuablesTests
{
    [Theory]
    [InlineData(Valuables.Pots, 0, true)]
    [InlineData(Valuables.Heart, 18, true)]
    [InlineData(Valuables.LifeFruit, 0, true)]
    [InlineData(Valuables.LargePiles2, 17 * 54, true)]
    [InlineData(Valuables.LargePiles2, 18 * 54 + 36, true)]
    [InlineData(Valuables.LargePiles2, 0, false)]
    [InlineData(Valuables.ShadowOrbs, 0, false)]
    [InlineData(Valuables.ShadowOrbs, 36, false)]
    [InlineData(Valuables.DemonAltar, 0, false)]
    [InlineData(21, 0, false)] // chest
    [InlineData(10, 0, false)] // door
    public void OnlyNaturalLootIsBreakable(int type, int frameX, bool loot)
    {
        Assert.Equal(loot, Valuables.IsBreakableLoot(type, frameX));
    }

    [Fact]
    public void ClassifiesCaveValuables()
    {
        Assert.Equal(ValuableKind.LifeCrystal, Valuables.Classify(Valuables.Heart, 0, false));
        Assert.Equal(ValuableKind.Pot, Valuables.Classify(Valuables.Pots, 36, false));
        Assert.Equal(ValuableKind.Orb, Valuables.Classify(Valuables.ShadowOrbs, 36, false));
        Assert.Equal(ValuableKind.Altar, Valuables.Classify(Valuables.DemonAltar, 54, false));
        Assert.Equal(ValuableKind.EnchantedSword, Valuables.Classify(Valuables.LargePiles2, 17 * 54, false));
        Assert.Equal(ValuableKind.Chest, Valuables.Classify(21, 0, true));
        Assert.Null(Valuables.Classify(Valuables.LargePiles2, 0, false));
        Assert.Null(Valuables.Classify(1, 0, false));
    }

    [Fact]
    public void NamesTellCorruptionFromCrimson()
    {
        Assert.Equal("Shadow Orb", Valuables.Name(ValuableKind.Orb, 0));
        Assert.Equal("Crimson Heart", Valuables.Name(ValuableKind.Orb, 36));
        Assert.Equal("Demon Altar", Valuables.Name(ValuableKind.Altar, 18));
        Assert.Equal("Crimson Altar", Valuables.Name(ValuableKind.Altar, 54));
        // Instance 0: explore_caves stop_on altar and find valuable/station never listed the temple's altar.
        Assert.Equal(ValuableKind.Altar, Valuables.Classify(Valuables.LihzahrdAltar, 0, false));
        Assert.Equal("Lihzahrd Altar", Valuables.Name(ValuableKind.Altar, 0, Valuables.LihzahrdAltar));
        Assert.Equal("Enchanted Sword (in stone)", Valuables.Name(ValuableKind.EnchantedSword, 17 * 54 + 18));
        Assert.StartsWith("Sword in Stone", Valuables.Name(ValuableKind.EnchantedSword, 18 * 54));
    }

    [Fact]
    public void ParsesStopOnKeys()
    {
        Assert.True(Valuables.TryParse("life_crystal", out var k) && k == ValuableKind.LifeCrystal);
        Assert.True(Valuables.TryParse("Life Crystal", out k) && k == ValuableKind.LifeCrystal);
        Assert.True(Valuables.TryParse("ore", out k) && k == ValuableKind.Ore);
        Assert.False(Valuables.TryParse("diamonds", out _));
        Assert.Equal("enchanted_sword", Valuables.Key(ValuableKind.EnchantedSword));
        Assert.Equal(Enum.GetValues<ValuableKind>().Length, Valuables.AllKeys.Count);
    }

    [Fact]
    public void OnlyLootKindsAreCollectible()
    {
        Assert.True(Valuables.IsCollectible(ValuableKind.Pot));
        Assert.True(Valuables.IsCollectible(ValuableKind.LifeCrystal));
        Assert.False(Valuables.IsCollectible(ValuableKind.Orb));
        Assert.False(Valuables.IsCollectible(ValuableKind.Altar));
        Assert.False(Valuables.IsCollectible(ValuableKind.Chest));
    }

    [Theory]
    [InlineData(185, 0, true)]   // small pile
    [InlineData(186, 0, true)]   // large pile
    [InlineData(187, 0, true)]   // large pile 2
    [InlineData(187, 17 * 54, false)] // the Enchanted Sword in stone is loot, not decor
    [InlineData(227, 0, true)]   // dye plant (Teal Mushroom)
    [InlineData(21, 0, false)]   // chest
    public void NaturalDecor(int type, int frameX, bool expected) =>
        Assert.Equal(expected, LlmPlayer.Core.Observe.Valuables.IsNaturalDecor(type, frameX));
}
