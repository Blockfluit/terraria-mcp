namespace LlmPlayer.Core.Tasks;

/// <summary>The progress a task shows while a reflex pauses it, so the LLM sees why it isn't moving instead of a
/// stale (or null) progress: "paused: auto-defend vs Eater of Souls (12 s) | walking: 30 tiles remaining".</summary>
public static class PauseNote
{
    /// <param name="reflex">"auto-defend", "surfacing for air", …</param>
    /// <param name="who">The hostile it is about (null = none named).</param>
    /// <param name="ticks">Game ticks the pause has lasted (60 per second).</param>
    /// <param name="progress">The task's own progress (kept after the note).</param>
    public static string Format(string reflex, string? who, int ticks, string? progress)
    {
        string note = $"paused: {reflex}" + (who != null ? $" vs {who}" : "") + $" ({Math.Max(0, ticks) / 60} s)";
        return string.IsNullOrEmpty(progress) ? note : $"{note} | {progress}";
    }
}
