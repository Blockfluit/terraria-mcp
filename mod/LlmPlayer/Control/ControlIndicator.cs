using System;
using LlmPlayer.Core.Control;
using LlmPlayer.Safety;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace LlmPlayer.Control;

/// <summary>
/// While the AI drives, draws a pulsing coloured frame around the screen and an "AI IS PLAYING" banner with the
/// current task and the key to take control back. Also returns
/// control to the user when the world is left (also resetting the once-per-session save backup).
/// </summary>
public sealed class ControlIndicator : ModSystem
{
    public override void OnWorldLoad() => SaveBackup.ResetSession();

    public override void OnWorldUnload()
    {
        ControlState.SetDriver(Driver.User, "left_world");
        SaveBackup.ResetSession();
    }

    private const int BorderPx = 8;

    public override void PostDrawInterface(SpriteBatch spriteBatch)
    {
        if (ControlState.Driver != Driver.Ai || Main.gameMenu) return;
        using var perf = Observe.Perf.Measure("draw.indicator");

        string label;
        try
        {
            label = ControlState.TaskLabel?.Invoke() ?? "idle";
        }
        catch
        {
            label = "?";
        }

        // Pulsing cyan frame around the whole screen: impossible to miss that the AI has the controls.
        float pulse = 0.55f + 0.45f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 4f);
        var frame = new Color(60, 200, 255) * pulse;
        int w = Main.screenWidth, h = Main.screenHeight;
        var px = TextureAssets.MagicPixel.Value;
        spriteBatch.Draw(px, new Rectangle(0, 0, w, BorderPx), frame);
        spriteBatch.Draw(px, new Rectangle(0, h - BorderPx, w, BorderPx), frame);
        spriteBatch.Draw(px, new Rectangle(0, 0, BorderPx, h), frame);
        spriteBatch.Draw(px, new Rectangle(w - BorderPx, 0, BorderPx, h), frame);

        // Banner: dark backing bar, big title, then what it's doing and how to take back control.
        var key = LlmPlayerMod.ToggleKeyName();
        spriteBatch.Draw(px, new Rectangle(w / 2 - 260, 92, 520, 78), Color.Black * 0.55f);
        Utils.DrawBorderStringBig(spriteBatch, "AI IS PLAYING", new Vector2(w / 2f, 96f), new Color(120, 220, 255), 0.6f, 0.5f, 0f);
        Utils.DrawBorderString(spriteBatch, $"{label}   ·   press {key} to take back control", new Vector2(w / 2f, 142f),
            Color.White, 0.9f, 0.5f, 0f);
        DrawPlanQueue(spriteBatch, px, w);
    }

    private const int QueueRows = 12;

    /// <summary>The running or paused run_plan as a vertical list under the banner: one row per step with its status
    /// (done / running / pending / skipped / failed), the current step highlighted.</summary>
    private static void DrawPlanQueue(SpriteBatch spriteBatch, Texture2D px, int w)
    {
        var plan = LlmPlayer.Tasks.PlanRunner.Active;
        if (plan == null || plan.Count == 0) return;
        var steps = plan.Outcomes;
        int cur = plan.Current;
        // Show a window around the current step when the plan is longer than the list.
        int first = Math.Clamp(cur - 2, 0, Math.Max(0, steps.Count - QueueRows));
        int last = Math.Min(steps.Count, first + QueueRows);
        const float rowH = 22f, scale = 0.8f;
        float x = w / 2f - 250f, y = 176f;
        int rows = last - first + 1;
        spriteBatch.Draw(px, new Rectangle((int)x - 10, (int)y - 4, 520, (int)(rows * rowH) + 8), Color.Black * 0.45f);
        string head = plan.Paused ? $"PLAN PAUSED: {plan.PausedBy}" : $"PLAN  step {cur + 1}/{steps.Count}";
        Utils.DrawBorderString(spriteBatch, Shorten(head, 64), new Vector2(x, y), plan.Paused ? Color.Orange : new Color(120, 220, 255), scale);
        y += rowH;
        for (int i = first; i < last; i++)
        {
            var o = steps[i];
            var (mark, color) = o.Status switch
            {
                "done" => ("+", Color.LightGreen),
                "running" => (">", Color.Yellow),
                "skipped" => ("~", Color.Gray),
                "failed" => ("x", Color.OrangeRed),
                _ => (i == cur ? ">" : "-", i == cur ? Color.Yellow : Color.White),
            };
            string text = $"{mark} {i + 1}. {o.Method} {Shorten(o.Source.ParamsJson, 48)}";
            Utils.DrawBorderString(spriteBatch, Shorten(text, 70), new Vector2(x, y), color, scale);
            y += rowH;
        }
    }

    private static string Shorten(string? s, int max)
    {
        if (string.IsNullOrEmpty(s) || s == "{}") return "";
        s = s.Replace("\"", "");
        return s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
