using System.Text.Json;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Control;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class GolemTests
{
    private static GolemRules.Part P(int id, GolemPart k, bool att = true, bool vis = true, bool los = true, int life = 1000, float d = 10f) =>
        new(id, k, att, vis, los, life, d);

    [Fact]
    public void Parts_ByNpcType()
    {
        Assert.Equal(GolemPart.Body, GolemRules.PartOf(245));
        Assert.Equal(GolemPart.Head, GolemRules.PartOf(246));
        Assert.Equal(GolemPart.Fist, GolemRules.PartOf(247));
        Assert.Equal(GolemPart.Fist, GolemRules.PartOf(248));
        Assert.Equal(GolemPart.FreeHead, GolemRules.PartOf(249));
        Assert.Null(GolemRules.PartOf(262));
        Assert.True(GolemRules.IsPiece(246));
        Assert.False(GolemRules.IsPiece(245));
    }

    [Fact]
    public void Pick_HeadWhileTheBodyCantBeHurt()
    {
        var parts = new[] { P(1, GolemPart.Body, att: false), P(2, GolemPart.Head), P(3, GolemPart.Fist, life: 10), P(4, GolemPart.Fist) };
        Assert.Equal(2, GolemRules.Pick(parts, fistsFirst: false));
    }

    [Fact]
    public void Pick_BodyOnceTheHeadIsDown_FreeHeadNeverWhileInvincible()
    {
        var parts = new[] { P(1, GolemPart.Body), P(5, GolemPart.FreeHead, att: false, d: 2f), P(3, GolemPart.Fist, d: 1f) };
        Assert.Equal(1, GolemRules.Pick(parts, false));
    }

    [Fact]
    public void Pick_HandsFirst_LeastLifeFistInRange()
    {
        var parts = new[] { P(2, GolemPart.Head), P(3, GolemPart.Fist, life: 900), P(4, GolemPart.Fist, life: 200), P(6, GolemPart.Fist, life: 50, d: 40f) };
        Assert.Equal(4, GolemRules.Pick(parts, fistsFirst: true));
        // No fist in sight: the head.
        Assert.Equal(2, GolemRules.Pick(new[] { P(2, GolemPart.Head), P(3, GolemPart.Fist, vis: false) }, true));
    }

    [Fact]
    public void Pick_NeedsSightAndLine()
    {
        Assert.Null(GolemRules.Pick(new[] { P(1, GolemPart.Body, att: false), P(2, GolemPart.Head, los: false) }, false));
        // The head hidden behind a block: a fist in line is better than nothing.
        Assert.Equal(3, GolemRules.Pick(new[] { P(1, GolemPart.Body, att: false), P(2, GolemPart.Head, los: false), P(3, GolemPart.Fist) }, false));
    }

    [Fact]
    public void Enraged_OutsideTheUndergroundJungle()
    {
        Assert.False(GolemRules.Enraged(true, 900, 400, 1800));
        Assert.True(GolemRules.Enraged(false, 900, 400, 1800));
        Assert.True(GolemRules.Enraged(true, 300, 400, 1800));
    }

    [Fact]
    public void Phase_Text()
    {
        Assert.StartsWith("head 50%", GolemRules.Phase(12500, 25000, true, 15000, 15000));
        Assert.Equal("head down, body 20%", GolemRules.Phase(0, 0, false, 3000, 15000));
    }

    [Fact]
    public void Summon_VanillaConditions()
    {
        Assert.Contains("Hardmode", GolemSummon.Refusal(false, true, false, 1));
        Assert.Contains("Plantera", GolemSummon.Refusal(true, false, false, 1));
        Assert.Contains("already", GolemSummon.Refusal(true, true, true, 1));
        Assert.Contains("Power Cell", GolemSummon.Refusal(true, true, false, 0));
        Assert.Null(GolemSummon.Refusal(true, true, false, 1));
    }

    [Fact]
    public void BossFacts_Golem()
    {
        Assert.Same(BossFacts.Golem, BossFacts.Find("golem"));
        Assert.Same(BossFacts.Golem, BossFacts.Find("Lihzahrd Power Cell"));
        Assert.Contains(BossFacts.Golem, BossFacts.All);
        Assert.Contains("allow_boss_summon", BossFacts.Golem.Summon);
    }

    private static JsonElement J(string s) => JsonDocument.Parse(s).RootElement;

    [Fact]
    public void DevSetup_TrapsWireAndDir()
    {
        var ops = DevSetup.ParseTiles(J("""
            {"place_tiles":[{"x1":1,"y1":2,"tile":"Traps","style":4,"dir":"right","wire":true},{"x1":0,"y1":0,"x2":5,"y2":0,"wire":true},{"x1":3,"y1":3,"tile":"PressurePlates","style":6}]}
            """));
        Assert.Equal(new TileOp(TileOpKind.Tile, 1, 2, 1, 2, "Traps", Style: 4, Wire: true, Dir: 1), ops[0]);
        Assert.Equal(new TileOp(TileOpKind.Wire, 0, 0, 5, 0, null, Wire: true), ops[1]);
        Assert.Equal(6, ops[2].Style);
        Assert.Throws<CommandError>(() => DevSetup.ParseTiles(J("""{"place_tiles":[{"x1":0,"y1":0,"tile":"Traps","dir":"up"}]}""")));
        Assert.Throws<CommandError>(() => DevSetup.ParseTiles(J("""{"place_tiles":[{"x1":0,"y1":0,"wire":false}]}""")));
    }

    [Fact]
    public void OnRow_CountsOnlyWhileTheBodyStandsOnAPlatform()
    {
        int n = 0;
        for (int i = 0; i < GolemRules.OnRowTicks; i++) n = GolemRules.OnRowCount(n, true, true);
        Assert.Equal(GolemRules.OnRowTicks, n);
        Assert.Equal(0, GolemRules.OnRowCount(n, false, true));  // mid-jump
        Assert.Equal(0, GolemRules.OnRowCount(n, true, false));  // on the brick floor
    }
}
