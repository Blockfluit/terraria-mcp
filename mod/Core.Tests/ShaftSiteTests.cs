using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class ShaftSiteTests
{
    private const int Power = 35, SafeFall = 20, Chunk = DigPlanner.ShaftChunk, Look = ShaftSite.LookRows;

    // 3 air rows (0..2), then solid rows 3..; the player stands on row 3 (feet row 2).
    private static ArrayTileGrid Ground(int width = 40, int depth = 20)
    {
        var rows = new List<string> { new('.', width), new('.', width), new('.', width) };
        for (int i = 0; i < depth; i++) rows.Add(new string('#', width));
        return ArrayTileGrid.Parse(rows.ToArray()).Grid;
    }

    private static void Fill(ArrayTileGrid g, int x1, int y1, int x2, int y2, TileKind k)
    {
        for (int x = x1; x <= x2; x++)
            for (int y = y1; y <= y2; y++)
                g.Set(x, y, new TileInfo(k));
    }

    private static ShaftChoice Choose(ArrayTileGrid g, TilePoint here, Func<TilePoint, bool>? blocked = null) =>
        ShaftSite.Choose(g, here, Chunk, Look, Power, SafeFall, false, blocked);

    [Fact]
    public void DryGround_DigsUnderTheBody()
    {
        var c = Choose(Ground(), new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        Assert.Equal(new TilePoint(13, 2), c.Plan.Stand);
        Assert.False(c.Walk);
        Assert.Null(c.Why);
    }

    [Fact]
    public void WaterPocketUnderThePlayer_PicksTheClosestDryColumn_KeepingAWall()
    {
        var g = Ground();
        Fill(g, 12, 5, 17, 7, TileKind.Water); // 6 wide, two rows under the surface
        var c = Choose(g, new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        // Body columns 9,10, wall column 11 left standing, water from 12: offset -4 beats +6 (19).
        Assert.Equal(new TilePoint(9, 2), c.Plan.Stand);
        Assert.True(c.Walk);
        Assert.All(c.Plan.Tiles, t => Assert.InRange(t.X, 9, 10));
        Assert.Contains(c.Rejected, r => r.Stand == new TilePoint(10, 2) && r.Liquid); // no wall: rejected
    }

    [Fact]
    public void LiquidDeeperThanOneChunk_IsStillAvoided()
    {
        var g = Ground();
        Fill(g, 13, 10, 14, 11, TileKind.Water); // row 10: below the first 4-row chunk, inside the look
        var first = DigPlanner.ShaftDown(g, new TilePoint(13, 2), Chunk, Power, SafeFall, false);
        Assert.Null(first.Stop); // the old planner would have dug toward it
        var c = Choose(g, new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        Assert.NotEqual(13, c.Plan.Stand.X);
        Assert.True(c.Plan.Stand.X <= 10 || c.Plan.Stand.X >= 16);
    }

    [Fact]
    public void ANearbyStepFlatAndClose_NeedsNoWalk()
    {
        var g = Ground();
        Fill(g, 14, 5, 15, 6, TileKind.Water); // only under the right body column and its neighbour
        var c = Choose(g, new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        Assert.Equal(new TilePoint(11, 2), c.Plan.Stand); // body 11,12; wall 13; water 14
        Assert.False(c.Walk);
    }

    [Fact]
    public void Lava_IsNeverDugNextTo()
    {
        var g = Ground();
        Fill(g, 10, 6, 16, 7, TileKind.Lava);
        var c = Choose(g, new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        Assert.True(c.Plan.Stand.X <= 7 || c.Plan.Stand.X >= 18);
    }

    [Fact]
    public void BlockedStands_AreSkipped()
    {
        var g = Ground();
        Fill(g, 12, 5, 17, 7, TileKind.Water);
        var c = Choose(g, new TilePoint(13, 2), blocked: s => s.X >= 8 && s.X <= 10);
        Assert.Equal(new TilePoint(7, 2), c.Plan.Stand); // 9 failed before (and 8, 10 overlap it)
        Assert.Contains(c.Rejected, r => r.Why == "a shaft there failed before");
    }

    [Fact]
    public void OwnColumnBlocked_ButDry_PicksANeighbour()
    {
        var c = Choose(Ground(), new TilePoint(13, 2), blocked: s => s.X == 13);
        Assert.True(c.Plan.HasWork);
        Assert.Equal(new TilePoint(12, 2), c.Plan.Stand);
    }

    [Fact]
    public void LiquidUnderAllReachableGround_FailsWithAClearReason()
    {
        // A sky island: ground x 0..29 only, a pond under all of it (walls at 0 and 29), air beyond.
        var rows = new List<string> { new('.', 40), new('.', 40), new('.', 40) };
        for (int i = 0; i < 12; i++) rows.Add("#####" + new string('#', 30) + ".....");
        var g = ArrayTileGrid.Parse(rows.ToArray()).Grid;
        for (int x = 0; x < 5; x++) for (int y = 3; y < 15; y++) g.Set(x, y, TileInfo.Air);
        Fill(g, 6, 5, 33, 8, TileKind.Water); // walls x=5 and x=34
        var c = Choose(g, new TilePoint(19, 2));
        Assert.False(c.Plan.HasWork);
        Assert.Equal(DigStopKind.Liquid, c.Plan.Stop!.Kind);
        Assert.NotNull(c.Why);
        Assert.StartsWith($"no shaft column within {ShaftSite.FarReach} tiles works (here (19,2): liquid below at", c.Why); // every near column wet: the far ones were tried too
        Assert.Contains("can't walk there", c.Why); // the nearest liquid-free column is past the island's edge
    }

    [Fact]
    public void DryColumnsBehindAWall_AreNamedAsTheNearestLiquidFreeRejection()
    {
        var g = Ground();
        Fill(g, 5, 5, 34, 8, TileKind.Water);
        Fill(g, 3, 0, 4, 2, TileKind.Solid); // too tall to step over on the left (top of the world above)
        Fill(g, 36, 0, 36, 2, TileKind.Solid);
        var c = Choose(g, new TilePoint(19, 2));
        Assert.False(c.Plan.HasWork);
        Assert.Contains("nearest liquid-free column (4,2): can't walk there", c.Why);
    }

    [Fact]
    public void EveryColumnWet_SaysSo()
    {
        var g = Ground(width: 2 * ShaftSite.FarReach + 20);
        Fill(g, 0, 5, 2 * ShaftSite.FarReach + 19, 8, TileKind.Water);
        var c = Choose(g, new TilePoint(ShaftSite.FarReach + 9, 2));
        Assert.False(c.Plan.HasWork);
        Assert.Contains("every other reachable column has liquid", c.Why);
    }

    [Fact]
    public void UnseenTileTouchingKnownWater_CountsAsWater()
    {
        var g = Ground();
        Fill(g, 4, 10, 12, 11, TileKind.Water);
        Fill(g, 13, 10, 20, 11, TileKind.Unknown); // the pond's far part, not in view yet
        var c = Choose(g, new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        // 13: the look stops at unseen (13,10), next to the water at (12,10): rejected. 12: water. 14: unseen (14,10)
        // with only unseen tiles and rock around it: taken (it gets lit and planned again on the way down).
        Assert.Equal(new TilePoint(14, 2), c.Plan.Stand);
        var own = Assert.Single(c.Rejected, r => r.Stand == new TilePoint(13, 2));
        Assert.True(own.Liquid);
        Assert.Equal("unseen tile (13,10) next to liquid at (12,10)", own.Why);
    }

    [Fact]
    public void DarkUnderTheBody_ReturnsTheDarkStopToLightIt()
    {
        var g = Ground();
        Fill(g, 13, 3, 14, 3, TileKind.Unknown);
        var c = Choose(g, new TilePoint(13, 2));
        Assert.False(c.Plan.HasWork);
        Assert.Equal(DigStopKind.Dark, c.Plan.Stop!.Kind);
        Assert.Null(c.Why);
    }

    [Fact]
    public void WalkChain_StepsUpAndDownSmallLedges_StopsAtAWall()
    {
        var g = ArrayTileGrid.Parse(
            "......#.....",
            "......#.....",
            "......#.....",
            "......#.....",
            "..##..#.....",
            "############").Grid;
        var chain = ShaftSite.WalkChain(g, new TilePoint(0, 4), 1, 20);
        Assert.Equal(new[] { new TilePoint(1, 3), new TilePoint(2, 3), new TilePoint(3, 3), new TilePoint(4, 4) }, chain);
    }

    [Fact]
    public void WetStand_FindsWaterBesideTheBody()
    {
        var g = Ground();
        g.Set(15, 2, new TileInfo(TileKind.Water));
        Assert.Equal(new TilePoint(15, 2), ShaftSite.WetStand(g, new TilePoint(13, 2)));
        Assert.Null(ShaftSite.WetStand(g, new TilePoint(10, 2)));
    }

    [Fact]
    public void Memory_RemembersFailedShaftsForAFewMinutes()
    {
        var m = new ExploreMemory();
        m.ShaftFailed(new TilePoint(100, 50), 0);
        Assert.True(m.ShaftBlocked(new TilePoint(101, 52), 10));
        Assert.False(m.ShaftBlocked(new TilePoint(102, 50), 10));
        Assert.False(m.ShaftBlocked(new TilePoint(100, 54), 10));
        Assert.False(m.ShaftBlocked(new TilePoint(100, 50), ExploreMemory.ShaftTtlTicks + 1));
        m.ShaftFailed(new TilePoint(100, 50), ExploreMemory.ShaftTtlTicks + 2);
        m.UseWorld("other");
        Assert.False(m.ShaftBlocked(new TilePoint(100, 50), ExploreMemory.ShaftTtlTicks + 3));
    }

    // Deep in rock: the player stands in a 2-wide shaft (rows 0..2 open only over columns 13,14), nothing walkable.
    private static ArrayTileGrid InShaft(int width = 40, int depth = 30)
    {
        var rows = new List<string>();
        for (int i = 0; i < 3; i++) rows.Add(new string('#', 13) + ".." + new string('#', width - 15));
        for (int i = 0; i < depth; i++) rows.Add(new string('#', width));
        return ArrayTileGrid.Parse(rows.ToArray()).Grid;
    }

    [Fact]
    public void LavaPocketBesideAShaftInRock_SidestepsAwayFromIt()
    {
        var g = InShaft();
        Fill(g, 15, 8, 17, 10, TileKind.Lava); // beside the right body column, 6 rows down
        var c = Choose(g, new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        Assert.Equal(new TilePoint(11, 2), c.SidestepTo); // body 11,12; wall 13,14 keeps 2 from the lava at 15
        Assert.All(c.Plan.Tiles, t => { Assert.InRange(t.X, 11, 12); Assert.InRange(t.Y, 0, 2); });
    }

    [Fact]
    public void LavaUnderAShaftInRock_SidestepsFarEnough()
    {
        var g = InShaft();
        Fill(g, 9, 9, 14, 11, TileKind.Lava); // under the shaft and 4 columns to its left
        var c = Choose(g, new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        Assert.Equal(new TilePoint(16, 2), c.SidestepTo); // 13+3: shaft 16,17, its left neighbour 15 is dry
        Assert.All(c.Plan.Tiles, t => Assert.InRange(t.X, 15, 17));
    }

    [Fact]
    public void Sidestep_NeverTunnelsNextToLava()
    {
        var g = InShaft();
        Fill(g, 9, 0, 10, 12, TileKind.Lava);  // left: a lava column right beside the tunnel's way
        Fill(g, 15, 0, 16, 12, TileKind.Lava); // right as well
        var c = Choose(g, new TilePoint(13, 2));
        Assert.Null(c.SidestepTo);
        Assert.False(c.Plan.HasWork);
    }

    [Fact]
    public void OpenGround_NeverSidesteps()
    {
        var g = Ground();
        Fill(g, 12, 5, 17, 7, TileKind.Water);
        var c = Choose(g, new TilePoint(13, 2));
        Assert.Null(c.SidestepTo); // a walkable dry column is there
    }

    [Fact]
    public void SidestepIntoTheDark_DigsTheKnownPartAwayFromTheLiquid()
    {
        var g = InShaft();
        Fill(g, 9, 9, 15, 11, TileKind.Lava); // under the shaft, wide
        for (int x = 18; x < 40; x++) for (int y = 0; y < 33; y++) g.Set(x, y, new TileInfo(TileKind.Unknown)); // right: unseen
        for (int x = 0; x < 6; x++) for (int y = 0; y < 33; y++) g.Set(x, y, new TileInfo(TileKind.Unknown));   // left: unseen
        var c = Choose(g, new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        Assert.NotNull(c.SidestepTo);
        Assert.Equal(new TilePoint(15, 2), c.SidestepTo); // right (away from the lava), as far as the tunnel sees: column 17 is unseen ahead
        Assert.All(c.Plan.Tiles, t => Assert.InRange(t.X, 15, 16));
    }
}
