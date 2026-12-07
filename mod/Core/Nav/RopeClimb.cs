using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

public enum RopeStatus { Running, Landed, Failed }

/// <summary>
/// Goes down a drop of any depth on a rope it hangs itself (vanilla Rope / Vine / Silk / Web Rope: one item per tile),
/// placing it one tile at a time below the rope's end while hanging on it. Per tick: kinematics + fair grid in, keys and
/// cursor out (the glue holds the rope item, or the pickaxe while <see cref="WantsPickaxe"/>).
///
/// Vanilla behaviour this relies on (measured in the engine, instance 2, <c>dev_controls</c>):
/// <list type="bullet">
/// <item>A rope tile is placed into any empty cell with a tile (solid block, platform or rope) beside, above or below
/// it, also overlapping the player's body (it is not solid). A rope hanging beside a floor edge is held by the edge.</item>
/// <item>Holding Down or Up grabs a rope when the hitbox centre's column holds rope at the row 8 px above the hitbox
/// top (<see cref="GrabRow"/>); the player then hangs beside it on the side it came from (from the left: hitbox left
/// edge at rope column + 0.25, from the right: column - 0.5), horizontal speed zeroed.</item>
/// <item>On the rope with nothing held the player hangs still (vertical speed decays within ~5 ticks); Down slides
/// down accelerating 0.1 px/tick² up to 10 px/tick; Up climbs at ~3-3.8 px/tick to the rope's top; the player leaves
/// the rope's bottom when the grab row passes it and then falls normally.</item>
/// <item>Fall damage counts only from leaving the rope: 41 rows down a rope and off its end took no damage.</item>
/// </list>
/// Fair play: a rope tile is only placed into a cell the grid knows is air (seen, or touching the body: in an unlit cave
/// the cell under the feet is known by touch, so the descent goes a tile at a time in the dark); it stops at the first
/// floor under the body (landed), or fails when lava / water / a hazard comes within <see cref="LiquidStopRows"/> rows
/// below (it hangs there: the caller decides), when the rope budget or <see cref="MaxRows"/> runs out, or when nothing
/// moves for <see cref="StallTicks"/> ticks.
/// </summary>
public sealed class RopeClimb
{
    /// <summary>Rows under the feet checked for lava / water before going lower ("stop 3 above lava").</summary>
    public const int LiquidStopRows = 3;
    public const int StallTicks = 240, DarkTicks = 90, GrabTicks = 120;
    /// <summary>Slide speed limit while more rope has to be placed (tiles/tick, 3.2 px): stops within a few px.</summary>
    private const float SlowSlide = 0.2f;

    private readonly int _col, _rigTop, _rigBottom, _srcY;
    private readonly int? _landY;
    private readonly int _maxRows;
    private readonly float _hangX;
    private readonly bool _grabWithUp;
    private readonly ReachSpec _reach;
    private readonly List<TilePoint> _dig;
    private int _phase; // 0 rig, 1 grab, 2 dig, 3 descend
    private int _grabTicks, _darkTicks, _stall, _bestRow = int.MinValue, _rb = int.MinValue;

    public string? Failure { get; private set; }
    /// <summary>The cursor points at a tile to mine (hold the pickaxe), not at one to place rope into.</summary>
    public bool WantsPickaxe { get; private set; }
    /// <summary>Placing or digging right now (not moving): callers' no-progress watchdogs should wait.</summary>
    public bool Working { get; private set; }
    public int MaxRows => _maxRows;
    public string Phase => _phase switch { 0 => "rigging the rope", 1 => "grabbing the rope", 2 => "digging out the floor", _ => "climbing down the rope" };

    /// <param name="col">The rope's column.</param>
    /// <param name="srcY">Feet row of the stand the descent starts from.</param>
    /// <param name="rigTop">Rope rows placed from the stand before grabbing: rigTop..rigBottom (only cells that are air).</param>
    /// <param name="landY">Known landing feet row (a planned step): ropes down to it, then slide. Null: down to the first
    /// floor that comes into view.</param>
    /// <param name="maxRows">Most rope rows below srcY (the rope budget).</param>
    /// <param name="hangX">Hitbox left edge (tiles) to steer to for the grab: the centre must be over the rope column.</param>
    /// <param name="grabWithUp">Grab standing still with Up (a shaft: the floor is dug out after the grab) instead of
    /// walking off an edge holding Down.</param>
    /// <param name="digFirst">Floor tiles to mine once hanging (a shaft's floor), before going down.</param>
    public RopeClimb(int col, int srcY, int rigTop, int rigBottom, int? landY, int maxRows, float hangX, bool grabWithUp,
        ReachSpec reach, IEnumerable<TilePoint>? digFirst = null)
    {
        _col = col;
        _srcY = srcY;
        _rigTop = rigTop;
        _rigBottom = rigBottom;
        _landY = landY;
        _maxRows = maxRows;
        _hangX = hangX;
        _grabWithUp = grabWithUp;
        _reach = reach;
        _dig = digFirst?.ToList() ?? new List<TilePoint>();
    }

    /// <summary>The row whose rope the hitbox centre grabs: 8 px above the hitbox top (k.Y = bottom / 16 - 1).</summary>
    public static int GrabRow(PlayerKinematics k) =>
        (int)MathF.Floor(k.Y + 1f - PlayerPhysics.HitboxHeightPx / 16f - 0.5f);

    public static int CentreColumn(PlayerKinematics k) => (int)MathF.Floor(k.X + PlayerPhysics.HitboxWidth / 2f);

    /// <summary>The hitbox centre is over a rope at the grab row in a column other than <paramref name="col"/>: Up or Down
    /// would grab that one.</summary>
    public static bool OtherRopeAtCentre(PlayerKinematics k, ITileGrid g, int col) =>
        CentreColumn(k) != col && g.Get(CentreColumn(k), GrabRow(k)).Rope;

    /// <summary>The hanging body's hitbox left edge for a rope in column <paramref name="col"/> reached moving in
    /// direction <paramref name="dir"/> (measured: from the left col + 0.25, from the right col - 0.5).</summary>
    public static float HangLeft(int col, int dir) => dir > 0 ? col + 0.25f : col - 0.5f;

    /// <summary>Lowest rope row of the chain in the rope column that starts at or above <paramref name="from"/>
    /// (int.MinValue: no rope there).</summary>
    public int RopeBottom(ITileGrid g, int from)
    {
        // Rope tiles above, out of touch in a dark cave, read as Unknown: the bottom found once is kept and only extended.
        if (_rb != int.MinValue)
        {
            while (g.Get(_col, _rb + 1).Rope && _rb - _srcY < _maxRows + 8) _rb++;
            return _rb;
        }
        int r = from;
        if (!g.Get(_col, r).Rope)
        {
            // The chain may start a little lower (the rig skipped solid cells).
            int s = r;
            while (s <= _rigBottom + 1 && !g.Get(_col, s).Rope) s++;
            if (s > _rigBottom + 1) return int.MinValue;
            r = s;
        }
        while (g.Get(_col, r + 1).Rope && r - _srcY < _maxRows + 8) r++;
        if (_phase >= 2) _rb = r; // hanging: from now on tracked
        return r;
    }

    /// <summary>The body already hangs on the rope in the column (a ride that stopped, a rope that ends over a drop):
    /// no rigging, no grab; the rope is hung on below its end from the hang and slid down (rigTop = the grab row).
    /// Seen in play: hanging on a rope that ended 25+ rows over the floor, nothing could go on down.</summary>
    public bool StartHanging { get; init; }
    private bool _started;

    public RopeStatus Tick(PlayerKinematics k, ITileGrid g, ref ControlIntent intent)
    {
        if (StartHanging && !_started)
        {
            _started = true;
            _phase = 3;
        }
        intent = default;
        WantsPickaxe = false;
        WantsPlatform = false;
        Working = false;
        if (Failure != null) return RopeStatus.Failed;
        if (_phase == 0) return Rig(k, g, ref intent);
        if (_phase == 1) return Grab(k, g, ref intent);
        if (_phase == 2) return Dig(k, g, ref intent);
        var st = Descend(k, g, ref intent);
        // Hanging on the rope's outer side (vanilla hangs on the side the player faces; a swing to the left turned
        // it): face right again, so the body hangs inside the caller's columns (a shaft's own two).
        if (st == RopeStatus.Running && StandCols is { } cols && _col == cols.From && k.X < cols.From - 0.2f && !intent.UseItem && !intent.Jump && _leaving == 0)
            intent.Right = true;
        return st;
    }

    private RopeStatus Fail(string why)
    {
        Failure = why;
        return RopeStatus.Failed;
    }

    private static bool Anchors(TileInfo t) => t.IsStandable || t.Rope;

    private bool Anchored(ITileGrid g, TilePoint p) =>
        Anchors(g.Get(p.X - 1, p.Y)) || Anchors(g.Get(p.X + 1, p.Y)) || Anchors(g.Get(p.X, p.Y - 1)) || Anchors(g.Get(p.X, p.Y + 1));

    private static bool FreeForRope(TileInfo t) => t.Kind == TileKind.Air && !t.Rope && !t.Occupied;

    private RopeStatus Rig(PlayerKinematics k, ITileGrid g, ref ControlIntent intent)
    {
        bool missing = false;
        for (int r = _rigTop; r <= _rigBottom; r++)
        {
            var p = new TilePoint(_col, r);
            var t = g.Get(p);
            // A puddle at the feet (dig_column's) takes a rope like air does.
            if (!FreeForRope(t) && !(t.Kind is TileKind.Water or TileKind.Honey && !t.Rope && !t.Occupied)) continue;
            missing = true;
            if (!Anchored(g, p) || !Reach.FromKinematics(k, p, _reach)) continue;
            intent.UseItem = true;
            intent.CursorTile = p;
            Working = true;
            if (++_stall > StallTicks) return Fail($"couldn't hang a rope at {p} (the game refused it)");
            return RopeStatus.Running;
        }
        if (missing && RopeBottom(g, _rigTop) == int.MinValue) return Fail($"no spot to hang a rope in column {_col} (rows {_rigTop}..{_rigBottom})");
        _stall = 0;
        _phase = 1;
        return Grab(k, g, ref intent);
    }

    private RopeStatus Grab(PlayerKinematics k, ITileGrid g, ref ControlIntent intent)
    {
        SteerTo(_hangX, k, ref intent);
        // Never while the centre is over another rope at the grab row: Up / Down grabs whatever rope is there (seen in
        // the fixture: at the foot of one rope, a descent down the next shaft's rope beside it pressed Down on the stand
        // and hung on the old rope's end again, 90 ticks, "stuck at RopeDown").
        bool other = OtherRopeAtCentre(k, g, _col);
        if (_grabWithUp) intent.Up = !other;
        else intent.Down = !other;
        bool onRopeColumn = CentreColumn(k) == _col && g.Get(_col, GrabRow(k)).Rope;
        bool hanging = onRopeColumn && Math.Abs(k.VelX) < 0.01f && Math.Abs(k.X - _hangX) < 0.6f;
        if (_grabWithUp ? hanging && ++_grabTicks >= 8 : onRopeColumn && (k.Y > _srcY + 0.05f || !k.OnGround))
        {
            _phase = _dig.Count > 0 ? 2 : 3;
            _grabTicks = 0;
            return RopeStatus.Running;
        }
        if (!_grabWithUp && k.Y > _srcY + 3f && !onRopeColumn) return Fail($"missed the rope in column {_col}");
        if (++_stall > GrabTicks + StallTicks / 2) return Fail($"couldn't grab the rope in column {_col}");
        return RopeStatus.Running;
    }

    /// <summary>Feet row to hang at while digging the floor out: just above the stand (the rig's top row + the
    /// measured 2.25), never higher. Holding Up all the time climbed an older rope above the rig (the same column of a
    /// shaft used before) out of the pickaxe's reach: "couldn't dig (x,y) while hanging on the rope" (seen in play).</summary>
    public float DigHangFeet => Math.Min(_srcY - 0.5f, _rigTop + RopeRide.TopFeet);

    private RopeStatus Dig(PlayerKinematics k, ITileGrid g, ref ControlIntent intent)
    {
        // Stay on the rope while the floor goes: nothing held hangs still; Up only to get back up to the dig height,
        // a little Down when an older rope above let the body climb past it.
        float hang = DigHangFeet;
        if (k.Y > hang + 0.25f) intent.Up = true;
        else if (k.Y < hang - 0.4f && k.VelY < 0.05f) intent.Down = true;
        foreach (var t in _dig)
        {
            if (!g.Get(t).IsStandable) continue;
            intent.UseItem = true;
            intent.CursorTile = t;
            WantsPickaxe = true;
            Working = true;
            if (++_stall > StallTicks * 2) return Fail($"couldn't dig {t} while hanging on the rope");
            return RopeStatus.Running;
        }
        _stall = 0;
        _phase = 3;
        return RopeStatus.Running;
    }

    private RopeStatus Descend(PlayerKinematics k, ITileGrid g, ref ControlIntent intent)
    {
        int x0 = (int)MathF.Floor(k.X), x1 = (int)MathF.Floor(k.X + PlayerPhysics.HitboxWidth - 0.01f);
        int feet = (int)MathF.Floor(k.Y + 1f - 1f / 16f);
        // On a floor: done.
        if (k.OnGround && Math.Abs(k.Y - MathF.Round(k.Y)) < 0.06f)
        {
            int fr = (int)MathF.Round(k.Y);
            for (int c = x0; c <= x1; c++)
            {
                // Not a wall column the hanging hitbox only clips (a full block at the feet's own row): its top under the
                // feet row is no floor (a hang beside a shaft wall with the feet on a row boundary read as landed).
                if (g.Get(c, fr) is { IsSolid: true, IsLowTop: false, Slope: TileSlope.None }) continue;
                if (g.Get(c, fr + 1).IsStandable && fr > _srcY) return RopeStatus.Landed;
            }
        }
        if (feet > _bestRow) { _bestRow = feet; _stall = 0; }
        else if (++_stall > StallTicks) return Fail($"stopped going down the rope at row {feet}");

        // A platform across the column just below (left in a shaft): off the rope above it and onto it. Sliding on with
        // Down would pass through it, off the rope's end and into whatever lies below.
        if (_leaving > 0)
        {
            // Jumped off the rope over a platform: nothing held until it lands (Down or Up would grab the rope again).
            _leaving--;
            Working = true;
            if (StandCols is { } onto) SteerTo(Math.Clamp(k.X, onto.From + 0.05f, onto.To + 1f - PlayerPhysics.HitboxWidth - 0.05f), k, ref intent);
            return RopeStatus.Running;
        }
        if (LandOnPlatforms && _stopWhy == null)
            for (int r = feet + 1; r <= feet + 2; r++)
                for (int c = x0; c <= x1; c++)
                    if (g.Get(c, r).Kind == TileKind.Platform)
                    {
                        intent.Jump = true;
                        _leaving = 75;
                        Working = true; // not a moment for the caller's own swings
                        return RopeStatus.Running;
                    }

        // Building the stand over lava already (StopAbove): keep at it until landed on it (the platforms just placed
        // would otherwise hide the lava from the check below and the rope went on into it).
        if (_stopWhy != null) return StopAbove(k, g, ref intent, x0, x1, feet, _stopWhy);
        // Lava, water or a hazard right below: stop here, hanging (stopping above lava, not in it).
        for (int r = feet + 1; r <= feet + LiquidStopRows; r++)
            for (int c = Math.Min(x0, _col); c <= Math.Max(x1, _col); c++)
            {
                var kind = g.Get(c, r).Kind;
                if (kind is TileKind.Solid or TileKind.Platform) goto checkedLiquid;
                // Never past a cell that is not in view: in a dark cave water glimpsed further down is not the
                // surface (the rows between may hold water too); the surface is found by touch, a row at a time.
                if (kind == TileKind.Unknown) goto checkedLiquid;
                if (kind == TileKind.Lava) return StopAbove(k, g, ref intent, x0, x1, feet, $"lava at ({c},{r}) below the rope");
                if (kind is TileKind.Water or TileKind.Honey) return StopAbove(k, g, ref intent, x0, x1, feet, $"liquid at ({c},{r}) below the rope");
                if (kind == TileKind.Hazard) return StopAbove(k, g, ref intent, x0, x1, feet, $"hazard at ({c},{r}) below the rope");
            }
        checkedLiquid:

        int rb = RopeBottom(g, _rigTop);
        if (rb == int.MinValue) return Fail($"the rope in column {_col} is gone");
        bool slideAll = _landY is int ly && rb >= ly;
        var next = new TilePoint(_col, rb + 1);
        var nt = g.Get(next);
        if (!slideAll && nt.IsStandable) slideAll = true; // the rope reaches the floor
        if (slideAll)
        {
            // A landing on a platform (a stop left in an old shaft): Down would drop through it and slide on past the
            // planned stand (seen in the fixture: a RopeDown to a platform stop 80 rows down went on to the rope's end).
            // Slide to just above it, then hang still there: the stand the next step starts from.
            if (_landY is int pl && PlatformUnder(g, x0, x1, pl))
            {
                float stop = Math.Max(0f, k.VelY) * (0.7f / 0.3f);
                if (Math.Abs(k.Y - pl) < 0.3f && Math.Abs(k.VelY) < 0.02f) return RopeStatus.Landed;
                if (k.Y > pl + 0.25f) intent.Up = true;
                else if (k.Y + stop < pl - 0.05f) intent.Down = true;
                return RopeStatus.Running;
            }
            intent.Down = true;
            return RopeStatus.Running;
        }
        if (rb + 1 - _srcY > _maxRows) return Fail($"rope ran out {rb - _srcY} rows down (no floor in view)");
        if (nt.Kind == TileKind.Unknown)
        {
            // Not seen yet: get the feet down to it (touch reveals the cell under the feet), else wait for light.
            if (GrabRow(k) + 1 < rb && k.VelY < SlowSlide) intent.Down = true;
            else if (++_darkTicks > DarkTicks) return Fail($"too dark to see {next} below the rope");
            return RopeStatus.Running;
        }
        _darkTicks = 0;
        // A torch in the rope's column (a walk lit the shaft there): one swing breaks it, then the rope goes on.
        if (nt is { Torch: true, Protected: false })
        {
            if (Reach.FromKinematics(k, next, _reach) && Math.Abs(k.VelY) < 0.12f)
            {
                intent.UseItem = true;
                intent.CursorTile = next;
                WantsPickaxe = true;
                Working = true;
                if (++_torchTicks > StallTicks) return Fail($"couldn't break the torch at {next} under the rope");
                return RopeStatus.Running;
            }
            intent.Down = k.VelY < SlowSlide && k.Y + 1f - PlayerPhysics.HitboxHeightPx / 16f - 0.5f + Math.Max(0f, k.VelY) * 6f < rb + 0.4f;
            return RopeStatus.Running;
        }
        if (!FreeForRope(nt))
        {
            // Liquid right under the rope's end: slide on to just above it (the check above then stops over it and
            // builds the stand); the rope was hung ahead of the feet, so the feet may still be many rows up.
            if (nt.Kind is TileKind.Water or TileKind.Honey or TileKind.Lava && PlatformsOk && feet + LiquidStopRows < next.Y)
            {
                intent.Down = k.VelY < SlowSlide && GrabRow(k) < rb;
                return RopeStatus.Running;
            }
            // Liquid, a hazard or furniture in the rope's column: hang here.
            return Fail($"can't hang the rope on through {next} ({nt.Kind})");
        }
        if (Reach.FromKinematics(k, next, _reach) && Math.Abs(k.VelY) < 0.12f)
        {
            intent.UseItem = true;
            intent.CursorTile = next;
            Working = true;
            return RopeStatus.Running;
        }
        // Slide toward the rope's end, slowly, never past it (the grab row must stay on rope).
        float grabAhead = k.Y + 1f - PlayerPhysics.HitboxHeightPx / 16f - 0.5f + Math.Max(0f, k.VelY) * 6f;
        intent.Down = k.VelY < SlowSlide && grabAhead < rb + 0.4f;
        return RopeStatus.Running;
    }

    /// <summary>The body columns' floor under feet row <paramref name="y"/> is a platform (no block).</summary>
    private static bool PlatformUnder(ITileGrid g, int x0, int x1, int y)
    {
        bool plat = false;
        for (int c = x0; c <= x1; c++)
        {
            var t = g.Get(c, y + 1);
            if (t.IsSolid) return false;
            plat |= t.Kind == TileKind.Platform;
        }
        return plat;
    }

    /// <summary>
    /// Lava (water, a hazard) a few rows under the hanging body: with platforms (<see cref="PlatformsOk"/>), place one
    /// under each body column (a rope beside it anchors it), then jump off the rope and land on them: a stand over the
    /// lava the walks bridge on from. Without: fail, hanging there.
    /// </summary>
    private RopeStatus StopAbove(PlayerKinematics k, ITileGrid g, ref ControlIntent intent, int x0, int x1, int feet, string why)
    {
        if (!PlatformsOk) return Fail(why);
        _stopWhy = why;
        _stall = 0;
        if (++_stopTicks > StallTicks * 3) return Fail(why + " (couldn't place platforms to stand on)");
        // The stand's columns: under the hanging body, or the caller's (a shaft's own columns: hanging on the rope's
        // outer side in a cave, a stand under the body would be beside the column, over the lake).
        if (StandCols is { } sc) { x0 = sc.From; x1 = sc.To; }
        int rb = RopeBottom(g, _rigTop);
        if (_jumpTicks == 0)
        {
            // Everything from rest, on the cells touching the body (known in the dark too): the body slides a row or
            // two after the stop begins, and a stand placed by where it was ended in the liquid or out of view
            // ("no spot for a platform": dig_column over a dark cave lake).
            if (Math.Abs(k.VelY) > 0.01f) return RopeStatus.Running;
            // The row under the feet holds the liquid already (it was only seen on touching it): up a row.
            for (int c = x0; c <= x1; c++)
                if (g.Get(c, feet + 1).Kind is TileKind.Water or TileKind.Honey or TileKind.Lava or TileKind.Hazard)
                {
                    intent.Up = true;
                    return RopeStatus.Running;
                }
            // The rope ends above the feet (it is grabbed 8 px over the hitbox): hang it on down to the row under the
            // feet first, so the platform beside it has something to attach to (engine
            // 101-underworld-roof-deep-lava-sea: the rope stopped 3 rows above the lava sea).
            if (rb != int.MinValue && rb < feet + 1)
            {
                var ext = new TilePoint(_col, rb + 1);
                if (FreeForRope(g.Get(ext)) && Reach.FromKinematics(k, ext, _reach))
                {
                    intent.UseItem = true;
                    intent.CursorTile = ext;
                    Working = true;
                    return RopeStatus.Running;
                }
            }
            bool stand = false;
            for (int c = x0; c <= x1; c++)
            {
                var cell = new TilePoint(c, feet + 1);
                var t = g.Get(cell);
                if (t.IsStandable) { stand = true; continue; }
                if (!FreeForRope(t) || !Anchored(g, cell) && !(c != x0 && g.Get(x0, feet + 1).IsStandable)) continue;
                intent.UseItem = true;
                intent.CursorTile = cell;
                WantsPlatform = true;
                Working = true;
                return RopeStatus.Running;
            }
            if (!stand)
                return Fail(why + $" (no spot for a platform in row {feet + 1}: {string.Join(", ", Enumerable.Range(x0, x1 - x0 + 1).Select(c => $"{c}={g.Get(c, feet + 1).Kind}{(g.Get(c, feet + 1).Rope ? "/rope" : "")}"))}; rope to row {rb})");
        }
        // Off the rope onto them: a fresh jump press, then nothing held (Down would drop through, and either key grabs
        // the rope again); once more after a while if it still hangs.
        intent.Jump = _jumpTicks++ % 90 < 2;
        if (StandCols is { } into && _jumpTicks % 90 > 2)
        {
            // Over the stand: the hitbox inside the caller's columns.
            float want = Math.Clamp(k.X, into.From + 0.05f, into.To + 1f - PlayerPhysics.HitboxWidth - 0.05f);
            SteerTo(want, k, ref intent);
        }
        return RopeStatus.Running;
    }

    /// <summary>A platform under the sliding body is a floor to get off the rope onto (dig_column / clear_column: it
    /// is mined from there), not something to slide through.</summary>
    public bool LandOnPlatforms { get; init; }
    /// <summary>Jumping off the rope onto a stand right below (a platform across the shaft, the stand built over
    /// liquid): a short drop by design, not a fall for a rescue reflex to catch.</summary>
    public bool Leaving => _leaving > 0 || (_stopWhy != null && _jumpTicks > 0);
    /// <summary>Columns the stand over liquid is built in and landed on (default: under the hanging body).</summary>
    public (int From, int To)? StandCols { get; init; }
    private int _leaving;

    /// <summary>The glue holds platforms: on lava / water below, <see cref="StopAbove"/> builds a stand.</summary>
    public bool PlatformsOk { get; init; }
    /// <summary>The cursor points at a cell to put a platform into (hold a platform).</summary>
    public bool WantsPlatform { get; private set; }
    private int _stopTicks, _jumpTicks, _torchTicks;
    private string? _stopWhy;

    /// <summary>Steer the hitbox left edge to <paramref name="target"/> at walking pace (a tile in ~6 ticks).</summary>
    private static void SteerTo(float target, PlayerKinematics k, ref ControlIntent intent)
    {
        float d = target - k.X;
        float want = Math.Clamp(d * 0.35f, -0.12f, 0.12f);
        if (Math.Abs(d) < 0.04f && Math.Abs(k.VelX) < 0.02f) return;
        if (k.VelX < want - 0.01f) intent.Right = true;
        else if (k.VelX > want + 0.01f) intent.Left = true;
    }
}
