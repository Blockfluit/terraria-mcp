using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Long trips and known rope shafts (<see cref="RopeShaftScan"/>). Seen in play: move_to from town to the
/// bottom of a known roped shaft 780 rows down took ~10 min through a messy older shaft (straight-line partial targets
/// in each planning window), "stuck at Fall", platforms used up.</summary>
public class RopeShaftScanTests
{
    /// <summary>Ground from row 6; shaft B (no rope) at x 100, shaft A (roped from row 3) at x 300, both down to row 200,
    /// joined by a tunnel along rows 197..200.</summary>
    private static ArrayTileGrid TwoShafts(bool rope = true, int ropeCol = 300)
    {
        var b = new GridBuilder(420, 215).Fill(0, 6, 419, 214, '#')
            .Fill(100, 6, 101, 200, '.').Fill(ropeCol, 6, ropeCol + 1, 200, '.').Fill(100, 197, Math.Max(301, ropeCol + 1), 200, '.');
        if (rope) b.Fill(ropeCol, 3, ropeCol, 200, '!');
        return b.Parse().Grid;
    }

    private static RopeShaftScan Run(ITileGrid g, TilePoint here, TilePoint goal)
    {
        var scan = new RopeShaftScan(here, goal, FallBreak.SafeFallRows(0));
        for (int i = 0; i < 10000 && !scan.Step(g, double.PositiveInfinity); i++) { }
        Assert.True(scan.Done);
        return scan;
    }

    [Fact]
    public void FarGoalAtTheRopedShaftsBottom_WalksToItsTop()
    {
        var g = TwoShafts();
        var scan = Run(g, new TilePoint(10, 5), new TilePoint(300, 200));
        Assert.Equal(1, scan.RopesFound);
        var best = Assert.IsType<RopeWaypoint>(scan.Best);
        Assert.Equal(5, best.Stand.Y);
        Assert.InRange(best.Stand.X, 298, 301);
        Assert.Equal(300, best.Ride.Col);
        Assert.InRange(best.Ride.Exit.Y, 195, 200);
        // From that stand the express rides it (MoveToTask.TryExpress).
        Assert.NotNull(RopeExpress.Pick(g, best.Stand, new TilePoint(300, 200), FallBreak.SafeFallRows(0)));
    }

    [Fact]
    public void BackUp_FromTheTunnel_WalksToTheRopesBottom()
    {
        var g = TwoShafts();
        var scan = Run(g, new TilePoint(150, 200), new TilePoint(280, 5));
        var best = Assert.IsType<RopeWaypoint>(scan.Best);
        Assert.InRange(best.Stand.Y, 197, 200);
        Assert.True(best.Ride.Exit.Y < 20);
    }

    /// <summary>A rope that ends nowhere near the goal (it rides past it to the surface) and takes a detour: not taken.</summary>
    [Fact]
    public void RopeTheWrongWay_NotWorthTheDetour()
    {
        var scan = Run(TwoShafts(ropeCol: 190), new TilePoint(150, 200), new TilePoint(110, 100));
        Assert.Equal(1, scan.RopesFound);
        Assert.Null(scan.Best);
    }

    [Fact]
    public void NoRope_NoWaypoint()
    {
        Assert.Null(Run(TwoShafts(rope: false), new TilePoint(10, 5), new TilePoint(300, 200)).Best);
    }

    /// <summary>A rope on the way is taken from either side; one beyond both ends of the trip (more than
    /// <see cref="RopeShaftScan.SideMargin"/> past them) isn't even looked at.</summary>
    [Fact]
    public void RopeOnTheWay_Taken_FarOff_NotLookedAt()
    {
        var g = TwoShafts(ropeCol: 140);
        Assert.NotNull(Run(g, new TilePoint(10, 5), new TilePoint(140, 200)).Best);
        var scan = Run(g, new TilePoint(400, 5), new TilePoint(100, 200));
        Assert.Equal(1, scan.RopesFound);
        Assert.NotNull(scan.Best); // on the way: 260 tiles to walk anyway
        scan = Run(g, new TilePoint(10, 5), new TilePoint(60, 200));
        Assert.Equal(0, scan.RopesFound);
        Assert.Null(scan.Best);
    }

    [Fact]
    public void UnseenRope_IsNotKnown()
    {
        var g = TwoShafts();
        for (int y = 0; y <= 200; y++) g.Set(300, y, new TileInfo(TileKind.Unknown));
        Assert.Null(Run(g, new TilePoint(10, 5), new TilePoint(300, 200)).Best);
    }

    [Fact]
    public void NearOrLevelGoals_AreNotScannedFor()
    {
        Assert.False(RopeShaftScan.Wanted(new TilePoint(10, 5), new TilePoint(300, 50)));   // not far up or down
        Assert.True(RopeShaftScan.Wanted(new TilePoint(10, 5), new TilePoint(300, 200)));
    }

    /// <summary>Time-boxed: with a tiny budget it takes many calls, each reading a bounded number of tiles.</summary>
    [Fact]
    public void Step_IsIncremental()
    {
        var g = TwoShafts();
        var scan = new RopeShaftScan(new TilePoint(10, 5), new TilePoint(300, 200), FallBreak.SafeFallRows(0));
        int calls = 0;
        while (!scan.Step(g, maxMs: 0) && calls < 100000) calls++;
        Assert.True(calls > 10);
        Assert.NotNull(scan.Best);
    }

    /// <summary>Instance 0: at (or below) the exit of a ride, far from the goal still, the scan picked the same ride again
    /// (the walk back up to its stand fitted the detour allowance) nine times in eleven minutes. A ride must end much
    /// closer to the goal than the player is now.</summary>
    [Fact]
    public void AtTheRidesExit_NotChosenAgain()
    {
        // Shaft A roped from row 3 to 100 only; the goal 500 rows below its end (in a cave).
        var g = new GridBuilder(420, 640).Fill(0, 6, 419, 639, '#').Fill(300, 6, 301, 103, '.').Fill(290, 101, 320, 103, '.')
            .Fill(300, 3, 300, 100, '!').Fill(300, 600, 330, 603, '.').Parse().Grid;
        var goal = new TilePoint(320, 603);
        var top = Run(g, new TilePoint(296, 5), goal);
        var best = Assert.IsType<RopeWaypoint>(top.Best);
        Assert.InRange(best.Ride.Exit.Y, 100, 103);
        Assert.Null(Run(g, best.Ride.Exit, goal).Best);
        Assert.Null(Run(g, new TilePoint(312, 103), goal).Best);
    }

    [Fact]
    public void SkippedRides_NotChosen()
    {
        var g = TwoShafts();
        var scan = new RopeShaftScan(new TilePoint(10, 5), new TilePoint(300, 200), FallBreak.SafeFallRows(0)) { Skip = (col, _) => col == 300 };
        for (int i = 0; i < 10000 && !scan.Step(g, double.PositiveInfinity); i++) { }
        Assert.Null(scan.Best);
    }

    [Fact]
    public void RideMemory_ForgetsAfterTenMinutes()
    {
        var m = new RopeRideMemory();
        m.Failed(4137, new TilePoint(4136, 1668), 1000);
        Assert.True(m.RecentlyFailed(4137, new TilePoint(4136, 1668), 2000));
        Assert.True(m.RecentlyFailed(4137, new TilePoint(4137, 1667), 2000)); // a tile aside: the same ride
        Assert.False(m.RecentlyFailed(4140, new TilePoint(4136, 1668), 2000));
        Assert.False(m.RecentlyFailed(4137, new TilePoint(4136, 1668), 1000 + RopeRideMemory.ForgetAfterTicks + 1));
    }
}
