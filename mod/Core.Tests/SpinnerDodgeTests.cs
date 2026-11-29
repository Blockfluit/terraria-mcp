using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Tests;

public class SpinDetectorTests
{
    [Fact]
    public void FastTurning_TurnsOnAfterThreeTicks_SlowTurning_OffAfterTwelve()
    {
        var d = new SpinDetector();
        float r = 0f;
        for (int t = 0; t < 30; t++) d.Tick(r += 0.01f); // tilting with its speed
        Assert.False(d.Spinning);
        d.Tick(r += 0.3f);
        d.Tick(r += 0.3f);
        Assert.False(d.Spinning);
        d.Tick(r += 0.3f);
        Assert.True(d.Spinning);
        Assert.Equal(33, d.LastCalmTicks); // ticks from the start until the spin was recognised
        for (int t = 0; t < 11; t++) d.Tick(r);
        Assert.True(d.Spinning);
        d.Tick(r);
        Assert.False(d.Spinning);
    }

    [Fact]
    public void WrapsAngles_AndKeepsTheStateWhileOutOfSight()
    {
        var d = new SpinDetector();
        float r = 3.0f;
        for (int t = 0; t < 4; t++) d.Tick(r = r + 0.3f > MathF.PI ? r + 0.3f - 2f * MathF.PI : r + 0.3f);
        Assert.True(d.Spinning);
        for (int t = 0; t < 40; t++) d.Tick(null);
        Assert.True(d.Spinning); // unseen: no evidence it stopped
        // A large jump (sprite flipped by 2π) is no spin evidence either way: Wrap brings it to ~0.
        var e = new SpinDetector();
        e.Tick(0f);
        for (int t = 0; t < 5; t++) e.Tick(2f * MathF.PI * (t + 1));
        Assert.False(e.Spinning);
    }
}

public class SpinnerDodgeTests
{
    private static readonly ArenaBounds Arena = new(0, 99);

    // Skeletron's head hitbox is about 5 x 5 tiles.
    private static EnemyMotion Head(float cx, float cy, float vx = 0f, float vy = 0f) => new(cx, cy, 2.5f, 2.5f, vx, vy);

    [Fact]
    public void Calm_WalksToTheNearerQuarterPoint_AndStandsThere()
    {
        var s = new SpinnerDodge();
        Assert.Equal(25f, SpinnerDodge.Home(Arena, 40f));
        Assert.Equal(75f, SpinnerDodge.Home(Arena, 60f));
        Assert.Equal(-1, s.Plan(44, 45f, -1.5f, Arena, Head(45f, -14f), false, 12f, true, true));
        Assert.False(s.Fleeing);
        float x = 45f;
        for (int t = 0; t < 300; t++) x += s.Plan((int)x - 1, x, -1.5f, Arena, Head(x, -14f), false, 12f, true, true) * 0.15f;
        Assert.InRange(x, 25f - 1f, 25f + 1f);
        Assert.Equal(0, s.Plan((int)x - 1, x, -1.5f, Arena, Head(x, -14f), false, 12f, true, true));
        // Pushed 2 tiles off (inside the dead band): stays; 4 tiles off: walks back.
        Assert.Equal(0, s.Plan(26, 27f, -1.5f, Arena, Head(27f, -14f), false, 12f, true, true));
        Assert.Equal(-1, s.Plan(28, 29f, -1.5f, Arena, Head(29f, -14f), false, 12f, true, true));
    }

    [Fact]
    public void Spin_RunsToTheRoomierSide_PassingUnderAHighHead()
    {
        var s = new SpinnerDodge();
        // Player at 25 (left quarter), head 4 tiles to its right but 12 above: run right, under it (75 tiles of room).
        Assert.True(SpinnerDodge.CanPassUnder(25f, -1.5f, Head(29f, -13f), 1));
        Assert.Equal(1, s.Plan(24, 25f, -1.5f, Arena, Head(29f, -13f), true, 12f, true, true));
        Assert.True(s.Fleeing);
        // The same head low and close: away from it instead (left).
        var t = new SpinnerDodge();
        Assert.False(SpinnerDodge.CanPassUnder(25f, -1.5f, Head(29f, -4f), 1));
        Assert.Equal(-1, t.Plan(24, 25f, -1.5f, Arena, Head(29f, -4f), true, 12f, true, true));
    }

    [Fact]
    public void Spin_KeepsTheGap_ThenKeepsRunningWhileTheHeadIsStillLow()
    {
        var s = new SpinnerDodge();
        Assert.Equal(1, s.Plan(24, 25f, -1.5f, Arena, Head(25f, -13f), true, 12f, true, true)); // overhead: roomier side
        // Far enough ahead: stand and shoot.
        Assert.Equal(0, s.Plan(44, 45f, -1.5f, Arena, Head(25f, -3f), true, 12f, true, true));
        // Closer than the gap: run on.
        Assert.Equal(1, s.Plan(44, 45f, -1.5f, Arena, Head(35f, -3f), true, 12f, true, true));
        // The spin ended but the head is still at the player's height and near: keep running the same way.
        Assert.Equal(1, s.Plan(44, 45f, -1.5f, Arena, Head(35f, -3f, 12f / 60f), false, 12f, true, true));
        Assert.True(s.Fleeing);
        // It rose above the player: back to the (now nearer) quarter point.
        Assert.Equal(1, s.Plan(64, 65f, -1.5f, Arena, Head(60f, -12f), false, 12f, true, true));
        Assert.False(s.Fleeing);
    }

    [Fact]
    public void Spin_AtTheArenaEnd_StopsRatherThanLeaving()
    {
        var s = new SpinnerDodge();
        Assert.Equal(0, s.Plan(96, 97f, -1.5f, Arena, Head(90f, -3f), true, 12f, true, false));
    }

    [Fact]
    public void LowNear_OnlyCountsAHeadAtThePlayersHeight()
    {
        Assert.True(SpinnerDodge.LowNear(-1.5f, Head(40f, -3f), 8f));
        Assert.False(SpinnerDodge.LowNear(-1.5f, Head(40f, -12f), 8f));
        Assert.False(SpinnerDodge.LowNear(-1.5f, Head(40f, -3f), 20f));
    }

    [Fact]
    public void BossMovement_SpinningHead_RunsAwayInsteadOfKiting()
    {
        var g = Flat(120);
        var bm = new BossMovement();
        var me = new PlayerKinematics(30f, 19f, 0f, 0f, true);
        // Head spinning 6 tiles to the right at the player's height, coming left: run left (away), not into it.
        var d = bm.Tick(new BossMoveInputs(me, g, new ArenaBounds(1, 118), Head(38f, 17.5f, -5.6f / 60f), null,
            WeaponStyle.Ranged, 25f, true, true, Spinning: true));
        Assert.Equal(-1, d.Dir);
    }

    private static ITileGrid Flat(int w)
    {
        var rows = new string[22];
        for (int y = 0; y < 20; y++) rows[y] = new string('.', w);
        rows[20] = rows[21] = new string('#', w);
        return ArrayTileGrid.Parse(rows).Grid;
    }
}

public class PartFocusTests
{
    [Fact]
    public void PicksTheVisibleHandWithLeastLife_ThenByDistance()
    {
        var parts = new[]
        {
            new PartFocus.Part(1, 600, 5f, true, true),
            new PartFocus.Part(2, 300, 15f, true, true),
            new PartFocus.Part(3, 100, 10f, false, true), // not visible
            new PartFocus.Part(4, 50, 10f, true, false),  // behind a wall
        };
        Assert.Equal(2, PartFocus.Pick(parts));
        Assert.Equal(5, PartFocus.Pick(new[] { new PartFocus.Part(5, 600, 5f, true, true), new PartFocus.Part(6, 600, 9f, true, true) }));
        Assert.Null(PartFocus.Pick(new[] { new PartFocus.Part(7, 600, 40f, true, true) }));
        Assert.Null(PartFocus.Pick(Array.Empty<PartFocus.Part>()));
    }

    [Theory]
    [InlineData("head", TargetPart.Main)]
    [InlineData("hands_first", TargetPart.PartsFirst)]
    [InlineData(" Hands ", TargetPart.PartsFirst)]
    public void ParsesTargetPart(string s, TargetPart want)
    {
        Assert.True(TargetParts.TryParse(s, out var p));
        Assert.Equal(want, p);
    }

    [Fact]
    public void ParsesSpazmatismFirst()
    {
        Assert.True(TargetParts.TryParse("spazmatism_first", out var p));
        Assert.Equal(TargetPart.SpazmatismFirst, p);
        Assert.Equal("spazmatism_first", TargetParts.Name(p));
    }

    [Fact]
    public void RejectsUnknownTargetPart() => Assert.False(TargetParts.TryParse("legs", out _));
}
