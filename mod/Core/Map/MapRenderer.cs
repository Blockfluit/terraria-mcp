using System.Text;
using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Map;

/// <summary>
/// Compact ASCII map for the LLM. Output:
/// <code>
/// origin: x=&lt;left&gt; y=&lt;top&gt;
/// &lt;2r+1 rows of 2r+1 glyphs (or the rectangle's rows), top row first&gt;
/// legend:
/// &lt;glyph&gt; &lt;name&gt;   (one line per glyph present, in order of first appearance)
/// </code>
/// Precedence per cell: player '@' &gt; marker &gt; TileInfo.Glyph &gt; kind default.
/// Markers are labelled in the legend by <c>markerNames</c> (default "marker").
/// </summary>
public static class MapRenderer
{
    public const int MaxRadius = 40;
    /// <summary>Largest rectangle <see cref="RenderRect"/> draws (e.g. a whole planned arena).</summary>
    public const int MaxWidth = 160, MaxHeight = 100;

    public static string Render(ITileGrid grid, TilePoint center, int radius, TilePoint player,
        IReadOnlyDictionary<TilePoint, char>? markers = null,
        IReadOnlyDictionary<char, string>? markerNames = null)
    {
        int r = Math.Clamp(radius, 0, MaxRadius);
        return RenderRect(grid, center.X - r, center.Y - r, 2 * r + 1, 2 * r + 1, player, markers, markerNames);
    }

    /// <summary>The rectangle (left, top) .. (left + width - 1, top + height - 1), sizes clamped to 1..<see cref="MaxWidth"/>
    /// × 1..<see cref="MaxHeight"/>. The player is drawn only if inside it.</summary>
    public static string RenderRect(ITileGrid grid, int left, int top, int width, int height, TilePoint player,
        IReadOnlyDictionary<TilePoint, char>? markers = null,
        IReadOnlyDictionary<char, string>? markerNames = null)
    {
        int w = Math.Clamp(width, 1, MaxWidth), h = Math.Clamp(height, 1, MaxHeight);

        // glyph -> names (insertion-ordered)
        var legend = new List<(char Glyph, List<string> Names)>();
        void Note(char glyph, string name)
        {
            int i = legend.FindIndex(e => e.Glyph == glyph);
            if (i < 0) legend.Add((glyph, new List<string> { name }));
            else if (!legend[i].Names.Contains(name)) legend[i].Names.Add(name);
        }

        var sb = new StringBuilder(h * (w + 1) + 128);
        sb.Append("origin: x=").Append(left).Append(" y=").Append(top).Append('\n');
        for (int y = top; y < top + h; y++)
        {
            for (int x = left; x < left + w; x++)
            {
                var p = new TilePoint(x, y);
                char c;
                if (p == player) { c = '@'; Note(c, "player"); }
                else if (markers != null && markers.TryGetValue(p, out var m)) { c = m; Note(c, markerNames != null && markerNames.TryGetValue(m, out var mn) ? mn : "marker"); }
                else
                {
                    var t = grid.Get(p);
                    c = t.Glyph != '\0' ? t.Glyph : DefaultGlyph(t.Kind);
                    Note(c, t.Glyph != '\0' && t.Name != null ? t.Name : KindName(t.Kind));
                }
                sb.Append(c);
            }
            sb.Append('\n');
        }
        sb.Append("legend:\n");
        foreach (var (glyph, names) in legend)
            sb.Append(glyph).Append(' ').Append(string.Join('/', names)).Append('\n');
        return sb.ToString();
    }

    private static char DefaultGlyph(TileKind kind) => kind switch
    {
        TileKind.Air => '.',
        TileKind.Solid => '#',
        TileKind.Platform => '=',
        TileKind.Water => '~',
        TileKind.Lava => 'L',
        TileKind.Honey => 'h',
        TileKind.Hazard => '^',
        _ => '?',
    };

    private static string KindName(TileKind kind) => kind switch
    {
        TileKind.Air => "air",
        TileKind.Solid => "solid",
        TileKind.Platform => "platform",
        TileKind.Water => "water",
        TileKind.Lava => "lava",
        TileKind.Honey => "honey",
        TileKind.Hazard => "hazard",
        _ => "unknown",
    };
}

/// <summary>Which rectangle get_map draws: a square of <c>radius</c> around (x, y) (default: the player), or the
/// rectangle x1,y1..x2,y2 (inclusive, either corner order) up to <see cref="MapRenderer.MaxWidth"/> ×
/// <see cref="MapRenderer.MaxHeight"/>. Fair vision is the grid's business: unseen tiles stay '?'.</summary>
public readonly record struct MapWindow(int Left, int Top, int Width, int Height)
{
    public const int DefaultRadius = 20;

    /// <returns>The window, or null with <paramref name="error"/> set for a bad combination or size.</returns>
    public static MapWindow? Resolve(TilePoint player, int? radius, int? x, int? y, int? x1, int? y1, int? x2, int? y2,
        out string? error)
    {
        error = null;
        int corners = (x1.HasValue ? 1 : 0) + (y1.HasValue ? 1 : 0) + (x2.HasValue ? 1 : 0) + (y2.HasValue ? 1 : 0);
        if (corners > 0)
        {
            if (corners < 4) { error = "a rectangle needs all of x1, y1, x2, y2"; return null; }
            if (x.HasValue || y.HasValue || radius.HasValue) { error = "give either x1,y1,x2,y2 or x,y/radius, not both"; return null; }
            int l = Math.Min(x1!.Value, x2!.Value), t = Math.Min(y1!.Value, y2!.Value);
            long w = Math.Abs((long)x2.Value - x1.Value) + 1, h = Math.Abs((long)y2.Value - y1.Value) + 1;
            if (w > MapRenderer.MaxWidth || h > MapRenderer.MaxHeight)
            {
                error = $"rectangle is {w}x{h} tiles; at most {MapRenderer.MaxWidth}x{MapRenderer.MaxHeight}";
                return null;
            }
            return new MapWindow(l, t, (int)w, (int)h);
        }
        if (x.HasValue != y.HasValue) { error = "give both x and y for the centre"; return null; }
        int r = Math.Clamp(radius ?? DefaultRadius, 0, MapRenderer.MaxRadius);
        int cx = x ?? player.X, cy = y ?? player.Y;
        return new MapWindow(cx - r, cy - r, 2 * r + 1, 2 * r + 1);
    }
}
