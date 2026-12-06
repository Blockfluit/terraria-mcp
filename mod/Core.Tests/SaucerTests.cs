using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class SaucerTests
{
    private static SaucerRules.Part P(int id, int type, int life, bool hurt = true, bool los = true) => new(id, type, hurt, true, los, life);

    [Fact]
    public void GunsFirstLeastLifeThenCore()
    {
        Assert.Equal(3, SaucerRules.Pick(new[] { P(1, SaucerRules.Core, 10000, hurt: false), P(2, SaucerRules.Turret, 2000), P(3, SaucerRules.Cannon, 500) }));
        Assert.Equal(2, SaucerRules.Pick(new[] { P(2, SaucerRules.Turret, 2000), P(3, SaucerRules.Cannon, 500, los: false) }));
        Assert.Equal(1, SaucerRules.Pick(new[] { P(1, SaucerRules.Core, 10000), P(9, SaucerRules.Hull, 100) }));
        Assert.Null(SaucerRules.Pick(new[] { P(1, SaucerRules.Core, 10000, hurt: false) }));
    }

    [Fact]
    public void CoreStaysTargetPiecesMeanTheSaucer()
    {
        Assert.True(LongBosses.StaysTarget(SaucerRules.Core));
        Assert.True(SaucerRules.IsPiece(SaucerRules.Turret) && SaucerRules.IsPiece(SaucerRules.Hull));
        Assert.False(SaucerRules.IsPiece(SaucerRules.Core));
    }
}
