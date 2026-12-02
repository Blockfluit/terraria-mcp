namespace LlmPlayer.Core.Grid;

/// <summary>In-memory grid. Used by tests (via Parse) and for snapshots.</summary>
public sealed class ArrayTileGrid : ITileGrid
{
    private readonly int _originX, _originY;
    private readonly TileInfo[,] _tiles; // [x, y] relative to origin

    public ArrayTileGrid(int originX, int originY, TileInfo[,] tiles)
    {
        _originX = originX;
        _originY = originY;
        _tiles = tiles;
    }

    public int Width => _tiles.GetLength(0);
    public int Height => _tiles.GetLength(1);

    public TileInfo Get(int x, int y)
    {
        int lx = x - _originX, ly = y - _originY;
        if (lx < 0 || ly < 0 || lx >= Width || ly >= Height) return TileInfo.Unbreakable;
        return _tiles[lx, ly];
    }

    public void Set(int x, int y, TileInfo t) => _tiles[x - _originX, y - _originY] = t;

    public static readonly TileInfo ClosedDoor = new(TileKind.Solid, int.MaxValue, Protected: true, Glyph: 'D', Name: "Door", Door: true);

    public static readonly TileInfo Cactus = new(TileKind.Hazard, int.MaxValue, Name: "Cactus", Cactus: true);

    /// <summary>Hellstone for a player without fire-block immunity: solid, burns on touch (<see cref="TileInfo.Hot"/>),
    /// needs pick power 65 and leaves lava when mined.</summary>
    public static readonly TileInfo HotRock = new(TileKind.Solid, 65, Name: "Hellstone", LavaSource: true, Hot: true);

    private const string MarkerLetters = "SGABCD";

    /// <summary>
    /// Parse ASCII rows (origin 0,0, row 0 = top). Glyphs: '#' solid, 'X' unbreakable,
    /// 'P' protected solid, '=' platform, '.' air, '~' water, 'L' lava, '^' hazard (spikes), 't' thorns (a hazard a pickaxe breaks), 'Y' cactus (a hazard an axe can cut),
    /// 's' a falling block (sand, silt, slush: <see cref="TileInfo.Falling"/>), '%' hellstone for a player without fire immunity (<see cref="HotRock"/>: burns on touch),
    /// '!' a rope tile (air the player can climb), ',' air holding some water (<see cref="TileInfo.ThinLiquid"/>: a thin
    /// film, or a passable tile such as a rubble pile or a pot under water), '+' a platform holding water, '?' unknown, '|' closed door (protected solid that can be opened); any of "SGABCD" is air recorded as a marker.
    /// Shaped solid blocks: '/' floor slope high at the right (SlopeDownRight, the surface rises left to right),
    /// '\' floor slope high at the left (SlopeDownLeft), '_' half block, 'r' / 'q' ceiling slopes UpLeft / UpRight.
    /// The same shapes in unbreakable rock (like 'X', e.g. Ebonstone slopes for a weak pickaxe; written by dev_dump):
    /// ')' for '/', '(' for '\', '-' for '_', 'R' for 'r', 'Q' for 'q'.
    /// </summary>
    public static (ArrayTileGrid Grid, Dictionary<char, TilePoint> Markers) Parse(params string[] rows)
    {
        int h = rows.Length, w = rows.Length == 0 ? 0 : rows.Max(r => r.Length);
        var tiles = new TileInfo[w, h];
        var markers = new Dictionary<char, TilePoint>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                char c = x < rows[y].Length ? rows[y][x] : '.';
                if (MarkerLetters.Contains(c))
                {
                    markers[c] = new TilePoint(x, y);
                    tiles[x, y] = TileInfo.Air;
                    continue;
                }
                tiles[x, y] = c switch
                {
                    '#' => new TileInfo(TileKind.Solid),
                    'X' => TileInfo.Unbreakable,
                    'P' => new TileInfo(TileKind.Solid, Protected: true),
                    '=' => new TileInfo(TileKind.Platform),
                    '.' => TileInfo.Air,
                    '!' => new TileInfo(TileKind.Air, Occupied: true, Rope: true),
                    '*' => new TileInfo(TileKind.Air, Web: true),
                    ',' => new TileInfo(TileKind.Air, ThinLiquid: true), // water under half full, or in a passable tile (a head in it drowns)
                    '+' => new TileInfo(TileKind.Platform, ThinLiquid: true), // a platform holding water (a head in it drowns)
                    '~' => new TileInfo(TileKind.Water),
                    'L' => new TileInfo(TileKind.Lava),
                    'h' => new TileInfo(TileKind.Honey),
                    '^' => new TileInfo(TileKind.Hazard),
                    'Y' => Cactus,
                    't' => new TileInfo(TileKind.Hazard, Thorns: true),
                    '%' => HotRock,
                    's' => new TileInfo(TileKind.Solid, Falling: true), // sand / silt / slush: falls, suffocates
                    '?' => new TileInfo(TileKind.Unknown),
                    '|' => ClosedDoor,
                    '/' => new TileInfo(TileKind.Solid, Slope: TileSlope.DownRight),
                    '\\' => new TileInfo(TileKind.Solid, Slope: TileSlope.DownLeft),
                    '_' => new TileInfo(TileKind.Solid, HalfBlock: true),
                    'r' => new TileInfo(TileKind.Solid, Slope: TileSlope.UpLeft),
                    'q' => new TileInfo(TileKind.Solid, Slope: TileSlope.UpRight),
                    ')' => new TileInfo(TileKind.Solid, int.MaxValue, Slope: TileSlope.DownRight),
                    '(' => new TileInfo(TileKind.Solid, int.MaxValue, Slope: TileSlope.DownLeft),
                    '-' => new TileInfo(TileKind.Solid, int.MaxValue, HalfBlock: true),
                    'R' => new TileInfo(TileKind.Solid, int.MaxValue, Slope: TileSlope.UpLeft),
                    'Q' => new TileInfo(TileKind.Solid, int.MaxValue, Slope: TileSlope.UpRight),
                    _ => throw new ArgumentException($"Unknown glyph '{c}' at ({x},{y})"),
                };
            }
        return (new ArrayTileGrid(0, 0, tiles), markers);
    }

    /// <summary>
    /// The <see cref="Parse"/> glyph for a tile (dev_dump's fixture capture), so a dump parses back to the same
    /// kind/shape/breakability. A solid block needing more than <paramref name="maxPickPower"/> pick power counts as
    /// unbreakable: 'X', or its hard shape glyph for a slope / half block. Hardness is checked before the shape (a hard
    /// Ebonstone slope used to come out as a plain diggable slope).
    /// </summary>
    public static char GlyphOf(TileInfo t, int maxPickPower = 35)
    {
        if (t.Kind == TileKind.Solid)
        {
            if (t.IsClosedDoor) return '|';
            if (t.Hot) return '%';
            bool hard = t.PickPowerRequired > maxPickPower;
            if (t.HalfBlock) return hard ? '-' : '_';
            switch (t.Slope)
            {
                case TileSlope.DownRight: return hard ? ')' : '/';
                case TileSlope.DownLeft: return hard ? '(' : '\\';
                case TileSlope.UpLeft: return hard ? 'R' : 'r';
                case TileSlope.UpRight: return hard ? 'Q' : 'q';
            }
            if (hard) return 'X';
            return t.Protected ? 'P' : '#';
        }
        return t.Kind switch
        {
            TileKind.Platform when t.ThinLiquid => '+',
            TileKind.Platform => '=',
            TileKind.Water => '~',
            TileKind.Honey => 'h',
            TileKind.Lava => 'L',
            TileKind.Hazard => t.Cactus ? 'Y' : t.Thorns ? 't' : '^',
            TileKind.Unknown => '?',
            // A rope (vanilla Rope / Vine / Silk / Web Rope). It used to come out as '.': the capture of old roped shafts
            // in instance 0 (Fixtures/RealTerrain/rope_shaft_real.txt) had no ropes at all.
            _ when t.Rope => '!',
            _ when t.Web => '*',
            _ when t.ThinLiquid => ',',
            _ => '.',
        };
    }
}
