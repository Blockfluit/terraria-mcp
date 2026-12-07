using LlmPlayer.Core.Observe;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Real play found almost no bait critters: vanilla releases them from cut plants (WorldGen.KillTile_DropBait),
/// so cut_plants / find bait_plant need the same table.</summary>
public class BaitPlantsTests
{
    [Theory]
    [InlineData(3, 0, 0, "Grass", 100)]
    [InlineData(3, 144, 0, null, 0)]          // forest Mushroom: a harvest, not a bait plant
    [InlineData(73, 36, 0, "Tall Grass", 50)]
    [InlineData(61, 0, 0, "Jungle Plant", 80)]
    [InlineData(61, 144, 0, null, 0)]         // Jungle Spore plant
    [InlineData(74, 0, 0, "Tall Jungle Plant", 40)]
    [InlineData(233, 54, 18, "Big Jungle Plant", 10)]
    [InlineData(185, 0, 0, "Rubble", 6)]
    [InlineData(185, 300, 0, null, 0)]        // pile styles vanilla gives no worm
    [InlineData(185, 1368, 18, "Rubble", 6)]
    [InlineData(186, 400, 0, "Rubble", 6)]
    [InlineData(187, 800, 0, "Rubble", 6)]
    [InlineData(187, 500, 0, null, 0)]
    [InlineData(1, 0, 0, null, 0)]            // stone
    [InlineData(83, 0, 0, null, 0)]           // herb
    public void Of(int type, int fx, int fy, string? name, int oneIn)
    {
        var r = BaitPlants.Of(type, fx, fy);
        Assert.Equal(name, r?.Name);
        if (name != null) Assert.Equal(oneIn, r!.Value.OneIn);
    }

    [Fact]
    public void Patches_group_by_area_and_count_kinds()
    {
        var plants = new[] { (100, 50, "Tall Grass"), (101, 50, "Tall Grass"), (105, 50, "Grass"), (130, 50, "Grass") };
        var p = BaitPlants.Patches(plants, 0, 50).OrderBy(c => c.X).ToList();
        Assert.Equal(2, p.Count);
        Assert.Equal("3 bait plants x 100-105 (Tall Grass 2, Grass 1)", p[0].Name);
        Assert.Equal(100, p[0].X); // the patch's tile nearest the origin
        Assert.Equal("1 bait plants x 130-130 (Grass 1)", p[1].Name);
    }

    [Theory]
    [InlineData(71, 0, true)]
    [InlineData(3, 144, true)]
    [InlineData(61, 144, true)]
    [InlineData(82, 0, true)]
    [InlineData(3, 0, false)]
    [InlineData(61, 0, false)]
    public void IsHarvest_MushroomsSporesHerbs(int type, int fx, bool harvest) => Assert.Equal(harvest, BaitPlants.IsHarvest(type, fx));
}
