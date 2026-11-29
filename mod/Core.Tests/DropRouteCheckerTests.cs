using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Tests;

public class DropRouteCheckerTests
{
    /// <summary>Counts reads and the threads they come from: the search must only read its snapshot.</summary>
    private sealed class LiveGrid(ITileGrid inner) : ITileGrid
    {
        public int Reads;
        public readonly HashSet<int> Threads = new();
        public TileInfo Get(int x, int y)
        {
            Reads++;
            lock (Threads) Threads.Add(Environment.CurrentManagedThreadId);
            return inner.Get(x, y);
        }
    }

    private static IReadOnlySet<TilePoint> Stands(TilePoint item) => GrabMath.Stands(item.X * 16, item.Y * 16, 16, 16, 42);

    private static DropRoute Run(DropRouteChecker c, ITileGrid live, DropRouteChecker.Key key, TilePoint from, out int ticks)
    {
        ticks = 0;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        DropRoute r;
        while (!c.TryGet(key, from, (uint)ticks, out r))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            c.Request(key, from, Stands(key.At), new MovementProfile());
            c.Tick(live, (uint)ticks);
            ticks++;
            Thread.Sleep(1);
        }
        return r;
    }

    private static (ArrayTileGrid, Dictionary<char, TilePoint>) Floor() => new GridBuilder(80, 30)
        .Fill(0, 20, 79, 29, '#').Fill(40, 20, 42, 28, '.').Put(10, 19, 'S').Put(30, 19, 'G').Parse();

    /// <summary>The bottom of <see cref="Floor"/>'s pit: 9 deep, no way back up.</summary>
    private static readonly TilePoint Pit = new(41, 28);

    [Fact]
    public void SameVerdictAsTheDirectCheck_AndTheSearchNeverReadsTheLiveGrid()
    {
        var (g, m) = Floor();
        var live = new LiveGrid(g);
        int main = Environment.CurrentManagedThreadId;
        var c = new DropRouteChecker();
        var key = new DropRouteChecker.Key(3, 7, m['G']);
        var r = Run(c, live, key, m['S'], out _);
        var direct = DropRoutes.Check(g, m['S'], m['G'], Stands(m['G']), new MovementProfile());
        Assert.True(r.Safe, r.Why);
        Assert.Equal(direct.Safe, r.Safe);
        Assert.Equal(direct.Seconds, r.Seconds, 3);
        Assert.Equal(new[] { main }, live.Threads);
        Assert.Equal(0, c.Pending);
    }

    [Fact]
    public void PitWithNoWayBack_IsUnsafeToo()
    {
        var (g, m) = Floor();
        var c = new DropRouteChecker();
        var r = Run(c, g, new DropRouteChecker.Key(1, 1, Pit), m['S'], out _);
        Assert.False(r.Safe);
        Assert.StartsWith("no way back", r.Why);
    }

    [Fact]
    public void CopyIsSpreadOverTicks_WithinTheBudget()
    {
        var (g, m) = Floor();
        var live = new LiveGrid(g);
        var c = new DropRouteChecker();
        // Several items at once: the budget is shared, every tick reads at most TilesPerTick live tiles.
        var keys = Enumerable.Range(0, 5).Select(i => new DropRouteChecker.Key(i, 1, new TilePoint(20 + i * 5, 19))).ToList();
        foreach (var k in keys) c.Request(k, m['S'], Stands(k.At), new MovementProfile());
        int before = 0, maxPerTick = 0;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        uint t = 0;
        for (; c.Pending > 0; t++)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            c.Tick(live, t, double.PositiveInfinity);
            maxPerTick = Math.Max(maxPerTick, live.Reads - before);
            before = live.Reads;
            Thread.Sleep(1);
        }
        Assert.InRange(maxPerTick, 1, DropRouteChecker.TilesPerTick);
        foreach (var k in keys) Assert.True(c.TryGet(k, m['S'], t, out _));
    }

    [Fact]
    public void NoTimeLeft_StillCopiesSomeTilesEveryTick_AndFinishes()
    {
        var (g, m) = Floor();
        var live = new LiveGrid(g);
        var c = new DropRouteChecker();
        var key = new DropRouteChecker.Key(3, 7, m['G']);
        c.Request(key, m['S'], Stands(m['G']), new MovementProfile());
        var deadline = DateTime.UtcNow.AddSeconds(10);
        uint t = 0;
        for (; c.Pending > 0; t++)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            int before = live.Reads;
            c.Tick(live, t, maxCopyMs: 0);
            Assert.True(live.Reads - before <= 256);
            Thread.Sleep(1);
        }
        Assert.True(c.TryGet(key, m['S'], t, out var r) && r.Safe, r.Why);
    }

    [Fact]
    public void Cache_ReusedNearby_ExpiresAndIsPerItem()
    {
        var (g, m) = Floor();
        var c = new DropRouteChecker();
        var key = new DropRouteChecker.Key(3, 7, m['G']);
        Run(c, g, key, m['S'], out int ticks);
        uint done = (uint)ticks;
        var s = m['S'];
        Assert.True(c.TryGet(key, new TilePoint(s.X + DropRouteChecker.ReuseDistance, s.Y), done, out _));
        Assert.False(c.TryGet(key, new TilePoint(s.X + DropRouteChecker.ReuseDistance + 1, s.Y), done, out _));
        Assert.False(c.TryGet(key, s, done + DropRouteChecker.CacheTicks + 5, out _));
        Assert.False(c.TryGet(key with { Type = 8 }, s, done, out _));   // another item in the same slot
        Assert.False(c.TryGet(key with { At = new TilePoint(31, 19) }, s, done, out _)); // the item moved
    }

    [Fact]
    public void Request_Deduplicates_AndCapsTheQueue()
    {
        var (_, m) = Floor();
        var c = new DropRouteChecker();
        var key = new DropRouteChecker.Key(3, 7, m['G']);
        c.Request(key, m['S'], Stands(m['G']), new MovementProfile());
        c.Request(key, new TilePoint(m['S'].X + 1, m['S'].Y), Stands(m['G']), new MovementProfile());
        c.Request(key, new TilePoint(m['S'].X + 20, m['S'].Y), Stands(m['G']), new MovementProfile()); // walked on: still one
        Assert.Equal(1, c.Pending);
        for (int i = 0; i < 40; i++) c.Request(new DropRouteChecker.Key(100 + i, 1, m['G']), m['S'], Stands(m['G']), new MovementProfile());
        Assert.Equal(DropRouteChecker.MaxJobs, c.Pending);
    }
}
