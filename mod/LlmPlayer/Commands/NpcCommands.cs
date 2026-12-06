using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Npc;
using LlmPlayer.Observe;
using LlmPlayer.Tasks;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace LlmPlayer.Commands;

/// <summary>talk_to_npc, buy, sell and nurse_heal (actions, tasks). The chat text and shop come back in the task report's <c>result</c>
/// (<see cref="TalkResult"/>): wait_for_task / get_task, or the <c>task_finished</c> event.</summary>
[CommandGroup]
public static class NpcCommands
{
    /// <summary>Non-town NPCs vanilla still lets you talk to (Main.HoverOverNPCs): bound/rescuable NPCs and the
    /// Skeleton Merchant.</summary>
    private static readonly HashSet<int> TalkableNonTown = new()
    {
        NPCID.BoundGoblin, NPCID.BoundWizard, NPCID.BoundMechanic, NPCID.WebbedStylist, NPCID.SleepingAngler,
        NPCID.BartenderUnconscious, NPCID.SkeletonMerchant, NPCID.GolferRescue,
    };

    public static void Register()
    {
        CommandRouter.Register("talk_to_npc", p =>
        {
            var npc = ResolveNpc(p);
            string? option = Params.StringOrNull(p, "option")?.Trim().ToLowerInvariant();
            if (option != null)
            {
                if (option == TalkToNpcTask.Quest)
                {
                    if (npc.type != NPCID.Angler && npc.type != NPCID.SleepingAngler) throw new CommandError(ErrorCodes.BadParams, $"{npc.GivenOrTypeName} has no Quest button (only the Angler)");
                }
                else
                {
                    if (option != TalkToNpcTask.Curse) throw new CommandError(ErrorCodes.BadParams, "option must be \"curse\" (the Old Man's Curse button) or \"quest\" (the Angler's Quest button)");
                    if (npc.type != NPCID.OldMan) throw new CommandError(ErrorCodes.BadParams, $"{npc.GivenOrTypeName} has no Curse option (only the Old Man at the Dungeon)");
                    if (Main.dayTime) throw new CommandError(ErrorCodes.BadParams, "the Old Man can only be cursed at night (7:30 PM - 4:30 AM)");
                }
            }
            var task = new TalkToNpcTask(npc, option);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Npc = npc.GivenOrTypeName };
        }, isAction: true);

        CommandRouter.Register("buy", p =>
        {
            string item = Params.String(p, "item");
            int count = Params.Int(p, "count", 1);
            if (count < 1 || count > BuyTask.MaxCount) throw new CommandError(ErrorCodes.BadParams, $"count must be 1..{BuyTask.MaxCount}");
            if (string.IsNullOrWhiteSpace(item)) throw new CommandError(ErrorCodes.BadParams, "item is empty");
            var npc = ResolveNpc(p);
            if (!NPCShopDatabase.AllShops.Any(s => s.NpcType == npc.type))
                throw new CommandError(ErrorCodes.BadParams, $"{npc.GivenOrTypeName} has no shop");
            var task = new BuyTask(npc, item, count);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Npc = npc.GivenOrTypeName, Item = item.Trim(), Count = count };
        }, isAction: true);

        CommandRouter.Register("sell", p =>
        {
            string item = Params.String(p, "item");
            if (string.IsNullOrWhiteSpace(item)) throw new CommandError(ErrorCodes.BadParams, "item is empty");
            int count = Params.Has(p, "count") ? Params.Int(p, "count") : int.MaxValue;
            if (count < 1 || (count != int.MaxValue && count > SellTask.MaxCount)) throw new CommandError(ErrorCodes.BadParams, $"count must be 1..{SellTask.MaxCount}");
            var pl = Main.LocalPlayer;
            int slot = ItemLookup.FindSlot(pl, item);
            var it = pl.inventory[slot];
            bool coin = it.IsACoin;
            bool anyFree = SellTask.SellableSlots(pl, it.type).Any();
            if (SellRules.Refusal(it.Name, favorited: !coin && !anyFree, coin, it.value) is { } no)
                throw new CommandError(ErrorCodes.BadParams, no);
            if (slot >= 50 && !anyFree) throw new CommandError(ErrorCodes.BadParams, $"{it.Name} is in an ammo slot: vanilla sells only from the hotbar and main inventory (move it first)");
            var npc = ResolveNpc(p);
            if (!NPCShopDatabase.AllShops.Any(s => s.NpcType == npc.type))
                throw new CommandError(ErrorCodes.BadParams, $"{npc.GivenOrTypeName} has no shop (only NPCs with a shop buy items)");
            var task = new SellTask(npc, it.type, it.Name, count);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Npc = npc.GivenOrTypeName, Item = it.Name, Count = count == int.MaxValue ? (int?)null : count };
        }, isAction: true);

        CommandRouter.Register("reforge", p =>
        {
            var pl = Main.LocalPlayer;
            string query = Params.String(p, "item").Trim();
            // The equipped accessory first: a spare copy in the pack is reforged only when none is worn.
            Item? item = pl.armor.Skip(3).Take(7).FirstOrDefault(a => !a.IsAir && string.Equals(a.Name, query, StringComparison.OrdinalIgnoreCase));
            if (item == null)
                try { item = pl.inventory[ItemLookup.FindSlot(pl, query)]; }
                catch (CommandError) { }
            if (item == null) throw new CommandError(ErrorCodes.MissingItem, $"no '{query}' in the inventory or accessory slots");
            if (!item.Prefix(-3)) throw new CommandError(ErrorCodes.BadParams, $"{item.Name} can't be reforged (only weapons, tools and accessories can)");
            string[] until = Params.Has(p, "until")
                ? p.GetProperty("until").EnumerateArray().Select(e => e.GetString() ?? "").Where(s => s.Trim().Length > 0).ToArray()
                : Array.Empty<string>();
            if (until.Length > 0 && !Params.Has(p, "max_cost_gold"))
                throw new CommandError(ErrorCodes.BadParams, "give max_cost_gold with until (reforging until a prefix can take many tries)");
            long budget = long.MaxValue;
            if (Params.Has(p, "max_cost_gold"))
            {
                float gold = Params.Float(p, "max_cost_gold");
                if (!float.IsFinite(gold) || gold <= 0) throw new CommandError(ErrorCodes.BadParams, "max_cost_gold must be > 0");
                budget = (long)(gold * 10000);
            }
            NPC npc = Params.Has(p, "entity_id") || Params.Has(p, "name") ? ResolveNpc(p)
                : Main.npc.Where(n => n.active && n.type == NPCID.GoblinTinkerer && Visibility.IsEntityVisible(n))
                      .OrderBy(n => (n.Center - pl.Center).LengthSquared()).FirstOrDefault()
                  ?? throw new CommandError(ErrorCodes.NotVisible, "no visible Goblin Tinkerer (free him in the Caverns after the Goblin Army, then he moves into a free house; walk into sight of him)");
            if (npc.type != NPCID.GoblinTinkerer) throw new CommandError(ErrorCodes.BadParams, $"{npc.GivenOrTypeName} doesn't reforge (only the Goblin Tinkerer does)");
            var task = new ReforgeTask(npc, item, until, budget);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Npc = npc.GivenOrTypeName, Item = item.Name, Prefix = ReforgeTask.PrefixName(item) };
        }, isAction: true);

        CommandRouter.Register("nurse_heal", p =>
        {
            long? maxCost = Params.Has(p, "max_cost") ? Params.Int(p, "max_cost") : null;
            if (maxCost is < 0) throw new CommandError(ErrorCodes.BadParams, "max_cost must be >= 0 (copper)");
            NPC npc;
            if (Params.Has(p, "entity_id") || Params.Has(p, "name")) npc = ResolveNpc(p);
            else
            {
                var pl = Main.LocalPlayer;
                npc = Main.npc.Where(n => n.active && n.type == NPCID.Nurse && Visibility.IsEntityVisible(n))
                          .OrderBy(n => (n.Center - pl.Center).LengthSquared()).FirstOrDefault()
                      ?? throw new CommandError(ErrorCodes.NotVisible, "no visible Nurse (she moves in once you have 200 max life and a free house; walk into sight of her)");
            }
            if (npc.type != NPCID.Nurse) throw new CommandError(ErrorCodes.BadParams, $"{npc.GivenOrTypeName} is not the Nurse");
            var task = new NurseHealTask(npc, maxCost);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Npc = npc.GivenOrTypeName };
        }, isAction: true);
    }

    /// <summary>The NPC from <c>entity_id</c> or <c>name</c> (exactly one): a visible NPC you can talk to. A name is a
    /// personal name or a profession, case-insensitive; the nearest visible match wins.</summary>
    private static NPC ResolveNpc(System.Text.Json.JsonElement p)
    {
        bool hasId = Params.Has(p, "entity_id"), hasName = Params.Has(p, "name");
        if (hasId == hasName) throw new CommandError(ErrorCodes.BadParams, "give exactly one of entity_id or name");
        NPC npc;
        if (hasName)
        {
            string name = Params.String(p, "name");
            var visible = VisibleTalkable();
            int found = NpcNames.Match(visible, name);
            if (found < 0)
                throw new CommandError(ErrorCodes.NotVisible, $"no visible town NPC named '{name.Trim()}' (visible: {NpcNames.List(visible)})");
            npc = Main.npc[found];
        }
        else
        {
            int id = Params.Int(p, "entity_id");
            if (!EntityReader.TryResolve(id, out var e) || e is not NPC n)
                throw new CommandError(ErrorCodes.BadParams, $"no NPC {id} (ids come from get_entities)");
            npc = n;
            if (!Visibility.IsEntityVisible(npc))
                throw new CommandError(ErrorCodes.NotVisible, $"entity {id} is not visible");
        }
        if (EntityReader.KindOf(npc) != EntityKind.Town || !CanChat(npc))
            throw new CommandError(ErrorCodes.BadParams, $"{npc.GivenOrTypeName} is not a town NPC you can talk to");
        return npc;
    }

    /// <summary>Visible NPCs you can talk to, with name, profession and distance (tiles).</summary>
    private static List<NpcCandidate> VisibleTalkable()
    {
        var pl = Main.LocalPlayer;
        var (px, py) = StateReader.StandingTile(pl);
        var list = new List<NpcCandidate>();
        foreach (var npc in Main.npc)
        {
            if (!npc.active || EntityReader.KindOf(npc) != EntityKind.Town || !CanChat(npc) || !Visibility.IsEntityVisible(npc)) continue;
            var (x, y) = EntityReader.TileOf(npc);
            list.Add(new NpcCandidate(npc.whoAmI, npc.GivenOrTypeName, npc.TypeName ?? npc.GivenOrTypeName, Math.Sqrt((double)(x - px) * (x - px) + (double)(y - py) * (y - py))));
        }
        return list;
    }

    /// <summary>Vanilla's rule: a mod's CanChat answer, else town NPCs plus <see cref="TalkableNonTown"/>.</summary>
    private static bool CanChat(NPC npc) => NPCLoader.CanChat(npc) ?? (npc.townNPC || TalkableNonTown.Contains(npc.type));
}
