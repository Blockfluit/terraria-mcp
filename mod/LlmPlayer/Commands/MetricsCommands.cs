using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Observe;

namespace LlmPlayer.Commands;

/// <summary>get_metrics: the bot's own play-efficiency numbers and flags (Core's PlayMetrics). Read-only, fair (only
/// its own behaviour), allowed in every instance.</summary>
[CommandGroup]
public static class MetricsCommands
{
    public static void Register()
    {
        CommandRouter.Register("get_metrics", p =>
        {
            string window = (Params.StringOrNull(p, "window") ?? "session").Trim().ToLowerInvariant();
            if (window is not ("10m" or "session")) throw new CommandError(ErrorCodes.BadParams, "window must be \"10m\" or \"session\"");
            return PlayMetricsHost.Report(window, Params.Bool(p, "reset", false));
        }, isAction: false, requiresWorld: false);
    }
}
