using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in play (instance 0): mine_area dug a tunnel under a lake; then move_to went up through the water and the player
/// drowned ("the pathing ignored breath"). Reproduced in the engine (39-navwater-lake-tunnel-flood-30-surface): the
/// hole mined into the lake's floor and 30 rows of lake above it, a dry way out by the stairs at the tunnel's end; the
/// walk pillared up through the water on platforms, 3 rows a step, planned as 10 submerged steps (the cap is 11), and
/// came out with a quarter of its breath. Causes: submerged steps counted per step, not per tile or work; a replan
/// under water started with a fresh breath; water under half full in the head row (a pool's top cell, water streaming
/// into a hole) read as air; and nothing re-checked a followed path against water that flowed in after the plan.
/// </summary>
public class BreathRouteTests(ITestOutputHelper output)
{
    private static MovementProfile Kit(int builds = 200, int used = 0) =>
        JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: builds, BreathUsedSteps: used), PlayerPhysics.Vanilla);

    private void Log(PathResult r) =>
        output.WriteLine($"{r.Success} {r.FailureReason} sub {r.MaxSubmergedRun}: " + string.Join(" ", r.Steps.Select(s => $"{s.Kind}{s.Pos}")));

    /// <summary>A 2-wide column flooded <paramref name="depth"/> rows deep (its top open to air), walls unbreakable, the
    /// player at its bottom (S, in the water); the goal on the floor above, beside the column's top.</summary>
    private static (ArrayTileGrid, Dictionary<char, TilePoint>) Column(int depth)
    {
        int h = depth + 12;
        var (g, m) = new GridBuilder(24, h).Fill(0, 0, 23, h - 1, 'X')
            .Fill(1, 1, 22, 6, '.')                  // air above the floor row 7
            .Fill(10, 7, 11, 7 + depth - 1, '~')     // the flooded column
            .Put(10, 6 + depth, 'S').Put(16, 6, 'G').Parse();
        g.Set(10, 6 + depth, new TileInfo(TileKind.Water));
        return (g, m);
    }

    [Fact]
    public void LongDive_LosesToDiggingThroughTheWall()
    {
        // Two rooms split by a 9-wide diggable wall; under it a flooded U tunnel joins them (an ~11-step dive). Each step
        // further under water costs more (Pathfinder.SubmergedRunPenalty): the dry tunnel through the wall wins.
        var (g, m) = new GridBuilder(40, 14).Fill(0, 0, 39, 13, 'X')
            .Fill(1, 1, 38, 6, '.').Fill(13, 1, 24, 6, '#')   // rooms, the wall
            .Fill(10, 7, 11, 10, '~').Fill(10, 8, 27, 10, '~').Fill(26, 7, 27, 10, '~') // the U
            .Put(4, 6, 'S').Put(34, 6, 'G').Parse();
        var r = Pathfinder.FindPath(g, m['S'], m['G'], JumpModel.Apply(new MovementProfile(PickPower: 100, MaxSubmergedSteps: 30), PlayerPhysics.Vanilla), new PathOptions());
        Assert.True(r.Success, r.FailureReason);
        Assert.Equal(0, r.MaxSubmergedRun);
    }

    [Fact]
    public void BreathMath_UsedSteps_FromTheBreathLeft()
    {
        Assert.Equal(0, BreathMath.UsedSteps(200, 200, 7));
        Assert.Equal(0, BreathMath.UsedSteps(250, 200, 7));
        Assert.Equal(6, BreathMath.UsedSteps(90, 200, 7));   // 11 steps of full breath, 5 left at 45 %
        Assert.Equal(11, BreathMath.UsedSteps(0, 200, 7));
        Assert.Equal(1, BreathMath.StartRun(0, 11));
        Assert.Equal(6, BreathMath.StartRun(6, 11));
        Assert.Equal(9, BreathMath.StartRun(11, 11));       // always 2 steps left for the way out
    }

    /// <summary>The root cause of the engine reproduction: a pillar of platforms up a flooded column climbs 3 rows a
    /// step; counted per step, a 20-row climb fit the 11-step cap. Per tile (and the placing) it doesn't.</summary>
    [Fact]
    public void PlatformClimbUpAFloodedColumn_CountsEveryRow()
    {
        var (g, m) = Column(20);
        var r = Pathfinder.FindPath(g, m['S'], m['G'], Kit(), new());
        Log(r);
        Assert.False(r.Success);
        Assert.Contains("tiles underwater > breath", r.FailureReason);
        // Shallow enough: a jump off the bottom and a platform or two.
        (g, m) = Column(5);
        r = Pathfinder.FindPath(g, m['S'], m['G'], Kit(), new());
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.InRange(r.MaxSubmergedRun, 0, Kit().MaxSubmergedSteps);
    }

    /// <summary>A plan made with the head already under (a replan mid-dive) starts with what the breath used up.</summary>
    [Fact]
    public void ReplanUnderWater_StartsWithTheBreathUsed()
    {
        // A water tunnel 3 rows tall under a ceiling, the player in it 6 tiles from air on the right.
        var (g, m) = new GridBuilder(30, 10).Fill(0, 0, 29, 9, 'X').Fill(1, 4, 18, 6, '~').Fill(19, 1, 28, 6, '.')
            .Put(13, 6, 'S').Put(24, 6, 'G').Parse();
        g.Set(13, 6, new TileInfo(TileKind.Water)); // the marker cell is water too
        var full = Pathfinder.FindPath(g, m['S'], m['G'], Kit(builds: 0), new(AllowDig: false, AllowBuild: false));
        Log(full);
        Assert.True(full.Success, full.FailureReason);
        var low = Pathfinder.FindPath(g, m['S'], m['G'], Kit(builds: 0, used: 8), new(AllowDig: false, AllowBuild: false));
        Log(low);
        Assert.False(low.Success);
        Assert.Contains("breath", low.FailureReason);
    }

    /// <summary>Water under half full in the head row drowns (vanilla DrownCollision): a corridor whose top row holds
    /// a film of water is a dive, not a walk.</summary>
    [Fact]
    public void ThinWaterInTheHeadRow_IsUnderWater()
    {
        var b = new GridBuilder(40, 8).Fill(0, 0, 39, 7, 'X').Fill(1, 2, 38, 4, '.').Put(2, 4, 'S').Put(36, 4, 'G');
        var (dry, m) = b.Parse();
        Assert.True(Pathfinder.FindPath(dry, m['S'], m['G'], Kit(builds: 0), new(AllowDig: false, AllowBuild: false)).Success);
        var (wet, _) = b.Fill(6, 2, 33, 2, ',').Parse();
        var r = Pathfinder.FindPath(wet, m['S'], m['G'], Kit(builds: 0), new(AllowDig: false, AllowBuild: false));
        Log(r);
        Assert.False(r.Success);
        Assert.Contains("tiles underwater > breath", r.FailureReason);
        // The same film in the feet row is a puddle: walked through.
        var (puddle, _) = new GridBuilder(40, 8).Fill(0, 0, 39, 7, 'X').Fill(1, 2, 38, 4, '.').Fill(6, 4, 33, 4, ',').Parse();
        Assert.True(Pathfinder.FindPath(puddle, m['S'], m['G'], Kit(builds: 0), new(AllowDig: false, AllowBuild: false)).Success);
    }

    // ---- BreathWatch: the followed path re-checked on the live tiles -------------------------------------------------

    /// <summary>The tunnel under the lake: planned dry, then the lake floor is opened and the tunnel floods; the path
    /// being followed now keeps the head under for its whole length.</summary>
    [Fact]
    public void Watch_PathThatFloodedAfterPlanning_IsCaught()
    {
        var b = new GridBuilder(60, 10).Fill(0, 0, 59, 9, 'X').Fill(1, 4, 58, 6, '.').Put(2, 6, 'S').Put(56, 6, 'G');
        var (g, m) = b.Parse();
        var r = Pathfinder.FindPath(g, m['S'], m['G'], Kit(builds: 0), new(AllowDig: false, AllowBuild: false));
        Assert.True(r.Success, r.FailureReason);
        Assert.Null(BreathWatch.Check(g, m['S'], r.Steps, Kit().MaxSubmergedSteps, 0));
        var (flooded, _) = b.Fill(10, 4, 50, 6, '~').Parse();
        var bs = BreathWatch.Check(flooded, m['S'], r.Steps, Kit().MaxSubmergedSteps, 0);
        Assert.NotNull(bs);
        output.WriteLine(bs!.Value.Describe());
        Assert.True(bs.Value.Run > Kit().MaxSubmergedSteps);
        Assert.Null(BreathWatch.Check(flooded, m['S'], r.Steps, Kit().MaxSubmergedSteps, 0, waterBreathing: true));
    }

    /// <summary>Half-way through a flooded dip with the breath to finish it, the walk swims on: the surfacing reflex
    /// doesn't start (it would turn back to the air behind and the walk would dive in again, over and over); it does
    /// once the breath can't cover the rest.</summary>
    [Fact]
    public void AirAhead_WithTheBreathToCross_NoSurfacing()
    {
        var (g, m) = new GridBuilder(40, 12).Fill(0, 0, 39, 11, 'X').Fill(1, 1, 15, 8, '.').Fill(23, 1, 38, 8, '.')
            .Fill(16, 6, 22, 8, '~').Put(4, 8, 'S').Put(34, 8, 'G').Parse();
        var r = Pathfinder.FindPath(g, m['S'], m['G'], Kit(builds: 0), new PathOptions(AllowDig: false, AllowBuild: false));
        Assert.True(r.Success, r.FailureReason);
        int mid = r.Steps.ToList().FindIndex(s => BreathWatch.HeadWet(g, s.Pos)) + 1;
        var here = r.Steps[mid].Pos;
        int? wet = BreathWatch.WetRunAhead(g, here, r.Steps.Skip(mid + 1));
        Assert.InRange(wet ?? -1, 1, 8);
        Assert.Null(BreathWatch.WetRunAhead(g, m['S'], r.Steps)); // head dry: nothing to cover
        Assert.True(BreathMath.CoversAhead(wet!.Value, 200, 200, 7));
        Assert.False(BreathMath.CoversAhead(wet.Value, 55, 200, 7));
        var under = new ReflexInputs(TaskPhase.Defendable, true, false, 100, 100, 0.5f, false, false,
            HeadInLiquid: true, Breath: 200, BreathMax: 200, StartWet: true, Trapped: true);
        Assert.True(new ReflexArbiter().Tick(under).SurfaceStarted);
        Assert.False(new ReflexArbiter().Tick(under with { AirAhead = true }).Surface);
        Assert.False(new ReflexArbiter().Tick(under with { AirAhead = true, StartWet = false, Breath = 60 }).Surface);
    }

    /// <summary>A dive the planner allowed passes the watch at full breath (they count alike, so the watch never sends
    /// a walk into a replan loop), but not with most of the breath gone (the dive ran slow).</summary>
    [Fact]
    public void Watch_AgreesWithThePlanner_AndUsesTheBreathLeft()
    {
        // A short flooded dip under a ceiling between two dry rooms.
        var (g, m) = new GridBuilder(40, 12).Fill(0, 0, 39, 11, 'X').Fill(1, 1, 15, 8, '.').Fill(23, 1, 38, 8, '.')
            .Fill(16, 6, 22, 8, '~').Put(4, 8, 'S').Put(34, 8, 'G').Parse();
        var opts = new PathOptions(AllowDig: false, AllowBuild: false);
        var r = Pathfinder.FindPath(g, m['S'], m['G'], Kit(builds: 0), opts);
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.InRange(r.MaxSubmergedRun, 1, Kit().MaxSubmergedSteps);
        Assert.Null(BreathWatch.Check(g, m['S'], r.Steps, Kit().MaxSubmergedSteps, 0));
        // Halfway through the dip with almost no breath left.
        int mid = r.Steps.ToList().FindIndex(s => BreathWatch.HeadWet(g, s.Pos)) + 2;
        var here = r.Steps[mid].Pos;
        Assert.True(BreathWatch.HeadWet(g, here));
        var rest = r.Steps.Skip(mid + 1).ToList();
        Assert.Null(BreathWatch.Check(g, here, rest, Kit().MaxSubmergedSteps, 0));
        Assert.NotNull(BreathWatch.Check(g, here, rest, Kit().MaxSubmergedSteps, BreathMath.UsedSteps(10, 200, 7)));
    }

    /// <summary>Every path the planner returns on the drowning fixtures passes the watch at full breath.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(8)]
    public void Watch_NeverRejectsAFreshPlan(int depth)
    {
        var (g, m) = Column(depth);
        var r = Pathfinder.FindPath(g, m['S'], m['G'], Kit(), new());
        Log(r);
        if (r.Success) Assert.Null(BreathWatch.Check(g, m['S'], r.Steps, Kit().MaxSubmergedSteps, 0));
    }
}
