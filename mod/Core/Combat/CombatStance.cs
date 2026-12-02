using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Combat;

/// <summary>Hold = stand and fight; StepToward/StepAway = walk straight at / away from the target (no pathfinding);
/// PathToward = pathfind toward it (MoveToTask).</summary>
public enum StanceMove { Hold, StepToward, StepAway, PathToward }

/// <summary>Where to stand relative to the target. dx/dy: target minus player, in tiles (y down).</summary>
public static class CombatStance
{
    public const float RangedMinTiles = 8f, RangedMaxTiles = 15f;

    /// <summary>Within this distance (and roughly level) melee walks straight at the target instead of pathfinding.</summary>
    public const float DirectChaseTiles = 6f, DirectChaseMaxDy = 2f;

    /// <summary>Ranged weapons fire while approaching up to this far beyond the band.</summary>
    public const float RangedFireSlackTiles = 5f;

    public static StanceMove Decide(WeaponStyle style, float dx, float dy, float reachTiles, bool lineOfSight)
    {
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (style == WeaponStyle.Melee)
        {
            if (dist <= reachTiles) return StanceMove.Hold;
            if (dist <= DirectChaseTiles && MathF.Abs(dy) <= DirectChaseMaxDy) return StanceMove.StepToward;
            return StanceMove.PathToward;
        }
        if (!lineOfSight || dist > RangedMaxTiles) return StanceMove.PathToward;
        if (dist < RangedMinTiles) return StanceMove.StepAway;
        return StanceMove.Hold;
    }

    /// <summary>Is it worth pressing use this tick? Melee: target within reach + 1 tile (it may step in).
    /// Ranged: clear line of sight and within the band's max + slack.</summary>
    public static bool ShouldFire(WeaponStyle style, float dist, float reachTiles, bool lineOfSight) =>
        style == WeaponStyle.Melee
            ? dist <= reachTiles + 1f
            : lineOfSight && dist <= RangedMaxTiles + RangedFireSlackTiles;
}

/// <summary>Modest target leading for projectiles: aim where the target will be after the projectile's straight-line
/// travel time (capped), along a jumping target's fall when its gravity is given.</summary>
public static class AimLead
{
    public const float MaxLeadTicks = 30f;

    /// <summary>All values in pixels and pixels/tick. Returns the point to aim at.</summary>
    /// <param name="maxLeadTicks">Cap on the lead (default <see cref="MaxLeadTicks"/>); a target moving steadily (the
    /// Wall of Flesh) can be led over the whole flight.</param>
    public static (float X, float Y) AimPoint(float shooterX, float shooterY, float targetX, float targetY,
        float targetVelX, float targetVelY, float projectileSpeed, float maxLeadTicks = MaxLeadTicks,
        float targetGravity = 0f, float floorY = float.MaxValue)
    {
        if (projectileSpeed <= 0f) return (targetX, targetY);
        float dx = targetX - shooterX, dy = targetY - shooterY;
        float t = MathF.Min(MathF.Sqrt(dx * dx + dy * dy) / projectileSpeed, maxLeadTicks);
        // A target in mid-jump falls back (gravity, px/tick²) and stops on its floor (y of its centre standing there):
        // led in a straight line, a hopping slime was aimed far above its arc (engine 242: Toxic Sludge 9 of 20 missed).
        float y = targetY + targetVelY * t + 0.5f * targetGravity * t * t;
        return (targetX + targetVelX * t, MathF.Min(y, MathF.Max(floorY, targetY)));
    }
}

/// <summary>
/// May the player take a couple of blind steps sideways (kiting / closing in without a path)? Checks the two columns
/// ahead of the 2-wide body: no lava, hazard or hot block in body height, and a standable floor at most 3 tiles down
/// whose first non-air tile isn't liquid, a hazard, unknown or hot (Hellstone, Hellstone Brick, Meteorite without
/// fire-block immunity). Walls are fine (the walker jumps).
/// </summary>
public static class StepSafety
{
    public const int MaxDrop = 3;

    /// <param name="stand">The standing (feet) tile: body occupies stand.X..X+1, Y-2..Y.</param>
    /// <param name="dir">+1 right, -1 left.</param>
    public static bool IsSafe(ITileGrid g, TilePoint stand, int dir)
    {
        int first = dir > 0 ? stand.X + 2 : stand.X - 1;
        for (int i = 0; i < 2; i++)
            if (!ColumnSafe(g, first + i * Math.Sign(dir), stand.Y)) return false;
        return true;
    }

    /// <summary>A solid tile in the body's height right next to it in <paramref name="dir"/>: worth a jump when the
    /// player is stopped there. (A stop alone isn't: turning around passes through zero speed, and a needless jump
    /// under a hopping boss is the worst place to be.)</summary>
    public static bool WallAhead(ITileGrid g, TilePoint stand, int dir)
    {
        if (dir == 0) return false;
        int x = dir > 0 ? stand.X + 2 : stand.X - 1;
        for (int y = stand.Y - 2; y <= stand.Y; y++)
            if (g.Get(x, y).Kind == TileKind.Solid) return true;
        return false;
    }

    /// <summary>Column <paramref name="x"/> for a body standing at row <paramref name="y"/>: no lava/hazard in body
    /// height and a standable floor at most <see cref="MaxDrop"/> tiles down (first non-air tile solid or platform).</summary>
    public static bool ColumnSafe(ITileGrid g, int x, int y)
    {
        for (int by = y - 2; by <= y; by++)
        {
            var t = g.Get(x, by);
            // (A hot block in body height: stepping there presses against it. Hot is only set without fire-block immunity.)
            if (t.Kind is TileKind.Lava or TileKind.Hazard || t.Hot) return false;
        }
        for (int fy = y + 1; fy <= y + MaxDrop; fy++)
        {
            var t = g.Get(x, fy);
            if (t.Kind == TileKind.Air) continue;
            // Never onto a burning floor (Hellstone, Hellstone Brick, Meteorite: Burning, 30 life a second): instance 0
            // died fighting a Hellbat and a Demon on top of a ruined Hellstone Brick tower, 400 life in 15 s.
            return t.Kind is TileKind.Solid or TileKind.Platform && !t.Hot;
        }
        return false;
    }
}
