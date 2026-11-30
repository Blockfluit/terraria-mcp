using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class ShaftFallTests
{
    // Rock 20 wide x 220 tall; surface row 5; a 2-wide column at x 8/9 from row 5 down to the floor at row 200
    // (feet row 199); a rope in column 8 over rows 186..199; optionally a cave 100..140 crossing it with its own rope.
    private static ITileGrid Shaft(bool bottomRope = true, bool caveRope = false, Func<int, int, char?>? edit = null)
    {
        var rows = new List<string>();
        for (int y = 0; y < 220; y++)
        {
            var row = new char[20];
            for (int x = 0; x < 20; x++)
            {
                char c = y < 5 ? '.' : (x is 8 or 9) && y < 200 ? '.' : y >= 100 && y <= 140 && x >= 2 && x <= 17 ? '.' : '#';
                if (bottomRope && x == 8 && y >= 186 && y <= 199) c = '!';
                if (caveRope && x == 8 && y >= 97 && y <= 140) c = '!';
                if (edit?.Invoke(x, y) is { } e) c = e;
                row[x] = c;
            }
            rows.Add(new string(row));
        }
        return ArrayTileGrid.Parse(rows.ToArray()).Grid;
    }

    [Fact]
    public void FromTheTop_FallsAndCatchesTheBottomRope()
    {
        var plan = ShaftFall.Pick(Shaft(), new TilePoint(8, 4), new TilePoint(8, 199), 20);
        Assert.NotNull(plan);
        Assert.Equal((8, 8, 186, 199, 199), (plan!.Col, plan.RopeCol, plan.RopeTop, plan.RopeBottom, plan.LandFeet));
    }

    [Fact]
    public void BesideTheMouth_WalksIn()
    {
        var plan = ShaftFall.Pick(Shaft(), new TilePoint(6, 4), new TilePoint(8, 199), 20);
        Assert.Equal(8, plan!.Col);
    }

    [Fact]
    public void ACaveRopeHigherUp_IsFallenPast()
    {
        var plan = ShaftFall.Pick(Shaft(caveRope: true), new TilePoint(8, 4), new TilePoint(8, 199), 20);
        Assert.Equal(186, plan!.RopeTop);
    }

    [Fact]
    public void NoRopeNoWater_NoFall_ButWaterAtTheBottomIsALanding()
    {
        Assert.Null(ShaftFall.Pick(Shaft(bottomRope: false), new TilePoint(8, 4), new TilePoint(8, 199), 20));
        var wet = ShaftFall.Pick(Shaft(bottomRope: false, edit: (x, y) => (x is 8 or 9) && y >= 196 && y < 200 ? '~' : null),
            new TilePoint(8, 4), new TilePoint(8, 199), 20);
        Assert.True(wet!.WaterLanding);
    }

    [Fact]
    public void WaterFallingDownTheColumn_IsNoLanding_TheRopeStillCatches()
    {
        // One row of water mid-column (drained from a pocket above, on its way down).
        var plan = ShaftFall.Pick(Shaft(edit: (x, y) => (x is 8 or 9) && y == 120 ? '~' : null), new TilePoint(8, 4), new TilePoint(8, 199), 20);
        Assert.False(plan!.WaterLanding);
        Assert.Equal(186, plan.RopeTop);
    }

    [Fact]
    public void UnseenCellsOrAPlatformOnTheWay_NoFall()
    {
        Assert.Null(ShaftFall.Pick(Shaft(edit: (x, y) => x == 9 && y == 50 ? '?' : null), new TilePoint(8, 4), new TilePoint(8, 199), 20));
        // A platform on the way is dropped through (Down held a few rows above it).
        var plan = ShaftFall.Pick(Shaft(edit: (x, y) => x == 9 && y == 50 ? '=' : null), new TilePoint(8, 4), new TilePoint(8, 199), 20);
        Assert.Equal(new[] { 50 }, plan!.PlatformRows);
        var g = Shaft(edit: (x, y) => x == 9 && y == 50 ? '=' : null);
        Assert.True(ShaftFall.WantsDown(plan, new PlayerKinematics(8.1f, 48f, 0, 0.6f, false), g));
        Assert.False(ShaftFall.WantsDown(plan, new PlayerKinematics(8.1f, 40f, 0, 0.6f, false), g));
    }

    [Fact]
    public void ShortFallsAndGoalsAboveTheRope_AreThePlannersJob()
    {
        Assert.Null(ShaftFall.Pick(Shaft(), new TilePoint(8, 170), new TilePoint(8, 199), 20));
        Assert.Null(ShaftFall.Pick(Shaft(), new TilePoint(8, 4), new TilePoint(8, 120), 20));
    }

    [Fact]
    public void Steer_BrakesDriftAndHoldsStill()
    {
        Assert.Equal((true, false), ShaftFall.Steer(new PlayerKinematics(8.1f, 50, 0.2f, 0.6f, false), 8.1f)); // drifting right: brake
        Assert.Equal((false, true), ShaftFall.Steer(new PlayerKinematics(6f, 50, 0f, 0.6f, false), 8.1f));
        Assert.Equal((false, false), ShaftFall.Steer(new PlayerKinematics(8.1f, 50, 0f, 0.6f, false), 8.1f));
    }

    [Fact]
    public void OpenColumn_IsFoundWithOrWithoutACatch_AndNotInPlainRock()
    {
        // No rope at the bottom: no fall plan, but the column is known (walks never build inside it).
        var bare = Shaft(bottomRope: false);
        Assert.Null(ShaftFall.Pick(bare, new TilePoint(8, 4), new TilePoint(8, 199), 20));
        var col = ShaftFall.OpenColumn(bare, new TilePoint(6, 4));
        Assert.NotNull(col);
        Assert.Equal((8, 9), (col!.Value.X0, col.Value.X1));
        Assert.True(col.Value.Contains(8, 150) && col.Value.Contains(9, 199) && !col.Value.Contains(10, 150));
        // Platforms left in it don't hide it.
        var stairs = Shaft(bottomRope: false, edit: (x, y) => (x is 8 or 9) && y is > 5 and < 200 && y % 4 == 0 ? '=' : null);
        Assert.NotNull(ShaftFall.OpenColumn(stairs, new TilePoint(8, 4)));
        // Standing on plain ground: nothing.
        Assert.Null(ShaftFall.OpenColumn(Shaft(), new TilePoint(14, 4)));
    }
}
