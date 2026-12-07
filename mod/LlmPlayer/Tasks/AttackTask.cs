using LlmPlayer.Control;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Nav;
using LlmPlayer.Observe;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>
/// Fight one visible hostile NPC until it dies, or (<c>all</c>) every visible hostile within a radius, nearest first,
/// until none remain. The command validates the first target (never town NPCs or critters); the task re-checks
/// every target every tick.
/// <list type="bullet">
/// <item>Weapon and ammo (<see cref="WeaponLoadout"/>): the LLM's choice, used exactly; a fallback (with an event) only
/// when it becomes unusable, or a stop when fallback is off. Without a choice, the highest expected DPS usable now
/// (<see cref="CombatKit.BestWeapon"/>), re-chosen every second. Held through a <see cref="HeldItemLease"/>; the
/// previous item comes back at the end, and moved ammo stacks go back too.</item>
/// <item>Position (<see cref="Strategies"/>, the LLM's <c>strategy</c>): auto = melee holds within reach, walks
/// straight at a close level target and otherwise pathfinds (<see cref="MoveToTask"/> following the entity, no
/// dig/build), ranged/magic keeps 8–15 tiles; kite keeps keep_distance and keeps running (<see cref="Kiter"/>);
/// hit_and_run backs off after each swing (<see cref="HitAndRunRhythm"/>); hold never moves except to dodge;
/// flee_and_shoot runs away while shooting. Ranged stances have hysteresis (<see cref="StanceHysteresis"/>: a flicker of
/// the line of sight or a tile past the band's edge doesn't send it walking), kite runs inside the band
/// (<see cref="KiteBand"/>), and a walk set aside for a dodge or a moment of holding resumes as it was within
/// <see cref="MoveGraceTicks"/> (each used to restart from a standstill: 30 full stops per minute in a goblin town).</item>
/// <item>No trading hits (<see cref="Evasion"/>): when the planned movement would touch the target within a fraction
/// of a second (its hitbox and velocity, plus gravity), it backs off or jumps instead, never into an unsafe column,
/// and keeps swinging/shooting meanwhile. Melee therefore closes in, swings and backs off as the enemy steps in.</item>
/// <item>Aim: the target's centre, led by its velocity for projectiles.</item>
/// <item>Weapon layer (<see cref="OpportunisticFire"/>): the movement above only owns the run/jump/down keys; every tick
/// the weapon goes at the target when it can be hit, else at the best other visible hostile that can be hit right now
/// (in reach / line of sight and range), during approach, kiting, dodges, path walks and the retreat alike. Target
/// all switches targets to a near hittable / much nearer hostile (<see cref="TargetSwitch"/>). Boss fights: only while
/// the boss is out of sight or well out of range (<see cref="BossSideGapTiles"/>).</item>
/// <item>Retreat: below <c>retreatBelow</c> × max life with no healing available (no potion or Potion Sickness; the
/// quick-heal reflex handles the rest), it stops attacking and runs away from the visible hostiles for up to 3 s
/// (or until none is within 15 tiles), then fails with "low life".</item>
/// <item>Single target: succeeds when it dies; fails if it despawns, stays out of sight for 5 s, no weapon is usable,
/// or the path toward it fails 3 times in a row. <c>all</c>: such a target is skipped instead; succeeds when no
/// visible hostile is left in the radius.</item>
/// <item>Result (<see cref="AttackResult"/>): kills, life lost, duration, dodges, whether it retreated, potions used,
/// ammo left; for a boss also its name, whether it died and (if not) its life left in percent.</item>
/// <item>Boss fight (the target is a boss, <see cref="EntityReader.IsBoss"/>): see <see cref="TickBoss"/>.</item>
/// <item>heal_below: raises the quick-heal reflex's threshold while the task runs
/// (<see cref="Reflexes.SetHealOverride"/>); quick-heal fires during attack like at any other time.</item>
/// </list>
/// </summary>
public sealed class AttackTask : IGameTask<GameCtx>
{
    public const int LostSightTicks = 300, AllLostSightTicks = 60, MaxMoveFailures = 3;
    /// <summary>Target all: a target neither hittable from here nor able to get at the player this long is skipped.</summary>
    public const int AllUnengageableTicks = 90;
    private int _unengageable;

    /// <summary>Target all: can the weapon hit it from here (a clear line within range; ranged: out to
    /// <see cref="ThreatRules.RangedShooterDefendTiles"/>, as far as <see cref="FarShot"/> shoots), is the attack's walk
    /// to it still under way (its own failures skip it), or can its body get to the player (CombatKit's reach search,
    /// shots not counted)? Else attack all never picks or keeps it. (Instance 0, Cultist: a Lunatic Devotee 34 tiles
    /// off in plain sight was skipped as unreachable: the ranged reach here was 25.)</summary>
    private bool Engageable(Player p, NPC n)
    {
        if (n.noTileCollide || EntityReader.IsBoss(n)) return true;
        if (_move != null && _moveFor == n.whoAmI) return true;
        var w = _weapon;
        float d = CombatKit.Offset(p, n).Length();
        if (w != null && d <= Math.Max(ThreatRules.Range(w.Style, w.Reach, int.MaxValue, shooter: true), w.Style == WeaponStyle.Melee ? 3f : 0f) + 1f
            && CombatKit.ClearHit(p, n, w.Style)) return true;
        return CombatKit.BodyCanReach(p, n);
    }
    private bool FarShot(Weapon w, bool los, float dist) =>
        _all && los && w.Style == WeaponStyle.Ranged && dist <= ThreatRules.RangedShooterDefendTiles;
    public const int RetreatMaxTicks = 180;
    public const float RetreatClearTiles = 15f, NpcGravityPx = 0.3f;
    private const int RangedPathTolerance = 10;

    private bool _all;
    private readonly float _radius, _retreatBelow;
    private readonly float? _healBelow;
    private readonly int _potionsAtStart;
    private readonly HeldItemLease _lease = new();
    private readonly AttackStats _stats;
    private readonly Evasion _evasion;
    private readonly HashSet<int> _skipped = new();

    private int _id, _type;
    private string _targetName = "";
    private bool _enrageNoted;
    private bool _crampedNoted;
    private string? _cramped;
    /// <summary>The Destroyer fought with ground close under the stand (<see cref="WormArena"/>): the warning, once.</summary>
    private string? _lowArena;
    private bool _lowArenaChecked;
    /// <summary>The arena's floor (<see cref="ArenaFloor"/>): its holes, the hole-free stretch the fight keeps to, and the
    /// last stand on it (where a fall through a hole climbs back to).</summary>
    private List<FloorHole>? _holes;
    private ArenaBounds? _fightArena;
    /// <summary>The move arena cut at the walls beside the stand (<see cref="ArenaFloor.WallClip"/>), from the last tick on the ground.</summary>
    private ArenaBounds? _wallArena;
    private string? _holesWarning;
    private bool _holesNoted, _belowNoted;
    private uint _floorScanTick;
    private TilePoint? _floorStand;
    private MoveToTask? _climb;
    private int _belowTicks, _climbTicks;
    private uint _climbRetryTick;
    /// <summary>The floor is rescanned this often (ticks); a fall below it for this long starts the climb back, which
    /// gets this long per try and this long between tries.</summary>
    public const int FloorScanTicks = 30, BelowFloorTicks = 20, ClimbMaxTicks = 360, ClimbRetryTicks = 180;
    /// <summary>Wall of Flesh: the row the run goes along, and the walk round whatever blocks it (<see cref="BridgeCheck"/>:
    /// a ruined house on the bridge row stopped instance 0's first run 150 tiles from the tip).</summary>
    private int? _wallRow;
    private MoveToTask? _bypass;
    private TilePoint? _bypassGoal;
    private int _bypassTicks, _stallTicks, _bypasses;
    private uint _bypassRetryTick;
    private float _stallX;
    private bool _bridgeNoted;
    private string? _bridgeWarning;
    /// <summary>The run looks this far ahead along its row for something it can't pass and walks round it at once; a
    /// walk gets this long per try and this long between tries; a run that gains under 2 tiles in
    /// <see cref="StallTicks"/> is stuck (a room a dodge jump landed in) and walks out the same way.</summary>
    public const int BypassLook = 30, BypassMaxTicks = 600, BypassRetryTicks = 45, StallTicks = 40, StallAhead = 8;
    /// <summary>attack target "boss" right after a summon: the boss is alive (its health bar) but not on screen yet.
    /// The fight waits this long for it to come into view (holding a ready stance, dodging what it sees), then fails.</summary>
    public const int AwaitBossTicks = 20 * 60;
    private uint _targetSince, _lastSeen;
    private MoveToTask? _move;
    /// <summary>The line-of-fire walk: to a stand with a clear straight shot at a target the shot can't reach from here
    /// (instance 0: attack {strategy: hold} at a Skeleton Archer behind a lip cost 330 life in 14 s without a hit).</summary>
    private MoveToTask? _lofMove;
    private int _blockedTicks, _lofCooldown, _lofSteps;
    private const int BlockedTicksToMove = 30, LofMaxTicks = 6 * 60, LofRetryTicks = 60;
    private int _lofTicks;
    private int _moveFailures;
    private Weapon? _weapon;
    private readonly WeaponLoadout _loadout;
    private readonly float _keep;
    private readonly float? _keepGiven;
    /// <summary>The target is the Wall of Flesh (its mouth; the eyes share its life): <see cref="WallRunner"/>.</summary>
    private bool _isWall;
    /// <summary>The target is the Destroyer's head (one life pool over 80 segments): <see cref="WormTarget"/>.</summary>
    private bool _isWorm;
    /// <summary>Golem: the body is the target (its death wins the fight); the head / body / fists are aimed at by
    /// <see cref="PickGolemPart"/>.</summary>
    private bool _isGolem;
    private bool _golemEnrageNoted;
    private int _golemOnRow;
    /// <summary>target "pillar": the Celestial Pillar (its shield first: its enemies are killed until it drops).</summary>
    private readonly (int Id, int Type, uint Since)? _pillar;
    /// <summary>Moon Lord: the core is the target (its death ends the fight); an open eye is aimed at first
    /// (<see cref="PickMoonLordPart"/>), and the Phantasmal Deathray is dodged as a sweeping beam (<see cref="BeamThreat"/>).</summary>
    private bool _isMoonLord;
    private readonly Dictionary<int, (uint Tick, float Angle, float AngVel)> _beams = new();
    /// <summary>The Lunatic Cultist: only the real one is shot (<see cref="PickCultistPart"/>), never a decoy.</summary>
    private bool _isCultist;
    /// <summary>The Martian Saucer: its guns first (the core can't be hurt until they are down), <see cref="PickSaucerPart"/>.</summary>
    private bool _isSaucer;
    private readonly SegmentTracker _segments = new();
    private readonly ProbeFocus _probes = new();
    private readonly bool _killMinions;
    private readonly Kiter _kiter = new();
    private readonly StanceHysteresis _stanceHold = new();
    /// <summary>target all: when to leave a far / unhittable target for a near one (<see cref="TargetSwitch"/>).</summary>
    private readonly TargetSwitch _switch = new();
    private bool _retargeting;
    /// <summary>Hostiles the weapon was used on besides the target (<see cref="OpportunisticFire"/>), to count their kills.</summary>
    private readonly Dictionary<int, (int Type, uint Since, string Name)> _sideTargets = new();
    private readonly HitAndRunRhythm _rhythm = new();
    private int _lastAnim;
    private float _lastBossDist = float.MaxValue;
    private bool _lastUse, _lastJump;
    private int _retreatTicks = -1;
    /// <summary>Where (tile) and when the target itself (a worm: its head) was last seen, for the kill's drop spot.</summary>
    private (int X, int Y, uint Tick)? _headSeen;
    private const int HeadSeenTicks = 30;

    /// <summary>The last arena given per boss fight, reused by an attack on it without one.</summary>
    public static readonly ArenaMemory Arenas = new();

    // Boss fight state.
    private bool _boss;
    private ArenaBounds? _arena;
    private readonly BossMovement _bossMove;
    private readonly MinionFocus _focus;
    private (int Id, int Type, uint Since)? _minion;
    private int _dropTicks;
    private bool _rocketArmed;
    private readonly TargetPart _targetPart;
    private readonly SpinDetector _spin = new();
    private readonly bool _dodgeShots;
    private readonly (uint Tick, int Type, int Identity, float VX, float VY)[] _shotSeen = new (uint, int, int, float, float)[Main.maxProjectiles + 1];

    public string Name => "attack";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }

    /// <param name="all">After this target, keep fighting the nearest visible hostile within <paramref name="radius"/>
    /// until none remain.</param>
    /// <param name="retreatBelow">Life fraction to retreat below when no healing is available (0 = never).</param>
    /// <param name="arena">Boss fights: the columns to stay within (default: the walkable span around the player).</param>
    /// <param name="killMinions">Boss fights: shoot minions that are about to reach the player first. Off (default):
    /// the boss first, a minion only when it is right next to the player (<see cref="MinionFocus.AdjacentOnly"/>).</param>
    /// <param name="healBelow">Quick-heal below this life fraction while the task runs (if above the config's).</param>
    /// <param name="loadout">Weapon/ammo/strategy the LLM chose (default: auto weapon, vanilla ammo order, auto).</param>
    /// <param name="keepDistance">kite / flee_and_shoot distance in tiles (default 12).</param>
    /// <param name="dodgeShots">Boss fights: dodge visible hostile projectiles coming at the player
    /// (<see cref="ProjectileThreats"/>) as well as contact.</param>
    public AttackTask(NPC target, bool all = false, float radius = 25f, float retreatBelow = 0.3f,
        ArenaBounds? arena = null, bool killMinions = false, float? healBelow = null, WeaponLoadout? loadout = null,
        float? keepDistance = null, TargetPart targetPart = TargetPart.Main, bool dodgeShots = true, NPC? pillar = null)
    {
        if (pillar != null) _pillar = (pillar.whoAmI, pillar.type, Main.GameUpdateCount);
        _targetPart = targetPart;
        _dodgeShots = dodgeShots;
        _loadout = loadout ?? new WeaponLoadout(null, null, true, AttackStrategy.Auto);
        _keep = Strategies.Keep(keepDistance);
        _keepGiven = keepDistance;
        _all = all;
        _radius = radius;
        _retreatBelow = retreatBelow;
        _arena = arena;
        _focus = new MinionFocus(adjacentOnly: !killMinions);
        _killMinions = killMinions;
        _healBelow = healBelow;
        _potionsAtStart = Reflexes.PotionsUsed;
        _stats = new AttackStats(Main.GameUpdateCount);
        // With the feet in water too: started in a pond, fly_kite only hopped for 300 s (instance 0, "on the ground (taking
        // off)"; engine 295-kite-6387-pond).
        var phys = ProfileBuilder.Physics(Main.LocalPlayer, flyWet: true);
        _evasion = new Evasion(phys);
        _bossMove = new BossMovement(phys);
        SetTarget(target);
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var st = TickInner(ctx);
        if (_pillar is { } pl && st == GameTaskStatus.Running && Main.npc[pl.Id] is { active: true } pn && pn.type == pl.Type
            && PillarRules.PillarOf(pl.Type) is { } kind)
            Progress = PillarRules.Status(kind, PillarShield(kind), pn.life, pn.lifeMax) + "; " + Progress;
        return st;
    }

    /// <summary>A pillar's shield: kills left (the event's on-screen shield counters).</summary>
    public static int PillarShield(Pillar p) => p switch
    {
        Pillar.Solar => NPC.ShieldStrengthTowerSolar,
        Pillar.Vortex => NPC.ShieldStrengthTowerVortex,
        Pillar.Nebula => NPC.ShieldStrengthTowerNebula,
        _ => NPC.ShieldStrengthTowerStardust,
    };

    /// <summary>target "pillar" (<see cref="PillarRules.StepFor"/>): the pillar is the boss of the fight (kiting around
    /// it inside the arena, evasion against everything near), and while its shield holds the shots go at its enemies
    /// (<see cref="PickPillarEnemy"/>); once it is down, at the pillar. Ends when the pillar dies. Null: go on.</summary>
    private GameTaskStatus? TickPillar(GameCtx ctx, (int Id, int Type, uint Since) pl)
    {
        var pn = Main.npc[pl.Id];
        string name = PillarRules.PillarOf(pl.Type) is { } k0 ? PillarRules.Name(k0) : "pillar";
        if (!pn.active || pn.type != pl.Type || pn.life <= 0)
        {
            bool killed = CombatKit.WasKilled(pl.Id, pl.Type, pl.Since);
            if (killed)
            {
                _stats.AddKill(name);
                _stats.BossKilled = true;
                _stats.ShieldKillsLeft = 0;
            }
            return Finish(ctx, killed ? GameTaskStatus.Succeeded : GameTaskStatus.Failed, killed ? $"destroyed the {name}" : $"the {name} is gone");
        }
        if (_id != pl.Id)
        {
            StopMove(ctx);
            _all = false;
            SetTarget(pn);
        }
        var kind = PillarRules.PillarOf(pl.Type)!.Value;
        _stats.ShieldKillsLeft = PillarShield(kind);
        bool down = PillarRules.StepFor(PillarShield(kind)) == PillarRules.Step.FightPillar;
        if (down && !_pillarDownNoted)
        {
            _pillarDownNoted = true;
            RecentEvents.Add($"attack: the {name}'s shield is down: attacking the pillar");
        }
        return null;
    }

    private bool _pillarDownNoted;

    /// <summary>Shield up and far from the pillar (<see cref="PillarRules.Approach"/>): the walk toward it.</summary>
    private MoveToTask? _approach;
    private int _approachFailures;
    private const int MaxApproachFailures = 3;

    /// <summary>
    /// target "pillar", the pillar far (shield up: and none of its enemies in range; <see cref="PillarRules.Approach"/>):
    /// walk toward it (its place is on the map) with a pathfinding move_to, shooting the attack's weapon at whatever
    /// hostile is hittable on the way, until it is <see cref="PillarRules.ApproachStopTiles"/> away or one of its enemies
    /// is in range; then the fight goes on from there (a given arena the walk left is dropped for the default one around
    /// the new stand). Null: no walk now.
    /// </summary>
    private GameTaskStatus? TickApproach(GameCtx ctx, NPC pn)
    {
        var p = ctx.Player;
        if (_approachFailures >= MaxApproachFailures || PillarRules.PillarOf(pn.type) is not { } kind) return null;
        bool down = PillarRules.StepFor(PillarShield(kind)) == PillarRules.Step.FightPillar;
        // The weapon TickBoss picked last tick (none yet on the first tick: the fight starts, the walk the tick after).
        if (_weapon is not { } w) return null;
        float range = Math.Max(LongFireTiles, BossMovement.BossFireTiles(Strategies.Effective(_loadout.Strategy, w.Style), _keep));
        float dist = CombatKit.Offset(p, pn).Length();
        if (!PillarRules.Approach(dist, down, PickPillarEnemy(p, range) != null, _approach != null))
        {
            if (_approach == null) return null;
            _approach.OnCancel(ctx);
            _approach = null;
            if (_arena is { } a && !a.Contains(StateReader.StandingTile(p).X)) _arena = _fightArena = _wallArena = null;
            return null;
        }
        StopMove(ctx);
        var (tx, ty) = EntityReader.TileOf(pn);
        _approach ??= new MoveToTask(new TilePoint(tx, ty), allowDig: false, allowBuild: false,
            tolerance: PillarRules.ApproachTolerance(down), name: Name) { Defend = false };
        var st = _approach.Tick(ctx);
        if (st != GameTaskStatus.Running)
        {
            if (st == GameTaskStatus.Failed && ++_approachFailures >= MaxApproachFailures)
                RecentEvents.Add($"attack: can't walk toward the {PillarRules.Name(kind)} ({_approach.Reason}): fighting from here");
            _approach = null;
            return null;
        }
        var intent = ControlState.Pending;
        if (!intent.UseItem && intent.CursorTile == null && intent.Interact == null && !intent.Hook && CombatKit.NearestThreat(p, w) is { } t)
            intent = CombatKit.Aim(intent, p, w, t, _lease.HoldItem(p, w.Item), ref _lastUse, ballistics: Shots);
        else _lastUse = false;
        ControlState.Pending = intent;
        Progress = $"walking toward the {PillarRules.Name(kind)} ({dist:0} tiles; {(down ? "shield down" : "none of its enemies in range")})";
        return GameTaskStatus.Running;
    }

    /// <summary>Visible Selenians that would send a shot back (spinning, or about to before it arrives:
    /// <see cref="PillarRules.SelenianReflects"/>).</summary>
    private List<NPC> Reflectors(Player p, LlmPlayer.Core.Observe.ScreenRect screen) =>
        Main.npc.Where(n => n.active && n.life > 0 && n.type == NPCID.SolarSolenian && Visibility.IsEntityVisible(n, screen, p)
                            && SelenianReflects(p, n)).ToList();

    /// <summary>The Selenian reflects a shot fired now (its spin, read as <see cref="PillarRules.SelenianReflects"/>).</summary>
    private bool SelenianReflects(Player p, NPC n) =>
        PillarRules.SelenianReflects(n.reflectsProjectiles, n.ai[2], PillarRules.FlightTicks(CombatKit.Offset(p, n).Length(), _weapon?.Stats.ShootSpeed ?? 0f));

    /// <summary>A Selenian other than <paramref name="target"/> near the line of fire to it.</summary>
    private static bool ReflectorInLine(Player p, NPC target, List<NPC> reflectors)
    {
        float px = p.Center.X / 16f, py = p.Center.Y / 16f, tx = target.Center.X / 16f, ty = target.Center.Y / 16f;
        foreach (var r in reflectors)
        {
            if (r.whoAmI == target.whoAmI) continue;
            float rx = r.Center.X / 16f, ry = r.Center.Y / 16f;
            float lx = rx + r.velocity.X / 16f * PillarRules.ReflectorLeadTicks, ly = ry + r.velocity.Y / 16f * PillarRules.ReflectorLeadTicks;
            if (PillarRules.InLineOfFire(px, py, tx, ty, rx, ry) || PillarRules.InLineOfFire(px, py, tx, ty, lx, ly)) return true;
        }
        return false;
    }

    /// <summary>Celestial enemies that hurt from afar or keep sending more (shot first while a pillar's shield holds; the
    /// wiki's kill-first lists: Flow Invaders soon after they come, Twinkle Poppers, Alien Queens).</summary>
    private static bool IsCelestialShooter(int type) => type is NPCID.VortexRifleman or NPCID.VortexSoldier or NPCID.NebulaBrain
        or NPCID.NebulaSoldier or NPCID.NebulaBeast or NPCID.StardustSoldier or NPCID.SolarDrakomire or NPCID.SolarDrakomireRider
        or NPCID.StardustJellyfishBig or NPCID.StardustSpiderBig or NPCID.VortexHornetQueen;

    // PillarRules.IsCelestialEnemy's ids (a compile error here if the game's numbering differs).
    private const int CelestialIdsCheck = 1 / (NPCID.StardustWormHead == 402 && NPCID.VortexSoldier == 429 && NPCID.LunarTowerVortex == PillarRules.Vortex
        && NPCID.SolarSpearman == 518 && NPCID.SolarGoop == 519 ? 1 : 0);

    /// <summary>While a pillar's shield holds: the enemy to shoot (<see cref="PillarRules.PickEnemy"/>), or null.</summary>
    private NPC? PickPillarEnemy(Player p, float range) =>
        PillarRules.PickEnemy(PillarEnemies(p), range) is { } id ? Main.npc[id] : null;

    /// <summary>The visible attackable enemies other than the pillar, as <see cref="PillarRules.Enemy"/>.</summary>
    private List<PillarRules.Enemy> PillarEnemies(Player p)
    {
        var screen = Visibility.Screen;
        var list = new List<PillarRules.Enemy>();
        var reflectors = Reflectors(p, screen);
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0 || n.whoAmI == _id || !TargetRules.IsAttackable(CombatKit.Traits(n))) continue;
            if (!Visibility.IsEntityVisible(n, screen, p)) continue;
            var o = CombatKit.Offset(p, n);
            list.Add(new PillarRules.Enemy(n.whoAmI, o.Length(), CombatKit.LineOfSight(p, n), n.life, IsCelestialShooter(n.type),
                n.type == NPCID.SolarSolenian && SelenianReflects(p, n), ReflectorInLine(p, n, reflectors), Stray: !PillarRules.IsCelestialEnemy(n.type)));
        }
        return list;
    }

    private GameTaskStatus TickInner(GameCtx ctx)
    {
        var p = ctx.Player;
        CombatKit.ObserveOwnShots(p, Shots);
        if (_healBelow is { } hb) Reflexes.SetHealOverride(this, hb);
        _stats.ObserveLife(p.statLife);
        _stats.PotionsUsed = Reflexes.PotionsUsed - _potionsAtStart;
        if (_weapon != null) _stats.AmmoLeft = CombatKit.AmmoCount(p, _weapon.Item);
        Result = _stats.Result(Main.GameUpdateCount);

        if (_retreatTicks >= 0) return TickRetreat(ctx);
        bool canHeal = p.QuickHeal_GetItemToUse() != null && !p.HasBuff(BuffID.PotionSickness) && p.potionDelay <= 0;
        if (Retreat.ShouldRetreat(p.statLife, p.statLifeMax2, _retreatBelow, canHeal))
        {
            StopMove(ctx);
            _evasion.Reset();
            _retreatTicks = 0;
            _stats.Retreated = true;
            return TickRetreat(ctx);
        }

        TrackSideKills();
        if (_pillar is { } pil && TickPillar(ctx, pil) is { } ps) return ps;
        if (_pillar is { } pa && TickApproach(ctx, Main.npc[pa.Id]) is { } aps) return aps;
        if (_boss) return TickBoss(ctx);

        var npc = Main.npc[_id];
        if (!npc.active || npc.type != _type)
        {
            bool killed = CombatKit.WasKilled(_id, _type, _targetSince);
            // Seen dying (within the last half second): report where, its loot lies there (a worm's at its head).
            if (killed && _headSeen is { } hs && Main.GameUpdateCount - hs.Tick <= HeadSeenTicks) _stats.AddKill(_targetName, hs.X, hs.Y);
            else if (killed) _stats.AddKill(_targetName);
            if (!_all)
                return killed
                    ? Finish(ctx, GameTaskStatus.Succeeded, $"killed {_targetName}")
                    : Finish(ctx, GameTaskStatus.Failed, $"{_targetName} despawned");
            return NextTarget(ctx);
        }
        if (!TargetRules.IsAttackable(CombatKit.Traits(npc)))
            return _all ? Skip(ctx) : Finish(ctx, GameTaskStatus.Failed, $"{_targetName} is no longer a valid target");
        // Target all: one that can neither be hit from here nor get at the player (a Demon behind the terrain 25 tiles
        // away) is skipped after a moment instead of being walked at until the watchdog calls the task stuck (seen in
        // instance 0: "stuck" cancelled a run_plan with an unreachable Demon as the only hostile).
        if (_all && !_retargeting)
        {
            _unengageable = Engageable(p, npc) ? 0 : _unengageable + 1;
            if (_unengageable > AllUnengageableTicks)
            {
                _unengageable = 0;
                return Skip(ctx);
            }
        }

        // A worm (a Wyvern): it is in sight while any segment is; the shot goes at the segment worth most.
        if (!_isWorm && !_isWall && HasSegments(_id)) _isWorm = true; // its segments appear on the head's first tick
        var wormSegs = _isWorm ? ScanSegments(p, npc) : null;
        if (!Visibility.IsEntityVisible(npc) && (wormSegs == null || wormSegs.Count == 0))
        {
            StopMove(ctx);
            ControlState.Pending = default;
            uint lost = Main.GameUpdateCount - _lastSeen;
            // Out of sight: whatever else can be hit now is (target all: it becomes the target at once).
            if (_weapon is { } lw && CombatKit.StillUsable(p, lw)
                && CombatKit.PickFire(CombatKit.FireTargets(p, lw, 40f, n => n.whoAmI == _id), lw,
                    FireRangeOf(lw, Strategies.Effective(_loadout.Strategy, lw.Style))) is { } seen)
            {
                if (_all && !_retargeting)
                {
                    SetTarget(seen, retarget: true);
                    _retargeting = true;
                    try { return TickInner(ctx); }
                    finally { _retargeting = false; }
                }
                NoteSideTarget(seen);
                bool lh = _lease.HoldItem(p, lw.Item);
                ControlState.Pending = CombatKit.Aim(default, p, lw, seen, lh, ref _lastUse, ballistics: Shots);
            }
            if (_all && lost > AllLostSightTicks) return Skip(ctx);
            if (lost > LostSightTicks) return Finish(ctx, GameTaskStatus.Failed, $"{_targetName} not visible for 5 s");
            Progress = $"{_targetName} out of sight";
            return GameTaskStatus.Running;
        }
        _lastSeen = Main.GameUpdateCount;
        if (Visibility.IsEntityVisible(npc)) _headSeen = (EntityReader.TileOf(npc).X, EntityReader.TileOf(npc).Y, Main.GameUpdateCount);

        _weapon = _loadout.Tick(p, npc.defense);
        if (_weapon is not { } w) return Finish(ctx, GameTaskStatus.Failed, _loadout.StopReason ?? "no usable weapon (out of ammo or mana?)");
        var strategy = Strategies.Effective(_loadout.Strategy, w.Style);
        UpdateStats(p, w, strategy);

        // Worm: aim at (and keep the distance from) the segment worth most per shot, else the nearest seen one.
        NPC aimAt = npc;
        if (wormSegs is { Count: > 0 })
        {
            bool sky = CombatKit.FromSky(w.Item);
            var parts = wormSegs.Select(t => new WormTarget.Part(t.N.whoAmI, t.N.defense, t.M.CX, t.M.CY, t.D, true,
                sky || CombatKit.LineOfSight(p, t.N))).ToList();
            aimAt = WormTarget.Pick(parts, p.GetWeaponDamage(w.Item), sky) is { } segId ? Main.npc[segId]
                : wormSegs.OrderBy(t => t.D).First().N;
        }

        var off = CombatKit.Offset(p, aimAt);
        float dist = off.Length();
        bool los = CombatKit.LineOfSight(p, aimAt);
        // A ranged shot that would hit a lip or a ledge's corner on the way (LineOfFire): no line of fire, whatever
        // CanHitLine says; after half a second walk to a stand that has one (CombatKit.FireStands), else toward it.
        bool shotBlocked = w.Style == WeaponStyle.Ranged && wormSegs == null && !npc.boss && los && !CombatKit.ShotClear(p, aimAt);
        if (shotBlocked) los = false;
        _blockedTicks = shotBlocked || (!los && w.Style == WeaponStyle.Ranged) ? _blockedTicks + 1 : 0;
        if (_lofCooldown > 0) _lofCooldown--;
        if (_lofMove != null && (_blockedTicks == 0 || ++_lofTicks > LofMaxTicks)) StopLof(ctx);
        // Hold means "stand here" (a box, a shelter, an arena spot): it moves only for a shooter (it hurts from where it
        // is while holding gets nothing done).
        bool holdMayMove = strategy != AttackStrategy.Hold || CombatKit.IsShooter(npc) || CombatKit.LosShooter(npc);
        if (_lofMove == null && holdMayMove && _blockedTicks >= BlockedTicksToMove && _lofCooldown == 0 && w.Style == WeaponStyle.Ranged && wormSegs == null && !npc.boss)
        {
            _lofCooldown = LofRetryTicks;
            var g = new GameTileGrid(p);
            var here = NavMath.StandingTile(NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height), g);
            var stands = CombatKit.FireStands(p, aimAt, g, here, FallBreak.SafeFallRows(p.extraFall), Math.Max(FireRangeOf(w, strategy), 20f));
            if (stands.Count > 0)
            {
                StopMove(ctx);
                _lofMove = new MoveToTask(stands[0], allowDig: false, allowBuild: false, tolerance: 0, name: "attack_line_of_fire")
                {
                    GoalSet = new HashSet<TilePoint>(stands), PlatformReserve = 0,
                };
                _lofTicks = 0;
                _lofSteps++;
            }
        }
        bool backOff = SwingRhythm(p, strategy, dist, w.Reach);
        var stance = Strategies.Decide(strategy, w.Style, off.X, off.Y, w.Reach, los, _keep, backOff);
        // Hold with no line of fire and no stand that has one: walk toward it rather than stand in its fire.
        if (!los && strategy == AttackStrategy.Hold && holdMayMove && w.Style == WeaponStyle.Ranged && _blockedTicks >= BlockedTicksToMove && _lofMove == null)
            stance = StanceMove.PathToward;
        // No flipping between walking toward and holding / kiting at each flicker of the line of sight or tile across the
        // band's edge (StanceHysteresis): each flip used to drop the walk and plan a new one.
        stance = _stanceHold.Tick(stance, w.Style == WeaponStyle.Ranged && strategy != AttackStrategy.FleeAndShoot, dist, los,
            Strategies.Band(strategy, _keep).Max);
        bool fire = Strategies.ShouldFire(strategy, w.Style, dist, w.Reach, los, _keep);
        // A shooter is shot as far as auto-defend shoots one (ThreatRules.RangedShooterDefendTiles): it hurts from there
        // (instance 0: attack {strategy: hold} at a Skeleton Archer ~25 tiles off, beyond hold's 20-tile fire range,
        // cost 330 life in 14 s without a shot fired at it).
        if (!fire && los && w.Style == WeaponStyle.Ranged && (CombatKit.IsShooter(npc) || CombatKit.LosShooter(npc))
            && dist <= ThreatRules.RangedShooterDefendTiles) fire = true;
        // Target all, ranged, a clear shot out to 40 tiles: shoot now and close in only by plain steps along the floor
        // you stand on (StepSafety: no drop over 3 rows, no hot floor), no pathed walk (instance 0, Cultist: attack all
        // from a platform row walked off it toward the devotees into a pit of hot blocks).
        if (FarShot(w, los, dist))
        {
            fire = true;
            if (stance == StanceMove.PathToward) stance = StanceMove.StepToward;
        }
        bool voodoo = CombatKit.VoodooHold(p, npc, ctx.Grid);
        if (voodoo) fire = false;

        // The weapon layer (OpportunisticFire): every other visible hostile the weapon could hit right now, whatever the
        // movement below does (approach, kite, dodge, path): the target when it can be hit, else the best of those.
        float fireRange = FireRangeOf(w, strategy);
        var fireTargets = CombatKit.FireTargets(p, w, Math.Max(fireRange, _radius) + 2f, n => n.whoAmI == _id || (_isWorm && IsSegmentOf(n, _id)));
        NPC? other = fire ? null : CombatKit.PickFire(fireTargets, w, fireRange);
        // target all: don't stay locked on a far / unhittable one while near ones can be fought (TargetSwitch).
        if (_all && _pillar == null && !_retargeting)
        {
            (int, float)? nearest = null;
            foreach (var t in fireTargets)
                if (t.C.Dist <= _radius && !_skipped.Contains(t.Npc.whoAmI) && (nearest is not { } nb || t.C.Dist < nb.Item2))
                    nearest = (t.Npc.whoAmI, t.C.Dist);
            if (_switch.Tick(fire, dist, other?.whoAmI, nearest) is { } sw && Main.npc[sw] is { active: true } swNpc)
            {
                StopMove(ctx);
                SetTarget(swNpc, retarget: true);
                _retargeting = true;
                try { return TickInner(ctx); }
                finally { _retargeting = false; }
            }
        }

        // Evasion: would the planned movement touch the target soon? Then back off / jump instead.
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        var (sx, sy) = StateReader.StandingTile(p);
        var stand = new TilePoint(sx, sy);
        bool safeL = StepSafety.IsSafe(ctx.Grid, stand, -1), safeR = StepSafety.IsSafe(ctx.Grid, stand, 1);
        int planDir = Evasion.PlanDir(stance, off.X, p.direction);
        // Kite: inside the band keep running along the ground (turning at walls, drops and the arena's ends).
        bool kiting = stance == StanceMove.Hold && Strategies.KeepsMoving(strategy);
        if (kiting)
        {
            // Inside the band: away while nearer than keep_distance, back toward it near the far edge (KiteBand), so the
            // run never leaves the band to path back in.
            var band = Strategies.Band(strategy, _keep);
            _kiter.Steer(KiteBand.Dir(_kiter.Dir, dist, off.X, _keep, band.Max));
            planDir = _kiter.Plan(sx, _arena, off.X, safeL && (_arena?.Allows(sx, -1) ?? true), safeR && (_arena?.Allows(sx, 1) ?? true));
        }
        // Everything else nearby too (other segments, a flock, a crowd) and the shots coming in: NearbyThreats.
        _evasion.Distorted = p.vortexDebuff;
        var dodge = _evasion.Tick(new EvasionInputs(k, wormSegs != null && aimAt != npc ? SegMotion(aimAt) : Motion(npc), w.Style, planDir, false,
            ContactPredictor.FloorBelow(ctx.Grid, k), safeL, safeR, Others: OthersNear(p, aimAt.whoAmI),
            Space: BodySpace.Scan(ctx.Grid, k)));
        if (dodge.Started) _stats.AddDodge();
        PlayMetricsHost.NoteEvasion(dodge.Started, dodge.Evading);

        Progress = $"{_targetName} {npc.life}/{npc.lifeMax} life, {dist:0} tiles, {_loadout.Label(p)}, {Strategies.Name(strategy)}"
            + (wormSegs != null ? $", shooting a {SegmentName(aimAt)} ({wormSegs.Count} segments in sight)" : "")
            + (dodge.Evading ? ", dodging" : "")
            + (other != null ? $", hitting {other.GivenOrTypeName} on the way" : "")
            + (_all ? $"; killed {_stats.Kills.Count}" : "") + $", dodges {_stats.Dodges}";

        ControlIntent intent = default;
        if (_lofMove != null && !dodge.Evading)
        {
            SuspendMove(ctx);
            Progress += ", stepping to a stand with a clear shot";
            var lst = _lofMove.Tick(ctx);
            if (lst == GameTaskStatus.Running)
            {
                ControlState.Pending = ControlState.Pending with { UseItem = false };
                return GameTaskStatus.Running;
            }
            _lofMove = null;
            intent = default;
        }
        else if (dodge.Evading)
        {
            SuspendMove(ctx); // the walk goes on after the dodge (a fresh plan each dodge stopped the run)
            if (dodge.Dir != 0) intent = CombatKit.Step(intent, p, ctx.Grid, dodge.Dir, wantUp: dodge.Jump, ref _lastJump);
            else intent.Jump = JumpPulse.Next(dodge.Jump, k.OnGround, p.velocity.Y, ref _lastJump, p.jump > 0);
        }
        else if (stance == StanceMove.PathToward)
        {
            int tolerance = w.Style == WeaponStyle.Melee || !los ? 1 : RangedPathTolerance;
            if (_move != null && _moveFor != _id) StopMove(ctx); // a walk after the previous target
            if (_move == null)
            {
                _move = new MoveToTask(_id, allowDig: false, allowBuild: false, tolerance: tolerance, name: "attack");
                _moveFor = _id;
            }
            _moveIdle = 0;
            var st = _move.Tick(ctx);
            if (st == GameTaskStatus.Running) intent = ControlState.Pending;
            else
            {
                string? why = _move.Reason;
                _move = null;
                if (st == GameTaskStatus.Failed)
                {
                    if (++_moveFailures >= MaxMoveFailures)
                        return _all ? Skip(ctx) : Finish(ctx, GameTaskStatus.Failed, $"can't reach {_targetName}: {why}");
                }
                else _moveFailures = 0;
            }
            // Only aim/shoot on plain walking segments (the sub-move never digs or builds, but stay defensive).
            if (intent.UseItem || intent.CursorTile != null)
            {
                ControlState.Pending = intent;
                return GameTaskStatus.Running;
            }
        }
        else
        {
            SuspendMove(ctx);
            int toward = Math.Sign(off.X);
            if (stance == StanceMove.StepToward)
                intent = CombatKit.Step(intent, p, ctx.Grid, toward, wantUp: off.Y < -1.5f, ref _lastJump);
            else if (stance == StanceMove.StepAway)
                intent = CombatKit.Step(intent, p, ctx.Grid, toward != 0 ? -toward : -p.direction, wantUp: false, ref _lastJump);
            else if (kiting && planDir != 0)
                intent = CombatKit.Step(intent, p, ctx.Grid, planDir, wantUp: false, ref _lastJump);
            else _lastJump = false;
        }

        bool held = _lease.HoldItem(p, w.Item);
        if (voodoo)
            Progress += "; HOLDING FIRE: a Voodoo Demon over lava drops its Guide Voodoo Doll into it (that summons the Wall of Flesh) - wait until it is over solid ground";
        if (other != null)
        {
            NoteSideTarget(other);
            intent = CombatKit.Aim(intent, p, w, other, held, ref _lastUse, ballistics: Shots);
        }
        else if (wormSegs != null && aimAt != npc)
        {
            // A body segment reports no velocity: lead it with the motion seen from its positions.
            var (svx, svy) = _segments.Velocity(aimAt.whoAmI);
            intent = CombatKit.Aim(intent, p, w, aimAt, fire && held, ref _lastUse, new Vector2(svx * 16f, svy * 16f), ballistics: Shots);
        }
        else intent = CombatKit.Aim(intent, p, w, aimAt, fire && held, ref _lastUse, ballistics: Shots);
        ControlState.Pending = intent;
        return GameTaskStatus.Running;
    }

    /// <summary>Outside boss fights: the other visible hostiles near the player (a worm's other segments with their seen
    /// motion, a flock, a crowd; invincible contact hazards too) and the hostile shots about to pass close, for evasion
    /// (<see cref="NearbyThreats"/>).</summary>
    private List<EnemyMotion> OthersNear(Player p, int exceptId)
    {
        var screen = Visibility.Screen;
        var near = new List<(float, EnemyMotion)>();
        foreach (var n in Main.npc)
        {
            if (!n.active || n.whoAmI == exceptId) continue;
            var traits = CombatKit.Traits(n);
            if (!TargetRules.IsAttackable(traits) && !TargetRules.IsUntouchableHazard(traits, n.damage)) continue;
            if (n.damage <= 0 || !Visibility.IsEntityVisible(n, screen, p)) continue;
            float d = CombatKit.Offset(p, n).Length();
            if (d > NearbyThreats.Tiles) continue;
            near.Add((d, _isWorm && IsSegmentOf(n, _id) ? SegMotion(n) : Motion(n)));
        }
        var others = NearbyThreats.Nearest(near);
        if (_dodgeShots) others.AddRange(ProjectileThreats.Select(CombatKit.HostileShots(p, _shotSeen, screen), p.Center.X / 16f, p.Center.Y / 16f));
        return others;
    }

    /// <summary>
    /// Boss fight (<see cref="BossMovement"/>): never pathfinds and never leaves the arena (<c>arena</c>, default the
    /// walkable span of ground/platforms around the player within ±50 tiles, measured once the player stands).
    /// <list type="bullet">
    /// <item>Ranged: kites across the arena (turning near its ends), shooting with lead aim whenever the boss is in
    /// sight; melee: steps toward it, hit-and-run. Evasion against the boss and nearby minions overrides the plan:
    /// sideways, a jump, or a drop through the platform underfoot (Down for a few ticks).</item>
    /// <item>Minions: the boss is the target; only a minion right next to the player is shot first. With
    /// <c>kill_minions</c> any minion about to reach the player (<see cref="MinionFocus"/>) is, then back to the boss.</item>
    /// <item>Projectiles (<c>dodge_projectiles</c>, default on): visible hostile projectiles about to pass close
    /// (<see cref="ProjectileThreats"/>, Queen Bee's stingers) join the hostiles evasion keeps clear of; each one's fall
    /// is estimated from its last two vertical speeds.</item>
    /// <item>A boss that hops (King Slime; <see cref="JumperDodge"/>): its landing is predicted from its jump, and the
    /// player runs out from under it or under it to the other side; on the ground it keeps a stance from which the
    /// next jump (its learnt rhythm) can be dodged. Progress says when the player is cornered at an arena end.</item>
    /// <item>The boss stays the target when it leaves the screen, but fairly: the player can't see where it is, so
    /// movement uses the last sighting carried along its last velocity for a second, then held there
    /// (<see cref="LastSeen"/>); shooting waits until it's visible again. Its life (the vanilla boss bar) and whether it
    /// died or fled (the game announces both) stay known. Succeeds when it dies; fails with "boss fled" when it
    /// despawns without dying (dawn, or the player went too far).</item>
    /// <item>Strategy: auto/kite/flee_and_shoot kite across the arena (kite also runs away inside keep_distance,
    /// flee_and_shoot always runs away when it can), hit_and_run steps in and backs off after each swing, hold stays put
    /// (and doesn't climb); <see cref="Strategies.BossPlan"/>. Evasion overrides every plan.</item>
    /// <item>Ammo: the chosen ammo goes first (<see cref="WeaponLoadout"/>); otherwise vanilla picks the next matching
    /// stack by itself. A weapon that becomes unusable falls back (with an event) or stops (fallback off).</item>
    /// </list>
    /// </summary>
    private EnemyMotion? _bossSeen;

    /// <summary>The Wall of Flesh's last sighting, kept across attacks (a weapon switch starts a new attack while the
    /// wall may be just off screen): what the player remembers, never its real position.</summary>
    internal static (int Id, int Type, uint Tick, EnemyMotion Motion)? WallSighting;

    private const uint WallMemoryTicks = 60 * 60;

    private GameTaskStatus TickBoss(GameCtx ctx)
    {
        var p = ctx.Player;
        var npc = Main.npc[_id];
        if (!npc.active || npc.type != _type || npc.life <= 0)
        {
            if (CombatKit.WasKilled(_id, _type, _targetSince))
            {
                if (_headSeen is { } hs && Main.GameUpdateCount - hs.Tick <= HeadSeenTicks) _stats.AddKill(_targetName, hs.X, hs.Y);
                else _stats.AddKill(_targetName);
                _stats.BossKilled = true;
                _stats.ObserveBoss(_targetName, 0, npc.lifeMax);
                if (_all) return NextTarget(ctx);
                // The Twins: one dead, the other still up (their loot needs both): go on with it.
                if (OtherTwin(_type) is { } twin)
                {
                    _stats.BossKilled = false; // the fight is won when both are dead
                    SetTarget(twin);
                    return GameTaskStatus.Running;
                }
                return Finish(ctx, GameTaskStatus.Succeeded, $"killed {_targetName}");
            }
            return Finish(ctx, GameTaskStatus.Failed,
                $"boss fled: {_targetName} despawned with {_stats.BossLifeLeftPct}% life left (dawn, or the player was too far away)");
        }
        _stats.ObserveBoss(_targetName, npc.life, npc.lifeMax);
        bool visible = _isWall ? Visibility.IsWallOfFleshVisible(npc, Visibility.Screen) : Visibility.IsEntityVisible(npc);
        // A Celestial Pillar's place is on the map (its icon) and it never moves: movement always goes by where it is
        // (out of sight it used to be "carried along its last motion" and the kite ran 200 tiles the wrong way).
        bool pillarKnown = PillarRules.PillarOf(npc.type) != null;
        // The Destroyer: every visible segment (its motion from where it was seen) for aim and evasion.
        var segs = _isWorm ? ScanSegments(p, npc) : null;
        EnemyMotion? nearestSeg = null;
        if (segs != null)
        {
            float best = float.MaxValue;
            foreach (var seg in segs)
                if (seg.D < best) { best = seg.D; nearestSeg = seg.M; }
        }
        if (_isWall && !visible && _bossSeen == null && WallSighting is { } ws && ws.Id == _id && ws.Type == npc.type
            && Main.GameUpdateCount - ws.Tick < WallMemoryTicks)
        {
            // The wall was seen by an earlier attack (a weapon switch): the player remembers where it was.
            _bossSeen = ws.Motion;
            _lastSeen = ws.Tick;
        }
        if (visible)
        {
            _lastSeen = Main.GameUpdateCount;
            _headSeen = (EntityReader.TileOf(npc).X, EntityReader.TileOf(npc).Y, Main.GameUpdateCount);
            _bossSeen = WormMotion(npc);
            if (_isWall) WallSighting = (_id, npc.type, Main.GameUpdateCount, _bossSeen.Value);
        }
        else if (nearestSeg is { } ns0)
        {
            // Head out of sight but some of the body on screen: the body is what the player sees coming.
            _lastSeen = Main.GameUpdateCount;
            _bossSeen = ns0;
        }
        // Fair vision: out of sight, use where it was last seen (carried along its velocity), never its real position.
        // Never seen yet (attack right after the summon item: it spawns off screen and flies in): nothing is known about
        // where it is, so the fight stands ready (hold, dodging the hostiles and shots in view) until it shows up.
        // The Wall of Flesh never seen yet (attack right after the doll, or it left the screen before this attack): it
        // comes at the player, so the fight stands ready until it shows up, however long that takes.
        bool awaiting = !visible && _bossSeen == null && !pillarKnown && nearestSeg == null;
        if (awaiting && !_isWall && Main.GameUpdateCount - _targetSince > AwaitBossTicks)
            return Finish(ctx, GameTaskStatus.Failed, $"{_targetName} did not come into view within {AwaitBossTicks / 60} s "
                + "(it is alive: get_state lists it; it may be far away or behind terrain: go toward it, then attack again)");
        var bossMotion = visible || pillarKnown ? WormMotion(npc)
            : nearestSeg is { } ns1 ? ns1
            : awaiting ? new EnemyMotion(p.Center.X / 16f, p.Center.Y / 16f - UnseenBossTiles, 0f, 0f, 0f, 0f)
            : _bossSeen is not { } seenMotion ? Motion(npc)
            : LastSeen.Extrapolate(seenMotion, Main.GameUpdateCount - _lastSeen, _isWall ? int.MaxValue : LastSeen.MaxCarryTicks);
        TrackMinionKill();

        _weapon = _loadout.Tick(p, npc.defense);
        if (_weapon is not { } w) return Finish(ctx, GameTaskStatus.Failed, _loadout.StopReason ?? "no usable weapon (out of ammo or mana?)");
        if (_isGolem && (_golemOnRow = GolemRules.OnRowCount(_golemOnRow, npc.velocity.Y == 0f, OnPlatform(npc))) >= GolemRules.OnRowTicks)
            return Finish(ctx, GameTaskStatus.Failed, GolemRules.OnRowReason);
        var strategy = Strategies.Effective(_loadout.Strategy, w.Style);
        UpdateStats(p, w, strategy);

        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        if (_isWall)
        {
            _stats.ObserveTravel(StateReader.StandingTile(p).X);
            _stats.OutOfSightTicks ??= 0;
            if (!visible && _bossSeen != null) _stats.OutOfSightTicks++;
        }
        if (_arena == null && k.OnGround)
        {
            var (sx, sy) = StateReader.StandingTile(p);
            _arena = ArenaScan.Default(ctx.Grid, new TilePoint(sx, sy), _isWall ? WallArenaSpan : ArenaScan.MaxSpan);
        }
        if (k.OnGround) _rocketArmed = false;
        var flight = ProfileBuilder.FlightLeft(p, _rocketArmed);
        // The floor around the stand: holes in it bound the fight (ground fights only; the Wall of Flesh has its own run).
        bool floorFight = !_isWall && flight == null && _arena != null;
        if (floorFight) ScanFloor(ctx, p, k);

        // Nearby hostiles other than the boss: evasion keeps clear of them; one about to arrive may be shot first.
        var others = new List<EnemyMotion>();
        // The Twins dash at the player from any side: fly_kite anticipates the dashes of the visible ones.
        var dashers = new List<EnemyMotion>();
        if (IsDasher(_type) && visible) dashers.Add(bossMotion);
        var contenders = new List<Contender>();
        var screen = Visibility.Screen;
        var near = new List<(float D, EnemyMotion M)>();
        var fliers = new List<EnemyMotion>();
        var punchers = new List<EnemyMotion>();
        foreach (var n in Main.npc)
        {
            if (!n.active || n.whoAmI == _id) continue;
            var traits = CombatKit.Traits(n);
            bool attackable = TargetRules.IsAttackable(traits);
            // Can't be hurt but hurts on contact (Plantera's hooks): dodged like any hostile, never shot at.
            if ((!attackable && !TargetRules.IsUntouchableHazard(traits, n.damage)) || !Visibility.IsEntityVisible(n, screen, p)) continue;
            var o = CombatKit.Offset(p, n);
            float od = o.Length();
            // Something flying at the player from beyond the usual watch range (Golem's fists punch out at ~1-1.5
            // tiles/tick from 20-40 tiles): watched like a projectile, so the dodge starts before it is close.
            if (od > MinionFocus.KeepRange && !n.boss && FastMover(n) && !(_isGolem && IsGolemFist(n))) fliers.Add(Motion(n));
            // Golem's fists punch straight at where the player's centre is at launch (FistDodge): a fist winding up (it
            // sits still by the body, charging: ai 1), punching (ai 2) or flying home fast (ai 0 away from the body).
            if (_isGolem && IsGolemFist(n) && (n.ai[0] is 1f or 2f || n.velocity.Length() > FistDodge.HomeFlightPx)) punchers.Add(Motion(n));
            if (!attackable)
            {
                if (od <= MinionFocus.KeepRange) near.Add((od, Motion(n)));
                continue;
            }
            // Another boss on screen (the other Twin) is watched from any distance: its dashes cover 16 tiles in a blink.
            bool otherBoss = n.boss;
            if (od > MinionFocus.KeepRange && !otherBoss) continue;
            bool segment = _isWorm && IsSegmentOf(n, _id);
            if (!(_isGolem && IsGolemFist(n))) // the fist dodge handles them
                near.Add((otherBoss ? Math.Min(od, MinionFocus.CloseTiles) : od, segment ? SegMotion(n) : Motion(n)));
            if (IsDasher(n.type)) dashers.Add(Motion(n));
            // The boss's own segments are aimed at through WormTarget, never picked as minions; nor is another boss, nor
            // a Cultist decoy (a hit on one finishes the ritual: a Phantasm Dragon).
            if (!segment && !otherBoss && !CultistRules.NeverShoot(n.type)) contenders.Add(new Contender(n.whoAmI, o.X, o.Y, n.velocity.X / 16f, n.velocity.Y / 16f));
        }
        // The nearest ones (a worm's 80 segments would otherwise crowd out what is closest).
        others.AddRange(near.OrderBy(t => t.D).Take(MaxOthers).Select(t => t.M));
        int? minionId = _focus.Tick(contenders);
        // Visible hostile projectiles coming at the player (stingers): evasion keeps clear of them too.
        var shots = CombatKit.HostileShots(p, _shotSeen, screen, extraUpdates: _isGolem);
        // Golem: its shots go to the fist dodge's path check instead (evasion's own dodge of them overrode it, turning
        // back into a punch's line).
        if (_dodgeShots && !_isGolem) others.AddRange(ProjectileThreats.Select(shots, p.Center.X / 16f, p.Center.Y / 16f,
            ContactPredictor.FloorBelow(ctx.Grid, k, BossMovement.FlightFloorDepth),
            _isCultist ? p.velocity.X / 16f : 0f, _isCultist ? p.velocity.Y / 16f : 0f)); // shortcut: Cultist only until the boss regression set runs with it
        others.AddRange(ProjectileThreats.Select(fliers, p.Center.X / 16f, p.Center.Y / 16f));
        // Golem's head shoots Fireballs and Eye Beams straight at the player's centre too: the fist dodge's path check
        // keeps clear of them as well (engine: ~20 of them hit a fight once the fists missed).
        if (_isGolem) punchers.AddRange(shots.Where(s => MathF.Abs(s.VX) + MathF.Abs(s.VY) >= FistDodge.WindupMaxSpeed));
        // Sweeping beams (Moon Lord's Phantasmal Deathray): points along the beam moving with its sweep.
        int beams = BeamPoints(p, others);

        bool los = CombatKit.LineOfSight(p, npc);
        // hit_and_run's rhythm goes by last tick's distance (from the fair boss motion, not its hidden position).
        bool backOff = SwingRhythm(p, strategy, _lastBossDist, w.Reach);
        // Skeletron: whether the head spins, from its sprite's rotation (what the player sees) while it is visible.
        bool? spinning = _type is NPCID.SkeletronHead or NPCID.SkeletronPrime ? _spin.Tick(visible ? npc.rotation : null) : null;
        float keep = _isWall ? Math.Clamp(_keepGiven ?? WallRunner.DefaultGap, Strategies.MinKeepTiles, WallMaxKeep) : _keep;
        // The Lunatic Cultist: to its ritual (the far side of the real one), or to look for it when it went out of sight.
        MoveGoal? goal = _isCultist ? CultistGoal(p, npc, visible) : null;
        // The Wall of Flesh run keeps the wall inside the view: how far the screen reaches either side of the player.
        float? sightL = null, sightR = null;
        if (_isWall)
        {
            float pcxT = p.Center.X / 16f;
            sightL = pcxT - screen.Left;
            sightR = screen.Right + 1f - pcxT;
        }
        var moveArena = floorFight ? _fightArena ?? _arena : _arena;
        if (!_isWall && moveArena is { } ma)
        {
            var (wsx, wsy) = StateReader.StandingTile(p);
            if (k.OnGround) _wallArena = ArenaFloor.WallClip(ctx.Grid, new TilePoint(wsx, wsy), ma);
            if (_wallArena is { } wa && wa.Contains(wsx)) moveArena = wa; // in the air: the last cut while it still holds
        }
        if (_pillar != null && PillarRules.PillarOf(npc.type) is { } pkm)
            moveArena = PillarRules.FightArena(moveArena, npc.Center.X / 16f, PillarRules.StepFor(PillarShield(pkm)) == PillarRules.Step.FightPillar);
        _bossMove.Distorted = p.vortexDebuff;
        var d = _bossMove.Tick(new BossMoveInputs(k, ctx.Grid, moveArena, bossMotion, others, w.Style, w.Reach, visible, los,
            awaiting ? AttackStrategy.Hold : strategy, keep, backOff, spinning, _keep, Wall: _isWall && !awaiting, Flight: flight, Dashers: dashers, Punchers: punchers, Goal: goal,
            SightLeft: sightL, SightRight: sightR, KeepMoving: _isGolem && GolemHeadInSight(p, screen),
            RunOn: _isCultist));
        _lastBossDist = d.DistTiles;
        if (d.DodgeStarted) _stats.AddDodge();
        PlayMetricsHost.NoteEvasion(d.DodgeStarted, d.Evading);

        ControlIntent intent = default;
        // Fallen through a hole into the pit / water under the floor: walk back up (the weapon keeps going below).
        ControlIntent? climb = floorFight ? TickClimb(ctx, p, k) : _isWall ? TickBypass(ctx, p, k, _bossMove.Wall.Dir, d.Dir) : null;
        intent.Left = d.Dir < 0;
        intent.Right = d.Dir > 0;
        // Jump over a wall we are stuck at; not merely because the speed passes zero while turning around.
        var (bsx, bsy) = StateReader.StandingTile(p);
        bool blocked = k.OnGround && Math.Abs(p.velocity.X) < 0.1f && StepSafety.WallAhead(ctx.Grid, new TilePoint(bsx, bsy), d.Dir);
        if (d.Flying)
        {
            // Flight: the key is held exactly as planned (hover: only while falling); a jump still needs a released tick.
            bool want = d.Jump || (d.Hover && p.velocity.Y > 0f);
            intent.Jump = k.OnGround ? JumpPulse.Next(want || blocked, true, p.velocity.Y, ref _lastJump) : (_lastJump = want);
        }
        else intent.Jump = JumpPulse.Next(d.Jump || blocked, k.OnGround, p.velocity.Y, ref _lastJump, p.jump > 0);
        if (d.CutJump && !k.OnGround) intent.Jump = _lastJump = false;
        // Wall of Flesh, on the bridge row under a roof or a platform: a jump bumps the head or lands in the room above.
        if (_isWall && k.OnGround && _wallRow == bsy && !BridgeCheck.JumpRoom(ctx.Grid, bsx, bsy, d.Dir)) intent.Jump = _lastJump = false;
        if (!k.OnGround && !intent.Jump) _rocketArmed = true; // rocket boots light only after a release in the air
        if (d.Drop) _dropTicks = DropHoldTicks;
        if (_dropTicks > 0)
        {
            intent.Down = true;
            _dropTicks--;
        }
        if (climb is { } cw)
        {
            intent = cw;
            _dropTicks = 0;
            // A step of the walk that uses the hand itself (a hook, a rope): no aiming over it this tick.
            if (cw.UseItem || cw.CursorTile != null)
            {
                ControlState.Pending = cw;
                Progress = _isWall
                    ? $"{_targetName} {_stats.BossLifeLeftPct}%: OBSTACLE on the bridge row, getting past it to {_bypassGoal}; life {p.statLife}/{p.statLifeMax2}"
                    : $"{_targetName} {_stats.BossLifeLeftPct}%: HOLES in the arena floor, walking to {_climbGoal}; life {p.statLife}/{p.statLifeMax2}";
                return GameTaskStatus.Running;
            }
        }

        // Aim: the focused minion if it can be hit, else (target_part hands_first) a part of the boss, else the boss.
        NPC aimAt = npc;
        bool fire = d.Fire;
        if (_isWall && PickWallPart(p, npc) is { } wallPart)
        {
            // Wall of Flesh: an eye (defense 0) before the mouth (12); they share one life pool.
            aimAt = wallPart;
            fire = CombatKit.Offset(p, wallPart).Length() <= BossMovement.WallFireTiles;
        }
        else if (_isGolem)
        {
            // Golem: the head while it can be hurt (the body can't until then), then the body; hands_first: a fist first.
            if (PickGolemPart(p, npc) is { } gp)
            {
                aimAt = gp;
                fire = CombatStance.ShouldFire(w.Style, CombatKit.Offset(p, gp).Length(), w.Reach, true);
                if (gp != npc && _minion?.Id != gp.whoAmI) _minion = (gp.whoAmI, gp.type, Main.GameUpdateCount);
            }
            else fire = false;
        }
        else if (_pillar != null && _boss && PillarRules.PillarOf(npc.type) is { } pk
                 && PillarRules.StepFor(PillarShield(pk)) == PillarRules.Step.ClearShield)
        {
            // A pillar's shield: its enemies, nearest first (the pillar can't be hurt yet).
            if (PickPillarEnemy(p, Math.Max(LongFireTiles, BossMovement.BossFireTiles(strategy, _keep))) is { } pe)
            {
                aimAt = pe;
                fire = true;
                if (_minion?.Id != pe.whoAmI) _minion = (pe.whoAmI, pe.type, Main.GameUpdateCount);
            }
            else fire = false;
        }
        else if (_pillar != null && _boss && PillarRules.PillarOf(npc.type) != null)
        {
            // Shield down: the pillar (a huge target: out to the long range); with a Selenian in the line of fire the
            // shot would come back, so an enemy instead meanwhile.
            float range = Math.Max(LongFireTiles, BossMovement.BossFireTiles(strategy, _keep));
            if (npc.type == NPCID.LunarTowerSolar && ReflectorInLine(p, npc, Reflectors(p, Visibility.Screen)))
            {
                if (PickPillarEnemy(p, range) is { } pe2)
                {
                    aimAt = pe2;
                    fire = true;
                    if (_minion?.Id != pe2.whoAmI) _minion = (pe2.whoAmI, pe2.type, Main.GameUpdateCount);
                }
                else fire = false;
            }
            else fire = visible && los && d.DistTiles <= range;
        }
        else if (_isSaucer)
        {
            // The Martian Saucer: a gun (least life first), the core once they are down.
            if (PickSaucerPart(p) is { } sp)
            {
                aimAt = sp;
                fire = LongFire(w, CombatKit.Offset(p, sp).Length(), strategy);
                if (sp != npc && _minion?.Id != sp.whoAmI) _minion = (sp.whoAmI, sp.type, Main.GameUpdateCount);
            }
            else fire = false;
        }
        else if (_isMoonLord)
        {
            // Moon Lord: an open eye (the head's first), the core once they are down; True Eyes are only dodged.
            if (PickMoonLordPart(p) is { } mp)
            {
                aimAt = mp;
                fire = LongFire(w, CombatKit.Offset(p, mp).Length(), strategy);
                if (mp != npc && _minion?.Id != mp.whoAmI) _minion = (mp.whoAmI, mp.type, Main.GameUpdateCount);
            }
            else fire = false;
        }
        else if (_isCultist)
        {
            // The Lunatic Cultist: the real one when it can be shot, never a decoy; kill_minions: its summons otherwise.
            if (PickCultistPart(p) is { } cp)
            {
                aimAt = cp;
                fire = LongFire(w, CombatKit.Offset(p, cp).Length(), strategy);
                if (cp != npc && _minion?.Id != cp.whoAmI) _minion = (cp.whoAmI, cp.type, Main.GameUpdateCount);
            }
            else fire = false;
        }
        else if (_targetPart == TargetPart.PartsFirst && PickPart(p, npc) is { } part)
        {
            aimAt = part;
            fire = true;
            if (_minion?.Id != part.whoAmI) _minion = (part.whoAmI, part.type, Main.GameUpdateCount);
        }
        if (minionId is { } mid && Main.npc[mid] is { active: true } m && !CultistRules.NeverShoot(m.type))
        {
            var mo = CombatKit.Offset(p, m);
            bool mlos = CombatKit.LineOfSight(p, m);
            if (CombatStance.ShouldFire(w.Style, mo.Length(), w.Reach, mlos))
            {
                aimAt = m;
                fire = true;
                if (_minion?.Id != mid) _minion = (mid, m.type, Main.GameUpdateCount);
            }
        }
        if (_isWorm && segs != null)
        {
            // The Destroyer: the segment worth most per shot (defense, distance, neighbours for piercing arrows).
            bool sky = CombatKit.FromSky(w.Item);
            var parts = segs.Select(t => new WormTarget.Part(t.N.whoAmI, t.N.defense, t.M.CX, t.M.CY, t.D, true,
                sky || CombatKit.LineOfSight(p, t.N))).ToList();
            float dmg = p.GetWeaponDamage(w.Item);
            int? probeId = _killMinions ? _probes.Tick(Probes(p, sky)) : null;
            if (probeId is { } pid)
            {
                // kill_minions: a Probe in sight first (they hover at range and fire lasers).
                aimAt = Main.npc[pid];
                fire = true;
                if (_minion?.Id != pid) _minion = (pid, aimAt.type, Main.GameUpdateCount);
            }
            else if (minionId == null || aimAt == npc)
            {
                if (WormTarget.Pick(parts, dmg, sky) is { } segId)
                {
                    aimAt = Main.npc[segId];
                    fire = true;
                }
                else fire = false;
            }
        }
        // Nothing of the boss to hit right now (out of sight or range): the weapon goes at whatever else can be hit
        // (OpportunisticFire: its minions in reach), not idle. Not where a fight picks its pieces itself.
        NPC? side = null;
        // A swing / shot at a Servant keeps the weapon busy for its whole use: only while the boss is out of sight or well
        // out of reach, so the weapon is free when it comes back (Eye of Cthulhu engine benchmark: side shots whenever the
        // Eye was just out of range left it ~5% more life after 90 s).
        bool sideOk = !visible || d.DistTiles > (w.Style == WeaponStyle.Melee ? w.Reach : BossMovement.BossFireTiles(strategy, _keep)) + BossSideGapTiles;
        if (!fire && sideOk && !_isWall && !_isGolem && !_isMoonLord && !_isCultist && _pillar == null && !_isWorm)
        {
            float fr = w.Style == WeaponStyle.Melee ? w.Reach : BossMovement.BossFireTiles(strategy, _keep);
            side = CombatKit.PickFire(CombatKit.FireTargets(p, w, fr + 2f, n => n.whoAmI == _id || n.boss), w, fr);
            if (side != null)
            {
                aimAt = side;
                fire = true;
                NoteSideTarget(side);
            }
        }
        // A Grenade's blast hurts its thrower (engine, Wall of Flesh: own Grenades hit the player 1-5 times in 19 of 25
        // fights, one died at 75%): never thrown at something this close.
        // The weapons list's next entry (the Musket) takes such a shot instead, so close minions are still shot.
        if (fire && SelfHurtingGrenade(w.Item.shoot) && CombatKit.Offset(p, aimAt).Length() < GrenadeSafeTiles)
        {
            if (_loadout.NextInList(p) is { } alt) w = alt;
            else fire = false;
        }
        bool held = _lease.HoldItem(p, w.Item);
        if (_isWorm && aimAt.realLife == npc.whoAmI && segs != null)
        {
            var (svx, svy) = _segments.Velocity(aimAt.whoAmI);
            intent = CombatKit.Aim(intent, p, w, aimAt, fire && held, ref _lastUse, new Vector2(svx * 16f, svy * 16f), ballistics: Shots);
        }
        else if (_isWall && (visible || aimAt != npc))
            // The wall moves steadily and its eyes report no motion of their own: lead with the mouth's over the whole flight.
            intent = CombatKit.Aim(intent, p, w, aimAt, fire && held, ref _lastUse, new Vector2(npc.velocity.X, 0f), WallLeadTicks, Shots);
        else if (visible || aimAt != npc) intent = CombatKit.Aim(intent, p, w, aimAt, fire && held, ref _lastUse, ballistics: Shots);
        else _lastUse = false;
        ControlState.Pending = intent;

        int? ammo = CombatKit.AmmoCount(p, w.Item);
        _stats.AmmoLeft = ammo;
        bool sick = p.HasBuff(BuffID.PotionSickness);
        // Queen Bee enrages outside the Underground Jungle (the player's own biome and layer, which get_state shows).
        string? enrage = npc.type == NPCID.QueenBee
            ? BossFacts.QueenBeeEnrage(p.ZoneJungle, p.position.Y < Main.worldSurface * 16.0, Observe.StateReader.Biome(p)) : null;
        if (enrage != null) _stats.EnragedTicks++;
        if (enrage != null && !_enrageNoted)
        {
            _enrageNoted = true;
            RecentEvents.Add("attack: " + enrage);
        }
        // A spot too low to jump a level charge (two instance-0 Queen Bee losses were fought from a nook under the hive):
        // every ground fight whose dodge is a jump (not a worm, which comes through the blocks; not with wings).
        if (floorFight && !_isWorm && _pillar == null && k.OnGround)
        {
            _cramped = BossFacts.CrampedSpot(BodySpace.Scan(ctx.Grid, k).Headroom(k.Y + 1f), float.IsFinite(ArenaFloor.DropFloor(ctx.Grid, k)));
            if (_cramped != null && !_crampedNoted)
            {
                _crampedNoted = true;
                RecentEvents.Add("attack: " + _cramped);
            }
        }
        // The Destroyer near the ground: its segments fly freely through blocks, so the arena must hang high in open air.
        if (!_lowArenaChecked && npc.type == NPCID.TheDestroyer && k.OnGround)
        {
            _lowArenaChecked = true;
            var (lx, ly) = StateReader.StandingTile(p);
            _lowArena = WormArena.LowArena(WormArena.AirBelow(ctx.Grid, lx, ly + 1));
            if (_lowArena != null) RecentEvents.Add("attack: " + _lowArena);
        }
        Progress = (enrage != null ? "ENRAGED (not in the Underground Jungle)! " : "")
            + (_lowArena != null ? "LOW ARENA (ground close below: build higher)! " : "")
            + (_cramped != null ? "CRAMPED (low ceiling: a charge can't be jumped here)! " : "")
            + (floorFight && _holesWarning != null ? $"HOLES in the arena floor (fighting on x{_fightArena?.X1}-{_fightArena?.X2} only)! " : "")
            + (climb != null ? _isWall ? $"OBSTACLE on the bridge row (going round it to {_bypassGoal})! " : $"OFF THE FLOOR (walking to {_climbGoal})! " : "")
            + $"{_targetName} {_stats.BossLifeLeftPct}% ({npc.life}/{npc.lifeMax})"
            + (awaiting && _isWall ? $", not in view yet (standing ready until it comes into view, {(Main.GameUpdateCount - _targetSince) / 60} s so far)"
               : awaiting ? $", not in view yet (ready; waiting up to {AwaitBossTicks / 60} s, {(Main.GameUpdateCount - _targetSince) / 60} s so far)"
               : $", {d.DistTiles:0} tiles" + (visible ? "" : $" (out of sight {(Main.GameUpdateCount - _lastSeen) / 60} s, going by its last sighting)"))
            + $", {_loadout.Label(p)}" + (ammo is { } a ? $" ({a} ammo)" : "") + $", {Strategies.Name(strategy)}"
            + (_isWorm && aimAt.realLife == npc.whoAmI ? $", shooting a {SegmentName(aimAt)} ({segs?.Count ?? 0} segments in sight)"
               : aimAt != npc && !_isWall ? $", shooting {aimAt.GivenOrTypeName} first" : "")
            + (_isWall ? WallProgress(p, aimAt != npc && aimAt.type == NPCID.WallofFleshEye) : "")
            + (spinning == true ? $", it SPINS (running from it)" : "")
            + (_isGolem ? GolemProgress(p) : "")
            + (_isMoonLord ? MoonLordProgress(p) + (beams > 0 ? ", DEATHRAY" : "") : "")
            + (_isCultist ? CultistProgress(p, visible && (int)npc.ai[0] == CultistRules.RitualAi) : "")
            + (goal is { } gl ? $", heading to ({gl.X:0},{gl.Y:0})" : "")
            + (_type == NPCID.Plantera && PlanteraRules.Enraged(p.ZoneJungle, StateReader.StandingTile(p).Y, Main.worldSurface, Main.UnderworldLayer)
                ? PlanteraRules.EnragedNote : "")
            + (strategy == AttackStrategy.FlyKite && flight is { } fl ? (k.OnGround ? (_bossMove.TakeoffStuck
                    ? $", STUCK on the ground {_bossMove.GroundTicks / 60} s (taking off failed): kiting on the ground, retrying the takeoff every {BossMovement.TakeoffRetryTicks / 60} s"
                    : ", on the ground (taking off)")
                : $", flying ({fl.WingLeft + (fl.RocketArmed ? fl.RocketLeft : 0):0} ticks of flight left{(_bossMove.Fly.Dropping ? ", dropping to refill" : "")})")
               : strategy == AttackStrategy.FlyKite ? ", NO WINGS: fly_kite runs as kite" : "")
            + (d.Evading ? ", dodging" : "") + (d.Crossing ? ", running under it" : "")
            + (d.Cornered ? ", CORNERED (little arena left behind you)" : "")
            + $"; life {p.statLife}/{p.statLifeMax2}" + (sick ? " (potion sickness)" : "")
            + $", potions {_stats.PotionsUsed}, dodges {_stats.Dodges}";
        return GameTaskStatus.Running;
    }

    private const int MaxOthers = 8, DropHoldTicks = 3;

    /// <summary>Grenades (not Beenades) whose blast hurts the player; thrown only at targets at least
    /// <see cref="GrenadeSafeTiles"/> away.</summary>
    public const float GrenadeSafeTiles = 10f;

    private static bool SelfHurtingGrenade(int proj) =>
        proj is ProjectileID.Grenade or ProjectileID.StickyGrenade or ProjectileID.BouncyGrenade or ProjectileID.PartyGirlGrenade;
    /// <summary>A boss not seen yet stands in this far above the player for the movement plan (no contact, no shot).</summary>
    public const float UnseenBossTiles = 1000f;

    /// <summary>Every <see cref="FloorScanTicks"/> on the ground: the holes in the floor around the stand
    /// (<see cref="ArenaFloor.Holes"/>) and the hole-free stretch the fight keeps to; a warning once (progress and a
    /// recent event). Not from below the floor (after a fall through a hole the pit's walls would be the "arena").</summary>
    private void ScanFloor(GameCtx ctx, Player p, in PlayerKinematics k)
    {
        if (!k.OnGround || p.wet || _arena is not { } arena) return;
        if (_holes != null && Main.GameUpdateCount - _floorScanTick < FloorScanTicks) return;
        var (sx, sy) = StateReader.StandingTile(p);
        var stand = new TilePoint(sx, sy);
        if (_floorStand is { } fs && sy >= fs.Y + 2 && !ArenaFloor.OpenSpot(ctx.Grid, sx, sy)) return;
        _floorScanTick = Main.GameUpdateCount;
        var scan = ArenaFloor.Scan(ctx.Grid, stand, arena);
        _holes = scan.Holes;
        _fightArena = ArenaFloor.Clip(arena, stand, _holes);
        _floorStand = stand;
        _holesWarning = ArenaFloor.Warning(_holes, _fightArena.Value);
        if (_holesWarning != null && !_holesNoted)
        {
            _holesNoted = true;
            RecentEvents.Add("attack: " + _holesWarning);
        }
        // Too little floor between the holes to hold a fight (every knockback ends in one): over to the widest stretch.
        if (_climb == null && _relocations < MaxRelocations && ArenaFloor.BetterStand(scan, stand) is { } bx)
        {
            _relocations++;
            var to = new TilePoint(bx, sy);
            _climb = new MoveToTask(to, allowDig: false, allowBuild: false, tolerance: 2, name: Name);
            _climbTicks = 0;
            _climbGoal = to;
            RecentEvents.Add($"attack: only {_fightArena.Value.Width} columns of floor between the holes here: moving to the wider stretch at x{bx}");
        }
    }

    /// <summary>How often a fight moves itself off a too-narrow stretch between holes.</summary>
    public const int MaxRelocations = 2;
    private int _relocations;
    private TilePoint? _climbGoal;

    /// <summary>Below the arena floor (2+ rows under the last stand on it) in water or a spot that is no place to fight
    /// (<see cref="ArenaFloor.OpenSpot"/>), for <see cref="BelowFloorTicks"/>: walk back to that stand (no digging or
    /// building, <see cref="ClimbMaxTicks"/> per try). Returns the walk's controls while it runs, else null.</summary>
    private ControlIntent? TickClimb(GameCtx ctx, Player p, in PlayerKinematics k)
    {
        if (_floorStand is not { } fs) return null;
        var (sx, sy) = StateReader.StandingTile(p);
        if (_climb == null)
        {
            bool below = sy >= fs.Y + 2 && (p.wet || (k.OnGround && !ArenaFloor.OpenSpot(ctx.Grid, sx, sy)));
            _belowTicks = below ? _belowTicks + 1 : 0;
            if (_belowTicks < BelowFloorTicks || Main.GameUpdateCount < _climbRetryTick) return null;
            _climb = new MoveToTask(fs, allowDig: false, allowBuild: false, tolerance: 1, name: Name);
            _climbTicks = 0;
            _climbGoal = fs;
            if (!_belowNoted)
            {
                _belowNoted = true;
                RecentEvents.Add($"attack: fell below the arena floor at ({sx},{sy}): climbing back to {fs}");
            }
        }
        var st = ++_climbTicks > ClimbMaxTicks ? GameTaskStatus.Failed : _climb.Tick(ctx);
        if (st == GameTaskStatus.Running) return ControlState.Pending;
        if (st != GameTaskStatus.Succeeded)
        {
            _climb.OnCancel(ctx);
            _climbRetryTick = Main.GameUpdateCount + ClimbRetryTicks;
        }
        _climb = null;
        _belowTicks = 0;
        ControlState.Pending = default;
        return null;
    }
    /// <summary>
    /// Wall of Flesh: the run only knows "away along the row". Something on the row it can't pass (a wall, a block under
    /// a low roof, a gap: <see cref="BridgeCheck.NextBlock"/>) within <see cref="BypassLook"/> tiles ahead is walked
    /// round at once, however far the wall still is (digging through what the pickaxe breaks, climbing over the rest);
    /// so is a run that isn't getting on (a dodge jump that landed in a closed room). Returns the walk's controls while
    /// it runs, else null. The weapon keeps going during the walk except while the hand digs.
    /// </summary>
    private ControlIntent? TickBypass(GameCtx ctx, Player p, in PlayerKinematics k, int wallDir, int planDir)
    {
        if (wallDir == 0) return null;
        var (sx, sy) = StateReader.StandingTile(p);
        if (_wallRow == null && k.OnGround) _wallRow = sy;
        if (_wallRow is not { } row) return null;
        if (!_bridgeNoted)
        {
            // Once, at the start: everything wrong on the row ahead as far as it has been seen (the arena's end at most).
            _bridgeNoted = true;
            int end = _arena is { } a ? (wallDir > 0 ? a.X2 : a.X1) : sx + wallDir * WallArenaSpan;
            _bridgeWarning = BridgeCheck.Describe(BridgeCheck.Scan(ctx.Grid, row, Math.Min(sx, end), Math.Max(sx, end)), row, out _);
            if (_bridgeWarning != null) RecentEvents.Add($"attack: BRIDGE row y{row}: {_bridgeWarning}");
        }
        if (_bypass == null)
        {
            // Headway along the run (bouncing between a room's walls is none): the furthest point reached so far.
            float along = p.Center.X / 16f * wallDir;
            if (planDir != wallDir || along >= _stallX + 2f || _stallTicks == 0)
            {
                _stallX = planDir != wallDir || _stallTicks == 0 ? along : MathF.Max(_stallX, along);
                _stallTicks = planDir == wallDir ? 1 : 0;
            }
            else _stallTicks++;
            if (Main.GameUpdateCount < _bypassRetryTick) return null;
            TilePoint? goal = null;
            string why = "";
            if (k.OnGround && sy == row && BridgeCheck.NextBlock(ctx.Grid, new TilePoint(sx, sy), wallDir, BypassLook) is { } o)
            {
                goal = BridgeCheck.ClearStand(ctx.Grid, row, wallDir > 0 ? o.X2 + 1 : o.X1 - 1, wallDir);
                why = o.Kind == BridgeIssue.Gap ? $"a gap at x{o.X1}-{o.X2}" : $"x{o.X1}{(o.X2 != o.X1 ? $"-{o.X2}" : "")} is blocked ({o.Rows} high)";
            }
            else if (_stallTicks >= StallTicks)
            {
                // Well past whatever holds the run up; over tiles not seen yet, a point on the row a few tiles on.
                goal = BridgeCheck.ClearStand(ctx.Grid, row, sx + StallAhead * wallDir, wallDir)
                    ?? new TilePoint(sx + 2 * StallAhead * wallDir, row);
                why = $"stuck at ({sx},{sy})";
            }
            if (goal is not { } to) return null;
            _bypass = new MoveToTask(to, allowDig: true, allowBuild: false, tolerance: 1, name: Name);
            _bypassGoal = to;
            _bypassTicks = 0;
            _bypasses++;
            RecentEvents.Add($"attack: the bridge row is blocked ahead ({why}): getting past it to {to} (clear the row before the next fight: check_bridge)");
        }
        var st = ++_bypassTicks > BypassMaxTicks ? GameTaskStatus.Failed : _bypass.Tick(ctx);
        if (st == GameTaskStatus.Running) return ControlState.Pending;
        if (st != GameTaskStatus.Succeeded) _bypass.OnCancel(ctx);
        _bypassRetryTick = Main.GameUpdateCount + (st == GameTaskStatus.Succeeded ? 0u : BypassRetryTicks);
        _bypass = null;
        _stallTicks = 0;
        ControlState.Pending = default;
        return null;
    }

    /// <summary>Boss fights: side targets only while the boss is out of sight or this much beyond reach / range (tiles).</summary>
    public const float BossSideGapTiles = 8f;
    /// <summary>A non-boss NPC this fast (tiles/tick) is watched like a projectile from any distance (<see cref="FastMover"/>).</summary>
    public const float FastMoverTilesPerTick = 0.75f;

    private static bool FastMover(NPC n) => n.velocity.Length() / 16f >= FastMoverTilesPerTick;

    /// <summary>Separately damageable parts: Skeletron's hands, Skeletron Prime's Cannon, Saw, Vice and Laser.</summary>
    private static bool IsPartOf(int part, int boss) => boss == NPCID.SkeletronHead
        ? part == NPCID.SkeletronHand
        : part is NPCID.PrimeCannon or NPCID.PrimeSaw or NPCID.PrimeVice or NPCID.PrimeLaser;

    /// <summary>Bosses whose dashes fly_kite anticipates (<see cref="DashThreat"/>): Retinazer and Spazmatism.</summary>
    private static bool IsDasher(int type) => type is NPCID.Retinazer or NPCID.Spazmatism;

    /// <summary>After Retinazer or Spazmatism dies: the other one if it is alive (its health bar shows it), else null.</summary>
    private static NPC? OtherTwin(int deadType)
    {
        int other = deadType == NPCID.Retinazer ? NPCID.Spazmatism : deadType == NPCID.Spazmatism ? NPCID.Retinazer : -1;
        if (other < 0) return null;
        foreach (var n in Main.npc)
            if (n.active && n.type == other && n.life > 0) return n;
        return null;
    }

    /// <summary>A segment (head, body or tail) of the worm whose head is <paramref name="headId"/> (it shares its life).</summary>
    private static bool IsSegmentOf(NPC n, int headId) => SegmentLinks.IsPartOf(n.whoAmI, n.realLife, headId);

    /// <summary>Some active NPC shares <paramref name="headId"/>'s life (a worm's body segments).</summary>
    private static bool HasSegments(int headId)
    {
        foreach (var n in Main.npc)
            if (n.active && n.whoAmI != headId && n.realLife == headId) return true;
        return false;
    }

    /// <summary>The Destroyer's Probes the player can see, with distance and line of sight.</summary>
    /// <param name="fromSky">The weapon shoots from the sky (Daedalus Stormbow): no line of sight needed (from inside a
    /// closed box the Probes outside are still hit).</param>
    private static List<ProbeFocus.Probe> Probes(Player p, bool fromSky)
    {
        var screen = Visibility.Screen;
        var list = new List<ProbeFocus.Probe>();
        foreach (var n in Main.npc)
        {
            if (!n.active || n.type != NPCID.Probe || n.life <= 0) continue;
            bool vis = Visibility.IsEntityVisible(n, screen, p);
            if (!vis) continue;
            list.Add(new ProbeFocus.Probe(n.whoAmI, CombatKit.Offset(p, n).Length(), vis, fromSky || CombatKit.LineOfSight(p, n)));
        }
        return list;
    }

    private string SegmentName(NPC n) =>
        n.whoAmI == _id ? "head" : NPCID.Search.GetName(n.type).EndsWith("Tail") ? "tail" : "body segment";

    /// <summary>The worm's visible segments (head included if seen), each with its motion from its seen positions
    /// (<see cref="SegmentTracker"/>) and its distance to the player.</summary>
    private List<(NPC N, EnemyMotion M, float D)> ScanSegments(Player p, NPC head)
    {
        var screen = Visibility.Screen;
        var list = new List<(NPC, EnemyMotion, float)>();
        foreach (var n in Main.npc)
        {
            if (!n.active || !IsSegmentOf(n, head.whoAmI) || n.dontTakeDamage) continue;
            if (!Visibility.IsEntityVisible(n, screen, p)) continue;
            _segments.Observe(n.whoAmI, n.Center.X / 16f, n.Center.Y / 16f, Main.GameUpdateCount);
            list.Add((n, SegMotion(n), CombatKit.Offset(p, n).Length()));
        }
        _segments.Prune(Main.GameUpdateCount);
        return list;
    }

    /// <summary>A segment's motion: its hitbox with the velocity seen from its positions (the body reports none).</summary>
    private EnemyMotion SegMotion(NPC n)
    {
        var m = Motion(n);
        var (vx, vy) = _segments.Velocity(n.whoAmI);
        return n.whoAmI == _id ? m : m with { VX = vx, VY = vy };
    }

    /// <summary>The boss's motion; for the worm the head flies, it doesn't fall.</summary>
    private EnemyMotion WormMotion(NPC n) => Motion(n);
    /// <summary>How the player's own shots fly (learnt from what they do; kept across fights).</summary>
    private static readonly Ballistics Shots = new();
    /// <summary>Wall of Flesh: the default arena scans this far each way (the bridge), and keep_distance may be this big.</summary>
    public const int WallArenaSpan = 1500;
    public const float WallMaxKeep = 60f, WallLeadTicks = 150f;

    /// <summary>Wall of Flesh: the visible eye in line of sight (defense 0), else the mouth if it can be hit, else null
    /// (<see cref="WallTarget"/>).</summary>
    private NPC? PickWallPart(Player p, NPC mouth)
    {
        var screen = Visibility.Screen;
        var parts = new List<WallTarget.Part>();
        foreach (var n in Main.npc)
        {
            if (!n.active) continue;
            bool part = n.whoAmI == mouth.whoAmI || (n.type == NPCID.WallofFleshEye && n.realLife == mouth.whoAmI);
            if (!part || n.dontTakeDamage) continue;
            parts.Add(new WallTarget.Part(n.whoAmI, n.defense, CombatKit.Offset(p, n).Length(),
                Visibility.IsEntityVisible(n, screen, p), CombatKit.LineOfSight(p, n)));
        }
        return WallTarget.Pick(parts) is { } id ? Main.npc[id] : null;
    }

    /// <summary>Wall of Flesh progress: the gap to its front edge, which way it comes, the bridge left ahead.</summary>
    private string WallProgress(Player p, bool eye)
    {
        var wr = _bossMove.Wall;
        var npc = Main.npc[_id];
        float pcx = p.Center.X / 16f;
        string dir = wr.Dir > 0 ? "right" : wr.Dir < 0 ? "left" : "?";
        float gap = WallRunner.GapOf(CombatKit.Motion(npc), wr.Dir, pcx);
        string room = wr.RoomAhead(_arena, pcx) is { } r ? $", {r:0} tiles of bridge left" : "";
        bool end = wr.Cornered(_arena, CombatKit.Motion(npc), pcx);
        return $", wall {gap:0} tiles behind, moving {dir}{room}" + (wr.Running ? ", RUNNING ahead of it" : "")
               + (eye ? ", shooting an eye" : "") + (end ? ", END OF THE BRIDGE" : "")
               + (OnPlatform(p) ? ", ON PLATFORMS (eye lasers from below pass through: a Stone Block bridge is safer, and a platform bridge needs ~200 more tiles)" : "");
    }

    /// <summary>The player stands on a platform (Wall of Flesh fight: benchmarked, a Wood Platform bridge won 4 of 6
    /// vs 11 of 12 on Stone Block: more laser hits from below, ~25 s slower kills, ~200 more tiles of bridge used).</summary>
    private static bool OnPlatform(Player p)
    {
        var (x, y) = StateReader.StandingTile(p);
        if (!WorldGen.InWorld(x + 1, y + 1, 2)) return false;
        var a = Main.tile[x, y + 1];
        var b = Main.tile[x + 1, y + 1];
        return (a.HasTile && TileID.Sets.Platforms[a.TileType]) || (b.HasTile && TileID.Sets.Platforms[b.TileType]);
    }

    /// <summary>Golem: the piece to shoot now (<see cref="GolemRules.Pick"/>: the head while it can be hurt, then the
    /// body; hands_first: a fist first), or null when none that can be hurt is in sight and line of sight.</summary>
    private NPC? PickGolemPart(Player p, NPC body)
    {
        var screen = Visibility.Screen;
        var parts = new List<GolemRules.Part>();
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0 || GolemRules.PartOf(n.type) is not { } kind) continue;
            parts.Add(new GolemRules.Part(n.whoAmI, kind, TargetRules.IsAttackable(CombatKit.Traits(n)),
                Visibility.IsEntityVisible(n, screen, p), CombatKit.LineOfSight(p, n), n.life, CombatKit.Offset(p, n).Length()));
        }
        return GolemRules.Pick(parts, _targetPart == TargetPart.PartsFirst) is { } id ? Main.npc[id] : null;
    }

    /// <summary>Martian Saucer: what to shoot now (<see cref="SaucerRules.Pick"/>), or null.</summary>
    private NPC? PickSaucerPart(Player p)
    {
        var screen = Visibility.Screen;
        var parts = new List<SaucerRules.Part>();
        foreach (var n in Main.npc)
            if (n.active && n.life > 0 && n.type is SaucerRules.Turret or SaucerRules.Cannon or SaucerRules.Core)
                parts.Add(new SaucerRules.Part(n.whoAmI, n.type, TargetRules.IsAttackable(CombatKit.Traits(n)),
                    Visibility.IsEntityVisible(n, screen, p), CombatKit.LineOfSight(p, n), n.life));
        return SaucerRules.Pick(parts) is { } id ? Main.npc[id] : null;
    }

    /// <summary>Moon Lord: what to shoot now (<see cref="MoonLordRules.Pick"/>), or null.</summary>
    private NPC? PickMoonLordPart(Player p)
    {
        var screen = Visibility.Screen;
        var parts = new List<MoonLordRules.Part>();
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0 || MoonLordRules.PartOf(n.type) is not { } kind || kind == MoonLordPart.Leech) continue;
            parts.Add(new MoonLordRules.Part(n.whoAmI, kind, TargetRules.IsAttackable(CombatKit.Traits(n)),
                Visibility.IsEntityVisible(n, screen, p), CombatKit.LineOfSight(p, n), n.life, CombatKit.Offset(p, n).Length()));
        }
        return MoonLordRules.Pick(parts, _targetPart == TargetPart.PartsFirst) is { } id ? Main.npc[id] : null;
    }

    /// <summary>Moon Lord progress: the eyes' life, whether the core is open, True Eyes.</summary>
    private string MoonLordProgress(Player p)
    {
        int headLife = 0, headMax = 0, hands = 0, handLife = 0, trueEyes = 0;
        bool headAlive = false;
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0 || MoonLordRules.IsDeadEye(n.ai[0])) continue;
            switch (MoonLordRules.PartOf(n.type))
            {
                case MoonLordPart.Head: headAlive = true; headLife = n.life; headMax = n.lifeMax; break;
                case MoonLordPart.Hand: hands++; handLife += n.life; break;
                case MoonLordPart.TrueEye: trueEyes++; break;
            }
        }
        var core = Main.npc[_id];
        return MoonLordRules.Phase(headLife, headMax, headAlive, hands, handLife, TargetRules.IsAttackable(CombatKit.Traits(core)), trueEyes);
    }

    /// <summary>Beams near the player (<see cref="BeamThreat"/>): each one's sweep from its angle a tick ago. A beam
    /// crosses the whole screen, so one within its length of the player is seen. Returns how many there are.</summary>
    private int BeamPoints(Player p, List<EnemyMotion> others)
    {
        int count = 0;
        float pcx = p.Center.X / 16f, pcy = p.Center.Y / 16f;
        foreach (var pr in Main.projectile)
        {
            if (!pr.active || !pr.hostile || !CombatKit.IsBeam(pr.type)) continue;
            float len = pr.localAI[1] > 16f ? pr.localAI[1] / 16f : BeamDefaultTiles;
            float ox = pr.Center.X / 16f, oy = pr.Center.Y / 16f;
            if (MathF.Sqrt((ox - pcx) * (ox - pcx) + (oy - pcy) * (oy - pcy)) > len + 10f) continue;
            float angle = MathF.Atan2(pr.velocity.Y, pr.velocity.X);
            // Engine: the Deathray's ai[0] is its sweep (±0.012 rad/tick), localAI[1] its length (up to 2400 px).
            float w = 0f;
            if (MathF.Abs(pr.ai[0]) is > 0f and < MaxBeamSweep) w = pr.ai[0];
            else if (_beams.TryGetValue(pr.identity, out var last) && last.Tick == Main.GameUpdateCount - 1)
            {
                float da = angle - last.Angle;
                while (da > MathF.PI) da -= 2f * MathF.PI;
                while (da < -MathF.PI) da += 2f * MathF.PI;
                w = da;
            }
            else if (_beams.TryGetValue(pr.identity, out var older)) w = older.AngVel;
            _beams[pr.identity] = (Main.GameUpdateCount, angle, w);
            others.AddRange(BeamThreat.Virtual(ox, oy, angle, w, len, BeamHalfWidthTiles, pcx, pcy));
            count++;
        }
        return count;
    }

    public const float BeamDefaultTiles = 150f, BeamHalfWidthTiles = 2f, MaxBeamSweep = 0.05f;

    /// <summary>Ranged shots at the Cultist and Moon Lord's pieces go out to this far (the Cultist hovers 20-40 tiles
    /// above; the 20-tile limit of ordinary fights let a Megashark fire only ~8% of a Cultist fight).</summary>
    public const float LongFireTiles = 50f;

    private bool LongFire(Weapon w, float dist, AttackStrategy strategy) =>
        w.Style == WeaponStyle.Melee ? dist <= w.Reach + 1f
            : dist <= Math.Max(LongFireTiles, BossMovement.BossFireTiles(strategy, _keep));

    /// <summary>The Lunatic Cultist: what to shoot now (<see cref="CultistRules.Pick"/>), or null.</summary>
    private NPC? PickCultistPart(Player p)
    {
        var screen = Visibility.Screen;
        var parts = new List<CultistRules.Part>();
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0 || CultistRules.PartOf(n.type) is not { } kind) continue;
            parts.Add(new CultistRules.Part(n.whoAmI, kind, TargetRules.IsAttackable(CombatKit.Traits(n)),
                Visibility.IsEntityVisible(n, screen, p), CombatKit.LineOfSight(p, n), n.life, CombatKit.Offset(p, n).Length()));
        }
        return CultistRules.Pick(parts, _killMinions) is { } id ? Main.npc[id] : null;
    }

    /// <summary>Cultist goal (<see cref="CultistRules.Goal"/>): its ritual seen (its rune and the decoys circling, which
    /// <c>ai[0]</c> stands for) or its last sighting; the ring's centre from the decoys in sight.</summary>
    private MoveGoal? CultistGoal(Player p, NPC boss, bool visible)
    {
        var screen = Visibility.Screen;
        float sx = 0, sy = 0;
        int n = 0;
        foreach (var d in Main.npc)
        {
            if (!d.active || d.type != NPCID.CultistBossClone || !Visibility.IsEntityVisible(d, screen, p)) continue;
            sx += d.Center.X / 16f;
            sy += d.Center.Y / 16f;
            n++;
        }
        (float, float)? ring = n > 0 ? ((sx + boss.Center.X / 16f) / (n + 1), (sy + boss.Center.Y / 16f) / (n + 1)) : null;
        var seen = _bossSeen ?? CombatKit.Motion(boss);
        float bx = visible ? boss.Center.X / 16f : seen.CX, by = visible ? boss.Center.Y / 16f : seen.CY;
        return CultistRules.Goal(visible, visible && (int)boss.ai[0] == CultistRules.RitualAi, bx, by, ring, Main.GameUpdateCount - _lastSeen);
    }

    /// <summary>Cultist progress: its ritual, decoys in sight and its summons.</summary>
    private static string CultistProgress(Player p, bool ritual)
    {
        var screen = Visibility.Screen;
        int decoys = 0, visions = 0, lights = 0;
        bool dragon = false;
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0 || !Visibility.IsEntityVisible(n, screen, p)) continue;
            switch (CultistRules.PartOf(n.type))
            {
                case CultistPart.Decoy: decoys++; break;
                case CultistPart.Dragon: dragon = true; break;
                case CultistPart.Vision: visions++; break;
                case CultistPart.Light: lights++; break;
            }
        }
        return CultistRules.Phase(ritual, decoys, dragon, visions, lights);
    }

    /// <summary>A platform under the NPC's feet (its middle or either quarter column).</summary>
    private static bool OnPlatform(NPC n)
    {
        int y = (int)(n.Bottom.Y / 16f);
        foreach (float f in new[] { 0.25f, 0.5f, 0.75f })
            if (Main.tile[(int)((n.position.X + n.width * f) / 16f), y] is { HasTile: true } t && TileID.Sets.Platforms[t.TileType])
                return true;
        return false;
    }

    /// <summary>Golem progress: the head's life (the body can't be hurt until it is down) and the enrage warning.</summary>
    private string GolemProgress(Player p)
    {
        var body = Main.npc[_id];
        NPC? head = null;
        foreach (var n in Main.npc)
            if (n.active && n.type == NPCID.GolemHead && n.life > 0) { head = n; break; }
        string s = ", " + GolemRules.Phase(head?.life ?? 0, head?.lifeMax ?? 0, head != null, body.life, body.lifeMax);
        if (GolemRules.Enraged(p.ZoneJungle, StateReader.StandingTile(p).Y, Main.worldSurface, Main.UnderworldLayer))
        {
            s += GolemRules.EnragedNote;
            if (!_golemEnrageNoted)
            {
                _golemEnrageNoted = true;
                RecentEvents.Add("attack: Golem is enraged: you are outside the Underground Jungle (get_state biome must say jungle, below the surface)");
            }
        }
        return s;
    }

    /// <summary>target_part hands_first: the boss's part to shoot now (Skeletron's hands, Skeletron Prime's four arms:
    /// visible, in line of sight, least life first; <see cref="PartFocus"/>), or null.</summary>
    private NPC? PickPart(Player p, NPC boss)
    {
        if (boss.type is not (NPCID.SkeletronHead or NPCID.SkeletronPrime)) return null;
        var screen = Visibility.Screen;
        var parts = new List<PartFocus.Part>();
        foreach (var n in Main.npc)
        {
            if (!n.active || !IsPartOf(n.type, boss.type) || (int)n.ai[1] != boss.whoAmI) continue;
            if (!TargetRules.IsAttackable(CombatKit.Traits(n))) continue;
            parts.Add(new PartFocus.Part(n.whoAmI, n.life, CombatKit.Offset(p, n).Length(),
                Visibility.IsEntityVisible(n, screen, p), CombatKit.LineOfSight(p, n)));
        }
        return PartFocus.Pick(parts) is { } id ? Main.npc[id] : null;
    }

    /// <summary>hit_and_run: did a swing just start in reach? Then back off for a moment (<see cref="HitAndRunRhythm"/>).</summary>
    private bool SwingRhythm(Player p, AttackStrategy strategy, float dist, float reach)
    {
        bool started = p.itemAnimation > 0 && _lastAnim == 0;
        _lastAnim = p.itemAnimation;
        if (strategy != AttackStrategy.HitAndRun)
        {
            _rhythm.Reset();
            return false;
        }
        return _rhythm.Tick(started, dist, reach);
    }

    /// <summary>What the result reports: weapon, ammo and strategy in use, and every switch so far.</summary>
    private void UpdateStats(Player p, Weapon w, AttackStrategy strategy)
    {
        _stats.Weapon = w.Item.Name;
        _stats.Ammo = _loadout.AmmoInUse(p);
        _stats.Strategy = Strategies.Name(strategy);
        while (_stats.Switches.Count < _loadout.Switches.Count) _stats.AddSwitch(_loadout.Switches[_stats.Switches.Count]);
        Result = _stats.Result(Main.GameUpdateCount);
    }

    /// <summary>Count a focused minion that died since it was picked.</summary>
    private void TrackMinionKill()
    {
        if (_minion is not { } m) return;
        var n = Main.npc[m.Id];
        if (n.active && n.type == m.Type) return;
        if (CombatKit.WasKilled(m.Id, m.Type, m.Since)) _stats.AddKill(Lang.GetNPCNameValue(m.Type));
        _minion = null;
    }

    /// <summary>How far the weapon is used on a hostile other than the target: melee its reach, ranged the strategy's
    /// firing range (<see cref="Strategies.FireRange"/>).</summary>
    private float FireRangeOf(Weapon w, AttackStrategy strategy) =>
        w.Style == WeaponStyle.Melee ? w.Reach : Strategies.FireRange(strategy, _keep);

    /// <summary>The weapon is used on <paramref name="n"/> (not the target): count it if it dies.</summary>
    private void NoteSideTarget(NPC n)
    {
        if (n.whoAmI == _id) return;
        if (_sideTargets.TryGetValue(n.whoAmI, out var t) && t.Type == n.type) return;
        _sideTargets[n.whoAmI] = (n.type, Main.GameUpdateCount, n.GivenOrTypeName);
    }

    /// <summary>Count the side targets that died since the weapon was used on them; forget the ones gone otherwise.</summary>
    private void TrackSideKills()
    {
        if (_sideTargets.Count == 0) return;
        List<int>? gone = null;
        foreach (var (id, t) in _sideTargets)
        {
            var n = Main.npc[id];
            if (_minion?.Id == id) { (gone ??= new()).Add(id); continue; } // TrackMinionKill counts it
            if (n.active && n.type == t.Type && n.life > 0) continue;
            if (!CombatKit.WasKilled(id, t.Type, t.Since)) { }
            else if (n.type == t.Type) _stats.AddKill(t.Name, EntityReader.TileOf(n).X, EntityReader.TileOf(n).Y);
            else _stats.AddKill(t.Name);
            (gone ??= new()).Add(id);
        }
        if (gone != null) foreach (int id in gone) _sideTargets.Remove(id);
    }

    public void OnCancel(GameCtx ctx) => Cleanup(ctx);

    private static EnemyMotion Motion(NPC n) => CombatKit.Motion(n);

    /// <summary>Golem's head (on the body or flown free) is in sight: it shoots Fireballs and Eye Beams at the player.</summary>
    private static bool GolemHeadInSight(Player p, LlmPlayer.Core.Observe.ScreenRect screen)
    {
        foreach (var n in Main.npc)
            if (n.active && n.type is NPCID.GolemHead or NPCID.GolemHeadFree && Visibility.IsEntityVisible(n, screen, p)) return true;
        return false;
    }

    private static bool IsGolemFist(NPC n) => n.type is NPCID.GolemFistLeft or NPCID.GolemFistRight;

    private MoveToTask? _retreatWalk;
    private List<TilePoint>? _retreatSpots;
    private TilePoint? _retreatedTo;
    private int _retreatWalkTicks;
    /// <summary>Time limit of the retreat's walk to a safe spot (all tries together, ticks).</summary>
    public const int RetreatWalkMaxTicks = 8 * 60;

    /// <summary>What to do about low life with no heal (the end of a retreat's reason).</summary>
    private static string RetreatAdvice(Player p) =>
        (p.potionDelay > 0 ? $"Potion Sickness for another {(p.potionDelay + 59) / 60} s" : "no healing potion")
        + ": get away and heal (nurse_heal, a bed, wait for the sickness to end), leave with a Recall Potion / Magic Mirror, "
        + "or set_reflexes {emergency_item, emergency_below} so one is used by itself next time";

    /// <summary>Get away from the visible hostiles and off every hazard (no attacking beyond passing fire), then fail
    /// with "low life". First a walk to the safest stand nearby (<see cref="SafeSpot"/>: farthest from the attackers,
    /// touching nothing hot, not over lava, under a roof if there is one), since running left or right along the floor
    /// did nothing in a pit or beside lava (instance 0: "the attack task's retreat did nothing at 26 life"); then, or
    /// when no such spot exists, the run along the floor away from them.</summary>
    private GameTaskStatus TickRetreat(GameCtx ctx)
    {
        var p = ctx.Player;
        var c = p.Center / 16f;
        var dxs = new List<float>();
        var hostiles = new List<(float X, float Y)>();
        float nearest = float.MaxValue;
        foreach (var n in CombatKit.VisibleNpcs(p))
        {
            if (!TargetRules.IsAttackable(n)) continue;
            float dx = n.X - c.X, dy = n.Y - c.Y;
            float d = MathF.Sqrt(dx * dx + dy * dy);
            if (d > 30f) continue;
            dxs.Add(dx);
            hostiles.Add((n.X, n.Y));
            nearest = Math.Min(nearest, d);
        }
        string life = $"life {p.statLife}/{p.statLifeMax2}";
        var (sx, sy) = StateReader.StandingTile(p);
        var stand = new TilePoint(sx, sy);
        // The safest stand nearby first (not in a boss arena: the fight's own movement owns that).
        if (_retreatSpots == null && (_arena != null || p.velocity.Y == 0f)) // in the air: pick once landed
            _retreatSpots = _arena == null ? SafeSpot.Pick(ctx.Grid, stand, hostiles) : new List<TilePoint>();
        if (_retreatWalk == null && _retreatSpots is { Count: > 0 } && _retreatWalkTicks < RetreatWalkMaxTicks)
        {
            var spot = _retreatSpots[0];
            _retreatSpots.RemoveAt(0);
            _retreatWalk = new MoveToTask(spot, allowDig: false, allowBuild: false, tolerance: 0, name: Name);
        }
        if (_retreatWalk != null)
        {
            Progress = $"retreating to the safest spot nearby {_retreatWalk.Goal} ({life}, no healing available)";
            var ws = ++_retreatWalkTicks > RetreatWalkMaxTicks ? GameTaskStatus.Failed : _retreatWalk.Tick(ctx);
            if (ws == GameTaskStatus.Running) return GameTaskStatus.Running;
            if (ws == GameTaskStatus.Succeeded) _retreatedTo = _retreatWalk.Goal;
            else _retreatWalk.OnCancel(ctx);
            _retreatWalk = null;
            ControlState.Pending = default;
            if (ws == GameTaskStatus.Succeeded)
                return Finish(ctx, GameTaskStatus.Failed, $"low life: retreated to {_retreatedTo} ({life}; {RetreatAdvice(p)})");
            return GameTaskStatus.Running; // the next spot, or the run along the floor
        }
        Progress = $"retreating ({life}, no healing available)";
        if (++_retreatTicks >= RetreatMaxTicks || nearest >= RetreatClearTiles)
            return Finish(ctx, GameTaskStatus.Failed, $"low life: retreated ({life}; {RetreatAdvice(p)})");

        bool safeL = StepSafety.IsSafe(ctx.Grid, stand, -1) && (_arena?.Allows(sx, -1) ?? true);
        bool safeR = StepSafety.IsSafe(ctx.Grid, stand, 1) && (_arena?.Allows(sx, 1) ?? true);
        int dir = Retreat.Direction(dxs, safeL, safeR);
        ControlIntent intent = default;
        intent = CombatKit.Step(intent, p, ctx.Grid, dir, wantUp: false, ref _lastJump);
        // Running away doesn't stop the weapon: whatever can be hit on the way is (OpportunisticFire).
        if (_weapon is { } w && CombatKit.StillUsable(p, w)
            && CombatKit.PickFire(CombatKit.FireTargets(p, w, 30f), w, FireRangeOf(w, Strategies.Effective(_loadout.Strategy, w.Style))) is { } opp)
        {
            NoteSideTarget(opp);
            intent = CombatKit.Aim(intent, p, w, opp, _lease.HoldItem(p, w.Item), ref _lastUse, ballistics: Shots);
            Progress += $", hitting {opp.GivenOrTypeName} on the way";
        }
        ControlState.Pending = intent;
        return GameTaskStatus.Running;
    }

    /// <param name="retarget">target all switching to a nearer hostile mid-fight (<see cref="TargetSwitch"/>): a dodge
    /// under way goes on.</param>
    private void SetTarget(NPC npc, bool retarget = false)
    {
        // A segment that shares another NPC's life (realLife: a Wall of Flesh eye -> the mouth, a Destroyer or Wyvern body
        // or tail segment -> the head): that NPC is the target (eyes are aimed at by PickWallPart, segments by WormTarget).
        if (SegmentLinks.HeadOf(npc.whoAmI, npc.realLife) is var headId && headId != npc.whoAmI && Main.npc[headId] is { active: true } head) npc = head;
        // A Golem piece (head, fist, free head): the body is the boss (its death ends the fight).
        if (GolemRules.IsPiece(npc.type))
            foreach (var g in Main.npc)
                if (g.active && g.type == NPCID.Golem && g.life > 0) { npc = g; break; }
        // A Moon Lord piece (head, hand, True Eye): the core is the boss (its death ends the fight).
        if (MoonLordRules.IsPiece(npc.type))
            foreach (var c in Main.npc)
                if (c.active && c.type == NPCID.MoonLordCore && c.life > 0) { npc = c; break; }
        // A Martian Saucer piece (hull, turret, cannon): the core is the boss (its death ends the fight).
        if (SaucerRules.IsPiece(npc.type))
            foreach (var c in Main.npc)
                if (c.active && c.type == SaucerRules.Core && c.life > 0) { npc = c; break; }
        // A Cultist decoy (never shot): the real Cultist is the target.
        if (CultistRules.NeverShoot(npc.type))
            foreach (var c in Main.npc)
                if (c.active && c.type == NPCID.CultistBoss && c.life > 0) { npc = c; break; }
        // target_part spazmatism_first: Retinazer chosen while Spazmatism lives and is in sight: Spazmatism first.
        // retinazer_first: the other way round (Spazmatism stays in its milder first phase until it is alone).
        int first = _targetPart switch { TargetPart.SpazmatismFirst => NPCID.Spazmatism, TargetPart.RetinazerFirst => NPCID.Retinazer, _ => -1 };
        if (first >= 0 && npc.type is NPCID.Retinazer or NPCID.Spazmatism && npc.type != first)
            foreach (var n in Main.npc)
                if (n.active && n.type == first && n.life > 0 && Visibility.IsEntityVisible(n)) { npc = n; break; }
        _isWall = npc.type == NPCID.WallofFlesh;
        _isGolem = npc.type == NPCID.Golem;
        _isCultist = npc.type == NPCID.CultistBoss;
        _isMoonLord = npc.type == NPCID.MoonLordCore;
        _isSaucer = npc.type == SaucerRules.Core;
        // A worm: the Destroyer, or any NPC whose segments share its life (a Wyvern's 15, a Bone Serpent's ...); never
        // the Golem (its pieces are handled by GolemRules).
        _isWorm = npc.type == NPCID.TheDestroyer || (!_isWall && !_isGolem && HasSegments(npc.whoAmI));
        _segments.Reset();
        _id = npc.whoAmI;
        _type = npc.type;
        _targetName = npc.GivenOrTypeName;
        _targetSince = _lastSeen = Main.GameUpdateCount;
        _headSeen = null;
        _moveFailures = 0;
        if (!retarget) _evasion.Reset();
        _switch.Reset();
        _sideTargets.Remove(npc.whoAmI);
        _kiter.Reset();
        _stanceHold.Reset();
        _rhythm.Reset();
        _lastBossDist = float.MaxValue;
        _boss = EntityReader.IsBoss(npc);
        if (_boss)
        {
            _bossMove.Reset();
            _focus.Reset();
            _spin.Reset();
            _probes.Reset();
            _minion = null;
            _stats.ObserveBoss(_targetName, npc.life, npc.lifeMax);
        }
    }

    /// <summary>Give up on the current target (all mode) and move on.</summary>
    private GameTaskStatus Skip(GameCtx ctx)
    {
        _skipped.Add(_id);
        return NextTarget(ctx);
    }

    private bool Within(NpcTraits n, Vector2 c) => Vector2.Distance(new Vector2(n.X, n.Y), c) <= _radius;

    private GameTaskStatus NextTarget(GameCtx ctx)
    {
        StopMove(ctx);
        ControlState.Pending = default;
        var p = ctx.Player;
        var c = p.Center / 16f;
        var visible = CombatKit.VisibleNpcs(p);
        bool Skipped(NpcTraits n) => _skipped.Contains(n.Id) || _skipped.Contains(SegmentLinks.HeadOf(n.Id, Main.npc[n.Id].realLife));
        // Skipped ones still in sight and in the radius count as left (the reply said "no hostiles left" while a skipped
        // Lunatic Devotee stood at the ritual).
        int unreachable = visible.Count(n => Skipped(n) && TargetRules.IsAttackable(n) && Within(n, c));
        var candidates = visible.Where(n => !Skipped(n)).ToList();
        // Never one that can't be hit from here and can't get at the player (it would be walked at for nothing).
        candidates.RemoveAll(n =>
        {
            if (Engageable(p, Main.npc[n.Id])) return false;
            if (TargetRules.IsAttackable(n) && Within(n, c)) unreachable++;
            return true;
        });
        _unengageable = 0;
        // Shooters and casters first (they hurt from where they stand), as auto-defend ranks them.
        if (TargetRules.PickFirst(candidates, c.X, c.Y, _radius, id => CombatKit.IsShooter(Main.npc[id])
                ? ThreatRules.ShooterPriorityTiles + (CombatKit.IsCaster(Main.npc[id]) ? ThreatRules.CasterPriorityTiles : 0f) : 0f) is not { } next)
        {
            int n = _stats.Kills.Count;
            string skipped = _skipped.Count > 0 ? $", skipped {_skipped.Count} out of reach/sight" : "";
            string left = unreachable > 0 ? $"no reachable hostiles left within {_radius:0} tiles ({unreachable} in sight can't be hit from here or get at you)" : $"no hostiles left within {_radius:0} tiles";
            return Finish(ctx, GameTaskStatus.Succeeded, $"{left}: killed {n}{skipped}");
        }
        SetTarget(Main.npc[next.Id]);
        return GameTaskStatus.Running;
    }

    private void StopLof(GameCtx ctx)
    {
        _lofMove?.OnCancel(ctx);
        _lofMove = null;
    }

    private void StopMove(GameCtx ctx)
    {
        _moveIdle = 0;
        if (_move == null) return;
        _move.OnCancel(ctx);
        _move = null;
    }

    /// <summary>Ticks a walk toward the target may sit unticked (a dodge, a moment of holding / kiting) and still be
    /// resumed as it was: its path, its plan in flight, no new start from a standstill.</summary>
    public const int MoveGraceTicks = 60;
    private int _moveIdle, _moveFor = -1;

    /// <summary>Not walking this tick: keep the walk for <see cref="MoveGraceTicks"/>, then drop it.</summary>
    private void SuspendMove(GameCtx ctx)
    {
        if (_move == null) return;
        if (++_moveIdle > MoveGraceTicks) StopMove(ctx);
        else _move.Suspend();
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string reason)
    {
        Reason = reason;
        Result = _stats.Result(Main.GameUpdateCount);
        if (_stats.BossKilled) Arenas.Forget();
        Cleanup(ctx);
        return status;
    }

    private void Cleanup(GameCtx ctx)
    {
        Reflexes.ClearHealOverride(this);
        StopLof(ctx);
        _retreatWalk?.OnCancel(ctx);
        _retreatWalk = null;
        _climb?.OnCancel(ctx);
        _climb = null;
        _bypass?.OnCancel(ctx);
        _bypass = null;
        _approach?.OnCancel(ctx);
        _approach = null;
        StopMove(ctx);
        ControlState.Pending = default;
        _loadout.Restore(ctx.Player); // ammo swaps are newer than the lease's swap: undo them first
        _lease.Restore(ctx.Player);
        while (_stats.Switches.Count < _loadout.Switches.Count) _stats.AddSwitch(_loadout.Switches[_stats.Switches.Count]);
        Result = _stats.Result(Main.GameUpdateCount);
    }
}
