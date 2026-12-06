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
    public void PickEnemy_NearestInSightAndRange()
    {
        var e = new[] { new PillarRules.Enemy(1, 5f, false, 100), new PillarRules.Enemy(2, 12f, true, 100),
            new PillarRules.Enemy(3, 8f, true, 100), new PillarRules.Enemy(4, 60f, true, 100) };
        Assert.Equal(3, PillarRules.PickEnemy(e, 50f));
        Assert.Null(PillarRules.PickEnemy(new[] { new PillarRules.Enemy(4, 60f, true, 100) }, 50f));
        // A shooter in range first; a rolling Selenian never.
        var f = new[] { new PillarRules.Enemy(1, 12f, true, 100), new PillarRules.Enemy(2, 30f, true, 100, Shooter: true),
            new PillarRules.Enemy(3, 2f, true, 100, Reflecting: true) };
        Assert.Equal(2, PillarRules.PickEnemy(f, 50f));
        Assert.Equal(1, PillarRules.PickEnemy(f.Where(x => !x.Shooter), 50f));
        // ...but one about to hit (within CloseTiles) before any shooter.
        var g = new[] { new PillarRules.Enemy(1, 6f, true, 100), new PillarRules.Enemy(2, 3f, true, 100, Shooter: true),
            new PillarRules.Enemy(3, 4f, true, 100), new PillarRules.Enemy(4, 30f, true, 100, Shooter: true) };
        Assert.Equal(2, PillarRules.PickEnemy(g, 50f));
        Assert.Equal(3, PillarRules.PickEnemy(g.Where(x => x.Id != 2), 50f));

    }

    [Fact]
    public void Reflectors_InTheLineOfFireBlockTheShot()
    {
        Assert.True(PillarRules.InLineOfFire(0, 0, 20, 0, 10, 1.5f));
        Assert.False(PillarRules.InLineOfFire(0, 0, 20, 0, 10, 5f));
        Assert.False(PillarRules.InLineOfFire(0, 0, 20, 0, 30, 0)); // behind the target
        var e = new[] { new PillarRules.Enemy(1, 5f, true, 100, Blocked: true), new PillarRules.Enemy(2, 9f, true, 100) };
        Assert.Equal(2, PillarRules.PickEnemy(e, 50f));
    }

    [Fact]
    public void Status_Text()
    {
        Assert.Contains("37 kills left", PillarRules.Status(Pillar.Solar, 37, 20000, 20000));
        Assert.Contains("shield down: 12000/20000", PillarRules.Status(Pillar.Nebula, 0, 12000, 20000));
    }

    [Fact]
    public void FightArena_ShieldDownKeepsNearThePillar()
    {
        var a = new ArenaBounds(-190, 190);
        Assert.Equal(a, PillarRules.FightArena(a, 70f, shieldDown: false));
        Assert.Equal(new ArenaBounds(40, 100), PillarRules.FightArena(a, 70f, shieldDown: true));
        Assert.Equal(new ArenaBounds(150, 190), PillarRules.FightArena(a, 180f, shieldDown: true)); // clipped by the arena end
        Assert.Equal(new ArenaBounds(270, 330), PillarRules.FightArena(a, 300f, shieldDown: true)); // pillar beyond the arena
        Assert.Null(PillarRules.FightArena(null, 70f, shieldDown: true));
    }

    [Fact]
    public void Selenian_ReflectsOnlyWhileSpinningOrAboutTo()
    {
        Assert.True(PillarRules.SelenianReflects(spinning: true, 40, 10));
        Assert.False(PillarRules.SelenianReflects(spinning: false, 40, 10));   // landed, walking: the arrow lands first
        Assert.True(PillarRules.SelenianReflects(spinning: false, 12, 10));    // cooldown ends before the shot arrives
        Assert.True(PillarRules.SelenianReflects(spinning: false, 0, 5));      // ready (or winding up: ai[2] < 0)
        Assert.True(PillarRules.SelenianReflects(spinning: false, -3, 5));
        Assert.Equal(20f, PillarRules.FlightTicks(20f, 16f));
        Assert.Equal(40f, PillarRules.FlightTicks(20f, 0f));                   // unknown speed: 8 px/tick
    }

    [Fact]
    public void PickThreat_NearOnesThenNearShooters()
    {
        var e = new[] { new PillarRules.Enemy(1, 14f, true, 100), new PillarRules.Enemy(2, 20f, true, 100, Shooter: true),
            new PillarRules.Enemy(3, 40f, true, 100, Shooter: true) };
        Assert.Equal(2, PillarRules.PickThreat(e));
        Assert.Equal(4, PillarRules.PickThreat(e.Append(new PillarRules.Enemy(4, 8f, true, 100))));
        Assert.Null(PillarRules.PickThreat(e.Where(x => x.Id != 2)));     // far ones: the pillar
        Assert.Null(PillarRules.PickThreat(new[] { new PillarRules.Enemy(5, 5f, true, 100, Reflecting: true) }));
        Assert.True(TargetParts.TryParse("enemies_first", out var tp) && tp == TargetPart.PartsFirst);
    }
}
