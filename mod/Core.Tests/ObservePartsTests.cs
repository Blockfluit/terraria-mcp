using LlmPlayer.Core.Observe;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class ObservePartsTests
{
    [Fact]
    public void Include_DefaultsAndUnknowns()
    {
        Assert.Equal(new[] { "entities", "plan", "recent_events", "state" }, ObserveParts.Parse(null, out _)!.OrderBy(x => x));
        Assert.Equal(new[] { "inventory", "task" }, ObserveParts.Parse(new[] { "Task", "inventory", "task" }, out _)!.OrderBy(x => x));
        Assert.Null(ObserveParts.Parse(new[] { "map" }, out var err));
        Assert.Contains("known: state", err);
    }

    private static Dictionary<SlotKey, (string, int)> Inv(params (int Slot, string Name, int Stack)[] s) =>
        s.ToDictionary(x => new SlotKey("inventory", x.Slot), x => (x.Name, x.Stack));

    [Fact]
    public void Inventory_ChangesOnlyAgainstTheLastVersion()
    {
        var d = new InventoryDelta();
        var (full, _) = d.Update(Inv((0, "Copper Pickaxe", 1), (10, "Wood", 20)), 500, sinceVersion: null);
        Assert.Null(full);                       // first: the full inventory
        Assert.Equal(1, d.Version);
        var (ch, coins) = d.Update(Inv((0, "Copper Pickaxe", 1), (10, "Wood", 35), (11, "Gel", 3)), 650, sinceVersion: 1);
        Assert.Equal(new[] { new SlotChange("inventory", 10, "Wood", 35, "Wood", 20), new SlotChange("inventory", 11, "Gel", 3, null, 0) }, ch);
        Assert.Equal(150, coins);
        var (gone, _) = d.Update(Inv((0, "Copper Pickaxe", 1), (11, "Gel", 3)), 650, sinceVersion: 2);
        Assert.Equal(new[] { new SlotChange("inventory", 10, null, 0, "Wood", 35) }, gone);
        var (none, _) = d.Update(Inv((0, "Copper Pickaxe", 1), (11, "Gel", 3)), 650, sinceVersion: 3);
        Assert.Empty(none!);
        // a stale version (another reader observed meanwhile) gets the full inventory again
        Assert.Null(d.Update(Inv((0, "Copper Pickaxe", 1)), 650, sinceVersion: 2).Changes);
    }
}
