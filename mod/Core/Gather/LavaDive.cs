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
}
