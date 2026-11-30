using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Tests;

public class GrappleRescueTests
{
    /// <summary>Bridge row 10 from x 0 to 20 over lava (rows 30+).</summary>
    private static ArrayTileGrid Bridge() =>
        new GridBuilder(60, 40).Fill(0, 10, 20, 10, '#').Fill(0, 30, 59, 39, 'L').Parse().Grid;

    [Fact]
    public void Target_IsTheBridgesEndTile_WhenFallingBesideIt()
    {
        var t = GrappleRescue.ChooseTarget(Bridge(), cx: 24f, cy: 18f, reach: 18f);
        Assert.Equal(new TilePoint(20, 10), t);
    }

    [Fact]
    public void Target_None_OutOfReach()
    {
        Assert.Null(GrappleRescue.ChooseTarget(Bridge(), cx: 30f, cy: 34f, reach: 18f));
    }

    [Fact]
    public void Target_UnderTheBridge_TakesABridgeTileWithAClearLine()
    {
        var t = GrappleRescue.ChooseTarget(Bridge(), cx: 10f, cy: 20f, reach: 18f);
        Assert.NotNull(t);
        Assert.Equal(10, t!.Value.Y);
    }

    [Fact]
    public void StateMachine_FiresThenWaitsForThePull_ThenJumpsOutAndLands()
    {
        var g = Bridge();
        var r = new GrappleRescue();
        var s = r.Tick(g, 24f, 18f, 23, 19, onGround: false, inLava: false, attached: false, need: true, reach: 18f);
        Assert.True(s.Active && s.Hook);
        Assert.Equal(new TilePoint(20, 10), s.Aim);
        s = r.Tick(g, 24f, 17f, 23, 18, false, false, attached: true, need: true, reach: 18f);
        Assert.Equal(GrappleRescue.Phase.Pulled, r.State);
        s = r.Tick(g, 21.5f, 11.5f, 21, 12, false, false, attached: true, need: true, reach: 18f);
        Assert.Equal(GrappleRescue.Phase.Climbing, r.State);
        Assert.True(s.Jump);
        Assert.Equal(1, s.Dir); // the end is open to the right
        for (int i = 0; i < 3; i++) s = r.Tick(g, 20.5f, 8.5f, 20, 9, false, false, false, false, 18f);
        s = r.Tick(g, 20.5f, 8.5f, 20, 9, onGround: true, inLava: false, attached: false, need: false, reach: 18f);
        Assert.True(s.Done);
        Assert.Equal(GrappleRescue.Phase.Idle, r.State);
    }

    [Fact]
    public void NoAttach_RetriesLater()
    {
        var g = Bridge();
        var r = new GrappleRescue();
        r.Tick(g, 24f, 18f, 23, 19, false, false, false, true, 18f);
        for (int i = 0; i <= GrappleRescue.AttachTicks; i++) r.Tick(g, 24f, 18f, 23, 19, false, false, false, true, 18f);
        Assert.Equal(GrappleRescue.Phase.Idle, r.State);
        Assert.False(r.Tick(g, 24f, 18f, 23, 19, false, false, false, true, 18f).Hook);
    }

    [Fact]
    public void Climbing_BesideTheEndAndBelowItsTop_RisesStraightUp_NeverSteersUnderIt()
    {
        // Pulled up beside the bridge's end (20,10): the body's columns 21-22 right of it, the feet on row 11 (below the
        // top). Steering left there put the head under the bridge (engine 140-lava-bridge-fall-pit: 3 of 5 lost).
        var g = Bridge();
        var r = new GrappleRescue();
        r.Tick(g, 24f, 18f, 23, 19, false, false, false, true, 18f);
        r.Tick(g, 24f, 17f, 23, 18, false, false, true, true, 18f);
        r.Tick(g, 22f, 10.5f, 21, 11, false, false, true, true, 18f); // close: climbing
        Assert.Equal(GrappleRescue.Phase.Climbing, r.State);
        var s = r.Tick(g, 22f, 10.5f, 21, 11, false, false, false, false, 18f);
        Assert.Equal(0, s.Dir);
        // Above the top: toward it.
        s = r.Tick(g, 22f, 7.5f, 21, 9, false, false, false, false, 18f);
        Assert.Equal(-1, s.Dir);
        // Under it: away first.
        s = r.Tick(g, 18f, 12.5f, 17, 13, false, false, false, false, 18f);
        Assert.Equal(1, s.Dir);
    }

    [Fact]
    public void Climbing_FallingBackBelowTheTop_JumpsAgain()
    {
        var g = Bridge();
        var r = new GrappleRescue();
        r.Tick(g, 24f, 18f, 23, 19, false, false, false, true, 18f);
        r.Tick(g, 24f, 17f, 23, 18, false, false, true, true, 18f);
        r.Tick(g, 22f, 10.5f, 21, 11, false, false, true, true, 18f);
        bool again = false;
        for (int i = 0; i < 40; i++)
            if (r.Tick(g, 22f, 10f, 21, 11, false, false, false, false, 18f, vy: 0.3f).Jump && i > 21) again = true;
        Assert.True(again);
        // Fallen 3 rows below the top: the climb gives up at once so the hook is thrown again while in reach.
        r.Tick(g, 22f, 12f, 21, 13, false, false, false, false, 18f, vy: 0.3f);
        Assert.Equal(GrappleRescue.Phase.Idle, r.State);
        Assert.True(r.Tick(g, 22f, 12f, 21, 13, false, false, false, true, 18f, vy: 0.3f).Hook);
    }

    /// <summary>A lava pit: banks of solid rock at columns 0-9 and 40-49 from row 10 down, lava rows 26+, the bridge's
    /// end out of reach far up (none here).</summary>
    private static ArrayTileGrid Pit() =>
        new GridBuilder(50, 40).Fill(0, 10, 9, 39, '#').Fill(40, 10, 49, 39, '#').Fill(10, 26, 39, 39, 'L').Parse().Grid;

    [Fact]
    public void Anchor_IsAWallTileFacingThePlayer_HighUp()
    {
        // Bank tops out of reach (rows 10 at 17+ rows): a wall tile on the near bank's face.
        var g = new GridBuilder(50, 60).Fill(0, 10, 9, 59, '#').Fill(10, 46, 49, 59, 'L').Parse().Grid;
        var a = GrappleRescue.ChooseAnchor(g, 13f, 47f, 17.5f);
        Assert.NotNull(a);
        Assert.Equal(9, a!.Value.X);
        Assert.True(a.Value.Y <= 47 - GrappleRescue.AnchorRise);
        Assert.Null(GrappleRescue.ChooseTarget(g, 13f, 47f, 17.5f));
        var r = new GrappleRescue();
        var s = r.Tick(g, 13f, 47f, 12, 48, false, inLava: true, attached: false, need: true, reach: 17.5f);
        Assert.True(s.Hook);
        Assert.True(r.AnchorTarget);
        r.Tick(g, 13f, 46f, 12, 47, false, true, attached: true, need: true, reach: 17.5f);
        Assert.Equal(GrappleRescue.Phase.Pulled, r.State);
        s = r.Tick(g, a.Value.X + 1.5f, a.Value.Y + 1f, 10, a.Value.Y + 2, false, false, attached: true, need: true, reach: 17.5f);
        Assert.Equal(GrappleRescue.Phase.Hanging, r.State);
        Assert.False(s.Jump);
        // From a hang low on the face the top's corner is only reached along the face: a throw higher up the face first.
        bool thrown = false;
        for (int i = 0; i < GrappleRescue.HangLookTicks + 1 && !thrown; i++)
            thrown = r.Tick(g, 11f, 24f, 10, 25, false, false, attached: true, need: true, reach: 17.5f).Hook;
        Assert.True(thrown);
        Assert.True(r.AnchorTarget);
        Assert.True(r.Target!.Value.Y <= 24 - GrappleRescue.AnchorRise);
        // Pulled up there and hanging again near the top: now the stand on top.
        r.Tick(g, 11f, 20f, 10, 21, false, false, attached: true, need: true, reach: 17.5f);
        r.Tick(g, 11f, 13f, 10, 14, false, false, attached: true, need: true, reach: 17.5f);
        for (int i = 0; i < 2 * GrappleRescue.StallTicks && r.State != GrappleRescue.Phase.Hanging; i++)
            r.Tick(g, 11f, 12.5f, 10, 13, false, false, attached: true, need: true, reach: 17.5f);
        Assert.Equal(GrappleRescue.Phase.Hanging, r.State);
        thrown = false;
        for (int i = 0; i < GrappleRescue.HangLookTicks + 1 && !thrown; i++)
            thrown = r.Tick(g, 11f, 12.5f, 10, 13, false, false, attached: true, need: true, reach: 17.5f).Hook;
        Assert.True(thrown);
        Assert.False(r.AnchorTarget);
        Assert.Equal(GrappleRescue.Phase.Firing, r.State);
    }

    [Fact]
    public void InLava_NeverHooksATileAtTheLavaSurface_TheBridgeOrAWallAbove()
    {
        // Instance-0 death: in a pool 19 rows under the bridge the rescue hooked (3957,2271), a tile at the pool's surface.
        // Pool rows 30-37 between banks; the left bank's top (row 30, beside the lava) is a stand at the surface.
        var g = new GridBuilder(60, 40).Fill(0, 11, 30, 11, '#').Fill(0, 30, 9, 39, '#').Fill(10, 30, 59, 37, 'L')
            .Fill(10, 38, 59, 39, '#').Fill(40, 14, 59, 29, '#').Parse().Grid;
        // The bank top (9,29)... is at the surface: never; out of the bridge's reach -> an anchor on the wall above the lava.
        // Without the in-lava limit the near bank's top at the surface is taken; with it, nothing below the surface - 2.
        Assert.NotNull(GrappleRescue.ChooseTarget(g, 12f, 32f, 17.5f));
        int limit = GrappleRescue.SurfaceLimit(g, 12f, 32f);
        Assert.Equal(28, limit);
        var t = GrappleRescue.ChooseTarget(g, 12f, 32f, 17.5f, limit);
        Assert.True(t == null || t.Value.Y <= 11, $"target {t}");
        var r = new GrappleRescue();
        var s = r.Tick(g, 12f, 32f, 11, 33, false, inLava: true, attached: false, need: true, reach: 17.5f);
        Assert.True(s.Aim == null || s.Aim.Value.Y <= 28, $"aim {s.Aim}");
        Assert.True(GrappleRescue.NearLava(g, 9, 30) || GrappleRescue.NearLava(g, 9, 29));
        var a = GrappleRescue.ChooseAnchor(g, 38f, 32f, 17.5f);
        Assert.NotNull(a);
        Assert.False(GrappleRescue.NearLava(g, a!.Value.X, a.Value.Y));
    }
}

public class UntouchableHazardTests
{
    [Fact]
    public void InvulnerableHostileWithContactDamage_IsAHazard_NotATarget()
    {
        var soul = new LlmPlayer.Core.Combat.NpcTraits(1, false, false, false, DontTakeDamage: true, false, 100, 0, 0);
        Assert.False(LlmPlayer.Core.Combat.TargetRules.IsAttackable(soul));
        Assert.True(LlmPlayer.Core.Combat.TargetRules.IsUntouchableHazard(soul, 10));
        Assert.False(LlmPlayer.Core.Combat.TargetRules.IsUntouchableHazard(soul, 0));
        var critter = new LlmPlayer.Core.Combat.NpcTraits(2, false, false, Critter: true, false, false, 5, 0, 0);
        Assert.False(LlmPlayer.Core.Combat.TargetRules.IsUntouchableHazard(critter, 10));
    }
}
