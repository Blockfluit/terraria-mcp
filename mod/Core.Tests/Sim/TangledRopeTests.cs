using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Instance 0: move_to near old tangled roped shafts died of a fall at full life (a rope ride let go / a missed grab over
/// a lethal drop). Engine scenario 89-tangle-*: a 4-wide shaft 205 deep, rope in its column 0 ending 95 rows above the
/// floor, a broken rope in column 2 (gaps), platforms across, side tunnels, an old 2-wide shaft whose rope ends 88 rows
/// above a tunnel. Every walk must end unhurt (no fall damage), arrived or failed.
/// </summary>
public class TangledRopeTests(ITestOutputHelper output)
{
    private const int Ox = 26, Oy = 10;

    internal static GridBuilder Tangle()
    {
        var b = new GridBuilder(54, 230);
        void F(int x1, int y1, int x2, int y2, char c) => b.Fill(x1 + Ox, y1 + Oy, x2 + Ox, y2 + Oy, c);
        F(-26, 0, 26, 214, 'X');
        F(-24, 0, 24, 212, '#');
        F(0, 0, 3, 205, '.');
        F(0, -3, 0, 110, '!');
        F(2, 40, 2, 79, '!'); F(2, 83, 2, 139, '!'); F(2, 142, 2, 190, '!');
        foreach (var (x, y) in new[] { (1, 60), (3, 60), (3, 120), (1, 170), (3, 170) }) F(x, y, x, y, '=');
        F(4, 98, 18, 100, '.');
        F(-18, 148, -1, 150, '.');
        F(-6, 0, -5, 150, '.');
        F(-5, -3, -5, 60, '!');
        F(-4, 30, -4, 30, '=');
        return b;
    }

    public static IEnumerable<object[]> Cases() => new[]
    {
        new object[] { "down-bottom", 10, -1, 1, 205 },
        new object[] { "down-tunnel-r", 10, -1, 12, 100 },
        new object[] { "down-tunnel-l", 10, -1, -12, 150 },
        new object[] { "up-top", 1, 205, 10, -1 },
        new object[] { "up-rim", 12, 100, -1, -1 },
        new object[] { "down-plat", 10, -1, 3, 169 },
        new object[] { "down-old-shaft", -8, -1, -6, 149 },
        new object[] { "mid-bottom", 3, 119, 1, 205 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void MoveTo_InTangledShafts_NeverFallsTooFar(string name, int sx, int sy, int gx, int gy)
    {
        var (g, _) = ArrayTileGrid.Parse(Tangle().Rows);
        var start = new TilePoint(sx + Ox, sy + Oy);
        var goal = new TilePoint(gx + Ox, gy + Oy);
        var sim = new MiniPhysics(g, start) { Platforms = 60, Blocks = 200, PickPower = 100 };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 260, BuildPlatformCount: 60), PlayerPhysics.Vanilla);
        var run = new MoveToSim(g, sim, goal, profile, new PathOptions(), log: output.WriteLine) { LogTicks = Environment.GetEnvironmentVariable("SIM_TICKS") != null };
        var outcome = run.Run(30000);
        output.WriteLine($"{name}: {outcome}: {run.Reason}; at ({sim.StandingTile.X - Ox},{sim.StandingTile.Y - Oy}) hurt {sim.Hurt}");
        Assert.Null(sim.Hurt);
    }
}

public class TangledRopePlanTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FromThePlatformStop_RidesTheBrokenRopeDown(bool allowDig)
    {
        var (g, _) = ArrayTileGrid.Parse(TangledRopeTests.Tangle().Rows);
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 260, BuildPlatformCount: 60), PlayerPhysics.Vanilla);
        var r = Pathfinder.FindPath(g, new TilePoint(2 + 26, 119 + 10), new TilePoint(1 + 26, 205 + 10), profile, new PathOptions(AllowDig: allowDig));
        output.WriteLine($"{r.Success} {r.FailureReason}: " + string.Join(" ", r.Steps.Select(st => $"{st.Kind}({st.Pos.X - 26},{st.Pos.Y - 10})")));
        Assert.True(r.Success);
        Assert.Contains(r.Steps, s => s.Kind == MoveKind.Climb);
    }
}

public class RopeSafetyTests
{
    private static ITileGrid Grid(params string[] rows) => ArrayTileGrid.Parse(rows).Grid;

    [Fact]
    public void BottomAcrossGaps_CrossesShortGapsOnly()
    {
        var rope = new HashSet<int> { 0, 1, 2, 4, 5, 8, 9 };
        // 2..4: one missing (3); 5..8: two missing (6, 7) = MaxGap; then nothing.
        Assert.Equal(9, RopeRide.BottomAcrossGaps(rope.Contains, 2));
        rope.Remove(8);
        Assert.Equal(5, RopeRide.BottomAcrossGaps(rope.Contains, 2)); // three missing: the ride ends at 5
    }

    [Fact]
    public void CentreReachesRope_FromTheRim_NotAcrossAShaftMouth()
    {
        // Floor at x <= -1 and x >= 4 (a 4-wide shaft mouth 0..3), rope in column 0.
        bool Holds(int x) => x <= -1 || x >= 4;
        // From the left rim to the lean-right hang (left edge 0.25): the centre is over column 0 before the edge.
        Assert.True(RopeRide.CentreReachesRopeBeforeEdge(Holds, -2f, RopeRide.HangLeft(0, 0), 0));
        // From the right rim across the mouth: the body drops in at column 3, far from the rope.
        Assert.False(RopeRide.CentreReachesRopeBeforeEdge(Holds, 4.2f, RopeRide.HangLeft(0, 0), 0));
    }

    [Fact]
    public void RopeCatch_FindsTheRopeInOrBesideTheFallLine()
    {
        // Rope in column 2 from row 10 down; the body falls in column 1 (centre).
        var b = new GridBuilder(6, 40).Fill(2, 10, 2, 39, '!');
        var g = b.Parse().Grid;
        var k = new PlayerKinematics(0.5f, 8f, 0f, 0.5f, false);
        Assert.Equal(2, RopeCatch.Column(g, k));
        var keys = RopeCatch.Steer(k, 2);
        Assert.True(keys.Up && keys.Right && !keys.Left);
        Assert.Null(RopeCatch.Column(g, k with { VelY = 0f })); // not falling
        Assert.Null(RopeCatch.Column(new GridBuilder(6, 40).Parse().Grid, k)); // no rope
    }

    [Fact]
    public void RopeRide_DoesNotStepOffAcrossAShaftMouthOverAFatalDrop()
    {
        // Ground row 2 except the mouth (columns 2..5), rope in column 2 from row -: the stand at x=6, y=1 is right of the
        // mouth; the ride wants the body leaning right on column 2 (hang 2): walking there drops the body in at column 5.
        var b = new GridBuilder(10, 60).Fill(0, 2, 9, 59, '#').Fill(2, 2, 5, 58, '.').Fill(2, 0, 2, 50, '!');
        var g = b.Parse().Grid;
        var ride = new RopeRide(2, 2, 30, new TilePoint(2, 30)) { SafeFall = 20 };
        var intent = default(ControlIntent);
        var k = new PlayerKinematics(6.2f, 1f, 0f, 0f, true);
        Assert.Equal(RideStatus.Failed, ride.Tick(k, g, ref intent));
        Assert.Contains("fatal fall", ride.Failure);
        // Without the fall check (old behaviour) it walks on.
        var old = new RopeRide(2, 2, 30, new TilePoint(2, 30));
        Assert.Equal(RideStatus.Running, old.Tick(k, g, ref intent));
    }

    /// <summary>Seen in game (an old roped shaft at x4141, three move_to calls in a row): the jump off the rope toward a
    /// ledge fell back, the fall-rescue reflex caught the body on the rope, and the ride kept steering in its air phase
    /// while the body hung there until "in the air too long getting off the rope". Back on the rope it rides on and jumps
    /// again, and gives up after <see cref="RopeRide.MaxAttempts"/> tries with what happened.</summary>
    [Fact]
    public void RopeRide_JumpThatFallsBackOntoTheRope_TriesAgainInsteadOfHangingInTheAirPhase()
    {
        // Rope in column 5, rows 0..60; a ledge to the right: floor row 31 from column 7 on; exit (7,30), hang feet 30.
        var g = new GridBuilder(14, 64).Fill(5, 0, 5, 60, '!').Fill(7, 31, 13, 33, '#').Parse().Grid;
        var ride = new RopeRide(5, 5, 30, new TilePoint(7, 30));
        var hang = new PlayerKinematics(RopeRide.HangLeft(5, 5), 30f, 0f, 0f, false);
        int jumps = 0;
        bool jumping = false;
        for (int t = 0; t < 3000; t++)
        {
            var intent = default(ControlIntent);
            // The body hangs on the rope whatever it does, except for a short hop when it jumps (a miss).
            var k = jumping ? hang with { Y = 29f, VelY = -1f } : hang;
            var st = ride.Tick(k, g, ref intent);
            if (st == RideStatus.Failed)
            {
                Assert.DoesNotContain("in the air too long", ride.Failure);
                Assert.Contains("fell back onto the rope", ride.Failure);
                Assert.Equal(RopeRide.MaxAttempts, jumps);
                return;
            }
            Assert.Equal(RideStatus.Running, st);
            if (intent.Jump && !jumping)
            {
                jumps++;
                jumping = true;
            }
            else if (jumping && !intent.Jump) jumping = false;
        }
        Assert.Fail($"never gave up ({jumps} jumps): {ride.Phase}");
    }
}

public class ShaftFallTangleTests
{
    [Fact]
    public void ShaftFall_NotPicked_WhenARopeHangsInTheColumnFromTheStand()
    {
        var (g, _) = ArrayTileGrid.Parse(TangledRopeTests.Tangle().Rows);
        // From the platform stop (2,119) the broken rope in column 2 runs past the stand: ride it, don't fall.
        Assert.Null(ShaftFall.Pick(g, new TilePoint(2 + 26, 119 + 10), new TilePoint(1 + 26, 205 + 10), 20));
    }
}
