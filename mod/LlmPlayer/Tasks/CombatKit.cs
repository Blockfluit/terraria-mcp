using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Observe;
using LlmPlayer.Observe;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace LlmPlayer.Tasks;

/// <summary>A weapon chosen from the inventory: its slot, the item, and the stats it was scored with.</summary>
public sealed record Weapon(int Slot, Item Item, WeaponCandidate Stats)
{
    public WeaponStyle Style => Stats.Style;
    public float Reach => Stats.ReachTiles;
}

/// <summary>
/// Game-side combat helpers shared by <see cref="AttackTask"/> and <see cref="Reflexes"/>: NPC traits for Core's
/// <see cref="TargetRules"/>, weapon candidates for <see cref="WeaponScoring"/>, distances/line of sight, and the
/// aim-and-use control intent. Main thread only.
/// </summary>
public static class CombatKit
{
    /// <summary>Hold fire at a Voodoo Demon over lava while the Guide lives (<see cref="VoodooGuard"/>): its doll
    /// would fall in and summon the Wall of Flesh.</summary>
    /// <summary>Feed <paramref name="b"/> this tick's own projectiles (the player's, friendly, active).</summary>
    public static void ObserveOwnShots(Player p, Ballistics b)
    {
        var seen = new HashSet<int>();
        bool stormbow = p.HeldItem.type == ItemID.DaedalusStormbow;
        foreach (var pr in Main.projectile)
        {
            if (!pr.active || pr.owner != p.whoAmI || !pr.friendly || pr.minion || pr.sentry) continue;
            seen.Add(pr.identity);
            // A new shot: the NPC it was aimed at (Overkill).
            // Ranged shots only: Titanium armour's orbiting shards (own, friendly, 1000 damage) held fire for seconds.
            if (!SkySeen.Contains(pr.identity) && LastAimNpc >= 0 && pr.CountsAsClass(DamageClass.Ranged))
            {
                ShotTarget[pr.identity] = (LastAimNpc, Main.npc[LastAimNpc].type);
                FutileShots.Shot(LastAimNpc, Main.npc[LastAimNpc].type, Main.GameUpdateCount);
            }
            // A new arrow while the Daedalus Stormbow is held: where its volley starts (high above the player).
            if (stormbow && !SkySeen.Contains(pr.identity) && pr.arrow) Sky.Observe(pr.Center.X, pr.Center.Y, p.Center.Y, LastAimPx);
            b.Observe(pr.identity, pr.type, pr.velocity.X, pr.velocity.Y);
        }
        b.Prune(seen);
        foreach (int k in ShotTarget.Keys.Where(k => !seen.Contains(k)).ToList()) ShotTarget.Remove(k);
        SkySeen.Clear();
        SkySeen.UnionWith(seen);
    }

    /// <summary>Ticks a shot was held because the shots in flight kill the target (dev measurement).</summary>
    public static int OverkillHoldTicks;

    /// <summary>Ranged targets the defence's shots never reach (<see cref="FutileFire"/>): skipped by
    /// <see cref="DefendScan"/> for a while.</summary>
    public static readonly FutileFire FutileShots = new();

    /// <summary>Own shots in flight (projectile identity) and the NPC (slot, type) each was aimed at.</summary>
    private static readonly Dictionary<int, (int Npc, int Type)> ShotTarget = new();

    /// <summary>Do the own shots still flying at <paramref name="n"/> (none of their hits used yet) already kill it
    /// (<see cref="Overkill"/>)? Then the next shot would be wasted.</summary>
    public static bool ShotsInFlightKill(Player p, NPC n)
    {
        if (ShotTarget.Count == 0) return false;
        var dmg = new List<int>();
        foreach (var pr in Main.projectile)
            if (pr.active && pr.owner == p.whoAmI && pr.friendly && pr.numHits == 0 && ShotTarget.TryGetValue(pr.identity, out var t)
                && t.Npc == n.whoAmI && t.Type == n.type
                // still coming at it: a shot that has flown past (a miss) no longer counts (engine: counting misses that
                // flew on down a corridor held fire for seconds; uptime 100% -> 20-59%, damage taken 2-8x)
                && Vector2.Dot(n.Center - pr.Center, pr.velocity) > 0f)
                dmg.Add(pr.damage);
        return Overkill.Covered(n.life, n.defense, dmg);
    }

    /// <summary>Where the Daedalus Stormbow's volleys start (learnt from its arrows; <see cref="SkyVolley"/>).</summary>
    public static readonly SkyVolley Sky = new();
    private static readonly HashSet<int> SkySeen = new();
    /// <summary>The NPC last aimed at (<see cref="Aim"/>), -1 after a blind <see cref="AimAt"/> (dev shot accounting).</summary>
    public static int LastAimNpc { get; private set; } = -1;
    /// <summary>The world x (px) last aimed at.</summary>
    private static float LastAimPx;

    /// <summary>Does this weapon's shot come down from the sky above the cursor (Daedalus Stormbow)?</summary>
    public static bool FromSky(Item it) => it.type == ItemID.DaedalusStormbow;

    public static bool VoodooHold(Player p, NPC n, ITileGrid grid)
    {
        if (n.type != NPCID.VoodooDemon) return false;
        int x = (int)(n.Center.X / 16f), y = (int)((n.position.Y + n.height) / 16f);
        return VoodooGuard.HoldFire(true, NPC.AnyNPCs(NPCID.Guide), VoodooGuard.LavaBelow(grid, x, y));
    }

    public static NpcTraits Traits(NPC n) =>
        new(n.whoAmI, n.friendly, n.townNPC, n.CountsAsACritter, n.dontTakeDamage, n.immortal, n.lifeMax,
            n.Center.X / 16f, n.Center.Y / 16f);

    /// <summary>Visible, active NPCs (fair vision) as traits.</summary>
    public static List<NpcTraits> VisibleNpcs(Player p)
    {
        var screen = Visibility.Screen;
        var list = new List<NpcTraits>();
        foreach (var n in Main.npc)
            if (n.active && Visibility.IsEntityVisible(n, screen, p)) list.Add(Traits(n));
        return list;
    }

    /// <summary>Vector (tiles) from the player's centre to the nearest point of the NPC's hitbox.</summary>
    public static Vector2 Offset(Player p, NPC n)
    {
        var c = p.Center;
        var box = n.Hitbox;
        float nx = Math.Clamp(c.X, box.Left, box.Right), ny = Math.Clamp(c.Y, box.Top, box.Bottom);
        return new Vector2(nx - c.X, ny - c.Y) / 16f;
    }

    /// <summary>Line of sight for a shot: vanilla's CanHitLine, or a straight shot from the player's centre to the NPC's
    /// centre that gets through (<see cref="LineOfFire.Clear"/> on the real tiles). CanHitLine treats a 1-tall gap
    /// between two solid tiles as closed (it checks the tiles above and below each step), so it said no through a
    /// bunker's 1-tile window that a Musket ball flies through (engine probe, 191/192-pirates-bunker: from a stone box
    /// with 1-tile windows the bot fired 0 shots in 5 min at pirates 2-20 tiles away; dev_npcs: canHitLine false,
    /// shotClear true). Vanilla shooters (Pirate Deadeyes, Goblin Archers) decide with Collision.CanHit, the same
    /// test, so they don't fire back through such a window.</summary>
    public static bool LineOfSight(Player p, NPC n) =>
        Collision.CanHitLine(p.position, p.width, p.height, n.position, n.width, n.height) || StraightShot(p, n);

    private static readonly (uint Tick, int Type, int Px, int Py, int Nx, int Ny, bool Clear)[] ShotCache =
        new (uint, int, int, int, int, int, bool)[Main.maxNPCs];

    /// <summary>
    /// Does a straight shot (a Musket ball, a level arrow) from the player's centre get to <paramref name="n"/>'s centre
    /// (<see cref="LineOfFire.Clear"/> on the fair-vision grid: a projectile-sized box swept against solid tiles)? Stricter
    /// than <see cref="LineOfSight"/> (vanilla CanHitLine), which said yes past a ledge's corner the bullet hits (engine
    /// probe: a Skeleton Archer on a shelf above, auto-defend fired 88 % of 30 s and dealt 0). Kept per NPC for 6 ticks
    /// while neither moves a tile. Things that pass through blocks and bosses are not checked (true).
    /// </summary>
    public static bool ShotClear(Player p, NPC n) => n.noTileCollide || n.boss || StraightShot(p, n);

    /// <summary>The swept straight-shot test of <see cref="ShotClear"/> for every NPC (no exception for bosses or
    /// NPCs that pass through blocks), cached the same way.</summary>
    private static bool StraightShot(Player p, NPC n)
    {
        int id = n.whoAmI;
        int px = (int)(p.Center.X / 16f), py = (int)(p.Center.Y / 16f), nx = (int)(n.Center.X / 16f), ny = (int)(n.Center.Y / 16f);
        uint now = Main.GameUpdateCount;
        if (id >= 0 && id < Main.maxNPCs)
        {
            var c = ShotCache[id];
            if (c.Tick != 0 && now >= c.Tick && now - c.Tick < 6 && c.Type == n.type && c.Px == px && c.Py == py && c.Nx == nx && c.Ny == ny)
                return c.Clear;
        }
        bool clear = LineOfFire.Clear(LineOfFire.Solid(new GameTileGrid(p), unknownBlocks: false), p.Center.X / 16f, p.Center.Y / 16f,
            n.Center.X / 16f, n.Center.Y / 16f, LineOfFire.ShotHalfTiles, Math.Min(n.width, n.height) / 32f);
        if (id >= 0 && id < Main.maxNPCs) ShotCache[id] = (now == 0 ? 1u : now, n.type, px, py, nx, ny, clear);
        return clear;
    }

    /// <summary>Stands a walk reaches within <see cref="LineOfFire.SearchTiles"/> (no digging or building, safe, off rims)
    /// with a clear straight shot at <paramref name="n"/> (<see cref="LineOfFire.ShotStands"/>, and vanilla's raw-tile
    /// CanHitLine from there, as the defence's own target test), nearest first.</summary>
    public static List<TilePoint> FireStands(Player p, NPC n, GameTileGrid grid, TilePoint here, int safeFall, float range)
    {
        var fire = LineOfFire.ShotStands(grid, here, n.Center.X / 16f, n.Center.Y / 16f, range, safeFall, LineOfFire.SearchTiles,
            Math.Min(n.width, n.height) / 32f);
        fire.RemoveAll(st =>
        {
            var (cx, cy) = LineOfFire.Centre(st);
            var pos = new Vector2(cx * 16f - p.width / 2f, cy * 16f - p.height / 2f);
            return !Collision.CanHitLine(pos, p.width, p.height, n.position, n.width, n.height);
        });
        return fire;
    }

    /// <summary>
    /// Nearest visible attackable NPC the weapon can hit right now (<see cref="ThreatRules"/>): within melee reach, or
    /// within the ranged band's max with line of sight; an NPC that hurt the player by contact within the last second
    /// also counts up to one tile beyond melee reach. Distances are to the nearest point of the NPC's hitbox
    /// (<see cref="Offset"/>). Null if none.
    /// </summary>
    public static NPC? NearestThreat(Player p, Weapon w)
    {
        var screen = Visibility.Screen;
        NPC? best = null;
        float bestDist = float.MaxValue;
        foreach (var n in Main.npc)
        {
            if (!n.active || !TargetRules.IsAttackable(Traits(n)) || !Visibility.IsEntityVisible(n, screen, p)) continue;
            float d = Offset(p, n).Length();
            if (d >= bestDist) continue;
            int sinceContact = TicksSinceContact(n);
            if (d > ThreatRules.Range(w.Style, w.Reach, sinceContact)) continue;
            // Melee too: a swing through a wall does nothing (the metrics counted a Zombie behind one as hittable).
            if (!ThreatRules.RecentContact(sinceContact) && !ClearHit(p, n, w.Style)) continue;
            best = n;
            bestDist = d;
        }
        return best;
    }

    // ---- reachability ---------------------------------------------------------------------------------------------

    private static readonly Reachability Reach = new();
    private static readonly (int Type, uint Tick, ReachWhy Why)[] ReachCache = new (int, uint, ReachWhy)[Main.maxNPCs];

    /// <summary>Checks worked out (not served from the cache) since the game started.</summary>
    public static int ReachChecks { get; private set; }

    /// <summary>Checks whose search ran out of positions (counted as reachable) since the game started.</summary>
    public static int ReachBudgetHits { get; private set; }

    /// <summary>
    /// Can this visible hostile get at the player soon (<see cref="Reachability.Threatens"/>)? Only those make
    /// auto-defend engage, dodge or back off: a Zombie pressing against a wall between it and the player doesn't (user
    /// report: "auto defense triggers even though the enemy can't physically reach me since there is a wall in between").
    /// The walk is searched on the fair-vision grid (unknown cells open only next to seen open ones) and kept for
    /// <see cref="Reachability.CacheTicks"/> per NPC slot.
    /// </summary>
    public static bool CanReach(Player p, NPC n) => ReachReason(p, n) != ReachWhy.None;

    /// <summary>Why <see cref="CanReach"/> says yes (<see cref="ReachWhy.None"/>: it can't get at the player), for the
    /// line auto-defend logs when it engages.</summary>
    public static ReachWhy ReachReason(Player p, NPC n)
    {
        bool shooter = IsShooter(n) || LosShooter(n);
        return Reachability.Why(n.noTileCollide, n.boss, ThreatRules.ContactWithin(TicksSinceContact(n), ThreatRules.ReachContactTicks),
            shooter && ShotsPassTiles(n), shooter && !ShotsPassTiles(n) && Collision.CanHit(n.position, n.width, n.height, p.position, p.width, p.height),
            () => WalkReach(p, n));
    }

    /// <summary>Can the hostile's body get to the player (the reach search alone: no shots, contact or boss rule)?</summary>
    public static bool BodyCanReach(Player p, NPC n) => n.noTileCollide || WalkReach(p, n) != ReachWhy.None;

    private static ReachWhy WalkReach(Player p, NPC n)
    {
        int id = n.whoAmI;
        if (id < 0 || id >= Main.maxNPCs) return ReachWhy.Budget;
        var c = ReachCache[id];
        uint now = Main.GameUpdateCount;
        if (c.Tick != 0 && c.Type == n.type && now >= c.Tick && now - c.Tick < Reachability.CacheTicks) return c.Why;
        using var perf = Observe.Perf.Measure("reflex.reach");
        ReachChecks++;
        Reach.CanReach(new GameTileGrid(p), MoveOf(n), Body(n), Cells(p.position, p.width, p.height), OpensDoors(n));
        var why = Reach.LastWhy;
        if (why == ReachWhy.Budget) ReachBudgetHits++;
        ReachCache[id] = (n.type, now == 0 ? 1u : now, why);
        return why;
    }

    /// <summary>How the hostile moves for the reach search: wall spiders climb (<see cref="IsWallClimber"/>), other
    /// noGravity ones fly, slimes hop, the rest walk.</summary>
    public static ReachMove MoveOf(NPC n) =>
        IsWallClimber(n) ? ReachMove.Climber
        : n.noGravity ? ReachMove.Flyer
        : n.aiStyle is NPCAIStyleID.Slime or NPCAIStyleID.KingSlime ? ReachMove.Hopper : ReachMove.Walker;

    /// <summary>Wall-climbing spiders: vanilla's spider AI (the forms on a background wall) and their walking forms,
    /// which turn into the wall form wherever a wall is behind them (wiki: Wall Creeper, Black Recluse, Blood Crawler,
    /// Jungle Creeper, Desert Scorpion). Solid tiles stop them.</summary>
    public static bool IsWallClimber(NPC n) => !n.noTileCollide && (n.aiStyle == NPCAIStyleID.Spider || n.type is NPCID.WallCreeper
        or NPCID.WallCreeperWall or NPCID.BlackRecluse or NPCID.BlackRecluseWall or NPCID.BloodCrawler or NPCID.BloodCrawlerWall
        or NPCID.JungleCreeper or NPCID.JungleCreeperWall or NPCID.DesertScorpionWalk or NPCID.DesertScorpionWall);

    /// <summary>The hostile's body cells for the reach search: as many cells as its hitbox is wide / tall (rounded up)
    /// from the cell its top-left corner is in, so a 22 px bat counts 2 cells wide wherever it is (it fits a 2-wide gap,
    /// not a 1-wide one, as in vanilla).</summary>
    private static CellRect Body(NPC n)
    {
        int x0 = (int)MathF.Floor(n.position.X / 16f), y1 = (int)MathF.Floor((n.position.Y + Math.Max(1, n.height) - 1) / 16f);
        int w = Math.Max(1, (int)MathF.Ceiling(n.width / 16f)), h = Math.Max(1, (int)MathF.Ceiling(n.height / 16f));
        return new CellRect(x0, y1 - h + 1, x0 + w - 1, y1);
    }

    /// <summary>Short name of a reach reason for logs: walk, fly, climb, dig, contact, boss, shot, budget, far,
    /// unknown-cells, touching.</summary>
    public static string ReachName(ReachWhy why) => why switch
    {
        ReachWhy.UnknownCells => "unknown-cells",
        _ => why.ToString().ToLowerInvariant(),
    };

    private static CellRect Cells(Vector2 pos, int w, int h) =>
        new((int)MathF.Floor(pos.X / 16f), (int)MathF.Floor(pos.Y / 16f),
            (int)MathF.Floor((pos.X + Math.Max(1, w) - 1) / 16f), (int)MathF.Floor((pos.Y + Math.Max(1, h) - 1) / 16f));

    /// <summary>Shooters whose shots pass through tiles: Fire Imps' Burning Spheres, Goblin Sorcerers' Chaos Balls,
    /// Dark Casters' Water Spheres (all three are 1-life NPCs flying through blocks, <see cref="IsShotNpc"/>).</summary>
    public static bool ShotsPassTiles(NPC n) => n.type is NPCID.FireImp or NPCID.GoblinSorcerer or NPCID.DarkCaster or NPCID.RuneWizard;

    /// <summary>Shooters of tile-bound shots: a threat with a clear line to the player (Collision.CanHit). Demons and
    /// Voodoo Demons too: their Demon Sickles are stopped by any block and a Demon doesn't fire while blocked (wiki;
    /// measured in the engine, hellmobs benchmarks: the sickle projectile collides with tiles), so a wall or a shelter
    /// between it and the player keeps it out (they used to count as firing through blocks).</summary>
    public static bool LosShooter(NPC n) => n.type is NPCID.GoblinArcher or NPCID.SkeletonArcher or NPCID.ElfArcher
        or NPCID.Demon or NPCID.VoodooDemon || IsPirateShooter(n);

    /// <summary>The Pirate Invasion's shooters: Deadeyes (bullet volleys), Crossbowers (Flaming Arrows), the Captain
    /// (cannonballs) and the Flying Dutchman's cannons. None of their shots pass blocks (wiki: "pirates have no piercing
    /// attacks"). Measured in the engine (190-pirates-open-kite, real kit, 400 life, defense 41): bullets and Flaming
    /// Arrows were about half of all hits on open ground while attack all shot the nearest Deckhand first.</summary>
    public static bool IsPirateShooter(NPC n) => n.type is NPCID.PirateDeadeye or NPCID.PirateCrossbower
        or NPCID.PirateCaptain or NPCID.PirateShipCannon;

    /// <summary>A caster's shot that is an NPC, not a projectile: the Fire Imp's Burning Sphere, the Goblin Sorcerer's
    /// Chaos Ball, the Dark Caster's Water Sphere. 1 life (so never a target, <see cref="TargetRules"/>), flies straight
    /// through blocks, hurts on contact. Measured in the engine (hellmobs benchmarks): the hits came as NPC contact hits
    /// "Burning Sphere", and the projectile dodge never saw them (it reads Main.projectile only): auto-defend dodged them
    /// only once one was within <see cref="ThreatRules.DangerTiles"/>. They are forecast like projectiles now
    /// (<see cref="ShotNpcs"/>).</summary>
    public static bool IsShotNpc(NPC n) => n.type is NPCID.BurningSphere or NPCID.ChaosBall or NPCID.WaterSphere;

    /// <summary>Every visible shot NPC (<see cref="IsShotNpc"/>) as <see cref="EnemyMotion"/> (tiles), for the projectile
    /// dodge (<see cref="ProjectileThreats"/>). Fair: on screen and visible.</summary>
    public static List<EnemyMotion> ShotNpcs(Player p, ScreenRect screen)
    {
        var list = new List<EnemyMotion>();
        foreach (var n in Main.npc)
            if (n.active && IsShotNpc(n) && n.damage > 0 && Visibility.IsEntityVisible(n, screen, p))
                list.Add(new EnemyMotion(n.Center.X / 16f, n.Center.Y / 16f, n.width / 32f, n.height / 32f,
                    n.velocity.X / 16f, n.velocity.Y / 16f, 0f, MaxFall: 1f, GroundFriction: 0f));
        return list;
    }

    /// <summary>Does this hostile get through a closed door (wiki, Fighter AI: most fighters always, zombies and
    /// skeletons only during a Blood Moon; the Goblin Peon breaks it)? Every walker counts during a Blood Moon.</summary>
    public static bool OpensDoors(NPC n) =>
        (Main.bloodMoon && !n.noGravity) || DoorOpeners.Contains(n.type);

    private static readonly HashSet<int> DoorOpeners = new()
    {
        NPCID.BigBoned, NPCID.ShortBones, NPCID.GoblinPeon, NPCID.GoblinThief, NPCID.GoblinWarrior, NPCID.AngryBones,
        NPCID.DoctorBones, NPCID.TheGroom, NPCID.TheBride, NPCID.GoblinScout, NPCID.Mummy, NPCID.DarkMummy, NPCID.LightMummy,
        NPCID.BloodMummy, NPCID.Werewolf, NPCID.PossessedArmor, NPCID.Vampire, NPCID.Frankenstein, NPCID.FaceMonster,
        NPCID.Lihzahrd, NPCID.PirateDeckhand, NPCID.PirateCorsair, NPCID.ZombieMushroom, NPCID.ZombieMushroomHat,
        NPCID.RustyArmoredBonesAxe, NPCID.RustyArmoredBonesFlail, NPCID.RustyArmoredBonesSword,
        NPCID.RustyArmoredBonesSwordNoArmor, NPCID.BlueArmoredBones, NPCID.BlueArmoredBonesMace,
        NPCID.BlueArmoredBonesNoPants, NPCID.BlueArmoredBonesSword, NPCID.HellArmoredBones,
        NPCID.HellArmoredBonesSpikeShield, NPCID.HellArmoredBonesMace, NPCID.HellArmoredBonesSword, NPCID.BoneLee,
        NPCID.AngryBonesBig, NPCID.AngryBonesBigMuscle, NPCID.AngryBonesBigHelmet, NPCID.Scarecrow6, NPCID.Scarecrow7,
        NPCID.Scarecrow8, NPCID.Scarecrow9, NPCID.Scarecrow10, NPCID.Splinterling, NPCID.ZombieElf, NPCID.ZombieElfBeard,
        NPCID.ZombieElfGirl, NPCID.GingerbreadMan, NPCID.GrayGrunt, NPCID.GigaZapper, NPCID.VortexSoldier, NPCID.Butcher,
        NPCID.CreatureFromTheDeep, NPCID.Fritz, NPCID.Nailhead, NPCID.BloodZombie, NPCID.SolarSpearman,
        NPCID.ZombieMerman, NPCID.MaggotZombie,
    };

    /// <summary>Can the weapon's hit get through to <paramref name="n"/> (nothing solid in between)? Melee: vanilla's
    /// swing check (Collision.CanHit, or the NPC passes through tiles); ranged: line of sight.</summary>
    public static bool ClearHit(Player p, NPC n, WeaponStyle style) => style == WeaponStyle.Melee
        ? n.noTileCollide || Collision.CanHit(p.position, p.width, p.height, n.position, n.width, n.height)
        : LineOfSight(p, n);

    /// <summary>What auto-defend sees this tick (<see cref="DefendScan"/>).</summary>
    /// <param name="Target">The threat to shoot/swing at: in reach (<see cref="ThreatRules"/>), lowest
    /// <see cref="ThreatRules.Priority"/> (nearest after a short look-ahead, so a diving flyer comes first). Null if none.</param>
    /// <param name="Danger">A visible hostile is within <see cref="ThreatRules.DangerTiles"/> (hittable or not).</param>
    /// <param name="Nearby">Every visible hostile within <see cref="DodgeTiles"/>, for evasion (the target included).</param>
    /// <param name="NearestFlyer">Distance (tiles) to the nearest visible flying hostile (noGravity), +∞ if none: near a
    /// fatal drop a flyer can reach the player mid-jump over it (<see cref="RimGuard.FlyerAlertTiles"/>).</param>
    /// <param name="Passing">What passing fire may shoot at without stopping the walk: <paramref name="Target"/>, else
    /// the best hostile that can't reach the player but can be hit (clear line, in reach / range). Never engaged.</param>
    /// <param name="Unreachable">Visible hostiles within <see cref="DodgeTiles"/> left out because they can't get at the
    /// player (<see cref="CanReach"/>).</param>
    public readonly record struct DefendView(NPC? Target, bool Danger, List<NPC> Nearby, float NearestFlyer = float.PositiveInfinity,
        NPC? Passing = null, int Unreachable = 0);

    /// <summary>Every visible hostile projectile that does damage, as <see cref="EnemyMotion"/> (tiles), with its fall
    /// estimated from last tick's vertical speed (<paramref name="seen"/>: the caller's per-projectile memory, sized
    /// Main.maxProjectiles + 1; stingers drop after a few ticks). Fair: only projectiles on screen and lit.</summary>
    /// <param name="extraUpdates">Count the shot's extra updates per tick in its speed (Golem's Eye Beam moves twice a
    /// tick: forecast at half its speed the dodge started ~11 ticks before the hit). Shortcut: only Golem's fight asks
    /// for it; the other bosses' forecasts were tuned without it (needs the boss regression before turning it on). Always on
    /// in a Celestial Pillar's zone: the Floaters' Nebula Lasers and the Storm Divers' Vortex Lasers move 3 times a tick
    /// (8 px/tick × 3), forecast at a third of their speed the dodge started far too late.</param>
    public static List<EnemyMotion> HostileShots(Player p, (uint Tick, int Type, int Identity, float VX, float VY)[] seen, ScreenRect screen,
        bool extraUpdates = false)
    {
        var shots = new List<EnemyMotion>();
        extraUpdates |= InPillarZone(p);
        foreach (var pr in Main.projectile)
        {
            if (!pr.active || !pr.hostile || pr.damage <= 0 || !Visibility.IsEntityVisible(pr, screen, p)) continue;
            // Lasers (Moon Lord's Phantasmal Deathray) hurt along a beam, not at their origin: BeamThreat handles them.
            if (IsBeam(pr.type)) continue;
            var last = seen[pr.whoAmI];
            float per = extraUpdates ? 1 + pr.extraUpdates : 1;
            float vx = pr.velocity.X * per / 16f, vy = pr.velocity.Y * per / 16f;
            bool tracked = last.Tick == Main.GameUpdateCount - 1 && last.Type == pr.type && last.Identity == pr.identity;
            // Speeding up along its line (a Demon Sickle: 0.2 → 12 px/tick): forecast the speed-up. Checked before gravity:
            // a sickle flying down speeds up its vertical speed too, and read as gravity it was forecast to curve down
            // instead of coming on (engine: sickles from 60° above hit 3 of 4 times while the dodge ran the wrong way).
            float growth = tracked ? ProjectileThreats.EstimateGrowth(vx, vy, last.VX, last.VY) : 1f;
            float g = tracked && growth == 1f ? ProjectileThreats.EstimateGravity(vy, last.VY) : 0f;
            seen[pr.whoAmI] = (Main.GameUpdateCount, pr.type, pr.identity, vx, vy);
            // Plantera's Thorn Ball (vanilla AI 14): falls at 0.2 px/tick², bounces off floors and walls at 0.9, rolls at 0.97
            // a tick. Forecast as a stopping shot it hit 46 times in 5 fights while counted "near" 37 times (engine).
            bool ball = pr.type == ProjectileID.ThornBall;
            // The Evolution Beast's Nebula Sphere homes on the player (AI 107: 5 px/tick, inertia 10): forecast as a straight
            // shot, every sidestep looked clear while it turned after the player.
            float homing = pr.type == ProjectileID.NebulaSphere ? 5f / 16f : 0f;
            float cy = pr.Center.Y / 16f;
            // The Alien Queen's goop falls only after 15 ticks and is aimed with the fall in: forecast its whole arc.
            if (pr.type == ProjectileID.VortexAcid) (cy, vy, g) = PillarRules.GoopForecast(pr.ai[0], cy, vy);
            shots.Add(new EnemyMotion(pr.Center.X / 16f, cy, pr.width / 32f, pr.height / 32f,
                vx, vy, ball || homing > 0f ? (ball ? 0.2f / 16f : 0f) : g, MaxFall: 1f, GroundFriction: ball ? 0.97f : 0f,
                Growth: homing > 0f ? 1f : growth, Bounce: ball ? 0.9f : 0f, Homing: homing));
        }
        shots.AddRange(ChargingLasers(p, screen));
        return shots;
    }

    /// <summary>The volleys visible Storm Divers are charging (<see cref="PillarRules.StormDiverFireIn"/>), as shots that fly
    /// at the player when they fire (a <see cref="Lunge"/> from the muzzle; half a tile wide: the 4 lasers spread ±5°).
    /// The charge is the Diver levelling its rifle at the player in a clear line, what the player sees.</summary>
    public static IEnumerable<EnemyMotion> ChargingLasers(Player p, ScreenRect screen)
    {
        foreach (var n in Main.npc)
        {
            if (!n.active || n.type != NPCID.VortexRifleman || !Visibility.IsEntityVisible(n, screen, p)) continue;
            var o = p.Center - n.Center;
            if (PillarRules.StormDiverFireIn(n.ai[3], o.X, o.Y, Collision.CanHitLine(n.Center, 0, 0, p.Center, 0, 0)) is not { } at) continue;
            var (mx, my) = PillarRules.StormDiverMuzzle(o.X < 0f ? -1 : 1);
            yield return new EnemyMotion(n.Center.X / 16f + mx, n.Center.Y / 16f + my, 0.5f, 0.5f, n.velocity.X / 16f, n.velocity.Y / 16f,
                Lunge: PillarRules.StormDiverLaser(at));
        }
    }

    /// <summary>The player is in a Celestial Pillar's zone (the game's tower-zone flags: its coloured sky).</summary>
    public static bool InPillarZone(Player p) => p.ZoneTowerSolar || p.ZoneTowerVortex || p.ZoneTowerNebula || p.ZoneTowerStardust;

    /// <summary>Beams: they hurt along a long line from where they start (the Phantasmal Deathray of Moon Lord and its
    /// True Eyes), not as a box at their position.</summary>
    public static bool IsBeam(int type) => type is ProjectileID.PhantasmalDeathray;

    /// <summary>Hostiles that hurt from afar with projectiles (<see cref="ThreatRules.RangedShooterDefendTiles"/>): the
    /// Underworld's Demons and Voodoo Demons (sickles through blocks), Fire Imps (burning spheres), the Goblin Army's
    /// Archers (arrows: most of the hits in the spawn-camp engine scenario), the Hardmode caverns' Skeleton Archers
    /// (Flaming Arrows, 50-70 a hit: one killed the bot on a rope descent in instance 0) and the teleporting casters
    /// (<see cref="IsCaster"/>).</summary>
    public static bool IsShooter(NPC n) => n.type is NPCID.Demon or NPCID.VoodooDemon or NPCID.FireImp or NPCID.GoblinArcher
        or NPCID.SkeletonArcher || IsPirateShooter(n) || IsCaster(n);

    /// <summary>Casters that teleport next to the player and fire through blocks, frail and stopped by any hit: the Goblin
    /// Sorcerer (40 life; a hit cancels its Chaos Ball volley until its next teleport, wiki), the Dungeon's Dark Caster
    /// and the Underworld's Fire Imp (70 life, 16 defense; it teleports within ~20 tiles every ~11 s and casts three
    /// Burning Spheres through blocks, 2 s wind-up then one every 1.67 s; a hit stops the volley until its next
    /// teleport, wiki). They come first (<see cref="ThreatRules.CasterPriorityTiles"/>): in the engine scenario a box
    /// beside a goblin crowd died to Chaos Balls (42-56 hits) while the sword only reached the melee goblins.</summary>
    public static bool IsCaster(NPC n) => n.type is NPCID.GoblinSorcerer or NPCID.DarkCaster or NPCID.FireImp or NPCID.RuneWizard;

    /// <summary>Hostiles this close (tiles) are forecast by auto-defend's evasion.</summary>
    public const float DodgeTiles = 16f;

    /// <summary>Auto-defend's view of the visible hostiles (fair vision): which one to attack, whether one is close
    /// enough to dodge even without a shot, and the ones nearby for the contact forecast.</summary>
    /// <summary>Distance (tiles) to the nearest visible hostile auto-defend could fight (within its ranged defend
    /// range), or 0 when there is none: auto-defend's weapon choice takes a weapon that reaches it.</summary>
    public static float NearestThreatTiles(Player p)
    {
        var screen = Visibility.Screen;
        float best = float.MaxValue;
        foreach (var n in Main.npc)
        {
            if (!n.active || IsShotNpc(n) || !TargetRules.IsAttackable(Traits(n))) continue;
            float d = Offset(p, n).Length();
            if (d >= best || d > (IsShooter(n) ? ThreatRules.RangedShooterDefendTiles : ThreatRules.RangedDefendTiles)) continue;
            if (!Visibility.IsEntityVisible(n, screen, p)) continue;
            best = d;
        }
        return best == float.MaxValue ? 0f : best;
    }

    public static DefendView DefendScan(Player p, Weapon w)
    {
        var screen = Visibility.Screen;
        NPC? best = null;
        float bestScore = float.MaxValue;
        // The target kept from the last ticks (TargetHold): still the same NPC, and is it still a valid target?
        int heldId = DefendHold.HeldId;
        if (heldId >= 0 && (!Main.npc[heldId].active || Main.npc[heldId].type != _defendHeldType)) heldId = -1;
        bool heldValid = false, heldHit = false, bestHit = false;
        float heldScore = float.MaxValue;
        bool danger = false;
        float flyer = float.PositiveInfinity;
        var nearby = new List<NPC>();
        GameTileGrid? grid = null;
        NPC? passing = null;
        float passingScore = float.MaxValue;
        int unreachable = 0;
        foreach (var n in Main.npc)
        {
            if (!n.active || IsShotNpc(n) || !Visibility.IsEntityVisible(n, screen, p)) continue;
            var traits = Traits(n);
            bool attackable = TargetRules.IsAttackable(traits);
            // Can't be hurt but hurts on contact (a Tortured Soul): dodged and kept off a rim, never shot at.
            if (!attackable && !TargetRules.IsUntouchableHazard(traits, n.damage)) continue;
            if (ThreatRules.Harmless(n.damage, IsShooter(n) || LosShooter(n), n.velocity.LengthSquared() > 0.01f)) continue;
            var off = Offset(p, n);
            float d = off.Length();
            float range = ThreatRules.Range(w.Style, w.Reach, int.MaxValue, IsShooter(n));
            // Beyond every distance below: nothing to decide (and no reach search).
            if (d > Math.Max(DodgeTiles, n.noGravity ? Math.Max(range, RimGuard.FlyerAlertTiles) : range)) continue;
            if (!CanReach(p, n))
            {
                // Can't get at the player (a wall, a closed door, a gap, a floor in between): no engaging, dodging,
                // turning or backing off for it. Passing fire may still shoot it if the weapon's hit gets through.
                if (d <= DodgeTiles) unreachable++;
                if (!attackable || CultistRules.NeverShoot(n.type) || d > range) continue;
                if (n.type == NPCID.VoodooDemon && VoodooHold(p, n, grid ??= new GameTileGrid(p))) continue;
                float ps = ThreatRules.Priority(d, 0f, IsShooter(n), IsCaster(n));
                if (ps < passingScore && ClearHit(p, n, w.Style) && (w.Style != WeaponStyle.Ranged || (ShotClear(p, n) && !Futile(n))))
                {
                    passing = n;
                    passingScore = ps;
                }
                continue;
            }
            if (d <= DodgeTiles) nearby.Add(n);
            if (n.noGravity && d < flyer) flyer = d;
            if (d <= ThreatRules.DangerTiles) danger = true;
            if (!attackable) continue;
            // A Voodoo Demon over lava is dodged but never made the target: holding fire on a chosen target still let
            // auto-defend kill it over the lava (engine scenario 63-voodoo-demon-island-defend: the Wall of Flesh came in
            // 3 of 5 runs; excluded from targeting, 0 of 3), so it is shot only once it is over solid ground.
            if (n.type == NPCID.VoodooDemon && VoodooHold(p, n, grid ??= new GameTileGrid(p))) continue;
            int sinceContact = TicksSinceContact(n);
            bool shooter = IsShooter(n);
            if (d > ThreatRules.Range(w.Style, w.Reach, sinceContact, shooter)) continue;
            float closing = ThreatRules.ClosingSpeed(off.X, off.Y, (n.velocity.X - p.velocity.X) / 16f, (n.velocity.Y - p.velocity.Y) / 16f);
            // The one that is hitting the player comes first (and takes the target over at once, TargetHold).
            bool hitUs = ThreatRules.RecentContact(sinceContact);
            float score = ThreatRules.Priority(d, closing, shooter, IsCaster(n)) - (hitUs ? ThreatRules.AttackerPriorityTiles : 0f);
            bool held = n.whoAmI == heldId;
            if (score >= bestScore && !held) continue;
            // A straight shot that would hit a ledge's corner or a lip on the way is no target either: the line-of-fire
            // reflex steps to where one gets through (Reflexes.ShooterTick).
            if (ThreatRules.NeedsLineOfSight(w.Style, sinceContact) && (!LineOfSight(p, n) || !ShotClear(p, n) || Futile(n))) continue;
            // A swing at a reachable hostile behind a block (around a corner) does nothing yet: it stays nearby (dodged)
            // and becomes the target once the swing gets through.
            if (w.Style == WeaponStyle.Melee && !ThreatRules.RecentContact(sinceContact) && !ClearHit(p, n, w.Style)) continue;
            if (held)
            {
                heldValid = true;
                heldScore = score;
                heldHit = hitUs;
            }
            if (score >= bestScore) continue;
            best = n;
            bestScore = score;
            bestHit = hitUs;
        }
        // Keep the target until it dies, leaves reach or another is clearly more dangerous for a while (no flipping
        // between two hostiles several times a second).
        if (DefendHold.Tick(Main.GameUpdateCount, heldValid, heldScore, best?.whoAmI, bestScore, bestHit && !heldHit) is { } keep)
        {
            best = Main.npc[keep];
            _defendHeldType = best.type;
        }
        return new DefendView(best, danger, nearby, flyer, best ?? passing, unreachable);
    }

    private static bool Futile(NPC n) => FutileShots.Blocked(n.whoAmI, n.type, Main.GameUpdateCount);

    /// <summary>Auto-defend's target hysteresis (<see cref="TargetHold"/>).</summary>
    public static readonly TargetHold DefendHold = new();
    private static int _defendHeldType = -1;

    /// <summary>A visible hostile the weapon layer may use the weapon on (<see cref="OpportunisticFire"/>).</summary>
    public readonly record struct FireTarget(NPC Npc, FireCandidate C);

    /// <summary>
    /// Every visible attackable hostile within <paramref name="maxTiles"/> as <see cref="OpportunisticFire"/> sees it
    /// (fair vision). Never town NPCs, critters or friendlies (<see cref="TargetRules"/>), never a Cultist decoy or a
    /// Voodoo Demon over lava; <paramref name="exclude"/> drops more (a worm's own segments). Clear: melee = vanilla's
    /// swing check (Collision.CanHit, or the NPC passes through tiles); ranged = line of sight.
    /// </summary>
    public static List<FireTarget> FireTargets(Player p, Weapon w, float maxTiles, Func<NPC, bool>? exclude = null)
    {
        var screen = Visibility.Screen;
        var list = new List<FireTarget>();
        GameTileGrid? grid = null;
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0 || !TargetRules.IsAttackable(Traits(n)) || !Visibility.IsEntityVisible(n, screen, p)) continue;
            if (CultistRules.NeverShoot(n.type) || (exclude != null && exclude(n))) continue;
            var off = Offset(p, n);
            float d = off.Length();
            if (d > maxTiles) continue;
            if (n.type == NPCID.VoodooDemon && VoodooHold(p, n, grid ??= new GameTileGrid(p))) continue;
            bool clear = ClearHit(p, n, w.Style);
            float closing = ThreatRules.ClosingSpeed(off.X, off.Y, (n.velocity.X - p.velocity.X) / 16f, (n.velocity.Y - p.velocity.Y) / 16f);
            list.Add(new FireTarget(n, new FireCandidate(n.whoAmI, d, clear, n.life, closing, IsShooter(n), IsCaster(n))));
        }
        return list;
    }

    /// <summary>The hostile to use the weapon on now among <paramref name="targets"/> (<see cref="OpportunisticFire.Pick"/>):
    /// <paramref name="preferred"/> if hittable, else the best hittable one; null if none.</summary>
    public static NPC? PickFire(List<FireTarget> targets, Weapon w, float fireRange, int? preferred = null)
    {
        var cs = new List<FireCandidate>(targets.Count);
        foreach (var t in targets) cs.Add(t.C);
        return OpportunisticFire.Pick(cs, w.Style, w.Reach, fireRange, preferred, w.Stats.Damage) is { } id ? Main.npc[id] : null;
    }

    /// <summary>Every visible hostile that hurts on contact, as <see cref="ShaftGuard"/> sees it (fair vision: on screen
    /// and lit, or Hunter): walkers, hoppers (slime AI) and flyers (noGravity), flagged when they pass through tiles.</summary>
    public static List<ShaftIntruder> ShaftIntruders(Player p)
    {
        var screen = Visibility.Screen;
        var list = new List<ShaftIntruder>();
        foreach (var n in Main.npc)
        {
            if (!n.active || n.damage <= 0 || n.friendly || n.townNPC || !Visibility.IsEntityVisible(n, screen, p)) continue;
            var traits = Traits(n);
            if (!TargetRules.IsAttackable(traits) && !TargetRules.IsUntouchableHazard(traits, n.damage)) continue;
            var move = n.noGravity ? IntruderMove.Flyer
                : n.aiStyle is NPCAIStyleID.Slime or NPCAIStyleID.KingSlime ? IntruderMove.Hopper : IntruderMove.Walker;
            list.Add(new ShaftIntruder(n.Center.X / 16f, (n.position.Y + n.height) / 16f, n.velocity.X / 16f, move,
                (int)MathF.Ceiling(n.height / 16f), n.noTileCollide, n.GivenOrTypeName));
        }
        return list;
    }

    /// <summary>The target's hitbox and motion for <see cref="ContactPredictor"/>, in tiles. Slimes and King Slime
    /// lose 20% of their horizontal speed per tick on the ground (vanilla slime AI), so a landing doesn't slide on.
    /// A worm's body/tail segment (linked to its head by realLife) reports no velocity of its own: its motion is the one
    /// seen from its positions (<see cref="SegmentLinks.Velocity"/>, <see cref="SeenSegments"/>), so a Wyvern's body
    /// sweeping at the player is forecast instead of looking parked.</summary>
    public static EnemyMotion Motion(NPC n)
    {
        float vx = n.velocity.X / 16f, vy = n.velocity.Y / 16f;
        bool linked = SegmentLinks.HeadOf(n.whoAmI, n.realLife) != n.whoAmI;
        if (linked)
        {
            if (SeenSegmentsTick != Main.GameUpdateCount)
            {
                SeenSegmentsTick = Main.GameUpdateCount;
                SeenSegments.Prune(Main.GameUpdateCount);
            }
            var (sx, sy) = SeenSegments.Observe(n.whoAmI, n.Center.X / 16f, n.Center.Y / 16f, Main.GameUpdateCount);
            (vx, vy) = SegmentLinks.Velocity(true, vx, vy, sx, sy);
        }
        return new(n.Center.X / 16f, n.Center.Y / 16f, n.width / 32f, n.height / 32f, vx, vy,
            n.noGravity ? 0f : AttackTask.NpcGravityPx / 16f, GroundFriction: n.aiStyle is NPCAIStyleID.Slime or NPCAIStyleID.KingSlime ? 0.8f : 1f,
            Bounce: n.type == NPCID.SolarSroller && n.ai[0] == 6f ? PillarRules.SrollerBounce : 0f, Lunge: SolarLunge(n));
    }

    /// <summary>The leap a Selenian or the roll a curling Sroller is about to make at the player (it needs a clear line
    /// to start: none without one). Read from the windup and the walk after a landing, what the player sees.</summary>
    private static Lunge? SolarLunge(NPC n)
    {
        int? at = n.type switch
        {
            NPCID.SolarSolenian => PillarRules.SelenianLungeIn(n.ai[2]),
            NPCID.SolarSroller => PillarRules.SrollerRollIn(n.ai[0], n.ai[1]),
            _ => null,
        };
        if (at is not { } t || Main.LocalPlayer is not { active: true } p || !LineOfSight(p, n)) return null;
        return n.type == NPCID.SolarSolenian ? PillarRules.SelenianLunge(t) : PillarRules.SrollerRoll(t);
    }

    /// <summary>Where every linked worm segment was seen (shared by attack and auto-defend; fair: only segments that
    /// are looked at, i.e. visible ones, are observed).</summary>
    private static readonly SegmentTracker SeenSegments = new();
    private static uint SeenSegmentsTick;

    // ---- contact hits -------------------------------------------------------------------------------------------

    /// <summary>The game tick the local player last took a hit (any source; its knockback starts then). 0 = never.</summary>
    public static uint LastHurtTick { get; internal set; }

    /// <summary>The game tick the local player last hit an NPC (melee or projectile). 0 = never.</summary>
    public static uint LastHitNpcTick { get; internal set; }

    /// <summary>Ticks since the local player last hit an NPC, or int.MaxValue.</summary>
    public static int TicksSinceHitNpc =>
        LastHitNpcTick == 0 || LastHitNpcTick > Main.GameUpdateCount ? int.MaxValue : (int)Math.Min(int.MaxValue, Main.GameUpdateCount - LastHitNpcTick);

    /// <summary>Ticks since the local player last took a hit, or int.MaxValue.</summary>
    public static int TicksSinceHurt =>
        LastHurtTick == 0 || LastHurtTick > Main.GameUpdateCount ? int.MaxValue : (int)Math.Min(int.MaxValue, Main.GameUpdateCount - LastHurtTick);

    private static readonly (int Type, uint Tick)[] LastContact = new (int, uint)[Main.maxNPCs];

    /// <summary>The game tick an NPC last hurt the local player by touching it. 0 = never.</summary>
    public static uint LastContactHurtTick { get; private set; }

    /// <summary>Ticks since an NPC last hurt the local player by contact, or int.MaxValue.</summary>
    public static int TicksSinceContactHurt =>
        LastContactHurtTick == 0 || LastContactHurtTick > Main.GameUpdateCount ? int.MaxValue : (int)Math.Min(int.MaxValue, Main.GameUpdateCount - LastContactHurtTick);

    internal static void RecordContact(NPC npc)
    {
        LastContactHurtTick = Main.GameUpdateCount;
        if (npc.whoAmI >= 0 && npc.whoAmI < Main.maxNPCs) LastContact[npc.whoAmI] = (npc.type, Main.GameUpdateCount);
    }

    /// <summary>The last hostile projectile that hurt the local player: the tick (0 = never), its name, the side it came
    /// from (-1 left, +1 right: against its horizontal velocity at impact; 0 straight down/up) and the tile it hit at.
    /// Fair: it touched the body.</summary>
    public static ShotHit LastShotHit { get; private set; } = new(0, "", 0, 0, 0, 0f, 0f);

    /// <param name="VX">The projectile's velocity at impact (px/tick).</param>
    /// <param name="PassesTiles">The shot flies through blocks (a Rune Wizard's Rune Blast, a Burning Sphere): no block
    /// covers from it.</param>
    public readonly record struct ShotHit(uint Tick, string Name, int FromDir, int X, int Y, float VX, float VY, bool PassesTiles = false);

    /// <summary>
    /// A hostile projectile that is somebody's shot. Not falling blocks (Sand / Ebonsand / Crimsand / Pearlsand / Silt /
    /// Slush balls … falling on the body: vanilla's falling-tile AI; instance 0 took them for an unseen shooter and took
    /// cover from sand) and not traps and boulders (they don't aim at the player: the trap rules decide about them).
    /// </summary>
    public static bool IsShot(Projectile pr) => pr.hostile && pr.aiStyle != ProjAIStyleID.FallingTile && !IsTrapShot(pr.type);

    private static bool IsTrapShot(int type) => type is ProjectileID.Boulder or ProjectileID.BouncyBoulder or ProjectileID.LifeCrystalBoulder
        or ProjectileID.MiniBoulder or ProjectileID.RollingCactus or ProjectileID.RollingCactusSpike or ProjectileID.PoisonDartTrap
        or ProjectileID.SpikyBallTrap or ProjectileID.SpearTrap or ProjectileID.FlamethrowerTrap or ProjectileID.FlamesTrap
        or ProjectileID.GeyserTrap or ProjectileID.VenomDartTrap or ProjectileID.Explosives;

    /// <summary>A shot NPC (<see cref="IsShotNpc"/>: a Burning Sphere) hit the player: counts as a ranged hit for
    /// <see cref="UnderFire"/>, like a projectile's.</summary>
    internal static void RecordShotHit(NPC n)
    {
        int from = n.velocity.X > 0.5f ? -1 : n.velocity.X < -0.5f ? 1 : 0;
        LastShotHit = new ShotHit(Main.GameUpdateCount, n.GivenOrTypeName, from, (int)(n.Center.X / 16f), (int)(n.Center.Y / 16f),
            n.velocity.X, n.velocity.Y, PassesTiles: true);
    }

    internal static void RecordShotHit(Projectile pr)
    {
        if (!IsShot(pr)) return; // falling sand, a trap's dart, a boulder: nobody to answer
        int from = pr.velocity.X > 0.5f ? -1 : pr.velocity.X < -0.5f ? 1 : 0;
        LastShotHit = new ShotHit(Main.GameUpdateCount, Lang.GetProjectileName(pr.type).Value, from, (int)(pr.Center.X / 16f),
            (int)(pr.Center.Y / 16f), pr.velocity.X, pr.velocity.Y, PassesTiles: !pr.tileCollide);
    }

    /// <summary>Ticks since this NPC last hurt the local player by touching it, or int.MaxValue if it never did.</summary>
    public static int TicksSinceContact(NPC n)
    {
        if (n.whoAmI < 0 || n.whoAmI >= Main.maxNPCs) return int.MaxValue;
        var (type, tick) = LastContact[n.whoAmI];
        if (tick == 0 || type != n.type || tick > Main.GameUpdateCount) return int.MaxValue;
        uint dt = Main.GameUpdateCount - tick;
        return dt > int.MaxValue ? int.MaxValue : (int)dt;
    }

    // ---- weapons --------------------------------------------------------------------------------------------------

    /// <summary>Highest expected-DPS weapon usable right now (ammo / mana available), or null. Only a convenience for
    /// <c>attack</c> without <c>weapon</c> and for fallbacks: the LLM chooses weapons.</summary>
    /// <param name="targetDefense">The target's defense, so a low-damage fast weapon doesn't win against armor.</param>
    /// <param name="prefer">Prefer this style (a strategy's need) when any such weapon is usable.</param>
    /// <param name="useAmmo">Prefer weapons firing this ammo class (an ammo the LLM chose), when any is usable.</param>
    /// <param name="exclude">Never pick this item (the chosen weapon that just became unusable).</param>
    /// <param name="spare">Auto-defend: ammo item types it must not fire (<see cref="AmmoReserve"/>); a weapon with
    /// nothing else left counts as unusable, and its damage is that of the ammo auto-defend would fire.</param>
    /// <param name="targetTiles">How far the threat is (0 = unknown): melee that can't reach it loses to any weapon that can.</param>
    /// <param name="current">The weapon in use (a magic one keeps going while it can fire one shot; switching to one
    /// needs mana for several: <see cref="WeaponScoring.AutoEligible"/>).</param>
    public static Weapon? BestWeapon(Player p, int targetDefense = 0, WeaponStyle? prefer = null, int useAmmo = 0, Item? exclude = null,
        IReadOnlyCollection<int>? spare = null, Item? current = null, float targetTiles = 0f)
    {
        var candidates = Candidates(p, exclude, spare);
        int cur = current != null ? Locate(p, current) : -1;
        WeaponCandidate? best = null;
        if (useAmmo > 0)
            best = WeaponFallback.Pick(candidates.Where(c => p.inventory[c.Slot].useAmmo == useAmmo), targetDefense, prefer, cur, targetTiles);
        best ??= WeaponFallback.Pick(candidates, targetDefense, prefer, cur, targetTiles);
        return best is { } b ? new Weapon(b.Slot, p.inventory[b.Slot], b) : null;
    }

    /// <summary>Every weapon candidate in slots 0-57 (none while the player can't use items).</summary>
    public static List<WeaponCandidate> Candidates(Player p, Item? exclude = null, IReadOnlyCollection<int>? spare = null)
    {
        var list = new List<WeaponCandidate>();
        if (p.noItems || p.cursed) return list;
        for (int i = 0; i < 58; i++)
            if (!ReferenceEquals(p.inventory[i], exclude) && Candidate(p, i, spare) is { } c) list.Add(c);
        return list;
    }

    /// <summary>Where <paramref name="item"/> is now (slot 0-57): the same object, else the first item of its type
    /// (HeldItemLease and the player move items between slots). -1 if gone.</summary>
    public static int Locate(Player p, Item item)
    {
        for (int i = 0; i < 58; i++)
            if (ReferenceEquals(p.inventory[i], item) && !item.IsAir) return i;
        for (int i = 0; i < 58; i++)
            if (!p.inventory[i].IsAir && p.inventory[i].type == item.type) return i;
        return -1;
    }

    /// <summary>Slots 0-57 as Core's <see cref="AmmoOrder"/> sees them.</summary>
    public static AmmoSlot[] AmmoSlots(Player p)
    {
        var a = new AmmoSlot[AmmoOrder.SearchedSlots];
        for (int i = 0; i < a.Length; i++)
        {
            var it = p.inventory[i];
            a[i] = it.IsAir ? default : new AmmoSlot(it.ammo, it.type, it.stack, it.consumable ? it.value : 0);
        }
        return a;
    }

    private static Dictionary<int, string>? _ammoNames;

    /// <summary>A short name for an ammo class (<c>Item.useAmmo</c> / <c>Item.ammo</c>): "arrow", "bullet", "gel"…;
    /// otherwise the class's base item name, lower case. Null for 0.</summary>
    public static string? AmmoClassName(int ammoClass)
    {
        if (ammoClass <= 0) return null;
        _ammoNames ??= new Dictionary<int, string>
        {
            [AmmoID.Arrow] = "arrow", [AmmoID.Bullet] = "bullet", [AmmoID.Rocket] = "rocket", [AmmoID.Dart] = "dart",
            [AmmoID.Gel] = "gel", [AmmoID.FallenStar] = "fallen star", [AmmoID.Sand] = "sand", [AmmoID.Snowball] = "snowball",
            [AmmoID.Coin] = "coin", [AmmoID.Solution] = "solution", [AmmoID.Stake] = "stake", [AmmoID.Flare] = "flare",
        };
        return _ammoNames.TryGetValue(ammoClass, out var n) ? n : Lang.GetItemNameValue(ammoClass).ToLowerInvariant();
    }

    /// <summary>
    /// How much ammo the weapon has left: every inventory stack (ammo slots and main inventory) of the ammo type it
    /// uses; null if it uses none. Vanilla picks the next matching stack by itself when one runs out
    /// (<see cref="Player.ChooseAmmo"/>: ammo slots first, then the inventory), so this is the whole supply.
    /// </summary>
    public static int? AmmoCount(Player p, Item weapon)
    {
        if (weapon.useAmmo <= 0) return null;
        int n = 0;
        for (int i = 0; i < 58; i++)
        {
            var it = p.inventory[i];
            if (!it.IsAir && it.ammo == weapon.useAmmo && it.stack > 0) n += it.stack;
        }
        return n;
    }

    /// <summary>Is the chosen weapon still in the inventory (wherever a held-item swap put it) and usable (ammo / mana)?</summary>
    public static bool StillUsable(Player p, Weapon w, IReadOnlyCollection<int>? spare = null) =>
        Locate(p, w.Item) is var s and >= 0 && ReferenceEquals(p.inventory[s], w.Item) && Candidate(p, s, spare) is { Usable: true };

    /// <summary>The ammo auto-defend fires from <paramref name="weapon"/>: the cheapest stack not in
    /// <paramref name="spare"/> (<see cref="AmmoOrder.PickSparing"/>), or null (only spared ammo left).</summary>
    public static Item? SparingAmmo(Player p, Item weapon, IReadOnlyCollection<int> spare) =>
        AmmoOrder.PickSparing(AmmoSlots(p), weapon.useAmmo, spare, cheapest: true) is var i and >= 0 ? p.inventory[i] : null;

    /// <summary>Score inputs for inventory slot <paramref name="slot"/>, or null if the item isn't a weapon we use.</summary>
    /// <param name="spare">See <see cref="BestWeapon"/> (auto-defend's ammo rule); null = vanilla's ammo choice.</param>
    public static WeaponCandidate? Candidate(Player p, int slot, IReadOnlyCollection<int>? spare = null)
    {
        var it = p.inventory[slot];
        if (!IsWeapon(it)) return null;
        // Auto-defend (spare set) never throws a reserved thrown weapon (set_reflexes reserve_ammo: Beenades kept for a boss).
        if (spare != null && it.consumable && AmmoReserve.Types.Contains(it.type)) return null;

        Item? ammo = it.useAmmo <= 0 ? null : spare != null ? SparingAmmo(p, it, spare) ?? p.ChooseAmmo(it) : p.ChooseAmmo(it);
        if (ammo != null && IsExplosive(ammo.shoot) && !SafeRocket(ammo.type)) return null;
        // A rocket launcher only with rockets that leave tiles alone (Rocket I/III, Cluster Rocket I, Mini Nuke I).
        if (it.useAmmo == AmmoID.Rocket && (ammo == null || !SafeRocket(ammo.type))) return null;

        bool hasAmmo = it.useAmmo <= 0 || (spare != null ? SparingAmmo(p, it, spare) != null : p.HasAmmo(it));
        bool usable = hasAmmo && (it.mana <= 0 || p.CheckMana(it, -1, false, true));
        int damage = p.GetWeaponDamage(it) + (ammo?.damage ?? 0);
        bool melee = it.CountsAsClass(DamageClass.Melee) || IsWhip(it);
        bool yoyo = melee && IsYoyo(it);
        float reach = yoyo ? YoyoReach(it) : melee ? MeleeReach(it) : CombatStance.RangedMaxTiles;
        // Reserved stacks an automatic choice must not use (auto-defend's spare already counts them out above).
        var reserved = AmmoReserve.Types;
        bool isReserved = spare == null && reserved.Count > 0 && hasAmmo
                          && (it.consumable && reserved.Contains(it.type)
                              || it.useAmmo > 0 && AmmoOrder.PickSparing(AmmoSlots(p), it.useAmmo, reserved, cheapest: false) < 0);
        return new WeaponCandidate(slot, damage, it.useTime, it.useAnimation, it.reuseDelay, p.GetWeaponCrit(it),
            it.autoReuse, it.channel, melee ? WeaponStyle.Melee : WeaponStyle.Ranged,
            it.shootSpeed + (ammo?.shootSpeed ?? 0f), reach, usable,
            ManaCost: it.mana > 0 ? p.GetManaCost(it) : 0, Mana: p.statMana, ManaMax: p.statManaMax2,
            SelfHarm: SelfHarming(it, ammo), Reserved: isReserved, Yoyo: yoyo);
    }

    /// <summary>Does the shot explode where it can hurt the user (thrown Grenades of every kind, Beenades, anything
    /// in vanilla's explosive set)? Only a weapon the LLM names may be one (attack then keeps it 10+ tiles away).</summary>
    public static bool SelfHarming(Item it, Item? ammo = null)
    {
        int proj = it.shoot;
        if (proj is ProjectileID.Grenade or ProjectileID.StickyGrenade or ProjectileID.BouncyGrenade
            or ProjectileID.PartyGirlGrenade or ProjectileID.Beenade) return true;
        if (it.useAmmo == AmmoID.Rocket) return false; // only tile-safe rockets get this far (Candidate)
        return IsExplosive(proj) || (ammo != null && IsExplosive(ammo.shoot));
    }

    private static bool IsYoyo(Item it) =>
        it.channel && it.shoot > 0 && (ItemID.Sets.Yoyo[it.type]
            || ContentSamples.ProjectilesByType.TryGetValue(it.shoot, out var proj) && proj.aiStyle == ProjAIStyleID.Yoyo);

    /// <summary>How far a yoyo is fought from: half its string (it follows the cursor out to the full length), 4-8 tiles.</summary>
    private static float YoyoReach(Item it)
    {
        float rangePx = it.shoot < ProjectileID.Sets.YoyosMaximumRange.Length ? ProjectileID.Sets.YoyosMaximumRange[it.shoot] : 0f;
        return Math.Clamp(rangePx / 16f * 0.5f, 4f, 8f);
    }

    /// <summary>
    /// Damaging, usable-by-hand items. Excluded: ammo itself, placeables, potions, fishing poles, summon staves and
    /// sentries (they don't attack the chosen target), and anything shooting explosives (they can break the user's
    /// tiles).
    /// </summary>
    public static bool IsWeapon(Item it) => !it.IsAir && ItemRules.IsWeapon(Traits(it));

    /// <summary>Map an item to the game-independent traits Core's <see cref="ItemRules"/> decides on.</summary>
    public static ItemTraits Traits(Item it) => new(
        Damage: it.damage,
        NoUseStyle: it.useStyle == ItemUseStyleID.None,
        IsAmmo: it.ammo > 0,
        Places: it.createTile >= 0 || it.createWall >= 0,
        FishingPole: it.fishingPole > 0,
        Heals: it.healLife > 0 || it.potion,
        IsSentry: it.sentry,
        IsSummonNonWhip: it.CountsAsClass(DamageClass.Summon) && !IsWhip(it),
        // A launcher's own projectile is replaced by its rocket's; Candidate allows only tile-safe rockets.
        ShootsExplosive: IsExplosive(it.shoot) && it.useAmmo != AmmoID.Rocket,
        Pick: it.pick,
        Axe: it.axe,
        Hammer: it.hammer);

    private static bool IsWhip(Item it) => it.shoot > 0 && it.shoot < ProjectileID.Sets.IsAWhip.Length && ProjectileID.Sets.IsAWhip[it.shoot];

    /// <summary>Rockets that don't break tiles (the "I" and "III" kinds): Selenians can't reflect rockets
    /// (wiki), so a launcher with these is the Solar Pillar's weapon.</summary>
    public static bool SafeRocket(int itemType) =>
        itemType is ItemID.RocketI or ItemID.RocketIII or ItemID.ClusterRocketI or ItemID.MiniNukeI;

    public static bool IsExplosive(int projType)
    {
        if (projType <= 0) return false;
        // Grenades explode without breaking tiles (vanilla: only bombs, dynamite and some rockets do): thrown weapons
        // like Beenades (seen: the second real Wall of Flesh fight had 40 Grenades that attack refused).
        if (projType is ProjectileID.Grenade or ProjectileID.StickyGrenade or ProjectileID.BouncyGrenade
            or ProjectileID.PartyGirlGrenade or ProjectileID.Beenade) return false;
        if (projType < ProjectileID.Sets.Explosive.Length && ProjectileID.Sets.Explosive[projType]) return true;
        return ContentSamples.ProjectilesByType.TryGetValue(projType, out var proj) && proj.aiStyle == ProjAIStyleID.Explosive;
    }

    private static float MeleeReach(Item it)
    {
        bool projectileMelee = it.noMelee && it.shoot > 0;
        if (projectileMelee && ContentSamples.ProjectilesByType.TryGetValue(it.shoot, out var proj) && proj.aiStyle == ProjAIStyleID.ShortSword)
            return 2.5f;
        return WeaponScoring.MeleeReachTiles(Math.Max(it.width, it.height), it.scale, projectileMelee);
    }

    // ---- controls -------------------------------------------------------------------------------------------------

    /// <summary>
    /// Aim at the target (leading it for projectiles) and press use when <paramref name="fire"/>. Weapons without
    /// autoReuse need the button released for a tick between uses: <paramref name="lastUse"/> carries last tick's
    /// press. Only sets CursorTile and UseItem on <paramref name="intent"/>; movement keys are left as they are.
    /// </summary>
    /// <param name="velocity">The target's motion to lead (px/tick), if not its own velocity (a Wall of Flesh eye moves
    /// with the mouth but reports none); <paramref name="maxLeadTicks"/> caps the lead.</param>
    /// <param name="ballistics">What the player's own shots were seen to do (<see cref="Ballistics"/>): their real speed
    /// for the lead, and for a falling shot (wooden arrows) the aim is raised by its drop over the flight.</param>
    /// <summary>Lead cap for a sky volley (its flight is 40-60 ticks).</summary>
    public const float SkyLeadTicks = 90f;

    public static ControlIntent Aim(ControlIntent intent, Player p, Weapon w, NPC target, bool fire, ref bool lastUse,
        Vector2? velocity = null, float maxLeadTicks = AimLead.MaxLeadTicks, Ballistics? ballistics = null)
    {
        var c = target.Center;
        LastAimNpc = target.whoAmI;
        if (w.Style == WeaponStyle.Ranged)
        {
            var v = velocity ?? target.velocity;
            int? shot = ballistics?.LastType;
            float speed = shot is { } st && ballistics!.Speed(st) > 0f ? ballistics.Speed(st) : w.Stats.ShootSpeed;
            if (FromSky(w.Item))
            {
                // The volley comes down from far above: lead over that flight (gravity only speeds it up on the way down).
                var (sx, sy) = Sky.AimPoint(p.Center.Y, c.X, c.Y, v.X, v.Y, speed, SkyLeadTicks);
                c = new Vector2(sx, sy);
            }
            else
            {
                // In mid-jump (a hopping slime, a leaping tortoise): led along its fall onto the floor under it.
                bool jumping = velocity == null && !target.noGravity && target.velocity.Y != 0f;
                var (ax, ay) = AimLead.AimPoint(p.Center.X, p.Center.Y, c.X, c.Y, v.X, v.Y, speed, maxLeadTicks,
                    jumping ? NpcGravity : 0f, jumping ? FloorCenterY(p, target) : float.MaxValue);
                if (shot is { } s2) ay = ballistics!.RaisedAimY(s2, p.Center.X, p.Center.Y, ax, ay, speed);
                c = new Vector2(ax, ay);
            }
            // Ammo economy: hold while the arrows already flying at it kill it (aim stays on it).
            if (fire && ShotsInFlightKill(p, target)) { fire = false; OverkillHoldTicks++; }
        }
        return UseAt(intent, p, w, c, fire, ref lastUse);
    }

    /// <summary>Vanilla's gravity on a walking/hopping NPC (px/tick², NPC.UpdateNPC default).</summary>
    private const float NpcGravity = 0.3f;

    /// <summary>The y (px) of <paramref name="n"/>'s centre were it standing on the first standable tile under it
    /// (fair-vision grid, 30 tiles at most), or +∞ when none is seen.</summary>
    private static float FloorCenterY(Player p, NPC n)
    {
        var grid = new GameTileGrid(p);
        int x = (int)(n.Center.X / 16f), y0 = (int)((n.position.Y + n.height) / 16f);
        for (int y = y0; y < y0 + 30; y++)
            if (grid.Get(x, y).IsStandable) return y * 16f - n.height / 2f;
        return float.MaxValue;
    }

    /// <summary>Aim at a world point (px) with no target there to lead: a shot back into the dark where projectiles
    /// came from. A falling shot is aimed above the point by its seen drop (<paramref name="ballistics"/>).</summary>
    public static ControlIntent AimAt(ControlIntent intent, Player p, Weapon w, Vector2 point, bool fire, ref bool lastUse,
        Ballistics? ballistics = null)
    {
        LastAimNpc = -1;
        if (w.Style == WeaponStyle.Ranged && ballistics?.LastType is { } st)
        {
            float speed = ballistics.Speed(st) > 0f ? ballistics.Speed(st) : w.Stats.ShootSpeed;
            point.Y = ballistics.RaisedAimY(st, p.Center.X, p.Center.Y, point.X, point.Y, speed);
        }
        return UseAt(intent, p, w, point, fire, ref lastUse);
    }

    private static ControlIntent UseAt(ControlIntent intent, Player p, Weapon w, Vector2 c, bool fire, ref bool lastUse)
    {
        intent.CursorTile = new TilePoint((int)Math.Floor(c.X / 16f), (int)Math.Floor(c.Y / 16f));
        LastAimPx = c.X;

        bool use = fire;
        if (use && LacewingInLine(p, w, c)) { use = false; LacewingHoldTicks++; }
        if (use && !w.Stats.AutoReuse && !w.Stats.Channel && p.itemAnimation == 0 && lastUse) use = false; // release
        intent.UseItem = use;
        lastUse = use;
        return intent;
    }

    /// <summary>Ticks fire was held for a Prismatic Lacewing in the line of fire (<see cref="LacewingGuard"/>).</summary>
    public static int LacewingHoldTicks;

    /// <summary>The visible Prismatic Lacewing nearest the player (tile of its centre), or null: observe and attack
    /// progress warn with it.</summary>
    public static (int X, int Y)? VisibleLacewing(Player p)
    {
        var screen = Visibility.Screen;
        (int, int)? best = null;
        float bestD = float.MaxValue;
        foreach (var n in Main.npc)
        {
            if (!n.active || n.type != NPCID.EmpressButterfly || !Visibility.IsEntityVisible(n, screen, p)) continue;
            float d = Vector2.DistanceSquared(n.Center, p.Center);
            if (d < bestD) { bestD = d; best = ((int)(n.Center.X / 16f), (int)(n.Center.Y / 16f)); }
        }
        return best;
    }

    /// <summary>Would a shot (or swing) at <paramref name="aim"/> (px) pass near a visible Prismatic Lacewing? Killing
    /// one summons the Empress of Light (instance 0: she joined a Moon Lord fight). Critters can't be attack targets, so
    /// this only stops strays.</summary>
    private static bool LacewingInLine(Player p, Weapon w, Vector2 aim)
    {
        var screen = Visibility.Screen;
        var c = p.Center / 16f;
        var a = aim / 16f;
        // Daedalus Stormbow: the arrows come down from far above the aim point.
        if (FromSky(w.Item)) c = new Vector2(a.X, c.Y - 40f);
        float beyond = w.Style == WeaponStyle.Ranged ? LacewingGuard.Beyond : 2f;
        foreach (var n in Main.npc)
        {
            if (!n.active || n.type != NPCID.EmpressButterfly || !Visibility.IsEntityVisible(n, screen, p)) continue;
            var l = n.Center / 16f;
            if (LacewingGuard.InLine(c.X, c.Y, a.X, a.Y, l.X, l.Y, beyond: beyond)) return true;
        }
        return false;
    }

    /// <summary>
    /// Walk one step toward (<paramref name="dir"/> = +1 right / -1 left) if the next columns are safe
    /// (<see cref="StepSafety"/>); jump when blocked by a wall or when <paramref name="wantUp"/>. Jump is pulsed via
    /// <paramref name="lastJump"/> (vanilla needs a release between jumps).
    /// </summary>
    /// <param name="hopWhenStopped">Jump whenever the player stands still (velocity ~0) as it steps, as if blocked. False:
    /// jump only at a real wall (<see cref="StepSafety.WallAhead"/>): auto-defend's dodge, whose hops the dodge forecast
    /// decides (every dodge step from a standstill used to start with a hop: hellmobs engine traces, "dodge trail LLLL"
    /// with the body in the air when the Burning Sphere hit it at a bridge's tip).</param>
    public static ControlIntent Step(ControlIntent intent, Player p, ITileGrid grid, int dir, bool wantUp, ref bool lastJump,
        bool hopWhenStopped = true)
    {
        var (sx, sy) = StateReader.StandingTile(p);
        if (dir == 0 || !StepSafety.IsSafe(grid, new TilePoint(sx, sy), dir))
        {
            lastJump = false;
            return intent;
        }
        intent.Left = dir < 0;
        intent.Right = dir > 0;
        bool onGround = p.velocity.Y == 0f;
        bool blocked = Math.Abs(p.velocity.X) < 0.1f && (hopWhenStopped || StepSafety.WallAhead(grid, new TilePoint(sx, sy), dir));
        // Never under spikes: the hop is held to full height and bonks into them (engine 258-temple-spikes-attack).
        bool jump = !lastJump && onGround && (blocked || wantUp)
            && !BodySpace.Scan(grid, NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height)).SpikesOver;
        intent.Jump = jump || (lastJump && p.velocity.Y < 0f && p.jump > 0); // hold while the jump lifts (past it wings climb on)
        lastJump = intent.Jump;
        return intent;
    }

    // ---- kills ----------------------------------------------------------------------------------------------------

    private static readonly (int Type, uint Tick)[] Killed = new (int, uint)[Main.maxNPCs];

    internal static void RecordKill(NPC npc)
    {
        if (npc.whoAmI >= 0 && npc.whoAmI < Main.maxNPCs) Killed[npc.whoAmI] = (npc.type, Main.GameUpdateCount);
    }

    /// <summary>Did NPC slot <paramref name="id"/> (of <paramref name="type"/>) die at or after tick <paramref name="since"/>?</summary>
    public static bool WasKilled(int id, int type, uint since) =>
        id >= 0 && id < Main.maxNPCs && Killed[id].Type == type && Killed[id].Tick >= since && Killed[id].Tick != 0;
}

/// <summary>Records which NPC last hurt the local player by contact (auto-defend treats it as a threat a little
/// beyond reach, <see cref="ThreatRules"/>).</summary>
public sealed class CombatContactTracker : ModPlayer
{
    public override void OnHitByNPC(NPC npc, Player.HurtInfo hurtInfo)
    {
        if (Player.whoAmI == Main.myPlayer)
        {
            if (CombatKit.IsShotNpc(npc))
            {
                // A Burning Sphere is a shot, not a body: no "attacker" priority for its slot, a ranged hit for UnderFire.
                CombatKit.RecordShotHit(npc);
                Reflexes.NoteSiegeHit(Player, npc.GivenOrTypeName);
                return;
            }
            CombatKit.RecordContact(npc);
            Reflexes.NoteSiegeHit(Player, npc.GivenOrTypeName);
        }
    }

    public override void OnHitByProjectile(Projectile proj, Player.HurtInfo hurtInfo)
    {
        if (Player.whoAmI == Main.myPlayer)
        {
            CombatKit.RecordShotHit(proj);
            Reflexes.NoteSiegeHit(Player, Lang.GetProjectileName(proj.type).Value);
        }
    }

    public override void PostHurt(Player.HurtInfo info)
    {
        if (Player.whoAmI != Main.myPlayer) return;
        CombatKit.LastHurtTick = Main.GameUpdateCount;
        Reflexes.NoteHurt(info.Damage);
    }

    public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
    {
        if (Player.whoAmI == Main.myPlayer)
        {
            CombatKit.LastHitNpcTick = Main.GameUpdateCount;
            CombatKit.FutileShots.Hit(target.whoAmI);
            Reflexes.Siege.Landed();
        }
    }
}

/// <summary>Records NPC deaths so an attack can tell "killed" from "despawned".</summary>
public sealed class CombatKillTracker : GlobalNPC
{
    public override void OnKill(NPC npc)
    {
        CombatKit.RecordKill(npc);
        Dev.DevGodPlayer.NoteDeath(npc);
    }
}
