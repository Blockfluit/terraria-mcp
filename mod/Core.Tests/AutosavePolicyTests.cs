using LlmPlayer.Core.Control;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class AutosavePolicyTests
{
    [Fact]
    public void FirstTickNeverSaves_EvenWithFlagsAlreadySet()
    {
        var p = new AutosavePolicy();
        Assert.Null(p.Tick(0, 12, false, false));
        Assert.Null(p.Tick(1, 12, false, false));
    }

    [Fact]
    public void DownedFlagEdgeSavesAtOnce_EvenWithABossAlive()
    {
        var p = new AutosavePolicy();
        p.Tick(0, 5, true, false);
        Assert.Equal("boss_killed", p.Tick(1, 6, true, false));
        Assert.Null(p.Tick(2, 6, true, false));
    }

    [Fact]
    public void BossEdgeDuringASaveWaitsForIt()
    {
        var p = new AutosavePolicy();
        p.Tick(0, 5, false, false);
        Assert.Null(p.Tick(1, 6, false, true));
        Assert.Null(p.Tick(2, 6, false, true));
        Assert.Equal("boss_killed", p.Tick(3, 6, false, false));
    }

    [Fact]
    public void TimerSavesEveryTenMinutes_NotDuringAFightOrASave()
    {
        var p = new AutosavePolicy();
        p.Tick(0, 5, false, false);
        Assert.Null(p.Tick(599, 5, false, false));
        Assert.Null(p.Tick(600, 5, true, false));
        Assert.Null(p.Tick(601, 5, false, true));
        Assert.Equal("timer", p.Tick(602, 5, false, false));
        Assert.Null(p.Tick(1201, 5, false, false));
        Assert.Equal("timer", p.Tick(1202, 5, false, false));
    }

    [Fact]
    public void ManualSaveRestartsTheTimer()
    {
        var p = new AutosavePolicy();
        p.Tick(0, 5, false, false);
        p.Saved(500);
        Assert.Null(p.Tick(700, 5, false, false));
        Assert.Equal("timer", p.Tick(1100, 5, false, false));
    }
}
