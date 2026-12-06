using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Observe;

namespace LlmPlayer.Core.Inventory;

/// <summary>Whether a dropped item would go into the inventory.</summary>
public enum DropFit
{
    /// <summary>Stacks onto a stack the player has (or goes to the coin/ammo slots).</summary>
    Stacks,
    /// <summary>Needs a free main slot, and there is one.</summary>
    FreeSlot,
    /// <summary>Doesn't fit: no free slot, nothing to stack onto.</summary>
    NoRoom,
    /// <summary>A heart / mana star / other pickup: used up on touch, never takes a slot.</summary>
    Pickup,
    /// <summary>Vanilla won't pick it up whatever room there is: an Encumbering Stone in the inventory blocks every
    /// item pickup.</summary>
    Blocked,
}

/// <summary>What the drop rules know about one visible dropped item (from vanilla's Item, fair vision only).</summary>
/// <param name="Id">The entity id get_entities reports (1000 + Main.item index).</param>
/// <param name="Value">Sell value of the whole stack in copper (vanilla <c>value</c> / 5 per item).</param>
/// <param name="Thrown">The AI threw it away on purpose (drop_item): never fetched.</param>
public sealed record DropFacts(int Id, string Name, int Stack, long Value, int Rarity, int X, int Y, double Distance,
    DropFit Fit, bool Coin = false, bool Potion = false, bool Thrown = false)
{
    public bool Fits => Fit is not (DropFit.NoRoom or DropFit.Blocked);
}

/// <summary>Result of the there-and-back route check to a drop (Pathfinder rules: no lava, no drowning, no fatal falls;
/// here also no digging and no building).</summary>
/// <param name="Safe">A route there and back exists.</param>
/// <param name="Seconds">Estimated time there and back (<see cref="DetourMath.Seconds"/>), when safe.</param>
/// <param name="Why">Why not, when not safe ("no route: …", "no way back: …").</param>
public readonly record struct DropRoute(bool Safe, double Seconds, string? Why)
{
    public static DropRoute InReach => new(true, 0, null);
}

/// <summary>
/// set_reflexes <c>auto_pickup</c>: the LLM's standing order for drops worth a short detour. Default off with an empty
/// list: the mod never decides on its own what is worth fetching (the LLM sees drops in get_state's nearbyDrops and
/// fetches what it wants with pick_up_items). <see cref="Always"/> holds item names (any part, ignoring case, like
/// find's name filter) and the category words in <see cref="DropRules.Categories"/>.
/// </summary>
public sealed record AutoPickupSettings(bool Enabled = false, int Radius = AutoPickupSettings.DefaultRadius,
    double MaxDetourSeconds = AutoPickupSettings.DefaultMaxDetour, IReadOnlyList<string>? Always = null,
    IReadOnlyList<string>? Never = null, long? MinValue = null)
{
    public const int DefaultRadius = 12, MaxRadius = 30;
    public const double DefaultMaxDetour = 5, MaxDetourLimit = 20;

    public IReadOnlyList<string> AlwaysList => Always ?? Array.Empty<string>();
    public IReadOnlyList<string> NeverList => Never ?? Array.Empty<string>();

    /// <summary>On and with something to fetch: names on <see cref="Always"/> or a <see cref="MinValue"/>.</summary>
    public bool Active => Enabled && (AlwaysList.Count > 0 || MinValue is > 0);
}

/// <summary>When the auto-pickup reflex may leave the task for a detour (<see cref="DropRules.MayDetour"/>).</summary>
/// <param name="TaskName">The running task (null = idle: never; the LLM is thinking and expects the player to stay put).</param>
/// <param name="TaskBusy">The task must keep the controls (attack, an item use under way: <c>TaskPhase.Busy</c>).</param>
/// <param name="BossAlive">Any boss is alive (get_state's boss list): never during a boss fight.</param>
/// <param name="ReflexActive">Auto-defend, surfacing, under fire, rim back-off or another reflex owns the controls.</param>
/// <param name="HostileNear">A visible hostile within <see cref="DropRules.HostileClearTiles"/>.</param>
/// <param name="TicksSinceHurt">Ticks since the player last took a hit.</param>
/// <param name="Standing">On the ground (velocity.Y 0), not in liquid, no item swing in progress.</param>
/// <param name="SecondsUsed">Detour time this task has already spent on auto-pickups.</param>
public readonly record struct DetourContext(string? TaskName, bool TaskBusy, bool BossAlive, bool ReflexActive,
    bool HostileNear, int TicksSinceHurt, double LifeFraction, bool Standing, double SecondsUsed);

/// <summary>
/// Drop rules (pure): what the auto-pickup reflex may fetch and when, the detour time estimate, and the notes tasks
/// end with about drops left lying around. The LLM decides what is worth fetching; these rules only keep its standing
/// order (set_reflexes auto_pickup) safe and cheap.
/// </summary>
public static class DropRules
{
    /// <summary>No detour while a visible hostile is this close (a fight may not be over).</summary>
    public const int HostileClearTiles = 15;
    /// <summary>No detour for this long after a hit (under fire, or a fight that just ended badly).</summary>
    public const int HurtQuietTicks = 3 * 60;
    /// <summary>No detour below this life fraction.</summary>
    public const double MinLifeFraction = 0.5;
    /// <summary>A task spends at most this many times max_detour_s on auto-pickups in all.</summary>
    public const int TaskBudgetDetours = 4;

    /// <summary>A drop at tile (x,y) with lava in its tile, under it or beside it (in a pool, over it, or on the rim): a
    /// player without lava immunity never goes after it (seen in play: pick_up_items kept walking into a small pool
    /// after coins, 400 -> 102 life; a coin that sinks into lava burns anyway).</summary>
    public static bool InLava(ITileGrid g, int x, int y)
    {
        for (int dy = 0; dy <= 2; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (g.Get(x + dx, y + dy).Kind == TileKind.Lava) return true;
        return false;
    }

    /// <summary>The skip note for a drop in lava.</summary>
    public static string LavaSkip(string name, int stack, int x, int y) =>
        $"{(stack > 1 ? $"{name} x{stack}" : name)} lies in or next to lava at ({x},{y}): skipped (no lava immunity)";

    /// <summary>Tasks the reflex may pause for a detour: they walk or work in one place and resume where they left off
    /// (the detour walks back to the very tile it left). Not building, sheltering, NPC/chest/bed or blast tasks, and
    /// never while idle.</summary>
    public static readonly IReadOnlySet<string> PausableTasks = new HashSet<string>(StringComparer.Ordinal)
    {
        "move_to", "explore", "explore_caves", "mine", "mine_area", "mine_vein", "chop_tree", "collect", "wait",
    };

    /// <summary>Category words for <see cref="AutoPickupSettings.Always"/> / Never, besides plain names.</summary>
    public static readonly IReadOnlyList<string> Categories = new[] { "coins", "hearts", "stars", "potions", "ores", "bars", "gems" };

    private static readonly HashSet<string> Gems = new(StringComparer.OrdinalIgnoreCase)
        { "Amethyst", "Topaz", "Sapphire", "Emerald", "Ruby", "Diamond", "Amber" };

    /// <summary>Does one list entry (a category word or a name, any part ignoring case) match the drop?</summary>
    public static bool EntryMatches(string entry, DropFacts d)
    {
        switch (entry.Trim().ToLowerInvariant())
        {
            case "coins": return d.Coin;
            case "hearts": return d.Fit == DropFit.Pickup && d.Name.Equals("Heart", StringComparison.OrdinalIgnoreCase);
            case "stars": return d.Fit == DropFit.Pickup && d.Name.Contains("Star", StringComparison.OrdinalIgnoreCase);
            case "potions": return d.Potion;
            case "ores": return d.Name.EndsWith(" Ore", StringComparison.OrdinalIgnoreCase) || d.Name is "Hellstone" or "Meteorite";
            case "bars": return d.Name.EndsWith(" Bar", StringComparison.OrdinalIgnoreCase);
            case "gems": return Gems.Contains(d.Name);
        }
        return NameMatch.Matches(entry, d.Name);
    }

    /// <summary>On the standing order: not on Never, and on Always or worth at least MinValue; never a thrown item.</summary>
    public static bool Wanted(AutoPickupSettings s, DropFacts d)
    {
        if (d.Thrown || s.NeverList.Any(e => EntryMatches(e, d))) return false;
        if (s.AlwaysList.Any(e => EntryMatches(e, d))) return true;
        return s.MinValue is > 0 && d.Value >= s.MinValue;
    }

    /// <summary>Null when the reflex may detour now, else why not (for diagnostics).</summary>
    public static string? MayDetour(AutoPickupSettings s, DetourContext c)
    {
        if (!s.Active) return "off";
        if (c.TaskName == null || !PausableTasks.Contains(c.TaskName)) return "task";
        if (c.TaskBusy) return "busy";
        if (c.BossAlive) return "boss";
        if (c.ReflexActive) return "reflex";
        if (c.HostileNear) return "hostile";
        if (c.TicksSinceHurt < HurtQuietTicks) return "hurt";
        if (c.LifeFraction < MinLifeFraction) return "life";
        if (!c.Standing) return "moving";
        if (c.SecondsUsed >= s.MaxDetourSeconds * TaskBudgetDetours) return "budget";
        return null;
    }

    /// <summary>Wanted drops within the radius that fit, nearest first: the ones worth a route check.</summary>
    public static List<DropFacts> Candidates(AutoPickupSettings s, IEnumerable<DropFacts> drops) =>
        drops.Where(d => d.Distance <= s.Radius && d.Fits && Wanted(s, d)).OrderBy(d => d.Distance).ToList();

    /// <summary>Whether a checked route is good enough for a detour: safe, and there and back within max_detour_s.</summary>
    public static string? RouteVerdict(AutoPickupSettings s, DropRoute r) =>
        !r.Safe ? r.Why ?? "no safe route"
        : r.Seconds > s.MaxDetourSeconds ? $"detour ~{r.Seconds:0.#} s > max_detour_s {s.MaxDetourSeconds:0.#}"
        : null;

    /// <summary>Drops worth mentioning when a task ends ("left behind"): anything with a sell value or above white rarity,
    /// not thrown away, not a pickup (hearts vanish), and fitting (the full-inventory note covers the rest). Most valuable
    /// first, then nearest.</summary>
    public static List<DropFacts> Notable(IEnumerable<DropFacts> drops) =>
        drops.Where(d => !d.Thrown && d.Fit is DropFit.Stacks or DropFit.FreeSlot && (d.Value > 0 || d.Rarity > 0))
            .OrderByDescending(d => d.Value).ThenBy(d => d.Distance).ToList();

    /// <summary>Most tiles a pick-up walk digs to fetch a sealed-in drop (<see cref="DigFetch"/>).</summary>
    public const int MaxDigFetchTiles = 12;

    /// <summary>Dig to a drop the walks (no digging) found unreachable: it lies still (sealed in, e.g. ore mine_vein mined
    /// through a pocket's wall: the pocket stays closed), is worth something (<see cref="Notable"/>'s rule: value or
    /// rarity; dug blocks aren't) and there is a pickaxe. Seen in instance 0: Chlorophyte Ore left in sealed pockets.</summary>
    public static bool DigFetch(bool resting, string? walkFailure, long value, int rarity, int pickPower) =>
        resting && pickPower > 0 && (value > 0 || rarity > 0) && walkFailure?.StartsWith("unreachable") == true;

    public const int MaxLeftListed = 4;

    /// <summary>"left behind: Lens x2 (100 c) at (120,40) 9 tiles, … — pick_up_items {items: [...]} if worth it". Null when none.</summary>
    public static string? LeftBehindNote(IReadOnlyList<DropFacts> notable)
    {
        if (notable.Count == 0) return null;
        var parts = notable.Take(MaxLeftListed).Select(Describe);
        string more = notable.Count > MaxLeftListed ? $" (+{notable.Count - MaxLeftListed} more)" : "";
        return $"left behind: {string.Join(", ", parts)}{more} — pick_up_items {{items: [names or ids]}} if worth it";
    }

    public const int StepTopListed = 2;

    /// <summary>A run_plan step's one short drop line instead of the full "left behind: …" and "auto-pickup skipped: …"
    /// notes: "drops left: 5 within 12 tiles, top Gold Coin x3 (3 g) at (120,40), Lens x2 (2 s) at (118,41); 3 auto-pickup
    /// skips". Seen in real play: those notes repeated in every step made each run_plan reply ~2.5k tokens and used up the
    /// player's context; get_state nearbyDrops lists them all when wanted. Null when there is nothing to say.</summary>
    public static string? StepDropLine(IReadOnlyList<DropFacts> notable, int autoPickupSkips, int radius = 12)
    {
        if (notable.Count == 0 && autoPickupSkips <= 0) return null;
        var parts = new List<string>();
        if (notable.Count > 0)
            parts.Add($"drops left: {notable.Count} within {radius} tiles, top " + string.Join(", ", notable.Take(StepTopListed)
                .Select(d => (d.Stack > 1 ? $"{d.Name} x{d.Stack}" : d.Name) + $" ({Coins(d.Value)}) at ({d.X},{d.Y})")));
        if (autoPickupSkips > 0) parts.Add($"{autoPickupSkips} auto-pickup skip{(autoPickupSkips == 1 ? "" : "s")}");
        return string.Join("; ", parts);
    }

    public static string Describe(DropFacts d) =>
        (d.Stack > 1 ? $"{d.Name} x{d.Stack}" : d.Name) + $" ({Coins(d.Value)}) at ({d.X},{d.Y}) {d.Distance:0} tiles";

    /// <summary>Copper as the game shows money: "2 g 50 s", "35 c", "0 c".</summary>
    public static string Coins(long copper)
    {
        if (copper <= 0) return "0 c";
        var parts = new List<string>();
        long p = copper / 1_000_000, g = copper / 10_000 % 100, s = copper / 100 % 100, c = copper % 100;
        if (p > 0) parts.Add($"{p} p");
        if (g > 0) parts.Add($"{g} g");
        if (s > 0) parts.Add($"{s} s");
        if (c > 0) parts.Add($"{c} c");
        return string.Join(" ", parts);
    }
}

/// <summary>
/// The there-and-back route check of a pickup detour: a walk to any stand within grab range, then back to the start, both
/// planned with the Pathfinder's safety rules (no lava, no drowning, no fatal or damaging falls) and without digging or
/// building, at most <paramref name="maxNodes"/> nodes a leg. An item down a drop the body can't climb back out of has
/// no way back; one lying in lava is only reachable from a dry stand within grab range.
/// </summary>
public static class DropRoutes
{
    public static DropRoute Check(ITileGrid grid, TilePoint here, TilePoint item, IReadOnlySet<TilePoint> stands,
        MovementProfile profile, int maxNodes = 4000)
    {
        var opts = new PathOptions(AllowDig: false, AllowBuild: false, MaxNodes: maxNodes, GoalTolerance: 0, GoalSet: stands);
        var there = Pathfinder.FindPath(grid, here, item, profile, opts);
        if (!there.Success) return new DropRoute(false, 0, "no route: " + (there.FailureReason ?? "unreachable"));
        var end = there.Steps.Count > 0 ? there.Steps[^1].Pos : here;
        var back = Pathfinder.FindPath(grid, end, here, profile, opts with { GoalSet = null, GoalTolerance = 1 });
        if (!back.Success) return new DropRoute(false, 0, "no way back: " + (back.FailureReason ?? "unreachable"));
        return new DropRoute(true, DetourMath.Seconds(here, there.Steps) + DetourMath.Seconds(end, back.Steps), null);
    }
}

/// <summary>Time estimate of a walk along planned steps (no digging/building in pickup detours). Calibrated against the
/// engine (default run speed ~11 tiles/s top, with acceleration and stops between steps).</summary>
public static class DetourMath
{
    public const double WalkPerTile = 0.11, StepUp = 0.2, JumpBase = 0.45, JumpPerTile = 0.05, FallBase = 0.15,
        FallPerTile = 0.04, Drop = 0.3, SwimPerTile = 0.3, Door = 0.5, Other = 1.0;

    public static double Seconds(TilePoint start, IReadOnlyList<PathStep> steps)
    {
        double t = 0;
        var at = start;
        foreach (var s in steps)
        {
            int dx = Math.Abs(s.Pos.X - at.X), dy = s.Pos.Y - at.Y;
            t += s.Kind switch
            {
                MoveKind.Walk => WalkPerTile * Math.Max(1, dx),
                MoveKind.StepUp => StepUp,
                MoveKind.Jump => JumpBase + JumpPerTile * (dx + Math.Abs(dy)),
                MoveKind.Fall => FallBase + FallPerTile * Math.Max(0, dy) + WalkPerTile * dx,
                MoveKind.DropThrough => Drop,
                MoveKind.Swim => SwimPerTile * Math.Max(1, dx + Math.Abs(dy)),
                MoveKind.OpenDoor or MoveKind.CloseDoor => Door,
                _ => Other,
            };
            at = s.Pos;
        }
        return Math.Round(t, 1);
    }
}
