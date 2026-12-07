using System.Text.Json;
using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Control;
using LlmPlayer.Tasks;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace LlmPlayer.Dev;

/// <summary>
/// TEST-instance-only dev commands (docs/FAST-DEV.md). Each one calls <see cref="FastDevSystem.Require"/> first, so the
/// user's real game (instance 0) refuses them with not_test_instance even with DevCommands on. Not MCP tools.
/// <list type="bullet">
/// <item><c>dev_timescale {factor: 1..8|"max"}</c>: game updates per 1/60 s of wall time.</item>
/// <item><c>dev_render {mode: "full"|"minimal"|"off"}</c>: how much is drawn.</item>
/// <item><c>dev_setup {...}</c> (see <see cref="DevSetup"/>): build a test scene. This is cheating by design
/// (teleport, items, tiles, spawns), which is exactly why it only exists in throwaway test worlds.</item>
/// </list>
/// </summary>
[CommandGroup]
public static class DevSetupCommands
{
    public static void Register()
    {
        CommandRouter.Register("dev_timescale", p =>
        {
            if (!Params.Has(p, "factor") || !FastDev.TryTimeScale(p.GetProperty("factor"), out var f))
                throw new CommandError(ErrorCodes.BadParams, $"factor must be 1..{FastDev.MaxFactor} or \"max\"");
            FastDevSystem.SetTimeScale(f);
            return FastDevSystem.Status();
        }, isAction: false, requiresWorld: false);

        CommandRouter.Register("dev_render", p =>
        {
            if (!FastDev.TryRender(Params.String(p, "mode"), out var m))
                throw new CommandError(ErrorCodes.BadParams, "mode must be full, minimal or off");
            FastDevSystem.SetRender(m);
            return FastDevSystem.Status();
        }, isAction: false, requiresWorld: false);

        CommandRouter.Register("dev_setup", Setup, isAction: false);

        // Movement measurement: hold scripted keys for N ticks each and record the player's motion per tick.
        CommandRouter.Register("dev_controls", p =>
        {
            FastDevSystem.Require();
            var task = new ControlScriptTask(ControlScriptTask.Parse(p));
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name };
        }, isAction: true);

        // Truth probe for measuring boss mechanics (test instances only, never fair): every active NPC and hostile
        // projectile with centre (tiles), size, velocity (tiles/tick), life and ai slots.
        CommandRouter.Register("dev_npcs", p =>
        {
            FastDevSystem.Require();
            var pl = Main.LocalPlayer;
            return new
            {
                Tick = Main.GameUpdateCount,
                Player = new { X = pl.Center.X / 16f, Y = pl.Center.Y / 16f, VX = pl.velocity.X / 16f, VY = pl.velocity.Y / 16f, pl.statLife, Horrified = pl.HasBuff(BuffID.Horrified), Tongued = pl.HasBuff(BuffID.TheTongue) },
                Npcs = Main.npc.Where(n => n.active).Select(n => new
                {
                    Id = n.whoAmI, n.type, Name = n.TypeName, X = n.Center.X / 16f, Y = n.Center.Y / 16f, W = n.width / 16f, H = n.height / 16f,
                    VX = n.velocity.X / 16f, VY = n.velocity.Y / 16f, n.life, n.lifeMax, n.defense, n.damage, n.boss, n.realLife, n.rotation, n.dontTakeDamage,
                    Ai = n.ai,
                    // Line-of-fire probe (bunker windows): vanilla's CanHitLine / CanHit and the attack's swept shot test.
                    Los = n.friendly || n.townNPC ? null : new
                    {
                        CanHitLine = Collision.CanHitLine(pl.position, pl.width, pl.height, n.position, n.width, n.height),
                        CanHit = Collision.CanHit(n.position, n.width, n.height, pl.position, pl.width, pl.height),
                        ShotClear = LlmPlayer.Tasks.CombatKit.ShotClear(pl, n),
                    },
                }).ToList(),
                Shots = Main.projectile.Where(pr => pr.active && pr.hostile).Select(pr => new
                {
                    pr.type, X = pr.Center.X / 16f, Y = pr.Center.Y / 16f, VX = pr.velocity.X / 16f, VY = pr.velocity.Y / 16f, pr.damage,
                    pr.identity, pr.rotation, pr.width, pr.height, Ai = pr.ai, LocalAi = pr.localAI,
                }).ToList(),
                // The player's own projectiles (where a Daedalus Stormbow volley starts, how arrows fly and whether they
                // reach the target: aim debugging); minions and sentries are flagged.
                Own = Main.projectile.Where(pr => pr.active && pr.friendly && pr.owner == pl.whoAmI).Select(pr => new
                {
                    pr.type, pr.identity, X = pr.Center.X / 16f, Y = pr.Center.Y / 16f, VX = pr.velocity.X / 16f, VY = pr.velocity.Y / 16f, pr.timeLeft,
                    Minion = pr.minion || pr.sentry,
                }).ToList(),
                Cursor = new { X = (Main.mouseX + Main.screenPosition.X) / 16f, Y = (Main.mouseY + Main.screenPosition.Y) / 16f },
            };
        }, isAction: false);
    }

    private static object Setup(JsonElement p)
    {
        FastDevSystem.Require();
        var pl = Main.LocalPlayer;
        if (pl.dead) throw new CommandError(ErrorCodes.BadParams, "the player is dead; wait for the respawn");
        // Parse everything before changing anything.
        var tiles = DevSetup.ParseTiles(p);
        var items = DevSetup.ParseItems(p);
        var spawns = DevSetup.ParseSpawns(p);
        var buffs = DevSetup.ParseBuffs(p);
        var bosses = DevSetup.ParseBosses(p);
        bool? god = Params.Has(p, "god") ? Params.Bool(p, "god", false) : null;
        bool? noSpawns = Params.Has(p, "no_spawns") ? Params.Bool(p, "no_spawns", false) : null;
        // Test instances: wait for background searches on the game thread (Core.Grid.BackgroundWait), for tick-true metrics.
        if (Params.Has(p, "sync_jobs")) LlmPlayer.Core.Grid.BackgroundWait.Enabled = Params.Bool(p, "sync_jobs", false);
        // hardmode: Main.hardMode in this throwaway world (hardmode spawns and boss behaviour; no V-stripe conversion).
        bool? hardmode = Params.Has(p, "hardmode") ? Params.Bool(p, "hardmode", false) : null;
        // invasion: "goblin army" / "pirates" / "martians" (or "none"): start one that has already arrived at the world spawn (no march
        // from the world's edge), optionally with invasion_size points; "none" ends any. Benchmarks of fighting an army.
        string? invasion = Params.Has(p, "invasion") ? Params.String(p, "invasion").Trim().ToLowerInvariant() : null;
        if (invasion is not (null or "none" or "goblin army" or "goblins" or "pirates" or "pirate invasion" or "martians" or "martian madness"))
            throw new CommandError(ErrorCodes.BadParams, "invasion must be \"goblin army\", \"pirates\", \"martians\" or \"none\"");
        int? invasionSize = Params.Has(p, "invasion_size") ? Math.Clamp(Params.Int(p, "invasion_size"), 1, 2000) : null;
        // downed_plantera / downed_golem: the world's defeated flags (the Lihzahrd Altar and Door need Plantera dead).
        bool? downedPlant = Params.Has(p, "downed_plantera") ? Params.Bool(p, "downed_plantera", false) : null;
        bool? downedGolem = Params.Has(p, "downed_golem") ? Params.Bool(p, "downed_golem", false) : null;
        // downed: {"skeletron","plantera","golem","cultist","solar","vortex","nebula","stardust","moonlord": bool}.
        var downed = DevSetup.ParseDowned(p);
        // pillar_shields: {"solar": 100, ...}: kills left on each pillar's shield (the event's counters).
        var shields = DevSetup.ParsePillarShields(p);
        // lunar_event: true starts the Lunar Events the way the Cultist's death does (four pillars at their world spots);
        // false ends it (flags off, every pillar and celestial enemy removed).
        bool? lunarEvent = Params.Has(p, "lunar_event") ? Params.Bool(p, "lunar_event", false) : null;
        // cultist_ritual: {x, y}: the Cultist ritual (tablet, devotees, the Cultist) at that tile, as at the Dungeon
        // entrance (vanilla's CultistRitual.TrySpawning: needs Skeletron and Golem down, a floor, no danger nearby).
        (int X, int Y)? ritual = Params.Has(p, "cultist_ritual")
            ? (Params.Int(p.GetProperty("cultist_ritual"), "x"), Params.Int(p.GetProperty("cultist_ritual"), "y")) : null;
        // angler_quest: "<fish>": today's Angler quest is that fish, not yet done (quest turn-in tests).
        int? anglerQuest = null;
        if (Params.Has(p, "angler_quest"))
        {
            int fish = ItemType(Params.String(p, "angler_quest"));
            int i = Array.IndexOf(Main.anglerQuestItemNetIDs, fish);
            if (i < 0) throw new CommandError(ErrorCodes.BadParams, "angler_quest must be an Angler quest fish, e.g. \"Bonefish\"");
            anglerQuest = i;
        }
        var buffTypes = buffs.Select(b => (Spec: b, Type: BuffType(b.Name))).ToList();
        var bossTypes = bosses.Select(b => (Summon: b, Types: b.Npcs.Select(NpcType).ToList())).ToList();
        bool? day = null;
        double time = 0;
        if (Params.Has(p, "time"))
        {
            if (!DevSetup.TryParseTime(Params.String(p, "time"), out var d, out time))
                throw new CommandError(ErrorCodes.BadParams, "time must be dawn, noon, dusk, midnight or H:MM");
            day = d;
        }
        var itemTypes = items.Select(i => (Spec: i, Type: ItemType(i.Name))).ToList();
        // wear: armour pieces and accessories put straight into the equipment slots (the old ones are removed).
        var wearTypes = new List<int>();
        var wearPrefixes = new List<int>();
        if (Params.Has(p, "wear"))
        {
            var arr = p.GetProperty("wear");
            if (arr.ValueKind != JsonValueKind.Array) throw new CommandError(ErrorCodes.BadParams, "wear must be an array of item names");
            foreach (var e in arr.EnumerateArray())
            {
                // "Hermes Boots@Warding": worn with that modifier (vanilla's Item.Prefix decides whether it may have it).
                var parts = (e.GetString() ?? "").Split('@', 2);
                wearTypes.Add(ItemType(parts[0]));
                wearPrefixes.Add(parts.Length > 1 ? PrefixType(parts[1]) : 0);
            }
        }
        var npcTypes = spawns.Select(s => (Spec: s, Type: NpcType(s.Npc))).ToList();
        var tileTypes = tiles.Select(t => t.Kind == TileOpKind.Tile ? TileType(t.Name!) : t.Kind == TileOpKind.Wall ? WallType(t.Name!) : -1).ToList();
        bool teleport = Params.Has(p, "x") || Params.Has(p, "y");
        int tx = 0, ty = 0;
        if (teleport)
        {
            tx = Params.Int(p, "x");
            ty = Params.Int(p, "y");
            if (!WorldGen.InWorld(tx, ty, 20)) throw new CommandError(ErrorCodes.BadParams, $"({tx},{ty}) is outside the world");
        }
        foreach (var t in tiles)
            if (!WorldGen.InWorld(t.X1, t.Y1, 10) || !WorldGen.InWorld(t.X2, t.Y2, 10))
                throw new CommandError(ErrorCodes.BadParams, $"place_tiles ({t.X1},{t.Y1})-({t.X2},{t.Y2}) leaves the world");

        // keep_task: a mid-scenario spawn (a new wave while build_platforms runs) leaves the running task alone.
        var cancelled = Params.Bool(p, "keep_task", false) ? null : TaskHost.Cancel("dev_setup");

        int changed = 0;
        var failed = new List<string>();
        for (int i = 0; i < tiles.Count; i++) changed += Apply(tiles[i], tileTypes[i], failed);

        // Forget what the player knows: the whole map, explore memory, travel trails. A scenario about something found
        // only on the way (a dark water pocket under a shaft) or a discovery benchmark must not start with an earlier
        // run's knowledge of the same spot.
        bool forgot = Params.Bool(p, "forget_map", false);
        if (forgot)
        {
            Main.Map.Clear();
            Observe.SeenTiles.Clear();
            Main.refreshMap = true;
            Tasks.ExploreCavesTask.Memory.Clear(); // failed walks/shafts/tunnels remembered by explore/explore_caves
            Nav.TravelMemory.ForgetAll();
            Nav.ShaftColumns.Clear();
            LlmPlayer.Core.Nav.RopeRideMemory.Current.Clear(); // rope rides that failed lately
        }

        // Reveal a rectangle of the map as if the player had seen it (a shaft dug in an earlier session: the game keeps
        // the map across reloads, the travel trail not). Test instances only, like every dev_setup option.
        if (Params.Has(p, "reveal_map") && p.GetProperty("reveal_map") is { ValueKind: JsonValueKind.Object } rv)
        {
            int rx1 = Params.Int(rv, "x1"), ry1 = Params.Int(rv, "y1"), rx2 = Params.Int(rv, "x2"), ry2 = Params.Int(rv, "y2");
            if ((long)(Math.Abs(rx2 - rx1) + 1) * (Math.Abs(ry2 - ry1) + 1) > 200000)
                throw new CommandError(ErrorCodes.BadParams, "reveal_map: at most 200000 tiles");
            for (int ry = Math.Min(ry1, ry2); ry <= Math.Max(ry1, ry2); ry++)
                for (int rx = Math.Min(rx1, rx2); rx <= Math.Max(rx1, rx2); rx++)
                    if (WorldGen.InWorld(rx, ry)) Main.Map.Update(rx, ry, 255);
            Main.refreshMap = true;
        }

        // The window fair vision assumes (engine tests: instance 0's real window, so the Wall of Flesh leaves the screen
        // where it does for the real player): {width, height, zoom?}, or "window" for this instance's own window.
        if (Params.Has(p, "screen"))
        {
            var sc = p.GetProperty("screen");
            if (sc.ValueKind == JsonValueKind.Object)
            {
                int sw = Params.Int(sc, "width"), sh = Params.Int(sc, "height");
                float sz = Params.Has(sc, "zoom") ? Params.Float(sc, "zoom") : 1f;
                if (sw < 320 || sh < 240 || sw > 8192 || sh > 8192 || !float.IsFinite(sz) || sz < 1f || sz > 2f)
                    throw new CommandError(ErrorCodes.BadParams, "screen: width 320..8192, height 240..8192, zoom 1..2");
                Observe.Visibility.ScreenOverride = (sw, sh, sz);
            }
            else if (sc.ValueKind is JsonValueKind.Null || sc.ValueKind == JsonValueKind.String && sc.GetString() == "window")
                Observe.Visibility.ScreenOverride = null;
            else throw new CommandError(ErrorCodes.BadParams, "screen must be {width, height, zoom?} or \"window\"");
        }

        // Take a rectangle off the vanilla map again (what the session remembers having seen, SeenTiles, stays): a target
        // shown earlier that never got onto the map, for the "seen before, not in view" scenarios. After reveal_map.
        // (Or a list of rectangles: a fixture crop's '?' cells, scenario 330-hallow-walk-dug-pocket.)
        if (Params.Has(p, "unreveal_map") && p.GetProperty("unreveal_map") is { ValueKind: JsonValueKind.Object or JsonValueKind.Array } uvs)
        foreach (var uv in uvs.ValueKind == JsonValueKind.Array ? uvs.EnumerateArray().ToArray() : new[] { uvs })
        {
            int ux1 = Params.Int(uv, "x1"), uy1 = Params.Int(uv, "y1"), ux2 = Params.Int(uv, "x2"), uy2 = Params.Int(uv, "y2");
            if ((long)(Math.Abs(ux2 - ux1) + 1) * (Math.Abs(uy2 - uy1) + 1) > 200000)
                throw new CommandError(ErrorCodes.BadParams, "unreveal_map: at most 200000 tiles");
            for (int uy = Math.Min(uy1, uy2); uy <= Math.Max(uy1, uy2); uy++)
                for (int ux = Math.Min(ux1, ux2); ux <= Math.Max(ux1, ux2); ux++)
                {
                    if (!WorldGen.InWorld(ux, uy)) continue;
                    var blank = default(Terraria.Map.MapTile);
                    Main.Map.SetTile(ux, uy, ref blank);
                }
            Main.refreshMap = true;
        }

        int cleared = 0;
        if (Params.Bool(p, "clear_hostiles", false))
        {
            foreach (var n in Main.npc)
                if (n.active && !n.townNPC && !n.friendly && !NPCID.Sets.CountsAsCritter[n.type])
                {
                    n.active = false;
                    cleared++;
                }
            foreach (var pr in Main.projectile)
                if (pr.active && pr.hostile) pr.active = false;
            // A cleared Wall of Flesh must not block the next summon (NPC.SpawnWOF refuses while wofNPCIndex is set).
            if (Main.wofNPCIndex >= 0 && !Main.npc[Main.wofNPCIndex].active) Main.wofNPCIndex = -1;
        }
        // despawn: every NPC of these names, town NPCs included (e.g. the Guides earlier runs spawned for the WoF rule).
        if (Params.Has(p, "despawn") && p.GetProperty("despawn").ValueKind == JsonValueKind.Array)
            foreach (var e in p.GetProperty("despawn").EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.String) continue;
                int type = NpcType(e.GetString()!);
                foreach (var n in Main.npc)
                    if (n.active && n.type == type)
                    {
                        n.active = false;
                        cleared++;
                    }
            }
        if (Params.Bool(p, "clear_items", false))
            foreach (var it in Main.item)
                it.active = false;

        if (teleport)
        {
            pl.position = new Vector2(tx * 16f, (ty + 1) * 16f - pl.height);
            pl.velocity = Vector2.Zero;
            pl.fallStart = pl.fallStart2 = (int)(pl.position.Y / 16f);
            pl.immuneTime = Math.Max(pl.immuneTime, 30);
            // hang: true: hanging still on the rope in column x (vanilla's pulley state, the centre over the rope), as
            // after a rope ride that stopped: the start state of the rope-end scenarios (121-*).
            if (Params.Bool(p, "hang", false))
            {
                pl.position.X = tx * 16f + 4f;
                pl.pulley = true;
                pl.pulleyDir = 1;
            }
        }

        var given = new List<object>();
        if (Params.Bool(p, "clear_inventory", false))
        {
            for (int i = 0; i < 58; i++)
                pl.inventory[i].TurnToAir();
            // The equipped grappling hook too (a scenario that equips one doesn't leave it to the next: with a hook the
            // walk plans hook moves and the grapple rescue fires; seen: 83-rope-cloud-drop failed after a hook scenario).
            pl.miscEquips[4].TurnToAir();
            pl.RemoveAllGrapplingHooks();
        }
        foreach (var (spec, type) in itemTypes) given.Add(Give(pl, type, spec.Count));
        var worn = wearTypes.Count > 0 || Params.Has(p, "wear") ? Wear(pl, wearTypes, wearPrefixes) : null;
        // hook: "none" empties the grappling hook slot (a fall test without the grapple rescue), or a hook's name.
        string? hook = null;
        if (Params.Has(p, "hook"))
        {
            string h = Params.String(p, "hook");
            pl.miscEquips[4] = string.Equals(h, "none", StringComparison.OrdinalIgnoreCase) ? new Item() : new Item(ItemType(h));
            hook = pl.miscEquips[4].IsAir ? "none" : pl.miscEquips[4].Name;
        }

        // life_max: the character's base max life (Life Crystals/Fruit), e.g. the real character's 200.
        if (Params.Has(p, "life_max"))
        {
            // 1.4.4 derives statLifeMax from the consumed Life Crystals (+20 each, max 15) and Life Fruit (+5, max 20).
            int want = Math.Clamp(Params.Int(p, "life_max"), 100, 500);
            pl.ConsumedLifeCrystals = Math.Min(15, (want - 100) / 20);
            pl.ConsumedLifeFruit = Math.Clamp((want - 100 - 20 * pl.ConsumedLifeCrystals) / 5, 0, 20);
            pl.statLifeMax = 100 + 20 * pl.ConsumedLifeCrystals + 5 * pl.ConsumedLifeFruit;
            pl.statLifeMax2 = Math.Max(pl.statLifeMax2, pl.statLifeMax);
            pl.statLife = Math.Min(pl.statLife, pl.statLifeMax2);
        }
        if (Params.Has(p, "life"))
            pl.statLife = Math.Clamp(Params.Int(p, "life"), 1, pl.statLifeMax2);
        // mana_max: the base max mana (Mana Crystals, +20 each from 20, max 9); mana: the mana now.
        if (Params.Has(p, "mana_max"))
        {
            pl.ConsumedManaCrystals = Math.Clamp((Params.Int(p, "mana_max") - 20) / 20, 0, Player.ManaCrystalMax);
            pl.statManaMax = 20 + 20 * pl.ConsumedManaCrystals;
            pl.statManaMax2 = pl.statManaMax;
            pl.statMana = Math.Min(pl.statMana, pl.statManaMax2);
        }
        if (Params.Has(p, "mana"))
            pl.statMana = Math.Clamp(Params.Int(p, "mana"), 0, pl.statManaMax2);
        if (Params.Bool(p, "clear_buffs", false))
        {
            for (int i = 0; i < pl.buffType.Length; i++)
                if (pl.buffType[i] > 0) pl.DelBuff(i--);
            pl.potionDelay = 0; // Potion Sickness's own clock: it outlived the buff (a quick-heal test then saw "sick")
        }

        if (day is { } dd)
        {
            Main.dayTime = dd;
            Main.time = time;
            // A set clock is a plain day/night: a Blood Moon rolled at an earlier dusk (Clowns' bombs) or an Eclipse
            // kept going through later benchmark rounds and made them incomparable.
            Main.bloodMoon = Main.eclipse = false;
        }
        foreach (var (spec, type) in buffTypes)
        {
            pl.AddBuff(type, spec.Seconds * 60);
            if (type == Terraria.ID.BuffID.PotionSickness) pl.potionDelay = Math.Max(pl.potionDelay, spec.Seconds * 60);
        }
        if (god is { } gd) DevGodPlayer.Set(gd);
        if (noSpawns is { } ns) DevSpawnControl.NoSpawns = ns;
        if (hardmode is { } hm) Main.hardMode = hm;
        if (anglerQuest is { } aq)
        {
            Main.anglerQuest = aq;
            Main.anglerQuestFinished = false;
            Main.anglerWhoFinishedToday.Clear();
        }
        if (invasion == "none")
        {
            Main.invasionType = 0;
            Main.invasionSize = 0;
            Main.invasionDelay = 0;
        }
        else if (invasion != null)
        {
            Main.invasionType = 0;
            Main.invasionSize = 0;
            bool martians = invasion is "martians" or "martian madness";
            Main.StartInvasion(martians ? Terraria.ID.InvasionID.MartianMadness
                : invasion is "pirates" or "pirate invasion" ? Terraria.ID.InvasionID.PirateInvasion : Terraria.ID.InvasionID.GoblinArmy);
            if (invasionSize is { } isz) Main.invasionSize = Main.invasionSizeStart = Main.invasionProgressMax = isz;
            Main.invasionDelay = 0;
            // Every invasion's centre drifts to the world spawn (Main.UpdateInvasion); its enemies spawn only within
            // ~187 tiles of it: scenes go above the spawn (anchor dx 0).
            Main.invasionX = Main.spawnTileX;
        }
        if (downedPlant is { } dp) NPC.downedPlantBoss = dp;
        if (downedGolem is { } dg) NPC.downedGolemBoss = dg;
        foreach (var (k, v) in downed) SetDowned(k, v);
        if (lunarEvent == true && !NPC.LunarApocalypseIsUp) WorldGen.TriggerLunarApocalypse();
        if (lunarEvent == false) EndLunarEvent();
        foreach (var (k, v) in shields) SetShield(k, v);

        var spawned = new List<object>();
        foreach (var (spec, type) in npcTypes)
        {
            int id = NPC.NewNPC(new Terraria.DataStructures.EntitySource_Misc("LlmPlayer dev_setup"), spec.X * 16 + 8, (spec.Y + 1) * 16, type);
            if (spec.Home && id < Main.maxNPCs && Main.npc[id].townNPC)
            {
                Main.npc[id].homeless = false;
                Main.npc[id].homeTileX = spec.X;
                Main.npc[id].homeTileY = spec.Y + 1;
                LlmPlayer.Safety.Protection.Refresh();
            }
            spawned.Add(new { Npc = Lang.GetNPCNameValue(type), Id = id < Main.maxNPCs ? id : -1 });
        }

        // falling_stars: [{x, y, vx?}]: a falling star (the projectile vanilla's star fall spawns) at tile (x,y), falling
        // at 12 px/tick (vx px/tick sideways, default 0); it lands and becomes a Fallen Star item (star-night tests).
        int stars = 0;
        if (Params.Has(p, "falling_stars") && p.GetProperty("falling_stars").ValueKind == JsonValueKind.Array)
            foreach (var e in p.GetProperty("falling_stars").EnumerateArray())
            {
                int sx0 = e.GetProperty("x").GetInt32(), sy0 = e.GetProperty("y").GetInt32();
                float vx = e.TryGetProperty("vx", out var v) ? v.GetSingle() : 0f;
                if (!WorldGen.InWorld(sx0, sy0, 10)) throw new CommandError(ErrorCodes.BadParams, $"falling_stars ({sx0},{sy0}) is outside the world");
                Projectile.NewProjectile(new Terraria.DataStructures.EntitySource_Misc("LlmPlayer dev_setup"), sx0 * 16 + 8, sy0 * 16 + 8,
                    vx, 12f, ProjectileID.FallingStar, 1000, 10f, Main.myPlayer);
                stars++;
            }

        // drop_items: [{name, count?, x, y}]: a dropped item lying at tile (x,y) (the feet row it rests on; it falls onto
        // the floor below if there is air), as a kill or a mined block leaves one (pickup tests).
        var dropped = new List<object>();
        if (Params.Has(p, "drop_items") && p.GetProperty("drop_items").ValueKind == JsonValueKind.Array)
            foreach (var e in p.GetProperty("drop_items").EnumerateArray())
            {
                int dx0 = e.GetProperty("x").GetInt32(), dy0 = e.GetProperty("y").GetInt32();
                string dn = e.GetProperty("name").GetString() ?? "";
                int dc = e.TryGetProperty("count", out var cv) ? cv.GetInt32() : 1;
                int dt = LlmPlayer.Observe.ItemLookup.TypeByName(dn);
                if (dt <= 0) throw new CommandError(ErrorCodes.BadParams, $"drop_items: unknown item {dn}");
                if (!WorldGen.InWorld(dx0, dy0, 10)) throw new CommandError(ErrorCodes.BadParams, $"drop_items ({dx0},{dy0}) is outside the world");
                int idx = Item.NewItem(new Terraria.DataStructures.EntitySource_Misc("LlmPlayer dev_setup"), dx0 * 16, dy0 * 16, 16, 16, dt, dc);
                if (idx >= 0 && idx < Main.maxItems)
                {
                    Main.item[idx].velocity = Vector2.Zero;
                    dropped.Add(new { Id = 1000 + idx, Name = Main.item[idx].Name, Main.item[idx].stack });
                }
            }

        var summoned = new List<object>();
        foreach (var (summon, types) in bossTypes) summoned.Add(Summon(pl, summon, types));
        object? ritualResult = null;
        if (ritual is { } rt)
        {
            if (!WorldGen.InWorld(rt.X, rt.Y, 20)) throw new CommandError(ErrorCodes.BadParams, $"cultist_ritual ({rt.X},{rt.Y}) is outside the world");
            var before = new HashSet<int>(Enumerable.Range(0, Main.maxNPCs).Where(i => Main.npc[i].active));
            // Its timers would otherwise hold a fresh ritual back for minutes; no invasion may run (none can during it).
            Terraria.GameContent.Events.CultistRitual.delay = 0;
            Terraria.GameContent.Events.CultistRitual.recheck = 0;
            Main.invasionType = 0;
            Main.invasionSize = 0;
            Terraria.GameContent.Events.CultistRitual.TrySpawning(rt.X, rt.Y);
            ritualResult = Enumerable.Range(0, Main.maxNPCs).Where(i => Main.npc[i].active && !before.Contains(i))
                .Select(i => (object)new { Id = i, Name = Main.npc[i].GivenOrTypeName, Type = Main.npc[i].type }).ToList();
        }

        var (sx, sy) = LlmPlayer.Observe.StateReader.StandingTile(pl);
        return new
        {
            Cancelled = cancelled,
            TilesChanged = changed,
            TilesFailed = failed.Count == 0 ? null : failed.Take(10).ToList(),
            HostilesCleared = cleared,
            Items = given,
            Worn = worn,
            Hook = hook,
            Spawned = spawned,
            Bosses = summoned,
            Ritual = ritualResult is List<object> { Count: 0 } || ritualResult == null && ritual != null
                ? (object)"nothing spawned: the ritual needs Skeletron and Golem down, no tablet anywhere (despawn the world's own), "
                  + "a floor under the spot and the player ~100+ tiles away" : ritualResult,
            Lunar = new { Up = NPC.LunarApocalypseIsUp, Solar = NPC.ShieldStrengthTowerSolar, Vortex = NPC.ShieldStrengthTowerVortex,
                        Nebula = NPC.ShieldStrengthTowerNebula, Stardust = NPC.ShieldStrengthTowerStardust,
                        CultistDown = NPC.downedAncientCultist, NPC.MoonLordCountdown },
            FallingStars = stars == 0 ? (int?)null : stars,
            Dropped = dropped.Count == 0 ? null : dropped,
            Buffs = buffTypes.Select(b => new { Name = Lang.GetBuffName(b.Type), b.Spec.Seconds }).ToList(),
            God = DevGodPlayer.On,
            Main.hardMode,
            Invasion = Main.invasionType > 0 ? new { Main.invasionType, Main.invasionSize, Main.invasionSizeStart, Main.invasionX } : null,
            Position = new { X = sx, Y = sy },
            Life = pl.statLife,
            // What fair vision sees: tiles across the world view (the window at the game zoom, or dev_setup screen).
            ViewTilesAcross = MathF.Round(Observe.Visibility.WorldViewPx.W / 16f, 1),
        };
    }

    /// <summary>Summon a boss as the game does (<see cref="SummonKind"/>): the same call its summon item / event makes,
    /// so it spawns where vanilla puts it (off screen) and runs its own AI from the start (worm segments, creepers ...).
    /// Reports which of its NPCs became active.</summary>
    private static object Summon(Player pl, BossSummon summon, List<int> types)
    {
        var before = new HashSet<int>(Enumerable.Range(0, Main.maxNPCs).Where(i => Main.npc[i].active));
        string? note = null;
        switch (summon.Kind)
        {
            case SummonKind.OnPlayer:
                foreach (int t in types)
                {
                    if (NPC.AnyNPCs(t)) { note = "already alive"; continue; }
                    NPC.SpawnOnPlayer(pl.whoAmI, t);
                }
                break;
            case SummonKind.Skeletron:
                if (Main.dayTime) note = "Skeletron is summoned at night (set time: midnight)";
                else NPC.SpawnSkeletron(pl.whoAmI);
                break;
            case SummonKind.WallOfFlesh:
                NPC.SpawnWOF(pl.position);
                break;
            case SummonKind.MoonLord:
                // The Celestial Sigil's call: the countdown starts; Moon Lord comes ~12 s later (not in this reply).
                if (NPC.AnyNPCs(NPCID.MoonLordCore) || NPC.MoonLordCountdown > 0) note = "already alive or counting down";
                else
                {
                    WorldGen.StartImpendingDoom(720);
                    note = "countdown started (Moon Lord appears in ~12 s)";
                }
                break;
        }
        var spawned = Enumerable.Range(0, Main.maxNPCs)
            .Where(i => Main.npc[i].active && !before.Contains(i) && types.Contains(Main.npc[i].type))
            .Select(i => new { Id = i, Name = Main.npc[i].GivenOrTypeName, Main.npc[i].life })
            .ToList();
        if (spawned.Count == 0 && note == null) note = "nothing spawned (the game's own conditions refused it)";
        return new { Boss = summon.Display, Spawned = spawned, Note = note };
    }

    private static void SetDowned(string key, bool v)
    {
        switch (key)
        {
            case "skeletron": NPC.downedBoss3 = v; break;
            case "plantera": NPC.downedPlantBoss = v; break;
            case "golem": NPC.downedGolemBoss = v; break;
            case "cultist": NPC.downedAncientCultist = v; break;
            case "solar": NPC.downedTowerSolar = v; break;
            case "vortex": NPC.downedTowerVortex = v; break;
            case "nebula": NPC.downedTowerNebula = v; break;
            case "stardust": NPC.downedTowerStardust = v; break;
            case "moonlord": NPC.downedMoonlord = v; break;
        }
    }

    /// <summary>A pillar's shield: kills left (the event counts down from <c>NPC.ShieldStrengthTowerMax</c>); the event
    /// is marked up and that pillar active, so its zone spawns celestial enemies and kills count.</summary>
    private static void SetShield(string key, int v)
    {
        NPC.LunarApocalypseIsUp = true;
        switch (key)
        {
            case "solar": NPC.ShieldStrengthTowerSolar = v; NPC.TowerActiveSolar = true; break;
            case "vortex": NPC.ShieldStrengthTowerVortex = v; NPC.TowerActiveVortex = true; break;
            case "nebula": NPC.ShieldStrengthTowerNebula = v; NPC.TowerActiveNebula = true; break;
            case "stardust": NPC.ShieldStrengthTowerStardust = v; NPC.TowerActiveStardust = true; break;
        }
    }

    /// <summary>End the Lunar Events in this throwaway world: flags off, pillars and their enemies gone.</summary>
    private static void EndLunarEvent()
    {
        NPC.LunarApocalypseIsUp = false;
        NPC.TowerActiveSolar = NPC.TowerActiveVortex = NPC.TowerActiveNebula = NPC.TowerActiveStardust = false;
        NPC.ShieldStrengthTowerSolar = NPC.ShieldStrengthTowerVortex = NPC.ShieldStrengthTowerNebula = NPC.ShieldStrengthTowerStardust = 0;
        NPC.MoonLordCountdown = 0;
        foreach (var n in Main.npc)
            if (n.active && n.type is NPCID.LunarTowerSolar or NPCID.LunarTowerVortex or NPCID.LunarTowerNebula or NPCID.LunarTowerStardust
                    or >= NPCID.MoonLordHead and <= NPCID.MoonLordLeechBlob)
                n.active = false;
    }

    /// <summary>Armour into slots 0-2 (by the piece it is), accessories into 3-9 in order; the rest are emptied.</summary>
    private static object Wear(Player pl, List<int> types, List<int> prefixes)
    {
        for (int i = 0; i < 10; i++) pl.armor[i].TurnToAir();
        int acc = 3;
        var names = new List<string>();
        for (int k = 0; k < types.Count; k++)
        {
            var it = new Item(types[k]);
            if (prefixes[k] > 0 && !it.Prefix(prefixes[k]))
                throw new CommandError(ErrorCodes.BadParams, $"wear: {it.Name} can't have the prefix {Lang.prefix[prefixes[k]].Value}");
            int slot = it.headSlot >= 0 ? 0 : it.bodySlot >= 0 ? 1 : it.legSlot >= 0 ? 2 : it.accessory ? acc++ : -1;
            if (slot < 0 || slot > 9) throw new CommandError(ErrorCodes.BadParams, $"wear: {it.Name} is not armour or an accessory (or too many accessories)");
            // Classic has 5 accessory slots (6th: Demon Heart/Expert, 7th: Master): an item in a locked slot does nothing.
            if (!pl.IsItemSlotUnlockedAndUsable(slot)) throw new CommandError(ErrorCodes.BadParams, $"wear: no free accessory slot for {it.Name} (accessory slot {slot - 2} is locked here: Classic has 5; drop one)");
            pl.armor[slot] = it;
            names.Add(it.Name);
        }
        return names;
    }

    private static int PrefixType(string name)
    {
        for (int i = 1; i < PrefixLoader.PrefixCount; i++)
            if (string.Equals(Lang.prefix[i].Value, name, StringComparison.OrdinalIgnoreCase)) return i;
        throw new CommandError(ErrorCodes.BadParams, $"no prefix named '{name}'");
    }

    private static int BuffType(string name)
    {
        if (BuffID.Search.TryGetId(name.Replace(" ", ""), out int id)) return id;
        for (int i = 1; i < BuffLoader.BuffCount; i++)
            if (string.Equals(Lang.GetBuffName(i), name, StringComparison.OrdinalIgnoreCase)) return i;
        throw new CommandError(ErrorCodes.BadParams, $"no buff named '{name}'");
    }

    private static int Apply(TileOp op, int tileType, List<string> failed)
    {
        int n = 0;
        // Trees and cacti grow upward: each piece needs the one below it, so they are placed bottom-up, and a piece
        // vanilla's PlaceTile refuses (a tree trunk isn't placeable) is set directly (benchmark terrain: explore over
        // trees and cacti). Sand/silt/slush too: placed top-down each block fell as the one under it was replaced.
        bool stacked = op.Kind == TileOpKind.Tile && (tileType is TileID.Trees or TileID.Cactus || TileID.Sets.Falling[tileType]);
        for (int x = op.X1; x <= op.X2; x++)
        for (int yi = op.Y1; yi <= op.Y2; yi++)
        {
            int y = stacked ? op.Y2 - (yi - op.Y1) : yi;
            var t = Main.tile[x, y];
            switch (op.Kind)
            {
                case TileOpKind.Clear:
                    t.ClearEverything();
                    n++;
                    break;
                case TileOpKind.Wall:
                    // A background wall (e.g. EbonstoneUnsafe in a corruption chasm): it keeps sunlight out, so the
                    // inside stays dark (Unknown to fair vision) as in a real chasm.
                    t.WallType = (ushort)tileType;
                    n++;
                    break;
                case TileOpKind.Liquid:
                    if (t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType]) WorldGen.KillTile(x, y, noItem: true);
                    t.LiquidType = op.Name switch { "lava" => LiquidID.Lava, "honey" => LiquidID.Honey, "shimmer" => LiquidID.Shimmer, _ => LiquidID.Water };
                    t.LiquidAmount = 255;
                    Liquid.AddWater(x, y);
                    n++;
                    break;
                case TileOpKind.Tile when tileType == TileID.Heart:
                    // Life Crystal: a 2x2 object, (x,y) = its bottom-left tile. Set the four tiles' frames directly
                    // (deterministic; WorldGen's placement rules for it are world-gen rules).
                    for (int dx = 0; dx < 2; dx++)
                    for (int dy = 0; dy < 2; dy++)
                    {
                        var h = Main.tile[x + dx, y - 1 + dy];
                        h.ClearTile();
                        h.HasTile = true;
                        h.TileType = TileID.Heart;
                        h.TileFrameX = (short)(dx * 18);
                        h.TileFrameY = (short)(dy * 18);
                    }
                    n += 4;
                    break;
                case TileOpKind.Wire:
                    t.RedWire = true;
                    n++;
                    break;
                case TileOpKind.Tile when tileType == TileID.ClosedDoor && op.Style >= 0:
                    // A closed door (1x3, (x,y) = its middle tile) set by frame: style 11 is the locked Lihzahrd Door,
                    // which vanilla's placement refuses (no item places it locked).
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        var d = Main.tile[x, y + dy];
                        d.ClearTile();
                        d.HasTile = true;
                        d.TileType = TileID.ClosedDoor;
                        d.TileFrameX = 0;
                        d.TileFrameY = (short)(op.Style * 54 + (dy + 1) * 18);
                    }
                    n += 3;
                    break;
                case TileOpKind.Tile when tileType is TileID.Traps or TileID.PressurePlates:
                    // Traps (dart, super dart, flame, spiky ball, spear) and pressure plates keep their kind in frameY
                    // (style * 18); a trap's frameX 0 faces left, 18 right.
                    t.ClearTile();
                    t.HasTile = true;
                    t.TileType = (ushort)tileType;
                    t.TileFrameY = (short)(Math.Max(0, op.Style) * 18);
                    t.TileFrameX = (short)(tileType == TileID.Traps && op.Dir > 0 ? 18 : 0);
                    n++;
                    break;
                case TileOpKind.Tile when op.Style >= 0 && Main.tileFrameImportant[tileType] && TileObjectSize(tileType) == 1:
                    // A styled 1x1 object (herbs: ImmatureHerbs / MatureHerbs / BloomingHerbs, style = herb kind,
                    // 5 = Fireblossom): set the frame directly, vanilla's herb placement is a world-gen/seed rule.
                    t.ClearTile();
                    t.HasTile = true;
                    t.TileType = (ushort)tileType;
                    t.TileFrameX = (short)(op.Style * 18);
                    t.TileFrameY = 0;
                    n++;
                    break;
                default:
                    if (t.HasTile && t.TileType != tileType) WorldGen.KillTile(x, y, noItem: true);
                    if (!t.HasTile) WorldGen.PlaceTile(x, y, tileType, mute: true, forced: true, style: Math.Max(0, op.Style));
                    if (!Main.tile[x, y].HasTile && (stacked || (Main.tileSolid[tileType] && !Main.tileFrameImportant[tileType])))
                    {
                        // Grass (JungleGrass for a jungle biome, ...) can't be "placed", only grown on dirt/mud: set it.
                        var g = Main.tile[x, y];
                        g.HasTile = true;
                        g.TileType = (ushort)tileType;
                    }
                    if (Main.tile[x, y].HasTile) n++;
                    else failed.Add($"{op.Name} at ({x},{y})");
                    break;
            }
        }
        if (op.Wire && op.Kind != TileOpKind.Wire)
            for (int x = op.X1; x <= op.X2; x++)
            for (int y = op.Y1; y <= op.Y2; y++)
            {
                var wt = Main.tile[x, y];
                wt.RedWire = true;
            }
        if (op.Kind == TileOpKind.Wire) return n;
        WorldGen.RangeFrame(op.X1 - 1, op.Y1 - 1, op.X2 + 1, op.Y2 + 1);
        // Shapes after framing (framing doesn't reshape blocks, but set them last anyway).
        if (op.Kind == TileOpKind.Tile && (op.Slope != Core.Grid.TileSlope.None || op.Half))
            for (int x = op.X1; x <= op.X2; x++)
            for (int y = op.Y1; y <= op.Y2; y++)
            {
                var t = Main.tile[x, y];
                if (!t.HasTile) continue;
                t.IsHalfBlock = op.Half;
                t.Slope = (Terraria.ID.SlopeType)(byte)op.Slope;
            }
        return n;
    }

    /// <summary>1 for 1x1 tiles (herbs), else the object's width x height (TileObjectData).</summary>
    private static int TileObjectSize(int type)
    {
        var d = Terraria.ObjectData.TileObjectData.GetTileData(type, 0);
        return d == null ? 1 : d.Width * d.Height;
    }

    /// <summary>Ammo (arrows, bullets, gel…) into the ammo slots 54-57 when one is free, everything else into 0-49.</summary>
    private static object Give(Player pl, int type, int count)
    {
        var item = new Item(type, count);
        bool ammo = item.ammo != AmmoID.None && item.createTile < 0 && item.useStyle == ItemUseStyleID.None;
        int slot = -1;
        if (ammo)
            for (int i = 54; i < 58 && slot < 0; i++)
                if (pl.inventory[i].IsAir) slot = i;
        for (int i = 0; i < 50 && slot < 0; i++)
            if (pl.inventory[i].IsAir) slot = i;
        if (slot < 0) throw new CommandError("inventory_full", $"no free slot for {item.Name}");
        pl.inventory[slot] = item;
        return new { item.Name, Count = item.stack, Slot = slot };
    }

    private static int WallType(string name)
    {
        if (WallID.Search.TryGetId(name.Replace(" ", ""), out int id)) return id;
        throw new CommandError(ErrorCodes.BadParams, $"no wall named '{name}'");
    }

    private static int ItemType(string name)
    {
        if (ItemID.Search.TryGetId(name.Replace(" ", ""), out int id)) return id;
        for (int i = 1; i < ItemLoader.ItemCount; i++)
            if (string.Equals(Lang.GetItemNameValue(i), name, StringComparison.OrdinalIgnoreCase)) return i;
        throw new CommandError(ErrorCodes.BadParams, $"no item named '{name}'");
    }

    private static int NpcType(string name)
    {
        if (NPCID.Search.TryGetId(name.Replace(" ", ""), out int id)) return id;
        for (int i = 1; i < NPCLoader.NPCCount; i++)
            if (string.Equals(Lang.GetNPCNameValue(i), name, StringComparison.OrdinalIgnoreCase)) return i;
        throw new CommandError(ErrorCodes.BadParams, $"no NPC named '{name}'");
    }

    /// <summary>Internal tile names (TileID: "Stone", "Dirt", "Platforms", "Heart" = Life Crystal, "PressurePlates", "Torches", "WoodBlock").
/// Heart is placed once per rectangle tile as its bottom-left corner: give it a single point.</summary>
    private static int TileType(string name)
    {
        if (TileID.Search.TryGetId(name.Replace(" ", ""), out int id)) return id;
        if (string.Equals(name, "Life Crystal", StringComparison.OrdinalIgnoreCase)) return TileID.Heart;
        throw new CommandError(ErrorCodes.BadParams, $"no tile named '{name}' (use TileID names, e.g. Stone, Dirt, Platforms, Heart, PressurePlates)");
    }
}
