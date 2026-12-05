using LlmPlayer.Control;
using LlmPlayer.Core.Npc;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace LlmPlayer.Tasks;

/// <summary>One reforge: the prefix it rolled and what it cost.</summary>
public sealed record ReforgeRoll(string Prefix, string Cost);

/// <summary>What reforge reports in the task's <c>result</c>.</summary>
public sealed record ReforgeResult(string Npc, string Item, string Prefix, List<ReforgeRoll> Rolls, string Spent, string? Stopped);

/// <summary>
/// Reforge an item at the Goblin Tinkerer the way a player does: walk within talk range (<see cref="NpcApproach"/>),
/// open his chat, press "Reforge" (vanilla: inventory open, <c>Main.InReforgeMenu</c>), put the item into the reforge
/// slot (<c>Main.reforgeItem</c>), click the reforge button until the prefix is a wanted one, the budget is spent or
/// the money runs out, then put the item back into the very slot it came from (inventory or accessory slot) and close
/// the menu. Each click mirrors tModLoader 1.4.4's <c>Main.DrawInventory</c> reforge button: price = value × stack,
/// <c>ItemLoader.ReforgePrice</c>, Discount Card, happiness, a third (<see cref="ReforgeRules.Price"/>);
/// <c>CanAfford</c> + <c>ItemLoader.CanReforge</c>, <c>BuyItem</c>, <c>PreReforge</c>, <c>ResetPrefix</c>,
/// <c>Prefix(-2)</c>, <c>PostReforge</c>. Fails if the Goblin can't be reached or not even one reforge was paid.
/// </summary>
public sealed class ReforgeTask : IGameTask<GameCtx>
{
    public const int MaxRolls = 500;

    private readonly int _npc, _type;
    private readonly string _npcName;
    private readonly Item _item;
    private readonly string[] _until;
    private readonly long _budget;
    private readonly NpcApproach _approach;

    public string Name => "reforge";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }

    /// <param name="item">The Item object to reforge (in the inventory or an accessory slot).</param>
    /// <param name="budget">Most copper to spend in all; long.MaxValue = no limit.</param>
    public ReforgeTask(NPC npc, Item item, string[] until, long budget)
    {
        _npc = npc.whoAmI;
        _type = npc.type;
        _npcName = npc.GivenOrTypeName;
        _item = item;
        _until = until;
        _budget = budget;
        _approach = new NpcApproach(npc, Name);
    }

    /// <summary>The prefix's display name, "none" without one.</summary>
    public static string PrefixName(Item it) => it.prefix > 0 ? Lang.prefix[it.prefix].Value : "none";

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        var npc = Main.npc[_npc];
        if (ReforgeRules.AlreadyWanted(PrefixName(_item), _until) is { } done)
        {
            Result = new ReforgeResult(_npcName, _item.Name, PrefixName(_item), new List<ReforgeRoll>(), CoinMath.Format(0), done);
            return Finish(ctx, GameTaskStatus.Succeeded, $"no reforge: {_item.Name} is {done}");
        }
        if (!npc.active || npc.type != _type) return Finish(ctx, GameTaskStatus.Failed, $"{_npcName} is gone");
        if (NpcApproach.InRange(p, npc))
        {
            _approach.Cancel(ctx);
            ControlState.Pending = default;
            return Reforge(ctx, p, npc);
        }
        var s = _approach.Tick(ctx, out var why);
        Progress = _approach.Progress;
        if (s == GameTaskStatus.Failed) return Finish(ctx, GameTaskStatus.Failed, why ?? $"could not reach {_npcName}");
        return GameTaskStatus.Running;
    }

    private GameTaskStatus Reforge(GameCtx ctx, Player p, NPC npc)
    {
        // Where the item is now: an inventory slot or an accessory slot (p.armor 3-9).
        Item[]? arr = null;
        int slot = Array.FindIndex(p.inventory, 0, 58, it => ReferenceEquals(it, _item));
        if (slot >= 0) arr = p.inventory;
        else if ((slot = Array.FindIndex(p.armor, 3, 7, it => ReferenceEquals(it, _item))) >= 0) arr = p.armor;
        if (arr == null || _item.IsAir) return Finish(ctx, GameTaskStatus.Failed, $"{_item.Name} is no longer in the inventory or an accessory slot");

        TalkToNpcTask.OpenChat(p, npc);
        // The chat's "Reforge" button (vanilla Main.GUIChatDrawInner for the Goblin Tinkerer).
        Main.playerInventory = true;
        Main.npcChatText = "";
        Main.InReforgeMenu = true;
        SoundEngine.PlaySound(SoundID.MenuTick);
        // Into the reforge slot.
        Main.reforgeItem = _item;
        arr[slot] = new Item();
        var rolls = new List<ReforgeRoll>();
        long spent = 0;
        string? stopped = null;
        try
        {
            var it = Main.reforgeItem;
            while (true)
            {
                int price = it.value * it.stack;
                bool canDiscount = true;
                if (ItemLoader.ReforgePrice(it, ref price, ref canDiscount))
                    price = ReforgeRules.Price(price, canDiscount && p.discountAvailable, p.currentShoppingSettings.PriceAdjustment);
                if (spent + price > _budget) { stopped = $"budget spent (next costs {CoinMath.Format(price)})"; break; }
                if (!p.CanAfford(price)) { stopped = $"out of money (next costs {CoinMath.Format(price)})"; break; }
                if (!ItemLoader.CanReforge(it)) { stopped = "a mod refused the reforge"; break; }
                p.BuyItem(price);
                ItemLoader.PreReforge(it);
                it.ResetPrefix();
                it.Prefix(-2);
                it.position = p.Center - it.Size / 2f;
                ItemLoader.PostReforge(it);
                PopupText.NewText(PopupTextContext.ItemReforge, it, it.stack, noStack: true);
                SoundEngine.PlaySound(SoundID.Item37);
                spent += price;
                rolls.Add(new ReforgeRoll(PrefixName(it), CoinMath.Format(price)));
                if (_until.Length == 0 || ReforgeRules.Wanted(PrefixName(it), _until)) break;
                if (rolls.Count >= MaxRolls) { stopped = $"{MaxRolls} reforges without a wanted prefix"; break; }
            }
        }
        finally
        {
            // Back where it came from, then close the menu (as closing the inventory).
            arr[slot] = Main.reforgeItem;
            Main.reforgeItem = new Item();
            Main.InReforgeMenu = false;
            BuyTask.CloseShop(p);
        }

        string prefix = PrefixName(_item);
        Result = new ReforgeResult(npc.FullName, _item.Name, prefix, rolls, CoinMath.Format(spent), stopped);
        Progress = $"{rolls.Count} reforges";
        if (rolls.Count == 0) return Finish(ctx, GameTaskStatus.Failed, $"no reforge of {_item.Name}: {stopped}");
        Reason = $"{rolls.Count} reforge(s) for {CoinMath.Format(spent)}: {_item.Name} is now {prefix}" + (stopped != null ? $"; stopped: {stopped}" : "");
        return GameTaskStatus.Succeeded; // the loop ends on a wanted prefix or a stop reason, both reported
    }

    public void OnCancel(GameCtx ctx)
    {
        _approach.Cancel(ctx);
        ControlState.Pending = default;
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string reason)
    {
        Reason = reason;
        OnCancel(ctx);
        return status;
    }
}
