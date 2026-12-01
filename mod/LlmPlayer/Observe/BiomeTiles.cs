using LlmPlayer.Core.Grid;
using Terraria.ID;

namespace LlmPlayer.Observe;

/// <summary>Which biome a vanilla block type is typical of (<see cref="TileInfo.Biome"/>, see <see cref="BiomeTile"/>).</summary>
public static class BiomeTiles
{
    private static BiomeTile[]? _table;

    public static BiomeTile Of(int type)
    {
        var t = _table ??= Build();
        return type >= 0 && type < t.Length ? t[type] : BiomeTile.None;
    }

    private static BiomeTile[] Build()
    {
        var t = new BiomeTile[TileID.Count];
        void Mark(BiomeTile b, params int[] types)
        {
            foreach (int ty in types) t[ty] |= b;
        }
        Mark(BiomeTile.Desert, TileID.HardenedSand, TileID.Sandstone, TileID.DesertFossil,
            TileID.CorruptHardenedSand, TileID.CorruptSandstone, TileID.CrimsonHardenedSand, TileID.CrimsonSandstone,
            TileID.HallowHardenedSand, TileID.HallowSandstone);
        Mark(BiomeTile.Jungle, TileID.Mud, TileID.JungleGrass, TileID.Chlorophyte);
        Mark(BiomeTile.Snow, TileID.SnowBlock, TileID.IceBlock, TileID.CorruptIce, TileID.FleshIce, TileID.HallowedIce);
        Mark(BiomeTile.Corrupt, TileID.Ebonstone, TileID.CorruptGrass, TileID.Ebonsand, TileID.CorruptHardenedSand,
            TileID.CorruptSandstone, TileID.CorruptIce, TileID.Demonite);
        Mark(BiomeTile.Crimson, TileID.Crimstone, TileID.CrimsonGrass, TileID.Crimsand, TileID.CrimsonHardenedSand,
            TileID.CrimsonSandstone, TileID.FleshIce, TileID.Crimtane);
        Mark(BiomeTile.Hallow, TileID.Pearlstone, TileID.HallowedGrass, TileID.Pearlsand, TileID.HallowHardenedSand,
            TileID.HallowSandstone, TileID.HallowedIce);
        Mark(BiomeTile.Dungeon, TileID.BlueDungeonBrick, TileID.GreenDungeonBrick, TileID.PinkDungeonBrick);
        Mark(BiomeTile.Mushroom, TileID.MushroomGrass);
        return t;
    }
}
