using LlmPlayer.Tasks;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace LlmPlayer.Dev;

/// <summary>
/// Dev measurement of the local player's own arrows (dev_status.god.arrows, test instances): each arrow is tagged at
/// spawn with who fired it (defend / a task's passing fire / blind fire) and the NPC aimed at; when it dies without a
/// hit it counts as a miss, or as overkill when its target was already dead. Answers "where do the arrows go".
/// </summary>
public sealed class DevShotLog : GlobalProjectile
{
    private static readonly (bool Live, string By, int Npc, int NpcType, bool Hit, string Range)[] Shots = new (bool, string, int, int, bool, string)[Main.maxProjectiles + 1];
    private static readonly Dictionary<string, int[]> ByWho = new(); // fired, hit, miss, overkill
    private static readonly Dictionary<string, int[]> ByTarget = new();
    private static readonly Dictionary<string, int[]> ByRange = new();

    private static bool? _test;

    private static int _holdAt;

    public static void Reset()
    {
        _holdAt = CombatKit.OverkillHoldTicks;
        Array.Clear(Shots);
        ByWho.Clear();
        ByTarget.Clear();
        ByRange.Clear();
    }

    public static string? Summary() => ByWho.Count == 0 ? null
        : $"overkill holds {CombatKit.OverkillHoldTicks - _holdAt} ticks; " + string.Join(", ", ByWho.OrderByDescending(kv => kv.Value[0]).Select(kv => $"{kv.Key} {Fmt(kv.Value)}"))
          + " | by range (tiles): " + string.Join(", ", ByRange.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {Fmt(kv.Value)}"))
          + " | by target: " + string.Join(", ", ByTarget.OrderByDescending(kv => kv.Value[0]).Take(8).Select(kv => $"{kv.Key} {Fmt(kv.Value)}"));

    private static string Fmt(int[] v) => $"{v[0]} (hit {v[1]}, miss {v[2]}, overkill {v[3]})";

    private static void Add(string key, Dictionary<string, int[]> d, int i)
    {
        if (!d.TryGetValue(key, out var v)) d[key] = v = new int[4];
        v[i]++;
    }

    public override void OnSpawn(Projectile projectile, IEntitySource source)
    {
        if (!projectile.arrow || projectile.owner != Main.myPlayer || Main.netMode == Terraria.ID.NetmodeID.Server) return;
        if (!(_test ??= FastDevSystem.Gate().Allowed)) return;
        int npc = CombatKit.LastAimNpc;
        string by = Reflexes.DefendingNow ? "defend" : npc < 0 ? "blind" : (TaskHost.Runner.Current?.Name ?? "idle");
        string target = npc >= 0 ? Main.npc[npc].GivenOrTypeName : "-";
        float d = npc >= 0 ? CombatKit.Offset(Main.player[projectile.owner], Main.npc[npc]).Length() : -1f;
        string range = d < 0 ? "-" : d < 6 ? "<6" : d < 10 ? "6-10" : d < 16 ? "10-16" : "16+";
        Shots[projectile.whoAmI] = (true, by, npc, npc >= 0 ? Main.npc[npc].type : -1, false, range);
        Add(range, ByRange, 0);
        Add(by, ByWho, 0);
        Add(target, ByTarget, 0);
    }

    public override void OnHitNPC(Projectile projectile, NPC target, NPC.HitInfo hit, int damageDone)
    {
        ref var s = ref Shots[projectile.whoAmI];
        if (!s.Live || s.Hit) return;
        s.Hit = true;
        Add(s.By, ByWho, 1);
        Add(s.Range, ByRange, 1);
        Add(s.Npc >= 0 ? Main.npc[s.Npc].GivenOrTypeName : "-", ByTarget, 1);
    }

    public override void OnKill(Projectile projectile, int timeLeft)
    {
        ref var s = ref Shots[projectile.whoAmI];
        if (!s.Live) return;
        s.Live = false;
        if (s.Hit) return;
        var n = s.Npc >= 0 ? Main.npc[s.Npc] : null;
        bool dead = n != null && (!n.active || n.life <= 0 || n.type != s.NpcType);
        int i = dead ? 3 : 2;
        Add(s.By, ByWho, i);
        Add(s.Range, ByRange, i);
        Add(n != null ? (dead ? Lang.GetNPCNameValue(s.NpcType) : n.GivenOrTypeName) : "-", ByTarget, i);
    }
}
