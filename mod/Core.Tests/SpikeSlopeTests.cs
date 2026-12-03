using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Instance 0, Lihzahrd Temple (6668,1063): hanging on the Dual Hook in a shaft whose only way down is a Wooden Spike slope
/// along its foot, every move_to failed "unreachable: searched 1-3 nodes" (engine 260-temple-hook-hang-spikes-*).
/// Spikes are solid: a way that only passes them goes, paying the spike penalty.
/// </summary>
public class SpikeSlopeTests(ITestOutputHelper output)
{
    // As the game grid reads a Wooden Spike (TouchDamageImmediate, named).
    private static readonly TileInfo Spike = new(TileKind.Hazard, 210, Name: "Wooden Spikes");

    private static MovementProfile Real() =>
        JumpModel.Apply(new MovementProfile(), PlayerPhysics.Vanilla);

    // Lihzahrd-like rock; a 4-wide shaft x 16..19 down to a corridor (rows 20..28, floor 29) going west; a spike on top
    // of a rock step at each column 19..13, falling one row a column.
    private static (ArrayTileGrid G, Dictionary<char, TilePoint> M) Shaft()
    {
        var b = new GridBuilder(30, 31).Fill(0, 0, 29, 30, 'X').Fill(16, 2, 19, 28, '.').Fill(0, 20, 19, 28, '.');
        for (int x = 19, top = 22; x >= 13; x--, top++)
            if (top < 28) b.Fill(x, top + 1, x, 28, 'X');
        var (g, m) = b.Parse();
        for (int x = 19, top = 22; x >= 13; x--, top++) g.Set(x, top, Spike);
        return (g, m);
    }

    [Theory]
    [InlineData(16, 14)] // hanging mid-air over the slope (the fall lands on a spike)
    [InlineData(18, 21)] // standing on the slope's top spike
    public void OnlyWayDownTheSpikeSlope_IsTaken(int sx, int sy)
    {
        var (g, _) = Shaft();
        var r = Pathfinder.FindPath(g, new TilePoint(sx, sy), new TilePoint(2, 28), Real(), new PathOptions(AllowBuild: false, AllowDig: false));
        output.WriteLine(r.Success ? string.Join(" ", r.Steps.Select(s => $"{s.Kind}{s.Pos}")) : r.FailureReason);
        Assert.True(r.Success, r.FailureReason);
    }
}
