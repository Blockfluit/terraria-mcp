using LlmPlayer.Control;
using LlmPlayer.Core.Npc;
using LlmPlayer.Core.Tasks;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace LlmPlayer.Tasks;

/// <summary>What nurse_heal reports in the task's <c>result</c>: <c>Tier</c> = the progression multiplier, <c>Happiness</c> =
/// her price adjustment (0.75 happy .. 1.5 unhappy).</summary>
public sealed record NurseHealResult(string Npc, int LifeBefore, int LifeAfter, int LifeMax, int Healed,
    List<string> DebuffsRemoved, string Cost, long CostCopper, int Tier, bool Expert, double Happiness, string Chat);

/// <summary>
/// Walk within talk range of the Nurse, open her chat and press "Heal" (vanilla's chat button, Main.GUIChatDrawInner
/// for NPCID.Nurse, mirrored step by step): missing life plus every debuff she can remove (<c>Main.debuff</c>, not in
/// <c>BuffID.Sets.NurseCannotRemoveDebuff</c> such as Potion Sickness) are priced with
/// <see cref="NursePrice"/> (progression tier, Expert x2, her happiness via <c>SetTalkNPC</c>'s shopping settings), then
/// <c>PlayerLoader.ModifyNursePrice</c> / <c>ModifyNurseHeal</c>; <c>Player.BuyItem(price)</c> takes the coins (inventory,
/// piggy bank, safe … as vanilla; fails when you can't afford her); life is filled (<c>HealEffect</c>), the debuffs
/// removed, <c>PostNurseHeal</c> runs. Closes the chat afterwards. Fails with nothing to heal, over <c>max_cost</c>, or
/// too poor, without paying anything.
/// </summary>
public sealed class NurseHealTask : IGameTask<GameCtx>
{
    private readonly int _npc, _type;
    private readonly string _npcName;
    private readonly long? _maxCost;
    private readonly NpcApproach _approach;

    public string Name => "nurse_heal";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }

    public NurseHealTask(NPC nurse, long? maxCost)
    {
        _npc = nurse.whoAmI;
        _type = nurse.type;
        _npcName = nurse.GivenOrTypeName;
        _maxCost = maxCost;
        _approach = new NpcApproach(nurse, Name);
    }

    public static NurseProgress Progression() => new(
        NPC.downedBoss1, NPC.downedBoss2, NPC.downedBoss3 || NPC.downedQueenBee, Main.hardMode,
        NPC.downedMechBossAny, NPC.downedPlantBoss, NPC.downedGolemBoss);

    /// <summary>Debuffs the Nurse removes (and charges for).</summary>
    public static List<int> RemovableDebuffs(Player p)
    {
        var list = new List<int>();
        for (int i = 0; i < Player.MaxBuffs; i++)
        {
            int t = p.buffType[i];
            if (t > 0 && p.buffTime[i] > 0 && Main.debuff[t] && !BuffID.Sets.NurseCannotRemoveDebuff[t])
                list.Add(t);
        }
        return list;
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        var npc = Main.npc[_npc];
        if (!npc.active || npc.type != _type) return Finish(ctx, GameTaskStatus.Failed, $"{_npcName} is gone");

        if (NpcApproach.InRange(p, npc))
        {
            _approach.Cancel(ctx);
            ControlState.Pending = default;
            return Heal(ctx, p, npc);
        }

        var s = _approach.Tick(ctx, out var why);
        Progress = _approach.Progress;
        if (s == GameTaskStatus.Failed) return Finish(ctx, GameTaskStatus.Failed, why ?? $"could not reach {_npcName}");
        return GameTaskStatus.Running;
    }

    public void OnCancel(GameCtx ctx)
    {
        _approach.Cancel(ctx);
        ControlState.Pending = default;
    }

    private GameTaskStatus Heal(GameCtx ctx, Player p, NPC npc)
    {
        TalkToNpcTask.OpenChat(p, npc); // sets currentShoppingSettings (her happiness) like the right-click
        try
        {
            SoundEngine.PlaySound(SoundID.MenuTick);
            int lifeBefore = p.statLife, health = p.statLifeMax2 - p.statLife;
            var debuffs = RemovableDebuffs(p);
            int price = (int)Math.Min(int.MaxValue, NursePrice.Compute(health, debuffs.Count, Progression(), Main.expertMode,
                p.currentShoppingSettings.PriceAdjustment));
            bool removeDebuffs = true;
            string chat = "";
            if (!PlayerLoader.ModifyNurseHeal(p, npc, ref health, ref removeDebuffs, ref chat))
                return Finish(ctx, GameTaskStatus.Failed, $"{npc.FullName} won't heal you: {(string.IsNullOrEmpty(chat) ? "a mod refused" : chat)}");
            PlayerLoader.ModifyNursePrice(p, npc, health, removeDebuffs, ref price);
            if (NursePrice.Refusal(health, debuffs.Count, price, _maxCost) is { } no)
                return Finish(ctx, GameTaskStatus.Failed, no);
            if (!p.BuyItem(price))
            {
                return Finish(ctx, GameTaskStatus.Failed, $"can't afford the heal: it costs {CoinMath.Format(price)} (coins in the inventory, piggy bank and safe count)");
            }
            SoundEngine.PlaySound(SoundID.Item4);
            p.HealEffect(health);
            p.statLife += health;
            var removed = new List<string>();
            if (removeDebuffs)
                for (int i = 0; i < Player.MaxBuffs; i++)
                {
                    int t = p.buffType[i];
                    if (t > 0 && p.buffTime[i] > 0 && Main.debuff[t] && !BuffID.Sets.NurseCannotRemoveDebuff[t])
                    {
                        removed.Add(Terraria.Lang.GetBuffName(t));
                        p.DelBuff(i);
                        i = -1;
                    }
                }
            PlayerLoader.PostNurseHeal(p, npc, health, removeDebuffs, price);
            Result = new NurseHealResult(npc.FullName, lifeBefore, p.statLife, p.statLifeMax2, health, removed,
                CoinMath.Format(price), price, NursePrice.Multiplier(Progression()), Main.expertMode,
                Math.Round(p.currentShoppingSettings.PriceAdjustment, 3), chat);
            Progress = "healed";
            Reason = $"healed {health} life" + (removed.Count > 0 ? $" and removed {string.Join(", ", removed)}" : "") + $" for {CoinMath.Format(price)}";
            return GameTaskStatus.Succeeded;
        }
        finally
        {
            BuyTask.CloseShop(p);
        }
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string reason)
    {
        Reason = reason;
        OnCancel(ctx);
        return status;
    }
}
