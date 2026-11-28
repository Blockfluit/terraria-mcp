namespace LlmPlayer.Core.Combat;

/// <summary>
/// Hostile projectiles worth dodging (Queen Bee's stingers, a Hornet's, a Skeleton Archer's arrows ...): which of the
/// visible ones will pass close to the player soon, assuming each keeps its velocity. They are then handed to
/// <see cref="Evasion"/> as extra hostiles (<see cref="EvasionInputs.Others"/>), so the same contact forecast that
/// dodges a dash also steps out of a stinger's line. Generic: only positions and velocities.
/// </summary>
public static class ProjectileThreats
{
    /// <summary>Only projectiles whose closest approach comes within this many ticks (the ranged evasion horizon).</summary>
    public const int HorizonTicks = Evasion.RangedHorizon;

    /// <summary>Closest approach (centre to centre, tiles) that counts as "coming at me": the player's half-height
    /// plus the projectile's half-size plus a margin.</summary>
    public const float MissTiles = 3f;

    /// <summary>At most this many (the soonest): every one costs a forecast per maneuver per tick.</summary>
    public const int MaxThreats = 6;

    /// <summary>Ticks until the closest approach and the distance then, for a projectile at offset (dx, dy) from the
    /// player's centre (tiles) moving at (vx, vy) tiles/tick (the player assumed still).</summary>
    public static (float Ticks, float MissTiles) ClosestApproach(float dx, float dy, float vx, float vy)
    {
        float v2 = vx * vx + vy * vy;
        if (v2 < 1e-6f) return (0f, MathF.Sqrt(dx * dx + dy * dy));
        float t = -(dx * vx + dy * vy) / v2;
        if (t < 0f) t = 0f;
        float mx = dx + vx * t, my = dy + vy * t;
        return (t, MathF.Sqrt(mx * mx + my * my));
    }

    /// <summary>Closest approach within <see cref="HorizonTicks"/> of a projectile that also falls (its
    /// <see cref="EnemyMotion.Gravity"/>, tiles/tick², capped at <see cref="EnemyMotion.MaxFall"/>), tick by tick.</summary>
    public static (float Ticks, float MissTiles) ClosestApproach(in EnemyMotion p, float playerCx, float playerCy)
    {
        if (p.Gravity <= 0f) return ClosestApproach(p.CX - playerCx, p.CY - playerCy, p.VX, p.VY);
        float x = p.CX - playerCx, y = p.CY - playerCy, vy = p.VY;
        float best = MathF.Sqrt(x * x + y * y), bestT = 0f;
        for (int t = 1; t <= HorizonTicks; t++)
        {
            vy = Math.Min(vy + p.Gravity, Math.Max(p.MaxFall, p.VY));
            x += p.VX;
            y += vy;
            float d = MathF.Sqrt(x * x + y * y);
            if (d < best)
            {
                best = d;
                bestT = t;
            }
        }
        return (bestT, best);
    }

    /// <summary>
    /// The projectiles to dodge, soonest first, at most <see cref="MaxThreats"/>: their closest approach to the player's
    /// centre (<paramref name="playerCx"/>, <paramref name="playerCy"/>, tiles) is within <see cref="MissTiles"/> plus
    /// the projectile's size, and within <see cref="HorizonTicks"/>; one already within that distance counts too.
    /// Moving away (closest approach now and farther than that) never counts.
    /// </summary>
    public static List<EnemyMotion> Select(IEnumerable<EnemyMotion> projectiles, float playerCx, float playerCy)
    {
        var picked = new List<(float T, EnemyMotion M)>();
        foreach (var p in projectiles)
        {
            var (t, miss) = ClosestApproach(p, playerCx, playerCy);
            if (t > HorizonTicks || miss > MissTiles + MathF.Max(p.HalfW, p.HalfH)) continue;
            picked.Add((t, p));
        }
        return picked.OrderBy(x => x.T).Take(MaxThreats).Select(x => x.M).ToList();
    }

    /// <summary>A projectile's fall acceleration (tiles/tick²) from its vertical speed now and one tick ago: the
    /// increase, if it is plausibly gravity (0..<see cref="MaxGravity"/>); otherwise 0. Projectiles don't say
    /// whether they fall (a stinger flies straight for a few ticks, then drops), so watching is the generic way.</summary>
    public static float EstimateGravity(float vyNow, float vyLastTick)
    {
        float g = vyNow - vyLastTick;
        return g > 0.0005f && g <= MaxGravity ? g : 0f;
    }

    /// <summary>0.5 px/tick² in tiles: more than any arrow-like gravity (0.1-0.4 px/tick²).</summary>
    public const float MaxGravity = 0.5f / 16f;
}
