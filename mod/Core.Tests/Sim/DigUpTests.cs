using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// explore up's digging legs (<see cref="ExploreTargets.DigUp"/>): walks to a spot straight above that may dig to a goal
/// in rock (<see cref="PathOptions.DigToGoal"/>), legs in a row, in <see cref="MiniPhysics"/> with move_to's loop.
/// Seen in game: deep in a cavern, explore up failed "digging upward isn't supported" and nothing climbed back.
/// </summary>
public class DigUpTests(ITestOutputHelper output)
{
    /// <summary>A pocket in solid stone, 40 rows of rock above, open sky at the top.</summary>
    private static string[] Rows()
    {
        var rows = new List<string>();
        for (int i = 0; i < 4; i++) rows.Add(new string('.', 30));
        for (int i = 0; i < 40; i++) rows.Add(new string('#', 30));
        rows.Add("############......############");
        rows.Add("############......############");
        rows.Add("############......############");
        for (int i = 0; i < 3; i++) rows.Add(new string('#', 30));
        return rows.ToArray();
    }

    private static MovementProfile Profile() =>
        JumpModel.Apply(new MovementProfile(PickPower: 65, BuildItemCount: 200, BuildPlatformCount: 50), PlayerPhysics.Vanilla);

    [Fact]
    public void Goal_IsStraightAbove_AtMostAChunk()
    {
        Assert.Equal(new TilePoint(10, 85), ExploreTargets.DigUp(new TilePoint(10, 100), 100));
        Assert.Equal(new TilePoint(10, 96), ExploreTargets.DigUp(new TilePoint(10, 100), 4));
        Assert.Equal(new TilePoint(10, 99), ExploreTargets.DigUp(new TilePoint(10, 100), 0));
    }

    /// <summary>Rock above in view (or unseen: the pocket is all the player knows), the legs dig up to the open sky.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Legs_DigUpOutOfAPocket(bool fog)
    {
        var rows = Rows();
        var g = ArrayTileGrid.Parse(rows).Grid;
        FogGrid? view = null;
        if (fog)
        {
            var known = new bool[g.Width, g.Height];
            for (int y = 43; y < g.Height; y++)
                for (int x = 0; x < g.Width; x++) known[x, y] = true;
            view = new FogGrid(g, known, radius: 3);
        }
        var start = new TilePoint(14, 46);
        var sim = new MiniPhysics(g, start) { PickPower = 65, Platforms = 50, Blocks = 150 };
        int legs = 0;
        while (sim.StandingTile.Y > 3 && legs < 6)
        {
            var here = sim.StandingTile;
            var goal = ExploreTargets.DigUp(here, here.Y - 3);
            var move = new MoveToSim(g, sim, goal, Profile(), new PathOptions(DigToGoal: true), log: output.WriteLine, fog: view);
            var outcome = move.Run(sim.Ticks + 20000);
            output.WriteLine($"leg {++legs} {here} -> {goal}: {outcome} {move.Reason} at {sim.StandingTile}, {sim.Ticks} ticks");
            Assert.Equal(MoveOutcome.Arrived, outcome);
            Assert.Null(sim.Hurt);
            Assert.True(sim.StandingTile.Y <= here.Y - 10, $"leg climbed only to {sim.StandingTile}");
        }
        Assert.True(sim.StandingTile.Y <= 4, $"still at {sim.StandingTile}");
    }
}
