namespace LlmPlayer.Core.Observe;

/// <summary>observe's include list: which parts one reply carries (the same shapes as the separate read tools).</summary>
public static class ObserveParts
{
    public const string State = "state", Entities = "entities", Drops = "drops", Inventory = "inventory", Plan = "plan",
        Task = "task", MetricsFlags = "metrics_flags", RecentEvents = "recent_events";

    public static readonly IReadOnlyList<string> All = new[] { State, Entities, Drops, Inventory, Plan, Task, MetricsFlags, RecentEvents };
    public static readonly IReadOnlyList<string> Default = new[] { State, Entities, Plan, RecentEvents };

    /// <summary>The parts asked for (null or empty = <see cref="Default"/>), deduplicated; null with the error for an unknown one.</summary>
    public static HashSet<string>? Parse(IEnumerable<string>? include, out string? error)
    {
        error = null;
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in include ?? Array.Empty<string>())
        {
            var s = (raw ?? "").Trim().ToLowerInvariant();
            if (!All.Contains(s)) { error = $"include: '{raw}' is unknown (known: {string.Join(", ", All)})"; return null; }
            set.Add(s);
        }
        if (set.Count == 0) set.UnionWith(Default);
        return set;
    }
}

/// <summary>One inventory slot as observe compares it (inventory and ammo slots by p.inventory index; armor and
/// accessories as "armor:N").</summary>
public readonly record struct SlotKey(string Where, int Slot);

/// <summary>A changed slot since the last observe: now (null name = emptied) and before.</summary>
public sealed record SlotChange(string Where, int Slot, string? Name, int Stack, string? WasName, int WasStack);

/// <summary>
/// observe's inventory "as changes since the last observe": the last snapshot with a version number. A since_version
/// equal to the current version gets the changed slots only; any other (or none) gets the full inventory and a new
/// version. Each observe that includes the inventory takes a new snapshot.
/// </summary>
public sealed class InventoryDelta
{
    private Dictionary<SlotKey, (string Name, int Stack)> _last = new();
    private long _coins;
    public int Version { get; private set; }

    /// <summary>Take a snapshot. Returns the changes against the previous one when <paramref name="sinceVersion"/> is
    /// the previous snapshot's version, else null (send the full inventory).</summary>
    public (List<SlotChange>? Changes, long CoinDelta) Update(IReadOnlyDictionary<SlotKey, (string Name, int Stack)> now, long coinsCopper,
        int? sinceVersion)
    {
        List<SlotChange>? changes = null;
        long coinDelta = 0;
        if (sinceVersion is { } v && v == Version && Version > 0)
        {
            changes = new List<SlotChange>();
            foreach (var (k, cur) in now)
                if (!_last.TryGetValue(k, out var was) || was != cur)
                    changes.Add(new SlotChange(k.Where, k.Slot, cur.Name, cur.Stack, was.Name, was.Stack));
            foreach (var (k, was) in _last)
                if (!now.ContainsKey(k)) changes.Add(new SlotChange(k.Where, k.Slot, null, 0, was.Name, was.Stack));
            changes.Sort((a, b) => a.Where != b.Where ? string.CompareOrdinal(a.Where, b.Where) : a.Slot.CompareTo(b.Slot));
            coinDelta = coinsCopper - _coins;
        }
        _last = new Dictionary<SlotKey, (string, int)>(now);
        _coins = coinsCopper;
        Version++;
        return (changes, coinDelta);
    }
}
