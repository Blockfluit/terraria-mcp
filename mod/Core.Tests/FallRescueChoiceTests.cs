using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>The rope catch and the hook rescue are one decision (<see cref="FallRescueChoice"/>): seen in play, they
/// alternated at a roped shaft's top and move_to looped.</summary>
public class FallRescueChoiceTests
{
    private static FallRescueInputs Fall(bool rope, bool hookBusy = false, bool lava = false) => new(true, true, rope, hookBusy, lava);
    private static readonly FallRescueInputs Standing = new(false, false, false, false, false);

    [Fact]
    public void FatalFall_PastARope_IsTheRopes_AndTheHookStaysIn()
    {
        var c = new FallRescueChoice();
        for (int t = 0; t < 40; t++) Assert.Equal(FallRescueWay.Rope, c.Decide(Fall(rope: true)));
    }

    [Fact]
    public void NoRope_TheHook()
    {
        var c = new FallRescueChoice();
        Assert.Equal(FallRescueWay.Hook, c.Decide(Fall(rope: false)));
    }

    [Fact]
    public void ALatchedHook_OwnsTheRescue_UntilReleased()
    {
        var c = new FallRescueChoice();
        Assert.Equal(FallRescueWay.Hook, c.Decide(Fall(rope: true, hookBusy: true)));
        // Released, falling past the rope again: still the hook's turn for a while (no steering to the rope at once) …
        for (int t = 0; t < FallRescueChoice.SwitchTicks - 1; t++) Assert.Equal(FallRescueWay.Hook, c.Decide(Fall(rope: true)));
        // … then the rope, and it stays the rope.
        Assert.Equal(FallRescueWay.Rope, c.Decide(Fall(rope: true)));
        for (int t = 0; t < 30; t++) Assert.Equal(FallRescueWay.Rope, c.Decide(Fall(rope: true)));
    }

    [Fact]
    public void RopeFlickeringInAndOutOfReach_NeverAlternates()
    {
        var c = new FallRescueChoice();
        var ways = new List<FallRescueWay>();
        // The rope is catchable on most ticks, out of reach for a few now and then (the body drifts a column).
        for (int t = 0; t < 200; t++) ways.Add(c.Decide(Fall(rope: t % 12 < 9)));
        Assert.All(ways, w => Assert.Equal(FallRescueWay.Rope, w));
    }

    [Fact]
    public void RopeOutOfReachForGood_TheHookTakesOver_Once()
    {
        var c = new FallRescueChoice();
        Assert.Equal(FallRescueWay.Rope, c.Decide(Fall(rope: true)));
        var ways = Enumerable.Range(0, 60).Select(_ => c.Decide(Fall(rope: false))).ToList();
        Assert.Equal(FallRescueChoice.SwitchTicks - 1, ways.TakeWhile(w => w == FallRescueWay.Rope).Count());
        Assert.All(ways.Skip(FallRescueChoice.SwitchTicks - 1), w => Assert.Equal(FallRescueWay.Hook, w));
    }

    [Fact]
    public void Lava_IsAlwaysTheHooks()
    {
        var c = new FallRescueChoice();
        c.Decide(Fall(rope: true));
        Assert.Equal(FallRescueWay.Hook, c.Decide(Fall(rope: true, lava: true)));
    }

    [Fact]
    public void TheKeptWay_OutlastsAShortLanding_ThenFades()
    {
        var c = new FallRescueChoice();
        c.Decide(Fall(rope: true));
        for (int t = 0; t < 30; t++) Assert.Equal(FallRescueWay.None, c.Decide(Standing));
        // Falling again right away without the rope in reach: still the rope's episode for a moment.
        Assert.Equal(FallRescueWay.Rope, c.Decide(Fall(rope: false)));
        for (int t = 0; t <= FallRescueChoice.HoldTicks; t++) c.Decide(Standing);
        Assert.Equal(FallRescueWay.None, c.Kept);
        Assert.Equal(FallRescueWay.Hook, c.Decide(Fall(rope: false)));
    }
}
