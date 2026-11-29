using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>
/// Catch a rope while falling: a fall that would end fatally (an unplanned one: knocked off, a missed grab, a rope that
/// ended) passes a rope in or beside the body's fall line. Vanilla grabs a rope when Up or Down is held and the hitbox
/// centre's column holds rope at the grab row (<see cref="RopeClimb.GrabRow"/>), at any fall speed, and fall damage
/// then counts from the rope. So: steer the centre over the nearest rope column ahead and hold Up. Fair: only rope the
/// grid shows (seen, or on the map). Pure: grid + kinematics in, the column / keys out.
/// </summary>
public static class RopeCatch
{
    /// <summary>Rows below the grab row searched for rope.</summary>
    public const int LookRows = 40;

    /// <summary>The rope column to steer into (null: none in reach). Columns nearer the centre first; one two columns
    /// over only with rope far enough below to drift there in time.</summary>
    public static int? Column(ITileGrid g, PlayerKinematics k)
    {
        if (k.VelY <= 0f) return null;
        int cc = RopeClimb.CentreColumn(k), gr = RopeClimb.GrabRow(k);
        foreach (int dc in new[] { 0, -1, 1, -2, 2 })
        {
            int c = cc + dc;
            // Drift time: about 4 rows of fall per column over at full fall speed.
            int from = gr + Math.Max(0, Math.Abs(dc) * 4 - 2);
            for (int r = from; r <= gr + LookRows; r++)
            {
                var t = g.Get(c, r);
                if (t.Rope) return c;
                if (t.IsSolid) break; // a block in that column first: the body lands (or is stopped) there
            }
        }
        return null;
    }

    /// <summary>Keys for catching the rope in column <paramref name="col"/>: Up held, the centre steered over it.</summary>
    public static ControlIntent Steer(PlayerKinematics k, int col)
    {
        float centre = k.X + PlayerPhysics.HitboxWidth / 2f, target = col + 0.5f, d = target - centre;
        // Aim for the middle; within the column only damp the drift.
        bool right = d > 0.2f || (Math.Abs(d) <= 0.2f && k.VelX < -0.05f);
        bool left = d < -0.2f || (Math.Abs(d) <= 0.2f && k.VelX > 0.05f);
        return new ControlIntent { Up = true, Right = right && !left, Left = left && !right };
    }
}
