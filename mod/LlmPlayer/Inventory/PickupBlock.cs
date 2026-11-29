using LlmPlayer.Observe;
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
/// announced once (a sticky recent event), and drop_item without trash warns that vanilla grabs a dropped stone again
/// in passing (fair play: the pickup rules themselves are never changed; trash it or stash it, as a human would).
/// </summary>
public static class PickupBlock
{
    public const string ItemName = "Encumbering Stone";

    public const string Why = "Encumbering Stone in inventory: it blocks ALL item pickups (vanilla). Trash it " +
                              "(drop_item {item: \"Encumbering Stone\", trash: true}) or put it in a chest, then pick up again " +
                              "(a stone merely dropped is picked up again when you walk over it)";

    /// <summary>drop_item's warning for a stone thrown without trash: vanilla grabs it again in passing.</summary>
    public const string DropWarning = "it will be picked up again when you walk over it (and block all pickups again): use trash:true or put it in a chest";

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
            ? "WARNING: took an Encumbering Stone: while it is in the inventory NO item is picked up (trash it with drop_item trash:true, or put it in a chest)"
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
