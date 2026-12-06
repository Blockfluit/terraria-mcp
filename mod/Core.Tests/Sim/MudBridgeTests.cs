using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Instance 0 (jungle edge east of town, Fixtures/RealTerrain/mud_bridge_real.txt, origin 5830,565): move_to east over a
/// mud bridge (row 578, x5838-5872) with Jungle thorns on and above it failed "path changed at Jump (5861,577)
/// (repeatedly)" in 3 sessions (also at Jump (5879,589) and (5873,584)).
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class MudBridgeTests(ITestOutputHelper output)
{
    public const int OX = 5830, OY = 565;

    /// <summary>The real kit: Harpy Wings, Hermes Boots (as JungleFallJumpTests).</summary>
    internal static readonly FlightStats Kit = new(130, 0, 6.25f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);

    /// <summary>A real crop at its real coordinates (origin from the first comment line: "# origin x=.. y=..").</summary>
    /// <param name="cheapThorns">Thorns as the mod reads them when their touch is cheap (HotRisk.ThornsCheap): passable
    /// air that keeps the Thorns flag.</param>
    internal static ArrayTileGrid Fixture(string name = "mud_bridge_real", bool cheapThorns = false)
    {
        var head = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "RealTerrain", name + ".txt")).First();
        var m = System.Text.RegularExpressions.Regex.Match(head, @"x=(\d+) y=(\d+)");
        var (g, _) = ArrayTileGrid.Parse(RealTerrainFuzzTests.Rows(name));
        var tiles = new TileInfo[g.Width, g.Height];
        for (int y = 0; y < g.Height; y++)
            for (int x = 0; x < g.Width; x++)
                tiles[x, y] = g.Get(x, y) is { Thorns: true } t && cheapThorns ? t with { Kind = TileKind.Air, Glyph = 't' } : g.Get(x, y);
        return new ArrayTileGrid(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), tiles);
    }

    private (MoveOutcome, MoveToSim, MiniPhysics) Walk(TilePoint a, TilePoint b, bool vanilla = false, string fixture = "mud_bridge_real")
    {
        var g = Fixture(fixture);
        var phys = vanilla ? PlayerPhysics.Vanilla : PlayerPhysics.Vanilla with { Flight = Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 210, BuildItemCount: 200, BuildPlatformCount: 0), phys);
        var sim = new MiniPhysics(g, a) { Platforms = 0, Blocks = 200, PickPower = 210, Flight = phys.Flight };
        var run = new MoveToSim(g, sim, b, profile, new PathOptions(), log: output.WriteLine) { LogTicks = Environment.GetEnvironmentVariable("LOGALL") != null };
        var o = run.Run(6000);
        output.WriteLine($"({a.X},{a.Y}) -> ({b.X},{b.Y}): {o} {run.Reason} ticks {sim.Ticks} replans {run.Replans} hurt {sim.Hurt}");
        foreach (var e in run.Events) output.WriteLine("  " + e);
        return (o, run, sim);
    }

    /// <summary>Cause: the planner (JumpModel's winged reach) flies a jump at a crossing level equal to its ceiling (here
    /// the thorns at y573 cap the head: feet no higher than y576, one row over the bridge), but the follower's FlyLevel
    /// wanted the level strictly under the ceiling, found none and hopped instead: a 1.7-tile hop from a standstill landed
    /// two tiles on, "path changed at Jump", replanned the same jump, repeatedly.</summary>
    [Theory]
    [InlineData(5833, 579, 5885, 589)] // from the ground west of the bridge, over it and down to the slab
    [InlineData(5845, 577, 5885, 589)] // was: 5 x "path changed at Jump (5875,596)", failed
    [InlineData(5861, 577, 5890, 589)]
    [InlineData(5873, 584, 5890, 589)]
    public void AcrossTheThornyBridge_FliesUnderTheThorns(int ax, int ay, int bx, int by)
    {
        var (o, run, _) = Walk(new TilePoint(ax, ay), new TilePoint(bx, by));
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.DoesNotContain(run.Events, e => e.StartsWith("path changed"));
    }

    /// <summary>Thorns at (5710,605) beside the rise of a winged jump over a mud pillar (5708,616) -> (5727,616): the
    /// follower capped the flight under them as under a spike ceiling (JumpPlatformCeiling), found no fly level and hopped
    /// ("path changed at Jump (5727,616) (repeatedly)" in instance 0, engine 294-thorns-5727-real); the planner flies the
    /// L over them (its box path checks the hazards, as FlyLevel does). Then the rise of 13 rows over a gap of 19 counted
    /// as no progress toward the target: "stuck at Jump" mid-flight.</summary>
    [Theory]
    [InlineData("thorns_5727_real", 5708, 616, 5727, 616)]
    [InlineData("thorns_5727_real", 5727, 616, 5708, 616)]
    [InlineData("thorns_5085_real", 5056, 541, 5085, 549)] // the thorn field: sim cuts thorns with the pickaxe now
    [InlineData("thorns_5085_real", 5072, 543, 5085, 549)]
    [InlineData("thorns_5085_real", 5100, 543, 5085, 549)]
    [InlineData("thorns_5085_real", 5085, 549, 5056, 541)]
    public void OverThorns_FliesTheLWithoutReplans(string fixture, int ax, int ay, int bx, int by)
    {
        var (o, run, _) = Walk(new TilePoint(ax, ay), new TilePoint(bx, by), fixture: fixture);
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.Empty(run.Events);
    }

    [Theory]
    [InlineData(5743, 618)]
    [InlineData(5735, 620)]
    public void PastThePillar_NoStuckJumps(int bx, int by)
    {
        // (One landing a row high on the bump before (5730,617) still replans once: a landing-precision issue.)
        var (o, run, _) = Walk(new TilePoint(5708, 616), new TilePoint(bx, by), fixture: "thorns_5727_real");
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.DoesNotContain(run.Events, e => e.StartsWith("stuck") || e.Contains("player (5710,616)"));
    }
}
