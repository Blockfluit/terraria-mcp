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
/// (<see cref="DashThreat"/>). <see cref="Punchers"/>: parts that punch straight at the player from afar (Golem's
/// fists): anticipated the same way with the punch's speed and reach (<see cref="DashThreat.Punch"/>).</summary>
public readonly record struct BossMoveInputs(
    PlayerKinematics Me, ITileGrid Grid, ArenaBounds? Arena, EnemyMotion Boss, IReadOnlyList<EnemyMotion>? Others,
    WeaponStyle Style, float ReachTiles, bool CanSeeBoss, bool LineOfSight,
    AttackStrategy Strategy = AttackStrategy.Auto, float KeepTiles = Strategies.DefaultKeepTiles, bool BackOff = false,
    bool? Spinning = null, float SpinGap = SpinnerDodge.DefaultSpinGap, bool Wall = false, FlightNow? Flight = null,
    IReadOnlyList<EnemyMotion>? Dashers = null, IReadOnlyList<EnemyMotion>? Punchers = null, MoveGoal? Goal = null);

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

    public void Reset()
    {
        _evasion.Reset();
        _kiter.Reset();
        _jumper.Reset();
        _spinner.Reset();
        _wall.Reset();
        _fly.Reset();
        _breakout.Reset();
        _jumperDodging = false;
    }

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
        // Flying, nothing underfoot is a step to fall from: only the arena's ends bound the plan in the air.
        bool airFree = flight != null && !me.OnGround;
        bool canL = leftOk && (safeL || airFree), canR = rightOk && (safeR || airFree);
        if (i.Wall) return WallTick(i, me, pcx, dist, leftOk, rightOk, safeL, safeR);
        if (flight is { } fl && i.Strategy == AttackStrategy.FlyKite && !JumperDodge.IsJumper(b))
            return FlyTick(i, me, stand, fl, dx, dist, leftOk, rightOk, safeL, safeR);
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
                    DropThrough.FloorBelow(i.Grid, me), near.Skip(1).Append(b).ToList(), leftOk, rightOk)); // never into the boss
                // Minions (Blue Slimes) are a nuisance; a jump or a drop to dodge one could put the player in the boss's path.
                return ed.Evading && !ed.Jump && !ed.Drop
                    ? Finish(i, me, ed.Dir, ed.Jump, ed.Drop, true, ed.Started, fire, dist, cornered, crossing)
                    : Finish(i, me, plan, false, false, false, false, fire, dist, cornered, crossing);
            }
        }

        // Climb to a platform row above when nothing threatens: up there, dropping through is one more way out.
        // Hold stands its ground (no climbing); a jumper jumps higher than a platform row.
        float dropFloor = DropThrough.FloorBelow(i.Grid, me);
        bool climb = i.Strategy != AttackStrategy.Hold && !jumper && !spinning && me.OnGround && !float.IsFinite(dropFloor)
                     && PlatformAbove(i.Grid, me) && !DashDetector.IsDash(me, b);

        if (flight is { } f2)
        {
            // Wings: the dodges may fly; the plan only jumps (holding the key while a jump rises, letting go once the
            // wings would take over: holding on flew 50-70 tiles up, out of the arena).
            bool hold = me.OnGround ? climb : me.VelY < 0f && !Flown(f2);
            bool hover = false;
            if (i.Goal != null)
            {
                hold = goalClimb && (f2.WingLeft > 0f || f2.RocketLeft > 0f || me.OnGround);
                hover = goalHover;
            }
            else if (i.Strategy != AttackStrategy.Hold && !spinning && _breakout.Plan(i.Arena, pcx, pcy, b) is { } bo)
            {
                plan = bo.Dir; // pinned at an end: fly past the boss
                hold = bo.Climb;
            }
            var fd = _evasion.Tick(new EvasionInputs(me, b, i.Style, plan, hold || hover, ContactPredictor.FloorBelow(i.Grid, me, FlightFloorDepth),
                safeL, safeR, dropFloor, WithDashes(me, i.Others, i.Dashers, i.Punchers), leftOk, rightOk, f2, hover));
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
                playerSpeed: MathF.Max(_phys.MaxRunSpeed, _phys.Flight?.SprintSpeed ?? 0f) / PlayerPhysics.TilePx);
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
        if (i.Arena is { } a && BrakeFor(a, me) is var brake && brake != 0) dir = brake;
        return new BossMoveDecision(dir, jump, drop, evading, started, fire, dist, cornered, crossing, Flying: flying, Hover: hover);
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
