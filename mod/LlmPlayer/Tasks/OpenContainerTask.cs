using LlmPlayer.Core.Interact;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Tasks;
using Terraria;
using Terraria.UI;

namespace LlmPlayer.Tasks;

/// <summary>What use_item reports after opening containers: how many, and the inventory change per item name.</summary>
public sealed record OpenResult(string Item, int Opened, int Requested, List<ItemDelta> Gained);

/// <summary>
/// use_item on an item vanilla opens with a right click in the inventory (<c>ItemLoader.CanRightClick</c>: crates,
/// Treasure Bags, Goodie / Herb Bags, Lock Boxes, presents, …): one inventory right click per open through vanilla's own
/// <c>ItemSlot.RightClick</c> (context 0 → <c>TryOpenContainer</c> / <c>ItemLoader.RightClick</c>), one every
/// <see cref="ClickTicks"/> like a player clicking again. The loot spawns at the player as the game does and is picked
/// up by the usual grab; after <see cref="PickupTicks"/> the result lists the inventory change.
/// </summary>
public sealed class OpenContainerTask : IGameTask<GameCtx>
{
    public const int ClickTicks = 10, PickupTicks = 45;

    private readonly int _type, _count;
    private readonly string _name;
    private readonly List<SlotItem> _before;
    private int _opened, _wait, _settle = -1;
    private string? _stopped;

    public string Name => "use_item";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }

    public OpenContainerTask(Player p, int slot, int count)
    {
        _type = p.inventory[slot].type;
        _name = p.inventory[slot].Name;
        _count = count;
        _before = CollectTask.InventorySnapshot(p);
        Progress = $"opening {_name} 0/{_count}";
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (_settle >= 0)
            return ++_settle < PickupTicks ? GameTaskStatus.Running : Finish(p);
        if (_wait > 0 || p.itemAnimation > 0) { _wait--; return GameTaskStatus.Running; } // vanilla ignores right clicks mid-use
        int slot = Array.FindIndex(p.inventory, 0, 58, it => !it.IsAir && it.type == _type);
        if (slot < 0) return Stop(p, $"no {_name} left");
        int stack = p.inventory[slot].stack;
        bool mr = Main.mouseRight, mrr = Main.mouseRightRelease;
        Main.mouseRight = Main.mouseRightRelease = true; // one fresh right click on the slot
        try { ItemSlot.RightClick(p.inventory, 0, slot); }
        finally { Main.mouseRight = mr; Main.mouseRightRelease = mrr; }
        var now = p.inventory[slot];
        if (!now.IsAir && now.type == _type && now.stack >= stack) return Stop(p, ContainerOpen.NotOpened(_name));
        _opened++;
        _wait = ClickTicks;
        Progress = $"opening {_name} {_opened}/{_count}";
        if (_opened >= _count) _settle = 0;
        return GameTaskStatus.Running;
    }

    /// <summary>Can't open more: fail if nothing was opened, else let the loot already out be picked up first.</summary>
    private GameTaskStatus Stop(Player p, string why)
    {
        _stopped = why;
        if (_opened == 0) return Finish(p);
        _settle = 0;
        return GameTaskStatus.Running;
    }

    private GameTaskStatus Finish(Player p)
    {
        var delta = InteractMath.Diff(_before, CollectTask.InventorySnapshot(p));
        Result = new OpenResult(_name, _opened, _count, delta);
        if (_opened == 0) { Reason = _stopped; return GameTaskStatus.Failed; }
        Reason = ContainerOpen.Summary(_name, _opened, delta) + (_stopped != null ? $" (stopped: {_stopped})" : "");
        return GameTaskStatus.Succeeded;
    }

    public void OnCancel(GameCtx ctx) { }
}
