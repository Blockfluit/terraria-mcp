using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Combat;

/// <summary>What is wrong with a stretch of a running row (<see cref="BridgeCheck"/>).</summary>
public enum BridgeIssue
{
    /// <summary>Solid tiles in the body's height that can't be stepped over: the run stops here.</summary>
    Wall,
    /// <summary>One block standing on the row with room to step onto it: the run goes over it, but it hides the wall
    /// from shots along the row (and under a ceiling too low to step up it is a <see cref="Wall"/>).</summary>
    Block,
    /// <summary>Fewer than <see cref="BridgeCheck.JumpRows"/> free rows over the floor: no room to jump a Hungry or a laser.</summary>
    LowCeiling,
    /// <summary>No floor under the row.</summary>
    Gap,
    /// <summary>The floor is a platform: lasers from below pass through.</summary>
    Platform,
    /// <summary>Not seen (fair vision): nothing is known from here on.</summary>
    Unknown,
}

/// <summary>One stretch x1..x2 of the row with the same problem. <paramref name="Rows"/>: a wall's / block's height,
/// the free rows under a low ceiling. <paramref name="Blocks"/>: the plain run can't get past it.
/// <paramref name="Protected"/>: a tile of it is protected (a door, furniture, a block holding furniture up: no tool
/// mines it). <paramref name="Object"/>: a non-solid object (a chandelier, a banner, furniture) sits in the floor row
/// or the body's rows there (build_platforms skipped that tile as occupied).</summary>
public readonly record struct BridgeObstacle(BridgeIssue Kind, int X1, int X2, int Rows, bool Blocks, bool Protected = false, bool Object = false);

/// <summary>
/// The Wall of Flesh run needs a clear row: the runner runs flat out along one row, jumps over The Hungry, and shoots
/// back along the row at a wall whose mouth is at the row's height. Seen in instance 0 (the first, lost fight; fixture
/// wof_bridge_tip_real): a ruined house stood ON the bridge row 150 tiles from the tip, its roof 4 rows up and a solid
/// column on the row at x2842. The run stopped there with the wall 50 tiles behind (the roof left no room to jump), the
/// wall arrived 9 s later; before that a first house's walls and single blocks on the row hid the wall from every shot
/// (7970 of 8000 life left after 40 s). The clean test bridge never had any of it.
/// <para><see cref="Scan"/> lists what is wrong along a row (as far as it has been seen); <see cref="NextBlock"/> finds
/// what stops the run ahead and <see cref="ClearStand"/> where to walk to get past it.</para>
/// </summary>
public static class BridgeCheck
{
    /// <summary>Free rows over the floor a full dodge jump needs (the 3-row body plus 3): fewer is a low ceiling.</summary>
    public const int JumpRows = 6;

    /// <summary>What one column holds for a body standing on row <paramref name="y"/> (feet row; the floor is y+1).</summary>
    public static (BridgeIssue? Issue, int Rows, bool Blocks) Column(ITileGrid g, int x, int y) => Column(g, x, y, out _, out _);

    /// <param name="prot">A solid tile in the body's height there is protected.</param>
    /// <param name="obj">A non-solid object occupies the floor cell or a body cell.</param>
    public static (BridgeIssue? Issue, int Rows, bool Blocks) Column(ITileGrid g, int x, int y, out bool prot, out bool obj)
    {
        prot = obj = false;
        for (int r = 0; r <= 3; r++)
        {
            var t = g.Get(x, y + 1 - r);
            if (r > 0 && t.Kind == TileKind.Solid && t.Protected) prot = true;
            if (t.Kind is not (TileKind.Solid or TileKind.Platform or TileKind.Unknown) && t.Occupied && !t.Rope && t.Glyph != '\0') obj = true;
        }
        var floor = g.Get(x, y + 1);
        if (floor.Kind == TileKind.Unknown || g.Get(x, y).Kind == TileKind.Unknown) return (BridgeIssue.Unknown, 0, false);
        // Body height: the highest solid row decides. Only the feet row solid = one block to step onto.
        int top = 0;
        for (int r = 1; r <= 3; r++)
            if (g.Get(x, y + 1 - r).Kind == TileKind.Solid) top = r;
        if (top > 0)
        {
            bool stepOver = top == 1 && Free(g, x, y - 3);
            return (stepOver ? BridgeIssue.Block : BridgeIssue.Wall, top, !stepOver);
        }
        if (floor.Kind is not (TileKind.Solid or TileKind.Platform)) return (BridgeIssue.Gap, 0, false);
        int free = 3;
        while (free < JumpRows && Free(g, x, y - free)) free++;
        if (free < JumpRows) return (BridgeIssue.LowCeiling, free, false);
        if (floor.Kind == TileKind.Platform) return (BridgeIssue.Platform, 0, false);
        return (null, 0, false);
    }

    /// <summary>How far ahead (columns) a running jump carries while it rises: a roof or platform that near is hit or landed on.</summary>
    public const int JumpCarry = 6;

    /// <summary>
    /// Room for a dodge jump from the stand (feet-left) at (<paramref name="x"/>, <paramref name="y"/>) moving in
    /// <paramref name="dir"/>: nothing solid AND no platform in the <see cref="JumpRows"/> rows over the floor, over the
    /// body and <see cref="JumpCarry"/> columns ahead. Under a roof a jump only bumps the head; under a platform it lands
    /// on top of it. Seen in the engine on instance 0's bridge: a dodge jump inside a ruined house went up through the
    /// platforms in its ceiling into the room above (closed doors either side), and the wall arrived while the run
    /// bounced between them.
    /// </summary>
    public static bool JumpRoom(ITileGrid g, int x, int y, int dir)
    {
        int x1 = dir < 0 ? x - JumpCarry : dir > 0 ? x : x - 2, x2 = dir > 0 ? x + 1 + JumpCarry : dir < 0 ? x + 1 : x + 3;
        for (int cx = x1; cx <= x2; cx++)
            for (int r = 3; r < JumpRows; r++)
                if (g.Get(cx, y - r).Kind is TileKind.Solid or TileKind.Platform) return false;
        return true;
    }

    /// <summary>A jump passes: not solid (platforms are jumped through), and seen.</summary>
    private static bool Free(ITileGrid g, int x, int y) => g.Get(x, y).Kind is not (TileKind.Solid or TileKind.Unknown);

    /// <summary>Everything wrong on row <paramref name="y"/> from x1 to x2, merged into stretches, left to right. A gap
    /// 2 or more wide blocks (the 2-wide body falls through); a 1-wide hole is run over.</summary>
    public static List<BridgeObstacle> Scan(ITileGrid g, int y, int x1, int x2)
    {
        var list = new List<BridgeObstacle>();
        if (x2 < x1) (x1, x2) = (x2, x1);
        for (int x = x1; x <= x2; x++)
        {
            var (issue, rows, blocks) = Column(g, x, y, out bool prot, out bool obj);
            if (issue is not { } kind) continue;
            if (list.Count > 0 && list[^1] is var last && last.Kind == kind && last.X2 == x - 1)
            {
                int r = kind == BridgeIssue.LowCeiling ? Math.Min(last.Rows, rows) : Math.Max(last.Rows, rows);
                list[^1] = last with { X2 = x, Rows = r, Blocks = last.Blocks || blocks || kind == BridgeIssue.Gap,
                    Protected = last.Protected || prot, Object = last.Object || obj };
            }
            else list.Add(new BridgeObstacle(kind, x, x, rows, blocks, prot, obj));
        }
        return list;
    }

    /// <summary>The first thing within <paramref name="look"/> columns ahead of a body standing at
    /// <paramref name="stand"/> (feet-left) that the plain run can't pass, or null (also when unseen tiles come first).</summary>
    public static BridgeObstacle? NextBlock(ITileGrid g, TilePoint stand, int dir, int look)
    {
        if (dir == 0) return null;
        int from = dir > 0 ? stand.X + 2 : stand.X - 1, to = from + dir * (look - 1);
        var scan = Scan(g, stand.Y, Math.Min(from, to), Math.Max(from, to));
        if (dir < 0) scan.Reverse();
        foreach (var o in scan)
        {
            if (o.Kind == BridgeIssue.Unknown) return null;
            if (o.Blocks) return o;
        }
        return null;
    }

    /// <summary>The first stand (feet-left) on row <paramref name="y"/> at or beyond column <paramref name="fromX"/> in
    /// <paramref name="dir"/> with a clear body, a floor, and <paramref name="clearAhead"/> more columns ahead of it
    /// that the run can pass: where to walk to get past an obstacle. Null if none within <paramref name="look"/> or
    /// unseen tiles come first.</summary>
    public static TilePoint? ClearStand(ITileGrid g, int y, int fromX, int dir, int look = 60, int clearAhead = 6)
    {
        if (dir == 0) return null;
        for (int i = 0; i < look; i++)
        {
            int x = fromX + i * dir;
            if (Column(g, x, y).Issue == BridgeIssue.Unknown) return null;
            if (!StandColumn(g, x, y) || !StandColumn(g, x + dir, y)) continue;
            bool clear = true;
            for (int a = 2; a < 2 + clearAhead && clear; a++)
            {
                var (issue, _, blocks) = Column(g, x + a * dir, y);
                clear = !blocks && issue is not (BridgeIssue.Gap or BridgeIssue.Unknown);
            }
            if (clear) return new TilePoint(dir > 0 ? x : x - 1, y);
        }
        return null;
    }

    /// <summary>A column a body can stand in on row y: clear body, a floor (a low ceiling or a platform floor is fine).</summary>
    private static bool StandColumn(ITileGrid g, int x, int y) =>
        Column(g, x, y).Issue is null or BridgeIssue.LowCeiling or BridgeIssue.Platform;

    /// <summary>One line for the player: what blocks the run, then what else is wrong, with the fix; null when the row
    /// is clear. <paramref name="seenTo"/>: where unseen tiles begin (the check ends there).</summary>
    public static string? Describe(IReadOnlyList<BridgeObstacle> found, int y, out int? seenTo)
    {
        seenTo = null;
        var parts = new List<string>();
        foreach (var o in found.OrderByDescending(o => o.Blocks))
        {
            string at = (o.X1 == o.X2 ? $"x{o.X1}" : $"x{o.X1}-{o.X2}")
                + (o.Protected ? " [PROTECTED: a door, furniture or a block holding one up; inspect it, open / remove it by hand]" : "")
                + (o.Object ? " [an object (furniture, a chandelier) is in the row there: remove it first]" : "");
            switch (o.Kind)
            {
                case BridgeIssue.Unknown: seenTo ??= o.X1; break;
                case BridgeIssue.Wall: parts.Add($"BLOCKED at {at} (solid {o.Rows} high on the row: the run stops there)"); break;
                case BridgeIssue.Gap: parts.Add(o.Blocks ? $"GAP at {at} (no floor: fill it)" : $"hole at {at} (1 wide: run over, fill it)"); break;
                case BridgeIssue.Block: parts.Add($"block on the row at {at} (stepped over, but it hides the wall from shots)"); break;
                case BridgeIssue.LowCeiling: parts.Add($"low ceiling at {at} ({o.Rows} free rows, {JumpRows} needed to jump)"); break;
                case BridgeIssue.Platform: parts.Add($"platform floor at {at} (lasers from below pass)"); break;
            }
        }
        if (parts.Count == 0) return null;
        return string.Join("; ", parts)
            + $". Fix before the fight: mine_area everything from row {y - (JumpRows - 1)} to {y} over those columns, fill gaps with Stone Block";
    }

    /// <summary>Columns past the tip the Guide Voodoo Doll may fall into (thrown 3-5 tiles ahead).</summary>
    public const int DollColumns = 6;

    /// <summary>How deep under the bridge row the doll's fall is followed.</summary>
    public const int DollDepth = 60;

    /// <summary>
    /// Where a doll thrown off the tip (feet row <paramref name="y"/>, the tip column <paramref name="tipX"/>, thrown
    /// toward <paramref name="dir"/>) would land: the first non-air tile under the row in each of the
    /// <see cref="DollColumns"/> columns past the tip. Only lava summons the wall: anything solid there catches it.
    /// Seen in instance 0's third fight: a rock rib under the tip (x2676-2680, rows 2257-2259) caught the first two
    /// throws. Returns the rock tiles found (x, y) and the columns not seen down to anything.
    /// </summary>
    public static (List<(int X, int Y)> Rock, List<int> Unknown) DollColumn(ITileGrid g, int tipX, int y, int dir)
    {
        var rock = new List<(int, int)>();
        var unknown = new List<int>();
        int d = dir < 0 ? -1 : 1;
        for (int i = 1; i <= DollColumns; i++)
        {
            int x = tipX + d * i;
            for (int yy = y; yy <= y + DollDepth; yy++)
            {
                var k = g.Get(x, yy).Kind;
                if (k is TileKind.Air or TileKind.Water or TileKind.Honey) continue;
                if (k == TileKind.Lava) break;
                if (k == TileKind.Unknown) unknown.Add(x);
                else rock.Add((x, yy));
                break;
            }
        }
        return (rock, unknown);
    }
}
