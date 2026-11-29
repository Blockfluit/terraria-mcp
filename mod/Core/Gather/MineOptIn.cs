namespace LlmPlayer.Core.Gather;

/// <summary>
/// The LLM's explicit opt-ins that let <c>mine</c> break a tile Protection guards (one tile at a time, never by
/// accident):
/// <list type="bullet">
/// <item><c>allow_bed</c>: a Bed, wherever it is (the bed is the spawn point, so the spawn area protection around it
/// is waived too): to drop a spawn point enemies camp.</item>
/// <item><c>allow_station</c>: a crafting station that isn't a container or a door, outside NPC houses and the spawn
/// area: to take it along, e.g. the Hellforge of an Underworld ruin, which the Adamantite / Titanium Forge recipe
/// consumes (stations at home stay protected).</item>
/// </list>
/// </summary>
public static class MineOptIn
{
    /// <summary>May this protected tile be mined anyway?</summary>
    /// <param name="inProtectedArea">In an NPC house or the spawn area (location rules, not the tile's type).</param>
    public static bool Exempt(bool isBed, bool isStation, bool isContainer, bool isDoor, bool inProtectedArea,
        bool allowBed, bool allowStation) =>
        (allowBed && isBed) || (allowStation && isStation && !isContainer && !isDoor && !inProtectedArea);
}
