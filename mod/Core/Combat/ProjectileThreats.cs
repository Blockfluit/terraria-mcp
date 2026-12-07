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
    /// <see cref="EnemyMotion.Gravity"/>, tiles/tick², capped at <see cref="EnemyMotion.MaxFall"/>), tick by tick; a
    /// bouncing one (<see cref="EnemyMotion.Bounce"/>) bounces off <paramref name="floorBottom"/> (the floor's top edge,
    /// tiles; +∞ = none) and rolls on it.</summary>
    public static (float Ticks, float MissTiles) ClosestApproach(in EnemyMotion p, float playerCx, float playerCy,
        float floorBottom = float.PositiveInfinity)
    {
        if (p.Gravity <= 0f && p.Growth == 1f && p.Homing <= 0f) return ClosestApproach(p.CX - playerCx, p.CY - playerCy, p.VX, p.VY);
        float x = p.CX - playerCx, y = p.CY - playerCy, vx = p.VX, vy = p.VY;
        // Only a ball that starts above the floor bounces off it (one below it is in another room).
        float floor = p.Bounce > 0f && p.CY + p.HalfH <= floorBottom + 0.01f ? floorBottom - playerCy : float.PositiveInfinity;
        float best = MathF.Sqrt(x * x + y * y), bestT = 0f;
        for (int t = 1; t <= HorizonTicks; t++)
        {
            if (p.Gravity > 0f) vy = Math.Min(vy + p.Gravity, Math.Max(p.MaxFall, p.VY));
            (vx, vy) = EnemyMotion.Grow(vx, vy, p.Growth);
            (vx, vy) = p.Home(vx, vy, x, y, 0f, 0f); // the player (still) is the origin
            x += vx;
            y += vy;
            if (y + p.HalfH > floor)
            {
                y = floor - p.HalfH;
                vy = EnemyMotion.Land(vy, p.Bounce);
                if (vy == 0f) vx *= p.GroundFriction;
            }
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
    /// Moving away (closest approach now and farther than that) never counts. Bouncing ones bounce off
    /// <paramref name="floorBottom"/> (the floor under the player, top edge, tiles). With the player's velocity
    /// (<paramref name="playerVx"/>, <paramref name="playerVy"/>, tiles/tick) a shot the player would run into counts too
    /// (the Cultist's Ice Mist drifts at 1 px/tick: engine, the bot ran into it at 5-6 px/tick, never dodging).
    /// </summary>
    public static List<EnemyMotion> Select(IEnumerable<EnemyMotion> projectiles, float playerCx, float playerCy,
        float floorBottom = float.PositiveInfinity, float playerVx = 0f, float playerVy = 0f)
    {
        var picked = new List<(float T, EnemyMotion M)>();
        foreach (var p in projectiles)
        {
            // A shot not fired yet (a Storm Diver's charge): it counts once it fires within the horizon.
            if (p.Lunge is { } lg)
            {
                if (lg.At <= HorizonTicks) picked.Add((lg.At, p));
                continue;
            }
            float reach = MissTiles + MathF.Max(p.HalfW, p.HalfH);
            var (t, miss) = ClosestApproach(p, playerCx, playerCy, floorBottom);
            if ((t > HorizonTicks || miss > reach) && (playerVx != 0f || playerVy != 0f))
                (t, miss) = ClosestApproach(p with { VX = p.VX - playerVx, VY = p.VY - playerVy }, playerCx, playerCy, floorBottom);
            if (t > HorizonTicks || miss > reach) continue;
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

    /// <summary>A shot's speed-up factor per tick from its velocity now and one tick ago: the ratio of the speeds when it
    /// keeps its heading (within ~8°), both velocity components scale by the same factor (gravity only adds to the
    /// vertical one) and it speeds up by more than 0.5 % and at most <see cref="MaxGrowth"/>; else 1.
    /// A Demon Sickle starts at 0.2 px/tick and speeds up to ~12 (measured in the engine): forecast as steady it looked
    /// harmless until it was too fast to dodge.</summary>
    public static float EstimateGrowth(float vx, float vy, float lastVx, float lastVy)
    {
        float sp = MathF.Sqrt(vx * vx + vy * vy), last = MathF.Sqrt(lastVx * lastVx + lastVy * lastVy);
        if (last < 1e-4f || sp <= last) return 1f;
        float cos = (vx * lastVx + vy * lastVy) / (sp * last);
        if (cos < 0.99f) return 1f;
        float r = sp / last;
        if (r <= 1.005f || r > MaxGrowth) return 1f;
        // Both components scale by r (gravity only adds to the vertical one: an arrow's vx stays put).
        const float tol = 0.02f / 16f;
        return MathF.Abs(vx - lastVx * r) <= tol + MathF.Abs(vx) * 0.002f && MathF.Abs(vy - lastVy * r) <= tol + MathF.Abs(vy) * 0.002f ? r : 1f;
    }

    /// <summary>Speed-ups above this per tick are not a steady acceleration (a turn, a bounce, a fresh shot).</summary>
    public const float MaxGrowth = 1.3f;
}
