using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class DropRulesTests
{
    private static DropFacts Drop(string name, long value = 0, double dist = 8, DropFit fit = DropFit.FreeSlot,
        bool coin = false, bool potion = false, bool thrown = false, int stack = 1) =>
        new(1000, name, stack, value, 0, 10, 10, dist, fit, coin, potion, thrown);

    private static readonly AutoPickupSettings On = new(Enabled: true, Always: new[] { "coins", "hearts", "Lens" });

    // ---- what the standing order covers ---------------------------------------------------------------------

    [Fact]
    public void DefaultIsOff_AndFetchesNothing()
    {
        var s = new AutoPickupSettings();
        Assert.False(s.Active);
        Assert.False(DropRules.Wanted(s, Drop("Gold Coin", 10000, coin: true)));
        Assert.Equal("off", DropRules.MayDetour(s, Ctx()));
        Assert.False(new AutoPickupSettings(Enabled: true).Active); // on, but nothing listed
    }

    [Theory]
    [InlineData("Gold Coin", true, false, DropFit.Stacks, true)]
    [InlineData("Heart", false, false, DropFit.Pickup, true)]
    [InlineData("Lens", false, false, DropFit.FreeSlot, true)]
    [InlineData("Black Lens", false, false, DropFit.FreeSlot, true)] // names match any part, as find's name filter
    [InlineData("Gel", false, false, DropFit.FreeSlot, false)]
    [InlineData("Dirt Block", false, false, DropFit.Stacks, false)]
    public void Wanted_ListedNamesAndCategoriesOnly(string name, bool coin, bool potion, DropFit fit, bool expected) =>
        Assert.Equal(expected, DropRules.Wanted(On, Drop(name, coin: coin, potion: potion, fit: fit)));

    [Fact]
    public void Categories()
    {
        var s = new AutoPickupSettings(Enabled: true, Always: new[] { "ores", "bars", "gems", "potions", "stars" });
        Assert.True(DropRules.Wanted(s, Drop("Iron Ore")));
        Assert.True(DropRules.Wanted(s, Drop("Hellstone")));
        Assert.True(DropRules.Wanted(s, Drop("Gold Bar")));
        Assert.True(DropRules.Wanted(s, Drop("Ruby")));
        Assert.True(DropRules.Wanted(s, Drop("Lesser Healing Potion", potion: true)));
        Assert.True(DropRules.Wanted(s, Drop("Star", fit: DropFit.Pickup)));
        Assert.False(DropRules.Wanted(s, Drop("Fallen Star"))); // an item, not the mana pickup: name it to fetch it
        Assert.False(DropRules.Wanted(s, Drop("Stone Block")));
    }

    [Fact]
    public void Never_And_Thrown_Win()
    {
        var s = On with { Never = new[] { "Copper Coin" } };
        Assert.False(DropRules.Wanted(s, Drop("Copper Coin", 5, coin: true)));
        Assert.True(DropRules.Wanted(s, Drop("Silver Coin", 100, coin: true)));
        Assert.False(DropRules.Wanted(On, Drop("Lens", thrown: true)));
    }

    [Fact]
    public void MinValue_FetchesAnythingWorthIt()
    {
        var s = new AutoPickupSettings(Enabled: true, MinValue: 500);
        Assert.True(s.Active);
        Assert.True(DropRules.Wanted(s, Drop("Band of Regeneration", 10000)));
        Assert.False(DropRules.Wanted(s, Drop("Gel", 1)));
    }

    [Fact]
    public void Candidates_InRadius_Fitting_NearestFirst()
    {
        var drops = new[]
        {
            Drop("Lens", dist: 9), Drop("Gold Coin", 10000, dist: 4, coin: true, fit: DropFit.Stacks),
            Drop("Lens", dist: 13), // beyond the default 12
            Drop("Lens", dist: 2, fit: DropFit.NoRoom),
        };
        var c = DropRules.Candidates(On, drops);
        Assert.Equal(new[] { 4.0, 9.0 }, c.Select(d => d.Distance));
    }

    // ---- when a detour may start ------------------------------------------------------------------------------

    private static DetourContext Ctx(string? task = "move_to", bool busy = false, bool boss = false, bool reflex = false,
        bool hostile = false, int hurt = int.MaxValue, double life = 1, bool standing = true, double used = 0) =>
        new(task, busy, boss, reflex, hostile, hurt, life, standing, used);

    [Fact]
    public void MayDetour_Gates()
    {
        Assert.Null(DropRules.MayDetour(On, Ctx()));
        Assert.Null(DropRules.MayDetour(On, Ctx("mine_vein")));
        Assert.Equal("task", DropRules.MayDetour(On, Ctx(null)));            // idle: the LLM expects the player to stay
        Assert.Equal("task", DropRules.MayDetour(On, Ctx("build_platforms")));
        Assert.Equal("task", DropRules.MayDetour(On, Ctx("attack")));
        Assert.Equal("busy", DropRules.MayDetour(On, Ctx(busy: true)));
        Assert.Equal("boss", DropRules.MayDetour(On, Ctx(boss: true)));
        Assert.Equal("reflex", DropRules.MayDetour(On, Ctx(reflex: true)));
        Assert.Equal("hostile", DropRules.MayDetour(On, Ctx(hostile: true)));
        Assert.Equal("hurt", DropRules.MayDetour(On, Ctx(hurt: 60)));
        Assert.Null(DropRules.MayDetour(On, Ctx(hurt: DropRules.HurtQuietTicks)));
        Assert.Equal("life", DropRules.MayDetour(On, Ctx(life: 0.4)));
        Assert.Equal("moving", DropRules.MayDetour(On, Ctx(standing: false)));
        Assert.Equal("budget", DropRules.MayDetour(On, Ctx(used: 20)));
        Assert.Null(DropRules.MayDetour(On, Ctx(used: 19)));
    }

    [Fact]
    public void RouteVerdict_SafeAndWithinBudget()
    {
        Assert.Null(DropRules.RouteVerdict(On, new DropRoute(true, 4.9, null)));
        Assert.Contains("max_detour_s 5", DropRules.RouteVerdict(On, new DropRoute(true, 5.5, null)));
        Assert.Equal("no way back: x", DropRules.RouteVerdict(On, new DropRoute(false, 0, "no way back: x")));
    }

    // ---- notes ------------------------------------------------------------------------------------------------

    [Fact]
    public void LeftBehind_ValuableFittingNotThrown_MostValuableFirst()
    {
        var drops = new[]
        {
            Drop("Dirt Block", 0, stack: 5), Drop("Lens", 60, stack: 2), Drop("Gold Coin", 10000, coin: true, fit: DropFit.Stacks),
            Drop("Life Crystal", 15000, fit: DropFit.NoRoom), Drop("Shackle", 300, thrown: true), Drop("Heart", 0, fit: DropFit.Pickup),
        };
        var n = DropRules.Notable(drops);
        Assert.Equal(new[] { "Gold Coin", "Lens" }, n.Select(d => d.Name));
        var note = DropRules.LeftBehindNote(n)!;
        Assert.StartsWith("left behind: Gold Coin (1 g) at (10,10) 8 tiles, Lens x2 (60 c)", note);
        Assert.Null(DropRules.LeftBehindNote(new List<DropFacts>()));
    }

    [Fact]
    public void StepDropLine_CountsAndTheTopTwo_OneShortLine()
    {
        var n = DropRules.Notable(new[]
        {
            Drop("Lens", 60, stack: 2), Drop("Gold Coin", 30000, coin: true, stack: 3), Drop("Silver Coin", 4000, coin: true, stack: 40),
        });
        Assert.Equal("drops left: 3 within 12 tiles, top Gold Coin x3 (3 g) at (10,10), Silver Coin x40 (40 s) at (10,10); 2 auto-pickup skips",
            DropRules.StepDropLine(n, 2));
        Assert.Equal("1 auto-pickup skip", DropRules.StepDropLine(new List<DropFacts>(), 1));
        Assert.Null(DropRules.StepDropLine(new List<DropFacts>(), 0));
    }

    [Theory]
    [InlineData(0, "0 c")]
    [InlineData(35, "35 c")]
    [InlineData(250, "2 s 50 c")]
    [InlineData(1_020_000, "1 p 2 g")]
    public void Coins(long copper, string text) => Assert.Equal(text, DropRules.Coins(copper));

    [Fact]
    public void Cheapest_JunkFirst_NeverFavorited()
    {
        var slots = new List<InvSlot>
        {
            new(0, "Copper Pickaxe", 1, Value: 20), new(12, "Dirt Block", 250, Placeable: true),
            new(13, "Gel", 30, Value: 30), new(14, "Stone Block", 999, Favorited: true, Placeable: true),
            new(15, "Gold Ore", 30, Valuable: true, Value: 3600),
        };
        var c = FullInventory.Cheapest(slots, 3);
        Assert.Equal(new[] { "Dirt Block 250 (0 c, slot 12)", "Copper Pickaxe 1 (20 c, slot 0)", "Gel 30 (30 c, slot 13)" }, c);
    }

    // ---- route there and back (Pathfinder safety) ---------------------------------------------------------------

    private static IReadOnlySet<TilePoint> Stands(TilePoint item) =>
        GrabMath.Stands(item.X * 16, item.Y * 16, 16, 16, 42);

    [Fact]
    public void Route_FlatFloor_SafeAndShort()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "....................",
            "....................",
            "S.........G.........",
            "####################");
        var r = DropRoutes.Check(g, m['S'], m['G'], Stands(m['G']), new());
        Assert.True(r.Safe, r.Why);
        Assert.InRange(r.Seconds, 0.5, 3);
    }

    [Fact]
    public void Route_ItemInLavaPool_TooWideToReachFromTheRim_Unsafe()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "....................",
            "....................",
            "S...................",
            "#####LLLLLLLLLL#####",
            "#####LLLLGLLLLL#####",
            "####################");
        var r = DropRoutes.Check(g, m['S'], m['G'], Stands(m['G']), new());
        Assert.False(r.Safe);
        Assert.StartsWith("no route", r.Why);
    }

    [Fact]
    public void Route_BeyondLava_NoJumpOverIt_Unsafe()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "......................",
            "......................",
            "S..................G..",
            "#####LLLLLLLLL########",
            "######################");
        var r = DropRoutes.Check(g, m['S'], m['G'], Stands(m['G']), new());
        Assert.False(r.Safe);
    }

    [Fact]
    public void Route_DownAPitWithNoWayBack_Unsafe()
    {
        var b = new GridBuilder(20, 16).Fill(0, 3, 19, 15, '#').Fill(9, 3, 11, 13, '.');
        b.Put(0, 2, 'S').Put(10, 13, 'G');
        var (g, m) = b.Parse();
        var r = DropRoutes.Check(g, m['S'], m['G'], Stands(m['G']), new());
        Assert.False(r.Safe);
        Assert.StartsWith("no way back", r.Why);
    }

    [Fact]
    public void Route_ShallowDip_ThereAndBack_Safe()
    {
        var b = new GridBuilder(20, 8).Fill(0, 3, 19, 7, '#').Fill(9, 3, 11, 4, '.');
        b.Put(0, 2, 'S').Put(10, 4, 'G');
        var (g, m) = b.Parse();
        var r = DropRoutes.Check(g, m['S'], m['G'], Stands(m['G']), new());
        Assert.True(r.Safe, r.Why);
    }

    [Fact]
    public void Eta_GrowsWithDistance()
    {
        var steps = Enumerable.Range(1, 10).Select(i => new PathStep(new TilePoint(i, 0), MoveKind.Walk)).ToList();
        Assert.Equal(1.1, DetourMath.Seconds(new TilePoint(0, 0), steps));
        Assert.Equal(0, DetourMath.Seconds(new TilePoint(0, 0), Array.Empty<PathStep>()));
    }

    [Fact]
    public void BlockedByTheEncumberingStone_DoesNotFit_AndIsNotNotable()
    {
        var d = Drop("Life Crystal", 15000, fit: DropFit.Blocked);
        Assert.False(d.Fits);
        Assert.Empty(DropRules.Notable(new[] { d }));
    }

    [Theory]
    [InlineData(true, "unreachable: searched 16 nodes", 4500L, 0, 100, true)] // ore sealed in a pocket
    [InlineData(false, "unreachable: searched 16 nodes", 4500L, 0, 100, false)] // still falling
    [InlineData(true, "unreachable: searched 16 nodes", 0L, 0, 100, false)] // a dug block: not worth digging for
    [InlineData(true, "unreachable: searched 16 nodes", 0L, 1, 100, true)] // rare, no value
    [InlineData(true, "unreachable: searched 16 nodes", 4500L, 0, 0, false)] // no pickaxe
    [InlineData(true, "goal_not_standable", 4500L, 0, 100, false)] // in water etc.: digging won't help
    [InlineData(true, null, 4500L, 0, 100, false)]
    public void DigFetch_OnlyForValuableDropsSealedIn(bool resting, string? failure, long value, int rare, int pick, bool expected) =>
        Assert.Equal(expected, DropRules.DigFetch(resting, failure, value, rare, pick));
}
