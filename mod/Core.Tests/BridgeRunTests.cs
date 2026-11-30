using LlmPlayer.Core.Build;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// build_platforms places while running (user: "usually a player is able to place and walk at the same time"; the
/// hellbridge took ~110 game s per 200 tiles stopping every 3 tiles): <see cref="BridgeRun"/> driven against
/// <see cref="MiniPhysics"/> on a row over lava.
/// </summary>
public class BridgeRunTests
{
    private const int Row = 10;
    private static readonly ReachSpec PlaceReach = new(5, 4, 0), PickReach = new(5, 4, -1);
    private static readonly float Brake = PlayerPhysics.Vanilla.RunSlowdown / PlayerPhysics.TilePx;

    /// <summary>Shore x 0..9 (rock from row 10 down), open air over lava from row 32 for x ≥ 10.</summary>
    private static GridBuilder Scene() => new GridBuilder(90, 40).Fill(0, Row, 9, 39, '#').Fill(10, 32, 89, 39, 'L');

    private sealed record RunResult(int Ticks, int Placed, int Mined, int Swaps, float WorstOverhang, MiniPhysics Sim);

    /// <summary>Drive the run from (5, 9) building row 10 from x 10 to <paramref name="end"/>.</summary>
    private static RunResult Run(ArrayTileGrid g, int end, int margin, int clearRows = 0, int maxTicks = 4000, int digTicks = 12, bool trail = false)
    {
        var sim = new MiniPhysics(g, new TilePoint(5, Row - 1)) { Blocks = 999, DigTicks = digTicks, PlatformUseTime = 10 };
        bool mining = false;
        int swaps = 0;
        float worst = float.MinValue;
        for (int tick = 0; tick < maxTicks; tick++)
        {
            int front = 10;
            while (front <= end && g.Get(front, Row).Kind == TileKind.Solid) front++;
            if (front > end) return new RunResult(tick, sim.Placed.Count, sim.Mined.Count, swaps, worst, sim);
            var k = sim.Kinematics;
            // Never over a tile that isn't built (margin 1: nor over the newest one) while standing.
            if (k.OnGround) worst = Math.Max(worst, k.X + PlayerPhysics.HitboxWidth - (front - margin));
            var s = BridgeRun.Decide(g, k, Row, front, +1, margin, clearRows, PlaceReach, PickReach, mining, clearRows > 0, Brake, trail: trail);
            bool nowMining = s.Act == BridgeAct.Mine;
            if (s.Act != BridgeAct.None && nowMining != mining) swaps++;
            if (s.Act != BridgeAct.None) mining = nowMining;
            var intent = new ControlIntent(s.Key < 0, s.Key > 0, false, false, s.Act != BridgeAct.None, s.Tile);
            sim.Step(intent, s.Act == BridgeAct.Mine ? SimTool.Pickaxe : SimTool.Block);
            Assert.Null(sim.Hurt);
        }
        throw new Xunit.Sdk.XunitException($"not done in {maxTicks} ticks: {sim}");
    }

    [Fact]
    public void OpenAir_PlacesEveryUse_WithoutStopping_AndNeverStandsOnTheNewestTile()
    {
        var g = Scene().Parse().Grid;
        var r = Run(g, 69, margin: 1);
        Assert.Equal(60, r.Placed);
        // Use time 10 → 600 ticks if every use places; plus the run-up from the shore.
        Assert.True(r.Ticks <= 700, $"took {r.Ticks} ticks for 60 tiles");
        Assert.True(r.WorstOverhang <= 0f, $"hitbox went {r.WorstOverhang} tiles over the newest tile");
        Assert.Equal(0, r.Sim.MaxFallTiles);
    }

    [Fact]
    public void NoDanger_Margin0_StillNeverOverAnUnbuiltTile()
    {
        var g = Scene().Parse().Grid;
        var r = Run(g, 49, margin: 0);
        Assert.Equal(40, r.Placed);
        Assert.True(r.WorstOverhang <= 0f, $"hitbox went {r.WorstOverhang} tiles over the front tile");
    }

    [Fact]
    public void Ceiling_MinesTheCorridorInBatches_AndKeepsGoing()
    {
        // A rock ceiling rows 6..9 over x 20..39: 3 corridor rows to mine in each of 20 columns.
        var g = Scene().Fill(20, 6, 39, Row - 1, '#').Parse().Grid;
        var r = Run(g, 59, margin: 1, clearRows: 3);
        Assert.Equal(50, r.Placed);
        Assert.Equal(60, r.Mined);
        for (int x = 20; x <= 39; x++)
            for (int y = Row - 3; y < Row; y++) Assert.Equal(TileKind.Air, g.Get(x, y).Kind);
        Assert.Equal(TileKind.Solid, g.Get(30, 6).Kind); // only the 3 rows asked for
        // Batches: far fewer hand swaps than one pair per column (40).
        Assert.True(r.Swaps <= 16, $"{r.Swaps} swaps");
        Assert.True(r.WorstOverhang <= 0f);
        // Work = 50 × 10 placing + 60 × 12 mining = 1220 ticks; the walking overlaps it.
        Assert.True(r.Ticks <= 1500, $"took {r.Ticks} ticks");
    }

    [Fact]
    public void StopX_KeepsTheHitboxOutOfTheFrontAndBlockedColumns()
    {
        Assert.Equal(20 - 1 - BridgeRun.Pad - PlayerPhysics.HitboxWidth, BridgeRun.StopX(20, 1, 1, null), 3);
        Assert.Equal(15 - BridgeRun.Pad - PlayerPhysics.HitboxWidth, BridgeRun.StopX(20, 1, 1, blocked: 15), 3);
        Assert.Equal(20 + 1 + 1 + BridgeRun.Pad, BridgeRun.StopX(20, -1, 1, null), 3);
        Assert.Equal(26 + BridgeRun.Pad, BridgeRun.StopX(20, -1, 0, blocked: 25), 3);
    }

    [Fact]
    public void LeftwardRun_Works()
    {
        // Shore on the right (x 80..89), building leftward from x 79 down to 30.
        var g = new GridBuilder(90, 40).Fill(80, Row, 89, 39, '#').Fill(0, 32, 79, 39, 'L').Parse().Grid;
        var sim = new MiniPhysics(g, new TilePoint(84, Row - 1)) { Blocks = 999, PlatformUseTime = 10 };
        int tick = 0;
        for (; tick < 1000; tick++)
        {
            int front = 79;
            while (front >= 30 && g.Get(front, Row).Kind == TileKind.Solid) front--;
            if (front < 30) break;
            var k = sim.Kinematics;
            if (k.OnGround) Assert.True(k.X >= front + 2 - 0.001f, $"tick {tick}: hitbox at {k.X}, front {front}");
            var s = BridgeRun.Decide(g, k, Row, front, -1, 1, 0, PlaceReach, PickReach, false, false, Brake);
            sim.Step(new ControlIntent(s.Key < 0, s.Key > 0, false, false, s.Act == BridgeAct.Place, s.Tile), SimTool.Block);
        }
        Assert.Equal(50, sim.Placed.Count);
        Assert.True(tick <= 600, $"took {tick} ticks");
    }

    [Fact]
    public void BestStand_PreferFeetY_StandsOnTheRowLevel_NotUpOnAHill()
    {
        // Shore x 0..9 at row 10; a hill x 13..16 rising to row 6 right of the gap; row tiles 10..12 to build.
        var g = new GridBuilder(40, 30).Fill(0, Row, 9, 29, '#').Fill(13, 6, 16, 29, '#').Parse().Grid;
        var upcoming = new List<TilePoint> { new(10, Row), new(11, Row), new(12, Row) };
        var free = PlatformPlan.BestStand(g, new TilePoint(5, Row - 1), upcoming, PlaceReach, solid: true);
        var row = PlatformPlan.BestStand(g, new TilePoint(5, Row - 1), upcoming, PlaceReach, solid: true, preferFeetY: Row - 1);
        Assert.NotNull(row);
        Assert.Equal(Row - 1, row!.Value.Y);
        Assert.NotNull(free);
    }

    [Fact]
    public void Trail_KeepsTheBodyWellBackFromTheTip_AtFullSpeed()
    {
        var g = Scene().Parse().Grid;
        var r = Run(g, 69, margin: 1, trail: true);
        Assert.Equal(60, r.Placed);
        Assert.True(r.Ticks <= 720, $"took {r.Ticks} ticks for 60 tiles");
        // The hitbox's front stays ≥ 2 tiles behind the tile being placed most of the way (stop line: 1).
        Assert.True(r.WorstOverhang <= 0f);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void TrailX_IsInReachAndBehindTheStopLine(int dir)
    {
        int front = 50;
        float stop = BridgeRun.StopX(front, dir, 1, null);
        float x = BridgeRun.TrailX(stop, front, dir, PlaceReach);
        Assert.True((x - stop) * dir <= 0f);
        var k = new PlayerKinematics(x, Row - 1, 0, 0, true);
        Assert.True(Reach.FromKinematics(k, new TilePoint(front, Row), PlaceReach, margin: 0.5f));
        Assert.False(Reach.FromKinematics(k, new TilePoint(front, Row), PlaceReach, margin: 0.7f));
    }
}
