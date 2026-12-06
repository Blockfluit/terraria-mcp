using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Observe;

/// <summary>
/// When the game counts the player as in the Jungle (<c>Player.ZoneJungle</c>), and whether a spot is in the
/// Underground Jungle, the place Queen Bee is not enraged. Verified against the engine in test instance 2 (scenario
/// 78, docs/bosses/queen-bee.md "What makes a room count as jungle"):
/// <list type="bullet">
/// <item>The game scans a rectangle of <c>Main.buffScanAreaWidth</c> x <c>Main.buffScanAreaHeight</c> tiles centred
/// on the player's centre (scene metrics) and counts tiles by type. Jungle tiles = Jungle Grass, the jungle plants
/// (short and tall), Jungle Vines, Hive and Lihzahrd Brick (<see cref="Counts"/>). Mud does NOT count.</item>
/// <item>ZoneJungle = that count &gt;= <see cref="Threshold"/> (140).</item>
/// <item>Queen Bee enrages unless ZoneJungle and the player's top edge is at or below the surface layer line
/// (<c>position.Y &gt;= Main.worldSurface * 16</c>).</item>
/// </list>
/// For the player's own position the mod reports the game's count (what the biome music and background tell the
/// player anyway). For any other spot (an arena's ends) it can only count tiles the player has seen
/// (<see cref="Count"/> with a lookup that returns -1 for unseen tiles): a lower bound of what the game would count.
/// </summary>
public static class JungleZone
{
    /// <summary>Scene metrics' jungle threshold (<c>SceneMetrics.JungleTileThreshold</c>).</summary>
    public const int Threshold = 140;

    public const int JungleGrass = 60, JunglePlants = 61, JungleVines = 62, JunglePlants2 = 74, Hive = 225,
        LihzahrdBrick = 226, Mud = 59;

    /// <summary>Tile types the game adds up for the jungle biome.</summary>
    public static readonly int[] CountedTypes = { JungleGrass, JunglePlants, JungleVines, JunglePlants2, Hive, LihzahrdBrick };

    public static bool Counts(int tileType) => Array.IndexOf(CountedTypes, tileType) >= 0;

    /// <summary>The scan rectangle around a centre tile, clamped to the world (0..worldWidth-1, 0..worldHeight-1).
    /// Same arithmetic as the game: left = cx - width/2, top = cy - height/2.</summary>
    public static (int Left, int Top, int Right, int Bottom) ScanRect(int centerX, int centerY, int width, int height,
        int worldWidth, int worldHeight)
    {
        int left = centerX - width / 2, top = centerY - height / 2;
        int right = left + width - 1, bottom = top + height - 1;
        return (Math.Max(0, left), Math.Max(0, top), Math.Min(worldWidth - 1, right), Math.Min(worldHeight - 1, bottom));
    }

    /// <summary>The scan centre for a player standing at feet-left tile (x, y): the centre of its 20 x 42 px body lies
    /// in column x (or x+1, by the sub-tile offset) and row y-1.</summary>
    public static (int X, int Y) ScanCenter(int standX, int standY) => (standX, standY - 1);

    /// <summary>Jungle tiles in a rectangle. <paramref name="typeAt"/> returns the tile type, or -1 for no tile (or a
    /// tile the player hasn't seen).</summary>
    public static int Count((int Left, int Top, int Right, int Bottom) r, Func<int, int, int> typeAt)
    {
        int n = 0;
        for (int x = r.Left; x <= r.Right; x++)
            for (int y = r.Top; y <= r.Bottom; y++)
            {
                int t = typeAt(x, y);
                if (t >= 0 && Counts(t)) n++;
            }
        return n;
    }

    /// <summary>Player standing with feet on row <paramref name="standY"/> has its top edge above the surface layer
    /// line (enrage condition): top pixel = (standY + 1) * 16 - 42.</summary>
    public static bool AboveSurface(int standY, double worldSurface) => (standY + 1) * 16 - 42 < worldSurface * 16.0;

    /// <summary>The highest feet row (smallest y) whose top edge is at or below the line:
    /// (y + 1) * 16 - 42 &gt;= worldSurface * 16.</summary>
    public static int MinFeetRowBelowSurface(double worldSurface) => (int)Math.Ceiling(worldSurface + 26 / 16.0);

    /// <summary>Rows a fight's jumps lift the feet above the floor (Hermes-Boots jump ~6, plus a margin).</summary>
    public const int JumpMargin = 8;

    /// <summary>The highest standing row (feet) where jumps of up to <see cref="JumpMargin"/> rows never take the
    /// player's top above the line.</summary>
    public static int SafeFloorRow(double worldSurface) => MinFeetRowBelowSurface(worldSurface) + JumpMargin;

    /// <summary>Columns to sample along an arena x1..x2: both ends and evenly between, at most every
    /// <paramref name="step"/> columns, at most <paramref name="max"/> points.</summary>
    public static List<int> SampleXs(int x1, int x2, int step = 15, int max = 9)
    {
        if (x2 < x1) (x1, x2) = (x2, x1);
        int width = x2 - x1;
        int n = Math.Clamp((int)Math.Ceiling(width / (double)Math.Max(1, step)) + 1, width == 0 ? 1 : 2, max);
        var xs = new List<int>(n);
        for (int i = 0; i < n; i++)
        {
            int x = n == 1 ? x1 : x1 + (int)Math.Round(width * i / (double)(n - 1));
            if (xs.Count == 0 || xs[^1] != x) xs.Add(x);
        }
        return xs;
    }

    public sealed record Sample(int X, int Y, int SeenJungleTiles, bool Enough, bool AboveSurface);

    /// <summary>One line for the LLM about an arena's samples (seen tiles only).</summary>
    public static string ArenaVerdict(IReadOnlyList<Sample> samples, int threshold = Threshold)
    {
        if (samples.Count == 0) return "no samples";
        var worst = samples.OrderBy(s => s.SeenJungleTiles).First();
        var above = samples.Where(s => s.AboveSurface).ToList();
        string surface = above.Count > 0
            ? $" Rows at or above y={above[0].Y} put you above the surface layer: Queen Bee enrages there whatever the tiles; fight lower."
            : "";
        if (worst.Enough)
            return $"every sampled spot has at least {worst.SeenJungleTiles} seen jungle tiles (>= {threshold}): the whole arena counts as jungle." + surface;
        int lacking = samples.Count(s => !s.Enough);
        return $"{lacking} of {samples.Count} sampled spots have fewer than {threshold} SEEN jungle tiles (weakest x={worst.X}: " +
               $"{worst.SeenJungleTiles}). Seen tiles are a lower bound: stand there and check_biome to read the game's own count. " +
               $"If it is short: plant Jungle Grass Seeds on exposed Mud near that end (plant; each seed = 1 tile, grass barely " +
               $"spreads underground), or move the arena toward the side that reads jungle; up to {threshold - worst.SeenJungleTiles} " +
               $"more within {ScanHalfHint} of x={worst.X}." + surface;
    }

    /// <summary>Half-size of the scan area at the default 169 x 124 (advice text; check_biome reports the real one).</summary>
    public const string ScanHalfHint = "84 columns / 61 rows";
}

/// <summary>Grass seed items: which soil block each grass seed has to be planted on (vanilla: a seed turns one soil
/// tile into its grass; grass then spreads to touching soil by itself).</summary>
public static class GrassSeeds
{
    public const int Dirt = 0, Grass = 2, CorruptGrass = 23, Mud = 59, JungleGrass = 60, MushroomGrass = 70,
        HallowedGrass = 109, CrimsonGrass = 199, Ash = 57, AshGrass = 633;

    /// <summary>The soil tile the grass tile <paramref name="createTile"/> is planted on; -1 when it isn't a grass.</summary>
    public static int SoilFor(int createTile) => createTile switch
    {
        JungleGrass or MushroomGrass => Mud,
        Grass or CorruptGrass or HallowedGrass or CrimsonGrass => Dirt,
        AshGrass => Ash,
        _ => -1,
    };

    /// <summary>Soil tiles of an area that touch air on a side (grass needs an exposed face), in reading order.
    /// <paramref name="typeAt"/>: -1 = no tile or unseen; <paramref name="open"/>: nothing solid there (air, platform,
    /// plant, torch).</summary>
    public static List<TilePoint> Exposed(int x1, int y1, int x2, int y2, int soil, Func<int, int, int> typeAt,
        Func<int, int, bool> open)
    {
        if (x2 < x1) (x1, x2) = (x2, x1);
        if (y2 < y1) (y1, y2) = (y2, y1);
        var all = new List<TilePoint>();
        for (int y = y1; y <= y2; y++)
            for (int x = x1; x <= x2; x++)
                if (typeAt(x, y) == soil && (open(x - 1, y) || open(x + 1, y) || open(x, y - 1) || open(x, y + 1)))
                    all.Add(new TilePoint(x, y));
        return all;
    }

    /// <summary>Herb seed spots of an area: the empty cell above each herb anchor (Planter Box, Clay Pot), counted when
    /// the anchor's row or the row above it is in the area, so the planter row and the seed row both work (seen in
    /// play: an area on the seed row over Planter Boxes was refused). <paramref name="anchor"/>: (x,y) holds an anchor;
    /// <paramref name="empty"/>: nothing at (x,y) yet.</summary>
    public static List<TilePoint> HerbSpots(int x1, int y1, int x2, int y2, Func<int, int, bool> anchor, Func<int, int, bool> empty)
    {
        if (x2 < x1) (x1, x2) = (x2, x1);
        if (y2 < y1) (y1, y2) = (y2, y1);
        var all = new List<TilePoint>();
        for (int y = y1 - 1; y <= y2; y++)
            for (int x = x1; x <= x2; x++)
                if (anchor(x, y + 1) && empty(x, y)) all.Add(new TilePoint(x, y));
        return all;
    }

    /// <summary>Keep a spot only when no kept spot is within spacing-1 tiles (Chebyshev), in the given order, at most
    /// <paramref name="max"/>: seeds spread evenly and grass fills the gaps by itself.</summary>
    public static List<TilePoint> Thin(IEnumerable<TilePoint> spots, int spacing, int max)
    {
        spacing = Math.Max(1, spacing);
        var kept = new List<TilePoint>();
        foreach (var s in spots)
        {
            if (kept.Count >= max) break;
            if (kept.All(k => Math.Max(Math.Abs(k.X - s.X), Math.Abs(k.Y - s.Y)) >= spacing)) kept.Add(s);
        }
        return kept;
    }

    /// <summary>A standing tile (feet-left) from which a seed can reach <paramref name="spot"/> (vanilla item reach),
    /// nearest to <paramref name="near"/>; null when no floor nearby reaches it (e.g. a ceiling 24 rows up).</summary>
    public static TilePoint? StandFor(ITileGrid g, TilePoint spot, ReachSpec reach, TilePoint near)
    {
        TilePoint? best = null;
        long bestD = long.MaxValue;
        for (int dy = -7; dy <= 8; dy++)
            for (int dx = -8; dx <= 8; dx++)
            {
                var st = new TilePoint(spot.X + dx, spot.Y + dy);
                if (!Reach.CanHit(st, spot, reach) || !Pathfinder.CanStand(g, st)) continue;
                // Known ground only: the stand's body and floor must have been seen.
                if (g.Get(st.X, st.Y + 1).Kind == TileKind.Unknown && g.Get(st.X + 1, st.Y + 1).Kind == TileKind.Unknown) continue;
                long ex = st.X - near.X, ey = st.Y - near.Y, d = ex * ex + ey * ey;
                if (d < bestD) { bestD = d; best = st; }
            }
        return best;
    }

    /// <summary>Visit order: greedy nearest neighbour from the start tile (short walks between spots).</summary>
    public static List<TilePoint> Order(IEnumerable<TilePoint> spots, int startX, int startY)
    {
        var left = spots.ToList();
        var order = new List<TilePoint>(left.Count);
        int cx = startX, cy = startY;
        while (left.Count > 0)
        {
            int best = 0;
            long bestD = long.MaxValue;
            for (int i = 0; i < left.Count; i++)
            {
                long dx = left[i].X - cx, dy = left[i].Y - cy, d = dx * dx + dy * dy;
                if (d < bestD) { bestD = d; best = i; }
            }
            var s = left[best];
            left.RemoveAt(best);
            order.Add(s);
            (cx, cy) = (s.X, s.Y);
        }
        return order;
    }
}
