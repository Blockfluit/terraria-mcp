using LlmPlayer.Core.Npc;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class ReforgeRulesTests
{
    [Theory]
    [InlineData(50000, false, 1.0, 16666)]   // a 5 gold accessory: 1 gold 66 silver 66 copper
    [InlineData(50000, true, 1.0, 13333)]    // Discount Card
    [InlineData(50000, false, 0.88, 14666)]  // a happy Goblin
    [InlineData(50000, true, 1.12, 14933)]
    public void Price_MatchesVanilla(int value, bool discount, double adjust, int expected) =>
        Assert.Equal(expected, ReforgeRules.Price(value, discount, adjust));

    [Fact]
    public void Wanted_IgnoresCase()
    {
        Assert.True(ReforgeRules.Wanted("Warding", new[] { " warding ", "Menacing" }));
        Assert.False(ReforgeRules.Wanted("Armored", new[] { "Warding" }));
    }

    [Fact]
    public void AlreadyWanted_StopsBeforeRollingAWantedPrefix()
    {
        Assert.Equal("already Armored", ReforgeRules.AlreadyWanted("Armored", new[] { "Warding", "Armored" }));
        Assert.Null(ReforgeRules.AlreadyWanted("Armored", new[] { "Warding" }));
        Assert.Null(ReforgeRules.AlreadyWanted("Armored", System.Array.Empty<string>()));
    }
}
