namespace LlmPlayer.Core.Observe;

/// <summary>
/// Hallow crystals (vanilla 1.4.4 tile 129, TileID.Crystals): 1x1, non-solid, broken with a pickaxe. Styles
/// (frameX / 18) below 18 are Crystal Shards; from frameX 324 on it is the Gelatin Crystal (Queen Slime's summon),
/// as in vanilla WorldGen.KillTile_GetItemDrops.
/// </summary>
public static class Crystals
{
    public const int Type = 129;
    private const int GelatinFrameX = 324;

    /// <summary>"Crystal Shard", "Gelatin Crystal", or null when the tile is not tile 129.</summary>
    public static string? Name(int type, int frameX) =>
        type != Type ? null : frameX >= GelatinFrameX ? "Gelatin Crystal" : "Crystal Shard";
}
