using LlmPlayer.Core.Control;
using LlmPlayer.Core.Observe;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Observe;

/// <summary>Full get_state. Kept on its own so other tasks can add fields (driver, task) in one place.</summary>
public static class StateReader
{
    /// <summary>The tile the player stands at: left column of the body, row of the feet
    /// (the floor is the row below). See Global Constraints.</summary>
    public static (int X, int Y) StandingTile(Player p) =>
        ((int)Math.Floor(p.position.X / 16f), (int)Math.Floor((p.Bottom.Y - 1f) / 16f));

    /// <param name="recentEvents">Drain the recent events into recentEvents (observe takes them as their own part).</param>
    /// <param name="task">Include the running task (observe has a task part).</param>
    public static Dictionary<string, object?> Read(bool recentEvents = true, bool task = true)
    {
        var p = Main.LocalPlayer;
        var (x, y) = StandingTile(p);
        var buffs = new List<string>();
        for (int i = 0; i < p.buffType.Length; i++)
            if (p.buffType[i] > 0 && p.buffTime[i] > 0)
                buffs.Add(Lang.GetBuffName(p.buffType[i]));

        bool bedSpawn = p.SpawnX >= 0 && p.SpawnY >= 0;
        var held = p.HeldItem;
        // Dictionary (keys camelCased by the wire options) so optional fields can be left out entirely.
        var state = new Dictionary<string, object?>
        {
            ["X"] = x,
            ["Y"] = y,
            ["Life"] = p.statLife,
            ["LifeMax"] = p.statLifeMax2,
            ["Mana"] = p.statMana,
            ["ManaMax"] = p.statManaMax2,
            ["Defense"] = (int)p.statDefense,
            ["Buffs"] = buffs,
            ["HeldItem"] = held == null || held.IsAir ? null : held.Name,
            ["FreeSlots"] = LlmPlayer.Inventory.InventorySpace.FreeSlots(p),
            ["TimeOfDay"] = GameClock.Format(Main.dayTime, Main.time),
            ["Biome"] = Biome(p),
            ["Layer"] = DepthLayer.Classify((int)(p.Center.Y / 16f), Main.worldSurface, Main.rockLayer, Main.UnderworldLayer),
            ["Spawn"] = new { X = bedSpawn ? p.SpawnX : Main.spawnTileX, Y = bedSpawn ? p.SpawnY : Main.spawnTileY },
        };
        // Fire: what burns this player (the LLM decides about Hellstone / Meteorite and lava with it). Shown in the
        // Underworld, with any immunity, or while burning.
        bool burning = p.HasBuff(BuffID.Burning), onFire = p.HasBuff(BuffID.OnFire) || p.HasBuff(BuffID.OnFire3);
        if (p.fireWalk || p.lavaImmune || p.lavaMax > 0 || burning || onFire || (int)(p.Center.Y / 16f) >= Main.UnderworldLayer - 40)
        {
            var fire = new Dictionary<string, object?>
            {
                // Hellstone / Meteorite / Hellstone Brick (the Burning debuff, 30 life a second while touching): Obsidian
                // Skull and its upgrades, or the Obsidian Skin buff.
                ["HotBlocks"] = p.fireWalk,
                // Lava (80 damage a touch, then On Fire!): the Obsidian Skin buff.
                ["Lava"] = p.lavaImmune,
            };
            // Seconds of lava a Lava Charm / Lava Waders give.
            if (p.lavaMax > 0) fire["LavaCharmSeconds"] = Math.Round(p.lavaMax / 60.0, 1);
            if (burning) fire["Burning"] = "BURNING: touching a hot block, 30 life a second - get off it";
            if (onFire) fire["OnFire"] = "On Fire!: 4 life a second (water puts it out)";
            if (!p.fireWalk) fire["Note"] = "without hotBlocks immunity Hellstone / Meteorite are never stood on or touched: mine them from a cold stand in reach (Obsidian Skin Potion or Obsidian Skull lifts this)";
            state["FireImmunity"] = fire;
        }
        // Lava immunity and its clock: tasks dive only with time to get out, and a reflex leaves the lava before it ends.
        if (p.lavaImmune)
        {
            int left = LlmPlayer.Tasks.Reflexes.LavaImmuneTicks(p);
            state["LavaImmune"] = new Dictionary<string, object?>
            {
                ["SecondsLeft"] = left == int.MaxValue ? null : left / 60,
                ["InLava"] = p.lavaWet,
                ["Note"] = left == int.MaxValue ? "no time limit"
                    : $"mining in lava is allowed while it lasts; the player is taken out of the lava at {Core.Gather.LavaDive.LeaveTicks / 60} s left (+{Core.Gather.LavaDive.TicksPerRow / 60} s per row of depth) and tasks in lava stop then",
            };
        }
        // The game's jungle tile count here vs the biome threshold (check_biome has the details): only near a jungle.
        if (JungleCheck.GameCount > 0) state["JungleTiles"] = $"{JungleCheck.GameCount}/{JungleCheck.Threshold}";
        // Vanilla shows the breath bubbles only while breath is below max: same here.
        if (p.breath < p.breathMax) state["Breath"] = new { Now = Math.Max(0, p.breath), Max = p.breathMax };
        var threatScope = Perf.Measure("state.threats");
        var threats = Threats.Summarize(EntityReader.ReadAll(p, Threats.Radius)
            .Where(e => e.Kind == EntityKind.Hostile).Select(e => e.Distance));
        threatScope.Dispose();
        if (threats != null) state["NearbyHostiles"] = threats;
        // Visible drops (most valuable first; fits, route there and back): the LLM decides what's worth pick_up_items.
        using (Perf.Measure("state.drops"))
            if (LlmPlayer.Inventory.Drops.StateView(p) is { } drops) state["NearbyDrops"] = drops;
        // An Encumbering Stone in the inventory: vanilla picks up nothing (seen: 10 minutes lost to "pickedUp: []").
        if (LlmPlayer.Inventory.PickupBlock.Active(p)) state["PickupsBlocked"] = LlmPlayer.Inventory.PickupBlock.Why;
        List<BossStatus> bosses;
        using (Perf.Measure("state.bosses")) bosses = Bosses(p, x, y);
        if (bosses.Count > 0) state["Boss"] = bosses;
        if (Lunar() is { } lunar) state["Lunar"] = lunar;
        if (LlmPlayer.Interact.ChestAccess.OpenInfo(p) is { } chest) state["OpenChest"] = chest;
        var events = WorldEvents();
        if (events.Count > 0) state["WorldEvents"] = events;
        using (Perf.Measure("state.housing"))
            if (LlmPlayer.Interact.Housing.StateSummary() is { } housing) state["Housing"] = housing;
        // Carrying a Guide Voodoo Doll: whether the Guide lives (the housing menu shows it). Thrown while he is dead the
        // doll burns without summoning the Wall of Flesh (a real doll was lost after a Goblin Army killed him).
        if (p.HasItem(ItemID.GuideVoodooDoll)) state["GuideAlive"] = NPC.AnyNPCs(NPCID.Guide);
        // Auto-defend's chosen ammo running low / out (gone: it fires other unreserved ammo of the class, else the fallback weapon).
        if (LlmPlayer.Tasks.Reflexes.StatusView() is { } defend) state["AutoDefend"] = defend;
        // The last save of the world / player / map (autosave after a boss kill, every 10 min, or save_game).
        state["LastSave"] = LlmPlayer.Safety.Autosave.View();
        state["Driver"] = LlmPlayer.Control.ControlState.Driver.WireName();
        if (task) using (Perf.Measure("state.task")) state["Task"] = LlmPlayer.Tasks.TaskHost.CurrentReport;
        if (recentEvents) state["RecentEvents"] = RecentEvents.Log.Drain();
        var deaths = RecentEvents.DeathsView();
        if (deaths.Count > 0) state["LastDeaths"] = deaths;
        return state;
    }

    /// <summary>
    /// Every active boss in the world: vanilla shows a boss's health bar wherever it is, so its name and life are fair to
    /// know. Where it is only while the player can see it (fair vision). Eater of Worlds segments merge into one entry.
    /// </summary>
    private static List<BossStatus> Bosses(Player p, int px, int py)
    {
        var sightings = new List<BossSighting>();
        foreach (var npc in Main.npc)
        {
            if (!npc.active || npc.life <= 0 || !EntityReader.IsBoss(npc)) continue;
            var (bx, by) = EntityReader.TileOf(npc);
            double d = Math.Round(Math.Sqrt((double)(bx - px) * (bx - px) + (double)(by - py) * (by - py)), 1);
            sightings.Add(new BossSighting(npc.whoAmI, npc.GivenOrTypeName, npc.life, npc.lifeMax, bx, by, d, Segment: !npc.boss,
                Visible: Visibility.IsEntityVisible(npc)
                         || LlmPlayer.Core.Combat.PillarRules.PillarOf(npc.type) != null // the map shows the pillars' icons
                         || (npc.type == Terraria.ID.NPCID.WallofFlesh && Visibility.IsWallOfFleshVisible(npc, Visibility.Screen))));
        }
        return BossSummary.Collapse(sightings);
    }

    /// <summary>The Lunar Events, as the game shows them: each pillar's shield counter (the event's on-screen panel) and
    /// where it stands (its map icon). Null when the event isn't up.</summary>
    private static object? Lunar()
    {
        if (!NPC.LunarApocalypseIsUp) return null;
        var pillars = new List<object>();
        foreach (LlmPlayer.Core.Combat.Pillar k in Enum.GetValues(typeof(LlmPlayer.Core.Combat.Pillar)))
        {
            NPC? n = Main.npc.FirstOrDefault(x => x.active && x.life > 0 && LlmPlayer.Core.Combat.PillarRules.PillarOf(x.type) == k);
            pillars.Add(new
            {
                Name = LlmPlayer.Core.Combat.PillarRules.Name(k),
                Alive = n != null,
                ShieldKillsLeft = n != null ? LlmPlayer.Tasks.AttackTask.PillarShield(k) : (int?)null,
                X = n != null ? (int)(n.Center.X / 16f) : (int?)null,
                Y = n != null ? (int)(n.Center.Y / 16f) : (int?)null,
            });
        }
        return new { Pillars = pillars, MoonLordCountdownS = NPC.MoonLordCountdown > 0 ? NPC.MoonLordCountdown / 60 : (int?)null };
    }

    /// <summary>Ongoing world events the player would notice (sky colour, event messages, progress bars).</summary>
    internal static List<string> WorldEvents()
    {
        var list = new List<string>();
        if (Main.bloodMoon) list.Add("blood moon");
        if (Main.eclipse) list.Add("solar eclipse");
        if (Main.pumpkinMoon) list.Add("pumpkin moon");
        if (Main.snowMoon) list.Add("frost moon");
        if (Main.slimeRain) list.Add("slime rain");
        if (Main.invasionType > 0 && Main.invasionSize > 0)
        {
            list.Add(Main.invasionType switch
            {
                InvasionID.GoblinArmy => "goblin army",
                InvasionID.SnowLegion => "frost legion",
                InvasionID.PirateInvasion => "pirate invasion",
                InvasionID.MartianMadness => "martian madness",
                _ => "invasion",
            } + InvasionLeft());
        }
        if (Terraria.GameContent.Events.Sandstorm.Happening) list.Add("sandstorm");
        if (Main.raining) list.Add("rain");
        return list;
    }

    /// <summary>" (N% left)": the invasion's progress bar (vanilla shows it while the player is near the army),
    /// from the points still to kill; "" before it started.</summary>
    private static string InvasionLeft() =>
        Main.invasionSizeStart > 0 ? $" ({Math.Clamp((int)Math.Ceiling(100.0 * Main.invasionSize / Main.invasionSizeStart), 0, 100)}% left)" : "";

    /// <summary>The most specific biome the player is in.</summary>
    public static string Biome(Player p)
    {
        if (p.ZoneUnderworldHeight) return "underworld";
        if (p.ZoneDungeon) return "dungeon";
        if (p.ZoneShimmer) return "shimmer";
        if (p.ZoneMeteor) return "meteorite";
        if (p.ZoneHive) return "hive";
        if (p.ZoneGlowshroom) return "glowing mushroom";
        if (p.ZoneCorrupt) return "corruption";
        if (p.ZoneCrimson) return "crimson";
        if (p.ZoneHallow) return "hallow";
        if (p.ZoneJungle) return "jungle";
        if (p.ZoneSnow) return "snow";
        if (p.ZoneUndergroundDesert) return "underground desert";
        if (p.ZoneDesert) return "desert";
        if (p.ZoneBeach) return "ocean";
        if (p.ZoneGraveyard) return "graveyard";
        if (p.ZoneSkyHeight) return "space";
        return p.ZoneOverworldHeight ? "forest" : "caverns";
    }
}
