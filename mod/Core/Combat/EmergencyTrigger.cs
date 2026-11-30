namespace LlmPlayer.Core.Combat;

/// <summary>
/// When to use the emergency item (set_reflexes <c>emergency_item</c> / <c>emergency_below</c>, both the LLM's choice;
/// e.g. a Recall Potion at 12 % life). Instance 0 died at 26 of 400 life with Potion Sickness on: no heal was possible,
/// the attack's retreat had nowhere to run in a Hellstone pit, and a Recall Potion sat in the inventory.
/// <list type="bullet">
/// <item>It fires when life is below <c>below × max</c> (checked after the tick's quick-heal, so a heal that brings the
/// life back up comes first) and the item is in the inventory.</item>
/// <item>Once per emergency: after a use that worked it is spent until life has been back at or above the threshold
/// (a Recall that put the player home at 20 life must not drink the next one).</item>
/// <item>A use that failed or was refused (the teleport guard: Horrified, Queen Bee alive) is retried after
/// <see cref="RetryTicks"/>.</item>
/// </list>
/// </summary>
public sealed class EmergencyTrigger
{
    public const float DefaultBelow = 0.12f;
    public const int RetryTicks = 5 * 60;

    private bool _spent;
    private int _cooldown;

    /// <summary>Spent: used in this emergency, armed again once life is back above the threshold.</summary>
    public bool Spent => _spent;

    /// <summary>True: start using the item now.</summary>
    public bool Tick(int life, int lifeMax, float below, bool hasItem)
    {
        if (_cooldown > 0) _cooldown--;
        if (below <= 0f || lifeMax <= 0) return false;
        if (life <= 0 || life >= below * lifeMax)
        {
            if (life > 0) _spent = false;
            return false;
        }
        return hasItem && !_spent && _cooldown == 0;
    }

    /// <summary>The use ended: <paramref name="ok"/> = the game used the item.</summary>
    public void Used(bool ok)
    {
        if (ok) _spent = true;
        else _cooldown = RetryTicks;
    }

    public void Reset()
    {
        _spent = false;
        _cooldown = 0;
    }
}
