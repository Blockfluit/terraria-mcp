using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class LavaRiskTests
{
    private static readonly ReachSpec Vanilla = new(5, 4, 0);

    // The engine scenario 50 in miniature: an ash floor (row 6) with a Hellstone vein ('#' too, at x 8..12, rows 6..8)
    // beside a lava pool. The player stands on the floor left of the vein.
    private static readonly string[] Floor =
    {
        "..........................",
        "..........................",
        "..........................",
        "..........................",
        "..........................",
        "..........................",
        "###############LLLLLLL####",
        "###############LLLLLLL####",
        "###############LLLLLLL####",
        "##########################",
    };

    [Fact]
    public void NoSource_NoRegion()
    {
        var (g, _) = ArrayTileGrid.Parse(Floor);
        Assert.False(LavaRisk.IsSource(g, new TilePoint(9, 6), releases: false));
        Assert.Empty(LavaRisk.FlowRegion(g, new TilePoint(9, 6), releases: false));
    }

    [Fact]
    public void ReleasedLavaInTheFloor_StaysInItsHole_RimIsSafe()
    {
        var (g, _) = ArrayTileGrid.Parse(Floor);
        var target = new TilePoint(9, 6);
        var region = LavaRisk.FlowRegion(g, target, releases: true);
        Assert.Equal(new[] { target }, region);
        Assert.False(LavaRisk.Endangers(region, target, new TilePoint(6, 5))); // on the rim beside it
        Assert.True(LavaRisk.Endangers(region, target, new TilePoint(8, 5)));  // standing on it: drops into the hole
        Assert.True(LavaRisk.Endangers(region, target, new TilePoint(9, 5)));
    }

    [Fact]
    public void OpenFloorAtBodyHeight_LavaRunsIntoTheCorridor()
    {
        // A Hellstone tile in a wall at body height: released lava runs out along the floor into the player's cells.
        var (g, _) = ArrayTileGrid.Parse(
            "#############",
            "........#####",
            "........#####",
            "........#####",
            "#############");
        var target = new TilePoint(8, 3);
        var region = LavaRisk.FlowRegion(g, target, releases: true);
        Assert.Contains(new TilePoint(5, 3), region);
        Assert.True(LavaRisk.Endangers(region, target, new TilePoint(4, 3)));
        // The released half tile never rises: rows above the target stay dry.
        Assert.DoesNotContain(new TilePoint(7, 2), region);
    }

    [Fact]
    public void SideSpreadIsCapped()
    {
        var (g, _) = ArrayTileGrid.Parse(
            "##############################",
            "..............................",
            "..............................",
            "..........................####",
            "##############################");
        var target = new TilePoint(26, 3);
        var region = LavaRisk.FlowRegion(g, target, releases: true);
        Assert.Contains(new TilePoint(26 - LavaRisk.MaxSide, 3), region);
        Assert.DoesNotContain(new TilePoint(26 - LavaRisk.MaxSide - 1, 3), region);
    }

    [Fact]
    public void WallHoldingBackAPool_PoolLevelsOutUpToItsSurface()
    {
        // Breaking the wall tile (6,4) between the player's pit and a lava pool whose surface is row 2: lava fills the pit
        // up to row 2, so a stand with its feet on row 3 is caught and one on a ledge above row 2 is not.
        var (g, _) = ArrayTileGrid.Parse(
            "...........",
            "...........",
            "#.....#LLL#",
            "#.....#LLL#",
            "#.....#LLL#",
            "###########");
        var target = new TilePoint(6, 4);
        Assert.True(LavaRisk.IsSource(g, target, releases: false));
        var region = LavaRisk.FlowRegion(g, target, releases: false);
        Assert.Contains(new TilePoint(2, 4), region);
        Assert.Contains(new TilePoint(2, 2), region);
        Assert.DoesNotContain(new TilePoint(2, 1), region);
        Assert.True(LavaRisk.Endangers(region, target, new TilePoint(2, 4)));
        Assert.False(LavaRisk.Endangers(region, target, new TilePoint(0, 1)));
    }

    [Fact]
    public void FallingLava_ReachesAPlayerBelow()
    {
        var (g, _) = ArrayTileGrid.Parse(
            "#####",
            "##.##",
            "##.##",
            "#...#",
            "#...#",
            "#...#",
            "#####");
        var target = new TilePoint(2, 0); // a Hellstone tile in the ceiling above a shaft
        var region = LavaRisk.FlowRegion(g, target, releases: true);
        Assert.True(LavaRisk.Endangers(region, target, new TilePoint(1, 5)));
    }

    [Fact]
    public void StandFinder_SkipsEndangeredStands()
    {
        var (g, _) = ArrayTileGrid.Parse(Floor);
        var target = new TilePoint(9, 6);
        var region = LavaRisk.FlowRegion(g, target, releases: true);
        var stand = StandFinder.Best(g, new TilePoint(9, 5), target, Vanilla, margin: 1f,
            avoid: s => LavaRisk.Endangers(region, target, s));
        Assert.NotNull(stand);
        Assert.False(LavaRisk.Endangers(region, target, stand!.Value));
        Assert.False(stand.Value.X is 8 or 9 && stand.Value.Y == 5);
    }
}

public class LavaSourcePathTests
{
    [Fact]
    public void Walks_NeverDigALavaSource()
    {
        // A wall too tall to jump: plain rock is dug through, Hellstone in the Underworld (LavaSource) is not.
        var (g, m) = new GridBuilder(14, 14).Fill(0, 13, 13, 13, '#').Fill(6, 5, 6, 12, '#')
            .Put(1, 12, 'S').Put(11, 12, 'G').Parse();
        Assert.True(Pathfinder.FindPath(g, m['S'], m['G'], new(PickPower: 65), new()).Success);
        for (int y = 5; y <= 12; y++) g.Set(6, y, new TileInfo(TileKind.Solid, 65, LavaSource: true));
        var r = Pathfinder.FindPath(g, m['S'], m['G'], new(PickPower: 65), new());
        Assert.False(r.Success && r.Steps.Any(s => s.Kind == MoveKind.Dig && s.WorkTile is { X: 6 }));
    }

    [Fact]
    public void ObsidianCrustOverAPool_IsNeverAStand_TheShoreIs()
    {
        // Ash shore (x 0..7), a 1-row crust (x 8..15, row 6) over lava (rows 7..8), shore again from x 16.
        var (g, _) = ArrayTileGrid.Parse(new[]
        {
            "..........................",
            "..........................",
            "..........................",
            "..........................",
            "..........................",
            "..........................",
            "##########################",
            "########LLLLLLLL##########",
            "########LLLLLLLL##########",
            "##########################",
        });
        var target = new TilePoint(12, 6); // a crust tile: lava under it
        var region = LavaRisk.FlowRegion(g, target, releases: false);
        Assert.True(LavaRisk.Endangers(region, target, new TilePoint(9, 5)));  // on the crust beside it
        Assert.True(LavaRisk.Endangers(region, target, new TilePoint(14, 5))); // on the crust the other side
        Assert.False(LavaRisk.Endangers(region, target, new TilePoint(5, 5))); // on the shore
    }
}

public class LavaStandTests
{
    // The engine scenario 64 in miniature: an ash shore (x 0..7), a pool (x 8..19, rows 7..8) whose top row (6) was a
    // crust that has been mined away; move_to laid platforms into that row (x 8..9) for the far crust tiles.
    private static readonly string[] MinedCrust =
    {
        "..........................",
        "..........................",
        "..........................",
        "..........................",
        "..........................",
        "..........................",
        "########==..........######",
        "########LLLLLLLLLLLL######",
        "########LLLLLLLLLLLL######",
        "##########################",
    };

    [Fact]
    public void PlatformOverThePool_IsUnsafe_TheShoreIsNot()
    {
        var (g, _) = ArrayTileGrid.Parse(MinedCrust);
        Assert.True(LavaRisk.UnsafeStand(g, new TilePoint(8, 5)));  // both feet on the platforms
        Assert.True(LavaRisk.UnsafeStand(g, new TilePoint(7, 5)));  // one foot on the shore, one on a platform
        Assert.True(LavaRisk.UnsafeStand(g, new TilePoint(9, 5)));  // a platform and open air over the pool
        Assert.True(LavaRisk.UnsafeStand(g, new TilePoint(10, 5))); // a platform still to be built (air over lava)
        Assert.False(LavaRisk.UnsafeStand(g, new TilePoint(6, 5))); // the shore
        Assert.False(LavaRisk.UnsafeStand(g, new TilePoint(1, 5)));
    }

    [Fact]
    public void OneWideLavaHoleBesideTheFeet_IsSafe_WiderIsNot()
    {
        var (g, _) = ArrayTileGrid.Parse(
            "..........",
            "..........",
            "..........",
            "###.##..##",
            "###L##LL##",
            "##########");
        Assert.False(LavaRisk.UnsafeStand(g, new TilePoint(2, 2))); // right foot over a 1-wide hole
        Assert.False(LavaRisk.UnsafeStand(g, new TilePoint(3, 2))); // left foot over it
        Assert.True(LavaRisk.UnsafeStand(g, new TilePoint(5, 2)));  // a 2-wide hole: the hitbox can slip in
        Assert.False(LavaRisk.UnsafeStand(g, new TilePoint(5, 2), oneBlockHolds: true));
        Assert.True(LavaRisk.UnsafeStand(g, new TilePoint(6, 2), oneBlockHolds: true)); // no block under either foot
    }

    [Fact]
    public void BodyInLava_IsUnsafe()
    {
        var (g, _) = ArrayTileGrid.Parse(
            "......",
            "..L...",
            "......",
            "######");
        Assert.True(LavaRisk.UnsafeStand(g, new TilePoint(1, 2)));
        Assert.False(LavaRisk.UnsafeStand(g, new TilePoint(3, 2)));
    }

    [Fact]
    public void DeepPitBesideTheStand_FarBelowTheScan_IsSafe()
    {
        // Lava much deeper than the scan under an open floor cell: a fall there is FatalAt's business, not this.
        var rows = new List<string> { "......", "......", "......", "##..##" };
        for (int i = 0; i < LavaRisk.FloorScan + 2; i++) rows.Add("##..##");
        rows.Add("##LL##");
        rows.Add("######");
        var (g, _) = ArrayTileGrid.Parse(rows.ToArray());
        Assert.False(LavaRisk.UnsafeStand(g, new TilePoint(1, 2)));
    }

    [Fact]
    public void CrustTileMinedFromAPlatformOverThePool_Endangers()
    {
        // The far crust tile (14, 6) still to mine: its flow region runs along the mined row, under the platforms.
        var rows = (string[])MinedCrust.Clone();
        rows[6] = "########==....#.....######";
        var (g, _) = ArrayTileGrid.Parse(rows);
        var target = new TilePoint(14, 6);
        var region = LavaRisk.FlowRegion(g, target, releases: false);
        Assert.Contains(new TilePoint(9, 6), region);
        Assert.True(LavaRisk.Endangers(region, target, new TilePoint(8, 5), g));  // on the platforms
        Assert.True(LavaRisk.Endangers(region, target, new TilePoint(10, 5), g)); // on a platform still to be built
        Assert.False(LavaRisk.Endangers(region, target, new TilePoint(7, 5), g)); // one foot on the shore holds it
        Assert.False(LavaRisk.Endangers(region, target, new TilePoint(5, 5), g)); // on the shore
    }

    [Fact]
    public void FloodsAFloor_DryPocketYes_HoleOverThePoolNo()
    {
        var (g, _) = ArrayTileGrid.Parse(MinedCrust);
        Assert.False(LavaRisk.FloodsAFloor(g, LavaRisk.FlowRegion(g, new TilePoint(10, 6), releases: false)));
        // A shore floor tile beside a pool flush with the floor: mined, the pool runs into the dry pit behind it.
        var (g2, _) = ArrayTileGrid.Parse(
            "..........",
            "..........",
            "..........",
            "#..#LLLL##",
            "####LLLL##",
            "##########");
        Assert.True(LavaRisk.FloodsAFloor(g2, LavaRisk.FlowRegion(g2, new TilePoint(3, 3), releases: false)));
    }

    [Fact]
    public void NearestSafeStand_StepsBackToTheShore()
    {
        var (g, _) = ArrayTileGrid.Parse(MinedCrust);
        var s = LavaRisk.NearestSafeStand(g, new TilePoint(8, 5));
        Assert.Equal(new TilePoint(6, 5), s); // both feet on the shore
        Assert.Null(LavaRisk.NearestSafeStand(g, new TilePoint(13, 5), radius: 3));
    }

    [Fact]
    public void StandFinder_WithUnsafeStandAvoided_NeverPicksAPlatformOverLava()
    {
        var (g, _) = ArrayTileGrid.Parse(MinedCrust);
        var target = new TilePoint(13, 5); // something hanging over the pool, out of reach from the shore
        var s = StandFinder.Best(g, new TilePoint(5, 5), target, new ReachSpec(5, 4, 0), buildSupport: true,
            avoid: st => LavaRisk.UnsafeStand(g, st));
        Assert.True(s == null || !LavaRisk.UnsafeStand(g, s.Value));
        Assert.NotNull(StandFinder.Best(g, new TilePoint(5, 5), target, new ReachSpec(5, 4, 0), buildSupport: true)); // the old pick
    }
}
