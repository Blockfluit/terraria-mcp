using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class GridSnapshotTests
{
    private static ArrayTileGrid Grid(out TilePoint s)
    {
        var (g, m) = ArrayTileGrid.Parse(
            "##############",
            "#...........??",
            "#...........??",
            "#S..........??",
            "##############");
        s = m['S'];
        return g;
    }

    [Fact]
    public void CopiesAtMostTheBudgetPerStepAndReadsUnknownOutside()
    {
        var g = Grid(out _);
        var snap = new GridSnapshot();
        snap.Cover(new GridRect(0, 0, 13, 4));
        Assert.Equal(70, snap.PendingTiles);
        Assert.False(snap.CopyStep(g, 30));
        Assert.Equal(40, snap.PendingTiles);
        Assert.False(snap.CopyStep(g, 30));
        Assert.True(snap.CopyStep(g, 30));
        Assert.Equal(70, snap.Copied);
        for (int y = 0; y < 5; y++)
            for (int x = 0; x < 14; x++)
                Assert.Equal(g.Get(x, y), snap.Get(x, y));
        Assert.Equal(TileKind.Unknown, snap.Get(-1, 2).Kind);
        Assert.Equal(TileKind.Unknown, snap.Get(5, 9).Kind);
    }

    [Fact]
    public void RefreshRecopiesOnlyTheChangedPartOfEachWindow()
    {
        var g = Grid(out _);
        var snap = new GridSnapshot();
        snap.Cover(new GridRect(0, 0, 13, 4));
        snap.Cover(new GridRect(0, 0, 13, 4)); // the same window again: nothing new
        Assert.True(snap.CopyStep(g, 1000));
        g.Set(12, 2, TileInfo.Air); // a tile came into view
        g.Set(1, 1, new TileInfo(TileKind.Solid)); // a change outside the refreshed area stays stale
        snap.Refresh(new GridRect(10, 1, 30, 3));
        Assert.Equal(12, snap.PendingTiles); // x 10..13 x y 1..3, clipped to the window
        Assert.True(snap.CopyStep(g, 1000));
        Assert.Equal(TileKind.Air, snap.Get(12, 2).Kind);
        Assert.Equal(TileKind.Air, snap.Get(1, 1).Kind);
    }

    [Fact]
    public void AJobCopiesOverSeveralStepsThenRunsTheWork()
    {
        var g = Grid(out var s);
        var snap = new GridSnapshot();
        snap.Cover(CaveSurvey.Region(s, 20));
        var job = new SnapshotJob<FrontierPick?>(() => CaveFrontier.Pick(snap, s, s, 20), snap);
        int steps = 0;
        while (!job.Step(g, 500, inline: true)) Assert.True(++steps < 100);
        Assert.True(steps >= 2, "the copy is spread over ticks");
        Assert.Equal(CaveFrontier.Pick(g, s, s, 20)!.Stand, job.Result!.Stand);
    }

    [Fact]
    public void AJobOnTheThreadPoolFinishes()
    {
        var g = Grid(out var s);
        var snap = new GridSnapshot();
        snap.Cover(CaveSurvey.Region(s, 20));
        var job = new SnapshotJob<FrontierPick?>(() => CaveFrontier.Pick(snap, s, s, 20), snap);
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!job.Step(g, 100000))
        {
            Assert.True(DateTime.UtcNow < until, "the search never finished");
            Thread.Sleep(1);
        }
        Assert.NotNull(job.Result);
    }
}

public class CaveSurveyTests
{
    // Two openings: a tunnel right (near) and one left (far), both running into the unknown.
    private static readonly string[] TwoWays =
    {
        "##############################",
        "??............S.............??",
        "??..........................??",
        "??..........................??",
        "##############################",
    };

    private static (ArrayTileGrid G, TilePoint S) Parse()
    {
        var (g, m) = ArrayTileGrid.Parse(TwoWays);
        return (g, new TilePoint(m['S'].X, 3));
    }

    [Fact]
    public void RunGivesTheSamePickAsTheDirectSearch()
    {
        var (g, s) = Parse();
        var direct = CaveFrontier.Pick(g, s, s, 60);
        var res = CaveSurvey.Run(g, new SurveyRequest(s, s, 60, 0));
        Assert.NotNull(direct);
        Assert.Equal(direct, res.Pick);
        Assert.NotNull(res.Nearest);
        Assert.Null(res.Tunnel);
    }

    [Fact]
    public void AnOpeningPutOffTakesItsNeighbouringStandsAndFrontierCellsWithIt()
    {
        var (g, s) = Parse();
        var first = CaveSurvey.Run(g, new SurveyRequest(s, s, 60, 0)).Pick!;
        // Before: only the exact stand was put off, so the stand one tile beside it was picked, planned and put off next.
        var q = new SurveyRequest(s, s, 60, 0) { Deferred = new[] { first.Stand }, DeferredFrontiers = new[] { first.Frontier } };
        var second = CaveSurvey.Run(g, q).Pick;
        Assert.NotNull(second);
        Assert.True(Math.Abs(second!.Stand.X - first.Stand.X) > 10, $"{first.Stand} then {second.Stand}: the other opening");
        // Both put off: nothing left (the caller then takes them after all).
        var none = CaveSurvey.Run(g, q with { Deferred = new[] { first.Stand, second.Stand }, DeferredFrontiers = new[] { first.Frontier, second.Frontier } });
        Assert.Null(none.Pick);
    }

    [Fact]
    public void StandsAndOpeningsInsideAKeepAwayAreaDontCount()
    {
        var (g, s) = Parse();
        var first = CaveSurvey.Run(g, new SurveyRequest(s, s, 60, 0)).Pick!;
        var q = new SurveyRequest(s, s, 60, 0) { KeepAway = new[] { new KeepAway(first.Frontier, CaveHazards.ExplosivesRadius, CaveHazards.Explosives) } };
        var res = CaveSurvey.Run(g, q);
        Assert.NotNull(res.Pick);
        Assert.True(CaveFrontier.Chebyshev(res.Pick!.Stand, first.Frontier) > CaveHazards.ExplosivesRadius);
        Assert.True(CaveFrontier.Chebyshev(res.Pick.Frontier, first.Frontier) > CaveHazards.ExplosivesRadius);
    }

    [Fact]
    public void AFrontiersOnlyKeepAway_SkipsOpeningsButNotStands()
    {
        // The avoided biome the call started in: openings near the start don't count, stands there still do (the walk
        // out crosses it).
        var (g, s) = Parse();
        var first = CaveSurvey.Run(g, new SurveyRequest(s, s, 60, 0)).Pick!;
        // The area's centre a little beside the opening, the player farther out: the opening lies back toward the centre.
        var area = new KeepAway(new TilePoint(first.Frontier.X + 2, first.Frontier.Y), 6, "biome:glowing_mushroom", FrontiersOnly: true);
        var q = new SurveyRequest(new TilePoint(first.Frontier.X + 7, s.Y), s, 60, 0) { KeepAway = new[] { area } };
        Assert.True(q.InKeepAway(first.Frontier));
        Assert.False(q.InKeepAway(new TilePoint(area.At.X - 6, area.At.Y)));  // as far out as the player: counts
        Assert.True(q.InKeepAway(new TilePoint(area.At.X, area.At.Y + 5)));  // deeper: doesn't
        q = q with { Here = s };
        Assert.False(q.InKeepAway(first.Frontier, stand: true));
        Assert.False(q.StandRejected(first.Stand));
        var res = CaveSurvey.Run(g, q);
        Assert.NotNull(res.Pick);
        Assert.True(CaveFrontier.Chebyshev(res.Pick!.Frontier, first.Frontier) > 6);
    }

    [Fact]
    public void AnOpeningAWalkFailedToReachDoesntCountAgain()
    {
        // A neighbouring stand of the same opening failed the same way (engine runs: 2-3 long walks in a row there).
        var (g, s) = Parse();
        var q = new SurveyRequest(s, s, 60, 0);
        var first = CaveSurvey.Run(g, q).Pick!;
        var next = CaveSurvey.Run(g, q with { Rejected = new[] { first.Stand }, FailedFrontiers = new[] { first.Frontier } }).Pick;
        Assert.NotNull(next);
        Assert.True(CaveFrontier.Chebyshev(next!.Frontier, first.Frontier) > SurveyRequest.DeferRadius, $"{first.Frontier} then {next.Frontier}");
    }

    [Fact]
    public void ADeepSurveyOfAnExhaustedPocketChoosesATunnelFromTheSnapshot()
    {
        // A closed room in rock with unknown country below.
        var rows = new List<string>();
        for (int y = 0; y < 6; y++) rows.Add(new string('#', 40));
        rows[3] = "#################......#################";
        rows[4] = "#################......#################";
        rows[5] = "#################S.....#################";
        rows.Add(new string('#', 40));
        rows.Add(new string('#', 40));
        for (int y = 0; y < 60; y++) rows.Add(new string('?', 40));
        var (g, m) = ArrayTileGrid.Parse(rows.ToArray());
        var s = m['S'];
        var snap = new GridSnapshot();
        snap.Cover(CaveSurvey.Region(s, 30));
        foreach (var r in CaveSurvey.DeepFrame(s, 30)) snap.Cover(r);
        var far = new GridSnapshot();
        foreach (var r in CaveSurvey.RelocStrips(s)) far.Cover(r);
        var q = new SurveyRequest(s, s, 30, 55) { Deep = true };
        var job = new SnapshotJob<SurveyResult>(() => CaveSurvey.Run(snap, q, far), snap, far);
        int steps = 0;
        while (!job.Step(g, 3000, inline: true)) Assert.True(++steps < 500);
        var live = CaveTunnel.Choose(g, s, s, 30, 55);
        Assert.Null(job.Result.Pick);
        Assert.NotNull(live.Choice);
        Assert.Equal(live.Choice, job.Result.Tunnel!.Choice);
        // A tried tunnel is refused from the copied list as from the live one.
        var tried = CaveSurvey.Run(g, q with { TriedTunnels = new[] { (live.Choice!.Start, live.Choice.Dir) } });
        Assert.NotEqual(live.Choice, tried.Tunnel!.Choice);
    }

    [Fact]
    public void TheMemoryViewAnswersLikeTheMemory()
    {
        var mem = new ExploreMemory();
        mem.WalkFailed(new TilePoint(10, 10), new TilePoint(14, 10), 100);
        mem.WalkFailed(new TilePoint(11, 12), new TilePoint(15, 11), 100);
        mem.TunnelFailed(TunnelDir.Down, new TilePoint(30, 30), 100);
        var view = mem.View(200);
        foreach (var p in new[] { new TilePoint(10, 10), new TilePoint(12, 11), new TilePoint(20, 10), new TilePoint(14, 10), new TilePoint(40, 40) })
        {
            Assert.Equal(mem.StandBlocked(p, 200), view.StandBlocked(p));
            Assert.Equal(mem.FrontierBlocked(p, 200), view.FrontierBlocked(p));
        }
        Assert.True(view.TunnelBlocked(TunnelDir.Down, new TilePoint(31, 30)));
        Assert.False(view.TunnelBlocked(TunnelDir.Left, new TilePoint(31, 30)));
    }

    [Fact]
    public void ASteerSnapshotKeepsTheFarthestPoint()
    {
        var steer = new ExploreSteer(SteerDir.Right, 0.7);
        steer.Advance(new TilePoint(50, 5));
        var copy = steer.Snapshot();
        steer.Advance(new TilePoint(90, 5));
        Assert.Equal(50, copy.Front);
        Assert.Equal(steer.Bias, copy.Bias);
        Assert.Equal(SteerDir.Right, copy.Direction);
    }
}
