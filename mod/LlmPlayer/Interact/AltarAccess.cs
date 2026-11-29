using LlmPlayer.Core.Combat;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;

namespace LlmPlayer.Interact;

/// <summary>
/// The Lihzahrd Altar's right-click (vanilla Player.TileInteractionsUse, altar branch, as the wiki describes it): in
/// Hardmode, after Plantera, with no Golem alive, one Lihzahrd Power Cell from the inventory is used up and Golem is
/// summoned (<c>NPC.SpawnOnPlayer</c>: it appears over the altar). Only within vanilla's tile interaction range.
/// Main thread only.
/// </summary>
public static class AltarAccess
{
    public static bool IsLihzahrdAltar(int x, int y) =>
        WorldGen.InWorld(x, y) && Main.tile[x, y] is { HasTile: true } t && t.TileType == TileID.LihzahrdAltar;

    public static bool InReach(Player p, int x, int y) => p.IsInTileInteractionRange(x, y, TileReachCheckSettings.Simple);

    public static int PowerCells(Player p)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (p.inventory[i].type == ItemID.LihzahrdPowerCell) n += p.inventory[i].stack;
        return n;
    }

    public static string? Refusal(Player p) =>
        GolemSummon.Refusal(Main.hardMode, NPC.downedPlantBoss, NPC.AnyNPCs(NPCID.Golem), PowerCells(p));

    /// <summary>Use one cell and summon Golem; null on success, else why not.</summary>
    public static string? TrySummon(Player p, int x, int y)
    {
        if (!IsLihzahrdAltar(x, y)) return $"no Lihzahrd Altar at ({x},{y})";
        if (!InReach(p, x, y)) return $"the altar at ({x},{y}) is out of reach";
        if (Refusal(p) is { } why) return why;
        for (int i = 0; i < 58; i++)
        {
            var it = p.inventory[i];
            if (it.type != ItemID.LihzahrdPowerCell) continue;
            if (--it.stack <= 0) it.TurnToAir();
            break;
        }
        SoundEngine.PlaySound(SoundID.Roar, p.position);
        if (Main.netMode != NetmodeID.MultiplayerClient) NPC.SpawnOnPlayer(p.whoAmI, NPCID.Golem);
        else NetMessage.SendData(MessageID.SpawnBossUseLicenseStartEvent, -1, -1, null, p.whoAmI, NPCID.Golem);
        return null;
    }
}
