using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Seen in game (instance 0, the Underworld roof, Hardmode, Grappling Hook): move_to (3612,1735) from (4048,2150) failed
/// with "stuck at HookHang (4001,2147) (the throw from this hang wouldn't hold): routes keep failing" after four such
/// throws from four hangs and stands around the 2-wide shaft x4000-4001 (fixture hook_hang_real, real fair-vision tiles).
/// The planner aims a throw from a planned hang from exactly <see cref="HookSim.HangPx"/>; the ride checks it from where
/// the body really hangs (accepted up to 0.07 tiles off), and from a pixel off a quarter of those throws latch another
/// tile or don't hold. Now the ride re-aims from the real hang (<see cref="HookSim.AimFromHang"/>), the planner keeps only
/// throws that hold from <see cref="HookSim.HangSlackPx"/> off, a hook still out while standing is let go first, and a
/// tile two hook moves failed at is avoided for the walk.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class HookHangRealTests(ITestOutputHelper output)
{
    private const int OX = 3980, OY = 2125, Pad = 8;

    /// <summary>The fixture with <see cref="Pad"/> rows of open air above it, shifted by (-<see cref="DX"/>, -<see cref="DY"/>)
    /// from its world coordinates: MiniPhysics' collision epsilon (0.001 px) is below float resolution at x = 64000 px, so
    /// at the real coordinates a body flush with a wall reads as inside it. <see cref="P"/> maps a world tile.</summary>
    internal const int DX = 3880, DY = 2025;
    internal static TilePoint P(int x, int y) => new(x - DX, y - DY);

    internal static ArrayTileGrid World()
    {
        var rows = RealTerrainFuzzTests.Rows("hook_hang_real");
        var all = Enumerable.Repeat(new string('.', rows[0].Length), Pad).Concat(rows).ToArray();
        var g = ArrayTileGrid.Parse(all).Grid;
        var t = new TileInfo[g.Width, g.Height];
        for (int x = 0; x < g.Width; x++)
            for (int y = 0; y < g.Height; y++)
                t[x, y] = g.Get(x, y);
        return new ArrayTileGrid(OX - DX, OY - Pad - DY, t);
    }

    /// <summary>The kit at the time: Orichalcum Pickaxe, Grappling Hook, no platforms left.</summary>
    internal static MovementProfile Kit(int platforms = 0) =>
        JumpModel.Apply(new MovementProfile(PickPower: 190, BuildItemCount: platforms, BuildPlatformCount: platforms), PlayerPhysics.Vanilla)
            with { Hook = HookStats.GrapplingHook };

    private (MoveOutcome Outcome, MoveToSim Move, MiniPhysics Sim) Climb(TilePoint start, (float X, float Y) jitter)
    {
        var g = World();
        var sim = new MiniPhysics(g, start) { PickPower = 190, Platforms = 0, Hook = HookStats.GrapplingHook, HangJitterPx = jitter };
        var move = new MoveToSim(g, sim, P(3985, 2127), Kit(), new PathOptions(), log: output.WriteLine);
        var outcome = move.Run(8000);
        output.WriteLine($"{outcome}: {move.Reason} after {sim.Ticks} ticks, {move.Replans} replans, hooks {sim.HookShots}: {string.Join(" | ", move.Events)}");
        return (outcome, move, sim);
    }

    /// <summary>Up the real 2-wide shaft with the body resting a pixel off each planned hang (the engine's pull; the sim
    /// otherwise rests exactly where HookSim says). Before: 3 of 9 runs refused a throw ("wouldn't hold") and replanned.</summary>
    [Theory]
    [InlineData(4003, 2150, 0f, 0f)]
    [InlineData(4003, 2150, 0f, 1f)]
    [InlineData(4003, 2150, 0f, -1f)]
    [InlineData(4003, 2150, 1f, 0f)]
    [InlineData(4003, 2150, 1f, 1f)]
    [InlineData(4030, 2136, 0f, 1f)]
    [InlineData(4030, 2136, 0f, -1f)]
    [InlineData(4030, 2136, 1f, 0f)]
    [InlineData(4030, 2136, 1f, -1f)]
    public void ShaftClimb_HangsAPixelOff_EveryThrowHolds(int sx, int sy, float jx, float jy)
    {
        var (outcome, move, sim) = Climb(P(sx, sy), (jx, jy));
        Assert.Equal(MoveOutcome.Arrived, outcome);
        Assert.Null(sim.Hurt);
        Assert.DoesNotContain(move.Events, e => e.Contains("wouldn't hold"));
        Assert.True(sim.HookShots >= 3);
    }

    /// <summary>Every throw the planner plans from a planned hang (not the body's own) holds from a body resting
    /// <see cref="HookSim.HangSlackPx"/> off it, with the aim the ride corrects to.</summary>
    [Theory]
    [InlineData(4003, 2150)]
    [InlineData(4030, 2136)]
    [InlineData(4048, 2150)]
    public void PlannedThrowsFromPlannedHangs_HoldFromAPixelOff(int sx, int sy)
    {
        var g = World();
        var r = Pathfinder.FindPath(g, P(sx, sy), P(3985, 2127), Kit(), new PathOptions());
        Assert.True(r.Success, r.FailureReason);
        PathStep? prev = null;
        int checkedThrows = 0;
        foreach (var st in r.Steps)
        {
            if (prev is { Kind: MoveKind.HookHang, WorkTile: { } hangLatch } h && st.Kind is MoveKind.Hook or MoveKind.HookHang)
            {
                var (hx, hy) = HookSim.HangPx(hangLatch, HookSim.HangSide(h.Pos, hangLatch));
                Assert.True(HookSim.HoldsFromSlackHang(g, hx, hy, st.Aim ?? st.WorkTile!.Value, st.WorkTile!.Value, HookStats.GrapplingHook, PlayerPhysics.Vanilla),
                    $"{st.Kind} {st.Pos} from the hang {h.Pos}");
                checkedThrows++;
            }
            prev = st;
        }
        output.WriteLine($"{checkedThrows} throws from planned hangs: {string.Join(" ", r.Steps.Select(s => s.Kind + "" + s.Pos))}");
        Assert.True(checkedThrows > 0);
    }

    /// <summary>Thrown from a body hanging a pixel off the planned hang, the planned aim misses the planned tile about a
    /// quarter of the time on this fixture; <see cref="HookSim.AimFromHang"/> finds another aim that reaches it for most.</summary>
    [Fact]
    public void OffHang_AnotherAimReachesThePlannedTile()
    {
        var g = World();
        var hook = HookStats.GrapplingHook;
        var phys = PlayerPhysics.Vanilla;
        int fragile = 0, recovered = 0;
        for (int lx = 115; lx <= 132; lx++)
            for (int ly = 103; ly <= 125; ly++)
            {
                if (g.Get(lx, ly).Kind != TileKind.Solid) continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    var (hx, hy) = HookSim.HangPx(new(lx, ly), side);
                    var node = HookSim.HangTile(new(lx, ly), side);
                    bool clear = true;
                    for (int c = node.X; c <= node.X + 1; c++)
                        for (int row = node.Y - 2; row <= node.Y; row++)
                            if (g.Get(c, row).BlocksBody) clear = false;
                    if (!clear || HookSim.Bad(g, hx, hy)) continue;
                    for (int ax = lx - 12; ax <= lx + 12; ax++)
                        for (int ay = ly - 16; ay <= ly; ay++)
                        {
                            if (g.Get(ax, ay).Kind != TileKind.Solid) continue;
                            float cx = hx + PlayerPhysics.HitboxWidthPx / 2f, cy = hy + PlayerPhysics.HitboxHeightPx / 2f;
                            if (HookSim.Shoot(g, cx, cy, new(ax, ay), hook, out _, phys) is not { } latch) continue;
                            if (!HookSim.HoldsFromHang(g, hx, hy, new(ax, ay), latch, hook, phys)) continue;
                            if (HookSim.HoldsFromHang(g, hx, hy + 1f, new(ax, ay), latch, hook, phys)) continue;
                            fragile++;
                            if (HookSim.AimFromHang(g, hx, hy + 1f, new(ax, ay), latch, hook, phys) != null) recovered++;
                        }
                }
            }
        output.WriteLine($"throws that miss from 1 px lower: {fragile}, re-aimed onto the same tile: {recovered}");
        Assert.True(fragile > 100);
        Assert.True(recovered * 10 >= fragile * 7, $"{recovered} of {fragile}");
    }

    /// <summary>Standing on a floor with the hook still latched (the step was planned from the stand): the ride lets go
    /// with a fresh jump press first instead of judging the throw as one from a hang.</summary>
    [Fact]
    public void LatchedWhileStanding_LetsGoFirst()
    {
        var g = World();
        var stand = P(4003, 2150);
        var ride = new HookRide(stand, P(4000, 2147), P(4001, 2148), toStand: false, PlayerPhysics.Vanilla, stats: HookStats.GrapplingHook);
        var k = new PlayerKinematics(stand.X + PlayerPhysics.CenterOffset, stand.Y, 0f, 0f, true);
        var intent = default(ControlIntent);
        Assert.Equal(HookRideStatus.Riding, ride.Tick(k, new HookState(false, P(3999, 2148)), g, ref intent));
        Assert.True(intent.Jump);
        Assert.False(intent.Hook);
        // Hook gone: gets set on the stand and throws.
        for (int t = 0; t < 5 && !intent.Hook; t++)
        {
            intent = default;
            Assert.Equal(HookRideStatus.Riding, ride.Tick(k, default, g, ref intent));
        }
        Assert.True(intent.Hook);
    }

    /// <summary>Latched on another tile than planned: the walk is told only once the pull has left the body at rest (a plan
    /// made from a body still on its way plans the next shot from where the body won't hang).</summary>
    [Fact]
    public void LatchedElsewhere_ReportedOnceAtRest()
    {
        var g = World();
        var stand = P(4003, 2150);
        var ride = new HookRide(stand, P(4000, 2147), P(4001, 2148), toStand: false, PlayerPhysics.Vanilla, stats: HookStats.GrapplingHook);
        var k = new PlayerKinematics(stand.X + PlayerPhysics.CenterOffset, stand.Y, 0f, 0f, true);
        var intent = default(ControlIntent);
        ride.Tick(k, default, g, ref intent); // set and throw
        Assert.True(intent.Hook);
        var other = new HookState(false, P(4000, 2140));
        intent = default;
        Assert.Equal(HookRideStatus.Riding, ride.Tick(k, other, g, ref intent)); // latched: pull starts
        var moving = k with { VelY = -5f, OnGround = false };
        for (int t = 0; t < 5; t++) Assert.Equal(HookRideStatus.Riding, ride.Tick(moving, other, g, ref intent));
        var still = k with { VelY = 0f, OnGround = false };
        Assert.Equal(HookRideStatus.Riding, ride.Tick(still, other, g, ref intent));
        Assert.Equal(HookRideStatus.Elsewhere, ride.Tick(still, other, g, ref intent));
    }

    /// <summary>A failed hook move keeps every later plan of the walk off the tile it latched; after
    /// <see cref="FailedMoves.HookGiveUp"/> of them the walk plans without the hook (a new leg may try it again), and a
    /// hook move failing again never ends the walk by itself.</summary>
    [Fact]
    public void FailedHookMoves_AvoidTheLatch_ThenTheHook()
    {
        var m = new FailedMoves();
        var latch = new TilePoint(10, 5);
        Assert.False(m.Record(new(3, 9), new PathStep(new(11, 6), MoveKind.HookHang, latch), "latched another tile than planned", 50));
        Assert.Contains(latch, m.BadLatches()!);
        Assert.False(m.HooksOff);
        Assert.False(m.Record(new(3, 9), new PathStep(new(11, 6), MoveKind.HookHang, new TilePoint(12, 5)), "latched another tile than planned", 50));
        Assert.True(m.HooksOff);
        m.NewGoal();
        Assert.False(m.HooksOff);
        Assert.Equal(2, m.BadLatches()!.Count);
        // A walk move failing twice rules out no latch.
        var w = new FailedMoves();
        w.Record(new(3, 9), new PathStep(new(6, 7), MoveKind.Jump), "stuck", 50);
        w.Record(new(3, 9), new PathStep(new(6, 7), MoveKind.Jump), "stuck", 40);
        Assert.Null(w.BadLatches());
        Assert.False(w.HooksOff);
    }

    [Fact]
    public void AvoidLatches_PlansNoHookMoveLatchingThem()
    {
        var g = World();
        var r = Pathfinder.FindPath(g, P(4003, 2150), P(3985, 2127), Kit(), new PathOptions());
        Assert.True(r.Success, r.FailureReason);
        var used = r.Steps.Where(s => s.Kind is MoveKind.Hook or MoveKind.HookHang).Select(s => s.WorkTile!.Value).ToHashSet();
        Assert.NotEmpty(used);
        var again = Pathfinder.FindPath(g, P(4003, 2150), P(3985, 2127), Kit(), new PathOptions(AvoidLatches: used));
        Assert.DoesNotContain(again.Steps, s => s.Kind is MoveKind.Hook or MoveKind.HookHang && used.Contains(s.WorkTile!.Value));
    }
}

/// <summary>Diagnostic (HH_STATS=1): move_to with the hook over the whole fixture, every start to three goals, the body
/// resting 0 or 1 px off each planned hang. Not asserted.</summary>
public class HookHangStats(ITestOutputHelper output)
{
    [Fact]
    public void JitterStats()
    {
        if (Environment.GetEnvironmentVariable("HH_STATS") != "1") return;
        var g0 = HookHangRealTests.World();
        var starts = new List<TilePoint>();
        for (int x = 3981; x <= 4058; x += 3)
            for (int y = 2128; y <= 2164; y++)
            {
                var p = HookHangRealTests.P(x, y);
                if (RealTerrainFuzzTests.Standable(g0, p)) { starts.Add(p); y += 3; }
            }
        var goals = new[] { HookHangRealTests.P(3985, 2127), HookHangRealTests.P(3996, 2126), HookHangRealTests.P(4054, 2124) };
        var jit = new (float, float)[] { (0, 0), (0, 1), (1, 0), (0, -1), (1, 1) };
        int runs = 0, arrived = 0, wouldnt = 0, hookFails = 0, replans = 0;
        long ticks = 0;
        foreach (var s in starts)
            foreach (var goal in goals)
                foreach (var j in jit)
                {
                    var g = HookHangRealTests.World();
                    var sim = new MiniPhysics(g, s) { PickPower = 190, Platforms = 0, Hook = HookStats.GrapplingHook, HangJitterPx = j };
                    var move = new MoveToSim(g, sim, goal, HookHangRealTests.Kit(), new PathOptions());
                    var o = move.Run(6000);
                    runs++;
                    if (o == MoveOutcome.Arrived) arrived++;
                    ticks += sim.Ticks;
                    replans += move.Replans;
                    wouldnt += move.Events.Count(e => e.Contains("wouldn't hold"));
                    hookFails += move.Events.Count(e => e.Contains("Hook"));
                }
        output.WriteLine($"STATS starts {starts.Count} runs {runs} arrived {arrived} ticks {ticks} replans {replans} hook-step events {hookFails} wouldn't-hold {wouldnt}");
    }
}
