namespace LlmPlayer.Core.Combat;

/// <summary>Melee = fight up close (swords, spears, yoyos, flails, whips); Ranged = keep distance (guns, bows, magic,
/// thrown).</summary>
public enum WeaponStyle { Melee, Ranged }

/// <summary>
/// One weapon in the inventory, with the player's modifiers already applied to <see cref="Damage"/> (and ammo damage
/// added). <see cref="Usable"/> = has the ammo / mana it needs right now. <see cref="ShootSpeed"/> is the projectile's
/// speed in pixels per tick (0 for pure swings). <see cref="ReachTiles"/>: melee reach, or the preferred max range.
/// <see cref="ManaCost"/> (per shot, 0 = needs no mana) with the player's <see cref="Mana"/> / <see cref="ManaMax"/>
/// now; <see cref="SelfHarm"/> = its shot explodes and can hurt the thrower (Grenades, Beenades…); <see cref="Reserved"/>
/// = a thrown stack in set_reflexes reserve_ammo, or a gun/bow whose only ammo left is reserved; <see cref="Yoyo"/> = a
/// channelled yoyo (hits about every <see cref="WeaponScoring.YoyoHitTicks"/> while it is out, not once per use).
/// </summary>
public readonly record struct WeaponCandidate(
    int Slot, int Damage, int UseTime, int UseAnimation, int ReuseDelay, int CritChance, bool AutoReuse, bool Channel,
    WeaponStyle Style, float ShootSpeed, float ReachTiles, bool Usable,
    int ManaCost = 0, int Mana = 0, int ManaMax = 0, bool SelfHarm = false, bool Reserved = false, bool Yoyo = false);

public static class WeaponScoring
{
    /// <summary>
    /// Expected damage per second against a defenceless target: damage × (1 + crit%) × uses per cycle × 60 / cycle
    /// ticks. A cycle is one use animation plus reuseDelay; ranged weapons whose useTime is shorter than their
    /// animation fire several times per animation (Clockwork Assault Rifle). Weapons without autoReuse (and not
    /// channelled) need one released tick between uses.
    /// </summary>
    public static double Dps(in WeaponCandidate w) => Dps(w, 0);

    /// <summary><see cref="Dps(in WeaponCandidate)"/> against a target with this defense: each hit loses
    /// defense/2 (Classic mode), at least 1 damage remains. Seen in game: against the Eye of Cthulhu (12 defense) the
    /// AI switched from a bow (~7 per hit after defense) to a Wand of Sparking (8 → ~2 per hit).</summary>
    public static double Dps(in WeaponCandidate w, int targetDefense)
    {
        if (w.Damage <= 0) return 0;
        int perHit = Math.Max(1, w.Damage - targetDefense / 2);
        // A yoyo stays out while the button is held and hits whenever the target's hit cooldown allows.
        if (w.Yoyo) return perHit * (1 + Math.Clamp(w.CritChance, 0, 100) / 100.0) * 60.0 / YoyoHitTicks;
        int anim = Math.Max(1, w.Style == WeaponStyle.Melee ? w.UseAnimation : Math.Max(w.UseAnimation, w.UseTime));
        int uses = w.Style == WeaponStyle.Melee ? 1 : Math.Max(1, (int)Math.Ceiling(anim / (double)Math.Max(1, w.UseTime)));
        int cycle = anim + Math.Max(0, w.ReuseDelay) + (w.AutoReuse || w.Channel ? 0 : 1);
        return perHit * (1 + Math.Clamp(w.CritChance, 0, 100) / 100.0) * uses * 60.0 / cycle;
    }

    /// <summary>
    /// How much of a weapon's DPS counts when choosing: short melee means standing inside the enemy's contact range
    /// for every hit. Seen in game: a Copper Shortsword (2.5 tiles) beat a Copper Bow of about the same DPS and the
    /// player took 126 damage killing one zombie. Ranged 1.0; melee under 3 tiles 0.6, under 4 tiles 0.8, else 1.0.
    /// </summary>
    public static double SafetyFactor(in WeaponCandidate w) =>
        w.Style == WeaponStyle.Ranged ? 1.0 : w.ReachTiles < 3f ? 0.6 : w.ReachTiles < 4f ? 0.8 : 1.0;

    /// <summary>The value weapons are chosen by: <see cref="Dps"/> × <see cref="SafetyFactor"/>.</summary>
    public static double Score(in WeaponCandidate w, int targetDefense = 0) => Dps(w, targetDefense) * SafetyFactor(w);

    /// <summary>Ticks between a yoyo's hits on one target: the 10-tick hit cooldown of a player's projectile plus the
    /// bounce back after each hit.</summary>
    public const int YoyoHitTicks = 12;

    /// <summary>
    /// May an automatic choice (no weapon named by the LLM: attack without weapon, auto-defend "auto", every fallback)
    /// take this weapon? It must fire now (<see cref="WeaponCandidate.Usable"/>), never hurt its thrower
    /// (<see cref="WeaponCandidate.SelfHarm"/>: seen in real play, auto-defend threw a Grenade and hit the bot for 56),
    /// never use up reserved stacks, and a magic weapon is only switched to with mana for
    /// <see cref="WeaponFallback.ManaCastsToReturn"/> shots (or a full bar), so it isn't taken for one shot and dropped
    /// at once (seen: the Laser Rifle with too little mana). The weapon in use (<paramref name="current"/>) keeps going
    /// while it can fire one shot.
    /// </summary>
    public static bool AutoEligible(in WeaponCandidate w, bool current = false) =>
        w.Usable && !w.SelfHarm && !w.Reserved
        && (w.ManaCost <= 0 || current || WeaponFallback.MayReturn(WeaponIssue.NoMana, w.Mana, w.ManaMax, w.ManaCost));

    /// <summary>Best weapon an automatic choice may take (<see cref="AutoEligible"/>) by <see cref="Score"/>; ties go
    /// to the lower slot. Null if none. <paramref name="currentSlot"/>: the weapon in use (see AutoEligible).
    /// <paramref name="targetTiles"/> (&gt; 0): how far the threat is; a melee weapon that can't reach it (a yoyo vs a
    /// Fire Imp shooting from 12 tiles) only wins when no weapon reaches (ranged weapons always do).</summary>
    public static WeaponCandidate? Best(IEnumerable<WeaponCandidate> weapons, int targetDefense = 0, int currentSlot = -1,
        float targetTiles = 0f)
    {
        if (targetTiles > 0f)
        {
            var list = weapons as IReadOnlyCollection<WeaponCandidate> ?? weapons.ToList();
            return BestOf(list.Where(w => Reaches(w, targetTiles)), targetDefense, currentSlot) ?? BestOf(list, targetDefense, currentSlot);
        }
        return BestOf(weapons, targetDefense, currentSlot);
    }

    /// <summary>Can the weapon hit something this far away from where the player stands?</summary>
    public static bool Reaches(in WeaponCandidate w, float tiles) => w.Style == WeaponStyle.Ranged || w.ReachTiles >= tiles;

    private static WeaponCandidate? BestOf(IEnumerable<WeaponCandidate> weapons, int targetDefense, int currentSlot)
    {
        WeaponCandidate? best = null;
        double bestDps = 0;
        foreach (var w in weapons)
        {
            if (!AutoEligible(w, w.Slot == currentSlot)) continue;
            double dps = Score(w, targetDefense);
            if (dps <= 0) continue;
            if (best is { } b && (dps < bestDps || (dps == bestDps && b.Slot < w.Slot))) continue;
            best = w;
            bestDps = dps;
        }
        return best;
    }

    /// <summary>
    /// How far (tiles, from the player's centre) a melee weapon connects: a swing covers about the item's sprite size
    /// beyond the player's half-width; projectile melee (spears, yoyos, flails, boomerangs) reaches about 4 tiles.
    /// Never below 2.
    /// </summary>
    public static float MeleeReachTiles(int sizePx, float scale, bool projectileMelee)
    {
        if (projectileMelee) return 4f;
        return Math.Max(2f, sizePx * scale / 16f + 1f);
    }
}
