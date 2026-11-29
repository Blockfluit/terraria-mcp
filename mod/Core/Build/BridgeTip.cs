using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Build;

/// <summary>
/// build_platforms out over lava or a deadly drop (the Wall of Flesh hellbridge): the tip of the bridge is the most
/// dangerous place to stand. A hit there (Hellbat, Lava Slime, Demon sickle) knocks the player ~4 tiles away from the
/// attacker; standing on the newest tile, a knockback toward the open end throws it straight off into the lava (engine
/// scenario 42). So over danger the stand keeps <see cref="Margin"/> finished tile between the body and the tile being
/// placed: the player never steps onto a tile before the next one beyond it is down, so there is always solid bridge
/// ahead of its feet, and the walks never bridge ahead on their own. Vanilla reach (5 tiles from the hitbox) still places
/// three tiles per stop. Benchmarked: a 2-tile margin made the build 50% slower (more time under fire, as many deaths);
/// holding back 10 tiles from the tip while hostiles were about made it 2.5 times slower and every run died (the
/// Underworld's damage rate, ~2 life a second, doesn't stop while one waits).
/// </summary>
public static class BridgeTip
{
    /// <summary>Finished row tiles kept between the body and the tile being placed when that tile is over danger.</summary>
    public const int Margin = 1;

    /// <summary>How far below the row a fall is followed looking for what it ends in.</summary>
    public const int ScanRows = 80;

    /// <summary>Would a player falling off row tile (<paramref name="x"/>, <paramref name="rowY"/>) die: lava or a
    /// hazard is the first thing below (lava burns whatever the fall height; even with Obsidian Skin the buff runs out
    /// in a lava sea), or there is no floor (solid, platform, water, honey) within <paramref name="safeFall"/> rows.
    /// Unknown tiles count as open air (a dark pit). Fair: tiles only.</summary>
    public static bool Dangerous(ITileGrid g, int x, int rowY, int safeFall)
    {
        for (int d = 1; d <= ScanRows; d++)
        {
            var k = g.Get(x, rowY + d).Kind;
            switch (k)
            {
                case TileKind.Lava:
                case TileKind.Hazard:
                    return true;
                case TileKind.Solid:
                case TileKind.Platform:
                    return d - 1 > safeFall;
                case TileKind.Water:
                case TileKind.Honey:
                    return false;
            }
        }
        return true;
    }

    /// <summary>Row tiles strictly between a body standing at <paramref name="stand"/> (feet-left; body columns X..X+1)
    /// and <paramref name="target"/>'s column: -1 when the target column is one of the body's.</summary>
    public static int Gap(TilePoint stand, TilePoint target) =>
        target.X > stand.X + 1 ? target.X - stand.X - 2
        : target.X < stand.X ? stand.X - target.X - 1
        : -1;
}

