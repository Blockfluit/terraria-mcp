using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Interact;

/// <summary>
/// A housed town NPC's room as protection sees it: the tiles vanilla's room check filled (the air inside), plus every
/// tile touching one of them (8 directions: the walls, floor, ceiling, door and corners). Before, protection used the
/// fill's bounding rectangle grown by 1; an L-shaped or long walled room then covered tiles far outside the house
/// (trees, pots in a cave next to it) and refused them as "NPC house".
/// </summary>
public sealed class HouseRoom
{
    private readonly HashSet<(int, int)> _fill;

    /// <summary>Who lives there ("the Arms Dealer") and their home tile (vanilla homeTileX/Y).</summary>
    public string Owner { get; }
    public int HomeX { get; }
    public int HomeY { get; }

    /// <summary>Bounds of the protected tiles (inclusive).</summary>
    public int Left { get; }
    public int Top { get; }
    public int Right { get; }
    public int Bottom { get; }

    public HouseRoom(string owner, int homeX, int homeY, IEnumerable<(int X, int Y)> fill)
    {
        Owner = owner;
        HomeX = homeX;
        HomeY = homeY;
        _fill = new HashSet<(int, int)>(fill);
        if (_fill.Count == 0) { Left = Top = 0; Right = Bottom = -1; return; }
        Left = _fill.Min(t => t.Item1) - 1;
        Right = _fill.Max(t => t.Item1) + 1;
        Top = _fill.Min(t => t.Item2) - 1;
        Bottom = _fill.Max(t => t.Item2) + 1;
    }

    public int Tiles => _fill.Count;

    /// <summary>The room's air tiles (vanilla's room fill).</summary>
    public IEnumerable<(int X, int Y)> Fill => _fill;

    /// <summary>Feet tiles inside the room where the body can stand (<paramref name="standable"/>): the arrival set of
    /// a walk into the house, so the walk counts any spot inside as arrived instead of one exact tile.</summary>
    public HashSet<TilePoint> Stands(Func<TilePoint, bool> standable)
    {
        var set = new HashSet<TilePoint>();
        foreach (var (x, y) in _fill)
        {
            var t = new TilePoint(x, y);
            if (standable(t)) set.Add(t);
        }
        return set;
    }

    /// <summary>Is (x,y) inside the room or one of its bounding tiles?</summary>
    public bool Contains(int x, int y)
    {
        if (x < Left || x > Right || y < Top || y > Bottom) return false;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (_fill.Contains((x + dx, y + dy))) return true;
        return false;
    }

    /// <summary>Is the tile at (x,y) loose inside the room rather than part of its frame: it touches the room's air and
    /// each 4-neighbour is room air or a block (<paramref name="blocks"/>), so mining it leaves the room closed (e.g. a
    /// row of Planter Boxes on the floor, a shelf platform; seen in play: such boxes were refused as "NPC house").</summary>
    public bool IsLoose(int x, int y, Func<int, int, bool> blocks)
    {
        if (_fill.Contains((x, y))) return false;
        bool touches = false;
        foreach (var (dx, dy) in new[] { (0, -1), (0, 1), (-1, 0), (1, 0) })
        {
            if (_fill.Contains((x + dx, y + dy))) touches = true;
            else if (!blocks(x + dx, y + dy)) return false;
        }
        return touches;
    }

    /// <summary>"the Arms Dealer's house (home tile (4436,556), columns 4430..4442, rows 550..557)".</summary>
    public string Describe() =>
        $"{Owner}'s house (home tile ({HomeX},{HomeY}), columns {Left}..{Right}, rows {Top}..{Bottom})";
}
