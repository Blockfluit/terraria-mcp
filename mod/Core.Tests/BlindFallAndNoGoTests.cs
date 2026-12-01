using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Falls into the unseen (<see cref="Pathfinder.BlindDropRows"/>), walks kept out of cells (<see cref="PathOptions.NoGo"/>)
/// and avoided biomes worked out from seen blocks (<see cref="BiomeMask"/>). Seen in game (Hardmode underground desert):
/// explore_caves planned "Fall (4525,1441) -> (4525,1482)" onto an off-screen floor that was a lava lake (life 400 -> 99),
/// and with avoid ["desert","underground_desert"] started beside the desert walked into it again and again.
/// </summary>
public class BlindFallAndNoGoTests
{
    private static readonly MovementProfile NoFallDamage = new() { NoFallDamage = true };

    /// <summary>A ledge (S) with a 12-row drop beside it to a floor; rows <paramref name="unseenFrom"/>.. of the drop
    /// column unseen ('?' over the whole width below them).</summary>
    private static (ArrayTileGrid G, TilePoint S, TilePoint Goal) Drop(int unseenFrom)
    {
        var b = new GridBuilder(14, 18);
        b.Fill(0, 4, 4, 17, '#');          // the ledge's rock
        b.Put(1, 3, 'S');
        b.Fill(5, 16, 13, 17, '#');        // the floor far below
        if (unseenFrom < 16) b.Fill(5, unseenFrom, 13, 17, '?');
        var (g, m) = b.Parse();
        return (g, m['S'], new TilePoint(9, 15));
    }

    [Fact]
    public void ALongFallOntoASeenFloorIsPlanned()
    {
        var (g, s, goal) = Drop(unseenFrom: 99);
        var r = Pathfinder.FindPath(g, s, goal, NoFallDamage, new PathOptions(AllowDig: false, AllowBuild: false));
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(r.Steps, st => st.Kind == MoveKind.Fall && st.Pos.Y == 15);
    }

    [Fact]
    public void ALongFallThroughUnseenRowsIsNeverPlanned()
    {
        // The floor is known but the rows above it are not: what lies there (lava?) nobody knows.
        var (g, s, _) = Drop(unseenFrom: 9);
        for (int x = 5; x <= 13; x++) { g.Set(x, 16, new TileInfo(TileKind.Solid, 1)); g.Set(x, 17, new TileInfo(TileKind.Solid, 1)); }
        var r = Pathfinder.FindPath(g, s, new TilePoint(9, 15), NoFallDamage, new PathOptions(AllowDig: false, AllowBuild: false));
        Assert.False(r.Steps?.Any(st => st.Kind == MoveKind.Fall && st.Pos.Y - 3 > Pathfinder.BlindDropRows) == true,
            string.Join(" ", r.Steps?.Select(st => $"{st.Kind}{st.Pos}") ?? Array.Empty<string>()));
    }

    [Fact]
    public void TheDigUnknownFallbackNeverDropsFarOntoAnUnseenFloor()
    {
        // Seen in game: unseen cells taken for rock (the DigUnknown fallback) made an off-screen lava lake's surface a
        // floor 41 rows down.
        var (g, s, _) = Drop(unseenFrom: 12);
        var r = Pathfinder.FindPath(g, s, new TilePoint(9, 11), NoFallDamage, new PathOptions(AllowBuild: false, DigUnknown: true));
        Assert.False(r.Success && r.Steps.Any(st => st.Kind == MoveKind.Fall && st.Pos.Y - 3 > Pathfinder.BlindDropRows),
            string.Join(" ", r.Steps?.Select(st => $"{st.Kind}{st.Pos}") ?? Array.Empty<string>()));
    }

    [Fact]
    public void AShortDropThroughUnseenRowsIsStillPlanned()
    {
        // 3 rows down past unseen cells onto a known floor: a short drop is no gamble.
        var (g, s, _) = Drop(unseenFrom: 5);
        for (int x = 5; x <= 13; x++) g.Set(x, 7, new TileInfo(TileKind.Solid, 1));
        var r = Pathfinder.FindPath(g, s, new TilePoint(9, 6), NoFallDamage, new PathOptions(AllowDig: false, AllowBuild: false));
        Assert.True(r.Success, r.FailureReason);
    }

    [Fact]
    public void AFallFromABodyAlreadyInTheAirIsStillPlanned()
    {
        var (g, _, _) = Drop(unseenFrom: 9);
        for (int x = 5; x <= 13; x++) g.Set(x, 16, new TileInfo(TileKind.Solid, 1));
        var r = Pathfinder.FindPath(g, new TilePoint(8, 5), new TilePoint(8, 15), NoFallDamage, new PathOptions(AllowDig: false, AllowBuild: false));
        Assert.True(r.Success, r.FailureReason);
    }

    // ---- NoGo ------------------------------------------------------------------------------------------------------

    private static readonly string[] Corridor =
    {
        "######################",
        "#....................#",
        "#....................#",
        "#S..................G#",
        "######################",
    };

    [Fact]
    public void AWalkNeverEntersNoGoCells()
    {
        var (g, m) = ArrayTileGrid.Parse(Corridor);
        var nogo = new CellMask(0, 0, 22, 5);
        for (int y = 0; y < 5; y++) nogo.Set(10, y);
        var r = Pathfinder.FindPath(g, m['S'], m['G'], new MovementProfile(), new PathOptions(AllowDig: false, AllowBuild: false, NoGo: nogo));
        Assert.False(r.Success);
        var free = Pathfinder.FindPath(g, m['S'], m['G'], new MovementProfile(), new PathOptions(AllowDig: false, AllowBuild: false));
        Assert.True(free.Success);
    }

    [Fact]
    public void AWalkThatStartsInNoGoCellsLeadsOut()
    {
        var (g, m) = ArrayTileGrid.Parse(Corridor);
        var nogo = new CellMask(0, 0, 22, 5);
        for (int y = 0; y < 5; y++)
            for (int x = 0; x <= 6; x++) nogo.Set(x, y);
        var r = Pathfinder.FindPath(g, m['S'], m['G'], new MovementProfile(), new PathOptions(AllowDig: false, AllowBuild: false) { NoGo = nogo });
        Assert.True(r.Success, r.FailureReason);
    }

    // ---- BiomeMask -------------------------------------------------------------------------------------------------

    /// <summary>60x30 of stone; columns 35.. Sandstone; a corridor through both at rows 12-14.</summary>
    private static ArrayTileGrid DesertBorder()
    {
        var t = new TileInfo[60, 30];
        for (int x = 0; x < 60; x++)
            for (int y = 0; y < 30; y++)
                t[x, y] = y is >= 12 and <= 14 ? TileInfo.Air
                    : new TileInfo(TileKind.Solid, 1, Biome: x >= 35 ? BiomeTile.Desert : BiomeTile.None);
        return new ArrayTileGrid(0, 0, t);
    }

    [Fact]
    public void BiomeNamesMapToTheirBlocks()
    {
        Assert.Equal(BiomeTile.Desert, BiomeMask.For(new[] { "desert", "underground_desert" }));
        Assert.Equal(BiomeTile.Mushroom, BiomeMask.For("glowing mushroom"));
        Assert.Equal(BiomeTile.None, BiomeMask.For("hive"));
    }

    [Fact]
    public void TheDesertSideIsInTheMaskAndTheStoneSideIsNot()
    {
        var m = BiomeMask.Build(DesertBorder(), new GridRect(0, 0, 59, 29), BiomeTile.Desert);
        Assert.NotNull(m);
        Assert.True(m!.Contains(45, 13));
        Assert.True(m.Contains(34, 13), "a tile or two in front of the border counts (walks keep off the edge)");
        Assert.False(m.Contains(20, 13));
        Assert.Null(BiomeMask.Build(DesertBorder(), new GridRect(0, 0, 59, 29), BiomeTile.Jungle));
    }

    [Fact]
    public void UnseenBlocksCountForNothing()
    {
        var g = DesertBorder();
        for (int x = 35; x < 60; x++)
            for (int y = 0; y < 30; y++) g.Set(x, y, new TileInfo(TileKind.Unknown));
        Assert.Null(BiomeMask.Build(g, new GridRect(0, 0, 59, 29), BiomeTile.Desert));
    }

    [Fact]
    public void TheSurveyPicksNoOpeningInAnAvoidedBiome()
    {
        // The corridor runs into the unknown at both ends: the right end lies in the desert.
        var g = DesertBorder();
        for (int y = 12; y <= 14; y++) { g.Set(0, y, new TileInfo(TileKind.Unknown)); g.Set(59, y, new TileInfo(TileKind.Unknown)); }
        var here = new TilePoint(40, 14);
        var plain = CaveSurvey.Run(g, new SurveyRequest(here, here, 80, 0));
        Assert.True(plain.Pick!.Frontier.X > 50, $"{plain.Pick}: the near opening is the desert one");
        var avoid = CaveSurvey.Run(g, new SurveyRequest(new TilePoint(25, 14), new TilePoint(25, 14), 80, 0) { AvoidBiomes = BiomeTile.Desert });
        Assert.NotNull(avoid.Avoided);
        Assert.NotNull(avoid.Pick);
        Assert.True(avoid.Pick!.Frontier.X < 10, $"{avoid.Pick}");
        Assert.False(avoid.Avoided!.Contains(avoid.Pick.Stand));
    }

    [Fact]
    public void StandingInAnAvoidedBiomeOnlyOpeningsOutsideCount()
    {
        var g = DesertBorder();
        for (int y = 12; y <= 14; y++) { g.Set(0, y, new TileInfo(TileKind.Unknown)); g.Set(59, y, new TileInfo(TileKind.Unknown)); }
        var here = new TilePoint(50, 14);
        var res = CaveSurvey.Run(g, new SurveyRequest(here, here, 80, 0) { AvoidBiomes = BiomeTile.Desert });
        Assert.NotNull(res.Pick);
        Assert.True(res.Pick!.Frontier.X < 10, $"{res.Pick}");
    }

    [Fact]
    public void NoTunnelOrRelocationHeadsIntoAnAvoidedBiome()
    {
        var mask = BiomeMask.Build(DesertBorder(), new GridRect(0, 0, 59, 29), BiomeTile.Desert)!;
        var outside = new SurveyRequest(new TilePoint(10, 14), new TilePoint(10, 14), 80, 0) { Avoided = mask };
        Assert.True(outside.RelocTried(TunnelDir.Right, new TilePoint(10, 14)), "the desert lies 24 tiles to the right");
        Assert.False(outside.RelocTried(TunnelDir.Left, new TilePoint(10, 14)));
        Assert.False(outside.TunnelTried(TunnelDir.Down, new TilePoint(10, 14)));
        // Inside: a way out counts, a way deeper doesn't.
        var inside = new SurveyRequest(new TilePoint(40, 14), new TilePoint(40, 14), 80, 0) { Avoided = mask };
        Assert.False(inside.RelocTried(TunnelDir.Left, new TilePoint(40, 14)));
        Assert.True(inside.RelocTried(TunnelDir.Right, new TilePoint(40, 14)));
    }
}
