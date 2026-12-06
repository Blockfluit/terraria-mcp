using LlmPlayer.Core.Build;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>Drowning: the surfacing reflex's walk out (AirEscape), the trapped early start, and the planner rules that
/// keep walks out of flooding holes.</summary>
public class AirEscapeTests(ITestOutputHelper output)
{
    private void Log(PathResult r) =>
        output.WriteLine($"{r.Success} {r.FailureReason} " + string.Join(" ", r.Steps.Select(s => $"{s.Kind}{s.Pos}")));

    /// <summary>A pond 12 deep with vertical walls in dirt (the engine scenario 38-drown-deep-pond-idle, smaller).</summary>
    private static (ArrayTileGrid G, TilePoint Bottom) DeepPond()
    {
        var (g, _) = new GridBuilder(30, 20).Fill(0, 3, 29, 19, '#').Fill(8, 3, 20, 15, '~').Parse();
        return (g, new TilePoint(13, 15));
    }

    [Fact]
    public void DeepPond_NonSwimmer_HasNoWadeWay_ButAirStands()
    {
        var (g, bottom) = DeepPond();
        Assert.False(SurfaceDirection.Choose(g, bottom, canSwim: false).Found); // what drowned it: nothing to wade to
        var stands = AirEscape.Stands(g, bottom);
        Assert.NotEmpty(stands);
        Assert.All(stands, s => Assert.False(SurfaceDirection.HeadInLiquid(g, s)));
        Assert.True(AirEscape.Wanted(false, 190, 200));
        Assert.False(AirEscape.Wanted(true, 190, 200));
        Assert.True(AirEscape.Wanted(true, 50, 200)); // the swim isn't working
    }

    [Fact]
    public void DeepPond_WalkOut_WithEscapeBreath_FindsAPillar()
    {
        var (g, bottom) = DeepPond();
        var stands = AirEscape.Stands(g, bottom);
        var goal = AirEscape.Nearest(stands, bottom)!.Value;
        var profile = new MovementProfile(BuildItemCount: 50, MaxSubmergedSteps: BreathMath.MaxSteps);
        var r = Pathfinder.FindPath(g, bottom, goal, profile, new PathOptions(AllowDig: false, GoalTolerance: 0, GoalSet: stands));
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(r.Steps, s => s.Kind == MoveKind.BuildPlatform);
        Assert.False(SurfaceDirection.HeadInLiquid(g, r.Steps[^1].Pos));
    }

    /// <summary>A 3-tall water tunnel under 3 rows of dirt, closed at both ends: no air but the sky above.</summary>
    private static (ArrayTileGrid G, TilePoint Body) UnderCeiling()
    {
        var (g, _) = new GridBuilder(40, 16).Fill(0, 4, 39, 15, '#').Fill(4, 8, 35, 10, '~').Parse();
        return (g, new TilePoint(19, 10));
    }

    [Fact]
    public void UnderCeiling_DigUp_ListsTheCeilingLowestFirst()
    {
        var (g, body) = UnderCeiling();
        var up = AirEscape.DigUp(g, body, pickPower: 35);
        Assert.NotNull(up);
        Assert.Equal(8, up!.Count); // rows 7..4, both columns
        Assert.Equal(7, up[0].Y);
        Assert.Equal(4, up[^1].Y);
        Assert.Null(AirEscape.DigUp(g, body, pickPower: 0));
    }

    [Fact]
    public void DigUp_RefusesAPoolAboveTheRock_AndUnbreakableRock()
    {
        var (g, _) = new GridBuilder(20, 16).Fill(0, 2, 19, 15, '#').Fill(4, 2, 15, 3, '~').Fill(4, 8, 15, 10, '~').Parse();
        Assert.Null(AirEscape.DigUp(g, new TilePoint(9, 10), 35, maxRows: 8));
        var (g2, _) = new GridBuilder(20, 16).Fill(0, 4, 19, 15, 'X').Fill(4, 8, 15, 10, '~').Parse();
        Assert.Null(AirEscape.DigUp(g2, new TilePoint(9, 10), 35));
    }

    [Fact]
    public void UnderCeiling_WalkOut_DigsUpOutOfTheWater()
    {
        var (g, body) = UnderCeiling();
        var stands = AirEscape.Stands(g, body);
        var goal = AirEscape.Nearest(stands, body)!.Value;
        var profile = new MovementProfile(BuildItemCount: 50, PickPower: 35, MaxSubmergedSteps: BreathMath.MaxSteps);
        var r = Pathfinder.FindPath(g, body, goal, profile, new PathOptions(GoalTolerance: 0, GoalSet: stands));
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(r.Steps, s => s.Kind == MoveKind.Dig);
    }

    [Fact]
    public void Pathfinder_NeverDigsATileWithWaterBesideOrAbove()
    {
        // A dirt floor with a pond on the right: walking left to right at y=3 needs no digging; the goal is in the
        // pond's wall, reachable only by digging the wall tile beside the water.
        var (g, m) = ArrayTileGrid.Parse(
            "..........",
            "..........",
            "S.........",
            "#####~~~##",
            "#####~~~##",
            "##########");
        var profile = new MovementProfile(PickPower: 35);
        // Digging (4,3) or (4,4) would open the pond into the hole: the planner must not.
        var r = Pathfinder.FindPath(g, m['S'], new TilePoint(3, 4), profile, new PathOptions(DigToGoal: true, GoalTolerance: 0));
        Log(r);
        Assert.DoesNotContain(r.Steps, s => s.Kind == MoveKind.Dig && s.WorkTile is { } w && w.X == 4 && (w.Y == 3 || w.Y == 4));
        // Away from the pond digging still works.
        var r2 = Pathfinder.FindPath(g, m['S'], new TilePoint(1, 4), profile, new PathOptions(DigToGoal: true, GoalTolerance: 0));
        Assert.True(r2.Success, r2.FailureReason);
    }

    [Fact]
    public void Arbiter_Trapped_SurfacesEarly()
    {
        var a = new ReflexArbiter();
        var under = new ReflexInputs(TaskPhase.Defendable, true, false, 100, 100, 0.35f, false, false,
            HeadInLiquid: true, Breath: 150, BreathMax: 200);
        Assert.False(a.Tick(under).Surface); // 75 %: fine when a swim/wade way is known
        var d = a.Tick(under with { Trapped = true });
        Assert.True(d.Surface);
        Assert.True(d.SurfaceStarted);
        Assert.True(a.Tick(under with { Trapped = true, Breath = 181, Escaping = true }).Surface); // still walking out
        Assert.True(a.Tick(under with { Trapped = true, Breath = 181 }).Surface); // 90 % but the head still under
        Assert.False(a.Tick(under with { HeadInLiquid = false, Breath = 181 }).Surface); // out, standing, 90 %
    }

    [Fact]
    public void BuildTally_ClassifiesAndDiffs()
    {
        Assert.Equal(BuildUse.Descent, BuildTally.Classify(true, 10, 5));
        Assert.Equal(BuildUse.Climb, BuildTally.Classify(false, 4, 5));
        Assert.Equal(BuildUse.Bridge, BuildTally.Classify(false, 5, 5));
        var t0 = new BuildTally().Add(BuildUse.Bridge, 2, 0);
        var t1 = t0.Add(BuildUse.Climb, 3, 1).Add(BuildUse.Descent, 4, 0);
        var d = t1.Since(t0);
        Assert.Equal(7, d.Platforms);
        Assert.Equal(1, d.Blocks);
        Assert.Equal(0, d.BridgePlatforms);
    }

    [Fact]
    public void PlatformBudget_Caps()
    {
        var b = new PlatformBudget(30);
        Assert.Equal(30, b.Cap(100));
        Assert.Equal(10, b.Cap(10));
        b.Used = 25;
        Assert.Equal(5, b.Cap(100));
        b.Used = 31;
        Assert.True(b.Exhausted);
        Assert.Equal(0, b.Cap(100));
    }

    /// <summary>A pocket 12 deep with its air on top over the water and a side tunnel whose floor is the water's top row
    /// (engine scenarios 274-surfloop-deep-pocket-explore-*): the way out is the tunnel's dry floor, never a spot floating on
    /// the water.</summary>
    [Fact]
    public void DeepPocket_NearestDry_IsTheTunnelFloor()
    {
        var (g, _) = new GridBuilder(30, 24).Fill(0, 0, 29, 23, '#').Fill(1, 5, 9, 7, '.').Fill(10, 1, 19, 19, '.')
            .Fill(10, 8, 19, 19, '~').Parse();
        var body = new TilePoint(15, 19);
        Assert.Equal(new TilePoint(9, 7), AirEscape.NearestDry(g, body)); // the tunnel mouth, one foot on its floor
        Assert.Null(AirEscape.NearestDry(g, body, radius: 3)); // only water and the pocket's empty air near
    }
}
