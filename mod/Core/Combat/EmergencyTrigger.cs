namespace LlmPlayer.Core.Combat;

/// <summary>
/// When to use the emergency item (set_reflexes <c>emergency_item</c> / <c>emergency_below</c>, both the LLM's choice;
/// e.g. a Recall Potion at 12 % life). Instance 0 died at 26 of 400 life with Potion Sickness on: no heal was possible,
/// the attack's retreat had nowhere to run in a Hellstone pit, and a Recall Potion sat in the inventory.
/// <list type="bullet">
/// <item>It fires when life is below <c>below × max</c> (checked after the tick's quick-heal, so a heal that brings the
/// life back up comes first) and the item is in the inventory.</item>
/// <item>It also fires earlier when no quick-heal can help (Potion Sickness, no healing potion) and life is within
/// <see cref="HitsToDeath"/> of the biggest hit taken in the last <see cref="HitWindowTicks"/>: the use takes time
/// (a swing to finish, then the item's own use), and hits of ~50 a second leave no time once life is below one hit.
/// Seen in instance 0 (Basilisks, Hardmode desert): 152 → 90 → 26 → dead, with Potion Sickness on.</item>
/// <item>Once per emergency: after a use that worked it is spent until life has been out of danger again
/// (a Recall that put the player home at 20 life must not drink the next one).</item>
/// <item>A use the guard refused (Horrified, Queen Bee alive) is retried after <see cref="RetryTicks"/>; a use the game
/// didn't make (the hand was switched under it, a swing in the way) after <see cref="FailRetryTicks"/>: at 26 life a
/// 5 s pause is death.</item>
/// </list>
/// </summary>
public sealed class EmergencyTrigger
{
    public const float DefaultBelow = 0.12f;
    public const int RetryTicks = 5 * 60;
    public const int FailRetryTicks = 15;
    /// <summary>Hits counted for the early trigger: the biggest one taken this long ago or later.</summary>
    public const int HitWindowTicks = 5 * 60;
    /// <summary>Early trigger: life at or below this many of the biggest recent hit, with no heal possible.</summary>
    public const float HitsToDeath = 2f;

    private bool _spent;
    private int _cooldown;

    /// <summary>Spent: used in this emergency, armed again once life is out of danger.</summary>
    public bool Spent => _spent;

    /// <summary>Ticks until a failed or refused use is tried again (0 = ready).</summary>
    public int Cooldown => _cooldown;

    /// <summary>True: start using the item now (<see cref="Check"/> without the reason).</summary>
    public bool Tick(int life, int lifeMax, float below, bool hasItem, int recentMaxHit = 0, bool canHeal = true) =>
        Check(life, lifeMax, below, hasItem, recentMaxHit, canHeal).Fire;

    /// <summary>One tick: whether to use the item now, and why (or why not, while life is in danger).</summary>
    public EmergencyCheck Check(int life, int lifeMax, float below, bool hasItem, int recentMaxHit = 0, bool canHeal = true)
    {
        if (_cooldown > 0) _cooldown--;
        if (below <= 0f || lifeMax <= 0 || life <= 0) return default;
        bool low = life < below * lifeMax;
        bool close = CloseToDeath(life, recentMaxHit, canHeal);
        if (!low && !close)
        {
            _spent = false;
            return default;
        }
        string why = low
            ? $"life {life}/{lifeMax} is below emergency_below {below:0.##} ({(int)Math.Ceiling(below * lifeMax)})"
            : $"life {life}/{lifeMax} is within {HitsToDeath:0.#} hits of {recentMaxHit} (the biggest of the last {HitWindowTicks / 60} s) and no quick-heal can help";
        if (!hasItem) return new EmergencyCheck(false, true, why, "the emergency item is not in the inventory");
        if (_spent) return new EmergencyCheck(false, true, why, "already used in this emergency (armed again once life is out of danger)");
        if (_cooldown > 0) return new EmergencyCheck(false, true, why, $"retrying in {_cooldown} ticks after a failed/refused use");
        return new EmergencyCheck(true, true, why, null);
    }

    /// <summary>No quick-heal possible and life within <see cref="HitsToDeath"/> of the biggest recent hit.</summary>
    public static bool CloseToDeath(int life, int recentMaxHit, bool canHeal) =>
        !canHeal && recentMaxHit > 0 && life > 0 && life <= HitsToDeath * recentMaxHit;

    /// <summary>The use ended: <paramref name="ok"/> = the game used the item; <paramref name="refused"/> = the guard
    /// refused it (retried after <see cref="RetryTicks"/>), else a failed use is retried after <see cref="FailRetryTicks"/>.</summary>
    public void Used(bool ok, bool refused = false)
    {
        if (ok) _spent = true;
        else _cooldown = refused ? RetryTicks : FailRetryTicks;
    }

    public void Reset()
    {
        _spent = false;
        _cooldown = 0;
    }
}

/// <param name="Fire">Use the item now.</param>
/// <param name="Danger">Life is in danger (below the threshold or close to death); false = nothing to report.</param>
/// <param name="Why">Why life counts as in danger.</param>
/// <param name="Skip">Why the item is not used although life is in danger (null when it fires).</param>
public readonly record struct EmergencyCheck(bool Fire, bool Danger, string? Why, string? Skip);

/// <summary>Damage the player took recently (ticks and amounts), for the emergency's early trigger.</summary>
public sealed class RecentHits
{
    private readonly Queue<(ulong Tick, int Damage)> _hits = new();

    public void Note(ulong tick, int damage)
    {
        if (damage > 0) _hits.Enqueue((tick, damage));
        while (_hits.Count > 32) _hits.Dequeue();
    }

    /// <summary>The biggest hit taken within <paramref name="window"/> ticks before <paramref name="now"/>; 0 if none.</summary>
    public int MaxSince(ulong now, int window)
    {
        while (_hits.Count > 0 && (now < _hits.Peek().Tick || now - _hits.Peek().Tick > (ulong)window)) _hits.Dequeue();
        int max = 0;
        foreach (var h in _hits) max = Math.Max(max, h.Damage);
        return max;
    }

    public void Clear() => _hits.Clear();
}

/// <summary>
/// Rate limit for decision log lines (one line per reflex decision in client.log): a line is written when the
/// decision or its reason changes, or when the same one repeats after <see cref="RepeatTicks"/>.
/// </summary>
public sealed class DecisionThrottle
{
    public const int RepeatTicks = 10 * 60;
    private readonly Dictionary<string, (string Text, ulong Tick)> _last = new();

    public bool ShouldLog(string key, string text, ulong now)
    {
        if (_last.TryGetValue(key, out var l) && l.Text == text && now >= l.Tick && now - l.Tick < RepeatTicks) return false;
        _last[key] = (text, now);
        return true;
    }

    /// <summary>Forget a key (its state is over: the next decision is logged at once).</summary>
    public void Clear(string key) => _last.Remove(key);
}
