using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in game: in a desert cactus thicket explore failed with "unreachable: searched 6 nodes": cacti too tall to jump
/// boxed the player in, and every hazard was never entered nor broken. A cactus ('Y', <see cref="TileInfo.Cactus"/>) can
/// be cut with an axe from beside it, as a last resort; spikes and corruption thorns ('^') stay impassable.
/// </summary>
public class CactusChopTests(ITestOutputHelper output)
{
    private static MovementProfile Real(bool axe = true, int pick = 35, int builds = 0) =>
        JumpModel.Apply(new MovementProfile(PickPower: pick, BuildItemCount: builds, CanChopCactus: axe), PlayerPhysics.Vanilla);

    /// <summary>Flat ground at row 12, 10-tall columns of <paramref name="glyph"/> at x 4 and 7, S between them. The ground
    /// can't be dug (in game the sand under a cactus is locked; here: no tunnel under the box).</summary>
    private static (ArrayTileGrid G, TilePoint S, TilePoint Goal) Box(char glyph)
    {
        var (g, m) = new GridBuilder(24, 14).Fill(0, 12, 23, 13, 'X').Fill(4, 2, 4, 11, glyph).Fill(7, 2, 7, 11, glyph)
            .Put(5, 11, 'S').Put(16, 11, 'G').Parse();
        return (g, m['S'], m['G']);
    }

    private PathResult Plan(ArrayTileGrid g, TilePoint s, TilePoint goal, MovementProfile p, PathOptions o)
    {
        var r = Pathfinder.FindPath(g, s, goal, p, o);
        output.WriteLine(r.Success
            ? string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{(st.WorkTile is { } w ? "w" + w : "")}"))
            : r.FailureReason);
        return r;
    }

    [Fact]
    public void BoxedInByCacti_WithAnAxe_CutsTheCactusBesideIt_BottomFirst()
    {
        var (g, s, goal) = Box('Y');
        var r = Plan(g, s, goal, Real(), new PathOptions(AllowBuild: false));
        Assert.True(r.Success, r.FailureReason);
        var digs = r.Steps.Where(st => st.Kind == MoveKind.Dig).ToList();
        Assert.NotEmpty(digs);
        Assert.All(digs, d => Assert.True(g.Get(d.WorkTile!.Value).IsCactus));
        // The cut is beside the standing body (never inside it) ...
        Assert.All(digs, d => Assert.True(d.WorkTile!.Value.X == d.Pos.X + 2 || d.WorkTile!.Value.X == d.Pos.X - 1));
        // ... and the first one in the column is its lowest (the cut brings down the rest).
        Assert.Equal(11, digs[0].WorkTile!.Value.Y);
    }

    [Fact]
    public void BoxedInByCacti_WithoutAnAxe_StaysUnreachable()
    {
        var (g, s, goal) = Box('Y');
        Assert.False(Plan(g, s, goal, Real(axe: false), new PathOptions(AllowBuild: false)).Success);
    }

    [Fact]
    public void BoxedInByCacti_AllowDigOff_NeverCuts()
    {
        var (g, s, goal) = Box('Y');
        Assert.False(Plan(g, s, goal, Real(), new PathOptions(AllowDig: false, AllowBuild: false)).Success);
    }

    [Fact]
    public void BoxedInByThornsOrSpikes_IsNeverCut()
    {
        var (g, s, goal) = Box('^');
        Assert.False(Plan(g, s, goal, Real(), new PathOptions(AllowBuild: false)).Success);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void AJumpableCactus_IsJumped_NotCut(int height)
    {
        var (g, m) = new GridBuilder(30, 14).Fill(0, 12, 29, 13, '#').Fill(14, 12 - height, 14, 11, 'Y')
            .Put(3, 11, 'S').Put(25, 11, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real(builds: 50), new PathOptions());
        Assert.True(r.Success, r.FailureReason);
        Assert.DoesNotContain(r.Steps, st => st.Kind is MoveKind.Dig or MoveKind.BuildPlatform or MoveKind.BuildDown);
    }

    [Fact]
    public void ACactusWithAWalkAround_IsNotCut()
    {
        // A tall cactus over a pit the path can drop into, walk under it and jump out of again: the detour wins. (The
        // pit is 3 deep, so the body fits under the cactus; at 2 deep the "detour" meant digging under it, and one cut
        // is no worse than that.)
        var (g, m) = new GridBuilder(30, 16).Fill(0, 12, 29, 15, '#').Fill(12, 12, 17, 14, '.').Fill(14, 2, 14, 11, 'Y')
            .Put(3, 11, 'S').Put(25, 11, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real(), new PathOptions(AllowBuild: false));
        Assert.True(r.Success, r.FailureReason);
        Assert.DoesNotContain(r.Steps, st => st.Kind == MoveKind.Dig && g.Get(st.WorkTile!.Value).IsCactus);
    }

    [Fact]
    public void FollowerTreatsACutCactusAsDone_OnlyOnceItIsGone()
    {
        var (g, s, goal) = Box('Y');
        var r = Plan(g, s, goal, Real(), new PathOptions(AllowBuild: false));
        var f = new PathFollower(r.Steps, start: s);
        var k = new PlayerKinematics(s.X + PlayerPhysics.CenterOffset, s.Y, 0, 0, true);
        var o = f.Tick(k, g);
        Assert.Equal(MoveKind.Dig, o.Current?.Kind);
        Assert.True(o.Intent.UseItem);
        // Cut: the whole column above comes down; the follower moves on past every Dig of it.
        var w = o.Current!.Value.WorkTile!.Value;
        for (int y = w.Y; g.Get(w.X, y).IsCactus; y--) g.Set(w.X, y, TileInfo.Air);
        o = f.Tick(k, g);
        Assert.NotEqual(MoveKind.Dig, o.Current?.Kind);
    }
}
