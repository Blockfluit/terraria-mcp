using LlmPlayer.Core.Observe;

namespace LlmPlayer.Core.Tests;

public class PerfStatsTests
{
    [Fact]
    public void Rows_CountAvgMaxSlow_WorstFirst()
    {
        var s = new PerfStats();
        s.Record("a", 1, 0);
        s.Record("a", 3, 1);
        s.Record("b", 20, 2, "big");
        var rows = s.Rows();
        Assert.Equal("b", rows[0].Name);
        Assert.Equal(1, rows[0].Slow);
        Assert.Equal("big", rows[0].MaxDetails);
        var a = rows[1];
        Assert.Equal((2, 2.0, 3.0, 3.0, 0), (a.Count, a.AvgMs, a.MaxMs, a.LastMs, a.Slow));
    }

    [Fact]
    public void Logging_RateLimitedPerName_ButANewWorstAlwaysLogs()
    {
        var s = new PerfStats();
        Assert.False(s.Record("x", PerfStats.SlowMs - 1, 0));     // not slow
        Assert.True(s.Record("x", 10, 0));                       // first slow one
        Assert.False(s.Record("x", 9, 100));                     // slow again, too soon, not worse
        Assert.True(s.Record("x", 12, 200));                     // a new worst
        Assert.True(s.Record("x", 9, 200 + PerfStats.LogEveryMs)); // long enough since the last line
        Assert.True(s.Record("y", 10, 300));                     // names are independent
        Assert.Equal(4, s.Rows().Single(r => r.Name == "x").Slow);
    }

    [Fact]
    public void Record_OwnThreshold_ForWholeUpdates()
    {
        var s = new PerfStats();
        Assert.False(s.Record("update.mod", 20, 0, slowMs: PerfStats.UpdateSlowMs));
        Assert.True(s.Record("update.mod", 40, 0, slowMs: PerfStats.UpdateSlowMs));
    }

    [Fact]
    public void Reset_ForgetsEverything()
    {
        var s = new PerfStats();
        s.Record("a", 1, 0);
        s.Reset();
        Assert.Empty(s.Rows());
    }

    [Fact]
    public void UpdateBudget_SumsAndNamesTheWorst()
    {
        var b = new UpdateBudget();
        b.Begin();
        b.Add("tick", 2);
        b.Add("cmd:get_state", 30);
        b.Add("draw", 1);
        Assert.Equal(33, b.ModMs);
        Assert.Equal(("cmd:get_state", 30.0), (b.Worst, b.WorstMs));
        b.Begin();
        Assert.Equal(0, b.ModMs);
        Assert.Null(b.Worst);
    }
}
