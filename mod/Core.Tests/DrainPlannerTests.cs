using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class DrainPlannerTests
{
    // Rock 40 x 60; a shaft at x 20/21 down to row 9; a water pocket x 15..21, rows 11..13 (in and beside the column);
    // a cave x 2..14, rows 20..30 below-left.
    private static ArrayTileGrid Field(Func<int, int, char?>? edit = null)
    {
        var rows = new List<string>();
        for (int y = 0; y < 60; y++)
        {
            var row = new char[40];
            for (int x = 0; x < 40; x++)
            {
                char c = (x is 20 or 21) && y <= 9 ? '.'
                    : x >= 15 && x <= 21 && y >= 11 && y <= 13 ? '~'
                    : x >= 2 && x <= 14 && y >= 20 && y <= 30 ? '.'
                    : '#';
                if (edit?.Invoke(x, y) is { } e) c = e;
                row[x] = c;
            }
            rows.Add(new string(row));
        }
        return ArrayTileGrid.Parse(rows.ToArray()).Grid;
    }

    [Fact]
    public void Measure_CountsThePocket()
    {
        var b = LiquidBody.Measure(Field(), new TilePoint(20, 11))!;
        Assert.Equal(21, b.Tiles);
        Assert.Equal((11, 13, 15, 21), (b.Top, b.Bottom, b.MinX, b.MaxX));
        Assert.False(b.OpenEdge);
    }

    [Fact]
    public void Channel_RunsDownAndAwayFromTheShaft_IntoTheCave()
    {
        var g = Field();
        var b = LiquidBody.Measure(g, new TilePoint(20, 11))!;
        var plan = DrainPlanner.Channel(g, b, DrainPlanner.KeepColumnDry(20, 2), 100, out var why);
        Assert.NotNull(plan);
        Assert.All(plan!.Path, p => Assert.False(p.X >= 19 && p.X <= 22, $"{p} beside the shaft"));
        Assert.True(plan.Into.Y > 13);
        Assert.InRange(plan.Into.X, 2, 14);
        Assert.True(plan.Capacity >= b.Tiles);
        // Dig order: the cell touching the pocket last.
        var last = plan.Dig[^1];
        Assert.Contains(b.Cells, c => Math.Abs(c.X - last.X) + Math.Abs(c.Y - last.Y) == 1);
        // Never up.
        for (int i = 1; i < plan.Path.Count; i++) Assert.True(plan.Path[i].Y >= plan.Path[i - 1].Y);
    }

    [Fact]
    public void Channel_DigsThroughUnseenRock()
    {
        // Dark rock between the pocket and the cave (only the pocket, the cave and the shaft are seen).
        var g = Field((x, y) => y >= 14 && y <= 19 ? '?' : null);
        var b = LiquidBody.Measure(g, new TilePoint(20, 11))!;
        var plan = DrainPlanner.Channel(g, b, DrainPlanner.KeepColumnDry(20, 2), 100, out _);
        Assert.NotNull(plan);
        Assert.Contains(plan!.Dig, p => p.Y >= 14 && p.Y <= 19);
    }

    [Fact]
    public void Channel_RefusesASpaceThatReachesTheShaft()
    {
        // The only cave below connects to the shaft's column.
        var g = Field((x, y) => x >= 2 && x <= 14 && y >= 20 && y <= 30 ? '#' : x >= 10 && x <= 30 && y >= 40 && y <= 45 ? '.' : null);
        var b = LiquidBody.Measure(g, new TilePoint(20, 11))!;
        Assert.Null(DrainPlanner.Channel(g, b, DrainPlanner.KeepColumnDry(20, 2), 100, out var why));
        Assert.Contains("keep dry", why);
    }

    [Fact]
    public void Channel_RefusesASmallSpace_AndLava()
    {
        var small = Field((x, y) => x >= 2 && x <= 14 && y >= 20 && y <= 30 ? (x <= 4 && y <= 21 ? '.' : '#') : null);
        var b = LiquidBody.Measure(small, new TilePoint(20, 11))!;
        Assert.Null(DrainPlanner.Channel(small, b, DrainPlanner.KeepColumnDry(20, 2), 100, out var why));
        var lava = Field((x, y) => x >= 15 && x <= 21 && y >= 11 && y <= 13 ? 'L' : null);
        var lb = LiquidBody.Measure(lava, new TilePoint(20, 11))!;
        Assert.Null(DrainPlanner.Channel(lava, lb, DrainPlanner.KeepColumnDry(20, 2), 100, out var lwhy));
        Assert.Contains("bucket", lwhy);
    }
}
