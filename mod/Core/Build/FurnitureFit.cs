namespace LlmPlayer.Core.Build;

/// <summary>What stands on a tile, as far as placing furniture there cares.</summary>
public enum FitKind
{
    /// <summary>Air (or only liquid that the object tolerates).</summary>
    Empty,
    /// <summary>Grass, flowers, vines, small rocks: placing replaces them.</summary>
    Cuttable,
    /// <summary>A full solid block: a floor to stand on, but in the way inside the footprint.</summary>
    Solid,
    /// <summary>A half block or slope: in the way, and no floor for furniture.</summary>
    Sloped,
    /// <summary>A platform, table or work bench: a floor for objects that accept a solid top (tables, bottles).</summary>
    SolidTop,
    /// <summary>Anything else (furniture, a sunflower, a pile, a tree): in the way, never a floor.</summary>
    Object,
    /// <summary>Lava, which furniture won't stand in.</summary>
    Lava,
}

public readonly record struct FitTile(FitKind Kind, string? Name = null);

/// <summary>A multi-tile object's shape (vanilla TileObjectData): size, the origin tile the cursor places it at,
/// whether it needs a floor under every column and whether platforms/tables count as one.</summary>
public readonly record struct Footprint(int Width, int Height, int OriginX, int OriginY, bool NeedsFloor = true, bool TopFloorOk = false);

/// <summary>
/// Why a piece of furniture can't go at (x,y), in words the LLM can act on. Vanilla's <c>TileObject.CanPlace</c> decides;
/// this only explains its "no" (seen in game: place {Work Bench} at the grass floor row itself, at a Sunflower, and
/// a Work Bench that wasn't there afterwards). (x,y) is the object's origin tile: the cursor tile vanilla places it
/// from (a Work Bench: its left tile; a 3x2 table: its bottom-middle tile). Pure.
/// </summary>
public static class FurnitureFit
{
    public static (int X0, int Y0) TopLeft(Footprint f, int x, int y) => (x - f.OriginX, y - f.OriginY);

    /// <summary>"left tile", "bottom-middle tile", "tile 2 from the left on the bottom row", ...</summary>
    public static string OriginName(Footprint f)
    {
        string row = f.Height == 1 ? "" : f.OriginY == f.Height - 1 ? "bottom " : f.OriginY == 0 ? "top " : $"row {f.OriginY + 1} ";
        string col = f.Width == 1 ? "tile" : f.OriginX == 0 ? "left tile" : f.OriginX == f.Width - 1 ? "right tile"
            : f.Width == 3 && f.OriginX == 1 ? "middle tile" : $"tile {f.OriginX + 1} from the left";
        return row + col;
    }

    /// <summary>"columns 10..11, row 5" (or "rows 4..5").</summary>
    public static string Covers(Footprint f, int x, int y)
    {
        var (x0, y0) = TopLeft(f, x, y);
        string cols = f.Width == 1 ? $"column {x0}" : $"columns {x0}..{x0 + f.Width - 1}";
        string rows = f.Height == 1 ? $"row {y0}" : $"rows {y0}..{y0 + f.Height - 1}";
        return $"{cols}, {rows}";
    }

    /// <summary>The bottom row of the object placed at (x,y).</summary>
    public static int BottomRow(Footprint f, int y) => y - f.OriginY + f.Height - 1;

    /// <summary>The y to aim at so the object stands on floor row <paramref name="floorRow"/>.</summary>
    public static int AimYForFloor(Footprint f, int floorRow) => floorRow - f.Height + f.OriginY;

    /// <summary>The floor row under column <paramref name="x"/> near <paramref name="y"/>: when (x,y) is inside the ground,
    /// the top of that ground (up to <paramref name="maxScan"/> rows up); when it's open, the first floor below.</summary>
    public static int? FloorRow(Func<int, int, FitTile> at, int x, int y, Footprint f, int maxScan = 6)
    {
        static bool IsFloor(FitTile t, Footprint f) => t.Kind == FitKind.Solid || f.TopFloorOk && t.Kind == FitKind.SolidTop;
        if (IsFloor(at(x, y), f))
        {
            for (int k = 1; k <= maxScan; k++)
                if (!IsFloor(at(x, y - k), f)) return y - k + 1;
            return null;
        }
        for (int k = 1; k <= maxScan; k++)
            if (IsFloor(at(x, y + k), f)) return y + k;
        return null;
    }

    /// <summary>
    /// The first problem with placing <paramref name="item"/> at (x,y), with a hint, or null when none of the checks here
    /// finds one (then vanilla refused for another reason: walls, liquid, the object's own rules).
    /// </summary>
    public static string? Diagnose(string item, Footprint f, int x, int y, Func<int, int, FitTile> at)
    {
        var (x0, y0) = TopLeft(f, x, y);
        string shape = $"a {item} is {f.Width}x{f.Height} and x,y is its {OriginName(f)}: at ({x},{y}) it covers {Covers(f, x, y)}";
        int bottom = BottomRow(f, y);

        string FloorHint()
        {
            var floor = FloorRow(at, x, y, f);
            if (floor is int fr && AimYForFloor(f, fr) == y) return ""; // the row is right: another column is the problem
            return floor is int r
                ? $" — put it on the row above a solid floor: the floor under column {x} is row {r}, so use y = {AimYForFloor(f, r)}"
                : " — put it on the row above a solid floor (y = floor row − 1 for a 1-tall object)";
        }

        // Aimed at the floor itself (or into the ground).
        var self = at(x, y);
        if (self.Kind is FitKind.Solid or FitKind.Sloped)
            return $"({x},{y}) is {self.Name ?? "a block"} (solid), not open space: {shape}{FloorHint()}";

        for (int cy = y0; cy < y0 + f.Height; cy++)
            for (int cx = x0; cx < x0 + f.Width; cx++)
            {
                var t = at(cx, cy);
                switch (t.Kind)
                {
                    case FitKind.Solid or FitKind.Sloped or FitKind.SolidTop or FitKind.Object:
                        return $"({cx},{cy}) holds {t.Name ?? "a block"}: {shape}; every tile of it must be empty (grass and flowers are fine)"
                            + (t.Kind == FitKind.Object ? $" — mine/move it or pick a spot beside it" : "");
                    case FitKind.Lava:
                        return $"({cx},{cy}) is lava: {shape}; furniture can't stand in lava";
                }
            }

        if (f.NeedsFloor)
            for (int cx = x0; cx < x0 + f.Width; cx++)
            {
                var t = at(cx, bottom + 1);
                switch (t.Kind)
                {
                    case FitKind.Solid:
                        continue;
                    case FitKind.SolidTop when f.TopFloorOk:
                        continue;
                    case FitKind.SolidTop:
                        return $"({cx},{bottom + 1}) under it is {t.Name ?? "a platform"}: a {item} needs a solid block under every column ({shape})";
                    case FitKind.Sloped:
                        return $"({cx},{bottom + 1}) under it is a half block or slope: a {item} needs a flat full block under every column ({shape}) — hammer it flat or pick a flat spot";
                    default:
                        return $"no floor under ({cx},{bottom}): ({cx},{bottom + 1}) is {t.Kind switch { FitKind.Empty => "air", FitKind.Cuttable => $"air (only {t.Name ?? "a plant"})", _ => t.Name ?? "not a block" }}; {shape}{FloorHint()}";
                }
            }
        return null;
    }
}
