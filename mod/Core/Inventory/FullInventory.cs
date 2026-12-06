namespace LlmPlayer.Core.Inventory;

/// <summary>What the full-inventory rules need to know about an item (from vanilla's Item fields).</summary>
/// <param name="Potion">Heals life/mana or gives a buff when consumed.</param>
/// <param name="Rarity">Vanilla <c>rare</c> (0 = white, 1 = blue, …; boss drops and Life Crystals are above 0).</param>
/// <param name="Special">Boss bag, quest fish, or anything else vanilla flags as precious.</param>
public readonly record struct ItemWorth(string Name, bool Coin = false, bool Potion = false, int Rarity = 0, bool Special = false);

/// <summary>One main-inventory slot (0-49) for choosing what to trash or suggest dropping.</summary>
/// <param name="Value">Sell value of the whole stack in copper (0 = worthless to a merchant).</param>
public readonly record struct InvSlot(int Slot, string Name, int Stack, bool Favorited = false, bool Valuable = false,
    bool Placeable = false, bool InUse = false, long Value = 0);

/// <summary>A dropped item the player couldn't take because the inventory is full.</summary>
/// <param name="Value">Sell value of the stack in copper; <paramref name="Rarity"/> vanilla <c>rare</c>.</param>
public readonly record struct LeftItem(string Name, int Stack, int X, int Y, long Value = 0, int Rarity = 0)
{
    /// <summary>"Gold Bar x3 (18 s, rarity 0) at (x,y)".</summary>
    public override string ToString() =>
        (Stack > 1 ? $"{Name} x{Stack}" : Name) + $" ({DropRules.Coins(Value)}, rarity {Rarity}) at ({X},{Y})";
}

/// <summary>
/// Full inventory rules. Seen in game: with all 50 slots full, collect broke a Life Crystal and reported "picked up 0,
/// 0 left in range" (pick_up_items silently drops items the player can't take), and explore/blast had filled the slots
/// with hundreds of junk blocks (Ebonstone Block 250). Now tasks report what was left behind (<see cref="Note"/>), and
/// an opt-in policy (set_reflexes <c>trash_when_full</c>, default empty) trashes one stack of a listed junk item when a
/// valuable item (<see cref="IsValuable"/>) can't be picked up (<see cref="ChooseTrash"/>). Pure.
/// </summary>
public static class FullInventory
{
    /// <summary>Main inventory slots (hotbar 0-9 + 10-49); coins and ammo have their own.</summary>
    public const int MainSlots = 50;

    /// <summary>Trashes per task at most: the policy frees room for valuables, it doesn't sort the inventory. An item
    /// <see cref="WorthMore"/> than the stack it replaces is taken past the cap.</summary>
    public const int MaxTrashesPerTask = 5;

    /// <summary>Copper a dropped stack must sell for at least to count as worth a listed junk stack by value alone.</summary>
    public const long MinWorth = 100;

    /// <summary>A dropped stack selling for <paramref name="incoming"/> copper is noticeably worth more than an inventory stack
    /// selling for <paramref name="stack"/>: at least 1 silver and at least twice as much. Seen in play: Stingers, Vines and
    /// other white-rarity drops worth silver were left lying while listed Mud filled the slots.</summary>
    public static bool WorthMore(long incoming, long stack) => incoming >= Math.Max(MinWorth, 2 * stack);

    private static readonly HashSet<string> Precious = new(StringComparer.OrdinalIgnoreCase)
    {
        "Life Crystal", "Life Fruit", "Mana Crystal", "Fallen Star",
        "Amethyst", "Topaz", "Sapphire", "Emerald", "Ruby", "Diamond", "Amber",
        "Lens", "Shadow Scale", "Tissue Sample", "Demonite Ore", "Crimtane Ore", "Hellstone", "Meteorite",
        "Obsidian", "Bomb", "Rope", "Torch", "Wooden Arrow", "Musket Ball", "Healing Potion", "Mana Potion",
    };

    /// <summary>Worth freeing a slot for: coins, potions, ores, bars, gems, life/mana crystals, anything above white
    /// rarity (boss drops, accessories, weapons found in chests), boss bags.</summary>
    public static bool IsValuable(ItemWorth t) =>
        t.Coin || t.Potion || t.Special || t.Rarity >= 1 || Precious.Contains(t.Name)
        || t.Name.EndsWith(" Ore", StringComparison.OrdinalIgnoreCase) || t.Name.EndsWith(" Bar", StringComparison.OrdinalIgnoreCase)
        || t.Name.EndsWith(" Potion", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("Treasure Bag", StringComparison.OrdinalIgnoreCase);

    /// <summary>set_reflexes trash_when_full accepts it: junk, and common ores the player no longer needs (Copper/Tin/Iron
    /// Ore late in the game); not bars, potions, gems or the precious ores (Demonite, Crimtane, Hellstone, Meteorite).</summary>
    public static bool Trashable(string name) =>
        !IsHerb(name) && (!IsValuable(new ItemWorth(name)) || (name.EndsWith(" Ore", StringComparison.OrdinalIgnoreCase) && !Precious.Contains(name)));

    // Herbs and their seeds are cheap but brew every buff potion; instance 0 lost its only Moonglow to a trash list.
    static bool IsHerb(string name) => LlmPlayer.Core.Observe.Herbs.Names.Any(h =>
        string.Equals(name, h, StringComparison.OrdinalIgnoreCase) || string.Equals(name, h + " Seeds", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether <paramref name="name"/> is on the trash list (case-insensitive).</summary>
    public static bool Listed(IReadOnlyList<string> trashList, string name) =>
        trashList.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The slot to trash so <paramref name="incoming"/> fits, or -1: only when the trash list is non-empty, the incoming
    /// item is not itself on the list and is valuable or <see cref="WorthMore"/> (<paramref name="incomingValue"/>, its
    /// stack's sell value) than the slot; candidates are listed, non-favorited, not-in-use main slots; the earliest name in
    /// the list wins, then the smallest stack (lose as little as possible).
    /// </summary>
    public static int ChooseTrash(IReadOnlyList<InvSlot> slots, IReadOnlyList<string> trashList, ItemWorth incoming, long incomingValue = 0)
    {
        if (trashList.Count == 0 || Listed(trashList, incoming.Name)) return -1;
        bool valuable = IsValuable(incoming);
        for (int k = 0; k < trashList.Count; k++)
        {
            int best = -1, stack = int.MaxValue;
            foreach (var s in slots)
            {
                if (s.Slot < 0 || s.Slot >= MainSlots || s.Favorited || s.InUse || s.Stack <= 0) continue;
                if (!string.Equals(s.Name, trashList[k], StringComparison.OrdinalIgnoreCase)) continue;
                if (!valuable && !WorthMore(incomingValue, s.Value)) continue;
                if (s.Stack < stack) { best = s.Slot; stack = s.Stack; }
            }
            if (best >= 0) return best;
        }
        return -1;
    }

    /// <summary>Main slots kept free for real loot (the playbook's "≥5 at all times"): below this, listed junk is trashed
    /// (<see cref="ChooseKeepFree"/>) and dug junk doesn't take a new slot (<see cref="DigJunk.KeepFree"/>). Seen in play:
    /// at 2, auto-pickup filled the pack with listed Mud/Gel/Tungsten Ore on long mining trips and the player trashed by hand.</summary>
    public const int KeepFree = 5;

    /// <summary>The listed stack to trash so <see cref="KeepFree"/> main slots stay free, or -1 (enough free, empty list, no
    /// listed stack): the largest listed, non-favorited, not-in-use main stack (a full stack takes no more pickups).</summary>
    public static int ChooseKeepFree(IReadOnlyList<InvSlot> slots, IReadOnlyList<string> trashList, int freeSlots)
    {
        if (freeSlots >= KeepFree || trashList.Count == 0) return -1;
        int best = -1, stack = 0;
        foreach (var s in slots)
            if (s.Slot is >= 0 and < MainSlots && !s.Favorited && !s.InUse && s.Stack > stack && Listed(trashList, s.Name))
                (best, stack) = (s.Slot, s.Stack);
        return best;
    }

    public const int MaxListed = 4;

    /// <summary>The cheapest stacks to free a slot with (for the LLM to choose from): never favorited or in-use slots,
    /// non-valuable first, then by sell value, then the biggest stack (junk blocks). "Dirt Block 250 (0 c, slot 12)".</summary>
    public static List<string> Cheapest(IReadOnlyList<InvSlot> slots, int n = 4) =>
        slots.Where(s => s.Slot is >= 0 and < MainSlots && !s.Favorited && !s.InUse && s.Stack > 0)
            .OrderBy(s => s.Valuable).ThenBy(s => s.Value).ThenByDescending(s => s.Stack).Take(n)
            .Select(s => $"{s.Name} {s.Stack} ({DropRules.Coins(s.Value)}, slot {s.Slot})").ToList();

    /// <summary>
    /// "inventory full, not picked up (most valuable first): Life Crystal (15 s, rarity 2) at (x,y), …; cheapest stacks:
    /// Dirt Block 250 (0 c, slot 12), … — drop_item {item, trash: true} one if the item is worth more to you, then
    /// pick_up_items". Several items: the first <see cref="MaxListed"/> then "+N more". Null when none.
    /// </summary>
    public static string? Note(IReadOnlyList<LeftItem> left, IReadOnlyList<string> cheapest)
    {
        if (left.Count == 0) return null;
        var parts = left.OrderByDescending(i => i.Value).ThenByDescending(i => i.Rarity).Take(MaxListed).Select(i => i.ToString());
        string items = string.Join(", ", parts) + (left.Count > MaxListed ? $" (+{left.Count - MaxListed} more)" : "");
        string stacks = cheapest.Count > 0 ? $"; cheapest stacks: {string.Join(", ", cheapest)}" : "";
        return $"inventory full, not picked up (most valuable first): {items}{stacks} — if an item is worth more to you, " +
               "drop_item {item, trash: true} a cheap stack (or list junk in set_reflexes trash_when_full) and pick_up_items again";
    }
}
