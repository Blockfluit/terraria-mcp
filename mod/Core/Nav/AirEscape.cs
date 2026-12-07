using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>
/// The surfacing reflex's second way out (pure): when no known air can be swum or waded to (<see cref="Surfacer"/>'s
/// search found none: a non-swimmer at the bottom of a pond deeper than a water jump with steep walls, a flooded
/// shaft, a water tunnel under a ceiling) or the swim isn't working (breath below <see cref="EscapeBelow"/>), the
/// reflex walks out instead: a move_to with building and digging to the nearest of <see cref="Stands"/> (pillar up on
/// platforms or blocks, dig up through soft rock), planned without the usual breath cap. Seen in play: "Bot is shark
/// food." beside a jungle pond with 200 platforms and a pickaxe in the inventory, the reflex jumping in place.
/// </summary>
public static class AirEscape
{
    /// <summary>How far (Chebyshev, tiles) air stands are looked for.</summary>
    public const int Radius = 20;

    /// <summary>With no air stand within <see cref="Radius"/>: rows above the body the search goes on to
    /// (<see cref="StandsNear"/>). Seen in play (fixture drown_jungle_shaft): sunk to the bottom of a pit flooded 23 rows
    /// under a lake's surface, the nearest air was out of Radius, the reflex found no stand and jumped in place until
    /// the player drowned. Vanilla without Flippers only jumps off the bottom (measured: a held jump rises 8 tiles, a
    /// jump never restarts mid-water), so a deep column is climbed by building (platforms on the walls) or digging.</summary>
    public const int FarUp = 64;

    /// <summary>Swimming/wading toward air that still leaves the head under below this fraction of breathMax: walk out.</summary>
    public const float EscapeBelow = 0.3f;

    /// <summary>After a walk-out failed, swim/jump for this long before planning another.</summary>
    public const int RetryTicks = 60;

    /// <summary>After a walk-out failed while known air can be jumped or swum to: that long before planning another.</summary>
    public const int NoRouteRetryTicks = 10 * 60;

    /// <summary>A walk out (or dig up) running longer than this is dropped (the swim/jump steering takes over until the
    /// next try): it must never hold the controls indefinitely.</summary>
    public const int MaxTicks = 20 * 60;

    /// <summary>Walk out (build/dig) instead of steering the swim?</summary>
    /// <param name="wayFound">The swim/wade search found known air (<see cref="SurfaceChoice.Found"/>).</param>
    /// <param name="standing">That air can be stood in (<see cref="SurfaceChoice.Standing"/>); air only at the top of a
    /// water jump means sinking back every time: walk out (a platform at the surface) instead.</param>
    public static bool Wanted(bool wayFound, int breath, int breathMax, bool standing = true) =>
        breathMax > 0 && (!wayFound || !standing || breath < EscapeBelow * breathMax);

    /// <summary>Body positions (feet-left, 2x3) within <paramref name="radius"/> where the player could breathe: every
    /// body cell known and free of solid tiles, lava, hazards and honey, the head row free of water (and the row under it
    /// when the body would sink onto a half block or slope: <see cref="SurfaceDirection.HeadWetAt"/>). The walk's planner
    /// decides which of them it can stand at (on ground, or on a platform/block it places). Never the body's own
    /// position: the reflex runs because the game says the head is under there (a walk "to" it succeeded at once,
    /// every tick, while the player drowned: seen in play when the grid showed a thin top water cell as dry).</summary>
    public static HashSet<TilePoint> Stands(ITileGrid g, TilePoint body, int radius = Radius, int up = -1)
    {
        var set = new HashSet<TilePoint>();
        for (int y = body.Y - (up < 0 ? radius : up); y <= body.Y + radius; y++)
            for (int x = body.X - radius; x <= body.X + radius; x++)
                if ((x != body.X || y != body.Y) && Breathable(g, new TilePoint(x, y))) set.Add(new TilePoint(x, y));
        return set;
    }

    /// <summary><see cref="Stands"/> within <see cref="Radius"/>; none there: up to <see cref="FarUp"/> rows above
    /// (the way out of a deep flooded column or pit is up).</summary>
    public static HashSet<TilePoint> StandsNear(ITileGrid g, TilePoint body)
    {
        var near = Stands(g, body);
        return near.Count > 0 ? near : Stands(g, body, Radius, FarUp);
    }

    /// <summary>The stand to steer the walk by: the nearest one (Chebyshev), higher ones first on ties.</summary>
    public static TilePoint? Nearest(IEnumerable<TilePoint> stands, TilePoint body)
    {
        TilePoint? best = null;
        int bd = int.MaxValue;
        foreach (var s in stands)
        {
            int d = Math.Max(Math.Abs(s.X - body.X), Math.Abs(s.Y - body.Y));
            if (d < bd || (d == bd && best is { } b && s.Y < b.Y))
            {
                bd = d;
                best = s;
            }
        }
        return best;
    }

    /// <summary>The nearest of <see cref="Stands"/> that is dry ground (no liquid in the body, a block or platform under
    /// the feet), or null: where a task walks to get out of a pocket of water it can't tunnel or explore from.</summary>
    public static TilePoint? NearestDry(ITileGrid g, TilePoint body, int radius = Radius) =>
        Stands(g, body, radius).Where(s =>
        {
            for (int y = s.Y - 2; y <= s.Y; y++)
                for (int x = s.X; x <= s.X + 1; x++)
                    if (g.Get(x, y).Kind != TileKind.Air) return false;
            return g.Get(s.X, s.Y + 1).Kind is TileKind.Solid or TileKind.Platform
                   || g.Get(s.X + 1, s.Y + 1).Kind is TileKind.Solid or TileKind.Platform;
        }).Select(s => (TilePoint?)s).MinBy(s => (s!.Value.X - body.X) * (s.Value.X - body.X) + (s.Value.Y - body.Y) * (s.Value.Y - body.Y));

    /// <summary>Rows above the head <see cref="DigUp"/> looks at (about vanilla's pick reach from under water).</summary>
    public const int DigUpRows = 5;

    /// <summary>
    /// When the walk out finds no route (a water tunnel under a ceiling: the planner can't dig upward out of water):
    /// the solid tiles straight above the head (both body columns, lowest first) up to the first open row, so the next
    /// water jump puts the head into a dry hole and the next walk can climb it. Null when that isn't possible or safe:
    /// a tile the pickaxe can't break or that is protected, lava or a hazard in the way, liquid right above the hole
    /// (it would pour in) unless it is the player's own water (connected to the body's), or unknown tiles before any
    /// rock to dig. Empty when the column above is already open.
    /// At most <paramref name="maxRows"/> rows (the rest on the next try, from higher up).
    /// Own water above the rock is no new water: seen in play (fixture chasm_5658_real) a flooded pocket under one rock
    /// tile, the pool it leaked from right beside and above that tile; the dig was refused and the player drowned to 59
    /// life while every walk out failed "searched 1 nodes".
    /// </summary>
    public static List<TilePoint>? DigUp(ITileGrid g, TilePoint body, int pickPower, int maxRows = DigUpRows)
    {
        if (pickPower <= 0) return null;
        HashSet<TilePoint>? own = null;
        var tiles = new List<TilePoint>();
        for (int r = 1; r <= maxRows; r++)
        {
            int y = body.Y - 2 - r;
            bool open = true;
            for (int x = body.X; x <= body.X + 1; x++)
            {
                var t = g.Get(x, y);
                switch (t.Kind)
                {
                    case TileKind.Solid:
                        if (t.Protected || t.PickPowerRequired > pickPower) return null;
                        tiles.Add(new TilePoint(x, y));
                        open = false;
                        break;
                    case TileKind.Water or TileKind.Honey:
                        // A separate pool above the rock: digging would pour it in.
                        if (tiles.Count > 0 && !(own ??= OwnWater(g, body)).Contains(new TilePoint(x, y))) return null;
                        break; // still in the player's own water
                    case TileKind.Lava or TileKind.Hazard:
                        return null;
                    case TileKind.Unknown:
                        return tiles.Count > 0 ? tiles : null;
                }
            }
            if (open && tiles.Count > 0) return tiles;
        }
        return tiles;
    }

    /// <summary>Liquid cells connected (4-way) to the liquid in the body at <paramref name="body"/>, within
    /// <see cref="Radius"/>.</summary>
    private static HashSet<TilePoint> OwnWater(ITileGrid g, TilePoint body)
    {
        var seen = new HashSet<TilePoint>();
        var todo = new Stack<TilePoint>();
        for (int y = body.Y - 2; y <= body.Y; y++)
            for (int x = body.X; x <= body.X + 1; x++)
                todo.Push(new TilePoint(x, y));
        while (todo.Count > 0)
        {
            var c = todo.Pop();
            if (Math.Max(Math.Abs(c.X - body.X), Math.Abs(c.Y - body.Y)) > Radius
                || g.Get(c.X, c.Y).Kind is not (TileKind.Water or TileKind.Honey) || !seen.Add(c)) continue;
            todo.Push(new TilePoint(c.X + 1, c.Y));
            todo.Push(new TilePoint(c.X - 1, c.Y));
            todo.Push(new TilePoint(c.X, c.Y + 1));
            todo.Push(new TilePoint(c.X, c.Y - 1));
        }
        return seen;
    }

    private static bool Breathable(ITileGrid g, TilePoint p)
    {
        for (int y = p.Y - 2; y <= p.Y; y++)
            for (int x = p.X; x <= p.X + 1; x++)
            {
                var t = g.Get(x, y);
                if (t.Kind is TileKind.Solid or TileKind.Lava or TileKind.Hazard or TileKind.Unknown) return false;
                if (y == p.Y - 2 && SurfaceDirection.Wet(t)) return false;
                // Honey anywhere in the body: no stand (honey jumps rise ~3 tiles; a walk out that ended head-out in a
                // hive pit left the body in it, and the next task sank again: seen in play, "paused explore_caves 4 times").
                if (t.Kind == TileKind.Honey) return false;
            }
        return !SurfaceDirection.HeadWetAt(g, p); // a body sunk onto a half block / slope: the row under the head too

    }
}
