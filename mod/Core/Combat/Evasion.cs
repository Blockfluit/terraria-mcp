using System.Text.Json.Serialization;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Combat;

/// <summary>
/// An enemy's hitbox and motion, in tiles and tiles/tick (y down). <see cref="Gravity"/> is its fall acceleration in
/// tiles/tick² (0 for flyers); <see cref="MaxFall"/> caps its fall speed. <see cref="GroundFriction"/>: the factor its
/// horizontal speed is multiplied by each tick it rests on the floor (1 = keeps sliding; slimes and King Slime 0.8).
/// <see cref="MoveTicks"/>: it keeps its velocity this many ticks, then slows by <see cref="DashSlow"/> a tick (a dash
/// that ends; default: forever). <see cref="Growth"/>: its speed is multiplied by this each tick (a Demon Sickle
/// speeding up along its line, 0.2 → 12 px/tick), up to <see cref="MaxSpeedTiles"/>; 1 = steady.
/// <see cref="Bounce"/>: landing faster than <see cref="BounceMinFall"/> it bounces back up with this share of its fall
/// speed (Plantera's Thorn Ball: 0.9) instead of stopping on the floor; 0 = lands.
/// <see cref="Homing"/>: a homing shot's speed (tiles/tick; 0 = flies on): each tick its velocity turns toward the
/// player's centre as vanilla's AI 107 does, v = (v × (<see cref="HomingInertia"/> − 1) + dir × speed) / inertia, except
/// within <see cref="HomingStopTiles"/> (the Nebula Sphere: 5 px/tick, inertia 10, through blocks, 7 s; 1.4.4 source).
/// <see cref="Lunge"/>: it walks on as given, then lunges at the player (<see cref="Combat.Lunge"/>).
/// </summary>
public readonly record struct EnemyMotion(float CX, float CY, float HalfW, float HalfH, float VX, float VY,
    float Gravity = 0f, float MaxFall = 10f / 16f, float GroundFriction = 1f, int MoveTicks = int.MaxValue, float Growth = 1f,
    float Bounce = 0f, float Homing = 0f, int HomingInertia = 10, Lunge? Lunge = null, bool Heavy = false)
{
    /// <summary>Within this many tiles (centre to centre) a homing shot stops turning (vanilla AI 107: 40 px).</summary>
    public const float HomingStopTiles = 2.5f;

    /// <summary>The velocity one tick on for a shot at (<paramref name="ex"/>, <paramref name="ey"/>) homing on
    /// (<paramref name="tx"/>, <paramref name="ty"/>) (unchanged when <see cref="Homing"/> is 0).</summary>
    public (float VX, float VY) Home(float vx, float vy, float ex, float ey, float tx, float ty)
    {
        float dx = tx - ex, dy = ty - ey, d = MathF.Sqrt(dx * dx + dy * dy);
        if (Homing <= 0f || d <= HomingStopTiles) return (vx, vy);
        int k = Math.Max(1, HomingInertia);
        return ((vx * (k - 1) + dx / d * Homing) / k, (vy * (k - 1) + dy / d * Homing) / k);
    }

    public const float DashSlow = 0.9f;

    /// <summary>Slower landings than this (tiles/tick; vanilla's Thorn Ball: 3 px/tick) don't bounce: it rolls.</summary>
    public const float BounceMinFall = 3f / 16f;

    /// <summary>Vertical speed after touching the floor while falling at <paramref name="vy"/>: bounced up, or 0 (landed).</summary>
    public static float Land(float vy, float bounce) => bounce > 0f && vy > BounceMinFall ? -vy * bounce : 0f;

    /// <summary>A speeding-up shot is forecast up to this speed (tiles/tick; 16 px/tick, about the fastest
    /// vanilla hostile shots).</summary>
    public const float MaxSpeedTiles = 1f;

    /// <summary>The velocity one tick on under <see cref="Growth"/> (unchanged when steady).</summary>
    public static (float VX, float VY) Grow(float vx, float vy, float growth)
    {
        if (growth == 1f) return (vx, vy);
        float sp = MathF.Sqrt(vx * vx + vy * vy);
        float k = sp * growth > MaxSpeedTiles ? (sp > 0f ? MathF.Max(1f, MaxSpeedTiles / sp) : 1f) : growth;
        return (vx * k, vy * k);
    }
}

/// <summary>A lunge an enemy is about to make: on tick <see cref="At"/> (1 = the next tick) it leaps at
/// <see cref="Speed"/> tiles/tick at the player's head as it is then (the top of the hitbox, <see cref="AimUp"/> tiles
/// higher, plus <see cref="AimUpPerDx"/> × the horizontal distance: a lob), then falls under its gravity; landed, its
/// horizontal speed shrinks by <see cref="LandFriction"/> a tick. Aimed in the forecast at the simulated player, so a
/// maneuver started before the lunge changes where it goes, as in the game. 1.4.4 source: a Selenian (AI_003 type
/// 419) winds up 6 ticks and leaps at 16 px/tick at 30 px over the head; a Sroller (AI_039) curls 30 ticks and rolls
/// at 16 px/tick at the head, 0.2 × dx higher.</summary>
public readonly record struct Lunge(int At, float Speed, float AimUp, float AimUpPerDx = 0f, float LandFriction = 1f)
{
    /// <summary>The lunge's velocity from the enemy's centre (<paramref name="ex"/>, <paramref name="ey"/>) at a player
    /// whose hitbox is centred on <paramref name="pcx"/> with its top at <paramref name="ptop"/>.</summary>
    public (float VX, float VY) Aim(float ex, float ey, float pcx, float ptop)
    {
        float dx = pcx - ex, dy = ptop - AimUp - AimUpPerDx * MathF.Abs(dx) - ey, d = MathF.Sqrt(dx * dx + dy * dy);
        return d < 1e-4f ? (0f, -Speed) : (dx / d * Speed, dy / d * Speed);
    }
}

/// <summary>One way to move for the next fraction of a second: run left/right/stand, with or without a jump, or
/// dropping through the platform underfoot (<see cref="Drop"/>: hold Down, fall to the next floor below).
/// With flight (<see cref="PlayerPhysics.Flight"/> and a <see cref="FlightNow"/> given to the predictor) the jump key
/// is held for the whole maneuver: <see cref="Jump"/> on the ground jumps and flies on, in the air it flies (or glides);
/// <see cref="Hover"/> holds it only while falling (keeps the height); neither in the air = let go and fall.
/// <see cref="Delay"/>: stand still (no keys) this many ticks first, then do it (a jump timed for a shot still far off).</summary>
public readonly record struct Maneuver(int Dir, bool Jump, bool Drop = false, bool Hover = false, int Delay = 0);

/// <summary>How a maneuver turns out against an enemy: the first tick its hitbox touches ours (null = never within the
/// horizon) and the smallest gap between the two boxes (tiles, negative = overlap).</summary>
public readonly record struct ContactForecast(int? FirstContactTick, float MinGap)
{
    public bool Contact => FirstContactTick != null;
}

/// <summary>A <see cref="ContactForecast"/> plus where both ended up (centres, tiles) at the horizon or the first
/// contact.</summary>
public readonly record struct ContactTrace(ContactForecast Forecast, float PlayerCX, float EnemyCX, float EnemyCY,
    float PlayerVX = 0f);

/// <summary>
/// Predicts whether the player and an enemy will touch over the next ticks, for a given maneuver. Deliberately simple
/// and generic (nothing type-specific): the enemy continues on its current velocity (plus gravity, never sinking
/// below the player's floor if it started above it); the player follows vanilla run/jump physics
/// (<see cref="PlayerPhysics"/>) on a flat floor at <c>floorBottom</c> (the floor's top edge, in tiles).
/// </summary>
public static class ContactPredictor
{
    /// <summary>Hitboxes closer than this (tiles) count as touching: Terraria's contact damage uses a slightly
    /// inflated box, and our prediction is approximate.</summary>
    public const float ContactMargin = 0.25f;

    private const float HalfW = PlayerPhysics.HitboxWidthPx / 32f, HalfH = PlayerPhysics.HitboxHeightPx / 32f;

    /// <param name="jumpLeft">Ticks of a jump already under way that the held jump key still sustains (vanilla
    /// keeps velocity.Y at -jumpSpeed for up to jumpHeight ticks while the key is held).</param>
    /// <param name="space">The walls and ceiling around the body (<see cref="BodySpace.Scan"/>): a jump stops at the
    /// ceiling (vanilla zeroes the rise when the head bumps), steps stop at the walls. Default: open air.</param>
    public static ContactForecast Forecast(in PlayerKinematics me, in EnemyMotion e, Maneuver m, float floorBottom,
        PlayerPhysics phys, int horizonTicks, int jumpLeft = 0, FlightNow? flight = null, BodySpace space = default) =>
        Trace(me, e, m, floorBottom, phys, horizonTicks, jumpLeft, space.MinLeftOrOpen, space.MaxRightOrOpen, flight,
            space.CeilingOrOpen).Forecast;

    /// <summary><see cref="Forecast"/> that also reports the end positions. <paramref name="minLeft"/>/<paramref name="maxRight"/>
    /// (tiles): the player's hitbox stops at these edges (an arena's ends); the enemy is unbounded.</summary>
    public static ContactTrace Trace(in PlayerKinematics me, in EnemyMotion e, Maneuver m, float floorBottom,
        PlayerPhysics phys, int horizonTicks, int jumpLeft = 0,
        float minLeft = float.NegativeInfinity, float maxRight = float.PositiveInfinity, FlightNow? flight = null,
        float ceiling = float.NegativeInfinity)
    {
        if (phys.Flight != null && flight is { } fl && !phys.Distorted)
            return TraceFlight(me, e, m, floorBottom, phys, horizonTicks, jumpLeft, minLeft, maxRight, fl);
        float px = me.X + HalfW, bottom = me.Y + 1f, vx = me.VelX, vy = me.VelY;
        float accel = phys.RunAcceleration / 16f, max = phys.MaxRunSpeed / 16f, slow = phys.RunSlowdown / 16f;
        float g = phys.Gravity / 16f, maxFall = phys.MaxFallSpeed / 16f, js = phys.JumpSpeed / 16f;
        bool onGround = me.OnGround;
        if (onGround || me.VelY >= 0f) jumpLeft = 0;

        float ex = e.CX, ey = e.CY, evx = e.VX, evy = e.VY, friction = e.GroundFriction;
        bool clampEnemy = e.Gravity > 0f && e.CY + e.HalfH <= floorBottom + 0.01f;

        float minGap = Gap(px, bottom - HalfH, ex, ey, e);
        if (minGap < ContactMargin) return new ContactTrace(new ContactForecast(0, minGap), px, ex, ey, vx);
        bool enemyGrounded = clampEnemy && MathF.Abs(evy) < 0.001f && ey + e.HalfH >= floorBottom - 0.01f;
        for (int t = 1; t <= horizonTicks; t++)
        {
            bool waiting = t <= m.Delay;
            vx = Run(vx, waiting ? 0 : m.Dir, onGround, accel, max, slow);
            if (m.Jump && t == m.Delay + 1 && onGround)
            {
                vy = -js;
                jumpLeft = phys.JumpHeight;
            }
            else if (jumpLeft > 0)
            {
                vy = -js;
                jumpLeft--;
            }
            vy = phys.Distorted ? vy * 0.8f + PlayerPhysics.DistortedPull(px) * 0.2f : Math.Min(vy + g, maxFall);
            px += vx;
            if (px - HalfW < minLeft) { px = minLeft + HalfW; vx = 0f; }
            else if (px + HalfW > maxRight) { px = maxRight - HalfW; vx = 0f; }
            bottom += vy;
            if (vy < 0f && bottom - 2f * HalfH < ceiling)
            {
                // The head bumps the ceiling: vanilla ends the jump (velocity.Y = 0, the held key no longer lifts).
                bottom = ceiling + 2f * HalfH;
                vy = 0f;
                jumpLeft = 0;
            }
            onGround = false;
            if (vy > 0f && bottom >= floorBottom && me.Y + 1f <= floorBottom + 0.01f)
            {
                bottom = floorBottom;
                vy = 0f;
                onGround = true;
            }

            if (e.Lunge is { } lg && t == lg.At)
            {
                (evx, evy) = lg.Aim(ex, ey, px, bottom - 2f * HalfH);
                friction = lg.LandFriction;
                enemyGrounded = false;
            }
            if (t > e.MoveTicks) { evx *= EnemyMotion.DashSlow; evy *= EnemyMotion.DashSlow; }
            if (e.Growth != 1f) (evx, evy) = EnemyMotion.Grow(evx, evy, e.Growth);
            if (e.Homing > 0f) (evx, evy) = e.Home(evx, evy, ex, ey, px, bottom - HalfH);
            if (enemyGrounded) evx *= friction;
            else evy = Math.Min(evy + e.Gravity, e.Gravity > 0f ? Math.Max(e.MaxFall, evy) : float.MaxValue);
            ex += evx;
            ey += evy;
            if (clampEnemy && ey + e.HalfH > floorBottom)
            {
                ey = floorBottom - e.HalfH;
                evy = EnemyMotion.Land(evy, e.Bounce);
                enemyGrounded = evy == 0f;
            }

            float gap = Gap(px, bottom - HalfH, ex, ey, e);
            minGap = Math.Min(minGap, gap);
            if (gap < ContactMargin) return new ContactTrace(new ContactForecast(t, minGap), px, ex, ey, vx);
        }
        return new ContactTrace(new ContactForecast(null, minGap), px, ex, ey, vx);
    }

    /// <summary><see cref="Trace"/> with wings / rocket boots / run boots (<see cref="FlightMath"/>): the jump key is
    /// held per <see cref="Maneuver"/> (a jump's sustain ends when it is let go), flight time runs down while flying
    /// and refills on landing, horizontal speed goes up to the sprint / air speed.</summary>
    private static ContactTrace TraceFlight(in PlayerKinematics me, in EnemyMotion e, Maneuver m, float floorBottom,
        PlayerPhysics phys, int horizonTicks, int jumpLeft, float minLeft, float maxRight, FlightNow fl)
    {
        var f = phys.Flight!;
        float px = me.X + HalfW, bottom = me.Y + 1f, vx = me.VelX * 16f;
        var body = new FlightBody(me.VelY * 16f, me.OnGround, fl, jumpLeft);

        float ex = e.CX, ey = e.CY, evx = e.VX, evy = e.VY, friction = e.GroundFriction;
        bool clampEnemy = e.Gravity > 0f && e.CY + e.HalfH <= floorBottom + 0.01f;

        float minGap = Gap(px, bottom - HalfH, ex, ey, e);
        if (minGap < ContactMargin) return new ContactTrace(new ContactForecast(0, minGap), px, ex, ey, vx / 16f);
        bool enemyGrounded = clampEnemy && MathF.Abs(evy) < 0.001f && ey + e.HalfH >= floorBottom - 0.01f;
        for (int t = 1; t <= horizonTicks; t++)
        {
            bool hold = m.Hover ? !body.OnGround && FlightMath.HoverHold(body.Vy) : m.Jump;
            vx = FlightMath.StepVx(vx, m.Dir, body.OnGround, phys);
            FlightMath.StepVertical(ref body, hold, f, phys);
            px += vx / 16f;
            if (px - HalfW < minLeft) { px = minLeft + HalfW; vx = 0f; }
            else if (px + HalfW > maxRight) { px = maxRight - HalfW; vx = 0f; }
            bottom += body.Vy / 16f;
            body.OnGround = false;
            if (body.Vy > 0f && bottom >= floorBottom && me.Y + 1f <= floorBottom + 0.01f)
            {
                bottom = floorBottom;
                body.Land(f);
            }
            else if (body.Vy == 0f && bottom >= floorBottom - 0.001f) body.OnGround = true;

            if (e.Lunge is { } lg && t == lg.At)
            {
                (evx, evy) = lg.Aim(ex, ey, px, bottom - 2f * HalfH);
                friction = lg.LandFriction;
                enemyGrounded = false;
            }
            if (t > e.MoveTicks) { evx *= EnemyMotion.DashSlow; evy *= EnemyMotion.DashSlow; }
            if (e.Growth != 1f) (evx, evy) = EnemyMotion.Grow(evx, evy, e.Growth);
            if (e.Homing > 0f) (evx, evy) = e.Home(evx, evy, ex, ey, px, bottom - HalfH);
            if (enemyGrounded) evx *= friction;
            else evy = Math.Min(evy + e.Gravity, e.Gravity > 0f ? Math.Max(e.MaxFall, evy) : float.MaxValue);
            ex += evx;
            ey += evy;
            if (clampEnemy && ey + e.HalfH > floorBottom)
            {
                ey = floorBottom - e.HalfH;
                evy = EnemyMotion.Land(evy, e.Bounce);
                enemyGrounded = evy == 0f;
            }

            float gap = Gap(px, bottom - HalfH, ex, ey, e);
            minGap = Math.Min(minGap, gap);
            if (gap < ContactMargin) return new ContactTrace(new ContactForecast(t, minGap), px, ex, ey, vx / 16f);
        }
        return new ContactTrace(new ContactForecast(null, minGap), px, ex, ey, vx / 16f);
    }

    /// <summary>Vanilla HorizontalMovement in tiles/tick: dir +1/-1 runs, 0 slows down (half as fast in the air).</summary>
    public static float Run(float vx, int dir, bool onGround, float accel, float max, float slow)
    {
        if (dir != 0)
        {
            float v = vx * dir; // speed along dir
            if (v < max)
            {
                if (v < -slow) v += slow;
                v += accel;
            }
            else
            {
                float s = onGround ? slow : slow * 0.5f;
                v = v > s ? v - s : 0f;
            }
            return v * dir;
        }
        float f = onGround ? slow : slow * 0.5f;
        return vx > f ? vx - f : vx < -f ? vx + f : 0f;
    }

    /// <summary>Box gap: the larger of the horizontal and vertical separations (negative when overlapping).</summary>
    private static float Gap(float px, float py, float ex, float ey, in EnemyMotion e) =>
        Math.Max(Math.Abs(px - ex) - HalfW - e.HalfW, Math.Abs(py - ey) - HalfH - e.HalfH);

    /// <summary>The top edge (tiles) of the first floor at or below the player's feet, scanning
    /// <paramref name="maxDepth"/> rows below the player's hitbox columns; +∞ if none.</summary>
    public static float FloorBelow(ITileGrid g, in PlayerKinematics me, int maxDepth = 12)
    {
        int x0 = (int)MathF.Floor(me.X), x1 = (int)MathF.Floor(me.X + PlayerPhysics.HitboxWidth - 0.001f);
        int start = (int)MathF.Floor(me.Y) + 1;
        for (int y = start; y <= start + maxDepth; y++)
            for (int x = x0; x <= x1; x++)
                if (g.Get(x, y).IsStandable) return y;
        return float.PositiveInfinity;
    }
}

/// <summary>
/// The room around the player's body for a dodge forecast (tiles, y down): <see cref="Ceiling"/> = the bottom edge of
/// the lowest solid tile above the head (a jump stops there), <see cref="MinLeft"/>/<see cref="MaxRight"/> = the walls
/// the hitbox can't pass (a column whose upper body rows are solid; a 1-tile step is climbed). default (not
/// <see cref="Known"/>) = open air. In a 3-high corridor a jump gains nothing, so the dodge steps back or stands instead.
/// Ground runs only (the flight forecast ignores it).
/// </summary>
/// <see cref="SpikesOver"/>: spikes over the head within <see cref="ScanUp"/> rows (no solid tile between): a dodge hop
/// would bonk into them (temple Wooden Spikes, 80 a touch; engine 258-temple-spikes-attack), so no hops.
public readonly record struct BodySpace(float Ceiling, float MinLeft, float MaxRight, bool Known = true, bool SpikesOver = false)
{
    public const int ScanUp = 8, ScanSide = 12;

    public float CeilingOrOpen => Known ? Ceiling : float.NegativeInfinity;
    public float MinLeftOrOpen => Known ? MinLeft : float.NegativeInfinity;
    public float MaxRightOrOpen => Known ? MaxRight : float.PositiveInfinity;

    /// <summary>Free rows between the top of a body whose feet are at <paramref name="bottom"/> (tiles) and the
    /// ceiling; null when no ceiling is known within <see cref="ScanUp"/> rows.</summary>
    public float? Headroom(float bottom) =>
        Known && float.IsFinite(Ceiling) ? bottom - PlayerPhysics.HitboxHeightPx / 16f - Ceiling : null;

    public static readonly BodySpace Open = new(float.NegativeInfinity, float.NegativeInfinity, float.PositiveInfinity);

    /// <summary>Head room (up to <see cref="ScanUp"/> rows above the head, over the hitbox's columns) and the nearest
    /// walls (up to <see cref="ScanSide"/> columns each way) at the body's upper two rows, where the player stands now.</summary>
    public static BodySpace Scan(ITileGrid g, in PlayerKinematics me)
    {
        int x0 = (int)MathF.Floor(me.X), x1 = (int)MathF.Floor(me.X + PlayerPhysics.HitboxWidth - 0.001f);
        float bottom = me.Y + 1f;
        int headRow = (int)MathF.Floor(bottom - PlayerPhysics.HitboxHeightPx / 16f + 0.001f);
        float ceiling = float.NegativeInfinity;
        bool spikes = false;
        for (int y = headRow - 1; y >= headRow - ScanUp && float.IsNegativeInfinity(ceiling) && !spikes; y--)
            for (int x = x0; x <= x1; x++)
            {
                var t = g.Get(x, y);
                if (Gather.HotRisk.IsSpike(t)) spikes = true;
                if (t.IsSolid) { ceiling = y + 1; break; }
            }
        int r0 = (int)MathF.Floor(bottom - 0.001f) - 1, r1 = r0 - 1; // the two rows above the feet row
        bool Wall(int x) => g.Get(x, r0).IsSolid || g.Get(x, r1).IsSolid;
        float minLeft = float.NegativeInfinity, maxRight = float.PositiveInfinity;
        for (int x = x0 - 1; x >= x0 - ScanSide; x--)
            if (Wall(x)) { minLeft = x + 1; break; }
        for (int x = x1 + 1; x <= x1 + ScanSide; x++)
            if (Wall(x)) { maxRight = x; break; }
        return new BodySpace(ceiling, minLeft, maxRight, SpikesOver: spikes);
    }
}

/// <summary>Inputs for one <see cref="Evasion"/> tick. <see cref="PlanDir"/>/<see cref="PlanJump"/> is what the
/// attack would do this tick without evasion (-1/0/+1). SafeLeft/SafeRight gate steps on the ground
/// (<see cref="StepSafety"/>); <see cref="LeftOk"/>/<see cref="RightOk"/> gate moves even in the air (arena edges).
/// <see cref="DropFloorBottom"/>: the floor (top edge, tiles) the player would land on after dropping through the
/// platform it stands on, +∞ when it can't drop. <see cref="Others"/>: other hostiles to keep clear of (minions).
/// <see cref="Flight"/>: flight left now (with <see cref="PlayerPhysics.Flight"/>): the maneuvers then hold the jump key
/// throughout (<see cref="Maneuver"/>), and in the air flying up, hovering and letting go are all tried;
/// <see cref="PlanHover"/> is the plan's hover (with <see cref="PlanJump"/> = hold). <see cref="Shots"/>: hostile shots
/// (projectiles, Burning Spheres) on their way in: forecast <see cref="Evasion.ShotExtraTicks"/> further than the
/// hostiles (a dodge hop must still be clear when it lands), and with them a dodge may wait before it starts
/// (<see cref="Evasion.ShotDelays"/>): a hop timed for when the shot arrives, not when it is first seen.
/// <see cref="NoHop"/>: no dodge hops (near a fatal drop: a hit mid-hop at a bridge's tip carried the player into the
/// lava in the hellmobs benchmarks); steps away and standing still remain.</summary>
public readonly record struct EvasionInputs(
    PlayerKinematics Me, EnemyMotion Enemy, WeaponStyle Style, int PlanDir, bool PlanJump, float FloorBottom,
    bool SafeLeft, bool SafeRight, float DropFloorBottom = float.PositiveInfinity,
    IReadOnlyList<EnemyMotion>? Others = null, bool LeftOk = true, bool RightOk = true,
    FlightNow? Flight = null, bool PlanHover = false, BodySpace Space = default,
    IReadOnlyList<EnemyMotion>? Shots = null, bool NoHop = false);

/// <param name="Evading">True: move with <see cref="Dir"/>/<see cref="Jump"/>/<see cref="Drop"/> instead of the
/// attack's plan.</param>
/// <param name="Started">A new dodge began this tick (for counting).</param>
/// <param name="Hover">With flight: hold jump only while falling (see <see cref="Maneuver.Hover"/>).</param>
public readonly record struct EvasionDecision(bool Evading, int Dir, bool Jump, bool Started, bool Drop = false, bool Hover = false);

/// <summary>
/// "Don't trade hits": each tick, forecast the attack's planned movement against the target
/// (<see cref="ContactPredictor"/>). If it would touch the target within the horizon, try every maneuver (left /
/// stand / right, × jump when on the ground; never into an unsafe column) and take the best: contact-free first, then
/// away from the target, the planned direction, no jump, and the widest gap; if every maneuver touches, the one that
/// touches latest. Standing on a platform with a floor below, dropping through it is a maneuver too. Against a dash
/// (<see cref="DashDetector"/>: fast and headed at the player) mostly sideways, going up or down — perpendicular to
/// it — costs nothing extra. Every forecast covers the target and <see cref="EvasionInputs.Others"/>. The dodge sticks until the plan has been contact-free for <see cref="ReleaseTicks"/> ticks, so it
/// doesn't flicker. Melee looks less far ahead (<see cref="MeleeHorizon"/>) so it still gets close enough to swing:
/// it closes in, swings, and backs off as the enemy steps in — a hit-and-run rhythm. Generic: driven only by the
/// target's hitbox and velocity.
/// </summary>
public sealed class Evasion
{
    public const int MeleeHorizon = 18, RangedHorizon = 36, ReleaseTicks = 8;

    /// <summary>Shots are forecast this many ticks beyond the horizon: a hop takes ~40 ticks up and down, and a hop
    /// that clears a shot only to land in it is no dodge. Measured in a closed-loop sim (SickleDodgeSimTests): a Demon
    /// Sickle fired level hit 20 of 30 times, the dodge hopped as soon as it was seen and came down onto it.</summary>
    public const int ShotExtraTicks = 30;

    /// <summary>With shots coming, dodges are also tried after standing still this many ticks (the best one that waits
    /// means: stand now).</summary>
    public static readonly int[] ShotDelays = { 0, 4, 8, 12, 16, 20, 26 };

    /// <summary>Score cost per tick of waiting: a clear dodge that starts now beats any clear one that waits (more than
    /// the gap bonus can make up), so the wait is only taken when starting now ends in contact. With a smaller cost the
    /// dodge kept putting it off (each tick a later start had the wider gap) until no way was left (sim: a Burning
    /// Sphere from the upper left with the bridge's tip on the right).</summary>
    public const double DelayCost = 0.15;

    /// <summary>Fewer free rows than this above the head (a known ceiling, <see cref="BodySpace"/>) make a dodge hop the
    /// last choice: it costs <see cref="LowCeilingHopCost"/> against contact-free ground moves (more than the "away"
    /// bonus), and when every move ends in contact it must delay the contact by <see cref="LowCeilingHopTicks"/> to win.</summary>
    public const float LowCeilingRows = 4f;
    public const double LowCeilingHopCost = 2.0;
    public const int LowCeilingHopTicks = 12;

    private readonly PlayerPhysics _phys, _physDistorted;

    /// <summary>The player is Distorted (<see cref="PlayerPhysics.Distorted"/>): forecasts float with its pull and never
    /// fly (engine, Vortex Pillar: a quarter of the laser and goop hits came while Distorted, forecast as normal flight).</summary>
    public bool Distorted { get; set; }

    private PlayerPhysics Phys => Distorted ? _physDistorted : _phys;
    private bool _evading;
    private int _clearTicks;

    private readonly int _rangedHorizon;

    /// <param name="rangedHorizon">Look-ahead for ranged weapons (ticks); default <see cref="RangedHorizon"/>.</param>
    public Evasion(PlayerPhysics? phys = null, int rangedHorizon = RangedHorizon)
    {
        _phys = phys ?? PlayerPhysics.Vanilla;
        _physDistorted = _phys with { Distorted = true, Flight = null };
        _rangedHorizon = rangedHorizon;
    }

    public bool Evading => _evading;

    /// <summary>Sustain ticks left of the jump this evasion started (the caller holds the key while rising).</summary>
    private int _jumpLeft;

    public EvasionDecision Tick(in EvasionInputs i)
    {
        if (i.Me.OnGround || i.Me.VelY >= 0f) _jumpLeft = 0;
        else if (_jumpLeft > 0) _jumpLeft--;
        var d = Decide(i);
        if (d.Jump && i.Me.OnGround) _jumpLeft = _phys.JumpHeight + 1;
        return d;
    }

    private EvasionDecision Decide(in EvasionInputs i)
    {
        int horizon = i.Style == WeaponStyle.Melee ? MeleeHorizon : _rangedHorizon;
        bool flies = Flies(i);
        var plan = flies
            ? new Maneuver(Allowed(i, i.PlanDir) ? i.PlanDir : 0, i.PlanJump && !i.PlanHover, Hover: i.PlanHover && !i.Me.OnGround)
            : new Maneuver(Allowed(i, i.PlanDir) ? i.PlanDir : 0, i.PlanJump && i.Me.OnGround);
        var planF = Forecast(i, plan, horizon);

        if (!planF.Contact)
        {
            if (!_evading) return new EvasionDecision(false, plan.Dir, plan.Jump, false, Hover: plan.Hover);
            // Still rising in a dodge hop it started: keep the jump key held (the forecast assumed the full hop; letting
            // go ends the rise early and came down into the shot in the closed-loop sim).
            if (_jumpLeft > 0 && !flies) return new EvasionDecision(true, plan.Dir, true, false);
            if (++_clearTicks >= ReleaseTicks)
            {
                _evading = false;
                return new EvasionDecision(false, plan.Dir, plan.Jump, false, Hover: plan.Hover);
            }
        }
        else _clearTicks = 0;

        bool started = !_evading;
        _evading = true;
        var best = Best(i, horizon);
        // The best dodge starts later: stand still now (the next ticks decide again).
        if (best.Delay > 0) return new EvasionDecision(true, 0, false, started);
        return new EvasionDecision(true, best.Dir, best.Jump, started, best.Drop, best.Hover);
    }

    /// <summary>The attack's own movement for a stance, as a direction: toward the target for StepToward/PathToward,
    /// away for StepAway (or against <paramref name="facing"/> when level with it), 0 for Hold.</summary>
    public static int PlanDir(StanceMove move, float dx, int facing) => move switch
    {
        StanceMove.StepToward or StanceMove.PathToward => Math.Sign(dx),
        StanceMove.StepAway => dx != 0f ? -Math.Sign(dx) : -facing,
        _ => 0,
    };

    public void Reset()
    {
        _evading = false;
        _clearTicks = 0;
        _jumpLeft = 0;
    }

    private Maneuver Best(in EvasionInputs i, int horizon)
    {
        int away = AwayDir(i);
        bool flies = Flies(i);
        bool canDrop = i.Me.OnGround && float.IsFinite(i.DropFloorBottom);
        // Up/down is perpendicular to a mostly-horizontal dash: no penalty for it then.
        double verticalCost = DashDetector.IsDash(i.Me, i.Enemy) && MathF.Abs(i.Enemy.VX) >= MathF.Abs(i.Enemy.VY) ? 0.0 : 0.5;
        // Under a low ceiling a hop gains little height, ends on the head bump and comes down among the hostiles it was
        // meant to clear: a step back or standing (the weapon keeps them off) first, the hop only when it alone stays
        // clear by a margin. Seen in the engine: a crowd fight in a 6-high corridor died 3 of 6 runs.
        bool lowCeiling = !flies && i.Me.OnGround && i.Space.Headroom(i.Me.Y + 1f) is { } headroom && headroom < LowCeilingRows;
        Maneuver best = default;
        double bestScore = double.NegativeInfinity;
        // Timed dodges only on the ground, without flight, with shots coming.
        var delays = i.Shots is { Count: > 0 } && i.Me.OnGround && !flies ? ShotDelays : NoDelay;
        foreach (int delay in delays)
        foreach (int dir in new[] { away, 0, -away })
        {
            if (!Allowed(i, dir)) continue;
            for (int v = 0; v < 4; v++) // 0 = stay on this floor (flying: let go), 1 = jump (flying: hold), 2 = drop through, 3 = hover
            {
                if (v == 1 && !i.Me.OnGround && !flies) continue;
                if (v == 1 && (i.NoHop || i.Space.SpikesOver) && i.Me.OnGround) continue;
                if (v == 2 && !canDrop) continue;
                if (v == 3 && (!flies || i.Me.OnGround)) continue;
                if (delay > 0 && (v == 2 || (dir == 0 && v == 0))) continue; // waiting to stand still is standing still
                var m = new Maneuver(dir, v == 1, v == 2, v == 3, delay);
                var f = Forecast(i, m, horizon);
                // In the air with flight every vertical choice is free; the plan's is preferred.
                bool planV = flies && !i.Me.OnGround && (v == 3 ? i.PlanHover : v == 1 ? i.PlanJump && !i.PlanHover : !i.PlanJump && !i.PlanHover);
                double vCost = flies && !i.Me.OnGround ? (planV ? -0.3 : 0) : v != 0 ? verticalCost : 0;
                bool lowHop = v == 1 && lowCeiling;
                if (lowHop) vCost = LowCeilingHopCost;
                // Every move touches something: one that keeps out of a heavy threat (a Deathray: ~50 a hit, and it
                // stays on the body for a second hit) beats any that doesn't, however late.
                bool heavy = f.Contact && HeavyContact(i, m, horizon);
                double score = f.Contact
                    ? -1000 + f.FirstContactTick!.Value - (heavy ? HeavyContactCost : 0) + Math.Clamp(f.MinGap, -5f, 0f) - (lowHop ? LowCeilingHopTicks : 0)
                    : Math.Min(f.MinGap, 3f) + (dir == away ? 1.0 : 0) + (dir == i.PlanDir ? 0.3 : 0) - vCost - delay * DelayCost;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = m;
                }
            }
        }
        return best;
    }

    private static readonly int[] NoDelay = { 0 };

    /// <summary>More than any contact tick can make up (horizon + <see cref="ShotExtraTicks"/>).</summary>
    public const double HeavyContactCost = 200;

    /// <summary>The maneuver touches a <see cref="EnemyMotion.Heavy"/> hostile within the horizon.</summary>
    private bool HeavyContact(in EvasionInputs i, Maneuver m, int horizon)
    {
        if (i.Others is not { Count: > 0 } others) return false;
        float floor = m.Drop ? i.DropFloorBottom : i.FloorBottom;
        var fl = Flies(i) ? i.Flight : null;
        foreach (var o in others)
            if (o.Heavy && ContactPredictor.Forecast(i.Me, o, m, floor, Phys, horizon, _jumpLeft, fl, i.Space).Contact) return true;
        return false;
    }

    /// <summary>The maneuver against the target, every other listed hostile and the shots (those
    /// <see cref="ShotExtraTicks"/> further): the earliest contact, the smallest gap.</summary>
    private ContactForecast Forecast(in EvasionInputs i, Maneuver m, int horizon)
    {
        float floor = m.Drop ? i.DropFloorBottom : i.FloorBottom;
        var fl = Flies(i) ? i.Flight : null;
        var f = ContactPredictor.Forecast(i.Me, i.Enemy, m, floor, Phys, horizon, _jumpLeft, fl, i.Space);
        int? first = f.FirstContactTick;
        float gap = f.MinGap;
        if (i.Others is { Count: > 0 } others)
            foreach (var o in others)
            {
                var g = ContactPredictor.Forecast(i.Me, o, m, floor, Phys, first ?? horizon, _jumpLeft, fl, i.Space);
                gap = Math.Min(gap, g.MinGap);
                if (g.FirstContactTick is { } t && (first == null || t < first)) first = t;
            }
        if (i.Shots is { Count: > 0 } shots)
            foreach (var o in shots)
            {
                var g = ContactPredictor.Forecast(i.Me, o, m, floor, Phys, first ?? horizon + ShotExtraTicks, _jumpLeft, fl, i.Space);
                gap = Math.Min(gap, g.MinGap);
                if (g.FirstContactTick is { } t && (first == null || t < first)) first = t;
            }
        return new ContactForecast(first, gap);
    }

    /// <summary>The flight-aware maneuvers apply: the physics know flight and the caller gave the flight left.</summary>
    private bool Flies(in EvasionInputs i) => Phys.Flight is { CanFly: true } && i.Flight != null;

    private static int AwayDir(in EvasionInputs i)
    {
        float dx = i.Me.X + PlayerPhysics.HitboxWidth / 2f - i.Enemy.CX;
        if (MathF.Abs(dx) > 0.05f) return Math.Sign(dx);
        return i.Enemy.VX != 0f ? Math.Sign(i.Enemy.VX) : 1; // dead centre: get out of its way
    }

    private static bool Allowed(in EvasionInputs i, int dir) =>
        dir == 0 || ((dir < 0 ? i.LeftOk : i.RightOk) && (!i.Me.OnGround || (dir < 0 ? i.SafeLeft : i.SafeRight)));
}

/// <summary>Jump key timing: press on the ground when wanted (after a released tick, as vanilla requires); once a jump
/// is under way keep holding while rising, for full height; release otherwise.</summary>
public static class JumpPulse
{
    /// <param name="sustain">The jump itself still lifts (vanilla <c>player.jump &gt; 0</c>): held past that, wings take
    /// over and climb on until the flight time runs out (play metrics: "auto-defend: 4 jumps climbed more than 6 tiles
    /// above both ends").</param>
    public static bool Next(bool want, bool onGround, float velY, ref bool last, bool sustain = true)
    {
        bool press = (want && onGround && !last) || (!onGround && last && velY < 0f && sustain);
        last = press;
        return press;
    }
}

/// <summary>When to stop fighting and get away, and which way.</summary>
public static class Retreat
{
    /// <summary>Life below <paramref name="threshold"/> × max and no way to heal right now (no healing potion, or
    /// Potion Sickness). threshold ≤ 0 disables retreating.</summary>
    public static bool ShouldRetreat(int life, int lifeMax, float threshold, bool canHealNow) =>
        threshold > 0f && life > 0 && life < threshold * lifeMax && !canHealNow;

    /// <summary>Direction to flee (-1/0/+1): away from the hostiles' weighted side (nearer ones weigh more, by 1/|dx|).
    /// If that side is unsafe, the other safe side; 0 if neither is safe.</summary>
    /// <param name="hostileDx">Hostile x minus player x (tiles), one per visible hostile.</param>
    public static int Direction(IEnumerable<float> hostileDx, bool safeLeft, bool safeRight)
    {
        double pull = 0;
        foreach (var dx in hostileDx) pull += Math.Sign(dx) / Math.Max(1.0, Math.Abs(dx));
        int away = pull > 0 ? -1 : pull < 0 ? 1 : 0;
        bool Safe(int d) => d < 0 ? safeLeft : safeRight;
        if (away != 0 && Safe(away)) return away;
        if (away == 0) return safeRight ? 1 : safeLeft ? -1 : 0;
        return Safe(-away) ? -away : 0;
    }

    /// <summary>A hostile within this distance (tiles, centre to centre) makes a low-life defence run instead of standing.</summary>
    public const float DefendFleeTiles = 6f;

    /// <summary>Less walkable room than this ahead on the way away from the pack is a corner: cross over the pack instead.</summary>
    public const int FleeRoomTiles = 8;

    /// <summary>Auto-defend's run-away: life under the quick-heal threshold, no heal possible (Potion Sickness, no
    /// potion) and a hostile within <see cref="DefendFleeTiles"/>: run away from them while still shooting; with less than
    /// <see cref="FleeRoomTiles"/> of room that way (a cave's dead end) jump / fly over the pack to the roomier side.
    /// Dir 0: stand and fight. Seen in instance 0: idle at 245/500 right after a Super Healing Potion, four Jungle
    /// Creepers did 232 in 5 hits; in engine 302 the defence's dodges drifted into the cave's end and died there.</summary>
    /// <param name="hostiles">(dx, distance) in tiles of each hostile near the player.</param>
    /// <param name="roomLeft">Walkable columns to the left (<see cref="RunRoom"/>); likewise <paramref name="roomRight"/>.</param>
    public static (int Dir, bool Jump) DefendFlee(int life, int lifeMax, float healThreshold, bool canHealNow,
        IEnumerable<(float Dx, float Dist)> hostiles, int roomLeft, int roomRight)
    {
        if (!ShouldRetreat(life, lifeMax, healThreshold, canHealNow)) return (0, false);
        var all = hostiles.ToList();
        if (!all.Any(h => h.Dist <= DefendFleeTiles)) return (0, false);
        int Room(int d) => d < 0 ? roomLeft : roomRight;
        int away = Direction(all.Select(h => h.Dx), true, true);
        if (Room(away) >= FleeRoomTiles) return (away, false);
        if (Room(-away) > Room(away) && Room(-away) >= 2) return (-away, true);
        return Room(away) >= 2 ? (away, false) : (0, false);
    }

    /// <summary>How many columns a walker can run in <paramref name="dir"/> from <paramref name="stand"/> (feet tile, body
    /// X..X+1, Y-2..Y), up to <paramref name="max"/>: each next column safe (<see cref="StepSafety.ColumnSafe"/>) with the
    /// body clear, at the same row or one up / down (a 1-tile step).</summary>
    public static int RunRoom(ITileGrid g, TilePoint stand, int dir, int max = 16)
    {
        if (dir == 0) return 0;
        int x = dir > 0 ? stand.X + 1 : stand.X, y = stand.Y, n = 0; // x: the body's leading column
        bool Clear(int cx, int cy) { for (int by = cy - 2; by <= cy; by++) if (g.Get(cx, by).Kind == TileKind.Solid) return false; return true; }
        bool Floor(int cx, int cy) => g.Get(cx, cy + 1).Kind is TileKind.Solid or TileKind.Platform;
        while (n < max)
        {
            int nx = x + dir;
            int? ny = null;
            foreach (int dy in new[] { 0, -1, 1 })
                if (Clear(nx, y + dy) && (dy != -1 || Clear(nx - dir, y - 1)) && (dy != 1 || Floor(nx, y + 1) || Floor(nx - dir, y + 1)) && StepSafety.ColumnSafe(g, nx, y + dy)) { ny = y + dy; break; }
            if (ny is not { } yy) break;
            x = nx;
            y = yy;
            n++;
        }
        return n;
    }
}

/// <summary>The structured outcome attack reports in the task's result. Boss fields only for a boss fight
/// (<see cref="Boss"/> = its name); <see cref="BossLifeLeftPct"/> only when it wasn't killed; <see cref="AmmoLeft"/>
/// only while the weapon uses ammo. <see cref="Weapon"/>/<see cref="Ammo"/>/<see cref="Strategy"/>: what was used last;
/// <see cref="Switches"/>: every weapon/ammo switch (fallbacks), in order, omitted when none.</summary>
public sealed record AttackResult(int Killed, string[] Kills, int DamageTaken, float DurationS, int Dodges, bool Retreated,
    int PotionsUsed = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Boss = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BossKilled = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? BossLifeLeftPct = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? AmmoLeft = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Weapon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Ammo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Strategy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Switches = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TravelledTiles = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float? EnragedS = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] KillSpot[]? DropsAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ShieldKillsLeft = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float? OutOfSightS = null);

/// <summary>Where a kill's loot fell: the tile where the player saw it die (a worm's loot drops at its head, which can
/// be 30-50 tiles from the segment that was shot: a Wyvern's Souls of Flight).</summary>
public sealed record KillSpot(string Name, int X, int Y);

/// <summary>Running totals for one attack task: life lost (decreases only; healing doesn't offset it), kills, dodges,
/// potions, and the boss's last seen life.</summary>
public sealed class AttackStats
{
    private readonly uint _startTick;
    private int? _lastLife;
    private readonly List<string> _kills = new();

    public AttackStats(uint startTick) => _startTick = startTick;

    public int DamageTaken { get; private set; }
    public int Dodges { get; private set; }
    public bool Retreated { get; set; }
    public int PotionsUsed { get; set; }
    public int? AmmoLeft { get; set; }
    public string? Weapon { get; set; }
    public string? Ammo { get; set; }
    public string? Strategy { get; set; }
    private readonly List<string> _switches = new();
    public IReadOnlyList<string> Switches => _switches;
    public void AddSwitch(string what) => _switches.Add(what);
    public IReadOnlyList<string> Kills => _kills;

    /// <summary>The boss being fought (null: not a boss fight), whether it died, and its last observed life.</summary>
    public string? Boss { get; private set; }
    public bool BossKilled { get; set; }
    private int _bossLife, _bossLifeMax;

    public void ObserveLife(int life)
    {
        if (_lastLife is { } prev && life < prev) DamageTaken += prev - life;
        _lastLife = life;
    }

    public void ObserveBoss(string name, int life, int lifeMax)
    {
        Boss = name;
        _bossLife = Math.Max(0, life);
        _bossLifeMax = Math.Max(1, lifeMax);
    }

    public void AddKill(string name) => _kills.Add(name);

    private readonly List<KillSpot> _spots = new();
    /// <summary>At most this many recent death spots are reported.</summary>
    public const int MaxSpots = 5;

    /// <summary>A kill whose death the player saw at tile (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public void AddKill(string name, int x, int y)
    {
        _kills.Add(name);
        _spots.Add(new KillSpot(name, x, y));
        if (_spots.Count > MaxSpots) _spots.RemoveAt(0);
    }
    public void AddDodge() => Dodges++;

    /// <summary>Wall of Flesh: how far (tiles) the player got from where the fight started (the bridge it used).</summary>
    public int? TravelledTiles { get; private set; }
    private int? _startX;

    public void ObserveTravel(int standX)
    {
        _startX ??= standX;
        TravelledTiles = Math.Max(TravelledTiles ?? 0, Math.Abs(standX - _startX.Value));
    }

    /// <summary>Wall of Flesh: ticks it was out of sight after it had first been seen (reported as
    /// <see cref="AttackResult.OutOfSightS"/>; the runner keeps it in view, so this should stay near 0).</summary>
    public int? OutOfSightTicks { get; set; }

    /// <summary>Game ticks the boss fought enraged (Queen Bee outside the Underground Jungle); reported as
    /// <see cref="AttackResult.EnragedS"/> when above 0.</summary>
    public int EnragedTicks { get; set; }

    /// <summary>target "pillar": its shield's kills left at the last tick (null: no pillar).</summary>
    public int? ShieldKillsLeft { get; set; }

    /// <summary>Boss life left in percent (rounded up, so a sliver of life never reads 0), null if no boss.</summary>
    public int? BossLifeLeftPct => Boss == null ? null : (int)Math.Ceiling(100.0 * _bossLife / _bossLifeMax);

    public AttackResult Result(uint nowTick) =>
        new(_kills.Count, _kills.ToArray(), DamageTaken, MathF.Round((nowTick - _startTick) / 60f, 1), Dodges, Retreated,
            PotionsUsed, Boss, Boss == null ? null : BossKilled, Boss == null || BossKilled ? null : BossLifeLeftPct, AmmoLeft,
            Weapon, Ammo, Strategy, _switches.Count > 0 ? _switches.ToArray() : null, TravelledTiles,
            EnragedTicks > 0 ? MathF.Round(EnragedTicks / 60f, 1) : null,
            _spots.Count > 0 ? _spots.ToArray() : null, ShieldKillsLeft,
            OutOfSightTicks is { } oos ? MathF.Round(oos / 60f, 1) : null);
}

/// <summary>
/// Where to assume an enemy is that the player can no longer see (fair vision: no peeking at its real position).
/// The last sighting carried along its velocity for up to <see cref="MaxCarryTicks"/> (it keeps going the way it was
/// going), then held still there with zero velocity, the way a player would guess.
/// </summary>
public static class LastSeen
{
    public const int MaxCarryTicks = 60;

    /// <param name="maxCarryTicks">How long the last motion is carried on (default <see cref="MaxCarryTicks"/>); the Wall
    /// of Flesh never stops or turns, so its sighting is carried on for as long as it is out of sight.</param>
    public static EnemyMotion Extrapolate(EnemyMotion seen, uint ticksSince, int maxCarryTicks = MaxCarryTicks)
    {
        int t = (int)Math.Min(ticksSince, (uint)maxCarryTicks);
        var moved = seen with { CX = seen.CX + seen.VX * t, CY = seen.CY + seen.VY * t };
        return ticksSince >= (uint)maxCarryTicks ? moved with { VX = 0f, VY = 0f } : moved;
    }
}
