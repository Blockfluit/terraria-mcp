using System.Text.Json;
using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Control;
using LlmPlayer.Observe;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>Glue for <see cref="RespawnPlan"/> (set_reflexes on_respawn): ticked by <see cref="TaskHost"/> while the AI
/// drives; sends each step through the normal command table (same validation and gates as an MCP call) and reports
/// it as a recent event.</summary>
public static class RespawnRunner
{
    public static readonly RespawnPlan Plan = new();

    internal static void Tick(Player p)
    {
        if (Plan.Tick(p.dead, !TaskHost.Runner.IsIdle) is not { } step) return;
        try
        {
            using var doc = JsonDocument.Parse(step.ParamsJson);
            CommandRouter.Dispatch(step.Method, doc.RootElement.Clone());
            bool started = !TaskHost.Runner.IsIdle;
            Plan.Sent(started);
            RecentEvents.Add($"on_respawn: {step.Method} {(started ? "started" : "done")}");
        }
        catch (CommandError e)
        {
            Plan.Sent(false);
            RecentEvents.Add($"on_respawn: {step.Method} refused: {e.Message}");
        }
        catch (Exception e)
        {
            Plan.Sent(false);
            RecentEvents.Add($"on_respawn: {step.Method} failed: {e.Message}");
        }
    }
}
