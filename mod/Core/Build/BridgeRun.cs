using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Build;

/// <summary>What <see cref="BridgeRun.Decide"/> wants this tick: place the row's front tile, mine a corridor tile, or
/// only move.</summary>
public enum BridgeAct { None, Place, Mine }

/// <param name="Act">What the use key does this tick.</param>
/// <param name="Tile">The tile aimed at (Place: the front tile; Mine: the corridor tile).</param>
/// <param name="Key">Move key: -1 left, +1 right, 0 none.</param>
/// <param name="StopX">Where the hitbox's left edge may go at most (the run's stop line, tiles).</param>
/// <param name="Blocked">The first column ahead the body can't enter yet (corridor tiles still standing), or null.</param>
/// <param name="ToMine">Corridor tiles still standing from the body up to the lookahead (near columns first, top row first).</param>
public readonly record struct BridgeRunStep(BridgeAct Act, TilePoint? Tile, int Key, float StopX, int? Blocked, int ToMine);

/// <summary>
/// build_platforms on one long row, the way a player builds a bridge (user: "usually a player is able to place and
/// walk at the same time"): keep running along the row, the cursor on the row's front tile (the first one not built
/// yet: the only one with something to attach to), the use key held so a block goes down every item use, and only
/// slow down where the body would otherwise step past what is built.
/// <list type="bullet">
/// <item>Stop line (<see cref="StopX"/>): the hitbox never goes over the front tile's column, and over danger
/// (<see cref="BridgeTip"/>) never over the newest tile either (<paramref name="margin"/> = 1): the body always stands
/// on finished blocks with a finished one ahead of its feet. Vanilla reach (5 tiles past the hitbox) is ~3 tiles past
/// that line, so the front stays in reach while the body runs up to it; the run steers there with the follower's
/// braking-distance limit (<see cref="PathFollower.SteerKey"/>), so it never needs to stop while placing keeps up and
/// halts on the line when it doesn't.</item>
/// <item>clear_above (<see cref="BridgeCorridor"/>): the corridor of the columns ahead (rows above the row, and a hot
/// row tile) is mined in the same flow with the pickaxe's own reach; a column with blocks still standing in its
/// corridor also stops the body (it can't walk into rock). Hand swaps are batched: once the pickaxe is out it mines
/// every corridor tile in reach before the block comes back, and the block is used while the front tile is in reach.</item>
/// </list>
/// </summary>
public static class BridgeRun
{
    /// <summary>How far short of a forbidden column the hitbox stops (tiles).</summary>
    public const float Pad = 0.05f;

    /// <summary>Columns past the front whose corridor is looked at (the pickaxe reaches ~4 past the hitbox).</summary>
    public const int Lookahead = 6;

    /// <summary>The hitbox's leftmost position allowed (dir &lt; 0) or rightmost left edge (dir &gt; 0): the hitbox stays out
    /// of the front tile's column (and of the <paramref name="margin"/> newest tiles' columns) and out of
    /// <paramref name="blocked"/>'s column.</summary>
    public static float StopX(int front, int dir, int margin, int? blocked)
    {
        if (dir > 0)
        {
            float lim = front - margin;
            if (blocked is { } b) lim = Math.Min(lim, b);
            return lim - Pad - PlayerPhysics.HitboxWidth;
        }
        float lo = front + 1 + margin;
        if (blocked is { } bl) lo = Math.Max(lo, bl + 1);
        return lo + Pad;
    }

    /// <summary>Slack kept inside reach when trailing (tiles).</summary>
    public const float TrailSlack = 0.6f;

    /// <summary>Over danger the body trails the front by as much as reach allows (<see cref="TrailSlack"/> inside it),
    /// never past the stop line: the bridge ahead of its feet is as long as it can be while placing goes on at full
    /// speed (engine 42: running up to the stop line, one tile behind the tip, was knocked off far more often than
    /// the stand-and-place way, whose stands are up to 3 tiles back).</summary>
    public static float TrailX(float stopX, int front, int dir, ReachSpec reach)
    {
        // Vanilla (Reach.InRange): right + range - 1 ≥ tile x, left - range ≤ tile x.
        float range = reach.RangeX + reach.TileBoost;
        float x = dir > 0 ? front - (range - 1f - TrailSlack) - PlayerPhysics.HitboxWidth : front + range - TrailSlack;
        return dir > 0 ? Math.Min(x, stopX) : Math.Max(x, stopX);
    }

    /// <summary>Is the hitbox at or behind the stop line (with a little slack for a tick's sub-pixel overshoot)?</summary>
    public static bool Behind(PlayerKinematics k, float stopX, int dir) => (k.X - stopX) * dir <= 0.02f;

    /// <summary>
    /// One tick of the run. <paramref name="front"/> is the row tile to build next (empty, or a hot tile clear_above
    /// replaces); the row between the body and it is built. <paramref name="mining"/>: the pickaxe was used last tick
    /// (keeps a mining batch going). <paramref name="canMine"/>: a pickaxe is there and clear_above is on
    /// (<paramref name="clearRows"/> &gt; 0).
    /// </summary>
    public static BridgeRunStep Decide(ITileGrid g, PlayerKinematics k, int rowY, int front, int dir, int margin, int clearRows,
        ReachSpec placeReach, ReachSpec pickReach, bool mining, bool canMine, float brake, Func<int, int, bool>? isHot = null,
        bool trail = false)
    {
        int? blocked = null;
        var mine = new List<TilePoint>();
        if (clearRows > 0)
        {
            int lead = dir > 0 ? (int)MathF.Floor(k.X + PlayerPhysics.HitboxWidth - 0.001f) : (int)MathF.Floor(k.X);
            for (int x = lead; (x - front) * dir <= Lookahead; x += dir)
            {
                var c = BridgeCorridor.Column(g, x, rowY, clearRows, isHot ?? ((_, _) => false));
                // Mine top row first: whatever might fall (sand) then falls into a column already being opened.
                c.Mine.Sort((a, b) => a.Y.CompareTo(b.Y));
                bool above = c.Mine.Exists(t => t.Y < rowY) || c.Protected.Count > 0;
                if (above && blocked == null) blocked = x;
                if (canMine) mine.AddRange(c.Mine);
            }
        }
        float stop = StopX(front, dir, margin, blocked);
        int key = PathFollower.SteerKey(trail ? TrailX(stop, front, dir, placeReach) : stop, k.X, k.VelX, brake);
        bool behind = Behind(k, stop, dir);
        var ft = new TilePoint(front, rowY);
        bool frontOpen = g.Get(ft).Kind is not (TileKind.Solid or TileKind.Platform);
        bool placeReady = frontOpen && behind && Reach.FromKinematics(k, ft, placeReach);
        TilePoint? dig = null;
        foreach (var t in mine)
            if (Reach.FromKinematics(k, t, pickReach)) { dig = t; break; }
        if (dig is { } d && (mining || !placeReady)) return new(BridgeAct.Mine, d, key, stop, blocked, mine.Count);
        if (placeReady) return new(BridgeAct.Place, ft, key, stop, blocked, mine.Count);
        return new(BridgeAct.None, null, key, stop, blocked, mine.Count);
    }
}
