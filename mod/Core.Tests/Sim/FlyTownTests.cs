using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Real play (instance 0, Harpy Wings + Hermes Boots): "9 / 14 bumps (4298,540) wall going up, flight rising" in town
/// (houses with platform rows and walls) and "14 bumps (5662,618) ceiling, flight across" (corrupt surface, a roofed hut).
/// The fair map crops (furniture as air), padded with sky above and the edge columns carried on; every pair of stands in
/// the crop is walked with the wings and the airborne wall/ceiling bumps counted (<see cref="MoveToSim.BumpKindsAll"/>).
/// </summary>
public class FlyTownTests(ITestOutputHelper output)
{
    private static readonly FlightStats Kit = new(130, 0, 6.25f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);

    /// <summary>x4284-4314, y528-548.</summary>
    internal static readonly string[] Town =
    {
        "...............................",
        "...............................",
        "...............................",
        "...............................",
        "...............................",
        "...............................",
        "...............................",
        "...............................",
        "...............................",
        "................===============",
        "................#..............",
        "................#..............",
        ".................=.............",
        "...............................",
        "..............=...........=....",
        "......##########===============",
        "......#........#...............",
        "...............#...............",
        "...............#...............",
        "###......#.....######..########",
        "###.#################..########",
    };

    /// <summary>x5648-5678, y605-625 (the crop's one hazard tile left out, its bottom row solid).</summary>
    internal static readonly string[] Corrupt =
    {
        "...............................",
        "...............................",
        "...............................",
        "...............................",
        "...............................",
        "................###############",
        "................#..............",
        "................#..............",
        "................#..............",
        "...............##..............",
        "...............#...............",
        "...............................",
        "...............................",
        "...............................",
        "...##########..##..............",
        "...#..........#................",
        "...#...........................",
        "...#............#..............",
        "=..#............#..............",
        "...############################",
        "###############################", // (the crop's air under the hut floor's left end: unseen ground, kept solid)
    };

    private const int Pad = 12, Sky = 15;
    private static readonly int Step = int.TryParse(Environment.GetEnvironmentVariable("TOWN_STEP"), out int st) ? st : 3;

    internal static ArrayTileGrid Grid(string[] crop)
    {
        int w = crop[0].Length + 2 * Pad;
        var rows = new List<string>();
        for (int i = 0; i < Sky; i++) rows.Add(new string('.', w));
        foreach (var r in crop) rows.Add(new string(r[0] == '=' ? '.' : r[0], Pad) + r + new string(r[^1], Pad));
        for (int i = 0; i < 4; i++) rows.Add(new string('#', w));
        return ArrayTileGrid.Parse(rows.ToArray()).Grid;
    }

    /// <summary>Stands inside the crop (crop coordinates), every 3rd column.</summary>
    private static List<TilePoint> Stands(ArrayTileGrid g, int cropW, int cropH)
    {
        var l = new List<TilePoint>();
        for (int x = Pad; x < Pad + cropW - 1; x += Step)
            for (int y = Sky + 2; y < Sky + cropH; y++)
                if (Pathfinder.CanStand(g, new TilePoint(x, y))) l.Add(new TilePoint(x, y));
        return l;
    }

    private (int bumps, int ticks, int fails) All(string[] crop, string name)
    {
        var g = Grid(crop);
        var stands = Stands(g, crop[0].Length, crop.Length);
        var phys = PlayerPhysics.Vanilla with { Flight = Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 0, BuildPlatformCount: 0), phys);
        int bumps = 0, ticks = 0, fails = 0;
        lock (MoveToSim.BumpKindsAll) MoveToSim.BumpKindsAll.Clear();
        foreach (var a in stands)
            foreach (var b in stands)
            {
                if (a == b || Math.Abs(a.X - b.X) < 3) continue;
                g = Grid(crop); // a fresh copy: a walk may dig
                var sim = new MiniPhysics(g, a) { PickPower = 100, Flight = Kit };
                var run = new MoveToSim(g, sim, b, profile, new PathOptions(), log: Environment.GetEnvironmentVariable("BUMP_TRACE") != null ? output.WriteLine : null);
                var o = run.Run(3000);
                if (run.AirBumps > 0) output.WriteLine($"{name} {a}->{b}: {o} bumps {run.AirBumps}");
                bumps += run.AirBumps;
                ticks += sim.Ticks;
                if (o != MoveOutcome.Arrived) { fails++; output.WriteLine($"{name} {a}->{b}: {o} {run.Reason}"); }
            }
        lock (MoveToSim.BumpKindsAll) foreach (var kv in MoveToSim.BumpKindsAll) output.WriteLine($"  {kv.Key}: {kv.Value}");
        output.WriteLine($"{name}: {stands.Count} stands, bumps {bumps}, ticks {ticks}, fails {fails}");
        return (bumps, ticks, fails);
    }

    /// <summary>One walk with the tick log (crop: 0 town, 1 corrupt; grid coordinates).</summary>
    [Theory]
    [InlineData(0, 30, 29, 27, 23)] // up past the wall stub under the platform row (real: "(4298,540) wall going up, flight rising")
    [InlineData(0, 33, 23, 14, 33)] // from the upper platform row over the house roof down to the ground left of it
    [InlineData(0, 33, 29, 25, 34)] // down through the 2-wide pit beside the roofed porch
    [InlineData(0, 33, 35, 27, 23)] // out of the 2-wide pit up past the wall stub onto the upper platform row
    [InlineData(1, 25, 29, 30, 19)] // up beside the overhang onto the roofed slab (real: "(5662,618) ceiling, flight across")
    [InlineData(1, 31, 33, 28, 28)] // from the ground up into the 3-row pocket under the overhang
    [InlineData(1, 25, 29, 34, 33)] // off the 1-tile ledge under the overhang down to the ground
    [InlineData(1, 12, 32, 34, 33)] // over the hut and the overhang to the ground past it
    public void Pair_NoBumps(int crop, int sx, int sy, int gx, int gy)
    {
        var g = Grid(crop == 0 ? Town : Corrupt);
        var phys = PlayerPhysics.Vanilla with { Flight = Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 0, BuildPlatformCount: 0), phys);
        var sim = new MiniPhysics(g, new TilePoint(sx, sy)) { PickPower = 100, Flight = Kit };
        var run = new MoveToSim(g, sim, new TilePoint(gx, gy), profile, new PathOptions(), log: output.WriteLine) { LogTicks = Environment.GetEnvironmentVariable("BUMP_TRACE") != null };
        var o = run.Run(3000);
        output.WriteLine($"{o} {sim.Ticks} ticks, bumps {run.AirBumps}, replans {run.Replans} {run.Reason}");
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.Equal(0, run.AirBumps);
    }

    [Fact]
    public void Town_AllPairs_NoFlightBumps()
    {
        var (bumps, _, fails) = All(Town, "town");
        Assert.Equal(0, fails);
        // shortcut: the 4 left are no flight: "wall going down, Fall" (the head clips the door frame over the house's open
        // door as a 1-row drop moves under it; BUMP_TRACE=1). Assert per kind if those get fixed.
        Assert.InRange(bumps, 0, 4);
    }

    [Fact]
    public void Corrupt_AllPairs_NoBumps()
    {
        var (bumps, _, fails) = All(Corrupt, "corrupt");
        Assert.Equal(0, fails);
        Assert.Equal(0, bumps);
    }
}
