using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in game (desert cactus field): move_to stood on a 2-wide ledge swinging a Copper Axe at a cactus 3 tiles to the
/// side and 3 rows below the feet ("used Copper Axe" six times, no damage) until "stuck: no progress for 20 s". Checked in
/// a test instance: from the ground a Copper Axe (tileBoost -1) cuts a cactus 2 rows below the feet, not 3. One reach
/// check (<see cref="Reach"/>, vanilla IsTargetTileInItemRange) now serves the planner, the follower, TileWorker and use_item.
/// </summary>
public class ToolReachTests(ITestOutputHelper output)
{
    private static readonly TilePoint Stand = new(10, 20);

    [Theory]
    // Copper/Tin (tileBoost -1): 3 beside the body either way, 2 rows below the feet, 4 above them.
    [InlineData(14, 22, true)]
    [InlineData(14, 23, false)] // the in-game case: 3 to the side, 3 rows below the feet
    [InlineData(15, 20, false)]
    [InlineData(7, 22, true)]
    [InlineData(6, 20, false)]
    [InlineData(11, 16, true)]
    [InlineData(11, 15, false)]
    public void WeakTool_FromAStand(int tx, int ty, bool hits) =>
        Assert.Equal(hits, Reach.CanHit(Stand, new TilePoint(tx, ty), ReachSpec.WeakTool));

    [Fact]
    public void BetterTool_ReachesOneMore()
    {
        var r = ReachSpec.Vanilla(0);
        Assert.True(Reach.CanHit(Stand, new TilePoint(14, 23), r));
        Assert.True(Reach.CanHit(Stand, new TilePoint(15, 20), r));
        Assert.False(Reach.CanHit(Stand, new TilePoint(14, 24), r));
    }

    [Fact]
    public void ItemRange_IsTheSameCheck()
    {
        // Pixel form (place / build) and tile form agree on a grid of targets around an off-centre hitbox.
        float px = 10.2f * 16, py = 17.4f * 16;
        for (int ty = 10; ty <= 30; ty++)
            for (int tx = 0; tx <= 22; tx++)
                Assert.Equal(ReachMath.InItemRange(px, py, 20, 42, 5, 4, -1, tx, ty),
                    Reach.InRange(px / 16f, py / 16f, 20 / 16f, 42 / 16f, new TilePoint(tx, ty), ReachSpec.WeakTool));
    }

    [Fact]
    public void FromKinematics_MatchesTheCentredStand()
    {
        var k = new PlayerKinematics(Stand.X + PlayerPhysics.CenterOffset, Stand.Y, 0, 0, true);
        Assert.True(Reach.FromKinematics(k, new TilePoint(14, 22), ReachSpec.WeakTool));
        Assert.False(Reach.FromKinematics(k, new TilePoint(14, 23), ReachSpec.WeakTool));
    }

    // ---- planner -------------------------------------------------------------------------------------------------

    private static MovementProfile Profile(ReachSpec? cut = null) =>
        JumpModel.Apply(new MovementProfile(PickPower: 35, CanChopCactus: true, CutReach: cut), PlayerPhysics.Vanilla);

    /// <summary>The engine/fixture layout: a 2-wide ledge 5 tall on an undiggable floor, tall cacti around it.</summary>
    private static (ArrayTileGrid G, TilePoint S, TilePoint Goal) Field() =>
        Parse(new GridBuilder(40, 24).Fill(0, 22, 39, 23, 'X').Fill(18, 17, 19, 21, 'X').Fill(22, 12, 22, 21, 'Y')
            .Fill(15, 12, 15, 21, 'Y').Fill(26, 13, 26, 21, 'Y').Fill(12, 12, 12, 21, 'Y').Put(18, 16, 'S').Put(34, 21, 'G'));

    private static (ArrayTileGrid, TilePoint, TilePoint) Parse(GridBuilder b)
    {
        var (g, m) = b.Parse();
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

    /// <summary>The first (lowest) cut of every cactus column is reachable from its stand; the rest above it come
    /// down with it.</summary>
    private static void AssertCutsInReach(ArrayTileGrid g, PathResult r, ReachSpec reach)
    {
        Assert.True(r.Success, r.FailureReason);
        bool firstOfColumn = true;
        int cuts = 0;
        foreach (var st in r.Steps)
        {
            if (st.Kind == MoveKind.Dig && st.WorkTile is { } w && g.Get(w).IsCactus)
            {
                if (firstOfColumn) Assert.True(Reach.CanHit(st.Pos, w, reach), $"cut {w} from {st.Pos} is out of reach");
                firstOfColumn = false;
                cuts++;
            }
            else firstOfColumn = true;
        }
        Assert.True(cuts > 0, "expected the plan to cut a cactus");
    }

    [Fact]
    public void CactusField_EveryPlannedCutIsWithinTheAxesReach()
    {
        var (g, s, goal) = Field();
        AssertCutsInReach(g, Plan(g, s, goal, Profile(), new PathOptions(AllowBuild: false)), ReachSpec.WeakTool);
    }

    [Fact]
    public void CactusField_ABetterAxePlansWithItsOwnReach()
    {
        var (g, s, goal) = Field();
        AssertCutsInReach(g, Plan(g, s, goal, Profile(ReachSpec.Vanilla(0)), new PathOptions(AllowBuild: false)), ReachSpec.Vanilla(0));
    }

    [Fact]
    public void NoWorkTiles_AreNeitherDugNorCut()
    {
        // Boxed in by two cacti: with both columns off limits there is no way out.
        var (g, m) = new GridBuilder(24, 14).Fill(0, 12, 23, 13, 'X').Fill(4, 2, 4, 11, 'Y').Fill(7, 2, 7, 11, 'Y')
            .Put(5, 11, 'S').Put(16, 11, 'G').Parse();
        var all = new HashSet<TilePoint>();
        for (int y = 2; y <= 11; y++) { all.Add(new TilePoint(4, y)); all.Add(new TilePoint(7, y)); }
        Assert.True(Plan(g, m['S'], m['G'], Profile(), new PathOptions(AllowBuild: false)).Success);
        Assert.False(Plan(g, m['S'], m['G'], Profile(), new PathOptions(AllowBuild: false, NoWork: all)).Success);
        // A dug wall works the same way.
        var (g2, m2) = new GridBuilder(16, 14).Fill(0, 13, 15, 13, 'X').Fill(7, 0, 7, 12, '#').Put(1, 12, 'S').Put(12, 12, 'G').Parse();
        var wall = Enumerable.Range(0, 13).Select(y => new TilePoint(7, y)).ToHashSet();
        Assert.True(Plan(g2, m2['S'], m2['G'], Profile(), new PathOptions(AllowBuild: false)).Success);
        Assert.False(Plan(g2, m2['S'], m2['G'], Profile(), new PathOptions(AllowBuild: false, NoWork: wall)).Success);
    }

    // ---- follower ------------------------------------------------------------------------------------------------

    [Fact]
    public void Follower_DoesNotSwingAtATileOutOfReach_AndAsksForANewPlan()
    {
        var (g, _) = new GridBuilder(30, 30).Fill(0, 21, 29, 29, 'X').Fill(14, 15, 14, 23, 'Y').Parse();
        var far = new TilePoint(14, 23);
        var f = new PathFollower(new[] { new PathStep(Stand, MoveKind.Dig, far), new PathStep(new TilePoint(16, 20), MoveKind.Jump) },
            start: Stand, digReach: ReachSpec.WeakTool, cutReach: ReachSpec.WeakTool);
        var k = new PlayerKinematics(Stand.X + PlayerPhysics.CenterOffset, Stand.Y, 0, 0, true);
        FollowerOutput o = default;
        for (int i = 0; i < PathFollower.OutOfReachPatience - 1; i++)
        {
            o = f.Tick(k, g);
            Assert.Equal(FollowerStatus.Running, o.Status);
            Assert.False(o.Intent.UseItem);
        }
        o = f.Tick(k, g);
        Assert.Equal(FollowerStatus.NeedsReplan, o.Status);
        Assert.Equal(far, f.UnreachableWork);
    }

    [Fact]
    public void Follower_SwingsAtATileInReach()
    {
        var (g, _) = new GridBuilder(30, 30).Fill(0, 21, 29, 29, 'X').Fill(14, 15, 14, 22, 'Y').Parse();
        var near = new TilePoint(14, 22);
        var f = new PathFollower(new[] { new PathStep(Stand, MoveKind.Dig, near), new PathStep(new TilePoint(16, 20), MoveKind.Jump) },
            start: Stand, digReach: ReachSpec.WeakTool, cutReach: ReachSpec.WeakTool);
        var k = new PlayerKinematics(Stand.X + PlayerPhysics.CenterOffset, Stand.Y, 0, 0, true);
        for (int i = 0; i < 3 * PathFollower.OutOfReachPatience; i++)
        {
            var o = f.Tick(k, g);
            Assert.Equal(FollowerStatus.Running, o.Status);
            Assert.True(o.Intent.UseItem);
            Assert.Equal(near, o.Intent.CursorTile);
        }
        Assert.Null(f.UnreachableWork);
    }

    // ---- swings that do nothing ----------------------------------------------------------------------------------

    /// <summary>Feeds an auto-reusing swing pattern (animation 20 → 1, restarting at 20) for <paramref name="swings"/> swings.</summary>
    private static bool Swing(SwingProgress s, TilePoint t, int swings, Func<int, int> damageAtSwing)
    {
        bool hit = false;
        for (int n = 0; n < swings; n++)
            for (int a = 20; a >= 1; a--)
                hit |= s.Observe(t, a, damageAtSwing(n));
        return hit;
    }

    [Fact]
    public void SwingProgress_NoDamage_TripsAfterMaxIdleSwings()
    {
        var s = new SwingProgress();
        var t = new TilePoint(3, 4);
        s.Observe(t, 0, 0); // the target is set before the first swing starts
        Assert.False(Swing(s, t, SwingProgress.MaxIdleSwings, _ => 0));
        Assert.True(Swing(s, t, 1, _ => 0));
    }

    [Fact]
    public void SwingProgress_DamageGoingUp_NeverTrips()
    {
        var s = new SwingProgress();
        var t = new TilePoint(3, 4);
        s.Observe(t, 0, 0);
        Assert.False(Swing(s, t, 20, n => n * 5));
    }

    [Fact]
    public void SwingProgress_NewTargetStartsOver()
    {
        var s = new SwingProgress();
        var a = new TilePoint(3, 4);
        s.Observe(a, 0, 0);
        Assert.False(Swing(s, a, SwingProgress.MaxIdleSwings, _ => 0));
        var b = new TilePoint(3, 3);
        s.Observe(b, 0, 0);
        Assert.False(Swing(s, b, SwingProgress.MaxIdleSwings, _ => 0));
    }

    // ---- use_item ------------------------------------------------------------------------------------------------

    private static UseObservation Axe(ToolTileOutcome t) =>
        new("Copper Axe", false, 1, 1, 0, false, 0, null, 100, 100, Started: true, Tile: t);

    [Fact]
    public void UseItem_ASwingThatDidNothing_IsNotReportedAsUsed()
    {
        var r = UseOutcome.Judge(Axe(new ToolTileOutcome(4816, 556, false, 0, 0)));
        Assert.False(r.Ok);
        Assert.Contains("no damage", r.Detail);
        Assert.Contains("reach", r.Detail);
    }

    [Fact]
    public void UseItem_AHitOrABreak_IsReported()
    {
        var hit = UseOutcome.Judge(Axe(new ToolTileOutcome(4815, 554, false, 0, 40)));
        Assert.True(hit.Ok);
        Assert.Contains("damage 40%", hit.Detail);
        var broke = UseOutcome.Judge(Axe(new ToolTileOutcome(4815, 554, true, 40, 0)));
        Assert.True(broke.Ok);
        Assert.Contains("broke", broke.Detail);
    }

    [Fact]
    public void SwingProgress_GrassTurningToMud_IsProgress()
    {
        var sp = new LlmPlayer.Core.Gather.SwingProgress();
        var t = new LlmPlayer.Core.Grid.TilePoint(5, 5);
        const int grass = 60, mud = 59;
        Assert.False(sp.Observe(t, 0, 0, grass));
        // Each swing start after the first: the hit turned grass into mud (damage stays 0), then mud takes damage.
        Assert.False(sp.Observe(t, 20, 0, grass));
        Assert.False(sp.Observe(t, 0, 0, mud));
        Assert.False(sp.Observe(t, 20, 0, mud));
        Assert.False(sp.Observe(t, 0, 0, mud));
        Assert.False(sp.Observe(t, 20, 30, mud));
        // Without any change, the old rule still fires after MaxIdleSwings swings.
        var idle = new LlmPlayer.Core.Gather.SwingProgress();
        bool fired = false;
        idle.Observe(t, 0, 0, grass);
        for (int i = 0; i < 20 && !fired; i++) { fired = idle.Observe(t, 20, 0, grass); idle.Observe(t, 0, 0, grass); }
        Assert.True(fired);
    }
}
