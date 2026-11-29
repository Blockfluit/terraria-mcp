using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Fourth drowning (instance 0, Underground Jungle, fixture drown_jungle_shaft): explore down 500 from the bottom of an
/// old 2-wide shaft drowned at the bottom of a pit flooded 23 rows under a lake's surface (full life, no damage). The
/// surfacing reflex looked for air stands only within <see cref="AirEscape.Radius"/> (20): none, so it jumped in place
/// until the player drowned. Vanilla without Flippers can't swim up (measured on a test instance: a held water jump
/// rises 8.2 tiles, tapping 2.7, and a jump never restarts before the feet are back on the bottom).
/// </summary>
public class DeepWaterColumnTests(ITestOutputHelper output)
{
    private static MovementProfile Escape(int builds = 100) =>
        JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: builds, MaxSubmergedSteps: BreathMath.MaxSteps), PlayerPhysics.Vanilla);

    /// <summary>Rock; a 2-wide shaft x 30..31 open from row 0, dry rows 0..10, water 11..45 (35 rows); optionally a
    /// wider flooded pit x pitX1..pitX2 rows 20..45 under it.</summary>
    internal static ArrayTileGrid Column(int pitX1 = 30, int pitX2 = 31)
    {
        var (g, _) = new GridBuilder(60, 52).Fill(0, 0, 59, 51, '#').Fill(20, 0, 40, 0, '.')
            .Fill(30, 0, 31, 45, '.').Fill(30, 11, 31, 45, '~').Fill(pitX1, 20, pitX2, 45, '~').Parse();
        return g;
    }

    private PathResult Find(ArrayTileGrid g, TilePoint s, HashSet<TilePoint> stands, MovementProfile p)
    {
        var goal = AirEscape.Nearest(stands, s)!.Value;
        var r = Pathfinder.FindPath(g, s, goal, p, new PathOptions(AllowDig: true, GoalTolerance: 0, GoalSet: stands));
        output.WriteLine($"{goal} {r.Success} {r.FailureReason} " + string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{st.WorkTile}")));
        return r;
    }

    [Theory]
    [InlineData(30, 31)]
    [InlineData(26, 36)]
    public void BottomOfADeepColumn_AirStandsFarAbove_AreFound(int x1, int x2)
    {
        var g = Column(x1, x2);
        var body = new TilePoint(30, 45);
        Assert.False(SurfaceDirection.Choose(g, body, canSwim: false, startIsAir: false).Found);
        Assert.Empty(AirEscape.Stands(g, body)); // what drowned it: nothing within Radius
        var stands = AirEscape.StandsNear(g, body);
        Assert.NotEmpty(stands);
        Assert.All(stands, s => Assert.False(SurfaceDirection.HeadInLiquid(g, s)));
    }

    [Theory]
    [InlineData(30, 31)]
    [InlineData(26, 36)]
    public void BottomOfADeepColumn_WalkOut_IsPlanned(int x1, int x2)
    {
        var g = Column(x1, x2);
        var body = new TilePoint(30, 45);
        var r = Find(g, body, AirEscape.StandsNear(g, body), Escape());
        Assert.True(r.Success, r.FailureReason);
        Assert.False(SurfaceDirection.HeadInLiquid(g, r.Steps[^1].Pos));
    }

    [Fact]
    public void UnseenRowsInsideAFloodedColumn_AreWater()
    {
        // Column 0: water rows 0..3, unseen 4..8, water 9..12. Column 1: water, unseen, rock. Column 2: air above.
        TileKind K(int x, int y) => x switch
        {
            0 => y is >= 4 and <= 8 ? TileKind.Unknown : TileKind.Water,
            1 => y <= 3 ? TileKind.Water : y <= 8 ? TileKind.Unknown : TileKind.Solid,
            _ => y <= 3 ? TileKind.Air : y <= 8 ? TileKind.Unknown : TileKind.Water,
        };
        Assert.Equal(TileKind.Water, UnseenLiquid.Between(K, 0, 6));
        Assert.Null(UnseenLiquid.Between(K, 1, 6)); // rock under the gap: may be a dry cave
        Assert.Null(UnseenLiquid.Between(K, 2, 6)); // air over it: not a flooded column
        Assert.Null(UnseenLiquid.Between(K, 0, 6, reach: 1));
    }

    /// <summary>Floor row 10 over rock, a 2-wide hole at x 14..15 flooded from row 10 down to row 30: a jump over it
    /// that falls short sinks 20 rows (no way up but building).</summary>
    [Fact]
    public void GapOverDeepWater_IsBridgedRatherThanJumped()
    {
        var (g, _) = new GridBuilder(30, 34).Fill(0, 10, 29, 33, '#').Fill(14, 10, 15, 30, '~').Parse();
        var p = JumpModel.Apply(new MovementProfile(BuildItemCount: 50), PlayerPhysics.Vanilla);
        var r = Pathfinder.FindPath(g, new TilePoint(5, 9), new TilePoint(24, 9), p, new PathOptions(AllowDig: false));
        output.WriteLine($"{r.Success} " + string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}")));
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(r.Steps, st => st.Kind == MoveKind.BuildPlatform);
        // Without platforms the jump stays possible.
        var r2 = Pathfinder.FindPath(g, new TilePoint(5, 9), new TilePoint(24, 9), p with { BuildItemCount = 0 }, new PathOptions(AllowDig: false));
        Assert.True(r2.Success, r2.FailureReason);
    }

    /// <summary>The walk out in the MiniPhysics sim (water jumps off each new platform, 8 tiles held at most, no jump
    /// mid-water): from the bottom of the 35-row flooded shaft it reaches the dry top well within vanilla's breath
    /// (200 x 7 ticks), with the 80 % the reflex starts at when trapped.</summary>
    [Fact]
    public void Sim_ClimbsOutOfTheDeepColumn_WithinBreath()
    {
        var g = Column();
        var body = new TilePoint(30, 45);
        var stands = AirEscape.StandsNear(g, body);
        var goal = AirEscape.Nearest(stands, body)!.Value;
        var sim = new MiniPhysics(g, body) { PickPower = 100, Platforms = 100 };
        var move = new MoveToSim(g, sim, goal, Escape(), new PathOptions(GoalTolerance: 0, GoalSet: stands, DigUnknown: true),
            tolerance: 0, log: output.WriteLine);
        var outcome = move.Run(4000);
        output.WriteLine($"{outcome}: {move.Reason} after {sim.Ticks} ticks, placed {sim.Placed.Count}");
        Assert.Equal(MoveOutcome.Arrived, outcome);
        Assert.True(sim.Ticks < 0.8 * BreathMath.VanillaBreathMax * BreathMath.VanillaTicksPerBreath, $"{sim.Ticks} ticks");
    }
}
