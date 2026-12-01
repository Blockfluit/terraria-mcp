using LlmPlayer.Core.Observe;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class OreStopFilterTests
{
    [Fact]
    public void PlainOre_IsNotAFilter() => Assert.False(OreStopFilter.TryParse("ore", out _));

    [Fact]
    public void Names_MatchTileNamesWithOrWithoutOre()
    {
        Assert.True(OreStopFilter.TryParse("ore:Cobalt, mythril ore", out var f));
        Assert.True(f.Matches("Cobalt Ore"));
        Assert.True(f.Matches("Mythril"));
        Assert.False(f.Matches("Copper Ore"));
        Assert.False(f.Matches("Tungsten Ore"));
        Assert.Equal("ore:Cobalt,Mythril", f.ToString());
    }

    [Fact]
    public void Hardmode_ExpandsToTheHardmodeOres()
    {
        Assert.True(OreStopFilter.TryParse("ORE:hardmode", out var f));
        foreach (var n in new[] { "Cobalt Ore", "Palladium Ore", "Mythril Ore", "Orichalcum Ore", "Adamantite Ore", "Titanium Ore", "Chlorophyte Ore" })
            Assert.True(f.Matches(n), n);
        Assert.False(f.Matches("Iron Ore"));
        Assert.False(f.Matches("Hellstone"));
    }

    [Fact]
    public void Add_MergesASecondList()
    {
        OreStopFilter.TryParse("ore:Titanium", out var f);
        f.Add("Adamantite");
        Assert.True(f.Matches("Adamantite Ore"));
        Assert.True(f.Matches("Titanium Ore"));
    }

    [Theory]
    [InlineData("ore:")]
    [InlineData("ore: , ")]
    [InlineData("ore:Unobtainium")]
    public void BadLists_Throw(string entry) => Assert.Throws<ArgumentException>(() => OreStopFilter.TryParse(entry, out _));
}
