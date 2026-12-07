using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Near-drowning (instance 0, 2026-12-07, Corruption chasm; fixture chasm_5658_real): the bot ended in a flooded 3x3
/// pocket at (5658,732) under rock (5658,729); the only water way up is a 1-wide slot at x5659 the body can't pass.
/// Breath ran out and every walk out failed "unreachable: searched 1 nodes": each wall tile touches the water, so none
/// was diggable, and the dig-up fallback refused the ceiling tile because water lies beside and above it.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class ChasmPocketTests(ITestOutputHelper output)
{
    private const int OX = 5630, OY = 710;
    private static TilePoint P(int x, int y) => new(x - OX, y - OY);
    private static string W(TilePoint p) => $"({p.X + OX},{p.Y + OY})";
    private static ArrayTileGrid Grid() => RealTerrainFuzzTests.Grid("chasm_5658_real");

    // Picksaw (210), Harpy Wings, blocks to build with.
    private static MovementProfile Real() =>
        JumpModel.Apply(new MovementProfile(PickPower: 210, BuildItemCount: 100), PlayerPhysics.Vanilla);

    private static MovementProfile EscapeProfile() => Real() with { MaxSubmergedSteps = BreathMath.MaxSteps };

    private static PathResult WalkOut(ITileGrid g, TilePoint body)
    {
        var stands = AirEscape.StandsNear(g, body);
        var goal = AirEscape.Nearest(stands, body)!.Value;
        return Pathfinder.FindPath(g, body, goal, EscapeProfile(),
            new PathOptions(true, true, GoalTolerance: 0, GoalSet: stands, DigUnknown: true, MaxNodes: 60000));
    }

    [Fact]
    public void Pocket_DigsTheRockAboveTheHead_ThenSwimsOut()
    {
        var g = Grid();
        var body = P(5658, 732);
        Assert.True(SurfaceDirection.HeadInLiquid(g, body));
        var c = SurfaceDirection.Choose(g, body, canSwim: false, startIsAir: false);
        output.WriteLine($"swim/wade: found {c.Found} standing {c.Standing} air {(c.Air is { } a ? W(a) : "-")}");
        var walk = WalkOut(g, body);
        output.WriteLine($"walk out: {walk.Success} {walk.FailureReason}");
        // The fallback when the walk finds nothing: the rock tile over the head, though the pool lies beside and above it.
        var up = AirEscape.DigUp(g, body, 210);
        output.WriteLine("dig up: " + (up == null ? "null" : string.Join(" ", up.Select(W))));
        Assert.NotNull(up);
        Assert.Equal(new[] { P(5658, 729) }, up);
        // Dug: the hole fills from the pool, and the body swims straight up into the air over it.
        g.Set(up[0].X, up[0].Y, new TileInfo(TileKind.Water));
        var after = WalkOut(g, body);
        output.WriteLine($"after: {after.Success} {after.FailureReason} " + string.Join(" ", after.Steps.Select(st => $"{st.Kind}{W(st.Pos)}")));
        Assert.True(after.Success, after.FailureReason);
        Assert.False(SurfaceDirection.HeadInLiquid(g, after.Steps[^1].Pos));
    }

    private static readonly FlightStats Kit = new(130, 0, 6.25f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);

    /// <summary>The walk to the cave floor (5660,751), simulated: from the shaft's ledge, and from the pool's surface once the
    /// rock over the pocket is dug (the chamber has no dry floor: it builds over the water and digs west to the shaft).</summary>
    [Theory]
    [InlineData(5645, 723)]
    [InlineData(5648, 725)]
    [InlineData(5659, 729)]
    public void WalkToTheCaveFloor_Arrives(int sx, int sy)
    {
        var g = Grid();
        g.Set(P(5658, 729).X, P(5658, 729).Y, new TileInfo(TileKind.Water));
        var phys = PlayerPhysics.Vanilla with { Flight = Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 210, BuildItemCount: 200, BuildPlatformCount: 60), phys);
        var sim = new MiniPhysics(g, P(sx, sy)) { Platforms = 60, Blocks = 200, PickPower = 210, Flight = Kit };
        var run = new MoveToSim(g, sim, P(5660, 751), profile, new PathOptions(true, true, GoalTolerance: 1), log: s => output.WriteLine(s));
        var o = run.Run(20000);
        output.WriteLine($"{o}: {run.Reason}; at {W(sim.StandingTile)} wet {sim.WetTicks} plans {run.Plans} submerged ticks {run.MaxSubmergedTicks}");
        Assert.Equal(MoveOutcome.Arrived, o);
    }
}
