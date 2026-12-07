namespace LlmPlayer.Core.Combat;

/// <summary>
/// Never kill a Prismatic Lacewing by accident: a player kill summons the Empress of Light (1.4.4: she never spawns any
/// other way). Seen in instance 0 (2026-12-07): the one-Sigil Moon Lord fight at 11:30 PM over Hallow ground, the Empress
/// joined and did ~570 of the 1015 damage that killed the bot. The Lacewing is a critter, so no targeting picks it, but
/// player shots hit critters (vanilla <c>CanNPCBeHitByPlayerOrPlayerProjectile</c>): a bullet aimed at a Pixie or a
/// Moon Lord eye that passes the 10x10 px Lacewing (5 life) kills it. So fire is held while a visible Lacewing is near
/// the line of fire: from the shooter through the aim point and on past it (a missed shot flies on).
/// </summary>
public static class LacewingGuard
{
    /// <summary>Half-width (tiles) of the corridor around the line of fire: the Lacewing flutters ~1-2 tiles between
    /// ticks, Chlorophyte bullets curve, and Vortex Beater rockets explode (~3 tiles).</summary>
    public const float HalfWidth = 3f;

    /// <summary>How far (tiles) past the aim point the line still counts: a shot that misses flies on.</summary>
    public const float Beyond = 25f;

    /// <summary>Within this distance (tiles) of the shooter fire is always held (a melee swing, a rocket blast).</summary>
    public const float Close = 3f;

    /// <summary>Is the point (cx, cy) within <see cref="HalfWidth"/> of the shot from (x0, y0) toward (ax, ay), counted
    /// from the shooter out to <see cref="Beyond"/> tiles past the aim point? All in tiles.</summary>
    public static bool InLine(float x0, float y0, float ax, float ay, float cx, float cy,
        float halfWidth = HalfWidth, float beyond = Beyond)
    {
        float dx = ax - x0, dy = ay - y0, ex = cx - x0, ey = cy - y0;
        if (ex * ex + ey * ey <= Close * Close) return true;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1e-3f) return false;
        float ux = dx / len, uy = dy / len;
        float along = ex * ux + ey * uy;
        if (along < 0f || along > len + beyond) return false;
        float side = MathF.Abs(ex * uy - ey * ux);
        return side <= halfWidth;
    }

    /// <summary>Hold fire when any of <paramref name="lacewings"/> (tile centres) is in the line of fire.</summary>
    public static bool Hold(float x0, float y0, float ax, float ay, IEnumerable<(float X, float Y)> lacewings)
    {
        foreach (var (x, y) in lacewings)
            if (InLine(x0, y0, ax, ay, x, y)) return true;
        return false;
    }

    /// <summary>The warning shown while a Lacewing is in view.</summary>
    public static string Warning(int x, int y) =>
        $"Prismatic Lacewing in view at ({x},{y}): killing it summons the Empress of Light; shots that would pass near it are held";
}
