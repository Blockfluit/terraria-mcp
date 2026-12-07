using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in play (instance 0, explore_caves in an underground Hallow cave): the player sank into a pool
/// x3706-3716 y1463-1467 and died at (3706,1466) to a Hallowed Mimic, the surfacing reflex logging "no way to swim up".
/// Fixture (Fixtures/RealTerrain/hallow_mimic_pit.txt): the fair-vision crop after the death.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class HallowMimicPitTests(ITestOutputHelper output)
{
    private const int OX = 3685, OY = 1450;
    private static TilePoint P(int x, int y) => new(x - OX, y - OY);
    private static string W(TilePoint p) => $"({p.X + OX},{p.Y + OY})";
    private static ArrayTileGrid Grid() => RealTerrainFuzzTests.Grid("hallow_mimic_pit");

    [Theory]
    [InlineData(3706, 1466, false)]
    [InlineData(3706, 1466, true)]
    [InlineData(3708, 1467, false)]
    [InlineData(3710, 1468, false)]
    public void Surfacer_GetsTheHeadOut_FromThePoolFloor(int x, int y, bool swim)
    {
        var g = Grid();
        var body = P(x, y);
        var c = SurfaceDirection.Choose(g, body, canSwim: swim, startIsAir: false);
        output.WriteLine($"choose air={(c.Air is { } a ? W(a) : "-")} standing={c.Standing} known={c.Known} dx={c.Dx} up={c.Up}");
        var sim = new MiniPhysics(g, body);
        var s = new Surfacer(canSwim: swim);
        int t = 0;
        for (; t < 900; t++)
        {
            if (!SurfaceDirection.HeadInLiquid(g, sim.StandingTile)) break;
            var it = s.Tick(g, sim.Kinematics, headWet: true, breathTicks: 1400 - t);
            if (t % 10 == 0) output.WriteLine($"  t={t} {sim} air {(s.Choice?.Air is { } ca ? W(ca) : "-")} st={s.Choice?.Standing} L{it.Left} R{it.Right} J{it.Jump}");
            sim.Step(it);
        }
        output.WriteLine($"t={t} at {W(sim.StandingTile)}");
        Assert.True(t < 900);
    }

    /// <summary>A contact hit with the head under starts surfacing at full breath, even when the (paused) task's path
    /// "reaches air", and takes the controls from a running defence.</summary>
    [Fact]
    public void ContactHitUnderwater_SurfacesAtOnce()
    {
        var a = new ReflexArbiter();
        var wet = new ReflexInputs(TaskPhase.Defendable, true, true, 400, 500, 0.6f, false, true,
            HeadInLiquid: true, Breath: 200, BreathMax: 200, AirAhead: true);
        Assert.True(a.Tick(wet).Defend);
        var d = a.Tick(wet with { HitInLiquid = true });
        Assert.True(d.SurfaceStarted);
        Assert.False(d.Defend);
        Assert.False(new ReflexArbiter().Tick(wet with { HitInLiquid = true, WaterBreathing = true }).Surface);
    }
}
