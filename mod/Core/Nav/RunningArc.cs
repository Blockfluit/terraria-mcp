using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>
/// Predicts where the player lands when it keeps running: the move key held toward <c>dir</c> the whole time, optionally
/// a jump pressed after a few more ticks on the ground and released once the arc's apex is high enough. Used by the
/// <see cref="PathFollower"/> to keep its speed over ledges, drops and gaps (user report: "it slows down when going over
/// an edge, even though a jump could have cleared the height difference without losing speed") instead of stopping at
/// the edge or against the step and jumping from a standstill.
///
/// Vanilla's update order and constants (as <see cref="JumpModel"/> and the MiniPhysics test sim): horizontal run (with
/// run boots' sprint on the ground), jump, gravity, move. Deliberately strict, so a "yes" is safe: the hitbox may not
/// touch any block (no auto step-up, no bonk, no slope riding), liquid, lava, hazard, cactus or unknown tile on the way;
/// it must land on the top of a full block or platform (no slope or half block under or beside the landing). Anything else is "no" and the follower falls back to the careful way.
/// </summary>
public static class RunningArc
{
    public const int MaxTicks = 160;

    /// <summary>Where a prediction ended standing: hitbox left edge (tiles), feet row as <see cref="PlayerKinematics.Y"/>,
    /// the speed at touchdown (tiles/tick) and the ticks it took.</summary>
    /// <paramref name="FallTiles"/>: how far the feet came down from the arc's highest point.
    public readonly record struct Landing(float X, float Y, float VelX, int Ticks, bool Jumped, float FallTiles = 0f)
    {
        public PlayerKinematics Kinematics => new(X, Y, VelX, 0f, true);
    }

    /// <summary>The jump part of a prediction: press after <paramref name="Delay"/> more ticks (on the ground; -1 = never),
    /// hold until the apex would reach <paramref name="ReleaseRisePx"/> above <paramref name="RefBottomPx"/> (the takeoff
    /// row's floor, in pixels) or the jump's sustain runs out. <paramref name="Sustain"/>/<paramref name="Held"/>: an
    /// arc already under way (sustain ticks left, key still held).</summary>
    public readonly record struct JumpPlan(int Delay, float ReleaseRisePx, float RefBottomPx, int Sustain = 0, bool Held = false)
    {
        public static readonly JumpPlan None = new(-1, 0f, 0f);
    }

    /// <summary>The apex the feet reach if jump is released now: rise above refBottom (px) of a hitbox bottom at
    /// <paramref name="bottomPx"/> moving at <paramref name="vyPx"/> (the follower's <c>ApexAbove</c> formula).</summary>
    public static float ApexRisePx(float refBottomPx, float bottomPx, float vyPx, float gravity)
    {
        float v = -vyPx;
        return refBottomPx - bottomPx + (v > 0 ? v * v / (2f * gravity) + v / 2f : 0f);
    }

    /// <summary>Should a held jump be let go now (its apex already reaches the release height)?</summary>
    public static bool Release(JumpPlan plan, float bottomPx, float vyPx, float gravity) =>
        ApexRisePx(plan.RefBottomPx, bottomPx, vyPx, gravity) >= plan.ReleaseRisePx;

    /// <summary>Simulate from <paramref name="k"/> holding <paramref name="dir"/>. Null when the body would touch
    /// anything, or not land within <paramref name="maxTicks"/>. A prediction that never leaves the ground ends with null
    /// too (there is nothing to carry over).</summary>
    /// <param name="steer">The move key per tick instead of holding <paramref name="dir"/>: (hitbox left edge in tiles,
    /// speed in tiles/tick, on the ground) → -1 / 0 / +1 (the follower's own steering rules, to predict what its careful
    /// fallback would do).</param>
    public static Landing? Predict(ITileGrid grid, PlayerKinematics k, int dir, PlayerPhysics p, JumpPlan jump, int maxTicks = MaxTicks,
        Func<float, float, bool, int>? steer = null)
    {
        const float W = PlayerPhysics.HitboxWidthPx, H = PlayerPhysics.HitboxHeightPx, Tile = PlayerPhysics.TilePx;
        float x = k.X * Tile, bottom = (k.Y + 1f) * Tile, vx = k.VelX * Tile, vy = k.VelY * Tile;
        bool ground = k.OnGround, airborne = !k.OnGround, jumped = jump.Held || !k.OnGround && jump.Sustain > 0;
        int sustain = jump.Sustain;
        bool held = jump.Held;
        if (Touches(grid, x, bottom - H, W, H)) return null;
        float top = bottom;
        for (int t = 0; t < maxTicks; t++)
        {
            vx = Run(vx, steer?.Invoke(x / Tile, vx / Tile, ground) ?? dir, ground, p);
            // Jump: the follower decides from the state before the tick (as PathFollower.Jump does).
            if (held && !(vy < 0 && sustain > 0 && !Release(jump, bottom, vy, p.Gravity))) { held = false; sustain = 0; }
            if (ground && jump.Delay == t)
            {
                vy = -p.JumpSpeed;
                sustain = p.JumpHeight;
                held = jumped = true;
            }
            else if (held && sustain > 0)
            {
                vy = -p.JumpSpeed;
                sustain--;
            }
            vy = Math.Min(vy + p.Gravity, p.MaxFallSpeed);

            float nx = x + vx, nb = bottom + vy;
            bool landed = false;
            if (vy > 0)
            {
                // Falling: the first block / platform top crossed under the hitbox holds it.
                int r0 = (int)MathF.Ceiling(bottom / Tile - 0.001f), r1 = (int)MathF.Floor(nb / Tile);
                for (int r = r0; r <= r1; r++)
                {
                    if (!Holds(grid, nx, W, r)) continue;
                    // A slope or half block under the landing: the body slides / sinks in ways not modelled here.
                    if (!ground && LowTopUnder(grid, nx, W, r)) return null;
                    nb = r * Tile;
                    vy = 0f;
                    landed = !ground;
                    break;
                }
            }
            // Two half moves, so a fast diagonal can't skip a corner between the samples.
            // (The middle sample spares its bottom 2 px: running off an edge, the half-way hitbox still grazes the edge's top.)
            if (Touches(grid, (x + nx) / 2f, (bottom + nb) / 2f - H, W, H - 2f) || Touches(grid, nx, nb - H, W, H)) return null;
            top = Math.Min(top, nb);
            if (landed && (airborne || jumped)) return new Landing(nx / Tile, nb / Tile - 1f, vx / Tile, t + 1, jumped, (nb - top) / Tile);
            if (vy != 0f)
            {
                ground = false;
                airborne = true;
            }
            else ground = true;
            x = nx;
            bottom = nb;
            // A plain run that hasn't left the ground yet and isn't jumping: keep going (the edge is still ahead).
        }
        return null;
    }

    /// <summary>Vanilla HorizontalMovement with the key toward dir held (run boots' sprint on the ground past maxRunSpeed,
    /// wings' air speed in the air; otherwise air friction pulls a sprint back to maxRunSpeed), as the MiniPhysics sim.</summary>
    public static float Run(float vx, int dir, bool ground, PlayerPhysics p)
    {
        if (dir < 0) return -Run(-vx, 1, ground, p);
        if (dir == 0)
        {
            // No key: friction (half in the air).
            float f = ground ? p.RunSlowdown : p.RunSlowdown * 0.5f;
            return vx > f ? vx - f : vx < -f ? vx + f : 0f;
        }
        float max = p.MaxRunSpeed;
        if (p.Flight is { } fl)
        {
            float top = ground ? fl.SprintSpeed : fl.WingTicks > 0 ? fl.AirSpeed : max;
            if (vx >= max && vx < top) return Math.Min(vx + fl.SprintAccel, top);
            if (top > max && vx >= top) return Math.Max(vx - (ground ? p.RunSlowdown : p.RunSlowdown * 0.5f), top);
        }
        if (vx < max)
        {
            if (vx < -p.RunSlowdown) vx += p.RunSlowdown;
            return vx + p.RunAcceleration;
        }
        float slow = ground ? p.RunSlowdown : p.RunSlowdown * 0.5f;
        return vx > slow ? vx - slow : 0f;
    }

    /// <summary>The top running speed on the ground (px/tick): run boots' sprint, else maxRunSpeed.</summary>
    public static float TopSpeedPx(PlayerPhysics p) => Math.Max(p.MaxRunSpeed, p.Flight?.SprintSpeed ?? 0f);

    /// <summary>A standing hitbox spanning [left, right] (tiles) with its feet on row feetRow touches nothing
    /// <see cref="Touches"/> counts.</summary>
    public static bool StandClear(ITileGrid grid, float left, float right, int feetRow) =>
        !Touches(grid, left * PlayerPhysics.TilePx, (feetRow + 1) * PlayerPhysics.TilePx - PlayerPhysics.HitboxHeightPx,
            (right - left) * PlayerPhysics.TilePx, PlayerPhysics.HitboxHeightPx);

    private static bool LowTopUnder(ITileGrid grid, float x, float w, int row)
    {
        int c0 = (int)MathF.Floor((x + 0.01f) / PlayerPhysics.TilePx), c1 = (int)MathF.Floor((x + w - 0.01f) / PlayerPhysics.TilePx);
        for (int c = c0 - 1; c <= c1 + 1; c++)
            if (grid.Get(c, row).IsLowTop) return true;
        return false;
    }

    private static bool Holds(ITileGrid grid, float x, float w, int row)
    {
        int c0 = (int)MathF.Floor((x + 0.01f) / PlayerPhysics.TilePx), c1 = (int)MathF.Floor((x + w - 0.01f) / PlayerPhysics.TilePx);
        for (int c = c0; c <= c1; c++)
            if (grid.Get(c, row).IsStandable) return true;
        return false;
    }

    /// <summary>The hitbox (px) overlaps a tile the run must not touch: a block (any shape), liquid, lava, hazard / cactus,
    /// a closed door, a cobweb (it would stop the run) or an unknown tile. (Decorations, torches and trees are passable.)</summary>
    private static bool Touches(ITileGrid grid, float x, float top, float w, float h)
    {
        const float T = PlayerPhysics.TilePx;
        int c0 = (int)MathF.Floor((x + 0.01f) / T), c1 = (int)MathF.Floor((x + w - 0.01f) / T);
        int r0 = (int)MathF.Floor((top + 0.01f) / T), r1 = (int)MathF.Floor((top + h - 0.01f) / T);
        for (int c = c0; c <= c1; c++)
            for (int r = r0; r <= r1; r++)
            {
                var t = grid.Get(c, r);
                if (t.Kind is not (TileKind.Air or TileKind.Platform) || t.Web) return true;
            }
        return false;
    }
}
