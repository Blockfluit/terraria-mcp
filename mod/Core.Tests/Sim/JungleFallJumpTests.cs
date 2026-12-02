using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Instance 0 (Underground Jungle caves near Plantera's Bulb, Fixtures/RealTerrain/jungle_falljump.txt): "move_to: 41
/// full stops mid-path (38.7 per minute of walking; mostly Fall→Jump 18, Fall 12)". User: "when it jumps it knows where
/// it lands; it stops there a fraction of a second". Walks between far apart stands of the capture, counting the play
/// metric's full stops (<see cref="MoveToSim.StopsAll"/>), with the real kit's movement (or vanilla).
/// Measured (60 trips, 2026-12-02): kit 47.4 stops/min, vanilla 40.0. Most stops are landings on narrow stands (a
/// one-block mud pillar in a pool, a lone half block) right before a precise jump: letting those landings keep speed
/// (landing windows over water-side stands) only moved each stop to the next stand (vanilla 40 → 51/min); counting a
/// 1-row Fall as a walk in FlowRun saved 3 of ~110 stops here but added 1-2 per run in the engine (205-jungle-falljump-real).
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class JungleFallJumpTests(ITestOutputHelper output)
{
    public const int OX = 5990, OY = 995;
    private static TilePoint P(int x, int y) => new(x - OX, y - OY);

    /// <summary>The real kit's movement: Harpy Wings (100 flight ticks, 6.25 px/tick in the air) and Hermes Boots
    /// (6 px/tick sprint), as ProfileBuilder.Flight reads them.</summary>
    private static readonly FlightStats Kit = new(100, 0, 6.25f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);

    private static readonly bool Vanilla = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("JUNGLE_VANILLA"));
    private static PlayerPhysics Phys => Vanilla ? PlayerPhysics.Vanilla : PlayerPhysics.Vanilla with { Flight = Kit };

    private static MovementProfile Profile() =>
        JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 200, BuildPlatformCount: 60), Phys);

    /// <summary>Seeded pairs of stands at least 20 tiles apart, there and back.</summary>
    private static List<(TilePoint A, TilePoint B)> Trips(ArrayTileGrid g)
    {
        var stands = new List<TilePoint>();
        for (int y = 3; y < g.Height - 1; y++)
            for (int x = 1; x < g.Width - 2; x++)
                if (RealTerrainFuzzTests.Standable(g, new TilePoint(x, y))) stands.Add(new TilePoint(x, y));
        var rnd = new Random(7);
        var trips = new List<(TilePoint, TilePoint)>();
        while (trips.Count < 60)
        {
            var a = stands[rnd.Next(stands.Count)];
            var b = stands[rnd.Next(stands.Count)];
            if (Math.Abs(a.X - b.X) >= 20) trips.Add((a, b));
        }
        return trips;
    }

    [Fact]
    public void Walks_FlowThroughLandings()
    {
        // A measurement (~30 s), not a gate: JUNGLE_WALKS=1 [JUNGLE_VANILLA=1] [JUNGLE_TRIP=i] [STOP_TRACE=1].
        if (Environment.GetEnvironmentVariable("JUNGLE_WALKS") == null) return;
        var g = RealTerrainFuzzTests.Grid("jungle_falljump");
        MoveToSim.StopsAll = MoveToSim.PathTicksAll = 0;
        lock (MoveToSim.StopCausesAll) MoveToSim.StopCausesAll.Clear();
        int arrived = 0, ticks = 0, n = 0;
        var only = Environment.GetEnvironmentVariable("JUNGLE_TRIP");
        foreach (var (a, b) in Trips(g).Where((_, i) => only == null || i.ToString() == only))
        {
            g = RealTerrainFuzzTests.Grid("jungle_falljump"); // the walks dig and build: each starts on the capture
            int s0 = MoveToSim.StopsAll;
            var sim = new MiniPhysics(g, a) { Platforms = 60, Blocks = 200, PickPower = 100, Flight = Phys.Flight };
            var run = new MoveToSim(g, sim, b, Profile(), new PathOptions(), log: Environment.GetEnvironmentVariable("STOP_TRACE") != null ? output.WriteLine : null) { LogTicks = only != null };
            var o = run.Run(20000);
            n++;
            if (o == MoveOutcome.Arrived) { arrived++; ticks += sim.Ticks; }
            output.WriteLine($"({a.X + OX},{a.Y + OY}) -> ({b.X + OX},{b.Y + OY}): {o} {sim.Ticks} ticks, stops {MoveToSim.StopsAll - s0} {sim.Hurt}");
            Assert.Null(sim.Hurt);
        }
        double perMin = MoveToSim.StopsAll * 3600.0 / Math.Max(1, MoveToSim.PathTicksAll);
        output.WriteLine($"arrived {arrived}/{n} in {ticks} ticks; full stops {MoveToSim.StopsAll} in {MoveToSim.PathTicksAll} path ticks = {perMin:F1}/min; causes: "
                         + string.Join(", ", MoveToSim.StopCausesAll.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
    }
}
