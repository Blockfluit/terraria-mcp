using LlmPlayer.Bridge;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Observe;
using LlmPlayer.Observe;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Inventory;

/// <summary>
/// Full-inventory glue (rules in Core's <see cref="FullInventory"/>). Main thread only.
/// <list type="bullet">
/// <item><see cref="Tick"/> (TaskHost, every <see cref="ScanTicks"/> ticks while a task runs): visible dropped items
/// near the player (<see cref="NearRadius"/> tiles) that are meant for this player but don't fit
/// (<c>Player.ItemSpace</c>) are noticed once each: an <c>inventory_full</c> event and a recent-events line.</item>
/// <item>Auto-junk (set_reflexes <c>trash_when_full</c>, default empty): for a noticed valuable item, one stack of a
/// listed item goes to vanilla's trash slot (as drop_item trash does), at most <see cref="FullInventory.MaxTrashesPerTask"/>
/// per task, with a <c>reflex {kind: "auto_trash"}</c> event.</item>
/// <item><see cref="FinishNote"/> (TaskRunner, when a task ends): the noticed items still lying there and still not
/// fitting, as "inventory full: … not picked up — drop/trash something (e.g. …)". pick_up_items also notices the
/// items in its whole radius.</item>
/// <item>Digging tasks (<see cref="IFullInventoryPolicy"/>: dig_shaft, explore): with <c>ignore_junk</c> the common
/// dug blocks (<see cref="DigJunk"/>) that don't fit are left lying without a note; dig_shaft / explore down pause
/// (<see cref="PauseReason"/>) when a valuable drop still doesn't fit after the trash list had its go.</item>
/// </list>
/// </summary>
public static class InventorySpace
{
    public const int ScanTicks = 15, NearRadius = 12;

    /// <summary>Junk to trash when a valuable item doesn't fit (set_reflexes trash_when_full; in memory only).</summary>
    public static List<string> TrashWhenFull { get; set; } = new();

    private static readonly Dictionary<int, int> Noticed = new(); // item index -> type
    private static readonly Dictionary<int, int> Ignored = new(); // item index -> type (ignore_junk)
    private static int _ticks, _trashes;

    /// <summary>Set when the running digging task should stop because a valuable drop doesn't fit (null otherwise);
    /// cleared when a task starts.</summary>
    public static string? PauseReason { get; private set; }

    private static IFullInventoryPolicy? Policy => LlmPlayer.Tasks.TaskHost.Runner.CurrentTask as IFullInventoryPolicy;

    /// <summary>Drops that didn't fit this session (each inventory_full event): run_plan's stop_on "inventory_full".</summary>
    public static int FullDrops { get; private set; }

    /// <summary>Empty main inventory slots (0-49).</summary>
    public static int FreeSlots(Player p)
    {
        int n = 0;
        for (int i = 0; i < FullInventory.MainSlots; i++)
            if (p.inventory[i] == null || p.inventory[i].IsAir) n++;
        return n;
    }

    /// <summary>A new task starts: forget what the previous one noticed.</summary>
    public static void BeginTask()
    {
        Noticed.Clear();
        Ignored.Clear();
        PauseReason = null;
        _trashes = 0;
        _ticks = 0;
    }

    /// <summary>Dropped item <paramref name="i"/> is for this player and visible, but there's no room for it.</summary>
    public static bool Blocked(Player p, int i)
    {
        var it = Main.item[i];
        if (!it.active || it.IsAir || it.playerIndexTheItemIsReservedFor != p.whoAmI) return false;
        if (ItemID.Sets.IsAPickup[it.type] || p.ItemSpace(it).CanTakeItem) return false;
        return Visibility.IsEntityVisible(it, Visibility.Screen, p);
    }

    public static void Tick(Player p)
    {
        if (++_ticks < ScanTicks) return;
        _ticks = 0;
        // Keep two slots free: digging refills a single freed slot with new Mud/Dirt before a valuable drop gets it
        // (seen: an Emerald left behind right after the junk rule had trashed a stack).
        if (FreeSlots(p) < 2 && KeepSlotFree(p)) return;
        if (FreeSlots(p) > 0) return; // a free slot takes anything
        // Keep a slot free: with the inventory full, one listed junk stack goes to the trash right away, so whatever
        // drops next (a Life Crystal, Stingers, a key) fits. Seen in game: explore_caves left a mined Life Crystal and
        // Stingers on the ground while 700 listed Mud Blocks filled a slot (the per-item rule below only fires for
        // items it rates valuable, at most MaxTrashesPerTask per task).
        var (px, py) = StateReader.StandingTile(p);
        long r2 = (long)NearRadius * NearRadius;
        for (int i = 0; i < Main.maxItems; i++)
        {
            var it = Main.item[i];
            if (!it.active) continue;
            var (x, y) = EntityReader.TileOf(it);
            long dx = x - px, dy = y - py;
            if (dx * dx + dy * dy > r2 || !Blocked(p, i)) continue;
            Notice(p, i);
        }
    }

    /// <summary>Note dropped item <paramref name="i"/> as left behind (once per item), and try the auto-junk policy.
    /// True when a stack was trashed to make room (the caller may retry the pickup).</summary>
    public static bool Notice(Player p, int i)
    {
        var it = Main.item[i];
        var pol = Policy;
        var action = pol != null ? DigJunk.Decide(Traits(it), pol.IgnoreJunk, pol.PauseWhenFull) : FullDropAction.Note;
        if (action == FullDropAction.Ignore)
        {
            Ignored[i] = it.type; // the shaft's own junk: left lying, no event, no note (ignore_junk)
            return false;
        }
        bool trashed = TryMakeRoom(p, it);
        if (trashed) return true;
        if (Noticed.TryGetValue(i, out int type) && type == it.type) return false;
        if (action == FullDropAction.Pause && PauseReason == null)
        {
            var (px0, py0) = EntityReader.TileOf(it);
            PauseReason = DigJunk.PauseReason(new LeftItem(it.Name, it.stack, px0, py0), FullInventory.Cheapest(Slots(p)), pol!.TaskName);
            FullDrops++;
            BridgeSystem.Emit(EventNames.InventoryFull, new { Item = it.Name, it.stack, X = px0, Y = py0, FreeSlots = FreeSlots(p), Paused = pol.TaskName });
            RecentEvents.Add($"inventory full: {it.Name}{(it.stack > 1 ? $" x{it.stack}" : "")} at ({px0},{py0}) doesn't fit: {pol.TaskName} paused so it isn't lost");
            PlayMetricsHost.M.NoteDroppedFull();
            return false; // not in Noticed: the task's reason names it already
        }
        Noticed[i] = it.type;
        PlayMetricsHost.M.NoteDroppedFull();
        var (x, y) = EntityReader.TileOf(it);
        string? hint = Suggest(p);
        FullDrops++;
        BridgeSystem.Emit(EventNames.InventoryFull, new { Item = it.Name, it.stack, X = x, Y = y, FreeSlots = FreeSlots(p), Suggestion = hint });
        RecentEvents.Add($"inventory full: {it.Name}{(it.stack > 1 ? $" x{it.stack}" : "")} not picked up at ({x},{y})");
        return false;
    }

    /// <summary>Trash the largest stack of a trash_when_full item (the inventory is full). True if one was trashed.</summary>
    private static bool KeepSlotFree(Player p)
    {
        if (TrashWhenFull.Count == 0) return false;
        int best = -1;
        for (int i = 0; i < FullInventory.MainSlots; i++)
        {
            var it = p.inventory[i];
            if (it == null || it.IsAir || it.favorited) continue;
            if (!TrashWhenFull.Any(n => string.Equals(n, it.Name, StringComparison.OrdinalIgnoreCase))) continue;
            if (best < 0 || it.stack > p.inventory[best].stack) best = i;
        }
        if (best < 0) return false;
        var junk = p.inventory[best];
        string name = junk.Name;
        int count = junk.stack;
        p.trashItem = junk.Clone();
        junk.TurnToAir();
        ReportTrash(name, count, best, "a free slot", "to keep an inventory slot free");
        return true;
    }

    /// <summary>The auto-junk policy for <paramref name="incoming"/>: trash one listed stack. True if one was trashed.</summary>
    public static bool TryMakeRoom(Player p, Item incoming)
    {
        if (TrashWhenFull.Count == 0 || _trashes >= FullInventory.MaxTrashesPerTask) return false;
        int slot = FullInventory.ChooseTrash(Slots(p), TrashWhenFull, Traits(incoming));
        if (slot < 0) return false;
        var it = p.inventory[slot];
        string name = it.Name;
        int count = it.stack;
        p.trashItem = it.Clone(); // vanilla's trash slot: replaces what was there (gone for good)
        it.TurnToAir();
        _trashes++;
        ReportTrash(name, count, slot, incoming.Name, $"(inventory full) to pick up {incoming.Name}");
        return true;
    }

    /// <summary>Auto-trash repeats per item within this window are reported once, then counted.</summary>
    public const uint TrashReportTicks = 60 * 60;

    private static readonly RepeatWindow TrashRepeats = new(TrashReportTicks);

    /// <summary>One auto-trash: the first of an item in a <see cref="TrashReportTicks"/> window gets the reflex event
    /// and its own recent line; later ones only update one counted line ("trashed Dirt Block x143 stacks (…) in the
    /// last 52 s") and every 25th sends the event again with the count. Seen in play: digging with Dirt/Mud/Cobweb on
    /// the list fired hundreds of auto_trash events that pushed everything else out of recent events.</summary>
    private static void ReportTrash(string name, int count, int slot, string forWhat, string why)
    {
        uint now = Main.GameUpdateCount;
        var c = TrashRepeats.Note(name, count, now);
        if (c.First || c.Times % 25 == 0)
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "auto_trash", Trashed = name, Count = count, Slot = slot, For = forWhat,
                Times = c.First ? (int?)null : c.Times, WindowItems = c.First ? (long?)null : c.Items, WindowS = c.First ? (int?)null : c.Seconds(now) });
        string line = c.First
            ? $"reflex: trashed {name} x{count} {why}"
            : $"reflex: trashed {name} {c.Times} times ({c.Items} items) in the last {Math.Max(1, c.Seconds(now))} s, last {why}";
        RecentEvents.Log.Upsert("auto_trash:" + name, line);
    }

    /// <summary>For TaskRunner.FinishNote: the noticed items still there and still not fitting, then forget them.</summary>
    public static string? FinishNote()
    {
        var p = Main.LocalPlayer;
        var left = new List<LeftItem>();
        if (p is { active: true })
            foreach (var (i, type) in Noticed)
            {
                var it = Main.item[i];
                if (!it.active || it.type != type || !Blocked(p, i)) continue;
                var (x, y) = EntityReader.TileOf(it);
                left.Add(new LeftItem(it.Name, it.stack, x, y));
            }
        string? note = left.Count > 0 && p != null ? FullInventory.Note(left, Suggest(p)) : null;
        var junk = new Dictionary<string, int>();
        foreach (var (i, type) in Ignored)
        {
            var it = Main.item[i];
            if (!it.active || it.type != type) continue;
            junk[it.Name] = junk.GetValueOrDefault(it.Name) + it.stack;
        }
        if (DigJunk.IgnoredNote(junk) is { } jn) note = note == null ? jn : note + "; " + jn;
        BeginTask();
        return note;
    }

    private static string? Suggest(Player p) => FullInventory.Suggestion(Slots(p), TrashWhenFull);

    public static ItemWorth Traits(Item it) => new(it.Name, it.IsACoin,
        it.healLife > 0 || it.healMana > 0 || (it.buffType > 0 && it.consumable), it.rare,
        ItemID.Sets.BossBag[it.type] || it.questItem);

    /// <summary>Main-inventory slots with their sell values (pick_up_items' "cheapest stacks").</summary>
    public static List<InvSlot> SlotsOf(Player p) => Slots(p);

    private static List<InvSlot> Slots(Player p)
    {
        var list = new List<InvSlot>();
        bool busy = p.itemAnimation > 0 || p.itemTime > 0;
        for (int i = 0; i < FullInventory.MainSlots; i++)
        {
            var it = p.inventory[i];
            if (it == null || it.IsAir) continue;
            list.Add(new InvSlot(i, it.Name, it.stack, it.favorited, FullInventory.IsValuable(Traits(it)),
                it.createTile >= 0 || it.createWall > 0, InUse: busy && i == p.selectedItem, Value: Drops.Value(it)));
        }
        return list;
    }
}

/// <summary>A task's full-inventory rules (dig_shaft, explore): read by <see cref="InventorySpace"/> while it runs.</summary>
public interface IFullInventoryPolicy
{
    /// <summary>Leave the common dug blocks (<see cref="DigJunk"/>) lying when they don't fit, without a note.</summary>
    bool IgnoreJunk { get; }

    /// <summary>Stop (the task reads <see cref="InventorySpace.PauseReason"/>) when a valuable drop doesn't fit.</summary>
    bool PauseWhenFull { get; }

    /// <summary>The tool to call again to go on ("dig_shaft", "explore down").</summary>
    string TaskName { get; }
}
