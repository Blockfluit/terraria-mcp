using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using LlmPlayer.Nav;
using LlmPlayer.Observe;
using LlmPlayer.Tasks;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Inventory;

/// <summary>
/// Visible dropped items as the LLM sees them (rules in Core's <see cref="DropRules"/>): get_state's <c>nearbyDrops</c>,
/// the "left behind: …" note tasks end with, and the there-and-back route check (<see cref="TryRoute"/>) pick_up_items'
/// max_detour_s and the auto-pickup reflex use. Fair vision only (<see cref="Visibility.IsEntityVisible(Entity)"/>, the
/// tile grid the LLM sees). Main thread only.
/// </summary>
public static class Drops
{
    public const int StateRadius = 20, StateMax = 8, StateRouteChecks = 6, NoteRadius = 12;

    /// <summary>One visible dropped item reserved for this player (vanilla lets nobody else take it).</summary>
    public static DropFacts Facts(Player p, int i, int px, int py)
    {
        var it = Main.item[i];
        var (x, y) = EntityReader.TileOf(it);
        double d = Math.Round(Math.Sqrt((double)(x - px) * (x - px) + (double)(y - py) * (y - py)), 1);
        return new DropFacts(EntityReader.ItemIdOffset + i, it.Name, it.stack, Value(it), it.rare, x, y, d, Fit(p, it),
            Coin: it.IsACoin, Potion: it.healLife > 0 || it.healMana > 0 || (it.buffType > 0 && it.consumable),
            Thrown: PickUpTask.IsIgnored(i));
    }

    /// <summary>Sell value of the stack in copper (vanilla: a merchant pays value / 5).</summary>
    public static long Value(Item it) => (long)Math.Max(0, it.value / 5) * Math.Max(1, it.stack);

    public static DropFit Fit(Player p, Item it)
    {
        if (PickupBlock.Blocks(p, it)) return DropFit.Blocked;
        if (ItemID.Sets.IsAPickup[it.type]) return DropFit.Pickup;
        if (!p.ItemSpace(it).CanTakeItem) return DropFit.NoRoom;
        if (it.IsACoin) return DropFit.Stacks;
        for (int s = 0; s < 58; s++)
        {
            var own = p.inventory[s];
            if (own != null && !own.IsAir && own.type == it.type && own.stack < own.maxStack) return DropFit.Stacks;
        }
        return DropFit.FreeSlot;
    }

    /// <summary>Visible drops for this player within <paramref name="radius"/> tiles (unsorted).</summary>
    public static IEnumerable<(int Index, DropFacts Facts)> Visible(Player p, int radius)
    {
        var screen = Visibility.Screen;
        var (px, py) = StateReader.StandingTile(p);
        long r2 = (long)radius * radius;
        for (int i = 0; i < Main.maxItems; i++)
        {
            var it = Main.item[i];
            if (!it.active || it.IsAir || it.playerIndexTheItemIsReservedFor != p.whoAmI) continue;
            var (x, y) = EntityReader.TileOf(it);
            long dx = x - px, dy = y - py;
            if (dx * dx + dy * dy > r2 || !Visibility.IsEntityVisible(it, screen, p)) continue;
            yield return (i, Facts(p, i, px, py));
        }
    }

    /// <summary>get_state's nearbyDrops: up to <see cref="StateMax"/> visible drops within <see cref="StateRadius"/>
    /// tiles, most valuable first, each with whether it fits and (for the first <see cref="StateRouteChecks"/>) the
    /// there-and-back route. Null when none.</summary>
    public static List<object>? StateView(Player p)
    {
        var list = Visible(p, StateRadius).OrderByDescending(d => d.Facts.Value).ThenBy(d => d.Facts.Distance).Take(StateMax).ToList();
        if (list.Count == 0) return null;
        var view = new List<object>();
        int checks = 0;
        foreach (var (i, d) in list)
        {
            string route;
            if (InGrabRange(p, Main.item[i]) || Main.item[i].beingGrabbed) route = "in reach";
            else if (checks++ < StateRouteChecks)
            {
                route = TryRoute(p, i) is not { } r ? "checking"
                    : r.Safe ? $"safe ~{r.Seconds:0.#} s there and back" : $"none: {r.Why}";
            }
            else route = "unchecked";
            // Dictionary (keys camelCased by the wire options) so "thrown" is left out unless true.
            var e = new Dictionary<string, object?>
            {
                ["Id"] = d.Id, ["Name"] = d.Name, ["Stack"] = d.Stack, ["Value"] = d.Value, ["ValueText"] = DropRules.Coins(d.Value),
                ["X"] = d.X, ["Y"] = d.Y, ["Distance"] = d.Distance,
                ["Fits"] = d.Fit switch { DropFit.Stacks => "stacks", DropFit.FreeSlot => "needs a free slot", DropFit.Pickup => "pickup",
                    DropFit.Blocked => "blocked: Encumbering Stone in inventory stops all item pickups", _ => "no room" },
                ["Route"] = route,
            };
            if (d.Thrown) e["Thrown"] = true;
            view.Add(e);
        }
        return view;
    }

    /// <summary>The "left behind: …" note for a finished task: notable visible drops within <see cref="NoteRadius"/>
    /// tiles not flying in already. Null when none.</summary>
    public static string? LeftBehindNote() => DropRules.LeftBehindNote(LeftBehind());

    /// <summary>A run_plan step's one short drop line (<see cref="DropRules.StepDropLine"/>) instead of the full notes.</summary>
    public static string? StepDropLine(int autoPickupSkips) => DropRules.StepDropLine(LeftBehind(), autoPickupSkips, NoteRadius);

    private static List<DropFacts> LeftBehind()
    {
        var p = Main.LocalPlayer;
        if (p is not { active: true }) return new List<DropFacts>();
        var drops = Visible(p, NoteRadius).Where(d => !Main.item[d.Index].beingGrabbed && !InGrabRange(p, Main.item[d.Index]))
            .Select(d => d.Facts);
        return DropRules.Notable(drops);
    }

    public static bool InGrabRange(Player p, Item it) =>
        GrabMath.InGrabRange((int)p.position.X, (int)p.position.Y, p.width, p.height, p.GetItemGrabRange(it),
            (int)it.position.X, (int)it.position.Y, it.width, it.height);

    /// <summary>Standing spots from which vanilla's grab range covers the item.</summary>
    public static HashSet<TilePoint> GrabStands(Player p, Item it) =>
        GrabMath.Stands((int)it.position.X, (int)it.position.Y, it.width, it.height, p.GetItemGrabRange(it));

    private static readonly DropRouteChecker Checker = new();

    /// <summary>
    /// A walk there and back (to a stand within grab range, then to the start), planned on the fair-vision grid with
    /// the Pathfinder's safety rules (no lava, no drowning, no fatal or damaging falls), without digging or building, at
    /// most <see cref="DropRouteChecker.NodesPerLeg"/> nodes a leg. An item down a drop the body can't climb back out of
    /// has no way back. Null while the check is still running: it never blocks the game (Core's
    /// <see cref="DropRouteChecker"/>: a snapshot copied over a tick or two, searched off the game thread; the result is
    /// cached for 3 s and reused from within 3 tiles). Ask again a tick later.
    /// </summary>
    public static DropRoute? TryRoute(Player p, int i)
    {
        var it = Main.item[i];
        if (InGrabRange(p, it)) return DropRoute.InReach;
        var here = Here(p, out _);
        var (ix, iy) = EntityReader.TileOf(it);
        var key = new DropRouteChecker.Key(i, it.type, new TilePoint(ix, iy));
        if (Checker.TryGet(key, here, Main.GameUpdateCount, out var done)) return done;
        Checker.Request(key, here, GrabStands(p, it), ProfileBuilder.From(p, allowDig: false, allowBuild: false));
        return null;
    }

    /// <summary>Advance the route checks (BridgeSystem.Tick, in a world, whoever drives).</summary>
    internal static void Tick()
    {
        if (Main.gameMenu || Main.LocalPlayer is not { active: true } p || Checker.Pending == 0) return;
        using var _ = Perf.Measure("drops.route_tick");
        Checker.Tick(new GameTileGrid(p), Main.GameUpdateCount);
    }

    internal static void Reset() => Checker.Clear();

    private static TilePoint Here(Player p, out GameTileGrid grid)
    {
        grid = new GameTileGrid(p);
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        return NavMath.StandingTile(k, grid);
    }

    /// <summary>The standing tile the planner uses (feet-left), on the fair-vision grid.</summary>
    public static TilePoint Here(Player p) => Here(p, out _);
}

/// <summary>Ticks the drop route checks and forgets them with the world.</summary>
public sealed class DropsSystem : Terraria.ModLoader.ModSystem
{
    public override void OnModLoad() => LlmPlayer.Bridge.BridgeSystem.Tick += Drops.Tick;

    public override void OnWorldUnload() => Drops.Reset();
}
