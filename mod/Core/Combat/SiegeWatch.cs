namespace LlmPlayer.Core.Combat;

/// <summary>
/// Slow attrition the player can't answer from where it stands: hits keep coming over a long time (projectiles through
/// blocks, a flyer now and then) while nothing is hit back and the player hardly moves. Seen in play (instance 0,
/// the Underworld roof, three deaths): standing at a shaft's end on the cavern's roof for 15-30 game minutes during
/// place/mine tasks, Demon Sickles, Burning Spheres and Hellbats did ~10 hits each time, about one every two minutes
/// (far too slow for <see cref="UnderFire"/>, which reacts to 2 hits within 8 s), auto-defend never had a target, and
/// the life ran out. Engine (100-underworld-waves-roof-*: the same spot, waves in the cavern below): 5-6 Burning
/// Sphere hits per 5 min, 0 kills, with any weapon.
/// <para>It only tells the LLM (the decision to leave, open a window or go down is strategy): an alert when
/// <see cref="HitsToAlert"/> hits fall within <see cref="WindowTicks"/>, none of them answered by a hit landed since
/// the first, all within <see cref="StayTiles"/> of where the first was taken. At most one alert per
/// <see cref="RepeatTicks"/>.</para>
/// </summary>
public sealed class SiegeWatch
{
    public const int HitsToAlert = 3;
    public const int WindowTicks = 360 * 60;
    public const float StayTiles = 6f;
    public const int RepeatTicks = 180 * 60;

    private readonly List<(long Tick, float X, float Y, string Source)> _hits = new();
    private long _lastAlert = -1_000_000;

    /// <summary>Feed one hit taken (contact or projectile) at the player's tile position.</summary>
    /// <returns>The hits of the episode (oldest first) when this hit completes an alert; null otherwise.</returns>
    public IReadOnlyList<string>? Hit(long now, float x, float y, string source)
    {
        _hits.RemoveAll(h => now - h.Tick > WindowTicks);
        // Moved away from where the earlier hits were taken: a new spot, start over there.
        if (_hits.Count > 0 && MathF.Max(MathF.Abs(_hits[0].X - x), MathF.Abs(_hits[0].Y - y)) > StayTiles) _hits.Clear();
        _hits.Add((now, x, y, source));
        if (_hits.Count < HitsToAlert || now - _lastAlert < RepeatTicks) return null;
        _lastAlert = now;
        var list = _hits.Select(h => h.Source).ToList();
        _hits.Clear();
        return list;
    }

    /// <summary>The player hit an NPC: the fight answers, the attrition count starts over.</summary>
    public void Landed() => _hits.Clear();

    /// <summary>"Burning Sphere x2, Hellbat" (most first).</summary>
    public static string Summary(IReadOnlyList<string> sources) =>
        string.Join(", ", sources.GroupBy(s => s).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key));
}
