using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Seen in play (instance 0, 2026-12-07, walking home east through the Hallow at night with wings and a Picksaw, no
/// torches): move_to got stuck at "Jump at (2459,475)" in a dug pocket near (2449,489): 3 failed move_to, 20 full stops
/// (18 before Dig), 46 ceiling bumps in flight. Fixture (Fixtures/RealTerrain/hallow_dug_pocket.txt, origin 2425,455):
/// the fair-vision crop after it; '?' = never seen, unlit rock (the truth here is solid). The player feels only the tiles
/// touching the body, and forgets them once it moves on (FogGrid radius 1, persist false: the dark). A guard: the sim
/// walks these out; the in-game failure (wing flights planned through the unseen blob) reproduces in the engine
/// (scenario 330-hallow-walk-dug-pocket).
/// </summary>
public class HallowDugPocketTests(ITestOutputHelper output)
{
    private const int OX = 2425, OY = 455 - Sky, Sky = 12, East = 30;
    private static TilePoint P(int x, int y) => new(x - OX, y - OY);
    private static readonly FlightStats Wings = new(130, 0, 6.25f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);

    private static (ArrayTileGrid Truth, bool[,] Known) World()
    {
        var crop = RealTerrainFuzzTests.Rows("hallow_dug_pocket");
        int w = crop[0].Length + East;
        var rows = new List<string>();
        for (int i = 0; i < Sky; i++) rows.Add(new string('.', w));
        for (int r = 0; r < crop.Length; r++)
            rows.Add(crop[r].Replace('?', '#') + new string(455 + r >= 485 ? '#' : '.', East)); // east of the crop: a guess
        for (int i = 0; i < 6; i++) rows.Add(new string('#', w)); // unseen rock under the crop
        var g = ArrayTileGrid.Parse(rows.ToArray()).Grid;
        var known = new bool[g.Width, g.Height];
        for (int y = 0; y < g.Height; y++)
            for (int x = 0; x < g.Width; x++)
                known[x, y] = y < Sky || (y - Sky < crop.Length && (x >= crop[0].Length || crop[y - Sky][x] != '?'));
        return (g, known);
    }

    [Theory]
    [InlineData(2451, 494, 2500, 484)]
    [InlineData(2451, 494, 2452, 454)]
    [InlineData(2440, 494, 2452, 454)]
    [InlineData(2451, 494, 2440, 454)]
    [InlineData(2440, 494, 2510, 484)]
    public void Walk_GetsOut(int sx, int sy, int gx, int gy)
    {
        var (g, known) = World();
        var fog = new FogGrid(g, known, radius: 1, persist: false);
        var start = P(sx, sy);
        var sim = new MiniPhysics(g, start) { PickPower = 210, Flight = Wings };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 210, BuildItemCount: 0, BuildPlatformCount: 0), PlayerPhysics.Vanilla with { Flight = Wings });
        int stops0 = MoveToSim.StopsAll;
        var run = new MoveToSim(g, sim, P(gx, gy), profile, new PathOptions(), log: Environment.GetEnvironmentVariable("POCKET_TRACE") != null ? output.WriteLine : null, fog: fog);
        var o = run.Run(60 * 120);
        var at = sim.StandingTile;
        output.WriteLine($"({sx},{sy})->({gx},{gy}): {o} {run.Reason} at ({at.X + OX},{at.Y + OY}) ticks {sim.Ticks} bumps {run.AirBumps} plans {run.Plans} replans {run.Replans} failed {run.FailedPlans} stops {MoveToSim.StopsAll - stops0}");
        foreach (var e in run.Events.Take(30)) output.WriteLine("  " + e);
        Assert.Equal(MoveOutcome.Arrived, o);
    }
}
