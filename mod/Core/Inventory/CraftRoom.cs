namespace LlmPlayer.Core.Inventory;

/// <summary>One inventory slot as vanilla's <c>Player.GetItem</c> sees it (Type 0 = empty).</summary>
public readonly record struct SlotStack(int Slot, int Type, int Stack, int MaxStack);

/// <summary>What one craft consumes for one ingredient: any of <paramref name="Types"/> (recipe groups), this many.</summary>
public sealed record Consumption(IReadOnlySet<int> Types, int Amount);

/// <summary>
/// Room in the inventory for a craft's result, so craft never makes an item that can't go into the inventory.
/// Seen in game (Goblin Army, 0 free slots): craft reported "produced 99" Torches and a Work Bench that went onto the
/// ground instead. Vanilla's <c>GetItem</c> (which a craft hands the result to) stacks onto same-type stacks and fills
/// empty slots of the main inventory (0-49), ammo also into the ammo slots (54-57); a craft first consumes its
/// ingredients (which can free a slot: the last 10 Wood becoming a Work Bench). Pure.
/// </summary>
public static class CraftRoom
{
    public const int MainSlots = 50, AmmoFirst = 54, AmmoEnd = 58;

    /// <summary>Whether one craft's result (<paramref name="yield"/> items of <paramref name="type"/>) fits completely,
    /// after the craft consumed <paramref name="consumes"/> (taken from the lowest slots first, like vanilla).</summary>
    public static bool Fits(IReadOnlyList<SlotStack> slots, int type, int maxStack, bool ammo, int yield,
        IReadOnlyList<Consumption>? consumes = null)
    {
        var inv = slots.ToDictionary(s => s.Slot, s => s);
        if (consumes != null)
            foreach (var c in consumes)
            {
                int left = c.Amount;
                foreach (int k in inv.Keys.OrderBy(k => k).ToList())
                {
                    if (left <= 0) break;
                    var s = inv[k];
                    if (s.Type == 0 || s.Stack <= 0 || !c.Types.Contains(s.Type)) continue;
                    int take = Math.Min(left, s.Stack);
                    left -= take;
                    inv[k] = s.Stack - take <= 0 ? s with { Type = 0, Stack = 0 } : s with { Stack = s.Stack - take };
                }
            }
        long room = 0;
        int max = Math.Max(1, maxStack);
        foreach (var s in inv.Values)
        {
            bool usable = s.Slot is >= 0 and < MainSlots || ammo && s.Slot is >= AmmoFirst and < AmmoEnd;
            if (!usable) continue;
            if (s.Type == 0 || s.Stack <= 0) room += max;
            else if (s.Type == type) room += Math.Max(0, max - s.Stack);
            if (room >= yield) return true;
        }
        return room >= yield;
    }

    /// <summary>
    /// The reason craft gives when the result doesn't fit. Nothing crafted: "inventory_full: no room for Torch x3 …
    /// nothing crafted, no ingredients used; cheapest stacks: … — drop_item …". After some crafts: "crafted 5 of 10, then
    /// the inventory was full …". The LLM decides what to free (the mod never trashes on its own).
    /// </summary>
    public static string FullReason(string item, int yield, int crafted, int requested, IReadOnlyList<string> cheapest)
    {
        string what = yield > 1 ? $"{item} x{yield}" : item;
        string stacks = cheapest.Count > 0 ? $"; cheapest stacks: {string.Join(", ", cheapest)}" : "";
        string head = crafted == 0
            ? $"inventory_full: no room for {what} (no free slot and no {item} stack with room): nothing crafted, no ingredients used"
            : $"crafted {crafted} of {requested}, then the inventory was full (no room for another {what})";
        return head + stacks + " — free a slot with drop_item {item, trash: true} (or drop_item to leave it on the ground) and craft again";
    }

    /// <summary>"dropped on the ground at your feet: Torch x3 at (10,20) (id 5)…" for results that went onto the ground
    /// anyway (the room estimate was off); vanilla grabs them as soon as a slot is free while you stand there.</summary>
    public static string DroppedNote(IReadOnlyList<(string Name, int Stack, int X, int Y, int Id)> dropped)
    {
        var parts = dropped.Select(d => (d.Stack > 1 ? $"{d.Name} x{d.Stack}" : d.Name) + $" at ({d.X},{d.Y}) (id {d.Id})");
        return $"inventory full: dropped on the ground at your feet: {string.Join(", ", parts)} — free a slot (drop_item) and stay there " +
            "(vanilla picks it up as soon as it fits) or pick_up_items {items: [id]}";
    }
}
