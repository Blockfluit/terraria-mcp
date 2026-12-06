using System.Text.Json;

namespace LlmPlayer.Core.Bridge;

/// <summary>The top-level params each command accepts. A key not listed is refused with bad_params (a misspelled or
/// invented key, e.g. explore_caves {bounds} or dig_shaft {depth}, would otherwise be ignored and the task would run
/// without it). The MCP tools' keys are generated from their schemas (CommandParams.Tools.g.cs).</summary>
public static partial class CommandParams
{
    /// <summary>Keys the mod reads that no MCP tool schema lists: MCP-internal calls, debug switches, mod-only commands.</summary>
    private static readonly Dictionary<string, string[]> Extra = new(StringComparer.Ordinal)
    {
        ["get_task"] = new[] { "wake", "since" }, // MCP wait_for_task polls with these
        ["dig_column"] = new[] { "debug" },
        ["ping"] = Array.Empty<string>(),
        ["get_perf"] = new[] { "reset", "top" },
        ["dev_status"] = Array.Empty<string>(),
        ["dev_save_and_exit"] = new[] { "reload" },
        ["dev_dump"] = new[] { "x1", "y1", "x2", "y2" },
        ["dev_plan"] = new[] { "x", "y", "tolerance" },
        ["dev_timescale"] = new[] { "factor" },
        ["dev_render"] = new[] { "mode" },
        ["dev_controls"] = new[] { "segments" },
        ["dev_npcs"] = Array.Empty<string>(),
        ["dev_setup"] = new[]
        {
            "god", "no_spawns", "sync_jobs", "hardmode", "invasion", "invasion_size", "downed_plantera", "downed_golem",
            "lunar_event", "cultist_ritual", "time", "wear", "x", "y", "keep_task", "forget_map", "reveal_map", "screen",
            "unreveal_map", "clear_hostiles", "despawn", "clear_items", "hang", "clear_inventory", "hook", "life_max", "life",
            "mana_max", "mana", "clear_buffs", "falling_stars", "drop_items", "place_tiles", "buffs", "downed",
            "pillar_shields", "boss", "items", "spawn", "angler_quest",
        },
    };

    /// <summary>The accepted keys of <paramref name="method"/>, or null when it has no list (then nothing is checked).</summary>
    public static string[]? Accepted(string method)
    {
        bool a = FromTools.TryGetValue(method, out var tools), b = Extra.TryGetValue(method, out var extra);
        return a && b ? tools!.Concat(extra!).ToArray() : a ? tools : b ? extra : null;
    }

    /// <summary>Throws bad_params naming the unknown keys and the accepted ones; <paramref name="what"/> prefixes the
    /// message (e.g. "run_plan: step 2 move_to").</summary>
    public static void Check(string method, JsonElement p, string? what = null)
    {
        if (Accepted(method) is not { } known || p.ValueKind != JsonValueKind.Object) return;
        var bad = p.EnumerateObject().Select(o => o.Name).Where(n => !known.Contains(n)).ToArray();
        if (bad.Length > 0)
            throw new CommandError("bad_params",
                $"{what ?? method}: unknown param(s) {string.Join(", ", bad)}; {method} accepts: "
                + (known.Length > 0 ? string.Join(", ", known) : "no params"));
    }
}
