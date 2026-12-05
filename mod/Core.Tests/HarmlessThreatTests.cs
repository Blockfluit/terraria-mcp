using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Auto-defend leaves hostiles alone that can't hurt the player (Lunatic Devotees: 0 damage, no shots).</summary>
public class HarmlessThreatTests
{
    [Theory]
    [InlineData(0, false, false, true)]   // Lunatic Devotee
    [InlineData(0, true, false, false)]   // a shooter with no contact damage still threatens
    [InlineData(45, false, false, false)] // Cultist Archer's contact
    [InlineData(0, false, true, false)]   // a moving one (Martian Probe) is still fought
    public void Harmless_OnlyStillWithoutContactAndShots(int damage, bool shooter, bool moving, bool harmless) =>
        Assert.Equal(harmless, ThreatRules.Harmless(damage, shooter, moving));
}
