using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in play (instance 0, fixture jungle_lake_real, round 3): explore_caves dropped the bot, with no blocks, platforms
/// or rope, into the jungle lake; every walk out failed ("out of platforms … routes under water longer than breath")
/// and surfacing looped for minutes. With a pickaxe the way out is a staircase dug into the bank from the shelf at the
/// left shore (feet in the surface row, head dry): the bank tiles touching the water were never diggable before.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class JungleLakePickOnlyTests(ITestOutputHelper output)
{
    private static MovementProfile Profile(int pick) =>
        JumpModel.Apply(new MovementProfile(PickPower: pick, MaxSubmergedSteps: BreathMath.MaxSteps), PlayerPhysics.Vanilla);

    [Theory]
    [InlineData(25, 18)] // falling in
    [InlineData(25, 24)] // sunk onto the middle rock, where the engine leaves it
    [InlineData(28, 23)] // the right rock (the real bot's spot)
    [InlineData(12, 20)] // the shelf
    [InlineData(13, 27)] // the bottom left of the deep part, where the engine run sank
    public void PickaxeOnly_DigsAStaircaseOutOfTheLake(int x, int y)
    {
        var g = RealTerrainFuzzTests.Grid("jungle_lake_real");
        var r = Pathfinder.FindPath(g, new TilePoint(x, y), new TilePoint(13, 7), Profile(65), new PathOptions(true, true, GoalTolerance: 1));
        output.WriteLine($"{r.Success} {r.FailureReason} {string.Join(" ", r.Steps.Take(24).Select(s => $"{s.Kind}({s.Pos.X},{s.Pos.Y})"))}");
        Assert.True(r.Success, r.FailureReason);
    }

    /// <summary>A partial (best-effort) route never ends in a pool a non-swimmer can't leave: dropped in, the closest
    /// spot to the goal was a shelf with the feet in the water (how explore_caves' fallback leg dropped the bot in).</summary>
    [Fact]
    public void BestEffort_DoesNotEndInATrapPool()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "XXXXXXXXXXXXXXXXXXXXXXXX",
            "X..............X.......X",
            "X..............X.......X",
            "X..............X.......X",
            "XS.............X......GX",
            "X##............X.....XXX",
            "X##~~~~~~~~~~~~X.....XXX",
            "X##~~~~~~~~~~~~X.....XXX",
            "X##~~~~~~~~~~XXXXXXXXXXX",
            "X##~~~~~~~~~~XXXXXXXXXXX",
            "X##~~~~~~~~~~XXXXXXXXXXX",
            "X##~~~~~~~~~~XXXXXXXXXXX",
            "XXXXXXXXXXXXXXXXXXXXXXXX");
        var r = Pathfinder.FindPath(g, m['S'], m['G'], Profile(0), new PathOptions(false, false, BestEffort: true));
        output.WriteLine($"{r.Success} {r.ResolvedGoal} {string.Join(" ", r.Steps.Select(s => $"{s.Kind}({s.Pos.X},{s.Pos.Y})"))}");
        Assert.All(r.Steps, s => Assert.True(s.Pos.Y <= 5, $"{s.Kind} {s.Pos} goes into the pool"));
    }
}
