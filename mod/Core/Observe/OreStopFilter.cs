namespace LlmPlayer.Core.Observe;

/// <summary>
/// explore_caves <c>stop_on</c> entries that name ores: <c>"ore:Cobalt,Mythril"</c> (ore names, case-insensitive, the
/// " Ore" suffix optional) or <c>"ore:hardmode"</c> (the six Hardmode ores and Chlorophyte). Plain <c>"ore"</c> keeps
/// stopping on every ore. Seen in play: stop_on ["ore"] stopped Hardmode ore hunting on every Copper/Iron/Tungsten vein.
/// Pure.
/// </summary>
public sealed class OreStopFilter
{
    public const string Prefix = "ore:";

    /// <summary>"hardmode" expands to these.</summary>
    public static readonly string[] Hardmode = { "Cobalt", "Palladium", "Mythril", "Orichalcum", "Adamantite", "Titanium", "Chlorophyte" };

    /// <summary>Ore names this filter knows (vanilla ores and gems), for the error message and to catch typos.</summary>
    public static readonly string[] Known =
    {
        "Copper", "Tin", "Iron", "Lead", "Silver", "Tungsten", "Gold", "Platinum", "Meteorite", "Demonite", "Crimtane",
        "Obsidian", "Hellstone", "Cobalt", "Palladium", "Mythril", "Orichalcum", "Adamantite", "Titanium", "Chlorophyte",
        "Luminite", "Sapphire", "Ruby", "Emerald", "Topaz", "Amethyst", "Diamond",
    };

    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The ore names (normalized, without " Ore"); empty = every ore.</summary>
    public IReadOnlyCollection<string> Names => _names;

    /// <summary>Every ore (plain "ore").</summary>
    public bool Any => _names.Count == 0;

    /// <summary>Parses one stop_on entry. False: not an "ore:" entry. Throws <see cref="ArgumentException"/> with the
    /// reason for an empty list or an unknown name.</summary>
    public static bool TryParse(string? entry, out OreStopFilter filter)
    {
        filter = new OreStopFilter();
        var s = (entry ?? "").Trim();
        if (!s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
        filter.Add(s.Substring(Prefix.Length));
        return true;
    }

    /// <summary>Adds the names of a comma-separated list (merging two "ore:" entries).</summary>
    public void Add(string list)
    {
        int before = _names.Count;
        foreach (var raw in list.Split(','))
        {
            var n = Normalize(raw);
            if (n.Length == 0) continue;
            if (n.Equals("hardmode", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var h in Hardmode) _names.Add(h);
                continue;
            }
            var known = Known.FirstOrDefault(k => k.Equals(n, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"unknown ore '{raw.Trim()}' (one of: hardmode, {string.Join(", ", Known)})");
            _names.Add(known);
        }
        if (_names.Count == before && before == 0)
            throw new ArgumentException("ore: needs ore names, e.g. \"ore:Cobalt,Palladium\" or \"ore:hardmode\"");
    }

    /// <summary>Does this ore (a tile name such as "Cobalt Ore", "Cobalt" or "Sapphire") pass?</summary>
    public bool Matches(string tileName) => Any || _names.Contains(Normalize(tileName));

    private static string Normalize(string s)
    {
        s = s.Trim();
        if (s.EndsWith(" Ore", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4).TrimEnd();
        return s;
    }

    public override string ToString() => Any ? "ore" : Prefix + string.Join(",", _names);
}
