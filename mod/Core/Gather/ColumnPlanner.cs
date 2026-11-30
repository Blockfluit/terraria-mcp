using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

public enum ColumnStepKind { Done, Dig, Light, Wall, Scoop, Stop }

/// <summary>What dig_column does with water/honey in or beside the column (the LLM's choice).
/// <see cref="Stop"/>: stop and report (films of 1-2 cells just fall down the column). <see cref="Caisson"/>: wall it
/// out — blocks placed into every wet cell of the rows ahead (the two side cells and the column's own cells) from the
/// stand above before any of them is opened; the column's blocks are scooped dry through the block (buckets) and mined
/// again, the side blocks stay as the shaft's wall. A closed pocket that lies wholly within reach below the stand (at
/// most <see cref="ColumnSpec.DrainTiles"/> tiles) is scooped away instead of walled when buckets are carried.</summary>
public enum LiquidMode { Stop, Caisson }

/// <summary>Why dig_column stopped before the next rows (each needs the LLM's decision, docs/playbooks/hellevator.md).</summary>
public enum ColumnStop { Liquid, Lava, Drop, Protected, TooHard, Hazard, Dark }

/// <summary>What dig_column digs: columns <see cref="X"/>..X+Width-1 down to feet row <see cref="ToY"/>.</summary>
/// <param name="LavaMargin">Lava this many columns beside the column (1 = only touching it) stops the dig.</param>
/// <param name="CanLight">Torches in the inventory: an unseen cell the plan has to know asks for light instead of a stop.</param>
/// <param name="WallLiquid">Water/honey in a side cell (outside the column) is walled off with a block placed into it
/// instead of stopping (a block placed into water keeps it inside; the side cells are never dug).</param>
/// <param name="Liquid">See <see cref="LiquidMode"/> (WallLiquid alone = Caisson).</param>
/// <param name="PlaceRows">Rows below the feet a block can be placed into from the stand (vanilla reach: 3).</param>
/// <param name="BlindPlug">Caisson, standing on blocks it put into water: a cell of the rows ahead that is not in view
/// (a dark lake: torches don't burn in water and light barely passes the blocks) gets a block too. Into rock the game
/// refuses it at once, into water or air it becomes part of the caisson; either way the cell is known afterwards
/// (the glue remembers both).</param>
/// <param name="WetWalls">Side cells where a block went into water (the caisson's wall so far): the open cell right
/// above the topmost one gets a block too (one row of freeboard).</param>
/// <param name="NoScoop">Water standing in the column that the buckets can't take (too thin to fill one) is left.</param>
/// <param name="DrainTiles">Caisson: closed pockets up to this size wholly within reach are scooped away (0: never;
/// the glue gives it when 2+ Empty Buckets are carried).</param>
public readonly record struct ColumnSpec(int X, int Width, int ToY, int PickPower, int SafeFall, int LavaMargin = 2,
    bool CanLight = true, bool WallLiquid = false, LiquidMode Liquid = LiquidMode.Stop, int PlaceRows = 3, int DrainTiles = 0, bool BlindPlug = false, bool NoScoop = false, IReadOnlySet<TilePoint>? WetWalls = null)
{
    public LiquidMode Mode => Liquid != LiquidMode.Stop ? Liquid : WallLiquid ? LiquidMode.Caisson : LiquidMode.Stop;
}

/// <summary>One decision: dig <see cref="Tiles"/> (top row first), light a cell, place blocks into the
/// <see cref="Tiles"/> (walls / plugs: the first one now, the plan is made again after it), scoop the liquid out of
/// the <see cref="Tiles"/> (buckets), or stop with the reason.</summary>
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

        var mode = s.Mode;
        if (mode != LiquidMode.Stop && Wet(g, s, here, mode) is { } wet) return wet;
        // Standing in or beside liquid: opening the floor drains it down the column (and onto the body).
        for (int r = f - 2; r <= f; r++)
        {
            for (int c = x0; c <= x1; c++)
            {
                var k = g.Get(c, r).Kind;
                // Caisson / drain: water in the body's rows was judged by Wet (a puddle at the feet is left alone).
                if (!LiquidBody.IsLiquid(k)) continue;
                if (k != TileKind.Lava && (mode != LiquidMode.Stop || Puddle(g, s, new TilePoint(c, r), f))) continue;
                return LiquidStop(g, new TilePoint(c, r), "in the column");
            }
            if (Side(g, s, r, f) is { } side) return side;
        }

        var tiles = new List<TilePoint>();
        bool fallsFree = false;
        ColumnStep? blocked = null;
        for (int r = f + 1; r <= Math.Min(f + Chunk, s.ToY + 1); r++)
        {
            bool first = r == f + 1;
            var row = Row(g, s, r, f);
            if (row != null)
            {
                if (first) return row;
                blocked = row;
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
            if (Standable(g.Get(bx, r + 1)) || Standable(g.Get(bx + 1, r + 1)))
            {
                // The first row is open already and its floor is right there (hanging one row over it): let go.
                if (first && rowTiles.Count == 0) fallsFree = true;
                continue; // one row down
            }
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
                // Caisson / drain: water further down than blocks reach is a drop first (a rope down to just above
                // it; from there the rows are plugged like any other).
                if (mode != LiquidMode.Stop && body?.Kind != TileKind.Lava)
                    return ColumnStep.Halt(ColumnStop.Drop, new TilePoint(x0, r + 1),
                        $"cave: open air from y {r + 1} down to {body?.Describe() ?? "liquid"} at y {lq.Y} ({lq.Y - 1 - f} rows down)", body, lq.Y);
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
        // Nothing to dig above a row that needs light / a decision (hanging a row above the floor): that row's step.
        if (tiles.Count == 0 && blocked != null) return blocked;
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
                case TileKind.Water or TileKind.Honey when Film(g, at):
                    break; // a film: it falls down the column and joins the puddle at the feet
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
                if (Film(g, at) || (r <= f && Puddle(g, s, at, f))) continue;
                if (s.Mode != LiquidMode.Stop) { (walls ??= new()).Add(at); continue; }
                return LiquidStop(g, at, c < s.X ? "flows in from the left" : "flows in from the right");
            }
            if (k == TileKind.Unknown && r > f && s.CanLight) return new ColumnStep(ColumnStepKind.Light, Array.Empty<TilePoint>(), At: at);
        }
        return walls != null ? new ColumnStep(ColumnStepKind.Wall, walls) : null;
    }

    /// <summary>Rows below a column's air cell searched for liquid it would drop the body into ("floor over water").</summary>
    public const int FloorOverWater = 6;
    /// <summary>Water/honey cells of one body in the body's rows that are left alone as a puddle at the feet.</summary>
    public static int PuddleCells(ColumnSpec s) => 2 * s.Width + 2;

    private static bool Wetting(TileKind k) => k is TileKind.Water or TileKind.Honey;

    /// <summary>A film: a closed water/honey body of at most 2 cells. Opened, it falls down the column and joins the
    /// puddle at the feet (it is never worth a stop; a block placed into it would only keep it for later).</summary>
    public static bool Film(ITileGrid g, TilePoint at) => LiquidBody.Measure(g, at, 16) is { Tiles: <= 2, OpenEdge: false, Kind: not TileKind.Lava };

    /// <summary>Water/honey no higher than the knees (the column's cells in the two lowest body rows and a film beside
    /// them): the puddle that follows the digger down (films, what the buckets left). The head stays dry.</summary>
    private static bool Puddle(ITileGrid g, ColumnSpec s, TilePoint at, int f) =>
        at.Y >= f - 1 && LiquidBody.Measure(g, at, 64) is { } b && b.Tiles <= PuddleCells(s) && b.Top >= f - 1 && !b.OpenEdge && b.Kind != TileKind.Lava;

    /// <summary>
    /// Caisson: the wet cells of the rows a block reaches from the stand (rows f+1..f+PlaceRows, columns
    /// x-1..x+w), before anything is opened. Blocks never let water move (a block placed into a water cell keeps the
    /// water inside it; measured in the engine), so the order only has to give every block a neighbour to attach to:
    /// <list type="bullet">
    /// <item>a column cell holding water/honey, or an open one with liquid within <see cref="FloorOverWater"/> rows
    /// under it (the floor over a cave lake), is plugged (the glue scoops the plug dry before it is mined again);</item>
    /// <item>a side cell holding water/honey (also beside the body) is plugged, or (a small closed pocket wholly in
    /// reach, <see cref="ColumnSpec.DrainTiles"/>) scooped until it stays dry once the column cell beside it is solid;</item>
    /// <item>water in the column at the knees or the head (more than a puddle at the feet) is scooped.</item>
    /// </list>
    /// Null: nothing wet in reach (or only cells that can't be known yet: the usual plan lights them).
    /// </summary>
    private static ColumnStep? Wet(ITileGrid g, ColumnSpec s, TilePoint here, LiquidMode mode)
    {
        int f = here.Y, x0 = s.X, x1 = s.X + s.Width - 1;
        var plugs = new List<TilePoint>();
        var scoops = new List<TilePoint>();
        int last = Math.Min(f + s.PlaceRows, s.ToY + 1);
        // The body's rows: side cells first (they pour in right now), then the column's own water.
        for (int r = f - 2; r <= f; r++)
            foreach (int c in new[] { x0 - 1, x1 + 1 })
                if (SurfaceRow(g, s, c, r) || Wetting(g.Get(c, r).Kind) && !Film(g, new TilePoint(c, r)) && !Puddle(g, s, new TilePoint(c, r), f)) plugs.Add(new TilePoint(c, r));
        for (int r = f - 2; r <= f; r++)
            for (int c = x0; c <= x1; c++)
                if (Wetting(g.Get(c, r).Kind) && !Puddle(g, s, new TilePoint(c, r), f) && !Film(g, new TilePoint(c, r)))
                    scoops.Add(new TilePoint(c, r));
        for (int r = f + 1; r <= last; r++)
            for (int c = x0; c <= x1; c++)
            {
                var t = g.Get(c, r);
                if (Wetting(t.Kind)) { if (!Film(g, new TilePoint(c, r))) plugs.Add(new TilePoint(c, r)); }
                else if (t.Kind == TileKind.Air && !t.Rope && r > f + 1 && WaterUnder(g, c, r)) plugs.Add(new TilePoint(c, r));
                else if (t.Kind == TileKind.Unknown && s.BlindPlug) plugs.Add(new TilePoint(c, r));
            }
        for (int r = f + 1; r <= last; r++)
            foreach (int c in new[] { x0 - 1, x1 + 1 })
            {
                var at = new TilePoint(c, r);
                if (g.Get(at).Kind == TileKind.Unknown && s.BlindPlug) { plugs.Add(at); continue; }
                // A lake's top row under half full reads as air, but it is the lake: walled like the rows below it
                // (left open, it keeps running into the column in a thin sheet no bucket can take).
                if (SurfaceRow(g, s, c, r)) { plugs.Add(at); continue; }
                if (!Wetting(g.Get(at).Kind) || Film(g, at)) continue;
                // A closed pocket wholly within reach from here: scooped away once the column cell beside it is
                // solid (rock or a plug), so nothing flows meanwhile. Anything deeper or open-edged is walled: the
                // scooped water is evaporated at the feet, which only works above the body it came from.
                bool small = s.DrainTiles > 0 && LiquidBody.Measure(g, at, s.DrainTiles + 1) is { OpenEdge: false } b && b.Tiles <= s.DrainTiles && b.Bottom <= last && b.Top > f;
                if (!small) plugs.Add(at);
                else if (g.Get(c < x0 ? x0 : x1, r).IsSolid) scoops.Add(at);
            }
        // The first block that has something to attach to (a block, platform or rope beside, above or below it).
        foreach (var p in plugs)
            if (Anchored(g, p)) return new ColumnStep(ColumnStepKind.Wall, new[] { p });
        if (s.NoScoop) scoops.RemoveAll(c => c.X >= x0 && c.X <= x1 && c.Y <= f);
        if (scoops.Count > 0) return new ColumnStep(ColumnStepKind.Scoop, scoops, Body: LiquidBody.Measure(g, scoops[0]));
        if (plugs.Count > 0)
        {
            var body = LiquidBody.Measure(g, plugs.FirstOrDefault(p => LiquidBody.IsLiquid(g.Get(p).Kind), plugs[0]));
            return ColumnStep.Halt(ColumnStop.Liquid, plugs[0], $"{body?.Describe() ?? "liquid"}: nothing to attach a block to at {plugs[0]} (no tile beside, above or below it)", body);
        }
        return null;
    }

    /// <summary>A side cell holding water under half full (it reads as air) that belongs to a body: liquid right
    /// under it or beside it on the far side.</summary>
    private static bool SurfaceRow(ITileGrid g, ColumnSpec s, int c, int r)
    {
        var t = g.Get(c, r);
        if (t.Kind != TileKind.Air || t.Rope) return false;
        // A sheet of water in the side cell (a lake's top row, what was poured onto it): it runs into the column as
        // soon as the row is open, and no bucket can take it.
        if (t.ThinLiquid) return true;
        // Freeboard: the open cell on top of the caisson's wall. Water on the lake's top (its last thin row, what the
        // buckets poured) runs over a wall that ends level with it.
        return s.WetWalls != null && s.WetWalls.Contains(new TilePoint(c, r + 1)) && g.Get(c, r + 1).IsSolid;
    }

    private static bool Anchored(ITileGrid g, TilePoint p)
    {
        static bool Holds(TileInfo t) => t.IsStandable || t.Rope;
        return Holds(g.Get(p.X, p.Y - 1)) || Holds(g.Get(p.X - 1, p.Y)) || Holds(g.Get(p.X + 1, p.Y)) || Holds(g.Get(p.X, p.Y + 1));
    }

    /// <summary>Open cells under (c,r) lead into water/honey within <see cref="FloorOverWater"/> rows.</summary>
    private static bool WaterUnder(ITileGrid g, int c, int r)
    {
        for (int y = r + 1; y <= r + FloorOverWater; y++)
        {
            var t = g.Get(c, y);
            if (Wetting(t.Kind)) return !Film(g, new TilePoint(c, y));
            if (t.Kind != TileKind.Air) return false;
        }
        return false;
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
                if (LiquidBody.IsLiquid(t.Kind))
                {
                    // A film or the puddle on the floor below: landed in like air (its floor is the landing).
                    if (LiquidBody.Measure(g, new TilePoint(c, y), 16) is { Tiles: <= 4, OpenEdge: false, Kind: not TileKind.Lava } small
                        && small.Bottom - small.Top == 0) continue;
                    return new Land(y, null, new TilePoint(c, y));
                }
                if (t.Kind is TileKind.Unknown or TileKind.Hazard) return new Land(y, new TilePoint(c, y), null);
            }
        return new Land(y0 + DropScan, new TilePoint(bx, y0 + DropScan), null);
    }
}
