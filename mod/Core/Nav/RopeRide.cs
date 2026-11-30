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
    private int _ticks, _stall, _jumpTicks;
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

    /// <summary>The bottom of the rope through <paramref name="rb"/> (its contiguous bottom) for a ride DOWN: gaps of at
    /// most <see cref="MaxGap"/> rows followed by more rope are crossed. Up a rope a gap ends the climb.</summary>
    public static int BottomAcrossGaps(Func<int, bool> ropeAt, int rb, int maxRows = 4096)
    {
        int start = rb;
        for (;;)
        {
            int gap = 1; // offset of the next rope tile: gap - 1 rows missing
            while (gap <= MaxGap + 1 && !ropeAt(rb + gap)) gap++;
            if (gap > MaxGap + 1 || gap == 1 || rb - start > maxRows) return rb;
            rb += gap;
            while (ropeAt(rb + 1) && rb - start <= maxRows) rb++;
        }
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
        return hang;
    }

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
        if (Failure != null) return RideStatus.Failed;
        _ticks++;
        bool floored = Floored(k, g);
        if (floored && _phase > 0 && _ticks > 2)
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
        if (!centred) Steer(HangLeft(_col, _hang), k, ref intent);
        bool onPlatform = floored && OnPlatform(k, g);
        bool goDown = _hangFeet > k.Y + 0.3f || (SlideDown(g) && _exit.Y > k.Y + 0.3f);
        if (ropeAtGrab) intent.Up = !(intent.Down = goDown && !onPlatform);
        else if (centred || !floored) intent.Down = !onPlatform;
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
        bool atTop = top != int.MinValue && target <= top + TopFeet + 0.01f && Math.Abs(k.Y - (top + TopFeet)) < 0.3f && still;
        if ((Math.Abs(dy) <= 0.25f && still) || atTop)
        {
            _phase = 2;
            _jumpTicks = 0;
            intent.Up = intent.Down = false;
            return RideStatus.Running;
        }
        return Stalled(k) ? Fail($"stopped riding the rope at row {(int)k.Y} (wanted {_hangFeet})") : RideStatus.Running;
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
