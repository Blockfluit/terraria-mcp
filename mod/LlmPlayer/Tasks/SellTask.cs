using LlmPlayer.Control;
using LlmPlayer.Core.Npc;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace LlmPlayer.Tasks;

/// <summary>What sell reports in the task's <c>result</c>: coins really gained (inventory coins after minus before).</summary>
public sealed record SellResult(string Npc, string Item, int Sold, int Requested, string Gained, long GainedCopper, string? Stopped);

/// <summary>
/// Sell inventory items to a town NPC, the way a player does: walk within talk range (<see cref="NpcApproach"/>), open
/// its chat (<see cref="TalkToNpcTask.OpenChat"/>) and its shop (as the "Shop" button, like <see cref="BuyTask"/>), then
/// sell each stack through vanilla's shift-click sell, <c>ItemSlot.SellOrTrash</c> (tModLoader 1.4.4) with the shop
/// open: never a favorited item or coins; <c>PlayerLoader.CanSellItem</c>; <c>Player.SellItem</c> pays a fifth of the
/// value after the NPC's happiness factor (<c>GetItemExpectedPrice</c>: 67%..133%; at least 1 copper) into the
/// inventory and fails without paying when the coins don't fit; the sold item goes into the shop's buy-back slots
/// (<c>Chest.AddItemToShop</c>); <c>PlayerLoader.PostSellItem</c>. Selling part of a stack sells a clone holding that
/// part (vanilla: split it onto the cursor, then click the shop), the rest stays. Items worth nothing are refused (the
/// NPC would take them for free). Then shop and chat close. Fails if nothing was sold.
/// </summary>
public sealed class SellTask : IGameTask<GameCtx>
{
    public const int MaxCount = 9999;

    private readonly int _npc, _type, _itemType, _count;
    private readonly string _npcName, _itemName;
    private readonly NpcApproach _approach;

    public string Name => "sell";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }

    /// <param name="count">How many to sell; <c>int.MaxValue</c> = every unsold, unfavorited one.</param>
    public SellTask(NPC npc, int itemType, string itemName, int count)
    {
        _npc = npc.whoAmI;
        _type = npc.type;
        _npcName = npc.GivenOrTypeName;
        _itemType = itemType;
        _itemName = itemName;
        _count = count;
        _approach = new NpcApproach(npc, Name);
    }

    /// <summary>Inventory slots (hotbar and main, 0-49: vanilla's shop sell works on those) holding the item, not favorited.</summary>
    public static IEnumerable<int> SellableSlots(Player p, int type)
    {
        for (int i = 0; i < 50; i++)
        {
            var it = p.inventory[i];
            if (!it.IsAir && it.type == type && !it.favorited) yield return i;
        }
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        var npc = Main.npc[_npc];
        if (!npc.active || npc.type != _type) return Finish(ctx, GameTaskStatus.Failed, $"{_npcName} is gone");

        if (NpcApproach.InRange(p, npc))
        {
            _approach.Cancel(ctx);
            ControlState.Pending = default;
            return Sell(ctx, p, npc);
        }

        var s = _approach.Tick(ctx, out var why);
        Progress = _approach.Progress;
        if (s == GameTaskStatus.Failed) return Finish(ctx, GameTaskStatus.Failed, why ?? $"could not reach {_npcName}");
        return GameTaskStatus.Running;
    }

    public void OnCancel(GameCtx ctx)
    {
        _approach.Cancel(ctx);
        ControlState.Pending = default;
    }

    private GameTaskStatus Sell(GameCtx ctx, Player p, NPC npc)
    {
        TalkToNpcTask.OpenChat(p, npc);
        try
        {
            var shopChest = Main.instance.shop[1];
            var shop = NPCShopDatabase.AllShops.FirstOrDefault(s => s.NpcType == npc.type);
            if (shop == null) return Finish(ctx, GameTaskStatus.Failed, $"{npc.FullName} has no shop to sell to");
            // As Main.OpenShop (the chat's Shop button).
            Main.playerInventory = true;
            Main.stackSplit = 9999;
            Main.npcChatText = "";
            Main.SetNPCShopIndex(1);
            shopChest.SetupShop(shop.FullName, npc);
            SoundEngine.PlaySound(SoundID.MenuTick);

            long before = Utils.CoinsCount(out _, p.inventory);
            int sold = 0;
            string? stopped = null;
            foreach (int slot in SellableSlots(p, _itemType).ToList())
            {
                if (sold >= _count) break;
                var inv = p.inventory[slot];
                int n = Math.Min(inv.stack, _count - sold);
                if (!PlayerLoader.CanSellItem(p, npc, shopChest.item, inv)) { stopped = "a mod refused the sale"; break; }
                Item selling = inv;
                if (n < inv.stack)
                {
                    selling = inv.Clone();
                    selling.stack = n;
                }
                if (!p.SellItem(selling, n)) { stopped = "no room for the coins (or the NPC won't pay for it)"; break; }
                int soldIndex = shopChest.AddItemToShop(selling);
                if (selling == inv) inv.TurnToAir();
                else inv.stack -= n;
                SoundEngine.PlaySound(SoundID.Coins);
                Recipe.FindRecipes();
                if (soldIndex >= 0 && soldIndex < shopChest.item.Length) PlayerLoader.PostSellItem(p, npc, shopChest.item, shopChest.item[soldIndex]);
                sold += n;
            }
            long gained = Utils.CoinsCount(out _, p.inventory) - before;
            if (sold < _count && stopped == null && _count != int.MaxValue) stopped = $"only {sold} unfavorited {_itemName} in the inventory";
            Result = new SellResult(npc.FullName, _itemName, sold, _count == int.MaxValue ? sold : _count, CoinMath.Format(gained), gained, stopped);
            Progress = $"sold {sold}";
            if (sold == 0) return Finish(ctx, GameTaskStatus.Failed, $"sold no {_itemName}: {stopped ?? "none to sell"}");
            Reason = $"sold {sold} {_itemName} to {npc.FullName} for {CoinMath.Format(gained)}" + (stopped != null ? $" ({stopped})" : "");
            return GameTaskStatus.Succeeded;
        }
        finally
        {
            BuyTask.CloseShop(p);
        }
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string reason)
    {
        Reason = reason;
        OnCancel(ctx);
        return status;
    }
}
