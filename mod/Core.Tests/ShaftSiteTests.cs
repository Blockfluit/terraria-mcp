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

    // ---- walling water off with blocks (SealSpec) -----------------------------------------------------------------

    private static readonly SealSpec Blocks60 = new(60, ReachSpec.Vanilla(0));

    private static ShaftChoice ChooseSealing(ArrayTileGrid g, TilePoint here, SealSpec? seal = null,
        Func<TilePoint, bool>? blocked = null, Func<TilePoint, bool>? soft = null) =>
        ShaftSite.Choose(g, here, Chunk, Look, Power, SafeFall, false, blocked, seal: seal ?? Blocks60, softBlocked: soft);

    // 2x2 water pockets every 4 columns (x = 4k, 4k+1) in two layers: no 4 dry columns in a row anywhere.
    private static ArrayTileGrid PocketField(int width = 40)
    {
        var g = Ground(width, depth: 24);
        foreach (int y in new[] { 5, 11 })
            for (int x = 0; x + 1 < width; x += 4) Fill(g, x, y, x + 1, y + 1, TileKind.Water);
        return g;
    }

    [Fact]
    public void PocketsBesideEveryColumn_WithoutBlocks_Fails()
    {
        var c = ChooseSealing(PocketField(), new TilePoint(13, 2), new SealSpec(0, ReachSpec.Vanilla(0)));
        Assert.False(c.Plan.HasWork);
        Assert.Contains("no blocks to wall water off", c.Why);
    }

    [Fact]
    public void PocketsBesideEveryColumn_WallsThemOffAndDigsBetween()
    {
        var c = ChooseSealing(PocketField(), new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        // Body 14,15 between the pockets at 12,13 and 16,17: walls 13 and 16 (4 blocks per layer, 2 layers).
        Assert.Equal(new TilePoint(14, 2), c.Plan.Stand);
        Assert.Equal(8, c.SealCost);
        Assert.All(c.Plan.Tiles, t => Assert.InRange(t.X, 14, 15));
        // Only the walls in reach now (item reach: 3 rows under the feet), never a shaft column.
        Assert.Equal(new[] { new TilePoint(13, 5), new TilePoint(16, 5) }, c.Seal.ToArray());
    }

    [Fact]
    public void AfterTheTopWallsAreIn_DigsDownToTheNextOnes()
    {
        var g = PocketField();
        foreach (var t in new[] { new TilePoint(13, 5), new TilePoint(16, 5) }) g.Set(t.X, t.Y, new TileInfo(TileKind.Solid));
        var c = ChooseSealing(g, new TilePoint(14, 2));
        Assert.True(c.Plan.HasWork);
        Assert.Equal(new TilePoint(14, 2), c.Plan.Stand);
        Assert.False(c.Walk);
        // Row 6 is next: in reach from the feet at row 2 is row 5 at most, so nothing to seal yet; dig rows 3..4 only
        // (row 5's walls are in, row 6's aren't: digging row 5 would open the hole beside them).
        Assert.Empty(c.Seal);
        Assert.All(c.Plan.Tiles, t => Assert.InRange(t.Y, 3, 5));
        Assert.DoesNotContain(c.Plan.Tiles, t => t.Y >= 6);
    }

    [Fact]
    public void ADryColumnAFewStepsAway_BeatsSealing()
    {
        var g = Ground();
        Fill(g, 12, 5, 12, 6, TileKind.Water); // one pocket left of the body
        var c = ChooseSealing(g, new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        Assert.Equal(0, c.SealCost);
        Assert.Empty(c.Seal);
        Assert.Equal(new TilePoint(14, 2), c.Plan.Stand); // one step right: 13 is the wall
    }

    [Fact]
    public void WaterInTheShaftsOwnColumns_IsNeverSealed()
    {
        var g = Ground(width: 30);
        Fill(g, 0, 5, 29, 7, TileKind.Water); // a layer under everything: a block would only hide it
        var c = ChooseSealing(g, new TilePoint(13, 2));
        Assert.False(c.Plan.HasWork);
        Assert.Empty(c.Seal);
        Assert.Contains("a block only hides it", c.Why);
    }

    [Fact]
    public void Lava_IsNeverSealed()
    {
        var g = PocketField();
        for (int y = 0; y < 30; y++) for (int x = 0; x < 40; x++) if (g.Get(x, y).Kind == TileKind.Water) g.Set(x, y, new TileInfo(TileKind.Lava));
        var c = ChooseSealing(g, new TilePoint(13, 2));
        Assert.False(c.Plan.HasWork);
        Assert.Empty(c.Seal);
    }

    [Fact]
    public void SealingCostsMoreThanAllowed_IsNotPlanned()
    {
        // Every column needs 8 blocks (the one at the field's right edge, 4: its right wall is the world's edge).
        var c = ChooseSealing(PocketField(), new TilePoint(13, 2), new SealSpec(60, ReachSpec.Vanilla(0), Budget: 3));
        Assert.False(c.Plan.HasWork);
        // The blocks in hand must cover the walls of the next chunk and the reach under it (rows 5..6 here: 4).
        var few = ChooseSealing(PocketField(), new TilePoint(13, 2), new SealSpec(1, ReachSpec.Vanilla(0)));
        Assert.False(few.Plan.HasWork);
        var enough = ChooseSealing(PocketField(), new TilePoint(13, 2), new SealSpec(4, ReachSpec.Vanilla(0)));
        Assert.Equal(new TilePoint(14, 2), enough.Plan.Stand); // all 8 later: digging mines more
    }

    [Fact]
    public void ARefusedTile_RulesTheColumnOut()
    {
        var refused = new HashSet<TilePoint> { new(13, 5) };
        var c = ChooseSealing(PocketField(), new TilePoint(13, 2), new SealSpec(60, ReachSpec.Vanilla(0), refused));
        Assert.True(c.Plan.HasWork);
        Assert.NotEqual(new TilePoint(14, 2), c.Plan.Stand); // that column needed (13,5)
        Assert.DoesNotContain(new TilePoint(13, 5), c.Seal);
    }

    [Fact]
    public void WaterBesideTheStand_IsWalledOff()
    {
        var g = Ground(width: 20);
        // A dry room 2 wide between two water pockets at the body's height; rock under it.
        for (int x = 0; x < 20; x++) for (int y = 0; y <= 2; y++) g.Set(x, y, new TileInfo(TileKind.Solid));
        Fill(g, 8, 0, 9, 2, TileKind.Air);
        Fill(g, 7, 1, 7, 2, TileKind.Water);
        Fill(g, 10, 2, 10, 2, TileKind.Water);
        var c = ChooseSealing(g, new TilePoint(8, 2));
        Assert.True(c.Plan.HasWork);
        Assert.Equal(new TilePoint(8, 2), c.Plan.Stand);
        Assert.Equal(new[] { new TilePoint(7, 1), new TilePoint(7, 2), new TilePoint(10, 2) }, c.Seal.ToArray());
    }

    [Fact]
    public void WaterInTheBody_IsNeverSealed()
    {
        var g = Ground(width: 20);
        for (int x = 0; x < 20; x++) for (int y = 0; y <= 2; y++) g.Set(x, y, new TileInfo(TileKind.Solid));
        Fill(g, 8, 0, 9, 2, TileKind.Air);
        Fill(g, 9, 2, 9, 2, TileKind.Water);
        var c = ChooseSealing(g, new TilePoint(8, 2));
        Assert.Empty(c.Seal); // (a sidestep tunnel into the dry rock is fine)
        Assert.Equal(0, c.SealCost);
        Assert.NotEqual(new TilePoint(8, 2), c.SidestepTo ?? c.Plan.Stand);
    }

    [Fact]
    public void LiquidFailedColumn_IsRetriedWhenBlocksWallItOff()
    {
        var g = PocketField();
        bool Soft(TilePoint s) => Math.Abs(s.X - 14) <= 1;
        var c = ChooseSealing(g, new TilePoint(13, 2), soft: Soft);
        Assert.True(c.Plan.HasWork);
        Assert.Equal(new TilePoint(14, 2), c.Plan.Stand);
        // The same failure remembered as hard: never again.
        var hard = ChooseSealing(g, new TilePoint(13, 2), blocked: Soft);
        Assert.NotEqual(14, hard.Plan.Stand.X);
    }

    [Fact]
    public void LiquidFailedColumn_IsNotRetriedWhileStillWet()
    {
        var g = Ground();
        Fill(g, 12, 5, 17, 7, TileKind.Water);
        bool Soft(TilePoint s) => s.X is >= 8 and <= 10;
        var c = ChooseSealing(g, new TilePoint(13, 2), new SealSpec(0, ReachSpec.Vanilla(0)), soft: Soft);
        Assert.True(c.Plan.HasWork);
        Assert.Equal(new TilePoint(9, 2), c.Plan.Stand); // column 9 is dry and fully seen: retried
        Assert.Contains(c.Rejected, r => r.Stand.X == 10 && r.Why == "a shaft there failed before");
    }

    [Fact]
    public void ShaftInRock_SealsInsteadOfSidesteppingWhenThatIsAll()
    {
        var g = InShaft();
        Fill(g, 15, 6, 15, 9, TileKind.Water); // a 1-wide seam right beside the shaft
        Fill(g, 4, 0, 11, 12, TileKind.Water);  // left: a big pool
        Fill(g, 17, 0, 24, 12, TileKind.Water); // right: another one
        var c = ChooseSealing(g, new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        Assert.Null(c.SidestepTo);
        Assert.Equal(4, c.SealCost);
        // The seam starts at row 6, out of item reach from the feet at row 2 (row 5 at most): dig rows 3..5 first.
        Assert.Empty(c.Seal);
        Assert.All(c.Plan.Tiles, t => Assert.InRange(t.Y, 3, 5));
        Fill(g, 13, 3, 14, 5, TileKind.Air); // dug
        var below = ChooseSealing(g, new TilePoint(13, 5));
        Assert.Equal(new[] { new TilePoint(15, 6), new TilePoint(15, 7), new TilePoint(15, 8) }, below.Seal.ToArray());
    }

    [Fact]
    public void ProtectedTileUnderAShaftInRock_Sidesteps()
    {
        var g = InShaft();
        g.Set(13, 3, new TileInfo(TileKind.Solid, Protected: true));
        var c = Choose(g, new TilePoint(13, 2));
        Assert.True(c.Plan.HasWork);
        Assert.NotNull(c.SidestepTo);
    }

    [Fact]
    public void Memory_LiquidFailuresAreSoft()
    {
        var m = new ExploreMemory();
        m.ShaftFailed(new TilePoint(100, 50), 0, liquid: true);
        Assert.True(m.ShaftBlocked(new TilePoint(100, 50), 1));
        Assert.False(m.ShaftBlockedHard(new TilePoint(100, 50), 1));
        m.ShaftFailed(new TilePoint(100, 51), 2); // a hard failure at the same spot wins
        Assert.True(m.ShaftBlockedHard(new TilePoint(100, 50), 3));
        m.ShaftFailed(new TilePoint(100, 50), 4, liquid: true);
        Assert.True(m.ShaftBlockedHard(new TilePoint(100, 50), 5));
    }

    [Fact]
    public void SidestepUnderAPocket_WallsTheCeilingOffFirst()
    {
        var g = InShaft();
        Fill(g, 13, 3, 14, 5, TileKind.Air);       // the shaft so far: feet on row 5
        Fill(g, 11, 8, 16, 9, TileKind.Water);     // under the shaft and beside it
        Fill(g, 10, 2, 12, 2, TileKind.Water);     // pockets right over where a tunnel would go
        Fill(g, 15, 2, 17, 2, TileKind.Water);
        var c = ChooseSealing(g, new TilePoint(13, 5));
        Assert.Equal(new TilePoint(9, 5), c.SidestepTo); // body 9,10; its right wall 11 gets walled off later
        Assert.Equal(new[] { new TilePoint(10, 2), new TilePoint(11, 2), new TilePoint(12, 2) }, c.Seal.OrderBy(t => t.X).ToArray());
        Assert.All(c.Plan.Tiles, t => Assert.InRange(t.Y, 3, 5));
        var without = ChooseSealing(g, new TilePoint(13, 5), new SealSpec(0, ReachSpec.Vanilla(0)));
        Assert.Null(without.SidestepTo);
    }

    [Fact]
    public void Memory_SealedBlocksOutliveTheClockButNotTheWorld()
    {
        var m = new ExploreMemory();
        m.UseWorld("a");
        m.ShaftFailed(new TilePoint(1, 1), 100);
        m.Sealed(new TilePoint(5, 6));
        Assert.True(m.IsSealed(new TilePoint(5, 6)));
        m.ShaftBlocked(new TilePoint(1, 1), 10); // the clock went back (a reload): timed entries go
        Assert.False(m.ShaftBlocked(new TilePoint(1, 1), 11));
        Assert.True(m.IsSealed(new TilePoint(5, 6)));
        m.UseWorld("b");
        Assert.False(m.IsSealed(new TilePoint(5, 6)));
    }

    [Fact]
    public void WaterDeepUnderAShaftInRock_NoWayAside_DigsTheSafeRowsFirst()
    {
        var g = InShaft();
        Fill(g, 11, 12, 16, 13, TileKind.Water); // deep under the shaft
        Fill(g, 9, 0, 10, 4, TileKind.Water);    // and right beside every tunnel out of it at this height
        Fill(g, 17, 0, 18, 4, TileKind.Water);
        var c = Choose(g, new TilePoint(13, 2));
        Assert.Null(c.SidestepTo);
        Assert.True(c.Plan.HasWork);
        Assert.Equal(new TilePoint(13, 2), c.Plan.Stand);
        Assert.All(c.Plan.Tiles, t => { Assert.InRange(t.X, 13, 14); Assert.InRange(t.Y, 3, 6); });
        // Down at the last safe rows nothing is dug toward the water.
        Fill(g, 13, 3, 14, 9, TileKind.Air);
        var low = Choose(g, new TilePoint(13, 9));
        Assert.DoesNotContain(low.Plan.Tiles, t => t.X is 13 or 14 && t.Y >= 10);
    }

    // Rock rows 3..10 (the last one the cavern's roof), an open cavern 11..24, lava at its bottom (25), rock under it.
    private static ArrayTileGrid RoofOverLava()
    {
        var g = Ground(40, 30);
        Fill(g, 0, 11, 39, 24, TileKind.Air);
        Fill(g, 0, 25, 39, 26, TileKind.Lava);
        return g;
    }

    [Fact]
    public void UnderworldRoof_LavaAtTheCavernsBottom_DigsStraightDownToTheRoof()
    {
        var g = RoofOverLava();
        var here = new TilePoint(10, 2);
        var c = ShaftSite.Choose(g, here, Chunk, Look, Power, SafeFall, false, lavaRoofFromY: 0);
        Assert.False(c.Walk);
        Assert.Null(c.SidestepTo);
        Assert.True(c.Plan.HasWork);
        Assert.All(c.Plan.Tiles, t => Assert.InRange(t.X, 10, 11));
        // Above the Underworld (default) the lava still rules the column out: another column or a sidestep is tried.
        var high = Choose(g, here);
        Assert.Contains(high.Rejected, r => r.Stand == here && r.Liquid);
    }

    [Fact]
    public void UnderworldRoof_AtTheRoof_TheOwnColumnHasNoWork_RoofOverDropSaysLava()
    {
        var g = RoofOverLava();
        Fill(g, 10, 3, 11, 9, TileKind.Air); // the shaft dug down to the roof row 10
        var at = new TilePoint(10, 9);
        Assert.Equal(DigStopKind.Lava, DigPlanner.RoofOverDrop(g, at, Power, SafeFall, false)!.Kind);
    }
}
