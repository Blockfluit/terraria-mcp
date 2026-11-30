namespace LlmPlayer.Core.Inventory;

/// <summary>
/// The bookkeeping behind the mod's held-item lease (pure, over any slot list): select a hotbar slot, or swap a main
/// inventory item (slot 10+) into the selected hotbar slot, and undo it later.
/// <list type="bullet">
/// <item><see cref="Hold"/> takes the slot the caller picked <b>before</b> any swap of ours (a task that remembers one
/// slot number for its whole run: place, use_item, a weapon): after a swap that slot holds the item we displaced,
/// and "held" still means the item that came from it.</item>
/// <item><see cref="HoldNow"/> takes the slot an item is in <b>now</b> (a fresh scan every tick: the best pickaxe, the
/// build item, the rope). User report: "the bot is sometimes trying to break blocks using an item instead of a
/// pickaxe if it just used that block to get to that place": a walk swapped a block from slot 40 into the selected
/// hotbar slot (the pickaxe went to 40), the next dig looked the pickaxe up at 40 and <see cref="Hold"/> read 40 as
/// "the block's original slot", answered "held" and the walk swung the block at the tile. HoldNow holds the item
/// object found there, whatever swaps came before.</item>
/// </list>
/// Selection only changes while <c>busy</c> is false (vanilla switches items only between uses).
/// </summary>
public sealed class SlotLease<T> where T : class
{
    public const int HotbarSlots = 10;
    private int _originalSelected = -1;
    private int _swapA = -1, _swapB = -1;
    private T? _inA, _inB;

    public bool Active => _originalSelected >= 0;

    /// <summary>Hold the item that was in <paramref name="slot"/> before any swap of ours. True once it is held.</summary>
    public bool Hold(IList<T> inv, ref int selected, int slot, bool busy, Func<T, bool> isEmpty)
    {
        if (slot < 0 || slot >= inv.Count || isEmpty(inv[slot])) return false;
        if (IsHeld(inv, selected, slot)) return true;
        if (busy) return false;
        if (_originalSelected < 0) _originalSelected = selected;
        UndoSwap(inv);
        return Select(inv, ref selected, slot);
    }

    /// <summary>Hold the item that is in <paramref name="slot"/> now (by object, so an earlier swap can't stand in for
    /// it). True once that very item is the held one.</summary>
    public bool HoldNow(IList<T> inv, ref int selected, int slot, bool busy, Func<T, bool> isEmpty)
    {
        if (slot < 0 || slot >= inv.Count || isEmpty(inv[slot])) return false;
        var want = inv[slot];
        if (selected >= 0 && selected < inv.Count && ReferenceEquals(inv[selected], want)) return true;
        if (busy) return false;
        if (_originalSelected < 0) _originalSelected = selected;
        UndoSwap(inv);
        int now = IndexOf(inv, want);
        return now >= 0 && Select(inv, ref selected, now);
    }

    /// <summary>Is the item that was in <paramref name="slot"/> (before any swap of ours) the held item?</summary>
    public bool IsHeld(IList<T> inv, int selected, int slot)
    {
        if (_swapB == slot && _swapA >= 0) return selected == _swapA && ReferenceEquals(inv[_swapA], _inA);
        return selected == slot;
    }

    public void Restore(IList<T> inv, ref int selected)
    {
        if (_originalSelected < 0) return;
        UndoSwap(inv);
        selected = _originalSelected;
        _originalSelected = -1;
    }

    private bool Select(IList<T> inv, ref int selected, int slot)
    {
        if (slot < HotbarSlots)
        {
            selected = slot;
            return true;
        }
        int target = selected is >= 0 and < HotbarSlots ? selected : _originalSelected is >= 0 and < HotbarSlots ? _originalSelected : 0;
        (inv[slot], inv[target]) = (inv[target], inv[slot]);
        _swapA = target;
        _swapB = slot;
        _inA = inv[target];
        _inB = inv[slot];
        selected = target;
        return true;
    }

    /// <summary>Put the hotbar item we parked at <c>_swapB</c> back into its slot <c>_swapA</c>, whatever <c>_swapA</c> holds
    /// now: the item we swapped in, or what replaced it after it was used up (vanilla fills an emptied slot with a new
    /// item object: a picked-up Flipper Potion, a stack of torches). Seen in play (player #12): torches swapped into
    /// hotbar slot 0 ran out, a pickup landed in slot 0, the old "both still in place" check failed and the Nightmare
    /// Pickaxe stayed in slot 40 for good. Only skipped when the parked item itself moved (the player rearranged).</summary>
    private void UndoSwap(IList<T> inv)
    {
        if (_swapA < 0) return;
        if (ReferenceEquals(inv[_swapB], _inB))
            (inv[_swapA], inv[_swapB]) = (inv[_swapB], inv[_swapA]);
        _swapA = _swapB = -1;
        _inA = _inB = null;
    }

    private static int IndexOf(IList<T> inv, T item)
    {
        for (int i = 0; i < inv.Count; i++)
            if (ReferenceEquals(inv[i], item)) return i;
        return -1;
    }
}
