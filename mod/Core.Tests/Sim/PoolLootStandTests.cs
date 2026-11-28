using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Engine test "collect a Life Crystal next to a pressure plate in water": a 4-deep pool (x=10..20, rows 0..3 of the
/// anchor, here rows 10..13), the crystal at the bottom (x=14..15, rows 12..13), a pressure plate at (17,13); the
/// player on the rim, a non-swimmer. collect failed "goal_not_standable: no standable position within 3 tiles of
/// (10,13)": StandFinder picked the pool floor (head 4 rows under water), which move_to refuses for a non-swimmer, and
/// the build-support fallback only took plain air. The spot is a platform at the pool's surface row next to the rim.
/// </summary>
public class PoolLootStandTests(ITestOutputHelper output)
{
    private static readonly ReachSpec Iron = new(5, 4, 0);

    private static (ArrayTileGrid G, TilePoint Player, TilePoint Crystal) Pool()
    {
        var (g, _) = new GridBuilder(40, 25).Fill(0, 10, 30, 20, '#').Fill(10, 10, 20, 13, '~')
            .Fill(14, 12, 15, 13, '.').Put(17, 13, '^').Parse();
        return (g, new TilePoint(4, 9), new TilePoint(14, 12));
    }

    [Fact]
    public void StandFinder_NonSwimmer_SkipsSubmergedStands()
    {
        var (g, me, crystal) = Pool();
        // Old behaviour (TileWorker's first try, reach to spare): the pool floor, head under water.
        var any = StandFinder.Best(g, me, crystal, Iron);
        Assert.NotNull(any);
        Assert.Equal(TileKind.Water, g.Get(any!.Value.X, any.Value.Y - 2).Kind);

        Assert.Null(StandFinder.Best(g, me, crystal, Iron, headUnderOk: false));
        // At the exact edge of reach: the rim.
        Assert.Equal(new TilePoint(9, 9), StandFinder.Best(g, me, crystal, Iron, margin: 0f, headUnderOk: false));
    }

    [Fact]
    public void StandFinder_BuildSupport_TakesAPlatformOverTheWater()
    {
        var (g, me, crystal) = Pool();
        // A shorter reach (copper-like: tileBoost -1) leaves no dry stand: a platform at the surface row by the rim.
        var shortReach = Iron with { TileBoost = -1 };
        Assert.Null(StandFinder.Best(g, me, crystal, shortReach, margin: 0f, headUnderOk: false));
        var built = StandFinder.Best(g, me, crystal, shortReach, margin: 0f, buildSupport: true, headUnderOk: false);
        output.WriteLine($"stand {built}");
        // Feet in the top water row, head dry, on a platform in the water next to the rim.
        Assert.Equal(new TilePoint(10, 10), built);
        var p = JumpModel.Apply(new MovementProfile(PickPower: 35, BuildItemCount: 30), PlayerPhysics.Vanilla);
        var r = Pathfinder.FindPath(g, me, built!.Value, p, new PathOptions(GoalTolerance: 0));
        Assert.True(r.Success, r.FailureReason);
        Assert.Equal(built.Value, r.Steps[^1].Pos);
    }

    [Fact]
    public void Planner_ReachesTheStandOverTheWater()
    {
        var (g, me, _) = Pool();
        var p = JumpModel.Apply(new MovementProfile(PickPower: 55, BuildItemCount: 30), PlayerPhysics.Vanilla);
        var r = Pathfinder.FindPath(g, me, new TilePoint(10, 9), p, new PathOptions(GoalTolerance: 0));
        output.WriteLine($"{r.Success} {r.FailureReason} " + string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{st.WorkTile}")));
        Assert.True(r.Success, r.FailureReason);
        Assert.Equal(new TilePoint(10, 9), r.Steps[^1].Pos);
        Assert.Equal(MoveKind.BuildPlatform, r.Steps[^1].Kind);
    }

    [Fact]
    public void Sim_WalksOntoTheStand()
    {
        var (g, me, _) = Pool();
        var p = JumpModel.Apply(new MovementProfile(PickPower: 55, BuildItemCount: 30), PlayerPhysics.Vanilla);
        var sim = new MiniPhysics(g, me) { PickPower = 55, Platforms = 30 };
        var move = new MoveToSim(g, sim, new TilePoint(10, 9), p, new PathOptions(), tolerance: 0, log: output.WriteLine);
        var outcome = move.Run(3000);
        if (outcome != MoveOutcome.Arrived)
            foreach (var l in move.Trace) output.WriteLine(l);
        Assert.Equal(MoveOutcome.Arrived, outcome);
        Assert.Null(sim.Hurt);
    }

    /// <summary>The broken crystal's item lies on the pool floor at (16,13), right beside the pressure plate: no dry
    /// spot is within grab range. A goal set of grab stands with <see cref="PathOptions.EndSubmergedOk"/> walks in along
    /// the bottom (away from the plate's deadly neighbours), and the way back out is a plain walk.</summary>
    [Fact]
    public void Planner_GrabStandsUnderWater_AndBackOut()
    {
        var (g, me, _) = Pool();
        g.Set(14, 12, new TileInfo(TileKind.Water)); g.Set(15, 12, new TileInfo(TileKind.Water));
        g.Set(14, 13, new TileInfo(TileKind.Water)); g.Set(15, 13, new TileInfo(TileKind.Water));
        int px = 16 * 16 + 2, py = 13 * 16 + 16 - 26; // a 2x26 px item resting on row 14
        var stands = GrabMath.Stands(px, py, 22, 26, 42);
        Assert.Contains(new TilePoint(14, 13), stands);
        // No platforms: no dry stand over the water within grab range.
        var p = JumpModel.Apply(new MovementProfile(PickPower: 55, BuildItemCount: 0), PlayerPhysics.Vanilla);
        var plain = Pathfinder.FindPath(g, me, new TilePoint(16, 13), p, new PathOptions(AllowDig: false, GoalTolerance: 1));
        Assert.False(plain.Success); // the old walk: goal_not_standable
        var noSub = Pathfinder.FindPath(g, me, new TilePoint(16, 13), p, new PathOptions(AllowDig: false, GoalTolerance: 0, GoalSet: stands));
        Assert.False(noSub.Success);
        var r = Pathfinder.FindPath(g, me, new TilePoint(16, 13), p,
            new PathOptions(AllowDig: false, GoalTolerance: 0, GoalSet: stands, EndSubmergedOk: true));
        output.WriteLine($"no-sub {noSub.Success} {noSub.FailureReason} {(noSub.Success ? noSub.Steps[^1].Pos : default)}; {r.Success} {r.FailureReason} " + string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{st.WorkTile}")));
        Assert.True(r.Success, r.FailureReason);
        var end = r.Steps[^1].Pos;
        Assert.Contains(end, stands);
        var back = Pathfinder.FindPath(g, end, me, p, new PathOptions(AllowDig: false));
        Assert.True(back.Success, back.FailureReason);
    }
}
