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
/// Winged jumps (2026-12-02, docs/flight.md): 36247 → 27901 ticks, platforms 343 → 66, flight ticks 2832 → 2172, airborne
/// stretches more than 6 tiles above both ends 126 → 0; full stops 120 → 160 (each flight lands before the next jump).
/// Chained flights (landings keep the speed into the next winged jump): full stops 160 → 118, ticks 27901 → 27781.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class JungleFallJumpTests(ITestOutputHelper output)
{
    public const int OX = 5990, OY = 995;
    private static TilePoint P(int x, int y) => new(x - OX, y - OY);

    /// <summary>The real kit's movement: Harpy Wings (130 flight ticks, measured in the engine, 6.25 px/tick in the air) and Hermes Boots
    /// (6 px/tick sprint), as ProfileBuilder.Flight reads them.</summary>
    private static readonly FlightStats Kit = new(130, 0, 6.25f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);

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
        // JUNGLE_FIXTURE=desert_surface ...: the same walks on another capture.
        var fixture = Environment.GetEnvironmentVariable("JUNGLE_FIXTURE") ?? "jungle_falljump";
        var g = RealTerrainFuzzTests.Grid(fixture);
        MoveToSim.StopsAll = MoveToSim.PathTicksAll = MoveToSim.OvershootsAll = MoveToSim.AirBumpsAll = 0;
        lock (MoveToSim.BumpKindsAll) MoveToSim.BumpKindsAll.Clear();
        int flight = 0, platforms = 0, air = 0, flips = 0, replans = 0, switches = 0, hurt = 0;
        lock (MoveToSim.StopCausesAll) MoveToSim.StopCausesAll.Clear();
        int arrived = 0, ticks = 0, n = 0;
        var only = Environment.GetEnvironmentVariable("JUNGLE_TRIP");
        foreach (var (a, b) in Trips(g).Where((_, i) => only == null || i.ToString() == only))
        {
            g = RealTerrainFuzzTests.Grid(fixture); // the walks dig and build: each starts on the capture
            int s0 = MoveToSim.StopsAll;
            var sim = new MiniPhysics(g, a) { Platforms = 60, Blocks = 200, PickPower = 100, Flight = Phys.Flight };
            // JUNGLE_FOG=1: only what the player has seen (a 10-tile square around it, and the goal's), so the walks replan as they learn.
            var fog = Environment.GetEnvironmentVariable("JUNGLE_FOG") != null ? new FogGrid(g, new bool[g.Width, g.Height]) : null;
            fog?.Reveal(b); // the goal was seen
            var run = new MoveToSim(g, sim, b, Profile(), new PathOptions(), log: Environment.GetEnvironmentVariable("STOP_TRACE") != null ? output.WriteLine : null, fog: fog) { LogTicks = only != null || Environment.GetEnvironmentVariable("LOGALL") != null };
            var o = run.Run(20000);
            n++;
            if (o == MoveOutcome.Arrived) { arrived++; ticks += sim.Ticks; }
            flight += sim.FlightTicks;
            platforms += 60 - sim.Platforms;
            air += run.AirTicks;
            flips += run.AirFlips;
            replans += run.Replans;
            switches += run.Switches;
            output.WriteLine($"({a.X + OX},{a.Y + OY}) -> ({b.X + OX},{b.Y + OY}): {o} {sim.Ticks} ticks, stops {MoveToSim.StopsAll - s0} {sim.Hurt}");
            if (fog == null) Assert.Null(sim.Hurt);
            else if (sim.Hurt != null) hurt++;
        }
        double perMin = MoveToSim.StopsAll * 3600.0 / Math.Max(1, MoveToSim.PathTicksAll);
        output.WriteLine($"arrived {arrived}/{n} in {ticks} ticks; full stops {MoveToSim.StopsAll} in {MoveToSim.PathTicksAll} path ticks = {perMin:F1}/min; flight ticks {flight}, platforms {platforms}, overshoots {MoveToSim.OvershootsAll}, air bumps {MoveToSim.AirBumpsAll}, air flips {flips} in {air} air ticks, replans {replans}, switches {switches}, hurt {hurt}; causes: "
                         + string.Join(", ", MoveToSim.StopCausesAll.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
        output.WriteLine("bumps: " + string.Join("; ", MoveToSim.BumpKindsAll.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
    }
}
