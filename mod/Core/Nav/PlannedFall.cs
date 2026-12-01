using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>Why a planned fall ends without fall damage.</summary>
public enum FallSafety
{
    /// <summary>The landing is within a safe fall of where the fall starts.</summary>
    SafeDrop,
    /// <summary>It ends in water / honey (any depth: liquid cancels fall damage).</summary>
    Liquid,
    /// <summary>It ends on a rope the walk grabs (a walk off an edge onto a rope, Up/Down held over it): the fall
    /// counts from the rope.</summary>
    RopeGrab,
    /// <summary>move_to's hellevator fall (<see cref="ShaftFall"/>): caught by the rope near the shaft's bottom.</summary>
    ShaftRope,
}

/// <summary>
/// The fall the walk is taking on purpose right now, published by the follower (move_to) for the fall rescues: "from
/// row <see cref="FromRow"/>, the hitbox centre between <see cref="CentreMin"/> and <see cref="CentreMax"/>, down to
/// <see cref="LastRow"/>, safe because <see cref="Why"/>". The rescues (rope catch, grappling hook) judge a fall fatal
/// with their own flight model, which knows nothing of the rope the walk is about to grab or the hold the plan relies
/// on; seen in instance 0 (player session 15): the hook rescue pulled the body back to the ledge each time move_to took
/// its long drop and the walk retried the same drop (~9 move_to calls for one descent). While the body stays on the
/// planned trajectory the rescues stand down; they step in as soon as it leaves it (knocked aside, fallen past the rope
/// it was to grab, or below the planned landing). A planned rope grab (<see cref="FallSafety.RopeGrab"/>) only keeps the
/// hook out: the rope catch may still grab that rope (a slide across a gap that misses the rope below).
/// </summary>
/// <param name="CentreMin">Leftmost hitbox centre x (tiles) of the trajectory, margin included.</param>
/// <param name="CentreMax">Rightmost hitbox centre x (tiles), margin included.</param>
/// <param name="FromRow">Feet row the fall starts from (the stand or the hang).</param>
/// <param name="LastRow">The deepest row the planned fall reaches: the landing's feet row, or for a rope grab the
/// rope's bottom row (compared with the grab row, <see cref="RopeClimb.GrabRow"/>).</param>
public sealed record PlannedFall(float CentreMin, float CentreMax, int FromRow, int LastRow, FallSafety Why)
{
    /// <summary>Columns the centre may stray beside the planned columns (a running walk-off drifts a little).</summary>
    public const float Margin = 1.5f;

    /// <summary>The body is on this fall's trajectory: centre within the columns, and not below the last row.</summary>
    public bool Covers(PlayerKinematics k)
    {
        float cx = k.X + PlayerPhysics.HitboxWidth / 2f;
        if (cx < CentreMin || cx > CentreMax) return false;
        int row = Why is FallSafety.RopeGrab or FallSafety.ShaftRope ? RopeClimb.GrabRow(k) : (int)MathF.Floor(k.Y + 0.001f);
        return row <= LastRow;
    }

    /// <summary>A fall from the stand (feet-left <paramref name="from"/>) to the stand <paramref name="to"/>: the body
    /// columns of both and everything between.</summary>
    public static PlannedFall Between(TilePoint from, TilePoint to, FallSafety why)
    {
        float a = Math.Min(from.X, to.X) + 1f, b = Math.Max(from.X, to.X) + 1f; // the 2-wide body's centre
        return new PlannedFall(a - Margin, b + Margin, from.Y, to.Y, why);
    }

    /// <summary>A walk off the stand <paramref name="from"/> onto the rope in column <paramref name="ropeCol"/> whose
    /// lowest row (of the segment grabbed) is <paramref name="ropeBottom"/>.</summary>
    public static PlannedFall OntoRope(TilePoint from, int ropeCol, int ropeBottom)
    {
        float a = Math.Min(from.X + 1f, ropeCol + 0.5f), b = Math.Max(from.X + 1f, ropeCol + 0.5f);
        return new PlannedFall(a - Margin, b + Margin, from.Y, ropeBottom, FallSafety.RopeGrab);
    }

    /// <summary>The hellevator fall: the centre within <see cref="Margin"/> of the column (as before), down to the rope's
    /// bottom.</summary>
    public static PlannedFall Shaft(ShaftFallPlan f, int fromRow) =>
        new(f.Col + 1f - Margin, f.Col + 1f + Margin, fromRow, f.RopeBottom, FallSafety.ShaftRope);
}
