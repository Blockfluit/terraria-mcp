using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// User feedback: "explore digs underneath trees and cacti while it could simply jump across". The planner only crossed
/// a jump to the same height one tile above the feet, so anything taller than that (a cactus, a 2-4 tall bump) was
/// passed by digging under/through it or by a platform pillar beside it. Now such a jump rises to the lowest level that
/// clears the obstacle (one more row over a hazard) and comes down on the far side.
/// </summary>
public class JumpOverTests(ITestOutputHelper output)
{
    private static MovementProfile Real(int pick = 35, int builds = 50) =>
        JumpModel.Apply(new MovementProfile(PickPower: pick, BuildItemCount: builds), PlayerPhysics.Vanilla);

    private static PathResult Plan(char obstacle, int height, int width = 1)
    {
        var (g, m) = new GridBuilder(30, 14).Fill(0, 12, 29, 13, '#').Fill(14, 12 - height, 13 + width, 11, obstacle)
            .Put(3, 11, 'S').Put(25, 11, 'G').Parse();
        return Pathfinder.FindPath(g, m['S'], m['G'], Real(), new PathOptions());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Cactus_IsJumpedOver_NotDugUnderOrPillared(int height)
    {
        var r = Plan('^', height);
        Assert.True(r.Success, r.FailureReason);
        Assert.DoesNotContain(r.Steps, s => s.Kind is MoveKind.Dig or MoveKind.BuildPlatform or MoveKind.BuildDown);
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(4, 2)]
    public void Bump_IsJumpedOver_NotDug(int height, int width)
    {
        var r = Plan('#', height, width);
        Assert.True(r.Success, r.FailureReason);
        Assert.DoesNotContain(r.Steps, s => s.Kind is MoveKind.Dig or MoveKind.BuildPlatform);
    }

    [Fact]
    public void OverACactus_TheFollowerTakesOffStandingAndSteersAtOnce()
    {
        var (g, m) = new GridBuilder(30, 14).Fill(0, 12, 29, 13, '#').Fill(14, 8, 14, 11, '^')
            .Put(3, 11, 'S').Put(25, 11, 'G').Parse();
        var r = Pathfinder.FindPath(g, m['S'], m['G'], Real(), new PathOptions(AllowDig: false, AllowBuild: false));
        output.WriteLine(string.Join(" ", r.Steps.Select(s => $"{s.Kind}({s.Pos.X},{s.Pos.Y})")));
        Assert.True(r.Success, r.FailureReason);
        var jump = Assert.Single(r.Steps, s => s.Kind == MoveKind.Jump);
        int launchFrom = r.Steps[r.Steps.ToList().IndexOf(jump) - 1].Pos.X;
        Assert.Equal(PathFollower.ArcTakeoff, PathFollower.ShaftLaunch(g, new TilePoint(launchFrom, 11), jump.Pos, 1));
    }
}
