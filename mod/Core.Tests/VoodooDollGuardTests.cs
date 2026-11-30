using LlmPlayer.Core.Inventory;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class VoodooDollGuardTests
{
    private const string Guide = VoodooDollGuard.GuideDoll, Clothier = VoodooDollGuard.ClothierDoll;

    [Fact]
    public void GuideDollIsThrownOnlyInTheUnderworldWhileTheGuideLives()
    {
        Assert.Null(VoodooDollGuard.Refusal(Guide, guideAlive: true, clothierAlive: false, inUnderworld: true, wallAlive: false));
        // The real loss: the Guide killed by a Goblin Army, the doll thrown into Underworld lava anyway.
        var dead = VoodooDollGuard.Refusal(Guide, guideAlive: false, clothierAlive: true, inUnderworld: true, wallAlive: false);
        Assert.NotNull(dead);
        Assert.Contains("the Guide is dead", dead);
        Assert.Contains("wait for him to move back in", dead);
        Assert.Contains("force: true", dead);
        Assert.Contains("not in the Underworld", VoodooDollGuard.Refusal(Guide, true, true, inUnderworld: false, wallAlive: false));
        Assert.Contains("already alive", VoodooDollGuard.Refusal(Guide, true, true, true, wallAlive: true));
    }

    [Fact]
    public void ClothierDollIsRefusedOnlyWhileTheClothierIsDeadAndOtherItemsNever()
    {
        Assert.Contains("the Clothier is dead", VoodooDollGuard.Refusal(Clothier, true, clothierAlive: false, true, false));
        Assert.Null(VoodooDollGuard.Refusal(Clothier, false, clothierAlive: true, false, false));
        Assert.NotNull(VoodooDollGuard.Warning(Clothier));
        Assert.Null(VoodooDollGuard.Refusal("Lens", false, false, false, true));
        Assert.Null(VoodooDollGuard.Warning(Guide));
    }
}
