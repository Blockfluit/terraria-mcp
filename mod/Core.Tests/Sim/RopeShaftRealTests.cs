using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Instance 0, the old segmented shafts at x4134-4144 (Fixtures/RealTerrain/rope_shaft_real.txt: rows 1400-1520 real
/// fair-vision tiles with inferred ropes, the rest reconstructed): move_to down to (4133,2176) failed "couldn't grab the
/// rope in column 4142" from the stand (4141,1418) on the shaft's lip, stopped on every platform of a platform stack, and
/// re-chose a failing rope ride nine times.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class RopeShaftRealTests(ITestOutputHelper output)
{
    public const int OX = 4110, OY = 1400;
    internal static TilePoint P(int x, int y) => new(x - OX, y - OY);
    internal static string W(TilePoint p) => $"({p.X + OX},{p.Y + OY})";
    internal static ArrayTileGrid Grid() => RealTerrainFuzzTests.Grid("rope_shaft_real");

    internal static MovementProfile Profile() =>
        JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 260, BuildPlatformCount: 60, RopeCount: Ropes), PlayerPhysics.Vanilla);

    /// <summary>Rope carried (the real bot had ~739).</summary>
    public const int Ropes = 300;

    private (MoveOutcome Outcome, MoveToSim Run, MiniPhysics Sim) Walk(TilePoint start, TilePoint goal, int ticks = 40000)
    {
        var g = Grid();
        var sim = new MiniPhysics(g, start) { Platforms = 60, Blocks = 200, PickPower = 100, Ropes = Ropes };
        var run = new MoveToSim(g, sim, goal, Profile(), new PathOptions(), log: s => output.WriteLine(s)) { LogTicks = Environment.GetEnvironmentVariable("SIM_TICKS") != null };
        var outcome = run.Run(ticks);
        output.WriteLine($"{W(start)} -> {W(goal)}: {outcome}: {run.Reason}; at {W(sim.StandingTile)} hurt {sim.Hurt} ticks {sim.Ticks} plans {run.Plans} replans {run.Replans}");
        foreach (var e in run.Events) output.WriteLine("  " + e);
        return (outcome, run, sim);
    }

    /// <summary>The fixture with the rope in column 4142 starting at row <paramref name="top"/> instead (the capture had no
    /// rope glyphs: every plausible top of the rope hung from the lip).</summary>
    internal static ArrayTileGrid GridRopeTop(int top)
    {
        var g = Grid();
        for (int y = 1410; y < 1419; y++)
            if (g.Get(4142 - OX, y - OY).Rope || g.Get(4142 - OX, y - OY).Kind == TileKind.Air)
                g.Set(4142 - OX, y - OY, y >= top ? new TileInfo(TileKind.Air, Occupied: true, Rope: true) : new TileInfo(TileKind.Air));
        return g;
    }

    [Theory]
    [InlineData(1414)]
    [InlineData(1415)]
    [InlineData(1416)]
    [InlineData(1417)]
    [InlineData(1418)]
    [InlineData(1419)]
    public void FromTheLip_AnyRopeTop_GoesDown(int top)
    {
        var g = GridRopeTop(top);
        var sim = new MiniPhysics(g, P(4141, 1418)) { Platforms = 60, Blocks = 200, PickPower = 100, Ropes = Ropes };
        var run = new MoveToSim(g, sim, P(4142, 1482), Profile(), new PathOptions(), log: s => output.WriteLine(s)) { LogTicks = Environment.GetEnvironmentVariable("SIM_TICKS") != null };
        var o = run.Run(20000);
        output.WriteLine($"top {top}: {o}: {run.Reason}; at {W(sim.StandingTile)} hurt {sim.Hurt}");
        Assert.Null(sim.Hurt);
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.DoesNotContain(run.Events, e => e.Contains("stuck"));
    }

    [Theory]
    [InlineData(4142, 1482)]
    [InlineData(4142, 1450)]
    [InlineData(4141, 1450)]
    [InlineData(4143, 1448)]
    public void FromTheLip_ClimbsDownTheRope(int gx, int gy)
    {
        var (o, _, sim) = Walk(P(4141, 1418), P(gx, gy));
        Assert.Null(sim.Hurt);
        Assert.Equal(MoveOutcome.Arrived, o);
    }

    public static IEnumerable<object[]> Trips() => new[]
    {
        new object[] { "top-bottom", 4141, 1418, 4133, 2176 },
        new object[] { "plat-stack-bottom", 4135, 1508, 4133, 2176 },
        new object[] { "waypoint-bottom", 4138, 1577, 4133, 2176 },
        new object[] { "waypoint-ride", 4138, 1577, 4136, 1668 },
        new object[] { "bottom-top", 4133, 2176, 4141, 1418 },
        new object[] { "ride-up", 4136, 1668, 4138, 1577 },
    };

    [Theory]
    [MemberData(nameof(Trips))]
    public void LongTrip_Arrives_Unhurt(string name, int sx, int sy, int gx, int gy)
    {
        int stops0 = MoveToSim.StopsAll;
        var (o, run, sim) = Walk(P(sx, sy), P(gx, gy), 60000);
        output.WriteLine($"{name}: {o} in {sim.Ticks} ticks ({sim.Ticks / 60.0:F1} s), stops {MoveToSim.StopsAll - stops0}, rope ticks {sim.RopeTicks}");
        Assert.Null(sim.Hurt);
        Assert.Equal(MoveOutcome.Arrived, o);
        // No stuck steps: every grab, ride, gap fill and exit worked the first time.
        Assert.DoesNotContain(run.Events, e => e.Contains("stuck"));
        // No fall rescue (grapple / rope catch) would have taken a planned fall from the walk (instance 0, session 15:
        // the hook pulled the body back up at (4131,2040) and (4113,2103) on this descent).
        Assert.Equal(0, run.Rescues);
    }

    /// <summary>Instance 0: "move_to: 125-179 full stops mid-path (~182 per minute of walking; mostly DropThrough 84-106,
    /// DropThrough→Fall 45)" in the shaft whose column x4135 holds a platform in every row (left by older descents): one
    /// DropThrough step per row. Vanilla lands on each platform even with Down held (measured: ~10 ticks a row from rest);
    /// the walk keeps Down held through the stack (no wait on each landing) and the landings are not "full stops".</summary>
    [Fact]
    public void PlatformStack_OneFallNotAStopPerRow()
    {
        int stops0 = MoveToSim.StopsAll;
        var (o, run, sim) = Walk(P(4135, 1508), P(4135, 1559), 6000);
        int stops = MoveToSim.StopsAll - stops0;
        output.WriteLine($"stops {stops} ticks {sim.Ticks} down ticks {sim.DownTicks}");
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.Null(sim.Hurt);
        Assert.Equal(0, stops);
        Assert.InRange(sim.Ticks, 0, 51 * 11); // the physical floor is ~10 ticks a row
        Assert.DoesNotContain(run.Events, e => e.Contains("stuck"));
    }

    /// <summary>move_to's express from the lip: the long ride RopeExpress picks there (column 4142), driven in the sim.</summary>
    [Fact]
    public void Express_FromTheLip_GrabsAndRides()
    {
        var g = Grid();
        var here = P(4141, 1418);
        var ride = RopeExpress.Pick(g, here, P(4133, 2176), FallBreak.SafeFallRows(0), Ropes);
        Assert.NotNull(ride);
        output.WriteLine($"ride col {ride!.Col + OX} hang {ride.Hang + OX} feet {ride.HangFeet + OY} exit {W(ride.Exit)}");
        var sim = new MiniPhysics(g, here) { Ropes = Ropes };
        var rr = new RopeRide(ride.Col, ride.Hang, ride.HangFeet, ride.Exit) { SafeFall = FallBreak.SafeFallRows(0), RopeItems = Ropes };
        RideStatus st = RideStatus.Running;
        for (int t = 0; t < 3000 && st == RideStatus.Running; t++)
        {
            var intent = default(ControlIntent);
            st = rr.Tick(sim.Kinematics, g, ref intent);
            if (Environment.GetEnvironmentVariable("SIM_TICKS") != null) output.WriteLine($"{sim} {rr.Phase} U{intent.Up} D{intent.Down} L{intent.Left} R{intent.Right} J{intent.Jump}");
            sim.Step(intent, rr.WantsRope ? SimTool.Rope : SimTool.None);
        }
        output.WriteLine($"{st} {rr.Failure} at {W(sim.StandingTile)} hurt {sim.Hurt}");
        Assert.Equal(RideStatus.Arrived, st);
        Assert.Null(sim.Hurt);
    }
}
