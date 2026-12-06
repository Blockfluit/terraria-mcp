using LlmPlayer.Core.Inventory;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class FullInventoryTests
{
    private static readonly string[] Junk = { "Ebonstone Block", "Dirt Block" };

    [Theory]
    [InlineData("Life Crystal", false, false, 2, true)]
    [InlineData("Gold Ore", false, false, 0, true)]
    [InlineData("Iron Bar", false, false, 0, true)]
    [InlineData("Lesser Healing Potion", false, true, 1, true)]
    [InlineData("Gold Coin", true, false, 0, true)]
    [InlineData("Amethyst", false, false, 0, true)]
    [InlineData("Ebonstone Block", false, false, 0, false)]
    [InlineData("Dirt Block", false, false, 0, false)]
    [InlineData("Gel", false, false, 0, false)]
    public void Valuable(string name, bool coin, bool potion, int rare, bool expected) =>
        Assert.Equal(expected, FullInventory.IsValuable(new ItemWorth(name, coin, potion, rare)));

    private static List<InvSlot> Inv() => new()
    {
        new(0, "Copper Pickaxe", 1),
        new(12, "Dirt Block", 999, Placeable: true),
        new(13, "Ebonstone Block", 250, Placeable: true),
        new(14, "Ebonstone Block", 40, Placeable: true),
        new(15, "Ebonstone Block", 10, Favorited: true, Placeable: true),
        new(16, "Gold Ore", 30, Valuable: true, Placeable: true),
    };

    [Fact]
    public void ChooseTrash_ListOrderThenSmallestStack_NeverFavorited()
    {
        Assert.Equal(14, FullInventory.ChooseTrash(Inv(), Junk, new ItemWorth("Life Crystal", Rarity: 2)));
        Assert.Equal(12, FullInventory.ChooseTrash(Inv(), new[] { "Dirt Block", "Ebonstone Block" }, new ItemWorth("Life Crystal", Rarity: 2)));
    }

    [Theory]
    [InlineData("Dirt Block", true)]
    [InlineData("Copper Ore", true)]
    [InlineData("iron ore", true)]
    [InlineData("Demonite Ore", false)]
    [InlineData("Hellstone", false)]
    [InlineData("Iron Bar", false)]
    [InlineData("Healing Potion", false)]
    [InlineData("Diamond", false)]
    [InlineData("Moonglow", false)]
    [InlineData("Daybloom Seeds", false)]
    public void Trashable_JunkAndCommonOres(string name, bool expected) => Assert.Equal(expected, FullInventory.Trashable(name));

    [Fact]
    public void ChooseTrash_OnlyForValuables_AndOnlyWithAList()
    {
        Assert.Equal(-1, FullInventory.ChooseTrash(Inv(), Junk, new ItemWorth("Gel")));
        Assert.Equal(-1, FullInventory.ChooseTrash(Inv(), Array.Empty<string>(), new ItemWorth("Life Crystal", Rarity: 2)));
        Assert.Equal(-1, FullInventory.ChooseTrash(Inv(), new[] { "Gold Ore" }, new ItemWorth("Gold Ore")));
        Assert.Equal(-1, FullInventory.ChooseTrash(Inv(), new[] { "Stone Block" }, new ItemWorth("Life Crystal", Rarity: 2)));
        var inUse = new List<InvSlot> { new(13, "Ebonstone Block", 250, InUse: true) };
        Assert.Equal(-1, FullInventory.ChooseTrash(inUse, Junk, new ItemWorth("Life Crystal", Rarity: 2)));
    }

    [Fact]
    public void ChooseTrash_ByValue_WhenWorthNoticeablyMore()
    {
        var gel = new ItemWorth("Stinger");
        Assert.Equal(12, FullInventory.ChooseTrash(Inv(), new[] { "Dirt Block" }, gel, 100)); // 1 s vs a 0 c stack
        Assert.Equal(-1, FullInventory.ChooseTrash(Inv(), new[] { "Dirt Block" }, gel, 99));
        var dear = new List<InvSlot> { new(12, "Torch", 99, Value: 300) };
        Assert.Equal(-1, FullInventory.ChooseTrash(dear, new[] { "Torch" }, gel, 500)); // not twice the stack's worth
    }

    [Fact]
    public void Note_MostValuableFirst_WithValueRarityAndCheapestStacks()
    {
        Assert.Null(FullInventory.Note(new List<LeftItem>(), new[] { "x" }));
        var left = new List<LeftItem> { new("Gel", 2, 1, 1, 2), new("Life Crystal", 1, 4201, 560, 1500, 2) };
        Assert.Equal("inventory full, not picked up (most valuable first): Life Crystal (15 s, rarity 2) at (4201,560), Gel x2 (2 c, rarity 0) at (1,1); " +
                     "cheapest stacks: Mud Block 999 (0 c, slot 12) — if an item is worth more to you, drop_item {item, trash: true} a cheap stack " +
                     "(or list junk in set_reflexes trash_when_full) and pick_up_items again",
            FullInventory.Note(left, new[] { "Mud Block 999 (0 c, slot 12)" }));
        var many = Enumerable.Range(0, 6).Select(i => new LeftItem("Gold Ore", 3, i, 0)).ToList();
        Assert.Contains("(+2 more)", FullInventory.Note(many, Array.Empty<string>())!);
    }

    [Fact]
    public void ChooseKeepFree_BelowFiveFree_LargestListedStack_NeverUnlisted()
    {
        Assert.Equal(12, FullInventory.ChooseKeepFree(Inv(), Junk, 4));             // was only at < 2 free
        Assert.Equal(-1, FullInventory.ChooseKeepFree(Inv(), Junk, FullInventory.KeepFree));
        Assert.Equal(13, FullInventory.ChooseKeepFree(Inv(), new[] { "Ebonstone Block" }, 0)); // not the favorited 15
        Assert.Equal(-1, FullInventory.ChooseKeepFree(Inv(), Array.Empty<string>(), 0));
        Assert.Equal(-1, FullInventory.ChooseKeepFree(Inv(), new[] { "Gel" }, 0));   // nothing listed carried: Gold Ore stays
        Assert.Equal(5, DigJunk.KeepFree);
    }
}
