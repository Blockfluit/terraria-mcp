using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Replans that alternate between routes (<see cref="FailedMoves"/>, <see cref="ReplanPolicy"/>). Seen in game (explore
/// {direction:"down", distance:500} from (4117,1470) in a cavern, Nightmare Pickaxe, 5044 Stone Blocks, 0 platforms):
/// "trying to get somewhere, it can't, takes another route, and on that route it eventually goes back to the original
/// one": five explore calls in a row ended "stuck: no progress for 20 s (at walking: 0/500 tiles)", the player wandering
/// 4127,1447 / 4121,1480 / 4117,1470. A move that failed wasn't remembered, so a replan from partway along route B scored
/// route A cheapest again; each plan walked a few steps (the consecutive-failure count reset) from a different tile (the
/// same-spot guard never fired). And "it often decides a couple of blocks in that it will take another route": the
/// periodic replan (every 2 s while the path crosses unseen tiles) took any new path, however slightly cheaper.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class ReplanLoopTests(ITestOutputHelper output)
{
    // ---- the rules ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(40f, 40f, false)]   // equal: keep
    [InlineData(40f, 34f, false)]   // 15% cheaper: keep
    [InlineData(20f, 12f, false)]   // 40% cheaper but only 8 tiles: keep
    [InlineData(100f, 70f, true)]   // 30% and 30 tiles cheaper: switch
    public void SwitchesOnlyForAClearlyCheaperRoute(float remaining, float candidate, bool expected) =>
        Assert.Equal(expected, ReplanPolicy.ShouldSwitch(remaining, candidate));

    [Fact]
    public void Adopt_KeepsTheCommittedTarget_TakesTheGoalItself()
    {
        var g = ArrayTileGrid.Parse(new[] { "..........", "XXXXXXXXXX" }).Grid;
        var cheap = new[] { new PathStep(new(1, 0), MoveKind.Walk) };
        var dear = Enumerable.Range(1, 8).Select(x => new PathStep(new(x, 0), MoveKind.Walk)).ToArray();
        // Another partial target, even a cheaper path: keep the current one.
        Assert.False(ReplanPolicy.Adopt(g, new(0, 0), dear, new(8, 0), true, cheap, new(1, 0), true));
        // The goal itself instead of a partial target: take it.
        Assert.True(ReplanPolicy.Adopt(g, new(0, 0), dear, new(8, 0), true, dear, new(8, 0), false));
    }

    [Fact]
    public void RouteCost_WorkAlreadyDoneIsFree()
    {
        var g = ArrayTileGrid.Parse(new[] { "....", "#..X", "XXXX" }).Grid;
        var dig = new[] { new PathStep(new(0, 0), MoveKind.Dig, new(0, 1)), new PathStep(new(0, 1), MoveKind.Fall) };
        var open = new[] { new PathStep(new(1, 0), MoveKind.Dig, new(1, 1)), new PathStep(new(1, 1), MoveKind.Fall) };
        Assert.True(RouteCost.Of(g, new(0, 0), dig) > RouteCost.Of(g, new(1, 0), open));
    }

    /// <summary>Lava that came into view beside the path being followed makes it dear: a periodic replan around it is
    /// taken (the follower alone only reports a blocked or unsupported path).</summary>
    [Fact]
    public void RouteCost_NewlySeenLavaBesideThePath_SwitchesAway()
    {
        var dry = ArrayTileGrid.Parse(new[] { "..........", "XXXXXXXXXX" }).Grid;
        var hot = ArrayTileGrid.Parse(new[] { "..........", "XXXXLXXXXX" }).Grid;
        var path = Enumerable.Range(1, 8).Select(x => new PathStep(new(x, 0), MoveKind.Walk)).ToArray();
        var other = Enumerable.Range(1, 8).Select(x => new PathStep(new(x, 0), MoveKind.Walk)).Concat(new[] { new PathStep(new(8, 0), MoveKind.StepUp) }).ToArray();
        Assert.False(ReplanPolicy.ShouldSwitch(RouteCost.Of(dry, new(0, 0), path), RouteCost.Of(dry, new(0, 0), other)));
        Assert.True(RouteCost.Of(hot, new(0, 0), path) >= RouteCost.LavaCost);
    }

    [Fact]
    public void FailedMoves_PenaltyThenExcluded_GivesUpWhenAMoveFailsAgainWithoutProgress()
    {
        var m = new FailedMoves();
        var a = new PathStep(new(5, 5), MoveKind.Jump);
        var b = new PathStep(new(9, 5), MoveKind.Fall);
        Assert.Null(m.Penalties());
        Assert.False(m.Record(new(3, 5), a, "stuck at Jump", 50));
        Assert.Equal(FailedMoves.Penalty, m.Penalties()![(new(3, 5), new(5, 5))]);
        Assert.False(m.Record(new(8, 5), b, "stuck at Fall", 51));
        // Back to A without getting closer: A → B → A.
        Assert.True(m.Record(new(3, 5), a, "stuck at Jump", 50));
        Assert.True(float.IsPositiveInfinity(m.Penalties()![(new(3, 5), new(5, 5))]));
        Assert.Contains("Jump (3,5)->(5,5) failed 2x (stuck at Jump)", m.Summary());
        // The same stand from a tile next to the failed move's start counts as the same move.
        Assert.True(float.IsPositiveInfinity(m.Penalties()![(new(4, 4), new(5, 5))]));
        Assert.False(m.Penalties()!.ContainsKey((new(1, 5), new(5, 5))));
    }

    [Fact]
    public void FailedMoves_ProgressBetweenFailures_KeepsGoing()
    {
        var m = new FailedMoves();
        var a = new PathStep(new(5, 5), MoveKind.Jump);
        Assert.False(m.Record(new(3, 5), a, "stuck", 50));
        m.Progress(40);
        Assert.False(m.Record(new(3, 5), a, "stuck", 40));
        // ...but it is never planned a third time.
        Assert.True(float.IsPositiveInfinity(m.Penalties()![(new(3, 5), new(5, 5))]));
        for (int i = 0; i < FailedMoves.MaxFailures - 2; i++)
            Assert.False(m.Record(new(20 + i, 5), new PathStep(new(22 + i, 5), MoveKind.Walk), "stuck", 41));
        Assert.True(m.Record(new(30, 5), new PathStep(new(32, 5), MoveKind.Walk), "stuck", 41));
    }

    // ---- two equal routes -----------------------------------------------------------------------------------------

    private const int ShaftL = 8, ShaftR = 53;

    /// <summary>A corridor (feet row 9) with a shaft down at each end (x 8..9 and 53..54) into a lower corridor (feet
    /// row 24); start (31,9) and goal (31,24) halfway between: two routes of about the same cost. Unbreakable rock.</summary>
    private static ArrayTileGrid TwoRoutes() =>
        new GridBuilder(64, 30).Fill(0, 0, 63, 29, 'X').Fill(4, 6, 59, 9, '.')
            .Fill(ShaftL, 10, ShaftL + 1, 24, '.').Fill(ShaftR, 10, ShaftR + 1, 24, '.').Fill(ShaftL, 21, ShaftR + 1, 24, '.')
            .Parse().Grid;

    private static readonly TilePoint TwoStart = new(31, 9), TwoGoal = new(31, 24);

    private static bool IntoShaft(TilePoint from, TilePoint to, int shaft) =>
        from.Y <= 9 && to.Y >= 10 && to.X >= shaft - 1 && to.X <= shaft + 1;

    private MoveToSim WalkTwo(Func<TilePoint, TilePoint, bool> blocked, bool keep, out MoveOutcome outcome, out MiniPhysics sim)
    {
        var g = TwoRoutes();
        sim = new MiniPhysics(g, TwoStart) { Platforms = 0 };
        var profile = RealTerrainFuzzTests.Profile() with { BuildItemCount = 0, PickPower = 0 };
        var move = new MoveToSim(g, sim, TwoGoal, profile, new PathOptions(), log: output.WriteLine) { Blocked = blocked, Keep = keep };
        outcome = move.Run(6000);
        foreach (var e in move.Events) output.WriteLine(e);
        output.WriteLine($"{outcome}: {move.Reason} after {sim.Ticks} ticks, {move.Plans} plans, switches {move.Switches}");
        return move;
    }

    /// <summary>The way down the left shaft can't be made: before, every replan from its edge took it again until
    /// "(repeatedly)"; now the failed move costs more and the right shaft is taken.</summary>
    [Fact]
    public void OneRouteBlocked_TakesTheOther()
    {
        var leftOnly = WalkTwo((f, t) => IntoShaft(f, t, ShaftL), keep: true, out var o1, out var s1);
        var rightOnly = WalkTwo((f, t) => IntoShaft(f, t, ShaftR), keep: true, out var o2, out var s2);
        Assert.Equal(MoveOutcome.Arrived, o1);
        Assert.Equal(MoveOutcome.Arrived, o2);
        // Whichever side the first plan took, at most one failure there before the other side.
        Assert.True(leftOnly.Events.Count(e => e.StartsWith("stuck")) <= 1, string.Join("\n", leftOnly.Events));
        Assert.True(rightOnly.Events.Count(e => e.StartsWith("stuck")) <= 1, string.Join("\n", rightOnly.Events));
        Assert.Null(s1.Hurt);
        Assert.Null(s2.Hurt);
    }

    /// <summary>Both ways down fail: A, B, then A again → stop at once naming both moves, well inside the 20 s stall
    /// watchdog (it used to walk back and forth until it).</summary>
    [Fact]
    public void BothRoutesBlocked_FailsFastWithTheFailedMoves()
    {
        var move = WalkTwo((f, t) => IntoShaft(f, t, ShaftL) || IntoShaft(f, t, ShaftR), keep: true, out var outcome, out var sim);
        Assert.Equal(MoveOutcome.Failed, outcome);
        Assert.Contains("routes keep failing", move.Reason);
        Assert.True(sim.Ticks < 20 * 60, $"took {sim.Ticks} ticks");
        Assert.True(move.Events.Count(e => e.StartsWith("stuck")) <= 3, string.Join("\n", move.Events));
    }

    /// <summary>The old loop for comparison: without the failed-move memory the same world never gets past the first
    /// shaft (each replan takes it again).</summary>
    [Fact]
    public void BothRoutesBlocked_Before_RepeatsTheSameRoute()
    {
        var move = WalkTwo((f, t) => IntoShaft(f, t, ShaftL) || IntoShaft(f, t, ShaftR), keep: false, out var outcome, out _);
        Assert.NotEqual(MoveOutcome.Arrived, outcome);
        Assert.DoesNotContain("routes keep failing", move.Reason ?? "");
    }

    /// <summary>The lower corridor is unseen on both sides of the goal (x 12..24 and 38..50), so every plan crosses
    /// Unknown and is redone every 2 s on the way. Nothing is blocked: the first route works, and no periodic replan may switch to the other one (the two cost
    /// about the same, and what comes into view doesn't touch the path being followed or only confirms it).</summary>
    [Fact]
    public void TwoEqualRoutes_PeriodicReplansKeepTheRoute()
    {
        var g = TwoRoutes();
        var known = new bool[64, 30];
        for (int y = 0; y < 30; y++)
            for (int x = 0; x < 64; x++)
                known[x, y] = !(y is >= 20 and <= 25 && (x is >= 12 and <= 24 || x is >= 38 and <= 50));
        int Run(bool keep, out MoveOutcome outcome, out int wasted)
        {
            var sim = new MiniPhysics(g, TwoStart) { Platforms = 0 };
            var profile = RealTerrainFuzzTests.Profile() with { BuildItemCount = 0, PickPower = 0 };
            var move = new MoveToSim(g, sim, TwoGoal, profile, new PathOptions(), fog: new FogGrid(g, (bool[,])known.Clone())) { Keep = keep };
            outcome = move.Run(6000);
            wasted = move.WastedTiles;
            foreach (var (st, t, partial) in move.PlanLog) output.WriteLine($"  plan {st} -> {t}{(partial ? " (partial)" : "")}");
            output.WriteLine($"keep={keep}: {outcome} {move.Reason} after {sim.Ticks} ticks, {move.Plans} plans, " +
                             $"periodic switches {move.PeriodicSwitches}, kept {move.KeptRoutes}, wasted {move.WastedTiles}");
            return move.PeriodicSwitches;
        }
        int before = Run(false, out var o0, out _);
        int after = Run(true, out var o1, out int wasted1);
        Assert.Equal(MoveOutcome.Arrived, o1);
        Assert.Equal(0, after);
        Assert.Equal(0, wasted1);
        Assert.True(after <= before);
    }

    // ---- the real cavern (Fixtures/RealTerrain/replan_loop.txt) ------------------------------------------------------

    private const int OX = 4050, OY = 1380;
    private static TilePoint P(int x, int y) => new(x - OX, y - OY);
    private static string W(TilePoint p) => $"({p.X + OX},{p.Y + OY})";

    /// <summary>The fair-vision tiles the planner saw ('?' unseen); the truth reads the unseen tiles as stone.</summary>
    private static (ArrayTileGrid View, ArrayTileGrid Truth) Cavern()
    {
        var rows = RealTerrainFuzzTests.Rows("replan_loop");
        return (ArrayTileGrid.Parse(rows).Grid, ArrayTileGrid.Parse(rows.Select(r => r.Replace('?', '#')).ToArray()).Grid);
    }

    private static MovementProfile Kit() =>
        JumpModel.Apply(new MovementProfile(PickPower: 65, BuildItemCount: 5044, BuildPlatformCount: 0), PlayerPhysics.Vanilla);

    /// <summary>
    /// explore down's legs, as ExploreTask runs them: the deepest visible standable spot ahead (<see cref="ExploreTargets.Ahead"/>,
    /// 40 rows, ±15 columns), a walk there (<see cref="MoveToSim"/>), a failed target never again, up to 5 legs. The way
    /// into the funnel under the start ((4119..4124, 1474..1493): 1-wide rock pillars and 1-2 wide gaps, where the game's
    /// hitbox and the sim's differ) can't be made in game: every move ending in (part of) it is blocked here. The walks
    /// have to give up on it with a reason or find another way down, never stall until the 20 s watchdog, and never go back
    /// to a move that already failed after trying another (the A → B → A loop).
    /// </summary>
    [Theory]
    [InlineData(true, 4119, 1474, 4124, 1493)]
    [InlineData(false, 4119, 1474, 4124, 1493)]
    [InlineData(true, 4122, 1483, 4123, 1493)]
    [InlineData(true, 4119, 1480, 4126, 1493)]
    public void Cavern_ExploreDown_FunnelBlocked_NoLoop(bool keep, int bx0, int by0, int bx1, int by1)
    {
        var (view, truth) = Cavern();
        var known = new bool[view.Width, view.Height];
        for (int y = 0; y < view.Height; y++)
            for (int x = 0; x < view.Width; x++)
                known[x, y] = view.Get(x, y).Kind != TileKind.Unknown;
        var fog = new FogGrid(truth, known);
        var start = P(4117, 1470);
        var sim = new MiniPhysics(truth, start) { PickPower = 65, Platforms = 0, Blocks = 5044 };
        bool Funnel(TilePoint t) => t.X >= P(bx0, 0).X && t.X <= P(bx1, 0).X && t.Y >= P(0, by0).Y && t.Y <= P(0, by1).Y;
        var failed = new List<TilePoint>();
        int worstLegTicks = 0, loops = 0;
        var failures = new FailedMoves(); // explore's legs share one (ExploreTask._walkFailures)
        var stalls = new List<string>();
        string? last = null;
        for (int leg = 0; leg < 5; leg++)
        {
            var here = sim.StandingTile;
            var target = ExploreTargets.Ahead(fog, here, 1, false, 40, 15, new MovementProfile(), failed);
            if (target is not { } t) { last = "no target"; break; }
            int t0 = sim.Ticks;
            var move = new MoveToSim(truth, sim, t, Kit(), new PathOptions(), fog: fog) { Blocked = (f, to) => Funnel(to), Keep = keep, Failures = keep ? failures : new FailedMoves() };
            var outcome = move.Run(sim.Ticks + 3000);
            int ticks = sim.Ticks - t0;
            worstLegTicks = Math.Max(worstLegTicks, ticks);
            loops += Loops(move);
            output.WriteLine($"leg {leg} {W(here)} -> {W(t)}: {outcome} {move.Reason} ({ticks} ticks, {move.Plans} plans, " +
                             $"switches {move.Switches}, wasted {move.WastedTiles})");
            foreach (var e in move.Events) output.WriteLine("   " + e);
            last = move.Reason;
            if (move.Reason?.StartsWith("stuck: no progress") == true) stalls.Add($"leg {leg}: {move.Reason}");
            if (outcome == MoveOutcome.Arrived) continue;
            Assert.Null(sim.Hurt);
            failed.Add(t);
        }
        output.WriteLine($"end at {W(sim.StandingTile)}: {last}; worst leg {worstLegTicks} ticks, loops {loops}");
        if (!keep) return; // the old loop, for the log
        Assert.Null(sim.Hurt);
        Assert.Equal(0, loops);
        Assert.Empty(stalls); // never the 20 s stall watchdog
        Assert.True(sim.Ticks < 5 * 20 * 60, $"{sim.Ticks} ticks in all");
    }

    /// <summary>Failures of a move (same step from the same tile) that come back after a different failure in between:
    /// the walk went from route A to B and back to A.</summary>
    private static int Loops(MoveToSim move)
    {
        var fails = move.Events.Where(e => e.StartsWith("stuck") || e.StartsWith("path changed")).ToList();
        int n = 0;
        for (int i = 2; i < fails.Count; i++)
            if (fails[i] != fails[i - 1] && fails.Take(i - 1).Contains(fails[i])) n++;
        return n;
    }
}
