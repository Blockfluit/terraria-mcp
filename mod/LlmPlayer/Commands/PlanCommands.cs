using System.Text.Json;
using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Control;
using LlmPlayer.Tasks;
using Terraria;

namespace LlmPlayer.Commands;

/// <summary>run_plan, edit_plan, cancel_plan, resume_plan (actions) and get_plan (observation): see <see cref="PlanRunner"/>.</summary>
[CommandGroup]
public static class PlanCommands
{
    public static void Register()
    {
        CommandRouter.Register("run_plan", p =>
        {
            if (PlanRunner.Dispatching) throw new CommandError(ErrorCodes.BadParams, "run_plan: plans can't be nested");
            if (!Params.Has(p, "steps")) throw new CommandError(ErrorCodes.BadParams, "missing required param 'steps'");
            // on_fail at the plan level: the default for every step without its own (e.g. a sell list: "skip").
            var onFail = StepFail.Stop;
            if (Params.StringOrNull(p, "on_fail") is { } of)
                onFail = CommandPlan.ParseOnFail(of) ?? throw new CommandError(ErrorCodes.BadParams, "on_fail must be \"stop\", \"skip\" or \"pause\"");
            var steps = CommandPlan.ParseSteps(p.GetProperty("steps"), "run_plan", out var why, defaultOnFail: onFail)
                ?? throw new CommandError(ErrorCodes.BadParams, why!);
            var stops = Conditions(p, "stop_on") ?? new List<StopCondition>();
            var pauses = Conditions(p, "pause_on") ?? new List<StopCondition>();
            string? name = Params.StringOrNull(p, "name");
            if (name is { Length: > 40 }) throw new CommandError(ErrorCodes.BadParams, "name: at most 40 characters");
            var plan = new CommandPlan(name, steps, stops, pauses: pauses);
            var ended = PlanRunner.Start(plan, Main.LocalPlayer);
            return new { Started = true, Task = CommandPlan.DefaultName, Steps = steps.Count, plan.Version, Report = ended };
        }, isAction: true);

        CommandRouter.Register("edit_plan", p =>
        {
            if (PlanRunner.Dispatching) throw new CommandError(ErrorCodes.BadParams, "edit_plan can't be a plan step");
            var edit = new PlanEdit(
                Params.Int(p, "if_version"),
                Params.Has(p, "replace_from") ? Params.Int(p, "replace_from") : null,
                Params.Has(p, "insert_at") ? Params.Int(p, "insert_at") : null,
                Steps(p, "steps"),
                Params.Has(p, "remove") ? Ints(p.GetProperty("remove"), "remove") : null,
                Steps(p, "append"),
                Conditions(p, "stop_on"),
                Conditions(p, "pause_on"));
            return PlanRunner.Edit(edit, Main.LocalPlayer);
        }, isAction: true);

        CommandRouter.Register("cancel_plan", p =>
        {
            string when = Params.StringOrNull(p, "when") ?? "now";
            if (when is not ("now" or "after_step")) throw new CommandError(ErrorCodes.BadParams, "when must be \"now\" or \"after_step\"");
            return new { Cancelled = true, Note = PlanRunner.CancelPlan(when == "after_step") };
        }, isAction: true);

        CommandRouter.Register("resume_plan", _ => PlanRunner.Resume(Main.LocalPlayer), isAction: true);

        CommandRouter.Register("get_plan", _ => PlanRunner.View() ?? new { Active = false, Plan = (object?)null, Note = "no plan has run" },
            isAction: false);
    }

    private static List<PlanStep>? Steps(JsonElement p, string name) =>
        !Params.Has(p, name) ? null
        : CommandPlan.ParseSteps(p.GetProperty(name), $"edit_plan {name}", out var why, allowEmpty: name == "steps")
          ?? throw new CommandError(ErrorCodes.BadParams, why!);

    private static List<StopCondition>? Conditions(JsonElement p, string name)
    {
        if (!Params.Has(p, name)) return null;
        var v = p.GetProperty(name);
        if (v.ValueKind != JsonValueKind.Array || v.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String))
            throw new CommandError(ErrorCodes.BadParams, $"{name} must be an array of strings, e.g. [\"hit\", \"life_below:0.5\"]");
        return CommandPlan.ParseStops(v.EnumerateArray().Select(e => e.GetString()!), name, out var why)
            ?? throw new CommandError(ErrorCodes.BadParams, why!);
    }

    private static List<int> Ints(JsonElement v, string name)
    {
        if (v.ValueKind != JsonValueKind.Array) throw new CommandError(ErrorCodes.BadParams, $"{name} must be an array of step numbers");
        var list = new List<int>();
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Number || !e.TryGetInt32(out int n))
                throw new CommandError(ErrorCodes.BadParams, $"{name} must be an array of step numbers");
            list.Add(n);
        }
        return list;
    }
}
