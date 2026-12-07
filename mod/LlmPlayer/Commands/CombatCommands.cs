using LlmPlayer.Core.Control;
using System.Text.Json;
using LlmPlayer.Bridge;
using LlmPlayer.Config;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Inventory;
using LlmPlayer.Observe;
using LlmPlayer.Tasks;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Commands;

/// <summary>attack, wait (tasks) and set_reflexes (instant). All actions.</summary>
[CommandGroup]
public static class CombatCommands
{
    public static void Register()
    {
        CommandRouter.Register("attack", p =>
        {
            var player = Main.LocalPlayer;
            bool all = IsAll(p);
            float radius = Params.Float(p, "radius", DefaultAllRadius);
            if (!float.IsFinite(radius) || radius < 1f || radius > EntityReader.DefaultRadius)
                throw new CommandError(ErrorCodes.BadParams, $"radius must be between 1 and {EntityReader.DefaultRadius}");
            float retreat = Params.Float(p, "retreat_below", 0.3f);
            if (!float.IsFinite(retreat) || retreat < 0f || retreat >= 1f)
                throw new CommandError(ErrorCodes.BadParams, "retreat_below must be >= 0 and < 1 (0 = never retreat)");
            float? healBelow = null;
            if (Params.Has(p, "heal_below"))
            {
                float hb = Params.Float(p, "heal_below");
                if (!float.IsFinite(hb) || hb < 0f || hb >= 1f)
                    throw new CommandError(ErrorCodes.BadParams, "heal_below must be >= 0 and < 1");
                healBelow = hb;
            }
            bool killMinions = Params.Bool(p, "kill_minions", false);
            bool dodgeShots = Params.Bool(p, "dodge_projectiles", true);
            ArenaBounds? arena = ParseArena(p);
            // weapons: an ordered list [{weapon, ammo?}, ...] used one after the other (each until it is gone or out of
            // its ammo), instead of weapon/ammo.
            var list = ResolveWeaponList(player, p);
            var chosen = list?[0].Weapon ?? ResolveWeapon(player, p);
            var ammo = list != null ? list[0].Ammo : ResolveAmmo(player, p, chosen);
            var strategy = AttackStrategy.Auto;
            if (Params.StringOrNull(p, "strategy") is { } sName && !Strategies.TryParse(sName, out strategy))
                throw new CommandError(ErrorCodes.BadParams, $"strategy must be one of {string.Join(", ", Strategies.Names)}");
            float? keep = null;
            if (Params.Has(p, "keep_distance"))
            {
                float kd = Params.Float(p, "keep_distance");
                if (!float.IsFinite(kd) || kd < Strategies.MinKeepTiles || kd > Strategies.MaxKeepTiles)
                    throw new CommandError(ErrorCodes.BadParams, $"keep_distance must be {Strategies.MinKeepTiles:0}..{Strategies.MaxKeepTiles:0} tiles");
                keep = kd;
            }
            var targetPart = TargetPart.Main;
            if (Params.StringOrNull(p, "target_part") is { } tp && !TargetParts.TryParse(tp, out targetPart))
                throw new CommandError(ErrorCodes.BadParams, $"target_part must be one of {string.Join(", ", TargetParts.Names)}");
            bool fallback = Params.Bool(p, "fallback", true);
            if (chosen != null && CombatKit.Candidate(player, CombatKit.Locate(player, chosen)) is { } cc
                && Strategies.CheckWeapon(strategy, cc.Style, chosen.Name) is { } mismatch)
                throw new CommandError(ErrorCodes.BadParams, mismatch);
            // target "pillar": the nearest Celestial Pillar (their map icons show where they are): its enemies until the
            // shield drops, then the pillar.
            NPC? pillar = IsWord(p, "pillar") ? NearestPillar(player) ?? throw new CommandError(ErrorCodes.NotVisible,
                "no Celestial Pillar is up (they appear when the Lunatic Cultist dies)") : null;
            var npc = pillar ?? (all ? Nearest(player, radius) : ResolveTarget(p, player));
            // Re-issued without arena (e.g. after a restart): the arena last given for this boss.
            (arena, bool arenaReused) = AttackTask.Arenas.Resolve(npc.whoAmI, npc.type, EntityReader.IsBoss(npc), arena);
            var weapon = chosen ?? CombatKit.BestWeapon(player, npc.defense, Strategies.RequiredStyle(strategy), ammo?.ammo ?? 0)?.Item
                ?? throw new CommandError(ErrorCodes.MissingItem, "no usable weapon (need a damaging item with its ammo/mana)");
            var loadout = list != null ? new WeaponLoadout(list, fallback, strategy) : new WeaponLoadout(chosen, ammo, fallback, strategy);
            var task = new AttackTask(npc, all, radius, retreat, arena, killMinions, healBelow, loadout, keep, targetPart, dodgeShots, pillar);
            TaskHost.Start(task);
            return new
            {
                Started = true,
                Task = task.Name,
                Target = new { Id = npc.whoAmI, Name = npc.GivenOrTypeName },
                All = all,
                Weapon = weapon.Name,
                WeaponChoice = list != null ? "list" : chosen != null ? "chosen" : "auto",
                Weapons = list?.Select(e => e.Weapon.Name + (e.Ammo != null ? " + " + e.Ammo.Name : "")).ToArray(),
                Ammo = ammo?.Name ?? (weapon.useAmmo > 0 ? player.ChooseAmmo(weapon)?.Name : null),
                Strategy = Strategies.Name(strategy),
                KeepDistance = strategy is AttackStrategy.Kite or AttackStrategy.FleeAndShoot or AttackStrategy.FlyKite ? Strategies.Keep(keep) : (float?)null,
                Fallback = fallback,
                TargetPart = targetPart != TargetPart.Main ? TargetParts.Name(targetPart) : null,
                Boss = EntityReader.IsBoss(npc) ? true : (bool?)null,
                // A boss that is alive but not on screen yet (just summoned): the fight stands ready and waits for it.
                Waiting = EntityReader.IsBoss(npc) && pillar == null && !BossInSight(npc)
                    ? npc.type == NPCID.WallofFlesh
                        ? "Wall of Flesh is alive but not in view: going by where it was last seen (it comes at you); never seen yet: standing ready until it shows up"
                        : $"{npc.GivenOrTypeName} is alive but not in view yet: standing ready (dodging what is in view), the fight starts when it shows up; fails after {AttackTask.AwaitBossTicks / 60} s without it" : null,
                Pillar = pillar != null && PillarRules.PillarOf(pillar.type) is { } pk
                    ? new { Name = PillarRules.Name(pk), ShieldKillsLeft = AttackTask.PillarShield(pk), X = (int)(pillar.Center.X / 16f), Y = (int)(pillar.Center.Y / 16f) } : null,
                Arena = arena is { } a ? new { a.X1, a.X2 } : null,
                ArenaNote = arenaReused ? $"no arena given: reusing the last one given for this {npc.GivenOrTypeName} fight (x{arena!.Value.X1}-{arena.Value.X2}); pass arena to change it" : null,
            };
        }, isAction: true);

        CommandRouter.Register("wait", p =>
        {
            float seconds = Params.Float(p, "seconds");
            if (!float.IsFinite(seconds) || seconds <= 0 || seconds > WaitTask.MaxSeconds)
                throw new CommandError(ErrorCodes.BadParams, $"seconds must be > 0 and <= {WaitTask.MaxSeconds:0}");
            // A client's wait right after a respawn (its calls are seconds slow) would stop the on_respawn plan: leave it running.
            if (!PlanRunner.Dispatching && PlanRunner.Active is { Running: true, IsRespawn: true })
                return new { Started = false, Task = (string?)null, Seconds = seconds,
                    Note = "the on_respawn plan is running: wait left it running (wait_for_task waits for it; cancel_plan stops it)" };
            // A use (a Sigil, a potion) ends within a second or two: a wait sent right after it cancelled it (instance 0 lost a Sigil use).
            if (!PlanRunner.Dispatching && TaskHost.Runner.CurrentTask is UseItemTask)
                return new { Started = false, Task = (string?)null, Seconds = seconds, Cancelled = (string?)null,
                    Note = "use_item is still running (it ends within a second or two): wait left it running; wait_for_task, then wait again" };
            string? cancelled = PlanRunner.Dispatching ? null : TaskHost.Runner.CurrentTask?.Name;
            var task = new WaitTask(seconds);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Seconds = seconds, Cancelled = cancelled,
                Note = cancelled != null ? $"this wait cancelled the running {cancelled} task" : null };
        }, isAction: true);

        CommandRouter.Register("set_reflexes", p =>
        {
            // Validate everything before changing anything (unknown keys: CommandParams, before the handler).
            var pl = Main.LocalPlayer;
            bool hasWeapon = Params.Has(p, "weapon"), hasAmmo = Params.Has(p, "ammo");
            var defWeapon = hasWeapon ? ResolveWeapon(pl, p) : Reflexes.DefendWeapon;
            var defAmmo = hasAmmo ? ResolveAmmo(pl, p, defWeapon) : Reflexes.DefendAmmo;
            if (!hasAmmo && defAmmo != null && defWeapon != null && defWeapon.useAmmo != defAmmo.ammo) defAmmo = null; // new weapon, old ammo doesn't fit
            bool hasFallback = Params.Has(p, "fallback_weapon");
            var defFallback = hasFallback ? ResolveFallbackWeapon(pl, p) : Reflexes.DefendFallback;
            bool? autoDefend = Params.Has(p, "auto_defend") ? Params.Bool(p, "auto_defend") : null;
            bool? pause = Params.Has(p, "pause_when_idle") ? Params.Bool(p, "pause_when_idle") : null;
            int? reserve = Params.Has(p, "platform_reserve") ? Params.Int(p, "platform_reserve") : null;
            if (reserve is < 0 or > 9999) throw new CommandError(ErrorCodes.BadParams, "platform_reserve must be 0..9999");
            List<string>? trash = null;
            if (Params.Has(p, "trash_when_full"))
            {
                var v = p.GetProperty("trash_when_full");
                if (v.ValueKind != JsonValueKind.Array)
                    throw new CommandError(ErrorCodes.BadParams, "trash_when_full must be an array of item names ([] = never trash)");
                trash = new List<string>();
                foreach (var e in v.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(e.GetString()))
                        throw new CommandError(ErrorCodes.BadParams, $"trash_when_full: {e} is not an item name");
                    var name = e.GetString()!.Trim();
                    if (!FullInventory.Trashable(name))
                        throw new CommandError(ErrorCodes.BadParams, $"trash_when_full: {name} counts as valuable (bars, potions, gems, crystals, Demonite/Crimtane Ore…); list junk or common ores only");
                    if (!trash.Contains(name, StringComparer.OrdinalIgnoreCase)) trash.Add(name);
                }
            }
            var autoPickup = Params.Has(p, "auto_pickup") ? ParseAutoPickup(p.GetProperty("auto_pickup"), AutoPickup.Settings) : null;
            List<Item>? reserveAmmo = null;
            if (Params.Has(p, "reserve_ammo"))
            {
                var v = p.GetProperty("reserve_ammo");
                if (v.ValueKind != JsonValueKind.Array)
                    throw new CommandError(ErrorCodes.BadParams, "reserve_ammo must be an array of ammo names ([] = reserve nothing)");
                reserveAmmo = new List<Item>();
                foreach (var e in v.EnumerateArray())
                {
                    int type = e.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(e.GetString()) ? ItemLookup.TypeByName(e.GetString()!) : 0;
                    if (type <= 0) throw new CommandError(ErrorCodes.BadParams, $"reserve_ammo: {e} is not an item name");
                    var sample = ContentSamples.ItemsByType[type];
                    // Ammo, or a thrown weapon that is used up (Beenades, Grenades): auto-defend never fires / throws it.
                    if (sample.ammo <= 0 && !(sample.consumable && CombatKit.IsWeapon(sample)))
                        throw new CommandError(ErrorCodes.BadParams, $"reserve_ammo: {sample.Name} is neither ammo nor a thrown weapon");
                    reserveAmmo.Add(sample);
                }
            }
            var reservedNow = reserveAmmo?.Select(i => i.type).ToHashSet() ?? AmmoReserve.Types.ToHashSet();
            if (defAmmo != null && reservedNow.Contains(defAmmo.type))
                throw new CommandError(ErrorCodes.BadParams, $"{defAmmo.Name} is reserved (reserve_ammo): auto-defend never fires it; choose other ammo or unreserve it");
            float? threshold = null;
            if (Params.Has(p, "quick_heal_threshold"))
            {
                float t = Params.Float(p, "quick_heal_threshold");
                if (!float.IsFinite(t) || t < 0f || t > 1f)
                    throw new CommandError(ErrorCodes.BadParams, "quick_heal_threshold must be between 0 and 1");
                threshold = t;
            }

            // emergency_item: an item used by itself when life falls below emergency_below × max (after the quick-heal),
            // e.g. a Recall Potion; null or "" clears it. The LLM decides whether to set one.
            int? emergencyType = null;
            if (Params.Has(p, "emergency_item"))
            {
                var v = p.GetProperty("emergency_item");
                string? name = v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
                if (v.ValueKind != JsonValueKind.Null && v.ValueKind != JsonValueKind.String)
                    throw new CommandError(ErrorCodes.BadParams, "emergency_item must be an item name (e.g. \"Recall Potion\"), or \"\" to clear it");
                if (string.IsNullOrEmpty(name)) emergencyType = 0;
                else
                {
                    int type = ItemLookup.TypeByName(name);
                    if (type <= 0) throw new CommandError(ErrorCodes.BadParams, $"emergency_item: {name} is not an item name");
                    var sample = ContentSamples.ItemsByType[type];
                    if (sample.useStyle <= 0 || sample.createTile >= 0 || sample.createWall > 0 || sample.pick > 0 || sample.axe > 0 || sample.hammer > 0
                        || sample.damage > 0 || sample.ammo > 0 || LlmPlayer.Tasks.CombatKit.IsExplosive(sample.shoot))
                        throw new CommandError(ErrorCodes.BadParams, $"emergency_item: {sample.Name} is not an item that is simply used (a Recall Potion, a Magic Mirror, a potion)");
                    emergencyType = type;
                }
            }
            float? emergencyBelow = null;
            if (Params.Has(p, "emergency_below"))
            {
                float t = Params.Float(p, "emergency_below");
                if (!float.IsFinite(t) || t <= 0f || t >= 1f)
                    throw new CommandError(ErrorCodes.BadParams, "emergency_below must be above 0 and below 1 (a fraction of max life, e.g. 0.12)");
                emergencyBelow = t;
            }

            // keep_buffs: buff potions a reflex drinks again the moment their buff is gone (Reflexes.KeepBuffsTick); [] clears.
            List<int>? keepBuffs = null;
            if (Params.Has(p, "keep_buffs"))
            {
                var v = p.GetProperty("keep_buffs");
                if (v.ValueKind != JsonValueKind.Array) throw new CommandError(ErrorCodes.BadParams, "keep_buffs must be a list of buff potion names, e.g. [\"Endurance Potion\"], or [] to clear it");
                keepBuffs = new List<int>();
                foreach (var e in v.EnumerateArray())
                {
                    string name = e.ValueKind == JsonValueKind.String ? e.GetString()?.Trim() ?? "" : "";
                    int type = ItemLookup.TypeByName(name);
                    if (type <= 0) throw new CommandError(ErrorCodes.BadParams, $"keep_buffs: {name} is not an item name");
                    var sample = ContentSamples.ItemsByType[type];
                    if (sample.buffType <= 0 || sample.buffTime <= 0 || sample.healLife > 0 || !sample.consumable)
                        throw new CommandError(ErrorCodes.BadParams, $"keep_buffs: {sample.Name} is not a buff potion");
                    if (!keepBuffs.Contains(type)) keepBuffs.Add(type);
                }
            }

            // on_respawn: [{method, params}] run by the mod right after a respawn (a run_plan started by the respawn,
            // PlanRunner); [] clears it.
            List<PlanStep>? plan = null;
            if (Params.Has(p, "on_respawn"))
            {
                plan = CommandPlan.ParseSteps(p.GetProperty("on_respawn"), "on_respawn", out var why, allowEmpty: true);
                if (plan == null) throw new CommandError(ErrorCodes.BadParams, why!);
            }

            // In memory only (the mod config file keeps the user's own defaults).
            var cfg = LlmConfig.Current;
            if (plan != null) PlanRunner.RespawnSteps = plan;
            if (autoDefend is { } a) cfg.AutoDefend = a;
            if (threshold is { } th) cfg.QuickHealThreshold = th;
            if (pause is { } pw) cfg.PauseWhenIdle = pw;
            if (reserve is { } pr) MoveToTask.DefaultPlatformReserve = pr;
            if (trash != null) InventorySpace.TrashWhenFull = trash;
            if (autoPickup != null) AutoPickup.Settings = autoPickup;
            if (hasWeapon || hasAmmo || hasFallback) Reflexes.SetDefendLoadout(pl, defWeapon, defAmmo, defFallback);
            if (reserveAmmo != null) AmmoReserve.Set(reserveAmmo);
            if (keepBuffs != null) Reflexes.SetKeepBuffs(keepBuffs);
            if (emergencyType != null || emergencyBelow != null)
                Reflexes.SetEmergency(emergencyType ?? Reflexes.EmergencyItemType, emergencyBelow ?? Reflexes.EmergencyBelow);
            string? emergencyName = Reflexes.EmergencyItemName;
            int emergencyHave = emergencyName == null ? 0 : pl.inventory.Take(50).Where(i => !i.IsAir && i.type == Reflexes.EmergencyItemType).Sum(i => i.stack);
            bool sp = Main.netMode == NetmodeID.SinglePlayer;
            return new
            {
                AutoDefend = cfg.AutoDefend,
                Weapon = Reflexes.DefendWeapon?.Name ?? "auto",
                Ammo = Reflexes.DefendAmmo?.Name ?? "auto",
                FallbackWeapon = Reflexes.DefendFallback?.Name ?? "auto",
                ReserveAmmo = AmmoReserve.Names,
                QuickHealThreshold = cfg.QuickHealThreshold,
                PauseWhenIdle = cfg.PauseWhenIdle,
                PlatformReserve = MoveToTask.DefaultPlatformReserve,
                TrashWhenFull = InventorySpace.TrashWhenFull,
                AutoPickup = new
                {
                    AutoPickup.Settings.Enabled, AutoPickup.Settings.Radius, MaxDetourS = AutoPickup.Settings.MaxDetourSeconds,
                    Always = AutoPickup.Settings.AlwaysList, Never = AutoPickup.Settings.NeverList, AutoPickup.Settings.MinValue,
                    Note = AutoPickup.Settings.Enabled && !AutoPickup.Settings.Active ? "enabled but nothing to fetch: add names/categories to always (or a min_value)" : null,
                },
                EmergencyItem = emergencyName == null ? null : new
                {
                    Item = emergencyName, Below = Reflexes.EmergencyBelow, InInventory = emergencyHave,
                    Note = emergencyHave == 0 ? $"no {emergencyName} in the inventory: nothing will be used"
                        : $"used by itself when life falls below {Reflexes.EmergencyBelow:P0} of max (after the quick-heal), or earlier when no quick-heal can help and 2 of the biggest recent hits would kill, once per emergency; teleports are refused while Horrified or with Queen Bee alive; a use cancels the running task and plan",
                },
                KeepBuffs = Reflexes.KeepBuffTypes.Select(t => new { Item = Lang.GetItemNameValue(t), InInventory = pl.inventory.Take(50).Where(i => i.type == t).Sum(i => i.stack) }).ToArray(),
                OnRespawn = PlanRunner.RespawnSteps.Select(x => x.Method).ToArray(),
                NoWeapon = Reflexes.NoWeaponNote(pl),
                Note = cfg.PauseWhenIdle && !sp ? "pause_when_idle only works in singleplayer" : null,
            };
        }, isAction: true);
    }

    private const float DefaultAllRadius = 25f;

    /// <summary>set_reflexes auto_pickup: {enabled?, radius?, max_detour_s?, always?, never?, min_value?}; omitted fields
    /// keep their value.</summary>
    private static AutoPickupSettings ParseAutoPickup(JsonElement v, AutoPickupSettings cur)
    {
        if (v.ValueKind != JsonValueKind.Object) throw new CommandError(ErrorCodes.BadParams, "auto_pickup must be an object {enabled, radius, max_detour_s, always, never, min_value}");
        var s = cur;
        if (Params.Has(v, "enabled")) s = s with { Enabled = Params.Bool(v, "enabled") };
        if (Params.Has(v, "radius"))
        {
            int r = Params.Int(v, "radius");
            if (r < 1 || r > AutoPickupSettings.MaxRadius) throw new CommandError(ErrorCodes.BadParams, $"auto_pickup.radius must be 1..{AutoPickupSettings.MaxRadius}");
            s = s with { Radius = r };
        }
        if (Params.Has(v, "max_detour_s"))
        {
            double d = Params.Float(v, "max_detour_s");
            if (!double.IsFinite(d) || d <= 0 || d > AutoPickupSettings.MaxDetourLimit)
                throw new CommandError(ErrorCodes.BadParams, $"auto_pickup.max_detour_s must be > 0 and <= {AutoPickupSettings.MaxDetourLimit}");
            s = s with { MaxDetourSeconds = d };
        }
        if (Params.Has(v, "min_value"))
        {
            var mv = v.GetProperty("min_value");
            if (mv.ValueKind == JsonValueKind.Null) s = s with { MinValue = null };
            else if (mv.ValueKind == JsonValueKind.Number && mv.TryGetInt64(out long c) && c >= 0) s = s with { MinValue = c == 0 ? null : c };
            else throw new CommandError(ErrorCodes.BadParams, "auto_pickup.min_value must be copper >= 0 (0 or null = off)");
        }
        if (Params.Has(v, "always")) s = s with { Always = NameList(v.GetProperty("always"), "auto_pickup.always") };
        if (Params.Has(v, "never")) s = s with { Never = NameList(v.GetProperty("never"), "auto_pickup.never") };
        return s;
    }

    private static List<string> NameList(JsonElement v, string what)
    {
        if (v.ValueKind != JsonValueKind.Array) throw new CommandError(ErrorCodes.BadParams, $"{what} must be an array of item names or categories");
        var list = new List<string>();
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(e.GetString()))
                throw new CommandError(ErrorCodes.BadParams, $"{what}: {e} is not an item name");
            var n = e.GetString()!.Trim();
            if (!list.Contains(n, StringComparer.OrdinalIgnoreCase)) list.Add(n);
        }
        return list;
    }

    /// <summary>Optional <c>weapon</c>: an item name or inventory slot (0-57); "auto" or absent = null (best weapon).
    /// Must be a weapon the AI may use, with ammo to fire.</summary>
    private static Item? ResolveWeapon(Player pl, JsonElement p)
    {
        if (ItemParam(p, "weapon") is not { } q) return null;
        var it = pl.inventory[ItemLookup.FindSlot(pl, q)];
        if (!CombatKit.IsWeapon(it))
            throw new CommandError(ErrorCodes.BadParams,
                $"{it.Name} is not a weapon the AI may use (tools, ammo, placeables, potions, summon staves, sentries and explosives don't count)");
        if (it.useAmmo > 0)
        {
            if (!pl.HasAmmo(it))
                throw new CommandError(ErrorCodes.MissingItem, $"{it.Name} has no {CombatKit.AmmoClassName(it.useAmmo)} to fire");
            if (pl.ChooseAmmo(it) is { } next && CombatKit.IsExplosive(next.shoot))
                throw new CommandError(ErrorCodes.BadParams, $"{it.Name} would fire explosive {next.Name} (can break your tiles); not allowed");
        }
        return it;
    }

    /// <summary>attack <c>weapons</c>: [{weapon, ammo?}, ...] (1-6 entries, each checked like weapon/ammo; an entry whose
    /// weapon is missing is refused). Null when absent; refused together with weapon / ammo.</summary>
    private static List<(Item Weapon, Item? Ammo)>? ResolveWeaponList(Player pl, JsonElement p)
    {
        if (!Params.Has(p, "weapons")) return null;
        var arr = p.GetProperty("weapons");
        if (arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() is < 1 or > 6)
            throw new CommandError(ErrorCodes.BadParams, "weapons must be a list of 1-6 {weapon, ammo?} entries");
        if (Params.Has(p, "weapon") || Params.Has(p, "ammo"))
            throw new CommandError(ErrorCodes.BadParams, "give either weapons (a list) or weapon/ammo, not both");
        var list = new List<(Item, Item?)>();
        int i = 0;
        foreach (var e in arr.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || ItemParam(e, "weapon") == null)
                throw new CommandError(ErrorCodes.BadParams, $"weapons[{i}] needs a weapon");
            try
            {
                var w = ResolveWeapon(pl, e)!;
                list.Add((w, ResolveAmmo(pl, e, w)));
            }
            catch (CommandError ce) { throw new CommandError(ce.Code, $"weapons[{i}]: {ce.Message}"); }
            i++;
        }
        return list;
    }

    /// <summary>set_reflexes <c>fallback_weapon</c>: any weapon the AI may use (it needn't be usable right now: it is used
    /// only while usable); "auto" = null (the best melee weapon).</summary>
    private static Item? ResolveFallbackWeapon(Player pl, JsonElement p)
    {
        if (ItemParam(p, "fallback_weapon") is not { } q) return null;
        var it = pl.inventory[ItemLookup.FindSlot(pl, q)];
        if (!CombatKit.IsWeapon(it))
            throw new CommandError(ErrorCodes.BadParams,
                $"fallback_weapon: {it.Name} is not a weapon the AI may use (tools, ammo, placeables, potions, summon staves, sentries and explosives don't count)");
        return it;
    }

    /// <summary>Optional <c>ammo</c>: an item name or slot; "auto" or absent = null (vanilla's order). Must be ammo that
    /// fits <paramref name="weapon"/> (or, without one, that some weapon in the inventory fires) and not explosive.</summary>
    private static Item? ResolveAmmo(Player pl, JsonElement p, Item? weapon)
    {
        if (ItemParam(p, "ammo") is not { } q) return null;
        var it = pl.inventory[ItemLookup.FindSlot(pl, q)];
        if (it.ammo <= 0) throw new CommandError(ErrorCodes.BadParams, $"{it.Name} is not ammo");
        if (CombatKit.IsExplosive(it.shoot))
            throw new CommandError(ErrorCodes.BadParams, $"{it.Name} is explosive (can break your tiles); not allowed");
        string cls = CombatKit.AmmoClassName(it.ammo) ?? "ammo";
        if (weapon != null)
        {
            if (weapon.useAmmo != it.ammo)
                throw new CommandError(ErrorCodes.BadParams, weapon.useAmmo > 0
                    ? $"{it.Name} ({cls}) doesn't fit {weapon.Name}, which fires {CombatKit.AmmoClassName(weapon.useAmmo)}"
                    : $"{weapon.Name} uses no ammo");
            return it;
        }
        for (int i = 0; i < 58; i++)
            if (CombatKit.IsWeapon(pl.inventory[i]) && pl.inventory[i].useAmmo == it.ammo) return it;
        throw new CommandError(ErrorCodes.BadParams, $"no weapon in the inventory fires {it.Name} ({cls})");
    }

    /// <summary>A string or integer item param; null when absent or "auto".</summary>
    private static string? ItemParam(JsonElement p, string name)
    {
        if (!Params.Has(p, name)) return null;
        var e = p.GetProperty(name);
        string? q = e.ValueKind switch
        {
            JsonValueKind.Number => e.TryGetInt32(out int n) ? n.ToString() : null,
            JsonValueKind.String => e.GetString(),
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(q)) throw new CommandError(ErrorCodes.BadParams, $"{name} must be an item name or inventory slot (or \"auto\")");
        return string.Equals(q.Trim(), "auto", StringComparison.OrdinalIgnoreCase) ? null : q;
    }

    /// <summary>Optional <c>arena: {x1, x2}</c> (tile columns, any order, at least <see cref="ArenaBounds.MinWidth"/>
    /// wide, at most 3000: a Wall of Flesh bridge is 1000+).</summary>
    private static ArenaBounds? ParseArena(JsonElement p)
    {
        if (!Params.Has(p, "arena")) return null;
        var a = p.GetProperty("arena");
        if (a.ValueKind != JsonValueKind.Object) throw new CommandError(ErrorCodes.BadParams, "arena must be {x1, x2}");
        int x1 = Params.Int(a, "x1"), x2 = Params.Int(a, "x2");
        var b = ArenaBounds.Of(x1, x2);
        if (b.Width < ArenaBounds.MinWidth || b.Width > 3000)
            throw new CommandError(ErrorCodes.BadParams, $"arena must be {ArenaBounds.MinWidth}..3000 tiles wide");
        if (b.X1 < 0 || b.X2 >= Main.maxTilesX) throw new CommandError(ErrorCodes.BadParams, "arena is outside the world");
        return b;
    }

    /// <summary>The living boss to fight: the nearest one in sight (not a segment if a real boss exists), else one that
    /// is alive but not on screen yet (vanilla shows every boss's health bar, and get_state lists them: right after a
    /// summon item the boss is on its way; attack then waits for it, <see cref="AttackTask.AwaitBossTicks"/>). Among
    /// unseen ones the choice doesn't go by where they are (the player can't know).
    /// Null if no boss is alive.</summary>
    private static NPC? NearestBoss(Player player)
    {
        NPC? best = null;
        float bestD = float.MaxValue;
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0 || !EntityReader.IsBoss(n) || CultistRules.NeverShoot(n.type)) continue;
            // Golem's body (its head first), the rising Cultist, Moon Lord's core (its eyes first) and the shielded pillars
            // can't be hurt for a while, but they are the boss (LongBosses).
            if (!TargetRules.IsAttackable(CombatKit.Traits(n)) && !LongBosses.StaysTarget(n.type)) continue;
            // fair vision: a boss the player can see first (the Wall of Flesh: its screen-tall flesh on screen)
            // The Wall of Flesh too when it is off screen (its boss bar shows it is alive; seen in instance 0: every weapon
            // switch while it was just off screen failed "no boss is alive"): the fight goes by its last sighting.
            bool seen = BossInSight(n);
            float d = seen ? Vector2.Distance(n.Center, player.Center) + (n.boss ? 0f : 100000f)
                : 1000000f + (n.boss ? 0f : 100000f) + n.whoAmI;
            if (d < bestD)
            {
                best = n;
                bestD = d;
            }
        }
        return best;
    }

    /// <summary>Can the player see this boss now (the Wall of Flesh: its flesh on screen; the Destroyer: any segment)?</summary>
    private static bool BossInSight(NPC n) =>
        Visibility.IsEntityVisible(n) || (n.type == NPCID.WallofFlesh && Visibility.IsWallOfFleshVisible(n, Visibility.Screen))
        || (n.type == NPCID.TheDestroyer && AnySegmentVisible(n));

    /// <summary>The Destroyer counts as seen while any of its segments is on screen (its head may be off screen).</summary>
    private static bool AnySegmentVisible(NPC head)
    {
        var screen = Visibility.Screen;
        foreach (var n in Main.npc)
            if (n.active && n.realLife == head.whoAmI && n.type is NPCID.TheDestroyerBody or NPCID.TheDestroyerTail
                && Visibility.IsEntityVisible(n, screen, Main.LocalPlayer)) return true;
        return false;
    }

    /// <summary>The nearest living Celestial Pillar (fair: the map shows their icons during the Lunar Events).</summary>
    private static NPC? NearestPillar(Player player)
    {
        var c = player.Center / 16f;
        var list = Main.npc.Where(n => n.active && n.life > 0).Select(n => (n.whoAmI, n.type, n.Center.X / 16f, n.Center.Y / 16f));
        return PillarRules.Nearest(list, c.X, c.Y) is { } best ? Main.npc[best.Id] : null;
    }

    private static bool IsWord(JsonElement p, string word) =>
        Params.Has(p, "target") && p.GetProperty("target") is { ValueKind: JsonValueKind.String } t
        && string.Equals(t.GetString()?.Trim(), word, StringComparison.OrdinalIgnoreCase);

    private static bool IsAll(JsonElement p) =>
        Params.Has(p, "target") && p.GetProperty("target") is { ValueKind: JsonValueKind.String } t
        && string.Equals(t.GetString()?.Trim(), "all", StringComparison.OrdinalIgnoreCase);

    private static NPC Nearest(Player player, float radius)
    {
        var c = player.Center / 16f;
        var pick = TargetRules.PickNearest(CombatKit.VisibleNpcs(player), c.X, c.Y, radius)
            ?? throw new CommandError(ErrorCodes.NotVisible, $"no hostile enemy visible within {radius:0} tiles");
        return Main.npc[pick.Id];
    }

    /// <summary>
    /// "nearest" → the nearest visible attackable NPC within 40 tiles; an id → that NPC, refused with bad_params if
    /// it's a town NPC, critter, other friendly or invulnerable, and not_visible if the player can't see it.
    /// </summary>
    private static NPC ResolveTarget(JsonElement p, Player player)
    {
        if (!Params.Has(p, "target")) throw new CommandError(ErrorCodes.BadParams, "missing required param 'target' (entity id, \"nearest\", \"boss\" or \"all\")");
        var t = p.GetProperty("target");
        if (t.ValueKind == JsonValueKind.String)
        {
            string? word = t.GetString()?.Trim();
            if (string.Equals(word, "boss", StringComparison.OrdinalIgnoreCase))
                return NearestBoss(player) ?? throw new CommandError(ErrorCodes.NotVisible, NPC.MoonLordCountdown > 0
                    // The Celestial Sigil (and the fourth pillar) start "Impending doom approaches...": Moon Lord comes when it ends.
                    ? $"boss spawning: Moon Lord appears in {(NPC.MoonLordCountdown + 59) / 60} s (\"Impending doom approaches...\"): "
                      + $"wait {{seconds: {(NPC.MoonLordCountdown + 59) / 60 + 1}}}, then attack {{target: \"boss\"}} again"
                    : "no boss is alive (get_state lists living bosses). After a summon item the boss is alive at once (Moon Lord: "
                    + "12 s after the Celestial Sigil), still off screen: "
                    + "attack {target: \"boss\"} right after use_item waits for it to come into view. A thrown Guide Voodoo Doll "
                    + "summons the Wall of Flesh only when it reaches lava (1-3 s): wait {seconds: 1} and attack again at once, "
                    + "every second counts (the wall comes at 5.6 tiles a second)");
            if (!string.Equals(word, "nearest", StringComparison.OrdinalIgnoreCase))
                throw new CommandError(ErrorCodes.BadParams, "target must be an entity id, \"nearest\", \"boss\" or \"all\"");
            return Nearest(player, EntityReader.DefaultRadius);
        }

        int id = Params.Int(p, "target");
        if (id < 0 || id >= Main.maxNPCs || !Main.npc[id].active)
            throw new CommandError(ErrorCodes.BadParams, $"no NPC {id} (ids come from get_entities; items can't be attacked)");
        var npc = Main.npc[id];
        string name = npc.GivenOrTypeName;
        switch (LongBosses.StaysTarget(npc.type) || GolemRules.IsPiece(npc.type) || MoonLordRules.IsPiece(npc.type) || SaucerRules.IsPiece(npc.type)
                    ? TargetVerdict.Ok : TargetRules.Check(CombatKit.Traits(npc))) // Golem: its head first; Moon Lord: an eye
        {
            case TargetVerdict.TownNpc: throw new CommandError(ErrorCodes.BadParams, $"{name} is a town NPC; attacking town NPCs is not allowed");
            case TargetVerdict.Critter: throw new CommandError(ErrorCodes.BadParams, $"{name} is a critter; attacking critters is not allowed");
            case TargetVerdict.Friendly: throw new CommandError(ErrorCodes.BadParams, $"{name} is friendly; only hostile enemies can be attacked");
            case TargetVerdict.Invulnerable: throw new CommandError(ErrorCodes.BadParams, $"{name} can't be damaged");
        }
        if (!Visibility.IsEntityVisible(npc) && !EntityReader.IsBoss(npc))
            throw new CommandError(ErrorCodes.NotVisible, $"entity {id} is not visible");
        return npc;
    }
}
