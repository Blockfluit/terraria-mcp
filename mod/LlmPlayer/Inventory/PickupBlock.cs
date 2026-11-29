using LlmPlayer.Control;
using LlmPlayer.Core.Control;
using LlmPlayer.Observe;
using LlmPlayer.Tasks;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace LlmPlayer.Inventory;

/// <summary>
/// The Encumbering Stone: while it lies in the inventory vanilla picks up NO item (only hearts, stars and the other
/// <c>ItemID.Sets.IgnoresEncumberingStone</c> pickups). Seen in the real game (it came out of a chest with Loot All):
/// get_state showed the drops as "needs a free slot" with free slots, pick_up_items returned pickedUp [] with no
/// reason, and after drop_item the stone was grabbed again by walking past it; ~10 minutes lost. So: get_state flags
/// it (<c>pickupsBlocked</c>), nearbyDrops' <c>fits</c> says so, pick_up_items fails with the reason, taking it is
/// announced once (a sticky recent event), and a stone the AI threw away on purpose (drop_item) is not grabbed again
/// while the AI drives (<see cref="ThrownStone"/>).
/// </summary>
public static class PickupBlock
{
    public const string ItemName = "Encumbering Stone";

    public const string Why = "Encumbering Stone in inventory: it blocks ALL item pickups (vanilla). Put it in a chest, trash it " +
                              "(drop_item {item: \"Encumbering Stone\", trash: true}) or drop it (drop_item), then pick up again";

    /// <summary>The stone is in the inventory (any of the 58 slots vanilla checks).</summary>
    public static bool Active(Player p)
    {
        for (int i = 0; i < 58; i++)
            if (p.inventory[i] is { IsAir: false } it && it.type == ItemID.EncumberingStone) return true;
        return false;
    }

    /// <summary>Vanilla won't pick this dropped item up because of the stone.</summary>
    public static bool Blocks(Player p, Item it) => !ItemID.Sets.IgnoresEncumberingStone[it.type] && Active(p);

    /// <summary>The note for a task that just took the stone (loot_chest), or null.</summary>
    public static string? TookNote(IEnumerable<string> names) =>
        names.Any(n => string.Equals(n, ItemName, StringComparison.OrdinalIgnoreCase))
            ? "WARNING: took an Encumbering Stone: while it is in the inventory NO item is picked up (stash, trash or drop it)"
            : null;
}

/// <summary>Announces the stone once when it enters the inventory (a sticky recent event and a reflex event).</summary>
public sealed class PickupBlockPlayer : ModPlayer
{
    private bool _had;

    public override void OnEnterWorld() => _had = PickupBlock.Active(Player);

    public override void PostUpdate()
    {
        if (Player.whoAmI != Main.myPlayer) return;
        bool has = PickupBlock.Active(Player);
        if (has && !_had)
        {
            RecentEvents.Add("pickups blocked: " + PickupBlock.Why, sticky: true);
            LlmPlayer.Bridge.BridgeSystem.Emit(LlmPlayer.Bridge.EventNames.Reflex, new { Kind = "pickups_blocked", Item = PickupBlock.ItemName, Message = PickupBlock.Why });
        }
        _had = has;
    }
}

/// <summary>An Encumbering Stone the AI threw away on purpose (drop_item puts it on <see cref="PickUpTask"/>'s ignore
/// list) is not grabbed again while the AI drives: vanilla pulls in whatever lies in grab range, so the next walk past
/// it took it back and silently blocked every pickup again (seen 3 times in a row in the real game). The user's own
/// play is untouched.</summary>
public sealed class ThrownStone : GlobalItem
{
    public override bool AppliesToEntity(Item entity, bool lateInstantiation) => entity.type == ItemID.EncumberingStone;

    public override bool CanPickup(Item item, Player player)
    {
        if (player.whoAmI != Main.myPlayer || ControlState.Driver != Driver.Ai) return true;
        int i = item.whoAmI;
        if (i < 0 || i >= Main.maxItems || !ReferenceEquals(Main.item[i], item)) i = Array.IndexOf(Main.item, item);
        return i < 0 || !PickUpTask.IsIgnored(i);
    }
}
