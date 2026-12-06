using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Real play after the corner fix, surface east of town (hills, trees, overhangs): "move_to: 17 wall/ceiling bumps in
/// flight". A surface course with the real kit (Harpy Wings, Hermes Boots), walked there and back: counts airborne
/// wall/ceiling bumps by kind and follower air mode (<see cref="MoveToSim.BumpKindsAll"/>). Mirrors engine
/// 276-fly-hills.
/// </summary>
public class FlyHillsTests(ITestOutputHelper output)
{
    private static readonly FlightStats Kit = new(130, 0, 6.25f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);

    /// <summary>(x1, y1, x2, y2) solid boxes relative to the course floor (row 0 = the ground's top row, y up negative).</summary>
    internal static readonly (int X1, int Y1, int X2, int Y2)[] Course =
    {
        (-5, 0, 120, 9),      // ground
        (18, -3, 26, -1),     // step up 3
        (27, -5, 36, -1),     // up 2 more
        (37, -2, 44, -1),     // down to 2
        (52, -10, 64, -1),    // a wall 10 high ...
        (48, -10, 51, -9),    // ... whose top 2 rows overhang 4 toward the start
        (65, -4, 70, -1),     // down to 4
        (74, -8, 84, -7),     // a low slab over the valley (a canopy)
        (88, -6, 100, -1),    // a hill 6 high
        (94, -13, 96, -12),   // a block over the hill (one row lower, 3 rows over the hilltop, a hop bonks: a jump rises 2 rows at least)
    };

    /// <summary>Shaped blocks on the course (hill edges are slopes in the wild, a few half blocks).</summary>
    internal static readonly (int X, int Y, char G)[] Shapes = { (18, -3, '/'), (27, -5, '/'), (36, -5, '\\'), (44, -2, '\\'), (64, -10, '\\'), (70, -4, '\\'), (88, -6, '/'), (100, -6, '\\'), (31, -6, '_'), (58, -11, '_') };

    internal static ArrayTileGrid Grid()
    {
        const int ox = 10, oy = 40;
        var b = new GridBuilder(140, 55);
        foreach (var (x1, y1, x2, y2) in Course) b.Fill(x1 + ox, y1 + oy, x2 + ox, y2 + oy, '#');
        foreach (var (x, y, c) in Shapes) b.Put(x + ox, y + oy, c);
        return b.Parse().Grid;
    }

    [Theory]
    [InlineData(2, 110)]
    [InlineData(110, 2)]
    [InlineData(10, 58)]
    [InlineData(58, 10)]
    [InlineData(40, 92)]
    [InlineData(92, 40)]
    public void Course_NoBumps(int from, int to)
    {
        var g = Grid();
        TilePoint Stand(int x)
        {
            int y = 0;
            while (!g.Get(x + 10, y + 1).BlocksBody && !g.Get(x + 11, y + 1).BlocksBody) y++;
            return new TilePoint(x + 10, y);
        }
        var phys = PlayerPhysics.Vanilla with { Flight = Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 0, BuildPlatformCount: 0), phys);
        var sim = new MiniPhysics(g, Stand(from)) { PickPower = 100, Flight = Kit };
        var run = new MoveToSim(g, sim, Stand(to), profile, new PathOptions(), log: output.WriteLine) { LogTicks = Environment.GetEnvironmentVariable("HILLS_LOG") != null };
        var o = run.Run(4000);
        output.WriteLine($"{o} {sim.Ticks} ticks, air {run.AirTicks}, bumps {run.AirBumps}, touches {run.AirTouches}/{run.AirTouchTicks}t, flips {run.AirFlips}, overshoots {run.Overshoots}, replans {run.Replans}");
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.Equal(0, run.AirBumps);
    }
}
