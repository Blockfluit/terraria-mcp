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
/// <item>Fire (<see cref="BurnReflex"/>, right after surfacing in the order, over every task): the Burning debuff or
/// a hot block under or against the hitbox (Hellstone, Meteorite, without fire-block immunity), or lava without lava
/// immunity: a walk to the nearest stand that touches nothing hot and isn't over lava (<see cref="HotRisk"/>);
/// On Fire! alone goes to water within a few tiles. Emits <c>burn_escape</c> / <c>burn_escape_end</c>; a task that
/// goes back three times in 20 s is cancelled. Instance 0 died "Burnt to a crisp" with nothing reacting.</item>
/// <item>The emergency item (set_reflexes <c>emergency_item</c> / <c>emergency_below</c>, <see cref="EmergencyTrigger"/>):
/// used like use_item when life is below the threshold after the quick-heal (or within two big hits of death with no
/// heal possible), above every other reflex while the use runs (the other reflexes give their hand back first);
/// teleports obey use_item's guard; a use cancels the task and plan (<c>emergency_item</c>). Heal and emergency
/// decisions are written to client.log as "[heal]" lines.</item>
/// <item>Lava immunity (Obsidian Skin, <see cref="LavaDive"/>): while the buff has time, the lava reflexes (grapple out
/// of lava, lava escape, the rim back-off at a lava edge) stand down for a task that works in lava; with 30 s left
/// (+2 s per row of depth) the lava escape runs over every task and stops such a task with the reason.</item>
/// <item>A rim back-off that keeps holding a task is given up for a while (<see cref="RimLoopGuard"/>,
/// <c>rim_back_off_give_up</c>).</item>
/// <item>attack (and a use_item that already pressed "use") keeps the controls.</item>
/// </list>
/// Each firing emits <c>reflex {kind, …}</c> and is noted in get_state's recent events. Main thread only.
/// </summary>
public static partial class Reflexes
{
    private static readonly ReflexArbiter Arbiter = new();

    /// <summary>Auto-defend holds the controls now / its dodge is running (dev measurements: the context of a hit).</summary>
    public static bool DefendingNow => Arbiter.Defending;
    public static bool EvadingNow => _evasion.Evading;

    /// <summary>The dodge's moves over the last ticks, newest last ("L", "R", "J", "LJ", "-" = stand; dev measurements).</summary>
    public static string DodgeTrail => string.Join("", _dodgeTrail);
    private static readonly Queue<string> _dodgeTrail = new();

    private static void NoteDodge(EvasionDecision d)
    {
        string m = !d.Evading ? "." : (d.Dir < 0 ? "L" : d.Dir > 0 ? "R" : "") + (d.Jump ? "J" : "") is var x && x.Length > 0 ? x : "-";
        if (_dodgeTrail.Count >= 12) _dodgeTrail.Dequeue();
        _dodgeTrail.Enqueue(m.Length == 1 ? m : $"({m})");
    }
    private static HeldItemLease _lease = new();
    private static Weapon? _weapon;
    private static WeaponLoadout _loadout = NewLoadout(null, null);
    private static Item? _defendWeapon, _defendAmmo, _defendFallback;
    /// <summary>The defense of the last threat auto-defend fought, so its weapon is ranked by the damage that gets
    /// through (a Musket's big hits beat fast weak ones against Hardmode armour).</summary>
    private static int _threatDefense;
    private static float _threatTiles;
    private static uint _threatTilesTick;

    /// <summary>How far the nearest hostile is (<see cref="CombatKit.NearestThreatTiles"/>), refreshed every 5 ticks:
    /// auto-defend's auto weapon must reach it (a yoyo doesn't reach a Fire Imp shooting from 12 tiles; the Musket does).</summary>
    private static float ThreatTiles(Player p)
    {
        if (_loadout.Auto && Main.GameUpdateCount - _threatTilesTick >= 5)
        {
            _threatTilesTick = Main.GameUpdateCount;
            _threatTiles = CombatKit.NearestThreatTiles(p);
        }
        return _threatTiles;
    }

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
        if (NoWeaponNote(Main.LocalPlayer) is { } nw) return new { NoWeapon = true, Note = nw };
        if (_loadout.Watch is not { } w || !(w.Low || w.Out)) return null;
        return new
        {
            Ammo = _loadout.AmmoName,
            AmmoLeft = w.Left,
            AmmoLow = w.Low ? true : (bool?)null,
            AmmoOut = w.Out ? true : (bool?)null,
            Using = _loadout.Current?.Item.Name,
            Note = w.Out ? $"{_loadout.AmmoName} ran out: auto-defend fights with {_loadout.Current?.Item.Name ?? "nothing (no usable weapon)"} + {_loadout.AmmoInUse(Main.LocalPlayer) ?? "no ammo"} (other unreserved ammo of the class first, then fallback_weapon) until you restock"
                : $"below {w.LowBelow}: restock, or set_reflexes ammo / fallback_weapon",
        };
    }
    /// <summary>Why auto-defend has no weapon it may use now (then nothing fights back and no walk fires in passing), or
    /// null. Seen in instance 0: the Hallowed Repeater's only arrows (Unholy) in reserve_ammo: "move_to: attack uptime 0%
    /// (hittable 15287 ticks, weapon used 0)", 117 hits in 10 min of walking (engine 245, 300-tile jungle walk: 0 kills
    /// and 101-257 damage vs 10-11 kills and 35-54 with them unreserved).</summary>
    public static string? NoWeaponNote(Player p)
    {
        if (!LlmConfig.Current.AutoDefend) return null;
        _weapon = _loadout.Tick(p, _threatDefense, applyAmmo: false);
        if (_weapon != null) return null;
        var reserved = AmmoReserve.Names.Where(n => p.inventory.Any(i => !i.IsAir && i.Name == n)).ToList();
        return "auto-defend has NO weapon it may use" + (_loadout.StopReason is { } r ? $" ({r})" : "")
            + ": nothing fights back and walks never shoot in passing"
            + (reserved.Count > 0 ? $"; {string.Join(", ", reserved)} is carried but in reserve_ammo: carry cheap ammo that isn't reserved "
                + "(Wooden Arrows, Musket Balls) or unreserve it" : "");
    }

    private static int _targetId = -1;
    private static bool _lastUse, _lastJump;
    private static readonly Evasion _evasion = new();
    private static readonly (uint Tick, int Type, int Identity, float VX, float VY)[] _shotSeen = new (uint, int, int, float, float)[Main.maxProjectiles + 1];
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
        // (Also while the burn walk runs over a fight: its passing fire keeps shooting at the scan's target.)
        if (cfg.AutoDefend && (phase != TaskPhase.Busy || Burn.Active))
        {
            using var scan = Observe.Perf.Measure("reflex.defend_scan");
            _weapon = _loadout.Tick(p, _threatDefense, applyAmmo: false, ThreatTiles(p));
            if (_weapon != null)
            {
                view = CombatKit.DefendScan(p, _weapon);
                threat = view.Target;
                if (threat != null) _threatDefense = threat.defense;
            }
            _scanTick = Main.GameUpdateCount;
            _scanView = view;
        }

        // Hostile shots about to pass through the player (a Demon's sickles, a Fire Imp's Burning Spheres, which are
        // NPCs flying through blocks: CombatKit.ShotNpcs): the defence takes over to dodge them too.
        List<EnemyMotion>? incoming = null;
        if (cfg.AutoDefend && phase != TaskPhase.Busy && _weapon != null)
        {
            using var shots = Observe.Perf.Measure("reflex.hostile_shots");
            var screen = Observe.Visibility.Screen;
            var all = CombatKit.HostileShots(p, _shotSeen, screen);
            all.AddRange(CombatKit.ShotNpcs(p, screen));
            incoming = ProjectileThreats.Select(all, p.Center.X / 16f, p.Center.Y / 16f);
            if (incoming.Count == 0) incoming = null;
        }

        // Rim safety (RimGuard): near a fatal drop with a hostile about, back off from the edge before fighting.
        RimView rim;
        using (Observe.Perf.Measure("reflex.rim_scan")) rim = RimScan(p, view.Nearby, view.NearestFlyer, incoming != null);
        // A rim alert that keeps holding the task (its own way leads along the rim) is ignored for a while (RimLoopGuard).
        var loop = RimLoop.Tick(new RimLoopInputs(_rimStarted, _rimHolding, task != null && phase == TaskPhase.Defendable));
        _rimStarted = _rimHolding = false;
        if (loop.GaveUp)
            Report(new { Kind = "rim_back_off_give_up", EdgeLeft = Cap(rim.Left), EdgeRight = Cap(rim.Right), Seconds = RimLoopGuard.SuppressTicks / 60, Paused = task?.Name },
                $"reflex: the rim back-off kept holding {task?.Name ?? "the task"} (its way leads along a fatal drop with a hostile about that can't be hit): " +
                $"letting it go on for {RimLoopGuard.SuppressTicks / 60} s; knockbacks over the edge are still steered against");
        bool rimOff = loop.Suppress && threat == null;
        bool rimAlert = rim.Alert && cfg.AutoDefend && phase != TaskPhase.Busy && !rimOff;

        // A defence that can't do anything (no line of sight, out of reach, nothing closing in: Eaters of Souls over a
        // shelter roof) releases the paused task after a few seconds (DefendStall) and re-engages once one closes in.
        bool engaged = threat != null || view.Danger || rimAlert || incoming != null;
        var (nearest, nearestName) = NearestHostile(p, view);
        var stall = Stall.Tick(new StallInputs(engaged && cfg.AutoDefend, phase == TaskPhase.Defendable, nearest,
            HitLanded: CombatKit.TicksSinceHitNpc <= 1, Hurt: CombatKit.TicksSinceContactHurt <= 1, Target: threat != null,
            HurtRecently: CombatKit.TicksSinceContactHurt <= ThreatRules.ReachContactTicks || ShooterActive));
        if (stall.Released) StallReleased(task, view, nearestName);
        if (stall.Reengaged)
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "auto_defend_reengaged", Name = nearestName, Distance = MathF.Round(nearest, 1), Paused = task?.Name });
        // A shot on its way in is always dodged, even when the stall guard lets the task go on: it passes in a moment
        // (before, Burning Spheres from an Imp behind a rock hit the bridge builder once the guard had released it).
        if (stall.Suppress) engaged = incoming != null;

        float healAt = HealThreshold;
        bool low = p.statLife > 0 && p.statLife < healAt * p.statLifeMax2;
        bool headWet = HeadInLiquid(p);
        bool trapped;
        using (Observe.Perf.Measure("reflex.trapped")) trapped = headWet && Trapped(p);
        // A task that starts (or no task) with the head under: get to air first (StartWet).
        bool newTask = task != null && !ReferenceEquals(task, _lastTask);
        _lastTask = task;
        bool startWet = headWet && (newTask || task == null);
        bool airAhead;
        // Only while the task really walks its path: paused by a fight it goes nowhere (seen in the engine, 300-hallow-mimic-pit:
        // explore_caves paused by auto-defend at a pool's floor, its path "reached air", surfacing never fired, drowned to 30 %).
        using (Observe.Perf.Measure("reflex.air_ahead")) airAhead = headWet && task != null && !Arbiter.Surfacing && !Arbiter.Defending && AirAhead(p);
        BurnDecision burn;
        using (Observe.Perf.Measure("reflex.burn")) burn = BurnDecide(p, task);
        var d = Arbiter.Tick(new ReflexInputs(phase, cfg.AutoDefend, engaged, p.dead ? 0 : p.statLife, p.statLifeMax2,
            healAt, p.HasBuff(BuffID.PotionSickness) || p.potionDelay > 0,
            low && p.QuickHeal_GetItemToUse() != null, UsingItem: p.itemAnimation > 0 || p.itemTime > 0,
            HeadInLiquid: headWet, Breath: p.breath, BreathMax: p.breathMax, WaterBreathing: CanBreatheInLiquid(p),
            Trapped: trapped, Escaping: _escape != null || _escapeDig != null, StartWet: startWet,
            Standing: p.velocity.Y == 0f, Burn: burn.Own, Emergency: _emergencyUse != null, UrgentOnly: task is UseItemTask, NoTask: task is null or WaitTask, AirAhead: airAhead, // NoTask: waiting in the water, nobody else wants the controls
            HitInLiquid: headWet && CombatKit.TicksSinceContactHurt <= 1));

        if (d.QuickHeal) QuickHeal(p);
        else LogHealSkip(p, low, healAt);
        if (d.DefendEnded) EndDefense(p);
        if (d.SurfaceEnded) EndSurfacing(p);
        // The emergency item (set_reflexes emergency_item): life is low even after the heal above.
        using (Observe.Perf.Measure("reflex.emergency"))
            if (EmergencyTick(p, task))
            {
                NotePause(task, "emergency item", null);
                return true;
            }
        using (Observe.Perf.Measure("reflex.keep_buffs")) KeepBuffsTick(p);
        // Buried (sand/silt/slush in the body: Suffocation, 20 life/s): dig out and step clear, over every task.
        // Survival order: surfacing > dig-out > burning > rim > fight.
        bool buried;
        using (Observe.Perf.Measure("reflex.unbury")) buried = UnburyTick(p, task, d.Surface);
        if (buried && (Burn.Active || _burnWalk != null))
        {
            // Digging out comes before stepping off hot blocks: drop the burn walk, keep the dig-out's controls.
            var keep = ControlState.Pending;
            CancelBurn(p);
            ControlState.Pending = keep;
        }
        NotePause(task, d.Surface ? "surfacing for air" : buried ? "digging out (buried)" : d.Burn ? "burning: stepping off" : Fire.Lighting || Fire.Retreating ? "under fire" : d.Defend ? "auto-defend" : null,
            Fire.Lighting || Fire.Retreating ? CombatKit.LastShotHit.Name : threat?.GivenOrTypeName ?? nearestName);
        if (d.SurfaceStarted && task != null)
        {
            // The same task sinking the body again and again at one spot (SurfaceLoopGuard): stop it, say why.
            var (sx, sy) = StateReader.StandingTile(p);
            if (SurfaceLoop.OnSurfaceStart(task, new TilePoint(sx, sy), Main.GameUpdateCount))
            {
                string why = SurfaceLoopGuard.Reason(task.Name, new TilePoint(sx, sy), p.breath, p.breathMax);
                RecentEvents.Add($"{task.Name} was stopped - {why}", sticky: true);
                BridgeSystem.Emit(EventNames.Reflex, new { Kind = "surface_loop_stop", Task = task.Name, X = sx, Y = sy, Breath = p.breath, BreathMax = p.breathMax });
                TaskHost.Cancel(why);
                task = null;
            }
        }
        if (LavaEmergency(p) && !p.dead)
        {
            // The same task walking the body back into one lava pool after each climb-out (LavaLoopGuard): stop it.
            var (lx, ly) = StateReader.StandingTile(p);
            if (LavaLoop.OnInLava(task, new TilePoint(lx, ly), Main.GameUpdateCount) && task != null)
            {
                string why = LavaLoopGuard.Reason(task.Name, LavaLoop.At);
                RecentEvents.Add($"{task.Name} was stopped - {why}", sticky: true);
                BridgeSystem.Emit(EventNames.Reflex, new { Kind = "lava_loop_stop", Task = task.Name, X = LavaLoop.At.X, Y = LavaLoop.At.Y, Life = p.statLife });
                TaskHost.Cancel(why);
                task = null;
            }
        }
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
        // Burning (touching Hellstone / Meteorite, in lava): step off to the nearest safe stand, over every task.
        using (Observe.Perf.Measure("reflex.burn_walk"))
        {
            if (d.Burn)
            {
                if (BurnWalkTick(p, task, burn)) return true;
            }
            else if (Burn.Active || _burnWalk != null) CancelBurn(p);
        }
        // In lava without immunity and neither the hook nor the burn walk getting out: swim up, toward a shore or under the
        // bridge, and place a block under the feet at the top of a jump (LavaClimbOut). Never fights from the lava.
        using (Observe.Perf.Measure("reflex.lava_climb"))
            if (LavaClimbTick(p, task)) return true;
        // In a lava sea with lava immunity (knocked off the hellbridge): walk out (pillar up) onto dry ground.
        using (Observe.Perf.Measure("reflex.lava_escape"))
            if (LavaEscapeTick(p, task, phase)) return true;
        if (cfg.AutoDefend && phase != TaskPhase.Busy) CombatKit.ObserveOwnShots(p, DefendShots);
        // Under fire from a shooter it can't hit (UnderFire): light toward it, then back off out of its reach.
        // Not near a fatal drop: there the rim back-off and the defence come first. Seen in engine benchmark 46 (hellbridge
        // build): blind fire at Demons behind took the controls right at the bridge's tip, the back-off never ran, and the
        // next sickles knocked the player off into the lava (both knock-offs of a round followed an under_fire "shoot").
        bool nearRim = RimGuard.NearRim(rim.Left, rim.Right);
        // A shooter that hits the player and can't be shot from here: step to a stand with a line of fire, or out of its
        // line (ShooterTick). Also next to a rim: its stands are off the rim.
        using (Observe.Perf.Measure("reflex.line_of_fire"))
            if (ShooterTick(p, task, threat, incoming != null, cfg.AutoDefend && phase != TaskPhase.Busy, nearRim)) return true;
        using (Observe.Perf.Measure("reflex.under_fire"))
            if (FireTick(p, task, threat, view, cfg.AutoDefend && phase != TaskPhase.Busy && !nearRim)) return true;
        int? recover;
        using (Observe.Perf.Measure("reflex.air_recovery")) recover = AirRecovery(p, task);
        if (!d.Defend)
        {
            if (recover is not { } rd) return IdleFire(p, phase, view, cfg.AutoDefend);
            EndIdleFire(p);
            ControlState.Pending = new ControlIntent { Left = rd < 0, Right = rd > 0 };
            return true;
        }
        EndIdleFire(p, defending: true);

        if (threat != null && (d.DefendStarted || threat.whoAmI != _targetId))
        {
            _targetId = threat.whoAmI;
            // Why it counts as able to get at the player, so a report of a false engagement can be checked in the log.
            string why = CombatKit.ReachName(CombatKit.ReachReason(p, threat));
            Report(new { Kind = "auto_defend", Target = threat.whoAmI, Name = threat.GivenOrTypeName, Paused = task?.Name, Reach = why },
                $"reflex: auto-defend vs {threat.GivenOrTypeName}" + (task != null ? $" (paused {task.Name})" : "") + $": reachable by {why}");
            LogEngaged(p, threat, why, task);
        }
        else if (d.DefendStarted && threat == null)
        {
            // Engaged for a hostile close by (danger), a rim alert or an incoming shot, with nothing to shoot at yet.
            var near = Nearest(p, view.Nearby);
            string why = near != null ? CombatKit.ReachName(CombatKit.ReachReason(p, near)) : incoming != null ? "shot" : rimAlert ? "rim" : "none";
            if (near != null) LogEngaged(p, near, why, task);
            else LlmPlayerMod.Log($"[reach] engaged without a target: {why}" + (task != null ? $" (paused {task.Name})" : ""));
        }

        // Hold the ground unless a contact is coming (Evasion against every hostile nearby: step / jump out of the
        // way, never into an unsafe column, never dropping through the floor); aim and use the weapon at the target.
        ControlIntent intent;
        using (Observe.Perf.Measure("reflex.dodge")) intent = Dodge(p, threat, view.Nearby, rim, incoming);
        // Low life with no heal possible and a hostile on the player: run, still shooting (Retreat.DefendFlee).
        intent = FleeLowLife(intent, p, threat, view.Nearby, rim, healAt);
        // Off the rim first: walking away from the edge beats any dodge there (a dodge hop on the rim is what the next
        // hit's knockback throws over it).
        // Once per episode (RimBackOffGate): a hit, the attacker on that side or a long walk hands the movement back to
        // the fight, and no new back-off follows for a while (seen in instance 0: back-off and defence alternated at a
        // lake edge, "rim_back_off edgeLeft 3" over and over, until the player died).
        var gateMain = threat ?? Nearest(p, view.Nearby);
        _rimHolding = rimAlert && threat == null && !view.Danger && incoming == null;
        var gate = recover != null ? default : RimGate.Tick(new RimGateInputs(rimOff ? 0 : rim.BackOff,
            gateMain == null ? 0 : Math.Sign(gateMain.Center.X - p.Center.X),
            gateMain != null && CombatKit.Offset(p, gateMain).Length() <= RimBackOffGate.BlockTiles,
            Hurt: CombatKit.TicksSinceHurt <= 1, Critical: Math.Min(rim.Left, rim.Right) < RimBackOffGate.CriticalTiles));
        _rimStarted = gate.Started;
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
            bool ammoOk = _loadout.ApplyAmmo(p); // false: the chosen ammo is gone and only reserved ammo of its class is left
            bool held = _lease.HoldItem(p, w.Item);
            // A Voodoo Demon over lava keeps its doll out of the lava (it would summon the Wall of Flesh): aim, don't fire.
            bool voodoo = CombatKit.VoodooHold(p, threat, new Observe.GameTileGrid(p));
            intent = CombatKit.Aim(intent, p, w, threat, fire: held && !voodoo && ammoOk, ref _lastUse, ballistics: DefendShots);
        }
        ControlState.Pending = intent;
        return true;
    }

    private static readonly DefendStall Stall = new();

    /// <summary>One client-log line per engagement: who, where, why it counts as reachable (walk / fly / climb / dig /
    /// contact / boss / shot / budget / far / unknown-cells), so a reported false engagement can be checked.</summary>
    private static void LogEngaged(Player p, NPC n, string why, IGameTask<GameCtx>? task)
    {
        var (px, py) = StateReader.StandingTile(p);
        LlmPlayerMod.Log($"[reach] engaged {n.GivenOrTypeName} at ({(int)(n.Center.X / 16f)},{(int)(n.Center.Y / 16f)}): reachable by {why} " +
            $"(player ({px},{py}), move {CombatKit.MoveOf(n)}" + (task != null ? $", paused {task.Name})" : ")"));
    }

    // ---- idle fire -------------------------------------------------------------------------------------------------

    private static bool _idleFiring;

    /// <summary>Times idle fire started (a hostile the defence doesn't engage, shot from where the player stands).</summary>
    public static int IdleFireStarts { get; private set; }

    /// <summary>
    /// Idle (no task, <c>wait</c>) with a hostile the weapon can hit that the defence doesn't engage (it can't get at the
    /// player: across a gap, on a roof, a wall spider on a shaft wall; or the stall guard released it): shoot it from
    /// where the player stands, no movement. Seen in instance 0: "idle: attack uptime 0% (hittable 156 ticks, weapon
    /// used 0)" in town with the Musket set, and engine scenario 153 counted 131-172 such ticks in 45 s.
    /// </summary>
    private static bool IdleFire(Player p, TaskPhase phase, CombatKit.DefendView view, bool autoDefend)
    {
        if (!autoDefend || phase != TaskPhase.Idle || view.Passing is not { active: true, life: > 0 } t || _weapon is not { } w)
        {
            // Let a shot in progress finish before the hand goes back.
            if (_idleFiring && p.itemAnimation > 0) { ControlState.Pending = default; return true; }
            EndIdleFire(p);
            return false;
        }
        if (!_idleFiring)
        {
            IdleFireStarts++;
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "idle_fire", Target = t.whoAmI, Name = t.GivenOrTypeName, Weapon = w.Item.Name });
        }
        _idleFiring = true;
        bool ammoOk = _loadout.ApplyAmmo(p);
        bool held = _lease.HoldItem(p, w.Item);
        bool voodoo = CombatKit.VoodooHold(p, t, new Observe.GameTileGrid(p));
        ControlState.Pending = CombatKit.Aim(default, p, w, t, fire: held && !voodoo && ammoOk, ref _lastUse, ballistics: DefendShots);
        return true;
    }

    /// <summary>Idle fire is over: the hand and the ammo order go back (unless the defence takes over and keeps them).</summary>
    private static void EndIdleFire(Player p, bool defending = false)
    {
        if (!_idleFiring) return;
        _idleFiring = false;
        _lastUse = false;
        if (defending) return;
        _loadout.Restore(p);
        _lease.Restore(p);
    }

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
            _weapon = _loadout.Tick(p, _threatDefense, applyAmmo: false, ThreatTiles(p));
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
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "siege", Hits = hits.Count, Sources = what, X = tx, Y = ty, Paused = task?.Name, SinceLanded = CombatKit.TicksSinceHitNpc });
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
                bool held = _lease.HoldItem(p, w.Item);
                // Sweep the aim up and down (a tile at a time) until something lands; keep the height that hits.
                if (landed) _sweepHold = SweepHoldTicks;
                if (_sweepHold > 0) _sweepHold--;
                else if (++_sweepTicks >= SweepStepTicks) { _sweepTicks = 0; _sweepIdx = (_sweepIdx + 1) % Sweep.Length; }
                var aim = BlindAim(p, shot) + new Vector2(0f, Sweep[_sweepIdx] * 16f);
                // Never blind fire toward a Voodoo Demon held over lava: the bullet that misses the unseen shooter can kill
                // it (its doll falls in and summons the Wall of Flesh: engine scenario 63, a Voodoo Demon's own sickles
                // set off the blind fire).
                bool voodooThatWay = VoodooOnSide(p, Math.Sign(aim.X - p.Center.X));
                ControlState.Pending = CombatKit.AimAt(default, p, w, aim, fire: held && !voodooThatWay, ref _lastUse, DefendShots);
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
                    bool held = _lease.HoldItem(p, rw.Item);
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

    /// <summary>A visible Voodoo Demon held over lava (<see cref="CombatKit.VoodooHold"/>) on that side of the player
    /// (dir -1/+1; 0 = either side).</summary>
    private static bool VoodooOnSide(Player p, int dir)
    {
        var screen = Observe.Visibility.Screen;
        Observe.GameTileGrid? grid = null;
        foreach (var n in Main.npc)
        {
            if (!n.active || n.type != NPCID.VoodooDemon || !Observe.Visibility.IsEntityVisible(n, screen, p)) continue;
            if (dir != 0 && Math.Sign(n.Center.X - p.Center.X) != dir) continue;
            if (CombatKit.VoodooHold(p, n, grid ??= new Observe.GameTileGrid(p))) return true;
        }
        return false;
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
            // (Lava-immune with time on the buff: a lava pool's rim is no edge.)
            (l, r) = RimGuard.Edges(new Observe.GameTileGrid(p), new TilePoint(sx, sy), SafeFall(p),
                lavaIsEdge: !(p.lavaImmune && LavaImmuneTicks(p) >= LavaDive.LeaveTicks));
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
        float fallStartRow = RimGuard.FeetRowOfFallStart(p.fallStart, p.height);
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
        // The nearest ones first: a Bone Serpent's 14-20 segments filled the cap in slot order, so the segments about to
        // touch the player could be left out of the forecast while far ones were in.
        if (nearby != null)
            foreach (var n in nearby.OrderBy(n => CombatKit.Offset(p, n).LengthSquared()))
                if (n.whoAmI != main?.whoAmI && others.Count < MaxDodgeOthers) others.Add(CombatKit.Motion(n));
        // The soonest incoming shot stands in for the main threat when no hostile is near (a sickle from afar). The shots
        // go to the forecast as shots: looked at further ahead, and a dodge hop may wait for them (Evasion.Shots).
        var mainMotion = main != null ? CombatKit.Motion(main) : incoming![0];
        _evasion.Distorted = p.vortexDebuff;
        var dodge = _evasion.Tick(new EvasionInputs(k, mainMotion, _weapon?.Style ?? WeaponStyle.Ranged, 0, false,
            ContactPredictor.FloorBelow(grid, k),
            StepSafety.IsSafe(grid, stand, -1) && RimGuard.DodgeAllowed(-1, rim.Left, rim.Right),
            StepSafety.IsSafe(grid, stand, 1) && RimGuard.DodgeAllowed(1, rim.Left, rim.Right),
            Others: others, LeftOk: RimGuard.DodgeAllowed(-1, rim.Left, rim.Right), RightOk: RimGuard.DodgeAllowed(1, rim.Left, rim.Right),
            Space: BodySpace.Scan(grid, k), Shots: incoming,
            // Near a fatal drop (a bridge's tip over lava) no dodge hops: hit mid-hop there, the knockback carried the
            // player over the edge (hellmobs engine benchmark: Burning Spheres at the tip of a bridge being built).
            NoHop: RimGuard.NearRim(rim.Left, rim.Right) && !NoFallDamage(p)));
        if (dodge.Started) Dodges++;
        NoteDodge(dodge);
        Observe.PlayMetricsHost.NoteEvasion(dodge.Started, dodge.Evading);
        if (!dodge.Evading)
        {
            _lastJump = false;
            return intent;
        }
        if (dodge.Dir != 0) intent = CombatKit.Step(intent, p, grid, dodge.Dir, wantUp: dodge.Jump, ref _lastJump, hopWhenStopped: false);
        else intent.Jump = JumpPulse.Next(dodge.Jump, k.OnGround, p.velocity.Y, ref _lastJump, p.jump > 0);
        return intent;
    }

    private static bool _fleeing, _fleeOver;
    private static int _fleeDir;

    /// <summary>Auto-defend at low life with no heal possible (<see cref="Retreat.DefendFlee"/>): run away from the
    /// hostiles on safe columns (never toward a rim the dodges avoid); the aim and the shots stay on the target.</summary>
    private static ControlIntent FleeLowLife(ControlIntent intent, Player p, NPC? threat, List<NPC>? nearby, RimView rim, float healAt)
    {
        var hostiles = new List<(float, float)>();
        foreach (var n in nearby ?? new List<NPC>())
            hostiles.Add(((n.Center.X - p.Center.X) / 16f, CombatKit.Offset(p, n).Length()));
        if (threat != null && nearby?.Contains(threat) != true)
            hostiles.Add(((threat.Center.X - p.Center.X) / 16f, CombatKit.Offset(p, threat).Length()));
        var grid = new Observe.GameTileGrid(p);
        var (sx, sy) = StateReader.StandingTile(p);
        var stand = new TilePoint(sx, sy);
        int RoomTo(int d) => RimGuard.DodgeAllowed(d, rim.Left, rim.Right) ? Retreat.RunRoom(grid, stand, d) : 0;
        bool onGround = p.velocity.Y == 0f;
        // In the air (a hop or a flight over the pack) the run keeps its way until it lands: no floor under it to measure.
        var (dir, over) = !onGround && _fleeing && Retreat.ShouldRetreat(p.statLife, p.statLifeMax2, healAt, CanQuickHeal(p))
            ? (_fleeDir, _fleeOver)
            : Retreat.DefendFlee(p.statLife, p.statLifeMax2, healAt, CanQuickHeal(p), hostiles, RoomTo(-1), RoomTo(1));
        _fleeDir = dir;
        _fleeOver = over;
        if (dir == 0)
        {
            _fleeing = false;
            return intent;
        }
        if (!_fleeing)
        {
            _fleeing = true;
            Report(new { Kind = "low_life_flee", Dir = dir, Over = over, Life = p.statLife, Hostiles = hostiles.Count },
                $"reflex: low life ({p.statLife}/{p.statLifeMax2}) and no heal possible: running {(dir < 0 ? "left" : "right")}" +
                $"{(over ? " over the pack (cornered)" : "")} from {hostiles.Count} hostile(s), still shooting");
        }
        intent = intent with { Left = dir < 0, Right = dir > 0, Jump = false };
        // Over the pack: hold the jump while rising (wings climb on); otherwise hop only at a wall.
        bool wall = StepSafety.WallAhead(grid, stand, dir) && Math.Abs(p.velocity.X) < 0.1f;
        intent.Jump = JumpPulse.Next(over || wall, onGround, p.velocity.Y, ref _lastJump, sustain: over || p.jump > 0);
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

    /// <summary>The walk being followed (<see cref="PathOverlayState.Follower"/>) reaches air within the breath left
    /// (<see cref="BreathWatch.WetRunAhead"/>, <see cref="BreathMath.CoversAhead"/>): surfacing waits, the walk swims on.</summary>
    private static bool AirAhead(Player p)
    {
        if (PathOverlayState.Follower is not { } f || CanBreatheInLiquid(p) || p.breathMax <= 0) return false;
        var grid = BreathGrid(p);
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        return BreathWatch.WetRunAhead(grid, NavMath.StandingTile(k, grid), f.Remaining) is { } wet
            && BreathMath.CoversAhead(wet, p.breath, p.breathMax, p.breathCDMax);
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
            if (ok) { EscapesSucceeded++; _escapeFailuresAt = null; }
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
            _weapon = _loadout.Tick(p, _threatDefense, applyAmmo: false, ThreatTiles(p));
            if (_weapon != null) threat = CombatKit.DefendScan(p, _weapon).Target;
        }
        if (threat == null || _weapon is not { } w)
        {
            if (_surfaceArmed) ControlState.Pending = ControlState.Pending with { UseItem = false };
            _lastUse = false;
            return;
        }
        bool ammoOk = _loadout.ApplyAmmo(p);
        bool held = _lease.HoldItem(p, w.Item);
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

    private static FailedMoves _escapeFailures = new();
    private static TilePoint? _escapeFailuresAt;
    private const int EscapeMemoryTiles = 8;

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
        // Escapes from the same spot share what failed (seen in the engine, 205-jungle-falljump-real: four escapes in a
        // row from a pool's floor each failed the same jump onto a one-tile pillar "(repeatedly)").
        if (_escapeFailuresAt is not { } at || Math.Max(Math.Abs(at.X - body.X), Math.Abs(at.Y - body.Y)) > EscapeMemoryTiles)
            _escapeFailures = new();
        _escapeFailuresAt = body;
        _escape = new MoveToTask(goal, allowDig: true, allowBuild: true, tolerance: 0, name: "surface")
        {
            Failures = _escapeFailures,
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
        // On a rope (vanilla's pulley state) nothing falls: the grab leaves some downward speed that vanilla damps over a
        // few ticks (and a slide with Down held keeps some), with no key held once the rope catch or the walk lets go.
        // Seen in the engine (124-hook-rope-drop-idle, 141-fall-ledge-real-*): the hook rescue fired from the rope right
        // after the catch / while move_to paused its slide, and pulled the body off the rope to the wall.
        if (p.pulley) return false;
        if (!ignoreRope && GrabbingRope(p)) return false;
        if (Main.GameUpdateCount <= DigColumnTask.RopeLeaveUntil) return false; // dig_column stepping off its rope onto its stand
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        // The fall the walk takes on purpose (move_to's PlannedFall: a hellevator fall caught by its rope further down, a
        // walk off a ledge onto a rope, a drop into water or within a safe fall): not a fall to rescue from while the body
        // stays on it (neither by the grapple nor by the rope catch, which would grab a rope early and end the fall). Seen
        // in instance 0 (player session 15): the hook pulled the body back to the ledge each time move_to took its drop
        // there and the walk retried it, ~9 move_to calls for one descent. Off the trajectory (knocked aside, past the
        // rope it was to grab, below the landing) the rescues judge as before. A planned rope grab is still a fall to
        // catch (the rope catch grabs the same rope, engine 125-rope-gap-3-rope: the slide across a 3-row gap missed the
        // rope below without it); FallRescueDecide keeps the hook out of it.
        if (MoveToTask.ActivePlannedFall is { Why: not FallSafety.RopeGrab } pf && pf.Covers(k)) return false;
        var grid = new Observe.GameTileGrid(p);
        var phys = ProfileBuilderPhysics(p);
        float fallStartRow = RimGuard.FeetRowOfFallStart(p.fallStart, p.height);
        int safe = SafeFall(p);
        return RimGuard.FatalWhateverSteering(grid, k, phys, safe, fallStartRow);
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
        // A walk off an edge onto a rope (move_to's planned rope grab, PlannedFall): the rope's, never the hook (the hook
        // pulled the body back onto the ledge and the walk retried the grab: engine 141-fall-ledge-real-*, instance 0).
        if (airborne && MoveToTask.ActivePlannedFall is { Why: FallSafety.RopeGrab } pg
            && pg.Covers(NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height)))
            fatal = catchable = true;
        return RescueChoice.Decide(new FallRescueInputs(airborne, fatal, catchable, hookBusy, LavaEmergency(p)));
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
        if (!allowed && Rescue.State == GrappleRescue.Phase.Idle && !LavaEmergency(p)) return false;
        if (!HasHook(p) || p.mount.Active)
        {
            if (Rescue.State != GrappleRescue.Phase.Idle) Rescue.Reset();
            return false;
        }
        // Lava-immune with time on the buff: being in lava is no emergency (seen in instance 0: the hook pulled an
        // immune miner out of the lake it was working in, back and forth). With the buff about to end the hook is a way out.
        bool inLava = LavaEmergency(p);
        // A hook already latched or on its way (a walk's hook move: the pull toward a tile below the centre reads as
        // falling, and thrown from a hang the body does fall until the new hook latches): a rescue throw would call it
        // back. Seen in the engine: the rescue hooked the near plateau the moment a hook move pulled the body off its edge.
        // (Read from the hook projectile: p.grappling[] reads empty at this point of the tick.)
        var hookNow = LlmPlayer.Nav.HookGear.State(p);
        if (Rescue.State == GrappleRescue.Phase.Idle && !inLava && (hookNow.Latched || hookNow.Flying)) return false;
        bool need = Rescue.State != GrappleRescue.Phase.Idle || inLava || FatalFall(p);
        if (!need) return false;
        var (fx, fy) = StateReader.StandingTile(p);
        // (p.grappling[] can read empty at this point of the tick: the hook projectile's own state counts too.)
        bool attached = p.grappling[0] >= 0 || hookNow.Latched;
        var before = Rescue.State;
        var st = Rescue.Tick(new Observe.GameTileGrid(p), p.Center.X / 16f, p.Center.Y / 16f, fx, fy, p.velocity.Y == 0f,
            inLava, attached, need, HookReachTiles, p.velocity.Y / 16f);
        if (before is GrappleRescue.Phase.Idle or GrappleRescue.Phase.Hanging && st.Active && st.Hook)
            Report(new { Kind = "grapple", Target = new { st.Aim!.Value.X, st.Aim.Value.Y }, InLava = inLava, Anchor = Rescue.AnchorTarget, Paused = task?.Name },
                Rescue.AnchorTarget ? $"reflex: in lava, no stand in hook reach - hooking the wall at ({st.Aim.Value.X},{st.Aim.Value.Y}) to hang out of the lava"
                : before == GrappleRescue.Phase.Hanging ? $"reflex: hanging - hooking the stand at ({st.Aim.Value.X},{st.Aim.Value.Y})"
                : $"reflex: grappling the bridge at ({st.Aim.Value.X},{st.Aim.Value.Y}) " + (inLava ? "out of the lava" : "while falling off it"));
        if (Rescue.State != before)
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "grapple_phase", From = before.ToString(), To = Rescue.State.ToString(), Attached = attached,
                X = MathF.Round(p.Center.X / 16f, 1), Y = MathF.Round(p.Center.Y / 16f, 1), Vy = MathF.Round(p.velocity.Y, 1), InLava = inLava });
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

    // ---- burn reflex ------------------------------------------------------------------------------------------

    private static readonly RimLoopGuard RimLoop = new();
    private static bool _rimStarted, _rimHolding;

    private static readonly BurnReflex Burn = new();
    private static MoveToTask? _burnWalk;
    private static bool _burnWalkOk, _burnLavaGrid, _burnLanding, _burnSpikes;
    private static int _burnLandTicks;
    private static (bool Near, uint Tick) _waterNear;
    private static readonly List<uint> _burnStarts = new();
    /// <summary>A task is cancelled after this many burn escapes within <see cref="BurnLoopTicks"/>.</summary>
    public const int BurnLoopTries = 3, BurnLoopTicks = 20 * 60;
    /// <summary>Burn escapes started / that reached a safe stand since the game started.</summary>
    public static int BurnEscapes { get; private set; }
    public static int BurnEscapesOk { get; private set; }
    /// <summary>How far (tiles) a safe stand is looked for when burning.</summary>
    public const int BurnStandRadius = 12;
    /// <summary>During attack the burn reflex only steps off to a cold stand this close (tiles, sideways + rows).</summary>
    public const int FightStepOffTiles = 4;
    private const int FightDeferTicks = 20;
    private static uint _fightBurnNoted;

    private static TilePoint Standing(Player p, ITileGrid g) =>
        NavMath.StandingTile(NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height), g);

    /// <summary><see cref="BurnReflex"/> with the game's inputs: the Burning debuff (touching Hellstone / Meteorite
    /// without fire-block immunity), the standing body touching a hot block, the body in lava without lava immunity,
    /// On Fire! with water near. Its end and give-up are reported here.</summary>
    private static BurnDecision BurnDecide(Player p, IGameTask<GameCtx>? task)
    {
        if (p.dead)
        {
            if (Burn.Active || _burnWalk != null) CancelBurn(p);
            return default;
        }
        bool burning = p.HasBuff(BuffID.Burning);
        bool onFire = p.HasBuff(BuffID.OnFire) || p.HasBuff(BuffID.OnFire3);
        bool inLava = p.lavaWet && !p.lavaImmune;
        bool walking = _burnWalk != null || _burnLanding;
        Observe.GameTileGrid? grid = null;
        // The hitbox itself against the hot blocks or spikes (vanilla's touch test: edges and corners count).
        var touched = HotRisk.TouchedTile(grid ??= new Observe.GameTileGrid(p), p.position.X, p.position.Y, p.width, p.height);
        bool hot = touched != null;
        // Standing on or against spikes (temple Wooden Spikes: 80 a touch, again every immunity window) is stepped off like
        // a burn: instance 0 was knocked onto a strip by a Lihzahrd and stood there until the emergency Mirror fired. Only
        // on the ground: a jump that brushes them is gone before a walk could start.
        if (hot && p.velocity.Y == 0f && HotRisk.IsSpike(grid.Get(touched!.Value.X, touched.Value.Y))) burning = true;
        if (!burning && !onFire && !inLava && !Burn.Active) return Burn.Tick(default);
        bool water = false;
        if (onFire && !burning && !inLava && !hot && !Burn.Active)
        {
            if (Main.GameUpdateCount - _waterNear.Tick > 30)
            {
                grid ??= new Observe.GameTileGrid(p);
                _waterNear = (HotRisk.SafeStands(grid, Standing(p, grid), BurnReflex.WaterTiles, wet: true).Count > 0, Main.GameUpdateCount);
            }
            water = _waterNear.Near && !p.wet;
        }
        var d = Burn.Tick(new BurnInputs(burning, hot, inLava, onFire, water, walking, _burnWalkOk));
        if (d.Ended) BurnEnded(p, task, d);
        return d;
    }

    private static void BurnEnded(Player p, IGameTask<GameCtx>? task, BurnDecision d)
    {
        string? walk = _burnWalk is { } w ? $"timed out: {w.Progress ?? w.Reason}" : null; // still running: dropped after BurnReflex.MaxTicks
        if (_burnWalk != null) CancelBurnWalk(p);
        if (d.Ok) BurnEscapesOk++;
        var (x, y) = StateReader.StandingTile(p);
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "burn_escape_end", d.Ok, X = x, Y = y, Life = p.statLife, Walk = walk, Resumed = task?.Name });
        if (d.GaveUp)
            RecentEvents.Add($"BURNING at ({x},{y}) and no safe stand could be reached ({BurnReflex.MaxTries} tries; life {p.statLife}/{p.statLifeMax2}, " +
                $"{HotRisk.BurningLifePerSecond} life a second while touching Hellstone / Meteorite): get off it yourself - place blocks to stand on, " +
                "drink an Obsidian Skin Potion, or leave (move_to off the hot blocks; a Recall Potion / Magic Mirror as the last resort)"
, sticky: true);
    }

    /// <summary>The walk off the hot blocks / out of the lava: to the nearest stand that touches nothing hot and isn't
    /// over lava (water for On Fire!), building allowed (a pit lined with Hellstone is left on platforms), no digging.
    /// In lava the route is planned with the lava read as air (the planner never starts inside lava otherwise).
    /// True while it owns the controls.</summary>
    private static bool BurnWalkTick(Player p, IGameTask<GameCtx>? task, BurnDecision d)
    {
        // A walk that "arrived" in the air over its stand (a hop whose platform wasn't placed yet) and came down on the hot
        // floor again starts over from where the body is (seen in the engine on a Hellstone Brick roof under attack:
        // two "ok" walks with the body still burning, 4.5 s lost).
        bool again = false;
        if (_burnLanding)
        {
            if (p.velocity.Y != 0f && ++_burnLandTicks < 60)
            {
                ControlState.Pending = default;
                return true;
            }
            _burnLanding = false;
            if (HotRisk.TouchesBox(new Observe.GameTileGrid(p), p.position.X, p.position.Y, p.width, p.height) && Burn.Cause == BurnCause.HotBlock)
            {
                again = true;
                d = d with { Cause = BurnCause.HotBlock };
            }
            else
            {
                _burnWalkOk = true; // the next tick's decision ends the episode
                ControlState.Pending = default;
                return true;
            }
        }
        if (d.Start || again)
        {
            if (_burnWalk != null) CancelBurnWalk(p);
            var real = new Observe.GameTileGrid(p);
            var here = Standing(p, real);
            bool toWater = d.Cause == BurnCause.OnFire;
            var stands = HotRisk.SafeStands(real, here, toWater ? BurnReflex.WaterTiles : BurnStandRadius, wet: toWater);
            // Burning without a hot block seen at the stand (a corner, a slope): any stand but this one and its neighbours.
            if (d.Cause == BurnCause.HotBlock && !HotRisk.Touches(real, here, margin: true))
                stands.RemoveWhere(s => Math.Abs(s.X - here.X) <= 1 && Math.Abs(s.Y - here.Y) <= 1);
            var hotTile = HotRisk.TouchedTile(real, p.position.X, p.position.Y, p.width, p.height);
            // (A tile the body touches: its name is fair to tell.)
            string hotName = hotTile is { } ht
                ? $"{(WorldGen.InWorld(ht.X, ht.Y) && Main.tile[ht.X, ht.Y].HasTile ? Observe.TileClass.Name(Main.tile[ht.X, ht.Y].TileType) : "a hot block")} at ({ht.X},{ht.Y})"
                : "a hot block (Hellstone / Hellstone Brick / Meteorite)";
            bool spikes = hotTile is { } sp && HotRisk.IsSpike(real.Get(sp.X, sp.Y));
            string cause = d.Cause switch
            {
                BurnCause.Lava => "in lava (80 damage a touch)",
                BurnCause.OnFire => "On Fire! with water near",
                _ when spikes => $"on spikes: touching {hotName} (a hit every immunity window)",
                _ => $"Burning: touching {hotName} ({HotRisk.BurningLifePerSecond} life a second)",
            };
            // A wide hot floor (a Hellstone Brick tower's top) with something to build with: a platform under the feet,
            // one row up, is the nearest cold stand (seen in the engine: the walk toward a far stand took 5 s, -170 life).
            // Every hot-floored stand nearby gets one, so a hit that throws the body along the roof mid-walk still
            // leaves a hop right where it lands (the walk replans to the nearest member).
            // In a fight of its own (attack) the reflex only steps off when a cold stand is close: measured on a Hellstone
            // Brick roof with a Hellbat and a Demon (engine 118-burn-brick-tower-fight), the hop onto a platform was
            // interrupted by every hit and nobody shot back meanwhile: 3 deaths in 14 runs against 1 in 6 when the fight
            // just went on. Then the fight keeps the controls and the LLM is told (the give-up event).
            // The same while auto-defend has a target it can hit: taking the controls for seconds lets the attackers hit freely.
            bool fighting = d.Cause == BurnCause.HotBlock
                && (PhaseOf(task) == TaskPhase.Busy || (_scanTick == Main.GameUpdateCount && _scanView.Target != null));
            // Not on spikes: a hit every immunity window (~440 life in 17 s held on a temple spike in instance 0), so any
            // stand in BurnStandRadius beats fighting on.
            _burnSpikes = spikes;
            if (spikes) fighting = false;
            if (fighting && !(HotRisk.Nearest(stands, here) is { } close && Math.Abs(close.X - here.X) + Math.Abs(close.Y - here.Y) <= FightStepOffTiles))
                stands.Clear();
            else if (d.Cause == BurnCause.HotBlock && HeldItemLease.BuildItemCount(p) > 0
                && !(HotRisk.Nearest(stands, here) is { } near && Math.Abs(near.X - here.X) + Math.Abs(near.Y - here.Y) <= 3))
            {
                for (int hx = here.X - 6; hx <= here.X + 6; hx++)
                    for (int hy = here.Y - 2; hy <= here.Y + 2; hy++)
                    {
                        var on = new TilePoint(hx, hy);
                        if (!Pathfinder.CanStand(real, on) || !(real.Get(hx, hy + 1).Hot || real.Get(hx + 1, hy + 1).Hot)) continue;
                        var hop = new TilePoint(hx, hy - 1);
                        if (!real.Get(hop.X, hop.Y - 2).BlocksBody && !real.Get(hop.X + 1, hop.Y - 2).BlocksBody && !HotRisk.Touches(real, hop))
                            stands.Add(hop);
                    }
            }
            if (fighting && stands.Count == 0)
            {
                // Not a failed try: look again shortly (the fight may end, or a knockback may put a cold stand in reach).
                Burn.Defer(FightDeferTicks);
                if (_fightBurnNoted == 0 || Main.GameUpdateCount - _fightBurnNoted > 10 * 60)
                {
                    _fightBurnNoted = Main.GameUpdateCount;
                    Report(new { Kind = "burn_escape", Cause = d.Cause.ToString(), Goal = (object?)null, Fighting = true, Life = p.statLife, Paused = task?.Name },
                        $"BURNING in a fight: {cause} at ({here.X},{here.Y}), no cold stand within {FightStepOffTiles} tiles - the fight goes on and the reflex steps off as soon as it is over " +
                        "(or move_to off the hot blocks yourself)");
                }
                return false;
            }
            if (HotRisk.Nearest(stands, here) is not { } goal)
            {
                var no = Burn.NoWay();
                Report(new { Kind = "burn_escape", Cause = d.Cause.ToString(), Goal = (object?)null, Life = p.statLife, Paused = task?.Name },
                    $"reflex: {cause} at ({here.X},{here.Y}) - no safe stand within {BurnStandRadius} tiles");
                if (no.Ended) BurnEnded(p, task, no);
                return false;
            }
            if (!again) BurnEscapes++;
            // A task that keeps going back onto the hot blocks is stopped: three escapes in 20 s cost ~100 life.
            _burnStarts.RemoveAll(t => Main.GameUpdateCount - t > BurnLoopTicks);
            if (!again) _burnStarts.Add(Main.GameUpdateCount);
            // (Not for spikes: no walk plans onto them, a hit's knockback throws the body there; a fight must go on.)
            if (task != null && d.Cause != BurnCause.OnFire && !spikes && _burnStarts.Count >= BurnLoopTries)
            {
                _burnStarts.Clear();
                string why = $"burning: {task.Name} kept touching {hotName} ({BurnLoopTries} times in {BurnLoopTicks / 60} s, {HotRisk.BurningLifePerSecond} life a second): {HotRisk.Remedy}";
                RecentEvents.Add($"{task.Name} was stopped - {why}", sticky: true);
                TaskHost.Cancel(why);
                task = null;
            }
            _burnWalkOk = false;
            _burnLavaGrid = d.Cause == BurnCause.Lava;
            _burnWalk = new MoveToTask(goal, allowDig: false, allowBuild: true, tolerance: 0, name: "burn_escape")
            {
                GoalSet = stands, PlatformReserve = 0,
            };
            if (!again) Report(new { Kind = "burn_escape", Cause = d.Cause.ToString(), At = new { here.X, here.Y }, Hot = hotTile is { } h2 ? new { h2.X, h2.Y } : null,
                    Vel = new { X = MathF.Round(p.velocity.X, 1), Y = MathF.Round(p.velocity.Y, 1) }, Step = PathOverlayState.Follower?.CurrentStep is { } cs ? $"{cs.Kind} ({PathOverlayState.Follower.StepFrom?.X},{PathOverlayState.Follower.StepFrom?.Y})->({cs.Pos.X},{cs.Pos.Y})" : null,
                    Goal = new { goal.X, goal.Y }, Life = p.statLife, Paused = task?.Name },
                $"reflex: {cause} at ({here.X},{here.Y}) - {(toWater ? "into the water" : "stepping off")} to ({goal.X},{goal.Y})"
                + (task != null ? $" (paused {task.Name})" : ""));
        }
        if (_burnWalk == null) return false;
        // A fight began (or its enemies came into view) while the walk runs and its goal isn't close: hand back to the
        // fight (see the start rule). Seen in the engine: the hop started a moment before the attackers were targeted,
        // then took 5-11 hits without an answer.
        if (Burn.Cause == BurnCause.HotBlock && !d.Start && !_burnSpikes
            && (PhaseOf(task) == TaskPhase.Busy || (_scanTick == Main.GameUpdateCount && _scanView.Target != null)))
        {
            var g0 = new Observe.GameTileGrid(p);
            var at = Standing(p, g0);
            var goalNow = _burnWalk.Goal;
            if (Math.Abs(goalNow.X - at.X) + Math.Abs(goalNow.Y - at.Y) > FightStepOffTiles || HeldItemLease.BuildItemCount(p) > 0 && !Pathfinder.CanStand(g0, goalNow))
            {
                CancelBurnWalk(p);
                Burn.Defer(FightDeferTicks);
                ControlState.Pending = default;
                return false;
            }
        }
        var ctx = new GameCtx { Player = p, Grid = new Observe.GameTileGrid(p, lavaAsAir: _burnLavaGrid && p.lavaWet) };
        var st = _burnWalk.Tick(ctx);
        if (st == GameTaskStatus.Running) return true;
        bool arrived = st == GameTaskStatus.Succeeded;
        if (!arrived) BridgeSystem.Emit(EventNames.Reflex, new { Kind = "burn_escape_failed", Reason = _burnWalk.Reason });
        _burnWalk = null; // it cleaned up after itself
        ControlState.Pending = default;
        if (arrived)
        {
            // Judged once the body has landed (see above); the reflex keeps the controls meanwhile.
            _burnLanding = true;
            _burnLandTicks = 0;
        }
        else _burnWalkOk = false;
        return true;
    }

    private static void CancelBurnWalk(Player p)
    {
        _burnLanding = false;
        _burnWalk?.OnCancel(new GameCtx { Player = p, Grid = new Observe.GameTileGrid(p) });
        _burnWalk = null;
    }

    /// <summary>A higher reflex took over (surfacing, the emergency item): drop the walk; the next contact starts anew.</summary>
    private static void CancelBurn(Player p)
    {
        CancelBurnWalk(p);
        Burn.Reset();
        ControlState.Pending = default;
    }

    // ---- emergency item ----------------------------------------------------------------------------------------

    private static readonly EmergencyTrigger Emergency = new();
    private static UseItemTask? _emergencyUse;
    private static int _emergencyType;
    private static float _emergencyBelow = EmergencyTrigger.DefaultBelow;
    private static uint _emergencyRefusedAt;
    private static (int X, int Y, int Life) _emergencyFrom;
    private static uint _emergencyStart;
    /// <summary>Emergency items used since the game started.</summary>
    public static int EmergencyUses { get; private set; }

    /// <summary>The emergency item (set_reflexes emergency_item; null = none) and the life fraction it is used below.</summary>
    public static string? EmergencyItemName => _emergencyType > 0 ? Lang.GetItemNameValue(_emergencyType) : null;
    public static int EmergencyItemType => _emergencyType;
    public static float EmergencyBelow => _emergencyBelow;
    public static bool EmergencySpent => Emergency.Spent;

    /// <summary>set_reflexes emergency_item / emergency_below (in memory only): <paramref name="type"/> 0 = none.</summary>
    public static void SetEmergency(int type, float below)
    {
        Emergency.Reset(); // set again by the LLM: armed again
        _emergencyType = type;
        _emergencyBelow = below;
    }

    /// <summary>set_reflexes keep_buffs (in memory only): buff potions drunk again the moment their buff is gone.</summary>
    public static IReadOnlyList<int> KeepBuffTypes { get; private set; } = Array.Empty<int>();
    public static void SetKeepBuffs(IReadOnlyList<int> types) => KeepBuffTypes = types;

    private static int SlotOf(Player p, int type)
    {
        for (int i = 0; i < 50; i++)
            if (p.inventory[i] is { IsAir: false } it && it.type == type && it.stack > 0) return i;
        return -1;
    }

    /// <summary>keep_buffs: an instant drink like vanilla's Quick Buff key (no item use, so no task stops).</summary>
    private static void KeepBuffsTick(Player p)
    {
        if (KeepBuffTypes.Count == 0 || Main.GameUpdateCount % 15 != 0) return;
        var wants = KeepBuffTypes.Select(t => new KeepBuffs.Want(t, p.HasBuff(ContentSamples.ItemsByType[t].buffType), SlotOf(p, t)));
        int slot = KeepBuffs.Next(wants, !p.dead && !p.cursed && !p.CCed && p.CountBuffs() < Player.MaxBuffs);
        if (slot < 0) return;
        var it = p.inventory[slot];
        if (!Terraria.ModLoader.CombinedHooks.CanUseItem(p, it)) return;
        string name = it.Name;
        int type = it.type;
        p.AddBuff(it.buffType, it.buffTime);
        if (it.UseSound is { } sound) Terraria.Audio.SoundEngine.PlaySound(sound, p.position);
        if (it.consumable && Terraria.ModLoader.ItemLoader.ConsumeItem(it, p) && --it.stack <= 0) it.TurnToAir();
        int left = 0;
        for (int i = 0; i < 50; i++) if (p.inventory[i].type == type) left += p.inventory[i].stack;
        Report(new { Kind = "keep_buff", Item = name, Left = left }, $"reflex: drank {name} again (keep_buffs, {left} left)");
    }

    private static int EmergencySlot(Player p)
    {
        if (_emergencyType <= 0) return -1;
        for (int i = 0; i < 50; i++)
            if (p.inventory[i] is { IsAir: false } it && it.type == _emergencyType && it.stack > 0) return i;
        return -1;
    }

    /// <summary>Hits the player took (damage per tick), for the emergency's early trigger.</summary>
    private static readonly RecentHits Hits = new();

    /// <summary>The local player took <paramref name="damage"/> (CombatKit's PostHurt).</summary>
    public static void NoteHurt(int damage) => Hits.Note(Main.GameUpdateCount, damage);

    /// <summary>Could a quick-heal raise life now (no Potion Sickness, a healing potion, not cursed/stunned)?</summary>
    private static bool CanQuickHeal(Player p) =>
        p.potionDelay <= 0 && !p.HasBuff(BuffID.PotionSickness) && !p.cursed && !p.CCed && p.QuickHeal_GetItemToUse() != null;

    /// <summary>
    /// The emergency use takes the hand: every other reflex that holds an item gives it back first (auto-defend, idle
    /// fire, blind fire, an auto-pickup detour). Before, auto-defend ended on the tick after the emergency had swapped
    /// its item in, and restoring the defence's hand reselected the old item under the pressed "use": "the game didn't
    /// use Recall Potion" at 21 life in instance 0 (Basilisks, Potion Sickness on) and the next hit killed.
    /// </summary>
    private static void ReleaseHandsForEmergency(Player p)
    {
        if (Arbiter.StopDefense()) EndDefense(p);
        _idleFiring = _blindHeld = false;
        _lastUse = false;
        _loadout.Restore(p);
        _lease.Restore(p);
        AutoPickup.Interrupt(p, "the emergency item");
    }

    /// <summary>
    /// The LLM's emergency item: used (vanilla item use, like use_item) when life is below emergency_below × max after
    /// the tick's quick-heal, or when no quick-heal can help and life is within two of the biggest recent hits
    /// (<see cref="EmergencyTrigger"/>), whatever task runs. Teleporting items obey use_item's guard (never while
    /// Horrified or with Queen Bee alive: <see cref="Core.Npc.TeleportGuard"/>). A use that worked cancels the running
    /// task and plan (the player may be at home now: the LLM decides again). True while it owns the controls.
    /// Every decision (fired / skipped and why / result) goes to client.log as an "[heal] emergency" line.
    /// </summary>
    private static bool EmergencyTick(Player p, IGameTask<GameCtx>? task)
    {
        if (_emergencyUse == null)
        {
            if (_emergencyType <= 0 || p.dead) return false;
            int slot = EmergencySlot(p);
            int maxHit = Hits.MaxSince(Main.GameUpdateCount, EmergencyTrigger.HitWindowTicks);
            bool canHeal = maxHit <= 0 || CanQuickHeal(p);
            var c = Emergency.Check(p.statLife, p.statLifeMax2, _emergencyBelow, slot >= 0, maxHit, canHeal);
            if (!c.Danger)
            {
                Decisions.Clear("emergency");
                return false;
            }
            if (!c.Fire)
            {
                if (Decisions.ShouldLog("emergency", c.Skip ?? "", Main.GameUpdateCount))
                    LlmPlayerMod.Log($"[heal] emergency skipped: {c.Why}; not used: {c.Skip}");
                return false;
            }
            var item = p.inventory[slot];
            var bossesAlive = Main.npc.Where(n => n.active && Observe.EntityReader.IsBoss(n))
                .Select(n => NPCID.Search.TryGetName(n.type, out var bn) ? bn : n.TypeName).ToList();
            string? no = Core.Npc.TeleportGuard.Refusal(ItemID.Search.TryGetName(item.type, out var internalName) ? internalName : item.Name,
                item.Name, p.HasBuff(BuffID.Horrified), bossesAlive, force: false);
            if (no == null && item.potion && p.potionDelay > 0) no = $"{item.Name}: Potion Sickness for another {(p.potionDelay + 59) / 60} s";
            if (no != null)
            {
                Emergency.Used(false, refused: true);
                LlmPlayerMod.Log($"[heal] emergency refused: {c.Why}; {no}");
                if (_emergencyRefusedAt == 0 || Main.GameUpdateCount - _emergencyRefusedAt > 30 * 60)
                {
                    _emergencyRefusedAt = Main.GameUpdateCount;
                    Report(new { Kind = "emergency_item", Item = item.Name, Ok = false, Reason = no, Life = p.statLife },
                        $"reflex: life {p.statLife}/{p.statLifeMax2} is below the emergency threshold but the emergency item was not used: {no}");
                }
                return false;
            }
            var (x, y) = StateReader.StandingTile(p);
            _emergencyFrom = (x, y, p.statLife);
            _emergencyStart = Main.GameUpdateCount;
            if (Burn.Active || _burnWalk != null) CancelBurn(p);
            ReleaseHandsForEmergency(p);
            slot = EmergencySlot(p); // the restores may have moved it
            if (slot < 0) return false;
            LlmPlayerMod.Log($"[heal] emergency fired: {c.Why}; using {item.Name} (slot {slot}, holding {p.HeldItem?.Name ?? "nothing"}, " +
                             $"itemAnimation {p.itemAnimation}, itemTime {p.itemTime}" + (task != null ? $", paused {task.Name}" : "") + ")");
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "emergency_item_start", Item = item.Name, Life = p.statLife, Why = c.Why });
            _emergencyUse = new UseItemTask(p, slot, null);
        }
        var ctx = GameCtx.ForLocalPlayer();
        var st = _emergencyUse.Tick(ctx);
        if (st == GameTaskStatus.Running) return true;
        bool ok = st == GameTaskStatus.Succeeded;
        string name = Lang.GetItemNameValue(_emergencyType);
        string? why = _emergencyUse.Reason;
        _emergencyUse = null;
        Emergency.Used(ok);
        ControlState.Pending = default;
        var (nx, ny) = StateReader.StandingTile(p);
        uint took = Main.GameUpdateCount - _emergencyStart;
        if (ok)
        {
            EmergencyUses++;
            LlmPlayerMod.Log($"[heal] emergency used {name} in {took} ticks at {_emergencyFrom.Life} life: ({_emergencyFrom.X},{_emergencyFrom.Y}) -> ({nx},{ny}), {p.statLife} life now");
            // Wherever the player is now, the old task's plan no longer fits: the LLM decides again.
            string? cancelled = task?.Name;
            PlanRunner.Stop("emergency_item");
            TaskHost.Cancel("emergency_item");
            Report(new { Kind = "emergency_item", Item = name, Ok = true, LifeBefore = _emergencyFrom.Life, Life = p.statLife,
                    From = new { _emergencyFrom.X, _emergencyFrom.Y }, To = new { X = nx, Y = ny }, Cancelled = cancelled },
                $"reflex: EMERGENCY - used {name} at {_emergencyFrom.Life}/{p.statLifeMax2} life at ({_emergencyFrom.X},{_emergencyFrom.Y}); now at ({nx},{ny})"
                + (cancelled != null ? $" (cancelled {cancelled})" : "") + "; not used again until life is back above the threshold");
            RecentEvents.Add($"emergency item {name} was used at ({_emergencyFrom.X},{_emergencyFrom.Y}) with {_emergencyFrom.Life} life: decide again from ({nx},{ny})", sticky: true);
        }
        else
        {
            LlmPlayerMod.Log($"[heal] emergency FAILED after {took} ticks: {name}: {why} (life {p.statLife}/{p.statLifeMax2}; holding {p.HeldItem?.Name ?? "nothing"} " +
                             $"in slot {p.selectedItem}, itemAnimation {p.itemAnimation}, itemTime {p.itemTime}, releaseUseItem {p.releaseUseItem}, " +
                             $"cursed {p.cursed}, stunned {p.CCed}, noItems {p.noItems}); retrying in {EmergencyTrigger.FailRetryTicks} ticks");
            Report(new { Kind = "emergency_item", Item = name, Ok = false, Reason = why, Life = p.statLife },
                $"reflex: the emergency item {name} could not be used ({why}); retrying in {EmergencyTrigger.FailRetryTicks} ticks");
        }
        return true;
    }

    /// <summary>Ticks of lava immunity left: the Obsidian Skin buff's time, <see cref="int.MaxValue"/> when the
    /// immunity has no clock (not from that buff), 0 without immunity.</summary>
    public static int LavaImmuneTicks(Player p)
    {
        if (!p.lavaImmune) return 0;
        int i = p.FindBuffIndex(BuffID.ObsidianSkin);
        return i >= 0 ? Math.Max(0, p.buffTime[i]) : int.MaxValue;
    }

    /// <summary>In lava and it matters: not immune, or the immunity is about to end (<see cref="LavaDive.MustLeave"/>).
    /// Lava-immune with time on the buff, being in lava is no emergency for the hook or the fall rescue.</summary>
    private static bool LavaEmergency(Player p) =>
        p.lavaWet && (!p.lavaImmune || LavaDive.MustLeave(true, true, LavaImmuneTicks(p), LavaDepth(p)));

    /// <summary>Rows of lava over the head right now (0 when the head is out).</summary>
    private static int LavaDepth(Player p)
    {
        if (!p.lavaWet) return 0;
        var g = new Observe.GameTileGrid(p);
        return LavaDive.Depth(g, Standing(p, g));
    }

    /// <summary>The lava hazard reflexes stand down: immune with time to spare, and the task works in lava
    /// (<see cref="LavaDive.StandDown"/>).</summary>
    private static bool LavaStandDown(Player p, IGameTask<GameCtx>? task) =>
        p.lavaImmune && LavaDive.StandDown(true, LavaImmuneTicks(p), LavaDepth(p), task?.Name);

    private static readonly LavaClimbOut Climb = new();
    private static HeldItemLease _climbLease = new();
    private static uint _climbDirTick;
    private static int _climbDir;
    /// <summary>Lava climb-outs started / ended standing out of the lava, since the game started.</summary>
    public static int LavaClimbs => Climb.Started;
    public static int LavaClimbsOk { get; private set; }

    /// <summary><see cref="LavaClimbOut"/> with the game's inputs. True while it owns the controls.</summary>
    private static bool LavaClimbTick(Player p, IGameTask<GameCtx>? task)
    {
        bool inLava = p.lavaWet && LavaEmergency(p);
        bool immune = p.lavaImmune && !LavaEmergency(p) && !Climb.Active;
        bool other = Rescue.State != GrappleRescue.Phase.Idle || _burnWalk != null || _burnLanding || p.grappling[0] >= 0 || p.dead;
        if (!inLava && !Climb.Active) return false;
        var (fx, fy) = StateReader.StandingTile(p);
        int cx = (int)Math.Floor(p.Center.X / 16f), below = (int)Math.Floor((p.position.Y + p.height) / 16f);
        bool placeable = WorldGen.InWorld(cx, below) && Main.tile[cx, below] is var t && (!t.HasTile || !Main.tileSolid[t.TileType] && Main.tileCut[t.TileType])
            && t.LiquidAmount == 0;
        int slot = HeldItemLease.BuildItem(p);
        // Which way: a dry stand nearby (the same search as the burn walk, farther), else under a hook target so it comes
        // in reach; worked out every half second.
        if (Main.GameUpdateCount - _climbDirTick >= 30 || !Climb.Active)
        {
            _climbDirTick = Main.GameUpdateCount;
            var g = new Observe.GameTileGrid(p);
            var here = Standing(p, g);
            _climbDir = 0;
            var stands = HotRisk.SafeStands(g, here, 2 * BurnStandRadius, wet: false);
            stands.RemoveWhere(st => st.Y < here.Y - LavaClimbOut.ReachRows); // out of a jump's reach from the pool: no shore
            if (HotRisk.Nearest(stands, here) is { } shore)
                _climbDir = Math.Abs(shore.X - here.X) <= 0 ? 0 : Math.Sign(shore.X - here.X);
            else if (HasHook(p) && GrappleRescue.ChooseTarget(g, p.Center.X / 16f, p.Center.Y / 16f, 2 * HookReachTiles) is { } aim
                && Math.Abs(aim.X + 0.5f - p.Center.X / 16f) > 2f)
                _climbDir = Math.Sign(aim.X + 0.5f - p.Center.X / 16f);
        }
        bool wasActive = Climb.Active;
        var st = Climb.Tick(new LavaClimbInputs(inLava, immune, other, p.velocity.Y == 0f, p.velocity.Y / 16f, placeable, slot >= 0, _climbDir));
        if (!wasActive && Climb.Active)
            Report(new { Kind = "lava_climb", X = fx, Y = fy, Life = p.statLife, Dir = _climbDir, Blocks = slot >= 0, Paused = task?.Name },
                $"reflex: in lava at ({fx},{fy}) - swimming up" + (_climbDir != 0 ? $" toward the {(_climbDir < 0 ? "left" : "right")}" : "")
                + (slot >= 0 ? " and placing a block to stand on out of the lava" : " (no block to stand on)") + (task != null ? $" (paused {task.Name})" : ""));
        if (!st.Active)
        {
            if (wasActive)
            {
                _climbLease.Restore(p);
                if (st.Done) LavaClimbsOk++;
                BridgeSystem.Emit(EventNames.Reflex, new { Kind = "lava_climb_end", Ok = st.Done, X = fx, Y = fy, Life = p.statLife });
            }
            return false;
        }
        var intent = new ControlIntent { Left = st.Dir < 0, Right = st.Dir > 0, Jump = st.Jump };
        if (st.Place && slot >= 0 && _climbLease.Hold(p, slot))
            intent = intent with { UseItem = true, CursorTile = new TilePoint(cx, below) };
        ControlState.Pending = intent;
        return true;
    }

    private static MoveToTask? _lavaEscape;
    private static bool _lavaLeaving;
    private static int _lavaEscapeTicks, _lavaEscapeRetry, _lavaEscapeFails;
    /// <summary>Lava escapes started / that reached dry ground since the game started.</summary>
    public static int LavaEscapes { get; private set; }
    public static int LavaEscapesSucceeded { get; private set; }

    /// <summary>In lava with lava immunity (Obsidian Skin): a walk to the nearest dry stand (<see cref="LavaEscape"/>),
    /// planned with the lava read as air: wade along the bottom and jump out onto a shore or ledge, or dig a stair
    /// through the bank (the pickaxe works in lava; nothing can be built in it). It stands down while a task that
    /// works in lava runs and the buff has time left (<see cref="LavaDive"/>); with the buff about to end it runs
    /// over every task and stops a task that works in lava, with the reason. True while it owns the controls; a paused
    /// task resumes once the player stands on dry ground.</summary>
    private static bool LavaEscapeTick(Player p, IGameTask<GameCtx>? task, TaskPhase phase)
    {
        if (_lavaEscapeRetry > 0) _lavaEscapeRetry--;
        bool inLava = p.lavaWet && p.lavaImmune;
        if (_lavaEscape == null)
        {
            if (!inLava || _lavaEscapeRetry > 0) return false;
            int left = LavaImmuneTicks(p), depth = LavaDepth(p);
            bool leaving = LavaDive.MustLeave(true, true, left, depth);
            if (!leaving && (phase == TaskPhase.Busy || LavaDive.StandDown(true, left, depth, task?.Name))) return false;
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
            _lavaLeaving = leaving;
            string secs = left == int.MaxValue ? "" : $" ({left / 60} s of lava immunity left)";
            if (leaving && LavaDive.WorksInLava(task?.Name))
            {
                string why = $"lava immunity ends in {left / 60} s: left the lava (drink another Obsidian Skin Potion to go on in the lava)";
                RecentEvents.Add($"{task!.Name} was stopped - {why}", sticky: true);
                TaskHost.Cancel(why);
                task = null;
            }
            // No building: vanilla never places a block into lava (checked in the engine). The goal is any dry stand
            // the walk reaches (GoalSet), by wading and jumping, or by digging a stair through the bank.
            _lavaEscape = new MoveToTask(goal, allowDig: true, allowBuild: true, tolerance: 0, name: "lava_escape")
            {
                GoalSet = stands, EscapeBreath = true, PlatformReserve = 0,
            };
            Report(new { Kind = "lava_escape", Goal = new { goal.X, goal.Y }, Leaving = leaving, SecondsLeft = left == int.MaxValue ? (int?)null : left / 60, Paused = task?.Name },
                leaving ? $"reflex: lava immunity is about to end{secs} - leaving the lava at ({body.X},{body.Y}) toward ({goal.X},{goal.Y})"
                    : $"reflex: in the lava at ({body.X},{body.Y}) - wading out toward ({goal.X},{goal.Y}){secs}");
        }
        var ctx = new GameCtx { Player = p, Grid = new Observe.GameTileGrid(p, lavaAsAir: true) };
        bool timedOut = ++_lavaEscapeTicks > LavaEscape.MaxTicks;
        var st = timedOut ? GameTaskStatus.Failed : _lavaEscape.Tick(ctx);
        if (st == GameTaskStatus.Running) return true;
        if (timedOut) _lavaEscape.OnCancel(ctx);
        bool ok = st == GameTaskStatus.Succeeded;
        if (ok) { LavaEscapesSucceeded++; _lavaEscapeFails = 0; }
        else
        {
            // No loop of walks that fail the same way: after three, one clear message and a long pause between tries.
            _lavaEscapeFails++;
            _lavaEscapeRetry = _lavaEscapeFails >= 3 ? 15 * 60 : LavaEscape.RetryTicks;
        }
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "lava_escape_end", Ok = ok, Reason = _lavaEscape.Reason });
        if (!ok && _lavaEscapeFails == 3 && !_lavaLeaving)
        {
            int left = LavaImmuneTicks(p);
            RecentEvents.Add($"in lava and no way out found after 3 tries ({_lavaEscape.Reason}){(left == int.MaxValue ? "" : $"; {left / 60} s of lava immunity left")}: " +
                "dig out yourself (mine_area a stair up through the bank: digging works in lava, building doesn't), drink another Obsidian Skin Potion in time, or leave (Recall Potion / Magic Mirror)", sticky: true);
        }
        if (!ok && _lavaLeaving)
            RecentEvents.Add($"IN LAVA with the immunity about to end and no way out found ({_lavaEscape.Reason}): drink an Obsidian Skin Potion or leave (Recall Potion / Magic Mirror) now", sticky: true);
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

    /// <summary>Surfacing ping-pong per task (<see cref="SurfaceLoopGuard"/>).</summary>
    private static readonly SurfaceLoopGuard SurfaceLoop = new();
    /// <summary>Lava ping-pong per task (<see cref="LavaLoopGuard"/>).</summary>
    private static readonly LavaLoopGuard LavaLoop = new();

    private static void EndSurfacing(Player p)
    {
        SurfaceLoop.OnSurfaceEnd(clean: !HeadInLiquid(p) && p.velocity.Y == 0f, Main.GameUpdateCount);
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
        SurfaceLoop.Reset();
        CombatKit.FutileShots.Clear();
        _lastTask = null;
        _fleeing = false;
        CancelEscape();
        Rescue.Reset();
        RescueChoice.Reset();
        _ropeCatchCol = null;
        if (_lavaEscape != null && Main.LocalPlayer is { active: true }) _lavaEscape.OnCancel(GameCtx.ForLocalPlayer());
        _lavaEscape = null;
        _lavaEscapeRetry = 0;
        if (_burnWalk != null && Main.LocalPlayer is { active: true } bp) CancelBurnWalk(bp);
        _burnWalk = null;
        Burn.Reset();
        if (Climb.Active && p != null) _climbLease.Restore(p);
        Climb.Reset();
        _climbLease = new HeldItemLease();
        RimLoop.Reset();
        _rimStarted = _rimHolding = false;
        if (_emergencyUse != null && Main.LocalPlayer is { active: true }) _emergencyUse.OnCancel(GameCtx.ForLocalPlayer());
        _emergencyUse = null;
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
        bool drank = p.potionDelay > delayBefore || p.statLife > before;
        if (drank) PotionsUsed++;
        Decisions.Clear("heal");
        LlmPlayerMod.Log(drank
            ? $"[heal] quick-heal fired: {potion} at {before}/{p.statLifeMax2} -> {p.statLife} (threshold {HealThreshold:0.##}; Potion Sickness {(p.potionDelay + 59) / 60} s)"
            : $"[heal] quick-heal fired but nothing was drunk: {potion} at {before}/{p.statLifeMax2} (cursed {p.cursed}, stunned {p.CCed}, potionDelay {p.potionDelay})");
        Report(new { Kind = "quick_heal", Item = potion, LifeBefore = before, Life = p.statLife, LifeMax = p.statLifeMax2, Ok = drank },
            drank ? $"reflex: quick-heal with {potion} ({before} -> {p.statLife} life)"
                  : $"reflex: quick-heal with {potion} did nothing ({before} life; cursed or stunned?)");
    }

    /// <summary>Client-log lines of heal/emergency decisions (one per change, repeats every 10 s): the next death shows
    /// in client.log whether the heal or the emergency item fired, and if not, why.</summary>
    private static readonly DecisionThrottle Decisions = new();

    /// <summary>Life is below the quick-heal threshold and no heal was drunk this tick: log why (rate-limited).</summary>
    private static void LogHealSkip(Player p, bool low, float healAt)
    {
        if (!low)
        {
            Decisions.Clear("heal");
            return;
        }
        string kind, why;
        if (p.potionDelay > 0 || p.HasBuff(BuffID.PotionSickness)) (kind, why) = ("sick", $"Potion Sickness ({(p.potionDelay + 59) / 60} s left)");
        else if (p.QuickHeal_GetItemToUse() == null) (kind, why) = ("none", "no healing potion in the inventory");
        else if (p.cursed || p.CCed) (kind, why) = ("cc", $"cursed {p.cursed} / stunned {p.CCed}: vanilla quick-heal can't drink");
        else return; // the arbiter's retry gap: the next try is a few ticks away
        if (Decisions.ShouldLog("heal", kind, Main.GameUpdateCount))
            LlmPlayerMod.Log($"[heal] quick-heal skipped at {p.statLife}/{p.statLifeMax2} (threshold {healAt:0.##}): {why}");
    }

    private static void Report(object payload, string recent)
    {
        BridgeSystem.Emit(EventNames.Reflex, payload);
        RecentEvents.Add(recent);
    }
}
