using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class CultistTests
{
    private static CultistRules.Part P(int id, CultistPart k, bool att = true, bool vis = true, bool los = true, int life = 1000, float d = 10f) =>
        new(id, k, att, vis, los, life, d);

    [Fact]
    public void Parts_ByNpcType()
    {
        Assert.Equal(CultistPart.Boss, CultistRules.PartOf(439));
        Assert.Equal(CultistPart.Decoy, CultistRules.PartOf(440));
        Assert.Equal(CultistPart.Dragon, CultistRules.PartOf(454));
        Assert.Equal(CultistPart.Dragon, CultistRules.PartOf(459));
        Assert.Equal(CultistPart.Vision, CultistRules.PartOf(521));
        Assert.Equal(CultistPart.Light, CultistRules.PartOf(522));
        Assert.Equal(CultistPart.Devotee, CultistRules.PartOf(438));
        Assert.Equal(CultistPart.Archer, CultistRules.PartOf(379));
        Assert.Equal(CultistPart.Tablet, CultistRules.PartOf(437));
        Assert.Null(CultistRules.PartOf(245));
        Assert.True(CultistRules.NeverShoot(440));
        Assert.False(CultistRules.NeverShoot(439));
    }

    [Fact]
    public void Pick_TheRealOneNeverADecoy_EvenWhenTheDecoyIsCloser()
    {
        var parts = new[] { P(1, CultistPart.Decoy, d: 3f), P(2, CultistPart.Boss, d: 30f), P(3, CultistPart.Decoy, d: 5f) };
        Assert.Equal(2, CultistRules.Pick(parts, killSummons: false));
    }

    [Fact]
    public void Pick_NothingWhenTheRealOneIsHidden_UnlessKillingSummons()
    {
        var parts = new[] { P(1, CultistPart.Decoy, d: 3f), P(2, CultistPart.Boss, los: false), P(4, CultistPart.Dragon, d: 20f),
            P(5, CultistPart.Light, d: 25f) };
        Assert.Null(CultistRules.Pick(parts, killSummons: false));
        Assert.Equal(5, CultistRules.Pick(parts, killSummons: true)); // Ancient Light first: it explodes on contact
        Assert.Equal(4, CultistRules.Pick(parts.Where(p => p.Kind != CultistPart.Light), true));
    }

    [Fact]
    public void Pick_NotWhileItRises()
    {
        Assert.Null(CultistRules.Pick(new[] { P(2, CultistPart.Boss, att: false) }, false));
    }

    [Fact]
    public void Phase_SaysRitualAndSummons()
    {
        Assert.Equal("", CultistRules.Phase(false, 0, false, 0, 0));
        Assert.Contains("RITUAL (2 decoys)", CultistRules.Phase(true, 2, false, 0, 0));
        Assert.Contains("2 decoys in formation", CultistRules.Phase(false, 2, false, 0, 0));
        Assert.Contains("summons: Phantasm Dragon, an Ancient Vision", CultistRules.Phase(false, 0, true, 1, 0));
    }

    [Fact]
    public void Goal_RitualFromTheFarSideOfTheRealOne()
    {
        // Ring centre (100, 50), the real one at its right edge (110, 50): stand 14 tiles further right.
        var g = CultistRules.Goal(visible: true, ritual: true, 110, 50, (100f, 50f), 0)!.Value;
        Assert.Equal(124f, g.X, 3);
        Assert.Equal(50f, g.Y, 3);
        Assert.Equal(CultistRules.RitualWithin, g.Within);
        // No decoys seen: right under it.
        var u = CultistRules.Goal(true, true, 110, 50, null, 0)!.Value;
        Assert.Equal(110f, u.X);
        Assert.Equal(64f, u.Y);
    }

    [Fact]
    public void Goal_LookWhereItWasLastSeen_ThenGiveUp()
    {
        Assert.Null(CultistRules.Goal(true, false, 10, 10, null, 0)); // in sight, no ritual: kite
        Assert.Null(CultistRules.Goal(false, false, 10, 10, null, 5)); // just vanished (a teleport)
        var g = CultistRules.Goal(false, false, 10, 10, null, 60)!.Value;
        Assert.Equal(CultistRules.LookWithin, g.Within);
        Assert.Null(CultistRules.Goal(false, false, 10, 10, null, 9999));
    }

    [Fact]
    public void BossFacts_FindTheEndgame()
    {
        Assert.Same(BossFacts.LunaticCultist, BossFacts.Find("Lunatic Cultist"));
        Assert.Same(BossFacts.LunaticCultist, BossFacts.Find("devotee"));
        Assert.Same(BossFacts.LunarEvents, BossFacts.Find("pillars"));
        Assert.Same(BossFacts.LunarEvents, BossFacts.Find("Solar Pillar"));
        Assert.Same(BossFacts.MoonLord, BossFacts.Find("moon lord"));
        Assert.Same(BossFacts.MoonLord, BossFacts.Find("Celestial Sigil"));
    }

    [Fact]
    public void LongBosses_StayTheTargetWhileInvulnerable()
    {
        Assert.True(LongBosses.StaysTarget(245)); // Golem
        Assert.True(LongBosses.StaysTarget(439)); // Lunatic Cultist
        Assert.True(LongBosses.StaysTarget(398)); // Moon Lord's core
        Assert.True(LongBosses.StaysTarget(517)); // Solar Pillar
        Assert.False(LongBosses.StaysTarget(440)); // a decoy
        Assert.False(LongBosses.StaysTarget(396)); // Moon Lord's head is a piece, not the boss
    }
}
