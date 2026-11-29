using System.Diagnostics;
using LlmPlayer.Core.Observe;

namespace LlmPlayer.Observe;

/// <summary>
/// Main-thread budget watchdog: <c>using var _ = Perf.Measure("name");</c> around a piece of the mod's work records its
/// wall time (Core's <see cref="PerfStats"/>: count, avg, max, slow count; bridge <c>get_perf</c>) and logs
/// <c>[perf] slow: name N ms (details)</c> above <see cref="PerfStats.SlowMs"/>. The bridge wraps every game update
/// (<see cref="BeginUpdate"/>/<see cref="EndUpdate"/>): top-level scopes inside it add up to the mod's share, and an
/// update whose share is over <see cref="PerfStats.UpdateSlowMs"/> logs <c>[perf] slow update</c>. A scope is a struct
/// (no allocation); names should be constants or cached (<see cref="Name"/>). Main thread only.
/// </summary>
public static class Perf
{
    private static readonly PerfStats Stats = new();
    private static readonly UpdateBudget Budget = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;
    private static int _depth;
    private static bool _inUpdate;
    private static long _updateStart;
    private static int _gen0, _gen2;
    private static TimeSpan _gcPause, _jit;
    private static int _logsThisSecond;
    private static long _logSecond;

    public static double NowMs => Clock.ElapsedTicks * MsPerTick;

    /// <summary>A running measurement; disposing records it.</summary>
    public struct Scope : IDisposable
    {
        private readonly string? _name;
        private readonly long _start;
        private readonly int _depth;

        internal Scope(string name)
        {
            _name = name;
            _start = Stopwatch.GetTimestamp();
            _depth = Perf._depth++;
        }

        public double ElapsedMs => (Stopwatch.GetTimestamp() - _start) * MsPerTick;

        public void Dispose()
        {
            if (_name == null) return;
            double ms = ElapsedMs;
            Perf._depth = _depth;
            Record(_name, ms, (string?)null, topLevel: _depth == 0);
        }
    }

    public static Scope Measure(string name) => new(name);

    /// <summary>An open measurement whose details are only known at its end (<see cref="Close"/>).</summary>
    public readonly record struct Mark(long Start, int Depth);

    public static Mark Open() => new(Stopwatch.GetTimestamp(), _depth++);

    /// <summary>End <paramref name="m"/>; <paramref name="details"/> is only called for a slow one. Returns the ms.</summary>
    public static double Close(Mark m, string name, Func<string>? details = null)
    {
        double ms = (Stopwatch.GetTimestamp() - m.Start) * MsPerTick;
        _depth = m.Depth;
        string? d = ms > PerfStats.SlowMs && details != null ? SafeText(details) : null;
        Record(name, ms, d, topLevel: m.Depth == 0);
        return ms;
    }

    private static void Record(string name, double ms, string? details, bool topLevel)
    {
        if (topLevel && _inUpdate) Budget.Add(name, ms);
        if (Stats.Record(name, ms, NowMs, details)) Log($"[perf] slow: {name} {ms:0.0} ms" + (details != null ? $" ({details})" : ""));
    }

    private static string SafeText(Func<string> details)
    {
        try
        {
            var d = details();
            return d.Length > 300 ? d[..300] + "…" : d;
        }
        catch (Exception e)
        {
            return "details failed: " + e.GetType().Name;
        }
    }

    /// <summary>Whether a scope is open (nested work isn't added to the update's sum twice).</summary>
    public static bool Nested => _depth > 0;

    // ---- per update -------------------------------------------------------------------------------------------------

    public static void BeginUpdate()
    {
        _inUpdate = true;
        _depth = 0;
        Budget.Begin();
        _updateStart = Stopwatch.GetTimestamp();
        _gen0 = GC.CollectionCount(0);
        _gen2 = GC.CollectionCount(2);
        _gcPause = GC.GetTotalPauseDuration();
        _jit = System.Runtime.JitInfo.GetCompilationTime(currentThread: true);
    }

    /// <summary>End of one game update: record the mod's share and the whole update; log a slow one.</summary>
    public static void EndUpdate()
    {
        if (!_inUpdate) return;
        _inUpdate = false;
        double total = (Stopwatch.GetTimestamp() - _updateStart) * MsPerTick;
        int gc0 = GC.CollectionCount(0) - _gen0, gc2 = GC.CollectionCount(2) - _gen2;
        double pause = (GC.GetTotalPauseDuration() - _gcPause).TotalMilliseconds;
        double jit = (System.Runtime.JitInfo.GetCompilationTime(currentThread: true) - _jit).TotalMilliseconds;
        double now = NowMs;
        // What the runtime itself took inside this update: JIT compiles on the game thread (first use of a code path:
        // one-off) and GC pauses (all threads stop).
        if (jit > 0) Stats.Record("update.jit", jit, now, Budget.Worst, double.MaxValue);
        if (pause > 0) Stats.Record("update.gc_pause", pause, now, $"gen0 {gc0} gen2 {gc2}", double.MaxValue);
        Stats.Record("update.mod", Budget.ModMs, now, Budget.Worst, PerfStats.UpdateSlowMs);
        bool slowTotal = Stats.Record("update.total", total, now, Budget.Worst, PerfStats.UpdateSlowMs);
        if (Budget.ModMs > PerfStats.UpdateSlowMs || (slowTotal && total > 2 * PerfStats.UpdateSlowMs))
            Log($"[perf] slow update: {total:0.0} ms, mod {Budget.ModMs:0.0} ms (worst {Budget.Worst ?? "-"} {Budget.WorstMs:0.0} ms)"
                + (jit >= 1 ? $", JIT {jit:0.0} ms" : "") + (pause > 0 ? $", GC pause {pause:0.0} ms (gen0 {gc0} gen2 {gc2})" : ""));
    }

    // ---- names ------------------------------------------------------------------------------------------------------

    private static readonly Dictionary<(string, string), string> Names = new();

    /// <summary>prefix + name, cached (no per-tick string building).</summary>
    public static string Name(string prefix, string name)
    {
        if (!Names.TryGetValue((prefix, name), out var s)) Names[(prefix, name)] = s = prefix + name;
        return s;
    }

    // ---- bridge view ------------------------------------------------------------------------------------------------

    public static object View(bool reset, int top)
    {
        var rows = Stats.Rows(top);
        var view = new
        {
            SlowMs = PerfStats.SlowMs,
            UpdateSlowMs = PerfStats.UpdateSlowMs,
            Gc = new { Gen0 = GC.CollectionCount(0), Gen1 = GC.CollectionCount(1), Gen2 = GC.CollectionCount(2) },
            TileReads = GameTileGrid.Reads,
            Rows = rows,
        };
        if (reset) Stats.Reset();
        return view;
    }

    /// <summary>At most 20 perf lines a second (queued: <see cref="LlmPlayerMod.Log"/> writes from a background thread,
    /// so reporting a slow piece of work never stalls the scopes still open around it).</summary>
    private static void Log(string line)
    {
        long sec = (long)(NowMs / 1000);
        if (sec != _logSecond)
        {
            _logSecond = sec;
            _logsThisSecond = 0;
        }
        if (++_logsThisSecond > 20) return;
        LlmPlayerMod.Log(line);
    }
}
