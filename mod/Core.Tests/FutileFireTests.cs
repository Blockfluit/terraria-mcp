using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class FutileFireTests
{
    /// <summary>Lihzahrds behind temple walls (instance 0: 240 Wooden Arrows): after MaxMisses shots with no hit the
    /// target is skipped for BlockTicks; a hit starts over; another NPC in the slot isn't blocked.</summary>
    [Fact]
    public void MissesBlockTheTarget_AHitStartsOver()
    {
        var f = new FutileFire();
        for (int i = 0; i < FutileFire.MaxMisses - 1; i++) f.Shot(5, 100, i);
        Assert.False(f.Blocked(5, 100, 10));
        f.Hit(5);
        for (int i = 0; i < FutileFire.MaxMisses - 1; i++) f.Shot(5, 100, i);
        Assert.False(f.Blocked(5, 100, 10)); // the hit reset the count
        f.Shot(5, 100, 20);
        Assert.True(f.Blocked(5, 100, 21));
        Assert.False(f.Blocked(5, 101, 21)); // a new NPC in the slot
        Assert.False(f.Blocked(6, 100, 21));
        long t = 20 + FutileFire.BlockTicks;
        Assert.False(f.Blocked(5, 100, t));
        for (int i = 0; i < FutileFire.MaxMisses; i++) f.Shot(5, 100, t);
        Assert.True(f.Blocked(5, 100, t + FutileFire.BlockTicks)); // the second round is off twice as long
        Assert.False(f.Blocked(5, 100, t + 2 * FutileFire.BlockTicks));
    }
}
