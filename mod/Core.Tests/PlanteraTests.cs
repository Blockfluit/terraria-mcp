using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Observe;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class PlanteraTests
{
    [Fact]
    public void Bulb_IsAValuable_ProtectedBossSummon()
    {
        Assert.Equal(ValuableKind.PlanteraBulb, Valuables.Classify(Valuables.PlanteraBulb, 0, false));
        Assert.Equal(ValuableKind.PlanteraBulb, Valuables.Classify(238, 18, false)); // any sub-tile
        Assert.True(Valuables.IsBossSummon(ValuableKind.PlanteraBulb));
        Assert.True(Valuables.IsBossSummon(ValuableKind.Larva));
        Assert.True(Valuables.IsBossSummonType(Valuables.PlanteraBulb));
        Assert.False(Valuables.IsBossSummon(ValuableKind.Pot));
        Assert.False(Valuables.IsCollectible(ValuableKind.PlanteraBulb)); // only with allow_boss_summon
        Assert.False(Valuables.IsLootType(Valuables.PlanteraBulb)); // never broken by mine/mine_area/explore
        Assert.False(Valuables.IsBreakableLoot(Valuables.PlanteraBulb, 0));
        Assert.True(Valuables.TryParse("plantera_bulb", out var k) && k == ValuableKind.PlanteraBulb);
        Assert.True(Valuables.TryParse("Plantera Bulb", out k) && k == ValuableKind.PlanteraBulb);
        Assert.Contains("plantera_bulb", Valuables.AllKeys);
        Assert.Contains("summons Plantera", Valuables.Name(ValuableKind.PlanteraBulb, 0));
        Assert.DoesNotContain(ValuableKind.PlanteraBulb, Valuables.DefaultStopOn);
    }

    [Fact]
    public void Bulb_IsOne2x2Object()
    {
        Assert.True(Valuables.IsFixed2x2(Valuables.PlanteraBulb));
        // Bottom-right sub-tile (frame 18,18) of a bulb whose top-left is (100,200).
        Assert.Equal((100, 200), Valuables.FrameOrigin(101, 201, 18, 18, 2, 2));
    }

    [Fact]
    public void Enraged_OutsideTheUndergroundJungle()
    {
        const double surface = 400;
        const int underworld = 1800;
        Assert.False(PlanteraRules.Enraged(zoneJungle: true, feetTileY: 600, surface, underworld));
        Assert.True(PlanteraRules.Enraged(zoneJungle: false, feetTileY: 600, surface, underworld)); // not jungle
        Assert.True(PlanteraRules.Enraged(zoneJungle: true, feetTileY: 300, surface, underworld)); // surface jungle
        Assert.True(PlanteraRules.Enraged(zoneJungle: true, feetTileY: 1850, surface, underworld)); // underworld
    }
}

public class PlanteraFactsTests
{
    [Fact]
    public void Plantera_facts_are_found_by_name_or_bulb()
    {
        var p = BossFacts.Plantera;
        Assert.Contains("Bulb", p.Summon);
        Assert.Contains("allow_boss_summon", p.Summon);
        Assert.Contains("mechanical", p.SummonWhen);
        Assert.Contains("30000", p.Stats);
        Assert.Contains("ENRAGES", p.Stats);
        Assert.Contains(p.Tips, t => t.Contains("plantera_bulb"));
        Assert.Contains(p.Tips, t => t.Contains("keep_distance 28") && t.Contains("kite"));
        Assert.Same(p, BossFacts.Find("Plantera"));
        Assert.Same(p, BossFacts.Find("Plantera's Bulb"));
        Assert.Contains(p, BossFacts.All);
    }
}
