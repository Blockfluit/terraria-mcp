using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Temple Wooden Spikes ('^', 80 a touch, edges and corners count like Hellstone's): instance 0 was knocked onto a spike
/// strip by a Lihzahrd and stood there (move_to "unreachable: searched 1 nodes") until the emergency Mirror fired
/// (engine 258-temple-spikes-*). The step-off walk starts from the spikes, and its goals never touch them.
/// </summary>
public class SpikeTouchTests(ITestOutputHelper output)
{
    private static MovementProfile Real() =>
        JumpModel.Apply(new MovementProfile(), PlayerPhysics.Vanilla);

    // Corridor floor at row 10, a 4-wide spike strip in it at x 10..13.
    private static (ArrayTileGrid G, Dictionary<char, TilePoint> M) Corridor() =>
        new GridBuilder(30, 12).Fill(0, 10, 29, 11, 'X').Fill(10, 10, 13, 10, '^').Put(11, 9, 'S').Parse();

    [Fact]
    public void StartStandingOnSpikes_WalksOffToTheNearestSafeStand()
    {
        var (g, m) = Corridor();
        var stands = HotRisk.SafeStands(g, m['S'], 12);
        var r = Pathfinder.FindPath(g, m['S'], HotRisk.Nearest(stands, m['S'])!.Value, Real(),
            new PathOptions(AllowBuild: false, GoalSet: stands));
        output.WriteLine(r.Success ? string.Join(" ", r.Steps.Select(s => $"{s.Kind}{s.Pos}")) : r.FailureReason);
        Assert.True(r.Success, r.FailureReason);
        Assert.True(r.Steps.Count <= 4, $"{r.Steps.Count} steps");
    }

    [Fact]
    public void SafeStands_NeverOnOrTouchingSpikes()
    {
        var (g, m) = Corridor();
        var stands = HotRisk.SafeStands(g, m['S'], 12);
        // On the strip (9..13: a foot on it) or flush beside it (8, 14: the hitbox corner touches) are out.
        for (int x = 8; x <= 14; x++) Assert.DoesNotContain(new TilePoint(x, 9), stands);
        Assert.Contains(new TilePoint(7, 9), stands);
        Assert.Contains(new TilePoint(15, 9), stands);
    }

    [Fact]
    public void TouchedTile_FindsSpikesUnderTheFeet()
    {
        var (g, _) = Corridor();
        // A 20x42 px hitbox standing on the strip (feet on row 10's top edge).
        Assert.NotNull(HotRisk.TouchedTile(g, 11 * 16 + 6, 10 * 16 - 42, 20, 42));
        Assert.Null(HotRisk.TouchedTile(g, 4 * 16 + 6, 10 * 16 - 42, 20, 42));
    }

    /// <summary>A 5-row corridor under a spike ceiling: the follower releases the jump so the feet stay under 2 rows
    /// (head 6 px under the spikes), not bonking into them at the apex.</summary>
    [Fact]
    public void JumpCeiling_UnderSpikes_KeepsTheHeadClear()
    {
        var (g, m) = new GridBuilder(30, 12).Fill(0, 10, 29, 11, 'X').Fill(0, 4, 29, 4, '^').Put(5, 9, 'S').Put(12, 9, 'G').Parse();
        Assert.Equal(2, Pathfinder.JumpPlatformCeiling(g, m['S'], m['G'], 30));
        // A block between the head and the spikes: not their business.
        var (g2, m2) = new GridBuilder(30, 12).Fill(0, 10, 29, 11, 'X').Fill(0, 3, 29, 3, '^').Fill(0, 4, 29, 4, 'X').Put(5, 9, 'S').Put(12, 9, 'G').Parse();
        Assert.Equal(int.MaxValue, Pathfinder.JumpPlatformCeiling(g2, m2['S'], m2['G'], 30));
    }

    /// <summary>Dodge hops under a spike ceiling bonk into it (engine 258-temple-spikes-attack): the scan flags it, a
    /// rock ceiling doesn't.</summary>
    [Fact]
    public void BodySpace_FlagsSpikesOverTheHead()
    {
        var (g, _) = new GridBuilder(30, 12).Fill(0, 10, 29, 11, 'X').Fill(0, 4, 29, 4, '^').Parse();
        var me = new PlayerKinematics(5f, 9f, 0f, 0f, true);
        Assert.True(Combat.BodySpace.Scan(g, me).SpikesOver);
        var (g2, _) = new GridBuilder(30, 12).Fill(0, 10, 29, 11, 'X').Fill(0, 4, 29, 4, 'X').Parse();
        Assert.False(Combat.BodySpace.Scan(g2, me).SpikesOver);
    }

    // Instance 0: move_to / explore_caves routes jumped across temple spike strips (landing short or flush beside them,
    // the step-off reflex fired, the walk went straight back: ~225 life at one strip). Every step's body is clear of
    // the strip, and no flight passes over it, when a detour or a platform bridge exists.
    private static string Route(PathResult r) => string.Join(" ", r.Steps.Select(s => $"{s.Kind}{s.Pos}"));

    private static bool CrossesStrip(PathResult r, int y, int x0, int x1) =>
        r.Steps.Any(s => s.Pos.Y == y && s.Pos.X >= x0 && s.Pos.X <= x1);

    [Fact]
    public void SpikeStrip_TakesTheDetour()
    {
        // A tunnel under the strip (shafts at 5..6 and 16..17): before, the walk took off flush beside the strip.
        var (g, _) = new GridBuilder(30, 17).Fill(0, 10, 29, 16, 'X').Fill(10, 10, 12, 10, '^')
            .Fill(5, 10, 6, 14, '.').Fill(16, 10, 17, 14, '.').Fill(5, 12, 17, 14, '.').Parse();
        var r = Pathfinder.FindPath(g, new TilePoint(3, 9), new TilePoint(22, 9), Real(), new PathOptions(AllowBuild: false, AllowDig: false));
        output.WriteLine(r.Success ? Route(r) : r.FailureReason);
        Assert.True(r.Success, r.FailureReason);
        Assert.False(CrossesStrip(r, 9, 9, 12), Route(r));
    }

    [Fact]
    public void SpikeStrip_BridgesWithPlatforms()
    {
        var (g, _) = new GridBuilder(30, 12).Fill(0, 10, 29, 11, 'X').Fill(10, 10, 12, 10, '^').Parse();
        var r = Pathfinder.FindPath(g, new TilePoint(3, 9), new TilePoint(22, 9), Real() with { BuildItemCount = 20 },
            new PathOptions(AllowDig: false));
        output.WriteLine(r.Success ? Route(r) : r.FailureReason);
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(r.Steps, s => s.Kind == MoveKind.BuildPlatform);
        Assert.False(CrossesStrip(r, 9, 9, 12), Route(r));
    }

    [Fact]
    public void SpikeStrip_NoOtherWay_StillCrosses()
    {
        var (g, _) = new GridBuilder(30, 12).Fill(0, 10, 29, 11, 'X').Fill(10, 10, 12, 10, '^').Parse();
        var r = Pathfinder.FindPath(g, new TilePoint(3, 9), new TilePoint(22, 9), Real(), new PathOptions(AllowBuild: false, AllowDig: false));
        output.WriteLine(r.Success ? Route(r) : r.FailureReason);
        Assert.True(r.Success, r.FailureReason); // spikes cost, they don't refuse the walk
    }
}
