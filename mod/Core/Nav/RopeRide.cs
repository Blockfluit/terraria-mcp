using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

public enum RideStatus { Running, Arrived, LandedElsewhere, Failed }

/// <summary>
/// Rides a rope that is already hanging (a main shaft's rope, an earlier descent's): up or down it, then off at a
/// stand (the pathfinder's Climb step, move_to's long shaft ride: <see cref="RopeExpress"/>). Hangs no rope itself
/// (<see cref="RopeClimb"/> does). Per tick: kinematics + fair grid in, keys out.
///
/// Vanilla rope physics, measured in the engine (scripts/engine-test, a rope column in the sky, dev_controls):
/// <list type="bullet">
/// <item>Up or Down grabs the rope when the hitbox centre's column holds rope at the grab row (8 px above the hitbox
/// top, <see cref="RopeClimb.GrabRow"/>); standing on a floor too. The hitbox snaps centred on the rope column
/// (left edge = column - 0.125); Right / Left only lean it (left edge column + 0.25 / column - 0.5), never off the
/// rope.</item>
/// <item>Up climbs: -0.2 px/tick² up to 3 px/tick, then 0.02 px/tick² more (7.3 px/tick after 230 ticks). It stops
/// with the feet <see cref="TopFeet"/> rows under the rope's top tile.</item>
/// <item>Down slides: +0.2 then +0.1 px/tick² up to 10 px/tick (the fall speed). Nothing held: the speed decays by
/// 0.7 a tick (stops within ~2.3 x the speed) and the player hangs still (velocity 0: "on ground" by the velocity).</item>
/// <item>Off the rope's bottom the player falls normally; fall damage counts from there. Holding Down onto a floor
/// lands without damage (a platform is dropped through while Down is held).</item>
/// <item>Jump on the rope jumps off it as from the ground (5.8 rows up, ~1.7 tiles of drift by the apex with a
/// direction held), so a stand beside or under the hanging body is reached with a jump.</item>
/// </list>
/// Exits: <b>below</b> (the exit stand's body is the hanging body: the shaft's floor or a platform stop; a solid floor
/// is slid onto holding Down, a platform is reached by hanging just above it and jumping off), <b>side</b> (a stand
/// 1..<see cref="MaxSide"/> columns over: hang level with it, jump toward it) and <b>off the bottom</b> (fall from the
/// rope's end onto the floor below, within a safe fall).
/// </summary>
public sealed class RopeRide
{
    /// <summary>Feet rows below the rope's top tile where climbing stops (measured: 2.25).</summary>
    public const float TopFeet = 2.25f;
    /// <summary>Most columns a side exit lies from the hanging body.</summary>
    public const int MaxSide = 3;
    public const int GrabTicks = 120, StallTicks = 240, AirTicks = 240;
    /// <summary>Vertical speed decay per tick with nothing held (measured 0.7): the stop distance is v·k/(1-k).</summary>
    private const float Decay = 0.7f, StopFactor = Decay / (1f - Decay);

    private readonly int _col, _hang;
    private readonly TilePoint _exit;
    private readonly float _hangFeet;
    private int _phase; // 0 approach/grab, 1 ride, 2 exit (jump / slide), 3 air
    private int _ticks, _stall, _jumpTicks, _onRopeStill;
    /// <summary>Ticks the body must hang still on the rope in the air phase to count as back on it.</summary>
    private const int OnRopeTicks = 20;
    private float _best = float.MaxValue;

    public string? Failure { get; private set; }
    public string Phase => _phase switch { 0 => "grabbing the rope", 1 => "riding the rope", 2 => "getting off the rope", _ => "jumping off the rope" };

    /// <param name="col">The rope's column.</param>
    /// <param name="hang">Feet-left column of the hanging body: <paramref name="col"/> (hitbox leaning right) or col - 1
    /// (leaning left).</param>
    /// <param name="hangFeet">Feet row to hang at before getting off (side exits, platform stops); the exit's own row
    /// for a slide onto a solid floor or off the bottom.</param>
    /// <param name="exit">The stand to end on.</param>
    public RopeRide(int col, int hang, int hangFeet, TilePoint exit)
    {
        _col = col;
        _hang = hang;
        _exit = exit;
        _hangFeet = hangFeet;
    }

    public TilePoint Exit => _exit;
    public int Column => _col;

    /// <summary>Rows the player falls without damage (null: not checked). With it, the ride never lets the body drop
    /// further than that: it doesn't step off a stand onto a rope whose top is below the grab row when a miss would be a
    /// longer fall, and it stops sliding down before a rope's end (or a gap in it) above a longer drop. Instance 0: a walk
    /// near old tangled shafts missed a rope from a shaft's rim and fell to death at full life.</summary>
    public int? SafeFall { get; init; }

    /// <summary>
    /// Walking the hitbox's left edge from <paramref name="fromLeft"/> to <paramref name="toLeft"/> (tiles) along feet row
    /// <paramref name="feet"/>, does the hitbox centre reach column <paramref name="col"/> before the body loses its floor?
    /// Vanilla grabs a rope only under the centre's column, so a body that leaves the edge with its centre elsewhere falls
    /// past the rope (seen in the engine: crossing a 4-wide shaft's mouth toward its rope, the body fell in a column
    /// beside it). <paramref name="holds"/>: the cell (x, feet + 1) holds a body.
    /// </summary>
    public static bool CentreReachesRopeBeforeEdge(Func<int, bool> holds, float fromLeft, float toLeft, int col)
    {
        float step = toLeft >= fromLeft ? 0.05f : -0.05f;
        int n = (int)MathF.Ceiling(Math.Abs(toLeft - fromLeft) / 0.05f);
        float air = 0f;
        for (int i = 0; i <= n; i++)
        {
            float left = i == n ? toLeft : fromLeft + step * i;
            int c = (int)MathF.Floor(left + PlayerPhysics.HitboxWidth / 2f);
            if (c == col) return true;
            int x0 = (int)MathF.Floor(left), x1 = (int)MathF.Floor(left + PlayerPhysics.HitboxWidth - 0.01f);
            bool held = false;
            for (int x = x0; x <= x1 && !held; x++) held = holds(x);
            // Off the edge: steering still moves the centre a little before the grab row passes the rope's top.
            if (!held && (air += Math.Abs(step)) > AirSlack + 0.001f) return false;
        }
        return false;
    }

    /// <summary>Tiles the centre may still move sideways after leaving the edge (steered in the first row of the fall).</summary>
    public const float AirSlack = 0.4f;

    /// <summary>Most missing rope rows a slide down crosses (an old, broken rope): holding Down, the body falls past the
    /// gap and the grab row catches the rope again below it.</summary>
    public const int MaxGap = 2;

    /// <summary>Most missing rope rows a ride down hangs rope into itself (<see cref="RopeItems"/>): a longer gap in an old
    /// rope than a slide crosses, with the rope going on below it. Seen in play: a 3-row gap at row 1697 of a shaft's rope
    /// ended every ride there ("the rope-gap stall"); move_to sat on the rope's end until the LLM walked it past by hand.</summary>
    public const int MaxRepairGap = 8;

    /// <summary>The bottom of the rope through <paramref name="rb"/> (its contiguous bottom) for a ride DOWN: gaps of at
    /// most <see cref="MaxGap"/> rows followed by more rope are crossed. Up a rope a gap ends the climb. With
    /// <paramref name="fillable"/> (rope carried: the row is plain air a rope tile can go into), gaps of up to
    /// <see cref="MaxRepairGap"/> rows are crossed too (the ride hangs rope into them), at most <paramref name="maxFill"/>
    /// rows in all.</summary>
    public static int BottomAcrossGaps(Func<int, bool> ropeAt, int rb, int maxRows = 4096, Func<int, bool>? fillable = null, int maxFill = 0)
    {
        int start = rb, filled = 0;
        for (;;)
        {
            int gap = 1; // offset of the next rope tile: gap - 1 rows missing
            int far = fillable != null ? MaxRepairGap + 1 : MaxGap + 1;
            while (gap <= far && !ropeAt(rb + gap)) gap++;
            if (gap > far || gap == 1 || rb - start > maxRows) return rb;
            if (gap > MaxGap + 1)
            {
                // Only a gap of plain air, and only while the rope carried lasts.
                bool ok = filled + gap - 1 <= maxFill;
                for (int r = rb + 1; r < rb + gap && ok; r++) ok = fillable!(r);
                if (!ok) return rb;
                filled += gap - 1;
            }
            rb += gap;
            while (ropeAt(rb + 1) && rb - start <= maxRows) rb++;
        }
    }

    /// <summary>The top of the rope through <paramref name="rt"/> for a ride UP with rope carried: gaps of plain air of up
    /// to <see cref="MaxRepairGap"/> rows with more rope above are crossed (the ride hangs rope into them from below, each
    /// new tile held by the one under it), at most <paramref name="maxFill"/> rows in all. Without rope a gap ends the
    /// climb (seen in the fixture: 33 platforms built up beside a rope with a 3-row gap).</summary>
    public static int TopAcrossGaps(Func<int, bool> ropeAt, int rt, Func<int, bool> fillable, int maxFill, int maxRows = 4096)
    {
        int start = rt, filled = 0;
        for (;;)
        {
            int gap = 1;
            while (gap <= MaxRepairGap + 1 && !ropeAt(rt - gap)) gap++;
            if (gap > MaxRepairGap + 1 || gap == 1 || start - rt > maxRows) return rt;
            bool ok = filled + gap - 1 <= maxFill;
            for (int r = rt - 1; r > rt - gap && ok; r--) ok = fillable(r);
            if (!ok) return rt;
            filled += gap - 1;
            rt -= gap;
            while (ropeAt(rt - 1) && start - rt <= maxRows) rt--;
        }
    }

    /// <summary>Rope in the inventory (and the reach to hang it): a gap of up to <see cref="MaxRepairGap"/> rows on the
    /// way down is filled (<see cref="WantsRope"/>: the glue holds a rope item while the cursor points at the cell).</summary>
    public int RopeItems { get; init; }
    public ReachSpec RopeReach { get; init; } = ReachSpec.Vanilla(0);
    /// <summary>The cursor points at a gap cell to hang rope into: hold a rope item.</summary>
    public bool WantsRope { get; private set; }
    private int _filled, _fillEnd = int.MinValue, _fillTicks;

    private static bool FillableCell(TileInfo t) => t.Kind == TileKind.Air && !t.Rope && !t.Occupied && !t.Web;

    /// <summary>A gap above the rope's top <paramref name="top"/> the ride fills on the way up (more rope within
    /// <see cref="MaxRepairGap"/> + 1 rows above, all plain air between, rope enough).</summary>
    private bool GapAbove(ITileGrid g, int top)
    {
        if (RopeItems - _filled <= 0) return false;
        int next = 0;
        for (int r = top - 2; r >= top - MaxRepairGap - 1; r--)
            if (g.Get(_col, r).Rope) { next = r; break; }
        if (next == 0 || top - next - 1 > RopeItems - _filled) return false;
        for (int r = top - 1; r > next; r--)
            if (!FillableCell(g.Get(_col, r))) return false;
        return true;
    }

    /// <summary>The bottom of the contiguous rope through <paramref name="row"/> when a gap the ride fills follows it
    /// (more rope within <see cref="MaxRepairGap"/> + 1 rows, all plain air between, rope enough); null otherwise.</summary>
    private int? GapToFill(ITileGrid g, int row)
    {
        if (RopeItems - _filled <= 0 || !g.Get(_col, row).Rope) return null;
        int end = row;
        while (g.Get(_col, end + 1).Rope && end - row < 4096) end++;
        if (RopeResumes(g, _col, end)) return null; // short: slid across
        int next = 0;
        for (int r = end + MaxGap + 2; r <= end + MaxRepairGap + 1; r++)
            if (g.Get(_col, r).Rope) { next = r; break; }
        if (next == 0 || next - end - 1 > RopeItems - _filled) return null;
        for (int r = end + 1; r < next; r++)
            if (!FillableCell(g.Get(_col, r))) return null;
        return end;
    }

    /// <summary>Rope in column <paramref name="col"/> within <see cref="MaxGap"/> + 1 rows below <paramref name="row"/>.</summary>
    private static bool RopeResumes(ITileGrid g, int col, int row)
    {
        for (int r = row + 1; r <= row + MaxGap + 1; r++)
            if (g.Get(col, r).Rope) return true;
        return false;
    }

    /// <summary>Rows a body with feet-left column <paramref name="x"/> falls from feet row <paramref name="feet"/> before
    /// something holds it (a block, platform or liquid under either column), capped at <paramref name="cap"/> + 1.
    /// Unknown cells count as open (a fall into the unseen is not safe).</summary>
    public static int DropRows(ITileGrid g, int x, int feet, int cap)
    {
        for (int d = 0; d <= cap; d++)
        {
            int r = feet + d + 1;
            for (int c = x; c <= x + 1; c++)
            {
                var t = g.Get(c, r);
                if (t.IsStandable || t.Kind is TileKind.Water or TileKind.Honey) return d;
            }
        }
        return cap + 1;
    }

    /// <summary>A drop from feet row <paramref name="feet"/> under the hanging body that would hurt.</summary>
    private bool LethalBelow(ITileGrid g, int feet) =>
        SafeFall is int sf && DropRows(g, _hang, feet, sf) > sf;

    /// <summary>Hitbox left edge on the rope (the lean decides which body columns it covers).</summary>
    public static float HangLeft(int col, int hang) => hang == col ? col + 0.25f : col - 0.5f;

    /// <summary>The rope column of a Climb step with hanging body column <paramref name="hang"/> and hang feet row
    /// <paramref name="feet"/> (<see cref="PathStep.WorkTile"/>): hang + 1 when that column holds rope around the hang
    /// (the body leans left onto it), else hang.</summary>
    public static int RopeColumn(ITileGrid g, int hang, int feet)
    {
        for (int r = feet - 3; r <= feet; r++)
            if (g.Get(hang + 1, r).Rope) return hang + 1;
        for (int r = feet - 3; r <= feet; r++)
            if (g.Get(hang, r).Rope) return hang;
        // An exit off the rope's bottom: the step's feet row is the landing, below the rope. The nearest rope above it in
        // either column is the one ridden (seen in the fixture: off the end of a rope in the body's right column the ride
        // took the left column, standing on a platform stop beside the rope: "couldn't grab", three times).
        for (int r = feet - 4; r >= feet - OffBottomSearch; r--)
        {
            if (g.Get(hang + 1, r).Rope) return hang + 1;
            if (g.Get(hang, r).Rope) return hang;
        }
        return hang;
    }

    /// <summary>Rows above an off-the-bottom exit's landing searched for the rope's end (more than any safe fall).</summary>
    public const int OffBottomSearch = 128;

    /// <summary>On the rope: the centre over its column and rope at the grab row (no floor holds the body).</summary>
    public static bool OnRope(PlayerKinematics k, ITileGrid g, int col) =>
        RopeClimb.CentreColumn(k) == col && g.Get(col, RopeClimb.GrabRow(k)).Rope && !Floored(k, g);

    /// <summary>Still on a rope (velocity 0 reads as "on the ground" there): rope at the centre column's grab row and no
    /// floor under the hitbox.</summary>
    public static bool Hanging(PlayerKinematics k, ITileGrid g) =>
        k.OnGround && g.Get(RopeClimb.CentreColumn(k), RopeClimb.GrabRow(k)).Rope && !Floored(k, g);

    /// <summary>The hitbox rests on a block or platform (not just still: hanging on a rope is still too).</summary>
    public static bool Floored(PlayerKinematics k, ITileGrid g)
    {
        if (!k.OnGround) return false;
        float frac = k.Y - MathF.Floor(k.Y);
        int row = (int)MathF.Floor(k.Y + 0.06f) + 1;
        int x0 = (int)MathF.Floor(k.X), x1 = (int)MathF.Floor(k.X + PlayerPhysics.HitboxWidth - 0.01f);
        for (int c = x0; c <= x1; c++)
        {
            var t = g.Get(c, row);
            var own = g.Get(c, row - 1);
            // A column the hitbox only clips (a full block at the feet's own row: a shaft wall the body hanging centred on
            // a rope overlaps by 2 px) holds nothing. Seen in the engine: a hang beside a wall with the feet on a row
            // boundary read as standing, and explore down / dig_shaft took the hang for a stand ("would drop 25 tiles").
            if (own.IsSolid && !own.IsLowTop && own.Slope == TileSlope.None) continue; // (a ceiling slope leaves room under it)
            if (t.IsStandable && (frac < 0.06f || frac > 0.94f)) return true;
            // Feet sunk into a half block / slope's row.
            if (own.IsLowTop) return true;
        }
        return false;
    }

    private bool ExitBelow => _exit.X == _hang;

    public RideStatus Tick(PlayerKinematics k, ITileGrid g, ref ControlIntent intent)
    {
        intent = default;
        WantsRope = false;
        if (Failure != null) return RideStatus.Failed;
        _ticks++;
        bool floored = Floored(k, g);
        // Still on the rope (the centre over its column, rope at the grab row) resting on a floor beside the rope's end
        // (a chamber floor next to the shaft the rope hangs in): Left / Right only lean on the rope, so walking to a side
        // exit from here goes nowhere; the ride gets off with its jump as from any hang. Seen in the fixture: hanging at a
        // rope's end over the chamber floor, the "walk the rest" steering held Left for 120 ticks, then "landed elsewhere".
        bool onRopeStill = _phase is 1 or 2 && OnRopeColumn(k, g);
        if (floored && _phase > 0 && _ticks > 2 && onRopeStill && AtExit(k))
        {
            // At the exit (the floor beside the rope's end) but still hanging on the rope: the next step's walk would only
            // lean on it. Hop off (a jump from the rope lets go of it) and land on the exit.
            if (_phase != 2) { _phase = 2; _jumpTicks = 0; }
            return GetOff(k, g, ref intent);
        }
        if (floored && _phase > 0 && _ticks > 2 && !onRopeStill)
        {
            if (AtExit(k)) return RideStatus.Arrived;
            // On the floor under the exit's columns but not centred yet (a jump landing): walk the rest.
            if (Math.Abs(k.Y - _exit.Y) < 0.5f && Math.Abs(k.X - Tx(_exit)) <= MaxSide + 1.5f && _phase >= 2)
            {
                Steer(Tx(_exit), k, ref intent);
                if (++_stall > StallTicks / 2) return RideStatus.LandedElsewhere;
                return RideStatus.Running;
            }
            if (_phase >= 2) return RideStatus.LandedElsewhere;
        }
        return _phase switch
        {
            0 => Grab(k, g, floored, ref intent),
            1 => Ride(k, g, ref intent),
            2 => GetOff(k, g, ref intent),
            _ => Air(k, g, ref intent),
        };
    }

    private static float Tx(TilePoint p) => p.X + PlayerPhysics.CenterOffset;

    private bool AtExit(PlayerKinematics k) =>
        Math.Abs(k.X - Tx(_exit)) <= 0.5f && Math.Abs(k.VelX) <= 0.04f && k.Y >= _exit.Y - 0.5f && k.Y <= _exit.Y + 0.95f;

    private RideStatus Fail(string why)
    {
        Failure = why;
        return RideStatus.Failed;
    }

    private RideStatus Grab(PlayerKinematics k, ITileGrid g, bool floored, ref ControlIntent intent)
    {
        if (OnRope(k, g, _col) || (RopeClimb.CentreColumn(k) == _col && g.Get(_col, RopeClimb.GrabRow(k)).Rope && _ticks > 1 && !floored))
        {
            _phase = 1;
            return Ride(k, g, ref intent);
        }
        if (++_stall > GrabTicks) return Fail($"couldn't grab the rope in column {_col}");
        bool centred = RopeClimb.CentreColumn(k) == _col;
        bool ropeAtGrab = g.Get(_col, RopeClimb.GrabRow(k)).Rope;
        // Never step off where missing the rope is a fatal fall: the body must be over the rope's column (centre) by the
        // time it leaves the floor, else it falls past (stay on the stand, the walk replans).
        int feetRow = (int)MathF.Round(k.Y);
        if (floored && !centred && LethalBelow(g, feetRow)
            && !CentreReachesRopeBeforeEdge(x => g.Get(x, feetRow + 1).IsStandable, k.X, HangLeft(_col, _hang), _col))
            return Fail($"couldn't grab the rope in column {_col}: the body would leave the edge beside it, a fatal fall");
        // Walk until the centre is over the rope, then grab: Up when the rope is at the grab row (standing beside it or
        // under it), else Down (walking off an edge onto a rope that starts lower; never Down on a platform: it drops).
        // With the rope at the grab row the key is held on the way too: vanilla grabs the moment the centre reaches the
        // rope's column, before the body leaves the stand's edge (seen in the engine: walking over a shaft's rim, the
        // centre crossed the rope column while still on the rim and the body fell in a column past it).
        // Centred but still on the stand with the rope's top below the grab row: walk on to the hang spot, off the edge
        // (Down on a floor does nothing). Instance 0, a 2-wide shaft's lip (4141,1418) with its rope starting a row under
        // the grab row: the centre was over the rope column standing on the lip, the body never moved and the grab timed
        // out five times ("couldn't grab the rope in column 4142").
        if (!centred || (floored && !ropeAtGrab)) Steer(HangLeft(_col, _hang), k, ref intent);
        // Grabbed on the stand's edge: the hitbox snaps centred on the rope (left edge col - 0.125), 2 px over the lip's
        // column, and rests on the lip: Down can't slide it past (the same stand, rope at the grab row). Lean onto the hang
        // side, off the lip, then the slide starts.
        else if (centred && ropeAtGrab && floored && Math.Abs(k.VelX) < 0.01f && _stall > 1) Lean(ref intent);
        bool onPlatform = floored && OnPlatform(k, g);
        bool goDown = _hangFeet > k.Y + 0.3f || (SlideDown(g) && _exit.Y > k.Y + 0.3f);
        if (ropeAtGrab) intent.Up = !(intent.Down = goDown && !onPlatform);
        else if (centred || !floored) intent.Down = !onPlatform && !RopeClimb.OtherRopeAtCentre(k, g, _col);
        return RideStatus.Running;
    }

    private static bool OnPlatform(PlayerKinematics k, ITileGrid g)
    {
        int row = (int)MathF.Floor(k.Y + 0.06f) + 1;
        int x0 = (int)MathF.Floor(k.X), x1 = (int)MathF.Floor(k.X + PlayerPhysics.HitboxWidth - 0.01f);
        bool plat = false;
        for (int c = x0; c <= x1; c++)
        {
            var t = g.Get(c, row);
            if (t.IsSolid) return false;
            if (t.Kind == TileKind.Platform) plat = true;
        }
        return plat;
    }

    /// <summary>Lean toward the hanging body's columns (off the wall beside the rope).</summary>
    private void Lean(ref ControlIntent intent)
    {
        if (_hang == _col) intent.Right = true;
        else intent.Left = true;
    }

    /// <summary>Feet row to stop at on the rope: the hang row, or the exit row for a slide down onto a solid floor /
    /// off the bottom (then the follow-on is just "keep Down").</summary>
    private bool SlideDown(ITileGrid g) => ExitBelow && _exit.Y >= _hangFeet && !PlatformUnder(g);

    private bool PlatformUnder(ITileGrid g) =>
        !g.Get(_exit.X, _exit.Y + 1).IsSolid && !g.Get(_exit.X + 1, _exit.Y + 1).IsSolid;

    private RideStatus Ride(PlayerKinematics k, ITileGrid g, ref ControlIntent intent)
    {
        Lean(ref intent);
        // A gap in the rope on the way down, too long to slide across (rope carried): hang above it and fill it.
        if (RopeItems > 0 && GoingDown(k, g) && OnRopeColumn(k, g) && GapToFill(g, RopeClimb.GrabRow(k)) is int end
            && (SlideDown(g) ? _exit.Y : _hangFeet) > end + 3)
            return FillGap(k, end, ref intent);
        if (!k.OnGround && !OnRopeColumn(k, g) && k.VelY > 0.05f && GoingDown(k, g) && RopeClimb.CentreColumn(k) == _col
            && RopeResumes(g, _col, RopeClimb.GrabRow(k)))
        {
            // A gap in an old rope: keep Down held, the grab row catches the rope again just below.
            intent.Down = true;
            Progress(Math.Abs((SlideDown(g) ? _exit.Y : _hangFeet) - k.Y));
            return Stalled(k) ? Fail($"stopped riding the rope down at row {(int)k.Y}") : RideStatus.Running;
        }
        if (!k.OnGround && !OnRopeColumn(k, g) && k.VelY > 0.05f)
        {
            // Off the rope's bottom (or it is gone): falling. Steer onto the exit and land.
            _phase = 3;
            return Air(k, g, ref intent);
        }
        if (SlideDown(g))
        {
            intent.Down = !RopeEndsAhead(k, g);
            Progress(Math.Abs(_exit.Y - k.Y));
            return Stalled(k) ? Fail($"stopped riding the rope down at row {(int)k.Y}") : RideStatus.Running;
        }
        float target = _hangFeet;
        // Can't climb past the rope's top: the feet stop TopFeet under it.
        int top = RopeTop(g, (int)MathF.Floor(k.Y) - 3);
        // A gap above the top on the way up (rope carried): at the top, hang rope into the row above it.
        if (RopeItems > 0 && top != int.MinValue && _hangFeet < top + TopFeet - 0.3f && GapAbove(g, top)
            && Math.Abs(k.Y - (top + TopFeet)) < 0.6f && Math.Abs(k.VelY) < 0.12f)
        {
            if (top != _fillEnd)
            {
                if (_fillEnd != int.MinValue && top < _fillEnd) _filled += _fillEnd - top;
                _fillEnd = top;
                _fillTicks = 0;
            }
            if (++_fillTicks > StallTicks) return Fail($"couldn't hang rope into the gap over row {top} in column {_col}");
            var cell = new TilePoint(_col, top - 1);
            if (Reach.FromKinematics(k, cell, RopeReach))
            {
                intent.UseItem = true;
                intent.CursorTile = cell;
                WantsRope = true;
                _stall = 0;
                return RideStatus.Running;
            }
        }
        if (top != int.MinValue && target < top + TopFeet) target = top + TopFeet;
        float dy = target - k.Y, v = k.VelY;
        float stop = Math.Abs(v) * StopFactor;
        if (dy < -0.08f)
        {
            if (v > -0.01f || stop < -dy - 0.06f) intent.Up = true;
        }
        else if (dy > 0.08f)
        {
            if ((v < 0.01f || stop < dy - 0.06f) && !RopeEndsAhead(k, g)) intent.Down = true;
        }
        Progress(Math.Abs(dy));
        bool still = Math.Abs(v) < 0.02f;
        bool atTop = top != int.MinValue && target <= top + TopFeet + 0.01f && Math.Abs(k.Y - (top + TopFeet)) < 0.3f && still
                     && !(RopeItems > 0 && _hangFeet < top + TopFeet - 0.3f && GapAbove(g, top));
        if ((Math.Abs(dy) <= 0.25f && still) || atTop)
        {
            _phase = 2;
            _jumpTicks = 0;
            intent.Up = intent.Down = false;
            return RideStatus.Running;
        }
        return Stalled(k) ? Fail($"stopped riding the rope at row {(int)k.Y} (wanted {_hangFeet})") : RideStatus.Running;
    }

    private RideStatus FillGap(PlayerKinematics k, int end, ref ControlIntent intent)
    {
        if (end != _fillEnd)
        {
            if (_fillEnd != int.MinValue && end > _fillEnd) _filled += end - _fillEnd;
            _fillEnd = end;
            _fillTicks = 0;
        }
        if (++_fillTicks > StallTicks) return Fail($"couldn't hang rope into the gap under row {end} in column {_col}");
        var cell = new TilePoint(_col, end + 1);
        if (Reach.FromKinematics(k, cell, RopeReach) && Math.Abs(k.VelY) < 0.12f)
        {
            intent.UseItem = true;
            intent.CursorTile = cell;
            WantsRope = true;
            return RideStatus.Running;
        }
        // Slide toward the rope's end, slowly, never past it (the grab row must stay on rope).
        float grabAhead = k.Y + 1f - PlayerPhysics.HitboxHeightPx / 16f - 0.5f + Math.Max(0f, k.VelY) * 6f;
        intent.Down = k.VelY < 0.2f && grabAhead < end + 0.4f;
        return RideStatus.Running;
    }

    /// <summary>Sliding on would run off the rope's end (or into a gap in it) within the stopping distance, above a drop
    /// longer than a safe fall: let go of Down (the body hangs still) instead. A planned exit off the bottom is within a
    /// safe fall, so it slides on.</summary>
    private bool RopeEndsAhead(PlayerKinematics k, ITileGrid g)
    {
        if (SafeFall == null) return false;
        float ahead = Math.Max(k.VelY, 0f) * (1f / (1f - Decay)) / PlayerPhysics.TilePx + 0.6f;
        for (float dy = 0f; dy <= ahead + 0.01f; dy += 0.25f)
        {
            var at = k with { Y = k.Y + dy };
            int row = RopeClimb.GrabRow(at);
            if (g.Get(_col, row).Rope || RopeResumes(g, _col, row - 1)) continue; // rope, or a short gap in it
            return LethalBelow(g, (int)MathF.Floor(at.Y));
        }
        return false;
    }

    private bool GoingDown(PlayerKinematics k, ITileGrid g) => SlideDown(g) ? _exit.Y > k.Y + 0.3f : _hangFeet > k.Y + 0.3f;

    private bool OnRopeColumn(PlayerKinematics k, ITileGrid g) =>
        RopeClimb.CentreColumn(k) == _col && g.Get(_col, RopeClimb.GrabRow(k)).Rope;

    /// <summary>Topmost rope row of the chain through <paramref name="from"/> (int.MinValue: no rope there).</summary>
    private int RopeTop(ITileGrid g, int from)
    {
        int r = from;
        if (!g.Get(_col, r).Rope)
        {
            // From just below (the grab row moves while climbing).
            int s = r;
            while (s <= from + 4 && !g.Get(_col, s).Rope) s++;
            if (s > from + 4) return int.MinValue;
            r = s;
        }
        int n = 0;
        while (g.Get(_col, r - 1).Rope && n++ < 4096) r--;
        return r;
    }

    private void Progress(float d)
    {
        if (d < _best - 0.05f)
        {
            _best = d;
            _stall = 0;
        }
        else _stall++;
    }

    private bool Stalled(PlayerKinematics k) => _stall > StallTicks;

    /// <summary>Exits tried (a jump that fell back past the exit grabs the rope again and tries once more).</summary>
    public const int MaxAttempts = 3;
    private int _attempts;

    /// <summary>Ticks the jump off the rope is held: the full jump to a stand above the hanging feet, a hop (~2 rows)
    /// to one level with them (a 3-tall tunnel off the shaft has no room above), a short one onto a platform below.</summary>
    private int JumpHold => _exit.Y < _hangFeet - 0.5f ? 15 : ExitBelow ? 3 : 2;

    private RideStatus GetOff(PlayerKinematics k, ITileGrid g, ref ControlIntent intent)
    {
        // A fresh jump press (nothing on the first tick so it counts as new), the exit's direction held.
        int dir = Math.Sign(_exit.X - _hang);
        _jumpTicks++;
        if (_jumpTicks == 1)
        {
            Lean(ref intent);
            return RideStatus.Running;
        }
        intent.Jump = _jumpTicks - 1 <= JumpHold;
        intent.Right = dir > 0 || (dir == 0 && _hang == _col);
        intent.Left = dir < 0 || (dir == 0 && _hang != _col);
        if (dir == 0) intent.Right = intent.Left = false;
        if (k.VelY != 0f)
        {
            _phase = 3;
            _stall = 0;
        }
        else if (_jumpTicks > 30) return Fail($"couldn't jump off the rope at row {(int)k.Y}");
        return RideStatus.Running;
    }

    private RideStatus Air(PlayerKinematics k, ITileGrid g, ref ControlIntent intent)
    {
        _jumpTicks++;
        intent.Jump = k.VelY < 0 && _jumpTicks - 1 <= JumpHold;
        // Fell back past the exit (a tunnel's mouth missed): grab the rope again before the long fall, try again.
        bool missed = k.VelY > 0.5f && k.Y > _exit.Y + 0.4f && !OffBottomExit(g);
        if (missed && RopeClimb.CentreColumn(k) == _col && g.Get(_col, RopeClimb.GrabRow(k)).Rope)
        {
            intent = default;
            intent.Up = true;
            if (++_attempts >= MaxAttempts) return Fail($"missed the stand at {_exit} jumping off the rope {_attempts} times");
            _phase = 1;
            _best = float.MaxValue;
            _stall = 0;
            return RideStatus.Running;
        }
        // Back on the rope, hanging still (the fall-rescue reflex caught the body on it after a jump that missed the
        // stand, or the jump never left it): ride on from here and jump again, like a fall caught above. Seen in game
        // (an old roped shaft at x4141): the walk kept steering in the air phase while the body hung on the rope until
        // "in the air too long", three move_to calls in a row.
        // (Hanging still for a while, no higher than it jumped from: a jump's apex or a bonk under a ceiling is not it.)
        _onRopeStill = _jumpTicks > JumpHold + 4 && Math.Abs(k.VelY) < 0.05f && Math.Abs(k.VelX) < 0.05f && k.Y > _hangFeet - 0.5f
                       && OnRopeColumn(k, g) && !(Math.Abs(k.Y - _exit.Y) < 0.6f && Math.Abs(k.X - Tx(_exit)) < 1f) ? _onRopeStill + 1 : 0;
        if (_onRopeStill >= OnRopeTicks)
        {
            _onRopeStill = 0;
            intent = default;
            if (++_attempts >= MaxAttempts) return Fail($"fell back onto the rope jumping off it toward {_exit} {_attempts} times");
            _phase = 1;
            _best = float.MaxValue;
            _stall = 0;
            return RideStatus.Running;
        }
        if (missed)
        {
            // Back over the rope.
            Steer(HangLeft(_col, _hang), k, ref intent);
            intent.Up = true;
        }
        else
        {
            float lo = _exit.X, hi = _exit.X + 2f - PlayerPhysics.HitboxWidth;
            if (k.X < lo) intent.Right = true;
            else if (k.X > hi) intent.Left = true;
            else Steer(Tx(_exit), k, ref intent);
        }
        if (++_stall > AirTicks) return Fail($"in the air too long getting off the rope (at row {(int)k.Y})");
        return RideStatus.Running;
    }

    /// <summary>The exit lies below the rope's reach (a fall off its bottom): no grabbing it again on the way.</summary>
    private bool OffBottomExit(ITileGrid g) => ExitBelow && !g.Get(_col, _exit.Y - 3).Rope && _exit.Y >= _hangFeet;

    private static void Steer(float target, PlayerKinematics k, ref ControlIntent intent)
    {
        float d = target - k.X;
        float want = Math.Clamp(d * 0.35f, -0.18f, 0.18f);
        if (Math.Abs(d) < 0.06f && Math.Abs(k.VelX) < 0.03f) return;
        if (k.VelX < want - 0.01f) intent.Right = true;
        else if (k.VelX > want + 0.01f) intent.Left = true;
    }
}
