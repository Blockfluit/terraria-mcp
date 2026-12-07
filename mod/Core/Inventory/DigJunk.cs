namespace LlmPlayer.Core.Inventory;

/// <summary>What a digging task does with a drop that doesn't fit into the full inventory.</summary>
public enum FullDropAction
{
    /// <summary>Common dug junk (ignore_junk): leave it lying, no note, no event.</summary>
    Ignore,
    /// <summary>Note it (inventory_full event, recent event, the task's reason) and go on.</summary>
    Note,
    /// <summary>A valuable drop would be lost: stop the task with <see cref="DigJunk.PauseReason"/>, the LLM decides.</summary>
    Pause,
}

/// <summary>
/// dig_shaft / explore down and a full inventory. Seen in game: a shaft dug with all 50 slots taken left its Mud, Sand
/// and Cobweb on the ground and every task's reason ended with "inventory full: Mud Block x62 … not picked up — drop/trash
/// something", which read as the reason it stopped. Now the shaft's own junk (<see cref="IsJunk"/>) can be left lying
/// silently (<c>ignore_junk</c>, default on for dig_shaft), set_reflexes <c>trash_when_full</c> keeps a slot free as for
/// every task, and a valuable drop (ore, gems, …) that still doesn't fit pauses the dig with the cheapest stacks to free
/// a slot from, instead of being left behind. Pure.
/// </summary>
public static class DigJunk
{
    private static readonly HashSet<string> Junk = new(StringComparer.OrdinalIgnoreCase)
    {
        "Dirt Block", "Mud Block", "Sand Block", "Silt Block", "Slush Block", "Ash Block", "Stone Block", "Clay Block",
        "Snow Block", "Ice Block", "Hardened Sand Block", "Sandstone Block", "Ebonstone Block", "Crimstone Block",
        "Pearlstone Block", "Ebonsand Block", "Crimsand Block", "Pearlsand Block", "Hardened Ebonsand Block",
        "Hardened Crimsand Block", "Hardened Pearlsand Block", "Ebonsandstone Block", "Crimsandstone Block",
        "Pearlsandstone Block", "Marble Block", "Granite Block", "Cobweb",
    };

    /// <summary>The common blocks a shaft digs through (and Cobweb): never worth a stop.</summary>
    public static bool IsJunk(string name) => Junk.Contains(name);

    public static IReadOnlyCollection<string> Names => Junk;

    /// <param name="ignoreJunk">The task's ignore_junk.</param>
    /// <param name="pauseOnValuable">The task pauses for valuables (dig_shaft, explore down).</param>
    public static FullDropAction Decide(ItemWorth item, bool ignoreJunk, bool pauseOnValuable)
    {
        bool valuable = FullInventory.IsValuable(item);
        if (ignoreJunk && !valuable && IsJunk(item.Name)) return FullDropAction.Ignore;
        return pauseOnValuable && valuable ? FullDropAction.Pause : FullDropAction.Note;
    }

    /// <summary>Free slots a digging task with ignore_junk keeps for drops worth having.</summary>
    public const int KeepFree = FullInventory.KeepFree;

    /// <summary>Dug junk must not keep a new slot (it is trashed, or not fetched): ignore_junk, at most <see cref="KeepFree"/>
    /// slots left and it doesn't stack onto a stack already carried (that one keeps growing, so a reserve of Stone, Mud…
    /// stays). Seen in play: dug Mud/Stone/Dirt refilled every freed slot, then 60-70 drops per 10 min were left behind.</summary>
    public static bool LeaveOnGround(ItemWorth item, bool ignoreJunk, int freeSlots, bool stacksOnto) =>
        ignoreJunk && !stacksOnto && freeSlots <= KeepFree && IsJunk(item.Name) && !FullInventory.IsValuable(item);

    /// <summary>The most of one dug junk item a digging task with ignore_junk lets a stack grow to: Cobweb (Dangersense,
    /// Silk) <see cref="KeepCobweb"/>, blocks (bridges, glass) <see cref="KeepBlocks"/>. Seen in play: explore_caves in the
    /// corrupt underground desert grew Ebonsand to ~900 and the player trashed it by hand.</summary>
    public const int KeepBlocks = 250, KeepCobweb = 100;

    public static int KeepStack(string name) => string.Equals(name, "Cobweb", StringComparison.OrdinalIgnoreCase) ? KeepCobweb : KeepBlocks;

    /// <summary>How many of a junk stack that grew from <paramref name="before"/> to <paramref name="now"/> this tick go to the
    /// trash: what is past <see cref="KeepStack"/>, never below <paramref name="carried"/> (the stack at the task's start: a
    /// stack the player brought along stays, and dug blocks refill what the walk's bridging used of it). Seen in instance 0:
    /// a move_to bridged with 755 of the player's Mud while every dug Mud was trashed (the cap followed the shrinking stack).</summary>
    public static int Excess(ItemWorth item, int before, int now, int carried) =>
        !IsJunk(item.Name) || FullInventory.IsValuable(item) ? 0
            : Math.Max(0, Math.Min(now - before, now - Math.Max(KeepStack(item.Name), carried)));

    /// <summary>"inventory full: Iron Ore x3 at (x,y) not picked up (paused so it isn't lost); cheapest stacks: …; free a
    /// slot …, pick_up_items it, then dig_shaft again to go on".</summary>
    public static string PauseReason(LeftItem item, IReadOnlyList<string> cheapest, string task)
    {
        string what = item.ToString();
        string stacks = cheapest.Count > 0 ? $"; cheapest stacks: {string.Join(", ", cheapest)}" : "";
        return $"inventory full: {what} not picked up (paused so it isn't lost){stacks}; free a slot (drop_item {{item, trash: true}}, " +
               $"or list junk in set_reflexes trash_when_full), pick_up_items it, then {task} again to go on";
    }

    /// <summary>"junk left on the ground (ignore_junk): Mud Block x120, Sand Block x40", biggest first; null when none.</summary>
    public static string? IgnoredNote(IReadOnlyDictionary<string, int> ignored, int max = 4,
        string head = "junk left on the ground (inventory (nearly) full, ignore_junk): ")
    {
        if (ignored.Count == 0) return null;
        var parts = ignored.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(max)
            .Select(kv => kv.Value > 1 ? $"{kv.Key} x{kv.Value}" : kv.Key);
        return head + string.Join(", ", parts)
               + (ignored.Count > max ? $" (+{ignored.Count - max} more)" : "");
    }
}
