namespace LlmPlayer.Core.Combat;

/// <summary>One visible hostile as the weapon layer sees it this tick. Distances in tiles from the player's centre to
/// the nearest point of its hitbox; <see cref="Clear"/> = nothing solid in between (melee: vanilla's swing needs
/// Collision.CanHit unless the NPC passes through tiles; ranged: line of sight); <see cref="Closing"/> tiles/tick,
/// positive = approaching.</summary>
public readonly record struct FireCandidate(int Id, float Dist, bool Clear, int Life, float Closing = 0f,
    bool Shooter = false, bool Caster = false);

/// <summary>
/// The weapon layer of attack (and auto-defend's view of it): whatever the movement layer is doing (approaching,
/// kiting, dodging, walking a path, retreating), the weapon is used on a hostile that can be hit RIGHT NOW. User report
/// (Goblin Army, Light's Bane + Platinum Bow): "fixed on getting somewhere even though it could hit a goblin", "when
/// it's trying to dodge something it stops with everything else". The movement keys and the use/aim keys are separate
/// in vanilla: an item in use faces the player toward the cursor (sprite and swing arc only), velocity follows the
/// run keys, so a swing at a goblin behind costs a backing-off dodge nothing.
/// </summary>
public static class OpportunisticFire
{
    /// <summary>A melee hostile closing in counts this much beyond reach (it walks into the swing).</summary>
    public const float MeleeClosingSlackTiles = 1f;

    /// <summary>A hostile that dies to one hit counts this many tiles nearer (a kill removes its damage for good).</summary>
    public const float OneHitBonusTiles = 4f;

    /// <summary>Can the weapon hit <paramref name="c"/> now? Melee: within reach (+1 while it closes in) with nothing
    /// solid between; ranged: line of sight within <paramref name="fireRange"/>.</summary>
    public static bool Hittable(in FireCandidate c, WeaponStyle style, float reach, float fireRange) =>
        c.Clear && (style == WeaponStyle.Melee
            ? c.Dist <= reach + (c.Closing > 0.02f ? MeleeClosingSlackTiles : 0f)
            : c.Dist <= fireRange);

    /// <summary>Lower = hit first: <see cref="ThreatRules.Priority"/> (nearest soon, shooters and casters first), and a
    /// hostile one hit kills a little nearer still.</summary>
    public static float Score(in FireCandidate c, int hitDamage) =>
        ThreatRules.Priority(c.Dist, c.Closing, c.Shooter, c.Caster) - (hitDamage > 0 && c.Life <= hitDamage ? OneHitBonusTiles : 0f);

    /// <summary>The hostile to use the weapon on now: <paramref name="preferred"/> (the attack's target) when it is
    /// hittable, else the best hittable one by <see cref="Score"/> (ties: lower id), else null.</summary>
    public static int? Pick(IReadOnlyList<FireCandidate> cs, WeaponStyle style, float reach, float fireRange,
        int? preferred = null, int hitDamage = 0)
    {
        int? best = null;
        float bestScore = float.MaxValue;
        foreach (var c in cs)
        {
            if (!Hittable(c, style, reach, fireRange)) continue;
            if (c.Id == preferred) return c.Id;
            float s = Score(c, hitDamage);
            if (s < bestScore || (s == bestScore && best is { } b && c.Id < b))
            {
                best = c.Id;
                bestScore = s;
            }
        }
        return best;
    }
}

/// <summary>
/// attack target "all": when to give up the current target for another one, so the picker doesn't stay locked on a far
/// or unreachable goblin while near ones could be fought. Hysteresis: a switch needs the reason to hold for a while,
/// and the current target hittable resets it.
/// <list type="bullet">
/// <item>Another hostile has been hittable for <see cref="HittableTicks"/> while the current target was not.</item>
/// <item>Another hostile has been at least <see cref="NearerTiles"/> nearer than the current target for
/// <see cref="NearerTicks"/> (and the current target not hittable).</item>
/// </list>
/// </summary>
public sealed class TargetSwitch
{
    public const int HittableTicks = 20, NearerTicks = 45;
    public const float NearerTiles = 8f;

    private int _hittable, _nearer;

    public void Reset() => _hittable = _nearer = 0;

    /// <param name="currentHittable">The current target can be hit right now.</param>
    /// <param name="currentDist">Distance to the current target (tiles).</param>
    /// <param name="hittableOther">The best other hostile hittable now (<see cref="OpportunisticFire.Pick"/>), or null.</param>
    /// <param name="nearestOther">The nearest other visible attackable hostile within the attack's radius, or null.</param>
    /// <returns>The id to switch to, or null to keep the target.</returns>
    public int? Tick(bool currentHittable, float currentDist, int? hittableOther, (int Id, float Dist)? nearestOther)
    {
        if (currentHittable)
        {
            Reset();
            return null;
        }
        _hittable = hittableOther != null ? _hittable + 1 : 0;
        _nearer = nearestOther is { } n && n.Dist + NearerTiles < currentDist ? _nearer + 1 : 0;
        if (_hittable >= HittableTicks && hittableOther is { } h)
        {
            Reset();
            return h;
        }
        if (_nearer >= NearerTicks && nearestOther is { } m)
        {
            Reset();
            return m.Id;
        }
        return null;
    }
}
