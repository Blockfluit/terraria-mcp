using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Sand/silt/slush ('s'): the dig-out decision (<see cref="Unbury"/>), the mining stand rule
/// (<see cref="FallingBlocks"/>) and the walk rule (never dig what holds a stack over the own head).</summary>
public class BuriedTests
{
    // Body feet-left at S: x..x+1, y-2..y. Hitbox 20x42 px with its bottom on the floor row's top.
    private static BodyTiles BodyAt(TilePoint feetLeft) =>
        Unbury.Body(feetLeft.X * 16f + 6f, (feetLeft.Y + 1) * 16f - 42f, 20f, 42f);

    [Fact]
    public void Body_OnAFloorBesideAWall_OverlapsOnlyItsOwnCells()
    {
        var b = BodyAt(new TilePoint(5, 9));
        Assert.Equal(new BodyTiles(5, 7, 6, 9), b);
        // Flush against a wall on the left and a ceiling above: still nothing but its own cells.
        var flush = Unbury.Body(5 * 16f, 7 * 16f + 6f, 20f, 42f);
        Assert.Equal(5, flush.Left);
        Assert.Equal(7, flush.Top);
        Assert.Equal(9, flush.Bottom);
    }

    [Fact]
    public void NotBuried_StandingOnSandUnderASandCeiling()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "ssssss",
            "......",
            "..S...",
            "......",
            "ssssss");
        var feet = new TilePoint(m['S'].X, 3);
        Assert.False(Unbury.Decide(g, BodyAt(feet), 65, includeRock: true).Buried);
    }

    [Fact]
    public void SiltAtTheFeet_UnderACeiling_IsMined_AndTheOpenSideWalked()
    {
        // The engine scenario: wall on the left, silt landed in the right body column, open cave to the right.
        var (g, _) = ArrayTileGrid.Parse(
            "###s####",
            "#.......",
            "#.......",
            "#.s.....",
            "########");
        var step = Unbury.Decide(g, BodyAt(new TilePoint(1, 3)), 65, includeRock: false);
        Assert.True(step.Buried);
        Assert.True(step.Suffocating);
        Assert.Equal(new TilePoint(2, 3), step.Mine);
        Assert.Equal(1, step.Walk); // the wall shuts the left; the column to the right is open
    }

    [Fact]
    public void OpenSide_IsWalked_WhileMining()
    {
        var (g, _) = ArrayTileGrid.Parse(
            "#######",
            "#.s....",
            "#.s....",
            "#.s....",
            "#######");
        // Body at x=2..3: column 2 full of silt, column 4 open: walk right; the head's block first.
        var step = Unbury.Decide(g, BodyAt(new TilePoint(2, 3)), 65, includeRock: false);
        Assert.Equal(1, step.Walk);
        Assert.Equal(new TilePoint(2, 1), step.Mine);
        Assert.Equal(3, step.Inside);
    }

    [Fact]
    public void BothSidesShut_MinesInPlace_ThenDigsSideways()
    {
        var (g, _) = ArrayTileGrid.Parse(
            "###s###",
            "##.s###",
            "##.s###",
            "##.s###",
            "#######");
        var body = BodyAt(new TilePoint(2, 3));
        var first = Unbury.Decide(g, body, 65, includeRock: false);
        Assert.Equal(0, first.Walk);
        Assert.Equal(new TilePoint(3, 1), first.Mine); // the head's row
        var later = Unbury.Decide(g, body, 65, includeRock: false, minedSoFar: Unbury.SideDigAfter + 1);
        Assert.NotEqual(0, later.Walk);
        Assert.NotNull(later.Mine);
        Assert.False(body.Contains(later.Mine!.Value.X, later.Mine.Value.Y)); // a block beside the body: the way out
    }

    [Fact]
    public void Rock_CountsOnlyWhenAsked_AndNeverProtectedOrShaped()
    {
        var (g, _) = ArrayTileGrid.Parse(
            "......",
            "..#P..",
            "..._..",
            "......",
            "######");
        var body = BodyAt(new TilePoint(2, 3));
        Assert.False(Unbury.Decide(g, body, 65, includeRock: false).Buried);
        var step = Unbury.Decide(g, body, 65, includeRock: true);
        Assert.True(step.Buried);
        Assert.False(step.Suffocating);
        Assert.Equal(new TilePoint(2, 1), step.Mine); // not the protected block, not the half block
        Assert.Equal(1, step.Inside);
    }

    [Fact]
    public void TooHardABlock_IsNotSwungAt()
    {
        var (g, _) = ArrayTileGrid.Parse(
            "......",
            "..X...",
            "......",
            "......",
            "######");
        var step = Unbury.Decide(g, BodyAt(new TilePoint(2, 3)), 65, includeRock: true);
        Assert.True(step.Buried);
        Assert.Null(step.Mine);
        Assert.NotEqual(0, step.Walk); // both sides open: walk out
    }

    // ---- mining stands ----

    private static readonly string[] Pocket =
    {
        "##########",
        "###sss####",
        "###sss####",
        "###T######", // T: the stone tile to mine (marker letters are air: set below)
        "#........#",
        "#........#",
        "#........#",
        "##########",
    };

    private static (ArrayTileGrid G, TilePoint T) PocketGrid()
    {
        var (g, m) = ArrayTileGrid.Parse(Pocket.Select(r => r.Replace('T', 'A')).ToArray());
        g.Set(m['A'].X, m['A'].Y, new TileInfo(TileKind.Solid));
        return (g, m['A']);
    }

    [Fact]
    public void MiningWhatHoldsAStack_EndangersOnlyStandsUnderIt()
    {
        var (g, t) = PocketGrid();
        Assert.Equal(2, FallingBlocks.StackOn(g, t));
        Assert.True(FallingBlocks.Endangers(g, t, new TilePoint(3, 6)));  // body x=3..4: under the tile
        Assert.True(FallingBlocks.Endangers(g, t, new TilePoint(2, 6)));  // body x=2..3
        Assert.False(FallingBlocks.Endangers(g, t, new TilePoint(4, 6))); // beside it: the stack lands next to the body
        Assert.False(FallingBlocks.Endangers(g, t, new TilePoint(6, 6)));
    }

    [Fact]
    public void APlatformOrBlockBetween_CatchesTheStack()
    {
        var (g, _) = ArrayTileGrid.Parse(
            "#####",
            "##s##",
            "##s##",
            "##.##",
            "#...#",
            "#...#",
            "#...#",
            "#...#",
            "#####");
        g.Set(2, 3, new TileInfo(TileKind.Solid));
        var t = new TilePoint(2, 3);
        Assert.True(FallingBlocks.Endangers(g, t, new TilePoint(2, 7)));
        g.Set(2, 4, new TileInfo(TileKind.Platform));
        Assert.False(FallingBlocks.Endangers(g, t, new TilePoint(2, 7)));
    }

    [Fact]
    public void HangingSilt_EndangersStandsUnderIt_WhenATileTouchingTheMassIsMined()
    {
        var (g, _) = ArrayTileGrid.Parse(
            "##########",
            "###ssss###",
            "###ssss###",
            "###....###",
            "#........#",
            "#........#",
            "#........#",
            "##########");
        var beside = new TilePoint(2, 2); // stone touching the silt
        Assert.True(FallingBlocks.TouchesFalling(g, beside));
        Assert.True(FallingBlocks.HangsOver(g, new TilePoint(4, 6)));
        Assert.False(FallingBlocks.HangsOver(g, new TilePoint(7, 6)));
        Assert.True(FallingBlocks.Endangers(g, beside, new TilePoint(4, 6)));
        Assert.False(FallingBlocks.Endangers(g, beside, new TilePoint(7, 6)));
        // A tile that touches no sand/silt changes nothing about it.
        Assert.False(FallingBlocks.Endangers(g, new TilePoint(8, 5), new TilePoint(4, 6)));
    }

    // ---- walks ----

    private static PathResult Walk(ArrayTileGrid g, TilePoint s, TilePoint goal) =>
        Pathfinder.FindPath(g, s, goal, JumpModel.Apply(new MovementProfile(PickPower: 65, BuildItemCount: 50), PlayerPhysics.Vanilla),
            new PathOptions(AllowDig: true, AllowBuild: true));

    [Fact]
    public void AWalk_NeverDigsUpThroughWhatHoldsSandOverTheHead()
    {
        string[] rows =
        {
            "X........X",
            "X........X",
            "X......G.X",
            "XssssssssX",
            "XssssssssX",
            "X########X",
            "X........X",
            "X........X",
            "X.S......X",
            "XXXXXXXXXX",
        };
        var (g, m) = ArrayTileGrid.Parse(rows);
        var r = Walk(g, m['S'], m['G']);
        // Whatever it finds: no step digs a tile over its own head that has sand on top.
        var prev = m['S'];
        foreach (var st in r.Steps)
        {
            if (st.WorkTile is { } w && g.Get(w.X, w.Y).IsSolid)
                Assert.False(w.X >= prev.X && w.X <= prev.X + 1 && w.Y < prev.Y - 2 && g.Get(w.X, w.Y - 1).Falling,
                    $"{st.Kind} from {prev} digs {w} under sand");
            prev = st.Pos;
        }
        // The same room under plain rock is dug through.
        var (rock, m2) = ArrayTileGrid.Parse(rows.Select(x => x.Replace('s', '#')).ToArray());
        var plain = Walk(rock, m2['S'], m2['G']);
        Assert.True(plain.Success, plain.FailureReason);
    }
}
