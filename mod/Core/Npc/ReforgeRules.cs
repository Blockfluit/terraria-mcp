namespace LlmPlayer.Core.Npc;

/// <summary>The Goblin Tinkerer's reforge price and the reforge tool's stop rule.</summary>
public static class ReforgeRules
{
    /// <summary>Vanilla's price (tModLoader 1.4.4 Main.DrawInventory): <paramref name="basePrice"/> (value × stack,
    /// after ItemLoader.ReforgePrice) −20% with a Discount Card, × the NPC's happiness price adjustment, then a third.
    /// Integer truncation at each step as vanilla.</summary>
    public static int Price(int basePrice, bool discount, double priceAdjustment)
    {
        int n = basePrice;
        if (discount) n = (int)(n * 0.8);
        n = (int)(n * priceAdjustment);
        return n / 3;
    }

    /// <summary>Is <paramref name="prefix"/> one of the wanted ones (trimmed, case-insensitive)?</summary>
    public static bool Wanted(string prefix, IEnumerable<string> until) =>
        until.Any(u => string.Equals(u.Trim(), prefix, StringComparison.OrdinalIgnoreCase));
}
