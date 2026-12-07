using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Instance 0: a Prismatic Lacewing killed by a stray shot summoned the Empress into the Moon Lord fight.</summary>
public class LacewingGuardTests
{
    [Fact]
    public void Between_shooter_and_target_holds() => Assert.True(LacewingGuard.InLine(0, 0, 30, 0, 15, 1));

    [Fact]
    public void Past_the_target_holds_a_miss_flies_on() => Assert.True(LacewingGuard.InLine(0, 0, 30, 0, 50, -2));

    [Fact]
    public void Far_past_the_target_fires() => Assert.False(LacewingGuard.InLine(0, 0, 30, 0, 60, 0));

    [Fact]
    public void Off_to_the_side_fires() => Assert.False(LacewingGuard.InLine(0, 0, 30, 0, 15, 6));

    [Fact]
    public void Behind_the_shooter_fires() => Assert.False(LacewingGuard.InLine(0, 0, 30, 0, -10, 0));

    [Fact]
    public void Right_at_the_shooter_holds() => Assert.True(LacewingGuard.InLine(0, 0, 30, 0, -1, 2));

    [Fact]
    public void Diagonal_shot() => Assert.True(LacewingGuard.InLine(0, 0, 20, -20, 10, -11));

    [Fact]
    public void Hold_checks_every_lacewing()
    {
        Assert.False(LacewingGuard.Hold(0, 0, 30, 0, Array.Empty<(float, float)>()));
        Assert.True(LacewingGuard.Hold(0, 0, 30, 0, new[] { (0f, 40f), (20f, 0f) }));
    }
}
