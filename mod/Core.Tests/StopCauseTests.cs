using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Observe;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>The stop metric's causes and planned stops (instance 0: "55 full stops mid-path (58 per minute)").</summary>
public class StopCauseTests
{
    private static PathStep S(int x, int y, MoveKind k) => new(new TilePoint(x, y), k);

    [Fact]
    public void Of_NamesTheEventOrTheStep()
    {
        var walk = new[] { S(1, 0, MoveKind.Walk), S(2, 0, MoveKind.Walk), S(3, 0, MoveKind.Walk), S(4, 0, MoveKind.Walk), S(5, 0, MoveKind.Walk), S(6, 0, MoveKind.Walk) };
        Assert.Equal("torch", StopCause.Of(500, 500, true, walk));
        Assert.Equal("after reflex", StopCause.Of(500, 10, false, walk));
        Assert.Equal("replan", StopCause.Of(5, 500, false, walk));
        Assert.Equal("Walk", StopCause.Of(500, 500, false, walk));
        Assert.Equal("path end", StopCause.Of(500, 500, false, walk.Take(2)));
        Assert.Equal("before Dig", StopCause.Of(500, 500, false, new[] { S(1, 0, MoveKind.Walk), S(1, 0, MoveKind.Dig), S(2, 0, MoveKind.Walk) }));
        Assert.Equal("Walk→Jump", StopCause.Of(500, 500, false, new[] { S(1, 0, MoveKind.Walk), S(4, -2, MoveKind.Jump), S(5, -2, MoveKind.Walk), S(6, -2, MoveKind.Walk), S(7, -2, MoveKind.Walk) }));
        Assert.Equal("no path", StopCause.Of(500, 500, false, Array.Empty<PathStep>()));
    }

    [Fact]
    public void PlannedStop_BeforeWorkOnlyAtTheStandItWorksFrom()
    {
        var steps = new[] { S(5, 0, MoveKind.Walk), S(5, 0, MoveKind.Dig), S(6, 0, MoveKind.Walk) };
        Assert.True(PlannedStop.BeforeWork(steps, 4, 0));
        Assert.True(PlannedStop.BeforeWork(steps, 5, 0));
        Assert.False(PlannedStop.BeforeWork(steps, 2, 0));
        Assert.False(PlannedStop.BeforeWork(new[] { S(5, 0, MoveKind.Walk), S(6, 0, MoveKind.Walk) }, 5, 0));
        Assert.True(PlannedStop.IsWork(MoveKind.BuildPlatform) && PlannedStop.IsWork(MoveKind.Hook) && !PlannedStop.IsWork(MoveKind.Jump));
    }

    [Fact]
    public void Report_NamesTheTopCausesOfFullStops()
    {
        var m = new PlayMetrics();
        long tick = 100;
        void Tick(float vx, string? cause) => m.Sample(new MetricSample
        {
            Kind = "move_to", RunId = 1, RunKind = "move_to", X = tick, Y = 0, VelX = vx, MaxSpeed = 3f, RunAccel = 0.08f,
            OnPath = true, Flat = true, StopCause = cause,
        }, tick++);
        for (int i = 0; i < 12; i++)
        {
            for (int t = 0; t < 60; t++) Tick(3f, null);
            Tick(0f, i % 3 == 0 ? "Walk→Jump" : "before Dig");
        }
        var r = m.Report();
        Assert.Equal(8, r.StopCauses["before Dig"]);
        Assert.Equal(4, r.StopCauses["Walk→Jump"]);
        Assert.Contains(r.Flags, f => f.Contains("full stops mid-path") && f.Contains("mostly before Dig 8, Walk→Jump 4"));
    }
}
