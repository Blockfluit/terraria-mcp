using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class BallisticsTests
{
    /// <summary>A wooden-arrow-like shot: straight for 15 ticks, then +0.1 px/tick² down.</summary>
    private static void Fly(Ballistics b, int key, int type, float g, int straight, int ticks, float vx = 10f)
    {
        float vy = 0f;
        for (int t = 0; t < ticks; t++)
        {
            b.Observe(key, type, vx, vy);
            if (t >= straight) vy += g;
        }
    }

    [Fact]
    public void Learns_a_falling_arrow_and_raises_the_aim_for_it()
    {
        var b = new Ballistics();
        Fly(b, 1, 1, 0.1f, 15, 40);
        var g = Assert.NotNull(b.Gravity(1));
        Assert.Equal(0.1f, g.G, 3);
        Assert.Equal(15, g.StartAge);
        Assert.Equal(10f, b.Speed(1), 2);
        Assert.Equal(1, b.LastType);
        // 600 px at 10 px/tick: 60 ticks, 45 of them falling: 0.5 * 0.1 * 45² ≈ 101 px.
        Assert.InRange(b.Drop(1, 60f), 100f, 102f);
        float y = b.RaisedAimY(1, 0f, 0f, 600f, 0f, 10f);
        Assert.InRange(y, -110f, -100f);
    }

    [Fact]
    public void A_straight_shot_is_never_raised()
    {
        var b = new Ballistics();
        Fly(b, 1, 5, 0f, 0, 60, 12f);
        Assert.Null(b.Gravity(5));
        Assert.Equal(0f, b.RaisedAimY(5, 0f, 0f, 600f, 0f, 12f));
        Assert.Equal(0f, b.Drop(99, 60f)); // never seen
    }

    [Fact]
    public void A_hit_or_a_bounce_does_not_teach_a_gravity()
    {
        var b = new Ballistics();
        b.Observe(1, 1, 10f, 0f);
        b.Observe(1, 1, 10f, 3f); // one odd jump
        b.Observe(1, 1, 10f, 3f);
        Assert.Null(b.Gravity(1));
    }
}
