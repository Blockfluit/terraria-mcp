using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Observe;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>check_biome's jungle rule (verified in the engine: docs/bosses/queen-bee.md) and plant's spot choice.</summary>
public class JungleZoneTests
{
    [Theory]
    [InlineData(JungleZone.JungleGrass, true)]
    [InlineData(JungleZone.JunglePlants, true)]
    [InlineData(JungleZone.JungleVines, true)]
    [InlineData(JungleZone.JunglePlants2, true)]
    [InlineData(JungleZone.Hive, true)]
    [InlineData(JungleZone.LihzahrdBrick, true)]
    [InlineData(JungleZone.Mud, false)]
    [InlineData(69, false)]  // Jungle Thorns: measured 0
    [InlineData(70, false)]  // Mushroom Grass
    [InlineData(1, false)]   // Stone
    public void CountsTheEngineVerifiedTypes(int type, bool counts) => Assert.Equal(counts, JungleZone.Counts(type));

    [Fact]
    public void ScanRect_MatchesTheMeasuredEdges()
    {
        // Engine: centre column 3000 counted columns 2916..3084 (169 wide) and centre row 299 rows 237..360 (124 tall).
        var r = JungleZone.ScanRect(3000, 299, 169, 124, 8400, 2400);
        Assert.Equal((2916, 237, 3084, 360), r);
    }

    [Fact]
    public void ScanRect_ClampsToTheWorld()
    {
        var r = JungleZone.ScanRect(10, 5, 169, 124, 8400, 2400);
        Assert.Equal(0, r.Left);
        Assert.Equal(0, r.Top);
        Assert.Equal(10 - 84 + 168, r.Right);
    }

    [Fact]
    public void ScanCenter_IsTheBodyCentreRow()
    {
        // Feet on row 300: the 42 px body's centre pixel is 301*16-21 = 4795, row 299.
        Assert.Equal((3000, 299), JungleZone.ScanCenter(3000, 300));
    }

    [Fact]
    public void Count_IgnoresUnseenAndOtherTiles()
    {
        // A 3x2 patch: grass, mud, hive / unseen grass (-1), vine, stone.
        int[,] types = { { JungleZone.JungleGrass, JungleZone.Mud, JungleZone.Hive }, { -1, JungleZone.JungleVines, 1 } };
        int n = JungleZone.Count((0, 0, 2, 1), (x, y) => types[y, x]);
        Assert.Equal(3, n);
    }

    [Theory]
    [InlineData(649.0, 651)] // top pixel (651+1)*16-42 = 10390 >= 10384; row 650 gives 10374 < 10384
    [InlineData(300.5, 303)]
    public void MinFeetRowBelowSurface_IsTheFirstRowWhoseTopIsBelowTheLine(double surface, int row)
    {
        Assert.Equal(row, JungleZone.MinFeetRowBelowSurface(surface));
        Assert.False(JungleZone.AboveSurface(row, surface));
        Assert.True(JungleZone.AboveSurface(row - 1, surface));
        Assert.Equal(row + JungleZone.JumpMargin, JungleZone.SafeFloorRow(surface));
    }

    [Fact]
    public void SampleXs_CoversBothEndsEvenly()
    {
        var xs = JungleZone.SampleXs(1, 89);
        Assert.Equal(1, xs[0]);
        Assert.Equal(89, xs[^1]);
        Assert.Equal(7, xs.Count);
        Assert.All(xs.Zip(xs.Skip(1)), p => Assert.InRange(p.Second - p.First, 1, 15));
        Assert.Equal(new[] { 5 }, JungleZone.SampleXs(5, 5));
        Assert.Equal(9, JungleZone.SampleXs(0, 3000).Count);
    }

    [Fact]
    public void ArenaVerdict_NamesTheWeakestSpotAndTheDeficit()
    {
        var samples = new List<JungleZone.Sample>
        {
            new(1, 728, 106, false, false), new(45, 728, 203, true, false), new(89, 728, 203, true, false),
        };
        string v = JungleZone.ArenaVerdict(samples);
        Assert.Contains("1 of 3", v);
        Assert.Contains("x=1", v);
        Assert.Contains("34 more", v);
        Assert.Contains("plant Jungle Grass Seeds", v);
        Assert.DoesNotContain("surface", v);
        string ok = JungleZone.ArenaVerdict(samples.Select(s => s with { SeenJungleTiles = 150, Enough = true }).ToList());
        Assert.Contains("whole arena counts as jungle", ok);
        string high = JungleZone.ArenaVerdict(new List<JungleZone.Sample> { new(1, 600, 300, true, true) });
        Assert.Contains("above the surface layer", high);
    }
}

public class GrassSeedsTests
{
    [Theory]
    [InlineData(GrassSeeds.JungleGrass, GrassSeeds.Mud)]
    [InlineData(GrassSeeds.MushroomGrass, GrassSeeds.Mud)]
    [InlineData(GrassSeeds.Grass, GrassSeeds.Dirt)]
    [InlineData(GrassSeeds.CorruptGrass, GrassSeeds.Dirt)]
    [InlineData(GrassSeeds.AshGrass, GrassSeeds.Ash)]
    [InlineData(1, -1)]   // Stone Block places stone, not a grass
    [InlineData(19, -1)]  // platforms
    public void SoilFor(int createTile, int soil) => Assert.Equal(soil, GrassSeeds.SoilFor(createTile));

    [Fact]
    public void HerbSpots_TheSeedRowOrThePlanterRowGiveTheSameSpots()
    {
        string[] rows = { "......", ".h....", "PPPP.P" }; // 'P' planter box, 'h' a herb already growing
        bool Anchor(int x, int y) => y >= 0 && y < rows.Length && x >= 0 && x < rows[y].Length && rows[y][x] == 'P';
        bool Empty(int x, int y) => y >= 0 && y < rows.Length && x >= 0 && x < rows[y].Length && rows[y][x] == '.';
        var want = new[] { new TilePoint(0, 1), new TilePoint(2, 1), new TilePoint(3, 1), new TilePoint(5, 1) };
        Assert.Equal(want, GrassSeeds.HerbSpots(0, 1, 5, 1, Anchor, Empty));
        Assert.Equal(want, GrassSeeds.HerbSpots(0, 2, 5, 2, Anchor, Empty));
    }

    // 'M' mud, '.' air, '#' stone, '?' unseen mud.
    private static (Func<int, int, int> TypeAt, Func<int, int, bool> Open) Parse(string[] rows) => (
        (x, y) => y < 0 || y >= rows.Length || x < 0 || x >= rows[y].Length ? -1 : rows[y][x] switch { 'M' => GrassSeeds.Mud, '#' => 1, _ => -1 },
        (x, y) => y < 0 || y >= rows.Length || x < 0 || x >= rows[y].Length || rows[y][x] == '.');

    [Fact]
    public void Exposed_OnlySoilTouchingAir()
    {
        string[] rows =
        {
            "MMMMM",
            "MM.MM",
            "MMMMM",
            "#.?MM",
        };
        var (typeAt, open) = Parse(rows);
        var spots = GrassSeeds.Exposed(0, 0, 4, 3, GrassSeeds.Mud, typeAt, open);
        // Around the hole at (2,1): (2,0), (1,1), (3,1), (2,2); and (1,2) above the hole at (1,3). Row 0's outside edge
        // counts as open (out of the test grid), so all of row 0 too.
        Assert.Contains(new TilePoint(2, 0), spots);
        Assert.Contains(new TilePoint(1, 1), spots);
        Assert.Contains(new TilePoint(3, 1), spots);
        Assert.Contains(new TilePoint(2, 2), spots);
        Assert.Contains(new TilePoint(1, 2), spots);
        Assert.DoesNotContain(new TilePoint(2, 3), spots); // unseen
        Assert.DoesNotContain(new TilePoint(0, 3), spots); // stone
        Assert.DoesNotContain(new TilePoint(3, 2), spots); // buried
    }

    [Fact]
    public void Thin_KeepsSpacingAndCap()
    {
        var line = Enumerable.Range(0, 20).Select(x => new TilePoint(x, 0)).ToList();
        Assert.Equal(20, GrassSeeds.Thin(line, 1, 100).Count);
        Assert.Equal(new[] { 0, 5, 10, 15 }, GrassSeeds.Thin(line, 5, 100).Select(p => p.X));
        Assert.Equal(3, GrassSeeds.Thin(line, 1, 3).Count);
    }

    [Fact]
    public void Order_IsANearestNeighbourChain()
    {
        var spots = new[] { new TilePoint(10, 0), new TilePoint(1, 0), new TilePoint(5, 0) };
        Assert.Equal(new[] { 1, 5, 10 }, GrassSeeds.Order(spots, 0, 0).Select(p => p.X));
    }

    [Fact]
    public void StandFor_FindsAFloorWithinReach_NotAHighCeiling()
    {
        // A room 3..16 wide: floor row 24 (feet row 23), ceiling row 0, walls at x 0..2 and 17.. . Walls are mud.
        var rows = new List<string> { new string('#', 20) };
        for (int y = 1; y <= 23; y++) rows.Add("###" + new string('.', 14) + "###");
        rows.Add(new string('#', 20));
        var (g, _) = ArrayTileGrid.Parse(rows.ToArray());
        var reach = new ReachSpec(ReachSpec.VanillaRangeX, ReachSpec.VanillaRangeY, 0);
        var near = new TilePoint(8, 23);
        // The west wall face low down: reachable from the floor beside it.
        var low = GrassSeeds.StandFor(g, new TilePoint(2, 20), reach, near);
        Assert.NotNull(low);
        Assert.Equal(23, low!.Value.Y);
        Assert.True(Reach.CanHit(low.Value, new TilePoint(2, 20), reach));
        // The ceiling 23 rows up: no floor reaches it.
        Assert.Null(GrassSeeds.StandFor(g, new TilePoint(8, 0), reach, near));
        // The floor under the feet: reachable.
        Assert.NotNull(GrassSeeds.StandFor(g, new TilePoint(8, 24), reach, near));
    }
}

public class EnragedTimeTests
{
    [Fact]
    public void AttackResult_ReportsEnragedSecondsOnlyWhenEnraged()
    {
        var calm = new LlmPlayer.Core.Combat.AttackStats(0);
        Assert.Null(calm.Result(600).EnragedS);
        var mad = new LlmPlayer.Core.Combat.AttackStats(0) { EnragedTicks = 90 };
        Assert.Equal(1.5f, mad.Result(600).EnragedS);
    }
}
