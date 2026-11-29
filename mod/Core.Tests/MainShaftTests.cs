using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>Main shafts: the pathfinder's Climb step along a hanging rope, the long-ride express
/// (<see cref="RopeExpress"/>) and the lining planner (<see cref="ShaftLining"/>).</summary>
public class MainShaftTests(ITestOutputHelper output)
{
    private static MovementProfile Real(int pick = 0, int builds = 0, int ropes = 0) =>
        JumpModel.Apply(new MovementProfile(PickPower: pick, BuildItemCount: builds, RopeCount: ropes,
            SafeFallTiles: FallBreak.SafeFallRows(0)), PlayerPhysics.Vanilla);

    /// <summary>Ground from row 6, a 2-wide shaft (12..13) down to row <paramref name="bottom"/>, floor below; rope in
    /// column 12 from row 3.</summary>
    private static ArrayTileGrid Shaft(int bottom = 64, bool rope = true, int height = 70)
    {
        var b = new GridBuilder(30, height).Fill(0, 6, 29, height - 1, '#').Fill(12, 6, 13, bottom, '.');
        if (rope) b.Fill(12, 3, 12, bottom, '!');
        return b.Parse().Grid;
    }

    private void Log(PathResult r) =>
        output.WriteLine($"{r.Success} {r.FailureReason} ({r.Steps.Count}, {r.NodesExpanded} nodes): " +
                         string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{(st.WorkTile is { } w ? "w" + w : "")}")));

    /// <summary>The root cause of "unreachable" (seen in play: a second shaft dug 200 tiles from the first after a
    /// reload): the pathfinder had no move that climbs a rope, so the bottom of a rope-lined shaft without platforms or
    /// blocks was a dead end, and the way down was only a new rope / dig.</summary>
    [Fact]
    public void RopedShaft_NoBuildItems_UpAndDownAreOneClimb()
    {
        var g = Shaft();
        var up = Pathfinder.FindPath(g, new TilePoint(12, 64), new TilePoint(9, 5), Real(), new());
        Log(up);
        Assert.True(up.Success, up.FailureReason);
        Assert.Contains(up.Steps, s => s.Kind == MoveKind.Climb);
        var down = Pathfinder.FindPath(g, new TilePoint(9, 5), new TilePoint(12, 64), Real(), new());
        Log(down);
        Assert.True(down.Success, down.FailureReason);
        Assert.Single(down.Steps, s => s.Kind == MoveKind.Climb);
    }

    /// <summary>A Climb that got stuck is remembered like any move (RouteKeeper): excluded, the plan finds no other way
    /// up this shaft (no build items), so it fails instead of riding the same rope again.</summary>
    [Fact]
    public void FailedClimb_IsAvoided()
    {
        var g = Shaft();
        var from = new TilePoint(12, 64);
        var first = Pathfinder.FindPath(g, from, new TilePoint(9, 5), Real(), new());
        var climb = Assert.Single(first.Steps, s => s.Kind == MoveKind.Climb);
        var avoid = new Dictionary<(TilePoint From, TilePoint To), float> { [(from, climb.Pos)] = float.PositiveInfinity };
        var again = Pathfinder.FindPath(g, from, new TilePoint(9, 5), Real(), new() { AvoidMoves = avoid });
        Log(again);
        Assert.DoesNotContain(again.Steps, s => s.Kind == MoveKind.Climb && s.Pos == climb.Pos && again.Steps[0] == s);
    }

    [Fact]
    public void SameShaft_WithoutRope_Unreachable()
    {
        var g = Shaft(rope: false);
        Assert.False(Pathfinder.FindPath(g, new TilePoint(12, 64), new TilePoint(9, 5), Real(), new()).Success);
    }

    [Fact]
    public void RopedShaft_PreferredOverDiggingOrBuilding()
    {
        var g = Shaft();
        var r = Pathfinder.FindPath(g, new TilePoint(12, 64), new TilePoint(9, 5), Real(pick: 100, builds: 200, ropes: 300), new());
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.DoesNotContain(r.Steps, s => s.Kind is MoveKind.Dig or MoveKind.BuildPlatform or MoveKind.BuildDown or MoveKind.RopeDown);
    }

    [Fact]
    public void UnknownCellInTheShaft_NoClimbThroughIt()
    {
        var g = Shaft();
        g.Set(13, 30, new TileInfo(TileKind.Unknown));
        var r = Pathfinder.FindPath(g, new TilePoint(12, 64), new TilePoint(9, 5), Real(), new());
        Assert.DoesNotContain(r.Steps, s => s.Kind == MoveKind.Climb && s.Pos.Y < 30);
    }

    [Fact]
    public void HangingStart_RidesOn()
    {
        var g = Shaft();
        // Mid-rope, nothing underfoot (a ride that was interrupted), too high for a safe fall.
        var r = Pathfinder.FindPath(g, new TilePoint(12, 30), new TilePoint(12, 64), Real(), new());
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.Equal(MoveKind.Climb, r.Steps[0].Kind);
    }

    [Fact]
    public void Express_PicksTheShaftBottom_ForAFarGoalBelow()
    {
        var g = Shaft(bottom: 260, height: 270);
        var ride = RopeExpress.Pick(g, new TilePoint(10, 5), new TilePoint(12, 400), FallBreak.SafeFallRows(0));
        Assert.NotNull(ride);
        Assert.Equal(12, ride!.Col);
        Assert.Equal(new TilePoint(12, 260), ride.Exit);
        // Back up: the stand beside the shaft's mouth.
        var back = RopeExpress.Pick(g, new TilePoint(12, 260), new TilePoint(9, 5), FallBreak.SafeFallRows(0));
        Assert.NotNull(back);
        Assert.Equal(5, back!.Exit.Y);
        // A near goal is the planner's job.
        Assert.Null(RopeExpress.Pick(g, new TilePoint(12, 260), new TilePoint(12, 200), FallBreak.SafeFallRows(0)));
    }

    [Fact]
    public void Express_StopsAtAGap_OrUnknown()
    {
        var g = Shaft(bottom: 260, height: 270);
        g.Set(12, 150, TileInfo.Air); // a rope tile missing (an old, broken rope): slid across going down
        var ride = RopeExpress.Pick(g, new TilePoint(10, 5), new TilePoint(12, 400), FallBreak.SafeFallRows(0));
        Assert.Equal(new TilePoint(12, 260), ride?.Exit);
        for (int r = 150; r < 150 + RopeRide.MaxGap + 1; r++) g.Set(12, r, TileInfo.Air); // a longer gap ends the ride
        ride = RopeExpress.Pick(g, new TilePoint(10, 5), new TilePoint(12, 400), FallBreak.SafeFallRows(0));
        Assert.Null(ride); // the rope above the gap has no stand closer than 60 rows... nothing to get off at
        g = Shaft(bottom: 260, height: 270);
        g.Set(13, 200, new TileInfo(TileKind.Unknown));
        ride = RopeExpress.Pick(g, new TilePoint(10, 5), new TilePoint(12, 400), FallBreak.SafeFallRows(0));
        Assert.Null(ride);
    }

    [Fact]
    public void Lining_TopRowsGoInFromTheGroundUp_ThenDownTheShaft()
    {
        // Standing at (12,5) on the ground (row 6), before digging.
        var g = new GridBuilder(30, 40).Fill(0, 6, 29, 39, '#').Parse().Grid;
        var l = new ShaftLining(12, 5, rope: true, platformsEvery: 0);
        var job = l.Next(g, new TilePoint(12, 5), _ => true, _ => true);
        Assert.Equal(new LiningJob(LiningKind.Rope, new TilePoint(12, 5)), job); // held by the ground under it
        g.Set(12, 5, new TileInfo(TileKind.Air, Occupied: true, Rope: true));
        Assert.Equal(new TilePoint(12, 4), l.Next(g, new TilePoint(12, 5), _ => true, _ => true)!.Value.At);
        for (int y = 2; y <= 5; y++) g.Set(12, y, new TileInfo(TileKind.Air, Occupied: true, Rope: true));
        Assert.Null(l.Next(g, new TilePoint(12, 5), _ => true, _ => true));
        // Dug 4 rows: rope down to the new feet row; a torch in the column is cleared first.
        for (int y = 6; y <= 9; y++) { g.Set(12, y, TileInfo.Air); g.Set(13, y, TileInfo.Air); }
        g.Set(12, 7, new TileInfo(TileKind.Air, Occupied: true));
        Assert.Equal(new LiningJob(LiningKind.Rope, new TilePoint(12, 6)), l.Next(g, new TilePoint(12, 9), _ => true, _ => true));
        g.Set(12, 6, new TileInfo(TileKind.Air, Occupied: true, Rope: true));
        Assert.Equal(new LiningJob(LiningKind.Clear, new TilePoint(12, 7)), l.Next(g, new TilePoint(12, 9), _ => true, _ => true));
        Assert.Equal(6, l.RopeBottom(g)); // the chain: rows 2..6
    }

    [Fact]
    public void Lining_PlatformStops_InTheOtherColumn_AboveTheHead()
    {
        var b = new GridBuilder(30, 80).Fill(0, 6, 29, 79, '#').Fill(12, 6, 13, 70, '.').Fill(12, 2, 12, 70, '!');
        var g = b.Parse().Grid;
        var l = new ShaftLining(12, 5, rope: true, platformsEvery: 20);
        // Feet at 30: the stop row 26 (5 + 20 + 1) is above the head (28) and in reach.
        var job = l.Next(g, new TilePoint(12, 30), _ => true, _ => true);
        Assert.Equal(new LiningJob(LiningKind.Platform, new TilePoint(13, 26)), job);
        // Not while the body is at or above it.
        Assert.Null(l.Next(g, new TilePoint(12, 26), _ => true, _ => true));
    }
}

/// <summary>Explore's rope descent from a shaft floor whose column already holds a rope above (a shaft used before).</summary>
public class RopeDigFloorTests
{
    /// <summary>Seen in play: "rope descent ... couldn't dig (x,y) while hanging on the rope": holding Up through the dig
    /// climbed the older rope above the rig out of the pickaxe's reach. A 2-wide shaft (10..11) to row 20 with a rope in
    /// column 10 from row 2 (an earlier visit), its floor row 21 (sloped stone, as in game) over a 40-deep cave.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DigsTheFloorFromTheRope_ThoughAnOlderRopeHangsAbove(bool sloped)
    {
        var b = new GridBuilder(30, 70).Fill(0, 0, 29, 69, '#').Fill(10, 0, 11, 20, '.').Fill(10, 2, 10, 20, '!')
            .Fill(2, 22, 27, 62, '.');
        if (sloped) b.Fill(10, 21, 11, 21, 'q');
        var (g, _) = b.Parse();
        var stand = new TilePoint(10, 20);
        var sim = new MiniPhysics(g, stand) { PickPower = 100 };
        var floor = new[] { new TilePoint(10, 21), new TilePoint(11, 21) };
        var Trace = new List<string>();
        var c = new RopeClimb(10, stand.Y, stand.Y - 3, stand.Y, null, 60, 10.15f, grabWithUp: true, ReachSpec.Vanilla(sim.TileBoost), floor);
        RopeStatus st = RopeStatus.Running;
        for (int t = 0; t < 2400 && st == RopeStatus.Running; t++)
        {
            var i = default(ControlIntent);
            st = c.Tick(sim.Kinematics, g, ref i);
            if (t % 20 == 0 || st != RopeStatus.Running) Trace.Add($"t={t} {c.Phase} {sim} rope={sim.OnRope} i={i}");
            sim.Step(i, c.WantsPickaxe ? SimTool.Pickaxe : SimTool.None);
            // The sim has no rope item: hang the next rope tile at once when asked.
            if (i.UseItem && !c.WantsPickaxe && i.CursorTile is { } rt && g.Get(rt).Kind == TileKind.Air)
                g.Set(rt.X, rt.Y, new TileInfo(TileKind.Air, Occupied: true, Rope: true));
        }
        Assert.True(st == RopeStatus.Landed, (c.Failure ?? st.ToString()) + "\n" + string.Join("\n", Trace.TakeLast(40)));
        Assert.Contains(floor[0], sim.Mined);
        Assert.Null(sim.Hurt);
        Assert.Equal(62, sim.StandingTile.Y);
    }
}
