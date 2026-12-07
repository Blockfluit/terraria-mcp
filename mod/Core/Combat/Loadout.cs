namespace LlmPlayer.Core.Combat;

/// <summary>One inventory slot as ammo ordering sees it. <see cref="AmmoType"/> = the item's ammo class (Terraria's
/// <c>Item.ammo</c>, 0 = not ammo), <see cref="ItemType"/> = which item it is, <see cref="Value"/> = what one costs
/// (the item's value; 0 for ammo that is never used up, e.g. an Endless Quiver). Empty slots: all zero.</summary>
public readonly record struct AmmoSlot(int AmmoType, int ItemType, int Stack, int Value = 0)
{
    public bool Matches(int useAmmo) => useAmmo > 0 && AmmoType == useAmmo && Stack > 0;
}

public enum AmmoPlanKind
{
    /// <summary>The wanted ammo is already the stack vanilla fires first.</summary>
    Ready,
    /// <summary>Swap slots <see cref="AmmoPlan.A"/> (the stack fired first now) and <see cref="AmmoPlan.B"/> (the wanted one).</summary>
    Swap,
    /// <summary>None of the wanted ammo left.</summary>
    Missing,
    /// <summary>The wanted item doesn't fit the weapon (different ammo class).</summary>
    WrongAmmo,
}

public readonly record struct AmmoPlan(AmmoPlanKind Kind, int A = -1, int B = -1);

/// <summary>
/// Which ammo a weapon fires: vanilla (<c>Player.ChooseAmmo</c>) takes the first stack of the weapon's ammo class in
/// the ammo slots 54-57, then in the inventory 0-53. To fire a particular ammo, swap its stack with that first one.
/// </summary>
public static class AmmoOrder
{
    public const int AmmoSlotsStart = 54, AmmoSlotsEnd = 58, SearchedSlots = 58;

    /// <summary>The slots in the order vanilla looks for ammo.</summary>
    public static IEnumerable<int> VanillaOrder(int slots = SearchedSlots)
    {
        for (int i = AmmoSlotsStart; i < Math.Min(AmmoSlotsEnd, slots); i++) yield return i;
        for (int i = 0; i < Math.Min(AmmoSlotsStart, slots); i++) yield return i;
    }

    /// <summary>The slot whose ammo the weapon fires next, or -1.</summary>
    public static int FirstUsed(IReadOnlyList<AmmoSlot> inv, int useAmmo)
    {
        foreach (int i in VanillaOrder(inv.Count))
            if (inv[i].Matches(useAmmo)) return i;
        return -1;
    }

    /// <summary>The first slot (vanilla order) holding <paramref name="itemType"/> with a stack left, or -1.</summary>
    public static int FirstOfType(IReadOnlyList<AmmoSlot> inv, int itemType)
    {
        foreach (int i in VanillaOrder(inv.Count))
            if (inv[i].ItemType == itemType && inv[i].Stack > 0) return i;
        return -1;
    }

    /// <summary>What to do so a weapon using <paramref name="useAmmo"/> fires <paramref name="itemType"/> next.</summary>
    public static AmmoPlan Plan(IReadOnlyList<AmmoSlot> inv, int useAmmo, int itemType)
    {
        int want = FirstOfType(inv, itemType);
        if (want < 0) return new AmmoPlan(AmmoPlanKind.Missing);
        if (inv[want].AmmoType != useAmmo) return new AmmoPlan(AmmoPlanKind.WrongAmmo);
        int first = FirstUsed(inv, useAmmo);
        return first == want ? new AmmoPlan(AmmoPlanKind.Ready) : new AmmoPlan(AmmoPlanKind.Swap, first, want);
    }

    /// <summary>
    /// Ammo choice that spares the reserved ammo (set_reflexes <c>reserve_ammo</c>, e.g. Jester's Arrows kept for a
    /// boss): the matching stacks whose item isn't in <paramref name="reserved"/>; with <paramref name="cheapest"/> the
    /// one with the lowest <see cref="AmmoSlot.Value"/> (ties: vanilla order), else the first in vanilla order.
    /// Ready / Swap (A = the stack fired first now, B = the pick) as <see cref="Plan"/>; Missing = only reserved ammo
    /// (or none) is left. Auto-defend uses it with cheapest = true, attack without a chosen ammo with false.
    /// </summary>
    public static AmmoPlan PlanSparing(IReadOnlyList<AmmoSlot> inv, int useAmmo, IReadOnlyCollection<int> reserved, bool cheapest)
    {
        int pick = PickSparing(inv, useAmmo, reserved, cheapest);
        if (pick < 0) return new AmmoPlan(AmmoPlanKind.Missing);
        int first = FirstUsed(inv, useAmmo);
        return first == pick ? new AmmoPlan(AmmoPlanKind.Ready) : new AmmoPlan(AmmoPlanKind.Swap, first, pick);
    }

    /// <summary>The slot <see cref="PlanSparing"/> picks, or -1 (nothing but reserved ammo).</summary>
    public static int PickSparing(IReadOnlyList<AmmoSlot> inv, int useAmmo, IReadOnlyCollection<int> reserved, bool cheapest)
    {
        int pick = -1;
        foreach (int i in VanillaOrder(inv.Count))
        {
            var s = inv[i];
            if (!s.Matches(useAmmo) || reserved.Contains(s.ItemType)) continue;
            if (!cheapest) return i;
            if (pick < 0 || s.Value < inv[pick].Value) pick = i;
        }
        return pick;
    }

    /// <summary>The stack to fire once the named ammo <paramref name="chosenType"/> is gone: another unreserved ammo of
    /// its class (as <see cref="PickSparing"/>), or -1 (some of the named one is left, or nothing else). Real death
    /// 2026-12-07: Chlorophyte Bullets ran out mid-Moon Lord with 1179 Musket Balls in the pack and auto-defend switched
    /// to the Nimbus Rod.</summary>
    public static int RunOutAlternative(IReadOnlyList<AmmoSlot> inv, int ammoClass, int chosenType, IReadOnlyCollection<int> reserved, bool cheapest) =>
        Count(inv, chosenType) > 0 ? -1 : PickSparing(inv, ammoClass, reserved, cheapest);

    /// <summary>How many of <paramref name="itemType"/> there are in all searched slots.</summary>
    public static int Count(IReadOnlyList<AmmoSlot> inv, int itemType)
    {
        int n = 0;
        foreach (int i in VanillaOrder(inv.Count))
            if (inv[i].ItemType == itemType && inv[i].Stack > 0) n += inv[i].Stack;
        return n;
    }

    /// <summary>
    /// The ammo a loadout with a chosen ammo must not fire: <paramref name="reserved"/> plus every other item of the
    /// chosen one's class in the inventory (strict: the chosen ammo or none, never a silent switch to other ammo).
    /// Written into <paramref name="into"/> (cleared first).
    /// </summary>
    public static void StrictSpare(IReadOnlyList<AmmoSlot> inv, int ammoClass, int chosenType, IEnumerable<int> reserved, HashSet<int> into)
    {
        into.Clear();
        foreach (int r in reserved) into.Add(r);
        foreach (int i in VanillaOrder(inv.Count))
            if (inv[i].Matches(ammoClass) && inv[i].ItemType != chosenType) into.Add(inv[i].ItemType);
    }

    /// <summary>Other ammo the weapon would fire instead (the first matching stack of a different item), or -1.</summary>
    public static int Alternative(IReadOnlyList<AmmoSlot> inv, int useAmmo, int notItemType)
    {
        foreach (int i in VanillaOrder(inv.Count))
            if (inv[i].Matches(useAmmo) && inv[i].ItemType != notItemType) return i;
        return -1;
    }
}

/// <summary>
/// Slot swaps that can be undone: <see cref="Restore"/> swaps back in reverse order, each only if both items are
/// still where the swap left them (same object references), so nothing the player moved since gets shuffled.
/// </summary>
public sealed class SwapJournal<T> where T : class
{
    private readonly List<(int A, int B, T InA, T InB)> _swaps = new();

    public int Count => _swaps.Count;

    public void Swap(T[] slots, int a, int b)
    {
        if (a == b) return;
        (slots[a], slots[b]) = (slots[b], slots[a]);
        _swaps.Add((a, b, slots[a], slots[b]));
    }

    /// <summary>Undo the swaps (newest first); returns how many were undone.</summary>
    public int Restore(T[] slots)
    {
        int n = 0;
        for (int i = _swaps.Count - 1; i >= 0; i--)
        {
            var (a, b, inA, inB) = _swaps[i];
            if (!ReferenceEquals(slots[a], inA) || !ReferenceEquals(slots[b], inB)) continue;
            (slots[a], slots[b]) = (slots[b], slots[a]);
            n++;
        }
        _swaps.Clear();
        return n;
    }
}

/// <summary>Why a chosen weapon can't be used right now.</summary>
public enum WeaponIssue { None, Gone, NoAmmo, NoMana, Unusable }

public enum WeaponDecisionKind
{
    /// <summary>Use the weapon the LLM chose.</summary>
    UseChosen,
    /// <summary>It's unusable: use <see cref="WeaponDecision.Slot"/> instead.</summary>
    Fallback,
    /// <summary>It's unusable and fallback is off (or nothing else works): stop with <see cref="WeaponDecision.Reason"/>.</summary>
    Stop,
}

public readonly record struct WeaponDecision(WeaponDecisionKind Kind, int Slot = -1, string? Reason = null);

/// <summary>
/// The LLM picks the weapon; the mod only falls back when that weapon can't be used any more (gone, out of ammo or
/// mana), and only if fallback is allowed. The fallback is the best alternative by <see cref="WeaponScoring"/>
/// (defense-aware), preferring the style the strategy needs.
/// </summary>
public static class WeaponFallback
{
    public static WeaponIssue Diagnose(bool present, bool needsAmmo, bool hasAmmo, bool needsMana, bool hasMana, bool usable)
    {
        if (!present) return WeaponIssue.Gone;
        if (needsAmmo && !hasAmmo) return WeaponIssue.NoAmmo;
        if (needsMana && !hasMana) return WeaponIssue.NoMana;
        return usable ? WeaponIssue.None : WeaponIssue.Unusable;
    }

    public static string Describe(WeaponIssue i) => i switch
    {
        WeaponIssue.Gone => "no longer in the inventory",
        WeaponIssue.NoAmmo => "out of ammo",
        WeaponIssue.NoMana => "out of mana",
        WeaponIssue.Unusable => "can't be used right now",
        _ => "usable",
    };

    /// <param name="chosenSlot">Where the chosen weapon is now (ignored when gone).</param>
    /// <param name="alternatives">Every other weapon candidate (the chosen one is skipped by slot).</param>
    public static WeaponDecision Decide(string chosenName, int chosenSlot, WeaponIssue issue, bool allowFallback,
        IEnumerable<WeaponCandidate> alternatives, int targetDefense = 0, WeaponStyle? prefer = null)
    {
        if (issue == WeaponIssue.None) return new WeaponDecision(WeaponDecisionKind.UseChosen, chosenSlot);
        string why = $"{chosenName} unusable ({Describe(issue)})";
        if (!allowFallback) return new WeaponDecision(WeaponDecisionKind.Stop, Reason: why + ", fallback is off");
        var others = alternatives.Where(w => issue == WeaponIssue.Gone || w.Slot != chosenSlot);
        return Pick(others, targetDefense, prefer) is { } best
            ? new WeaponDecision(WeaponDecisionKind.Fallback, best.Slot, why)
            : new WeaponDecision(WeaponDecisionKind.Stop, Reason: why + ", and no other usable weapon");
    }

    /// <summary>The best weapon an automatic choice may take (<see cref="WeaponScoring.AutoEligible"/>) of the
    /// <paramref name="prefer"/>red style, else the best of any style. <paramref name="currentSlot"/>: the weapon in use.</summary>
    public static WeaponCandidate? Pick(IEnumerable<WeaponCandidate> weapons, int targetDefense = 0, WeaponStyle? prefer = null,
        int currentSlot = -1, float targetTiles = 0f)
    {
        var list = weapons as IReadOnlyCollection<WeaponCandidate> ?? weapons.ToList();
        if (prefer is { } style && WeaponScoring.Best(list.Where(w => w.Style == style), targetDefense, currentSlot, targetTiles) is { } p) return p;
        return WeaponScoring.Best(list, targetDefense, currentSlot, targetTiles);
    }

    /// <summary>
    /// Auto-defend's fallback (its weapon unusable, e.g. the chosen ammo ran out): the LLM's <paramref name="fallbackSlot"/>
    /// (set_reflexes <c>fallback_weapon</c>, named by the LLM, so any weapon) when it is usable, else the best melee
    /// weapon (needs no ammo), else the best of any style an automatic choice may take. Null = nothing usable.
    /// </summary>
    public static WeaponCandidate? PickDefend(IEnumerable<WeaponCandidate> weapons, int fallbackSlot = -1, int targetDefense = 0,
        int currentSlot = -1)
    {
        var list = weapons as IReadOnlyCollection<WeaponCandidate> ?? weapons.ToList();
        if (fallbackSlot >= 0)
            foreach (var w in list)
                if (w.Slot == fallbackSlot && w.Usable) return w;
        return Pick(list, targetDefense, WeaponStyle.Melee, currentSlot);
    }

    /// <param name="who">"attack" or "auto-defend": the start of the recent-event line.</param>
    public static string SwitchMessage(string chosen, WeaponIssue issue, string other, string who = "attack") =>
        $"{who}: {chosen} unusable ({Describe(issue)}), switched to {other}";

    public static string BackMessage(string chosen, string who = "attack") => $"{who}: {chosen} usable again, switched back";

    public static string AmmoSwitchMessage(string wanted, string other, string who = "attack") =>
        $"{who}: {wanted} ran out, firing {other}";

    /// <summary>
    /// After a fallback, when may the chosen weapon come back? Ammo / presence: as soon as it is usable. Mana: once
    /// there is mana for <see cref="ManaCastsToReturn"/> casts (or a full bar), so it doesn't flip back and forth with
    /// every regenerated point.
    /// </summary>
    public static bool MayReturn(WeaponIssue lastIssue, int mana, int manaMax, int manaCost) =>
        lastIssue != WeaponIssue.NoMana || mana >= Math.Min(manaMax, manaCost * ManaCastsToReturn);

    public const int ManaCastsToReturn = 4;
}
