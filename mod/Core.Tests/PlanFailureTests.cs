using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class PlanFailureTests
{
    [Theory]
    [InlineData("goal_not_standable: (3,4)", false, false, true)]
    [InlineData("goal_not_standable: (3,4)", true, false, false)] // a moving entity may come to rest somewhere standable
    [InlineData("unreachable: searched 16 nodes", false, false, false)]
    [InlineData("unreachable: searched 16 nodes", true, true, true)] // an item lying still in a sealed pocket
    [InlineData("unsafe fall", true, true, false)]
    [InlineData(null, false, true, false)]
    public void Final(string? reason, bool entity, bool unreachableFinal, bool expected) =>
        Assert.Equal(expected, PlanFailure.IsFinal(reason, entity, unreachableFinal));
}
