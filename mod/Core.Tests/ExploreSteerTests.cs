using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>explore_caves' direction / bias / bounds (<see cref="ExploreSteer"/>) in the frontier, tunnel and
/// relocation scoring.</summary>
public class ExploreSteerTests
{
    private const int Power = 35;

    // A corridor open to the unknown at both ends; the player is nearer the left end.
    private static readonly string[] TwoWays =
    {
        "##############################",
        "?............................?",
        "?............................?",
        "?.......S....................?",
        "##############################",
    };

    private static (ArrayTileGrid G, TilePoint S) Parse(params string[] rows)
    {
        var (g, m) = ArrayTileGrid.Parse(rows);
        return (g, m['S']);
    }

    [Fact]
    public void WithoutSteeringTheNearerFrontierWins()
    {
        var (g, s) = Parse(TwoWays);
        Assert.Equal(1, CaveFrontier.Pick(g, s, s, 60)!.Stand.X);
        // A neutral steer changes nothing.
        Assert.Equal(1, CaveFrontier.Pick(g, s, s, 60, steer: new ExploreSteer())!.Stand.X);
    }

    [Fact]
    public void DirectionRightPrefersTheFartherFrontierAhead()
    {
        var (g, s) = Parse(TwoWays);
        var pick = CaveFrontier.Pick(g, s, s, 60, steer: new ExploreSteer(SteerDir.Right));
        Assert.Equal(27, pick!.Stand.X);
    }

    [Fact]
    public void DirectionLeftKeepsTheNearFrontierBehindItAhead()
    {
        var (g, s) = Parse(TwoWays);
        Assert.Equal(1, CaveFrontier.Pick(g, s, s, 60, steer: new ExploreSteer(SteerDir.Left))!.Stand.X);
    }

    [Fact]
    public void BiasZeroIsLikeNoDirection()
    {
        var (g, s) = Parse(TwoWays);
        Assert.Equal(1, CaveFrontier.Pick(g, s, s, 60, steer: new ExploreSteer(SteerDir.Right, 0))!.Stand.X);
    }

    [Fact]
    public void StandPenaltyCostsBehindAndEarnsALittleAhead()
    {
        var st = new ExploreSteer(SteerDir.Right, 1);
        var here = new TilePoint(50, 10);
        Assert.Equal(40, st.StandPenalty(here, new TilePoint(40, 10)));  // 10 behind x 4
        Assert.Equal(-10, st.StandPenalty(here, new TilePoint(60, 10))); // 10 ahead x 1
        Assert.Equal(0, st.StandPenalty(here, new TilePoint(50, 30)));   // straight down: neutral
        var up = new ExploreSteer(SteerDir.Up, 0.5);
        Assert.Equal(20, up.StandPenalty(here, new TilePoint(50, 20)));  // 10 lower = behind, 0.5 x 4
        Assert.Equal(0, new ExploreSteer().StandPenalty(here, new TilePoint(0, 0)));
    }

    [Fact]
    public void FrontiersFarBehindTheFrontAreSkipped()
    {
        var st = new ExploreSteer(SteerDir.Right, 0.7);
        st.Advance(new TilePoint(100, 10));
        st.Advance(new TilePoint(80, 10)); // the front never goes back
        Assert.Equal(100, st.Front);
        int maxBehind = st.MaxBehind(80); // (1 - 0.7) x 80 = 24
        Assert.Equal(24, maxBehind);
        Assert.False(st.SkipsFrontier(new TilePoint(100 - maxBehind, 10), 80));
        Assert.True(st.SkipsFrontier(new TilePoint(100 - maxBehind - 1, 10), 80));
        Assert.Equal(ExploreSteer.MinBehind, new ExploreSteer(SteerDir.Right, 1).MaxBehind(80));
    }

    [Fact]
    public void OnlyFrontiersBehindTheFrontInTheCorridorAreLeft_NothingToPick()
    {
        var (g, s) = Parse(TwoWays);
        var st = new ExploreSteer(SteerDir.Right, 1);
        st.Advance(new TilePoint(40, 3)); // the front is far right of this corridor
        Assert.Null(CaveFrontier.Pick(g, s, s, 60, steer: st));
    }

    [Fact]
    public void BoundsHideFrontiersAndStandsOutsideAndTheFloodStopsAtThem()
    {
        var (g, s) = Parse(TwoWays);
        var st = new ExploreSteer(bounds: new ExploreBounds(XMin: 4));
        var pick = CaveFrontier.Pick(g, s, s, 60, steer: st);
        Assert.Equal(27, pick!.Stand.X);
        var flood = CaveFrontier.Flood(g, s, s, 60, steer: st);
        Assert.All(flood.Keys, c => Assert.True(c.X >= 4));
        // Both ends outside: nothing left.
        Assert.Null(CaveFrontier.Pick(g, s, s, 60, steer: new ExploreSteer(bounds: new ExploreBounds(4, 25))));
    }

    [Fact]
    public void BoundsBodyMustFitInside()
    {
        var b = new ExploreBounds(XMin: 0, XMax: 10, YMin: 0, YMax: 10);
        Assert.True(b.ContainsBody(new TilePoint(9, 10)));
        Assert.False(b.ContainsBody(new TilePoint(10, 10))); // the body's right column is x 11
        Assert.False(b.ContainsBody(new TilePoint(5, 1)));   // the head row is y -1
        Assert.Equal(5, b.Room(new TilePoint(4, 5), TunnelDir.Right)); // body to x 5, room x 6..10
        Assert.Equal(4, b.Room(new TilePoint(4, 5), TunnelDir.Left));
        Assert.Equal(5, b.Room(new TilePoint(4, 5), TunnelDir.Down));
    }

    [Fact]
    public void RefuseStart_WhenTheBodySticksOutOfTheBounds()
    {
        var b = new ExploreBounds(XMin: 0, XMax: 10, YMin: 0, YMax: 10);
        Assert.Null(b.RefuseStart(new TilePoint(9, 10)));
        // Feet inside but head row above y_min: the old feet-only check let this start and the task found nothing.
        Assert.Contains("move_to inside", b.RefuseStart(new TilePoint(5, 1)));
        Assert.Contains("(40,5)", b.RefuseStart(new TilePoint(40, 5)));
    }

    /// <summary>The exhausted pocket of <see cref="CaveTunnelTests"/>: unknown beyond 4 tiles of rock all round.</summary>
    private static (ArrayTileGrid G, TilePoint S) Pocket()
    {
        const int w = 60, h = 60;
        var rows = new char[h][];
        for (int y = 0; y < h; y++)
        {
            rows[y] = new char[w];
            for (int x = 0; x < w; x++)
            {
                bool inPocket = x >= 25 && x <= 35 && y >= 10 && y <= 12;
                int dx = Math.Max(0, Math.Max(25 - x, x - 35)), dy = Math.Max(0, Math.Max(10 - y, y - 12));
                rows[y][x] = inPocket ? '.' : Math.Max(dx, dy) <= 4 ? '#' : '?';
            }
        }
        rows[12][30] = 'S';
        return Parse(rows.Select(r => new string(r)).ToArray());
    }

    [Fact]
    public void TunnelDefaultsDownAndADirectionTurnsIt()
    {
        var (g, s) = Pocket();
        Assert.Equal(TunnelDir.Down, CaveTunnel.Choose(g, s, s, 60, Power).Choice!.Dir);
        Assert.Equal(TunnelDir.Right, CaveTunnel.Choose(g, s, s, 60, Power, steer: new ExploreSteer(SteerDir.Right)).Choice!.Dir);
        Assert.Equal(TunnelDir.Left, CaveTunnel.Choose(g, s, s, 60, Power, steer: new ExploreSteer(SteerDir.Left)).Choice!.Dir);
        // Up: down is penalized, sideways isn't.
        Assert.NotEqual(TunnelDir.Down, CaveTunnel.Choose(g, s, s, 60, Power, steer: new ExploreSteer(SteerDir.Up)).Choice!.Dir);
    }

    [Fact]
    public void BiasOneRefusesTheOppositeTunnel()
    {
        var (g, s) = Pocket();
        var d = CaveTunnel.Choose(g, s, s, 60, Power, (dir, _) => dir != TunnelDir.Left, steer: new ExploreSteer(SteerDir.Right, 1));
        Assert.Null(d.Choice);
        Assert.Contains("not going left", d.Summary);
        // Below bias 1 the opposite way is only penalized: with nothing else left it is still taken.
        var soft = CaveTunnel.Choose(g, s, s, 60, Power, (dir, _) => dir != TunnelDir.Left, steer: new ExploreSteer(SteerDir.Right, 0.7));
        Assert.Equal(TunnelDir.Left, soft.Choice!.Dir);
    }

    [Fact]
    public void BoundsShortenOrRefuseTunnels()
    {
        var (g, s) = Pocket();
        // The floor is at y 13; bounds end at y 30: the shaft may run 30 - 12 = 18 tiles.
        var c = CaveTunnel.Choose(g, s, s, 60, Power, steer: new ExploreSteer(bounds: new ExploreBounds(YMax: 30))).Choice!;
        Assert.Equal(TunnelDir.Down, c.Dir);
        Assert.Equal(30 - c.Start.Y, c.Length);
        // Bounds right under the pocket floor: no shaft down; only sideways inside x 20..45.
        var side = CaveTunnel.Choose(g, s, s, 60, Power, steer: new ExploreSteer(bounds: new ExploreBounds(20, 45, 0, 14)));
        Assert.NotEqual(TunnelDir.Down, side.Choice?.Dir);
        Assert.Contains("bounds", side.Summary + string.Join(";", side.Refused.Select(r => r.Why)));
        Assert.True(side.Choice == null || side.Choice.Length <= 45 - side.Choice.Start.X);
        Assert.Equal(CaveTunnel.MaxTiles, CaveTunnel.Choose(g, s, s, 60, Power).Choice!.Length);
    }

    [Fact]
    public void RelocationFollowsTheDirectionAndStaysInsideTheBounds()
    {
        // Explored country all round except unknown far left and far right; left is nearer.
        const int w = 400, h = 80;
        var rows = new char[h][];
        for (int y = 0; y < h; y++)
        {
            rows[y] = new char[w];
            for (int x = 0; x < w; x++) rows[y][x] = x < 90 || x > 300 ? '?' : '#';
        }
        for (int x = 150; x <= 160; x++) for (int y = 38; y <= 40; y++) rows[y][x] = '.';
        rows[40][155] = 'S';
        var (g, s) = Parse(rows.Select(r => new string(r)).ToArray());

        Assert.Equal(TunnelDir.Left, CaveRelocate.Choose(g, s, Power).Choice!.Dir);
        Assert.Equal(TunnelDir.Right, CaveRelocate.Choose(g, s, Power, steer: new ExploreSteer(SteerDir.Right)).Choice!.Dir);
        var strict = CaveRelocate.Choose(g, s, Power, (d, _) => d == TunnelDir.Right, steer: new ExploreSteer(SteerDir.Right, 1));
        Assert.Null(strict.Choice);
        Assert.Contains("not going left", strict.Summary);
        // Bounds that stop before the unknown on the right: that way's region doesn't count; left is still inside x 40..
        var b = CaveRelocate.Choose(g, s, Power, steer: new ExploreSteer(SteerDir.Right, bounds: new ExploreBounds(XMin: 40, XMax: 290)));
        Assert.Equal(TunnelDir.Left, b.Choice!.Dir);
        Assert.True(s.X - b.Choice.Distance >= 40);
        // Bounds at x 70: the left region (x < 90) is too narrow inside them, and right ends at 290: nowhere to go.
        Assert.Null(CaveRelocate.Choose(g, s, Power, steer: new ExploreSteer(bounds: new ExploreBounds(XMin: 70, XMax: 290))).Choice);
    }

    [Fact]
    public void ATunnelBackPastTheFrontIsRefused()
    {
        var st = new ExploreSteer(SteerDir.Right, 0.7, radius: 80); // may go 24 back
        Assert.Null(st.TooFarBack(new TilePoint(100, 10), TunnelDir.Left, 40)); // no front yet
        st.Advance(new TilePoint(100, 10));
        Assert.Contains("would end 40 tiles back", st.TooFarBack(new TilePoint(100, 10), TunnelDir.Left, 40));
        Assert.Null(st.TooFarBack(new TilePoint(100, 10), TunnelDir.Left, 20));
        Assert.Null(st.TooFarBack(new TilePoint(100, 10), TunnelDir.Down, 40));
        Assert.Null(st.TooFarBack(new TilePoint(100, 10), TunnelDir.Right, 40));
        // A weak bias allows a longer way back.
        var weak = new ExploreSteer(SteerDir.Right, 0.3, radius: 80);
        weak.Advance(new TilePoint(100, 10));
        Assert.Null(weak.TooFarBack(new TilePoint(100, 10), TunnelDir.Left, 40));
    }

    [Theory]
    [InlineData("sideways", null, null, null, "direction must be")]
    [InlineData(null, 0.5, null, null, "bias needs a direction")]
    [InlineData("right", 1.5, null, null, "bias must be 0..1")]
    [InlineData(null, null, 10, 5, "x_min (10) is greater than x_max (5)")]
    public void BadParamsAreRefused(string? dir, double? bias, int? xMin, int? xMax, string error)
    {
        var (steer, err) = ExploreSteer.FromParams(dir, bias, xMin, xMax, null, null);
        Assert.Null(steer);
        Assert.Contains(error, err);
    }

    [Fact]
    public void ParamsDefaultBiasAndNeutralWhenOmitted()
    {
        var (none, _) = ExploreSteer.FromParams(null, null, null, null, null, null);
        Assert.True(none!.IsNone);
        var (right, _) = ExploreSteer.FromParams("Right", null, null, null, 5, null);
        Assert.Equal(SteerDir.Right, right!.Direction);
        Assert.Equal(ExploreSteer.DefaultBias, right.Bias);
        Assert.Equal(5, right.Bounds!.YMin);
    }
}
