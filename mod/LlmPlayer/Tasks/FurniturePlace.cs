using LlmPlayer.Core.Build;
using LlmPlayer.Core.Grid;
using LlmPlayer.Observe;
using Terraria;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ObjectData;

namespace LlmPlayer.Tasks;

/// <summary>
/// Multi-tile furniture placement checks for place (rules and wording in Core's <see cref="FurnitureFit"/>). Vanilla's
/// own <c>TileObject.CanPlace</c> (what <c>Player.PlaceThing</c> asks, with the cursor tile as the object's origin) is the
/// verdict; this explains a "no" and finds visible spots nearby where the object does fit. Main thread only.
/// </summary>
public static class FurniturePlace
{
    /// <summary>The object's shape, or null for 1x1 tiles (blocks, torches, platforms) and walls.</summary>
    public static Footprint? Of(Item item)
    {
        if (item.createTile < 0 || !Main.tileFrameImportant[item.createTile]) return null;
        var data = TileObjectData.GetTileData(item.createTile, item.placeStyle);
        if (data == null || data.Width <= 1 && data.Height <= 1) return null;
        var anchor = data.AnchorBottom;
        bool needsFloor = anchor.tileCount > 0 && anchor.type != AnchorType.None;
        bool topOk = (anchor.type & (AnchorType.SolidWithTop | AnchorType.Table | AnchorType.Platform)) != 0;
        return new Footprint(data.Width, data.Height, data.Origin.X, data.Origin.Y, needsFloor, topOk);
    }

    /// <summary>Would vanilla place <paramref name="item"/> with the cursor on (x,y) right now?</summary>
    public static bool CanPlace(Player p, Item item, int x, int y) =>
        WorldGen.InWorld(x, y, 5) && TileObject.CanPlace(x, y, item.createTile, item.placeStyle, p.direction, out _, onlyCheck: true);

    public static FitTile At(int x, int y)
    {
        if (!WorldGen.InWorld(x, y)) return new FitTile(FitKind.Object, "the world's edge");
        var t = Main.tile[x, y];
        if (!t.HasTile)
            return t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava ? new FitTile(FitKind.Lava, "lava") : new FitTile(FitKind.Empty);
        int type = t.TileType;
        string name = TileClass.Name(type);
        if (Main.tileCut[type] || TileID.Sets.BreakableWhenPlacing[type]) return new FitTile(FitKind.Cuttable, name);
        if (Main.tileSolidTop[type] || TileID.Sets.Platforms[type]) return new FitTile(FitKind.SolidTop, name);
        if (Main.tileSolid[type])
            return t.IsHalfBlock || (byte)t.Slope != 0 ? new FitTile(FitKind.Sloped, name) : new FitTile(FitKind.Solid, name);
        return new FitTile(FitKind.Object, $"a {name}");
    }

    /// <summary>
    /// Null when vanilla would place it there (or it's no multi-tile object); otherwise why not, the hint, and the
    /// nearest visible spots where it fits ("it fits at (10,5), (13,5)").
    /// </summary>
    public static string? Refusal(Player p, Item item, TilePoint t)
    {
        if (Of(item) is not { } f || CanPlace(p, item, t.X, t.Y)) return null;
        string why = FurnitureFit.Diagnose(item.Name, f, t.X, t.Y, At)
            ?? $"the game won't place a {item.Name} at {t} (it is {f.Width}x{f.Height}, x,y = its {FurnitureFit.OriginName(f)}, covering {FurnitureFit.Covers(f, t.X, t.Y)}; " +
               "it may need a wall behind it, no liquid, or a different floor)";
        var spots = Spots(p, item, t, 3);
        return why + (spots.Count > 0 ? $"; it fits at {string.Join(", ", spots)} (nearest visible spots)" : "; no visible spot within 8 tiles fits");
    }

    /// <summary>Visible origins within 8 columns / 4 rows of <paramref name="near"/> where vanilla would place the item,
    /// nearest first.</summary>
    public static List<TilePoint> Spots(Player p, Item item, TilePoint near, int max)
    {
        var f = Of(item);
        var found = new List<(TilePoint P, int D)>();
        var screen = Visibility.Screen;
        for (int dy = -4; dy <= 4; dy++)
            for (int dx = -8; dx <= 8; dx++)
            {
                int x = near.X + dx, y = near.Y + dy;
                if (!WorldGen.InWorld(x, y, 5) || !CanPlace(p, item, x, y)) continue;
                if (!FootprintVisible(f, x, y, screen, p)) continue;
                found.Add((new TilePoint(x, y), dx * dx + dy * dy * 4));
            }
        return found.OrderBy(s => s.D).Take(max).Select(s => s.P).ToList();
    }

    private static bool FootprintVisible(Footprint? f, int x, int y, LlmPlayer.Core.Observe.ScreenRect screen, Player p)
    {
        if (f is not { } fp) return Visibility.IsTileVisible(x, y, screen, p);
        var (x0, y0) = FurnitureFit.TopLeft(fp, x, y);
        for (int cy = y0; cy <= y0 + fp.Height; cy++) // + the floor row
            for (int cx = x0; cx < x0 + fp.Width; cx++)
                if (!Visibility.IsTileVisible(cx, cy, screen, p)) return false;
        return true;
    }
}
