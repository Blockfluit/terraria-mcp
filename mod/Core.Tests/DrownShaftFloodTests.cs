using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in play (instance 0, Underground Jungle): under a platform-floored room over a shallow water layer, explore down
/// 500 failed 5 times beside a flooded cavern ("no shaft column within 20 tiles works ... can't walk there"), its legs
/// ending at the bottom of the cavern's pool ((6006,1200), under water); then move_to from there drowned at (6008,1199)
/// ("Bot is sleeping with the fish.") on the pool's ledge, where the grid showed the head row dry. Fixture
/// (Fixtures/RealTerrain/drown_shaft_flood.txt): the fair-vision tiles after the death.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class DrownShaftFloodTests(ITestOutputHelper output)
{
    private const int OX = 5960, OY = 1130;
    private static TilePoint P(int x, int y) => new(x - OX, y - OY);
    private static string W(TilePoint p) => $"({p.X + OX},{p.Y + OY})";
    private static ArrayTileGrid Grid() => RealTerrainFuzzTests.Grid("drown_shaft_flood");

    [Theory]
    [InlineData(5998, 1196)] // the cave floor over the pool, where the first failure stood
    [InlineData(6000, 1142)] // the room's floor
    [InlineData(5999, 1188)] // the shaft's bottom into the cave
    public void ExploreDown_LegTargets_AreNeverInTheWater(int x, int y)
    {
        var g = Grid();
        var t = ExploreTargets.Ahead(g, P(x, y), 1, horizontal: false, reach: 40, lateral: 15, new MovementProfile(), Array.Empty<TilePoint>());
        output.WriteLine(t is { } tt ? W(tt) : "none");
        if (t is { } p) Assert.False(ExploreTargets.Wet(g, p));
        // The pool's bottom (where the real legs ended) is standable: the dryness rule is what keeps it out.
        Assert.True(Pathfinder.CanStand(g, P(6006, 1200)) || Pathfinder.CanStand(g, P(6006, 1201)));
    }

    [Fact]
    public void CaveFloorOverThePool_TunnelsSidewaysThroughDryRock()
    {
        var g = Grid();
        var here = P(5998, 1196);
        var c = ShaftSite.Choose(g, here, DigPlanner.ShaftChunk, ShaftSite.LookRows, 100, 20, false);
        output.WriteLine($"work={c.Plan.HasWork} side={(c.SidestepTo is { } s ? W(s) : "-")} why={c.Why}");
        Assert.True(c.Plan.HasWork);
        // Left: the cave's rock wall (the pool's far end is nearer that way); the old rule tunnelled toward the open cave.
        Assert.True(c.SidestepTo is { } to && to.X < here.X, "a tunnel to the left");
        Assert.All(c.Plan.Tiles, t => Assert.Equal(TileKind.Solid, g.Get(t).Kind));
        Assert.All(c.Plan.Tiles, t => Assert.InRange(t.Y, here.Y - 2, here.Y)); // at the body's height, never deeper
        Assert.Null(ShaftSite.WetStand(g, c.SidestepTo!.Value));
    }

    [Fact]
    public void WetExtent_TheSideWhereTheLiquidEndsSooner()
    {
        var g = Grid();
        var here = P(5998, 1196);
        int left = ShaftSite.WetExtent(g, here, -1, ShaftSite.LookRows), right = ShaftSite.WetExtent(g, here, 1, ShaftSite.LookRows);
        output.WriteLine($"left {left} right {right}");
        Assert.True(left < right);
    }

    [Fact]
    public void WidePondUnderWalkableGround_WalksFurtherThanTheUsualReach()
    {
        // Ground 0..79, a pond under x 0..54 (more than Reach columns from the player at 30), dry rock beyond.
        var rows = new List<string> { new('.', 80), new('.', 80), new('.', 80) };
        for (int i = 0; i < 20; i++) rows.Add(new string('#', 80));
        var g = ArrayTileGrid.Parse(rows.ToArray()).Grid;
        for (int x = 0; x <= 54; x++) for (int y = 5; y <= 9; y++) g.Set(x, y, new TileInfo(TileKind.Water));
        var c = ShaftSite.Choose(g, new TilePoint(30, 2), DigPlanner.ShaftChunk, ShaftSite.LookRows, 100, 20, false);
        Assert.True(c.Plan.HasWork);
        Assert.True(c.Walk);
        Assert.InRange(c.Plan.Stand.X - 30, ShaftSite.Reach + 1, ShaftSite.FarReach);
        Assert.True(c.Plan.Stand.X >= 56); // a 1-tile wall to the pond's edge at 54
    }

    // ---- the drowning on the ledge: vanilla drowns with any water in the head's row ------------------------------

    [Fact]
    public void LedgeWhereThePlayerDrowned_GridShowsTheHeadDry_ReflexStillLooksForAir()
    {
        var g = Grid();
        var body = P(6008, 1199);
        // What the planner saw: the head row dry (a cell under half full reads as air) though the game drowned the player.
        Assert.False(SurfaceDirection.HeadInLiquid(g, body));
        var naive = SurfaceDirection.Choose(g, body);
        Assert.Equal(body, naive.Air); // the old answer: "already breathing here", so the reflex did nothing
        var c = SurfaceDirection.Choose(g, body, startIsAir: false);
        Assert.True(c.Found);
        Assert.NotEqual(body, c.Air);
        Assert.DoesNotContain(body, AirEscape.Stands(g, body)); // the walk out never goes "to" where it already is
        Assert.NotEmpty(AirEscape.Stands(g, body));
    }

    [Fact]
    public void AirOnlyAtTheTopOfAWaterJump_IsNoStand_WalkOut()
    {
        // A 4-wide shaft, 8 rows of water at its bottom, smooth walls above: a jump off the bottom gets the head out,
        // but there is nothing to stand on up there.
        var (g, m) = new GridBuilder(20, 30).Fill(0, 0, 19, 29, 'X').Fill(8, 1, 11, 25, '.').Fill(8, 18, 11, 25, '~')
            .Put(9, 25, 'S').Parse();
        var c = SurfaceDirection.Choose(g, m['S']);
        Assert.True(c.Found);
        Assert.False(c.Standing);
        Assert.True(AirEscape.Wanted(c.Found, 200, 200, c.Standing));
        Assert.False(AirEscape.Wanted(true, 200, 200, standing: true));
    }

    // ---- the arbiter: start wet, hand back only standing in air -------------------------------------------------

    private static ReflexInputs Wet(int breath, bool head = true, bool standing = true, bool startWet = false) =>
        new(TaskPhase.Defendable, false, false, 300, 300, 0.5f, false, false, HeadInLiquid: head, Breath: breath,
            BreathMax: 200, StartWet: startWet, Standing: standing);

    [Fact]
    public void TaskStartingWithTheHeadUnder_SurfacesAtOnce_EvenWithFullBreath()
    {
        var a = new ReflexArbiter();
        Assert.False(a.Tick(Wet(200)).Surface); // a task already running under water with breath: its business
        var d = a.Tick(Wet(200, startWet: true));
        Assert.True(d.Surface && d.SurfaceStarted);
        Assert.True(a.Tick(Wet(199)).Surface); // still under: keeps going though the breath is high
    }

    [Fact]
    public void Surfacing_HandsBackOnlyStandingWithTheHeadOut()
    {
        var a = new ReflexArbiter();
        a.Tick(Wet(80));
        Assert.True(a.Surfacing);
        Assert.True(a.Tick(Wet(190, head: false, standing: false)).Surface); // the top of a water jump: sinks back
        Assert.True(a.Tick(Wet(195, head: true, standing: true)).Surface);  // back on the bottom, head under
        var end = a.Tick(Wet(196, head: false, standing: true));
        Assert.True(end.SurfaceEnded);
    }

    [Fact]
    public void Surfacing_NowhereToStand_HandsBackAfterMaxHold()
    {
        var a = new ReflexArbiter();
        a.Tick(Wet(200, startWet: true));
        int n = 0;
        while (a.Tick(Wet(200, head: false, standing: false)).Surface && n < 10 * ReflexArbiter.MaxHoldTicks) n++;
        // Steady full breath with nowhere to stand: handed back after the steady windows (before MaxHoldTicks).
        Assert.InRange(n, ReflexArbiter.SteadyWindows * ReflexArbiter.SteadyWindowTicks - 2, ReflexArbiter.MaxHoldTicks + 2);
    }

    [Fact]
    public void Replay_ShaftChoice()
    {
        var g = Grid();
        foreach (var here in new[] { P(5998, 1196), P(6006, 1200) })
        {
            var c = ShaftSite.Choose(g, here, DigPlanner.ShaftChunk, ShaftSite.LookRows, 100, 20, false);
            output.WriteLine($"{W(here)}: work={c.Plan.HasWork} walk={c.Walk} stand={W(c.Plan.Stand)} side={(c.SidestepTo is { } s ? W(s) : "-")} why={c.Why}");
            foreach (var r in c.Rejected) output.WriteLine($"   {W(r.Stand)} {r.Why}");
        }
    }
}
