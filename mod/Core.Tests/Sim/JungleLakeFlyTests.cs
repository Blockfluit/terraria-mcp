using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Instance 0 (Fixtures/RealTerrain/jungle_lake_6087_real.txt, origin 6060,565): on_respawn move_to (6184,591) from
/// ~(6087,590) failed after 48 s "route needs 15 tiles underwater > breath (11)" by a jungle lake (x6077-6091, y592+)
/// with thorns east. The crop ends at x6120: east of it is unseen here, so it is filled with a guess (open air over a
/// mud floor at y592). With the real kit (Harpy Wings: CanSwim) every start, on the rim or in the lake, finds a way east
/// within one breath (engine: 295-lake-6087-* pass too); without CanSwim the lake start needs a 12-step dive (the
/// message's shape).
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class JungleLakeFlyTests(ITestOutputHelper output)
{
    private static readonly TilePoint Goal = new(6184, 591);

    private static ArrayTileGrid Grid()
    {
        var f = MudBridgeTests.Fixture("jungle_lake_6087_real");
        var t = new TileInfo[Goal.X + 7 - 6060, f.Height];
        for (int y = 0; y < f.Height; y++)
            for (int x = 0; x < t.GetLength(0); x++)
                t[x, y] = 6060 + x <= 6120 ? f.Get(6060 + x, 565 + y) : 565 + y < 592 ? TileInfo.Air : new TileInfo(TileKind.Solid);
        return new ArrayTileGrid(6060, 565, t);
    }

    private PathResult Find(int ax, int ay, bool canSwim)
    {
        var phys = PlayerPhysics.Vanilla with { Flight = MudBridgeTests.Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 210, BuildItemCount: 200, BuildPlatformCount: 0, CanSwim: canSwim), phys);
        var r = Pathfinder.FindPath(Grid(), new TilePoint(ax, ay), Goal, profile, new PathOptions());
        output.WriteLine($"({ax},{ay}) swim {canSwim}: {r.Success} {r.FailureReason} dive {r.MaxSubmergedRun}");
        return r;
    }

    [Theory]
    [InlineData(6087, 590)] // the rim where it was
    [InlineData(6076, 590)] // the west lip
    [InlineData(6071, 584)] // west of the pit
    [InlineData(6080, 591)] // on the water
    [InlineData(6082, 596)] // in the lake
    [InlineData(6084, 605)] // at the crop's bottom
    public void WithWings_FindsTheWayEast_InOneBreath(int ax, int ay)
    {
        var r = Find(ax, ay, canSwim: true);
        Assert.True(r.Success, r.FailureReason);
        Assert.True(r.MaxSubmergedRun <= BreathMath.VanillaMaxSubmergedSteps);
    }

    [Fact]
    public void WithoutSwimming_TheLakeStartNeedsADive()
    {
        var r = Find(6080, 591, canSwim: false);
        Assert.False(r.Success);
        Assert.Contains("tiles underwater > breath", r.FailureReason);
    }
}
