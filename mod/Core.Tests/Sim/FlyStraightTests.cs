using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// User (watching instance 0): "If it flies straight up it goes from left to right very fast." Winged climbs up a shaft
/// and up a cliff with the real kit (Harpy Wings, Hermes Boots): the walk must not keep reversing Left/Right in the air
/// (each press turns the sprite). A brake before the landing is one reversal and the landing tick may be another; before
/// the fix the bang-bang braking added more (sim: shaft / cliff 5 each, jungle walks 2163 reversals in 16408 air ticks,
/// after 727).
/// </summary>
public class FlyStraightTests(ITestOutputHelper output)
{
    private static readonly FlightStats Kit = new(130, 0, 6.25f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);

    /// <summary>A <paramref name="width"/>-wide shaft 24 deep; the goal on the surface beside its mouth.</summary>
    internal static (ArrayTileGrid, TilePoint, TilePoint) Shaft(int width)
    {
        var b = new GridBuilder(60, 60).Fill(0, 26, 59, 59, '#');
        b.Fill(28, 26, 27 + width, 49, '.');
        b.Put(28, 49, 'S').Put(36, 25, 'G');
        var (g, m) = b.Parse();
        return (g, m['S'], m['G']);
    }

    /// <summary>A cliff 20 high: the goal a few tiles in from its edge.</summary>
    internal static (ArrayTileGrid, TilePoint, TilePoint) Cliff()
    {
        var b = new GridBuilder(60, 60).Fill(0, 50, 59, 59, '#').Fill(30, 30, 59, 49, '#');
        b.Put(24, 49, 'S').Put(34, 29, 'G');
        var (g, m) = b.Parse();
        return (g, m['S'], m['G']);
    }

    /// <summary>A platform floor 20 rows straight above the start (flown up through), the goal on it right over the start.</summary>
    internal static (ArrayTileGrid, TilePoint, TilePoint) PlatformAbove(int dx)
    {
        var b = new GridBuilder(60, 60).Fill(0, 50, 59, 59, '#').Fill(15, 30, 45, 30, '=');
        b.Put(28, 49, 'S').Put(28 + dx, 29, 'G');
        var (g, m) = b.Parse();
        return (g, m['S'], m['G']);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void StraightUpThroughPlatforms_NoLeftRightFlutter(int dx)
    {
        var (o, run, _) = Fly(PlatformAbove(dx));
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.True(run.AirFlips <= 3, $"{run.AirFlips} reversals in {run.AirTicks} air ticks");
    }

    private (MoveOutcome, MoveToSim, MiniPhysics) Fly((ArrayTileGrid, TilePoint, TilePoint) c, bool log = false)
    {
        var (g, start, goal) = c;
        var phys = PlayerPhysics.Vanilla with { Flight = Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 0, BuildPlatformCount: 0), phys);
        var sim = new MiniPhysics(g, start) { PickPower = 100, Flight = Kit };
        var run = new MoveToSim(g, sim, goal, profile, new PathOptions(), log: output.WriteLine) { LogTicks = log };
        var o = run.Run(3000);
        output.WriteLine($"{o} {sim.Ticks} ticks, air {run.AirTicks}, flips {run.AirFlips}, overshoots {run.Overshoots}, replans {run.Replans} {run.Reason}");
        return (o, run, sim);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void ShaftClimb_NoLeftRightFlutter(int width)
    {
        var (o, run, _) = Fly(Shaft(width));
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.True(run.AirFlips <= 3, $"{run.AirFlips} reversals in {run.AirTicks} air ticks");
    }

    [Fact]
    public void CliffClimb_NoLeftRightFlutter()
    {
        var (o, run, _) = Fly(Cliff());
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.True(run.AirFlips <= 3, $"{run.AirFlips} reversals in {run.AirTicks} air ticks");
        Assert.Equal(0, run.Overshoots);
    }
}
