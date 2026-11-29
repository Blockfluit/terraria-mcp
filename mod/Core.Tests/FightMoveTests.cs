using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Observe;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Fighting while moving (instance 0 metrics, Musket attack all kite vs goblins in a town): stance hysteresis,
/// the band kite, moving-goal replans that keep their way, and the play metrics that misread a town as a shaft or an
/// attack run as auto-defend's.</summary>
public class FightMoveTests
{
    // ---- stance hysteresis ------------------------------------------------------------------------------------------

    [Fact]
    public void Stance_ABriefLossOfSightKeepsTheKite()
    {
        var h = new StanceHysteresis();
        Assert.Equal(StanceMove.Hold, h.Tick(StanceMove.Hold, true, 12f, true, 15f));
        // A goblin passes behind a house wall for half a second: still kiting, no walk.
        for (int i = 0; i < 30; i++) Assert.Equal(StanceMove.Hold, h.Tick(StanceMove.PathToward, true, 12f, false, 15f));
        Assert.Equal(StanceMove.Hold, h.Tick(StanceMove.Hold, true, 12f, true, 15f));
        // Out of sight for good: walk toward it.
        StanceMove last = StanceMove.Hold;
        for (int i = 0; i <= StanceHysteresis.LosGraceTicks + 1; i++) last = h.Tick(StanceMove.PathToward, true, 12f, false, 15f);
        Assert.Equal(StanceMove.PathToward, last);
    }

    [Fact]
    public void Stance_LeavesTheBandOnlyWellBeyondItsEdge()
    {
        var h = new StanceHysteresis();
        h.Tick(StanceMove.Hold, true, 14f, true, 15f);
        Assert.Equal(StanceMove.Hold, h.Tick(StanceMove.PathToward, true, 16.5f, true, 15f));
        Assert.Equal(StanceMove.PathToward, h.Tick(StanceMove.PathToward, true, 18.5f, true, 15f));
        // Walking again: back in the band holds at once.
        Assert.Equal(StanceMove.Hold, h.Tick(StanceMove.Hold, true, 14f, true, 15f));
    }

    [Fact]
    public void Stance_MeleePassesThrough()
    {
        var h = new StanceHysteresis();
        h.Tick(StanceMove.Hold, false, 1f, true, 3f);
        Assert.Equal(StanceMove.PathToward, h.Tick(StanceMove.PathToward, false, 4f, false, 3f));
    }

    // ---- band kite --------------------------------------------------------------------------------------------------

    [Fact]
    public void KiteBand_RunsAwayThenBackInsideTheBand()
    {
        // Target on the right (dx > 0): away = left.
        Assert.Equal(-1, KiteBand.Dir(0, 10f, 10f, 12f, 15f));
        Assert.Equal(-1, KiteBand.Dir(-1, 13.5f, 13.5f, 12f, 15f));
        Assert.Equal(1, KiteBand.Dir(-1, 14.2f, 14.2f, 12f, 15f)); // near the far edge: back toward it
        Assert.Equal(1, KiteBand.Dir(1, 13f, 13f, 12f, 15f));
        Assert.Equal(-1, KiteBand.Dir(1, 11.8f, 11.8f, 12f, 15f)); // at keep_distance: away again
        // A sim: the target stands still 13 tiles right; the run never leaves the band (10..15).
        float x = 0f;
        int dir = 0;
        for (int t = 0; t < 2000; t++)
        {
            float dist = 13f - x;
            dir = KiteBand.Dir(dir, dist, dist, 12f, 15f);
            x += dir * 0.2f;
            Assert.InRange(13f - x, 10f, 15f);
        }
    }

    // ---- moving-goal replans ----------------------------------------------------------------------------------------

    private static PathStep[] Line(int from, int to) =>
        (from <= to ? Enumerable.Range(from, to - from + 1) : Enumerable.Range(to, from - to + 1).Reverse())
        .Select(x => new PathStep(new(x, 0), MoveKind.Walk)).ToArray();

    private static ITileGrid Flat() => ArrayTileGrid.Parse(new[] { new string('.', 80), new string('X', 80) }).Grid;

    [Fact]
    public void MovedGoal_TheSameWayExtendedIsTaken()
    {
        // Walking right to 20; the goal moved on to 26: the new route starts the same way.
        Assert.True(ReplanPolicy.AdoptMovedGoal(Flat(), new(40, 0), Line(41, 60), Line(41, 66), new(66, 0)));
        // Only two steps left: the new route still starts on them.
        Assert.True(ReplanPolicy.AdoptMovedGoal(Flat(), new(40, 0), Line(41, 42), Line(41, 50), new(50, 0)));
    }

    [Fact]
    public void MovedGoal_AnotherWayOnlyWhenClearlyBetter()
    {
        // The goal went round to the other side (left of the player): turning back is clearly cheaper.
        Assert.True(ReplanPolicy.AdoptMovedGoal(Flat(), new(40, 0), Line(41, 60), Line(39, 30), new(30, 0)));
        // The other way barely cheaper (the goal danced a tile across): keep going.
        Assert.False(ReplanPolicy.AdoptMovedGoal(Flat(), new(40, 0), Line(41, 44), Line(39, 36), new(43, 0)));
    }

    // ---- play metrics -----------------------------------------------------------------------------------------------

    private static Func<int, int, bool> Solid(params string[] rows) => (x, y) =>
        y >= 0 && y < rows.Length && x >= 0 && x < rows[y].Length && rows[y][x] == '#';

    [Fact]
    public void Shaft_AVerticalPassageOpenAboveIsOne()
    {
        // A 2-wide shaft, body at x=2..3 feet row 8.
        var s = Solid(
            "##..##",
            "##..##",
            "##..##",
            "##..##",
            "##..##",
            "##..##",
            "##..##",
            "##..##",
            "##..##",
            "######");
        Assert.True(ShaftShape.IsShaft(s, 2, 8));
        Assert.True(ShaftShape.HitInShaft(s, 2, 8, fromAbove: true));
        Assert.False(ShaftShape.HitInShaft(s, 2, 8, fromAbove: false)); // a goblin walking in on the same level
    }

    [Fact]
    public void Shaft_TownSpotsAreNot()
    {
        // Between two houses' closed doors (doors and walls only up to 3 rows above the floor here: a dip, no passage).
        var doors = Solid(
            "......",
            "......",
            "......",
            "......",
            "......",
            "......",
            "##..##",
            "##..##",
            "##..##",
            "######");
        Assert.False(ShaftShape.IsShaft(doors, 2, 8));
        // A narrow room under a roof: nothing drops in.
        var room = Solid(
            "......",
            "......",
            "......",
            "......",
            "######",
            "##..##",
            "##..##",
            "##..##",
            "##..##",
            "######");
        Assert.False(ShaftShape.IsShaft(room, 2, 8));
        // Open ground.
        Assert.False(ShaftShape.IsShaft(Solid("......", "......", "......", "......", "......", "......", "......", "......", "......", "######"), 2, 8));
    }

    [Fact]
    public void Metrics_ARunBelongsToItsTaskEvenWhenAReflexOwnsItsFirstTick()
    {
        var m = new PlayMetrics();
        float x = 0;
        void Tick(string kind, float vx)
        {
            x += vx / 16f;
            m.Sample(new MetricSample { Kind = kind, RunKind = "attack", RunId = 1, X = x, VelX = vx, MaxSpeed = 3f, RunAccel = 0.08f, WallMs = 16 }, 1000 + (long)(x * 100));
        }
        Tick("auto-defend", 0f);
        m.NotePlan(Line(0, 20).Select(s => s.Pos), null);
        for (int i = 0; i < 200; i++) Tick("attack", 3f);
        m.NotePlan(Line(37, 50).Select(s => s.Pos), null);
        for (int i = 0; i < 100; i++) Tick("attack", 3f);
        m.NoteFinished("attack", 0);
        var r = m.Report();
        Assert.True(r.Kinds.ContainsKey("attack"));
        Assert.Equal(1, r.Kinds["attack"]["replans"]);
        Assert.True(!r.Kinds.TryGetValue("auto-defend", out var ad) || !ad.ContainsKey("replans"));
    }

    [Fact]
    public void Metrics_ANewWalksRouteAddsToTheRouteInsteadOfCountingAsAReplan()
    {
        var m = new PlayMetrics();
        float x = 0;
        long t = 5000;
        void Tick(float vx)
        {
            x += vx / 16f;
            m.Sample(new MetricSample { Kind = "pick_up_items", RunId = 2, X = x, VelX = vx, MaxSpeed = 3f, RunAccel = 0.08f, WallMs = 16 }, t++);
        }
        Tick(0f);
        m.NotePlan(Line(0, 20).Select(s => s.Pos), null);
        for (int i = 0; i < 107; i++) Tick(3f); // 20 tiles
        m.NotePlan(Line(20, 40).Select(s => s.Pos), null, newWalk: true); // the next drop
        for (int i = 0; i < 107; i++) Tick(3f);
        m.NoteFinished("pick_up_items", 0);
        var v = m.Report().Kinds["pick_up_items"];
        Assert.False(v.ContainsKey("replans"));
        Assert.Equal(40, v["route"]);
        Assert.InRange(v["walkPerRoute"], 0.95, 1.05);
    }
}
