using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// User report: "cobweb can be removed using a sword I think, yet you walk through it without removing which is very
/// slow." A cave corridor (3 tiles high) with cobwebs strewn over 30 tiles, like a spider nest: plan → follower →
/// MiniPhysics (webs slow the body to ~1 px/tick until they tear; a tool swing breaks one at once), with and without the
/// follower clearing the webs on its way.
/// </summary>
public class CobwebTests(ITestOutputHelper output)
{
    private static MovementProfile Profile() =>
        JumpModel.Apply(new MovementProfile(PickPower: 35, BuildItemCount: 0, BuildPlatformCount: 0), PlayerPhysics.Vanilla);

    /// <summary>Corridor rows 10-12 (feet row 12), webs at density ~1/3 between x = 15 and 45, plus webs off the route
    /// (in a side pocket above the ceiling) that must be left alone.</summary>
    internal static GridBuilder Corridor(int seed)
    {
        var rng = new Random(seed);
        var b = new GridBuilder(70, 20).Fill(0, 0, 69, 19, '#').Fill(1, 10, 68, 12, '.');
        for (int x = 15; x < 45; x++)
            for (int y = 10; y <= 12; y++)
                if (rng.Next(3) == 0) b.Put(x, y, '*');
        // A pocket of webs above the corridor ceiling, off the route.
        b.Fill(20, 6, 30, 8, '*').Fill(20, 9, 30, 9, '#');
        return b.Put(3, 12, 'S').Put(60, 12, 'G');
    }

    internal readonly record struct Result(int Ticks, bool Arrived, int WebTicks, int Cut, int OffRouteCut);

    internal static Result Run(GridBuilder b, bool clear)
    {
        var (g, m) = ArrayTileGrid.Parse(b.Rows);
        TilePoint start = m['S'], goal = m['G'];
        var plan = Pathfinder.FindPath(g, start, goal, Profile(), new PathOptions(AllowDig: false, AllowBuild: false));
        Assert.True(plan.Success, plan.FailureReason);
        var sim = new MiniPhysics(g, start);
        var reach = Gather.ReachSpec.Vanilla(sim.TileBoost);
        var f = new PathFollower(plan.Steps, start: start, digReach: reach, clearWebs: clear);
        for (int t = 0; t < 4000; t++)
        {
            var o = f.Tick(sim.Kinematics, g);
            if (o.Status == FollowerStatus.Arrived)
                return new(t, true, sim.WebTicks, sim.WebsCut, OffRoute(g));
            Assert.Equal(FollowerStatus.Running, o.Status);
            sim.Step(o.Intent, o.Intent.ClearWeb ? SimTool.Pickaxe : SimTool.None);
            Assert.Null(sim.Hurt);
        }
        return new(4000, false, sim.WebTicks, sim.WebsCut, OffRoute(g));
    }

    private static int OffRoute(ArrayTileGrid g)
    {
        int n = 0;
        for (int x = 20; x <= 30; x++)
            for (int y = 6; y <= 8; y++)
                if (!g.Get(x, y).Web) n++;
        return n;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void ClearsWebsOnTheWay(int seed)
    {
        var flat = Run(new GridBuilder(70, 20).Fill(0, 0, 69, 19, '#').Fill(1, 10, 68, 12, '.').Put(3, 12, 'S').Put(60, 12, 'G'), true);
        var wade = Run(Corridor(seed), clear: false);
        var cut = Run(Corridor(seed), clear: true);
        output.WriteLine($"seed {seed}: no webs {flat.Ticks} ticks; wading {wade.Ticks} (in webs {wade.WebTicks}); " +
                         $"clearing {cut.Ticks} (in webs {cut.WebTicks}, cut {cut.Cut})");
        Assert.True(cut.Arrived && wade.Arrived);
        Assert.Equal(0, cut.OffRouteCut);
        Assert.True(cut.Ticks < wade.Ticks * 0.6, $"clearing {cut.Ticks} vs wading {wade.Ticks}");
    }

    /// <summary>Seen in game: "move_to: 121 ticks wading through cobwebs" on every trip down the town shaft's rope (the
    /// rope ride's Climb step never swung at a web; the hitbox, centred on the rope, brushes the columns beside it). A
    /// 3-wide shaft (11..13) with a rope in column 12 and webs beside it at three depths: down and up the rope.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RopeRide_CutsWebsBesideTheRope(bool down)
    {
        GridBuilder Shaft()
        {
            var b = new GridBuilder(30, 70).Fill(0, 6, 29, 69, '#').Fill(11, 6, 13, 64, '.').Fill(12, 3, 12, 64, '!');
            foreach (int r in new[] { 20, 35, 50 }) b.Fill(11, r, 11, r + 2, '*').Fill(13, r, 13, r + 2, '*');
            return b;
        }
        TilePoint top = new(8, 5), bottom = new(12, 64);
        var (from, to) = down ? (top, bottom) : (bottom, top);
        Result Ride(bool clear)
        {
            var (g, _) = ArrayTileGrid.Parse(Shaft().Rows);
            var plan = Pathfinder.FindPath(g, from, to, JumpModel.Apply(new MovementProfile(PickPower: 35,
                SafeFallTiles: FallBreak.SafeFallRows(0)), PlayerPhysics.Vanilla), new PathOptions(AllowDig: false, AllowBuild: false));
            Assert.True(plan.Success, plan.FailureReason);
            Assert.Contains(plan.Steps, s => s.Kind == MoveKind.Climb);
            var sim = new MiniPhysics(g, from);
            var f = new PathFollower(plan.Steps, start: from, digReach: Gather.ReachSpec.Vanilla(sim.TileBoost), clearWebs: clear);
            for (int t = 0; t < 4000; t++)
            {
                var o = f.Tick(sim.Kinematics, g);
                if (o.Status == FollowerStatus.Arrived) return new(t, true, sim.WebTicks, sim.WebsCut, 0);
                Assert.Equal(FollowerStatus.Running, o.Status);
                sim.Step(o.Intent, o.Intent.ClearWeb ? SimTool.Pickaxe : SimTool.None);
                Assert.Null(sim.Hurt);
            }
            return new(4000, false, sim.WebTicks, sim.WebsCut, 0);
        }
        var wade = Ride(false);
        var cut = Ride(true);
        output.WriteLine($"{(down ? "down" : "up")}: wading {wade.Ticks} ticks (in webs {wade.WebTicks}); clearing {cut.Ticks} (in webs {cut.WebTicks}, cut {cut.Cut})");
        Assert.True(cut.Arrived && wade.Arrived);
        Assert.True(cut.Cut > 0, "no web cut on the rope ride");
        // Down the body slides at the web's 1 px/tick: cutting halves the wading. Up it climbs out fast (the sim's web
        // clamp lets -5 px/tick upward), so there is little to win.
        if (down) Assert.True(cut.WebTicks < wade.WebTicks / 2, $"clearing {cut.WebTicks} web ticks vs wading {wade.WebTicks}");
        else Assert.True(cut.WebTicks <= wade.WebTicks, $"clearing {cut.WebTicks} web ticks vs wading {wade.WebTicks}");
    }
}
