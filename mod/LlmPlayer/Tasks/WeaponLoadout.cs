using LlmPlayer.Bridge;
using LlmPlayer.Core.Combat;
using LlmPlayer.Observe;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// The weapon and ammo an attack (or auto-defend) fights with. The LLM decides: with a chosen weapon it is used
/// exactly; only when it becomes unusable (gone, out of ammo or mana) does the loadout fall back to the best
/// alternative (<see cref="WeaponFallback"/>, defense-aware, preferring the strategy's style), and switches back once
/// it is usable again. With fallback off it stops instead (<see cref="StopReason"/>). Without a chosen weapon it picks
/// the best one (re-chosen every second, the old auto behaviour). A chosen ammo is put first in vanilla's ammo order
/// (<see cref="AmmoOrder"/>) by swapping stacks; <see cref="Restore"/> swaps them back. A chosen ammo is the only ammo
/// of its class fired while some is left; when it runs out the same weapon fires other unreserved ammo of the class
/// (<see cref="AmmoOrder.RunOutAlternative"/>, announced; attack with a weapon list moves to the next entry instead),
/// and only with none left does attack stop (<see cref="AmmoWatch.AttackOutReason"/>) and auto-defend fight
/// with its fallback weapon (<see cref="WeaponFallback.PickDefend"/>: set_reflexes fallback_weapon, else the best
/// melee weapon) until it is restocked, warning early below <see cref="AmmoWatch.DefaultLowBelow"/>
/// (<see cref="Watch"/>). Every switch is reported (<see cref="Switches"/>, a <c>weapon_switch</c> event and a recent
/// event). Main thread only.
/// </summary>
public sealed class WeaponLoadout
{
    public const int RecheckTicks = 60;

    private Item? _chosen;
    private string? _chosenName;
    private int _ammoType, _ammoClass;
    private string? _ammoName;
    /// <summary>attack <c>weapons</c>: the ordered list (weapon, ammo); <see cref="_entry"/> is the one in use. Each one
    /// is used until it is gone or out of its ammo, then the next (never back).</summary>
    private readonly IReadOnlyList<(Item Weapon, Item? Ammo)>? _list;
    private int _entry;
    private readonly string _who;
    private readonly bool _defend;
    private readonly SwapJournal<Item> _ammoSwaps = new();
    private readonly List<string> _switches = new();
    private readonly Item? _fallbackWeapon;
    private readonly HashSet<int> _strictSpare = new();
    private AmmoSlot[]? _slots;

    private Weapon? _current;
    private int _age;
    private WeaponIssue _fallbackIssue; // None = not in fallback

    public bool Fallback { get; }
    public AttackStrategy Strategy { get; }

    /// <summary>Set when the task must stop (fallback off, or nothing usable is left after a fallback).</summary>
    public string? StopReason { get; private set; }

    public IReadOnlyList<string> Switches => _switches;
    public bool Auto => _chosen == null;

    /// <summary>The chosen ammo ran out and the weapon fires other unreserved ammo of its class until it is back.</summary>
    private bool _ammoOut;

    /// <summary>A chosen ammo with some left: only it is fired (never another stack of its class).</summary>
    private bool Strict => _ammoType != 0 && !_ammoOut;

    /// <summary>Auto-defend with a chosen ammo: how much of it is left (low / out), updated every <see cref="Tick"/>.</summary>
    public AmmoWatch? Watch { get; }

    /// <summary>The weapon picked last.</summary>
    public Weapon? Current => _current;

    public string? AmmoName => _ammoName;

    /// <param name="weapon">The chosen weapon (an inventory item), or null = pick the best (auto).</param>
    /// <param name="ammo">The chosen ammo stack (its item type is what counts), or null = vanilla's order.</param>
    /// <param name="who">"attack" or "auto-defend", for the messages.</param>
    /// <param name="defend">Auto-defend's ammo rule: never fire <see cref="AmmoReserve"/> ammo, fire the cheapest stack
    /// when no ammo is chosen (a weapon with only reserved ammo left is out of ammo). Attack without a chosen ammo only
    /// puts unreserved ammo first when there is some.</param>
    /// <param name="fallbackWeapon">Auto-defend: what to fight with when its weapon is unusable (set_reflexes
    /// fallback_weapon), else the best melee weapon.</param>
    public WeaponLoadout(Item? weapon, Item? ammo, bool fallback, AttackStrategy strategy, string who = "attack", bool defend = false,
        Item? fallbackWeapon = null)
    {
        _fallbackWeapon = fallbackWeapon;
        if (defend && ammo != null) Watch = new AmmoWatch();
        _defend = defend;
        Use(weapon, ammo);
        Fallback = fallback;
        Strategy = strategy;
        _who = who;
    }

    /// <summary>attack <c>weapons</c>: an ordered list; the first entry starts, each next one takes over when the one
    /// before is gone or out of its ammo (<see cref="Fallback"/> applies to the last one only).</summary>
    public WeaponLoadout(IReadOnlyList<(Item Weapon, Item? Ammo)> list, bool fallback, AttackStrategy strategy)
        : this(list[0].Weapon, list[0].Ammo, fallback, strategy)
    {
        _list = list;
    }

    /// <summary>The weapon list's next usable entry, without switching to it (for a single shot the current one can't
    /// take: a Grenade at a target too close), or null.</summary>
    public Weapon? NextInList(Player p)
    {
        if (_list == null) return null;
        for (int e = _entry + 1; e < _list.Count; e++)
        {
            int slot = CombatKit.Locate(p, _list[e].Weapon);
            if (slot >= 0 && CombatKit.Candidate(p, slot) is { Usable: true } c) return new Weapon(slot, p.inventory[slot], c);
        }
        return null;
    }

    /// <summary>Entries of the weapon list still to come (0 without a list).</summary>
    public int ListLeft => _list == null ? 0 : _list.Count - 1 - _entry;

    private void Use(Item? weapon, Item? ammo)
    {
        _chosen = weapon;
        _chosenName = weapon?.Name;
        _ammoType = ammo?.type ?? 0;
        _ammoClass = ammo?.ammo ?? 0;
        _ammoName = ammo?.Name;
        _ammoOut = false;
    }

    /// <summary>The weapon list's next entry, when the current one can't go on (<paramref name="why"/>). False = none left.</summary>
    private bool Advance(Player p, string why)
    {
        if (ListLeft <= 0) return false;
        string from = _chosenName ?? "nothing";
        _ammoSwaps.Restore(p.inventory);
        _entry++;
        var (w, a) = _list![_entry];
        Use(w, a);
        _fallbackIssue = WeaponIssue.None;
        _current = null;
        Switch($"{_who}: {from} {why}: next in the weapon list, {w.Name}" + (a != null ? $" + {a.Name}" : ""), from, w.Name);
        return true;
    }

    /// <summary>The weapon to use this tick, or null (then <see cref="StopReason"/> says why, or nothing is usable).</summary>
    /// <param name="applyAmmo">Also put the chosen ammo first now (auto-defend only does that once it fights:
    /// <see cref="ApplyAmmo"/>).</param>
    /// <param name="targetTiles">Auto only: how far the threat is (0 = unknown), so the pick reaches it.</param>
    public Weapon? Tick(Player p, int targetDefense, bool applyAmmo = true, float targetTiles = 0f)
    {
        StopReason = null;
        _slots = CombatKit.AmmoSlots(p);
        bool ammoSaid = UpdateAmmoOut(p);
        if (_defend && Strict) AmmoOrder.StrictSpare(_slots, _ammoClass, _ammoType, AmmoReserve.Types, _strictSpare);
        var ev = Watch?.Update(AmmoOrder.Count(_slots!, _ammoType)) ?? AmmoWatchEvent.None;
        if (ammoSaid && ev is AmmoWatchEvent.Out or AmmoWatchEvent.Back) ev = AmmoWatchEvent.None;
        var w = _chosen == null ? TickAuto(p, targetDefense, targetTiles) : TickChosen(p, targetDefense);
        if (ev != AmmoWatchEvent.None) Announce(ev, w);
        if (w != null && applyAmmo && !ApplyAmmo(p))
        {
            if (!Advance(p, $"out of {_ammoName}")) return null;
            StopReason = null;
            w = TickChosen(p, targetDefense);
            if (w != null && !ApplyAmmo(p)) return null;
        }
        // Ammo order changes the shot's damage/speed (aim lead): refresh the stats.
        if (w != null) _current = w = CombatKit.Candidate(p, w.Slot, Spare) is { } c ? w with { Stats = c } : w;
        return w;
    }

    /// <summary>Name of the ammo the current weapon fires now (vanilla's choice after our ordering), or null.</summary>
    public string? AmmoInUse(Player p) =>
        _current is { } w && w.Item.useAmmo > 0 ? p.ChooseAmmo(w.Item)?.Name : null;

    /// <summary>"Wooden Bow + Flaming Arrow" style label for progress strings.</summary>
    public string Label(Player p)
    {
        if (_current is not { } w) return "no weapon";
        string s = w.Item.Name + (AmmoInUse(p) is { } a ? $" + {a}" : "");
        if (_fallbackIssue != WeaponIssue.None) s += $" (fallback: {_chosenName} {WeaponFallback.Describe(_fallbackIssue)})";
        else if (_chosen == null) s += " (auto)";
        return s;
    }

    /// <summary>Put moved ammo stacks back where they were (only if both are still where we left them).</summary>
    public void Restore(Player p) => _ammoSwaps.Restore(p.inventory);

    /// <summary>Ammo the usability checks must not count (auto-defend only): the reserved ammo, and with a chosen ammo
    /// every other item of its class.</summary>
    private IReadOnlyCollection<int>? Spare => !_defend ? null : Strict ? _strictSpare : AmmoReserve.Types;

    /// <summary>The chosen ammo ran out with other unreserved ammo of its class left: fire that with the same weapon
    /// (before any weapon switch); the chosen one picked up again: back to it. True = a switch was announced now.
    /// Not for a weapon list (each entry's ammo running out moves to the next entry, the LLM's order).</summary>
    private bool UpdateAmmoOut(Player p)
    {
        if (_ammoType == 0 || _list != null) return false;
        if (_ammoOut)
        {
            if (AmmoOrder.Count(_slots!, _ammoType) == 0) return false;
            _ammoOut = false;
            Switch($"{_who}: {_ammoName} restocked, firing it again", "other ammo", _ammoName!);
            return true;
        }
        int alt = AmmoOrder.RunOutAlternative(_slots!, _ammoClass, _ammoType, AmmoReserve.Types, cheapest: _defend);
        if (alt < 0) return false;
        _ammoOut = true;
        _current = null; // re-pick: the weapon may have counted as out of ammo
        Switch(WeaponFallback.AmmoSwitchMessage(_ammoName!, p.inventory[alt].Name, _who) + " (the same weapon, other ammo of its class; set_reflexes reserve_ammo keeps a stack out of it)",
            _ammoName!, p.inventory[alt].Name, sticky: true);
        return true;
    }

    /// <summary>Auto-defend's chosen ammo got low / ran out / came back: a recent event (and a reflex or weapon_switch
    /// event), once per change.</summary>
    private void Announce(AmmoWatchEvent ev, Weapon? w)
    {
        var watch = Watch!;
        string? using_ = w?.Item.Name;
        switch (ev)
        {
            case AmmoWatchEvent.Low:
                string low = AmmoWatch.LowMessage(_ammoName!, watch.Left, watch.LowBelow, _who);
                RecentEvents.Add(low, sticky: true);
                BridgeSystem.Emit(EventNames.Reflex, new { Kind = "ammo_low", Ammo = _ammoName, Left = watch.Left, Below = watch.LowBelow, Message = low });
                break;
            case AmmoWatchEvent.Out:
                Switch(AmmoWatch.OutMessage(_ammoName!, using_, _who), _ammoName!, using_ ?? "nothing", sticky: true);
                break;
            case AmmoWatchEvent.Back:
                Switch(AmmoWatch.BackMessage(_ammoName!, watch.Left, using_, _who), using_ ?? "nothing", _ammoName!);
                break;
        }
    }

    private int FallbackSlot(Player p) => _fallbackWeapon is { IsAir: false } f ? CombatKit.Locate(p, f) : -1;

    /// <summary>Auto-defend's chosen ammo is gone: the switch is announced by <see cref="Announce"/>.</summary>
    private bool AmmoOutAnnounced => Watch is { Out: true } && !_ammoOut;

    private Weapon? TickAuto(Player p, int defense, float targetTiles)
    {
        bool unusable = _current != null && !CombatKit.StillUsable(p, _current, Spare);
        // A threat out of the weapon's reach (the yoyo while a Fire Imp shoots from 12 tiles): look again every few ticks,
        // not only every second.
        bool outOfReach = targetTiles > 0f && _current != null && !WeaponScoring.Reaches(_current.Stats, targetTiles) && _age % 10 == 0;
        if (_current != null && !unusable && !outOfReach && --_age > 0) return Relocate(p, _current);
        var old = _current;
        if (AmmoOutAnnounced)
        {
            // The chosen ammo ran out: never another ammo of its class; the fallback weapon (or the best melee one).
            int cur = old != null ? CombatKit.Locate(p, old.Item) : -1;
            var pick = WeaponFallback.PickDefend(CombatKit.Candidates(p, null, Spare), FallbackSlot(p), defense, cur);
            _current = pick is { } c ? new Weapon(c.Slot, p.inventory[c.Slot], c) : null;
        }
        else _current = CombatKit.BestWeapon(p, defense, Strategies.RequiredStyle(Strategy), _ammoClass, spare: Spare, current: old?.Item, targetTiles: targetTiles);
        _age = RecheckTicks;
        // (an item used up or trashed turns to air in place: no name left to report)
        if (unusable && !AmmoOutAnnounced && old != null && !old.Item.IsAir && _current != null && !ReferenceEquals(old.Item, _current.Item))
            Switch(WeaponFallback.SwitchMessage(old.Item.Name, Issue(p, old.Item), _current.Item.Name, _who), old.Item.Name, _current.Item.Name);
        return _current;
    }

    private Weapon? TickChosen(Player p, int defense)
    {
        var item = _chosen!;
        int slot = CombatKit.Locate(p, item);
        var issue = slot >= 0 ? Issue(p, p.inventory[slot]) : WeaponIssue.Gone;
        // With a strict ammo, "out of ammo" also means that one ammo is gone (other ammo of its class doesn't count).
        if (issue == WeaponIssue.None && _list != null && _ammoType != 0 && item.useAmmo == _ammoClass
            && AmmoOrder.Count(CombatKit.AmmoSlots(p), _ammoType) == 0) issue = WeaponIssue.NoAmmo;
        if (issue != WeaponIssue.None && Advance(p, WeaponFallback.Describe(issue))) return TickChosen(p, defense);

        if (_fallbackIssue != WeaponIssue.None)
        {
            bool back = issue == WeaponIssue.None
                        && WeaponFallback.MayReturn(_fallbackIssue, p.statMana, p.statManaMax2, p.inventory[slot].mana);
            if (back)
            {
                string from = _current?.Item.Name ?? "nothing";
                bool ammoBack = _defend && Strict && _fallbackIssue == WeaponIssue.NoAmmo; // Announce says it
                _fallbackIssue = WeaponIssue.None;
                if (!ammoBack) Switch(WeaponFallback.BackMessage(_chosenName!, _who), from, _chosenName!);
            }
            else
            {
                // Keep the fallback weapon; re-pick only when it stops working or every second.
                if (_current != null && CombatKit.StillUsable(p, _current, Spare) && --_age > 0) return Relocate(p, _current);
                return PickFallback(p, defense, issue == WeaponIssue.None ? _fallbackIssue : issue, slot);
            }
        }

        if (issue == WeaponIssue.None)
            return _current = new Weapon(slot, p.inventory[slot], CombatKit.Candidate(p, slot, Spare)!.Value);
        return PickFallback(p, defense, issue, slot);
    }

    private Weapon? PickFallback(Player p, int defense, WeaponIssue issue, int chosenSlot)
    {
        if (_defend && Fallback) return PickDefendFallback(p, defense, issue, chosenSlot);
        var d = WeaponFallback.Decide(_chosenName!, chosenSlot, issue, Fallback,
            CombatKit.Candidates(p, chosenSlot >= 0 ? p.inventory[chosenSlot] : null, Spare), defense, Strategies.RequiredStyle(Strategy));
        _age = RecheckTicks;
        if (d.Kind == WeaponDecisionKind.Stop)
        {
            StopReason = d.Reason;
            _current = null;
            return null;
        }
        var next = new Weapon(d.Slot, p.inventory[d.Slot], CombatKit.Candidate(p, d.Slot, Spare)!.Value);
        bool changed = _fallbackIssue == WeaponIssue.None || _current == null || !ReferenceEquals(_current.Item, next.Item);
        _fallbackIssue = issue;
        if (changed)
            Switch(WeaponFallback.SwitchMessage(_chosenName!, issue, next.Item.Name, _who), _current?.Item.Name ?? _chosenName!, next.Item.Name);
        return _current = next;
    }

    /// <summary>Auto-defend: fallback_weapon, else the best melee weapon, else the best other one.</summary>
    private Weapon? PickDefendFallback(Player p, int defense, WeaponIssue issue, int chosenSlot)
    {
        _age = RecheckTicks;
        var cands = CombatKit.Candidates(p, chosenSlot >= 0 ? p.inventory[chosenSlot] : null, Spare);
        if (WeaponFallback.PickDefend(cands, FallbackSlot(p), defense) is not { } c)
        {
            StopReason = $"{_chosenName} unusable ({WeaponFallback.Describe(issue)}), and no other usable weapon";
            _fallbackIssue = issue;
            _current = null;
            return null;
        }
        var next = new Weapon(c.Slot, p.inventory[c.Slot], c);
        bool first = _fallbackIssue == WeaponIssue.None;
        bool changed = first || _current == null || !ReferenceEquals(_current.Item, next.Item);
        _fallbackIssue = issue;
        // The chosen ammo running out is announced once by Announce ("… ran out, using …").
        bool announced = first && issue == WeaponIssue.NoAmmo && AmmoOutAnnounced;
        if (changed && !announced)
            Switch(WeaponFallback.SwitchMessage(_chosenName!, issue, next.Item.Name, _who), _current?.Item.Name ?? _chosenName!, next.Item.Name);
        return _current = next;
    }

    /// <summary>Make the chosen ammo the stack the current weapon fires next (no-op without a chosen ammo, or when the
    /// weapon uses another ammo class). False = stop (it ran out and fallback is off).</summary>
    public bool ApplyAmmo(Player p)
    {
        if (_current is not { } w || w.Item.useAmmo <= 0) return true;
        if (_ammoType == 0 || _ammoOut || w.Item.useAmmo != _ammoClass) return ApplySparing(p, w);
        var slots = CombatKit.AmmoSlots(p);
        var plan = AmmoOrder.Plan(slots, _ammoClass, _ammoType);
        switch (plan.Kind)
        {
            case AmmoPlanKind.Swap:
                if (plan.A == p.selectedItem || plan.B == p.selectedItem) return true; // never move the held item
                _ammoSwaps.Swap(p.inventory, plan.A, plan.B);
                return true;
            case AmmoPlanKind.Ready:
                return true;
            default: // Missing (WrongAmmo can't happen: the command checked the class)
                // The LLM named this ammo: never fire another of its class instead (seen in game: Wooden Arrows ran
                // out and auto-defend went on with Flaming Arrows, 197 -> 40 in one trip). attack stops; auto-defend
                // never gets here with a weapon of this class (other ammo of it is spared, so it's out of ammo and the
                // fallback weapon fights).
                StopReason = _defend ? $"{_ammoName} ran out" : AmmoWatch.AttackOutReason(_ammoName!, CombatKit.AmmoClassName(_ammoClass));
                return false;
        }
    }

    /// <summary>No chosen ammo (or it ran out, auto-defend): auto-defend puts the cheapest unreserved stack first;
    /// attack puts the first unreserved one first, only when ammo is reserved and some other is left.</summary>
    private bool ApplySparing(Player p, Weapon w)
    {
        if (!_defend && AmmoReserve.Types.Count == 0) return true;
        var plan = AmmoOrder.PlanSparing(CombatKit.AmmoSlots(p), w.Item.useAmmo, AmmoReserve.Types, cheapest: _defend);
        if (plan.Kind != AmmoPlanKind.Swap || plan.A == p.selectedItem || plan.B == p.selectedItem) return true;
        _ammoSwaps.Swap(p.inventory, plan.A, plan.B);
        return true;
    }

    private static Weapon? Relocate(Player p, Weapon w)
    {
        int s = CombatKit.Locate(p, w.Item);
        return s < 0 || s == w.Slot ? w : w with { Slot = s };
    }

    private WeaponIssue Issue(Player p, Item it)
    {
        int s = CombatKit.Locate(p, it);
        if (s < 0) return WeaponIssue.Gone;
        var c = CombatKit.Candidate(p, s, Spare);
        return WeaponFallback.Diagnose(true, it.useAmmo > 0, it.useAmmo <= 0 || (Spare is { } sp ? CombatKit.SparingAmmo(p, it, sp) != null : p.HasAmmo(it)),
            it.mana > 0, it.mana <= 0 || p.CheckMana(it, -1, false, true), c is { Usable: true });
    }

    private void Switch(string message, string from, string to, bool sticky = false)
    {
        _switches.Add(message);
        RecentEvents.Add(message, sticky);
        BridgeSystem.Emit(EventNames.WeaponSwitch, new { By = _who, From = from, To = to, Message = message });
    }
}
