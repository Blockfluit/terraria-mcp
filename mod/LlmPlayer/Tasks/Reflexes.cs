using LlmPlayer.Bridge;
using LlmPlayer.Config;
using LlmPlayer.Control;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Microsoft.Xna.Framework;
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
/// ticks again, so a task lease that swapped a main-inventory tool into the hotbar finds it where it left it.
/// Only hostiles that can get at the player count (<see cref="CombatKit.CanReach"/>: no wall, closed door it can't open,
/// gap or floor in between; shooters with a clear shot; tile passers always): user report "auto defense triggers even
/// though the enemy can't physically reach me since there is a wall in between".</item>
/// <item>Passing fire (<see cref="PassingTarget"/>, move_to <c>passing_fire</c>, default on): a walk the defence doesn't
/// pause (defend false, a stalled defence released) still shoots / swings at auto-defend's target on plain walking steps,
/// without stopping.</item>
/// <item>Rim safety (<see cref="RimGuard"/>): within <see cref="RimGuard.SafeTiles"/> of a fatal drop with a hostile
/// within <see cref="RimGuard.AlertTiles"/> (a flyer within <see cref="RimGuard.FlyerAlertTiles"/>), auto-defend
/// takes over even without a target in reach and walks away from the edge first (<c>rim_back_off</c>); dodges never go
/// toward an edge closer than <see cref="RimGuard.DodgeRoomTiles"/>. In the air after a hit (or a defence's hop), when
/// the trajectory would end in a fatal fall (after a hit also: on the rim), it steers against the knockback
/// (<c>rim_recover</c>), over every task. Pinned between the drop and walking attackers (the back-off can't pass them),
/// it gets to their land side: through them while immune, or a jump over them (<see cref="RimEscape"/>,
/// <c>rim_escape</c>); right at the edge the back-off's cooldown doesn't hold it.</item>
/// <item>Under fire (<see cref="UnderFire"/>): repeated projectile hits with nothing hit back (a Spiked Jungle Slime
/// shooting from the dark): a torch toward the shooter (so fair vision sees it and the defence shoots), then backing
/// off out of its reach; a sticky recent event tells the LLM. Ranged shots are aimed above far targets by the drop
/// the player's own arrows were seen to have (<see cref="Ballistics"/>).</item>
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
    private static Item? _defendWeapon, _defendAmmo, _defendFallback;

    /// <summary>The weapon / ammo auto-defend uses (set_reflexes), null = auto (best weapon, vanilla ammo order).</summary>
    public static Item? DefendWeapon => _defendWeapon;
    public static Item? DefendAmmo => _defendAmmo;

    /// <summary>What auto-defend fights with when its weapon is unusable, e.g. its chosen ammo ran out (set_reflexes
    /// fallback_weapon), null = the best melee weapon.</summary>
    public static Item? DefendFallback => _defendFallback;

    /// <summary>Choose auto-defend's weapon and ammo (null = auto). If the weapon becomes unusable it falls back to the
    /// best other one (and back once it works again), with a weapon_switch event.</summary>
    public static void SetDefendLoadout(Player p, Item? weapon, Item? ammo, Item? fallback)
    {
        _defendFallback = fallback;
        _loadout.Restore(p);
        _defendWeapon = weapon;
        _defendAmmo = ammo;
        _loadout = NewLoadout(weapon, ammo);
        _weapon = null;
    }

    private static WeaponLoadout NewLoadout(Item? weapon, Item? ammo) =>
        new(weapon, ammo, fallback: true, AttackStrategy.Hold, who: "auto-defend", defend: true, fallbackWeapon: _defendFallback);

    /// <summary>get_state's autoDefend: {off, note} while auto-defend is switched off (seen in the real game: a plan
    /// left it off and nobody noticed for ten minutes of contact hits), {ammo, left, low|out, using} while its chosen
    /// ammo is low or gone; null otherwise.</summary>
    public static object? StatusView()
    {
        if (!LlmConfig.Current.AutoDefend)
            return new { Off = true, Note = "auto-defend is OFF: nothing fights back or dodges while you walk or work (set_reflexes {auto_defend: true} turns it on)" };
        if (_loadout.Watch is not { } w || !(w.Low || w.Out)) return null;
        return new
        {
            Ammo = _loadout.AmmoName,
            AmmoLeft = w.Left,
            AmmoLow = w.Low ? true : (bool?)null,
            AmmoOut = w.Out ? true : (bool?)null,
            Using = _loadout.Current?.Item.Name,
            Note = w.Out ? $"{_loadout.AmmoName} ran out: auto-defend fights with {_loadout.Current?.Item.Name ?? "nothing (no usable weapon)"} until you restock; it never fires other ammo by itself"
                : $"below {w.LowBelow}: restock, or set_reflexes ammo / fallback_weapon",
        };
    }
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
            using var scan = Observe.Perf.Measure("reflex.defend_scan");
            _weapon = _loadout.Tick(p, 0, applyAmmo: false);
            if (_weapon != null)
            {
                view = CombatKit.DefendScan(p, _weapon);
                threat = view.Target;
            }
            _scanTick = Main.GameUpdateCount;
            _scanView = view;
        }

        // Hostile projectiles about to pass through the player (a Demon's sickles, a Fire Imp's burning spheres, fired
        // from beyond the weapon's reach and through blocks): the defence takes over to dodge them too.
        List<EnemyMotion>? incoming = null;
        if (cfg.AutoDefend && phase != TaskPhase.Busy && _weapon != null)
        {
            using var shots = Observe.Perf.Measure("reflex.hostile_shots");
            incoming = ProjectileThreats.Select(CombatKit.HostileShots(p, _shotSeen, Observe.Visibility.Screen), p.Center.X / 16f, p.Center.Y / 16f);
            if (incoming.Count == 0) incoming = null;
        }

        // Rim safety (RimGuard): near a fatal drop with a hostile about, back off from the edge before fighting.
        RimView rim;
        using (Observe.Perf.Measure("reflex.rim_scan")) rim = RimScan(p, view.Nearby, view.NearestFlyer, incoming != null);
        bool rimAlert = rim.Alert && cfg.AutoDefend && phase != TaskPhase.Busy;

        // A defence that can't do anything (no line of sight, out of reach, nothing closing in: Eaters of Souls over a
        // shelter roof) releases the paused task after a few seconds (DefendStall) and re-engages once one closes in.
        bool engaged = threat != null || view.Danger || rimAlert || incoming != null;
        var (nearest, nearestName) = NearestHostile(p, view);
        var stall = Stall.Tick(new StallInputs(engaged && cfg.AutoDefend, phase == TaskPhase.Defendable, nearest,
            HitLanded: CombatKit.TicksSinceHitNpc <= 1, Hurt: CombatKit.TicksSinceContactHurt <= 1, Target: threat != null,
            HurtRecently: CombatKit.TicksSinceContactHurt <= ThreatRules.ReachContactTicks));
        if (stall.Released) StallReleased(task, view, nearestName);
        if (stall.Reengaged)
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "auto_defend_reengaged", Name = nearestName, Distance = MathF.Round(nearest, 1), Paused = task?.Name });
        if (stall.Suppress) engaged = false;

        float healAt = HealThreshold;
        bool low = p.statLife > 0 && p.statLife < healAt * p.statLifeMax2;
        bool headWet = HeadInLiquid(p);
        bool trapped;
        using (Observe.Perf.Measure("reflex.trapped")) trapped = headWet && Trapped(p);
        // A task that starts (or no task) with the head under: get to air first (StartWet).
        bool newTask = task != null && !ReferenceEquals(task, _lastTask);
        _lastTask = task;
        bool startWet = headWet && (newTask || task == null);
        var d = Arbiter.Tick(new ReflexInputs(phase, cfg.AutoDefend, engaged, p.statLife, p.statLifeMax2,
            healAt, p.HasBuff(BuffID.PotionSickness) || p.potionDelay > 0,
            low && p.QuickHeal_GetItemToUse() != null, UsingItem: p.itemAnimation > 0 || p.itemTime > 0,
            HeadInLiquid: headWet, Breath: p.breath, BreathMax: p.breathMax, WaterBreathing: CanBreatheInLiquid(p),
            Trapped: trapped, Escaping: _escape != null || _escapeDig != null, StartWet: startWet,
            Standing: p.velocity.Y == 0f));

        if (d.QuickHeal) QuickHeal(p);
        if (d.DefendEnded) EndDefense(p);
        if (d.SurfaceEnded) EndSurfacing(p);
        // Buried (sand/silt/slush in the body: Suffocation, 20 life/s): dig out and step clear, over every task.
        bool buried;
        using (Observe.Perf.Measure("reflex.unbury")) buried = UnburyTick(p, task, d.Surface);
        NotePause(task, d.Surface ? "surfacing for air" : buried ? "digging out (buried)" : Fire.Lighting || Fire.Retreating ? "under fire" : d.Defend ? "auto-defend" : null,
            Fire.Lighting || Fire.Retreating ? CombatKit.LastShotHit.Name : threat?.GivenOrTypeName ?? nearestName);
        if (d.Surface)
        {
            StopFire();
            using (Observe.Perf.Measure("reflex.surface")) Surface(p, task, d.SurfaceStarted);
            SurfaceFire(p, phase, threat);
            return true;
        }
        if (buried)
        {
            StopFire();
            return true;
        }
        // The two fall rescues are one decision (FallRescueChoice): the rope catch or the hook, never taking turns.
        var rescueWay = FallRescueWay.None;
        using (Observe.Perf.Measure("reflex.fall_rescue")) rescueWay = FallRescueDecide(p);
        // Falling to death past a rope (a missed grab, a rope that ended, knocked off): steer onto it and hold Up.
        using (Observe.Perf.Measure("reflex.rope_catch"))
            if (RopeCatchTick(p, task, rescueWay != FallRescueWay.Hook)) return true;
        // Falling to death / into lava, or in lava, with a grappling hook equipped: hook the nearest bridge tile in reach.
        using (Observe.Perf.Measure("reflex.grapple"))
            if (GrappleTick(p, task, rescueWay != FallRescueWay.Rope)) return true;
        // In a lava sea with lava immunity (knocked off the hellbridge): walk out (pillar up) onto dry ground.
        using (Observe.Perf.Measure("reflex.lava_escape"))
            if (phase != TaskPhase.Busy && LavaEscapeTick(p, task)) return true;
        if (cfg.AutoDefend && phase != TaskPhase.Busy) CombatKit.ObserveOwnShots(p, DefendShots);
        // Under fire from a shooter it can't hit (UnderFire): light toward it, then back off out of its reach.
        // Not near a fatal drop: there the rim back-off and the defence come first. Seen in engine benchmark 46 (hellbridge
        // build): blind fire at Demons behind took the controls right at the bridge's tip, the back-off never ran, and the
        // next sickles knocked the player off into the lava (both knock-offs of a round followed an under_fire "shoot").
        bool nearRim = RimGuard.NearRim(rim.Left, rim.Right);
        using (Observe.Perf.Measure("reflex.under_fire"))
            if (FireTick(p, task, threat, view, cfg.AutoDefend && phase != TaskPhase.Busy && !nearRim)) return true;
        int? recover;
        using (Observe.Perf.Measure("reflex.air_recovery")) recover = AirRecovery(p, task);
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
        ControlIntent intent;
        using (Observe.Perf.Measure("reflex.dodge")) intent = Dodge(p, threat, view.Nearby, rim, incoming);
        // Off the rim first: walking away from the edge beats any dodge there (a dodge hop on the rim is what the next
        // hit's knockback throws over it).
        // Once per episode (RimBackOffGate): a hit, the attacker on that side or a long walk hands the movement back to
        // the fight, and no new back-off follows for a while (seen in instance 0: back-off and defence alternated at a
        // lake edge, "rim_back_off edgeLeft 3" over and over, until the player died).
        var gateMain = threat ?? Nearest(p, view.Nearby);
        var gate = recover != null ? default : RimGate.Tick(new RimGateInputs(rim.BackOff,
            gateMain == null ? 0 : Math.Sign(gateMain.Center.X - p.Center.X),
            gateMain != null && CombatKit.Offset(p, gateMain).Length() <= RimBackOffGate.BlockTiles,
            Hurt: CombatKit.TicksSinceHurt <= 1, Critical: Math.Min(rim.Left, rim.Right) < RimBackOffGate.CriticalTiles));
        if (gate.Started)
        {
            RimBackOffs++;
            Report(new { Kind = "rim_back_off", Dir = rim.BackOff, EdgeLeft = Cap(rim.Left), EdgeRight = Cap(rim.Right), Paused = task?.Name },
                $"reflex: backing off a fatal drop ({(rim.BackOff < 0 ? "left" : "right")}) before fighting");
        }
        if (gate.Aborted) BridgeSystem.Emit(EventNames.Reflex, new { Kind = "rim_back_off_end", Reason = "fighting here", EdgeLeft = Cap(rim.Left), EdgeRight = Cap(rim.Right) });
        if (gate.Dir != 0) intent = BackOff(intent with { Left = false, Right = false, Jump = false }, p, gate.Dir);
        // Pinned between the drop and the attackers (the back-off can't get past them): through them while immune, or a
        // jump over them, to the land side, where a hit's knockback goes inland (RimEscape).
        if (recover == null) intent = RimEscapeTick(intent, p, task, view.Nearby, rim, incoming);
        if (recover is { } r) intent = intent with { Left = r < 0, Right = r > 0, Jump = false };
        if (threat != null && _weapon is { } w)
        {
            using var aim = Observe.Perf.Measure("reflex.aim");
            bool ammoOk = _loadout.ApplyAmmo(p); // false: only other ammo than the chosen one is left: never fire that
            bool held = _lease.Hold(p, w.Slot);
            // A Voodoo Demon over lava keeps its doll out of the lava (it would summon the Wall of Flesh): aim, don't fire.
            bool voodoo = CombatKit.VoodooHold(p, threat, new Observe.GameTileGrid(p));
            intent = CombatKit.Aim(intent, p, w, threat, fire: held && !voodoo && ammoOk, ref _lastUse, ballistics: DefendShots);
        }
        ControlState.Pending = intent;
        return true;
    }

    private static readonly DefendStall Stall = new();

    // ---- passing fire (move_to passing_fire) -------------------------------------------------------------------

    private static uint _scanTick = uint.MaxValue;
    private static CombatKit.DefendView _scanView;
    private static bool _passingAmmo;

    /// <summary>
    /// Passing fire: what a walk that auto-defend doesn't pause right now (move_to defend:false, a defence released by
    /// DefendStall, a target the defence hasn't engaged yet) may shoot at in passing, without stopping: auto-defend's
    /// weapon and target (<see cref="CombatKit.DefendScan"/>: in reach / range with line of sight, fair vision), only
    /// with auto-defend on. Seen in game: "move_to: attack uptime 0% (hittable 976 ticks, weapon used 0)" walking
    /// through goblins with defend false. The scan auto-defend made this tick is reused. A hostile that can't reach the
    /// player (<see cref="CombatKit.CanReach"/>: behind a wall, across a gap) never pauses the walk, but passing fire
    /// still shoots it when the hit gets through (<see cref="CombatKit.DefendView.Passing"/>).
    /// </summary>
    public static (NPC Npc, Weapon W)? PassingTarget(Player p)
    {
        if (!LlmConfig.Current.AutoDefend) return null;
        if (_scanTick != Main.GameUpdateCount)
        {
            _weapon = _loadout.Tick(p, 0, applyAmmo: false);
            _scanView = _weapon != null ? CombatKit.DefendScan(p, _weapon) : default;
            _scanTick = Main.GameUpdateCount;
        }
        if (_weapon is not { } w || _scanView.Passing is not { } t) return null;
        _loadout.ApplyAmmo(p);
        _passingAmmo = true;
        return (t, w);
    }

    /// <summary>The walk that fired in passing ended: auto-defend's ammo order goes back (unless the defence holds it).</summary>
    public static void EndPassingFire(Player p)
    {
        if (!_passingAmmo) return;
        _passingAmmo = false;
        if (!Arbiter.Defending) _loadout.Restore(p);
    }

    /// <summary>How the defence's own shots fall (wooden arrows drop): the aim is raised by as much, as attack does.
    /// Seen in a test: a Spiked Jungle Slime on the floor 15 tiles away took 1 hit of ~20 wooden arrows.</summary>
    private static readonly Ballistics DefendShots = new();

    // ---- slow attrition (SiegeWatch) ----------------------------------------------------------------------------

    /// <summary>Hits taken over minutes at one spot with nothing hit back (<see cref="SiegeWatch"/>).</summary>
    public static readonly SiegeWatch Siege = new();

    /// <summary>A hit taken (contact or projectile): feeds <see cref="Siege"/>; its alert is a sticky recent event and a
    /// reflex {kind: "siege"} event naming the sources, with a hint for the Underworld's roof.</summary>
    public static void NoteSiegeHit(Player p, string source)
    {
        float x = p.position.X / 16f, y = (p.position.Y + p.height) / 16f;
        if (Siege.Hit(Main.GameUpdateCount, x, y, source) is not { } hits) return;
        var task = TaskHost.Runner.CurrentTask;
        string what = SiegeWatch.Summary(hits);
        int tx = (int)x, ty = (int)y - 1;
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "siege", Hits = hits.Count, Sources = what, X = tx, Y = ty, Paused = task?.Name });
        string hint = p.ZoneUnderworldHeight
            ? "in the Underworld: at a shaft's end on the cavern roof go down now (explore down hangs a rope through the roof and stops above lava) (shelter {mode: \"box\"} only to heal up: nothing can be shot from inside the rock); elsewhere move where auto-defend can see them (docs: underworld-arrival playbook)"
            : "light the area, fight from where you can see them, or leave this spot";
        RecentEvents.Add($"attrition: {hits.Count} hits in a few minutes at ({tx},{ty}) with nothing hit back ({what})"
            + (task != null ? $" during {task.Name}" : "") + $"; they come through blocks or from out of sight - {hint}", sticky: true);
    }

    // ---- under fire -------------------------------------------------------------------------------------------------

    private static readonly UnderFire Fire = new();
    private static PlaceTask? _firePlace;
    private static bool _fireLightDone, _retreatBlocked, _retreatJump, _blindHeld;
    private static int _retreatStill;
    private static uint _seenShotTick, _seenLandedTick;
    private const int RetreatStillTicks = 45;

    /// <summary>Under-fire episodes (taking projectile hits it couldn't answer) and their retreats since the game started.</summary>
    public static int FireAlerts { get; private set; }
    public static int FireRetreats { get; private set; }
    public static int FireTorches { get; private set; }
    public static int BlindShots { get; private set; }

    private static void StopFire()
    {
        if (_firePlace != null)
        {
            _firePlace.OnCancel(GameCtx.ForLocalPlayer());
            _firePlace = null;
        }
        if (Fire.Active) Fire.Reset();
        if (_blindHeld && !Arbiter.Defending)
        {
            _loadout.Restore(Main.LocalPlayer);
            _lease.Restore(Main.LocalPlayer);
        }
        _blindHeld = false;
        _fireLightDone = _retreatBlocked = _retreatJump = false;
        _retreatStill = 0;
    }

    /// <summary>
    /// Feeds <see cref="UnderFire"/> (projectile hits, hits landed, whether the defence has a target) and carries out its
    /// decision: place a torch toward the shooter (a <see cref="PlaceTask"/> in reach), or walk away from it
    /// (<see cref="CombatKit.Step"/>: safe columns only; blocked when unsafe or not moving). True = it owns the controls.
    /// </summary>
    private static bool FireTick(Player p, IGameTask<GameCtx>? task, NPC? threat, CombatKit.DefendView view, bool allowed)
    {
        if (!allowed)
        {
            StopFire();
            return false;
        }
        var shot = CombatKit.LastShotHit;
        bool rangedHit = shot.Tick != 0 && shot.Tick != _seenShotTick && shot.Tick <= Main.GameUpdateCount;
        if (rangedHit) _seenShotTick = shot.Tick;
        bool landed = CombatKit.LastHitNpcTick != 0 && CombatKit.LastHitNpcTick != _seenLandedTick;
        if (landed) _seenLandedTick = CombatKit.LastHitNpcTick;
        if (!rangedHit && !Fire.Active) return false; // the common case: nothing to do

        var (sx, sy) = StateReader.StandingTile(p);
        var here = new TilePoint(sx, sy);
        int side = rangedHit && shot.FromDir != 0 ? shot.FromDir : Fire.ShooterSide;
        int slot = -1;
        TilePoint spot = default;
        bool canLight = rangedHit && _firePlace == null && side != 0 && TorchTowards(p, here, side, out slot, out spot);
        bool canShoot = _weapon is { Style: WeaponStyle.Ranged };
        var d = Fire.Tick(new FireInputs(rangedHit, rangedHit ? shot.FromDir : 0, landed, threat != null, canLight, sx,
            LightDone: _fireLightDone, RetreatBlocked: _retreatBlocked, CanShoot: canShoot));
        _fireLightDone = _retreatBlocked = false;

        if (d.Alert) FireAlert(p, task, view, shot, d);
        if (d.RetreatStarted)
        {
            FireRetreats++;
            _retreatStill = 0;
            _retreatJump = false;
            if (!d.Alert)
                Report(new { Kind = "under_fire_retreat", Source = shot.Name, From = SideName(Fire.ShooterSide), Dir = d.Dir, Retreats = Fire.Retreats, Paused = task?.Name },
                    $"reflex: still taking fire from {shot.Name} ({SideName(Fire.ShooterSide)}) - backing off {SideName(d.Dir)}");
        }
        if (d.RetreatEnded) BridgeSystem.Emit(EventNames.Reflex, new { Kind = "under_fire_retreat_end", Retreats = Fire.Retreats });

        if (d.Action is not (FireAction.Shoot or FireAction.Retreat) && _blindHeld)
        {
            // Blind fire over: let the shot finish, then give the task back its item (the defence restores its own).
            if (Arbiter.Defending) _blindHeld = false;
            else if (p.itemAnimation > 0 && d.Action == FireAction.None)
            {
                ControlState.Pending = default;
                return true;
            }
            else
            {
                _loadout.Restore(p);
                _lease.Restore(p);
                _lastUse = false;
                _blindHeld = false;
            }
        }
        switch (d.Action)
        {
            case FireAction.Shoot:
            {
                if (_weapon is not { } w) return false;
                if (!_blindHeld)
                {
                    BlindShots++;
                    _sweepIdx = _sweepTicks = _sweepHold = 0;
                }
                _blindHeld = true;
                if (!_loadout.ApplyAmmo(p)) return false;
                bool held = _lease.Hold(p, w.Slot);
                // Sweep the aim up and down (a tile at a time) until something lands; keep the height that hits.
                if (landed) _sweepHold = SweepHoldTicks;
                if (_sweepHold > 0) _sweepHold--;
                else if (++_sweepTicks >= SweepStepTicks) { _sweepTicks = 0; _sweepIdx = (_sweepIdx + 1) % Sweep.Length; }
                var aim = BlindAim(p, shot) + new Vector2(0f, Sweep[_sweepIdx] * 16f);
                ControlState.Pending = CombatKit.AimAt(default, p, w, aim, fire: held, ref _lastUse, DefendShots);
                return true;
            }
            case FireAction.Light:
                if (_firePlace == null && slot >= 0)
                {
                    _firePlace = new PlaceTask(p, slot, spot);
                    FireTorches++;
                }
                if (_firePlace == null)
                {
                    _fireLightDone = true;
                    return false;
                }
                if (_firePlace.Tick(GameCtx.ForLocalPlayer()) != GameTaskStatus.Running)
                {
                    _firePlace = null;
                    _fireLightDone = true;
                }
                return true;
            case FireAction.Retreat:
            {
                // Never back off toward a fatal drop (the hellbridge's tip: sickles from behind sent the retreat toward
                // it): RimGuard's back-off and the defence handle the rim; the retreat counts as blocked.
                var (rl, rr) = RimGuard.Edges(new Observe.GameTileGrid(p), here, SafeFall(p));
                if (!NoFallDamage(p) && !RimGuard.DodgeAllowed(d.Dir, rl, rr))
                {
                    _retreatBlocked = true;
                    return false;
                }
                var intent = CombatKit.Step(default, p, new Observe.GameTileGrid(p), d.Dir, wantUp: false, ref _retreatJump);
                if (!intent.Left && !intent.Right) _retreatBlocked = true;
                _retreatStill = Math.Abs(p.velocity.X) < 0.1f ? _retreatStill + 1 : 0;
                if (_retreatStill >= RetreatStillTicks) _retreatBlocked = true;
                // Backing off owns only the run keys: a hostile in reach on the way is still hit (it used to walk away
                // with the weapon idle while goblins stood in reach). The item goes back when the episode ends.
                if (threat != null && _weapon is { } rw)
                {
                    _blindHeld = true;
                    bool ammoOk = _loadout.ApplyAmmo(p);
                    bool held = _lease.Hold(p, rw.Slot);
                    bool voodoo = CombatKit.VoodooHold(p, threat, new Observe.GameTileGrid(p));
                    intent = CombatKit.Aim(intent, p, rw, threat, fire: held && !voodoo && ammoOk, ref _lastUse, ballistics: DefendShots);
                }
                ControlState.Pending = intent;
                return true;
            }
            default:
                if (_firePlace != null)
                {
                    _firePlace.OnCancel(GameCtx.ForLocalPlayer());
                    _firePlace = null;
                }
                return false;
        }
    }

    private const float BlindAimTiles = 16f;
    private static readonly int[] Sweep = { 0, -1, 1, -2, 2 };
    private const int SweepStepTicks = 45, SweepHoldTicks = 120;
    private static int _sweepIdx, _sweepTicks, _sweepHold;
    private const uint AlertRepeatTicks = 30 * 60;
    private static (string? Name, uint Tick) _lastAlert;

    /// <summary>Where to shoot back blind: <see cref="BlindAimTiles"/> back along the last projectile's path at impact
    /// (no steeper than 45°: a falling spike comes in steeper than the line to its shooter), on its side.</summary>
    private static Vector2 BlindAim(Player p, CombatKit.ShotHit shot)
    {
        int side = Fire.ShooterSide != 0 ? Fire.ShooterSide : shot.FromDir;
        float dx = MathF.Abs(shot.VX) > 0.1f ? -shot.VX : side;
        float dy = -shot.VY;
        if (MathF.Abs(dy) > MathF.Abs(dx)) dy = MathF.Sign(dy) * MathF.Abs(dx);
        var dir = new Vector2(dx, dy);
        dir = dir.LengthSquared() < 1e-4f ? new Vector2(side, 0f) : Vector2.Normalize(dir);
        return p.Center + dir * BlindAimTiles * 16f;
    }

    private static string SideName(int dir) => dir < 0 ? "left" : dir > 0 ? "right" : "unknown side";

    private static void FireAlert(Player p, IGameTask<GameCtx>? task, CombatKit.DefendView view, CombatKit.ShotHit shot, FireDecision d)
    {
        FireAlerts++;
        var (sx, sy) = StateReader.StandingTile(p);
        // The visible hostile on that side, if any (it may be the shooter, or the shooter is in the dark beyond it).
        NPC? seen = null;
        float best = float.MaxValue;
        var screen = Visibility.Screen;
        foreach (var n in Main.npc)
        {
            if (!n.active || !TargetRules.IsAttackable(CombatKit.Traits(n)) || !Visibility.IsEntityVisible(n, screen, p)) continue;
            var off = CombatKit.Offset(p, n);
            if (Fire.ShooterSide != 0 && Math.Sign(off.X) != Fire.ShooterSide) continue;
            float dist = off.Length();
            if (dist < best) { best = dist; seen = n; }
        }
        string from = SideName(Fire.ShooterSide);
        string who = seen != null
            ? $"{seen.GivenOrTypeName} at ({(int)(seen.position.X / 16f)},{(int)((seen.position.Y + seen.height) / 16f) - 1}) is in view but nothing hit it"
            : "the shooter is out of sight (dark?)";
        string action = d.Action switch
        {
            FireAction.Light => $"placing a torch toward it, then shooting back blind / backing off {SideName(-Fire.ShooterSide)} if the hits go on",
            FireAction.Retreat => $"backing off {SideName(d.Dir)} out of its reach",
            FireAction.Shoot => $"shooting back blind toward it, then backing off {SideName(-Fire.ShooterSide)} if nothing lands",
            _ => Fire.ShooterSide == 0 ? "can't tell where it comes from" : "auto-defend is shooting; backing off if the hits go on",
        };
        BridgeSystem.Emit(EventNames.Reflex, new
        {
            Kind = "under_fire", Source = shot.Name, From = from, X = sx, Y = sy, Seen = seen?.GivenOrTypeName,
            Action = d.Action.ToString().ToLowerInvariant(), Paused = task?.Name,
        });
        // One sticky line per source every 30 s: a fight that answers the fire (hits landed) ends the episode, and the
        // next two spikes start a new one.
        bool repeat = _lastAlert.Name == shot.Name && Main.GameUpdateCount - _lastAlert.Tick < AlertRepeatTicks;
        _lastAlert = (shot.Name, Main.GameUpdateCount);
        if (repeat) return;
        RecentEvents.Add($"under fire: repeated hits from {shot.Name} coming from the {from} at ({sx},{sy}) and nothing hit back - {who}; {action}. "
            + "Light the area, attack it with a path to line of sight, or leave this spot", sticky: true);
    }

    /// <summary>A torch spot in reach toward <paramref name="dir"/> (at least one column that way, no torch within 2
    /// tiles of it already), aimed 6 tiles out at head height: it lights the shooter's side.</summary>
    private static bool TorchTowards(Player p, TilePoint here, int dir, out int slot, out TilePoint spot)
    {
        spot = default;
        slot = ExploreTask.TorchSlot(p);
        if (slot < 0) return false;
        var reach = new ReachSpec(Player.tileRangeX, Player.tileRangeY, p.inventory[slot].tileBoost);
        var focus = new TilePoint(here.X + 6 * dir + (dir > 0 ? 1 : 0), here.Y - 1);
        if (TorchPlanner.BestSpot(new Observe.GameTileGrid(p), FireTorchCell, here, reach, focus) is not { } s) return false;
        if ((s.X - here.X) * dir < 1 || ExploreTask.NearestTorch(new TilePoint(s.X, s.Y + 1), 2) != null) return false;
        spot = s;
        return true;
    }

    private static TorchCell FireTorchCell(TilePoint t)
    {
        if (!WorldGen.InWorld(t.X, t.Y, 2)) return new TorchCell(false, false);
        var tile = Main.tile[t.X, t.Y];
        bool free = (!tile.HasTile || Main.tileCut[tile.TileType]) && tile.LiquidAmount == 0;
        return new TorchCell(free, tile.WallType != WallID.None);
    }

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
        if (who != null || reflex != "auto-defend") _pauseWho = reflex is "auto-defend" or "under fire" ? who : null;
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

    private static readonly RimBackOffGate RimGate = new();
    private static bool _recovering;

    /// <summary>Times auto-defend backed off a rim / steered against knockback over a fatal drop since the game started.</summary>
    public static int RimBackOffs { get; private set; }
    public static int RimRecoveries { get; private set; }

    private static int SafeFall(Player p) => FallBreak.SafeFallRows(p.extraFall);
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
        // Under water no fall is fatal (vanilla restarts the fall while wet): backing off a "rim" on a lake's floor only
        // kept the player from fighting (seen in play: rim_back_off spammed under a lake while a Nymph killed it).
        if (nearby == null || NoFallDamage(p) || p.mount.Active || HeadInLiquid(p)) return RimView.None;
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

    private static readonly RimEscape Escape = new();
    private static bool _escapeJump;

    /// <summary>Times the defence broke out from between a fatal drop and its attackers since the game started.</summary>
    public static int RimEscapes { get; private set; }

    /// <summary><see cref="RimEscape"/> with the game's inputs: when it decides to go, it owns the run and jump keys
    /// (the aim and the weapon stay with the defence).</summary>
    private static ControlIntent RimEscapeTick(ControlIntent intent, Player p, IGameTask<GameCtx>? task, List<NPC>? nearby, RimView rim,
        List<EnemyMotion>? incoming)
    {
        if (nearby == null || nearby.Count == 0 || p.mount.Active || p.grappling[0] >= 0 || p.pulley
            || (rim.Left == int.MaxValue && rim.Right == int.MaxValue && !Escape.Jumping))
        {
            Escape.Reset();
            _escapeJump = false;
            return intent;
        }
        var grid = new Observe.GameTileGrid(p);
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        var (sx, sy) = StateReader.StandingTile(p);
        int inland = rim.Left < rim.Right ? 1 : -1;
        var enemies = new List<EnemyMotion>(nearby.Count + (incoming?.Count ?? 0));
        foreach (var n in nearby) enemies.Add(CombatKit.Motion(n));
        if (incoming != null) enemies.AddRange(incoming);
        var d = Escape.Tick(new RimEscapeInputs(k, rim.Left, rim.Right, enemies, ContactPredictor.FloorBelow(grid, k),
            p.immune ? p.immuneTime : 0, StepSafety.IsSafe(grid, new TilePoint(sx, sy), inland), BodySpace.Scan(grid, k).CeilingOrOpen));
        if (d.Dir == 0)
        {
            _escapeJump = false;
            return intent;
        }
        if (d.Started)
        {
            RimEscapes++;
            Report(new { Kind = "rim_escape", How = d.Kind == RimEscapeKind.Over ? "over" : "through", d.Dir, EdgeLeft = Cap(rim.Left), EdgeRight = Cap(rim.Right), Paused = task?.Name },
                $"reflex: pinned at a fatal drop - getting {(d.Kind == RimEscapeKind.Over ? "over" : "past")} the attackers to the {(d.Dir < 0 ? "left" : "right")}");
        }
        return intent with
        {
            Left = d.Dir < 0, Right = d.Dir > 0,
            Jump = JumpPulse.Next(d.Jump, k.OnGround, p.velocity.Y, ref _escapeJump),
        };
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
        // A jump over the attackers (RimEscape) heads inland on a forecast of its own: only a hit's knockback overrides it.
        if (!_recovering && Escape.Jumping && CombatKit.TicksSinceHurt > KnockbackTicks) return null;
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        float fallStartRow = p.fallStart + p.height / 16f - 1f;
        int? dir = RimGuard.Recover(new Observe.GameTileGrid(p), k, ProfileBuilderPhysics(p), SafeFall(p), fallStartRow,
            keepOffRim: CombatKit.TicksSinceHurt <= KnockbackTicks);
        if (dir != null && !_recovering)
        {
            _recovering = true;
            RimRecoveries++;
            Report(new { Kind = "rim_recover", Dir = dir, Paused = task?.Name },
                "reflex: steering against knockback over a fatal drop");
        }
        return _recovering ? dir : null;
    }

    /// <summary>A hit's knockback flight is over by then (about 18 ticks on level ground, longer off a hop).</summary>
    private const int KnockbackTicks = 45;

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
        // Hanging on a rope (a rope descent paused for the fight): a dodge step or hop lets go of it over the drop.
        // Hold still and shoot; the descent goes on once the fight is over.
        if (RopeRide.Hanging(k, grid))
        {
            _evasion.Reset();
            _lastJump = false;
            return intent;
        }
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
            Others: others, LeftOk: RimGuard.DodgeAllowed(-1, rim.Left, rim.Right), RightOk: RimGuard.DodgeAllowed(1, rim.Left, rim.Right),
            Space: BodySpace.Scan(grid, k)));
        if (dodge.Started) Dodges++;
        Observe.PlayMetricsHost.NoteEvasion(dodge.Started, dodge.Evading);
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

    private static IGameTask<GameCtx>? _lastTask;

    /// <summary>The grid the surfacing reflex plans on: fair vision, with water/honey at any amount as liquid (vanilla
    /// drowns with any liquid in the head's row; the default grid shows a cell under half full as air).</summary>
    private static Observe.GameTileGrid BreathGrid(Player p) => new(p, breathView: true, fillLiquid: true);

    /// <summary>The escape walk's context: it plans on the <see cref="BreathGrid"/>.</summary>
    private static GameCtx BreathCtx(Player p) => new() { Player = p, Grid = BreathGrid(p) };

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
        var grid = BreathGrid(p);
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        // Trapped also when the only air is at the top of a water jump (nothing to stand on: the walk out builds there).
        var c = SurfaceDirection.Choose(grid, NavMath.StandingTile(k, grid), canSwim: Nav.ProfileBuilder.CanSwim(p), startIsAir: false);
        return _trapped = !c.Known || !c.Standing;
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
        var grid = BreathGrid(p);
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        bool canSwim = Nav.ProfileBuilder.CanSwim(p);
        if (started || Surfacer.CanSwim != canSwim)
        {
            Surfacer = new Surfacer(canSwim);
            ControlState.Pending = default;
        }
        var intent = Surfacer.Tick(grid, k, headWet: HeadInLiquid(p), breathTicks: Math.Max(0, p.breath) * Math.Max(1, p.breathCDMax));
        if (_escapeRetry > 0) _escapeRetry--;
        if (_escapeDig != null)
        {
            // Digging up out of a water tunnel's ceiling (the walk found no route): then walk out again at once.
            var ds = ++_escapeTicks > AirEscape.MaxTicks ? GameTaskStatus.Failed : _escapeDig.Tick(BreathCtx(p));
            if (ds == GameTaskStatus.Running) return true;
            if (_escapeTicks > AirEscape.MaxTicks) _escapeDig.OnCancel(GameCtx.ForLocalPlayer());
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "surface_dig_end", Ok = ds == GameTaskStatus.Succeeded, Reason = _escapeDig.Reason });
            _escapeDig = null;
            _escapeRetry = ds == GameTaskStatus.Succeeded ? 0 : AirEscape.RetryTicks;
        }
        // Not while still sinking (just dropped in, or surfacing started at once on a new task): a walk planned
        // mid-fall from a body in liquid failed "stuck at Swim" for its whole 20 s (engine 38-drown-deep-honey-pool-idle).
        bool settled = p.velocity.Y == 0f || p.breath < AirEscape.EscapeBelow * p.breathMax;
        if (_escape == null && _escapeRetry <= 0 && settled && AirEscape.Wanted(Surfacer.Choice?.Known == true, p.breath, p.breathMax,
                Surfacer.Choice?.Standing ?? true))
            StartEscape(p, grid, NavMath.StandingTile(k, grid), task);
        if (_escape != null)
        {
            bool timedOut = ++_escapeTicks > AirEscape.MaxTicks;
            var st = timedOut ? GameTaskStatus.Failed : _escape.Tick(BreathCtx(p));
            if (timedOut) _escape.OnCancel(GameCtx.ForLocalPlayer());
            if (st == GameTaskStatus.Running)
            {
                if (started) ReportSurface(p, task);
                return true; // the walk wrote the controls
            }
            bool ok = st == GameTaskStatus.Succeeded;
            if (ok) EscapesSucceeded++;
            // A walk that "arrived" with the head still under (the grid and the game disagree about it) or failed: swim
            // for a moment before planning another, never a new walk every tick.
            if (!ok || HeadInLiquid(p)) _escapeRetry = AirEscape.RetryTicks;
            // No route at all while the swim/jump steering knows air (the top of a water jump): jump for air rather than
            // re-plan the same impossible walk every second (each search holds the controls while it runs). Seen in the
            // engine (lake floor, nothing to build with): walks "unreachable" back to back, no jumps between, drowned
            // under open water.
            if (!ok && Surfacer.Choice?.Known == true) _escapeRetry = AirEscape.NoRouteRetryTicks;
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

    private static bool _surfaceArmed;

    /// <summary>
    /// Fight back while surfacing: the swim/jump steering owns the movement keys, but nothing stops the weapon at
    /// auto-defend's target (in reach / range with line of sight, fair vision) on the way up; the aim only moves the
    /// cursor, so no breath-relevant time is lost. Not on ticks the walk out builds or digs (it holds its own tools).
    /// Seen in play: "surfacing: attack uptime 0% (hittable 3629 ticks, weapon used 5)", "15 hits taken while not
    /// fighting": a Nymph and a Giant Shelly killed the player at the bottom of a lake while it only swam.
    /// </summary>
    private static void SurfaceFire(Player p, TaskPhase phase, NPC? threat)
    {
        // The walk out (or dig up) works tiles with its own tools: fire only on ticks it uses no item (swimming,
        // planning, waiting for a jump), never over a placement or a swing.
        bool walkBusy = (_escape != null || _escapeDig != null)
                        && (ControlState.Pending.UseItem || ControlState.Pending.CursorTile != null || (p.itemAnimation > 0 && !_surfaceArmed));
        if (!LlmConfig.Current.AutoDefend || _escapeDig != null || walkBusy)
        {
            if (_surfaceArmed) DisarmSurfaceFire(p);
            return;
        }
        if (threat == null && phase == TaskPhase.Busy)
        {
            // A Busy task (attack, use_item) skipped the scan; surfacing pauses it, so look now.
            _weapon = _loadout.Tick(p, 0, applyAmmo: false);
            if (_weapon != null) threat = CombatKit.DefendScan(p, _weapon).Target;
        }
        if (threat == null || _weapon is not { } w)
        {
            if (_surfaceArmed) ControlState.Pending = ControlState.Pending with { UseItem = false };
            _lastUse = false;
            return;
        }
        bool ammoOk = _loadout.ApplyAmmo(p);
        bool held = _lease.Hold(p, w.Slot);
        _surfaceArmed = true;
        bool voodoo = CombatKit.VoodooHold(p, threat, new Observe.GameTileGrid(p));
        ControlState.Pending = CombatKit.Aim(ControlState.Pending, p, w, threat, fire: held && !voodoo && ammoOk, ref _lastUse,
            ballistics: DefendShots);
        SurfaceShots++;
    }

    private static void DisarmSurfaceFire(Player p)
    {
        _surfaceArmed = false;
        _lastUse = false;
        if (Arbiter.Defending) return;
        _loadout.Restore(p);
        _lease.Restore(p);
    }

    /// <summary>Ticks surfacing aimed the weapon at a hittable attacker since the game started.</summary>
    public static int SurfaceShots { get; private set; }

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
        var stands = AirEscape.StandsNear(grid, body);
        if (AirEscape.Nearest(stands, body) is not { } goal)
        {
            _escapeRetry = AirEscape.RetryTicks;
            return;
        }
        Escapes++;
        _escapeTicks = 0;
        _escape = new MoveToTask(goal, allowDig: true, allowBuild: true, tolerance: 0, name: "surface")
        {
            // Passing fire: shoot back on the walk's plain swim/walk steps (its build and dig steps keep their tools).
            GoalSet = stands, EscapeBreath = true, PlatformReserve = 0, PassingFire = true,
        };
        Report(new { Kind = "surface_escape", Goal = new { goal.X, goal.Y }, Breath = p.breath, BreathMax = p.breathMax, Paused = task?.Name },
            $"reflex: no way to swim up from ({body.X},{body.Y}): building/digging out toward ({goal.X},{goal.Y})");
    }

    // ---- buried: dig out ---------------------------------------------------------------------------------------

    private static bool _unburying;
    private static int _unburyMined, _unburyDir, _unburyTicks, _unburyClear, _unburyLife, _rockTicks, _unburyLeft, _unburyRight;
    private static TilePoint? _unburyTarget;
    private static HeldItemLease _unburyLease = new();
    /// <summary>Ticks a non-falling block has to sit in the body before it counts as buried (falling blocks: at once).</summary>
    private const int RockTicks = 30;
    /// <summary>Longest walk clear of the fallen columns once nothing is in the body any more.</summary>
    private const int UnburyClearTicks = 90;
    /// <summary>Dig-outs started / blocks mined out of the body since the game started.</summary>
    public static int Unburies { get; private set; }
    public static int UnburyTiles { get; private set; }

    /// <summary>A full solid block inside the hitbox (raw read of the body's own tiles: the cheap per-tick check).</summary>
    private static bool SolidInBody(BodyTiles b)
    {
        for (int y = b.Top; y <= b.Bottom; y++)
            for (int x = b.Left; x <= b.Right; x++)
                if (WorldGen.InWorld(x, y) && Main.tile[x, y] is { HasTile: true, IsActuated: false } t
                    && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType]) return true;
        return false;
    }

    /// <summary>
    /// Buried (<see cref="Unbury"/>): sand, silt or slush came down into the body (Suffocation: 20 life/s while the hitbox
    /// is in one; a death in play, 391 life in ~20 s with nothing reacting), or the body sits in other blocks for a
    /// while. Mine the blocks in the body with the best pickaxe (the head's row first), walk out toward the open side
    /// and on until clear of the columns that fell. Over every task and when idle; only surfacing comes first.
    /// True while it owns the controls.
    /// </summary>
    private static bool UnburyTick(Player p, IGameTask<GameCtx>? task, bool surfacing)
    {
        if (surfacing || p.dead || p.mount.Active)
        {
            if (_unburying) EndUnbury(p, "interrupted");
            _rockTicks = 0;
            return false;
        }
        var b = Unbury.Body(p.position.X, p.position.Y, p.width, p.height);
        if (!_unburying && !SolidInBody(b))
        {
            _rockTicks = 0;
            return false;
        }
        var grid = new Observe.GameTileGrid(p);
        int pick = HeldItemLease.PickPower(p);
        _rockTicks = Unbury.Inside(grid, b, includeRock: true).Count > 0 ? Math.Min(_rockTicks + 1, RockTicks) : 0;
        var step = Unbury.Decide(grid, b, pick, includeRock: _rockTicks >= RockTicks, _unburyMined, _unburyDir);
        if (_unburyTarget is { } was && !(Main.tile[was.X, was.Y].HasTile && Main.tileSolid[Main.tile[was.X, was.Y].TileType]))
        {
            _unburyMined++;
            UnburyTiles++;
            _unburyTarget = null;
        }
        if (!step.Buried)
        {
            if (!_unburying) return false;
            // Free: walk on until clear of the columns the blocks fell into (more may follow), on a floor only.
            bool under = b.Left <= _unburyRight && b.Right >= _unburyLeft;
            if (_unburyDir != 0 && under && ++_unburyClear <= UnburyClearTicks && SideWalkable(grid, b, _unburyDir, pick))
            {
                ControlState.Pending = new ControlIntent { Left = _unburyDir < 0, Right = _unburyDir > 0 };
                return true;
            }
            EndUnbury(p, "free");
            return false;
        }
        if (!_unburying)
        {
            _unburying = true;
            _unburyMined = _unburyDir = _unburyTicks = _unburyClear = 0;
            _unburyTarget = null;
            _unburyLife = p.statLife;
            _unburyLeft = b.Left;
            _unburyRight = b.Right;
            Unburies++;
            Report(new { Kind = "unbury", Tiles = step.Inside, step.Suffocating, Life = p.statLife, X = b.Left, Y = b.Bottom, Paused = task?.Name },
                $"reflex: buried ({step.Inside} block{(step.Inside == 1 ? "" : "s")} in the body{(step.Suffocating ? ", suffocating in sand/silt" : "")}): digging out"
                + (task != null ? $" (paused {task.Name})" : ""));
        }
        _unburyTicks++;
        _unburyClear = 0;
        _unburyLeft = Math.Min(_unburyLeft, b.Left);
        _unburyRight = Math.Max(_unburyRight, b.Right);
        int walk = step.Walk != 0 && SideWalkable(grid, b, step.Walk, pick) ? step.Walk : 0;
        if (walk != 0) _unburyDir = walk;
        var intent = new ControlIntent { Left = walk < 0, Right = walk > 0 };
        int slot = HeldItemLease.BestPickaxe(p);
        if (step.Mine is { } m && slot >= 0 && !p.noBuilding)
        {
            // Hold the pickaxe (waits for a swing under way to end), then swing at the block.
            if (_unburyLease.HoldNow(p, slot) && ReferenceEquals(p.HeldItem, p.inventory[slot]))
            {
                intent = intent with { UseItem = true, CursorTile = m };
                _unburyTarget = m;
            }
        }
        ControlState.Pending = intent;
        return true;
    }

    /// <summary>The column beside the body on that side is open at body height and has something to stand on within a
    /// few rows (never walk out of the sand over a drop).</summary>
    private static bool SideWalkable(Observe.GameTileGrid grid, BodyTiles b, int dir, int pick)
    {
        if (Unbury.SideBlocks(grid, b, dir, pick) < 0) return false;
        int x = dir < 0 ? b.Left - 1 : b.Right + 1;
        for (int y = b.Bottom + 1; y <= b.Bottom + 4; y++)
        {
            var t = grid.Get(x, y);
            if (t.IsStandable) return true;
            if (t.Kind is not TileKind.Air) return false;
        }
        return false;
    }

    private static void EndUnbury(Player p, string how)
    {
        _unburying = false;
        _unburyTarget = null;
        _unburyLease.Restore(p);
        ControlState.Pending = default;
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "unbury_end", How = how, Mined = _unburyMined, LifeLost = Math.Max(0, _unburyLife - p.statLife),
            Life = p.statLife, Seconds = MathF.Round(_unburyTicks / 60f, 2), Resumed = TaskHost.Runner.Current?.Name });
        if (how == "free")
            RecentEvents.Add($"reflex: dug out ({_unburyMined} block{(_unburyMined == 1 ? "" : "s")} mined, {Math.Max(0, _unburyLife - p.statLife)} life lost)"
                + " - sand/silt/slush falls when what holds it is mined or a block beside a hanging part changes: keep out from under it");
    }

    // ---- grapple rescue ----------------------------------------------------------------------------------------

    private static readonly GrappleRescue Rescue = new();
    /// <summary>Hooks fired / rescues that ended standing on ground since the game started.</summary>
    public static int GrappleShots => Rescue.Fired;
    public static int GrappleRescues { get; private set; }
    /// <summary>A Grappling Hook reaches 18.75 tiles (300 px); a little less to be sure.</summary>
    public const float HookReachTiles = 17.5f;

    private static bool HasHook(Player p) =>
        p.miscEquips[4] is { IsAir: false } h && h.shoot > 0 && h.shoot < Main.projHook.Length && Main.projHook[h.shoot];

    /// <summary>Up or Down is held with rope at or just under the grab row of the hitbox's centre column: the player is
    /// about to catch the rope (a walk off an edge onto a rope, RopeDown / Climb), which cancels the fall. Seen in the
    /// engine with a grappling hook equipped: the rescue hooked back to the ledge on every walk-off ("stuck at
    /// RopeDown").</summary>
    private static bool GrabbingRope(Player p)
    {
        var c = ControlState.Pending;
        if (!(c.Down || c.Up)) return false;
        int col = (int)Math.Floor(p.Center.X / 16f), grab = (int)Math.Floor((p.position.Y - 8f) / 16f);
        for (int r = grab; r <= grab + 4; r++)
            if (WorldGen.InWorld(col, r) && Main.tile[col, r] is { HasTile: true } t && Main.tileRope[t.TileType]) return true;
        return false;
    }

    /// <summary>The fall under way ends fatally or in lava whatever the steering (RimGuard's flight model).</summary>
    private static bool FatalFall(Player p, bool ignoreRope = false)
    {
        if (p.velocity.Y <= 0f || NoFallDamage(p) || p.wet) return false;
        if (!ignoreRope && GrabbingRope(p)) return false;
        if (Main.GameUpdateCount <= DigColumnTask.RopeLeaveUntil) return false; // dig_column stepping off its rope onto its stand
        // A hellevator fall (move_to's ShaftFall) catches its rope further down: not a fall to rescue from (neither by
        // the grapple nor by the rope catch, which would grab the rope early and end the fall).
        if (MoveToTask.ActiveShaftFall is { } sf && (int)Math.Floor((p.position.Y - 8f) / 16f) <= sf.RopeBottom
            && Math.Abs(p.Center.X / 16f - (sf.Col + 1f)) <= 1.5f) return false;
        var grid = new Observe.GameTileGrid(p);
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        var phys = ProfileBuilderPhysics(p);
        float fallStartRow = p.fallStart + p.height / 16f - 1f;
        int safe = SafeFall(p);
        return RimGuard.Fly(grid, k, phys, 0, safe, fallStartRow) == null && RimGuard.Fly(grid, k, phys, -1, safe, fallStartRow) == null
            && RimGuard.Fly(grid, k, phys, 1, safe, fallStartRow) == null;
    }

    // ---- rope catch -------------------------------------------------------------------------------------------

    private static int? _ropeCatchCol;
    /// <summary>Falls caught on a rope by the reflex since the game started.</summary>
    public static int RopeCatches { get; private set; }

    /// <summary>
    /// A fatal fall (whatever the steering, RimGuard's flight model) passes a rope in or beside the fall line
    /// (<see cref="RopeCatch"/>): steer the centre over it and hold Up, which grabs it (vanilla, any fall speed); fall
    /// damage then counts from the rope. Whatever task runs: instance 0 fell to death at full life past a shaft's rope
    /// (a missed grab from the rim). Runs until the body stops falling (on the rope, or landed). True while it owns the
    /// controls.
    /// </summary>
    private static readonly FallRescueChoice RescueChoice = new();

    /// <summary>
    /// Which fall rescue may act this tick (<see cref="FallRescueChoice"/>). Seen in play at a roped shaft's top with a
    /// hook equipped: the hook rescue pulled the body back to the wall, it fell again past the rope, the rope catch
    /// steered to the rope, the hook fired again, and move_to looped. A latched or flying hook keeps the rescue until
    /// released; else a fatal fall past a catchable rope is the rope's and the hook stays in; the choice is kept while
    /// in the air.
    /// </summary>
    private static FallRescueWay FallRescueDecide(Player p)
    {
        bool airborne = p.velocity.Y != 0f && !p.pulley;
        bool hookBusy = false, catchable = false, fatal = false;
        if (HasHook(p))
        {
            var hook = LlmPlayer.Nav.HookGear.State(p);
            hookBusy = hook.Latched || hook.Flying || Rescue.State != GrappleRescue.Phase.Idle;
        }
        if (airborne && p.velocity.Y > 0f && !p.mount.Active && !p.dead)
        {
            fatal = _ropeCatchCol != null || FatalFall(p, ignoreRope: true);
            if (fatal)
            {
                var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
                catchable = _ropeCatchCol != null || RopeCatch.Column(new Observe.GameTileGrid(p), k) != null;
            }
        }
        // move_to's hellevator fall is a fall onto a rope by design: while it runs within a few columns of its rope the
        // hook stays in. Seen in the engine (7-wide roped shaft mouth): the hook rescue pulled the falling body back to
        // the wall 56 times in a row ("stuck: no progress ... falling down the shaft").
        if (airborne && MoveToTask.ActiveShaftFall is { } sf && Math.Abs(p.Center.X / 16f - (sf.RopeCol + 0.5f)) <= 4f)
            fatal = catchable = true;
        return RescueChoice.Decide(new FallRescueInputs(airborne, fatal, catchable, hookBusy, p.lavaWet));
    }

    private static bool RopeCatchTick(Player p, IGameTask<GameCtx>? task, bool allowed)
    {
        // The hook's turn (latched, flying, or kept for this fall): no steering to the rope.
        if (!allowed)
        {
            _ropeCatchCol = null;
            return false;
        }
        if (p.velocity.Y <= 0f || p.mount.Active || p.dead || (_ropeCatchCol != null && p.pulley))
        {
            if (_ropeCatchCol != null)
            {
                RopeCatches++;
                BridgeSystem.Emit(EventNames.Reflex, new { Kind = "rope_catch_end", X = (int)(p.Center.X / 16f), Y = (int)(p.Center.Y / 16f) });
            }
            _ropeCatchCol = null;
            return false;
        }
        var grid = new Observe.GameTileGrid(p);
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        if (_ropeCatchCol == null)
        {
            // The task's own grab (Up/Down held right over the rope) is left alone; only a fall that kills is caught.
            // On a rope already (vanilla's pulley state: a rope descent sliding or hanging still) nothing is falling.
            if (p.pulley || p.velocity.Y < 1f) return false;
            if (GrabbingRope(p) || !FatalFall(p, ignoreRope: true) || RopeCatch.Column(grid, k) is not { } col) return false;
            _ropeCatchCol = col;
            Report(new { Kind = "rope_catch", Column = col, Paused = task?.Name },
                $"reflex: catching the rope in column {col} while falling" + (task != null ? $" (paused {task.Name})" : ""));
        }
        else if (RopeCatch.Column(grid, k) is { } again) _ropeCatchCol = again;
        ControlState.Pending = RopeCatch.Steer(k, _ropeCatchCol.Value);
        return true;
    }

    /// <summary>Knocked off the bridge (a fall that ends in lava or fatally) or already in lava, with a grappling hook
    /// equipped (<see cref="GrappleRescue"/>): hook the nearest bridge tile in reach, get pulled up, jump onto it. Runs
    /// over every task (the fight too). True while it owns the controls.</summary>
    private static bool GrappleTick(Player p, IGameTask<GameCtx>? task, bool allowed)
    {
        // The rope's turn (a rope to catch on this fall): no new throw; a rescue under way finishes.
        if (!allowed && Rescue.State == GrappleRescue.Phase.Idle && !p.lavaWet) return false;
        if (!HasHook(p) || p.mount.Active)
        {
            if (Rescue.State != GrappleRescue.Phase.Idle) Rescue.Reset();
            return false;
        }
        bool inLava = p.lavaWet;
        // A hook already latched or on its way (a walk's hook move: the pull toward a tile below the centre reads as
        // falling, and thrown from a hang the body does fall until the new hook latches): a rescue throw would call it
        // back. Seen in the engine: the rescue hooked the near plateau the moment a hook move pulled the body off its edge.
        // (Read from the hook projectile: p.grappling[] reads empty at this point of the tick.)
        var hookNow = LlmPlayer.Nav.HookGear.State(p);
        if (Rescue.State == GrappleRescue.Phase.Idle && !inLava && (hookNow.Latched || hookNow.Flying)) return false;
        bool need = Rescue.State != GrappleRescue.Phase.Idle || inLava || FatalFall(p);
        if (!need) return false;
        var (fx, fy) = StateReader.StandingTile(p);
        bool attached = p.grappling[0] >= 0;
        var before = Rescue.State;
        var st = Rescue.Tick(new Observe.GameTileGrid(p), p.Center.X / 16f, p.Center.Y / 16f, fx, fy, p.velocity.Y == 0f,
            inLava, attached, need, HookReachTiles);
        if (before == GrappleRescue.Phase.Idle && st.Active && st.Hook)
            Report(new { Kind = "grapple", Target = new { st.Aim!.Value.X, st.Aim.Value.Y }, InLava = inLava, Paused = task?.Name },
                $"reflex: grappling the bridge at ({st.Aim.Value.X},{st.Aim.Value.Y}) " + (inLava ? "out of the lava" : "while falling off it"));
        if (st.Done)
        {
            GrappleRescues++;
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "grapple_end", Ok = true, X = fx, Y = fy });
            ControlState.Pending = default;
            return false;
        }
        if (!st.Active) return false;
        ControlState.Pending = new ControlIntent { Hook = st.Hook, CursorTile = st.Aim, Jump = st.Jump, Left = st.Dir < 0, Right = st.Dir > 0 };
        return true;
    }

    // ---- lava escape -------------------------------------------------------------------------------------------

    private static MoveToTask? _lavaEscape;
    private static int _lavaEscapeTicks, _lavaEscapeRetry;
    /// <summary>Lava escapes started / that reached dry ground since the game started.</summary>
    public static int LavaEscapes { get; private set; }
    public static int LavaEscapesSucceeded { get; private set; }

    /// <summary>In lava with lava immunity (Obsidian Skin): a walk to the nearest dry stand (<see cref="LavaEscape"/>),
    /// planned with the lava read as air: wade along the bottom and jump out onto a shore or ledge in reach (no building: blocks can't be placed into lava). True while it owns the controls; the
    /// paused task resumes once the player stands on dry ground.</summary>
    private static bool LavaEscapeTick(Player p, IGameTask<GameCtx>? task)
    {
        if (_lavaEscapeRetry > 0) _lavaEscapeRetry--;
        bool inLava = p.lavaWet && p.lavaImmune;
        if (_lavaEscape == null)
        {
            if (!inLava || _lavaEscapeRetry > 0) return false;
            var real = new Observe.GameTileGrid(p);
            var k0 = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
            var body = NavMath.StandingTile(k0, real);
            var stands = LavaEscape.Stands(real, body);
            if (LavaEscape.Nearest(stands, body) is not { } goal)
            {
                _lavaEscapeRetry = LavaEscape.RetryTicks;
                return false;
            }
            LavaEscapes++;
            _lavaEscapeTicks = 0;
            // No building: vanilla never places a block into lava (checked in the engine), so a pillar out of a lava
            // sea is impossible; the walk wades along the bottom and jumps out where a shore or ledge is in reach.
            _lavaEscape = new MoveToTask(goal, allowDig: false, allowBuild: false, tolerance: 0, name: "lava_escape")
            {
                GoalSet = stands, EscapeBreath = true, PlatformReserve = 0,
            };
            Report(new { Kind = "lava_escape", Goal = new { goal.X, goal.Y }, Paused = task?.Name },
                $"reflex: in the lava at ({body.X},{body.Y}) - wading out toward ({goal.X},{goal.Y})");
        }
        var ctx = new GameCtx { Player = p, Grid = new Observe.GameTileGrid(p, lavaAsAir: true) };
        bool timedOut = ++_lavaEscapeTicks > LavaEscape.MaxTicks;
        var st = timedOut ? GameTaskStatus.Failed : _lavaEscape.Tick(ctx);
        if (st == GameTaskStatus.Running) return true;
        if (timedOut) _lavaEscape.OnCancel(ctx);
        bool ok = st == GameTaskStatus.Succeeded;
        if (ok) LavaEscapesSucceeded++;
        else _lavaEscapeRetry = LavaEscape.RetryTicks;
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "lava_escape_end", Ok = ok, Reason = _lavaEscape.Reason });
        _lavaEscape = null;
        ControlState.Pending = default;
        return false;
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
        if (_surfaceArmed) DisarmSurfaceFire(p);
        Surfacer.Reset();
        ControlState.Pending = default;
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "surface_end", Breath = p.breath, BreathMax = p.breathMax,
            Resumed = TaskHost.Runner.Current?.Name });
    }

    /// <summary>Forget all reflex state (driver change, world unload) and put the held item back.</summary>
    public static void Reset(Player? p)
    {
        Arbiter.Reset();
        _lastTask = null;
        CancelEscape();
        Rescue.Reset();
        RescueChoice.Reset();
        _ropeCatchCol = null;
        if (_lavaEscape != null && Main.LocalPlayer is { active: true }) _lavaEscape.OnCancel(GameCtx.ForLocalPlayer());
        _lavaEscape = null;
        _lavaEscapeRetry = 0;
        _trapped = false;
        _trappedCheckIn = 0;
        if (_unburying && p != null) _unburyLease.Restore(p);
        _unburying = false;
        _unburyTarget = null;
        _unburyLease = new HeldItemLease();
        _rockTicks = 0;
        _surfaceArmed = false;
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
        RimGate.Reset();
        Escape.Reset();
        _escapeJump = false;
        _recovering = false;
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
        Escape.Reset();
        _escapeJump = false;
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
