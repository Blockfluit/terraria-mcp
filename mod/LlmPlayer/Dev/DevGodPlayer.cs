using LlmPlayer.Observe;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace LlmPlayer.Dev;

/// <summary>
/// dev_setup <c>god</c> (TEST instances only: only dev_setup, which is gated by <see cref="FastDevSystem.Require"/>, can
/// switch it on, and leaving the world switches it off). Hits land as usual (knockback, immunity frames, the mod's own
/// damage events), but life and breath are refilled every tick and death is cancelled, so long combat tests run to the
/// end. It counts what would have been taken, and the damage the player dealt to bosses (segments included), for
/// dev_status.god: combat benchmarks measure hits instead of surviving. The counters (hits, damage, potions, kills)
/// also run with god mode off, so a benchmark that may end in a death (dev_setup <c>god: false</c> resets them) still
/// reports what was taken.
/// </summary>
public sealed class DevGodPlayer : ModPlayer
{
    public static bool On { get; private set; }
    private static int _hits, _saves;
    private static long _damageTaken, _bossDamage, _ticks, _damageDealt, _hittableTicks, _useTicks, _burningTicks, _onFireTicks, _lavaTicks;
    private static bool? _testInstance;
    private static int _worstHit, _kills, _potionsAtReset, _dodgesAtReset, _fireAlertsAt, _fireTorchesAt, _fireRetreatsAt, _blindAt, _placeableAt, _reachChecksAt, _reachBudgetAt;
    private static readonly Dictionary<string, int> HitsBy = new();
    /// <summary>The last hits: damage, what dealt it (the death text it would have given) and the feet tile.</summary>
    private static readonly List<object> _lastHits = new();

    /// <summary>Switch god mode and reset the counters.</summary>
    public static void Set(bool on)
    {
        On = on;
        _hits = _saves = _worstHit = _kills = 0;
        _damageTaken = _bossDamage = _ticks = _damageDealt = _hittableTicks = _useTicks = _burningTicks = _onFireTicks = _lavaTicks = 0;
        HitsBy.Clear();
        _potionsAtReset = LlmPlayer.Tasks.Reflexes.PotionsUsed;
        _dodgesAtReset = LlmPlayer.Tasks.Reflexes.Dodges;
        _fireAlertsAt = LlmPlayer.Tasks.Reflexes.FireAlerts;
        _fireTorchesAt = LlmPlayer.Tasks.Reflexes.FireTorches;
        _fireRetreatsAt = LlmPlayer.Tasks.Reflexes.FireRetreats;
        _blindAt = LlmPlayer.Tasks.Reflexes.BlindShots;
        _placeableAt = LlmPlayer.Control.AiModPlayer.PlaceableBreakSwings;
        _reachChecksAt = LlmPlayer.Tasks.CombatKit.ReachChecks;
        _reachBudgetAt = LlmPlayer.Tasks.CombatKit.ReachBudgetHits;
        _lastHits.Clear();
    }

    public static object Status() => new
    {
        On,
        Hits = _hits,
        DamageTaken = _damageTaken,
        WorstHit = _worstHit,
        DeathsPrevented = _saves,
        BossDamageDealt = _bossDamage,
        // Every hit on an NPC (all of them, not only bosses), and the weapon uptime: ticks with any visible attackable
        // hostile hittable by the held weapon right now (HittableNow) and how many of them had the weapon in use.
        DamageDealt = _damageDealt,
        HittableTicks = _hittableTicks,
        UseTicks = _useTicks,
        Uptime = _hittableTicks == 0 ? (double?)null : Math.Round((double)_useTicks / _hittableTicks, 3),
        Seconds = Math.Round(_ticks / 60.0, 1),
        Kills = _kills,
        PotionsUsed = LlmPlayer.Tasks.Reflexes.PotionsUsed - _potionsAtReset,
        DefendDodges = LlmPlayer.Tasks.Reflexes.Dodges - _dodgesAtReset,
        UnderFire = LlmPlayer.Tasks.Reflexes.FireAlerts == _fireAlertsAt ? null
            : $"{LlmPlayer.Tasks.Reflexes.FireAlerts - _fireAlertsAt} alerts, {LlmPlayer.Tasks.Reflexes.FireTorches - _fireTorchesAt} torches, {LlmPlayer.Tasks.Reflexes.BlindShots - _blindAt} blind fire, {LlmPlayer.Tasks.Reflexes.FireRetreats - _fireRetreatsAt} retreats",
        HitsBy = HitsBy.Count == 0 ? null : string.Join(", ", HitsBy.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")),
        // Swings at a solid block with a placeable in hand (should be 0: ToolRule).
        PlaceableBreakSwings = LlmPlayer.Control.AiModPlayer.PlaceableBreakSwings - _placeableAt,
        // Ticks with the Burning debuff (touching Hellstone / Meteorite), with On Fire! and with the body in lava:
        // damage over time never shows as a hit (engine scenarios 118-*: should be 0 without fire immunity).
        BurningTicks = _burningTicks,
        OnFireTicks = _onFireTicks,
        LavaTicks = _lavaTicks,
        // Reach searches worked out (auto-defend's CombatKit.CanReach) and how many ran out of positions (counted reachable).
        ReachChecks = LlmPlayer.Tasks.CombatKit.ReachChecks - _reachChecksAt,
        ReachBudgetHits = LlmPlayer.Tasks.CombatKit.ReachBudgetHits - _reachBudgetAt,
        LastHits = _lastHits.ToArray(),
    };

    public override void OnEnterWorld()
    {
        On = false;
        _testInstance = null;
    }

    /// <summary>Is any visible attackable hostile hittable with the held weapon right now? Melee: within its reach
    /// (to the nearest point of the hitbox) and not behind tiles (vanilla's melee hit needs Collision.CanHit unless the
    /// NPC passes through tiles); ranged: line of sight within 20 tiles. Measurement only (dev_status.god.uptime).</summary>
    public static bool HittableNow(Player p)
    {
        if (p.dead || !LlmPlayer.Tasks.CombatKit.IsWeapon(p.HeldItem)) return false;
        int slot = p.selectedItem;
        if (slot < 0 || slot >= 58 || LlmPlayer.Tasks.CombatKit.Candidate(p, slot) is not { Usable: true } c) return false;
        var screen = Visibility.Screen;
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0 || !LlmPlayer.Core.Combat.TargetRules.IsAttackable(LlmPlayer.Tasks.CombatKit.Traits(n))) continue;
            if (!Visibility.IsEntityVisible(n, screen, p)) continue;
            float d = LlmPlayer.Tasks.CombatKit.Offset(p, n).Length();
            bool melee = c.Style == LlmPlayer.Core.Combat.WeaponStyle.Melee;
            if (d > (melee ? c.ReachTiles : 20f)) continue;
            if (melee ? n.noTileCollide || Collision.CanHit(p.position, p.width, p.height, n.position, n.width, n.height)
                    : LlmPlayer.Tasks.CombatKit.LineOfSight(p, n))
                return true;
        }
        return false;
    }

    public override void OnHurt(Player.HurtInfo info)
    {
        if (Player.whoAmI != Main.myPlayer) return;
        _hits++;
        _damageTaken += info.Damage;
        _worstHit = Math.Max(_worstHit, info.Damage);
        var src = info.DamageSource;
        string by = src.SourceNPCIndex >= 0 && src.SourceNPCIndex < Main.maxNPCs ? Main.npc[src.SourceNPCIndex].TypeName
            : src.SourceProjectileType > 0 ? "projectile " + Lang.GetProjectileName(src.SourceProjectileType).Value
            : "other";
        HitsBy[by] = HitsBy.GetValueOrDefault(by) + 1;
        if (_lastHits.Count >= 10) _lastHits.RemoveAt(0);
        _lastHits.Add(new
        {
            info.Damage,
            Source = info.DamageSource.GetDeathText(Player.name).ToString(),
            X = (int)(Player.position.X / 16f), Y = (int)((Player.position.Y + Player.height) / 16f) - 1,
        });
    }

    public override bool PreKill(double damage, int hitDirection, bool pvp, ref bool playSound, ref bool genDust,
        ref PlayerDeathReason damageSource)
    {
        if (!On || Player.whoAmI != Main.myPlayer) return true;
        _saves++;
        Player.statLife = Player.statLifeMax2;
        return false;
    }

    public override void PostUpdate()
    {
        if (Player.whoAmI != Main.myPlayer) return;
        _ticks++;
        if (!Player.dead)
        {
            if (Player.HasBuff(Terraria.ID.BuffID.Burning)) _burningTicks++;
            if (Player.HasBuff(Terraria.ID.BuffID.OnFire)) _onFireTicks++;
            if (Player.lavaWet) _lavaTicks++;
        }
        // Uptime (test instances only: it scans every NPC each tick): an independent "could a hit land now" check.
        _testInstance ??= FastDevSystem.Gate().Allowed;
        if (_testInstance == true && HittableNow(Player))
        {
            _hittableTicks++;
            if (Player.itemAnimation > 0) _useTicks++;
        }
        if (!On) return;
        Player.statLife = Player.statLifeMax2;
        Player.breath = Player.breathMax;
    }

    public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
    {
        if (Player.whoAmI != Main.myPlayer) return;
        if (target.life <= 0 && !target.townNPC && !target.friendly) _kills++;
        if (!target.townNPC && !target.friendly) _damageDealt += damageDone;
        if (EntityReader.IsBoss(target) || target.type is Terraria.ID.NPCID.EaterofWorldsHead or Terraria.ID.NPCID.EaterofWorldsBody
                or Terraria.ID.NPCID.EaterofWorldsTail)
            _bossDamage += damageDone;
    }
}
