using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Combat;

/// <summary>
/// The columns a boss fight may use: the player's 2-wide body stays within <see cref="X1"/>..<see cref="X2"/>
/// (inclusive tile columns). Steps that would leave it are refused, with a column of slack for momentum; from
/// outside, steps back toward it are always allowed.
/// </summary>
public readonly record struct ArenaBounds(int X1, int X2)
{
    public const int MinWidth = 6;

    public int Width => X2 - X1 + 1;

    /// <summary>Is a body standing at feet-left column <paramref name="standX"/> inside?</summary>
    public bool Contains(int standX) => standX >= X1 && standX + 1 <= X2;

    /// <summary>May the body at <paramref name="standX"/> move one step in <paramref name="dir"/> (-1/+1)? Keeps one
    /// column of slack (a running player slides about a tile after letting go).</summary>
    public bool Allows(int standX, int dir)
    {
        if (dir == 0) return true;
        if (standX < X1) return dir > 0;
        if (standX + 1 > X2) return dir < 0;
        return dir < 0 ? standX - 2 >= X1 : standX + 3 <= X2;
    }

    public static ArenaBounds Of(int a, int b) => new(Math.Min(a, b), Math.Max(a, b));
}

/// <summary>The default arena: the walkable span around the player.</summary>
public static class ArenaScan
{
    public const int MaxSpan = 50;

    /// <summary>
    /// Walk left and right from <paramref name="stand"/> (feet-left tile) up to <paramref name="maxSpan"/> columns
    /// while each column is walkable from the last: a floor within <see cref="StepSafety.MaxDrop"/> below (no lava,
    /// liquid, hazard or unknown first), or a one-tile step up, with room for the 3-tall body. Platform rows and
    /// ground count alike.
    /// </summary>
    public static ArenaBounds Default(ITileGrid g, TilePoint stand, int maxSpan = MaxSpan)
    {
        int left = stand.X, right = stand.X + 1;
        int row = stand.Y;
        for (int x = stand.X - 1; x >= stand.X - maxSpan; x--)
        {
            if (!Next(g, x, ref row)) break;
            left = x;
        }
        row = stand.Y;
        for (int x = stand.X + 2; x <= stand.X + 1 + maxSpan; x++)
        {
            if (!Next(g, x, ref row)) break;
            right = x;
        }
        return new ArenaBounds(left, right);
    }

    /// <summary>Can the walker continue into column <paramref name="x"/> from standing row <paramref name="row"/>?
    /// Updates the row (step up one, or drop up to MaxDrop).</summary>
    private static bool Next(ITileGrid g, int x, ref int row)
    {
        if (BodyClear(g, x, row) && StepSafety.ColumnSafe(g, x, row))
        {
            int y = row + 1;
            while (g.Get(x, y).Kind == TileKind.Air) y++;
            row = y - 1;
            return true;
        }
        if (g.Get(x, row).IsStandable && BodyClear(g, x, row - 1) && StepSafety.ColumnSafe(g, x, row - 1))
        {
            row--;
            return true;
        }
        return false;
    }

    private static bool BodyClear(ITileGrid g, int x, int row)
    {
        for (int y = row - 2; y <= row; y++)
            if (g.Get(x, y).Kind is TileKind.Solid or TileKind.Unknown or TileKind.Lava or TileKind.Hazard) return false;
        return true;
    }
}

/// <summary>Dropping through the platform underfoot (hold Down): where would the player land?</summary>
public static class DropThrough
{
    public const int MaxDepth = 15;

    /// <summary>
    /// The top edge (tiles) of the floor the player would land on after dropping through the platform it stands on,
    /// or +∞ when it can't or shouldn't: not on the ground, a solid block underfoot (vanilla only drops through
    /// platforms), or nothing safe within <see cref="MaxDepth"/> tiles (lava, liquid, hazard or unknown first; deeper
    /// falls risk fall damage).
    /// </summary>
    public static float FloorBelow(ITileGrid g, in PlayerKinematics me, int maxDepth = MaxDepth)
    {
        if (!me.OnGround) return float.PositiveInfinity;
        int x0 = (int)MathF.Floor(me.X), x1 = (int)MathF.Floor(me.X + PlayerPhysics.HitboxWidth - 0.001f);
        int floor = (int)MathF.Floor(me.Y) + 1;
        bool platform = false;
        for (int x = x0; x <= x1; x++)
        {
            var k = g.Get(x, floor).Kind;
            if (k == TileKind.Solid) return float.PositiveInfinity;
            if (k == TileKind.Platform) platform = true;
        }
        if (!platform) return float.PositiveInfinity;
        for (int y = floor + 1; y <= floor + maxDepth; y++)
            for (int x = x0; x <= x1; x++)
            {
                var k = g.Get(x, y).Kind;
                if (k == TileKind.Air) continue;
                if (k is TileKind.Solid or TileKind.Platform) return y;
                return float.PositiveInfinity;
            }
        return float.PositiveInfinity;
    }
}

/// <summary>A gap in the floor a fight stands on: columns <see cref="X1"/>..<see cref="X2"/> with nothing to stand on
/// at the floor's level, the floor going on beyond it.</summary>
public readonly record struct FloorHole(int X1, int X2)
{
    public int Width => X2 - X1 + 1;
}

/// <summary>What <see cref="ArenaFloor.Scan"/> found: the holes and the floor's reach (columns) left and right of the stand.</summary>
public readonly record struct FloorScan(List<FloorHole> Holes, int Left, int Right);

/// <summary>
/// The floor of a boss arena around the player: where it has holes, the hole-free stretch the fight keeps to, and
/// whether a spot below is as good a place to fight as the floor. Instance 0 lost a Queen Bee fight on a platform floor
/// with holes at x6036-38 and x6046-52: a dodge took it through one into the nook / lake below, where it died (in the
/// engine, `hold` on such a floor spent ~12% of the fight below it). <see cref="StepSafety"/> alone doesn't see a hole:
/// a 2-3 tile drop onto solid ground is a "safe step", and a dodge jump isn't checked against the floor at all.
/// </summary>
public static class ArenaFloor
{
    /// <summary>A 1-wide gap is walked over by the 2-wide body; wider than <see cref="MaxHoleWidth"/> it is the floor's end.</summary>
    public const int MinHoleWidth = 2, MaxHoleWidth = 12;
    /// <summary>Columns scanned each way without an arena.</summary>
    public const int ScanSpan = 40;
    /// <summary>A landing spot counts as open with this many walkable columns around it (and head room for a jump).</summary>
    public const int OpenWidth = 12;
    /// <summary>How far below a gap the floor it drops onto is looked for.</summary>
    public const int LandingDepth = 15;

    private enum Col { Floor, Gap, Stop }

    /// <summary>Column <paramref name="x"/> for a walker whose feet are on <paramref name="row"/>: the floor goes on
    /// (same row, one step up or down: <paramref name="next"/>), a gap (nothing to stand on within a step), or a stop
    /// (a wall, a hazard, the unknown).</summary>
    private static Col Probe(ITileGrid g, int x, int row, out int next)
    {
        next = row;
        // The body rows and the floor tile must be known. Below the floor's level the unknown (the dark under a platform
        // floor, never lit) counts as nothing to stand on: a hole over the dark is still a hole.
        for (int y = row - 2; y <= row + 1; y++)
            if (g.Get(x, y).Kind == TileKind.Unknown) return Col.Stop;
        bool wall = false;
        for (int y = row - 2; y <= row; y++)
        {
            var k = g.Get(x, y).Kind;
            if (k is TileKind.Lava or TileKind.Hazard) return Col.Stop;
            if (k == TileKind.Solid) wall = true;
        }
        if (wall)
        {
            // One tile up is a step, not a wall.
            if (!g.Get(x, row).IsSolid) return Col.Stop;
            for (int y = row - 3; y <= row - 1; y++)
                if (g.Get(x, y).Kind is not (TileKind.Air or TileKind.Platform)) return Col.Stop;
            next = row - 1;
            return Col.Floor;
        }
        if (g.Get(x, row + 1).IsStandable) return Col.Floor;
        if (g.Get(x, row + 1).Kind == TileKind.Air && g.Get(x, row + 2).IsStandable)
        {
            next = row + 1;
            return Col.Floor;
        }
        return Col.Gap;
    }

    /// <summary>
    /// The holes in the floor left and right of <paramref name="stand"/> (feet-left tile of a body standing on the
    /// floor), nearest first on each side: runs of <see cref="MinHoleWidth"/>..<see cref="MaxHoleWidth"/> columns with
    /// nothing to stand on within one step of the floor's level (air, water, a pit), beyond which the floor goes on.
    /// Scans to the <paramref name="arena"/>'s ends (else <paramref name="span"/> columns each way) and stops at a wall,
    /// a hazard, the unknown, or a gap too wide to be a hole (the floor's end).
    /// </summary>
    public static List<FloorHole> Holes(ITileGrid g, TilePoint stand, ArenaBounds? arena = null, int span = ScanSpan) =>
        Scan(g, stand, arena, span).Holes;

    /// <summary><see cref="Holes"/> plus how far the floor was followed each way (the last floor column: the arena's
    /// end, a wall, the floor's end or the unknown).</summary>
    public static FloorScan Scan(ITileGrid g, TilePoint stand, ArenaBounds? arena = null, int span = ScanSpan)
    {
        var holes = new List<FloorHole>();
        int left = stand.X, right = stand.X + 1;
        for (int dir = -1; dir <= 1; dir += 2)
        {
            int row = stand.Y, x = dir < 0 ? stand.X - 1 : stand.X + 2;
            int end = dir < 0 ? Math.Max(arena?.X1 ?? int.MinValue, stand.X - span) : Math.Min(arena?.X2 ?? int.MaxValue, stand.X + 1 + span);
            bool In(int c) => dir < 0 ? c >= end : c <= end;
            while (In(x))
            {
                var st = Probe(g, x, row, out int next);
                if (st == Col.Stop) break;
                if (st == Col.Floor)
                {
                    row = next;
                    if (dir < 0) left = x;
                    else right = x;
                    x += dir;
                    continue;
                }
                int start = x, width = 0;
                bool resumed = false;
                while (In(x) && width <= MaxHoleWidth)
                {
                    st = Probe(g, x, row, out _);
                    if (st == Col.Gap)
                    {
                        width++;
                        x += dir;
                        continue;
                    }
                    resumed = st == Col.Floor;
                    break;
                }
                if (!resumed) break; // the floor's end (a cliff, a wall across a pit), not a hole in it
                var hole = dir < 0 ? new FloorHole(x + 1, start) : new FloorHole(start, x - 1);
                // A gap over a floor as open as this one (a platform row with a break over a wide room) is a way down,
                // not a hole: only a pit, a nook, water or the dark below makes it one.
                if (width >= MinHoleWidth && !OpenBelow(g, hole, row)) holes.Add(hole);
            }
        }
        return new FloorScan(holes, left, right);
    }

    /// <summary>A stretch narrower than this between holes is no place to hold a boss fight: every knockback ends in
    /// a hole (engine, 7 columns between two holes over a lake: a quarter of the fight spent in the water).</summary>
    public const int MinFightWidth = 16;
    /// <summary>The new stand is this many columns in from the hole beside the stretch (or its middle if narrower).</summary>
    public const int StandInset = 8;

    /// <summary>The hole-free stretches of the scanned floor, left to right (columns, inclusive).</summary>
    public static List<ArenaBounds> Stretches(FloorScan scan)
    {
        var list = new List<ArenaBounds>();
        int from = scan.Left;
        foreach (var h in scan.Holes.OrderBy(h => h.X1))
        {
            if (h.X1 - 1 >= from) list.Add(new ArenaBounds(from, h.X1 - 1));
            from = h.X2 + 1;
        }
        if (scan.Right >= from) list.Add(new ArenaBounds(from, scan.Right));
        return list;
    }

    /// <summary>
    /// Standing on a stretch narrower than <see cref="MinFightWidth"/> between holes: the column (feet-left) to stand at
    /// instead, on the widest stretch of the scanned floor (nearest on ties), <see cref="StandInset"/> columns in from
    /// the hole on the player's side. null when the stretch is wide enough or no other is wider and at least
    /// <see cref="MinFightWidth"/>.
    /// </summary>
    public static int? BetterStand(FloorScan scan, TilePoint stand)
    {
        if (scan.Holes.Count == 0) return null;
        var all = Stretches(scan);
        ArenaBounds? here = null;
        foreach (var st in all)
            if (stand.X >= st.X1 - 1 && stand.X + 1 <= st.X2 + 1) here = st;
        if (here is { } h && h.Width >= MinFightWidth) return null;
        ArenaBounds? best = null;
        int bestGap = int.MaxValue;
        foreach (var st in all)
        {
            if (st.Width < MinFightWidth || (here is { } cur && st.Width <= cur.Width)) continue;
            int gap = st.X2 < stand.X ? stand.X - st.X2 : st.X1 > stand.X + 1 ? st.X1 - stand.X - 1 : 0;
            if (best is not { } b || st.Width > b.Width || (st.Width == b.Width && gap < bestGap))
            {
                best = st;
                bestGap = gap;
            }
        }
        if (best is not { } to) return null;
        int inset = Math.Min(StandInset, to.Width / 2 - 1);
        return to.X2 < stand.X ? to.X2 - inset - 1 : to.X1 + inset;
    }

    /// <summary>Does the gap drop onto an <see cref="OpenSpot"/>: under its middle the first thing below the floor's
    /// level (within <see cref="LandingDepth"/>) is a floor with head room and width? Water, lava, a hazard, the unknown
    /// or nothing at all: no.</summary>
    private static bool OpenBelow(ITileGrid g, FloorHole hole, int row)
    {
        int x = hole.Width >= 2 ? hole.X1 + (hole.Width - 2) / 2 : hole.X1;
        for (int y = row + 1; y <= row + LandingDepth; y++)
        {
            var a = g.Get(x, y).Kind;
            var b = g.Get(x + 1, y).Kind;
            if (a == TileKind.Air && b == TileKind.Air) continue;
            bool floor = a is TileKind.Solid or TileKind.Platform or TileKind.Air && b is TileKind.Solid or TileKind.Platform or TileKind.Air;
            return floor && OpenSpot(g, x, y - 1);
        }
        return false;
    }

    /// <summary>The <paramref name="arena"/> cut down to the hole-free stretch around <paramref name="stand"/>: its ends
    /// move in to the nearest hole on each side, so every rule that keeps the fight inside the arena (steps, the
    /// kite's turns, braking before an end, dodges in the air) also keeps it off the holes.</summary>
    public static ArenaBounds Clip(ArenaBounds arena, TilePoint stand, IReadOnlyList<FloorHole> holes)
    {
        int x1 = arena.X1, x2 = arena.X2;
        foreach (var h in holes)
        {
            if (h.X2 < stand.X) x1 = Math.Max(x1, h.X2 + 1);
            else if (h.X1 > stand.X + 1) x2 = Math.Min(x2, h.X1 - 1);
        }
        return new ArenaBounds(x1, Math.Max(x1, x2));
    }

    /// <summary>The <paramref name="arena"/> cut at the nearest wall on each side of <paramref name="stand"/> along the
    /// floor (a column with a solid tile in body height that is no one-tile step, e.g. a pillar built on a platform row
    /// to hang a Heart Lantern from): a run into one stops dead, so the kite turns before it like at an end (instance 0:
    /// three Cultist deaths stuck at such a pillar inside the arena). A wall with more arena beyond it than the stretch
    /// the player is on is not cut (the fight goes over to the wider side). Gaps are crossed; a hazard, lava or the unknown
    /// ends the look without a cut. Unchanged when the stand is outside the arena.</summary>
    public static ArenaBounds WallClip(ITileGrid g, TilePoint stand, ArenaBounds arena)
    {
        if (!arena.Contains(stand.X)) return arena;
        int x1 = arena.X1, x2 = arena.X2;
        for (int dir = -1; dir <= 1; dir += 2)
        {
            int row = stand.Y;
            for (int x = dir < 0 ? stand.X - 1 : stand.X + 2; dir < 0 ? x >= arena.X1 : x <= arena.X2; x += dir)
            {
                var st = Probe(g, x, row, out int next);
                if (st == Col.Floor) row = next;
                if (st != Col.Stop) continue;
                bool wall = false;
                for (int y = row - 2; y <= row; y++) wall |= g.Get(x, y).Kind == TileKind.Solid;
                for (int y = row - 2; y <= row + 1; y++) wall &= g.Get(x, y).Kind is not (TileKind.Unknown or TileKind.Lava or TileKind.Hazard);
                if (wall && dir < 0) x1 = x + 1;
                else if (wall) x2 = x - 1;
                break;
            }
        }
        // On the narrow side of a wall: no cut there, so the fight crosses over to the wider side (engine 745: kept on
        // the 18 columns west of the pillar, 4 of 10 runs died by it).
        int width = x2 - x1 + 1;
        return new ArenaBounds(x1 - arena.X1 > width ? arena.X1 : x1, arena.X2 - x2 > width ? arena.X2 : x2);
    }

    /// <summary>
    /// Is the spot where a body lands with its feet on <paramref name="feetRow"/> at columns <paramref name="x"/>..x+1 as
    /// open a place to fight as an arena floor: <see cref="BossFacts.ChargeDodgeHeadroom"/> rows free of solid tiles above
    /// the head and at least <see cref="OpenWidth"/> walkable columns around it (<see cref="ArenaScan"/>)? A pit, a nook
    /// or a shelf under a ceiling is not: a boss fight never drops through a platform onto one.
    /// </summary>
    public static bool OpenSpot(ITileGrid g, int x, int feetRow)
    {
        for (int y = feetRow - 3; y >= feetRow - 2 - BossFacts.ChargeDodgeHeadroom; y--)
            for (int c = x; c <= x + 1; c++)
                if (g.Get(c, y).Kind is TileKind.Solid or TileKind.Unknown) return false;
        return ArenaScan.Default(g, new TilePoint(x, feetRow), OpenWidth).Width >= OpenWidth;
    }

    /// <summary><see cref="DropThrough.FloorBelow"/> for a boss fight: only onto an <see cref="OpenSpot"/>
    /// (+∞ otherwise: no dropping into a nook under the floor).</summary>
    public static float DropFloor(ITileGrid g, in PlayerKinematics me)
    {
        float floor = DropThrough.FloorBelow(g, me);
        if (!float.IsFinite(floor)) return floor;
        return OpenSpot(g, (int)MathF.Floor(me.X), (int)floor - 1) ? floor : float.PositiveInfinity;
    }

    /// <summary>The start-of-fight warning for holes in the floor, or null when there are none.</summary>
    /// <param name="fight">The hole-free stretch the fight keeps to (<see cref="Clip"/>).</param>
    public static string? Warning(IReadOnlyList<FloorHole> holes, ArenaBounds fight)
    {
        if (holes.Count == 0) return null;
        var spans = holes.OrderBy(h => h.X1).Select(h => $"x{h.X1}-{h.X2}");
        return $"HOLES in the arena floor at {string.Join(", ", spans)}: a dodge through one ends in the pit / water below. "
               + $"Fighting on x{fight.X1}-{fight.X2} only ({fight.Width} columns"
               + (fight.Width < 20 ? ", little room to dodge" : "") + "): cancel and fill them (build_platforms over each) or move to an unbroken floor";
    }
}

/// <summary>Is an enemy dashing at the player: fast, and headed (within ~37°) at the player's centre?</summary>
public static class DashDetector
{
    /// <summary>Tiles/tick (4.8 px/tick): faster than any walker, slower than a boss charge.</summary>
    public const float MinSpeed = 0.3f;
    public const float MinCos = 0.8f;

    public static bool IsDash(in PlayerKinematics me, in EnemyMotion e)
    {
        float speed = MathF.Sqrt(e.VX * e.VX + e.VY * e.VY);
        if (speed < MinSpeed) return false;
        float px = me.X + PlayerPhysics.HitboxWidth / 2f, py = me.Y + 1f - PlayerPhysics.HitboxHeightPx / 32f;
        float dx = px - e.CX, dy = py - e.CY, d = MathF.Sqrt(dx * dx + dy * dy);
        if (d < 0.01f) return true;
        return (dx * e.VX + dy * e.VY) / (d * speed) >= MinCos;
    }
}

/// <summary>
/// Kiting along an arena: keep running one way (initially away from the boss), turn around near either end
/// (<see cref="EdgeMargin"/> columns before it) or where the next step is unsafe. A moving player is much harder to
/// dash into than a standing one; the shots keep flying meanwhile.
/// </summary>
public sealed class Kiter
{
    public const int EdgeMargin = 4;

    private int _dir;

    public int Dir => _dir;

    public void Reset() => _dir = 0;

    /// <summary>Run this way from now on (0 keeps the current one); <see cref="Plan"/> still turns at a blocked side.</summary>
    public void Steer(int dir)
    {
        if (dir != 0) _dir = dir;
    }

    /// <param name="standX">Feet-left column.</param>
    /// <param name="bossDx">Boss centre minus player centre, tiles.</param>
    /// <param name="canLeft">A step left is allowed (safe and inside the arena); likewise <paramref name="canRight"/>.</param>
    /// <param name="margin">Turn this many columns before an end (default <see cref="EdgeMargin"/>; flying fast needs
    /// more: <see cref="TurnMargin"/>).</param>
    public int Plan(int standX, ArenaBounds? arena, float bossDx, bool canLeft, bool canRight, int margin = EdgeMargin)
    {
        if (arena is { } a && !a.Contains(standX)) return _dir = standX < a.X1 ? 1 : -1; // head back in
        if (_dir == 0) _dir = bossDx > 0 ? -1 : 1;
        if (Blocked(_dir, standX, arena, canLeft, canRight, margin))
        {
            if (Blocked(-_dir, standX, arena, canLeft, canRight, margin))
                return (_dir < 0 ? canLeft : canRight) ? _dir : (_dir < 0 ? canRight : canLeft) ? -_dir : 0;
            _dir = -_dir;
        }
        return _dir;
    }

    private static bool Blocked(int dir, int standX, ArenaBounds? arena, bool canLeft, bool canRight, int margin)
    {
        if (!(dir < 0 ? canLeft : canRight)) return true;
        if (arena is not { } a) return false;
        return dir < 0 ? standX - margin < a.X1 : standX + 1 + margin > a.X2;
    }

    /// <summary>Columns before an arena end to turn at speed <paramref name="vx"/> (tiles/tick): the braking distance
    /// (opposite key, 0.28 px/tick²) plus <paramref name="extra"/>, at least <see cref="EdgeMargin"/>.</summary>
    public static int TurnMargin(float vx, float extra)
    {
        float v = MathF.Abs(vx) * 16f;
        return Math.Max(EdgeMargin, (int)MathF.Ceiling(v * v / (2f * 0.28f) / 16f + extra));
    }
}

/// <summary>A non-boss hostile near the player, for <see cref="MinionFocus"/>: the vector (tiles) from the player's
/// centre to the nearest point of its hitbox, and its velocity (tiles/tick).</summary>
public readonly record struct Contender(int Id, float Dx, float Dy, float VX, float VY)
{
    public float Dist => MathF.Sqrt(Dx * Dx + Dy * Dy);

    /// <summary>Speed toward the player (tiles/tick; negative = moving away).</summary>
    public float Closing => Dist < 0.01f ? 0f : -(Dx * VX + Dy * VY) / Dist;
}

/// <summary>
/// During a boss fight, which minion (if any) to shoot before going back to the boss: a hostile within
/// <see cref="Range"/> that is about to reach the player (within <see cref="CloseTiles"/>, or closing in), the one
/// that would arrive first. Once picked it stays the focus until it dies or gets beyond <see cref="KeepRange"/>.
/// <see cref="AdjacentOnly"/> (kill_minions off, the default): the boss comes first; only a minion right next to the
/// player (within <see cref="AdjacentTiles"/>) is shot, and only while it stays that close.
/// </summary>
public sealed class MinionFocus
{
    public const float Range = 12f, KeepRange = 16f, CloseTiles = 5f, MinClosing = 0.05f, AdjacentTiles = 3f;

    private int? _id;

    public MinionFocus(bool adjacentOnly = false) => AdjacentOnly = adjacentOnly;

    public bool AdjacentOnly { get; }

    public int? Current => _id;

    public void Reset() => _id = null;

    public int? Tick(IEnumerable<Contender> minions)
    {
        var list = minions as IReadOnlyCollection<Contender> ?? minions.ToList();
        float range = AdjacentOnly ? AdjacentTiles : Range, keep = AdjacentOnly ? AdjacentTiles : KeepRange;
        if (_id is { } cur)
        {
            foreach (var m in list)
                if (m.Id == cur && m.Dist <= keep) return cur;
            _id = null;
        }
        float bestEta = float.MaxValue;
        foreach (var m in list)
        {
            float d = m.Dist;
            if (d > range) continue;
            float closing = m.Closing;
            if (d > CloseTiles && closing < MinClosing) continue;
            float eta = d / MathF.Max(closing, MinClosing);
            if (eta < bestEta || (eta == bestEta && m.Id < _id))
            {
                bestEta = eta;
                _id = m.Id;
            }
        }
        return _id;
    }
}

/// <summary>Inputs for one <see cref="BossMovement"/> tick. <see cref="Boss"/> is the boss's hitbox and motion (even
/// off-screen: its position is public, like the vanilla boss bar); <see cref="CanSeeBoss"/> gates firing.
/// <see cref="Strategy"/> (already <see cref="Strategies.Effective"/> for the weapon), <see cref="KeepTiles"/> and
/// <see cref="BackOff"/> (hit_and_run's rhythm) shape the plan (<see cref="Strategies.BossPlan"/>).
/// <see cref="Spinning"/>: null for most bosses; for a hover-and-spin boss (Skeletron) whether it spins now
/// (<see cref="SpinDetector"/>), which switches on <see cref="SpinnerDodge"/>; <see cref="SpinGap"/> its distance.
/// <see cref="Wall"/>: the boss is the Wall of Flesh (<see cref="WallRunner"/>: keep <see cref="KeepTiles"/> ahead of
/// it, never step toward it). <see cref="Flight"/>: the flight left (wings / rocket boots, with
/// <see cref="PlayerPhysics.Flight"/>): evasion then dodges with flight maneuvers, and fly_kite flies.
/// <see cref="Dashers"/>: bosses that dash at the player (the Twins): fly_kite anticipates their dashes
/// (<see cref="DashThreat"/>). <see cref="Punchers"/>: what flies straight at the player from afar (Golem's fists
/// winding up, punching or flying home, and its head's shots): a jumper boss's plan runs from them
/// (<see cref="FistDodge"/>); with flight they are anticipated like dashes (<see cref="DashThreat.PunchSpeed"/>).
/// <see cref="SightLeft"/> / <see cref="SightRight"/>: how far the screen reaches left / right of the player's centre
/// (tiles): the Wall of Flesh run keeps the wall inside it (<see cref="WallRunner.Plan"/>). <see cref="KeepMoving"/>: a
/// part can shoot straight at the player any moment (Golem's head): never stand still (<see cref="FistDodge"/>).
/// <see cref="RunOn"/>: the Cultist: its Lightning Orb bolts fly at where the player is at ~1.5-2 tiles/tick (often from
/// above the screen), too fast to dodge from a standstill or a turn, so the plan runs laps across the arena and a
/// stop becomes a run on (<see cref="RunOnDir"/>).</summary>
public readonly record struct BossMoveInputs(
    PlayerKinematics Me, ITileGrid Grid, ArenaBounds? Arena, EnemyMotion Boss, IReadOnlyList<EnemyMotion>? Others,
    WeaponStyle Style, float ReachTiles, bool CanSeeBoss, bool LineOfSight,
    AttackStrategy Strategy = AttackStrategy.Auto, float KeepTiles = Strategies.DefaultKeepTiles, bool BackOff = false,
    bool? Spinning = null, float SpinGap = SpinnerDodge.DefaultSpinGap, bool Wall = false, FlightNow? Flight = null,
    IReadOnlyList<EnemyMotion>? Dashers = null, IReadOnlyList<EnemyMotion>? Punchers = null, MoveGoal? Goal = null,
    float? SightLeft = null, float? SightRight = null, bool KeepMoving = false, bool RunOn = false);

/// <summary>A place the plan heads for instead of kiting (tiles, the player's centre): within <see cref="Within"/>
/// tiles of (<see cref="X"/>, <see cref="Y"/>) vertically and 2 horizontally, flying up with wings when it is above
/// (the Lunatic Cultist's ritual, a boss gone out of sight above). Evasion still overrides it.</summary>
public readonly record struct MoveGoal(float X, float Y, float Within);

/// <param name="Drop">Hold Down this tick to drop through the platform underfoot.</param>
/// <param name="Fire">Worth shooting/swinging at the boss now.</param>
/// <param name="DistTiles">Player centre to the nearest point of the boss's hitbox.</param>
/// <param name="Cornered">Little arena left behind the player with the boss close (<see cref="BossMovement.Cornered"/>,
/// for every boss).</param>
/// <param name="Crossing">Running under a jumping boss to its other side.</param>
/// <param name="CutJump">Let go of the jump key now even while rising (the jumper dodge planned without the extra
/// height: going up into a hopping boss is the worst place to be).</param>
/// <param name="Flying">Flight semantics for the jump key (<see cref="Maneuver"/>): <see cref="Jump"/> = hold it now
/// (on the ground: jump), <see cref="Hover"/> = hold it only while falling; neither = let go. Otherwise
/// <see cref="Jump"/> is a jump wish (<see cref="JumpPulse"/>).</param>
public readonly record struct BossMoveDecision(int Dir, bool Jump, bool Drop, bool Evading, bool DodgeStarted, bool Fire,
    float DistTiles, bool Cornered = false, bool Crossing = false, bool CutJump = false, bool Flying = false, bool Hover = false);

/// <summary>
/// How attack moves against a boss (and the boss sim drives the same code): never pathfinding, never leaving the
/// arena, never stepping into an unsafe column.
/// <list type="bullet">
/// <item>Ranged: kite (<see cref="Kiter"/>) across the arena and shoot whenever the boss is visible, in line of sight
/// and within <see cref="FireTiles"/>.</item>
/// <item>Melee: step toward the boss horizontally, swing in reach; <see cref="Evasion"/> makes it hit-and-run.</item>
/// <item>Both: on solid ground under a platform row (3-5 tiles up) with no dash coming, jump up onto it: from a
/// platform, dropping through is one more way out.</item>
/// <item>Both: <see cref="Evasion"/> against the boss and nearby minions overrides the plan when contact is coming:
/// sideways, a jump, or dropping through the platform underfoot to the row below.</item>
/// <item>Near an arena edge, brake (<see cref="BrakeFor"/>) rather than slide past it.</item>
/// <item>A boss that hops under gravity (<see cref="JumperDodge"/>, e.g. King Slime): while it is in the air coming down
/// on the player's floor, the jumper plan (landing-aware, often running under it to the other side) replaces evasion
/// against it; on the ground (ranged) it replaces the kite with a stance from which the next jump (its learnt rhythm)
/// can be dodged, and evasion only watches the minions (never stepping into the boss, never jumping for a minion).
/// No climbing onto platform rows then (it jumps higher than they are).</item>
/// </list>
/// </summary>
public sealed class BossMovement
{
    public const float FireTiles = 25f;

    /// <summary>How far a ranged weapon fires at a boss: <see cref="FireTiles"/>, or farther with a kite band beyond it
    /// (kite / fly_kite keep_distance 28 used to stop shooting altogether past 25 tiles).</summary>
    public static float BossFireTiles(AttackStrategy s, float keep) =>
        s is AttackStrategy.Kite or AttackStrategy.FlyKite ? Math.Max(FireTiles, Strategies.FireRange(s, keep)) : FireTiles;

    private readonly Evasion _evasion;
    private readonly PlayerPhysics _phys;
    private readonly FlyKite _fly = new();
    private readonly Breakout _breakout = new();
    private readonly Kiter _kiter = new();
    private readonly JumperDodge _jumper;
    private readonly SpinnerDodge _spinner = new();
    private readonly WallRunner _wall = new();
    private readonly bool _jumperAware;
    private bool _jumperDodging;

    /// <param name="jumperAware">Use <see cref="JumperDodge"/> against gravity-bound bosses (off only for comparisons).</param>
    public BossMovement(PlayerPhysics? phys = null, bool jumperAware = true)
    {
        _phys = phys ?? PlayerPhysics.Vanilla;
        _evasion = new Evasion(phys);
        _jumper = new JumperDodge(phys);
        _jumperAware = jumperAware;
    }

    public bool Evading => _evasion.Evading || _jumperDodging;

    /// <summary>The player is Distorted: the dodge forecasts float (<see cref="Evasion.Distorted"/>).</summary>
    public bool Distorted { set => _evasion.Distorted = value; }

    public void Reset()
    {
        _evasion.Reset();
        _kiter.Reset();
        _jumper.Reset();
        _spinner.Reset();
        _wall.Reset();
        _fly.Reset();
        _breakout.Reset();
        _groundTicks = 0;
        _jumperDodging = false;
        _groundY = float.NaN;
        _recovering = false;
    }

    /// <summary>fly_kite: ticks on the ground in a row (taking off).</summary>
    public int GroundTicks => _groundTicks;
    private int _groundTicks;

    /// <summary>fly_kite on the ground longer than this is stuck taking off (seen in instance 0: 300 s of it).</summary>
    public const int TakeoffStuckTicks = 180, TakeoffRetryTicks = 180, TakeoffTryTicks = 30;

    /// <summary>fly_kite failed to take off for <see cref="TakeoffStuckTicks"/>: it kites on the ground (the plain kite
    /// with its hops), trying the takeoff again for <see cref="TakeoffTryTicks"/> every <see cref="TakeoffRetryTicks"/>.</summary>
    public bool TakeoffStuck => _groundTicks > TakeoffStuckTicks && (_groundTicks - TakeoffStuckTicks) % TakeoffRetryTicks >= TakeoffTryTicks;

    /// <summary>fly_kite's height plan (for progress).</summary>
    public FlyKite Fly => _fly;

    /// <summary>The Wall of Flesh plan (<see cref="WallRunner"/>), for progress and results.</summary>
    public WallRunner Wall => _wall;

    public BossMoveDecision Tick(in BossMoveInputs i)
    {
        var me = i.Me;
        var stand = NavMath.StandingTile(me);
        bool leftOk = i.Arena?.Allows(stand.X, -1) ?? true, rightOk = i.Arena?.Allows(stand.X, 1) ?? true;
        bool safeL = StepSafety.IsSafe(i.Grid, stand, -1), safeR = StepSafety.IsSafe(i.Grid, stand, 1);

        float pcx = me.X + PlayerPhysics.HitboxWidth / 2f, pcy = me.Y + 1f - PlayerPhysics.HitboxHeightPx / 32f;
        var b = i.Boss;
        float nx = Math.Clamp(pcx, b.CX - b.HalfW, b.CX + b.HalfW), ny = Math.Clamp(pcy, b.CY - b.HalfH, b.CY + b.HalfH);
        float dx = nx - pcx, dy = ny - pcy, dist = MathF.Sqrt(dx * dx + dy * dy);

        FlightNow? flight = _phys.Flight is { CanFly: true } ? i.Flight : null;
        if (flight is { } fw && me.OnGround) _floorWing = fw.WingLeft;
        if (me.OnGround) _groundY = me.Y;
        // Flying, nothing underfoot is a step to fall from: only the arena's ends bound the plan in the air.
        bool airFree = flight != null && !me.OnGround;
        bool canL = leftOk && (safeL || airFree), canR = rightOk && (safeR || airFree);
        if (i.Wall) return WallTick(i, me, pcx, dist, leftOk, rightOk, safeL, safeR);
        if (flight is { } fl && i.Strategy == AttackStrategy.FlyKite && !JumperDodge.IsJumper(b))
        {
            _groundTicks = me.OnGround ? _groundTicks + 1 : 0;
            if (!TakeoffStuck) return FlyTick(i, me, stand, fl, dx, dist, leftOk, rightOk, safeL, safeR);
        }
        else _groundTicks = 0;
        bool kites = i.Strategy is AttackStrategy.Kite or AttackStrategy.FleeAndShoot or AttackStrategy.FlyKite
                     || (i.Strategy == AttackStrategy.Auto && i.Style == WeaponStyle.Ranged);
        int kiterDir = kites ? _kiter.Plan(stand.X, i.Arena, b.CX - pcx, canL, canR) : 0;
        int plan = Strategies.BossPlan(i.Strategy, i.Style, dx, dist, i.ReachTiles, i.KeepTiles, i.BackOff, kiterDir, canL, canR);
        // A goal (the Cultist's ritual): head under it instead of kiting.
        bool goalClimb = false, goalHover = false;
        if (i.Goal is { } goal)
        {
            float gdx = goal.X - pcx;
            plan = MathF.Abs(gdx) <= GoalSlackTiles ? 0 : gdx < 0 ? (canL ? -1 : 0) : (canR ? 1 : 0);
            float below = pcy - goal.Y; // > 0: the goal is above
            goalClimb = below > goal.Within;
            goalHover = !goalClimb && below > goal.Within - GoalBandTiles && !me.OnGround;
        }
        // Laps instead of the kite band: every turn costs ~1 s near a standstill, and the Cultist's bolts find a slow player.
        if (i.RunOn && i.Goal == null) plan = RunOnDir(me, i.Arena);
        float floor = ContactPredictor.FloorBelow(i.Grid, me);
        bool fire = i.CanSeeBoss && (i.Style == WeaponStyle.Ranged
            ? i.LineOfSight && dist <= BossFireTiles(i.Strategy, i.KeepTiles)
            : dist <= i.ReachTiles + 1f);
        bool cornered = Cornered(i.Arena, pcx, b);
        bool spinning = i.Spinning == true;
        if (i.Spinning is { } spin && i.Strategy != AttackStrategy.Hold)
        {
            // Hover-and-spin boss: auto waits at a quarter point of the arena while it hovers; every strategy but
            // hold runs from the spin (it is slower than the player).
            int sp = _spinner.Plan(stand.X, pcx, pcy, i.Arena, b, spin, i.SpinGap, canL, canR);
            if (_spinner.Fleeing || (i.Strategy == AttackStrategy.Auto && i.Style == WeaponStyle.Ranged)) plan = sp;
        }

        bool jumper = _jumperAware && JumperDodge.IsJumper(b);
        bool crossing = false;
        if (jumper)
        {
            int jplan = i.Strategy == AttackStrategy.Hold ? 0 : plan;
            var jp = _jumper.Plan(me, b, floor, i.Arena, i.Style, jplan, canL, canR, i.Others);
            if (jp.Override)
            {
                // In the air and coming down here: the landing-aware plan is the dodge (evasion's shorter look-ahead
                // would second-guess a run under it).
                bool started = !_jumperDodging && jp.Dir != jplan;
                if (jp.Dir != jplan) _jumperDodging = true;
                _evasion.Reset();
                int jdir = jp.Dir;
                if (i.Arena is { } ja && BrakeFor(ja, me) is var jb && jb != 0 && jb != jdir && !jp.Crossing) jdir = jb;
                return new BossMoveDecision(jdir, jp.Jump, false, _jumperDodging, started, fire, dist, cornered, jp.Crossing,
                    CutJump: !jp.Jump);
            }
            _jumperDodging = false;
            plan = i.Strategy == AttackStrategy.Hold ? 0 : jp.Dir;
            crossing = jp.Crossing;
            // Golem's fists: keep running through a wind-up, never into a punch's path.
            if (i.Strategy != AttackStrategy.Hold && FistDodge.Plan(me, i.Punchers, plan, canL, canR, b.CX, i.KeepTiles, i.KeepMoving) is { } fp) plan = fp;
            if (i.Style == WeaponStyle.Ranged)
            {
                // On the ground the jumper plan already keeps its distance (and closes in on purpose when room runs
                // out), which evasion would read as walking into it: evasion only watches the minions then.
                var others = i.Others;
                if (others is not { Count: > 0 })
                {
                    _evasion.Reset();
                    return Finish(i, me, plan, false, false, false, false, fire, dist, cornered, crossing);
                }
                var near = others.OrderBy(o => MathF.Abs(o.CX - pcx) + MathF.Abs(o.CY - pcy)).ToList();
                var ed = _evasion.Tick(new EvasionInputs(me, near[0], i.Style, plan, false, floor, safeL, safeR,
                    ArenaFloor.DropFloor(i.Grid, me), near.Skip(1).Append(b).ToList(), leftOk, rightOk)); // never into the boss
                // Minions (Blue Slimes) are a nuisance; a jump or a drop to dodge one could put the player in the boss's path.
                return ed.Evading && !ed.Jump && !ed.Drop
                    ? Finish(i, me, ed.Dir, ed.Jump, ed.Drop, true, ed.Started, fire, dist, cornered, crossing)
                    : Finish(i, me, plan, false, false, false, false, fire, dist, cornered, crossing);
            }
        }

        // Climb to a platform row above when nothing threatens: up there, dropping through is one more way out.
        // Hold stands its ground (no climbing); a jumper jumps higher than a platform row.
        // Dropping through the platform underfoot: only onto a spot as open as this one (never into a nook under the floor).
        float dropFloor = ArenaFloor.DropFloor(i.Grid, me);
        bool climb = i.Strategy != AttackStrategy.Hold && !jumper && !spinning && me.OnGround && !float.IsFinite(dropFloor)
                     && PlatformAbove(i.Grid, me) && !DashDetector.IsDash(me, b);

        if (flight is { } f2)
        {
            // Wings: the dodges may fly; the plan only jumps (holding the key while a jump rises, letting go once the
            // wings would take over: holding on flew 50-70 tiles up, out of the arena).
            bool hold = me.OnGround ? climb : me.VelY < 0f && !Flown(f2);
            bool hover = false;
            // Under the row last stood on with nothing to land on (a sky arena over open air: a cornered dodge or a
            // knockback took the player off an end or through the bottom row): fly back up and in, over any dodge
            // (engine: every such fall ended on the ground 58 rows down, and the fight with it).
            bool fell = i.Goal == null && Fell(i.Grid, me);
            if (i.Goal != null)
            {
                hold = goalClimb && (f2.WingLeft > 0f || f2.RocketLeft > 0f || me.OnGround);
                hover = goalHover;
            }
            else if (fell)
            {
                hold = true;
                if (i.Arena is { } fa) plan = Math.Sign((fa.X1 + fa.X2) / 2f - pcx);
            }
            else if (i.Strategy != AttackStrategy.Hold && !spinning && _breakout.Plan(i.Arena, pcx, pcy, b) is { } bo)
            {
                plan = bo.Dir; // pinned at an end: fly past the boss
                hold = bo.Climb;
            }
            var fd = _evasion.Tick(new EvasionInputs(me, b, i.Style, plan, hold || hover, ContactPredictor.FloorBelow(i.Grid, me, FlightFloorDepth),
                safeL, safeR, dropFloor, WithDashes(me, i.Others, i.Dashers, i.Punchers), leftOk, rightOk, f2, hover));
            if (fell)
            {
                bool outside = i.Arena is { } oa && !oa.Contains(stand.X);
                return Finish(i, me, outside || !fd.Evading ? plan : fd.Dir, true, false, fd.Evading, fd.Evading && fd.Started,
                    fire, dist, cornered, crossing, flying: true);
            }
            return Finish(i, me, fd.Dir, fd.Jump, fd.Evading && fd.Drop, fd.Evading, fd.Evading && fd.Started, fire, dist, cornered,
                crossing, flying: true, hover: fd.Hover);
        }

        // The ceiling and walls around the body: under a low ceiling a jump gains nothing, so the forecast must not
        // count on it (seen: Queen Bee fought from a 4-tall nook, 20 of 44 dodges still ended in a hit).
        var d = _evasion.Tick(new EvasionInputs(me, b, i.Style, plan, climb, floor,
            safeL, safeR, dropFloor, i.Others, leftOk, rightOk, Space: BodySpace.Scan(i.Grid, me)));

        return d.Evading
            ? Finish(i, me, d.Dir, d.Jump, d.Drop, true, d.Started, fire, dist, cornered, crossing)
            : Finish(i, me, d.Dir, d.Jump, false, false, false, fire, dist, cornered, crossing);
    }

    /// <summary>A goal this close horizontally counts as reached; within this band under <see cref="MoveGoal.Within"/>
    /// the plan hovers rather than falling back.</summary>
    public const float GoalSlackTiles = 2f, GoalBandTiles = 6f;

    /// <summary>The wings / rockets have been used since the last refill (flight time below what it was on the floor).</summary>
    private bool Flown(FlightNow f) => _phys.Flight is { } s && (s.WingTicks > 0 ? f.WingLeft < _floorWing - 0.5f : f.RocketArmed);

    private float _floorWing = float.MaxValue;

    /// <summary>The feet's height when last on the ground (NaN before).</summary>
    private float _groundY = float.NaN;

    /// <summary>Rows under the last stand before <see cref="Fell"/> counts it as a fall.</summary>
    public const float FellRows = 2f;

    private bool _recovering;

    /// <summary>In the air, more than <see cref="FellRows"/> under the last stand, and no floor within
    /// <see cref="FlightFloorDepth"/> to land on; it stays a fall until the feet are back above that stand (hovering
    /// just under a platform row never lands on it).</summary>
    private bool Fell(ITileGrid g, in PlayerKinematics me)
    {
        if (me.OnGround) return _recovering = false;
        if (_recovering) return _recovering = me.Y > _groundY - 1f;
        return _recovering = me.Y > _groundY + FellRows && !float.IsFinite(ContactPredictor.FloorBelow(g, me, FlightFloorDepth));
    }

    /// <summary>How far below the feet the flight forecasts look for the floor they would land on.</summary>
    public const int FlightFloorDepth = 24;

    /// <summary>fly_kite turns this many tiles before an arena end beyond the braking distance.</summary>
    public const float FlyTurnExtraTiles = 12f;

    /// <summary>The listed dashers' hypothetical dashes added to <paramref name="others"/> (<see cref="DashThreat"/>).</summary>
    private static IReadOnlyList<EnemyMotion>? WithDashes(in PlayerKinematics me, IReadOnlyList<EnemyMotion>? others,
        IReadOnlyList<EnemyMotion>? dashers, IReadOnlyList<EnemyMotion>? punchers = null)
    {
        if (dashers is not { Count: > 0 } && punchers is not { Count: > 0 }) return others;
        var virt = dashers is { Count: > 0 } ? DashThreat.Virtual(me, dashers) : new List<EnemyMotion>();
        if (punchers is { Count: > 0 })
            virt.AddRange(DashThreat.Virtual(me, punchers, DashThreat.PunchSpeed, DashThreat.PunchTicks, DashThreat.PunchRange));
        return virt.Count == 0 ? others : (others ?? Array.Empty<EnemyMotion>()).Concat(virt).ToList();
    }

    /// <summary>
    /// fly_kite (wings): the kite's direction (<see cref="Kiter"/>, running away inside the band), across the arena in
    /// the air, and <see cref="FlyKite"/>'s height plan; evasion with the flight maneuvers overrides both. In the air the
    /// arena's ends still bound it, ground safety doesn't (nothing underfoot to step off).
    /// </summary>
    private BossMoveDecision FlyTick(in BossMoveInputs i, in PlayerKinematics me, TilePoint stand, FlightNow fl, float dx,
        float dist, bool leftOk, bool rightOk, bool safeL, bool safeR)
    {
        var b = i.Boss;
        float pcx = me.X + PlayerPhysics.HitboxWidth / 2f;
        bool canL = leftOk && (!me.OnGround || safeL), canR = rightOk && (!me.OnGround || safeR);
        // Turn well before an end, still in the open: a turn costs all the speed (~2 s back to full), and an eye that
        // closes in meanwhile dashes from close range.
        int kiterDir = _kiter.Plan(stand.X, i.Arena, b.CX - pcx, canL, canR, Kiter.TurnMargin(me.VelX, FlyTurnExtraTiles));
        int plan = Strategies.BossPlan(AttackStrategy.FlyKite, i.Style, dx, dist, i.ReachTiles, i.KeepTiles, false, kiterDir, canL, canR);
        var (hold, hover) = _fly.Plan(me, FlyKite.GroundBelow(i.Grid, me), fl);
        float pcy = me.Y + 1f - PlayerPhysics.HitboxHeightPx / 32f;
        if (_breakout.Plan(i.Arena, pcx, pcy, b) is { } bo)
        {
            plan = bo.Dir; // pinned at an end: fly past the boss
            hold = bo.Climb;
            hover = false;
        }
        bool fire = i.CanSeeBoss && i.LineOfSight && dist <= BossFireTiles(i.Strategy, i.KeepTiles);
        bool cornered = Cornered(i.Arena, pcx, b);
        var others = WithDashes(me, i.Others, i.Dashers, i.Punchers);
        var d = _evasion.Tick(new EvasionInputs(me, b, i.Style, plan, hold || hover, ContactPredictor.FloorBelow(i.Grid, me, FlightFloorDepth),
            safeL, safeR, DropThrough.FloorBelow(i.Grid, me), others, leftOk, rightOk, fl, hover));
        return Finish(i, me, d.Dir, d.Jump, d.Evading && d.Drop, d.Evading, d.Evading && d.Started, fire, dist, cornered, false,
            flying: true, hover: d.Hover);
    }

    public const float WallFireTiles = 80f;

    /// <summary>
    /// Wall of Flesh: run ahead of it to keep <see cref="BossMoveInputs.KeepTiles"/> between its front edge and the
    /// player (hold: never moves), shooting while standing (auto, flee_and_shoot) or while walking back toward it
    /// (kite: never standing still). Evasion only watches the minions (The Hungry, leeches)
    /// and the lasers (in <see cref="BossMoveInputs.Others"/>): a jump or a step away from the wall, never toward it;
    /// the wall itself fills the screen top to bottom, so there is no dodging it, only staying ahead.
    /// </summary>
    private BossMoveDecision WallTick(in BossMoveInputs i, in PlayerKinematics me, float pcx, float dist,
        bool leftOk, bool rightOk, bool safeL, bool safeR)
    {
        var b = i.Boss;
        _wall.Gap = i.KeepTiles;
        int dir = _wall.Direction(b, pcx);
        bool canL = leftOk && safeL, canR = rightOk && safeR;
        bool canAway = dir < 0 ? canL : dir > 0 ? canR : false;
        bool canToward = dir < 0 ? canR : dir > 0 ? canL : false;
        int plan = i.Strategy == AttackStrategy.Hold ? 0
            : _wall.Plan(b, pcx, canAway, keepMoving: i.Strategy == AttackStrategy.Kite, canToward,
                playerSpeed: MathF.Max(_phys.MaxRunSpeed, _phys.Flight?.SprintSpeed ?? 0f) / PlayerPhysics.TilePx,
                // The wall comes from behind: the view's reach on that side (it travels right = it is on the left).
                sight: dir > 0 ? i.SightLeft : dir < 0 ? i.SightRight : null, playerVx: me.VelX, seen: i.CanSeeBoss);
        bool fire = i.CanSeeBoss && i.LineOfSight && dist <= WallFireTiles;
        bool cornered = _wall.Cornered(i.Arena, b, pcx);
        // Never toward the wall: that side is closed for evasion (even in the air).
        bool lOk = leftOk && dir <= 0, rOk = rightOk && dir >= 0;
        if (i.Others is { Count: > 0 } others)
        {
            float py = me.Y, px = pcx;
            var near = others.OrderBy(o => MathF.Abs(o.CX - px) + MathF.Abs(o.CY - py)).ToList();
            float floor = ContactPredictor.FloorBelow(i.Grid, me);
            var d = _evasion.Tick(new EvasionInputs(me, near[0], i.Style, plan, false, floor, safeL && lOk, safeR && rOk,
                DropThrough.FloorBelow(i.Grid, me), near.Skip(1).ToList(), lOk, rOk));
            // While running from the wall, a dodge may jump but never stop or turn: losing ground to it costs more.
            if (d.Evading) return Finish(i, me, plan != 0 ? plan : d.Dir, d.Jump, d.Drop, true, d.Started, fire, dist, cornered, false);
        }
        else _evasion.Reset();
        return Finish(i, me, plan, false, false, false, false, fire, dist, cornered, false);
    }

    /// <summary>The decision, braking near an arena edge.</summary>
    private static BossMoveDecision Finish(in BossMoveInputs i, in PlayerKinematics me, int dir, bool jump, bool drop,
        bool evading, bool started, bool fire, float dist, bool cornered, bool crossing, bool flying = false, bool hover = false)
    {
        if (i.RunOn && dir == 0) dir = RunOnDir(me, i.Arena);
        if (i.Arena is { } a && BrakeFor(a, me) is var brake && brake != 0) dir = brake;
        return new BossMoveDecision(dir, jump, drop, evading, started, fire, dist, cornered, crossing, Flying: flying, Hover: hover);
    }

    /// <summary>Where a stop goes instead under <see cref="BossMoveInputs.RunOn"/>: on in the way the player moves
    /// (engine: 11 of 12 Lightning Orb Arc hits found the player at 0-2 px/tick), toward the arena's middle from a
    /// standstill or where the arena ends that way.</summary>
    public static int RunOnDir(in PlayerKinematics me, ArenaBounds? arena)
    {
        int dir = me.VelX > 0.05f ? 1 : me.VelX < -0.05f ? -1 : 0;
        if (arena is not { } a) return dir == 0 ? 1 : dir;
        var stand = NavMath.StandingTile(me);
        if (dir != 0 && a.Allows(stand.X, dir)) return dir;
        return stand.X < (a.X1 + a.X2) / 2 ? 1 : -1;
    }

    public const float CornerTiles = 8f, CornerNearTiles = 12f;

    /// <summary>Less than <see cref="CornerTiles"/> of arena behind the player (on the side away from the boss) while
    /// the boss's hitbox is within <see cref="CornerNearTiles"/> horizontally.</summary>
    public static bool Cornered(ArenaBounds? arena, float playerCx, in EnemyMotion boss)
    {
        if (arena is not { } a) return false;
        const float hw = PlayerPhysics.HitboxWidth / 2f;
        int away = playerCx >= boss.CX ? 1 : -1;
        float room = away > 0 ? a.X2 + 1f - (playerCx + hw) : playerCx - hw - a.X1;
        float gap = MathF.Abs(playerCx - boss.CX) - hw - boss.HalfW;
        return room < CornerTiles && gap < CornerNearTiles;
    }

    /// <summary>A platform 3..<see cref="MaxClimbTiles"/> rows above the player's feet, over its hitbox columns,
    /// with nothing solid in between: a full jump lands on it.</summary>
    public static bool PlatformAbove(ITileGrid g, in PlayerKinematics me)
    {
        int x0 = (int)MathF.Floor(me.X), x1 = (int)MathF.Floor(me.X + PlayerPhysics.HitboxWidth - 0.001f);
        int feet = (int)MathF.Floor(me.Y);
        for (int y = feet - 1; y >= feet - MaxClimbTiles; y--)
        {
            bool platform = true;
            for (int x = x0; x <= x1; x++)
            {
                var k = g.Get(x, y).Kind;
                if (k == TileKind.Solid) return false;
                if (k != TileKind.Platform) platform = false;
            }
            if (platform) return feet - y >= 3;
        }
        return false;
    }

    public const int MaxClimbTiles = 5;

    /// <summary>Brake (press the opposite key: -0.28 px/tick²) when the player would otherwise slide past an arena
    /// edge: in the air, letting go only slows by 0.1 px/tick², ~3 tiles from full speed. Returns the key to press, or 0.</summary>
    public static int BrakeFor(ArenaBounds a, in PlayerKinematics me)
    {
        const float brakeDecel = 0.28f / 16f, slack = 0.5f;
        float vx = me.VelX, stop = vx * vx / (2f * brakeDecel);
        if (vx < 0f && me.X - stop - slack < a.X1) return 1;
        if (vx > 0f && me.X + PlayerPhysics.HitboxWidth + stop + slack > a.X2 + 1) return -1;
        return 0;
    }
}
