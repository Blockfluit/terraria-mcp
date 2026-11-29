using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Combat;

/// <summary>
/// The vertical half of the fly_kite strategy (attack against flying bosses with wings): stay airborne in a height band
/// above the ground while the kite runs back and forth across the arena (at the wings' air speed, twice the run
/// speed). Measured flight (<see cref="FlightMath"/>): a ground jump plus wings climbs ~7.5 px/tick, hovering (hold
/// only while falling) flies every other tick, so Angel Wings hold a height for ~3.3 s.
/// <list type="bullet">
/// <item>On the ground: take off at once (jump and hold).</item>
/// <item>Below <see cref="Low"/> tiles above the ground: climb (hold); in the band: hover; above <see cref="High"/>:
/// let go (fall back into the band).</item>
/// <item>Flight time down to <see cref="ReserveTicks"/>: let go and drop to the floor (a platform row or the ground
/// refills the wings at once), keeping the reserve for one climbing dodge on the way.</item>
/// </list>
/// Evasion overrides it with the flight maneuvers (climb, hover, drop, sideways) whenever contact is coming.
/// </summary>
public sealed class FlyKite
{
    public const float DefaultLow = 7f, DefaultHigh = 13f;
    public const int ReserveTicks = 30, GroundScanTiles = 60;

    public float Low { get; init; } = DefaultLow;
    public float High { get; init; } = DefaultHigh;

    private bool _dropping;

    public void Reset() => _dropping = false;

    /// <summary>Dropping to the floor to refill the wings.</summary>
    public bool Dropping => _dropping;

    /// <param name="height">Feet above the ground below (tiles; <see cref="GroundBelow"/>).</param>
    /// <returns>Hold the jump key (climb / jump) or hover; neither = let go.</returns>
    public (bool Hold, bool Hover) Plan(in PlayerKinematics me, float height, FlightNow flight)
    {
        if (me.OnGround)
        {
            _dropping = false;
            return (true, false);
        }
        if (!_dropping && flight.WingLeft + (flight.RocketArmed ? flight.RocketLeft : 0) <= ReserveTicks) _dropping = true;
        if (_dropping) return (false, false);
        if (height < Low) return (true, false);
        if (height > High) return (false, false);
        return (false, true);
    }

    /// <summary>How high the feet are above the first solid ground below (platform rows don't count: the band is
    /// measured from the arena floor), +∞ when none within <see cref="GroundScanTiles"/>.</summary>
    public static float GroundBelow(ITileGrid g, in PlayerKinematics me, int maxDepth = GroundScanTiles)
    {
        int x0 = (int)MathF.Floor(me.X), x1 = (int)MathF.Floor(me.X + PlayerPhysics.HitboxWidth - 0.001f);
        int start = (int)MathF.Floor(me.Y) + 1;
        for (int y = start; y <= start + maxDepth; y++)
            for (int x = x0; x <= x1; x++)
            {
                var k = g.Get(x, y).Kind;
                if (k is TileKind.Solid or TileKind.Unknown or TileKind.Lava or TileKind.Water or TileKind.Honey) return y - (me.Y + 1f);
            }
        return float.PositiveInfinity;
    }
}

/// <summary>
/// Anticipating dashes (fly_kite against the Twins / the Eye): a boss that dashes re-aims at the player's centre when
/// a dash starts and then flies straight (Twins: ~13 px/tick for ~12 ticks, then slowing), too fast to dodge once it
/// has begun. So each dasher in range is also treated as if it dashed right now; evasion then keeps the player on a
/// path such a dash would miss (moving fast and changing height), instead of reacting when it is too late.
/// </summary>
public static class DashThreat
{
    /// <summary>Dash speed (tiles/tick), straight-flight ticks and the range (tiles, centre to centre) within which a
    /// dash is anticipated.</summary>
    public const float Speed = 13f / 16f, Range = 20f;
    public const int Ticks = 12;

    /// <summary>The hypothetical dash of each dasher within <paramref name="range"/> that isn't already dashing at the
    /// player (its real motion covers that one).</summary>
    public static List<EnemyMotion> Virtual(in PlayerKinematics me, IEnumerable<EnemyMotion> dashers,
        float speed = Speed, int ticks = Ticks, float range = Range)
    {
        float pcx = me.X + PlayerPhysics.HitboxWidth / 2f, pcy = me.Y + 1f - PlayerPhysics.HitboxHeightPx / 32f;
        var list = new List<EnemyMotion>();
        foreach (var d in dashers)
        {
            float dx = pcx - d.CX, dy = pcy - d.CY, dist = MathF.Sqrt(dx * dx + dy * dy);
            if (dist > range || dist < 0.01f || DashDetector.IsDash(me, d)) continue;
            list.Add(d with { VX = dx / dist * speed, VY = dy / dist * speed, Gravity = 0f, MoveTicks = ticks });
        }
        return list;
    }
}
