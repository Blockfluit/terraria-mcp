using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Grappling-hook travel (user report: "The bot also has a hook. It can use that to move up or away faster").
/// <see cref="HookSim"/> against what the engine did (instance 3, <c>dev_controls</c> with the Grappling Hook; the lab's
/// tiles rebuilt here), and plan → follower → MiniPhysics over a cliff, a gap and a shaft with and without the hook.
/// </summary>
public class HookTests(ITestOutputHelper output)
{
    private static readonly HookStats Hook = HookStats.GrapplingHook;
    private const int OX = 3060, OY = 240; // the lab's origin in the instance's world (tiles)

    /// <summary>The engine lab: floor rows 300-302, a wall x 3105-3107 rows 260-299, ceilings at 281/280/279/278, a
    /// platform row 288 x 3087-3093, a cliff x 3115-3125 rows 290-299.</summary>
    private static ArrayTileGrid Lab()
    {
        var b = new GridBuilder(80, 66);
        b.Fill(0, 60, 79, 62, '#').Fill(45, 20, 47, 59, '#');
        b.Fill(7, 41, 9, 41, '#').Fill(11, 40, 13, 40, '#').Fill(15, 39, 17, 39, '#').Fill(19, 38, 21, 38, '#');
        b.Fill(27, 48, 33, 48, '=').Fill(55, 50, 65, 59, '#');
        return b.Parse().Grid;
    }

    private static TilePoint L(int x, int y) => new(x - OX, y - OY);

    [Theory]
    // centre of the standing body (tiles), the tile aimed at, the tile the engine latched
    [InlineData(3099.625f, 3105, 288, 3105, 289)] // along a wall's face: the face one row below the aim
    [InlineData(3099.625f, 3105, 285, 3105, 286)]
    [InlineData(3067.625f, 3068, 281, 3068, 281)] // straight up at ceilings 17.2 .. 20.2 tiles above the centre
    [InlineData(3071.625f, 3072, 280, 3072, 280)]
    [InlineData(3075.625f, 3076, 279, 3076, 279)]
    [InlineData(3079.625f, 3080, 278, 3080, 278)] // beyond the wiki's 18.75: the range is checked once a tick
    [InlineData(3089.625f, 3090, 288, 3090, 288)] // a platform from below
    [InlineData(3097.625f, 3093, 288, 3093, 288)] // a platform's end tile from the side
    [InlineData(3110.625f, 3115, 290, 3115, 290)] // the lip of a cliff
    public void Shoot_LatchesTheTileTheEngineLatched(float cx, int ax, int ay, int lx, int ly)
    {
        var g = Lab();
        float px = (cx - OX) * 16f, py = (298.688f - OY) * 16f;
        var hit = HookSim.Shoot(g, px, py, L(ax, ay), Hook, out int ticks);
        Assert.Equal(L(lx, ly), hit);
        float dist = MathF.Sqrt(MathF.Pow((lx + 0.5f - cx) * 16f, 2) + MathF.Pow((ly + 0.5f - 298.688f) * 16f, 2));
        Assert.InRange(ticks, dist / Hook.ShootSpeed - 3, dist / Hook.ShootSpeed + 2);
    }

    [Fact]
    public void Shoot_OutOfReachOrIntoTheUnknownIsNoLatch()
    {
        var b = new GridBuilder(20, 40).Fill(0, 38, 19, 39, '#').Fill(8, 5, 12, 5, '#');
        var (g, _) = b.Parse();
        var (x, y) = HookSim.StandPx(new TilePoint(9, 37));
        Assert.Null(HookSim.Shoot(g, x + 10, y + 21, new TilePoint(10, 5), Hook, out _)); // 31 tiles up
        var (g2, _) = new GridBuilder(20, 40).Fill(0, 38, 19, 39, '#').Fill(8, 25, 12, 25, '#').Fill(8, 30, 12, 30, '?').Parse();
        Assert.Null(HookSim.Shoot(g2, x + 10, y + 21, new TilePoint(10, 25), Hook, out _));
    }

    [Fact]
    public void Pull_EndsWhereTheEngineHung()
    {
        var g = Lab();
        // Beside a wall tile: flush with the face, centre level with the tile's (engine: x 49660, y 4611 for (3105,289)).
        var (sx, sy) = HookSim.StandPx(L(3099, 299));
        var wall = HookSim.Pull(g, sx, sy, L(3105, 289), Hook);
        Assert.NotNull(wall);
        Assert.Equal(49660f - OX * 16, wall!.Value.X, 0.6f);
        Assert.Equal(4611f - OY * 16, wall.Value.Y, 0.6f);
        Assert.InRange(wall.Value.Ticks, 14, 30); // engine: ~20 ticks
        Assert.Equal(HookSim.HangPx(L(3105, 289), -1).X, wall.Value.X, 0.6f);
        // Under a ceiling tile: the head against it, centred on the tile (engine: feet row 283.63 under (3068,281)).
        (sx, sy) = HookSim.StandPx(L(3067, 299));
        var ceil = HookSim.Pull(g, sx, sy, L(3068, 281), Hook);
        Assert.NotNull(ceil);
        Assert.Equal((282 - OY) * 16f, ceil!.Value.Y, 0.6f);
        Assert.Equal((3068.5f - OX) * 16f - 10f, ceil.Value.X, 0.6f);
        // A platform: through it, centre on the tile's centre (engine: centre (3090.5, 288.5)).
        (sx, sy) = HookSim.StandPx(L(3089, 299));
        var plat = HookSim.Pull(g, sx, sy, L(3090, 288), Hook);
        Assert.NotNull(plat);
        Assert.Equal((3090.5f - OX) * 16f - 10f, plat!.Value.X, 0.6f);
        Assert.Equal((288.5f - OY) * 16f - 21f, plat.Value.Y, 0.6f);
    }

    [Fact]
    public void JumpOff_LandsOnTheLipAndOnThePlatform()
    {
        var g = Lab();
        var (sx, sy) = HookSim.StandPx(L(3110, 299));
        var hang = HookSim.Pull(g, sx, sy, L(3115, 290), Hook)!.Value;
        var land = HookSim.JumpOff(g, hang.X, hang.Y, L(3114, 289), PlayerPhysics.Vanilla);
        Assert.NotNull(land);
        output.WriteLine($"lip: jump off lands after {land!.Value.Ticks} ticks at x={land.Value.X / 16f + OX:0.00}");
        Assert.InRange(land.Value.Ticks, 10, 40); // engine (jump held 9 ticks): 32
        (sx, sy) = HookSim.StandPx(L(3089, 299));
        var ph = HookSim.Pull(g, sx, sy, L(3090, 288), Hook)!.Value;
        Assert.NotNull(HookSim.JumpOff(g, ph.X, ph.Y, L(3089, 287), PlayerPhysics.Vanilla));
        // Under a ceiling there is no jumping off onto it.
        (sx, sy) = HookSim.StandPx(L(3067, 299));
        var ch = HookSim.Pull(g, sx, sy, L(3068, 281), Hook)!.Value;
        Assert.Null(HookSim.JumpOff(g, ch.X, ch.Y, L(3068, 280), PlayerPhysics.Vanilla));
    }

    // ---- plan → follower → MiniPhysics ---------------------------------------------------------------------------------

    private static MovementProfile Profile(bool hook, int platforms) =>
        JumpModel.Apply(new MovementProfile(PickPower: 0, BuildItemCount: platforms, BuildPlatformCount: platforms,
            Hook: hook ? Hook : null), PlayerPhysics.Vanilla);

    internal static GridBuilder Course(string name)
    {
        switch (name)
        {
            case "cliff20":
            {
                // Flat ground, a 20-tile cliff with a flat top.
                var b = new GridBuilder(70, 50).Fill(0, 44, 69, 49, '#').Fill(30, 24, 69, 43, '#');
                return b.Put(8, 43, 'S').Put(45, 23, 'G');
            }
            case "gap12":
            {
                // Two plateaus 12 tiles apart over a 30-deep pit (a fatal fall).
                var b = new GridBuilder(70, 50).Fill(0, 14, 24, 49, '#').Fill(37, 14, 69, 49, '#').Fill(25, 46, 36, 49, '#');
                return b.Put(8, 13, 'S').Put(55, 13, 'G');
            }
            case "shaft60":
            {
                // A 6-wide shaft 60 rows up from a cave floor to a 6-high passage at its top.
                var b = new GridBuilder(40, 80).Fill(0, 0, 39, 79, '#').Fill(4, 71, 22, 73, '.').Fill(17, 8, 22, 73, '.')
                    .Fill(17, 8, 34, 13, '.');
                return b.Put(6, 73, 'S').Put(30, 13, 'G');
            }
            default: throw new ArgumentException(name);
        }
    }

    internal readonly record struct Run(MoveOutcome Outcome, int Ticks, int Platforms, int Shots, int Plans, string? Reason, string Kinds);

    internal static Run Go(string course, bool hook, int platforms, Action<string>? log = null)
    {
        var (g, m) = Course(course).Parse();
        var sim = new MiniPhysics(g, m['S']) { Platforms = platforms, Hook = hook ? Hook : null };
        var profile = Profile(hook, platforms);
        var first = Pathfinder.FindPath(g, m['S'], m['G'], profile, new PathOptions(AllowDig: false));
        string kinds = first.Success ? string.Join(" ", first.Steps.Where(s => s.Kind != MoveKind.Walk).Select(s => $"{s.Kind}{s.Pos}")) : first.FailureReason ?? "";
        var move = new MoveToSim(g, sim, m['G'], profile, new PathOptions(AllowDig: false), log: log);
        var outcome = move.Run(20000);
        return new Run(outcome, sim.Ticks, platforms - sim.Platforms, sim.HookShots, move.Plans, move.Reason, kinds);
    }

    [Theory]
    [InlineData("cliff20")]
    [InlineData("gap12")]
    [InlineData("shaft60")]
    public void HookBeatsBuilding(string course)
    {
        var with = Go(course, hook: true, platforms: 200, output.WriteLine);
        var without = Go(course, hook: false, platforms: 200);
        output.WriteLine($"{course}: with hook {with.Outcome} {with.Ticks} ticks, {with.Platforms} platforms, {with.Shots} shots, {with.Plans} plans ({with.Reason}) [{with.Kinds}]");
        output.WriteLine($"{course}: without   {without.Outcome} {without.Ticks} ticks, {without.Platforms} platforms ({without.Reason})");
        Assert.Equal(MoveOutcome.Arrived, with.Outcome);
        Assert.Equal(0, with.Platforms);
        Assert.True(with.Shots > 0);
        Assert.Equal(MoveOutcome.Arrived, without.Outcome);
        Assert.True(with.Ticks < without.Ticks, $"{with.Ticks} vs {without.Ticks}");
    }

    [Fact]
    public void NoHook_NoHookMoves()
    {
        var (g, m) = Course("cliff20").Parse();
        var r = Pathfinder.FindPath(g, m['S'], m['G'], Profile(false, 200), new PathOptions(AllowDig: false));
        Assert.True(r.Success);
        Assert.DoesNotContain(r.Steps, s => s.Kind is MoveKind.Hook or MoveKind.HookHang);
        var off = Pathfinder.FindPath(g, m['S'], m['G'], Profile(true, 200), new PathOptions(AllowDig: false, AllowHook: false));
        Assert.DoesNotContain(off.Steps, s => s.Kind is MoveKind.Hook or MoveKind.HookHang);
        // A multi-hook isn't planned with.
        var multi = Pathfinder.FindPath(g, m['S'], m['G'], Profile(true, 200) with { Hook = Hook with { Single = false } }, new PathOptions(AllowDig: false));
        Assert.DoesNotContain(multi.Steps, s => s.Kind is MoveKind.Hook or MoveKind.HookHang);
    }
}

public class HookDebugTests(ITestOutputHelper output)
{
    [Fact]
    public void ShaftPlan()
    {
        if (Environment.GetEnvironmentVariable("HOOK_DEBUG") == null) return;
        var (g, m) = HookTests.Course("shaft60").Parse();
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 0, BuildItemCount: 0, BuildPlatformCount: 0, Hook: HookStats.GrapplingHook), PlayerPhysics.Vanilla);
        var r = Pathfinder.FindPath(g, m['S'], m['G'], profile, new PathOptions(AllowDig: false));
        output.WriteLine($"{r.Success} {r.FailureReason} nodes {r.NodesExpanded}: " + string.Join(" ", r.Steps.Where(s => s.Kind != MoveKind.Walk).Select(s => $"{s.Kind}{s.Pos}w{s.WorkTile}a{s.Aim}")));
        var run = HookTests.Go("shaft60", true, 0, output.WriteLine);
        output.WriteLine($"{run}");
    }
}
