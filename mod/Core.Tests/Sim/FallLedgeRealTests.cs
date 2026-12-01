using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Instance 0, player session 15 (Fixtures/RealTerrain/fall_ledge_real.txt: real fair-vision tiles with real ropes, the
/// cave ledge (4143,1449) beside the roped shaft x4142-4143): the descent town → (4133,2176) took ~9 move_to calls; the
/// grapple reflex ("grappling the bridge while falling off it") pulled the body back up each time move_to took its long
/// drop there, and the walk retried the same drop. The walks here run the sim's copy of the fall-rescue trigger
/// (<see cref="MoveToSim.Rescues"/>: RimGuard's flight model, minus the planned fall the follower publishes).
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class FallLedgeRealTests(ITestOutputHelper output)
{
    public const int OX = 4100, OY = 1420;
    internal static TilePoint P(int x, int y) => new(x - OX, y - OY);
    internal static string W(TilePoint p) => $"({p.X + OX},{p.Y + OY})";
    internal static ArrayTileGrid Grid() => RealTerrainFuzzTests.Grid("fall_ledge_real");

    /// <summary>The real kit: vanilla safe fall (24), ~739 rope, a couple of platforms left, a pickaxe.</summary>
    internal static MovementProfile Profile() =>
        JumpModel.Apply(new MovementProfile(SafeFallTiles: FallBreak.SafeFallRows(0), PickPower: 100, BuildItemCount: 260,
            BuildPlatformCount: 2, RopeCount: 300), PlayerPhysics.Vanilla);

    [Theory]
    [InlineData(4143, 1449, 4143, 1480)]
    [InlineData(4143, 1449, 4134, 1472)]
    [InlineData(4143, 1449, 4150, 1480)]
    [InlineData(4146, 1448, 4143, 1480)]
    [InlineData(4143, 1449, 4120, 1469)]
    public void FromTheLedge_DownInOneWalk_NoRescue(int sx, int sy, int gx, int gy)
    {
        var g = Grid();
        var sim = new MiniPhysics(g, P(sx, sy)) { Platforms = 2, Blocks = 200, PickPower = 100, Ropes = 300 };
        var run = new MoveToSim(g, sim, P(gx, gy), Profile(), new PathOptions(), log: s => output.WriteLine(s));
        var o = run.Run(20000);
        output.WriteLine($"{o}: {run.Reason}; at {W(sim.StandingTile)} hurt {sim.Hurt} rescues {run.Rescues} plans {run.Plans}");
        foreach (var e in run.Events) output.WriteLine("  " + e);
        Assert.Equal(MoveOutcome.Arrived, o);
        Assert.Null(sim.Hurt);
        Assert.Equal(0, run.Rescues);
    }

    /// <summary>A fall of exactly the safe distance (the planners' longest) is not fatal to the rescue's model: vanilla's
    /// fallStart is the hitbox top's row, the feet are 2 rows lower (it was read 0.375 rows short).</summary>
    [Fact]
    public void SafeDistanceDrop_NotFatal()
    {
        int safe = FallBreak.SafeFallRows(0);
        int standFeet = 3;
        // Mid-fall over the hole (column 5), fallStart = the stand's hitbox top row.
        int fallStart = standFeet - 2;
        var k = new PlayerKinematics(5.2f, standFeet + 6f, 0f, 0.6f, false);
        var gridDrop = Drop(standFeet + safe);
        Assert.False(RimGuard.FatalWhateverSteering(gridDrop, k, PlayerPhysics.Vanilla, safe, RimGuard.FeetRowOfFallStart(fallStart)));
        var gridDeep = Drop(standFeet + safe + 1);
        Assert.True(RimGuard.FatalWhateverSteering(gridDeep, k, PlayerPhysics.Vanilla, safe, RimGuard.FeetRowOfFallStart(fallStart)));
    }

    /// <summary>A drop into a pool deeper than a safe fall is no fatal fall (liquid cancels fall damage at any depth).</summary>
    [Fact]
    public void DeepDropIntoWater_NotFatal()
    {
        int safe = FallBreak.SafeFallRows(0);
        var g = Drop(40, water: 3);
        var k = new PlayerKinematics(5.2f, 8f, 0f, 0.6f, false);
        Assert.False(RimGuard.FatalWhateverSteering(g, k, PlayerPhysics.Vanilla, safe, RimGuard.FeetRowOfFallStart(1)));
        Assert.True(RimGuard.FatalWhateverSteering(Drop(40), k, PlayerPhysics.Vanilla, safe, RimGuard.FeetRowOfFallStart(1)));
    }

    /// <summary>A 12-wide open pit whose floor is under feet row <paramref name="landFeet"/> (with <paramref name="water"/>
    /// rows of water on it).</summary>
    private static ArrayTileGrid Drop(int landFeet, int water = 0)
    {
        var rows = new List<string>();
        for (int y = 0; y <= landFeet; y++) rows.Add(y > landFeet - water ? "~~~~~~~~~~~~" : "............");
        rows.Add("############");
        return ArrayTileGrid.Parse(rows.ToArray()).Grid;
    }

    [Fact]
    public void PlannedFall_Covers_OnlyTheTrajectory()
    {
        var f = PlannedFall.Between(new TilePoint(10, 5), new TilePoint(12, 29), FallSafety.SafeDrop);
        // Centre of the 2-wide body at x+1: the stand columns and between (+1.5 margin).
        Assert.True(f.Covers(new PlayerKinematics(10.4f, 15f, 0.1f, 0.6f, false)));
        Assert.True(f.Covers(new PlayerKinematics(12.4f, 28.9f, 0f, 0.6f, false)));
        Assert.False(f.Covers(new PlayerKinematics(16f, 15f, 0.3f, 0.6f, false)));   // knocked aside
        Assert.False(f.Covers(new PlayerKinematics(12.4f, 31f, 0f, 0.6f, false)));   // below the landing
        var r = PlannedFall.OntoRope(new TilePoint(43, 29), 42, 33);
        Assert.True(r.Covers(new PlayerKinematics(42.1f, 32f, 0f, 0.3f, false)));    // grab row 29 over the rope
        Assert.False(r.Covers(new PlayerKinematics(42.1f, 40f, 0f, 0.6f, false)));   // fell past the rope's end
    }
}
