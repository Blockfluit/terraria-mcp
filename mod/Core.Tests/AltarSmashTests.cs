using LlmPlayer.Core.Gather;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class AltarSmashTests
{
    [Fact]
    public void PreHardmode_Refused_EvenWithPwnhammer() =>
        Assert.Contains("Hardmode", AltarSmash.Refusal(hardMode: false, bestHammer: 80));

    [Fact]
    public void NoHammer_Refused() =>
        Assert.Contains("no hammer", AltarSmash.Refusal(hardMode: true, bestHammer: 0));

    [Theory]
    [InlineData(35)]
    [InlineData(70)] // Molten Hamaxe
    [InlineData(79)]
    public void WeakHammer_Refused(int power) =>
        Assert.Contains("need 80", AltarSmash.Refusal(hardMode: true, bestHammer: power));

    [Theory]
    [InlineData(80)]
    [InlineData(100)]
    public void Pwnhammer_InHardmode_Allowed(int power) =>
        Assert.Null(AltarSmash.Refusal(hardMode: true, bestHammer: power));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(3, 1)]
    [InlineData(5, 3)]
    public void Tiers_Cycle(int before, int tier) => Assert.Equal(tier, AltarSmash.NextTier(before));

    [Fact]
    public void TierNamesAndPickPower()
    {
        Assert.Equal("Cobalt/Palladium", AltarSmash.TierName(1));
        Assert.Equal("Adamantite/Titanium", AltarSmash.TierName(3));
        Assert.Equal(100, AltarSmash.TierPickPower(1));
        Assert.Equal(110, AltarSmash.TierPickPower(2));
        Assert.Equal(150, AltarSmash.TierPickPower(3));
    }
}
