using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class WormFightTests
{
    [Fact]
    public void Tracker_estimates_a_segment_velocity_from_its_positions()
    {
        var t = new SegmentTracker();
        Assert.Equal((0f, 0f), t.Observe(1, 100f, 50f, 10));
        var v = t.Observe(1, 100.5f, 49.75f, 11);
        Assert.Equal(0.5f, v.VX, 3);
        Assert.Equal(-0.25f, v.VY, 3);
        // Smoothed: the next step at 1.0 tiles/tick moves the estimate halfway.
        v = t.Observe(1, 101.5f, 49.75f, 12);
        Assert.Equal(0.75f, v.VX, 3);
        Assert.Equal((0.75f, -0.125f), t.Velocity(1));
    }

    [Fact]
    public void Tracker_starts_over_after_a_gap_in_sight()
    {
        var t = new SegmentTracker();
        t.Observe(1, 100f, 50f, 10);
        t.Observe(1, 101f, 50f, 11);
        // Out of sight for 20 ticks: no velocity across the gap.
        Assert.Equal((0f, 0f), t.Observe(1, 140f, 50f, 31));
        Assert.Equal(1f, t.Observe(1, 141f, 50f, 32).VX, 3);
        t.Prune(100);
        Assert.Equal((0f, 0f), t.Velocity(1));
    }

    [Fact]
    public void Tracker_same_tick_twice_keeps_the_estimate()
    {
        var t = new SegmentTracker();
        t.Observe(1, 100f, 50f, 10);
        t.Observe(1, 101f, 50f, 11);
        Assert.Equal(1f, t.Observe(1, 101f, 50f, 11).VX, 3);
    }

    private static WormTarget.Part P(int id, int def, float x, float y, float dist, bool vis = true, bool los = true) =>
        new(id, def, x, y, dist, vis, los);

    [Fact]
    public void Picks_the_head_over_a_lone_body_segment_at_the_same_distance()
    {
        var parts = new[] { P(1, 0, 10, 0, 10), P(2, 30, -10, 0, 10) };
        Assert.Equal(1, WormTarget.Pick(parts, 40f));
    }

    [Fact]
    public void Prefers_a_near_cluster_of_body_segments_over_a_far_head()
    {
        // Head 40 tiles away (alone); three body segments packed together 8 tiles away.
        var parts = new[] { P(1, 0, 40, 0, 40), P(2, 30, 8, 0, 8), P(3, 30, 10, 0, 10), P(4, 30, 12, 0, 12) };
        Assert.Equal(2, WormTarget.Pick(parts, 40f)); // the nearest of the cluster (as many neighbours as the middle one)
    }

    [Fact]
    public void Needs_sight_and_line_of_sight_unless_the_shots_come_from_the_sky()
    {
        var parts = new[] { P(1, 0, 5, 0, 5, los: false), P(2, 30, 30, 0, 30, vis: false), P(3, 35, 20, 0, 20) };
        Assert.Equal(3, WormTarget.Pick(parts, 40f));
        Assert.Equal(1, WormTarget.Pick(parts, 40f, fromSky: true));
        Assert.Null(WormTarget.Pick(new[] { P(1, 0, 60, 0, 60) }, 40f));
    }

    [Fact]
    public void Sky_volley_leads_from_above_the_target()
    {
        var sky = new SkyVolley();
        // A target 0 px above the player, moving right 8 px/tick; arrows at 16 px/tick from 600 px up: ~37 ticks.
        var (x, y) = sky.AimPoint(1000f, 5000f, 1000f, 8f, 0f, 16f, 90f);
        Assert.InRange(x, 5000f + 8f * 36f, 5000f + 8f * 39f);
        Assert.Equal(1000f, y, 1);
    }

    [Fact]
    public void Sky_volley_learns_where_arrows_start()
    {
        var sky = new SkyVolley();
        for (int i = 0; i < 20; i++) sky.Observe(5100f, 1000f - 750f, 1000f, 5000f);
        Assert.Equal(750f, sky.RisePx, 0);
        Assert.Equal(100f, sky.SidePx, 0);
        // An arrow fired from the player itself is not a sky arrow.
        sky.Observe(5000f, 990f, 1000f, 5000f);
        Assert.Equal(20, sky.Samples);
        Assert.Equal((5100f, 250f), sky.Origin(1000f, 5000f));
    }

    [Fact]
    public void Probe_focus_takes_the_nearest_probe_in_sight_and_keeps_it()
    {
        var f = new ProbeFocus();
        Assert.Null(f.Tick(new[] { new ProbeFocus.Probe(1, 31f, true, true) }));
        Assert.Equal(2, f.Tick(new[] { new ProbeFocus.Probe(1, 25f, true, true), new ProbeFocus.Probe(2, 20f, true, true),
            new ProbeFocus.Probe(3, 5f, true, false) }));
        // Kept while it stays within 36 tiles, even with a nearer one around.
        Assert.Equal(2, f.Tick(new[] { new ProbeFocus.Probe(1, 10f, true, true), new ProbeFocus.Probe(2, 34f, true, true) }));
        // Gone out of sight: the next nearest.
        Assert.Equal(1, f.Tick(new[] { new ProbeFocus.Probe(1, 10f, true, true), new ProbeFocus.Probe(2, 20f, false, true) }));
        Assert.Null(f.Tick(Array.Empty<ProbeFocus.Probe>()));
    }

    [Fact]
    public void Destroyer_facts_name_the_summon_and_are_found()
    {
        var d = BossFacts.Destroyer;
        Assert.Contains("Mechanical Worm", d.Summon);
        Assert.Contains("Soul of Night", d.Recipe);
        Assert.Contains("80000", d.Stats);
        Assert.Contains(d.Tips, t => t.Contains("Daedalus Stormbow"));
        Assert.Contains(d.Tips, t => t.Contains("ARENA HEIGHT") && t.Contains("50+ tiles above the ground"));
        Assert.Contains(d.Tips, t => t.Contains("Titanium Repeater") && t.Contains("Unholy Arrows") && t.Contains("Regeneration"));
        Assert.Same(d, BossFacts.Find("destroyer"));
        Assert.Same(d, BossFacts.Find("The Destroyer"));
        Assert.Same(d, BossFacts.Find("the_destroyer"));
        Assert.Contains(d, BossFacts.All);
    }

    [Fact]
    public void Twins_facts_are_found_by_either_eye()
    {
        var t = BossFacts.Twins;
        Assert.Contains("Mechanical Eye", t.Summon);
        Assert.Contains("Soul of Light", t.Recipe);
        Assert.Contains(t.Tips, x => x.Contains("spazmatism_first"));
        Assert.Same(t, BossFacts.Find("Retinazer"));
        Assert.Same(t, BossFacts.Find("the twins"));
        Assert.Contains(t, BossFacts.All);
    }

    [Fact]
    public void SkeletronPrime_facts()
    {
        var p = BossFacts.SkeletronPrime;
        Assert.Contains("Mechanical Skull", p.Summon);
        Assert.Contains("Bone", p.Recipe);
        Assert.Contains(p.Tips, x => x.Contains("hands_first"));
        Assert.Same(p, BossFacts.Find("Skeletron Prime"));
        Assert.Same(p, BossFacts.Find("mechanical skull"));
        Assert.NotSame(p, BossFacts.Find("skeletron"));
        Assert.Contains(p, BossFacts.All);
    }

    private static string[] Column(int platformRow, int groundRow, int height, bool unknownGap = false)
    {
        var rows = new string[height];
        for (int y = 0; y < height; y++)
            rows[y] = y == platformRow ? "====" : y >= groundRow ? "####" : unknownGap && y == groundRow - 3 ? "????" : "....";
        return rows;
    }

    [Fact]
    public void Arena_air_below_counts_open_rows_to_the_ground_through_platforms()
    {
        // Feet rest on the platform at row 3; a second platform row at 10 doesn't count as ground; ground from row 20.
        var rows = Column(3, 20, 24);
        rows[10] = "====";
        var g = ArrayTileGrid.Parse(rows).Grid;
        Assert.Equal(16, WormArena.AirBelow(g, 1, 3));
        Assert.Contains("only 16 rows", WormArena.LowArena(WormArena.AirBelow(g, 1, 3)));
    }

    [Fact]
    public void Arena_air_below_is_unknown_past_unseen_tiles_or_beyond_the_scan()
    {
        Assert.Null(WormArena.AirBelow(ArrayTileGrid.Parse(Column(3, 20, 24, unknownGap: true)).Grid, 1, 3));
        Assert.Null(WormArena.AirBelow(ArrayTileGrid.Parse(Column(3, 23, 24)).Grid, 1, 3, maxDepth: 10));
        Assert.Null(WormArena.LowArena(null));
    }

    [Fact]
    public void Arena_high_enough_gives_no_warning()
    {
        Assert.Null(WormArena.LowArena(WormArena.MinAirBelow));
        Assert.NotNull(WormArena.LowArena(13));
        // One column of the body over a solid block is enough to call it ground.
        var rows = Column(3, 40, 44);
        rows[12] = "..#.";
        Assert.Equal(8, WormArena.AirBelow(ArrayTileGrid.Parse(rows).Grid, 1, 3));
    }
}
