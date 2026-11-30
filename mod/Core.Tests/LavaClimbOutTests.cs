using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Tests;

public class LavaClimbOutTests
{
    private static LavaClimbInputs In(bool lava, bool ground = false, bool placeable = false, bool block = true, int dir = 0,
        bool immune = false, bool other = false) => new(lava, immune, other, ground, 0f, placeable, block, dir);

    [Fact]
    public void InLava_SwimsUpWithJumpPulses_TowardTheDirection()
    {
        var r = new LavaClimbOut();
        int jumps = 0, releases = 0;
        for (int t = 0; t < 2 * LavaClimbOut.PulseTicks; t++)
        {
            var s = r.Tick(In(true, dir: -1));
            Assert.True(s.Active);
            Assert.Equal(-1, s.Dir);
            Assert.False(s.Place);
            if (s.Jump) jumps++; else releases++;
        }
        Assert.True(jumps > releases && releases >= 1);
    }

    [Fact]
    public void OutOfTheLavaAtTheTopOfAJump_PlacesTheBlockUnderTheFeet_ThenDoneOnLanding()
    {
        var r = new LavaClimbOut();
        r.Tick(In(true));
        var s = r.Tick(In(false, placeable: true));
        Assert.True(s.Active && s.Place);
        s = r.Tick(In(false, ground: true));
        Assert.True(s.Done);
        Assert.False(r.Active);
    }

    [Fact]
    public void NoBlock_NoPlace_ButStillSwims()
    {
        var r = new LavaClimbOut();
        r.Tick(In(true));
        var s = r.Tick(In(false, placeable: true, block: false));
        Assert.True(s.Active);
        Assert.False(s.Place);
    }

    [Fact]
    public void StandsDown_ForTheHookOrImmunity_AndNeverStartsOutOfLava()
    {
        var r = new LavaClimbOut();
        Assert.False(r.Tick(In(false)).Active);
        Assert.False(r.Tick(In(true, other: true)).Active);
        Assert.False(r.Tick(In(true, immune: true)).Active);
        Assert.True(r.Tick(In(true)).Active);
        Assert.False(r.Tick(In(true, other: true)).Active);
    }

    [Fact]
    public void FellBackWithoutLanding_TailEnds_NotDone()
    {
        var r = new LavaClimbOut();
        r.Tick(In(true));
        LavaClimbStep s = default;
        for (int t = 0; t < LavaClimbOut.TailTicks; t++) s = r.Tick(In(false));
        Assert.False(s.Active);
        Assert.False(s.Done);
    }
}
