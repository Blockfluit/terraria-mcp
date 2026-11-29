namespace LlmPlayer.Core.Gather;

/// <summary>
/// Smashing a Demon / Crimson Altar (collect with allow_altar), vanilla 1.4.4 rules (terraria.wiki.gg: Demon Altar):
/// <list type="bullet">
/// <item>Only a hammer of power 80+ (Pwnhammer and better) breaks one, and only in Hardmode; a weaker hammer, or any
/// hammer before Hardmode, does no damage and the hit hurts the player (half its life): refused up front.</item>
/// <item>Each smash adds ore of one tier, in turn by the count of altars smashed before it:
/// 0 → Cobalt/Palladium, 1 → Mythril/Orichalcum, 2 → Adamantite/Titanium, then again (with less ore each round).
/// The chat line ("Your world has been blessed with Cobalt!") says which one; it can also spawn Wraiths.</item>
/// </list>
/// </summary>
public static class AltarSmash
{
    /// <summary>Hammer power needed (the Pwnhammer has 80).</summary>
    public const int MinHammer = 80;

    /// <summary>Why the altar can't be smashed now, or null when it can.</summary>
    /// <param name="bestHammer">Highest hammer power in the inventory (0: none).</param>
    public static string? Refusal(bool hardMode, int bestHammer)
    {
        if (!hardMode)
            return "altars can only be smashed in Hardmode (after the Wall of Flesh); hitting one before that hurts you";
        if (bestHammer <= 0)
            return $"no hammer in inventory (altars need hammer power {MinHammer}: the Pwnhammer, a Wall of Flesh drop)";
        if (bestHammer < MinHammer)
            return $"your best hammer has power {bestHammer}; altars need {MinHammer} (the Pwnhammer, a Wall of Flesh drop); a weaker hammer only hurts you";
        return null;
    }

    /// <summary>Ore tier (1..3) the next smash adds, from the number of altars smashed so far in this world.</summary>
    public static int NextTier(int altarsSmashedBefore) => ((altarsSmashedBefore % 3) + 3) % 3 + 1;

    /// <summary>Generic name of a tier: the world has one ore of each pair (chosen at the first smash).</summary>
    public static string TierName(int tier) => tier switch
    {
        1 => "Cobalt/Palladium",
        2 => "Mythril/Orichalcum",
        3 => "Adamantite/Titanium",
        _ => "?",
    };

    /// <summary>Pick power needed to mine a tier's ore (100 / 110 / 150).</summary>
    public static int TierPickPower(int tier) => tier switch { 1 => 100, 2 => 110, 3 => 150, _ => 0 };
}
