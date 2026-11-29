using LlmPlayer.Bridge;
using LlmPlayer.Core.Observe;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace LlmPlayer.Observe;

/// <summary>Damage taken, kills and pickups since the last get_state (drained on read). Main thread only.</summary>
public static class RecentEvents
{
    public static readonly EventLog Log = new(capacity: 20);

    /// <summary>The last deaths (get_state <c>lastDeaths</c>): never drained or evicted by other events.</summary>
    public static readonly DeathLog Deaths = new(capacity: 5);

    public static void Add(string message, bool sticky = false) => Log.Add(message, sticky);

    /// <summary>Hits the local player took this session, and the last one ("12 damage from Zombie"): run_plan's
    /// stop_on "hit" compares the counter with its value when the plan started.</summary>
    public static int HitCount { get; internal set; }
    public static string? LastHit { get; internal set; }
    /// <summary>Total damage of those hits (run_plan's "damage_above:D" compares it with the plan's start / resume).</summary>
    public static int DamageTaken { get; internal set; }

    public static List<DeathView> DeathsView() => Deaths.View(Main.GameUpdateCount);
}

public sealed class RecentEventsPlayer : ModPlayer
{
    private static int _worldId = int.MinValue;
    /// <summary>The last hits (for the death record): "23 from X (40/260) at 3:12 PM".</summary>
    private static readonly Queue<string> Hits = new();
    private const int HitsKept = 10;

    /// <summary>Clear only when a different world is entered: OnEnterWorld also runs on respawn, and wiping the log
    /// then hid what killed the player (seen in game).</summary>
    public override void OnEnterWorld()
    {
        if (Main.worldID == _worldId) return;
        _worldId = Main.worldID;
        RecentEvents.Log.Clear();
        RecentEvents.Deaths.Clear();
    }

    /// <summary>Vanilla's death message ("Bot was slain by a Zombie") as a recent event and a player_died event.</summary>
    public override void Kill(double damage, int hitDirection, bool pvp, PlayerDeathReason damageSource)
    {
        if (Player.whoAmI != Main.myPlayer) return;
        string text = "";
        try { text = damageSource.GetDeathText(Player.name).ToString(); }
        catch (Exception) { /* a modded death reason without text: the killer below still says what happened */ }
        string killer = DescribeSource(damageSource);
        if (string.IsNullOrWhiteSpace(text)) text = $"{Player.name} died ({killer})";
        var (x, y) = StateReader.StandingTile(Player); // feet-left tile, like get_state's x,y
        RecentEvents.Deaths.Add(new DeathRecord(text, killer, x, y, GameClock.Format(Main.dayTime, Main.time), Main.GameUpdateCount,
            Hits.ToList()));
        Hits.Clear();
        RecentEvents.Log.Add($"died: {text} at ({x},{y})", sticky: true);
        BridgeSystem.Emit("player_died", new { Text = text, Killer = killer, X = x, Y = y });
        PlayMetricsHost.M.NoteDeath(killer, x, y);
    }

    /// <summary>One call per hit: feeds both get_state's recent events and the <c>took_damage</c> wire event.
    /// PostHurt, not OnHurt: OnHurt runs before vanilla subtracts the damage, so it reported the life before the
    /// hit (a 10-damage hit at full life read "100/100 life").</summary>
    public override void PostHurt(Player.HurtInfo info)
    {
        if (Player.whoAmI != Main.myPlayer) return;
        string source = DescribeSource(info.DamageSource);
        RecentEvents.Add($"took {info.Damage} damage from {source} ({Player.statLife}/{Player.statLifeMax2} life)");
        var (hx, hy) = StateReader.StandingTile(Player);
        Hits.Enqueue($"{info.Damage} from {source} ({Player.statLife}/{Player.statLifeMax2}) at ({hx},{hy}) {GameClock.Format(Main.dayTime, Main.time)}");
        while (Hits.Count > HitsKept) Hits.Dequeue();
        PlayMetricsHost.NoteHit(Player, info);
        RecentEvents.HitCount++;
        RecentEvents.DamageTaken += Math.Max(0, info.Damage);
        RecentEvents.LastHit = $"{info.Damage} damage from {source} ({Player.statLife}/{Player.statLifeMax2} life)";
        BridgeSystem.Emit(EventNames.TookDamage,
            new { Amount = info.Damage, Source = source, Life = Player.statLife, LifeMax = Player.statLifeMax2 });
    }

    /// <summary>NPC name, projectile name, or environment (vanilla PlayerDeathReason.ByOther: 0 fall, 1 drowning,
    /// 2 lava). A killer NPC that is already gone (e.g. a slime that died on the same hit) still has its name.</summary>
    private static string DescribeSource(PlayerDeathReason r)
    {
        if (r.SourceNPCIndex >= 0 && r.SourceNPCIndex < Main.maxNPCs && Main.npc[r.SourceNPCIndex].type > 0)
            return Main.npc[r.SourceNPCIndex].GivenOrTypeName;
        if (r.SourceProjectileType > 0) return Lang.GetProjectileName(r.SourceProjectileType).Value;
        if (r.SourcePlayerIndex >= 0) return "player";
        return r.SourceOtherIndex switch
        {
            0 => "fall",
            1 => "drowning",
            2 => "lava",
            _ => "environment",
        };
    }
}

public sealed class RecentEventsNpc : GlobalNPC
{
    public override void OnKill(NPC npc)
    {
        if (npc.playerInteraction[Main.myPlayer] && !npc.townNPC && !npc.CountsAsACritter)
        {
            RecentEvents.Add($"killed {npc.GivenOrTypeName}");
            PlayMetricsHost.M.NoteKill();
        }
    }
}

public sealed class RecentEventsItem : GlobalItem
{
    public override bool OnPickup(Item item, Player player)
    {
        if (player.whoAmI == Main.myPlayer)
            RecentEvents.Add($"picked up {item.Name} x{item.stack}");
        return true;
    }
}
