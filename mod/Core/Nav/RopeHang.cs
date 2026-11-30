using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>What to do from a rope hang to get on down.</summary>
public enum HangWay
{
    /// <summary>The rope reaches a floor, or ends within a safe fall of one: ride down (a walk does it).</summary>
    Ride,
    /// <summary>Rope in the inventory: hang it on below the rope's end and slide down (<see cref="RopeClimb.StartHanging"/>).</summary>
    Extend,
    /// <summary>No rope, but a known floor below and platforms/blocks: a walk builds down to it.</summary>
    Build,
    /// <summary>Nothing to go down with: say so (the way out is back up the rope).</summary>
    Stuck,
}

/// <param name="Col">The rope's column.</param>
/// <param name="Hang">The hanging body's left column.</param>
/// <param name="Feet">The hanging feet row.</param>
/// <param name="RopeBottom">The rope's lowest row.</param>
/// <param name="FloorFeet">Feet row of the first known floor under the hanging body (null: none in view: dark, liquid
/// or a hazard first, or deeper than <see cref="RopeHang.LookRows"/>).</param>
public readonly record struct HangView(int Col, int Hang, int Feet, int RopeBottom, int? FloorFeet)
{
    /// <summary>Rows the body falls off the rope's end before the floor (0: the rope reaches it; null: no floor known).</summary>
    public int? Drop => FloorFeet is int f ? Math.Max(0, f - (RopeBottom + RopeHang.EndFeet)) : null;
}

/// <summary>
/// A body hanging still on a rope is a valid start state for every movement tool. Seen in play: move_to left the bot
/// hanging on a rope that ended 25+ rows over a cave floor, and explore down / dig_shaft answered "no shaft column
/// works: digging on would drop 25 tiles" (they took the hang for a stand), nothing else got it off: a Recall Potion
/// did. <see cref="Look"/> reads the hang from the fair grid, <see cref="Choose"/> picks the way down.
/// Pure: grid + kinematics in.
/// </summary>
public static class RopeHang
{
    /// <summary>Rows under the feet searched for a floor.</summary>
    public const int LookRows = 300;
    /// <summary>Feet row below the rope's last row when the body leaves its end (the grab row passes it).</summary>
    public const int EndFeet = 3;

    /// <summary>Null when the body doesn't hang still on a rope.</summary>
    public static HangView? Look(ITileGrid g, PlayerKinematics k)
    {
        if (!RopeRide.Hanging(k, g)) return null;
        int col = RopeClimb.CentreColumn(k), rb = RopeClimb.GrabRow(k);
        while (g.Get(col, rb + 1).Rope) rb++;
        var here = NavMath.StandingTile(k);
        int x0 = (int)MathF.Floor(k.X), x1 = (int)MathF.Floor(k.X + PlayerPhysics.HitboxWidth - 0.01f);
        // A wall the hanging hitbox only clips (centred on the rope it overlaps the next column by 2 px) is no body column.
        if (x0 < col && g.Get(x0, here.Y).IsSolid) x0++;
        if (x1 > col && g.Get(x1, here.Y).IsSolid) x1--;
        int? floor = null;
        for (int r = here.Y + 1; r <= here.Y + LookRows && floor == null; r++)
        {
            bool stop = false;
            for (int c = x0; c <= x1; c++)
            {
                var t = g.Get(c, r);
                if (t.IsStandable) floor = r - 1;
                else if (t.Kind != TileKind.Air) stop = true;
            }
            if (stop && floor == null) break;
        }
        return new HangView(col, x0, here.Y, rb, floor);
    }

    public static HangWay Choose(HangView v, int safeFall, bool noFallDamage, int ropes, int buildItems)
    {
        if (v.Drop is int d && (d <= safeFall || noFallDamage)) return HangWay.Ride;
        if (ropes > 0) return HangWay.Extend;
        if (v.FloorFeet != null && buildItems > 0) return HangWay.Build;
        return HangWay.Stuck;
    }

    /// <summary>Appended to a failed walk's reason when the player ends hanging on a rope: where it hangs and what works
    /// from there (the reason alone, "unreachable" or "goal_not_standable", read as a dead end in play).</summary>
    public static string Note(HangView v, int ropes) =>
        $"you hang on the rope in column {v.Col} (feet row {v.Feet}; it ends at y={v.RopeBottom}"
        + (v.Drop is int d ? d == 0 ? ", on the floor" : $", {d} rows over the floor" : ", no floor in view below") + "): from the hang "
        + "move_to rides it to a ledge beside it, its top or the floor under it"
        + (ropes > 0 ? ", and with your Rope move_to / explore down / dig_shaft hang it on below the end"
            : "; with Rope in the inventory move_to / explore down / dig_shaft hang it on below the end")
        + "; mine_area cuts the wall beside you, build_platforms builds out from the rope";

    /// <summary>The LLM-facing reason of <see cref="HangWay.Stuck"/>.</summary>
    public static string StuckReason(HangView v) =>
        $"hanging on the rope in column {v.Col} at feet row {v.Feet}: it ends at y={v.RopeBottom}, "
        + (v.Drop is int d ? $"{d} rows above the floor (more than a safe fall)" : "with no floor in view below")
        + " and there is no rope to hang on below it" + (v.FloorFeet != null ? " and no platforms or blocks to build down with" : "")
        + ": move_to back up the rope (a ledge beside it or its top), mine_area the wall beside you to cut a ledge, or bring Rope"
        + " (explore down / dig_shaft / move_to hang it on from the rope's end)";
}
