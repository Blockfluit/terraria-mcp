using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>Floating drops (Lunar Fragments over a dead pillar): <see cref="AirFetch"/> flies the player (Harpy Wings) into
/// vanilla's grab range (42 px around the hitbox) of items 5-25 tiles over a flat floor.</summary>
public class AirFetchSimTests(ITestOutputHelper output)
{
    private static readonly FlightStats Harpy = new(130, 0, 6.75f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);
    private const int Ground = 50, Grab = 42;

    private static (ArrayTileGrid, MiniPhysics) Scene()
    {
        var (g, m) = new GridBuilder(120, 60).Fill(0, Ground, 119, 59, '#').Put(20, Ground - 1, 'S').Parse();
        return (g, new MiniPhysics(g, m['S']) { Flight = Harpy, WingLeft = Harpy.WingTicks });
    }

    private static bool InGrab(MiniPhysics s, float cx, float cy) =>
        GrabMath.InGrabRange((int)s.X, (int)s.Y, PlayerPhysics.HitboxWidthPx, PlayerPhysics.HitboxHeightPx, Grab,
            (int)cx - 8, (int)cy - 8, 16, 16);

    private static int Fly(MiniPhysics s, AirFetch f, float cx, float cy, int max = 1200)
    {
        for (int t = 0; t < max; t++)
        {
            if (InGrab(s, cx, cy)) return t;
            var (dir, hold) = f.Tick(s.Kinematics, cx, cy, new FlightNow(s.WingLeft, 0, false));
            s.Step(new ControlIntent(dir < 0, dir > 0, hold, false, false, null));
        }
        return -1;
    }

    [Theory]
    [InlineData(7, 0)]
    [InlineData(25, 0)]
    [InlineData(25, 15)]
    [InlineData(12, -12)]
    public void ReachesAFloatingItem(int up, int across)
    {
        var (_, s) = Scene();
        float cx = (21 + across) * 16f, cy = (Ground - up) * 16f + 8f;
        int t = Fly(s, new AirFetch(), cx, cy);
        output.WriteLine($"{up} up, {across} across: {t} ticks");
        Assert.InRange(t, 0, 240);
    }

    /// <summary>A sweep of several items in one flight, then wings run out: it glides down, refills and flies on.</summary>
    [Fact]
    public void Sweep_RefillsOnTheFloor()
    {
        var (_, s) = Scene();
        var f = new AirFetch();
        var items = new[] { (10, 22), (30, 8), (5, 25), (40, 20), (25, 24), (12, 6) };
        int total = 0;
        foreach (var (x, up) in items)
        {
            int t = Fly(s, f, (x + 1) * 16f, (Ground - up) * 16f + 8f);
            Assert.True(t >= 0, $"item at ({x},{up}) not reached");
            total += t;
        }
        output.WriteLine($"{items.Length} items: {total} ticks, flight ticks {s.FlightTicks}");
        Assert.True(s.FlightTicks > Harpy.WingTicks, "the sweep outlasts one flight: it refilled");
    }

    [Fact]
    public void Floating_NeedsNoFloorWithinFiveRows()
    {
        var g = new GridBuilder(10, 30).Fill(0, 20, 9, 29, '#').Fill(0, 12, 3, 12, '=').Parse().Grid;
        Assert.True(AirFetch.Floating(g, 5, 10));
        Assert.False(AirFetch.Floating(g, 5, 16));
        Assert.False(AirFetch.Floating(g, 2, 8)); // a platform 4 rows under
    }
}
