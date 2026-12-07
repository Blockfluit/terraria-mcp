namespace LlmPlayer.Core.Combat;

/// <summary>
/// set_reflexes keep_buffs: buff potions a reflex drinks again the moment their buff is gone, whatever task runs, as
/// vanilla's Quick Buff key does (an instant drink, no item use). Engine (docs/bosses/moon-lord.md 'LLM steering'):
/// Endurance re-drunk with use_item + a new attack call won nothing back (31 of 40 vs 30 of 40 when it just runs out),
/// refreshed without touching the attack 19 of 20.
/// </summary>
public static class KeepBuffs
{
    /// <param name="Active">Its buff is on now.</param>
    /// <param name="Slot">An inventory slot holding one, or -1.</param>
    public readonly record struct Want(int ItemType, bool Active, int Slot);

    /// <summary>The slot to drink from now, or -1: the first listed potion whose buff is off and that is carried.
    /// Never while the player can't drink (dead, cursed, stunned) or every buff slot is taken.</summary>
    public static int Next(IEnumerable<Want> wants, bool canDrink)
    {
        if (!canDrink) return -1;
        foreach (var w in wants)
            if (!w.Active && w.Slot >= 0) return w.Slot;
        return -1;
    }
}
