namespace LlmPlayer.Core.Observe;

/// <summary>Things worth finding in caves (find category "valuable", explore_caves stop_on).</summary>
public enum ValuableKind { LifeCrystal, LifeFruit, Pot, Chest, EnchantedSword, Altar, Orb, Ore, FallenStar, Larva, PlanteraBulb }

/// <summary>
/// Pure rules about natural loot tiles (vanilla 1.4.4 tile ids and frames, 18 px per sub-tile):
/// <list type="bullet">
/// <item><see cref="IsBreakableLoot"/>: world-generated multi-tile objects that are loot, not the user's builds, so
/// Protection doesn't protect them by type (they stay protected inside NPC houses and near spawn): pots, life
/// crystals, life fruit and the sword in stone of an Enchanted Sword shrine.</item>
/// <item>Never loot: Shadow Orbs / Crimson Hearts (breaking one has world effects: meteorite, goblin army, and the
/// third summons the Eater of Worlds / Brain of Cthulhu), the Bee Larva (summons Queen Bee; collect breaks it only with
/// allow_boss_summon), Plantera's Bulb (summons Plantera; likewise only with allow_boss_summon) and Demon / Crimson Altars (need a hammer and Hardmode;
/// they're a crafting station for boss summons). Chests, doors and stations stay protected too.</item>
/// </list>
/// </summary>
public static class Valuables
{
    // Vanilla TileID values.
    public const int Heart = 12, DemonAltar = 26, Pots = 28, ShadowOrbs = 31, LargePiles2 = 187, LifeFruit = 236;
    /// <summary>Bee Larva (3x3, in Bee Hives): breaking it summons Queen Bee at once.</summary>
    public const int Larva = 231;
    /// <summary>Plantera's Bulb (2x2, on Jungle Grass underground, Hardmode after all three mechanical bosses):
    /// breaking it summons Plantera when the player is within the 50-tile rhombus around it.</summary>
    public const int PlanteraBulb = 238;
    /// <summary>Lihzahrd Altar (3x2, Jungle Temple): a Lihzahrd Power Cell used on it summons Golem; never breaks.</summary>
    public const int LihzahrdAltar = 237;
    public const int Stalactite = 165, SmallPiles = 185, LargePiles = 186, DyePlants = 227;

    /// <summary>
    /// World-generated decoration (rock/bone piles, stalactites, dye plants like the Teal Mushroom): never the user's
    /// build, vanilla players break it freely, so Protection doesn't protect it by type (location rules still apply).
    /// The Enchanted Sword shrine's sword is loot, not decor. Seen in game: a rock pile and a Teal Mushroom blocked
    /// build_house's door spot as "protected furniture".
    /// </summary>
    public static bool IsNaturalDecor(int type, int frameX) =>
        type is Stalactite or SmallPiles or LargePiles or DyePlants || (type == LargePiles2 && !IsSwordInStone(type, frameX));

    /// <summary>LargePiles2 style (frameX / 54) of the sword in stone that drops the Enchanted Sword.</summary>
    public const int SwordStyle = 17;
    /// <summary>The style next to it: the same shrine sprite (decoy shrines use it; may drop nothing).</summary>
    public const int SwordDecoyStyle = 18;
    private const int LargePileFrameWidth = 54;

    public static bool IsSwordInStone(int type, int frameX) =>
        type == LargePiles2 && frameX / LargePileFrameWidth is SwordStyle or SwordDecoyStyle;

    /// <summary>Loot objects that are always 2x2 (18 px frames per sub-tile, styles side by side or stacked in 36 px
    /// steps), whatever the game's TileObjectData says or lacks: pots, life crystals, life fruit and Shadow Orbs /
    /// Crimson Hearts. Seen in game: with no 2x2 size known for orbs, each orb tile was its own object and
    /// <c>blast</c> counted one orb as two ("1 orbs were already broken: breaking 2 more summons the Eater of
    /// Worlds").</summary>
    public static bool IsFixed2x2(int type) => type is Pots or Heart or LifeFruit or ShadowOrbs or PlanteraBulb;

    /// <summary>Top-left tile of the w x h object containing (x, y), from the tile's frame (18 px per sub-tile; style
    /// offsets are whole multiples of the object's size, so the remainder is the sub-tile).</summary>
    public static (int X, int Y) FrameOrigin(int x, int y, int frameX, int frameY, int w, int h)
    {
        if (w <= 1 && h <= 1) return (x, y);
        int ox = frameX / 18 % Math.Max(1, w);
        int oy = frameY / 18 % Math.Max(1, h);
        return (x - ox, y - oy);
    }

    /// <summary>Natural loot the AI may break (by type; the location rules of Protection still apply).</summary>
    public static bool IsBreakableLoot(int type, int frameX) =>
        type is Heart or Pots or LifeFruit || IsSwordInStone(type, frameX);

    /// <summary>Type-only part of <see cref="IsBreakableLoot"/> (for callers without the frame).</summary>
    public static bool IsLootType(int type) => type is Heart or Pots or LifeFruit;

    /// <summary>Which valuable a tile is (containers come from the game: <paramref name="isContainer"/>), or null.
    /// Ores aren't classified here (find has its own ore category).</summary>
    public static ValuableKind? Classify(int type, int frameX, bool isContainer)
    {
        if (isContainer) return ValuableKind.Chest;
        return type switch
        {
            Heart => ValuableKind.LifeCrystal,
            LifeFruit => ValuableKind.LifeFruit,
            Pots => ValuableKind.Pot,
            ShadowOrbs => ValuableKind.Orb,
            Larva => ValuableKind.Larva,
            PlanteraBulb => ValuableKind.PlanteraBulb,
            DemonAltar or LihzahrdAltar => ValuableKind.Altar,
            LargePiles2 when IsSwordInStone(type, frameX) => ValuableKind.EnchantedSword,
            _ => null,
        };
    }

    /// <summary>Display name for tile valuables other than chests (whose name comes from the game).</summary>
    public static string Name(ValuableKind kind, int frameX, int type = DemonAltar) => kind switch
    {
        ValuableKind.Altar when type == LihzahrdAltar => "Lihzahrd Altar",
        ValuableKind.LifeCrystal => "Life Crystal",
        ValuableKind.LifeFruit => "Life Fruit",
        ValuableKind.Pot => "Pot",
        ValuableKind.Orb => frameX >= 36 ? "Crimson Heart" : "Shadow Orb",
        ValuableKind.Altar => frameX >= 54 ? "Crimson Altar" : "Demon Altar",
        ValuableKind.EnchantedSword => frameX / LargePileFrameWidth == SwordStyle
            ? "Enchanted Sword (in stone)"
            : "Sword in Stone (maybe a decoy)",
        ValuableKind.FallenStar => "Fallen Star",
        ValuableKind.Larva => "Larva (breaking it summons Queen Bee)",
        ValuableKind.PlanteraBulb => "Plantera's Bulb (breaking it summons Plantera)",
        ValuableKind.Chest => "Chest",
        ValuableKind.Ore => "Ore",
        _ => kind.ToString(),
    };

    /// <summary>Tiles whose breaking summons a boss at once (Bee Larva, Plantera's Bulb): protected by type everywhere,
    /// broken only by collect with allow_boss_summon.</summary>
    public static bool IsBossSummon(ValuableKind kind) => kind is ValuableKind.Larva or ValuableKind.PlanteraBulb;

    /// <summary>Type-only <see cref="IsBossSummon"/>.</summary>
    public static bool IsBossSummonType(int type) => type is Larva or PlanteraBulb;

    /// <summary>Kinds the AI can break and pick up (collect).</summary>
    public static bool IsCollectible(ValuableKind kind) =>
        kind is ValuableKind.LifeCrystal or ValuableKind.LifeFruit or ValuableKind.Pot or ValuableKind.EnchantedSword;

    private static readonly (ValuableKind Kind, string Key)[] Keys =
    {
        (ValuableKind.LifeCrystal, "life_crystal"), (ValuableKind.LifeFruit, "life_fruit"), (ValuableKind.Pot, "pot"),
        (ValuableKind.Chest, "chest"), (ValuableKind.EnchantedSword, "enchanted_sword"), (ValuableKind.Altar, "altar"),
        (ValuableKind.Orb, "orb"), (ValuableKind.Ore, "ore"), (ValuableKind.FallenStar, "fallen_star"),
        (ValuableKind.Larva, "larva"), (ValuableKind.PlanteraBulb, "plantera_bulb"),
    };

    /// <summary>All wire keys ("life_crystal", "pot", …), in enum order.</summary>
    public static IReadOnlyList<string> AllKeys { get; } = Keys.Select(k => k.Key).ToArray();

    public static string Key(ValuableKind kind) => Keys.First(k => k.Kind == kind).Key;

    public static bool TryParse(string? key, out ValuableKind kind)
    {
        var k = (key ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
        foreach (var (kd, name) in Keys)
            if (name == k) { kind = kd; return true; }
        kind = default;
        return false;
    }

    /// <summary>Default stop_on for explore_caves: the things worth walking over to.</summary>
    public static readonly ValuableKind[] DefaultStopOn =
        { ValuableKind.LifeCrystal, ValuableKind.Chest, ValuableKind.EnchantedSword, ValuableKind.LifeFruit };
}
