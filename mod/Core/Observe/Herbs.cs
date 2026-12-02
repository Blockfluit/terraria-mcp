namespace LlmPlayer.Core.Observe;

/// <summary>
/// Herb tiles (vanilla 1.4.4): type 82 sprout, 83 grown, 84 blooming; style = frameX / 18 (0 Daybloom .. 6 Shiverthorn).
/// Most herbs stay type 83 and only look bloomed while their condition holds (Daybloom by day, Moonglow at night...):
/// the game's WorldGen.IsHarvestableHerbWithSeed decides that, both for the bloomed drawing and the seed drop, so the
/// caller passes its answer as <c>blooming</c>.
/// </summary>
public static class Herbs
{
    public const int Sprout = 82, Grown = 83, Blooming = 84;

    public static readonly string[] Names = { "Daybloom", "Moonglow", "Blinkroot", "Deathweed", "Waterleaf", "Fireblossom", "Shiverthorn" };

    /// <summary>"Daybloom (blooming)", "Daybloom" (grown, cut gives the herb but no seeds), "Daybloom (sprout)", or null
    /// when the tile is not a herb.</summary>
    public static string? Describe(int type, int frameX, bool blooming)
    {
        if (type is < Sprout or > Blooming) return null;
        int style = frameX / 18;
        if (style < 0 || style >= Names.Length) return null;
        string name = Names[style];
        return type == Sprout ? name + " (sprout)" : blooming ? name + " (blooming)" : name;
    }
}
