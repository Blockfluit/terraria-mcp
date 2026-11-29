using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class PillarTests
{
    [Fact]
    public void Pillars_ByNpcType()
    {
        Assert.Equal(Pillar.Solar, PillarRules.PillarOf(517));
        Assert.Equal(Pillar.Vortex, PillarRules.PillarOf(422));
        Assert.Equal(Pillar.Nebula, PillarRules.PillarOf(507));
        Assert.Equal(Pillar.Stardust, PillarRules.PillarOf(493));
        Assert.Null(PillarRules.PillarOf(439));
        Assert.Equal("Vortex Pillar", PillarRules.Name(Pillar.Vortex));
    }

    [Fact]
    public void Step_ShieldFirstThenThePillar()
    {
        Assert.Equal(PillarRules.Step.ClearShield, PillarRules.StepFor(100));
        Assert.Equal(PillarRules.Step.ClearShield, PillarRules.StepFor(1));
        Assert.Equal(PillarRules.Step.FightPillar, PillarRules.StepFor(0));
    }

    [Fact]
    public void Nearest_PillarOnly()
    {
        var npcs = new[] { (1, 439, 0f, 0f), (2, 517, 500f, 0f), (3, 422, -200f, 10f) };
        Assert.Equal((3, Pillar.Vortex), PillarRules.Nearest(npcs, 0, 0));
        Assert.Null(PillarRules.Nearest(new[] { (1, 439, 0f, 0f) }, 0, 0));
    }

    [Fact]
    public void Status_Text()
    {
        Assert.Contains("37 kills left", PillarRules.Status(Pillar.Solar, 37, 20000, 20000));
        Assert.Contains("shield down: 12000/20000", PillarRules.Status(Pillar.Nebula, 0, 12000, 20000));
    }
}
