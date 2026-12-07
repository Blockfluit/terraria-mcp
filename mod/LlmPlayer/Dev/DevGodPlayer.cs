using LlmPlayer.Observe;
using Microsoft.Xna.Framework;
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
    private static int _worstHit, _kills, _arrowHits, _potionsAtReset, _dodgesAtReset, _fireAlertsAt, _fireTorchesAt, _fireRetreatsAt, _blindAt, _placeableAt, _reachChecksAt, _reachBudgetAt;
    private static readonly Dictionary<string, int> HitsBy = new();
    private static readonly Dictionary<string, int> DamageBy = new();  // life lost per source (same keys as HitsBy)
    // Kill time per hostile type: the tick each NPC slot was first seen (fair vision) and the seconds from then to its
    // death; the hostile projectiles that came near the body (per type, distinct projectiles) and how many hit; lava entries.
    private static readonly (int Type, uint Tick)[] _firstSeen = new (int, uint)[Main.maxNPCs];
    private static readonly Dictionary<string, List<double>> _killSeconds = new();
    private static readonly Dictionary<string, HashSet<int>> _shotsNear = new();
    private static readonly Dictionary<string, int> _shotHits = new();
    private static int _lavaEntries;
    private static readonly Dictionary<string, int> _hitCtx = new();
    // Every hostile projectile type seen on screen (dev measurement): tileCollide, aiStyle, slowest/fastest px/tick, count.
    private static readonly Dictionary<string, (bool TileCollide, int Ai, float Min, float Max, HashSet<int> Ids)> _projKinds = new();
    // Per projectile kind: its size, the largest heading change in one tick (degrees; homing?) and speed-up per tick.
    private static readonly Dictionary<string, (int W, int H, float Turn, float Growth)> _projMotion = new();
    private static readonly Dictionary<int, (uint Tick, float VX, float VY)> _projLast = new();
    private static bool _wasInLava;
    /// <summary>The last hits: damage, what dealt it (the death text it would have given) and the feet tile.</summary>
    private static readonly List<object> _lastHits = new();

    /// <summary>Switch god mode and reset the counters.</summary>
    public static void Set(bool on)
    {
        On = on;
        _hits = _saves = _worstHit = _kills = _arrowHits = 0;
        _damageTaken = _bossDamage = _ticks = _damageDealt = _hittableTicks = _useTicks = _burningTicks = _onFireTicks = _lavaTicks = 0;
        HitsBy.Clear();
        DamageBy.Clear();
        Array.Clear(_firstSeen);
        _killSeconds.Clear();
        _shotsNear.Clear();
        _shotHits.Clear();
        _projKinds.Clear();
        _projMotion.Clear();
        _projLast.Clear();
        _hitCtx.Clear();
        _lavaEntries = 0;
        _wasInLava = false;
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
        DevShotLog.Reset();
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
        // Own arrows that hit an NPC: with the arrows used (bench_items), the hit rate of a bow's shots.
        ArrowHits = _arrowHits,
        Arrows = DevShotLog.Summary(),
        PotionsUsed = LlmPlayer.Tasks.Reflexes.PotionsUsed - _potionsAtReset,
        DefendDodges = LlmPlayer.Tasks.Reflexes.Dodges - _dodgesAtReset,
        UnderFire = LlmPlayer.Tasks.Reflexes.FireAlerts == _fireAlertsAt ? null
            : $"{LlmPlayer.Tasks.Reflexes.FireAlerts - _fireAlertsAt} alerts, {LlmPlayer.Tasks.Reflexes.FireTorches - _fireTorchesAt} torches, {LlmPlayer.Tasks.Reflexes.BlindShots - _blindAt} blind fire, {LlmPlayer.Tasks.Reflexes.FireRetreats - _fireRetreatsAt} retreats",
        HitsBy = HitsBy.Count == 0 ? null : string.Join(", ", HitsBy.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")),
        DamageBy = DamageBy.Count == 0 ? null : string.Join(", ", DamageBy.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")),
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
        // "Fire Imp 3 x 4.2 s" = 3 killed, a mean 4.2 s from first seen to dead (still alive and seen: "+1 alive").
        KillTimes = _killSeconds.Count == 0 && !AnySeenAlive() ? null : string.Join(", ", KillTimeParts()),
        // "Burning Sphere 5/12" = 5 of the 12 that came within 4 tiles of the body hit it.
        ShotsNear = _shotsNear.Count == 0 ? null
            : string.Join(", ", _shotsNear.OrderByDescending(kv => kv.Value.Count).Select(kv => $"{kv.Key} {_shotHits.GetValueOrDefault(kv.Key)}/{kv.Value.Count}")),
        LavaEntries = _lavaEntries,
        // "Burning Sphere: build_platforms defend dodge 2" = hits by source while doing what (task, defending, dodging).
        HitCtx = _hitCtx.Count == 0 ? null : string.Join(", ", _hitCtx.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")),
        ProjKinds = _projKinds.Count == 0 ? null : string.Join(", ", _projKinds.Select(kv =>
            $"{kv.Key} x{kv.Value.Ids.Count} ai{kv.Value.Ai} {(kv.Value.TileCollide ? "stopped by tiles" : "through tiles")} {kv.Value.Min:0.0}-{kv.Value.Max:0.0} px/t"
            + (_projMotion.TryGetValue(kv.Key, out var pm) ? $" {pm.W}x{pm.H} px, turn ≤{pm.Turn:0.0}°/t, speed-up ≤{pm.Growth:0.000}/t" : ""))),
    };

    private static bool AnySeenAlive()
    {
        for (int i = 0; i < Main.maxNPCs; i++)
            if (_firstSeen[i].Tick != 0 && Main.npc[i].active && Main.npc[i].type == _firstSeen[i].Type && !LlmPlayer.Tasks.CombatKit.IsShotNpc(Main.npc[i])) return true;
        return false;
    }

    private static IEnumerable<string> KillTimeParts()
    {
        var alive = new Dictionary<string, int>();
        for (int i = 0; i < Main.maxNPCs; i++)
            if (_firstSeen[i].Tick != 0 && Main.npc[i].active && Main.npc[i].type == _firstSeen[i].Type && !LlmPlayer.Tasks.CombatKit.IsShotNpc(Main.npc[i]))
                alive[Main.npc[i].TypeName] = alive.GetValueOrDefault(Main.npc[i].TypeName) + 1;
        foreach (var name in _killSeconds.Keys.Union(alive.Keys).OrderBy(n => n))
        {
            var ks = _killSeconds.GetValueOrDefault(name);
            string part = ks is { Count: > 0 } ? $"{name} {ks.Count} x {Math.Round(ks.Average(), 1)} s" : $"{name} 0";
            if (alive.GetValueOrDefault(name) is var a and > 0) part += $" +{a} alive";
            yield return part;
        }
    }

    /// <summary>A shot NPC's kinematics into the projectile kinds (dev measurement), like a projectile's.</summary>
    private static void NoteMotion(string kn, int key, bool tileCollide, int ai, int w, int h, Vector2 v)
    {
        float sp = v.Length();
        (bool TileCollide, int Ai, float Min, float Max, HashSet<int> Ids) k = _projKinds.TryGetValue(kn, out var kk) ? kk : (tileCollide, ai, float.MaxValue, 0f, new HashSet<int>());
        k.Ids.Add(key);
        _projKinds[kn] = (k.TileCollide && tileCollide, ai, Math.Min(k.Min, sp), Math.Max(k.Max, sp), k.Ids);
        var m = _projMotion.TryGetValue(kn, out var mm) ? mm : (w, h, 0f, 1f);
        if (_projLast.TryGetValue(key, out var last) && last.Tick == Main.GameUpdateCount - 1)
        {
            float lsp = MathF.Sqrt(last.VX * last.VX + last.VY * last.VY);
            if (lsp > 0.05f && sp > 0.05f)
            {
                float cos = Math.Clamp((v.X * last.VX + v.Y * last.VY) / (sp * lsp), -1f, 1f);
                m.Item3 = Math.Max(m.Item3, MathF.Acos(cos) * 180f / MathF.PI);
                m.Item4 = Math.Max(m.Item4, sp / lsp);
            }
        }
        _projMotion[kn] = m;
        _projLast[key] = (Main.GameUpdateCount, v.X, v.Y);
    }

    /// <summary>An NPC died (any killer): its time from first seen to death, if it was seen.</summary>
    public static void NoteDeath(NPC npc)
    {
        if (npc.whoAmI < 0 || npc.whoAmI >= Main.maxNPCs) return;
        var (type, tick) = _firstSeen[npc.whoAmI];
        _firstSeen[npc.whoAmI] = default;
        if (tick == 0 || type != npc.type || npc.townNPC || npc.friendly || Main.GameUpdateCount < tick || LlmPlayer.Tasks.CombatKit.IsShotNpc(npc)) return;
        // A worm's body/tail segment dies with its head: only the head (or a lone NPC) counts.
        if (npc.realLife >= 0 && npc.realLife != npc.whoAmI) return;
        if (!_killSeconds.TryGetValue(npc.TypeName, out var l)) _killSeconds[npc.TypeName] = l = new List<double>();
        l.Add((Main.GameUpdateCount - tick) / 60.0);
    }

    private static void TrackSight(Player p)
    {
        var screen = Visibility.Screen;
        for (int i = 0; i < Main.maxNPCs; i++)
        {
            var n = Main.npc[i];
            if (!n.active) { _firstSeen[i] = default; continue; }
            if (n.friendly || n.townNPC || (n.lifeMax <= 5 && !LlmPlayer.Tasks.CombatKit.IsShotNpc(n))) continue;
            if (n.realLife >= 0 && n.realLife != i) continue;
            if (_firstSeen[i].Tick != 0 && _firstSeen[i].Type == n.type) continue;
            if (Visibility.IsEntityVisible(n, screen, p)) _firstSeen[i] = (n.type, Main.GameUpdateCount == 0 ? 1u : Main.GameUpdateCount);
        }
        var c = p.Center;
        // Shot NPCs (a Fire Imp's Burning Sphere): counted near like projectiles, keyed by slot and first-seen tick.
        for (int i = 0; i < Main.maxNPCs; i++)
        {
            var n = Main.npc[i];
            if (!n.active || !LlmPlayer.Tasks.CombatKit.IsShotNpc(n)) continue;
            if (Visibility.IsEntityVisible(n, screen, p)) NoteMotion(n.TypeName, -(i + 1), !n.noTileCollide, n.aiStyle, n.width, n.height, n.velocity);
            if (Vector2.Distance(n.Center, c) > 4f * 16f) continue;
            if (!_shotsNear.TryGetValue(n.TypeName, out var set)) _shotsNear[n.TypeName] = set = new HashSet<int>();
            set.Add(i * 1_000_003 + (int)_firstSeen[i].Tick);
        }
        foreach (var pr in Main.projectile)
        {
            if (!pr.active || !pr.hostile || pr.damage <= 0) continue;
            if (Visibility.IsEntityVisible(pr, screen, p))
            {
                string kn = Lang.GetProjectileName(pr.type).Value;
                float sp = pr.velocity.Length();
                (bool TileCollide, int Ai, float Min, float Max, HashSet<int> Ids) k = _projKinds.TryGetValue(kn, out var kk) ? kk : (pr.tileCollide, pr.aiStyle, float.MaxValue, 0f, new HashSet<int>());
                k.Ids.Add(pr.identity);
                _projKinds[kn] = (k.TileCollide && pr.tileCollide, pr.aiStyle, Math.Min(k.Min, sp), Math.Max(k.Max, sp), k.Ids);
                var m = _projMotion.TryGetValue(kn, out var mm) ? mm : (pr.width, pr.height, 0f, 1f);
                if (_projLast.TryGetValue(pr.identity, out var last) && last.Tick == Main.GameUpdateCount - 1)
                {
                    float lsp = MathF.Sqrt(last.VX * last.VX + last.VY * last.VY);
                    if (lsp > 0.05f && sp > 0.05f)
                    {
                        float cos = Math.Clamp((pr.velocity.X * last.VX + pr.velocity.Y * last.VY) / (sp * lsp), -1f, 1f);
                        m.Item3 = Math.Max(m.Item3, MathF.Acos(cos) * 180f / MathF.PI);
                        m.Item4 = Math.Max(m.Item4, sp / lsp);
                    }
                }
                _projMotion[kn] = m;
                _projLast[pr.identity] = (Main.GameUpdateCount, pr.velocity.X, pr.velocity.Y);
            }
            if (Vector2.Distance(pr.Center, c) > 4f * 16f) continue;
            string name = Lang.GetProjectileName(pr.type).Value;
            if (!_shotsNear.TryGetValue(name, out var set)) _shotsNear[name] = set = new HashSet<int>();
            set.Add(pr.identity);
        }
        bool lava = p.lavaWet;
        if (lava && !_wasInLava) _lavaEntries++;
        _wasInLava = lava;
    }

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
        DamageBy[by] = DamageBy.GetValueOrDefault(by) + info.Damage;
        if (src.SourceNPCIndex >= 0 && src.SourceNPCIndex < Main.maxNPCs && LlmPlayer.Tasks.CombatKit.IsShotNpc(Main.npc[src.SourceNPCIndex]))
        {
            int i = src.SourceNPCIndex;
            string sn = Main.npc[i].TypeName;
            _shotHits[sn] = _shotHits.GetValueOrDefault(sn) + 1;
            if (!_shotsNear.TryGetValue(sn, out var set)) _shotsNear[sn] = set = new HashSet<int>();
            set.Add(i * 1_000_003 + (int)_firstSeen[i].Tick);
        }
        if (src.SourceProjectileType > 0)
        {
            string pn = Lang.GetProjectileName(src.SourceProjectileType).Value;
            _shotHits[pn] = _shotHits.GetValueOrDefault(pn) + 1;
            // A hit by a shot never seen near (spawned inside the body): count it as near too.
            if (!_shotsNear.TryGetValue(pn, out var set)) _shotsNear[pn] = set = new HashSet<int>();
            if (src.SourceProjectileLocalIndex >= 0 && src.SourceProjectileLocalIndex < Main.maxProjectiles) set.Add(Main.projectile[src.SourceProjectileLocalIndex].identity);
        }
        string ctx = $"{LlmPlayer.Tasks.TaskHost.Runner.Current?.Name ?? "idle"}{(LlmPlayer.Tasks.Reflexes.DefendingNow ? " defend" : "")}{(LlmPlayer.Tasks.Reflexes.EvadingNow ? " dodge" : "")}";
        string trail = LlmPlayer.Tasks.Reflexes.DodgeTrail;
        // Shots: where it came from (its heading at impact: 0° = flying left-to-right level... reported as the side and
        // the angle above/below level it came in at) and whether the body was on the ground or in the air.
        Vector2? shotV = src.SourceProjectileLocalIndex >= 0 && src.SourceProjectileLocalIndex < Main.maxProjectiles && src.SourceProjectileType > 0
            ? Main.projectile[src.SourceProjectileLocalIndex].velocity
            : src.SourceNPCIndex >= 0 && src.SourceNPCIndex < Main.maxNPCs && LlmPlayer.Tasks.CombatKit.IsShotNpc(Main.npc[src.SourceNPCIndex]) ? Main.npc[src.SourceNPCIndex].velocity : null;
        if (shotV is { } sv && sv.LengthSquared() > 0.01f)
        {
            int down = (int)MathF.Round(MathF.Atan2(sv.Y, MathF.Abs(sv.X)) * 180f / MathF.PI / 30f) * 30; // + = coming down
            ctx += $" {(sv.X > 0 ? "from left" : "from right")} {(down > 0 ? $"{down}° down" : down < 0 ? $"{-down}° up" : "level")} {(_prevVel.Y == 0f ? "ground" : "air")} {sv.Length():0}px/t p{MathF.Abs(_prevVel.X):0}px/t{(Player.vortexDebuff ? " distorted" : "")}";
        }
        // Moon Lord's Deathray: which way the beam crosses the player's row (its sweep), the player's and the head's vx.
        if (src.SourceProjectileType == Terraria.ID.ProjectileID.PhantasmalDeathray && src.SourceProjectileLocalIndex >= 0 && src.SourceProjectileLocalIndex < Main.maxProjectiles)
        {
            var b = Main.projectile[src.SourceProjectileLocalIndex];
            int beamDir = -MathF.Sign((Player.Center.Y - b.Center.Y) * b.ai[0]);
            float headVx = Main.npc.FirstOrDefault(n => n.active && n.type == Terraria.ID.NPCID.MoonLordHead)?.velocity.X ?? 0f;
            // cross = how fast the beam's crossing point moves along the player's row (dy·ω/cos²θ, θ off vertical):
            // a player running the beam's way faster than this overtook it from behind.
            float bdx = Player.Center.X - b.Center.X, bdy = Player.Center.Y - b.Center.Y;
            float cross = MathF.Abs(bdy) < 16f ? 99f : MathF.Min(99f, MathF.Abs(b.ai[0]) * (bdx * bdx + bdy * bdy) / MathF.Abs(bdy));
            ctx += $" beam{(beamDir > 0 ? "→" : beamDir < 0 ? "←" : "|")} pvx{_prevVel.X:+0;-0} headvx{headVx:+0;-0} dy{bdy / 16f:0} dx{bdx / 16f:+0;-0} cross{cross:0}";
        }
        // Golem's fists: punching (ai 2) or going home (ai 0), its heading, and the player's speed (fist-dodge tuning).
        if (src.SourceNPCIndex >= 0 && src.SourceNPCIndex < Main.maxNPCs && Main.npc[src.SourceNPCIndex].type is Terraria.ID.NPCID.GolemFistLeft or Terraria.ID.NPCID.GolemFistRight)
        {
            var f = Main.npc[src.SourceNPCIndex];
            int deg = (int)MathF.Round(MathF.Atan2(f.velocity.Y, MathF.Abs(f.velocity.X)) * 180f / MathF.PI / 30f) * 30;
            ctx += $" {(f.ai[0] == 2f ? "punch" : f.ai[0] == 0f ? "return" : "windup")} {(deg > 0 ? $"{deg}° down" : deg < 0 ? $"{-deg}° up" : "level")} {(_prevVel.Y == 0f ? "ground" : "air")} p{MathF.Abs(_prevVel.X):0}px/t";
        }
        // Solar enemies: a Selenian's state (walk / windup / spin, AI_003 ai[2]), a Sroller's (roll = ai 6), and the player
        // on the ground or in the air (Selenian/Sroller/Crawltipede dodge tuning).
        if (src.SourceNPCIndex >= 0 && src.SourceNPCIndex < Main.maxNPCs && Main.npc[src.SourceNPCIndex] is { type: Terraria.ID.NPCID.SolarSolenian or Terraria.ID.NPCID.SolarSroller or Terraria.ID.NPCID.SolarCrawltipedeHead or Terraria.ID.NPCID.SolarCrawltipedeBody or Terraria.ID.NPCID.SolarCrawltipedeTail } sol)
        {
            string st = sol.type == Terraria.ID.NPCID.SolarSolenian ? (sol.ai[2] < -6f ? "spin" : sol.ai[2] < 0f ? "windup" : "walk")
                : sol.type == Terraria.ID.NPCID.SolarSroller ? (sol.ai[0] == 6f ? "roll" : $"ai{sol.ai[0]:0}") : "worm";
            ctx += $" {st} {(_prevVel.Y == 0f ? "ground" : "air")} {(sol.Center.X < Player.Center.X ? "from left" : "from right")} dy{(sol.Center.Y - Player.Center.Y) / 16f:0}{(st == "worm" ? $" h{FeetHeight()}" : "")}";
        }
        string hk = $"{by.Replace("projectile ", "")}: {ctx}";
        int FeetHeight()
        {
            int x = (int)(Player.Center.X / 16f), y0 = (int)((Player.position.Y + Player.height) / 16f);
            for (int y = y0; y < y0 + 60; y++)
                if (WorldGen.InWorld(x, y) && WorldGen.SolidTile2(x, y)) return y - y0;
            return 99;
        }
        _hitCtx[hk] = _hitCtx.GetValueOrDefault(hk) + 1;
        if (_lastHits.Count >= 10) _lastHits.RemoveAt(0);
        _lastHits.Add(new
        {
            info.Damage,
            Source = info.DamageSource.GetDeathText(Player.name).ToString(),
            // What the bot was doing: the task, auto-defend holding the controls, its dodge running.
            Ctx = ctx,
            DodgeTrail = trail,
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

    /// <summary>The player's velocity at the end of the last tick (a hit's knockback has already changed the current one).</summary>
    private Vector2 _prevVel;

    public override void PostUpdate()
    {
        if (Player.whoAmI != Main.myPlayer) return;
        _prevVel = Player.velocity;
        _ticks++;
        if (!Player.dead)
        {
            if (Player.HasBuff(Terraria.ID.BuffID.Burning)) _burningTicks++;
            if (Player.HasBuff(Terraria.ID.BuffID.OnFire)) _onFireTicks++;
            if (Player.lavaWet) _lavaTicks++;
        }
        // Uptime (test instances only: it scans every NPC each tick): an independent "could a hit land now" check.
        _testInstance ??= FastDevSystem.Gate().Allowed;
        if (_testInstance == true && !Player.dead) TrackSight(Player);
        if (_testInstance == true && HittableNow(Player))
        {
            _hittableTicks++;
            if (Player.itemAnimation > 0) _useTicks++;
        }
        if (!On) return;
        Player.statLife = Player.statLifeMax2;
        Player.breath = Player.breathMax;
    }

    public override void OnHitNPCWithProj(Projectile proj, NPC target, NPC.HitInfo hit, int damageDone)
    {
        if (Player.whoAmI == Main.myPlayer && proj.arrow && !target.townNPC && !target.friendly) _arrowHits++;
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
