using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class SiegeWatchTests
{
    [Fact]
    public void ThreeHitsInAFewMinutesAtOneSpot_Alert_OncePerRepeatWindow()
    {
        var w = new SiegeWatch();
        Assert.Null(w.Hit(0, 10, 20, "Burning Sphere"));
        Assert.Null(w.Hit(50 * 60, 10.5f, 20, "Demon Sickle"));
        var a = w.Hit(100 * 60, 11, 20, "Burning Sphere");
        Assert.NotNull(a);
        Assert.Equal("Burning Sphere x2, Demon Sickle", SiegeWatch.Summary(a!));
        // Three more within the repeat window: quiet.
        Assert.Null(w.Hit(110 * 60, 11, 20, "Hellbat"));
        Assert.Null(w.Hit(120 * 60, 11, 20, "Hellbat"));
        Assert.Null(w.Hit(130 * 60, 11, 20, "Hellbat"));
        Assert.NotNull(w.Hit(100 * 60 + SiegeWatch.RepeatTicks, 11, 20, "Hellbat"));
    }

    [Fact]
    public void HitLandedOrMovingAwayOrSlowHits_NoAlert()
    {
        var w = new SiegeWatch();
        w.Hit(0, 10, 20, "Hellbat");
        w.Hit(60, 10, 20, "Hellbat");
        w.Landed();
        Assert.Null(w.Hit(120, 10, 20, "Hellbat"));

        w = new SiegeWatch();
        w.Hit(0, 10, 20, "Hellbat");
        w.Hit(60, 10, 20, "Hellbat");
        Assert.Null(w.Hit(120, 30, 20, "Hellbat")); // a new spot

        w = new SiegeWatch();
        w.Hit(0, 10, 20, "Hellbat");
        w.Hit(SiegeWatch.WindowTicks / 2, 10, 20, "Hellbat");
        Assert.Null(w.Hit(SiegeWatch.WindowTicks + 10, 10, 20, "Hellbat")); // the first one has aged out
    }
}
