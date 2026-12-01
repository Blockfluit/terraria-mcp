using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Tests.Sim;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// <see cref="BridgeCheck"/>: what stops or hides the Wall of Flesh run along a bridge row. The real case is the
/// fixture wof_bridge_tip_real (instance 0's hellbridge x2670-2960 after the lost fight): the run stopped against the
/// column x2842 inside a ruined house standing on the row (the last hits were all taken at (2839..2840,2251)).
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class BridgeCheckTests
{
    private const int OX = 2670, OY = 2236, Row = 2251 - OY;
    private static ArrayTileGrid Real() => RealTerrainFuzzTests.Grid("wof_bridge_tip_real");

    private static ArrayTileGrid G(params string[] rows) => ArrayTileGrid.Parse(rows).Grid;

    [Fact]
    public void CleanRow_HasNothing()
    {
        var g = G("..........", "..........", "..........", "..........", "..........", "..........", "..........", "##########");
        Assert.Empty(BridgeCheck.Scan(g, 6, 0, 9));
        Assert.Null(BridgeCheck.Describe(BridgeCheck.Scan(g, 6, 0, 9), 6, out _));
        Assert.Null(BridgeCheck.NextBlock(g, new TilePoint(0, 6), 1, 8));
    }

    [Fact]
    public void DollColumn_FindsRockUnderTheThrow()
    {
        // The tip at x8 (feet row 1, bridge blocks on row 2), the doll thrown left: x2..7 must have lava under them.
        var g = G(
            "..........",
            "..........",
            "........##",
            "..........",
            "...##.....",   // a rock rib under the tip, as in instance 0's third fight
            "LLLLLLLLLL");
        var (rock, unknown) = BridgeCheck.DollColumn(g, 8, 1, -1);
        Assert.Equal(new[] { (3, 4), (4, 4) }, rock.OrderBy(r => r.X).ToArray());
        Assert.Empty(unknown);
        var clear = G("..........", "..........", "........##", "..........", "..........", "LLLLLLLLLL");
        Assert.Empty(BridgeCheck.DollColumn(clear, 8, 1, -1).Rock);
        var unseen = G("..........", "..........", "........##", "..........", "??????????", "LLLLLLLLLL");
        Assert.Equal(6, BridgeCheck.DollColumn(unseen, 8, 1, -1).Unknown.Count);
    }

    [Fact]
    public void Kinds_AreToldApart()
    {
        var g = G(
            "......................",
            "......................",
            "......................",
            "..........#####.......",
            "..............#.......",
            "..............#.......",
            "...#..........#.......",
            "#######..##=#####.####");
        var scan = BridgeCheck.Scan(g, 6, 0, 21);
        Assert.Contains(scan, o => o is { Kind: BridgeIssue.Block, X1: 3, X2: 3, Blocks: false });
        Assert.Contains(scan, o => o is { Kind: BridgeIssue.Gap, X1: 7, X2: 8, Blocks: true });
        Assert.Contains(scan, o => o is { Kind: BridgeIssue.LowCeiling, X1: 10, X2: 13, Rows: 3 });
        Assert.Contains(scan, o => o is { Kind: BridgeIssue.Wall, X1: 14, X2: 14, Rows: 3, Blocks: true });
        Assert.Contains(scan, o => o is { Kind: BridgeIssue.Gap, X1: 17, X2: 17, Blocks: false });
        // The run from x0 is stopped by the 2-wide gap first; from beyond it by the wall.
        Assert.Equal(BridgeIssue.Gap, BridgeCheck.NextBlock(g, new TilePoint(0, 6), 1, 20)!.Value.Kind);
        Assert.Equal(14, BridgeCheck.NextBlock(g, new TilePoint(9, 6), 1, 20)!.Value.X1);
        Assert.Equal(new TilePoint(15, 6), BridgeCheck.ClearStand(g, 6, 15, 1, 10, clearAhead: 0));
    }

    [Fact]
    public void AStepUnderALowRoof_IsAWall()
    {
        var g = G("......", "......", "..###.", "......", "......", "...#..", "######");
        Assert.Contains(BridgeCheck.Scan(g, 5, 0, 5), o => o is { Kind: BridgeIssue.Wall, X1: 3, Rows: 1, Blocks: true });
    }

    [Fact]
    public void UnseenTiles_EndTheCheck()
    {
        var g = G("....??", "....??", "....??", "....??", "....??", "....??", "####??");
        var scan = BridgeCheck.Scan(g, 5, 0, 5);
        Assert.Null(BridgeCheck.Describe(scan, 5, out int? seenTo));
        Assert.Equal(4, seenTo);
        Assert.Null(BridgeCheck.ClearStand(g, 5, 3, 1));
    }

    [Fact]
    public void RealBridge_TheRunStopsAtTheHouseOnTheRow()
    {
        var g = Real();
        var scan = BridgeCheck.Scan(g, Row, 2682 - OX, 2960 - OX);
        var blocks = scan.Where(o => o.Blocks).Select(o => (o.Kind, X: o.X1 + OX)).ToList();
        // The solid column inside the second house: 3 high on the row under a roof 4 rows up.
        Assert.Contains((BridgeIssue.Wall, 2842), blocks);
        // Coming from the tip nothing blocks before it (the first house is a 3-row tunnel, the single block at x2788 is stepped over).
        var first = BridgeCheck.NextBlock(g, new TilePoint(2683 - OX, Row), 1, 200)!.Value;
        Assert.Equal(2842, first.X1 + OX);
        // Both houses leave no room to jump.
        Assert.Contains(scan, o => o.Kind == BridgeIssue.LowCeiling && o.X1 + OX <= 2758 && o.X2 + OX >= 2760 && o.Rows == 3);
        Assert.Contains(scan, o => o.Kind == BridgeIssue.LowCeiling && o.X2 + OX == 2841 && o.Rows == 3);
        // Single blocks standing on the row hide the wall from shots along it.
        foreach (int x in new[] { 2788, 2862, 2884, 2948 })
            Assert.Contains(scan, o => o.Kind == BridgeIssue.Block && o.X1 + OX == x);
        Assert.Contains(scan, o => o.Kind == BridgeIssue.Gap && o.X1 + OX == 2933 && !o.Blocks);
        string text = BridgeCheck.Describe(scan, 2251, out _)!;
        Assert.StartsWith($"BLOCKED at x{2842 - OX} ", text);
        Assert.Contains("mine_area", text);
    }

    [Fact]
    public void RealBridge_PastTheHouseThereIsAClearStand()
    {
        var g = Real();
        var stand = BridgeCheck.ClearStand(g, Row, 2843 - OX, 1)!.Value;
        Assert.InRange(stand.X + OX, 2845, 2856);
        Assert.Null(BridgeCheck.NextBlock(g, stand, 1, 60));
    }

    [Fact]
    public void RealBridge_TheWallIsProtected_AndTheCheckSaysSo()
    {
        var scan = BridgeCheck.Scan(Real(), Row, 2682 - OX, 2960 - OX);
        var wall = scan.Single(o => o.Kind == BridgeIssue.Wall);
        Assert.True(wall.Protected);
        Assert.Contains("PROTECTED", BridgeCheck.Describe(scan, 2251, out _));
    }

    [Fact]
    public void AnObjectInTheRow_IsAGapWithANote()
    {
        // A chandelier hanging into the bridge row: build_platforms skipped the tiles as occupied.
        var rows = new[] { "........", "........", "........", "........", "........", "........", "###..###" };
        var g = ArrayTileGrid.Parse(rows).Grid;
        g.Set(3, 6, new TileInfo(TileKind.Air, Protected: true, Glyph: 'F', Occupied: true));
        g.Set(4, 6, new TileInfo(TileKind.Air, Protected: true, Glyph: 'F', Occupied: true));
        var gap = BridgeCheck.Scan(g, 5, 0, 7).Single();
        Assert.True(gap is { Kind: BridgeIssue.Gap, X1: 3, X2: 4, Blocks: true, Object: true });
    }

    [Fact]
    public void Corridor_LeftoverFindsWhatTheBuildPassedOver()
    {
        // The real row y2252 with 3 rows cleared above it: the wall at x2842 is protected, the bumps are minable.
        var g = Real();
        var left = LlmPlayer.Core.Build.BridgeCorridor.Leftover(g, 2682 - OX, 2960 - OX, 2252 - OY, 3);
        Assert.Equal(3, left.Protected.Count(t => t.X + OX == 2842));
        foreach (int x in new[] { 2788, 2862, 2884, 2948 }) Assert.Contains(left.Mine, t => t.X + OX == x && t.Y + OY == 2251);
        // 6 rows reach the house roofs (row 2248).
        var six = LlmPlayer.Core.Build.BridgeCorridor.Leftover(g, 2682 - OX, 2960 - OX, 2252 - OY, 6);
        Assert.Contains(six.Mine, t => t.X + OX == 2840 && t.Y + OY == 2248);
        Assert.Equal("x5 (2), x7-8 (2)", LlmPlayer.Core.Build.BridgeCorridor.Ranges(new[] { new TilePoint(5, 1), new TilePoint(5, 2), new TilePoint(7, 1), new TilePoint(8, 1) }));
    }

    [Fact]
    public void RealBridge_NoJumpRoomInsideTheHouses()
    {
        var g = Real();
        Assert.True(BridgeCheck.JumpRoom(g, 2700 - OX, Row, 1));
        // Under the first house's platforms (x2761-2763 in its ceiling) and approaching it.
        Assert.False(BridgeCheck.JumpRoom(g, 2761 - OX, Row, 1));
        Assert.False(BridgeCheck.JumpRoom(g, 2753 - OX, Row, 1));
        Assert.False(BridgeCheck.JumpRoom(g, 2836 - OX, Row, 1));
        Assert.True(BridgeCheck.JumpRoom(g, 2800 - OX, Row, 1));
    }
}
