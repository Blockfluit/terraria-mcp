namespace LlmPlayer.Core.Inventory;

/// <summary>
/// drop_item's guard for the voodoo dolls (vanilla rules, terraria.wiki.gg): a Guide Voodoo Doll destroyed by lava
/// summons the Wall of Flesh only in the Underworld and only while the Guide is alive (and no Wall is alive already);
/// otherwise it just burns (elsewhere it still kills the Guide). Seen in real play: a doll thrown into Underworld lava
/// after a Goblin Army had killed the Guide: nothing came and the doll was gone. A Clothier Voodoo Doll does nothing in
/// lava (Skeletron comes from killing the Clothier at night while wearing it). <c>force: true</c> skips the guard. Pure.
/// </summary>
public static class VoodooDollGuard
{
    public const string GuideDoll = "Guide Voodoo Doll";
    public const string ClothierDoll = "Clothier Voodoo Doll";

    /// <summary>The refusal for throwing <paramref name="itemName"/> (null = fine; other items are never refused).</summary>
    public static string? Refusal(string itemName, bool guideAlive, bool clothierAlive, bool inUnderworld, bool wallAlive)
    {
        const string force = " (force: true throws it anyway)";
        if (itemName == GuideDoll)
        {
            if (wallAlive) return "the Wall of Flesh is already alive: a second doll would burn for nothing" + force;
            if (!guideAlive)
                return "the Guide is dead: the doll would burn without summoning the Wall of Flesh; wait for him to move back in " +
                       "(he returns by day when a free valid house exists; get_state guideAlive)" + force;
            if (!inUnderworld)
                return "you are not in the Underworld: the doll only summons the Wall of Flesh in Underworld lava (elsewhere it " +
                       "burns and only kills the Guide)" + force;
            return null;
        }
        if (itemName == ClothierDoll && !clothierAlive)
            return "the Clothier is dead, and a dropped Clothier Voodoo Doll summons nothing anyway (vanilla: no effect in " +
                   "lava; Skeletron comes from killing the Clothier at night while wearing it)" + force;
        return null;
    }

    /// <summary>A note for throws that are allowed but pointless (the Clothier's doll), else null.</summary>
    public static string? Warning(string itemName) => itemName == ClothierDoll
        ? "a dropped Clothier Voodoo Doll summons nothing (vanilla: no effect in lava); Skeletron comes from killing the Clothier at night while wearing it"
        : null;
}
