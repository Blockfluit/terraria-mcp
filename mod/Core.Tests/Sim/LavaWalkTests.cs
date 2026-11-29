using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Seen in play (instance 0, Underworld, no Obsidian Skin): standing on the descent's column at (3958,2270) beside a
/// lava lake, move_to {x:3988, y:2269, tolerance:3} walked along a one-block lid over the lake and stepped off its end
/// onto the low left side of a '/' slope (3979,2271) with lava in the column beside it (3978,2271): the hitbox rests
/// on the highest surface point under it, sank 6 px into the lava's row and touched the lava (life 270 → 229). The plan
/// had a Walk to (3978,2270) whose floor tiles were (lava, slope). Fixture (Fixtures/RealTerrain/lava_walk.txt): the
/// fair-vision tiles after the walk.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class LavaWalkTests(ITestOutputHelper output)
{
    private const int OX = 3925, OY = 2245;
    private static TilePoint P(int x, int y) => new(x - OX, y - OY);
    private static string W(TilePoint p) => $"({p.X + OX},{p.Y + OY})";
    private static ArrayTileGrid Grid() => RealTerrainFuzzTests.Grid("lava_walk");
    private static readonly TilePoint Goal = P(3988, 2269);

    private static MovementProfile Kit(int builds = 150) =>
        JumpModel.Apply(new MovementProfile(PickPower: 65, BuildItemCount: builds), PlayerPhysics.Vanilla);

    [Fact]
    public void TheOldStep_TouchesLava_InThePhysics()
    {
        // The stand the old plan walked to: floor tiles (lava, '/'): the centred hitbox sinks into the lava row.
        var sim = new MiniPhysics(Grid(), P(3978, 2270));
        for (int i = 0; i < 10; i++) sim.Step(default);
        Assert.NotNull(sim.Hurt);
        // Two columns further the slope's low side is still under the body, but no lava beside it: safe.
        var ok = new MiniPhysics(Grid(), P(3980, 2270));
        for (int i = 0; i < 10; i++) ok.Step(default);
        Assert.Null(ok.Hurt);
    }

    /// <summary>No planned stand has a half block / slope whose low side faces lava in the floor row, and no body cell
    /// is in lava.</summary>
    private static void AssertLavaSafe(ITileGrid g, PathResult r)
    {
        foreach (var s in r.Steps)
        {
            if (s.Kind == MoveKind.Dig) continue;
            Assert.False(SinksIntoLava(g, s.Pos), $"{s.Kind} {W(s.Pos)} sinks into a lava row");
            for (int c = s.Pos.X; c <= s.Pos.X + 1; c++)
                for (int r0 = s.Pos.Y - 2; r0 <= s.Pos.Y; r0++)
                    Assert.NotEqual(TileKind.Lava, g.Get(c, r0).Kind);
        }
    }

    internal static bool SinksIntoLava(ITileGrid g, TilePoint p)
    {
        for (int c = p.X; c <= p.X + 1; c++)
        {
            var t = g.Get(c, p.Y + 1);
            if (!t.IsLowTop) continue;
            bool lowLeft = t.Slope != TileSlope.DownLeft, lowRight = t.Slope != TileSlope.DownRight;
            if ((lowLeft && g.Get(c - 1, p.Y + 1).Kind == TileKind.Lava) || (lowRight && g.Get(c + 1, p.Y + 1).Kind == TileKind.Lava))
                return true;
        }
        return false;
    }

    [Theory]
    [InlineData(3957, 2270)]
    [InlineData(3958, 2270)] // as reported (the body model overlaps the lid's first block: normalised to 3957)
    public void MoveTo_FarShore_NeverTouchesLava(int sx, int sy)
    {
        var g = Grid();
        var r = Pathfinder.FindPath(g, P(sx, sy), Goal, Kit(), new PathOptions(GoalTolerance: 3));
        foreach (var s in r.Steps) output.WriteLine($"{s.Kind} {W(s.Pos)}{(s.WorkTile is { } w ? " work " + W(w) : "")}");
        Assert.True(r.Success, r.FailureReason);
        AssertLavaSafe(g, r);
        Assert.DoesNotContain(r.Steps, s => s.Pos == P(3978, 2270) || s.Pos == P(3979, 2270));

        var sim = new MiniPhysics(g, P(sx, sy)) { PickPower = 65, Platforms = 150 };
        var move = new MoveToSim(g, sim, Goal, Kit(), new PathOptions(), tolerance: 3, log: output.WriteLine);
        var o = move.Run(4000);
        output.WriteLine($"{o}: {move.Reason} at {W(sim.StandingTile)}");
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.Null(sim.Hurt);
    }

    [Fact]
    public void WithoutBuildItems_NoLavaStep_OrARefusalThatSaysLava()
    {
        var g = Grid();
        var r = Pathfinder.FindPath(g, P(3957, 2270), Goal, Kit(builds: 0), new PathOptions(GoalTolerance: 3));
        output.WriteLine($"{r.Success} {r.FailureReason}");
        foreach (var s in r.Steps) output.WriteLine($"{s.Kind} {W(s.Pos)}");
        if (r.Success) AssertLavaSafe(g, r);
        else Assert.Contains("lava", r.FailureReason);
    }

    [Fact]
    public void Rim_LavaGapAtFloorLevel_IsAnEdge()
    {
        // On the lid's east end the 1-wide lava gap at (3978,2271) is the edge right of the body (it used to count as
        // floor: a 1-wide hole can't swallow the hitbox, but the slope beside it dips the hitbox into the lava).
        var g = Grid();
        Assert.Equal(1, RimGuard.EdgeDistance(g, P(3975, 2269), 1, 24));
        Assert.Equal(0, RimGuard.EdgeDistance(g, P(3976, 2269), 1, 24));
        // From the far shore the gap is on the left now: the back-off never walks toward it.
        var (l, _) = RimGuard.Edges(g, P(3980, 2270), 24);
        Assert.True(l < RimGuard.SafeTiles, $"left edge {l}");
    }
}
