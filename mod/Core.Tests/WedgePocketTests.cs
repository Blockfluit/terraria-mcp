using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in play (instance 0, the user: "the bot seems to be in a loop and is stuck"): the bot sat at (4291,744) in a
/// small flooded pocket, water up to row 742, air from row 741, a stone half block under it at (4292..4293,744). Every
/// task paused on "surfacing for air" for 60-130 s, resumed and sank again (306 s of surfacing in 10 min). Cause: the
/// body riding the half block sits 8 px lower than the grid body (feet row 743 on top of the block), so vanilla's head
/// check (the hitbox's top 12 px) reaches into the water of row 742 while the grid called the head row (741) dry; the
/// reflex steered for "air" right beside the body and the walk out ended at once ("no progress"). Fixture
/// (Fixtures/RealTerrain/wedge_pocket_real.txt): the fair-vision tiles around the pocket.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class WedgePocketTests(ITestOutputHelper output)
{
    private const int OX = 4275, OY = 730;
    private static TilePoint P(int x, int y) => new(x - OX, y - OY);
    private static string W(TilePoint p) => $"({p.X + OX},{p.Y + OY})";
    private static ArrayTileGrid Grid() => RealTerrainFuzzTests.Grid("wedge_pocket_real");

    /// <summary>Vanilla's <c>Collision.DrownCollision</c> for a hitbox at (px, py) top-left, full liquid cells.</summary>
    private static bool Drowns(ITileGrid g, float px, float py)
    {
        float x0 = px + MiniPhysics.W / 2f - 5, y0 = py - 2;
        for (int ty = (int)MathF.Floor(y0 / 16); ty <= (int)MathF.Floor((y0 + 11.99f) / 16); ty++)
            for (int tx = (int)MathF.Floor(x0 / 16); tx <= (int)MathF.Floor((x0 + 9.99f) / 16); tx++)
                if (SurfaceDirection.Wet(g.Get(tx, ty))) return true;
        return false;
    }

    [Fact]
    public void BodyOnTheHalfBlock_HasItsHeadUnder()
    {
        var g = Grid();
        Assert.True(g.Get(P(4292, 744)).HalfBlock);
        var body = P(4291, 743); // the grid body riding the half block (feet row 743)
        Assert.False(SurfaceDirection.HeadInLiquid(g, body), "the head row alone reads dry");
        Assert.True(SurfaceDirection.SunkOnLowTop(g, body));
        Assert.True(SurfaceDirection.HeadWetAt(g, body));
        // A body on a full block with the same head row is not sunk.
        Assert.False(SurfaceDirection.SunkOnLowTop(g, P(4301, 737)));
        // The sim agrees: the hitbox resting on the half block drowns.
        var sim = new MiniPhysics(g, body);
        for (int i = 0; i < 60; i++) sim.Step(default);
        output.WriteLine($"rests at {W(sim.StandingTile)} y {sim.Y / 16f:F2}");
        Assert.Equal(body, sim.StandingTile);
        Assert.True(Drowns(g, sim.X, sim.Y));
    }

    [Theory]
    [InlineData(4291, 743)]
    [InlineData(4292, 743)]
    [InlineData(4290, 744)]
    public void NoStandOrAirInsideThePool(int x, int y)
    {
        var g = Grid();
        var body = P(x, y);
        foreach (var s in AirEscape.StandsNear(g, body))
            Assert.False(SurfaceDirection.HeadWetAt(g, s), $"stand {W(s)} has its head under");
        foreach (bool swim in new[] { false, true })
        {
            var c = SurfaceDirection.Choose(g, body, canSwim: swim, startIsAir: false);
            output.WriteLine($"swim={swim} air={(c.Air is { } a ? W(a) : "-")} standing={c.Standing} known={c.Known}");
            if (c.Air is { } air) Assert.False(SurfaceDirection.HeadWetAt(g, air), $"air {W(air)} has its head under");
        }
    }

    /// <summary>From the half block the swim/jump steering finds only air at the top of a water jump (nothing to
    /// stand on with the head out in the pool), so the reflex walks out (<see cref="AirEscape.Wanted"/>) instead of
    /// jumping in place.</summary>
    [Fact]
    public void FromTheHalfBlock_TheReflexWalksOut()
    {
        var g = Grid();
        var c = SurfaceDirection.Choose(g, P(4291, 743), canSwim: false, startIsAir: false);
        output.WriteLine($"air={(c.Air is { } a ? W(a) : "-")} standing={c.Standing} known={c.Known}");
        Assert.True(AirEscape.Wanted(c.Known, 180, 200, c.Standing));
    }

    /// <summary>The walk out (as the reflex runs it, build/dig) from the half block reaches a stand where the head is
    /// really out.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Sim_WalkOut_ReachesRealAir(bool kit)
    {
        var g = Grid();
        var start = P(4291, 743);
        var stands = AirEscape.StandsNear(g, start);
        var goal = AirEscape.Nearest(stands, start)!.Value;
        var profile = JumpModel.Apply(new MovementProfile(PickPower: kit ? 65 : 0, BuildItemCount: kit ? 50 : 0,
            BuildPlatformCount: kit ? 50 : 0, MaxSubmergedSteps: BreathMath.MaxSteps), PlayerPhysics.Vanilla);
        var sim = new MiniPhysics(g, start) { PickPower = kit ? 65 : 0, Platforms = kit ? 50 : 0 };
        var move = new MoveToSim(g, sim, goal, profile, new PathOptions(kit, kit, GoalTolerance: 0, GoalSet: stands),
            tolerance: 0, log: output.WriteLine);
        var outcome = move.Run(2000);
        output.WriteLine($"goal {W(goal)}: {outcome} {move.Reason} after {sim.Ticks} ticks at {W(sim.StandingTile)}");
        Assert.Equal(MoveOutcome.Arrived, outcome);
        Assert.False(Drowns(g, sim.X, sim.Y), $"head under at {W(sim.StandingTile)}");
    }

    /// <summary>A start the 2-wide body fits nowhere next to (the 1-wide slot left of the half block) still plans: the
    /// search starts from the nearest cell the body fits in (before: "unreachable: searched 1 nodes").</summary>
    [Theory]
    [InlineData(4289, 745)]
    [InlineData(4288, 744)]
    [InlineData(4288, 745)]
    public void WedgedStart_StillPlans(int x, int y)
    {
        var g = Grid();
        var start = Pathfinder.NormalizeStart(g, P(x, y));
        Assert.True(NavMath.BodyClear(g, start), $"{W(start)} doesn't fit");
        foreach (bool kit in new[] { true, false })
        {
            var profile = JumpModel.Apply(new MovementProfile(PickPower: kit ? 65 : 0, BuildItemCount: kit ? 50 : 0,
                BuildPlatformCount: kit ? 50 : 0, MaxSubmergedSteps: BreathMath.MaxSteps), PlayerPhysics.Vanilla);
            var r = Pathfinder.FindPath(g, P(x, y), P(4301, 737), profile, new PathOptions(kit, kit, GoalTolerance: 1));
            output.WriteLine($"kit={kit} from {W(start)}: {r.Success} {r.FailureReason} {string.Join(" ", r.Steps.Take(6).Select(s => $"{s.Kind}{W(s.Pos)}"))}");
            Assert.True(r.Success, r.FailureReason);
        }
    }

    [Fact]
    public void LoopGuard_StopsTheThirdFailedCycleAtOneSpot()
    {
        var gd = new SurfaceLoopGuard();
        var task = new object();
        var at = new TilePoint(10, 10);
        long t = 0;
        Assert.False(gd.OnSurfaceStart(task, at, t)); // first surfacing: nothing failed yet
        for (int i = 1; i < SurfaceLoopGuard.MaxCycles; i++)
        {
            gd.OnSurfaceEnd(clean: false, t += 600);
            Assert.False(gd.OnSurfaceStart(task, new TilePoint(11, 10), t += 1200));
        }
        gd.OnSurfaceEnd(clean: false, t += 600);
        Assert.True(gd.OnSurfaceStart(task, at, t += 1200));
    }

    [Fact]
    public void LoopGuard_CleanSlowCycles_AnotherTask_OrAnotherSpot_NeverStop()
    {
        var gd = new SurfaceLoopGuard();
        var task = new object();
        long t = 0;
        gd.OnSurfaceStart(task, new TilePoint(10, 10), t);
        for (int i = 0; i < 10; i++)
        {
            // Head out on a stand, then a dive that takes its time (mining on a lake floor): never counts.
            gd.OnSurfaceEnd(clean: true, t += 600);
            Assert.False(gd.OnSurfaceStart(task, new TilePoint(10, 10), t += SurfaceLoopGuard.QuickTicks + 60));
        }
        for (int i = 0; i < 10; i++)
        {
            // Failed cycles, but each one somewhere else (a dive that moves on).
            gd.OnSurfaceEnd(clean: false, t += 600);
            Assert.False(gd.OnSurfaceStart(task, new TilePoint(10 + 10 * (i + 1), 10), t += 60));
        }
        for (int i = 0; i < 10; i++)
        {
            // Failed cycles at one spot, a new task each time.
            gd.OnSurfaceEnd(clean: false, t += 600);
            Assert.False(gd.OnSurfaceStart(new object(), new TilePoint(10, 10), t += 60));
        }
        // No task: never stopped.
        for (int i = 0; i < 10; i++)
        {
            gd.OnSurfaceEnd(clean: false, t += 600);
            Assert.False(gd.OnSurfaceStart(null, new TilePoint(10, 10), t += 60));
        }
    }
}
