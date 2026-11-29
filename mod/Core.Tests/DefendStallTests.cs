using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class DefendStallTests
{
    private static StallInputs Hover(float d = 5f) => new(Engaged: true, TaskPaused: true, Nearest: d, HitLanded: false, Hurt: false);

    private static int TicksUntilRelease(DefendStall g, Func<int, StallInputs> input, int max = 10_000)
    {
        for (int t = 0; t < max; t++)
            if (g.Tick(input(t)).Released) return t;
        return -1;
    }

    [Fact]
    public void HoveringOutOfReach_ReleasesTheTaskAfterStallTicks_Once()
    {
        var g = new DefendStall();
        // Eaters of Souls bobbing 4-6 tiles above a shelter roof: never closer than 1 tile below the first distance.
        int t = TicksUntilRelease(g, k => Hover(5f + 0.9f * MathF.Sin(k / 20f)));
        Assert.InRange(t, DefendStall.StallTicks - 1, DefendStall.StallTicks + 5);
        Assert.True(g.FirstRelease);
        Assert.True(g.Released);
        var d = g.Tick(Hover(5.5f));
        Assert.True(d.Suppress);
        Assert.False(d.Released);
        Assert.False(g.FirstRelease);
    }

    [Fact]
    public void HitsLanding_NeverRelease()
    {
        var g = new DefendStall();
        Assert.Equal(-1, TicksUntilRelease(g, k => Hover(8f) with { HitLanded = k % 120 == 0 }, 2000));
    }

    [Fact]
    public void TakingHits_NeverRelease()
    {
        var g = new DefendStall();
        Assert.Equal(-1, TicksUntilRelease(g, k => Hover(5f) with { Hurt = k % 200 == 0 }, 2000));
    }

    [Fact]
    public void ImminentContact_NeverReleases()
    {
        var g = new DefendStall();
        Assert.Equal(-1, TicksUntilRelease(g, _ => Hover(2f), 2000));
    }

    [Fact]
    public void ApproachingThreat_KeepsTheDefence()
    {
        var g = new DefendStall();
        // A zombie walking in from 16 tiles at 1 tile/s: closes 1 tile every 60 ticks.
        Assert.Equal(-1, TicksUntilRelease(g, k => Hover(16f - k / 60f), 13 * 60));
    }

    [Fact]
    public void Released_ReengagesWhenAThreatClosesIn_ThenReleasesAgainLater()
    {
        var g = new DefendStall();
        Assert.True(TicksUntilRelease(g, _ => Hover(5f)) > 0);
        var d = g.Tick(Hover(3.9f)); // dove 1.1 tiles closer
        Assert.False(d.Suppress);
        Assert.True(d.Reengaged);
        Assert.False(g.Released);
        Assert.True(TicksUntilRelease(g, _ => Hover(3.9f)) > 0);
        Assert.Equal(2, g.Releases);
        Assert.False(g.FirstRelease); // reported once per episode
    }

    [Fact]
    public void ReleasedAndHurt_Reengages()
    {
        var g = new DefendStall();
        TicksUntilRelease(g, _ => Hover(5f));
        Assert.False(g.Tick(Hover(5f) with { Hurt = true }).Suppress);
    }

    [Fact]
    public void IdleOrWait_IsNeverReleased()
    {
        var g = new DefendStall();
        Assert.Equal(-1, TicksUntilRelease(g, _ => Hover(5f) with { TaskPaused = false }, 2000));
    }

    [Fact]
    public void EpisodeEnds_AfterCalm_FirstReleaseAgain()
    {
        var g = new DefendStall();
        TicksUntilRelease(g, _ => Hover(5f));
        for (int i = 0; i < DefendStall.EpisodeEndTicks; i++) g.Tick(Hover() with { Engaged = false });
        Assert.False(g.Released);
        TicksUntilRelease(g, _ => Hover(5f));
        Assert.True(g.FirstRelease);
    }

    [Fact]
    public void ShortCalm_KeepsTheEpisode()
    {
        var g = new DefendStall();
        TicksUntilRelease(g, _ => Hover(5f));
        for (int i = 0; i < 10; i++) g.Tick(Hover() with { Engaged = false });
        Assert.True(g.Tick(Hover(5f)).Suppress);
    }

    [Fact]
    public void NoVisibleHostileDistance_IsNotProgress()
    {
        var g = new DefendStall();
        Assert.True(TicksUntilRelease(g, _ => Hover(float.PositiveInfinity)) > 0);
    }

    [Fact]
    public void ATarget_OrARecentContactHit_NeverStalls()
    {
        var g = new DefendStall();
        Assert.Equal(-1, TicksUntilRelease(g, _ => Hover(8f) with { Target = true }, 2000));
        g = new DefendStall();
        Assert.Equal(-1, TicksUntilRelease(g, _ => Hover(8f) with { HurtRecently = true }, 2000));
    }
}

public class PauseNoteTests
{
    [Fact]
    public void Format_NamesTheReflexTheHostileAndTheTime_KeepsTheProgress()
    {
        Assert.Equal("paused: auto-defend vs Eater of Souls (12 s)",
            LlmPlayer.Core.Tasks.PauseNote.Format("auto-defend", "Eater of Souls", 12 * 60 + 30, null));
        Assert.Equal("paused: surfacing for air (0 s) | walking: 30 tiles remaining",
            LlmPlayer.Core.Tasks.PauseNote.Format("surfacing for air", null, 5, "walking: 30 tiles remaining"));
    }

    [Fact]
    public void Runner_ShowsTheProgressView_ButFinishedReportsKeepTheTasksOwn()
    {
        var r = new LlmPlayer.Core.Tasks.TaskRunner<int>();
        var t = new FixedTask();
        r.Start(t, 0);
        r.ProgressView = p => "paused | " + p;
        Assert.Equal("paused | going", r.Current!.Progress);
        r.ProgressView = _ => throw new InvalidOperationException();
        Assert.Equal("going", r.Current!.Progress);
        r.ProgressView = p => "paused | " + p;
        r.Cancel("x", 0);
        Assert.Equal("going", r.LastFinished!.Progress);
    }

    private sealed class FixedTask : LlmPlayer.Core.Tasks.IGameTask<int>
    {
        public string Name => "fixed";
        public LlmPlayer.Core.Tasks.GameTaskStatus Tick(int ctx) => LlmPlayer.Core.Tasks.GameTaskStatus.Running;
        public string? Reason => null;
        public string? Progress => "going";
        public void OnCancel(int ctx) { }
    }
}
