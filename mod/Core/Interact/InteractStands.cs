using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Interact;

/// <summary>
/// Where the player can stand to use an object (a chest, a dresser's drawers): every known standing position
/// (feet-left tile, 2×3 body clear, ground under a foot) from which one of the object's tiles is in vanilla's tile
/// interaction range (<see cref="InteractMath.InTileInteractionRange"/>, Player.tileRangeX/Y, default 5 across and 4
/// up/down) wherever in that tile the body ends up. Vanilla checks only the distance, not walls in between, so a
/// stand in the next cave pocket works as well as one in front of the chest. Seen in the real game: a Gold Chest in a
/// pocket too low to stand in; move_to / loot_chest aimed at the chest's own floor (tolerance 2) and failed
/// "goal_not_standable: no standable position within 3 tiles", though it could be opened from 5 tiles aside.
/// </summary>
public static class InteractStands
{
    public const int PlayerWidthPx = PlayerPhysics.HitboxWidthPx, PlayerHeightPx = PlayerPhysics.HitboxHeightPx;

    /// <summary>Stands around the object whose tiles are columns <paramref name="ox"/>..ox+w-1, rows
    /// <paramref name="oy"/>..oy+h-1. Only known tiles count (fair vision: body cells and ground must not be Unknown).</summary>
    public static HashSet<TilePoint> Find(ITileGrid grid, int ox, int oy, int w, int h, int rangeX, int rangeY)
    {
        var set = new HashSet<TilePoint>();
        for (int y = oy - rangeY - 2; y <= oy + h + rangeY + 3; y++)
            for (int x = ox - rangeX - 3; x <= ox + w + rangeX + 2; x++)
            {
                var t = new TilePoint(x, y);
                if (InRangeFrom(t, ox, oy, w, h, rangeX, rangeY) && Standable(grid, t)) set.Add(t);
            }
        return set;
    }

    /// <summary>
    /// Is a tile of the object in interaction range from anywhere the body can be while standing on tile
    /// <paramref name="t"/>? The feet rest on top of row t.Y + 1; horizontally the standing tile is the rounded body
    /// position, so the hitbox's left edge lies in [16·x − 2, 16·x + 14) px (as <see cref="Npc.TalkStands"/>). The same
    /// object tile must be in range from both ends (the test is monotone in x).
    /// </summary>
    public static bool InRangeFrom(TilePoint t, int ox, int oy, int w, int h, int rangeX, int rangeY)
    {
        float top = (t.Y + 1) * 16f - PlayerHeightPx;
        float shift = PlayerPhysics.CenterOffset * 16f;
        float lo = t.X * 16f + shift - 8f, hi = t.X * 16f + shift + 8f - 0.01f;
        for (int ty = oy; ty < oy + h; ty++)
            for (int tx = ox; tx < ox + w; tx++)
                if (InteractMath.InTileInteractionRange(lo, top, PlayerWidthPx, PlayerHeightPx, rangeX, rangeY, tx, ty)
                    && InteractMath.InTileInteractionRange(hi, top, PlayerWidthPx, PlayerHeightPx, rangeX, rangeY, tx, ty))
                    return true;
        return false;
    }

    /// <summary>Would a plain walk to <paramref name="goal"/> find somewhere to stop: the goal itself or a cell within
    /// the pathfinder's goal search radius where the body can stand (known tiles only)? When not, the walk to an object
    /// heads for a stand in reach (<see cref="Find"/>) or digs one, instead of failing "goal_not_standable".</summary>
    public static bool PlainGoalStandable(ITileGrid g, TilePoint goal, int radius = Pathfinder.GoalSearchRadius)
    {
        for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
                if (Standable(g, new TilePoint(goal.X + dx, goal.Y + dy))) return true;
        return false;
    }

    /// <summary>A known body-sized standing spot (feet-left tile <paramref name="t"/>).</summary>
    public static bool Standable(ITileGrid g, TilePoint t)
    {
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
                if (g.Get(t.X + dx, t.Y - dy).Kind == TileKind.Unknown) return false;
        return Pathfinder.CanStand(g, t);
    }

    /// <summary>The reason a walk to an object failed, in words the LLM can act on: a bare "goal_not_standable" becomes
    /// "no place to stand within reach …".</summary>
    public static string ExplainWalkFailure(string? why, string what, int rangeX, int rangeY) =>
        why?.StartsWith("goal_not_standable", StringComparison.Ordinal) == true
            ? $"no place to stand within reach of {what} ({rangeX} tiles across, {rangeY} up/down) and none can be dug: the blocks around it " +
              "are too hard for the pickaxe, protected or unseen. Mine or blast a 2-wide, 3-tall pocket beside it, or light / explore around it first"
            : why ?? "no reason";
}
