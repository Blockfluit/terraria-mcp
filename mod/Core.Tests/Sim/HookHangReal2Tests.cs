using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

[Collection(RealTerrainCollection.Name)]
public class HookHangReal2Tests(ITestOutputHelper output)
{
    private const int OX = 4370, OY = 1360;
    /// <summary>Shifted to small coordinates (see <see cref="HookHangRealTests.World"/>).</summary>
    internal const int DX = 4270, DY = 1260;
    internal static TilePoint P(int x, int y) => new(x - DX, y - DY);

    internal static ArrayTileGrid World()
    {
        var g = ArrayTileGrid.Parse(RealTerrainFuzzTests.Rows("hook_hang_real2")).Grid;
        var t = new TileInfo[g.Width, g.Height];
        for (int x = 0; x < g.Width; x++)
            for (int y = 0; y < g.Height; y++)
                t[x, y] = g.Get(x, y);
        return new ArrayTileGrid(OX - DX, OY - DY, t);
    }

    private (MoveOutcome Outcome, MoveToSim Move, MiniPhysics Sim) Walk(TilePoint start, TilePoint goal, (float, float) jitter, HookStats? simHook = null, int platforms = 1)
    {
        var g = World();
        var sim = new MiniPhysics(g, start) { PickPower = 190, Platforms = platforms, Hook = simHook ?? HookStats.GrapplingHook, HangJitterPx = jitter };
        var move = new MoveToSim(g, sim, goal, HookHangRealTests.Kit(platforms), new PathOptions(), log: output.WriteLine)
            { LogTicks = Environment.GetEnvironmentVariable("HH_TICKS") == "1" };
        var o = move.Run(8000);
        output.WriteLine($"{o}: {move.Reason} after {sim.Ticks} ticks, {move.Replans} replans, hooks {sim.HookShots}: {string.Join(" | ", move.Events)}");
        return (o, move, sim);
    }

    /// <summary>Seen in game: from the floor slope at (4400,1399) every throw up the chimney latched another tile than
    /// planned (the body stands lower on a slope than the planner's stand), and the walk replanned the same throw until
    /// "path changed at HookHang (4404,1390) (repeatedly)", twice. Before: the same failure here from (4400,1399), with and
    /// without the hang 1 px off.</summary>
    [Theory]
    [InlineData(4400, 1399, 4384, 1366, 0f, 0f)]
    [InlineData(4400, 1399, 4384, 1366, 0f, 1f)]
    [InlineData(4400, 1399, 4384, 1366, 1f, 0f)]
    [InlineData(4400, 1399, 4384, 1366, 0f, -1f)]
    [InlineData(4390, 1406, 4384, 1366, 0f, 0f)]
    [InlineData(4390, 1406, 4384, 1366, 1f, 1f)]
    public void UpTheChimneyFromTheSlope_Arrives(int sx, int sy, int gx, int gy, float jx, float jy)
    {
        var (o, move, sim) = Walk(P(sx, sy), P(gx, gy), (jx, jy));
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.Null(sim.Hurt);
        Assert.DoesNotContain(move.Events, e => e.Contains("HookHang") || e.Contains("Hook "));
    }

    /// <summary>The hook the walk plans with reaches farther than the one in hand (a model error of any kind): the throws
    /// miss. After <see cref="FailedMoves.HookGiveUp"/> failed hook moves the walk goes on without the hook instead of
    /// throwing again and again.</summary>
    [Fact]
    public void HookMovesThatKeepFailing_WalkGoesOnWithoutTheHook()
    {
        var (o, move, sim) = Walk(P(4400, 1399), P(4384, 1366), (0f, 0f), HookStats.GrapplingHook with { ReachPx = 40f }, platforms: 40);
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.True(sim.HookShots <= 2 * HookRide.MaxThrows + 2, $"{sim.HookShots} throws");
        Assert.Contains(move.Events, e => e.Contains("Hook"));
    }

    /// <summary>Diagnostic (HH_STATS=1): every start in the fixture to three goals, the body 0 or 1 px off each hang.</summary>
    [Fact]
    public void Stats()
    {
        if (Environment.GetEnvironmentVariable("HH_STATS") != "1") return;
        var g0 = World();
        var starts = new List<TilePoint>();
        for (int x = 4372; x <= 4438; x += 3)
            for (int y = 1362; y <= 1409; y++)
                if (RealTerrainFuzzTests.Standable(g0, P(x, y))) { starts.Add(P(x, y)); y += 3; }
        var goals = new[] { P(4384, 1366), P(4392, 1362), P(4420, 1404) };
        int runs = 0, arrived = 0, repeatedly = 0, hookEvents = 0, shots = 0;
        long ticks = 0;
        foreach (var st in starts)
            foreach (var goal in goals)
                foreach (var j in new (float, float)[] { (0, 0), (0, 1), (1, 0) })
                {
                    if (st == goal) continue;
                    var g = World();
                    var sim = new MiniPhysics(g, st) { PickPower = 190, Platforms = 1, Hook = HookStats.GrapplingHook, HangJitterPx = j };
                    var move = new MoveToSim(g, sim, goal, HookHangRealTests.Kit(1), new PathOptions());
                    var o = move.Run(6000);
                    runs++;
                    if (o == MoveOutcome.Arrived) arrived++;
                    ticks += sim.Ticks;
                    shots += sim.HookShots;
                    if (move.Reason?.Contains("repeatedly") == true) repeatedly++;
                    hookEvents += move.Events.Count(e => e.Contains("Hook"));
                }
        output.WriteLine($"STATS starts {starts.Count} runs {runs} arrived {arrived} ticks {ticks} hook shots {shots} hook-step failures {hookEvents} ended (repeatedly) {repeatedly}");
    }
}
