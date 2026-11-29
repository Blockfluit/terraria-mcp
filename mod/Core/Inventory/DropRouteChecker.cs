using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Inventory;

/// <summary>
/// Drop route checks (<see cref="DropRoutes.Check"/>) that never block the game. Each requested check copies a window
/// around the player, the item and its grab stands from the live grid into a snapshot (at most
/// <see cref="TilesPerTick"/> tiles per <see cref="Tick"/>, shared by all queued checks, on the caller's thread), then
/// searches that snapshot on the thread pool. Results are cached per item for <see cref="CacheTicks"/> and reused from
/// any standing tile within <see cref="ReuseDistance"/> of where they were checked (walking a step doesn't change a
/// there-and-back detour). Callers get a result or "not yet" (<see cref="TryGet"/>) and ask again a tick later.
/// Measured in game before (sync, live grid): 20-38 ms per check, ~100k tile reads each, up to 6 per get_state (~110 ms
/// freezes); the snapshot is a few thousand reads and the search runs off the game thread.
/// Main thread only, except the searches themselves (they only touch their own snapshot).
/// </summary>
public sealed class DropRouteChecker
{
    public const int TilesPerTick = 3000, Margin = 16, MaxWidth = 120, MaxHeight = 100, CacheTicks = 180, ReuseDistance = 3,
        MaxJobs = 16, NodesPerLeg = 4000;

    /// <summary>One item as it lies: its index, type and tile (a different item in the same slot is a new key).</summary>
    public readonly record struct Key(int Item, int Type, TilePoint At);

    private sealed class Job
    {
        public required Key Key;
        public required TilePoint From;
        public required IReadOnlySet<TilePoint> Stands;
        public required MovementProfile Profile;
        public int X0, Y0, W, H, Copied;
        public TileInfo[,]? Tiles;
        public Task<DropRoute>? Search;
    }

    private readonly record struct Done(TilePoint From, uint Tick, DropRoute Route);

    private readonly Dictionary<Key, Done> _done = new();
    private readonly List<Job> _jobs = new();

    /// <summary>Snapshot tiles copied per tick so far (tests; get_perf).</summary>
    public long TilesCopied { get; private set; }

    public int Pending => _jobs.Count;

    /// <summary>A finished check of this item from near <paramref name="from"/>, at most <see cref="CacheTicks"/> old.</summary>
    public bool TryGet(Key key, TilePoint from, uint now, out DropRoute route)
    {
        route = default;
        if (!_done.TryGetValue(key, out var d) || now - d.Tick > CacheTicks || !Near(d.From, from)) return false;
        route = d.Route;
        return true;
    }

    /// <summary>Queue a check (no-op when one for this item is queued or running already, or the queue is full: the
    /// caller asks again later). One job per item at a time: a walking player asking every tick from a new tile must not
    /// pile up checks from tiles it has left (each finishes within a few ticks, well within <see cref="ReuseDistance"/>).</summary>
    public void Request(Key key, TilePoint from, IReadOnlySet<TilePoint> stands, MovementProfile profile)
    {
        foreach (var j in _jobs)
            if (j.Key == key) return;
        if (_jobs.Count >= MaxJobs) return;
        var job = new Job { Key = key, From = from, Stands = new HashSet<TilePoint>(stands), Profile = profile };
        Window(job);
        _jobs.Add(job);
    }

    /// <summary>Main-thread time a tick may spend copying (a live tile read costs ~0.3-3 µs: lighting, map, protection).</summary>
    public const double CopyMsPerTick = 2.0;

    /// <summary>Advance the queue: copy up to <see cref="TilesPerTick"/> live tiles (and at most
    /// <paramref name="maxCopyMs"/> of copying) into the oldest snapshots, start searches whose snapshot is complete, and
    /// collect finished ones. Call once per tick on the live grid's thread.</summary>
    public void Tick(ITileGrid live, uint now, double maxCopyMs = CopyMsPerTick)
    {
        int budget = TilesPerTick;
        long deadline = double.IsFinite(maxCopyMs)
            ? System.Diagnostics.Stopwatch.GetTimestamp() + (long)(maxCopyMs * System.Diagnostics.Stopwatch.Frequency / 1000)
            : long.MaxValue;
        for (int n = 0; n < _jobs.Count; n++)
        {
            var job = _jobs[n];
            if (job.Search != null)
            {
                if (!job.Search.IsCompleted) continue;
                var route = job.Search.IsFaulted
                    ? new DropRoute(false, 0, "check failed: " + job.Search.Exception?.GetBaseException().Message)
                    : job.Search.Result;
                _done[job.Key] = new Done(job.From, now, route);
                _jobs.RemoveAt(n--);
                continue;
            }
            // The first copy of a tick always runs (some progress every tick); later ones only while time is left.
            if (budget <= 0 || (budget < TilesPerTick && System.Diagnostics.Stopwatch.GetTimestamp() > deadline)) continue;
            budget -= Copy(job, live, budget, deadline);
            if (job.Copied < job.W * job.H) continue;
            SealEdges(job.Tiles!, job.W, job.H);
            var snapshot = new ArrayTileGrid(job.X0, job.Y0, job.Tiles!);
            var (from, at, stands, profile) = (job.From, job.Key.At, job.Stands, job.Profile);
            job.Tiles = null; // the snapshot owns the array now
            job.Search = Task.Run(() => DropRoutes.Check(snapshot, from, at, stands, profile, NodesPerLeg));
        }
        Prune(now);
    }

    /// <summary>Forget everything (world change). Running searches finish on their own; their results are dropped.</summary>
    public void Clear()
    {
        _jobs.Clear();
        _done.Clear();
    }

    private static bool Near(TilePoint a, TilePoint b) =>
        Math.Abs(a.X - b.X) <= ReuseDistance && Math.Abs(a.Y - b.Y) <= ReuseDistance;

    private static void Window(Job job)
    {
        int x1 = Math.Min(job.From.X, job.Key.At.X), x2 = Math.Max(job.From.X, job.Key.At.X) + 1;
        int y1 = Math.Min(job.From.Y, job.Key.At.Y) - 2, y2 = Math.Max(job.From.Y, job.Key.At.Y);
        foreach (var s in job.Stands)
        {
            x1 = Math.Min(x1, s.X);
            x2 = Math.Max(x2, s.X + 1);
            y1 = Math.Min(y1, s.Y - 2);
            y2 = Math.Max(y2, s.Y);
        }
        (job.X0, job.W) = Span(x1, x2, job.From.X, MaxWidth);
        (job.Y0, job.H) = Span(y1, y2, job.From.Y, MaxHeight);
        job.Tiles = new TileInfo[job.W, job.H];
    }

    /// <summary>[lo-margin, hi+margin], capped at <paramref name="max"/> around <paramref name="keep"/> (the start).</summary>
    private static (int Origin, int Size) Span(int lo, int hi, int keep, int max)
    {
        int a = lo - Margin, b = hi + Margin;
        if (b - a + 1 <= max) return (a, b - a + 1);
        int origin = Math.Clamp(keep - max / 2, a, b - max + 1);
        return (origin, max);
    }

    private int Copy(Job job, ITileGrid live, int budget, long deadline)
    {
        int total = job.W * job.H, end = Math.Min(total, job.Copied + budget), start = job.Copied;
        var tiles = job.Tiles!;
        int i = start;
        for (; i < end; i++)
        {
            // Check the clock every 256 tiles (always copy at least that many: progress every tick).
            if (((i - start) & 255) == 255 && System.Diagnostics.Stopwatch.GetTimestamp() > deadline) break;
            int lx = i % job.W, ly = i / job.W;
            tiles[lx, ly] = live.Get(job.X0 + lx, job.Y0 + ly);
        }
        job.Copied = i;
        TilesCopied += i - start;
        return i - start;
    }

    /// <summary>The window's outer ring can't be walked or stood on (as <see cref="PlanJob"/>'s): beyond it the snapshot
    /// reads as solid ground, which a search would otherwise plan to stand on.</summary>
    private static void SealEdges(TileInfo[,] t, int w, int h)
    {
        for (int x = 0; x < w; x++) t[x, 0] = t[x, h - 1] = PlanJob.WindowEdge;
        for (int y = 0; y < h; y++) t[0, y] = t[w - 1, y] = PlanJob.WindowEdge;
    }

    private void Prune(uint now)
    {
        if (_done.Count < 64) return;
        foreach (var k in _done.Where(kv => now - kv.Value.Tick > CacheTicks).Select(kv => kv.Key).ToList()) _done.Remove(k);
    }
}
