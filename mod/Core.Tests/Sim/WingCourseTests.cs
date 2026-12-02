using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// User: "The bot is using the wings very inefficiently. It basically jumps forward and flies up, instead of flying
/// forwards or trying to keep a height." A walk over pits, a wide gap, a wall and a cliff with the real kit (Harpy Wings,
/// Hermes Boots): every winged jump climbs only to its crossing level and holds it (no airborne stretch more than a plain
/// jump above both ends), and the planner flies over what it used to pillar or bridge with platforms.
/// Measured (sim, 2026-12-02): before 1397 ticks, 50 platforms, 2 overshoots, 2 replans; after 896 ticks, no platforms, none.
/// </summary>
public class WingCourseTests(ITestOutputHelper output)
{
    private static readonly FlightStats Kit = new(130, 0, 6.25f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);

    internal static (ArrayTileGrid, TilePoint, TilePoint) Course()
    {
        const int ground = 40;
        var b = new GridBuilder(200, 60).Fill(0, ground, 199, 59, '#');
        b.Fill(20, ground, 34, 57, '.');          // a pit 15 wide, 18 deep
        b.Fill(50, ground - 12, 60, ground - 1, '#'); // a wall 12 high, 11 wide
        b.Fill(80, ground, 104, 57, '.');         // a gap 25 wide
        b.Fill(125, ground - 10, 199, ground - 1, '#'); // a cliff 10 up
        b.Fill(150, ground - 10, 160, 57, '.');   // a pit in the plateau, 11 wide
        b.Put(5, ground - 1, 'S').Put(185, ground - 11, 'G');
        var (g, m) = b.Parse();
        return (g, m['S'], m['G']);
    }

    [Fact]
    public void FliesTheCourse_KeepingHeight()
    {
        var (g, start, goal) = Course();
        var phys = PlayerPhysics.Vanilla with { Flight = Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 200, BuildPlatformCount: 60), phys);
        var sim = new MiniPhysics(g, start) { Platforms = 60, Blocks = 200, PickPower = 100, Flight = Kit };
        var run = new MoveToSim(g, sim, goal, profile, new PathOptions());
        var o = run.Run(6000);
        output.WriteLine($"{o} {sim.Ticks} ticks, platforms {60 - sim.Platforms}, blocks {200 - sim.Blocks}, flight ticks {sim.FlightTicks}, overshoots {run.Overshoots}, replans {run.Replans} {run.Reason}");
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.Null(sim.Hurt);
        Assert.Equal(0, run.Overshoots);
        Assert.Equal(60, sim.Platforms);
        Assert.Equal(200, sim.Blocks);
    }
}
