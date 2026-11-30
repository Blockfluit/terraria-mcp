using System.Text.Json;

namespace LlmPlayer.Core.Bridge;

/// <summary>What a bridge client said it is (the <c>hello</c> request): unknown (legacy, never said), control or read.</summary>
public enum ClientRole { Unknown, Control, Read }

/// <summary>What the bridge does with one request from one client.</summary>
public enum ClientVerdict { Allow, Promote, Refuse }

/// <summary>
/// Several clients, one controller. The bridge keeps ONE controlling client: the first to connect, then the latest
/// that sent an action. Any number of others (up to a cap) may call read methods meanwhile without disturbing it, e.g.
/// a call.mjs probe while the MCP server plays. A client that said <c>hello {role: "read"}</c> is refused every
/// other method (read_only_client) instead of kicking the controller. A client that never said hello (the MCP server,
/// an old script) or said role "control" takes over on its first action: the previous controller is closed, as when
/// the only client reconnects. Events go to the controller only. Pure policy; JsonLineServer applies it.
/// </summary>
public static class ClientPolicy
{
    public const string HelloMethod = "hello";
    public const string RefusedCode = "read_only_client";
    public const int MaxClients = 8;

    /// <summary>Methods any client may call: they read game state and change nothing the controller relies on.</summary>
    public static readonly IReadOnlySet<string> ReadMethods = new HashSet<string>(StringComparer.Ordinal)
    {
        "ping", "get_control", "get_state", "get_map", "get_entities", "find", "inspect", "get_inventory", "get_task",
        "get_metrics", "get_perf", "list_recipes", "get_boss_info", "get_plan", "observe", "dev_status", "dev_dump",
    };

    public static bool IsRead(string method) => ReadMethods.Contains(method) || method.StartsWith("check_", StringComparison.Ordinal);

    public static ClientVerdict Decide(bool isController, ClientRole role, string method)
    {
        if (isController || IsRead(method)) return ClientVerdict.Allow;
        return role == ClientRole.Read ? ClientVerdict.Refuse : ClientVerdict.Promote;
    }

    public static string RefusalMessage(string method) =>
        $"{method}: this connection said hello role \"read\" and may only call read methods "
        + $"({string.Join(", ", ReadMethods.OrderBy(m => m))}, check_*); actions go through the controlling client";

    /// <summary>hello params {role: "read" | "control"}; null with an error message otherwise.</summary>
    public static ClientRole? ParseHello(JsonElement p, out string? error)
    {
        error = null;
        string? role = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("role", out var r) && r.ValueKind == JsonValueKind.String
            ? r.GetString() : null;
        switch (role)
        {
            case "read": return ClientRole.Read;
            case "control": return ClientRole.Control;
            default:
                error = "hello needs role \"read\" (read methods only, never takes control of the bridge) or \"control\"";
                return null;
        }
    }
}
