namespace LlmPlayer.Core.Observe;

/// <summary>Terraria's clock: day starts 4:30 AM and lasts 54000 ticks, night starts 7:30 PM and lasts 32400.
/// One tick = one in-game second.</summary>
public static class GameClock
{
    /// <returns>e.g. "day 6:30 AM" or "night 12:00 AM".</returns>
    public static string Format(bool dayTime, double time)
    {
        double hours = time / 3600.0 + (dayTime ? 4.5 : 19.5);
        int totalMinutes = (int)Math.Floor(hours * 60) % (24 * 60);
        int h24 = totalMinutes / 60, m = totalMinutes % 60;
        int h12 = h24 % 12 == 0 ? 12 : h24 % 12;
        return $"{(dayTime ? "day" : "night")} {h12}:{m:00} {(h24 < 12 ? "AM" : "PM")}";
    }
}

/// <summary>Depth layer from a tile row, matching vanilla Player zone heights.</summary>
public static class DepthLayer
{
    public static string Classify(int y, double worldSurface, double rockLayer, int underworldLayer)
    {
        if (y > underworldLayer) return "underworld";
        if (y > rockLayer) return "cavern";
        if (y > worldSurface) return "underground";
        if (y > worldSurface * 0.3499999940395355) return "surface";
        return "space";
    }
}

/// <summary>Inclusive tile rectangle covering the screen plus a margin.</summary>
public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public static ScreenRect FromPixels(float screenX, float screenY, int widthPx, int heightPx, int marginTiles)
    {
        int left = (int)Math.Floor(screenX / 16f), top = (int)Math.Floor(screenY / 16f);
        int right = (int)Math.Floor((screenX + widthPx - 1) / 16f), bottom = (int)Math.Floor((screenY + heightPx - 1) / 16f);
        return new ScreenRect(left - marginTiles, top - marginTiles, right + marginTiles, bottom + marginTiles);
    }

    public bool Contains(int x, int y) => x >= Left && x <= Right && y >= Top && y <= Bottom;

    /// <summary>The screen rect (plus margin) of a world view <paramref name="viewW"/> x <paramref name="viewH"/> pixels
    /// centred on (<paramref name="cx"/>, <paramref name="cy"/>) (pixels).</summary>
    public static ScreenRect Centered(float cx, float cy, float viewW, float viewH, int marginTiles) =>
        FromPixels(cx - viewW / 2f, cy - viewH / 2f, (int)MathF.Round(viewW), (int)MathF.Round(viewH), marginTiles);
}

/// <summary>
/// How much of the world the game window shows (1.4.4): the window's pixels divided by the game zoom, and the zoom is at
/// least the forced minimum that keeps the world view within <see cref="MaxViewW"/> x <see cref="MaxViewH"/> pixels
/// (unless the "remove forced minimum zoom" setting is on). Seen in instance 0: a 1363x1360 window is drawn at zoom
/// 1360/1200 = 1.133, so the world view is ~1203 px = ±37.6 tiles wide, not the ±42.6 of its 1363 pixels; the dev
/// instances ran at 1920x1080 (zoom 1, ±60 tiles), so every engine test saw the Wall of Flesh 44-60 tiles away while
/// the real player saw nothing of it there.
/// </summary>
/// <summary>
/// Fair vision by touch: an entity whose hitbox overlaps the player's hitbox grown by one tile (16 px) on every side is
/// felt even in the dark, the same rule as the tiles touching the body. Seen in instance 0: a Wraith came through the
/// rock of an unlit dug pocket and hit the waiting player 7 times; it was never "visible", so auto-defend never engaged.
/// </summary>
public static class TouchSense
{
    public const float MarginPx = 16f;

    public static bool Touches(float px, float py, float pw, float ph, float ex, float ey, float ew, float eh) =>
        ex < px + pw + MarginPx && ex + ew > px - MarginPx && ey < py + ph + MarginPx && ey + eh > py - MarginPx;
}

public static class ViewMath
{
    public const float MaxViewW = 1920f, MaxViewH = 1200f;

    /// <summary>The forced minimum zoom for a window of <paramref name="w"/> x <paramref name="h"/> pixels.</summary>
    public static float ForcedMinimumZoom(float w, float h) => MathF.Max(1f, MathF.Max(w / MaxViewW, h / MaxViewH));

    /// <summary>The game zoom: the forced minimum (unless removed) times the player's zoom setting (1..2).</summary>
    public static float Zoom(float w, float h, float zoomTarget, bool removeForced = false) =>
        (removeForced ? 1f : ForcedMinimumZoom(w, h)) * Math.Clamp(float.IsFinite(zoomTarget) ? zoomTarget : 1f, 1f, 2f);

    /// <summary>The world view in pixels for a window and zoom.</summary>
    public static (float W, float H) WorldView(float w, float h, float zoom) =>
        zoom > 0f && float.IsFinite(zoom) ? (w / zoom, h / zoom) : (w, h);
}

public static class Nearest
{
    /// <summary>Max entities returned by get_entities (keeps observations small).</summary>
    public const int EntityCap = 30;

    /// <summary>Stable sort by distance, then take at most <paramref name="max"/>.</summary>
    public static List<T> Take<T>(IEnumerable<T> items, Func<T, double> distance, int max) =>
        items.OrderBy(distance).Take(Math.Max(0, max)).ToList();
}

/// <param name="Aliases">Other names the candidate answers to in a name filter ('|'-separated), e.g. a block's tile
/// names when <paramref name="Name"/> is its item name ("Pink Brick" | "PinkDungeonBrick").</param>
/// <param name="Tile">Reported alongside the name when it differs (a block's tile name, as inspect shows it).</param>
public readonly record struct FindCandidate(string Name, int X, int Y, string? Aliases = null, string? Tile = null);

public sealed record FindResult(string Name, int X, int Y, double Distance,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Tile = null);

/// <summary>
/// Name filters the way players type them: case, spaces and punctuation don't matter ("pink brick" = "PinkBrick" =
/// "Pink Brick"), the query may be any part of a name ("Dungeon Brick" or "dungeon" matches the tile names
/// "BlueDungeonBrick", "GreenDungeonBrick", "PinkDungeonBrick") and a trailing plural 's' is ignored ("bricks").
/// Seen in game: find block "Pink Brick" returned nothing next to the Dungeon (its tile is named "PinkDungeonBrick").
/// </summary>
public static class NameMatch
{
    public static string Normalize(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char c in s)
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>Does <paramref name="query"/> match <paramref name="name"/> or one of the '|'-separated
    /// <paramref name="aliases"/>? An empty query matches everything.</summary>
    public static bool Matches(string? query, string name, string? aliases = null)
    {
        var q = Normalize(query ?? "");
        if (q.Length == 0) return true;
        string? singular = q.Length > 3 && q.EndsWith('s') ? q[..^1] : null;
        bool one(string n)
        {
            var x = Normalize(n);
            return x.Contains(q) || (singular != null && x.Contains(singular));
        }
        if (one(name)) return true;
        if (aliases != null)
            foreach (var a in aliases.Split('|'))
                if (a.Length > 0 && one(a)) return true;
        return false;
    }
}

public static class FindSelector
{
    public const int MaxResults = 10;

    /// <summary>
    /// Nearest candidates to (<paramref name="originX"/>, <paramref name="originY"/>), at most <paramref name="max"/>.
    /// A candidate is skipped if an already-picked one with the same name lies within
    /// <paramref name="clusterRadius"/> tiles (Chebyshev), so one ore vein counts once.
    /// <paramref name="name"/>, if given, filters by <see cref="NameMatch"/> (name or aliases; case, spaces and a plural
    /// 's' don't matter).
    /// </summary>
    public static List<FindResult> Select(IEnumerable<FindCandidate> candidates, int originX, int originY,
        int max = MaxResults, int clusterRadius = 0, string? name = null)
    {
        var picked = new List<FindResult>();
        var filtered = string.IsNullOrWhiteSpace(name)
            ? candidates
            : candidates.Where(c => NameMatch.Matches(name, c.Name, c.Aliases));
        foreach (var c in filtered.OrderBy(c => Dist(c.X - originX, c.Y - originY)))
        {
            if (picked.Count >= max) break;
            if (clusterRadius > 0 && picked.Any(p => p.Name == c.Name
                    && Math.Abs(p.X - c.X) <= clusterRadius && Math.Abs(p.Y - c.Y) <= clusterRadius))
                continue;
            picked.Add(new FindResult(c.Name, c.X, c.Y, Math.Round(Dist(c.X - originX, c.Y - originY), 1),
                c.Tile != null && c.Tile != c.Name ? c.Tile : null));
        }
        return picked;
    }

    private static double Dist(int dx, int dy) => Math.Sqrt((double)dx * dx + (double)dy * dy);
}

public readonly record struct ItemName(string Display, string Internal);

public static class ItemMatcher
{
    /// <summary>Index of the first slot whose display name equals <paramref name="query"/> (case-insensitive),
    /// else the first whose internal name does; -1 if none. Null entries are empty slots.</summary>
    public static int Find(IReadOnlyList<ItemName?> slots, string query)
    {
        var q = query.Trim();
        if (q.Length == 0) return -1;
        for (int i = 0; i < slots.Count; i++)
            if (slots[i] is { } s && string.Equals(s.Display, q, StringComparison.OrdinalIgnoreCase)) return i;
        for (int i = 0; i < slots.Count; i++)
            if (slots[i] is { } s && string.Equals(s.Internal, q, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}

/// <summary>Small ring buffer of human-readable events (damage, kills, pickups) for get_state.
/// Consecutive repeats collapse into "msg (xN)"; a keyed line (<see cref="Upsert"/>) replaces its older version.</summary>
public sealed class EventLog(int capacity = 20)
{
    private readonly LinkedList<(string Msg, int Count, bool Sticky, string? Key)> _items = new();

    /// <summary>Add a line. Sticky lines (deaths) are never pushed out by newer ones while a non-sticky line can go
    /// instead; they leave only by <see cref="Drain"/> / <see cref="Clear"/> (seen in game: a death line evicted by the
    /// auto-defend and damage lines that followed it before the next get_state).</summary>
    public void Add(string message, bool sticky = false)
    {
        if (_items.Last is { } last && last.Value.Msg == message && last.Value.Key == null)
        {
            last.Value = (message, last.Value.Count + 1, last.Value.Sticky || sticky, null);
            return;
        }
        Append((message, 1, sticky, null));
    }

    /// <summary>Add a line that stands for a running count (e.g. "trashed Dirt Block x143 in 60 s"): an earlier line
    /// with the same <paramref name="key"/> still in the log is removed, so a repeat that fires hundreds of times takes
    /// one line (seen in play: auto-trash of Dirt/Mud flooded recent events).</summary>
    public void Upsert(string key, string message)
    {
        for (var n = _items.First; n != null; n = n.Next)
            if (n.Value.Key == key) { _items.Remove(n); break; }
        Append((message, 1, false, key));
    }

    private void Append((string, int, bool, string?) item)
    {
        _items.AddLast(item);
        while (_items.Count > capacity)
        {
            var victim = _items.First;
            while (victim != null && victim.Value.Sticky) victim = victim.Next;
            _items.Remove(victim ?? _items.First!);
        }
    }

    public List<string> Recent() =>
        _items.Select(e => e.Count > 1 ? $"{e.Msg} (x{e.Count})" : e.Msg).ToList();

    public List<string> Drain()
    {
        var r = Recent();
        _items.Clear();
        return r;
    }

    public void Clear() => _items.Clear();
}

/// <summary>
/// Counts a repeating thing (an auto-trash of one item) per time window, so it is reported once per window with a
/// count instead of once per occurrence. A window opens at the first occurrence and lasts <c>windowTicks</c>; the next
/// occurrence after that opens a new one.
/// </summary>
public sealed class RepeatWindow(uint windowTicks)
{
    public readonly record struct Count(int Times, long Items, uint StartTick, bool First)
    {
        /// <summary>Whole seconds since the window opened (60 ticks per second).</summary>
        public int Seconds(uint now) => (int)((now - StartTick) / 60);
    }

    private readonly Dictionary<string, Count> _windows = new();

    public uint WindowTicks => windowTicks;

    /// <summary>One more occurrence of <paramref name="key"/> (<paramref name="items"/> things, e.g. a stack's size)
    /// at tick <paramref name="now"/>. First is true when it opened a new window (report it in full).</summary>
    public Count Note(string key, long items, uint now)
    {
        if (_windows.TryGetValue(key, out var c) && now - c.StartTick < windowTicks)
            c = c with { Times = c.Times + 1, Items = c.Items + items, First = false };
        else
            c = new Count(1, items, now, true);
        _windows[key] = c;
        return c;
    }

    public void Clear() => _windows.Clear();
}
