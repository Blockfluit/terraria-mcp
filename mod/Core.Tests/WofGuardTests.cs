using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class WofGuardTests
{
    private static ArrayTileGrid Air(int w = 30, int h = 40)
    {
        var rows = new string[h];
        for (int i = 0; i < h; i++) rows[i] = new string('.', w);
        return ArrayTileGrid.Parse(rows).Grid;
    }

    private static void Row(ArrayTileGrid g, int y, int x1, int x2, TileKind k)
    {
        for (int x = x1; x <= x2; x++) g.Set(x, y, new TileInfo(k));
    }

    [Fact]
    public void SolidFloorUnderTheDriftWidth_IsSafe()
    {
        var g = Air();
        Row(g, 30, 0, 29, TileKind.Solid);
        Assert.False(WofGuard.OverLava(g, 15, 10));
    }

    [Fact]
    public void LavaUnderAnyDriftColumn_IsRisk()
    {
        var g = Air();
        Row(g, 30, 0, 29, TileKind.Solid);
        Row(g, 29, 18, 18, TileKind.Lava); // 3 columns right of the centre
        Assert.True(WofGuard.OverLava(g, 15, 10));
        Assert.False(WofGuard.OverLava(g, 10, 10)); // 8 columns away: outside the drift
    }

    [Fact]
    public void UnseenBelow_CountsAsLava_ButAPlatformCatchesTheDoll()
    {
        var g = Air();
        Row(g, 30, 0, 29, TileKind.Unknown);
        Assert.True(WofGuard.OverLava(g, 15, 10));
        Row(g, 20, 0, 29, TileKind.Platform); // a hellbridge under the demon
        Assert.False(WofGuard.OverLava(g, 15, 10));
    }

    [Fact]
    public void Verdict_RefusesTheRisk()
    {
        var t = new NpcTraits(1, false, false, false, false, false, 140, 0, 0, WofRisk: true);
        Assert.Equal(TargetVerdict.WofSummonRisk, TargetRules.Check(t));
        Assert.False(TargetRules.IsAttackable(t));
        Assert.Null(TargetRules.PickNearest(new[] { t }, 0, 0, 50));
    }
}
