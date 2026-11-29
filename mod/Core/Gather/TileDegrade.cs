namespace LlmPlayer.Core.Gather;

/// <summary>
/// A pickaxe hit on grass or moss doesn't break the block: vanilla turns it into its soil first (Jungle Grass → Mud,
/// Grass / Corrupt / Crimson / Hallowed Grass → Dirt, moss → Stone, Ash Grass → Ash), and only the next hits break it.
/// Seen in the engine: mine_area on a 3x1 strip of Jungle Grass reported "mined 3/3" and left three Mud blocks, because
/// a changed tile type counted as "gone" (that check exists for walks that put a platform where a mined tile was).
/// Pure: the mod passes the soil a degrading type turns into (from TileID constants).
/// </summary>
public static class TileDegrade
{
    /// <summary>Is the change <paramref name="before"/> → <paramref name="after"/> at a tile still being mined just
    /// the first hit on grass/moss? Then keep mining the soil instead of counting the tile as done.</summary>
    /// <param name="soilOf">Grass/moss type → the soil it degrades into; types not in it never degrade.</param>
    public static bool IsDegraded(int before, int after, IReadOnlyDictionary<int, int> soilOf) =>
        before != after && soilOf.TryGetValue(before, out int soil) && soil == after;
}
