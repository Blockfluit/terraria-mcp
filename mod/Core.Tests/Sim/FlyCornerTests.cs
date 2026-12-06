using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// User: "The bot keeps flying into walls. I think the algo to decide how it should fly maybe doesn't take corners into
/// account?" (instance 0, Harpy Wings, jungle caves). A winged jump plans an L (rise in the source column to the crossing
/// level, then across: PathFollower.FlyLevel) but steered toward the target while rising, so the body cut
/// the corner of the ledge / wall on the way. Counts airborne wall/ceiling bumps (<see cref="MoveToSim.AirBumps"/>).
/// </summary>
public class FlyCornerTests(ITestOutputHelper output)
{
    private static readonly FlightStats Kit = new(130, 0, 6.25f, 6f, FlightStats.SprintAccelFactor * 0.08f, true);

    /// <summary>A wall <paramref name="h"/> high right beside the stand (2 tiles of run-up), the goal on top a few tiles in;
    /// <paramref name="lip"/> &gt; 0: the top 2 rows overhang toward the stand by that many tiles.</summary>
    internal static (ArrayTileGrid, TilePoint, TilePoint) Ledge(int h, int lip, int d = 4)
    {
        var b = new GridBuilder(60, 60).Fill(0, 50, 59, 59, '#').Fill(30, 50 - h, 59, 49, '#');
        if (lip > 0) b.Fill(30 - lip, 50 - h, 29, 51 - h, '#');
        b.Put(30 - lip - d, 49, 'S').Put(34, 49 - h, 'G');
        var (g, m) = b.Parse();
        return (g, m['S'], m['G']);
    }

    /// <summary>A cave: a 5-thick ceiling slab with a 3-wide hole off to the side of the stand, the goal on the slab past it.</summary>
    internal static (ArrayTileGrid, TilePoint, TilePoint) Hole()
    {
        var b = new GridBuilder(60, 60).Fill(0, 50, 59, 59, '#').Fill(0, 38, 59, 42, '#').Fill(28, 38, 30, 42, '.');
        b.Put(22, 49, 'S').Put(36, 37, 'G');
        var (g, m) = b.Parse();
        return (g, m['S'], m['G']);
    }

    /// <summary>Down past a corner: from a high ledge over a pillar into the pit right behind it.</summary>
    internal static (ArrayTileGrid, TilePoint, TilePoint) DropPast()
    {
        var b = new GridBuilder(60, 60).Fill(0, 50, 59, 59, '#').Fill(10, 40, 24, 49, '#').Fill(27, 44, 30, 49, '#');
        b.Fill(33, 40, 59, 49, '#');
        b.Put(22, 39, 'S').Put(31, 49, 'G');
        var (g, m) = b.Parse();
        return (g, m['S'], m['G']);
    }

    private (MoveOutcome, MoveToSim, MiniPhysics) Fly((ArrayTileGrid, TilePoint, TilePoint) c, bool log = false)
    {
        var (g, start, goal) = c;
        var phys = PlayerPhysics.Vanilla with { Flight = Kit };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 0, BuildPlatformCount: 0), phys);
        var sim = new MiniPhysics(g, start) { PickPower = 100, Flight = Kit };
        var run = new MoveToSim(g, sim, goal, profile, new PathOptions(), log: output.WriteLine) { LogTicks = log };
        var o = run.Run(3000);
        output.WriteLine($"{o} {sim.Ticks} ticks, air {run.AirTicks}, bumps {run.AirBumps}, touches {run.AirTouches}/{run.AirTouchTicks}t, flips {run.AirFlips}, overshoots {run.Overshoots}, replans {run.Replans} {run.Reason}");
        return (o, run, sim);
    }

    [Theory]
    [InlineData(6, 0, 4)]
    [InlineData(8, 0, 4)]
    [InlineData(10, 0, 4)]
    [InlineData(8, 2, 4)]
    [InlineData(10, 3, 4)]
    [InlineData(8, 0, 10)]
    [InlineData(10, 0, 14)]
    [InlineData(8, 2, 10)]
    [InlineData(10, 3, 14)]
    public void UpOntoLedge_NoWallBumps(int h, int lip, int d)
    {
        var (o, run, _) = Fly(Ledge(h, lip, d));
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.Equal(0, run.AirBumps);
    }

    [Fact]
    public void RiseLimit_HoldsTheBodyInTheHoleUntilItIsAboveTheSlab()
    {
        var (g, _, _) = Hole();
        var s = new TilePoint(28, 49);
        const float accel = 0.08f / 16f, rise = -5f / 16f;
        // On the floor: the body may go as far as columns 29-30 (the hole's right side), not under the slab.
        Assert.Equal(29, PathFollower.RiseLimit(g, 28f, 49f, 0f, rise, accel, s, 35, 1, 36));
        // Not moving up at all: the same.
        Assert.Equal(29, PathFollower.RiseLimit(g, 28f, 49f, 0.2f, 0f, accel, s, 35, 1, 36));
        // Feet already above the slab (row 37): no limit; at the level: none either.
        Assert.Null(PathFollower.RiseLimit(g, 29f, 37f, 0f, rise, accel, s, 35, 1, 36));
        Assert.Null(PathFollower.RiseLimit(g, 29f, 35f, 0f, rise, accel, s, 35, 1, 36));
        // Just under the top of the slab, rising fast: the next column will be clear by the time the body gets there.
        Assert.Null(PathFollower.RiseLimit(g, 29.6f, 38.2f, 0f, -7.5f / 16f, accel, s, 35, 1, 36));
    }

    [Fact]
    public void UpThroughHoleBeside_NoWallBumps()
    {
        var (o, run, _) = Fly(Hole());
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.Equal(0, run.AirBumps);
    }

    [Fact]
    public void DownPastCorner_NoWallBumps()
    {
        var (o, run, _) = Fly(DropPast());
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.Equal(0, run.AirBumps);
    }
}
