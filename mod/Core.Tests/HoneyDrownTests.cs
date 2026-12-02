using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in play (instance 0, Underground Jungle): mine_vein on Honey Blocks at the bottom of a water pool, beside a hive
/// with bees; the walk drowned ("Bot tried to drink a lake.") at (6079,1170), 5 rows under the visible top of a honey
/// pool. The fixture is what the planner saw (Fixtures/RealTerrain/jungle_honey_drown.txt). Causes: the DigUnknown
/// search took the unseen cells under the honey for rock (a floor two rows down: "fall in, wade along the bottom, jump
/// out"), the plain search would take them for air (a dry pocket that resets the breath), and honey was planned like
/// water (an 8-tile jump off the bottom where honey allows 3, and twice the speed).
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class HoneyDrownTests(ITestOutputHelper output)
{
    private const int OX = 5990, OY = 1100;
    private static readonly PathOptions NoWork = new(AllowDig: false, AllowBuild: false);

    private static MovementProfile Kit() =>
        JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 200, CanChopCactus: true), PlayerPhysics.Vanilla);

    private void Log(PathResult r) =>
        output.WriteLine($"{r.Success} {r.FailureReason} " + string.Join(" ", r.Steps.Select(s => $"{s.Kind}({s.Pos.X + OX},{s.Pos.Y + OY})")));

    /// <summary>Body cells in the honey pool at the room's floor or the unseen cells under/beside it (x 6064-6090,
    /// rows 1165 and below).</summary>
    private static bool InHoneyPool(TilePoint p) => p.X + 1 >= 6064 - OX && p.X <= 6090 - OX && p.Y >= 1165 - OY;

    [Theory]
    [InlineData(6075, 1149)] // the shelf over the honey pool
    [InlineData(6084, 1151)] // where the bees hit the player
    [InlineData(6070, 1143)]
    [InlineData(6030, 1143)] // the cavern to the left, above the water pool
    public void MineVeinWalk_NeverEntersTheHoneyPool(int sx, int sy)
    {
        var g = RealTerrainFuzzTests.Grid("jungle_honey_drown");
        var start = new TilePoint(sx - OX, sy - OY);
        var target = new TilePoint(6048 - OX, 1152 - OY);
        // TileWorker: no dry stand within reach (the vein is the floor of a water pool under a ceiling): head for the
        // tile and dig toward it.
        Assert.Null(StandFinder.Best(g, start, target, ReachSpec.Vanilla(0), headUnderOk: false));
        var r = Pathfinder.FindPathOrDigUnknown(g, start, target, Kit(), new PathOptions(GoalTolerance: 1, DigToGoal: true));
        Log(r);
        Assert.DoesNotContain(r.Steps, s => InHoneyPool(s.Pos));
        if (!r.Success) Assert.Contains("breath", r.FailureReason);
        else Assert.InRange(r.MaxSubmergedRun, 0, Kit().MaxSubmergedSteps);
    }

    [Fact]
    public void UnseenCellsUnderAPool_AreNoFloor()
    {
        // A pool whose top 2 rows are seen, the rest unseen; the far shore is only reachable through it. Taking the unseen
        // rows for rock (DigUnknown) made "sink 2 rows, wade along the assumed floor, jump out" a route.
        var (g, m) = new GridBuilder(30, 20).Fill(0, 0, 29, 19, 'X')
            .Fill(1, 1, 28, 6, '.').Fill(8, 7, 21, 8, '~').Fill(8, 9, 21, 18, '?')
            .Put(3, 6, 'S').Put(26, 6, 'G').Parse();
        // The rim: dry ground on both sides, a pit too wide to jump.
        for (int y = 7; y <= 18; y++) Assert.Equal(TileKind.Solid, g.Get(7, y).Kind);
        var p = JumpModel.Apply(new MovementProfile(PickPower: 100), PlayerPhysics.Vanilla);
        var r = Pathfinder.FindPathOrDigUnknown(g, m['S'], m['G'], p, new PathOptions(AllowBuild: false));
        Log(r);
        Assert.DoesNotContain(r.Steps, s => s.Pos.X >= 8 && s.Pos.X <= 20 && s.Pos.Y >= 8);
    }

    [Fact]
    public void HoneyJump_IsThreeTiles_WaterEight()
    {
        Assert.Equal(8, JumpModel.WaterJumpUp());
        Assert.Equal(JumpModel.VanillaHoneyJumpUp, JumpModel.HoneyJumpUp());
        Assert.Equal(3, JumpModel.VanillaHoneyJumpUp);
    }

    /// <summary>A 4-wide pit <paramref name="depth"/> deep full of <paramref name="liquid"/> with dry rims at its
    /// surface; the player stands on its bottom.</summary>
    private static (ArrayTileGrid, Dictionary<char, TilePoint>) Pit(int depth, char liquid)
    {
        int top = 6, bottom = top + depth - 1;
        return new GridBuilder(20, bottom + 3).Fill(0, 0, 19, bottom + 2, 'X').Fill(1, 1, 18, top - 1, '.')
            .Fill(8, top, 11, bottom, liquid).Put(9, bottom, 'S').Put(15, top - 1, 'G').Parse();
    }

    [Theory]
    [InlineData('~', 6, true)]
    [InlineData('h', 3, true)]
    [InlineData('h', 5, false)]
    public void NonSwimmer_JumpsOutOfAPit_OnlyWithinTheLiquidsJump(char liquid, int depth, bool reachable)
    {
        var (g, m) = Pit(depth, liquid);
        var r = Pathfinder.FindPath(g, m['S'], m['G'], JumpModel.Apply(new MovementProfile(), PlayerPhysics.Vanilla), NoWork);
        Log(r);
        Assert.Equal(reachable, r.Success);
    }

    [Theory]
    [InlineData('h', 6)]  // the head gets out once the feet rise depth - 2
    [InlineData('~', 11)]
    public void Surfacer_FindsNoJumpOut_OfAPitDeeperThanTheJump(char liquid, int depth)
    {
        var (g, m) = Pit(depth, liquid);
        Assert.False(SurfaceDirection.Choose(g, m['S']).Found);
    }

    [Fact]
    public void Surfacer_JumpsOut_WithinTheLiquidsJump()
    {
        var (g, m) = Pit(5, 'h');
        Assert.True(SurfaceDirection.Choose(g, m['S']).Found);
        (g, m) = Pit(10, '~');
        Assert.True(SurfaceDirection.Choose(g, m['S']).Found);
    }

    /// <summary>Two dry rooms joined only by a fully flooded 3-tall tunnel, <paramref name="length"/> tiles long.</summary>
    private static (ArrayTileGrid, Dictionary<char, TilePoint>) Tunnel(int length, char liquid)
    {
        int w = length + 14;
        return new GridBuilder(w, 12).Fill(0, 0, w - 1, 11, 'X')
            .Fill(1, 1, 6, 8, '.').Fill(w - 7, 1, w - 2, 8, '.').Fill(7, 6, w - 8, 8, liquid)
            .Put(2, 8, 'S').Put(w - 4, 8, 'G').Parse();
    }

    [Fact]
    public void HoneyCountsTwiceAgainstBreath()
    {
        var (g, m) = Tunnel(6, '~');
        Assert.True(Pathfinder.FindPath(g, m['S'], m['G'], new(), NoWork).Success);
        (g, m) = Tunnel(6, 'h');
        var r = Pathfinder.FindPath(g, m['S'], m['G'], new(), NoWork);
        Log(r);
        Assert.False(r.Success);
        Assert.Contains("tiles underwater > breath", r.FailureReason);
    }

    [Fact]
    public void RouteOnlyUnderWater_RefusesWithTheDiveLength()
    {
        var (g, m) = Tunnel(30, '~');
        var r = Pathfinder.FindPath(g, m['S'], m['G'], new(), NoWork);
        Log(r);
        Assert.False(r.Success);
        Assert.StartsWith("unreachable", r.FailureReason);
        Assert.Contains("tiles underwater > breath (11 tiles", r.FailureReason);
        Assert.InRange(r.Underwater, 25, Pathfinder.BreathProbeSteps);
    }

    [Fact]
    public void MiniPhysics_HoneyJumpRisesAboutThreeTiles()
    {
        foreach (var (liquid, min, max) in new[] { ('h', 3, 4), ('~', 8, 9) })
        {
            var (g, m) = new GridBuilder(6, 20).Fill(0, 0, 5, 19, 'X').Fill(2, 1, 3, 18, liquid).Put(2, 18, 'S').Parse();
            var sim = new MiniPhysics(g, m['S']);
            float bottom = sim.Y, top = sim.Y;
            for (int t = 0; t < 30; t++) sim.Step(default); // settle on the bottom
            bottom = sim.Y;
            for (int t = 0; t < 200; t++)
            {
                sim.Step(new ControlIntent { Jump = true });
                top = Math.Min(top, sim.Y);
            }
            float rise = (bottom - top) / PlayerPhysics.TilePx;
            output.WriteLine($"{liquid}: rise {rise:F2} tiles");
            Assert.InRange(rise, min, max);
        }
    }

    /// <summary>The engine's hive pit (244-honey-pit-hive-idle*): dry rims at row 5, a 6-wide pit 7 rows deep below them
    /// with honey in its bottom 4 rows; the player on the bottom.</summary>
    private static (ArrayTileGrid G, TilePoint Body) HivePit(char walls = 'X', int honeyTop = 9)
    {
        var (g, _) = new GridBuilder(30, 16).Fill(0, 0, 29, 15, 'X').Fill(1, 1, 28, 5, '.').Fill(1, 6, 28, 14, walls)
            .Fill(12, 6, 17, 12, '.').Fill(12, honeyTop, 17, 12, 'h').Parse();
        return (g, new TilePoint(14, 12));
    }

    [Fact]
    public void HivePit_WalkOut_LeavesTheHoney_HeadOutClimbsTwoRowsAtATime()
    {
        // Honey only in the feet rows: head out, so the climb is the land-jump kind (planned 4 rows up in the engine).
        var (g, body) = HivePit(honeyTop: 11);
        var stands = AirEscape.StandsNear(g, body);
        bool InHoney(TilePoint b) => Enumerable.Range(b.Y - 2, 3).Any(y => g.Get(b.X, y).Kind == TileKind.Honey || g.Get(b.X + 1, y).Kind == TileKind.Honey);
        Assert.DoesNotContain(stands, InHoney);
        // On out to the rim (no platforms left in the pit: every climb is from the honey).
        var profile = Kit() with { MaxSubmergedSteps = BreathMath.MaxSteps };
        var r = Pathfinder.FindPath(g, body, new TilePoint(20, 5), profile, new PathOptions(GoalTolerance: 0));
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        // Honey's jump rises ~3 tiles: a climb from a body in honey with the head out rises at most 2 rows (one of margin;
        // head under, the follower places the platform wherever the rise ends, as in water).
        var prev = body;
        foreach (var s in r.Steps)
        {
            if (s.Kind == MoveKind.BuildPlatform && InHoney(prev) && !SurfaceDirection.HeadInLiquid(g, prev)) Assert.InRange(prev.Y - s.Pos.Y, 0, JumpModel.VanillaHoneyJumpUp - 1);
            prev = s.Pos;
        }
    }

    [Fact]
    public void DarkHivePit_Surfacer_JumpsUp_InsteadOfSteeringThroughUnseenRock()
    {
        // Pit walls unseen (dark), the dry corridor above seen: the only "air" is through unseen cells.
        var (g, body) = HivePit(walls: '?');
        var c = SurfaceDirection.Choose(g, body, startIsAir: false);
        Assert.False(c.Found);
        Assert.True(c.Up);
    }

    [Fact]
    public void HoneyTrench_TakesTheDryShelf_NotTheWade()
    {
        // A 5-wide trench 2 rows deep (head dry when wading) under a dry shelf a jump up.
        var (g, m) = new GridBuilder(32, 12).Fill(0, 0, 31, 11, 'X').Fill(1, 1, 30, 8, '.').Fill(13, 9, 17, 10, 'h')
            .Fill(8, 5, 22, 5, 'X').Put(2, 8, 'S').Put(28, 8, 'G').Parse();
        var r = Pathfinder.FindPath(g, m['S'], m['G'], Kit(), NoWork);
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.DoesNotContain(r.Steps, s => s.Pos.Y > 8);
    }
}
