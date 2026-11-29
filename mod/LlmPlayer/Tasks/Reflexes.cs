using LlmPlayer.Bridge;
using LlmPlayer.Config;
using LlmPlayer.Control;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>
/// Surfacing, auto-defend and quick-heal, ticked by <see cref="TaskHost"/> every update while the AI drives, before the
/// task. Decisions (and the precedence between reflexes and the task) come from Core's <see cref="ReflexArbiter"/>:
/// <list type="number">
/// <item>Surfacing, above everything (attack too): the head is in liquid (vanilla <c>Collision.DrownCollision</c>), no
/// gills/merfolk, and breath below 45 % of breathMax. Reflexes then swim/jump to the nearest known air
/// (<see cref="Surfacer"/> over the fair-vision grid, sideways when rock is overhead; without swimming gear along the
/// bottom to where a jump off it reaches air, e.g. a lake's shore slope) and keep the controls until
/// breath is back to 90 %; the paused task then resumes. Emits <c>reflex {kind: "surface"}</c> /
/// <c>"surface_end"</c>.</item>
/// <item>Quick-heal: any time, no controls involved — calls <see cref="Player.QuickHeal"/> (the quick-heal hotkey's
/// action, same potion/sickness rules) below <c>QuickHealThreshold</c>, or below a running attack's higher
/// <c>heal_below</c> (<see cref="SetHealOverride"/>). Also during attack: quick-heal never needs the controls.</item>
/// <item>Auto-defend: while idle, waiting, or in a task it may pause (<see cref="TaskPhases"/>: move_to, explore,
/// talk_to_npc, chop_tree, mine, mine_area, pick_up_items, place, use_item until it presses "use"), and a visible
/// hostile is within the weapon's reach (set_reflexes' <c>weapon</c>/<c>ammo</c>, <see cref="SetDefendLoadout"/>;
/// default the best one) (or just touched the player and is one tile beyond it,
/// <see cref="ThreatRules"/>). <see cref="Tick"/> then returns true: reflexes own <see cref="ControlState.Pending"/>
/// this tick and TaskHost does not tick the task (it is paused, not cancelled, and resumes ~1/3 s after the last
/// threat, once the defender's swing has ended). Ranged weapons engage from <see cref="ThreatRules.RangedDefendTiles"/>,
/// and the target is the one that will be nearest a moment later (<see cref="ThreatRules.Priority"/>: a diving Eater of
/// Souls before a shuffling zombie). A visible hostile within <see cref="ThreatRules.DangerTiles"/> also keeps the
/// defence on when it can't be hit (a Devourer in the ground). The defender stands its ground unless the contact
/// forecast (<see cref="Evasion"/> over every hostile within <see cref="CombatKit.DodgeTiles"/>) says one will touch it:
/// then it steps or jumps out of the way (safe columns only, never dropping through the floor). It aims and swings/shoots; it switches
/// to its weapon only after a tool swing in progress ends (<see cref="HeldItemLease.Hold"/> waits; meanwhile "use" is
/// released, so the swing does end). The previously held item comes back (<see cref="EndDefense"/>) before the task
/// ticks again, so a task lease that swapped a main-inventory tool into the hotbar finds it where it left it.</item>
/// <item>Rim safety (<see cref="RimGuard"/>): within <see cref="RimGuard.SafeTiles"/> of a fatal drop with a hostile
/// within <see cref="RimGuard.AlertTiles"/> (a flyer within <see cref="RimGuard.FlyerAlertTiles"/>), auto-defend
/// takes over even without a target in reach and walks away from the edge first (<c>rim_back_off</c>); dodges never go
/// toward an edge closer than <see cref="RimGuard.DodgeRoomTiles"/>. In the air after a hit (or a defence's hop), when
/// the trajectory would end in a fatal fall, it steers against the knockback (<c>rim_recover</c>), over every task.</item>
/// <item>attack (and a use_item that already pressed "use") keeps the controls.</item>
/// </list>
/// Each firing emits <c>reflex {kind, …}</c> and is noted in get_state's recent events. Main thread only.
/// </summary>
public static class Reflexes
{
    private static readonly ReflexArbiter Arbiter = new();
    private static HeldItemLease _lease = new();
    private static Weapon? _weapon;
    private static WeaponLoadout _loadout = NewLoadout(null, null);
    private static Item? _defendWeapon, _defendAmmo;

    /// <summary>The weapon / ammo auto-defend uses (set_reflexes), null = auto (best weapon, vanilla ammo order).</summary>
    public static Item? DefendWeapon => _defendWeapon;
    public static Item? DefendAmmo => _defendAmmo;

    /// <summary>Choose auto-defend's weapon and ammo (null = auto). If the weapon becomes unusable it falls back to the
    /// best other one (and back once it works again), with a weapon_switch event.</summary>
    public static void SetDefendLoadout(Player p, Item? weapon, Item? ammo)
    {
        _loadout.Restore(p);
        _defendWeapon = weapon;
        _defendAmmo = ammo;
        _loadout = NewLoadout(weapon, ammo);
        _weapon = null;
    }

    private static WeaponLoadout NewLoadout(Item? weapon, Item? ammo) =>
        new(weapon, ammo, fallback: true, AttackStrategy.Hold, who: "auto-defend");
    private static int _targetId = -1;
    private static bool _lastUse, _lastJump;
    private static readonly Evasion _evasion = new();
    private static readonly (uint Tick, int Type, int Identity, float VY)[] _shotSeen = new (uint, int, int, float)[Main.maxProjectiles + 1];
    private const int MaxDodgeOthers = 12;

    /// <summary>Dodges auto-defend started since the game started.</summary>
    public static int Dodges { get; private set; }

    private static Surfacer Surfacer = new();

    private static object? _healOwner;
    private static float _healOverride;

    /// <summary>Quick-heals that used a potion since the game started (attack reports its own difference).</summary>
    public static int PotionsUsed { get; private set; }

    /// <summary>The quick-heal threshold in effect: the config's, or a running task's higher override.</summary>
    public static float HealThreshold => Math.Max(LlmConfig.Current.QuickHealThreshold, _healOwner != null ? _healOverride : 0f);

    /// <summary>Raise the quick-heal threshold while <paramref name="owner"/> (a task) runs; the config is untouched.</summary>
    public static void SetHealOverride(object owner, float threshold)
    {
        _healOwner = owner;
        _healOverride = threshold;
    }

    /// <summary>Drop <paramref name="owner"/>'s override (no-op if another task set one since).</summary>
    public static void ClearHealOverride(object owner)
    {
        if (ReferenceEquals(_healOwner, owner)) _healOwner = null;
    }

    /// <summary>True while auto-defend owns the controls.</summary>
    public static bool Defending => Arbiter.Defending;

    /// <summary>True while the surfacing reflex owns the controls.</summary>
    public static bool Surfacing => Arbiter.Surfacing;

    /// <summary>Which tasks auto-defend may pause: Core's <see cref="TaskPhases"/> (by task name).</summary>
    public static TaskPhase PhaseOf(IGameTask<GameCtx>? task) => TaskPhases.Of(task);

    /// <summary>Run the reflexes for this tick. Returns true when they own the controls (skip the task).</summary>
    public static bool Tick(Player p, IGameTask<GameCtx>? task)
    {
        var cfg = LlmConfig.Current;
        var phase = PhaseOf(task);

        NPC? threat = null;
        CombatKit.DefendView view = default;
        if (cfg.AutoDefend && phase != TaskPhase.Busy)
        {
            _weapon = _loadout.Tick(p, 0, applyAmmo: false);
            if (_weapon != null)
            {
                view = CombatKit.DefendScan(p, _weapon);
                threat = view.Target;
            }
        }

        // Hostile projectiles about to pass through the player (a Demon's sickles, a Fire Imp's burning spheres, fired
        // from beyond the weapon's reach and through blocks): the defence takes over to dodge them too.
        List<EnemyMotion>? incoming = null;
        if (cfg.AutoDefend && phase != TaskPhase.Busy && _weapon != null)
        {
            incoming = ProjectileThreats.Select(CombatKit.HostileShots(p, _shotSeen, Observe.Visibility.Screen), p.Center.X / 16f, p.Center.Y / 16f);
            if (incoming.Count == 0) incoming = null;
        }

        // Rim safety (RimGuard): near a fatal drop with a hostile about, back off from the edge before fighting.
        var rim = RimScan(p, view.Nearby, view.NearestFlyer, incoming != null);
        bool rimAlert = rim.Alert && cfg.AutoDefend && phase != TaskPhase.Busy;

        // A defence that can't do anything (no line of sight, out of reach, nothing closing in: Eaters of Souls over a
        // shelter roof) releases the paused task after a few seconds (DefendStall) and re-engages once one closes in.
        bool engaged = threat != null || view.Danger || rimAlert || incoming != null;
        var (nearest, nearestName) = NearestHostile(p, view);
        var stall = Stall.Tick(new StallInputs(engaged && cfg.AutoDefend, phase == TaskPhase.Defendable, nearest,
            HitLanded: CombatKit.TicksSinceHitNpc <= 1, Hurt: CombatKit.TicksSinceHurt <= 1));
        if (stall.Released) StallReleased(task, view, nearestName);
        if (stall.Reengaged)
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "auto_defend_reengaged", Name = nearestName, Distance = MathF.Round(nearest, 1), Paused = task?.Name });
        if (stall.Suppress) engaged = false;

        float healAt = HealThreshold;
        bool low = p.statLife > 0 && p.statLife < healAt * p.statLifeMax2;
        bool headWet = HeadInLiquid(p);
        bool trapped = headWet && Trapped(p);
        var d = Arbiter.Tick(new ReflexInputs(phase, cfg.AutoDefend, engaged, p.statLife, p.statLifeMax2,
            healAt, p.HasBuff(BuffID.PotionSickness) || p.potionDelay > 0,
            low && p.QuickHeal_GetItemToUse() != null, UsingItem: p.itemAnimation > 0 || p.itemTime > 0,
            HeadInLiquid: headWet, Breath: p.breath, BreathMax: p.breathMax, WaterBreathing: CanBreatheInLiquid(p),
            Trapped: trapped, Escaping: _escape != null || _escapeDig != null));

        if (d.QuickHeal) QuickHeal(p);
        if (d.DefendEnded) EndDefense(p);
        if (d.SurfaceEnded) EndSurfacing(p);
        NotePause(task, d.Surface ? "surfacing for air" : d.Defend ? "auto-defend" : null, threat?.GivenOrTypeName ?? nearestName);
        if (d.Surface) return Surface(p, task, d.SurfaceStarted);
        int? recover = AirRecovery(p, task);
        if (!d.Defend)
        {
            if (recover is not { } rd) return false;
            ControlState.Pending = new ControlIntent { Left = rd < 0, Right = rd > 0 };
            return true;
        }

        if (threat != null && (d.DefendStarted || threat.whoAmI != _targetId))
        {
            _targetId = threat.whoAmI;
            Report(new { Kind = "auto_defend", Target = threat.whoAmI, Name = threat.GivenOrTypeName, Paused = task?.Name },
                $"reflex: auto-defend vs {threat.GivenOrTypeName}" + (task != null ? $" (paused {task.Name})" : ""));
        }

        // Hold the ground unless a contact is coming (Evasion against every hostile nearby: step / jump out of the
        // way, never into an unsafe column, never dropping through the floor); aim and use the weapon at the target.
        ControlIntent intent = Dodge(p, threat, view.Nearby, rim, incoming);
        // Off the rim first: walking away from the edge beats any dodge there (a dodge hop on the rim is what the next
        // hit's knockback throws over it).
        if (rim.BackOff != 0 && recover == null)
        {
            if (!_backingOff)
            {
                _backingOff = true;
                RimBackOffs++;
                Report(new { Kind = "rim_back_off", Dir = rim.BackOff, EdgeLeft = Cap(rim.Left), EdgeRight = Cap(rim.Right), Paused = task?.Name },
                    $"reflex: backing off a fatal drop ({(rim.BackOff < 0 ? "left" : "right")}) before fighting");
            }
            intent = BackOff(intent with { Left = false, Right = false, Jump = false }, p, rim.BackOff);
        }
        else if (rim.BackOff == 0) _backingOff = false;
        if (recover is { } r) intent = intent with { Left = r < 0, Right = r > 0, Jump = false };
        if (threat != null && _weapon is { } w)
        {
            _loadout.ApplyAmmo(p);
            bool held = _lease.Hold(p, w.Slot);
            // A Voodoo Demon over lava keeps its doll out of the lava (it would summon the Wall of Flesh): aim, don't fire.
            bool voodoo = CombatKit.VoodooHold(p, threat, new Observe.GameTileGrid(p));
            intent = CombatKit.Aim(intent, p, w, threat, fire: held && !voodoo, ref _lastUse);
        }
        ControlState.Pending = intent;
        return true;
    }

    private static readonly DefendStall Stall = new();

    /// <summary>Times a stalled defence released its task since the game started.</summary>
    public static int StallReleases { get; private set; }

    /// <summary>The nearest visible hostile that could reach the player: in line of sight, or one that passes through
    /// blocks (a Devourer). Eaters of Souls bobbing against a shelter roof are not (+∞). The name is of the nearest
    /// visible hostile of any kind (for messages).</summary>
    private static (float Dist, string? Name) NearestHostile(Player p, CombatKit.DefendView view)
    {
        if (view.Nearby == null) return (float.PositiveInfinity, null);
        float best = float.PositiveInfinity;
        string? name = Nearest(p, view.Nearby)?.GivenOrTypeName;
        foreach (var n in view.Nearby)
        {
            float d = CombatKit.Offset(p, n).Length();
            if (d < best && (n.noTileCollide || CombatKit.LineOfSight(p, n))) best = d;
        }
        return (best, name);
    }

    private static void StallReleased(IGameTask<GameCtx>? task, CombatKit.DefendView view, string? nearestName)
    {
        StallReleases++;
        int n = view.Nearby?.Count ?? 0;
        var payload = new { Kind = "auto_defend_released", Hostiles = n, Nearest = nearestName, Resumed = task?.Name, Releases = Stall.Releases };
        if (!Stall.FirstRelease)
        {
            BridgeSystem.Emit(EventNames.Reflex, payload);
            return;
        }
        string who = n == 1 && nearestName != null ? nearestName : $"{n} hostiles";
        // Sticky: the coin pickups and fights that follow must not push it out before the LLM's next get_state.
        BridgeSystem.Emit(EventNames.Reflex, payload);
        RecentEvents.Add($"auto-defend: {who} nearby but can't reach them (in shelter?) - task {task?.Name} resumed; "
            + "the defence re-engages when one closes in, hits or becomes hittable (use attack, leave on the other side, or wait)", sticky: true);
    }

    // The paused task's progress shows why it is paused (TaskRunner.ProgressView).
    private static string? _pauseReflex, _pauseWho;
    private static uint _pauseSince;
    private static object? _pauseTask;

    private static void NotePause(IGameTask<GameCtx>? task, string? reflex, string? who)
    {
        if (task == null || reflex == null)
        {
            _pauseReflex = _pauseWho = null;
            _pauseTask = null;
            _pauseSince = 0;
            return;
        }
        if (_pauseReflex != reflex || !ReferenceEquals(_pauseTask, task)) _pauseSince = Main.GameUpdateCount;
        _pauseReflex = reflex;
        _pauseTask = task;
        if (who != null || reflex != "auto-defend") _pauseWho = reflex == "auto-defend" ? who : null;
    }

    /// <summary>The running task's progress as get_task / get_state show it: prefixed with the reflex pausing it.</summary>
    public static string? ProgressView(string? progress) =>
        _pauseReflex == null ? progress
            : PauseNote.Format(_pauseReflex, _pauseWho, (int)Math.Min(int.MaxValue, Main.GameUpdateCount - _pauseSince), progress);

    /// <summary>What <see cref="RimGuard"/> sees around the player standing on the ground: floor tiles to the nearest
    /// fatal drop on each side, whether a hostile is near enough to back off from a rim first, and which way.</summary>
    private readonly record struct RimView(int Left, int Right, bool Alert, int BackOff)
    {
        public static readonly RimView None = new(int.MaxValue, int.MaxValue, false, 0);
    }

    private static bool _backingOff;
    private static bool _recovering;

    /// <summary>Times auto-defend backed off a rim / steered against knockback over a fatal drop since the game started.</summary>
    public static int RimBackOffs { get; private set; }
    public static int RimRecoveries { get; private set; }

    private static int SafeFall(Player p) => Math.Max(0, 25 + p.extraFall - 5);
    private static bool NoFallDamage(Player p) => p.noFallDmg || p.equippedWings != null;
    private static int? Cap(int edge) => edge == int.MaxValue ? null : edge;

    // The edges seen from the last tile stood on: in the air (a hop, a knockback) they are carried along by the
    // distance moved since, so the alert and the back-off don't drop out mid-jump.
    private static (int Left, int Right, int X, uint Tick) _groundEdges;
    private const int AirEdgesTicks = 90;

    /// <param name="shotIncoming">A hostile projectile is about to pass through the player (a sickle from a Demon out of
    /// reach): its knockback throws over a rim as well as a contact's.</param>
    private static RimView RimScan(Player p, List<NPC>? nearby, float nearestFlyer, bool shotIncoming = false)
    {
        if (nearby == null || NoFallDamage(p) || p.mount.Active) return RimView.None;
        var (sx, sy) = StateReader.StandingTile(p);
        int l, r;
        if (p.velocity.Y == 0f)
        {
            (l, r) = RimGuard.Edges(new Observe.GameTileGrid(p), new TilePoint(sx, sy), SafeFall(p));
            _groundEdges = (l, r, sx, Main.GameUpdateCount);
        }
        else if (_groundEdges.Tick != 0 && Main.GameUpdateCount - _groundEdges.Tick <= AirEdgesTicks)
        {
            int dx = sx - _groundEdges.X;
            l = Shift(_groundEdges.Left, dx);
            r = Shift(_groundEdges.Right, -dx);
        }
        else return RimView.None;
        if (nearby.Count == 0 && nearestFlyer > RimGuard.FlyerAlertTiles && !shotIncoming) return new RimView(l, r, false, 0);
        bool alert = nearestFlyer <= RimGuard.FlyerAlertTiles || shotIncoming;
        foreach (var n in nearby)
            if (!alert && CombatKit.Offset(p, n).Length() <= RimGuard.AlertTiles) { alert = true; break; }
        bool near = RimGuard.NearRim(l, r);
        int back = near ? RimGuard.BackOffDir(l, r) : 0;
        // Nowhere to back off to (a ledge against the chasm wall): don't hold the task there, it is what climbs out.
        if (back != 0 && p.velocity.Y == 0f)
        {
            var grid = new Observe.GameTileGrid(p);
            var st = new TilePoint(sx, sy);
            if (StepSafety.WallAhead(grid, st, back) || !StepSafety.IsSafe(grid, st, back)) return new RimView(l, r, false, 0);
        }
        return new RimView(l, r, alert && near, alert && near ? back : 0);
    }

    private static int Shift(int edge, int by) => edge == int.MaxValue ? edge : Math.Max(0, edge + by);

    /// <summary>Walk away from a rim: the run key only (no jump: a hop would leave the ground the scan stands on),
    /// never into an unsafe column (<see cref="StepSafety"/>).</summary>
    private static ControlIntent BackOff(ControlIntent intent, Player p, int dir)
    {
        var (sx, sy) = StateReader.StandingTile(p);
        if (p.velocity.Y == 0f && !StepSafety.IsSafe(new Observe.GameTileGrid(p), new TilePoint(sx, sy), dir)) return intent;
        return intent with { Left = dir < 0, Right = dir > 0 };
    }

    /// <summary>In the air after a hit (or during a defence's dodge jump): steer against a knockback that would end in
    /// a fatal fall (<see cref="RimGuard.Recover"/>). Sticks until the player lands.</summary>
    private static int? AirRecovery(Player p, IGameTask<GameCtx>? task)
    {
        if (p.velocity.Y == 0f || NoFallDamage(p) || p.mount.Active || p.grappling[0] >= 0 || p.wet)
        {
            _recovering = false;
            return null;
        }
        if (!_recovering && CombatKit.TicksSinceHurt > 45 && !Arbiter.Defending) return null;
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        float fallStartRow = p.fallStart + p.height / 16f - 1f;
        int? dir = RimGuard.Recover(new Observe.GameTileGrid(p), k, ProfileBuilderPhysics(p), SafeFall(p), fallStartRow);
        if (dir != null && !_recovering)
        {
            _recovering = true;
            RimRecoveries++;
            Report(new { Kind = "rim_recover", Dir = dir, Paused = task?.Name },
                "reflex: steering against knockback over a fatal drop");
        }
        return _recovering ? dir : null;
    }

    private static PlayerPhysics ProfileBuilderPhysics(Player p) => Nav.ProfileBuilder.Physics(p);

    /// <summary>Movement while defending: none, unless the contact forecast (<see cref="Evasion"/>, plan = stand still)
    /// says a hostile will touch the player soon; then the best dodge maneuver (never toward a fatal drop closer than
    /// <see cref="RimGuard.SafeTiles"/>).</summary>
    private static ControlIntent Dodge(Player p, NPC? target, List<NPC>? nearby, RimView rim, List<EnemyMotion>? incoming = null)
    {
        ControlIntent intent = default;
        var main = target ?? Nearest(p, nearby);
        if ((main == null && incoming == null) || p.mount.Active || p.grappling[0] >= 0)
        {
            _evasion.Reset();
            _lastJump = false;
            return intent;
        }
        var grid = new Observe.GameTileGrid(p);
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        var (sx, sy) = StateReader.StandingTile(p);
        var stand = new TilePoint(sx, sy);
        var others = new List<EnemyMotion>();
        if (nearby != null)
            foreach (var n in nearby)
                if (n.whoAmI != main?.whoAmI && others.Count < MaxDodgeOthers) others.Add(CombatKit.Motion(n));
        // The soonest incoming shot stands in for the main threat when no hostile is near (a sickle from afar).
        var mainMotion = main != null ? CombatKit.Motion(main) : incoming![0];
        if (incoming != null) others.AddRange(main != null ? incoming : incoming.Skip(1));
        var dodge = _evasion.Tick(new EvasionInputs(k, mainMotion, _weapon?.Style ?? WeaponStyle.Ranged, 0, false,
            ContactPredictor.FloorBelow(grid, k),
            StepSafety.IsSafe(grid, stand, -1) && RimGuard.DodgeAllowed(-1, rim.Left, rim.Right),
            StepSafety.IsSafe(grid, stand, 1) && RimGuard.DodgeAllowed(1, rim.Left, rim.Right),
            Others: others, LeftOk: RimGuard.DodgeAllowed(-1, rim.Left, rim.Right), RightOk: RimGuard.DodgeAllowed(1, rim.Left, rim.Right)));
        if (dodge.Started) Dodges++;
        if (!dodge.Evading)
        {
            _lastJump = false;
            return intent;
        }
        if (dodge.Dir != 0) intent = CombatKit.Step(intent, p, grid, dodge.Dir, wantUp: dodge.Jump, ref _lastJump);
        else intent.Jump = JumpPulse.Next(dodge.Jump, k.OnGround, p.velocity.Y, ref _lastJump);
        return intent;
    }

    private static NPC? Nearest(Player p, List<NPC>? list)
    {
        NPC? best = null;
        float bd = float.MaxValue;
        if (list == null) return null;
        foreach (var n in list)
        {
            float d = CombatKit.Offset(p, n).Length();
            if (d < bd) { bd = d; best = n; }
        }
        return best;
    }

    /// <summary>Vanilla's drown check: the head is in water/honey (the player's own body; fair).</summary>
    public static bool HeadInLiquid(Player p) => Collision.DrownCollision(p.position, p.width, p.height, p.gravDir);

    /// <summary>Gills (potion, Neptune's Shell / merfolk form) stop vanilla's breath loss.</summary>
    public static bool CanBreatheInLiquid(Player p) => p.gills || p.merman;

    // Trapped (no swim/wade way to air): checked every TrappedCheckTicks while the head is under and breath is below
    // the trapped threshold, so surfacing can start early enough to build/dig out.
    private const int TrappedCheckTicks = 15;
    private static int _trappedCheckIn;
    private static bool _trapped;

    private static bool Trapped(Player p)
    {
        if (Arbiter.Surfacing || CanBreatheInLiquid(p) || p.breathMax <= 0 || p.breath >= ReflexArbiter.TrappedSurfaceBelow * p.breathMax)
        {
            _trappedCheckIn = 0;
            return _trapped = false;
        }
        if (--_trappedCheckIn > 0) return _trapped;
        _trappedCheckIn = TrappedCheckTicks;
        var grid = new Observe.GameTileGrid(p);
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        return _trapped = !SurfaceDirection.Choose(grid, NavMath.StandingTile(k, grid), canSwim: Nav.ProfileBuilder.CanSwim(p)).Found;
    }

    // The walk out (AirEscape): a move_to to the nearest air stand, building and digging, while swimming can't do it.
    private static MoveToTask? _escape;
    private static MineTask? _escapeDig;
    private static int _escapeRetry, _escapeTicks;

    /// <summary>Walk-outs of water started / that reached air since the game started.</summary>
    public static int Escapes { get; private set; }
    public static int EscapesSucceeded { get; private set; }

    /// <summary>Swim/jump to the nearest known air (fair-vision grid); the task is paused. When there is no such way
    /// (or it isn't working: <see cref="AirEscape.Wanted"/>), walk out instead: build up / dig up to the nearest air.</summary>
    private static bool Surface(Player p, IGameTask<GameCtx>? task, bool started)
    {
        var grid = new Observe.GameTileGrid(p);
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        bool canSwim = Nav.ProfileBuilder.CanSwim(p);
        if (started || Surfacer.CanSwim != canSwim)
        {
            Surfacer = new Surfacer(canSwim);
            ControlState.Pending = default;
        }
        var intent = Surfacer.Tick(grid, k);
        if (_escapeRetry > 0) _escapeRetry--;
        if (_escapeDig != null)
        {
            // Digging up out of a water tunnel's ceiling (the walk found no route): then walk out again at once.
            var ds = ++_escapeTicks > AirEscape.MaxTicks ? GameTaskStatus.Failed : _escapeDig.Tick(GameCtx.ForLocalPlayer());
            if (ds == GameTaskStatus.Running) return true;
            if (_escapeTicks > AirEscape.MaxTicks) _escapeDig.OnCancel(GameCtx.ForLocalPlayer());
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "surface_dig_end", Ok = ds == GameTaskStatus.Succeeded, Reason = _escapeDig.Reason });
            _escapeDig = null;
            _escapeRetry = ds == GameTaskStatus.Succeeded ? 0 : AirEscape.RetryTicks;
        }
        if (_escape == null && _escapeRetry <= 0 && AirEscape.Wanted(Surfacer.Choice?.Found == true, p.breath, p.breathMax))
            StartEscape(p, grid, NavMath.StandingTile(k, grid), task);
        if (_escape != null)
        {
            bool timedOut = ++_escapeTicks > AirEscape.MaxTicks;
            var st = timedOut ? GameTaskStatus.Failed : _escape.Tick(GameCtx.ForLocalPlayer());
            if (timedOut) _escape.OnCancel(GameCtx.ForLocalPlayer());
            if (st == GameTaskStatus.Running)
            {
                if (started) ReportSurface(p, task);
                return true; // the walk wrote the controls
            }
            bool ok = st == GameTaskStatus.Succeeded;
            if (ok) EscapesSucceeded++;
            else _escapeRetry = AirEscape.RetryTicks;
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "surface_escape_end", Ok = ok, Reason = _escape.Reason, Breath = p.breath, BreathMax = p.breathMax });
            string? why = _escape.Reason;
            _escape = null;
            // No route out (under a ceiling: the planner doesn't dig upward out of water): dig straight up through it.
            if (!ok && AirEscape.DigUp(grid, NavMath.StandingTile(k, grid), HeldItemLease.PickPower(p)) is { Count: > 0 } up)
            {
                _escapeDig = new MineTask(up, name: "surface");
                _escapeTicks = 0;
                Report(new { Kind = "surface_dig", Tiles = up.Count, Breath = p.breath, BreathMax = p.breathMax },
                    $"reflex: digging up through {up.Count} tiles above the head to get out of the water");
                return true;
            }
            if (!ok) RecentEvents.Add($"reflex: couldn't build/dig out of the water ({why}); swimming up instead");
        }
        if (started) ReportSurface(p, task);
        ControlState.Pending = intent;
        return true;
    }

    private static void ReportSurface(Player p, IGameTask<GameCtx>? task)
    {
        var c = Surfacer.Choice;
        Report(new
        {
            Kind = "surface", Breath = p.breath, BreathMax = p.breathMax, Paused = task?.Name,
            Air = c?.Air is { } a ? new { a.X, a.Y } : null, Escape = _escape != null,
        }, $"reflex: surfacing for air (breath {p.breath}/{p.breathMax})" + (task != null ? $" (paused {task.Name})" : "")
           + (_escape != null ? " - no way to swim up: building/digging out" : c?.Found == false ? " - no known air nearby, jumping up" : ""));
    }

    private static void StartEscape(Player p, Observe.GameTileGrid grid, TilePoint body, IGameTask<GameCtx>? task)
    {
        var stands = AirEscape.Stands(grid, body);
        if (AirEscape.Nearest(stands, body) is not { } goal)
        {
            _escapeRetry = AirEscape.RetryTicks;
            return;
        }
        Escapes++;
        _escapeTicks = 0;
        _escape = new MoveToTask(goal, allowDig: true, allowBuild: true, tolerance: 0, name: "surface")
        {
            GoalSet = stands, EscapeBreath = true, PlatformReserve = 0,
        };
        Report(new { Kind = "surface_escape", Goal = new { goal.X, goal.Y }, Breath = p.breath, BreathMax = p.breathMax, Paused = task?.Name },
            $"reflex: no way to swim up from ({body.X},{body.Y}): building/digging out toward ({goal.X},{goal.Y})");
    }

    private static void CancelEscape()
    {
        if (Main.LocalPlayer is { active: true })
        {
            _escape?.OnCancel(GameCtx.ForLocalPlayer());
            _escapeDig?.OnCancel(GameCtx.ForLocalPlayer());
        }
        _escape = null;
        _escapeDig = null;
        _escapeRetry = 0;
    }

    private static void EndSurfacing(Player p)
    {
        CancelEscape();
        Surfacer.Reset();
        ControlState.Pending = default;
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "surface_end", Breath = p.breath, BreathMax = p.breathMax,
            Resumed = TaskHost.Runner.Current?.Name });
    }

    /// <summary>Forget all reflex state (driver change, world unload) and put the held item back.</summary>
    public static void Reset(Player? p)
    {
        Arbiter.Reset();
        CancelEscape();
        _trapped = false;
        _trappedCheckIn = 0;
        Surfacer.Reset();
        _healOwner = null;
        if (p != null)
        {
            _loadout.Restore(p);
            _lease.Restore(p);
        }
        _lease = new HeldItemLease();
        _loadout = NewLoadout(_defendWeapon, _defendAmmo);
        _weapon = null;
        _targetId = -1;
        _lastUse = _lastJump = false;
        _backingOff = _recovering = false;
        _evasion.Reset();
        Stall.Reset();
        _pauseReflex = _pauseWho = null;
        _pauseTask = null;
        _pauseSince = 0;
    }

    private static void EndDefense(Player p)
    {
        _loadout.Restore(p);
        _lease.Restore(p);
        _targetId = -1;
        _lastUse = _lastJump = false;
        _evasion.Reset();
        ControlState.Pending = default;
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "auto_defend_end", Resumed = TaskHost.Runner.Current?.Name });
    }

    private static void QuickHeal(Player p)
    {
        int before = p.statLife;
        string? potion = p.QuickHeal_GetItemToUse()?.Name;
        if (potion == null) return;
        int delayBefore = p.potionDelay;
        p.QuickHeal();
        if (p.potionDelay > delayBefore || p.statLife > before) PotionsUsed++;
        Report(new { Kind = "quick_heal", Item = potion, LifeBefore = before, Life = p.statLife, LifeMax = p.statLifeMax2 },
            $"reflex: quick-heal with {potion} ({before} -> {p.statLife} life)");
    }

    private static void Report(object payload, string recent)
    {
        BridgeSystem.Emit(EventNames.Reflex, payload);
        RecentEvents.Add(recent);
    }
}
