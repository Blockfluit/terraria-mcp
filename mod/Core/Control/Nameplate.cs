using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LlmPlayer.Core.Control;

/// <summary>The label drawn above the player's head while the AI drives (purely visual, no game effect).</summary>
public sealed record NameplateLabel(string Text, string? Subtitle = null);

/// <summary>One line of the nameplate: its text, scale, and the y of its bottom edge relative to the head top.</summary>
public readonly record struct NameplateLine(string Text, float Scale, float BottomY);

/// <summary>
/// Pure nameplate logic: sanitizing the text the LLM sends (set_nameplate), what the two lines say, where they go, and
/// the small json the mod keeps the last label in (<c>LlmPlayerNameplate.json</c> in the save folder).
/// </summary>
public static class Nameplate
{
    public const string FileName = "LlmPlayerNameplate.json";
    public const int MaxTextLength = 40;
    /// <summary>A task label longer than this is cut with "…" for the second line.</summary>
    public const int MaxTaskLength = 28;

    public const float TitleScale = 0.9f;
    public const float SubtitleScale = 0.7f;
    /// <summary>Pixels between the head and the lowest line, and between the lines.</summary>
    public const float HeadGap = 6f, LineGap = 0f;

    /// <summary>
    /// Trim, turn control characters (newlines, tabs, …) into spaces, collapse whitespace runs, cut to
    /// <paramref name="max"/> characters (never splitting a surrogate pair). Null/blank → null.
    /// Terraria's chat tags (e.g. "[i:1]", "[c/ff0000:x]") are left as plain text: DrawBorderString doesn't parse them.
    /// </summary>
    public static string? Sanitize(string? s, int max = MaxTextLength)
    {
        if (s == null) return null;
        var sb = new StringBuilder(Math.Min(s.Length, 256));
        bool space = false;
        foreach (var c in s)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                space = sb.Length > 0;
                continue;
            }
            if (space) sb.Append(' ');
            space = false;
            sb.Append(c);
        }
        if (sb.Length == 0) return null;
        if (sb.Length > max)
        {
            int cut = max;
            if (char.IsHighSurrogate(sb[cut - 1])) cut--;
            sb.Length = cut;
            while (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
        }
        return sb.ToString();
    }

    /// <summary>"move_to (12, 34)" stays; a long label is cut to <see cref="MaxTaskLength"/> with "…". Null/blank → null.</summary>
    public static string? ShortTask(string? task)
    {
        var t = Sanitize(task, int.MaxValue);
        if (t == null) return null;
        return t.Length <= MaxTaskLength ? t : t[..(MaxTaskLength - 1)].TrimEnd() + "…";
    }

    /// <summary>
    /// The lines to draw, bottom line last: the title (the label set with set_nameplate, else
    /// <paramref name="defaultText"/>), then the subtitle if one was set, else the current task when there is one.
    /// <paramref name="lineHeight"/> gives a line's height in pixels at a scale (the font's line spacing × scale).
    /// BottomY is relative to the top of the head: negative = above it.
    /// </summary>
    public static IReadOnlyList<NameplateLine> Layout(NameplateLabel? label, string defaultText, string? task,
        Func<float, float> lineHeight)
    {
        var title = Sanitize(label?.Text) ?? Sanitize(defaultText) ?? "AI";
        var sub = Sanitize(label?.Subtitle) ?? ShortTask(task);
        float y = -HeadGap;
        var lines = new List<NameplateLine>(2);
        if (sub != null)
        {
            lines.Add(new NameplateLine(sub, SubtitleScale, y));
            y -= lineHeight(SubtitleScale) + LineGap;
        }
        lines.Insert(0, new NameplateLine(title, TitleScale, y));
        return lines;
    }

    /// <summary>The set_nameplate params: text required (1..40 after sanitizing), subtitle optional ("" clears it).</summary>
    public static NameplateLabel? FromParams(string? text, string? subtitle, out string error)
    {
        error = "";
        var t = Sanitize(text);
        if (t == null)
        {
            error = "text is empty";
            return null;
        }
        return new NameplateLabel(t, Sanitize(subtitle));
    }

    public static string Serialize(NameplateLabel l)
    {
        var obj = new JsonObject { ["text"] = l.Text };
        if (l.Subtitle != null) obj["subtitle"] = l.Subtitle;
        return obj.ToJsonString();
    }

    /// <summary>Null when the file isn't a valid label (the mod then falls back to the default text).</summary>
    public static NameplateLabel? Parse(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject obj) return null;
            string? Str(string key) =>
                obj.TryGetPropertyValue(key, out var n) && n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            var text = Sanitize(Str("text"));
            return text == null ? null : new NameplateLabel(text, Sanitize(Str("subtitle")));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
