namespace LlmPlayer.Core.Combat;

/// <summary>What target selection needs to know about one NPC. (X, Y) is any consistent position unit (tiles).</summary>
public readonly record struct NpcTraits(
    int Id, bool Friendly, bool TownNpc, bool Critter, bool DontTakeDamage, bool Immortal, int LifeMax, float X, float Y);

public enum TargetVerdict { Ok, TownNpc, Critter, Friendly, Invulnerable }

/// <summary>
/// Who may be attacked: hostile NPCs only. Town NPCs, critters and any other friendly NPC are refused (the safety
/// rule "never hurt town NPCs or critters"); invulnerable ones (dontTakeDamage, immortal, lifeMax ≤ 5 — vanilla's own
/// homing filter, which also excludes target dummies) are pointless to fight.
/// </summary>
public static class TargetRules
{
    public static TargetVerdict Check(in NpcTraits n) =>
        n.TownNpc ? TargetVerdict.TownNpc
        : n.Critter ? TargetVerdict.Critter
        : n.Friendly ? TargetVerdict.Friendly
        : n.DontTakeDamage || n.Immortal || n.LifeMax <= 5 ? TargetVerdict.Invulnerable
        : TargetVerdict.Ok;

    public static bool IsAttackable(in NpcTraits n) => Check(n) == TargetVerdict.Ok;

    /// <summary>Hostile, can't be hurt, but hurts on contact (<paramref name="contactDamage"/> &gt; 0): never a target,
    /// but dodged and kept off a rim like any hostile (before, such NPCs were left out of the defence's view
    /// entirely, so nothing dodged them).</summary>
    public static bool IsUntouchableHazard(in NpcTraits n, int contactDamage) =>
        Check(n) == TargetVerdict.Invulnerable && contactDamage > 0;

    /// <summary>Nearest attackable NPC within <paramref name="maxRange"/> (Euclidean) of (x, y), or null.
    /// Callers pass only visible NPCs.</summary>
    public static NpcTraits? PickNearest(IEnumerable<NpcTraits> npcs, float x, float y, float maxRange) =>
        PickFirst(npcs, x, y, maxRange, null);

    /// <summary>As <see cref="PickNearest"/>, but each NPC counts <paramref name="nearerBy"/>(id) tiles nearer when
    /// ranking (a shooter that hurts from where it stands before the melee one walking up: attack all against a Pirate
    /// Invasion shot the nearest Deckhand while Deadeyes' volleys did half the damage). The range check uses the real
    /// distance.</summary>
    public static NpcTraits? PickFirst(IEnumerable<NpcTraits> npcs, float x, float y, float maxRange, Func<int, float>? nearerBy)
    {
        NpcTraits? best = null;
        float bestScore = float.MaxValue, max2 = maxRange * maxRange;
        foreach (var n in npcs)
        {
            if (!IsAttackable(n)) continue;
            float dx = n.X - x, dy = n.Y - y, d2 = dx * dx + dy * dy;
            if (d2 > max2) continue;
            float score = MathF.Sqrt(d2) - (nearerBy?.Invoke(n.Id) ?? 0f);
            if (score > bestScore || (best is { } b && score == bestScore && b.Id < n.Id)) continue;
            best = n;
            bestScore = score;
        }
        return best;
    }
}
