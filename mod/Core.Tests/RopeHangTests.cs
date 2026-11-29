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
