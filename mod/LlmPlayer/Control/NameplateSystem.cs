using LlmPlayer.Bridge;
using LlmPlayer.Config;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Control;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace LlmPlayer.Control;

/// <summary>
/// The AI's name tag: while the AI drives, draws its label (e.g. "Claude Opus 5.5") above the local player's head,
/// with the subtitle or the current task below it. Purely visual (no game effect, nothing other players or NPCs see).
/// Set with the bridge command <c>set_nameplate {text, subtitle?}</c>; the last label is kept in
/// <c>&lt;Main.SavePath&gt;/LlmPlayerNameplate.json</c> so it survives reloads. Hidden while the user drives or when
/// <see cref="LlmConfig.ShowNameplate"/> is off. Layout and sanitizing live in Core (<see cref="Nameplate"/>).
/// </summary>
[CommandGroup]
public static class NameplateCommands
{
    public static void Register() =>
        // Cosmetic only, so it works whoever drives and from the main menu.
        CommandRouter.Register("set_nameplate", p =>
        {
            var label = Nameplate.FromParams(Params.StringOrNull(p, "text"), Params.StringOrNull(p, "subtitle"), out var error)
                        ?? throw new CommandError(ErrorCodes.BadParams, error);
            bool saved = NameplateSystem.Set(label);
            return new { label.Text, label.Subtitle, Saved = saved, Shown = LlmConfig.Current.ShowNameplate };
        }, isAction: false, requiresWorld: false);
}

public sealed class NameplateSystem : ModSystem
{
    private static NameplateLabel? _label;
    private static bool _loaded;

    private static string FilePath => Path.Combine(Main.SavePath, Nameplate.FileName);

    public override void Unload()
    {
        _label = null;
        _loaded = false;
    }

    /// <summary>Main thread (bridge commands run there). Returns false when the file couldn't be written.</summary>
    public static bool Set(NameplateLabel label)
    {
        _label = label;
        _loaded = true;
        try
        {
            File.WriteAllText(FilePath, Nameplate.Serialize(label));
            return true;
        }
        catch (Exception e)
        {
            LlmPlayerMod.Log($"set_nameplate: could not write {FilePath}: {e.Message}");
            return false;
        }
    }

    private static NameplateLabel? Current()
    {
        if (_loaded) return _label;
        _loaded = true;
        try
        {
            if (File.Exists(FilePath)) _label = Nameplate.Parse(File.ReadAllText(FilePath));
        }
        catch (Exception e)
        {
            LlmPlayerMod.Log($"nameplate: could not read {FilePath}: {e.Message}");
        }
        return _label;
    }

    public override void PostDrawInterface(SpriteBatch spriteBatch)
    {
        if (ControlState.Driver != Driver.Ai || Main.gameMenu || !LlmConfig.Current.ShowNameplate) return;
        using var perf = Observe.Perf.Measure("draw.nameplate");
        var p = Main.LocalPlayer;
        if (p is not { active: true } || p.dead) return;

        string? task;
        try
        {
            task = ControlState.TaskLabel?.Invoke();
        }
        catch
        {
            task = null;
        }

        var font = FontAssets.MouseText.Value;
        var lines = Nameplate.Layout(Current(), LlmConfig.Current.NameplateDefaultText, task, s => font.LineSpacing * s);

        // World → interface coordinates: the world is drawn with the game zoom, the interface with the UI scale.
        var head = new Vector2(p.Top.X, p.Top.Y + p.gfxOffY) - Main.screenPosition;
        var ui = Vector2.Transform(head, Main.GameViewMatrix.ZoomMatrix) / Main.UIScale;
        foreach (var line in lines)
        {
            var color = line.Scale >= Nameplate.TitleScale ? new Color(120, 220, 255) : new Color(220, 220, 220);
            Utils.DrawBorderString(spriteBatch, line.Text, new Vector2(ui.X, ui.Y + line.BottomY), color, line.Scale, 0.5f, 1f);
        }
    }
}
