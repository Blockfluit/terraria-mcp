using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class MoonLordTests
{
    private static MoonLordRules.Part P(int id, MoonLordPart k, bool att = true, bool vis = true, bool los = true, int life = 1000, float d = 10f) =>
        new(id, k, att, vis, los, life, d);

    [Fact]
    public void Parts_ByNpcType()
    {
        Assert.Equal(MoonLordPart.Head, MoonLordRules.PartOf(396));
        Assert.Equal(MoonLordPart.Hand, MoonLordRules.PartOf(397));
        Assert.Equal(MoonLordPart.Core, MoonLordRules.PartOf(398));
        Assert.Equal(MoonLordPart.TrueEye, MoonLordRules.PartOf(400));
        Assert.True(MoonLordRules.IsCore(398));
        Assert.True(MoonLordRules.IsPiece(397));
        Assert.False(MoonLordRules.IsPiece(398));
    }

    [Fact]
    public void Pick_OpenHeadEyeFirst_ThenHands_ThenCore()
    {
        var all = new[] { P(1, MoonLordPart.Core, att: false), P(2, MoonLordPart.Head), P(3, MoonLordPart.Hand, life: 10) };
        Assert.Equal(2, MoonLordRules.Pick(all, handsFirst: false));
        Assert.Equal(3, MoonLordRules.Pick(all, handsFirst: true));
        // Head eye closed: a hand.
        var closed = new[] { P(1, MoonLordPart.Core, att: false), P(2, MoonLordPart.Head, att: false), P(3, MoonLordPart.Hand) };
        Assert.Equal(3, MoonLordRules.Pick(closed, false));
        // Everything shut: nothing to shoot.
        Assert.Null(MoonLordRules.Pick(new[] { P(1, MoonLordPart.Core, att: false), P(2, MoonLordPart.Head, att: false) }, false));
        // Eyes down: the core; True Eyes never.
        Assert.Equal(1, MoonLordRules.Pick(new[] { P(1, MoonLordPart.Core), P(9, MoonLordPart.TrueEye, att: false, d: 1f) }, false));
    }

    [Fact]
    public void Phase_Text()
    {
        var s = MoonLordRules.Phase(22500, 45000, true, 2, 50000, false, 0);
        Assert.Contains("head eye 50%", s);
        Assert.Contains("2 hand eyes left", s);
        Assert.Contains("core shut", s);
        Assert.Contains("CORE OPEN", MoonLordRules.Phase(0, 45000, false, 0, 0, true, 3));
        // A killed eye keeps its full life with ai[0] = -2: not an eye left.
        Assert.True(MoonLordRules.IsDeadEye(-2f));
        Assert.False(MoonLordRules.IsDeadEye(1f));
    }

    [Fact]
    public void Beam_PointsSweepTowardThePlayer()
    {
        // Origin (0,0), beam pointing straight down (angle π/2), sweeping toward +x? With y down, increasing the angle
        // turns it from down toward -x; decreasing toward +x. Player at (10, 20): to the right of the beam.
        float down = MathF.PI / 2f;
        var pts = BeamThreat.Virtual(0, 0, down, -0.01f, 60, 1.5f, 10, 20);
        Assert.NotEmpty(pts);
        Assert.True(pts.Count <= BeamThreat.MaxPoints);
        // Points near the player at r ~ 20 move toward +x (the player's side) at ~0.2 tiles/tick.
        var near = pts.OrderBy(p => MathF.Abs(p.CY - 20)).First();
        Assert.True(near.VX > 0.1f);
        Assert.True(BeamThreat.Inside(0, 0, down, 60, 1.5f, 0.5f, 30));
        Assert.False(BeamThreat.Inside(0, 0, down, 60, 1.5f, 10, 20));
        // Nothing near a player far away from the beam.
        Assert.Empty(BeamThreat.Virtual(0, 0, down, 0.01f, 60, 1.5f, 100, 0));
    }

    [Fact]
    public void BeamEscapeDir_UpAndTheWayTheSweepGoes()
    {
        float down = MathF.PI / 2f;
        // Head at (0,0), player 25 below and 5 right; ω < 0 turns a down beam toward +x: coming from the left -> right.
        Assert.Equal(1, BeamThreat.EscapeDir(0, 0, down + 0.8f, -0.012f, 5, 25));
        Assert.Equal(-1, BeamThreat.EscapeDir(0, 0, down - 0.8f, 0.012f, -5, 25));
        // Already past the player, not sweeping, or the player about level with the head: nothing.
        Assert.Equal(0, BeamThreat.EscapeDir(0, 0, down - 0.8f, -0.012f, 5, 25));
        Assert.Equal(0, BeamThreat.EscapeDir(0, 0, down + 0.8f, 0f, 5, 25));
        Assert.Equal(0, BeamThreat.EscapeDir(0, 0, 0.3f, -0.012f, 30, 2));
    }
}
