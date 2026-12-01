namespace LlmPlayer.Core.Grid;

/// <summary>An inclusive tile rectangle; <see cref="Empty"/> has no tiles.</summary>
public readonly record struct GridRect(int X0, int Y0, int X1, int Y1)
{
    public static readonly GridRect Empty = new(0, 0, -1, -1);

    public static GridRect Around(TilePoint c, int r) => new(c.X - r, c.Y - r, c.X + r, c.Y + r);

    public bool IsEmpty => X1 < X0 || Y1 < Y0;
    public int Width => IsEmpty ? 0 : X1 - X0 + 1;
    public int Height => IsEmpty ? 0 : Y1 - Y0 + 1;
    public int Area => Width * Height;
    public bool Contains(int x, int y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;

    /// <summary>The smallest rectangle holding both.</summary>
    public GridRect Union(GridRect o) =>
        IsEmpty ? o : o.IsEmpty ? this : new(Math.Min(X0, o.X0), Math.Min(Y0, o.Y0), Math.Max(X1, o.X1), Math.Max(Y1, o.Y1));

    public GridRect Intersect(GridRect o)
    {
        if (IsEmpty || o.IsEmpty) return Empty;
        var r = new GridRect(Math.Max(X0, o.X0), Math.Max(Y0, o.Y0), Math.Min(X1, o.X1), Math.Min(Y1, o.Y1));
        return r.IsEmpty ? Empty : r;
    }
}

/// <summary>
/// A copy of rectangular windows of a live grid that is filled a bounded number of tiles per call, so heavy searches
/// (explore_caves' frontier flood, tunnel and relocation scans) can run off the game thread against it
/// (<see cref="SnapshotJob{T}"/>) instead of reading tens of thousands of live tiles in one tick.
/// <list type="bullet">
/// <item><see cref="Cover"/> adds a window (copied in full); a window stays until <see cref="Clear"/>.</item>
/// <item><see cref="Refresh"/> queues a re-copy of the part of every window inside a rectangle (what may have changed:
/// the area the player saw since the last copy), so a kept snapshot costs only that area per search.</item>
/// <item><see cref="CopyStep"/> (the live grid's thread) copies at most <c>budget</c> tiles; true when nothing is
/// queued.</item>
/// <item><see cref="Get"/>: the first window holding the tile; outside every window it is Unknown.</item>
/// </list>
/// Not thread-safe by itself: copy on one thread, and read from another only while nothing is copied.
/// </summary>
public sealed class GridSnapshot : ITileGrid
{
    private sealed class Window
    {
        public GridRect R;
        public TileInfo[] T = Array.Empty<TileInfo>();
    }

    private static readonly TileInfo Unknown = new(TileKind.Unknown);
    private readonly List<Window> _windows = new();
    private readonly Queue<(Window Win, GridRect R)> _queue = new();
    private int _cursor;

    /// <summary>Tiles copied since this snapshot was made (tests, perf notes).</summary>
    public long Copied { get; private set; }

    /// <summary>Tiles still queued for copying.</summary>
    public int PendingTiles => _queue.Sum(q => q.R.Area) - _cursor;

    public bool Pending => _queue.Count > 0;

    public void Clear()
    {
        _windows.Clear();
        _queue.Clear();
        _cursor = 0;
    }

    /// <summary>Make sure a window with exactly these bounds exists; a new one is queued for a full copy.</summary>
    public void Cover(GridRect r)
    {
        if (r.IsEmpty || _windows.Any(w => w.R == r)) return;
        // Not pre-filled: every tile of a new window is copied before anything reads it (the job waits for the queue).
        var win = new Window { R = r, T = new TileInfo[r.Area] };
        _windows.Add(win);
        _queue.Enqueue((win, r));
    }

    /// <summary>Queue a re-copy of every window's part inside <paramref name="r"/>.</summary>
    public void Refresh(GridRect r)
    {
        foreach (var w in _windows)
        {
            var part = w.R.Intersect(r);
            if (!part.IsEmpty) _queue.Enqueue((w, part));
        }
    }

    /// <summary>Copy at most <paramref name="budget"/> queued tiles from <paramref name="live"/>. True when none is left.</summary>
    public bool CopyStep(ITileGrid live, int budget)
    {
        while (budget > 0 && _queue.Count > 0)
        {
            var (win, r) = _queue.Peek();
            int area = r.Area, w = r.Width, n = Math.Min(budget, area - _cursor);
            for (int i = _cursor; i < _cursor + n; i++)
            {
                int x = r.X0 + i % w, y = r.Y0 + i / w;
                win.T[(y - win.R.Y0) * win.R.Width + (x - win.R.X0)] = live.Get(x, y);
            }
            _cursor += n;
            budget -= n;
            Copied += n;
            if (_cursor >= area)
            {
                _queue.Dequeue();
                _cursor = 0;
            }
        }
        return _queue.Count == 0;
    }

    public TileInfo Get(int x, int y)
    {
        foreach (var w in _windows)
            if (w.R.Contains(x, y)) return w.T[(y - w.R.Y0) * w.R.Width + (x - w.R.X0)];
        return Unknown;
    }
}

/// <summary>
/// Work that reads many tiles, kept off the game thread: <see cref="Step"/> (game thread, once per tick) first fills the
/// snapshots, at most <c>budget</c> tiles per call, then runs the work on the thread pool; it returns true once
/// <see cref="Result"/> is there. The work must read only the snapshots and data copied for it (no live game state).
/// While a job runs, its snapshots must not be copied into (start the next job on them only after this one is done).
/// </summary>
public sealed class SnapshotJob<T>
{
    private readonly GridSnapshot[] _snaps;
    private readonly Func<T> _work;
    private Task<T>? _task;

    public SnapshotJob(Func<T> work, params GridSnapshot[] snapshots)
    {
        _work = work;
        _snaps = snapshots;
    }

    public bool Done { get; private set; }
    public T Result { get; private set; } = default!;

    /// <summary>Calls of <see cref="Step"/> so far (how many ticks the job took).</summary>
    public int Steps { get; private set; }

    /// <param name="inline">Run the work in this call instead of on the thread pool (tests).</param>
    public bool Step(ITileGrid live, int budget, bool inline = false)
    {
        if (Done) return true;
        Steps++;
        if (_task == null)
        {
            foreach (var s in _snaps)
            {
                if (!s.Pending) continue;
                int before = s.PendingTiles;
                if (!s.CopyStep(live, budget)) return false;
                budget -= before;
                if (budget <= 0 && _snaps.Any(o => o.Pending)) return false;
            }
            if (inline)
            {
                Result = _work();
                Done = true;
                return true;
            }
            _task = Task.Run(_work);
            return false;
        }
        if (!BackgroundWait.Done(_task)) return false;
        Result = _task.GetAwaiter().GetResult(); // a failed search throws here, on the game thread, like inline work would
        Done = true;
        return true;
    }
}
