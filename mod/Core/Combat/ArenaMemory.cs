namespace LlmPlayer.Core.Combat;

/// <summary>
/// The last arena given to <c>attack</c> for a boss, reused when the same boss (same NPC slot and type, still alive:
/// this fight) is attacked again without one. Seen in instance 0: an attack re-issued after a restart without
/// <c>arena</c> fought ±50 tiles around wherever the player stood.
/// </summary>
public sealed class ArenaMemory
{
    private (int Slot, int Type, ArenaBounds Arena)? _last;

    /// <summary>The arena to use and whether it was remembered. A given arena is stored; none given: the stored one if it is
    /// for this boss, else null. Not a boss: passed through.</summary>
    public (ArenaBounds? Arena, bool Reused) Resolve(int slot, int type, bool isBoss, ArenaBounds? given)
    {
        if (!isBoss) return (given, false);
        if (given is { } g) { _last = (slot, type, g); return (g, false); }
        return _last is { } l && l.Slot == slot && l.Type == type ? (l.Arena, true) : (null, false);
    }

    /// <summary>The boss was killed: the next one is another fight.</summary>
    public void Forget() => _last = null;
}
