namespace LlmPlayer.Core.Observe;

/// <summary>One measured piece of main-thread work (get_perf's rows).</summary>
public sealed record PerfRow(string Name, int Count, double AvgMs, double MaxMs, double LastMs, int Slow, string? MaxDetails);

/// <summary>
/// Main-thread budget watchdog's bookkeeping (no clock of its own: the mod measures, this keeps per-name count, total,
/// max and slow count, and decides what to log). A piece of work slower than <see cref="SlowMs"/> is "slow"; one game
/// update whose mod work adds up to more than <see cref="UpdateSlowMs"/> is a slow update. Logging is rate-limited per
/// name so a work item that is slow every tick doesn't flood the log. Not thread-safe: main thread only.
/// </summary>
public sealed class PerfStats
{
    public const double SlowMs = 8, UpdateSlowMs = 33;
    /// <summary>A name logs again only after this many ms of wall time, unless it beats its own logged max.</summary>
    public const double LogEveryMs = 2000;

    private sealed class Entry
    {
        public int Count, Slow;
        public double Total, Max, Last, LastLoggedAt = double.NegativeInfinity, LoggedMax;
        public string? MaxDetails;
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>Record one measurement at wall time <paramref name="nowMs"/>. Returns true when it should be logged
    /// (slow, and this name hasn't logged within <see cref="LogEveryMs"/>, or it's a new worst).</summary>
    public bool Record(string name, double ms, double nowMs, string? details = null, double slowMs = SlowMs)
    {
        if (!_entries.TryGetValue(name, out var e)) _entries[name] = e = new Entry();
        e.Count++;
        e.Total += ms;
        e.Last = ms;
        if (ms > e.Max)
        {
            e.Max = ms;
            e.MaxDetails = details;
        }
        if (ms <= slowMs) return false;
        e.Slow++;
        if (nowMs - e.LastLoggedAt < LogEveryMs && ms <= e.LoggedMax) return false;
        e.LastLoggedAt = nowMs;
        e.LoggedMax = Math.Max(e.LoggedMax, ms);
        return true;
    }

    /// <summary>Set the details of a name's current max (when they're only worth building for a slow one).</summary>
    public void SetMaxDetails(string name, string details)
    {
        if (_entries.TryGetValue(name, out var e) && e.Last >= e.Max) e.MaxDetails = details;
    }

    public void Reset() => _entries.Clear();

    /// <summary>Rows, worst max first.</summary>
    public List<PerfRow> Rows(int top = int.MaxValue) => _entries
        .Select(kv => new PerfRow(kv.Key, kv.Value.Count, Round(kv.Value.Total / Math.Max(1, kv.Value.Count)), Round(kv.Value.Max),
            Round(kv.Value.Last), kv.Value.Slow, kv.Value.MaxDetails))
        .OrderByDescending(r => r.MaxMs).ThenBy(r => r.Name, StringComparer.Ordinal).Take(top).ToList();

    private static double Round(double ms) => Math.Round(ms, 3);
}

/// <summary>
/// Sums the mod's top-level work inside one game update (nested scopes are already part of their parent) and remembers
/// the biggest piece, so a slow update can say what made it slow.
/// </summary>
public sealed class UpdateBudget
{
    public double ModMs { get; private set; }
    public string? Worst { get; private set; }
    public double WorstMs { get; private set; }

    public void Begin()
    {
        ModMs = 0;
        Worst = null;
        WorstMs = 0;
    }

    public void Add(string name, double ms)
    {
        ModMs += ms;
        if (ms > WorstMs)
        {
            WorstMs = ms;
            Worst = name;
        }
    }
}
