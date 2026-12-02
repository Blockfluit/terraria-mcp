using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class FistDodgeTests
{
    // Player feet-left at (40, 0): centre x 41, centre y ~ -1.3. A fist 25 rows below.
    private static PlayerKinematics Me(float vx = 0f) => new(40f, 0f, vx, 0f, true);
    private static EnemyMotion Fist(float cx, float cy, float vx = 0f, float vy = 0f) => new(cx, cy, 1.25f, 1.25f, vx, vy);

    [Fact]
    public void NoFistBusy_LeavesThePlan() => Assert.Null(FistDodge.Plan(Me(), new EnemyMotion[0], 0, true, true));

    [Fact]
    public void WindUp_StandingStill_StartsRunning()
    {
        var d = FistDodge.Plan(Me(), new[] { Fist(41f, 24f) }, 0, true, true);
        Assert.NotNull(d);
        Assert.NotEqual(0, d);
    }

    [Fact]
    public void WindUp_KeepsTheWayItRuns_AndRespectsTheArena()
    {
        Assert.Equal(-1, FistDodge.Plan(Me(-0.3f), new[] { Fist(41f, 24f) }, 0, true, true));
        Assert.Equal(1, FistDodge.Plan(Me(-0.3f), new[] { Fist(41f, 24f) }, 0, false, true));
    }

    [Fact]
    public void PunchAimedWhereItStood_KeepsRunning()
    {
        // Running right at 6 px/tick; a punch launched at the spot it was at 10 ticks ago (3.75 tiles behind), straight up.
        var punch = Fist(41f - 3.75f, 20f, 0f, -0.75f);
        Assert.Equal(1, FistDodge.Plan(Me(6f / 16f), new[] { punch }, 1, true, true));
    }

    [Fact]
    public void PunchCrossingThePathAhead_TurnsBack()
    {
        // Running right at 6 px/tick into the line of a punch that crosses the row 9.4 tiles ahead in 25 ticks.
        var punch = Fist(41f + 9.4f, -1.3f + 25 * 0.75f, 0f, -0.75f);
        Assert.True(FistDodge.MinGap(Me(6f / 16f), new[] { punch }, 1) < 0f);
        Assert.Equal(-1, FistDodge.Plan(Me(6f / 16f), new[] { punch }, 1, true, true));
    }

    [Fact]
    public void PunchStraightAtAStandingPlayer_RunsOut()
    {
        var punch = Fist(41f, 20f, 0f, -0.75f);
        Assert.True(FistDodge.MinGap(Me(), new[] { punch }, 0) < 0f);
        Assert.NotEqual(0, FistDodge.Plan(Me(), new[] { punch }, 0, true, true));
    }

    [Fact]
    public void WindUp_SweepsOverTheBody()
    {
        var windup = new[] { Fist(41f, 24f) };
        // Standing just right of the body (centre 41, body 40): across it to the far side; in the band: on; 20 tiles
        // off: back, but not while a wind-up is on and it runs fast (the launch could come mid-turn): it turns once the
        // punch flies.
        Assert.Equal(-1, FistDodge.Plan(Me(), windup, 0, true, true, 40f));
        Assert.Equal(1, FistDodge.Plan(Me(0.3f), windup, 0, true, true, 21f));
        Assert.Equal(-1, FistDodge.Plan(Me(0.3f), new[] { Fist(30f, 10f, 0f, -0.75f) }, -1, true, true, 21f));
        Assert.Equal(-1, FistDodge.Plan(Me(-0.3f), windup, 1, true, true, 35f));
    }

    [Fact]
    public void PunchThatPassedUp_KeepsItsColumnClear()
    {
        // A fist punched straight up through the row at x 44 and is 5 rows above now: it will come back down there.
        var passed = Fist(44f, -6.3f, 0f, -0.75f);
        Assert.Equal(44f, FistDodge.PassedUp(passed, -1.3f));
        Assert.Null(FistDodge.PassedUp(new EnemyMotion(44f, -6.3f, 0.25f, 0.25f, 0f, -0.75f), -1.3f)); // a small shot
        Assert.True(FistDodge.MinGap(Me(6f / 16f), new[] { passed }, 1) < 0f);
        Assert.NotEqual(1, FistDodge.Plan(Me(), new[] { passed }, 1, true, true)); // not across it
    }
}
