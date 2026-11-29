using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class RimEscapeTests
{
    private const float Floor = 10f;

    /// <summary>Standing still on the floor with the hitbox centre at <paramref name="cx"/>.</summary>
    private static PlayerKinematics Me(float cx = 20f) => new(cx - PlayerPhysics.HitboxWidth / 2f, Floor - 1f, 0f, 0f, true);

    /// <summary>A walker the size of a Nymph (18x40 px) on the floor, centre at <paramref name="cx"/>.</summary>
    private static EnemyMotion Walker(float cx, float vx = 0f) => new(cx, Floor - 1.25f, 0.5625f, 1.25f, vx, 0f, Gravity: 0.3f / 16f);

    private static RimEscapeInputs In(EnemyMotion e, int edgeLeft = 1, int immune = 0, PlayerKinematics? me = null, bool safe = true) =>
        new(me ?? Me(), edgeLeft, int.MaxValue, new[] { e }, Floor, immune, safe);

    [Fact]
    public void NotPinned_NoEscape()
    {
        var esc = new RimEscape();
        // Far from the drop; the attacker on the drop's side; the attacker far away inland.
        Assert.Equal(0, esc.Tick(In(Walker(23f), edgeLeft: RimEscape.PinTiles)).Dir);
        Assert.Equal(0, esc.Tick(In(Walker(17f))).Dir);
        Assert.Equal(0, esc.Tick(In(Walker(20f + RimEscape.CloseTiles + 1f))).Dir);
        // A strip with a drop on both sides: nowhere inland.
        Assert.Equal(0, esc.Tick(new RimEscapeInputs(Me(), 1, 3, new[] { Walker(23f) }, Floor, 0, true)).Dir);
    }

    [Fact]
    public void AttackerRightThere_NotImmune_StandsAndFights()
    {
        // Touching distance: neither a walk nor a jump gets past it without a hit from its near side.
        Assert.Equal(0, new RimEscape().Tick(In(Walker(21.3f, -0.1f))).Dir);
    }

    [Fact]
    public void Immune_RunsThroughTheAttackerComingAtIt()
    {
        // The attacker walks into the player during the hit immunity: by its end the player's centre is past it.
        var d = new RimEscape().Tick(In(Walker(21.5f, -0.12f), immune: 30));
        Assert.Equal(1, d.Dir);
        Assert.False(d.Jump);
        Assert.Equal(RimEscapeKind.Through, d.Kind);
        Assert.True(d.Started);
    }

    [Fact]
    public void AttackerAFewTilesOff_JumpsOverIt_AndHoldsTheJumpUntilItLands()
    {
        var esc = new RimEscape();
        var d = esc.Tick(In(Walker(24f, -0.1f)));
        Assert.Equal(1, d.Dir);
        Assert.True(d.Jump);
        Assert.Equal(RimEscapeKind.Over, d.Kind);
        // In the air: keeps going whatever the forecast says now (here: the attacker right under it).
        var air = new PlayerKinematics(21f, Floor - 4f, 0.1f, -0.3f, false);
        d = esc.Tick(In(Walker(22f), me: air));
        Assert.Equal(1, d.Dir);
        Assert.True(d.Jump);
        Assert.False(d.Started);
        // Landed beyond it: over.
        Assert.False(esc.Tick(In(Walker(17f), edgeLeft: 8)).Jump);
        Assert.False(esc.Jumping);
    }

    [Fact]
    public void NoJump_WithAFlyerAbout_OrOntoUnsafeColumns()
    {
        var flyer = new EnemyMotion(24f, Floor - 6f, 0.6f, 0.6f, 0f, 0f);
        var i = new RimEscapeInputs(Me(), 1, int.MaxValue, new[] { Walker(24f, -0.1f), flyer }, Floor, 0, true);
        Assert.Equal(0, new RimEscape().Tick(i).Dir);
        Assert.Equal(0, new RimEscape().Tick(In(Walker(24f, -0.1f), safe: false)).Dir);
    }


    [Fact]
    public void Clear_ATouchFromTheFarSideIsFine_FromTheNearSideIsNot()
    {
        var esc = new RimEscape();
        // Standing just past the attacker's centre (inland of it): a touch throws the player inland.
        Assert.True(esc.Clear(In(Walker(19.5f)), new Maneuver(0, false), inland: 1, horizon: 10));
        Assert.False(esc.Clear(In(Walker(20.5f)), new Maneuver(0, false), inland: 1, horizon: 10));
    }
}
