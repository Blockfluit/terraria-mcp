using LlmPlayer.Core.Observe;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Real game: a blooming Daybloom (type 83, bloom by daylight) showed as plain "Daybloom" and inspect called a
/// Blinkroot "Daybloom". Name comes from the style, stage from the type plus the game's bloom check.</summary>
public class HerbsTests
{
    [Theory]
    [InlineData(83, 0, true, "Daybloom (blooming)")]   // grown Daybloom by day: drawn bloomed, drops seeds
    [InlineData(83, 0, false, "Daybloom")]
    [InlineData(84, 36, true, "Blinkroot (blooming)")]
    [InlineData(83, 36, false, "Blinkroot")]
    [InlineData(82, 36, false, "Blinkroot (sprout)")]
    [InlineData(83, 90, true, "Fireblossom (blooming)")]
    [InlineData(84, 108, true, "Shiverthorn (blooming)")]
    [InlineData(83, 126, false, null)]                // no style 7
    [InlineData(3, 0, false, null)]                   // not a herb
    public void Describe(int type, int frameX, bool blooming, string? expected) =>
        Assert.Equal(expected, Herbs.Describe(type, frameX, blooming));
}
