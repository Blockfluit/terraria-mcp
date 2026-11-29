using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>Ropes (RopeDown, <see cref="RopeClimb"/>) and the safe fall with extra jumps (<see cref="FallBreak"/>).</summary>
public class RopeTests(ITestOutputHelper output)
{
    private static MovementProfile Real(int ropes = 0, int builds = 0, int pick = 0) =>
        JumpModel.Apply(new MovementProfile(PickPower: pick, BuildItemCount: builds, RopeCount: ropes,
            SafeFallTiles: FallBreak.SafeFallRows(0)), PlayerPhysics.Vanilla);

    /// <summary>A ledge (x 0..9, row 6) beside an open drop (x 10..23) down to a floor at row 48: 42 rows.</summary>
    private static (ArrayTileGrid Grid, TilePoint Start, TilePoint Goal) Ledge()
    {
        var b = new GridBuilder(26, 52).Fill(0, 6, 9, 51, '#').Fill(0, 48, 25, 51, '#').Fill(24, 0, 25, 51, '#')
            .Put(4, 5, 'S').Put(14, 47, 'G');
        var (g, m) = ArrayTileGrid.Parse(b.Rows);
        return (g, m['S'], m['G']);
    }

    private void Log(PathResult r) =>
        output.WriteLine($"{r.Success} {r.FailureReason} ({r.Steps.Count}): " +
                         string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{(st.WorkTile is { } w ? "w" + w : "")}")));

    [Fact]
    public void SafeFall_MatchesVanilla_25RowsFree()
    {
        Assert.Equal(24, FallBreak.SafeFallRows(0));
        Assert.True(FallBreak.SafeFallRows(0) >= 21); // the drop refused in game
        Assert.Equal(34, FallBreak.SafeFallRows(10));
    }

    [Theory]
    [InlineData(0, 41, 0, false)]   // too high above the floor yet
    [InlineData(33, 8, 0, true)]    // 41-row fall, 8 rows left: jump
    [InlineData(10, 5, 0, false)]   // a short fall never needs it
    [InlineData(20, 6, 0, true)]
    [InlineData(20, 6, 10, false)]  // extraFall covers it
    public void FallBreak_JumpsJustAboveAHurtingLanding(int fallen, int left, int extraFall, bool jump) =>
        Assert.Equal(jump, FallBreak.ShouldJump(fallen, left, extraFall));

    [Fact]
    public void LongDrop_WithRope_PlansOneRopeDown()
    {
        var (g, s, goal) = Ledge();
        var r = Pathfinder.FindPath(g, s, goal, Real(ropes: 100), new());
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        var rope = Assert.Single(r.Steps, st => st.Kind == MoveKind.RopeDown);
        Assert.Equal(new TilePoint(10, 47), rope.Pos); // the drop body right past the edge, on the floor
        Assert.Equal(new TilePoint(10, 47), rope.WorkTile); // rope column 10 (beside the edge tile 9), down to row 47
    }

    [Fact]
    public void LongDrop_RopeBeatsAPlatformStaircase()
    {
        var (g, s, goal) = Ledge();
        var r = Pathfinder.FindPath(g, s, goal, Real(ropes: 100, builds: 100), new());
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(r.Steps, st => st.Kind == MoveKind.RopeDown);
        Assert.DoesNotContain(r.Steps, st => st.Kind is MoveKind.BuildDown or MoveKind.BuildPlatform);
    }

    [Fact]
    public void LongDrop_TooFewRopes_OrNone_Unreachable()
    {
        var (g, s, goal) = Ledge();
        Assert.False(Pathfinder.FindPath(g, s, goal, Real(ropes: 20), new()).Success);
        Assert.False(Pathfinder.FindPath(g, s, goal, Real(), new()).Success);
    }

    [Fact]
    public void LongDrop_IntoUnseenCells_NoRopeDown()
    {
        var (g, s, goal) = Ledge();
        for (int y = 20; y <= 30; y++) g.Set(11, y, new TileInfo(TileKind.Unknown));
        var r = Pathfinder.FindPath(g, s, goal, Real(ropes: 100), new());
        Log(r);
        Assert.DoesNotContain(r.Steps, st => st.Kind == MoveKind.RopeDown && st.Pos.X == 10);
    }

    [Fact]
    public void ExtraJump_LongSafeFall_PlansThePlainFall()
    {
        var (g, s, goal) = Ledge();
        var profile = Real() with { ExtraJump = true, SafeFallTiles = FallBreak.ExtraJumpSafeFall };
        var r = Pathfinder.FindPath(g, s, goal, profile, new());
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(r.Steps, st => st.Kind == MoveKind.Fall && st.Pos.Y == 47);
    }

    private static ControlIntent Tick(RopeClimb c, PlayerKinematics k, ITileGrid g, out RopeStatus st)
    {
        var i = default(ControlIntent);
        st = c.Tick(k, g, ref i);
        return i;
    }

    [Fact]
    public void RopeClimb_RigsFromTheEdgeTileFirst_ThenGrabsHoldingDown()
    {
        var (g, s, _) = Ledge();
        // Standing at the edge (x 8..9 on row 6), rope column 10.
        var stand = new TilePoint(8, 5);
        var c = new RopeClimb(10, stand.Y, stand.Y - 2, stand.Y + 3, 47, 50, 10.15f, grabWithUp: false, ReachSpec.Vanilla(0));
        var k = new PlayerKinematics(stand.X + PlayerPhysics.CenterOffset, stand.Y, 0, 0, true);
        var i = Tick(c, k, g, out var st);
        Assert.Equal(RopeStatus.Running, st);
        Assert.True(i.UseItem);
        Assert.Equal(new TilePoint(10, 6), i.CursorTile); // beside the edge tile: the only anchored cell
        for (int y = 3; y <= 8; y++) g.Set(10, y, new TileInfo(TileKind.Air, Occupied: true, Rope: true));
        i = Tick(c, k, g, out st);
        Assert.False(i.UseItem);
        Assert.True(i.Down);
        Assert.True(i.Right); // toward the rope
    }

    [Fact]
    public void RopeClimb_Hanging_PlacesBelowTheEnd_AndStopsAboveLava()
    {
        var (g, _, _) = Ledge();
        for (int y = 3; y <= 20; y++) g.Set(10, y, new TileInfo(TileKind.Air, Occupied: true, Rope: true));
        for (int x = 10; x <= 23; x++) g.Set(x, 25, new TileInfo(TileKind.Lava));
        var c = new RopeClimb(10, 5, 3, 8, null, 60, 10.15f, grabWithUp: false, ReachSpec.Vanilla(0));
        // Grab: centre over the rope, falling.
        var k = new PlayerKinematics(10.25f, 6.2f, 0, 0.1f, false);
        Tick(c, k, g, out _);
        // Hanging with the feet at row 19: place at 21.
        k = new PlayerKinematics(10.25f, 19f, 0, 0, true);
        var i = Tick(c, k, g, out var st);
        Assert.Equal(RopeStatus.Running, st);
        Assert.Equal(new TilePoint(10, 21), i.CursorTile);
        // Feet at row 22: lava 3 rows below: stop (no platforms: failed, hanging).
        k = new PlayerKinematics(10.25f, 21.6f, 0, 0, true);
        Tick(c, k, g, out st);
        Assert.Equal(RopeStatus.Failed, st);
        Assert.Contains("lava", c.Failure);
    }
}
