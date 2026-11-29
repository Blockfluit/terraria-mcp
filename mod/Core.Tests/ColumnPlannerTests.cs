using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class ColumnPlannerTests
{
    // 30 wide x 80 tall rock; a 2-wide column at x 10/11 dug down to the feet row 9 (stand on row 10).
    private static ArrayTileGrid Rock(Func<int, int, char?>? edit = null)
    {
        var rows = new List<string>();
        for (int y = 0; y < 80; y++)
        {
            var row = new char[30];
            for (int x = 0; x < 30; x++)
            {
                char c = y < 3 ? '.' : (x is 10 or 11) && y <= 9 ? '.' : '#';
                if (edit?.Invoke(x, y) is { } e) c = e;
                row[x] = c;
            }
            rows.Add(new string(row));
        }
        return ArrayTileGrid.Parse(rows.ToArray()).Grid;
    }

    private static ColumnSpec Spec(int toY = 70, int width = 2, bool wall = false, bool light = true, int margin = 2) =>
        new(10, width, toY, 100, 20, margin, light, wall);

    private static readonly TilePoint Feet = new(10, 9);

    [Fact]
    public void PlainRock_DigsTheNextRowsOfTheColumnOnly()
    {
        var s = ColumnPlanner.Next(Rock(), Spec(), Feet);
        Assert.Equal(ColumnStepKind.Dig, s.Kind);
        Assert.All(s.Tiles, t => Assert.InRange(t.X, 10, 11));
        Assert.Equal(new[] { 10, 10, 11, 11, 12, 12 }, s.Tiles.Select(t => t.Y).ToArray());
    }

    [Fact]
    public void Width3_DigsThreeColumns()
    {
        var s = ColumnPlanner.Next(Rock((x, y) => x == 12 && y <= 9 && y >= 3 ? '.' : null), Spec(width: 3), Feet);
        Assert.Equal(ColumnStepKind.Dig, s.Kind);
        Assert.Contains(new TilePoint(12, 10), s.Tiles);
        Assert.All(s.Tiles, t => Assert.InRange(t.X, 10, 12));
    }

    [Fact]
    public void AtTheTarget_IsDone()
    {
        Assert.Equal(ColumnStepKind.Done, ColumnPlanner.Next(Rock(), Spec(toY: 9), Feet).Kind);
    }

    [Fact]
    public void WaterPocketInTheColumn_StopsWithItsSize()
    {
        var g = Rock((x, y) => x >= 8 && x <= 11 && y >= 11 && y <= 12 ? '~' : null);
        // Opening row 10 would drop the body into it: stop already.
        var s2 = ColumnPlanner.Next(g, Spec(), Feet);
        Assert.Equal(ColumnStepKind.Stop, s2.Kind);
        Assert.Equal(ColumnStop.Liquid, s2.Stop);
        Assert.Equal(8, s2.Body!.Tiles);
        Assert.Contains("water pocket of ~8 tiles", s2.Detail);
    }

    [Fact]
    public void WaterBesideTheColumn_StopsOrIsWalled()
    {
        var g = Rock((x, y) => x is 7 or 8 or 9 && y >= 10 && y <= 11 ? '~' : null);
        var s = ColumnPlanner.Next(g, Spec(), Feet);
        Assert.Equal(ColumnStop.Liquid, s.Stop);
        Assert.Contains("from the left", s.Detail);
        var w = ColumnPlanner.Next(g, Spec(wall: true), Feet);
        Assert.Equal(ColumnStepKind.Wall, w.Kind);
        Assert.Equal(new TilePoint(9, 10), w.Tiles.Single());
    }

    [Fact]
    public void LavaTwoColumnsAway_StopsUnlessTheMarginIsOne()
    {
        var g = Rock((x, y) => x == 8 && y == 10 ? 'L' : null);
        var s = ColumnPlanner.Next(g, Spec(), Feet);
        Assert.Equal(ColumnStop.Lava, s.Stop);
        Assert.Equal(ColumnStepKind.Dig, ColumnPlanner.Next(g, Spec(margin: 1), Feet).Kind);
    }

    [Fact]
    public void CaveWithinASafeFall_DigsTheCeilingAndFalls()
    {
        var g = Rock((x, y) => y >= 12 && y <= 25 && x >= 2 && x <= 25 ? '.' : null);
        var s = ColumnPlanner.Next(g, Spec(), Feet);
        Assert.Equal(ColumnStepKind.Dig, s.Kind);
        Assert.Equal(10, s.Tiles.Max(t => t.Y)); // row 10 first; row 11 (the ceiling) from the stand on it
        var s2 = ColumnPlanner.Next(g, Spec(), new TilePoint(10, 10));
        Assert.Equal(ColumnStepKind.Dig, s2.Kind);
        Assert.Equal(new[] { 11, 11 }, s2.Tiles.Select(t => t.Y).ToArray()); // then the body falls 14 rows to row 25
    }

    [Fact]
    public void HangingOverAnOpenColumn_LetsGo()
    {
        // The rows under the feet are already open (a rope descent ended above a dug column), the floor 3 rows down.
        var g = Rock((x, y) => (x is 10 or 11) && y >= 10 && y <= 12 ? '.' : null);
        var s = ColumnPlanner.Next(g, Spec(), Feet);
        Assert.Equal(ColumnStepKind.Dig, s.Kind);
        Assert.Empty(s.Tiles);
    }

    [Fact]
    public void ACaveTwoRowsDown_IsNotOpenedByAChunk()
    {
        // The cave's ceiling is row 12: rows 10, 11 are dug; row 12 waits for the plan from row 11 (then: a drop stop).
        var g = Rock((x, y) => y >= 13 && y <= 60 && x >= 2 && x <= 25 ? '.' : null);
        var s = ColumnPlanner.Next(g, Spec(), Feet);
        Assert.Equal(ColumnStepKind.Dig, s.Kind);
        Assert.Equal(11, s.Tiles.Max(t => t.Y));
        Assert.Equal(ColumnStop.Drop, ColumnPlanner.Next(g, Spec(), new TilePoint(10, 11)).Stop);
    }

    [Fact]
    public void DeepCave_StopsWithTheFloor()
    {
        var g = Rock((x, y) => y >= 11 && y <= 60 && x >= 2 && x <= 25 ? '.' : null);
        var s = ColumnPlanner.Next(g, Spec(), Feet);
        Assert.Equal(ColumnStop.Drop, s.Stop);
        Assert.Equal(61, s.FloorY);
        Assert.Contains("cave: open air from y 11 to y 60", s.Detail);
    }

    [Fact]
    public void UnseenRowsBelow_AskForLight_OrStopWithoutTorches()
    {
        var g = Rock((x, y) => y >= 11 && x >= 9 && x <= 12 ? '?' : null);
        Assert.Equal(ColumnStepKind.Light, ColumnPlanner.Next(g, Spec(), Feet).Kind);
        var dark = Rock((x, y) => y == 10 && x is 10 or 11 ? '.' : y >= 11 && y < 70 && x >= 9 && x <= 12 ? '?' : null);
        var s = ColumnPlanner.Next(dark, Spec(light: false), Feet);
        Assert.Equal(ColumnStop.Dark, s.Stop);
    }

    [Fact]
    public void ProtectedOrHardTiles_Stop()
    {
        Assert.Equal(ColumnStop.Protected, ColumnPlanner.Next(Rock((x, y) => x == 11 && y == 10 ? 'P' : null), Spec(), Feet).Stop);
        Assert.Equal(ColumnStop.TooHard, ColumnPlanner.Next(Rock((x, y) => x == 11 && y == 10 ? 'X' : null), Spec(), Feet).Stop);
    }

    [Fact]
    public void DropIntoWater_Stops()
    {
        var g = Rock((x, y) => y >= 11 && y <= 30 && x >= 2 && x <= 25 ? (y >= 27 ? '~' : '.') : null);
        var s = ColumnPlanner.Next(g, Spec(), Feet);
        Assert.Equal(ColumnStop.Liquid, s.Stop);
        Assert.Contains("drop into", s.Detail);
    }
}
