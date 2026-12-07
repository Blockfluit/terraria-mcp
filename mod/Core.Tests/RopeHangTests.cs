using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>A body hanging on a rope that ends over a drop (seen in play: every movement tool failed there and a
/// Recall Potion was the way out): the hang is read as a hang (<see cref="RopeHang"/>), the planner hangs rope on
/// below the end, and <see cref="RopeClimb.StartHanging"/> places it from the hang.</summary>
public class RopeHangTests(ITestOutputHelper output)
{
    private static MovementProfile Real(int pick = 0, int builds = 0, int ropes = 0) =>
        JumpModel.Apply(new MovementProfile(PickPower: pick, BuildItemCount: builds, RopeCount: ropes,
            SafeFallTiles: FallBreak.SafeFallRows(0)), PlayerPhysics.Vanilla);

    /// <summary>Rock with a 2-wide shaft (12..13) from row 2 to row <paramref name="floor"/> - 1; rope in column 12 from
    /// row 2 to <paramref name="ropeEnd"/>; an alcove (14..17, 3 high) whose floor is at row 20.</summary>
    private static ArrayTileGrid Shaft(int ropeEnd = 30, int floor = 72, bool alcove = false)
    {
        var b = new GridBuilder(30, 80).Fill(0, 0, 29, 79, '#').Fill(12, 2, 13, floor - 1, '.').Fill(12, 2, 12, ropeEnd, '!');
        if (alcove) b.Fill(14, 17, 17, 19, '.');
        return b.Parse().Grid;
    }

    /// <summary>Hanging centred on the rope in column 12 with the feet on row <paramref name="feet"/>'s bottom edge: the
    /// hitbox clips the wall column 11 by 2 px (vanilla's centred pulley pose beside a wall).</summary>
    private static PlayerKinematics Hang(int feet) => new(12f - 0.125f, feet, 0, 0, true);

    private void Log(PathResult r) =>
        output.WriteLine($"{r.Success} {r.FailureReason}: " + string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{(st.WorkTile is { } w ? "w" + w : "")}")));

    [Fact]
    public void HangBesideAWall_OnARowBoundary_IsNotFloored()
    {
        var g = Shaft();
        var k = Hang(15);
        Assert.False(RopeRide.Floored(k, g)); // the wall under the clipped column is no floor
        Assert.True(RopeRide.Hanging(k, g));
        // Standing on the shaft's floor is still floored.
        Assert.True(RopeRide.Floored(new PlayerKinematics(12.375f, 71, 0, 0, true), g));
    }

    [Fact]
    public void Look_ReadsTheRopeEndAndTheFloor()
    {
        var v = RopeHang.Look(Shaft(), Hang(15))!.Value;
        Assert.Equal(12, v.Col);
        Assert.Equal(12, v.Hang);       // the clipped wall column is no body column
        Assert.Equal(30, v.RopeBottom);
        Assert.Equal(71, v.FloorFeet);
        Assert.Equal(71 - 33, v.Drop);
        Assert.Null(RopeHang.Look(Shaft(), new PlayerKinematics(12.375f, 71, 0, 0, true))); // standing: no hang
    }

    [Fact]
    public void Choose_RideExtendBuildOrStuck()
    {
        int safe = FallBreak.SafeFallRows(0);
        var deep = RopeHang.Look(Shaft(), Hang(15))!.Value;
        Assert.Equal(HangWay.Extend, RopeHang.Choose(deep, safe, false, ropes: 5, buildItems: 50));
        Assert.Equal(HangWay.Build, RopeHang.Choose(deep, safe, false, ropes: 0, buildItems: 50));
        Assert.Equal(HangWay.Stuck, RopeHang.Choose(deep, safe, false, ropes: 0, buildItems: 0));
        Assert.Equal(HangWay.Ride, RopeHang.Choose(deep, safe, noFallDamage: true, 0, 0));
        Assert.Contains("ends at y=30", RopeHang.StuckReason(deep));
        Assert.Contains("38 rows above the floor", RopeHang.StuckReason(deep));
        var near = RopeHang.Look(Shaft(ropeEnd: 60), Hang(15))!.Value; // ends 8 rows over the floor: a safe fall
        Assert.Equal(HangWay.Ride, RopeHang.Choose(near, safe, false, 0, 0));
        Assert.Contains("you hang on the rope in column 12", RopeHang.Note(deep, 0));
    }

    [Fact]
    public void Plan_FromTheHang_HangsRopeOnBelowTheEnd()
    {
        var g = Shaft();
        var r = Pathfinder.FindPath(g, new TilePoint(12, 15), new TilePoint(12, 71), Real(ropes: 60), new());
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        var first = r.Steps[0];
        Assert.Equal(MoveKind.RopeDown, first.Kind);
        Assert.Equal(new TilePoint(12, 71), first.Pos);
        Assert.Equal(new TilePoint(12, 71), first.WorkTile);
    }

    [Fact]
    public void Plan_FromTheHang_TorchesUnderTheEnd_StillHangsRopeOn()
    {
        // Instance 0: a Torch in the cell under the rope's end (and one beside it) stopped every extension.
        var g = Shaft();
        var torch = new TileInfo(TileKind.Air, Occupied: true, Torch: true);
        g.Set(12, 31, torch);
        g.Set(13, 31, torch);
        var r = Pathfinder.FindPath(g, new TilePoint(12, 15), new TilePoint(12, 71), Real(ropes: 60), new());
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.Equal(MoveKind.RopeDown, r.Steps[0].Kind);
        // A protected one (someone's house) is left alone: no rope through it.
        g.Set(12, 31, torch with { Protected = true });
        g.Set(13, 31, torch with { Protected = true });
        Assert.DoesNotContain(Pathfinder.FindPath(g, new TilePoint(12, 15), new TilePoint(12, 71), Real(ropes: 60), new()).Steps,
            s => s.Kind == MoveKind.RopeDown);
    }

    [Fact]
    public void RopeClimb_StartHanging_BreaksATorchUnderTheEnd()
    {
        var g = Shaft(ropeEnd: 30, floor: 50);
        g.Set(12, 31, new TileInfo(TileKind.Air, Occupied: true, Torch: true));
        var k = Hang(31);
        var c = new RopeClimb(12, 31, RopeClimb.GrabRow(k), 31, 49, 49 - 31 + 2, k.X, grabWithUp: true, ReachSpec.Vanilla(0)) { StartHanging = true };
        var i = default(ControlIntent);
        Assert.Equal(RopeStatus.Running, c.Tick(k, g, ref i));
        Assert.True(i.UseItem);
        Assert.True(c.WantsPickaxe);
        Assert.Equal(new TilePoint(12, 31), i.CursorTile);
        // Gone: the rope goes into the cell.
        g.Set(12, 31, TileInfo.Air);
        Assert.Equal(RopeStatus.Running, c.Tick(k, g, ref i));
        Assert.True(i.UseItem);
        Assert.False(c.WantsPickaxe);
        Assert.Equal(new TilePoint(12, 31), i.CursorTile);
    }

    [Fact]
    public void Plan_FromTheHang_TooFewRopes_OrNone_NoRopeStep()
    {
        var g = Shaft();
        // 41 rows of rope are needed (rows 31..71).
        var few = Pathfinder.FindPath(g, new TilePoint(12, 15), new TilePoint(12, 71), Real(ropes: 20), new());
        Assert.DoesNotContain(few.Steps, s => s.Kind == MoveKind.RopeDown);
        var none = Pathfinder.FindPath(g, new TilePoint(12, 15), new TilePoint(12, 71), Real(), new());
        Assert.False(none.Success);
    }

    [Fact]
    public void Plan_FromTheHang_UpToALedgeBesideTheRope()
    {
        var g = Shaft(alcove: true);
        var r = Pathfinder.FindPath(g, new TilePoint(12, 28), new TilePoint(16, 19), Real(), new());
        Log(r);
        Assert.True(r.Success, r.FailureReason);
        Assert.Equal(MoveKind.Climb, r.Steps[0].Kind);
    }

    [Fact]
    public void RopeClimb_StartHanging_PlacesBelowTheEnd_ThenSlides()
    {
        var g = Shaft(ropeEnd: 30, floor: 50);
        // Hanging 15 rows above the rope's end: slide toward it first (the end is out of reach).
        var k = Hang(15);
        var c = new RopeClimb(12, 15, RopeClimb.GrabRow(k), 15, 49, 49 - 15 + 2, k.X, grabWithUp: true, ReachSpec.Vanilla(0)) { StartHanging = true };
        var i = default(ControlIntent);
        Assert.Equal(RopeStatus.Running, c.Tick(k, g, ref i));
        Assert.True(i.Down);
        Assert.False(i.UseItem);
        // Near the end: the next rope tile goes under it.
        k = Hang(31);
        Assert.Equal(RopeStatus.Running, c.Tick(k, g, ref i));
        Assert.True(i.UseItem);
        Assert.Equal(new TilePoint(12, 31), i.CursorTile);
        // The rope reaches the landing row: slide; on the floor: landed.
        for (int y = 31; y <= 49; y++) g.Set(12, y, new TileInfo(TileKind.Air, Occupied: true, Rope: true));
        Assert.Equal(RopeStatus.Running, c.Tick(Hang(40), g, ref i));
        Assert.True(i.Down);
        Assert.Equal(RopeStatus.Landed, c.Tick(new PlayerKinematics(12.25f, 49, 0, 0, true), g, ref i));
    }
}

/// <summary>The rope-lookup rule (<see cref="RopeLookup"/>) and the planner's use of it: a rope already in the drop is
/// ridden or hung on to, never joined by a second one beside it.</summary>
public class RopeLookupTests(ITestOutputHelper output)
{
    private static MovementProfile Real(int ropes = 0) =>
        JumpModel.Apply(new MovementProfile(RopeCount: ropes, SafeFallTiles: FallBreak.SafeFallRows(0)), PlayerPhysics.Vanilla);

    /// <summary>Ground from row 6, a hole (12..12+width-1) down to row 64, rope in <paramref name="col"/> from
    /// <paramref name="top"/> to <paramref name="end"/>.</summary>
    private static ArrayTileGrid Hole(int col, int top = 3, int end = 64, int width = 2)
    {
        var b = new GridBuilder(30, 70).Fill(0, 6, 29, 69, '#').Fill(12, 6, 12 + width - 1, 64, '.');
        if (col >= 0) b.Fill(col, top, col, end, '!');
        return b.Parse().Grid;
    }

    private PathResult Down(ArrayTileGrid g, int fromX, int ropes)
    {
        var r = Pathfinder.FindPath(g, new TilePoint(fromX, 5), new TilePoint(12, 64), Real(ropes), new());
        output.WriteLine($"{r.Success} {r.FailureReason}: " + string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{(st.WorkTile is { } w ? "w" + w : "")}")));
        return r;
    }

    [Fact]
    public void InBody_FindsTheRopeInEitherColumn_AlsoUnderTheFloor()
    {
        Assert.Equal(new RopeFound(12, 3, 64), RopeLookup.InBody(Hole(12), new TilePoint(12, 5)));
        Assert.Equal(new RopeFound(13, 3, 64), RopeLookup.InBody(Hole(13), new TilePoint(12, 5)));
        Assert.Null(RopeLookup.InBody(Hole(-1), new TilePoint(12, 5)));
        Assert.Null(RopeLookup.InBody(Hole(13), new TilePoint(9, 5)));           // another body: not its columns
        // A rope that starts in the hole, 6 rows under the feet, still counts; one starting 20 rows down doesn't.
        Assert.Equal(13, RopeLookup.InBody(Hole(13, top: 11), new TilePoint(12, 5))!.Value.Col);
        Assert.Null(RopeLookup.InBody(Hole(13, top: 25), new TilePoint(12, 5)));
        Assert.Equal(13, RopeLookup.Column(Hole(13), new TilePoint(12, 5), fallback: 12));
        Assert.Equal(12, RopeLookup.Column(Hole(-1), new TilePoint(12, 5), fallback: 12));
    }

    [Fact]
    public void InBody_BothColumns_TheDeeperRope()
    {
        var g = Hole(12, end: 20);
        for (int y = 3; y <= 40; y++) g.Set(13, y, new TileInfo(TileKind.Air, Occupied: true, Rope: true));
        Assert.Equal(13, RopeLookup.InBody(g, new TilePoint(12, 5))!.Value.Col);
    }

    [Theory]
    [InlineData(12, 9)]  // rope in the near column, from the left rim
    [InlineData(13, 9)]  // rope in the far column, from the left rim
    [InlineData(12, 15)] // far, from the right rim
    [InlineData(13, 15)] // near, from the right rim
    public void Plan_WithRopeInTheInventory_UsesTheRopeThere_NeverTheOtherColumn(int ropeCol, int fromX)
    {
        var r = Down(Hole(ropeCol), fromX, ropes: 200);
        Assert.True(r.Success, r.FailureReason);
        // Whatever step goes down (a Climb, or a RopeDown along the existing rope): its rope column is the old one.
        var down = r.Steps.First(s => s.Kind is MoveKind.Climb or MoveKind.RopeDown);
        if (down.Kind == MoveKind.RopeDown) Assert.Equal(ropeCol, down.WorkTile!.Value.X);
        Assert.DoesNotContain(r.Steps, s => s.Kind == MoveKind.RopeDown && s.WorkTile!.Value.X != ropeCol);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(13)]
    public void Plan_RopeEndsEarly_HangsOnInItsColumn(int ropeCol)
    {
        var r = Down(Hole(ropeCol, end: 30), 9, ropes: 200);
        Assert.True(r.Success, r.FailureReason);
        var rope = Assert.Single(r.Steps, s => s.Kind == MoveKind.RopeDown);
        Assert.Equal(ropeCol, rope.WorkTile!.Value.X);
    }

    [Fact]
    public void Plan_RopeEndsEarly_NeedsOnlyTheMissingRows()
    {
        // 34 rows are missing (31..64): 40 ropes do, 20 don't (and no second rope is started instead).
        Assert.Contains(Down(Hole(13, end: 30), 9, ropes: 40).Steps, s => s.Kind == MoveKind.RopeDown);
        Assert.DoesNotContain(Down(Hole(13, end: 30), 9, ropes: 20).Steps, s => s.Kind == MoveKind.RopeDown);
    }

    [Fact]
    public void Plan_ThreeWideHole_RopeInTheFarColumn_NoNewRopeInTheNear()
    {
        var r = Down(Hole(14, width: 3), 9, ropes: 200);
        Assert.DoesNotContain(r.Steps, s => s.Kind == MoveKind.RopeDown && s.WorkTile!.Value.X != 14);
    }

    [Theory]
    [InlineData(12)] // an even rope column: the centred hang reads as the rope's own column
    [InlineData(13)] // an odd one: it reads as the column left of it
    public void HangingStart_CentredOnTheRope_EitherParity_RidesOn(int ropeCol)
    {
        // A 1-wide... the rope's column and the one right of it are open; the wall is on the left of the rope.
        var b = new GridBuilder(30, 70).Fill(0, 0, 29, 69, '#').Fill(ropeCol, 2, ropeCol + 1, 64, '.').Fill(ropeCol, 2, ropeCol, 64, '!');
        var g = b.Parse().Grid;
        var k = new PlayerKinematics(ropeCol - 0.125f, 30, 0, 0, true);
        var start = NavMath.StandingTile(k, g);
        var r = Pathfinder.FindPath(g, start, new TilePoint(ropeCol, 64), Real(), new());
        output.WriteLine($"start {start}: {r.Success} {r.FailureReason}");
        Assert.True(r.Success, r.FailureReason);
        Assert.Equal(MoveKind.Climb, r.Steps[0].Kind);
    }

    [Fact]
    public void HangingStart_OffTheHangSpot_OverAFatalDrop_StillRides()
    {
        // Caught on the far column's rope, leaning left of it (hitbox left at col - 0.5): no floor under, a miss would be fatal.
        var g = Hole(13);
        var r = Pathfinder.FindPath(g, new TilePoint(12, 9), new TilePoint(12, 64), Real(), new());
        Assert.True(r.Success, r.FailureReason);
        Assert.Equal(MoveKind.Climb, r.Steps[0].Kind);
    }
}
