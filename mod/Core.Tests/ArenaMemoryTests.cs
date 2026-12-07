using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class ArenaMemoryTests
{
    [Fact]
    public void SameBossWithoutArena_ReusesTheLastOne()
    {
        var m = new ArenaMemory();
        var a = new ArenaBounds(100, 200);
        Assert.Equal((a, false), m.Resolve(5, 398, true, a));
        Assert.Equal((a, true), m.Resolve(5, 398, true, null));
        Assert.Equal(((ArenaBounds?)null, false), m.Resolve(6, 398, true, null)); // another boss
        Assert.Equal(((ArenaBounds?)null, false), m.Resolve(5, 398, false, null)); // not a boss
        m.Forget();
        Assert.Equal(((ArenaBounds?)null, false), m.Resolve(5, 398, true, null));
    }
}
