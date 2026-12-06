using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Build;
using LlmPlayer.Observe;
using LlmPlayer.Tasks;
using Terraria;

namespace LlmPlayer.Commands;

/// <summary>shelter {mode: "auto"|"box"|"hole"|"pillbox", item?, window?: "none"|"down"|"left"|"right"|"up"|"sides"}: block the player in where it stands (ShelterTask). Refuses at once
/// with the reason when it can't be done (no blocks, protected area, no floor, nothing to attach to, ...).</summary>
[CommandGroup]
public static class ShelterCommands
{
    public static void Register()
    {
        CommandRouter.Register("shelter", p =>
        {
            string modeName = Params.Has(p, "mode") ? Params.String(p, "mode") : "auto";
            var mode = modeName.ToLowerInvariant() switch
            {
                "auto" => ShelterMode.Auto,
                "box" => ShelterMode.Box,
                "hole" => ShelterMode.Hole,
                "pillbox" => ShelterMode.Pillbox,
                _ => throw new CommandError(ErrorCodes.BadParams, "mode must be auto, box, hole or pillbox"),
            };
            string? item = Params.Has(p, "item") ? Params.String(p, "item") : null;
            string windowName = Params.Has(p, "window") ? Params.String(p, "window") : "none";
            var window = windowName.ToLowerInvariant() switch
            {
                "none" => ShelterWindow.None,
                "down" => ShelterWindow.Down,
                "left" => ShelterWindow.Left,
                "right" => ShelterWindow.Right,
                "up" => ShelterWindow.Up,
                "sides" => ShelterWindow.Sides,
                _ => throw new CommandError(ErrorCodes.BadParams, "window must be none, down, left, right, up or sides"),
            };
            var pl = Main.LocalPlayer;
            var task = ShelterTask.Create(pl, new GameTileGrid(pl), mode, item, window);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Mode = task.ModeName, task.Fallback, task.Warning, task.Progress };
        }, isAction: true);
    }
}
