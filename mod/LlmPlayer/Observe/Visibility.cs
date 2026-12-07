using LlmPlayer.Core.Observe;
using Terraria;
using Terraria.GameContent.Drawing;

namespace LlmPlayer.Observe;

/// <summary>
/// Fair vision: the AI sees only what the player could see.
/// A tile is visible if it's revealed on the map, or it's on screen (+4 tiles) and lit,
/// or Spelunker shows it (on screen), or Dangersense shows it (on screen).
/// An entity is visible if it's on screen (+4 tiles) and lit at its center, or (NPCs only) Hunter is active or it touches
/// the player's body (<see cref="TouchSense"/>).
/// </summary>
public static class Visibility
{
    public const int ScreenMarginTiles = 4;
    public const float MinBrightness = 0.05f;

    /// <summary>The world area on screen (+<see cref="ScreenMarginTiles"/>): the window's pixels at the game zoom, centred
    /// on the camera (<see cref="ViewMath"/>: a 1363x1360 window shows ±37.6 tiles across, not ±42.6).</summary>
    public static ScreenRect Screen
    {
        get
        {
            var (w, h) = WorldViewPx;
            return ScreenRect.Centered(Main.screenPosition.X + Main.screenWidth / 2f, Main.screenPosition.Y + Main.screenHeight / 2f,
                w, h, ScreenMarginTiles);
        }
    }

    /// <summary>Test instances only (dev_setup <c>screen</c>): the window size fair vision assumes instead of this
    /// window's, so an engine test sees exactly what instance 0's window shows. Null = this window.</summary>
    public static (int W, int H, float ZoomTarget)? ScreenOverride { get; set; }

    /// <summary>The game zoom: what the last draw used, never less than vanilla's forced minimum for the window (a
    /// headless test instance never draws, so its view matrix is never updated).</summary>
    public static float Zoom
    {
        get
        {
            if (ScreenOverride is { } o) return ViewMath.Zoom(o.W, o.H, o.ZoomTarget);
            float drawn = Main.GameViewMatrix?.Zoom.X ?? 1f;
            float rule = ViewMath.Zoom(Main.screenWidth, Main.screenHeight, Main.GameZoomTarget);
            return MathF.Max(float.IsFinite(drawn) ? drawn : 1f, rule);
        }
    }

    /// <summary>The world view (pixels) the player sees: the window divided by the zoom.</summary>
    public static (float W, float H) WorldViewPx =>
        ScreenOverride is { } o ? ViewMath.WorldView(o.W, o.H, Zoom) : ViewMath.WorldView(Main.screenWidth, Main.screenHeight, Zoom);

    public static bool IsTileVisible(int x, int y) => IsTileVisible(x, y, Screen, Main.LocalPlayer);

    /// <summary>Overload for scans: compute <paramref name="screen"/> once.</summary>
    public static bool IsTileVisible(int x, int y, ScreenRect screen, Player player)
    {
        if (!WorldGen.InWorld(x, y)) return false;
        if (Main.Map != null && Main.Map.IsRevealed(x, y)) return true;
        if (Touching(player, x, y)) return true;
        if (!screen.Contains(x, y)) return false;
        if (Lighting.Brightness(x, y) > MinBrightness) return true;
        var tile = Main.tile[x, y];
        if (player.findTreasure && tile.HasTile && Main.tileSpelunker[tile.TileType]) return true;
        if (player.dangerSense && tile.HasTile && TileDrawing.IsTileDangerous(x, y, player)) return true;
        return false;
    }

    /// <summary>Within one tile of the player's hitbox: known by touch even in the dark (the tiles the player stands
    /// in, on and bumps into), the same rule as GameTileGrid. Seen in game: in an unlit pocket, place refused a torch
    /// at the player's own feet as "not visible".</summary>
    public static bool Touching(Player player, int x, int y)
    {
        var p = player.position;
        int left = (int)Math.Floor(p.X / 16f) - 1, right = (int)Math.Floor((p.X + player.width - 1) / 16f) + 1;
        int top = (int)Math.Floor(p.Y / 16f) - 1, bottom = (int)Math.Floor((p.Y + player.height - 1) / 16f) + 1;
        return x >= left && x <= right && y >= top && y <= bottom;
    }

    public static bool IsEntityVisible(Entity e) => IsEntityVisible(e, Screen, Main.LocalPlayer);

    /// <summary>
    /// The Wall of Flesh (its mouth NPC): its flesh fills the Underworld from <c>Main.wofDrawAreaTop</c> to
    /// <c>wofDrawAreaBottom</c> wherever it is, so the wall is in sight whenever its columns are on screen and that span
    /// overlaps the screen, even when the mouth itself is above or below the screen.
    /// </summary>
    public static bool IsWallOfFleshVisible(NPC mouth, ScreenRect screen)
    {
        if (!mouth.active) return false;
        int left = (int)(mouth.position.X / 16f), right = (int)((mouth.position.X + mouth.width) / 16f);
        int top = Main.wofDrawAreaTop / 16, bottom = Main.wofDrawAreaBottom / 16;
        if (bottom <= top) { top = (int)(mouth.position.Y / 16f); bottom = (int)((mouth.position.Y + mouth.height) / 16f); }
        return right >= screen.Left && left <= screen.Right && bottom >= screen.Top && top <= screen.Bottom;
    }

    public static bool IsEntityVisible(Entity e, ScreenRect screen, Player player)
    {
        if (!e.active) return false;
        int tx = (int)(e.Center.X / 16f), ty = (int)(e.Center.Y / 16f);
        if (!screen.Contains(tx, ty) || !WorldGen.InWorld(tx, ty)) return false;
        if (Lighting.Brightness(tx, ty) > MinBrightness) return true;
        if (e is NPC && TouchSense.Touches(player.position.X, player.position.Y, player.width, player.height,
                e.position.X, e.position.Y, e.width, e.height)) return true;
        return e is NPC && player.detectCreature;
    }
}
