namespace LlmPlayer.Core.Combat;

/// <summary>
/// Stops ranged fire at a target the shots never reach (pure). The line-of-fire checks pass on what the player can
/// see, yet the shots may still end in a wall (unseen blocks in a dark temple, a falling arrow's arc, a lip the
/// straight line misses). Seen in instance 0: idle auto-defend fired 240 Wooden Arrows at Lihzahrds behind temple walls.
/// After <see cref="MaxMisses"/> own shots at one NPC with no hit on it, it is no target for ranged fire for
/// <see cref="BlockTicks"/>, twice as long after each further round of misses (up to 16x); any hit on it starts over.
/// </summary>
public sealed class FutileFire
{
    public const int MaxMisses = 8;
    public const int BlockTicks = 30 * 60;

    private readonly Dictionary<int, (int Type, int Misses, long Until, int Blocks)> _npcs = new();

    /// <summary>A new own shot aimed at NPC slot <paramref name="id"/> of <paramref name="type"/>.</summary>
    public void Shot(int id, int type, long tick)
    {
        (int Type, int Misses, long Until, int Blocks) e = _npcs.TryGetValue(id, out var o) && o.Type == type ? o : (type, 0, 0L, 0);
        if (e.Until > tick) return;
        if (++e.Misses >= MaxMisses) e = (type, 0, tick + ((long)BlockTicks << Math.Min(e.Blocks, 4)), e.Blocks + 1);
        _npcs[id] = e;
    }

    /// <summary>An own hit landed on NPC slot <paramref name="id"/>.</summary>
    public void Hit(int id) => _npcs.Remove(id);

    /// <summary>The NPC in slot <paramref name="id"/> (of <paramref name="type"/>) took <see cref="MaxMisses"/> shots
    /// without a hit less than <see cref="BlockTicks"/> ago.</summary>
    public bool Blocked(int id, int type, long tick) => _npcs.TryGetValue(id, out var e) && e.Type == type && e.Until > tick;

    public void Clear() => _npcs.Clear();
}
