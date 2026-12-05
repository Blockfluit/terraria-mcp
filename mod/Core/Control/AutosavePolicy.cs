namespace LlmPlayer.Core.Control;

/// <summary>
/// When the mod saves the game (world + player + map) on its own: right after a vanilla downed flag turns on (a boss or
/// event beaten; the real game was once killed before vanilla's 10-minute autosave and a Golem kill was lost), and every
/// <see cref="IntervalSec"/> of play with no boss alive. Never while a save runs: a pending boss save waits for it.
/// Pure: the mod feeds it a clock, the count of true downed flags, whether a boss lives and whether a save is running.
/// </summary>
public sealed class AutosavePolicy
{
    public const double IntervalSec = 600;

    private int? _downed;
    private bool _pendingBoss;
    private double? _lastSave;

    /// <summary>"boss_killed", "timer" or null (no save now). A returned reason counts as a save started now.</summary>
    public string? Tick(double nowSec, int downedCount, bool bossAlive, bool saving)
    {
        if (downedCount > _downed) _pendingBoss = true;
        _downed = downedCount;
        _lastSave ??= nowSec; // the timer starts with the session (the world was just loaded from disk)
        if (saving) return null;
        string? reason = _pendingBoss ? "boss_killed" : !bossAlive && nowSec - _lastSave >= IntervalSec ? "timer" : null;
        if (reason != null) Saved(nowSec);
        return reason;
    }

    /// <summary>A save started now (also a manual save_game): restarts the timer.</summary>
    public void Saved(double nowSec)
    {
        _pendingBoss = false;
        _lastSave = nowSec;
    }
}
