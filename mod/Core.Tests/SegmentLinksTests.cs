using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>Worm enemies outside boss fights (Wyverns) and the plain attack's evasion against everything nearby.</summary>
public class SegmentLinksTests
{
    [Fact]
    public void A_segment_points_at_the_head_that_owns_its_life()
    {
        Assert.Equal(7, SegmentLinks.HeadOf(12, 7)); // a Wyvern body segment -> its head
        Assert.Equal(7, SegmentLinks.HeadOf(7, 7)); // the head points at itself
        Assert.Equal(3, SegmentLinks.HeadOf(3, -1)); // no link
        Assert.True(SegmentLinks.IsPartOf(12, 7, 7));
        Assert.True(SegmentLinks.IsPartOf(7, -1, 7));
        Assert.False(SegmentLinks.IsPartOf(12, 8, 7));
        Assert.False(SegmentLinks.IsPartOf(12, -1, -1));
    }

    [Fact]
    public void A_body_segment_reporting_no_velocity_takes_the_seen_one()
    {
        Assert.Equal((0.5f, -0.2f), SegmentLinks.Velocity(true, 0f, 0f, 0.5f, -0.2f));
        // The head (or any NPC) keeps its own velocity; so does a segment that reports one.
        Assert.Equal((0.3f, 0f), SegmentLinks.Velocity(false, 0.3f, 0f, 0.5f, -0.2f));
        Assert.Equal((0.3f, 0f), SegmentLinks.Velocity(true, 0.3f, 0f, 0.5f, -0.2f));
    }

    [Fact]
    public void Nearby_threats_are_the_nearest_few_within_range()
    {
        static EnemyMotion At(float x) => new(x, 0f, 0.5f, 0.5f, 0f, 0f);
        var near = Enumerable.Range(0, 20).Select(i => ((float)i + 1f, At(i))).Append((30f, At(99))).Reverse().ToList();
        var got = NearbyThreats.Nearest(near);
        Assert.Equal(NearbyThreats.Max, got.Count);
        Assert.Equal(0f, got[0].CX); // nearest first
        Assert.DoesNotContain(got, m => m.CX == 99f); // beyond 16 tiles
    }

    [Fact]
    public void A_second_segment_sweeping_in_is_dodged_even_when_the_aimed_one_is_harmless()
    {
        // Standing on a floor at y 10. The aimed segment hangs 12 tiles up (no threat); another segment of the same worm
        // sweeps in level with the player from the right at 0.5 tiles/tick. Forecasting only the aimed one stood still.
        const float floor = 10f;
        var me = new PlayerKinematics(10.375f, 9f, 0f, 0f, true);
        var aimed = new EnemyMotion(12f, -3f, 0.9f, 0.9f, 0f, 0f);
        var sweeping = new EnemyMotion(17f, 8.5f, 0.9f, 0.9f, -0.5f, 0f);
        var only = new Evasion().Tick(new EvasionInputs(me, aimed, WeaponStyle.Ranged, 0, false, floor, true, true));
        Assert.False(only.Evading);
        var all = new Evasion().Tick(new EvasionInputs(me, aimed, WeaponStyle.Ranged, 0, false, floor, true, true,
            Others: NearbyThreats.Nearest(new[] { (6f, sweeping) })));
        Assert.True(all.Evading);
    }
}
