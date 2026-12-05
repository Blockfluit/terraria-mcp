namespace LlmPlayer.Core.Combat;

/// <summary>
/// When a visible attackable NPC counts as a threat auto-defend should answer. Distances are in tiles from the
/// player's centre to the nearest point of the NPC's hitbox.
/// <list type="bullet">
/// <item>Melee: within the weapon's reach. Ranged: within <see cref="RangedDefendTiles"/> with line of sight: farther
/// than an attack's firing band, so fast flyers (Eaters of Souls, Demon Eyes) take arrows on the way in instead of only
/// once they're close.</item>
/// <item>Contact: an NPC that hurt the player by touching it within the last <see cref="ContactMemoryTicks"/> also
/// counts within reach + <see cref="ContactExtraTiles"/> (melee) and needs no line of sight (it was touching us), so a
/// zombie whose hitbox reaches just past the computed swing reach still gets fought.</item>
/// </list>
/// </summary>
public static class ThreatRules
{
    public const int ContactMemoryTicks = 60;
    public const float ContactExtraTiles = 1f;

    /// <summary>A hostile that hurt the player by contact this recently always counts as able to reach it
    /// (<see cref="Reachability.Threatens"/>) and keeps the defence from releasing its task (<see cref="DefendStall"/>).</summary>
    public const int ReachContactTicks = 120;

    public static bool ContactWithin(int ticksSinceContact, int ticks) => ticksSinceContact >= 0 && ticksSinceContact <= ticks;

    /// <summary>How far auto-defend shoots with a ranged weapon (line of sight needed).</summary>
    public const float RangedDefendTiles = 25f;

    /// <summary>How far auto-defend shoots a shooter (a hostile that fires projectiles from afar: Demon, Voodoo Demon,
    /// Fire Imp) with a ranged weapon. Seen in engine scenario 42 (hellbridge build): Demon sickles, fired from beyond
    /// 25 tiles and through blocks, were about half of all damage taken while the Musket waited for them to come
    /// closer.</summary>
    public const float RangedShooterDefendTiles = 40f;

    /// <summary>A shooter counts as this many tiles nearer for <see cref="Priority"/>: it hurts from where it is.</summary>
    public const float ShooterPriorityTiles = 12f;

    /// <summary>Any visible hostile this close keeps auto-defend active even when it can't be hit (a worm in the
    /// ground, a flyer behind a block): the defender then only dodges.</summary>
    public const float DangerTiles = 6f;

    /// <summary>Target priority looks this far ahead: the threat that will be nearest then comes first.</summary>
    public const int PriorityLookaheadTicks = 30;

    /// <summary>Lower = attack first: the distance the threat will have after <see cref="PriorityLookaheadTicks"/> at
    /// its current closing speed (tiles/tick, positive = approaching; moving away counts as standing still). A fast
    /// flyer diving in from 15 tiles beats a zombie shuffling at 8.</summary>
    public static float Priority(float distance, float closingTilesPerTick, bool shooter = false, bool caster = false) =>
        distance - MathF.Max(0f, closingTilesPerTick) * PriorityLookaheadTicks - (shooter ? ShooterPriorityTiles : 0f)
        - (caster ? CasterPriorityTiles : 0f);

    /// <summary>A hostile that hurt the player by contact within <see cref="ContactMemoryTicks"/> counts this many tiles
    /// nearer for auto-defend's target choice: the one that is hitting comes before the ones still walking up (engine: a
    /// leaping Nymph among zombies and a Giant Shelly landed 3-11 hits a run while the sword stayed on the others).</summary>
    public const float AttackerPriorityTiles = 8f;

    /// <summary>A teleporting caster (Goblin Sorcerer) counts this many tiles nearer still, on top of
    /// <see cref="ShooterPriorityTiles"/>: it lands within ~20 tiles, fires through blocks, and one hit stops its
    /// volley, so it beats a melee goblin at the wall.</summary>
    public const float CasterPriorityTiles = 20f;

    /// <summary>Closing speed (tiles/tick, positive = approaching) of a threat at offset (dx, dy) from the player
    /// moving with relative velocity (vx, vy) (threat minus player).</summary>
    public static float ClosingSpeed(float dx, float dy, float vx, float vy)
    {
        float d = MathF.Sqrt(dx * dx + dy * dy);
        return d < 1e-4f ? 0f : -(dx * vx + dy * vy) / d;
    }

    /// <param name="ticksSinceContact">Ticks since this NPC last hit the player by contact; negative or
    /// <see cref="int.MaxValue"/> when it never did.</param>
    public static bool RecentContact(int ticksSinceContact) => ticksSinceContact is >= 0 and <= ContactMemoryTicks;

    /// <summary>A hostile that can't hurt the player at all: no contact damage, no shots, standing still (the Lunatic
    /// Devotees, 0 damage: engine, auto-defend engaged them 24-36 tiles away and held move_to 40 s+ while barely hurting
    /// them; a hit on one also wakes the Cultist Archers). A moving one still counts (a Martian Probe that gets away
    /// calls the Martian Madness). Auto-defend leaves it alone; attack still takes it.</summary>
    public static bool Harmless(int contactDamage, bool shooter, bool moving) => contactDamage <= 0 && !shooter && !moving;

    /// <summary>How far away (tiles) the NPC may be and still count as a threat.</summary>
    public static float Range(WeaponStyle style, float weaponReach, int ticksSinceContact, bool shooter = false)
    {
        if (style == WeaponStyle.Ranged) return shooter ? RangedShooterDefendTiles : RangedDefendTiles;
        return RecentContact(ticksSinceContact) ? weaponReach + ContactExtraTiles : weaponReach;
    }

    public static bool NeedsLineOfSight(WeaponStyle style, int ticksSinceContact) =>
        style == WeaponStyle.Ranged && !RecentContact(ticksSinceContact);

    public static bool IsThreat(WeaponStyle style, float weaponReach, float distance, int ticksSinceContact, bool lineOfSight) =>
        distance <= Range(style, weaponReach, ticksSinceContact) && (lineOfSight || !NeedsLineOfSight(style, ticksSinceContact));
}
