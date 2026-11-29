namespace LlmPlayer.Core.Combat;

/// <summary>
/// Plantera (Classic, 1.4.4; wiki + engine): she enrages (double damage, double defense, faster) whenever her target
/// is not in the Underground Jungle: the Jungle biome (enough jungle grass / hive / lihzahrd tiles on screen) and
/// between the surface layer's bottom and the Underworld. The player knows where it stands, so this is fair to check.
/// </summary>
public static class PlanteraRules
{
    /// <param name="zoneJungle">The player's Jungle biome flag (get_state biome "jungle").</param>
    /// <param name="feetTileY">The player's feet row (tiles, y down).</param>
    /// <param name="worldSurface">The surface layer's bottom row (Main.worldSurface).</param>
    /// <param name="underworldTop">The Underworld's top row (Main.UnderworldLayer).</param>
    public static bool Enraged(bool zoneJungle, float feetTileY, double worldSurface, int underworldTop) =>
        !zoneJungle || feetTileY < worldSurface || feetTileY > underworldTop;

    /// <summary>Progress text while she is enraged.</summary>
    public const string EnragedNote =
        ", PLANTERA ENRAGED: you are outside the Underground Jungle (double damage and defense): fight inside it";
}
