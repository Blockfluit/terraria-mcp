using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

public enum ColumnStepKind { Done, Dig, Light, Wall, Stop }

/// <summary>Why dig_column stopped before the next rows (each needs the LLM's decision, docs/playbooks/hellevator.md).</summary>
public enum ColumnStop { Liquid, Lava, Drop, Protected, TooHard, Hazard, Dark }

/// <summary>What dig_column digs: columns <see cref="X"/>..X+Width-1 down to feet row <see cref="ToY"/>.</summary>
/// <param name="LavaMargin">Lava this many columns beside the column (1 = only touching it) stops the dig.</param>
/// <param name="CanLight">Torches in the inventory: an unseen cell the plan has to know asks for light instead of a stop.</param>
/// <param name="WallLiquid">Water/honey in a side cell (outside the column) is walled off with a block placed into it
/// instead of stopping (a block placed into water keeps it inside; the side cells are never dug).</param>
public readonly record struct ColumnSpec(int X, int Width, int ToY, int PickPower, int SafeFall, int LavaMargin = 2,
    bool CanLight = true, bool WallLiquid = false);

/// <summary>One decision: dig <see cref="Tiles"/> (top row first), light a cell, place blocks into the
/// <see cref="Tiles"/> (walls), or stop with the reason.</summary>
public sealed record ColumnStep(ColumnStepKind Kind, IReadOnlyList<TilePoint> Tiles, ColumnStop? Stop = null, TilePoint? At = null,
    string? Detail = null, LiquidBody? Body = null, int? FloorY = null)
{
    public static ColumnStep Halt(ColumnStop s, TilePoint at, string detail, LiquidBody? body = null, int? floor = null) =>
        new(ColumnStepKind.Stop, Array.Empty<TilePoint>(), s, at, detail, body, floor);
}

/// <summary>
/// dig_column's planner: a strictly straight column (a hellevator), never a sidestep. From the stand (feet row F in the
/// column) it plans the next up to <see cref="Chunk"/> rows, top first, and stops before anything that needs a decision:
/// <list type="bullet">
/// <item>Liquid in the column (rows of the body and below) or in a side cell (x-1 / x+w) of a row it opens: it would pour
/// into the shaft (the LLM drains it, or walls side cells off; <see cref="ColumnSpec.WallLiquid"/> does the walls).</item>
/// <item>Lava within <see cref="ColumnSpec.LavaMargin"/> columns of a row it opens or under the drop.</item>
/// <item>A drop: the row opens into air whose floor is more than <see cref="ColumnSpec.SafeFall"/> rows down, unseen,
/// or liquid (a cave crossed by the column). A floor within a safe fall: the row is dug and the body falls.</item>
/// <item>Protected / too hard / hazard tiles in the column; unseen cells it must know (row F+2 and lower, the sides):
/// light (torches) or stop "dark".</item>
/// </list>
/// Sand/silt/gravel needs no rule here: a falling tile only falls straight down, and the column is dug top-down, so the
/// only sand that can fall into it is sand in the column itself, which is mined on the way.
/// </summary>
public static class ColumnPlanner
{
    public const int Chunk = 3, DropScan = 200;

    public static ColumnStep Next(ITileGrid g, ColumnSpec s, TilePoint here)
    {
        int f = here.Y, x0 = s.X, x1 = s.X + s.Width - 1;
        if (f >= s.ToY) return new ColumnStep(ColumnStepKind.Done, Array.Empty<TilePoint>());

        // Standing in or beside liquid: opening the floor drains it down the column (and onto the body).
        for (int r = f - 2; r <= f; r++)
        {
            for (int c = x0; c <= x1; c++)
                if (LiquidBody.IsLiquid(g.Get(c, r).Kind)) return LiquidStop(g, new TilePoint(c, r), "in the column");
            if (Side(g, s, r, f) is { } side) return side;
        }

        var tiles = new List<TilePoint>();
        bool fallsFree = false;
        for (int r = f + 1; r <= Math.Min(f + Chunk, s.ToY + 1); r++)
        {
            bool first = r == f + 1;
            var row = Row(g, s, r, f);
            if (row != null)
            {
                if (first) return row;
                break; // dig the rows above it first; the next plan stops (or lights) there
            }
            var rowTiles = new List<TilePoint>();
            for (int c = x0; c <= x1; c++)
            {
                var t = g.Get(c, r);
                if (t.Kind is TileKind.Solid or TileKind.Platform) rowTiles.Add(new TilePoint(c, r));
            }
            if (r > s.ToY) { tiles.AddRange(rowTiles); break; }
            // A row whose opening drops the body more than one row is only dug as the chunk's first row (where the
            // drop is judged); a later one waits for the next plan from the stand above it.
            int bx0 = here.X;
            bool oneRow = Standable(g.Get(bx0, r + 1)) || Standable(g.Get(bx0 + 1, r + 1));
            if (!oneRow && !first) break;
            tiles.AddRange(rowTiles);
            // Where the body lands once this row is open.
            int bx = here.X;
            if (Standable(g.Get(bx, r + 1)) || Standable(g.Get(bx + 1, r + 1))) continue; // one row down
            var land = Landing(g, bx, r + 1);
            if (land.Unknown is { } hz && g.Get(hz).Kind == TileKind.Hazard)
            {
                if (!first) break;
                return ColumnStep.Halt(ColumnStop.Hazard, hz, $"the column drops onto {g.Get(hz).Name ?? "a hazard (spikes)"} at {hz}");
            }
            if (land.Unknown is { } u)
            {
                if (!first) break;
                return s.CanLight ? new ColumnStep(ColumnStepKind.Light, Array.Empty<TilePoint>(), At: u)
                    : ColumnStep.Halt(ColumnStop.Dark, u, $"open air below {new TilePoint(x0, r)} and its floor is not in view (no torches to light it)");
            }
            if (land.Liquid is { } lq)
            {
                if (!first) break;
                var body = LiquidBody.Measure(g, lq);
                return ColumnStep.Halt(body?.Kind == TileKind.Lava ? ColumnStop.Lava : ColumnStop.Liquid, lq,
                    $"open air from y {r + 1} down to {body?.Describe() ?? "liquid"} at y {lq.Y} (the column would drop into it)", body, lq.Y);
            }
            if (land.FloorY - 1 - (r - 1) > s.SafeFall)
            {
                if (!first) break;
                return ColumnStep.Halt(ColumnStop.Drop, new TilePoint(x0, r + 1),
                    $"cave: open air from y {r + 1} to y {land.FloorY - 1}, floor at y {land.FloorY} ({land.FloorY - 1 - f} rows down, more than a safe fall of {s.SafeFall})",
                    floor: land.FloorY);
            }
            // Lava near the landing spot.
            for (int y = land.FloorY - 3; y <= land.FloorY; y++)
                if (LavaNear(g, s, y) is { } lv) return first ? LavaStop(g, lv, $"beside the landing at y {land.FloorY - 1}") : Dig(tiles);
            fallsFree = true;
            break; // the body falls to the floor: plan again from there
        }
        // Nothing to dig and open air with a safe landing below (hanging on a rope, standing on a platform): an empty
        // Dig = let go downward.
        if (tiles.Count == 0 && fallsFree) return Dig(tiles);
        if (tiles.Count == 0)
            return ColumnStep.Halt(ColumnStop.Dark, new TilePoint(x0, f + 1), "nothing to dig below and no way down");
        return Dig(tiles);
    }

    private static ColumnStep Dig(List<TilePoint> tiles) => new(ColumnStepKind.Dig, tiles);

    private static bool Standable(TileInfo t) => t.Kind is TileKind.Solid or TileKind.Platform;

    /// <summary>The cells of row r (in the column) and its sides: null = fine to open.</summary>
    private static ColumnStep? Row(ITileGrid g, ColumnSpec s, int r, int f)
    {
        int x0 = s.X, x1 = s.X + s.Width - 1;
        for (int c = x0; c <= x1; c++)
        {
            var at = new TilePoint(c, r);
            var t = g.Get(at);
            switch (t.Kind)
            {
                case TileKind.Unknown:
                    return s.CanLight ? new ColumnStep(ColumnStepKind.Light, Array.Empty<TilePoint>(), At: at)
                        : ColumnStep.Halt(ColumnStop.Dark, at, $"{at} is not in view (dark; no torches)");
                case TileKind.Water or TileKind.Honey or TileKind.Lava:
                    return LiquidStop(g, at, "in the column");
                case TileKind.Hazard:
                    return ColumnStep.Halt(ColumnStop.Hazard, at, $"{t.Name ?? "a hazard (spikes, thorns)"} at {at} in the column");
                case TileKind.Solid:
                    if (t.Protected) return ColumnStep.Halt(ColumnStop.Protected, at, $"protected tile {t.Name ?? ""} at {at} in the column (a chest, furniture, the spawn area or an NPC house)".Replace("  ", " "));
                    if (t.PickPowerRequired > s.PickPower)
                        return ColumnStep.Halt(ColumnStop.TooHard, at, t.PickPowerRequired == int.MaxValue
                            ? $"unbreakable tile {t.Name ?? ""} at {at}".Replace("  ", " ")
                            : $"{t.Name ?? "tile"} at {at} needs pick power {t.PickPowerRequired} (best pickaxe: {s.PickPower})");
                    if (t.LavaSource) return ColumnStep.Halt(ColumnStop.Lava, at, $"{t.Name ?? "hellstone"} at {at} releases lava when mined");
                    break;
            }
        }
        if (Side(g, s, r, f) is { } side) return side;
        if (LavaNear(g, s, r) is { } lv) return LavaStop(g, lv, $"beside row {r}");
        return null;
    }

    /// <summary>A side cell of row r (x-1 / x+w) that holds liquid, or is unseen and must be known.</summary>
    private static ColumnStep? Side(ITileGrid g, ColumnSpec s, int r, int f)
    {
        List<TilePoint>? walls = null;
        foreach (int c in new[] { s.X - 1, s.X + s.Width })
        {
            var at = new TilePoint(c, r);
            var k = g.Get(at).Kind;
            if (k == TileKind.Lava) return LavaStop(g, at, "touching the column");
            if (k is TileKind.Water or TileKind.Honey)
            {
                if (s.WallLiquid) { (walls ??= new()).Add(at); continue; }
                return LiquidStop(g, at, c < s.X ? "flows in from the left" : "flows in from the right");
            }
            if (k == TileKind.Unknown && r > f && s.CanLight) return new ColumnStep(ColumnStepKind.Light, Array.Empty<TilePoint>(), At: at);
        }
        return walls != null ? new ColumnStep(ColumnStepKind.Wall, walls) : null;
    }

    /// <summary>Seen lava 2..LavaMargin columns beside row r (touching cells are <see cref="Side"/>'s).</summary>
    private static TilePoint? LavaNear(ITileGrid g, ColumnSpec s, int r)
    {
        for (int d = 1; d <= s.LavaMargin; d++)
        {
            if (g.Get(s.X - d, r).Kind == TileKind.Lava) return new TilePoint(s.X - d, r);
            if (g.Get(s.X + s.Width - 1 + d, r).Kind == TileKind.Lava) return new TilePoint(s.X + s.Width - 1 + d, r);
        }
        return null;
    }

    private static ColumnStep LiquidStop(ITileGrid g, TilePoint at, string where)
    {
        var body = LiquidBody.Measure(g, at);
        if (body?.Kind == TileKind.Lava) return LavaStop(g, at, where);
        return ColumnStep.Halt(ColumnStop.Liquid, at, $"{body?.Describe() ?? "liquid"} at {at} {where}", body);
    }

    private static ColumnStep LavaStop(ITileGrid g, TilePoint at, string where)
    {
        var body = LiquidBody.Measure(g, at);
        return ColumnStep.Halt(ColumnStop.Lava, at, $"{body?.Describe() ?? "lava"} at {at} {where}", body);
    }

    private readonly record struct Land(int FloorY, TilePoint? Unknown, TilePoint? Liquid);

    /// <summary>The first row at or below <paramref name="y0"/> where either body column holds the falling body.</summary>
    private static Land Landing(ITileGrid g, int bx, int y0)
    {
        for (int y = y0; y < y0 + DropScan; y++)
            for (int c = bx; c <= bx + 1; c++)
            {
                var t = g.Get(c, y);
                if (Standable(t)) return new Land(y, null, null);
                if (LiquidBody.IsLiquid(t.Kind)) return new Land(y, null, new TilePoint(c, y));
                if (t.Kind is TileKind.Unknown or TileKind.Hazard) return new Land(y, new TilePoint(c, y), null);
            }
        return new Land(y0 + DropScan, new TilePoint(bx, y0 + DropScan), null);
    }
}
