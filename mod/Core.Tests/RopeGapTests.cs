using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Gaps in old ropes and the rope a ride is on (instance 0, old segmented shafts: a 3-row gap at row 1697 stalled
/// every descent; off-the-bottom exits rode the wrong column; a hang took a rope two columns over).</summary>
public class RopeGapTests
{
    private static Func<int, bool> Rope(params (int From, int To)[] runs) => r => runs.Any(x => r >= x.From && r <= x.To);

    [Fact]
    public void BottomAcrossGaps_ShortGapsSlid_LongerOnesOnlyWithRope()
    {
        var rope = Rope((0, 10), (14, 30)); // a 3-row gap (11..13)
        Assert.Equal(10, RopeRide.BottomAcrossGaps(rope, 10));
        Assert.Equal(30, RopeRide.BottomAcrossGaps(rope, 10, fillable: _ => true, maxFill: 3));
        Assert.Equal(10, RopeRide.BottomAcrossGaps(rope, 10, fillable: _ => true, maxFill: 2)); // not enough rope
        Assert.Equal(10, RopeRide.BottomAcrossGaps(rope, 10, fillable: r => r != 12, maxFill: 9)); // a platform in it
        Assert.Equal(30, RopeRide.BottomAcrossGaps(Rope((0, 10), (13, 30)), 10)); // 2 rows: slid across
        Assert.Equal(10, RopeRide.BottomAcrossGaps(Rope((0, 10), (20, 30)), 10, fillable: _ => true, maxFill: 99)); // 9 rows: too long
    }

    [Fact]
    public void TopAcrossGaps_FilledFromBelow()
    {
        var rope = Rope((0, 10), (14, 30));
        Assert.Equal(0, RopeRide.TopAcrossGaps(rope, 14, _ => true, 3));
        Assert.Equal(14, RopeRide.TopAcrossGaps(rope, 14, _ => true, 2));
        Assert.Equal(14, RopeRide.TopAcrossGaps(rope, 14, r => r != 12, 9));
    }

    [Fact]
    public void RopeColumn_OffTheBottomExit_FindsTheRopeAbove()
    {
        // Rope in column 3 rows 0..20; the exit lands at row 28 under hang column 2 (the body leans left onto the rope).
        var g = new GridBuilder(8, 32).Fill(0, 29, 7, 31, '#').Fill(3, 0, 3, 20, '!').Parse().Grid;
        Assert.Equal(3, RopeRide.RopeColumn(g, 2, 28));
        Assert.Equal(3, RopeRide.RopeColumn(g, 3, 28));
        Assert.Equal(3, RopeRide.RopeColumn(g, 2, 10));
    }

    [Fact]
    public void Express_RopeStartingUnderTheFloor_IsRidden()
    {
        // A chamber floor at row 11 with a 2-wide shaft (x 5..6) below; its rope (column 6) starts in the mouth at row 11
        // (as dig_shaft hangs it), 200 rows long, a floor at its foot.
        var g = new GridBuilder(14, 230).Fill(0, 11, 13, 229, '#').Fill(5, 11, 6, 215, '.').Fill(6, 11, 6, 210, '!').Parse().Grid;
        var ride = RopeExpress.Pick(g, new TilePoint(4, 10), new TilePoint(5, 215), FallBreak.SafeFallRows(0));
        Assert.NotNull(ride);
        Assert.Equal(6, ride!.Col);
        Assert.Equal(5, ride.Hang);
        // Standing on the rope's own floor beside it (hang would be supported): no fall to grab it from there.
        Assert.Null(RopeExpress.Pick(g, new TilePoint(7, 10), new TilePoint(6, 215), FallBreak.SafeFallRows(0)) is { Hang: 6 } r ? r : null);
    }

    [Fact]
    public void Express_GapInTheRope_CrossedOnlyWithRopeCarried()
    {
        var g = new GridBuilder(14, 230).Fill(0, 11, 13, 229, '#').Fill(5, 11, 6, 215, '.').Fill(6, 7, 6, 100, '!').Fill(6, 104, 6, 210, '!')
            .Fill(0, 8, 13, 10, '.').Parse().Grid;
        var goal = new TilePoint(5, 215);
        var without = RopeExpress.Pick(g, new TilePoint(4, 10), goal, FallBreak.SafeFallRows(0));
        var with = RopeExpress.Pick(g, new TilePoint(4, 10), goal, FallBreak.SafeFallRows(0), ropes: 10);
        Assert.True(without == null || without.Exit.Y < 110);
        Assert.NotNull(with);
        Assert.True(with!.Exit.Y >= 210);
    }
}
