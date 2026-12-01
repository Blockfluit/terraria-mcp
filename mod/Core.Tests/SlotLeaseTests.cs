using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class SlotLeaseTests
{
    private sealed class It(string name)
    {
        public string Name { get; } = name;
        public override string ToString() => Name;
    }

    private static readonly It Air = new("air");
    private static bool Empty(It i) => ReferenceEquals(i, Air);

    private static It[] Inventory(out It pick, out It block)
    {
        var inv = Enumerable.Range(0, 58).Select(_ => Air).ToArray();
        pick = inv[2] = new It("Gold Pickaxe");
        block = inv[40] = new It("Dirt Block");
        return inv;
    }

    [Fact]
    public void AWeaponParkedByAThrownStackThatRanOut_IsHeldAgainByHoldNow()
    {
        // Instance 0, third Wall of Flesh fight: the Musket was held in hotbar slot 0; the Grenades (slot 30) were
        // swapped in (the Musket went to 30), threw until the stack was used up (vanilla turns the same item object to
        // air), then the weapons list went on with the Musket, found at 30. Hold(30) answered "held" for the empty
        // hand (30 = the Grenades' original slot) and the Musket never fired; HoldNow(30) puts it back in hand.
        var used = new HashSet<It>();
        bool Gone(It i) => ReferenceEquals(i, Air) || used.Contains(i);
        var inv = Enumerable.Range(0, 58).Select(_ => Air).ToArray();
        var musket = inv[0] = new It("Musket");
        var grenades = inv[30] = new It("Grenade");
        int sel = 0;
        var lease = new SlotLease<It>();
        Assert.True(lease.HoldNow(inv, ref sel, 30, false, Gone));
        Assert.Same(grenades, inv[sel]);
        Assert.Same(musket, inv[30]);
        used.Add(grenades); // the last one thrown
        Assert.True(lease.Hold(inv, ref sel, 30, false, Gone)); // the bug: "held", with the empty stack in hand
        Assert.NotSame(musket, inv[sel]);
        Assert.True(lease.HoldNow(inv, ref sel, 30, false, Gone));
        Assert.Same(musket, inv[sel]);
    }

    [Fact]
    public void FreshScanAfterABlockSwap_HoldsThePickaxe_NotTheBlock()
    {
        // The user report: a walk swapped a block from slot 40 into the selected hotbar slot 2 (the pickaxe went to 40);
        // the next dig found the pickaxe at 40. Hold(40) reads 40 as the block's original slot and says "held";
        // HoldNow(40) holds the pickaxe.
        var inv = Inventory(out var pick, out var block);
        int sel = 2;
        var lease = new SlotLease<It>();
        Assert.True(lease.Hold(inv, ref sel, 40, false, Empty));
        Assert.Same(block, inv[sel]);
        Assert.Same(pick, inv[40]);

        // (the old behaviour, kept for callers that remember one slot: "40" still means the block)
        Assert.True(lease.IsHeld(inv, sel, 40));

        Assert.True(lease.HoldNow(inv, ref sel, 40, false, Empty));
        Assert.Same(pick, inv[sel]);
        Assert.Same(block, inv[40]); // the swap was undone, the pickaxe is back in its hotbar slot
    }

    [Fact]
    public void Restore_PutsTheHotbarItemBack_WhenTheSwappedInStackRanOutAndAPickupTookItsSlot()
    {
        // Player #12: torches from slot 40 were swapped into hotbar slot 0 (the pickaxe went to 40), they ran out, a
        // picked-up Flipper Potion (a new item object) filled slot 0, and the restore left the pickaxe in slot 40.
        var inv = Enumerable.Range(0, 58).Select(_ => Air).ToArray();
        var pick = inv[0] = new It("Nightmare Pickaxe");
        var torch = inv[40] = new It("Torch");
        int sel = 0;
        var lease = new SlotLease<It>();
        Assert.True(lease.HoldNow(inv, ref sel, 40, false, Empty));
        Assert.Same(torch, inv[0]);
        var potion = new It("Flipper Potion");
        inv[0] = potion; // the torches ran out and a pickup filled the slot
        lease.Restore(inv, ref sel);
        Assert.Same(pick, inv[0]);
        Assert.Same(potion, inv[40]);
        Assert.Equal(0, sel);
    }

    [Fact]
    public void Restore_PutsTheHotbarItemBack_WhenTheSwappedInStackRanOut()
    {
        var inv = Enumerable.Range(0, 58).Select(_ => Air).ToArray();
        var pick = inv[0] = new It("Nightmare Pickaxe");
        inv[40] = new It("Torch");
        int sel = 0;
        var lease = new SlotLease<It>();
        lease.HoldNow(inv, ref sel, 40, false, Empty);
        inv[0] = Air; // used up (slot left empty)
        lease.Restore(inv, ref sel);
        Assert.Same(pick, inv[0]);
        Assert.Same(Air, inv[40]);
    }

    [Fact]
    public void Restore_LeavesThingsAlone_WhenTheParkedItemWasMoved()
    {
        var inv = Enumerable.Range(0, 58).Select(_ => Air).ToArray();
        var pick = inv[0] = new It("Nightmare Pickaxe");
        var torch = inv[40] = new It("Torch");
        int sel = 0;
        var lease = new SlotLease<It>();
        lease.HoldNow(inv, ref sel, 40, false, Empty);
        (inv[40], inv[12]) = (inv[12], inv[40]); // the player moved the pickaxe on purpose
        lease.Restore(inv, ref sel);
        Assert.Same(torch, inv[0]);
        Assert.Same(pick, inv[12]);
    }

    [Fact]
    public void HoldNow_WaitsForTheSwingToEnd()
    {
        var inv = Inventory(out var pick, out _);
        int sel = 2;
        var lease = new SlotLease<It>();
        lease.Hold(inv, ref sel, 40, false, Empty);
        Assert.False(lease.HoldNow(inv, ref sel, 40, busy: true, Empty));
        Assert.NotSame(pick, inv[sel]);
    }

    [Fact]
    public void HoldNow_ThenRestore_PutsEverythingBack()
    {
        var inv = Inventory(out var pick, out var block);
        int sel = 5;
        var lease = new SlotLease<It>();
        Assert.True(lease.HoldNow(inv, ref sel, 40, false, Empty)); // block into hotbar 5
        Assert.Same(block, inv[5]);
        Assert.True(lease.HoldNow(inv, ref sel, 2, false, Empty)); // the pickaxe (hotbar): swap undone first
        Assert.Equal(2, sel);
        Assert.Same(block, inv[40]);
        lease.Restore(inv, ref sel);
        Assert.Equal(5, sel);
        Assert.Same(pick, inv[2]);
    }

    [Fact]
    public void Hold_StaleSlot_KeepsTheItemItPicked()
    {
        // place / use_item remember the slot: after the swap "40" still means the block (unchanged behaviour).
        var inv = Inventory(out _, out var block);
        int sel = 2;
        var lease = new SlotLease<It>();
        Assert.True(lease.Hold(inv, ref sel, 40, false, Empty));
        Assert.True(lease.Hold(inv, ref sel, 40, false, Empty));
        Assert.Same(block, inv[sel]);
    }

    [Fact]
    public void ToolRule_BreakingSwings_NeedTheTool_NeverAPlaceable()
    {
        Assert.Equal(ToolNeed.Pickaxe, ToolRule.ForStep(MoveKind.Dig, false, false));
        Assert.Equal(ToolNeed.Axe, ToolRule.ForStep(MoveKind.Dig, true, false));
        Assert.Equal(ToolNeed.Rope, ToolRule.ForStep(MoveKind.RopeDown, false, false));
        Assert.Equal(ToolNeed.Pickaxe, ToolRule.ForStep(MoveKind.RopeDown, false, true));
        Assert.Equal(ToolNeed.Build, ToolRule.ForStep(MoveKind.BuildDown, false, false));
        Assert.Equal(ToolNeed.None, ToolRule.ForStep(MoveKind.Walk, false, false));

        Assert.True(ToolRule.MaySwing(ToolNeed.Pickaxe, 55, 0, 0, placeable: false));
        Assert.False(ToolRule.MaySwing(ToolNeed.Pickaxe, 0, 0, 0, placeable: true)); // the dirt block
        Assert.False(ToolRule.MaySwing(ToolNeed.Axe, 55, 0, 0, false));
        Assert.True(ToolRule.MaySwing(ToolNeed.Build, 0, 0, 0, placeable: true));
    }
}
