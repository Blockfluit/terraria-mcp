using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>
/// The equipped grappling hook's numbers (data, not constants: other hooks reach farther and pull faster).
/// <list type="bullet">
/// <item><paramref name="ReachPx"/>: how far the hook flies from the player's centre before it turns back (Grappling
/// Hook 300 px = 18.75 tiles, wiki "Hooks"; measured in the engine: it still latched a ceiling 20.2 tiles above the
/// centre, because the range is checked once a tick, 11.5 px apart, and the tick it turns back still latches).</item>
/// <item><paramref name="ShootSpeed"/>: the hook's flight speed in px/tick (the item's shootSpeed: 11.5).</item>
/// <item><paramref name="PullSpeed"/>: how fast the latched hook pulls the player, px/tick (11 for most hooks:
/// wiki "56 mph").</item>
/// <item><paramref name="Single"/>: firing again lets go of the first hook (wiki latching type "Single"). Hook moves
/// are only planned for these: with a multi-hook a second latch hangs the player between both.</item>
/// </list>
/// </summary>
public sealed record HookStats(float ReachPx = 300f, float ShootSpeed = 11.5f, float PullSpeed = 11f, bool Single = true, string? Name = null)
{
    public static readonly HookStats GrapplingHook = new(Name: "Grappling Hook");

    /// <summary>The reach hook moves are planned with (tiles, centre to the latched tile's centre): a tile short of the
    /// real one, so a shot from a hitbox a few pixels off still gets there.</summary>
    public float PlanReachTiles => ReachPx / PlayerPhysics.TilePx - 1.25f;
}

/// <summary>What the game says about the player's hook this tick (for the follower): a hook of the player's is in the
/// air, or latched to <paramref name="Tile"/>.</summary>
public readonly record struct HookState(bool Flying, TilePoint? Tile)
{
    public bool Latched => Tile != null;
}

/// <summary>
/// Vanilla grappling, simulated (pure; pixels and ticks), so the planner knows where a hook shot latches, where the pull
/// leaves the body hanging and where a jump off the hook lands. Measured in the engine with <c>dev_controls</c>
/// (docs/hook.md), instance 3, Grappling Hook:
/// <list type="bullet">
/// <item>Flight: from the player's centre toward the cursor at shootSpeed (11.5 px/tick). Each tick, before it moves, a
/// 10 x 10 px box around its centre is checked against the tiles around it, columns left to right and rows top to
/// bottom: the first solid block or platform it overlaps is latched (so a shot along a wall's face catches the face
/// below the tile aimed at: aimed 12 rows up a wall 5.4 tiles away, it latched 11 rows up). Beyond the reach it turns
/// back (that tick still latches).</item>
/// <item>Pull: every tick the velocity is set toward the hook's centre (the latched tile's centre) at 11 px/tick, or
/// the rest of the way; tile collision clips it, so the body slides along a wall or a floor. No gravity, no fall
/// damage: the fall is counted from where the body hangs (fallStart follows it). The body ends with its centre on the
/// tile's centre where nothing is in the way (a platform: the body passes through it), else against the block: beside
/// a wall tile its hitbox is flush with the face and its centre level with the tile's (feet 13 px below the tile's
/// bottom edge); under a ceiling tile its head is against it.</item>
/// <item>Jump (the key pressed anew) lets go and, only when the body hangs exactly at rest (velocity.Y == 0, which the
/// pull reaches 10-25 ticks after the body arrives), jumps with half the jump time (jump = jumpHeight / 2 = 7): 61.6 px =
/// 3.85 tiles of rise; with any speed left it only lets go (seen: 0.03 px/tick short of rest, no jump); steering works as in any jump. Firing again while latched lets go of the first
/// hook (single hooks) and flies the new one.</item>
/// </list>
/// Deliberately strict where it matters: an unknown tile in the hook's or the body's way, liquid, lava, a hazard or a
/// cobweb touched by the body make the result "no".
/// </summary>
public static class HookSim
{
    private const float T = PlayerPhysics.TilePx, W = PlayerPhysics.HitboxWidthPx, H = PlayerPhysics.HitboxHeightPx;
    public const int MaxFlightTicks = 80, MaxPullTicks = 140, MaxJumpTicks = 120;
    /// <summary>The latch box around the hook's centre (px).</summary>
    public const float BoxPx = 10f;

    /// <summary>A tile the hook latches (vanilla: any solid tile, platforms included).</summary>
    public static bool Latchable(TileInfo t) => t.Kind is TileKind.Solid or TileKind.Platform;

    /// <summary>Hitbox top-left (px) of a body standing centred at the feet-left tile <paramref name="stand"/>.</summary>
    public static (float X, float Y) StandPx(TilePoint stand) => (stand.X * T + (2f * T - W) / 2f, (stand.Y + 1) * T - H);

    /// <summary>Hitbox top-left (px) of a body hanging beside the latched wall tile <paramref name="latch"/> on its
    /// left (<paramref name="side"/> -1) or right (+1): flush with the face, centre level with the tile's centre.</summary>
    public static (float X, float Y) HangPx(TilePoint latch, int side) =>
        (side < 0 ? latch.X * T - W : (latch.X + 1) * T, latch.Y * T + T / 2f - H / 2f);

    /// <summary>The planner's node of a body hanging beside <paramref name="latch"/> (feet-left tile, as
    /// <see cref="NavMath.StandingTile(PlayerKinematics)"/> gives for <see cref="HangPx"/>).</summary>
    public static TilePoint HangTile(TilePoint latch, int side) => new(side < 0 ? latch.X - 2 : latch.X + 1, latch.Y + 1);

    /// <summary>The side of <paramref name="latch"/> a hang node at <paramref name="node"/> hangs on, 0 if it isn't one.</summary>
    public static int HangSide(TilePoint node, TilePoint latch) =>
        node == HangTile(latch, -1) ? -1 : node == HangTile(latch, 1) ? 1 : 0;

    /// <summary>
    /// The tile a hook fired from the centre (<paramref name="cx"/>, <paramref name="cy"/>, px) at the centre of
    /// <paramref name="aim"/> latches, null when it flies out of reach (or into an unknown tile: not known).
    /// <paramref name="ticks"/>: the flight time. <paramref name="falling"/>: the body falls freely meanwhile (thrown
    /// while hanging: a single hook lets go of its old latch at once), which takes it away from the hook: the reach is
    /// measured from the falling body.
    /// </summary>
    public static TilePoint? Shoot(ITileGrid g, float cx, float cy, TilePoint aim, HookStats s, out int ticks, PlayerPhysics? falling = null)
    {
        ticks = 0;
        float fall = 0f, fv = 0f;
        float dx = aim.X * T + T / 2f - cx, dy = aim.Y * T + T / 2f - cy, len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1f) return null;
        float ux = dx / len * s.ShootSpeed, uy = dy / len * s.ShootSpeed, px = cx, py = cy;
        for (int n = 0; n < MaxFlightTicks; n++)
        {
            float ox = px - cx, oy = py - (cy + fall);
            bool back = ox * ox + oy * oy > s.ReachPx * s.ReachPx;
            if (falling != null)
            {
                fv = Math.Min(fv + falling.Gravity, falling.MaxFallSpeed);
                fall += fv;
            }
            float bx = px - BoxPx / 2f, by = py - BoxPx / 2f;
            int x0 = (int)((bx - T) / T), x1 = (int)((bx + BoxPx + 2f * T) / T), y0 = (int)((by - T) / T), y1 = (int)((by + BoxPx + 2f * T) / T);
            for (int tx = x0; tx < x1; tx++)
                for (int ty = y0; ty < y1; ty++)
                {
                    if (!(bx + BoxPx > tx * T && bx < tx * T + T && by + BoxPx > ty * T && by < ty * T + T)) continue;
                    var t = g.Get(tx, ty);
                    if (t.Kind == TileKind.Unknown) return null;
                    if (!Latchable(t)) continue;
                    ticks = n;
                    return new TilePoint(tx, ty);
                }
            if (back) return null;
            px += ux;
            py += uy;
        }
        return null;
    }

    /// <summary>Thrown at <paramref name="aim"/> from the hang at hitbox top-left (x, y) px, the hook latches
    /// <paramref name="latch"/> and the pull from where the body has fallen to by then comes to rest.</summary>
    public static bool HoldsFromHang(ITileGrid g, float x, float y, TilePoint aim, TilePoint latch, HookStats s, PlayerPhysics p)
    {
        float cx = x + W / 2f, cy = y + H / 2f;
        if (Shoot(g, cx, cy, aim, s, out int flight, p) != latch) return false;
        return Drop(g, x, y, flight + 1, p) is { } fell && Pull(g, fell.X, fell.Y, latch, s) != null;
    }

    /// <summary>
    /// An aim that, thrown from the hang at hitbox top-left (x, y) px, latches <paramref name="latch"/> and holds
    /// (<see cref="HoldsFromHang"/>): <paramref name="aim"/>, else the latch itself or a tile up to 2 around it. A shot
    /// planned from the planned hang goes elsewhere from a body resting a pixel off it about a quarter of the time
    /// (measured on the real fixture hook_hang_real: 2700 of 10830 throws, 1 px off), while another aim still reaches
    /// the same tile. Null when none does.
    /// </summary>
    public static TilePoint? AimFromHang(ITileGrid g, float x, float y, TilePoint aim, TilePoint latch, HookStats s, PlayerPhysics p)
    {
        // Robustly: also from a hair off (a shot that only just grazes the tile's corner from here is no aim to take).
        bool Holds(TilePoint a) => HoldsFromHang(g, x, y, a, latch, s, p)
            && HoldsFromHang(g, x + AimMarginPx, y + AimMarginPx, a, latch, s, p) && HoldsFromHang(g, x - AimMarginPx, y - AimMarginPx, a, latch, s, p);
        if (Holds(aim)) return aim;
        if (latch != aim && Holds(latch)) return latch;
        for (int r = 1; r <= 2; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var a = new TilePoint(latch.X + dx, latch.Y + dy);
                    if (a != aim && Holds(a)) return a;
                }
        return null;
    }

    /// <summary>
    /// An aim that, thrown standing with the hitbox top-left at (x, y) px (no fall while it flies), latches
    /// <paramref name="latch"/> and the pull from there comes to rest: <paramref name="aim"/>, else the latch or a tile up
    /// to 2 around it (robust to <see cref="AimMarginPx"/>). Null when none does.
    /// </summary>
    public static TilePoint? AimFromStand(ITileGrid g, float x, float y, TilePoint aim, TilePoint latch, HookStats s)
    {
        bool One(float bx, float by, TilePoint a) =>
            Shoot(g, bx + W / 2f, by + H / 2f, a, s, out _) == latch && Pull(g, bx, by, latch, s) != null;
        bool Holds(TilePoint a) => One(x, y, a) && One(x + AimMarginPx, y, a) && One(x - AimMarginPx, y, a);
        if (Holds(aim)) return aim;
        if (latch != aim && Holds(latch)) return latch;
        for (int r = 1; r <= 2; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var a = new TilePoint(latch.X + dx, latch.Y + dy);
                    if (a != aim && Holds(a)) return a;
                }
        return null;
    }

    /// <summary>How far off the body (px) an aim picked by <see cref="AimFromHang"/> must still hold from.</summary>
    public const float AimMarginPx = 0.5f;

    /// <summary>How far (px) a body hanging at rest may be off the planned hang (<see cref="HangPx"/>) and still count as
    /// there (HookRide's tolerance, 0.07 tiles); a shot from a planned hang must hold from that far off too.</summary>
    public const float HangSlackPx = 1.1f;

    /// <summary>A shot from the planned hang at (x, y) px that still latches <paramref name="latch"/> and holds from a body
    /// resting <see cref="HangSlackPx"/> off it in any direction, with an aim the ride can pick from there
    /// (<see cref="AimFromHang"/>).</summary>
    public static bool HoldsFromSlackHang(ITileGrid g, float x, float y, TilePoint aim, TilePoint latch, HookStats s, PlayerPhysics p)
    {
        const float d = HangSlackPx;
        return AimFromHang(g, x + d, y, aim, latch, s, p) != null && AimFromHang(g, x - d, y, aim, latch, s, p) != null
            && AimFromHang(g, x, y + d, aim, latch, s, p) != null && AimFromHang(g, x, y - d, aim, latch, s, p) != null;
    }

    /// <summary>The body let go at hitbox top-left (x, y) px falls freely for <paramref name="ticks"/> (the flight of the
    /// next hook): where it is then (it may have landed), null when it touches something it must not.</summary>
    public static (float X, float Y)? Drop(ITileGrid g, float x, float y, int ticks, PlayerPhysics p)
    {
        float vy = 0f;
        for (int n = 0; n < ticks; n++)
        {
            vy = Math.Min(vy + p.Gravity, p.MaxFallSpeed);
            float ny = MoveY(g, x, y, vy, platforms: true, out bool hit);
            if (Bad(g, x, ny)) return null;
            y = ny;
            if (hit) break;
        }
        return (x, y);
    }

    /// <summary>Where a pull or a jump off the hook ended: hitbox top-left (px), the speed (px/tick), ticks taken.</summary>
    public readonly record struct Rest(float X, float Y, float VelX, int Ticks)
    {
        public PlayerKinematics Kinematics => NavMath.FromPixels(X, Y, VelX, 0f);
    }

    /// <summary>
    /// The pull toward the latched tile from hitbox top-left (<paramref name="x"/>, <paramref name="y"/>) px, at rest:
    /// where the body ends hanging. Null when the body would touch liquid, lava, a hazard, a cobweb or an unknown tile,
    /// be dragged down through a platform, or never comes to rest.
    /// </summary>
    public static Rest? Pull(ITileGrid g, float x, float y, TilePoint latch, HookStats s)
    {
        float hx = latch.X * T + T / 2f, hy = latch.Y * T + T / 2f;
        int still = 0;
        for (int t = 0; t < MaxPullTicks; t++)
        {
            float dx = hx - (x + W / 2f), dy = hy - (y + H / 2f), dist = MathF.Sqrt(dx * dx + dy * dy);
            float k = dist > s.PullSpeed ? s.PullSpeed / dist : 1f;
            float vx = dx * k, vy = dy * k;
            float nx = MoveX(g, x, y, vx), ny = MoveY(g, nx, y, vy, platforms: false, out _);
            if (vy > 0f && CrossesPlatform(g, nx, y, ny)) return null;
            if (Bad(g, nx, ny)) return null;
            float moved = MathF.Abs(nx - x) + MathF.Abs(ny - y);
            x = nx;
            y = ny;
            still = moved < 0.05f ? still + 1 : 0;
            if (still >= 2) return new Rest(x, y, 0f, t + 1);
        }
        return null;
    }

    /// <summary>
    /// The jump off the hook from hanging at rest (hitbox top-left px) onto the stand <paramref name="t"/>, with the
    /// follower's own controls: jump held until the feet are <see cref="ClearTiles"/> above the stand's floor (or the
    /// half jump runs out), steered into the stand's two columns (<see cref="PathFollower.SteerIntoKey"/>). The landing
    /// when it stands at <paramref name="t"/>, else null (also when it touches anything it must not).
    /// </summary>
    public static Rest? JumpOff(ITileGrid g, float x, float y, TilePoint t, PlayerPhysics p)
    {
        float vx = 0f, vy = 0f, brake = p.RunSlowdown / T;
        int sustain = 0;
        bool held = false;
        float floor = (t.Y + 1) * T, aim = t.X + PlayerPhysics.CenterOffset;
        for (int n = 0; n < MaxJumpTicks; n++)
        {
            bool want = HoldJump(y + H, floor);
            if (n == 0)
            {
                // The tick it lets go: the jump's speed, no gravity and no steering yet (measured).
                vy = -p.JumpSpeed;
                sustain = p.JumpHeight / 2;
                held = true;
            }
            else
            {
                int key = PathFollower.SteerIntoKey(t, x / T, vx / T, brake, aim);
                vx = RunningArc.Run(vx, key, false, p);
                if (held && want && sustain > 0)
                {
                    vy = -p.JumpSpeed;
                    sustain--;
                }
                else
                {
                    held = false;
                    sustain = 0;
                }
                vy = Math.Min(vy + p.Gravity, p.MaxFallSpeed);
            }
            float nx = MoveX(g, x, y, vx);
            if (nx != x + vx) vx = 0f;
            float ny = MoveY(g, nx, y, vy, platforms: vy > 0f, out bool hit);
            if (Bad(g, nx, ny)) return null;
            x = nx;
            y = ny;
            if (!hit) continue;
            if (vy < 0f)
            {
                // Head against a block: the jump is over.
                vy = 0.01f;
                sustain = 0;
                held = false;
                continue;
            }
            float feet = (y + H) / T - 1f;
            return MathF.Abs(feet - t.Y) < 0.01f && MathF.Abs(x / T - aim) <= 0.45f ? new Rest(x, y, vx, n + 1) : null;
        }
        return null;
    }

    /// <summary>How far above the target stand's floor (tiles) the feet must be before the jump off the hook is let go.</summary>
    public const float ClearTiles = 0.4f;

    /// <summary>The jump key of a jump off the hook: held while the feet (bottom, px) are not yet
    /// <see cref="ClearTiles"/> above the floor of the stand they go for.</summary>
    public static bool HoldJump(float bottomPx, float floorPx) => bottomPx > floorPx - ClearTiles * T;

    // ---- a small axis-separated hitbox / tile collision (blocks only; platforms when asked) ---------------------------

    private static float MoveX(ITileGrid g, float x, float y, float vx)
    {
        if (vx == 0f) return x;
        float nx = x + vx;
        int r0 = (int)MathF.Floor((y + 0.01f) / T), r1 = (int)MathF.Floor((y + H - 0.01f) / T);
        if (vx > 0f)
        {
            int c0 = (int)MathF.Floor((x + W - 0.01f) / T) + 1, c1 = (int)MathF.Floor((nx + W - 0.01f) / T);
            for (int c = c0; c <= c1; c++)
                for (int r = r0; r <= r1; r++)
                    if (g.Get(c, r) is { BlocksBody: true } b) return Shaped(b) ? float.NaN : c * T - W;
        }
        else
        {
            int c0 = (int)MathF.Floor((x + 0.01f) / T) - 1, c1 = (int)MathF.Floor((nx + 0.01f) / T);
            for (int c = c0; c >= c1; c--)
                for (int r = r0; r <= r1; r++)
                    if (g.Get(c, r) is { BlocksBody: true } b) return Shaped(b) ? float.NaN : (c + 1) * T;
        }
        return nx;
    }

    private static float MoveY(ITileGrid g, float x, float y, float vy, bool platforms, out bool hit)
    {
        hit = false;
        if (vy == 0f) return y;
        float ny = y + vy;
        int c0 = (int)MathF.Floor((x + 0.01f) / T), c1 = (int)MathF.Floor((x + W - 0.01f) / T);
        if (vy > 0f)
        {
            int r0 = (int)MathF.Floor((y + H - 0.01f) / T) + 1, r1 = (int)MathF.Floor((ny + H - 0.01f) / T);
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    var t = g.Get(c, r);
                    if (!t.BlocksBody && !(platforms && t.Kind == TileKind.Platform)) continue;
                    hit = true;
                    return Shaped(t) ? float.NaN : r * T - H;
                }
        }
        else
        {
            int r0 = (int)MathF.Floor((y + 0.01f) / T) - 1, r1 = (int)MathF.Floor((ny + 0.01f) / T);
            for (int r = r0; r >= r1; r--)
                for (int c = c0; c <= c1; c++)
                    if (g.Get(c, r) is { BlocksBody: true } b)
                    {
                        hit = true;
                        return Shaped(b) ? float.NaN : (r + 1) * T;
                    }
        }
        return ny;
    }

    /// <summary>A slope or half block: the body rides or slides on it in ways not modelled here, so a hook move that
    /// would be stopped by one isn't planned (the moves return NaN and the caller's <see cref="Bad"/> check fails).</summary>
    private static bool Shaped(TileInfo t) => t.HalfBlock || t.Slope != TileSlope.None;

    private static bool CrossesPlatform(ITileGrid g, float x, float y, float ny)
    {
        int c0 = (int)MathF.Floor((x + 0.01f) / T), c1 = (int)MathF.Floor((x + W - 0.01f) / T);
        int r0 = (int)MathF.Floor((y + H - 0.01f) / T) + 1, r1 = (int)MathF.Floor((ny + H - 0.01f) / T);
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
                if (g.Get(c, r).Kind == TileKind.Platform) return true;
        return false;
    }

    /// <summary>The hitbox overlaps something a hook move must not touch: liquid, lava, a hazard, a cobweb, an unknown tile.</summary>
    public static bool Bad(ITileGrid g, float x, float y)
    {
        if (float.IsNaN(x) || float.IsNaN(y)) return true;
        // (A margin around the hitbox: a body a pixel or two off the planned line must still clear it.)
        const float M = 3f;
        int c0 = (int)MathF.Floor((x - M) / T), c1 = (int)MathF.Floor((x + W + M) / T);
        int r0 = (int)MathF.Floor((y - M) / T), r1 = (int)MathF.Floor((y + H + M) / T);
        for (int c = c0; c <= c1; c++)
            for (int r = r0; r <= r1; r++)
            {
                var t = g.Get(c, r);
                if (t.Kind is TileKind.Water or TileKind.Honey or TileKind.Lava or TileKind.Hazard or TileKind.Unknown || t.Web || t.ThinLiquid)
                    return true;
            }
        return false;
    }
}
