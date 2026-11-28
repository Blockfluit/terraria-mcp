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
/// dev_status.god: combat benchmarks measure hits instead of surviving.
/// </summary>
public sealed class DevGodPlayer : ModPlayer
{
    public static bool On { get; private set; }
    private static int _hits, _saves;
    private static long _damageTaken, _bossDamage, _ticks;
    private static int _worstHit;

    /// <summary>Switch god mode; true also resets the counters.</summary>
    public static void Set(bool on)
    {
        On = on;
        if (on) _hits = _saves = _worstHit = 0;
        if (on) _damageTaken = _bossDamage = _ticks = 0;
    }

    public static object Status() => new
    {
        On,
        Hits = _hits,
        DamageTaken = _damageTaken,
        WorstHit = _worstHit,
        DeathsPrevented = _saves,
        BossDamageDealt = _bossDamage,
        Seconds = Math.Round(_ticks / 60.0, 1),
    };

    public override void OnEnterWorld() => On = false;

    public override void OnHurt(Player.HurtInfo info)
    {
        if (!On || Player.whoAmI != Main.myPlayer) return;
        _hits++;
        _damageTaken += info.Damage;
        _worstHit = Math.Max(_worstHit, info.Damage);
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
        if (!On || Player.whoAmI != Main.myPlayer) return;
        _ticks++;
        Player.statLife = Player.statLifeMax2;
        Player.breath = Player.breathMax;
    }

    public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
    {
        if (!On || Player.whoAmI != Main.myPlayer) return;
        if (EntityReader.IsBoss(target) || target.type is Terraria.ID.NPCID.EaterofWorldsHead or Terraria.ID.NPCID.EaterofWorldsBody
                or Terraria.ID.NPCID.EaterofWorldsTail)
            _bossDamage += damageDone;
    }
}
