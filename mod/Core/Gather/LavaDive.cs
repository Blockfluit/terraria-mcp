using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

/// <summary>
/// Working in lava with lava immunity (the Obsidian Skin buff: immune to lava, On Fire! and the hot blocks for 6
/// minutes, wiki "Obsidian Skin Potion"; lava slows like water but never takes breath, wiki "Breath meter": "Lava no
/// longer activates the breath meter"; the game places no block or platform into lava, checked in the engine).
/// Instance 0, potion on: mine_vein at Hellstone in a lava lake waded in, the grapple reflex pulled it out again
/// (back and forth between two tiles), the lava-escape reflex picked a goal it couldn't reach, 2.5 minutes of the
/// potion went by and the player ended sunk on the lake's floor.
/// <list type="bullet">
/// <item>While the immunity lasts the lava hazard reflexes stand down for a task that works in lava
/// (<see cref="WorksInLava"/>): no grapple "out of the lava", no lava escape, no rim back-off at a lava edge.</item>
/// <item>The clock is the buff's time left. A dive is only started with <see cref="EnterTicks"/> left, and with less
/// than <see cref="LeaveTicks"/> the player is taken out of the lava, whatever task runs (which is stopped with the
/// reason). Both grow with the depth: every row of lava over the head adds <see cref="TicksPerRow"/>.</item>
/// <item>The way out is walked along the bottom and jumped, or dug as a stair through the bank (the pickaxe works in
/// lava; nothing can be built in it).</item>
/// </list>
/// </summary>
public static class LavaDive
{
    /// <summary>Leave the lava with less than this much immunity left (plus <see cref="TicksPerRow"/> per row of depth).</summary>
    public const int LeaveTicks = 30 * 60;
    /// <summary>Extra margin a new dive needs on top of the leave time.</summary>
    public const int EnterMarginTicks = 15 * 60;
    public const int TicksPerRow = 2 * 60;
    /// <summary>Rows of lava looked for over the head.</summary>
    public const int MaxDepthScan = 40;

    /// <summary>Tasks whose own work may be in lava: the reflexes leave them there while the immunity lasts.</summary>
    public static bool WorksInLava(string? task) =>
        task is "mine" or "mine_vein" or "mine_area" or "collect" or "pick_up_items";

    /// <summary>Immunity time below which the player must be out of lava <paramref name="depth"/> rows deep over the head.</summary>
    public static int LeaveAt(int depth) => LeaveTicks + TicksPerRow * Math.Max(0, depth);

    /// <summary>Immunity time a new dive (a stand in lava, <paramref name="depth"/> rows over its head) needs.</summary>
    public static int EnterTicks(int depth) => LeaveAt(depth) + EnterMarginTicks;

    /// <summary>The body is in lava and the immunity is about to end: get out now.</summary>
    public static bool MustLeave(bool inLava, bool immune, int ticksLeft, int depth) =>
        inLava && immune && ticksLeft < LeaveAt(depth);

    /// <summary>The lava hazard reflexes stand down: immune with time to spare and the task works in lava.</summary>
    public static bool StandDown(bool immune, int ticksLeft, int depth, string? task) =>
        immune && ticksLeft >= LeaveAt(depth) && WorksInLava(task);

    /// <summary>How deep the head of a body standing at <paramref name="stand"/> (feet-left) is under lava: the lava
    /// rows from the head's row up; 0 when the head row is free of it. Read on a grid that shows lava as lava.</summary>
    public static int Depth(ITileGrid g, TilePoint stand)
    {
        int d = 0;
        for (int y = stand.Y - 2; d < MaxDepthScan; y--)
        {
            if (g.Get(stand.X, y).Kind != TileKind.Lava && g.Get(stand.X + 1, y).Kind != TileKind.Lava) break;
            d++;
        }
        return d;
    }

    /// <summary>A body cell of the stand holds lava.</summary>
    public static bool InLava(ITileGrid g, TilePoint stand)
    {
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
                if (g.Get(stand.X + dx, stand.Y - dy).Kind == TileKind.Lava) return true;
        return false;
    }

    /// <summary>How far a way out is looked for around a stand in lava: dry ground this many tiles aside and at most
    /// <see cref="MaxRise"/> rows up (wading along the bottom, jumps, a short dug stair).</summary>
    public const int WayOutRadius = 20, MaxRise = 14;
    /// <summary>Rows scanned down for a lake's floor under a stand with no block under it.</summary>
    public const int MaxSink = 60;

    /// <summary>Where a body working at <paramref name="stand"/> ends up: the stand itself when a block holds a foot,
    /// else the floor under it (it sinks through lava, and a platform or a mined floor lets it through). Null when no
    /// floor is known within <see cref="MaxSink"/> rows (unseen depth).</summary>
    public static TilePoint? Bottom(ITileGrid g, TilePoint stand)
    {
        for (int y = stand.Y; y <= stand.Y + MaxSink; y++)
        {
            var a = g.Get(stand.X, y + 1);
            var b = g.Get(stand.X + 1, y + 1);
            if (a.Kind == TileKind.Unknown || b.Kind == TileKind.Unknown) return null;
            if (a.BlocksBody || b.BlocksBody) return new TilePoint(stand.X, y);
        }
        return null;
    }

    /// <summary>A stand with no block under either foot (a platform, a floor still to be built) and lava somewhere
    /// below it: whatever lets the body through (the platform's anchor mined, a drop through it) ends in that lava.
    /// Unseen cells below count as lava (unknown depth).</summary>
    public static bool OverLava(ITileGrid g, TilePoint stand)
    {
        if (g.Get(stand.X, stand.Y + 1).BlocksBody || g.Get(stand.X + 1, stand.Y + 1).BlocksBody) return false;
        for (int dx = 0; dx < 2; dx++)
            for (int y = stand.Y + 1; y <= stand.Y + MaxSink; y++)
            {
                var t = g.Get(stand.X + dx, y);
                if (t.Kind is TileKind.Lava or TileKind.Unknown) return true;
                if (t.BlocksBody) break;
            }
        return false;
    }

    /// <summary>Is there dry ground to get out to from a stand in lava: a stand with every body cell free of blocks,
    /// liquid, hazards and unseen tiles, within <see cref="WayOutRadius"/> columns and no more than
    /// <see cref="MaxRise"/> rows above it? Instance 0 ended on the floor of a lava lake about 40 rows under the vein
    /// it was mining, and the lava-escape reflex found no way out.</summary>
    public static bool WayOut(ITileGrid g, TilePoint stand)
    {
        for (int y = stand.Y - MaxRise; y <= stand.Y + 3; y++)
            for (int x = stand.X - WayOutRadius; x <= stand.X + WayOutRadius; x++)
                if (DryStand(g, new TilePoint(x, y))) return true;
        return false;
    }

    private static bool DryStand(ITileGrid g, TilePoint s)
    {
        if (!g.Get(s.X, s.Y + 1).BlocksBody || !g.Get(s.X + 1, s.Y + 1).BlocksBody) return false;
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                var t = g.Get(s.X + dx, s.Y - dy);
                if (t.BlocksBody || t.Kind is TileKind.Water or TileKind.Honey or TileKind.Lava or TileKind.Hazard or TileKind.Unknown) return false;
            }
        return true;
    }
}
