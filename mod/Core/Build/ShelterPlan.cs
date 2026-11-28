using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Build;

public enum ShelterMode { Box, Hole }

/// <summary>What <see cref="ShelterPlan.Enclose"/> found: the cavity the player stays in, the cells that still need a
/// block (in an order where each one touches something to attach to once the earlier ones are placed), cells that
/// can't be closed and why, and a refusal (null = buildable).</summary>
public sealed record ShelterLayout(
    IReadOnlyList<TilePoint> Cavity, IReadOnlyList<TilePoint> ToPlace, IReadOnlyList<TilePoint> Unanchored, string? Refusal)
{
    public bool Closed => Refusal == null && ToPlace.Count == 0 && Unanchored.Count == 0;
}

/// <summary>
/// A quick safe spot for the night, built with real controls (shelter tool):
/// <list type="bullet">
/// <item>Box: the cavity is the player's 2×3 body (feet-left tile <c>stand</c>: x..x+1, y-2..y). A floor cell that
/// isn't a full solid block (a platform: flyers pass up through it; air at a ledge) joins the cavity, so the row
/// under it gets blocks too (hanging on the platform, also in water). Every orthogonal neighbour of the cavity that
/// isn't solid needs a block (diagonal gaps are fine: no hitbox fits through a corner); a roof cell with nothing to
/// hang on gets the corner block beside it (on top of the side wall) first. Ground enemies can't reach in, flyers can't pass blocks;
/// diggers (Devourers, worms) and some projectiles still can.</item>
/// <item>Hole: dig the <see cref="HoleDepth"/> rows under the feet (<see cref="HoleDig"/>), drop in, then enclose
/// like a box: usually only the roof is missing, the two dug cells of the top row (they hang on the ground beside
/// them; a roof one row higher, above the surface, would have nothing to attach to).</item>
/// </list>
/// Lava, a protected cell or an unbreakable/too-hard block to dig refuse the plan; a cell holding something that is
/// neither solid nor replaceable is reported by the game glue when placing fails. A platform in a cell to close (the
/// rest of a bridge) has to be mined first: blocks can't replace it.
/// </summary>
public static class ShelterPlan
{
    public const int HoleDepth = 4, MaxHelperRounds = 4;

    private static readonly (int Dx, int Dy)[] Dirs = { (-1, 0), (1, 0), (0, -1), (0, 1) };

    /// <summary>The cells to close around the player standing at <paramref name="stand"/> (feet-left tile).
    /// <paramref name="isProtected"/>: building there is not allowed (NPC houses, spawn area).</summary>
    public static ShelterLayout Enclose(ITileGrid g, TilePoint stand, Func<TilePoint, bool>? isProtected = null)
    {
        var cavity = new List<TilePoint>();
        for (int dy = -2; dy <= 0; dy++)
            for (int dx = 0; dx <= 1; dx++)
                cavity.Add(new TilePoint(stand.X + dx, stand.Y + dy));
        // A floor cell that doesn't seal (a platform: flyers pass up through it; air at a ledge) joins the cavity: the
        // row under it gets blocks (they hang on the platform; water there is fine).
        int floorY = stand.Y + 1;
        if (!g.Get(stand.X, floorY).IsStandable && !g.Get(stand.X + 1, floorY).IsStandable)
            return Refuse(cavity, "no floor under the feet (stand on the ground first)");
        for (int dx = 0; dx <= 1; dx++)
        {
            var c = new TilePoint(stand.X + dx, floorY);
            if (!g.Get(c).IsSolid) cavity.Add(c);
        }
        var set = new HashSet<TilePoint>(cavity);
        foreach (var c in cavity)
        {
            var k = g.Get(c).Kind;
            if (k == TileKind.Lava) return Refuse(cavity, $"lava at {c}");
            if (k == TileKind.Hazard) return Refuse(cavity, $"a hazard (spikes, ...) at {c}");
        }

        var need = new List<TilePoint>();
        foreach (var c in cavity)
            foreach (var (dx, dy) in Dirs)
            {
                var n = new TilePoint(c.X + dx, c.Y + dy);
                if (set.Contains(n) || need.Contains(n)) continue;
                var t = g.Get(n);
                if (t.IsSolid) continue;
                if (t.Kind == TileKind.Lava) return Refuse(cavity, $"lava next to the spot at {n}");
                if (isProtected?.Invoke(n) == true) return Refuse(cavity, $"{n} is protected (spawn area or an NPC house): build the shelter elsewhere");
                need.Add(n);
            }
        // Bottom-up, left to right: blocks next to the floor go first, the roof last.
        need.Sort((a, b) => a.Y != b.Y ? b.Y.CompareTo(a.Y) : a.X.CompareTo(b.X));
        bool AnchorAt(TilePoint p) => Anchors(g.Get(p));
        var order = HousePlan.AnchoredOrder(need, AnchorAt, out var unanchored);
        // A roof cell touches only the cavity and air: add the corner beside it (it hangs on the side wall's top).
        for (int round = 0; round < MaxHelperRounds && unanchored.Count > 0; round++)
        {
            bool added = false;
            foreach (var u in unanchored)
                foreach (var (dx, dy) in Dirs)
                {
                    var h = new TilePoint(u.X + dx, u.Y + dy);
                    if (set.Contains(h) || need.Contains(h)) continue;
                    var t = g.Get(h);
                    if (t.IsSolid || t.Kind == TileKind.Lava || isProtected?.Invoke(h) == true) continue;
                    bool hangs = Dirs.Any(d => { var q = new TilePoint(h.X + d.Dx, h.Y + d.Dy); return need.Contains(q) || AnchorAt(q); });
                    if (!hangs) continue;
                    need.Add(h);
                    added = true;
                    goto next;
                }
            next:
            if (!added) break;
            need.Sort((a, b) => a.Y != b.Y ? b.Y.CompareTo(a.Y) : a.X.CompareTo(b.X));
            order = HousePlan.AnchoredOrder(need, AnchorAt, out unanchored);
        }
        return new ShelterLayout(cavity, order, unanchored, null);
    }

    /// <summary>The tiles a hole digs under the player (feet-left <paramref name="stand"/>), top row first, or a
    /// refusal. Cells already open are skipped. <paramref name="pickPower"/>: the best pickaxe's power (0 = none).</summary>
    public static (IReadOnlyList<TilePoint> Dig, string? Refusal) HoleDig(ITileGrid g, TilePoint stand, int pickPower,
        Func<TilePoint, bool>? isProtected = null, int depth = HoleDepth)
    {
        var dig = new List<TilePoint>();
        if (pickPower <= 0) return (dig, "no pickaxe to dig with (use mode box)");
        for (int dy = 1; dy <= depth; dy++)
            for (int dx = 0; dx <= 1; dx++)
            {
                var c = new TilePoint(stand.X + dx, stand.Y + dy);
                var t = g.Get(c);
                if (t.Kind is TileKind.Lava) return (dig, $"lava at {c}");
                if (t.Kind is TileKind.Water or TileKind.Honey) return (dig, $"liquid under the feet at {c} (use mode box)");
                if (!t.IsSolid && t.Kind != TileKind.Unknown) return (dig, $"no ground to dig at {c}: there is a gap under the feet (use mode box)");
                if (t.Kind == TileKind.Unknown)
                {
                    dig.Add(c); // not seen yet: found out while digging
                    continue;
                }
                if (t.Protected || isProtected?.Invoke(c) == true) return (dig, $"{c} is protected: dig elsewhere");
                if (t.PickPowerRequired > pickPower)
                    return (dig, $"{c} needs pick power {(t.PickPowerRequired == int.MaxValue ? "(unbreakable)" : t.PickPowerRequired.ToString())}, the best pickaxe has {pickPower} (use mode box)");
                dig.Add(c);
            }
        return (dig, null);
    }

    /// <summary>The grid as it will be once <paramref name="dug"/> is mined out (for planning the hole's roof).</summary>
    public static ITileGrid AfterDig(ITileGrid g, IEnumerable<TilePoint> dug) => new OverlayGrid(g, dug.ToDictionary(t => t, _ => TileInfo.Air));

    /// <summary>Where the player stands at the bottom of a hole dug under <paramref name="stand"/>.</summary>
    public static TilePoint HoleBottom(TilePoint stand, int depth = HoleDepth) => new(stand.X, stand.Y + depth);

    /// <summary>Vanilla's anchor rule as far as the grid knows: a solid tile or platform, or a wall.</summary>
    public static bool Anchors(TileInfo t) => t.Kind is TileKind.Solid or TileKind.Platform || t.Wall;

    private static ShelterLayout Refuse(List<TilePoint> cavity, string why) =>
        new(cavity, Array.Empty<TilePoint>(), Array.Empty<TilePoint>(), why);
}

/// <summary>A grid with some cells overridden (what the player knows plus what it learnt or will change).</summary>
public sealed class OverlayGrid : ITileGrid
{
    private readonly ITileGrid _base;
    private readonly Dictionary<TilePoint, TileInfo> _over;

    public OverlayGrid(ITileGrid @base, Dictionary<TilePoint, TileInfo>? over = null)
    {
        _base = @base;
        _over = over ?? new Dictionary<TilePoint, TileInfo>();
    }

    public void Set(TilePoint p, TileInfo t) => _over[p] = t;

    public TileInfo Get(int x, int y) => _over.TryGetValue(new TilePoint(x, y), out var t) ? t : _base.Get(x, y);
}
