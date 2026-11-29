using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Gather;

/// <summary>A shaft column <see cref="ShaftSite.Choose"/> looked at and didn't take: its stand and why.
/// Liquid: rejected for water/honey/lava in or next to the shaft (or the stand).</summary>
public sealed record ShaftRejection(TilePoint Stand, string Why, bool Liquid);

/// <summary>
/// Walling water off with blocks (<see cref="ShaftSite.Choose"/>): cheap blocks may be placed into water/honey tiles
/// beside a shaft or its stand, with item reach <see cref="Reach"/> (vanilla tileRange + the block's tileBoost).
/// <see cref="Blocks"/>: blocks in the inventory, enough for the walls the next chunk and the reach below it need
/// (digging the shaft mines two blocks per row, so the rest comes on the way); <see cref="Budget"/>: the whole wall-off
/// within the look may cost at most this many (the call's cap). <see cref="Refused"/>: tiles the game wouldn't take a
/// block at (never planned again).
/// Checked in the engine (probes in instance 2): a block placed into a water tile hides the water but does NOT delete
/// it; mining the block later lets the water out again. So only tiles the shaft never digs are sealed (the walls beside
/// the shaft and beside the stand), never the shaft's own two columns: water there still rules a column out. Lava takes
/// no block at all in vanilla (GameTileGrid: "vanilla places no tile into lava"), so lava is never sealed.
/// </summary>
public sealed record SealSpec(int Blocks, ReachSpec Reach, IReadOnlySet<TilePoint>? Refused = null, int Budget = int.MaxValue);

/// <summary>
/// <see cref="ShaftSite.Choose"/>'s answer. <see cref="Plan"/>: the shaft chunk to dig (its <see cref="DigPlan.Stand"/>
/// may lie elsewhere: <see cref="Walk"/> = walk there first, a plain move_to; otherwise the stand is at most a flat
/// step or two away and lining the hitbox up does it). Without work, Plan.Stop is the stop under the player's own
/// column (Dark: light it and choose again) and <see cref="Why"/> explains, when set, why no other column was taken.
/// </summary>
public sealed record ShaftChoice(DigPlan Plan, bool Walk, string? Why, IReadOnlyList<ShaftRejection> Rejected)
{
    /// <summary>A sidestep (<see cref="ShaftSite.Sidestep"/>): <see cref="Plan"/>'s tiles are a short tunnel at the
    /// body's height, dug from where the player stands; then walk into it to this stand and choose again (its shaft
    /// was checked clean).</summary>
    public TilePoint? SidestepTo { get; init; }

    /// <summary>Water/honey tiles to fill with blocks from <see cref="DigPlan.Stand"/> before digging (in reach from it,
    /// top-down, each one anchored by a block, a wall or an earlier one); then choose again. Empty: nothing to seal now.</summary>
    public IReadOnlyList<TilePoint> Seal { get; init; } = Array.Empty<TilePoint>();

    /// <summary>Blocks the whole wall-off of the chosen column needs within the look (<see cref="Seal"/> is the part in
    /// reach now); 0 for a dry column.</summary>
    public int SealCost { get; init; }
}

/// <summary>
/// Where to dig a shaft down. Seen in game (surface jungle): explore down failed at once with "liquid below at
/// (5803,615) would flood the hole" and explore_caves failed 15 times in a row with the same message, without moving:
/// the planner only ever tried the body column and the two next to it. A player digs a few tiles to the side, or
/// walks a bit and digs there, keeping a wall between the shaft and the water.
/// <list type="bullet">
/// <item>Candidates: the player's column, then columns 1, 2, … <see cref="Reach"/> tiles to either side (closest
/// first, left before right), each at the stand a walk along the ground reaches (<see cref="WalkChain"/>: a step of at
/// most <see cref="StepUp"/> up / <see cref="StepDown"/> down per column, the body fits, nothing Unknown).</item>
/// <item>A column is good when its shaft, planned <c>lookRows</c> deep (<see cref="DigPlanner.ShaftDown"/>), digs
/// something and meets no liquid or lava in it, beside it or under it, and the stand itself is dry (body and the
/// columns beside it). An Unknown tile the look stops at that touches known liquid counts as liquid (the rest of the
/// pond, not yet in view: seen in a test, a shaft one column from the visible water's edge hit it). DigPlanner already demands a dry tile on both sides of every dug row, so a shaft right beside
/// a pond keeps a 1-tile wall to it (the wall is never dug). A shaft whose deeper rows hit something else (too hard,
/// protected, an unsafe drop) is only taken when no clean one exists.</item>
/// <item><c>blocked</c>: stands that already failed (walk or dig; <see cref="ExploreMemory.ShaftBlockedHard"/>), never
/// picked again, so a repeated call doesn't repeat the same failed descent. <c>softBlocked</c>: stands that failed only
/// for liquid (<see cref="ExploreMemory.ShaftBlocked"/>): taken again only when the column is fully seen and dry now, or
/// walling it off makes it safe (seen in game: "a shaft there failed before" kept explore down off a column blocks
/// would have fixed).</item>
/// <item><c>seal</c> (<see cref="SealSpec"/>): a column whose only problem is water/honey beside the shaft or beside the
/// stand (not in the shaft's own columns, not lava, not in the body) is good when blocks placed into those tiles (at
/// most <see cref="SealSpec.Blocks"/>, each anchored) make it clean; <see cref="ShaftChoice.Seal"/> lists the ones in
/// reach. A dry column wins: any walkable one within reach, then one a short tunnel away (<see cref="Sidestep"/>), and only
/// then the nearest sealable one (cheapest at the same distance). Engine (37-shaft-wet-cavern-platform-pool): preferring
/// a sealable column 11 tiles away over a dry one at 18 led the shaft into a dark pool under the pool it walled off.
/// Seen in game (caverns, 6 attempts): every column had a pocket of water beside it and explore down gave up.</item>
/// <item>Nothing good in reach: no work, and <see cref="ShaftChoice.Why"/> names the nearest column rejected for
/// something other than liquid (or says that every column had liquid).</item>
/// </list>
/// Pure logic over the fair-vision grid; the player only walks to and digs what it can see.
/// </summary>
public static class ShaftSite
{
    public const int Reach = 20, LookRows = 12, StepUp = 3, StepDown = 4;

    /// <summary>When no column within <see cref="Reach"/> works (and none is a fallback), walkable columns up to this far
    /// are tried too: a cave floor over a wide flooded cavern (seen in play, fixture drown_shaft_flood: every column
    /// within 20 tiles had the pool under it).</summary>
    public const int FarReach = 40;

    public static ShaftChoice Choose(ITileGrid g, TilePoint here, int chunkRows, int lookRows, int pickPower, int safeFall,
        bool noFallDamage, Func<TilePoint, bool>? blocked = null, int reach = Reach, SealSpec? seal = null,
        Func<TilePoint, bool>? softBlocked = null, int lavaRoofFromY = int.MaxValue)
    {
        lookRows = Math.Max(chunkRows, lookRows);
        int far = Math.Max(reach, Math.Min(FarReach, 2 * reach));
        var left = WalkChain(g, here, -1, far);
        var right = WalkChain(g, here, 1, far);
        var rejected = new List<ShaftRejection>();
        DigPlan? own = null;
        DigStop? ownLook = null;
        ColumnCheck? ownCheck = null;
        (TilePoint Stand, DigPlan Chunk)? fallback = null;
        (int D, TilePoint Stand, ColumnCheck C)? sealed_ = null;

        for (int d = 0; d <= far; d++)
        {
            if (d == reach + 1)
            {
                // Past the usual reach: only when nothing nearer works at all and every near column had liquid.
                if (fallback != null || sealed_ != null || !rejected.Any(r => r.Liquid)) break;
                reach = far;
            }
            foreach (int sign in d == 0 ? new[] { 0 } : new[] { -1, 1 })
            {
                TilePoint s;
                if (d == 0) s = here;
                else
                {
                    var chain = sign < 0 ? left : right;
                    if (d > chain.Count)
                    {
                        // Past the end of the walk: one rejection for the first column it can't reach.
                        if (d == chain.Count + 1)
                            rejected.Add(new ShaftRejection(new TilePoint(here.X + sign * d, here.Y), "can't walk there", false));
                        continue;
                    }
                    s = chain[d - 1];
                }

                if (d == 0) own = DigPlanner.ShaftDown(g, s, chunkRows, pickPower, safeFall, noFallDamage);
                if (blocked?.Invoke(s) == true)
                {
                    rejected.Add(new ShaftRejection(s, "a shaft there failed before", false));
                    continue;
                }
                var c = Check(g, s, chunkRows, lookRows, pickPower, safeFall, noFallDamage, seal, lavaRoofFromY);
                if (d == 0) { ownLook = c.LookStop; ownCheck = c; }
                if (softBlocked?.Invoke(s) == true && !(c.Kind == ColumnKind.Clean && (c.SealCost > 0 || c.LookStop == null)))
                {
                    // Failed before for liquid: only again when it's fully seen and dry now, or blocks wall it off.
                    rejected.Add(new ShaftRejection(s, "a shaft there failed before", c.Liquid));
                    continue;
                }
                switch (c.Kind)
                {
                    case ColumnKind.NoWork:
                        // Too dark under the player's own column: the caller lights it and chooses again.
                        if (d == 0 && c.Chunk.Stop?.Kind == DigStopKind.Dark)
                            return new ShaftChoice(c.Chunk, false, null, rejected);
                        rejected.Add(new ShaftRejection(s, c.Why!, c.Liquid));
                        continue;
                    case ColumnKind.Rejected:
                        rejected.Add(new ShaftRejection(s, c.Why!, c.Liquid));
                        continue;
                    case ColumnKind.Fallback:
                        fallback ??= (s, c.Chunk);
                        rejected.Add(new ShaftRejection(s, c.Why!, false));
                        continue;
                }
                if (c.SealCost == 0) return new ShaftChoice(c.Chunk, NeedsWalk(g, here, s), null, rejected);
                if (sealed_ == null || c.SealCost < sealed_.Value.C.SealCost && d == sealed_.Value.D) sealed_ = (d, s, c);
                rejected.Add(new ShaftRejection(s, $"water beside it: {c.SealCost} blocks wall it off", true));
            }
        }

        if (sealed_ is { } pick)
        {
            // A dry column a short tunnel away beats walling water off.
            if (Sidestep(g, here, chunkRows, lookRows, pickPower, safeFall, noFallDamage, blocked, rejected, null, cleanOnly: true) is { } dry)
                return dry;
            bool walk = NeedsWalk(g, here, pick.Stand);
            return new ShaftChoice(pick.C.Chunk, walk, null, rejected)
            {
                Seal = walk ? Array.Empty<TilePoint>() : pick.C.Seal, SealCost = pick.C.SealCost,
            };
        }
        // Inside a shaft (no walkable column beside it) with liquid in the way: dig a few columns to the side first.
        if (Sidestep(g, here, chunkRows, lookRows, pickPower, safeFall, noFallDamage, blocked, rejected, seal) is { } side) return side;
        // Water deep under the own column only, nothing else in reach: dig the rows that are safe now and look again from
        // down there (a sidestep tunnel from a lower row may pass under a pocket that blocks every tunnel up here).
        if (ownCheck is { Kind: ColumnKind.Rejected, LookStop: { Kind: DigStopKind.Liquid } deep, Chunk: { HasWork: true, Stop: null } oc }
            && blocked?.Invoke(here) != true && softBlocked?.Invoke(here) != true
            && deep.At.Y > here.Y + chunkRows + 1 && WetStand(g, here) == null)
            return new ShaftChoice(oc, false, null, rejected);
        if (fallback is { } fb) return new ShaftChoice(fb.Chunk, NeedsWalk(g, here, fb.Stand), null, rejected);
        // Nothing to dig: the own column's stop when it had no work itself (protected, too hard, dark…: the caller may
        // handle those), else what its deeper look found (null when memory or a wet stand ruled it out); Why says more.
        var stop = own is { HasWork: false } ? own.Stop : ownLook;
        var none = new DigPlan(here, Array.Empty<TilePoint>(), stop);
        return new ShaftChoice(none, false, Explain(rejected, reach, seal), rejected);
    }

    /// <summary>Rows under a chunk whose walls must be affordable with the blocks in hand (about the item reach below the
    /// chunk's bottom).</summary>
    public const int SealNearRows = 3;

    private enum ColumnKind { Clean, Fallback, NoWork, Rejected }

    /// <summary>One column's verdict. Clean: <see cref="Chunk"/> is the next chunk to dig (after <see cref="Seal"/>);
    /// Fallback: its shaft digs but meets something other than liquid deeper down; NoWork / Rejected: <see cref="Why"/>.
    /// <see cref="LookStop"/>: where the deeper look ended (null when it saw the whole look clean or wasn't made).</summary>
    private sealed record ColumnCheck(ColumnKind Kind, DigPlan Chunk, string? Why, bool Liquid, DigStop? LookStop)
    {
        public IReadOnlyList<TilePoint> Seal { get; init; } = Array.Empty<TilePoint>();
        public int SealCost { get; init; }
    }

    /// <summary>Judge the column at stand <paramref name="s"/>: as it is, and when only liquid is in the way and
    /// <paramref name="seal"/> allows it, as it would be with the water beside it walled off.</summary>
    private static ColumnCheck Check(ITileGrid g, TilePoint s, int chunkRows, int lookRows, int pickPower, int safeFall,
        bool noFallDamage, SealSpec? seal, int lavaRoofFromY = int.MaxValue)
    {
        // With blocks in hand an unseen wall tile next to water is no reason to give up: it gets walled off once seen.
        var dry = CheckAsIs(g, s, chunkRows, lookRows, pickPower, safeFall, noFallDamage, darkWallsOk: seal is { Blocks: > 0 },
            lavaRoofFromY: lavaRoofFromY);
        if (!dry.Liquid || seal is not { Blocks: > 0 } spec) return dry;
        if (SealPlan(g, s, chunkRows, lookRows, spec) is not { } all) return dry;
        var view = new SealedGrid(g, all);
        var withWalls = CheckAsIs(view, s, chunkRows, lookRows, pickPower, safeFall, noFallDamage, darkWallsOk: true);
        if (withWalls.Kind != ColumnKind.Clean) return dry;
        // The part placeable now from the stand (in reach, anchored by the real grid or an earlier one of these).
        var now = new List<TilePoint>();
        var nowSet = new HashSet<TilePoint>();
        foreach (var t in all)
            if (InPlaceReach(s, t, spec.Reach) && Anchored(g, t, nowSet)) { now.Add(t); nowSet.Add(t); }
        var chunk = withWalls.Chunk;
        if (now.Count == 0)
        {
            // Every wall tile still needed lies deeper: dig what is safe as things are now (it stops above them).
            chunk = DigPlanner.ShaftDown(g, s, chunkRows, pickPower, safeFall, noFallDamage);
            if (!chunk.HasWork || WetStand(g, s) != null) return dry;
        }
        return withWalls with { Chunk = chunk, Seal = now, SealCost = all.Count };
    }

    /// <summary>The column's verdict on <paramref name="g"/> as it is (the rules in the class summary).</summary>
    /// <paramref name="darkWallsOk"/> (the sealed view): an unseen tile in a wall column next to liquid doesn't rule the
    /// column out (if it is water it gets walled off too once it's seen; the planner never digs an unseen tile).
    private static ColumnCheck CheckAsIs(ITileGrid g, TilePoint s, int chunkRows, int lookRows, int pickPower, int safeFall,
        bool noFallDamage, bool darkWallsOk = false, int lavaRoofFromY = int.MaxValue)
    {
        var empty = new DigPlan(s, Array.Empty<TilePoint>(), null);
        if (WetStand(g, s) is { } wet)
            return new ColumnCheck(ColumnKind.Rejected, empty, $"liquid at {wet} next to the stand", true, null);
        var look = DigPlanner.ShaftDown(g, s, lookRows, pickPower, safeFall, noFallDamage);
        var chunk = DigPlanner.ShaftDown(g, s, chunkRows, pickPower, safeFall, noFallDamage);
        // The Underworld's roof (from lavaRoofFromY down): lava at the bottom of the open cavern under the shaft's last
        // floor is no liquid "in the shaft": the shaft digs down to the roof and a rope goes down from there
        // (DigPlanner.RoofOverDrop). Seen in play / engine 101-underworld-roof-lava-below-dig-shaft: the column was
        // rejected for "lava below" 8 rows above the roof and the shaft sidestepped 33 columns through the rock.
        if (look.Stop is { Kind: DigStopKind.Lava } roofLava && s.Y >= lavaRoofFromY && LavaUnderRoof(g, s, look, pickPower, safeFall, noFallDamage))
            return chunk.HasWork
                ? new ColumnCheck(ColumnKind.Clean, chunk, null, false, roofLava)
                : new ColumnCheck(ColumnKind.NoWork, chunk, chunk.Stop?.Describe(pickPower) ?? "already open below", false, roofLava);
        if (look.Stop is { Kind: DigStopKind.Liquid or DigStopKind.Lava } ls)
            return new ColumnCheck(ColumnKind.Rejected, chunk, ls.Describe(pickPower), true, look.Stop);
        if (look.Stop is { Kind: DigStopKind.Dark } dark && LiquidBeside(g, dark.At) is { } wetBy
            && !(darkWallsOk && (dark.At.X == s.X - 1 || dark.At.X == s.X + 2)))
            // The unseen tile the shaft would need touches known water: most likely more of the same pond.
            return new ColumnCheck(ColumnKind.Rejected, chunk, $"unseen tile {dark.At} next to liquid at {wetBy}", true, look.Stop);
        if (!chunk.HasWork)
            return new ColumnCheck(ColumnKind.NoWork, chunk, chunk.Stop?.Describe(pickPower) ?? "already open below", false, look.Stop);
        if (look.Stop is null or { Kind: DigStopKind.Dark })
            return new ColumnCheck(ColumnKind.Clean, chunk, null, false, look.Stop);
        return new ColumnCheck(ColumnKind.Fallback, chunk, look.Stop.Describe(pickPower), false, look.Stop);
    }

    /// <summary>The look's lava stop lies under a roof: the look dug down to a thin floor (its last stand) whose removal
    /// opens a drop with lava at its bottom (<see cref="DigPlanner.RoofOverDrop"/>).</summary>
    private static bool LavaUnderRoof(ITileGrid g, TilePoint s, DigPlan look, int pickPower, int safeFall, bool noFallDamage)
    {
        int lastRow = look.Tiles.Count > 0 ? look.Tiles.Max(t => t.Y) : s.Y;
        return DigPlanner.RoofOverDrop(g, new TilePoint(s.X, lastRow), pickPower, safeFall, noFallDamage) is { Kind: DigStopKind.Lava };
    }

    /// <summary>
    /// Water/honey tiles to wall off for a shaft at <paramref name="s"/>: the columns beside the stand's body and beside
    /// the shaft's two columns, from the head's row down <paramref name="lookRows"/> rows, top-down; null when there are
    /// none, more than the spec's budget (or more than its blocks within the next chunk and the reach below it), one was
    /// refused before, or one can't be anchored (no block or wall beside it, even counting the earlier ones). Liquid in the shaft's own columns or the body isn't sealed (see
    /// <see cref="SealSpec"/>): the check on the sealed view still rejects the column for it.
    /// </summary>
    private static List<TilePoint>? SealPlan(ITileGrid g, TilePoint s, int chunkRows, int lookRows, SealSpec spec)
    {
        var tiles = new List<TilePoint>();
        for (int y = s.Y - 2; y <= s.Y + lookRows; y++)
            foreach (int x in new[] { s.X - 1, s.X + 2 })
                if (g.Get(x, y).Kind is TileKind.Water or TileKind.Honey) tiles.Add(new TilePoint(x, y));
        if (tiles.Count == 0 || tiles.Count > spec.Budget) return null;
        if (tiles.Count(t => t.Y <= s.Y + chunkRows + SealNearRows) > spec.Blocks) return null;
        if (spec.Refused is { } refused && tiles.Any(refused.Contains)) return null;
        return AnchorOrder(g, tiles);
    }

    /// <summary>
    /// Water/honey tiles that stop a sidestep tunnel of <paramref name="d"/> columns and can be walled off from
    /// <paramref name="here"/> now: the row over its ceiling, the row under its floor and the column ahead of its end
    /// (never the tunnel's own tiles); all in reach, anchored in order, affordable. Null when there are none or any isn't.
    /// </summary>
    private static List<TilePoint>? TunnelSeal(ITileGrid g, TilePoint here, int sign, int d, SealSpec spec)
    {
        var tiles = new List<TilePoint>();
        int first = sign > 0 ? here.X + 2 : here.X - 1;
        int last = first + sign * (d - 1);
        for (int i = 0; i < d; i++)
        {
            int c = first + sign * i;
            tiles.Add(new TilePoint(c, here.Y - 3));
            tiles.Add(new TilePoint(c, here.Y + 1));
        }
        for (int y = here.Y - 2; y <= here.Y; y++) tiles.Add(new TilePoint(last + sign, y));
        tiles = tiles.Where(t => g.Get(t).Kind is TileKind.Water or TileKind.Honey).OrderBy(t => t.Y).ToList();
        if (tiles.Count == 0 || tiles.Count > spec.Blocks || tiles.Count > spec.Budget) return null;
        if (spec.Refused is { } refused && tiles.Any(refused.Contains)) return null;
        if (!tiles.All(t => InPlaceReach(here, t, spec.Reach))) return null;
        return AnchorOrder(g, tiles);
    }

    /// <summary><paramref name="tiles"/> in an order vanilla places them (each anchored by the grid or an earlier one,
    /// top-down per pass), or null when some can't be anchored.</summary>
    private static List<TilePoint>? AnchorOrder(ITileGrid g, List<TilePoint> tiles)
    {
        var placed = new HashSet<TilePoint>();
        var order = new List<TilePoint>();
        bool progress = true;
        while (order.Count < tiles.Count && progress)
        {
            progress = false;
            foreach (var t in tiles)
                if (!placed.Contains(t) && Anchored(g, t, placed)) { placed.Add(t); order.Add(t); progress = true; }
        }
        return order.Count == tiles.Count ? order : null;
    }

    /// <summary>Vanilla takes a block next to another tile (block or platform) or in front of a background wall.</summary>
    private static bool Anchored(ITileGrid g, TilePoint t, HashSet<TilePoint> placed)
    {
        if (g.Get(t).Wall) return true;
        foreach (var (dx, dy) in new[] { (0, 1), (0, -1), (-1, 0), (1, 0) })
        {
            var n = new TilePoint(t.X + dx, t.Y + dy);
            if (placed.Contains(n) || g.Get(n).IsStandable) return true;
        }
        return false;
    }

    /// <summary>Item reach from standing at <paramref name="stand"/>, a quarter tile of sideways slack.</summary>
    private static bool InPlaceReach(TilePoint stand, TilePoint t, ReachSpec r) =>
        Gather.Reach.InRange(stand.X + PlayerPhysics.CenterOffset, stand.Y + 1f - PlayerPhysics.HitboxHeightPx / (float)PlayerPhysics.TilePx,
            PlayerPhysics.HitboxWidth, PlayerPhysics.HitboxHeightPx / (float)PlayerPhysics.TilePx, t, r, Gather.Reach.StandSlackX, 0f);

    /// <summary>The grid with some liquid tiles turned into placed blocks (what it will be once they are sealed).</summary>
    private sealed class SealedGrid : ITileGrid
    {
        private readonly ITileGrid _g;
        private readonly HashSet<TilePoint> _solid;
        public SealedGrid(ITileGrid g, IEnumerable<TilePoint> solid) { _g = g; _solid = solid.ToHashSet(); }
        public TileInfo Get(int x, int y)
        {
            var t = _g.Get(x, y);
            return _solid.Contains(new TilePoint(x, y)) ? new TileInfo(TileKind.Solid, 0, Wall: t.Wall) : t;
        }
    }

    /// <summary>Columns a sidestep tunnel may dig (2..this).</summary>
    public const int SidestepMax = 10;

    /// <summary>
    /// A hellevator meets a lava (or water) pocket beside or under the shaft deep in rock: no column is walkable, so
    /// <see cref="Choose"/>'s walk candidates are all out. A player digs a few tiles sideways, away from it, and goes on
    /// down there. Only when some rejection was for liquid, or for a tile the shaft can't get past (protected, too hard,
    /// unbreakable, a hazard: seen in game, "protected tile at …" ended explore down): the nearest stand <c>d</c> =
    /// 2..<see cref="SidestepMax"/> columns over (left first per distance) whose 3-tall tunnel from here
    /// (<see cref="DigPlanner.Tunnel"/>: every tile known, diggable, no liquid above, below or ahead) has no stop, whose
    /// stand is dry and whose shaft, looked <c>lookRows</c> deep, is clean (no liquid, no unseen tile touching liquid, has
    /// work), or clean once the water beside it is walled off (<paramref name="seal"/>). The plan's tiles are the
    /// tunnel; <see cref="ShaftChoice.SidestepTo"/> the stand.
    /// </summary>
    public static ShaftChoice? Sidestep(ITileGrid g, TilePoint here, int chunkRows, int lookRows, int pickPower, int safeFall,
        bool noFallDamage, Func<TilePoint, bool>? blocked, List<ShaftRejection> rejected, SealSpec? seal = null,
        bool cleanOnly = false)
    {
        if (!rejected.Any(r => r.Liquid || DeadEnd(r.Why))) return null;
        if (!Pathfinder.CanStand(g, here)) return null;
        (TilePoint Stand, DigPlan Tunnel, int Cost, IReadOnlyList<TilePoint> Seal)? sealedPick = null;
        for (int d = 2; d <= SidestepMax; d++)
            foreach (int sign in new[] { -1, 1 })
            {
                var s = new TilePoint(here.X + sign * d, here.Y);
                if (blocked?.Invoke(s) == true) continue;
                var tunnel = DigPlanner.Tunnel(g, here, sign, d, d, pickPower);
                ITileGrid tg = g;
                IReadOnlyList<TilePoint> tunnelSeal = Array.Empty<TilePoint>();
                // Water above the tunnel's ceiling, under its floor or ahead of its end: wall it off from here first
                // (engine 37-shaft-wet-cavern-shifted-field: every tunnel out of the shaft ran under a pocket).
                if (tunnel.Stop is { Kind: DigStopKind.Liquid } && !cleanOnly && seal is { Blocks: > 0 } spec
                    && TunnelSeal(g, here, sign, d, spec) is { } ts)
                {
                    var view = new SealedGrid(g, ts);
                    var sealedTunnel = DigPlanner.Tunnel(view, here, sign, d, d, pickPower);
                    if (sealedTunnel.Stop == null && sealedTunnel.HasWork) { tunnel = sealedTunnel; tg = view; tunnelSeal = ts; }
                }
                if (tunnel.Stop != null || !tunnel.HasWork) continue;
                // The tunnel must reach s's body columns: d columns from the body's edge.
                int far = sign < 0 ? s.X : s.X + 1;
                if (!tunnel.Tiles.Any(t => t.X == far) && g.Get(far, here.Y).BlocksBody) continue;
                if (!g.Get(s.X, s.Y + 1).IsStandable && !g.Get(s.X + 1, s.Y + 1).IsStandable) continue;
                // Judged as it will be: the tunnel dug (its tiles open).
                var c = Check(new DugGrid(tg, tunnel.Tiles), s, chunkRows, lookRows, pickPower, safeFall, noFallDamage, seal);
                if (c.Kind != ColumnKind.Clean) continue;
                if (c.SealCost == 0 && tunnelSeal.Count == 0) return new ShaftChoice(tunnel, false, null, rejected) { SidestepTo = s };
                sealedPick ??= (s, tunnel, c.SealCost + tunnelSeal.Count, tunnelSeal);
            }
        if (cleanOnly) return null;
        if (sealedPick is { } sp)
            return new ShaftChoice(sp.Tunnel, false, null, rejected) { SidestepTo = sp.Stand, SealCost = sp.Cost, Seal = sp.Seal };
        // No clean shaft within SidestepMax: tunnel on through dry rock (the known part; the rock further out is often
        // unseen: a torch at the tunnel's end lights the next stretch) toward the side where the liquid ends sooner,
        // and look again from its end. Seen in play (fixture drown_shaft_flood): a cave floor over a pool 20 wide,
        // rock on its left; the old rule went toward the nearest liquid tile's other side, into the open cave.
        if (NearestLiquidX(g, here, lookRows) is null) return null;
        var sides = new[] { -1, 1 }
            .Select(sg => (Sign: sg, Extent: WetExtent(g, here, sg, lookRows)))
            .Where(e => e.Extent < WetScan).OrderBy(e => e.Extent).ThenBy(e => e.Sign);
        foreach (var (away, _) in sides)
            if (TunnelOn(g, here, away, pickPower, blocked) is { } part)
                return new ShaftChoice(part.Plan, false, null, rejected) { SidestepTo = part.End };
        return null;
    }

    /// <summary>A rejection for a tile no shaft gets past (protected, too hard, unbreakable, a hazard).</summary>
    private static bool DeadEnd(string why) =>
        why.StartsWith("protected tile") || why.StartsWith("needs pick power") || why.StartsWith("unbreakable")
        || why.StartsWith("hazard");

    /// <summary>The grid with some tiles dug out (a planned tunnel).</summary>
    private sealed class DugGrid : ITileGrid
    {
        private readonly ITileGrid _g;
        private readonly HashSet<TilePoint> _open;
        public DugGrid(ITileGrid g, IEnumerable<TilePoint> open) { _g = g; _open = open.ToHashSet(); }
        public TileInfo Get(int x, int y)
        {
            var t = _g.Get(x, y);
            return _open.Contains(new TilePoint(x, y)) ? TileInfo.Air with { Wall = t.Wall } : t;
        }
    }

    /// <summary>Columns <see cref="WetExtent"/> scans away from the body.</summary>
    public const int WetScan = 40;

    /// <summary>How many columns away from the body (direction <paramref name="sign"/>) the first 4 columns in a row
    /// (a shaft's two and a wall on each side) hold no known liquid from the head's row to <paramref name="lookRows"/>+2
    /// rows under the feet; <see cref="WetScan"/> when there are none.</summary>
    public static int WetExtent(ITileGrid g, TilePoint here, int sign, int lookRows)
    {
        int run = 0;
        for (int i = 0; i < WetScan; i++)
        {
            int x = sign > 0 ? here.X + 2 + i : here.X - 1 - i;
            bool dry = true;
            for (int y = here.Y - 2; y <= here.Y + lookRows + 2 && dry; y++)
                dry = g.Get(x, y).Kind is not (TileKind.Water or TileKind.Honey or TileKind.Lava);
            run = dry ? run + 1 : 0;
            if (run == 4) return i - 3;
        }
        return WetScan;
    }

    /// <summary>The known, dry part of a tunnel from <paramref name="here"/> (at most <see cref="SidestepMax"/> columns
    /// dug) and the stand at its end, or null when it digs nothing, meets liquid or a hazard, or its end is no dry stand.</summary>
    private static (DigPlan Plan, TilePoint End)? TunnelOn(ITileGrid g, TilePoint here, int away, int pickPower,
        Func<TilePoint, bool>? blocked)
    {
        var part = DigPlanner.Tunnel(g, here, away, SidestepMax, SidestepMax, pickPower);
        if (part.Stop is { Kind: not DigStopKind.Dark } || part.Tiles.Count == 0) return null;
        int edge = away < 0 ? part.Tiles.Min(t => t.X) : part.Tiles.Max(t => t.X);
        var end = new TilePoint(away < 0 ? edge : edge - 1, here.Y);
        if (end.X == here.X || blocked?.Invoke(end) == true || WetStand(g, end) != null) return null;
        // Only whole columns the body fits in: every tile of the end's body columns is in the plan or already open.
        for (int x = end.X; x <= end.X + 1; x++)
            for (int y = here.Y - 2; y <= here.Y; y++)
                if (g.Get(x, y).BlocksBody && !part.Tiles.Contains(new TilePoint(x, y))) return null;
        if (!g.Get(end.X, end.Y + 1).IsStandable && !g.Get(end.X + 1, end.Y + 1).IsStandable) return null;
        return (part, end);
    }

    /// <summary>X of the known liquid tile nearest the body (columns ±<see cref="SidestepMax"/>+2, rows from the feet
    /// to <paramref name="lookRows"/>+2 below).</summary>
    private static int? NearestLiquidX(ITileGrid g, TilePoint here, int lookRows)
    {
        int? best = null;
        int bestD = int.MaxValue;
        for (int y = here.Y - 2; y <= here.Y + lookRows + 2; y++)
            for (int x = here.X - SidestepMax - 2; x <= here.X + SidestepMax + 3; x++)
                if (g.Get(x, y).Kind is TileKind.Water or TileKind.Honey or TileKind.Lava)
                {
                    int d = Math.Abs(2 * x - (2 * here.X + 1)) + 2 * Math.Abs(y - here.Y);
                    if (d < bestD) { bestD = d; best = x; }
                }
        return best;
    }

    /// <summary>"no shaft column within N tiles works: …": the own column's problem and the nearest dry column
    /// rejected for something else (or that all had liquid).</summary>
    public static string Explain(IReadOnlyList<ShaftRejection> rejected, int reach, SealSpec? seal = null)
    {
        var s = $"no shaft column within {reach} tiles works";
        if (rejected.Count == 0) return s;
        var first = rejected[0];
        s += $" (here {first.Stand}: {first.Why})";
        var dry = rejected.Skip(1).FirstOrDefault(r => !r.Liquid);
        if (dry != null) s += $"; nearest liquid-free column {dry.Stand}: {dry.Why}";
        else s += "; every other reachable column has liquid in or next to its shaft";
        if (rejected.Any(r => r.Liquid))
            s += seal is { Blocks: > 0 } sp
                ? $" (walling water off with blocks ({sp.Blocks} in hand) didn't make any of them safe: water in a shaft's own columns stays, a block only hides it)"
                : " (no blocks to wall water off with: carry Dirt/Stone/Mud blocks)";
        return s;
    }

    /// <summary>
    /// Stands a walk from <paramref name="here"/> reaches column by column in direction <paramref name="sign"/>, at most
    /// <paramref name="reach"/>: [0] is the stand one column over. Each next stand is the standable cell in that column
    /// within <see cref="StepUp"/> rows up / <see cref="StepDown"/> down of the last one (nearest row first), with no
    /// Unknown in its body or support row. The chain ends at the first column without one.
    /// </summary>
    public static List<TilePoint> WalkChain(ITileGrid g, TilePoint here, int sign, int reach)
    {
        var chain = new List<TilePoint>();
        var cur = here;
        for (int i = 1; i <= reach; i++)
        {
            int x = here.X + sign * i;
            TilePoint? next = null;
            for (int k = 0; k <= Math.Max(StepUp, StepDown) && next == null; k++)
                foreach (int dy in k == 0 ? new[] { 0 } : new[] { -k, k })
                {
                    if (dy < -StepUp || dy > StepDown) continue;
                    var c = new TilePoint(x, cur.Y + dy);
                    if (Pathfinder.CanStand(g, c) && !ExploreTargets.HasUnknown(g, c) && HeadRoom(g, cur, c)) { next = c; break; }
                }
            if (next == null) break;
            chain.Add(next.Value);
            cur = next.Value;
        }
        return chain;
    }

    /// <summary>Stepping up from <paramref name="a"/> to <paramref name="b"/>: the column(s) above a's body stay clear
    /// up to b's head (the jump's rise), so a wall isn't "walked" through.</summary>
    private static bool HeadRoom(ITileGrid g, TilePoint a, TilePoint b)
    {
        for (int y = b.Y - 2; y < a.Y - 2; y++)
            for (int x = a.X; x <= a.X + 1; x++)
                if (g.Get(x, y).BlocksBody) return false;
        return true;
    }

    /// <summary>Liquid (or lava) in one of the 8 tiles around <paramref name="t"/>.</summary>
    public static TilePoint? LiquidBeside(ITileGrid g, TilePoint t)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if ((dx != 0 || dy != 0) && g.Get(t.X + dx, t.Y + dy).Kind is TileKind.Water or TileKind.Honey or TileKind.Lava)
                    return new TilePoint(t.X + dx, t.Y + dy);
        return null;
    }

    /// <summary>Liquid (or lava) in the body at <paramref name="s"/> or the column on either side of it: digging
    /// under the stand would let it run in.</summary>
    public static TilePoint? WetStand(ITileGrid g, TilePoint s)
    {
        for (int y = s.Y - 2; y <= s.Y; y++)
            for (int x = s.X - 1; x <= s.X + 2; x++)
                if (g.Get(x, y).Kind is TileKind.Water or TileKind.Honey or TileKind.Lava) return new TilePoint(x, y);
        return null;
    }

    /// <summary>False when <paramref name="s"/> is here or a flat step of at most 2 columns on the same row (lining the
    /// hitbox up reaches it); true otherwise.</summary>
    private static bool NeedsWalk(ITileGrid g, TilePoint here, TilePoint s)
    {
        if (s == here) return false;
        if (s.Y != here.Y || Math.Abs(s.X - here.X) > 2) return true;
        int step = Math.Sign(s.X - here.X);
        for (int x = here.X + step; x != s.X + step; x += step)
            if (!Pathfinder.CanStand(g, new TilePoint(x, here.Y))) return true;
        return false;
    }
}
