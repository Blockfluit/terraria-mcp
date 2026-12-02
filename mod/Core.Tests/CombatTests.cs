using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class TargetRulesTests
{
    private static NpcTraits Zombie(int id = 1, float x = 0, float y = 0) =>
        new(id, Friendly: false, TownNpc: false, Critter: false, DontTakeDamage: false, Immortal: false, LifeMax: 45, X: x, Y: y);

    [Fact]
    public void HostileNpc_IsAttackable() => Assert.Equal(TargetVerdict.Ok, TargetRules.Check(Zombie()));

    [Fact]
    public void TownNpc_Refused() => Assert.Equal(TargetVerdict.TownNpc, TargetRules.Check(Zombie() with { TownNpc = true, Friendly = true }));

    [Fact]
    public void Critter_Refused() => Assert.Equal(TargetVerdict.Critter, TargetRules.Check(Zombie() with { Critter = true }));

    [Fact]
    public void FriendlyNonTown_Refused() => Assert.Equal(TargetVerdict.Friendly, TargetRules.Check(Zombie() with { Friendly = true }));

    [Fact]
    public void Invulnerable_Refused()
    {
        Assert.Equal(TargetVerdict.Invulnerable, TargetRules.Check(Zombie() with { DontTakeDamage = true }));
        Assert.Equal(TargetVerdict.Invulnerable, TargetRules.Check(Zombie() with { Immortal = true }));
    }

    [Fact]
    public void TinyLifeMax_IsNotATarget() => Assert.Equal(TargetVerdict.Invulnerable, TargetRules.Check(Zombie() with { LifeMax = 5 }));

    [Fact]
    public void TownCheckWinsOverCritter() =>
        Assert.Equal(TargetVerdict.TownNpc, TargetRules.Check(Zombie() with { TownNpc = true, Critter = true }));

    [Fact]
    public void PickNearest_SkipsNonAttackableAndOutOfRange()
    {
        var npcs = new[]
        {
            Zombie(1, 3, 0) with { TownNpc = true },  // nearest but town
            Zombie(2, 0, 2) with { Critter = true },  // critter
            Zombie(3, 6, 0),
            Zombie(4, -5, 0),                          // nearest hostile
            Zombie(5, 50, 0),
        };
        Assert.Equal(4, TargetRules.PickNearest(npcs, 0, 0, maxRange: 20)?.Id);
        Assert.Null(TargetRules.PickNearest(npcs, 0, 0, maxRange: 4));
        Assert.Null(TargetRules.PickNearest(Array.Empty<NpcTraits>(), 0, 0, 20));
    }

    [Fact]
    public void PickFirst_ShooterCountsNearer_RangeStaysReal()
    {
        var npcs = new[] { Zombie(1, 6, 0), Zombie(2, 15, 0), Zombie(3, 30, 0) };
        // 2 is a shooter worth 12 tiles: 15 - 12 = 3 beats the walker at 6.
        float Bonus(int id) => id is 2 or 3 ? 12f : 0f;
        Assert.Equal(2, TargetRules.PickFirst(npcs, 0, 0, 40, Bonus)?.Id);
        // Out of range stays out, however big the bonus.
        Assert.Equal(1, TargetRules.PickFirst(npcs, 0, 0, 10, id => id == 1 ? 0f : 100f)?.Id);
        Assert.Equal(1, TargetRules.PickFirst(npcs, 0, 0, 40, null)?.Id);
    }
}

public class WeaponScoringTests
{
    private static WeaponCandidate Sword(int slot, int damage, int anim) =>
        new(slot, damage, UseTime: anim, UseAnimation: anim, ReuseDelay: 0, CritChance: 4, AutoReuse: true, Channel: false,
            WeaponStyle.Melee, ShootSpeed: 0, ReachTiles: 3, Usable: true);

    private static WeaponCandidate Bow(int slot, int damage, int useTime, bool usable = true) =>
        new(slot, damage, useTime, useTime, 0, 4, AutoReuse: false, Channel: false, WeaponStyle.Ranged, 7f, 15f, usable);

    [Fact]
    public void Dps_UsesDamageCritAndRate()
    {
        // 10 dmg, 4% crit, swing every 20 ticks → 10 * 1.04 * 3 = 31.2
        Assert.Equal(31.2, WeaponScoring.Dps(Sword(0, 10, 20)), 3);
    }

    [Fact]
    public void Dps_NonAutoReuseNeedsOneReleaseTick()
    {
        // 25 ticks + 1 release tick → 10*1.04*60/26
        Assert.Equal(10 * 1.04 * 60 / 26, WeaponScoring.Dps(Bow(0, 10, 25)), 3);
    }

    [Fact]
    public void Dps_BurstWeaponsCountShotsPerAnimation()
    {
        // useAnimation 12, useTime 4 → 3 shots per 12-tick animation (+ reuseDelay 10)
        var burst = Bow(0, 10, 4) with { UseAnimation = 12, ReuseDelay = 10, AutoReuse = true, CritChance = 0 };
        Assert.Equal(10 * 3 * 60 / 22.0, WeaponScoring.Dps(burst), 3);
    }

    [Fact]
    public void Best_PicksHighestDpsAmongUsable()
    {
        var weapons = new[] { Sword(0, 8, 25), Bow(1, 30, 20, usable: false), Bow(2, 12, 15), Sword(3, 9, 25) };
        Assert.Equal(2, WeaponScoring.Best(weapons)?.Slot);
    }

    [Fact]
    public void Best_IgnoresZeroDamage_AndReturnsNullWhenNothingUsable()
    {
        Assert.Null(WeaponScoring.Best(new[] { Sword(0, 0, 20), Bow(1, 20, 20, usable: false) }));
    }

    [Fact]
    public void Best_PrefersABowOverAShortswordOfSimilarDps()
    {
        // Copper Shortsword: 6 dmg, 12-tick animation, 2.5-tile reach; Copper Bow + Wooden Arrow: 11 dmg, 27 ticks.
        var shortsword = new WeaponCandidate(0, 6, 12, 12, 0, 4, AutoReuse: false, Channel: false, WeaponStyle.Melee, 0f, 2.5f, true);
        var bow = new WeaponCandidate(1, 11, 27, 27, 0, 4, AutoReuse: false, Channel: false, WeaponStyle.Ranged, 7f, 15f, true);
        Assert.True(WeaponScoring.Dps(shortsword) > WeaponScoring.Dps(bow) * 0.9);
        Assert.Equal(1, WeaponScoring.Best(new[] { shortsword, bow })?.Slot);
        // A much stronger sword still wins.
        var broadsword = shortsword with { Slot = 2, Damage = 20, ReachTiles = 3.5f };
        Assert.Equal(2, WeaponScoring.Best(new[] { broadsword, bow })?.Slot);
    }

    [Fact]
    public void Best_AccountsForTargetDefense()
    {
        // Iron Bow + Wooden Arrow (13 per shot, 27 ticks) vs Wand of Sparking (8, autoReuse ~ fast): against the Eye of
        // Cthulhu's 12 defense the bow must win.
        var bow = new WeaponCandidate(0, 13, 27, 27, 0, 4, AutoReuse: true, Channel: false, WeaponStyle.Ranged, 7f, 15f, true);
        var wand = new WeaponCandidate(1, 8, 12, 12, 0, 4, AutoReuse: true, Channel: false, WeaponStyle.Ranged, 8f, 15f, true);
        Assert.Equal(1, WeaponScoring.Best(new[] { bow, wand })?.Slot);          // no defense: the fast wand
        Assert.Equal(0, WeaponScoring.Best(new[] { bow, wand }, 12)?.Slot);      // 12 defense: the bow
    }

    [Fact]
    public void Best_TieGoesToLowerSlot()
    {
        Assert.Equal(1, WeaponScoring.Best(new[] { Sword(4, 10, 20), Sword(1, 10, 20) })?.Slot);
    }

    [Fact]
    public void MeleeReach_FromItemSizeAndScale()
    {
        Assert.Equal(3f, WeaponScoring.MeleeReachTiles(sizePx: 32, scale: 1f, projectileMelee: false), 3);
        Assert.Equal(4f, WeaponScoring.MeleeReachTiles(48, 1f, false), 3);
        Assert.Equal(2f, WeaponScoring.MeleeReachTiles(8, 1f, false), 3);     // never below 2
        Assert.Equal(4f, WeaponScoring.MeleeReachTiles(16, 1f, true), 3);     // spears/yoyos/flails reach further
    }
}

/// <summary>The automatic weapon choice with the real early-Hardmode kit (seen in real play: auto-defend took the
/// Laser Rifle without the mana to fire it, then a Grenade that hit the bot for 56).</summary>
public class AutoWeaponChoiceTests
{
    private const int Musket = 0, Laser = 1, HelFire = 2, BeeKeeper = 3, PlatinumBow = 4, Grenade = 5;

    private static WeaponCandidate[] Kit(int mana, int manaMax = 60) => new WeaponCandidate[]
    {
        new(Musket, 31 + 7, 36, 36, 0, 4, AutoReuse: false, Channel: false, WeaponStyle.Ranged, 13f, 15f, true),
        new(Laser, 33, 8, 8, 0, 4, AutoReuse: true, Channel: false, WeaponStyle.Ranged, 15f, 15f, Usable: mana >= 8,
            ManaCost: 8, Mana: mana, ManaMax: manaMax),
        new(HelFire, 34, 25, 25, 0, 4, AutoReuse: false, Channel: true, WeaponStyle.Melee, 16f, 8f, true, Yoyo: true),
        new(BeeKeeper, 30, 20, 20, 0, 4, AutoReuse: true, Channel: false, WeaponStyle.Melee, 0f, 3f, true),
        new(PlatinumBow, 11 + 13, 23, 23, 0, 4, AutoReuse: false, Channel: false, WeaponStyle.Ranged, 13f, 15f, true, Reserved: true),
        new(Grenade, 60, 45, 45, 0, 4, AutoReuse: false, Channel: false, WeaponStyle.Ranged, 5.5f, 15f, true, SelfHarm: true),
    };

    [Fact]
    public void NeverPicksAnExplosive_EvenAsTheOnlyRanged()
    {
        Assert.NotEqual(Grenade, WeaponScoring.Best(Kit(0))?.Slot);
        Assert.NotEqual(Grenade, WeaponFallback.Pick(Kit(0), prefer: WeaponStyle.Ranged)?.Slot);
        var onlyGrenade = Kit(0).Where(w => w.Slot == Grenade);
        Assert.Null(WeaponScoring.Best(onlyGrenade));
        Assert.False(WeaponScoring.AutoEligible(Kit(0)[Grenade]));
    }

    [Fact]
    public void ReservedStacksAreNeverAutoChosen()
    {
        Assert.False(WeaponScoring.AutoEligible(Kit(60)[PlatinumBow]));
        Assert.NotEqual(PlatinumBow, WeaponFallback.Pick(Kit(0).Where(w => w.Slot is PlatinumBow or Musket), prefer: WeaponStyle.Ranged)?.Slot);
    }

    [Fact]
    public void NoMana_TakesTheYoyo_NotTheLaser()
    {
        Assert.Equal(HelFire, WeaponScoring.Best(Kit(5))?.Slot);
        // A strategy that needs ranged: the Musket (never the Grenade).
        Assert.Equal(Musket, WeaponFallback.Pick(Kit(5), prefer: WeaponStyle.Ranged)?.Slot);
    }

    [Fact]
    public void MagicNeedsManaForSeveralShotsToBeSwitchedTo_ButKeepsGoingWhileOneShotIsLeft()
    {
        // 20 mana = 2 Laser shots: not worth switching to.
        Assert.Equal(HelFire, WeaponScoring.Best(Kit(20))?.Slot);
        // ...but the Laser already in use fires them before the switch.
        Assert.Equal(Laser, WeaponScoring.Best(Kit(20), currentSlot: Laser)?.Slot);
        // 32 mana (4 shots) or a full bar: the Laser's DPS wins.
        Assert.Equal(Laser, WeaponScoring.Best(Kit(32))?.Slot);
        Assert.Equal(Laser, WeaponScoring.Best(Kit(20, manaMax: 20))?.Slot);
        // Dry: the current Laser can't fire, the next weapon takes over.
        Assert.Equal(HelFire, WeaponScoring.Best(Kit(4), currentSlot: Laser)?.Slot);
    }

    [Fact]
    public void Yoyo_HitsWhileOut_RanksAboveASwordOfTheSameDamage()
    {
        var kit = Kit(0);
        Assert.Equal(34 * 1.04 * 60 / WeaponScoring.YoyoHitTicks, WeaponScoring.Dps(kit[HelFire]), 3);
        Assert.True(WeaponScoring.Score(kit[HelFire]) > WeaponScoring.Score(kit[BeeKeeper]));
        Assert.True(WeaponScoring.Score(kit[HelFire]) > WeaponScoring.Score(kit[Musket]));
    }

    [Fact]
    public void FarThreat_TakesAWeaponThatReachesIt()
    {
        // A Fire Imp 12 tiles off: the yoyo (8 tiles) can't reach it, the Musket can (never the Grenade).
        Assert.Equal(Musket, WeaponScoring.Best(Kit(0), targetTiles: 12f)?.Slot);
        Assert.Equal(HelFire, WeaponScoring.Best(Kit(0), targetTiles: 6f)?.Slot);
        // Nothing reaches: the best weapon anyway.
        var melee = Kit(0).Where(w => w.Style == WeaponStyle.Melee);
        Assert.Equal(HelFire, WeaponScoring.Best(melee, targetTiles: 20f)?.Slot);
    }

    [Fact]
    public void ExplicitFallbackWeapon_MayStillBeAnExplosive()
    {
        // set_reflexes fallback_weapon is the LLM's choice: used as named.
        Assert.Equal(Grenade, WeaponFallback.PickDefend(Kit(0), fallbackSlot: Grenade)?.Slot);
        Assert.Equal(HelFire, WeaponFallback.PickDefend(Kit(0))?.Slot);
    }

    [Fact]
    public void ArmouredTarget_RanksByDamageThatGetsThrough()
    {
        // 40 defense: the Musket's 38 → 18 per hit, the yoyo's 34 → 14; the Laser 33 → 13 but 7.5 shots a second.
        var kit = Kit(60);
        Assert.Equal(Laser, WeaponScoring.Best(kit, 40)?.Slot);
        Assert.Equal(HelFire, WeaponScoring.Best(Kit(0), 40)?.Slot);
    }
}

public class CombatStanceTests
{
    [Theory]
    [InlineData(2f, 0f, StanceMove.Hold)]        // in reach
    [InlineData(5f, 1f, StanceMove.StepToward)]  // close, same level: walk straight at it
    [InlineData(5f, -4f, StanceMove.PathToward)] // close but well above: pathfind
    [InlineData(20f, 0f, StanceMove.PathToward)] // far
    public void Melee(float dx, float dy, StanceMove expected) =>
        Assert.Equal(expected, CombatStance.Decide(WeaponStyle.Melee, dx, dy, reachTiles: 3, lineOfSight: true));

    [Theory]
    [InlineData(10f, 0f, true, StanceMove.Hold)]
    [InlineData(8f, 0f, true, StanceMove.Hold)]        // band is inclusive
    [InlineData(15f, 0f, true, StanceMove.Hold)]
    [InlineData(-4f, 0f, true, StanceMove.StepAway)]   // too close
    [InlineData(20f, 0f, true, StanceMove.PathToward)] // too far
    [InlineData(10f, 0f, false, StanceMove.PathToward)] // in band but no line of sight
    public void Ranged(float dx, float dy, bool los, StanceMove expected) =>
        Assert.Equal(expected, CombatStance.Decide(WeaponStyle.Ranged, dx, dy, reachTiles: 15, lineOfSight: los));

    [Fact]
    public void ShouldFire_MeleeOnlyNearReach_RangedNeedsLineOfSight()
    {
        Assert.True(CombatStance.ShouldFire(WeaponStyle.Melee, 3.5f, 3, lineOfSight: false));
        Assert.False(CombatStance.ShouldFire(WeaponStyle.Melee, 6f, 3, true));
        Assert.True(CombatStance.ShouldFire(WeaponStyle.Ranged, 18f, 15, true));
        Assert.False(CombatStance.ShouldFire(WeaponStyle.Ranged, 10f, 15, false));
        Assert.False(CombatStance.ShouldFire(WeaponStyle.Ranged, 40f, 15, true));
    }
}

public class AimLeadTests
{
    [Fact]
    public void JumpingTarget_LedAlongItsFall_NotAboveIt_AndNotBelowItsFloor()
    {
        // Rising at 8 px/tick, 20 ticks of flight: straight lead aims 160 px up; with gravity 0.3 it is 100 px up.
        var (_, y) = AimLead.AimPoint(0, 0, 160, 0, 0, -8, 8, targetGravity: 0.3f);
        Assert.Equal(-100f, y, 3);
        // Falling onto its floor 40 px below: aimed at the floor, not under it.
        var (_, y2) = AimLead.AimPoint(0, 0, 160, 0, 0, 4, 8, targetGravity: 0.3f, floorY: 40);
        Assert.Equal(40f, y2, 3);
    }

    [Fact]
    public void StationaryTarget_AimsAtCenter()
    {
        var (x, y) = AimLead.AimPoint(0, 0, 160, 0, 0, 0, projectileSpeed: 8);
        Assert.Equal((160f, 0f), (x, y));
    }

    [Fact]
    public void MovingTarget_LeadsByTravelTime()
    {
        // 160 px at 8 px/tick → 20 ticks; target moves 2 px/tick right → aim 40 px ahead
        var (x, y) = AimLead.AimPoint(0, 0, 160, 0, 2, -1, 8);
        Assert.Equal(200f, x, 3);
        Assert.Equal(-20f, y, 3);
    }

    [Fact]
    public void Lead_IsCapped()
    {
        // 1600 px at 8 px/tick = 200 ticks, capped to MaxLeadTicks
        var (x, _) = AimLead.AimPoint(0, 0, 1600, 0, 1, 0, 8);
        Assert.Equal(1600f + AimLead.MaxLeadTicks, x, 3);
    }

    [Fact]
    public void NoProjectile_NoLead()
    {
        var (x, y) = AimLead.AimPoint(0, 0, 100, 50, 5, 5, projectileSpeed: 0);
        Assert.Equal((100f, 50f), (x, y));
    }
}

public class StepSafetyTests
{
    // Player stands at S (feet tile); ground row below.
    [Fact]
    public void FlatGround_IsSafeBothWays()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "........",
            "........",
            "...S....",
            "########");
        Assert.True(StepSafety.IsSafe(g, m['S'], +1));
        Assert.True(StepSafety.IsSafe(g, m['S'], -1));
    }

    [Fact]
    public void Cliff_IsUnsafe()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "........",
            "........",
            "...S....",
            "####....",
            "........",
            "........",
            "........",
            "........",
            "........");
        Assert.False(StepSafety.IsSafe(g, m['S'], +1));
        Assert.True(StepSafety.IsSafe(g, m['S'], -1));
    }

    [Fact]
    public void ShortDrop_IsSafe()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "........",
            "........",
            "...S....",
            "####....",
            "........",
            "########");
        Assert.True(StepSafety.IsSafe(g, m['S'], +1));
    }

    [Fact]
    public void LavaOrSpikesAhead_IsUnsafe()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "........",
            "........",
            "...S.L..",
            "########");
        Assert.False(StepSafety.IsSafe(g, m['S'], +1));
        var (g2, m2) = ArrayTileGrid.Parse(
            "........",
            "........",
            "...S....",
            "#####^##");
        Assert.False(StepSafety.IsSafe(g2, m2['S'], +1));
    }
}
