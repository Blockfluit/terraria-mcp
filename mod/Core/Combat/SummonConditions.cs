namespace LlmPlayer.Core.Combat;

/// <summary>The world state vanilla's summon-item checks read (Player.ItemCheck_CheckCanUse, SummonItemCheck,
/// ItemCheck_UseBossSpawners, NPC.AnyDanger in 1.4.4).</summary>
/// <param name="Danger">Name of the first active boss / Lunar Pillar / other danger NPC (NPC.AnyDanger), else null.</param>
/// <param name="SameBossAlive">The boss this item summons is already alive (SummonItemCheck).</param>
public readonly record struct SummonFacts(
    bool Day, bool HardMode, bool DownedGolem,
    bool Corrupt, bool Crimson, bool Jungle, bool Snow, bool Hallow,
    bool Eclipse, bool BloodMoon, bool PumpkinMoon, bool FrostMoon, bool OldOnesArmy, bool Invasion,
    bool MoonLordCountdown, bool NearCultists, string? Danger, bool SameBossAlive);

/// <summary>Why vanilla refused (or ignored) a boss/event summon item right now, for use_item's failure reason.</summary>
public static class SummonConditions
{
    // Vanilla item IDs (1.4.4).
    public const int SuspiciousLookingEye = 43, WormFood = 70, SlimeCrown = 560, MechanicalEye = 544, MechanicalWorm = 556,
        MechanicalSkull = 557, Abeemination = 1133, BloodySpine = 1331, GelatinCrystal = 4988, DeerThing = 5120,
        CelestialSigil = 3601, PumpkinMoonMedallion = 1844, NaughtyPresent = 1958, SolarTablet = 2767, BloodyTear = 4271;

    /// <summary>The boss each spawner item refuses to summon twice (SummonItemCheck).</summary>
    public static string? BossOf(int item) => item switch
    {
        SuspiciousLookingEye => "the Eye of Cthulhu", WormFood => "the Eater of Worlds", SlimeCrown => "King Slime",
        MechanicalEye => "the Twins", MechanicalWorm => "the Destroyer", MechanicalSkull => "Skeletron Prime",
        Abeemination => "Queen Bee", BloodySpine => "the Brain of Cthulhu", GelatinCrystal => "Queen Slime",
        DeerThing => "Deerclops", _ => null,
    };

    /// <summary>The first vanilla condition that blocks <paramref name="item"/>, or null (not a summon item, or all met).</summary>
    public static string? WhyRefused(int item, in SummonFacts f)
    {
        if (f.SameBossAlive && BossOf(item) is { } boss) return $"{boss} is already alive";
        string? events = f.PumpkinMoon ? "a Pumpkin Moon is running" : f.FrostMoon ? "a Frost Moon is running"
            : f.OldOnesArmy ? "the Old One's Army is running" : null;
        return item switch
        {
            SuspiciousLookingEye or MechanicalEye or MechanicalWorm or MechanicalSkull when f.Day => "works only at night",
            WormFood when !f.Corrupt => "works only in the Corruption (get_state biome must say corruption)",
            BloodySpine when !f.Crimson => "works only in the Crimson (get_state biome must say crimson)",
            Abeemination when !f.Jungle => "works only in the Jungle (get_state biome must say jungle: enough jungle grass / mud around you)",
            GelatinCrystal when !f.Hallow => "works only in the Hallow (get_state biome must say hallow)",
            DeerThing when !f.Snow => "works only in the Snow biome",
            PumpkinMoonMedallion or NaughtyPresent when f.Day => "works only at night",
            PumpkinMoonMedallion or NaughtyPresent when events != null => $"{events}",
            SolarTablet when !f.HardMode => "works only in Hardmode",
            SolarTablet when !f.Day => "works only in the daytime",
            SolarTablet when f.Eclipse => "a Solar Eclipse is already running",
            BloodyTear when f.Day => "works only at night",
            BloodyTear when f.BloodMoon => "a Blood Moon is already running",
            CelestialSigil => SigilBlock(f, events),
            _ => null,
        };
    }

    private static string? SigilBlock(in SummonFacts f, string? events) =>
        !f.HardMode ? "works only in Hardmode"
        : !f.DownedGolem ? "works only after Golem was defeated"
        : f.MoonLordCountdown ? "the Moon Lord is already coming (countdown running)"
        : f.Danger != null ? $"refused while {f.Danger} is alive (no boss, Lunar Pillar or invasion may be active: finish the Lunar Events first)"
        : f.Invasion ? "refused while an invasion is running"
        : events != null ? $"refused while {events}"
        : f.NearCultists ? "refused near the Lunatic Cultist's cultists at the Dungeon (move away from them)"
        : null;
}
