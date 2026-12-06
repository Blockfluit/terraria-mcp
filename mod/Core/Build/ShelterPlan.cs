using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Build;

public enum ShelterMode { Auto, Box, Hole, Pillbox }

/// <summary>A one-tile gap left in a box shelter's shell (shelter <c>window</c>): bullets and arrows go out, a flyer the
/// size of a Hellbat (18 px) or bigger can't come in. <c>Down</c>: in the floor under the body's left column (the body
/// stands on the right one), the Underworld arrival's killing window over the cavern. <c>Sides</c>: both side windows
/// at the body's middle row, the invasion bunker (vanilla shooters' Collision.CanHit treats a 1-tall gap as closed, so
/// Pirate Deadeyes and Goblin Archers don't fire in, while the player's bullets fly out: engine 192-pirates-bunker-turret,
/// 150 kills and no shot taken in 20 game minutes).</summary>
public enum ShelterWindow { None, Down, Left, Right, Up, Sides }

/// <summary>What <see cref="ShelterPlan.Enclose"/> found: the cavity the player stays in, the cells that still need a
/// block (in an order where each one touches something to attach to once the earlier ones are placed), cells that
/// can't be closed and why, and a refusal (null = buildable). <see cref="Open"/>: cells a pillbox (or a box beside a
/// protected tile) deliberately leaves open.</summary>
public sealed record ShelterLayout(
    IReadOnlyList<TilePoint> Cavity, IReadOnlyList<TilePoint> ToPlace, IReadOnlyList<TilePoint> Unanchored, string? Refusal)
{
    public IReadOnlyList<TilePoint> Open { get; init; } = Array.Empty<TilePoint>();
    public bool Closed => Refusal == null && ToPlace.Count == 0 && Unanchored.Count == 0;
}

/// <summary>Why a shelter mode can't be used (maps to the bridge's error codes).</summary>
public enum ShelterRefusalKind { None, BadSpot, Protected, MissingItem }

/// <summary>The plan <see cref="ShelterPlan.Choose"/> picked: the mode actually used (never Auto), its layout, the
/// cells to dig first (hole), or a refusal; <see cref="Fallback"/> says why the earlier modes of "auto" didn't fit.</summary>
public sealed record ShelterChoice(ShelterMode Mode, ShelterLayout? Layout, IReadOnlyList<TilePoint> Dig, string? Refusal,
    ShelterRefusalKind Kind = ShelterRefusalKind.None, string? Fallback = null)
{
    public bool Ok => Refusal == null;
    public int BlocksNeeded => Layout?.ToPlace.Count ?? 0;
}

/// <summary>
/// A quick safe spot for the night, built with real controls (shelter tool):
/// <list type="bullet">
/// <item>Box: the cavity is the player's 2×3 body (feet-left tile <c>stand</c>: x..x+1, y-2..y). A floor cell that
/// isn't a full solid block (a platform: flyers pass up through it; air at a ledge) joins the cavity, so the row
/// under it gets blocks too (hanging on the platform, also in water). Every orthogonal neighbour of the cavity that
/// isn't solid needs a block (diagonal gaps are fine: no hitbox fits through a corner).</item>
/// <item>Anchoring (vanilla: a block needs a solid tile, platform or wall next to it, or a wall behind it; blocks
/// placed a moment ago count): the cells are ordered as a chain from the existing anchors. Cells the chain can't
/// reach get helper blocks: the shortest run of extra blocks (within reach, never in the body or a protected cell)
/// from an anchor to them, preferring low rows, i.e. a supporting floor from the standing tile outward (a 1-wide pillar,
/// a 2-wide ledge over a gap, a lone platform) and the corner a roof hangs on. A platform in a cell to close (the rest
/// of a bridge) is mined first, so it anchors only once its block is placed.</item>
/// <item>Hole: dig the <see cref="HoleDepth"/> rows under the feet (<see cref="HoleDig"/>), drop in, then enclose
/// like a box: usually only the roof is missing, the two dug cells of the top row.</item>
/// <item>Pillbox (<see cref="Pillbox"/>): what a box can do with the blocks at hand: protected and unanchorable cells
/// are left open, and with too few blocks the roof goes first, then the side walls, then the cells under the floor.</item>
/// <item>Auto (<see cref="Choose"/>): box, else hole, else pillbox.</item>
/// </list>
/// Lava, a hazard in the cavity or an unbreakable/too-hard block to dig refuse the plan; a cell holding something that
/// is neither solid nor replaceable is reported by the game glue when placing fails.
/// </summary>
public static class ShelterPlan
{
    public const int HoleDepth = 4, MaxHelperRounds = 8, MaxHelpers = 12;

    private static readonly (int Dx, int Dy)[] Dirs = { (-1, 0), (1, 0), (0, -1), (0, 1) };

    /// <summary>The cells to close around the player standing at <paramref name="stand"/> (feet-left tile).
    /// <paramref name="isProtected"/>: building there is not allowed (NPC houses, spawn area); such a neighbour
    /// refuses the plan, or with <paramref name="leaveProtectedOpen"/> stays open (<see cref="ShelterLayout.Open"/>).</summary>
    public static ShelterLayout Enclose(ITileGrid g, TilePoint stand, Func<TilePoint, bool>? isProtected = null,
        bool leaveProtectedOpen = false)
    {
        var cavity = new List<TilePoint>();
        for (int dy = -2; dy <= 0; dy++)
            for (int dx = 0; dx <= 1; dx++)
                cavity.Add(new TilePoint(stand.X + dx, stand.Y + dy));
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
        var open = new List<TilePoint>();
        foreach (var c in cavity)
            foreach (var (dx, dy) in Dirs)
            {
                var n = new TilePoint(c.X + dx, c.Y + dy);
                if (set.Contains(n) || need.Contains(n) || open.Contains(n)) continue;
                var t = g.Get(n);
                if (t.IsSolid) continue;
                if (t.Kind == TileKind.Lava) return Refuse(cavity, $"lava next to the spot at {n}");
                // Placing into empty space breaks nothing: only a protected thing standing there (a platform) or the
                // caller's rule (NPC houses) refuses (seen in play: a box near the spawn bed was refused).
                if (isProtected?.Invoke(n) == true || (t.Protected && t.Kind is not (TileKind.Air or TileKind.Water or TileKind.Honey)))
                {
                    if (!leaveProtectedOpen)
                        return Refuse(cavity, $"{n} is protected (spawn area or an NPC house): build the shelter elsewhere");
                    open.Add(n);
                    continue;
                }
                need.Add(n);
            }
        var order = Chain(g, stand, set, need, isProtected, out var unanchored);
        return new ShelterLayout(cavity, order, unanchored, null) { Open = open };
    }

    /// <summary>Order <paramref name="need"/> as a chain from the anchors (bottom-up, left to right where free), adding
    /// helper blocks (to <paramref name="need"/>) where the chain can't reach a cell. Returns the order; cells still
    /// unreachable go to <paramref name="unanchored"/>.</summary>
    private static List<TilePoint> Chain(ITileGrid g, TilePoint stand, HashSet<TilePoint> cavity, List<TilePoint> need,
        Func<TilePoint, bool>? isProtected, out List<TilePoint> unanchored)
    {
        var needSet = new HashSet<TilePoint>(need);
        var anchorAt = AnchorFn(g, needSet);
        SortBottomUp(need);
        var order = HousePlan.AnchoredOrder(need, anchorAt, out unanchored);
        int helpers = 0;
        for (int round = 0; round < MaxHelperRounds && unanchored.Count > 0; round++)
        {
            var path = HelperPath(g, stand, cavity, needSet, order, unanchored, anchorAt, isProtected);
            if (path == null || helpers + path.Count > MaxHelpers) break;
            helpers += path.Count;
            foreach (var h in path) { need.Add(h); needSet.Add(h); }
            SortBottomUp(need);
            order = HousePlan.AnchoredOrder(need, anchorAt, out unanchored);
        }
        return order;
    }

    /// <summary>Vanilla's anchor test for planning: a solid tile or platform next to the cell, or a wall. A platform
    /// that is itself one of the cells to close is mined first, so it doesn't anchor (its block does, once placed).</summary>
    private static Func<TilePoint, bool> AnchorFn(ITileGrid g, ISet<TilePoint> toClose) => p =>
    {
        var t = g.Get(p);
        if (t.Wall) return true;
        return Anchors(t) && !(t.Kind == TileKind.Platform && toClose.Contains(p));
    };

    /// <summary>The shortest run of placeable cells from something anchored to a cell touching one of
    /// <paramref name="unanchored"/> (breadth-first; ties prefer lower rows, then the left). Null if none.</summary>
    private static List<TilePoint>? HelperPath(ITileGrid g, TilePoint stand, HashSet<TilePoint> cavity, HashSet<TilePoint> need,
        List<TilePoint> order, List<TilePoint> unanchored, Func<TilePoint, bool> anchorAt, Func<TilePoint, bool>? isProtected)
    {
        var placed = new HashSet<TilePoint>(order);
        var loose = new HashSet<TilePoint>(unanchored);
        var reach = ReachSpec.Vanilla(0);
        bool Candidate(TilePoint p)
        {
            if (cavity.Contains(p) || need.Contains(p)) return false;
            var t = g.Get(p);
            if (t.Kind is not (TileKind.Air or TileKind.Water or TileKind.Honey)) return false;
            if (isProtected?.Invoke(p) == true) return false;
            return Reach.FromStand(stand, p, reach);
        }
        bool Connected(TilePoint p) => placed.Contains(p) || anchorAt(p);
        bool Near(TilePoint p, Func<TilePoint, bool> f) => Dirs.Any(d => f(new TilePoint(p.X + d.Dx, p.Y + d.Dy)));

        var sources = new List<TilePoint>();
        for (int y = stand.Y - 8; y <= stand.Y + 5; y++)
            for (int x = stand.X - 7; x <= stand.X + 8; x++)
            {
                var p = new TilePoint(x, y);
                if (Candidate(p) && (anchorAt(p) || Near(p, Connected))) sources.Add(p);
            }
        SortBottomUp(sources);
        var parent = new Dictionary<TilePoint, TilePoint?>();
        var queue = new Queue<TilePoint>();
        foreach (var s in sources) { parent[s] = null; queue.Enqueue(s); }
        // Lower rows first among equals: down, sideways, then up.
        var expand = new[] { (0, 1), (-1, 0), (1, 0), (0, -1) };
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            if (Near(c, loose.Contains))
            {
                var path = new List<TilePoint>();
                for (TilePoint? q = c; q is { } v; q = parent[v]) path.Add(v);
                path.Reverse();
                return path;
            }
            foreach (var (dx, dy) in expand)
            {
                var n = new TilePoint(c.X + dx, c.Y + dy);
                if (parent.ContainsKey(n) || !Candidate(n)) continue;
                parent[n] = c;
                queue.Enqueue(n);
            }
        }
        return null;
    }

    private static void SortBottomUp(List<TilePoint> l) => l.Sort((a, b) => a.Y != b.Y ? b.Y.CompareTo(a.Y) : a.X.CompareTo(b.X));

    /// <summary>
    /// A partial box for when a full one can't be had: every cell a box would close that can be anchored (helpers
    /// included) and isn't protected, within <paramref name="budget"/> blocks. With too few blocks the roof (and the
    /// corner it hangs on) comes first, then the side walls (top down), then the cells under the floor; the order stays
    /// a valid anchoring chain. Everything else is <see cref="ShelterLayout.Open"/>.
    /// </summary>
    public static ShelterLayout Pillbox(ITileGrid g, TilePoint stand, int budget, Func<TilePoint, bool>? isProtected = null)
    {
        var full = Enclose(g, stand, isProtected, leaveProtectedOpen: true);
        if (full.Refusal != null) return full;
        var open = full.Open.Concat(full.Unanchored).ToList();
        if (full.ToPlace.Count <= budget)
            return full with { Unanchored = Array.Empty<TilePoint>(), Open = open };

        int top = stand.Y - 2;
        int Prio(TilePoint p) => p.Y < top ? 0 : p.Y <= stand.Y ? 1 : 2;
        var toClose = new HashSet<TilePoint>(full.ToPlace);
        var anchorAt = AnchorFn(g, toClose);
        var chosen = new List<TilePoint>();
        var chosenSet = new HashSet<TilePoint>();
        var remaining = full.ToPlace.ToList();
        bool Anchored(TilePoint t) => anchorAt(t) || Dirs.Any(d =>
        {
            var q = new TilePoint(t.X + d.Dx, t.Y + d.Dy);
            return chosenSet.Contains(q) || anchorAt(q);
        });
        while (chosen.Count < budget)
        {
            int best = -1;
            for (int i = 0; i < remaining.Count; i++)
            {
                if (!Anchored(remaining[i])) continue;
                if (best < 0 || Prio(remaining[i]) < Prio(remaining[best])
                    || (Prio(remaining[i]) == Prio(remaining[best]) && Prio(remaining[i]) == 1 && remaining[i].Y < remaining[best].Y))
                    best = i;
            }
            if (best < 0) break;
            chosen.Add(remaining[best]);
            chosenSet.Add(remaining[best]);
            remaining.RemoveAt(best);
        }
        open.AddRange(remaining.Where(c => !IsHelper(full.Cavity, c)));
        if (chosen.Count == 0) return Refuse(full.Cavity.ToList(), "no block of the shelter can be placed here");
        return new ShelterLayout(full.Cavity, chosen, Array.Empty<TilePoint>(), null) { Open = open };
    }

    /// <summary>
    /// The shell cell a <paramref name="window"/> opens for a box around <paramref name="cavity"/> (the player standing
    /// at <paramref name="stand"/>): down = the cell under the cavity's lowest row in the body's left column (the right
    /// column keeps the floor), up = above the head's row in the left column, left / right = beside the body's middle
    /// row (the gun's height). Null for <see cref="ShelterWindow.None"/>.
    /// </summary>
    public static TilePoint? WindowCell(IReadOnlyList<TilePoint> cavity, TilePoint stand, ShelterWindow window)
    {
        if (window == ShelterWindow.None || cavity.Count == 0) return null;
        int x1 = cavity.Min(c => c.X), x2 = cavity.Max(c => c.X), top = cavity.Min(c => c.Y);
        int bottom = cavity.Where(c => c.X == stand.X).Max(c => c.Y);
        return window switch
        {
            ShelterWindow.Down => new TilePoint(stand.X, bottom + 1),
            ShelterWindow.Up => new TilePoint(stand.X, top - 1),
            ShelterWindow.Left or ShelterWindow.Sides => new TilePoint(x1 - 1, stand.Y - 1),
            _ => new TilePoint(x2 + 1, stand.Y - 1),
        };
    }

    /// <summary>The single windows a <paramref name="window"/> opens (Sides = left and right, else itself).</summary>
    public static ShelterWindow[] Openings(ShelterWindow window) =>
        window == ShelterWindow.Sides ? new[] { ShelterWindow.Left, ShelterWindow.Right }
        : window == ShelterWindow.None ? Array.Empty<ShelterWindow>() : new[] { window };

    /// <summary>Most cells a window is dug through: a roof 2-3 blocks thick still gets a hole to shoot through.</summary>
    public const int WindowDepth = 3;

    /// <summary>The cells to mine for <paramref name="window"/>: <see cref="WindowCell"/> and, while the next cell
    /// outward (down / up / sideways) is solid and mineable too, up to <see cref="WindowDepth"/> in all, so the hole
    /// opens onto air (a 1-tile hole in a 2-thick floor shows nothing). Empty for none.</summary>
    public static List<TilePoint> WindowCells(ITileGrid g, IReadOnlyList<TilePoint> cavity, TilePoint stand, ShelterWindow window,
        int pickPower, Func<TilePoint, bool>? isProtected = null)
    {
        var list = new List<TilePoint>();
        if (window == ShelterWindow.Sides)
        {
            foreach (var w in Openings(window)) list.AddRange(WindowCells(g, cavity, stand, w, pickPower, isProtected));
            return list;
        }
        if (WindowCell(cavity, stand, window) is not { } c) return list;
        var (dx, dy) = window switch { ShelterWindow.Down => (0, 1), ShelterWindow.Up => (0, -1), ShelterWindow.Left => (-1, 0), _ => (1, 0) };
        list.Add(c);
        for (int i = 1; i < WindowDepth; i++)
        {
            var n = new TilePoint(c.X + dx * i, c.Y + dy * i);
            var t = g.Get(n);
            if (!t.IsSolid || WindowRefusal(g, n, pickPower, isProtected) != null) break;
            list.Add(n);
        }
        return list;
    }

    /// <summary>A side window sees nothing past a solid tile this close in its row.</summary>
    public const int WindowViewTiles = 6;

    /// <summary>"window right faces a wall at x 105 (2 tiles out): no line of fire; try 'up'" for each left / right
    /// opening of <paramref name="window"/> whose row meets a solid tile within <see cref="WindowViewTiles"/> past the
    /// outermost of <paramref name="cells"/> (<see cref="WindowCells"/>); null when clear. Seen in real play: a right
    /// window next to an older wall shot nothing while pirates idled on the roof.</summary>
    public static string? WindowFacesWall(ITileGrid g, IReadOnlyList<TilePoint> cells, ShelterWindow window)
    {
        var said = new List<string>();
        foreach (var side in Openings(window))
        {
            if (side is not (ShelterWindow.Left or ShelterWindow.Right) || cells.Count == 0) continue;
            int dx = side == ShelterWindow.Left ? -1 : 1;
            var c = side == ShelterWindow.Left ? cells.MinBy(k => k.X) : cells.MaxBy(k => k.X);
            for (int i = 1; i <= WindowViewTiles; i++)
                if (g.Get(new TilePoint(c.X + dx * i, c.Y)).IsSolid)
                {
                    said.Add($"window {side.ToString().ToLowerInvariant()} faces a wall at x {c.X + dx * i} ({i} tile{(i == 1 ? "" : "s")} out): no line of fire; try 'up'");
                    break;
                }
        }
        return said.Count == 0 ? null : string.Join("; ", said);
    }

    /// <summary>How far <see cref="ClearWindowStand"/> looks sideways for a box spot whose side windows see open air.</summary>
    public const int WindowShift = 8;

    /// <summary>The nearest stand within <see cref="WindowShift"/> columns (rows -2..+2) where a box with
    /// <paramref name="window"/> can be built and no side window faces a wall (<see cref="WindowFacesWall"/>); null
    /// when none. Seen in real play: a sides box put its left window 1 tile from a wall, no line of fire.</summary>
    public static TilePoint? ClearWindowStand(ITileGrid g, TilePoint stand, ShelterWindow window, int pickPower, int blocks,
        Func<TilePoint, bool>? areaProtected = null, Func<TilePoint, bool>? tileProtected = null)
    {
        for (int d = 1; d <= WindowShift; d++)
            foreach (int sign in new[] { -1, 1 })
                foreach (int dy in new[] { 0, -1, 1, -2, 2 })
                {
                    var s = new TilePoint(stand.X + sign * d, stand.Y + dy);
                    if (!Pathfinder.CanStand(g, s)) continue;
                    var c = Try(g, s, ShelterMode.Box, pickPower, blocks, areaProtected, tileProtected);
                    if (!c.Ok) continue;
                    if (Openings(window).Any(w => WindowCell(c.Layout!.Cavity, s, w) is not { } wc
                            || WindowRefusal(g, wc, pickPower, tileProtected) != null)) continue;
                    if (WindowFacesWall(g, WindowCells(g, c.Layout!.Cavity, s, window, pickPower, tileProtected), window) == null) return s;
                }
        return null;
    }

    /// <summary>Why <paramref name="cell"/> can't be the window (null = fine): it must be known, not lava/liquid next to
    /// the body, and mineable with <paramref name="pickPower"/> when it is solid.</summary>
    public static string? WindowRefusal(ITileGrid g, TilePoint cell, int pickPower, Func<TilePoint, bool>? isProtected = null)
    {
        var t = g.Get(cell);
        if (t.Kind == TileKind.Unknown) return $"the window cell {cell} isn't seen yet";
        if (t.Kind is TileKind.Lava or TileKind.Water or TileKind.Honey) return $"liquid at the window cell {cell}";
        if ((t.Protected && t.Kind != TileKind.Air) || isProtected?.Invoke(cell) == true) return $"the window cell {cell} is protected";
        if (t.IsSolid && pickPower <= 0) return $"the window cell {cell} is solid and there is no pickaxe to open it";
        if (t.IsSolid && t.PickPowerRequired > pickPower)
            return $"the window cell {cell} needs pick power {(t.PickPowerRequired == int.MaxValue ? "(unbreakable)" : t.PickPowerRequired.ToString())}";
        return null;
    }

    /// <summary>Not a direct neighbour of the cavity (a helper block only carries others).</summary>
    private static bool IsHelper(IReadOnlyList<TilePoint> cavity, TilePoint c) =>
        !cavity.Any(k => Math.Abs(k.X - c.X) + Math.Abs(k.Y - c.Y) == 1);

    /// <summary>
    /// Plan a shelter in <paramref name="mode"/> (Auto: box, else hole, else pillbox) for a player at
    /// <paramref name="stand"/> with <paramref name="blocks"/> blocks of one type at most and a pickaxe of
    /// <paramref name="pickPower"/> (0 = none). <paramref name="areaProtected"/>: no building there;
    /// <paramref name="tileProtected"/>: no digging there.
    /// </summary>
    public static ShelterChoice Choose(ITileGrid g, TilePoint stand, ShelterMode mode, int pickPower, int blocks,
        Func<TilePoint, bool>? areaProtected = null, Func<TilePoint, bool>? tileProtected = null)
    {
        if (mode != ShelterMode.Auto) return Try(g, stand, mode, pickPower, blocks, areaProtected, tileProtected);
        var tried = new List<string>();
        var kinds = new List<ShelterRefusalKind>();
        foreach (var m in new[] { ShelterMode.Box, ShelterMode.Hole, ShelterMode.Pillbox })
        {
            var c = Try(g, stand, m, pickPower, blocks, areaProtected, tileProtected);
            if (c.Ok) return c with { Fallback = tried.Count > 0 ? string.Join("; ", tried) : null };
            tried.Add($"{Name(m)}: {c.Refusal}");
            kinds.Add(c.Kind);
        }
        var kind = kinds.Distinct().Count() == 1 ? kinds[0] : ShelterRefusalKind.BadSpot;
        return new ShelterChoice(ShelterMode.Auto, null, Array.Empty<TilePoint>(), string.Join("; ", tried), kind);
    }

    public static string Name(ShelterMode m) => m.ToString().ToLowerInvariant();

    private static ShelterChoice Try(ITileGrid g, TilePoint stand, ShelterMode mode, int pickPower, int blocks,
        Func<TilePoint, bool>? areaProtected, Func<TilePoint, bool>? tileProtected)
    {
        ShelterChoice No(string why, ShelterRefusalKind k = ShelterRefusalKind.BadSpot) =>
            new(mode, null, Array.Empty<TilePoint>(), why, why.Contains("protected") ? ShelterRefusalKind.Protected : k);
        IReadOnlyList<TilePoint> dig = Array.Empty<TilePoint>();
        ShelterLayout l;
        switch (mode)
        {
            case ShelterMode.Hole:
                var (d, refusal) = HoleDig(g, stand, pickPower, tileProtected);
                if (refusal != null) return No("can't dig a hole: " + refusal);
                dig = d;
                l = Enclose(AfterDig(g, d), HoleBottom(stand), areaProtected);
                break;
            case ShelterMode.Pillbox:
                if (blocks <= 0) return No("no blocks", ShelterRefusalKind.MissingItem);
                l = Pillbox(g, stand, blocks, areaProtected);
                break;
            default:
                l = Enclose(g, stand, areaProtected);
                break;
        }
        if (l.Refusal != null) return No(l.Refusal);
        if (l.Unanchored.Count > 0)
            return No($"nothing for blocks to attach to at {string.Join(", ", l.Unanchored)} (stand on wider ground or next to a wall)");
        if (pickPower <= 0 && l.ToPlace.Any(t => g.Get(t).Kind == TileKind.Platform))
            return No("the platforms next to the spot must be mined first and there is no pickaxe (step off the bridge)",
                ShelterRefusalKind.MissingItem);
        if (l.ToPlace.Count > blocks)
            return No($"a {Name(mode)} here needs {l.ToPlace.Count} blocks, only {blocks} of one kind in the inventory",
                ShelterRefusalKind.MissingItem);
        return new ShelterChoice(mode, l, dig, null);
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
