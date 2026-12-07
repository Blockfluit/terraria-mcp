using LlmPlayer.Core.Nav;
using LlmPlayer.Tasks;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Nav;

/// <summary>
/// The player's real movement abilities for the pathfinder. Jump limits come from <see cref="JumpModel"/>, which
/// simulates vanilla's jump with the player's current <c>Player.jumpSpeed</c> / <c>Player.jumpHeight</c> (statics
/// the local player's UpdateJumpHeight sets each update: balloons, frog legs, wereform, sticky, dazed…),
/// <c>gravity</c> and run constants, assuming a standing start and worst-case obstacles. Never more optimistic
/// than reality:
/// <list type="bullet">
/// <item>Wet, mounted or with reversed gravity, those statics describe a different movement mode (water: 6.01 x30),
/// so the vanilla dry values are used, and never anything better than measured.</item>
/// <item>Extra jumps (bottles), wings and rocket boots are ignored; run boots too (maxRunSpeed only).</item>
/// <item>SafeFallTiles = 25 + extraFall (vanilla's damage threshold, measured) - 1 margin (<see cref="FallBreak"/>), or
/// <see cref="FallBreak.ExtraJumpSafeFall"/> with an extra jump ready (the fall-break reflex jumps before landing);
/// NoFallDamage = noFallDmg or wings equipped (vanilla skips fall damage for both). RopeCount = rope items (RopeDown).
/// Hook = the equipped grappling hook's reach and speeds (<see cref="HookGear"/>).</item>
/// <item>Breath: MaxSubmergedSteps from breathMax × breathCDMax (<see cref="BreathMath"/>; Breathing Reed / Diving
/// Gear raise breathCDMax); WaterBreathing = gills or merfolk (no breath loss at all).</item>
/// <item>CanSwim (<see cref="CanSwim"/>): without it the pathfinder treats water like vanilla does for a player
/// without Flippers (sink, walk along the bottom, jump off it).</item>
/// <item>Water walking (<see cref="WaterWalkState"/>): WaterWalk from waterWalk / waterWalk2, LavaWalk only with
/// waterWalk and lava immunity, WaterWalkTicks = the potion buff's time left (unlimited from gear).</item>
/// </list>
/// </summary>
public static class ProfileBuilder
{
    // Per physics (dry with wings / wet without them ...): the winged jump table takes ~40 ms to build.
    private static readonly Dictionary<PlayerPhysics, MovementProfile> _cachedJumps = new();

    /// <param name="flyWet">Keep wings / rocket boots with the body in water (they work there too). Combat only: the
    /// planner stays pessimistic, as flight from water starts at half speed.</param>
    public static PlayerPhysics Physics(Player p, bool flyWet = false)
    {
        var vanilla = PlayerPhysics.Vanilla;
        bool special = p.wet || p.mount.Active || p.gravDir != 1f;
        float jumpSpeed = Player.jumpSpeed, gravity = p.gravity;
        int jumpHeight = Player.jumpHeight;
        if (special || gravity <= 0f)
        {
            jumpSpeed = Math.Min(jumpSpeed, vanilla.JumpSpeed);
            jumpHeight = Math.Min(jumpHeight, vanilla.JumpHeight);
            gravity = Math.Max(gravity, vanilla.Gravity);
        }
        return new PlayerPhysics(
            JumpSpeed: jumpSpeed,
            JumpHeight: Math.Max(0, jumpHeight),
            Gravity: gravity,
            MaxFallSpeed: special ? Math.Max(p.maxFallSpeed, vanilla.MaxFallSpeed) : Math.Max(p.maxFallSpeed, 1f),
            MaxRunSpeed: Math.Max(p.maxRunSpeed, 0.5f),
            RunAcceleration: Math.Max(p.runAcceleration, 0.01f),
            RunSlowdown: Math.Max(p.runSlowdown, 0.01f),
            Flight: special && !(flyWet && WetFlier(p)) ? null : Flight(p));
    }

    private static bool WetFlier(Player p) =>
        p.wet && !p.mount.Active && p.gravDir == 1f && (p.wingTimeMax > 0 && p.wingsLogic > 0 || p.rocketBoots > 0);

    /// <summary>
    /// Wings, rocket boots and run boots (<see cref="FlightStats"/>, measured in the engine): wingTimeMax already holds
    /// the boots' bonus with wings; rocket boots alone fly rocketTimeMax × 10 ticks. The wings' air speed is their
    /// <c>ArmorIDs.Wing.Sets.Stats</c> override (Angel/Demon 6.25, Frozen 6.75, Leaf 7.5; none for Fledgling), or the
    /// boots' sprint speed if higher. Null with nothing of that (plain jumping and running).
    /// </summary>
    public static FlightStats? Flight(Player p)
    {
        bool wings = p.wingTimeMax > 0 && p.wingsLogic > 0;
        int rocket = !wings && p.rocketBoots > 0 ? p.rocketTimeMax * FlightStats.RocketTicksPerUnit : 0;
        float sprint = Math.Max(p.accRunSpeed, p.maxRunSpeed);
        if (!wings && rocket == 0 && sprint <= p.maxRunSpeed) return null;
        float air = p.maxRunSpeed, accelMult = 1f;
        int wingTicks = wings ? p.wingTimeMax : 0;
        if (wings)
        {
            air = sprint;
            var stats = ArmorIDs.Wing.Sets.Stats;
            if (p.wingsLogic < stats.Length)
            {
                var ws = stats[p.wingsLogic];
                // Seen in the engine: wingTimeMax read between updates lacks the boots' bonus that wingTime gets.
                if (p.rocketBoots > 0 && ws.FlyTime > 0)
                    wingTicks = Math.Max(wingTicks, ws.FlyTime + p.rocketTimeMax * FlightStats.RocketWingBonusPerUnit);
                if (ws.AccRunSpeedOverride > 0f) air = Math.Max(air, ws.AccRunSpeedOverride);
                if (ws.AccRunAccelerationMult > 0f) accelMult = ws.AccRunAccelerationMult;
            }
        }
        return new FlightStats(wingTicks, rocket, air, sprint,
            FlightStats.SprintAccelFactor * p.runAcceleration * accelMult, Glide: wings);
    }

    /// <summary>The flight left now (<see cref="FlightNow"/>): wing time, rocket time (boots without wings, 10 ticks a
    /// unit) and whether the rockets are armed (<paramref name="rocketArmed"/>: the caller tracks a released jump key in
    /// the air). Null when the player can't fly.</summary>
    public static FlightNow? FlightLeft(Player p, bool rocketArmed)
    {
        bool wings = p.wingTimeMax > 0 && p.wingsLogic > 0;
        if (!wings && p.rocketBoots <= 0) return null;
        return new FlightNow(wings ? p.wingTime : 0f, wings ? 0 : p.rocketTime * FlightStats.RocketTicksPerUnit, rocketArmed);
    }

    /// <param name="platformReserve">Platforms the plan may not use (<see cref="Core.Build.BuildReserve.Budget"/>);
    /// 0 = everything.</param>
    /// <param name="buildOnly">Build with nothing but these items (build_platforms with an item: its walk bridges with that
    /// item, so the row it walks along ends up made of it): their count, and whether they are platforms. Replaces the
    /// platform/block budget.</param>
    public static MovementProfile From(Player p, bool allowDig = true, bool allowBuild = true, int platformReserve = 0,
        (int Count, bool Platforms)? buildOnly = null)
    {
        var phys = Physics(p);
        var ww = WaterWalkState(p);
        if (!_cachedJumps.TryGetValue(phys, out var jumps))
        {
            if (_cachedJumps.Count > 16) _cachedJumps.Clear();
            _cachedJumps[phys] = jumps = JumpModel.Apply(new MovementProfile(), phys);
        }
        return jumps with
        {
            // Vanilla: 25 + extraFall rows free (FallBreak); with an extra jump ready the fall-break reflex resets the fall
            // just above any floor in view (Tasks.FallBreakReflex).
            SafeFallTiles = ExtraJumpReady(p) ? Math.Max(FallBreak.ExtraJumpSafeFall, FallBreak.SafeFallRows(p.extraFall)) : FallBreak.SafeFallRows(p.extraFall),
            NoFallDamage = p.noFallDmg || p.equippedWings != null,
            ExtraJump = ExtraJumpReady(p),
            RopeCount = allowBuild ? HeldItemLease.RopeCount(p) : 0,
            // The equipped grappling hook (hook moves: only single-latch hooks, see HookGear).
            Hook = HookGear.Equipped(p),
            PickPower = allowDig ? HeldItemLease.PickPower(p) : 0,
            CanChopCactus = allowDig && ChopTreeTask.BestAxe(p) >= 0,
            // How far the axe really reaches (tileBoost: -1 for Copper/Tin), so planned cuts are ones it can make.
            CutReach = Tasks.ToolReach.Of(p, ChopTreeTask.BestAxe(p)),
            BuildItemCount = !allowBuild ? 0
                : buildOnly is { } only ? only.Count
                : Core.Build.BuildReserve.Budget(HeldItemLease.PlatformCount(p), HeldItemLease.BlockCount(p), platformReserve, released: platformReserve <= 0),
            BuildPlatformCount = !allowBuild ? 0
                : buildOnly is { } o ? (o.Platforms ? o.Count : 0)
                : Core.Build.BuildReserve.PlatformBudget(HeldItemLease.PlatformCount(p), platformReserve, released: platformReserve <= 0),
            MaxSubmergedSteps = BreathMath.MaxSubmergedSteps(p.breathMax, p.breathCDMax),
            BreathUsedSteps = BreathMath.UsedSteps(p.breath, p.breathMax, p.breathCDMax),
            WaterBreathing = Tasks.Reflexes.CanBreatheInLiquid(p),
            CanSwim = CanSwim(p),
            WaterWalk = ww.Water,
            LavaWalk = ww.Lava,
            WaterWalkTicks = ww.Ticks,
            MaxRunSpeed = phys.MaxRunSpeed,
        };
    }

    /// <summary>An extra jump (bottles, Fart in a Jar …) is ready now (vanilla <c>AnyExtraJumpUsable</c>), on a normal
    /// body (not mounted, normal gravity).</summary>
    public static bool ExtraJumpReady(Player p) => !p.mount.Active && p.gravDir == 1f && p.AnyExtraJumpUsable();

    /// <summary>
    /// Water walking (wiki "Water Walking Potion", "Water Walking Boots"): vanilla's <c>waterWalk</c> (the potion's
    /// buff, Lava Waders and their upgrades) walks on water, honey and lava, <c>waterWalk2</c> (Water Walking Boots,
    /// Obsidian Water Walking Boots) on water and honey. Lava only counts with <c>lavaImmune</c> (a slip or the buff
    /// running out would be deadly). Ticks: the Water Walking buff's time left when it is the only possible source
    /// (no waterWalk2 from boots); with waterWalk but the buff gone, it comes from gear: unlimited. With both the buff
    /// and waterWalk gear the buff time is used (conservative: the buff can't be told apart from the gear).
    /// </summary>
    public static (bool Water, bool Lava, int Ticks) WaterWalkState(Player p)
    {
        bool water = p.waterWalk || p.waterWalk2;
        if (!water) return (false, false, int.MaxValue);
        bool lava = p.waterWalk && p.lavaImmune;
        int ticks = int.MaxValue;
        if (!p.waterWalk2)
        {
            int idx = p.FindBuffIndex(BuffID.WaterWalking);
            if (idx >= 0) ticks = Math.Max(0, p.buffTime[idx]);
        }
        return (true, lava, ticks);
    }

    /// <summary>
    /// The player can swim up through liquid (wiki "Swimming"): Flippers and their upgrades, Diving Gear / Arctic
    /// Diving Gear and the Flipper Potion all set <c>accFlipper</c>; Neptune's Shell's merfolk form; the Inner Tube;
    /// the Hardy Saddle's turtle mount. Wings and rocket boots work under water too. Everything else only sinks
    /// and jumps off the bottom.
    /// </summary>
    public static bool CanSwim(Player p) =>
        p.accFlipper || p.HasBuff(BuffID.Flipper) || p.merman || p.hasFloatingTube
        || (p.mount.Active && p.mount.Type == MountID.Turtle)
        || p.equippedWings != null || p.wingTimeMax > 0 || p.rocketBoots > 0;
}
