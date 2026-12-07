using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Inventory;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Real game: auto-defend's Wooden Arrows ran out and it went on with Flaming Arrows (197 -> 40 in one trip).
/// A chosen ammo is the only one fired while some is left; it warns early, then fires other unreserved ammo of the
/// class, then falls back to a weapon, and says so.</summary>
public class AmmoGuardTests
{
    private const int Arrow = 40, Bullet = 97;
    private const int WoodenArrow = 40, FlamingArrow = 41, JestersArrow = 51, MusketBall = 97;

    private static AmmoSlot[] Inv(params (int Slot, int Ammo, int Item, int Stack)[] items)
    {
        var a = new AmmoSlot[AmmoOrder.SearchedSlots];
        foreach (var (slot, ammo, item, stack) in items) a[slot] = new AmmoSlot(ammo, item, stack);
        return a;
    }

    private static WeaponCandidate Bow(int slot, bool usable = true, int damage = 20) =>
        new(slot, damage, 20, 20, 0, 4, true, false, WeaponStyle.Ranged, 7f, 15f, usable);

    private static WeaponCandidate Sword(int slot, int damage = 12) =>
        new(slot, damage, 20, 20, 0, 4, true, false, WeaponStyle.Melee, 0f, 4f, true);

    [Fact]
    public void Count_SumsEveryStackOfTheItem()
    {
        var inv = Inv((54, Arrow, WoodenArrow, 30), (12, Arrow, WoodenArrow, 15), (55, Arrow, FlamingArrow, 197));
        Assert.Equal(45, AmmoOrder.Count(inv, WoodenArrow));
        Assert.Equal(197, AmmoOrder.Count(inv, FlamingArrow));
        Assert.Equal(0, AmmoOrder.Count(inv, JestersArrow));
    }

    [Fact]
    public void StrictSpare_EveryOtherAmmoOfTheClass_PlusReserved_NotOtherClasses()
    {
        var inv = Inv((54, Arrow, WoodenArrow, 3), (55, Arrow, FlamingArrow, 197), (20, Arrow, JestersArrow, 50), (56, Bullet, MusketBall, 100));
        var spare = new HashSet<int> { 999 };
        AmmoOrder.StrictSpare(inv, Arrow, WoodenArrow, new[] { 123 }, spare);
        Assert.Equal(new HashSet<int> { FlamingArrow, JestersArrow, 123 }, spare); // cleared first, bullets untouched
        // With the chosen ammo gone, nothing of the class is left to fire: the bow is out of ammo for auto-defend.
        var gone = Inv((55, Arrow, FlamingArrow, 197));
        AmmoOrder.StrictSpare(gone, Arrow, WoodenArrow, Array.Empty<int>(), spare);
        Assert.Equal(-1, AmmoOrder.PickSparing(gone, Arrow, spare, cheapest: true));
    }

    [Fact]
    public void Watch_WarnsOnceBelowThreshold_ThenOut_ThenBack()
    {
        var w = new AmmoWatch(50);
        Assert.Equal(AmmoWatchEvent.None, w.Update(197));
        Assert.False(w.Low);
        Assert.Equal(AmmoWatchEvent.Low, w.Update(49));
        Assert.True(w.Low);
        Assert.Equal(AmmoWatchEvent.None, w.Update(30)); // once per dip
        Assert.Equal(AmmoWatchEvent.Out, w.Update(0));
        Assert.True(w.Out);
        Assert.False(w.Low);
        Assert.Equal(AmmoWatchEvent.None, w.Update(0)); // once per run-out
        Assert.Equal(AmmoWatchEvent.Back, w.Update(20));
        Assert.True(w.Low);
        Assert.Equal(AmmoWatchEvent.None, w.Update(10)); // came back low: Back said it, no extra Low
        Assert.Equal(AmmoWatchEvent.None, w.Update(120)); // re-armed
        Assert.Equal(AmmoWatchEvent.Low, w.Update(40));
    }

    [Fact]
    public void Watch_StartsLowOrOut_SaysSoAtOnce()
    {
        Assert.Equal(AmmoWatchEvent.Low, new AmmoWatch().Update(12));
        Assert.Equal(AmmoWatchEvent.Out, new AmmoWatch().Update(0));
        var w = new AmmoWatch();
        Assert.False(w.Low || w.Out); // nothing seen yet
    }

    [Fact]
    public void PickDefend_FallbackWeaponFirst_ThenBestMelee_ThenAny()
    {
        var strongBow = Bow(3, damage: 80);
        var sword = Sword(5);
        var otherSword = Sword(7, damage: 30);
        // The LLM's fallback_weapon wins even over a stronger sword.
        Assert.Equal(5, WeaponFallback.PickDefend(new[] { strongBow, sword, otherSword }, fallbackSlot: 5)!.Value.Slot);
        // No fallback_weapon: the best melee weapon, not the stronger ranged one (that would need ammo).
        Assert.Equal(7, WeaponFallback.PickDefend(new[] { strongBow, sword, otherSword })!.Value.Slot);
        // An unusable fallback_weapon is skipped.
        Assert.Equal(7, WeaponFallback.PickDefend(new[] { Bow(2, usable: false), sword, otherSword }, fallbackSlot: 2)!.Value.Slot);
        // No melee: the best of any style.
        Assert.Equal(3, WeaponFallback.PickDefend(new[] { strongBow, Bow(4, damage: 10) })!.Value.Slot);
        Assert.Null(WeaponFallback.PickDefend(new[] { Bow(2, usable: false) }));
    }

    [Fact]
    public void Messages()
    {
        Assert.Equal("auto-defend: Wooden Arrow ran out, using Copper Broadsword", AmmoWatch.OutMessage("Wooden Arrow", "Copper Broadsword"));
        Assert.StartsWith("auto-defend: Wooden Arrow ran out and no other weapon is usable", AmmoWatch.OutMessage("Wooden Arrow", null));
        Assert.StartsWith("auto-defend: only 37 Wooden Arrow left (below 50)", AmmoWatch.LowMessage("Wooden Arrow", 37, 50));
        Assert.Equal("auto-defend: Wooden Arrow restocked (99), back to Wooden Bow", AmmoWatch.BackMessage("Wooden Arrow", 99, "Wooden Bow"));
        string stop = AmmoWatch.AttackOutReason("Jester's Arrow", "arrow");
        Assert.StartsWith("Jester's Arrow ran out and no other unreserved arrow is left", stop);
    }

    /// <summary>Real death 2026-12-07: Chlorophyte Bullets ran out mid-Moon Lord with 1179 Musket Balls in the pack.</summary>
    [Fact]
    public void RunOutAlternative_OtherUnreservedAmmoOfTheClass_OnlyOnceTheNamedOneIsGone()
    {
        const int Chloro = 1179;
        var reserved = new HashSet<int>();
        var left = Inv((54, Bullet, Chloro, 5), (20, Bullet, MusketBall, 1179));
        Assert.Equal(-1, AmmoOrder.RunOutAlternative(left, Bullet, Chloro, reserved, cheapest: false));
        var gone = Inv((20, Bullet, MusketBall, 1179), (55, Arrow, WoodenArrow, 99));
        Assert.Equal(20, AmmoOrder.RunOutAlternative(gone, Bullet, Chloro, reserved, cheapest: false));
        Assert.Equal(-1, AmmoOrder.RunOutAlternative(gone, Bullet, Chloro, new HashSet<int> { MusketBall }, cheapest: false));
        Assert.Equal(-1, AmmoOrder.RunOutAlternative(Inv((55, Arrow, WoodenArrow, 99)), Bullet, Chloro, reserved, cheapest: true));
    }
}

public class DigJunkTests
{
    [Theory]
    [InlineData("Mud Block")]
    [InlineData("sand block")]
    [InlineData("Silt Block")]
    [InlineData("Ash Block")]
    [InlineData("Cobweb")]
    [InlineData("Dirt Block")]
    [InlineData("Stone Block")]
    public void CommonDugBlocks_AreJunk(string name) => Assert.True(DigJunk.IsJunk(name));

    [Theory]
    [InlineData("Iron Ore")]
    [InlineData("Ruby")]
    [InlineData("Obsidian")]
    [InlineData("Life Crystal")]
    [InlineData("Wood")]
    [InlineData("Torch")]
    public void OtherItems_AreNot(string name) => Assert.False(DigJunk.IsJunk(name));

    [Fact]
    public void Decide_IgnoreJunk_PauseOnlyForValuables()
    {
        var mud = new ItemWorth("Mud Block");
        var ore = new ItemWorth("Iron Ore");
        var gel = new ItemWorth("Gel");
        Assert.Equal(FullDropAction.Ignore, DigJunk.Decide(mud, ignoreJunk: true, pauseOnValuable: true));
        Assert.Equal(FullDropAction.Note, DigJunk.Decide(mud, ignoreJunk: false, pauseOnValuable: true));
        Assert.Equal(FullDropAction.Pause, DigJunk.Decide(ore, ignoreJunk: true, pauseOnValuable: true));
        Assert.Equal(FullDropAction.Note, DigJunk.Decide(ore, ignoreJunk: true, pauseOnValuable: false));
        Assert.Equal(FullDropAction.Note, DigJunk.Decide(gel, ignoreJunk: true, pauseOnValuable: true)); // not junk, not valuable
        // A rare junk-named item (above white rarity) is never ignored.
        Assert.Equal(FullDropAction.Pause, DigJunk.Decide(new ItemWorth("Mud Block", Rarity: 1), true, true));
    }

    [Fact]
    public void PauseReason_NamesItem_CheapestStacks_AndHowToGoOn()
    {
        string r = DigJunk.PauseReason(new LeftItem("Iron Ore", 3, 100, 400, 30), new[] { "Dirt Block 250 (0 c, slot 12)" }, "dig_shaft");
        Assert.Equal("inventory full: Iron Ore x3 (30 c, rarity 0) at (100,400) not picked up (paused so it isn't lost); cheapest stacks: Dirt Block 250 (0 c, slot 12); " +
                     "free a slot (drop_item {item, trash: true}, or list junk in set_reflexes trash_when_full), pick_up_items it, then dig_shaft again to go on", r);
    }

    [Fact]
    public void IgnoredNote_BiggestFirst_Capped()
    {
        Assert.Null(DigJunk.IgnoredNote(new Dictionary<string, int>()));
        var d = new Dictionary<string, int> { ["Sand Block"] = 40, ["Mud Block"] = 120, ["Cobweb"] = 1, ["Ash Block"] = 5, ["Silt Block"] = 2 };
        Assert.Equal("junk left on the ground (inventory (nearly) full, ignore_junk): Mud Block x120, Sand Block x40, Ash Block x5, Silt Block x2 (+1 more)",
            DigJunk.IgnoredNote(d));
    }

    [Fact]
    public void LeaveOnGround_OnlyNewSlotJunk_WhenFiveOrFewerFree()
    {
        var mud = new ItemWorth("Mud Block");
        Assert.True(DigJunk.LeaveOnGround(mud, true, 5, false));
        Assert.False(DigJunk.LeaveOnGround(mud, true, 6, false));  // room to spare
        Assert.False(DigJunk.LeaveOnGround(mud, true, 1, true));   // stacks onto the Mud carried
        Assert.False(DigJunk.LeaveOnGround(mud, false, 0, false)); // ignore_junk off
        Assert.False(DigJunk.LeaveOnGround(new ItemWorth("Gold Ore"), true, 0, false));
    }

    [Fact]
    public void Overkill_CoveredOnlyWhenShotsInFlightKill()
    {
        Assert.False(Overkill.Covered(100, 20, new[] { 48, 48 }));   // 2 x 38 = 76 < 100
        Assert.True(Overkill.Covered(100, 20, new[] { 48, 48, 48 })); // 114 >= 100
        Assert.False(Overkill.Covered(10, 0, Array.Empty<int>()));
        Assert.True(Overkill.Covered(2, 99, new[] { 5, 5 }));         // at least 1 a hit
    }
}
