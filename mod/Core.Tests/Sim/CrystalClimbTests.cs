using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Seen in game (cavern layer): explore_caves took the player ~240 rows down through dark caves; back up at (5447,1156)
/// every plan to the Life Crystal ~100 rows above failed: move_to "unreachable: searched 1941 nodes", dev_plan (no
/// window) "unreachable: searched 20000 nodes". The fixture (crystal_climb) is exactly what the planner saw: every known
/// way up ends under an unseen ('?') ceiling, and unseen cells were open air nothing stands on, so no platform could go
/// into one and no stand was there to dig from. Now a failed search is repeated digging through unseen tiles as rock
/// (<see cref="PathOptions.DigUnknown"/>), steered by the coarse cost-to-goal map.
/// Coordinates: world tiles, the fixture's origin is (5420,1020).
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class CrystalClimbTests(ITestOutputHelper output)
{
    private const int X0 = 5420, Y0 = 1020;

    private static string[] Rows() => RealTerrainFuzzTests.Rows("crystal_climb");

    /// <summary>The fair-vision view, '?' Unknown.</summary>
    private static ArrayTileGrid View() => ArrayTileGrid.Parse(Rows()).Grid;

    private static TilePoint W(int x, int y) => new(x - X0, y - Y0);

    private static readonly TilePoint Stand = W(5447, 1156);
    private static readonly TilePoint Upper = W(5512, 1052), Crystal = W(5502, 1044);

    /// <summary>The player's: Nightmare Pickaxe (65), ~115 platforms (20 kept in reserve) and ~1000 stone blocks.</summary>
    private static MovementProfile Profile() =>
        JumpModel.Apply(new MovementProfile(PickPower: 65, BuildItemCount: 95 + 1000, BuildPlatformCount: 95), PlayerPhysics.Vanilla);

    private string P(TilePoint p) => $"({p.X + X0},{p.Y + Y0})";

    private void Print(PathResult r)
    {
        output.WriteLine($"{r.Success} {r.FailureReason} nodes={r.NodesExpanded} steps={r.Steps.Count}");
        foreach (var s in r.Steps.Where(s => s.Kind != MoveKind.Dig))
            output.WriteLine($"  {s.Kind} {P(s.Pos)}{(s.WorkTile is { } w ? " " + P(w) : "")}");
    }

    public static IEnumerable<object[]> Goals() => new[] { new object[] { 5512, 1052 }, new object[] { 5502, 1044 } };

    /// <summary>The known tiles really hold no way up (the bug's search was right about them)...</summary>
    [Fact]
    public void KnownTiles_HoldNoRouteUp()
    {
        var r = Pathfinder.FindPath(View(), Stand, Upper, Profile(), new PathOptions(MaxNodes: 100000));
        Assert.False(r.Success);
        Assert.StartsWith("unreachable", r.FailureReason);
        Assert.True(r.SawUnknown);
        Assert.True(Pathfinder.ShouldDigUnknown(r, Profile(), new PathOptions()));
        Assert.False(Pathfinder.ShouldDigUnknown(r, Profile() with { PickPower = 0 }, new PathOptions()));
        Assert.False(Pathfinder.ShouldDigUnknown(r, Profile(), new PathOptions(AllowDig: false)));
    }

    /// <summary>...but digging through the unseen ones gets there: move_to's PlanJob (its window) and dev_plan's plain
    /// search over the whole grid, inside the default node budget.</summary>
    [Theory]
    [MemberData(nameof(Goals))]
    public void PlansUpThroughUnseenRock(int gx, int gy)
    {
        var g = View();
        var goal = W(gx, gy);
        var job = new PlanJob(Stand, goal, Profile(), new PathOptions());
        while (!job.Step(g)) Thread.Yield();
        var r = job.Result!;
        Print(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.False(job.IsPartial);
        Assert.True(Math.Max(Math.Abs(r.Steps[^1].Pos.X - goal.X), Math.Abs(r.Steps[^1].Pos.Y - goal.Y)) <= 1);
        Assert.Contains(r.Steps, s => s.Kind == MoveKind.Dig && g.Get(s.WorkTile!.Value).Kind == TileKind.Unknown);

        var direct = Pathfinder.FindPathOrDigUnknown(g, Stand, goal, Profile(), new PathOptions());
        output.WriteLine($"whole grid: {direct.Success} {direct.FailureReason} nodes={direct.NodesExpanded}");
        Assert.True(direct.Success, direct.FailureReason);
        // The coarse map steers the search: a few thousand nodes, not a budget's worth.
        Assert.True(direct.NodesExpanded < 5000, $"{direct.NodesExpanded} nodes");
    }

    /// <summary>The dig planned through unseen tiles never digs one beside known water (the lake under the upper cave):
    /// they count as rock, and rock beside liquid is never dug.</summary>
    [Fact]
    public void UnseenRock_BesideWater_IsNotDug()
    {
        var g = View();
        var r = Pathfinder.FindPath(g, Stand, Upper, Profile(), new PathOptions(DigUnknown: true));
        Assert.True(r.Success, r.FailureReason);
        foreach (var s in r.Steps.Where(s => s.Kind == MoveKind.Dig))
        {
            var t = s.WorkTile!.Value;
            foreach (var n in new[] { new TilePoint(t.X, t.Y - 1), new TilePoint(t.X - 1, t.Y), new TilePoint(t.X + 1, t.Y) })
                Assert.False(g.Get(n).Kind is TileKind.Water or TileKind.Honey or TileKind.Lava, $"dug {P(t)} beside liquid at {P(n)}");
        }
    }

    /// <summary>The whole climb with move_to's loop in <see cref="MiniPhysics"/>: the planner and follower see only the
    /// fixture's known tiles plus what comes into view around the player (<see cref="FogGrid"/>); the unseen ones are
    /// rock in truth (the worst case: everything dug) or open air (dark caves: the plan's digs there turn out done, and
    /// replans build instead). Arrives without getting hurt either way.</summary>
    [Theory]
    [InlineData('#')]
    [InlineData('.')]
    public void ClimbsToTheCrystal_InSim(char unseen)
    {
        var rows = Rows();
        var truth = ArrayTileGrid.Parse(rows.Select(r => r.Replace('?', unseen)).ToArray()).Grid;
        var known = new bool[truth.Width, truth.Height];
        for (int y = 0; y < truth.Height; y++)
            for (int x = 0; x < truth.Width; x++)
                known[x, y] = x < rows[y].Length && rows[y][x] != '?';
        var fog = new FogGrid(truth, known, radius: 4);
        var sim = new MiniPhysics(truth, Stand) { PickPower = 65, Platforms = 95, Blocks = 1000 };
        var move = new MoveToSim(truth, sim, Crystal, Profile(), new PathOptions(), log: output.WriteLine, fog: fog);
        var outcome = move.Run(200000);
        if (outcome != MoveOutcome.Arrived)
            foreach (var l in move.Trace) output.WriteLine(l);
        output.WriteLine($"{outcome}: {move.Reason} after {sim.Ticks} ticks, {move.Plans} plans, {move.Replans} replans, " +
                         $"mined {sim.Mined.Count}, placed {sim.Placed.Count}");
        Assert.Equal(MoveOutcome.Arrived, outcome);
        Assert.Null(sim.Hurt);
    }
}
