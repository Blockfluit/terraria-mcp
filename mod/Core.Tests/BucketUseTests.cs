using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Observe;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class BucketUseTests
{
    [Fact]
    public void Bucket_StaysPressedUntilItActs_ButNotIntoTheLastAnimationTick()
    {
        // Seen in the engine: released on the first animation tick, the Empty Bucket animated and scooped nothing.
        Assert.True(BucketUse.KeepPressed(BucketKind.Scoop, itemAnimation: 15, acted: false));
        Assert.True(BucketUse.KeepPressed(BucketKind.Pour, itemAnimation: 5, acted: false));
        Assert.False(BucketUse.KeepPressed(BucketKind.Scoop, itemAnimation: 12, acted: true));
        Assert.False(BucketUse.KeepPressed(BucketKind.Scoop, itemAnimation: 1, acted: false)); // no auto-reuse
        Assert.False(BucketUse.KeepPressed(BucketKind.None, itemAnimation: 15, acted: false)); // potions etc. unchanged
    }

    [Fact]
    public void Scoop_NeedsLessLiquid_PourNeedsMoreOrABlock()
    {
        var scoop = new LiquidOutcome(10, 20, BucketKind.Scoop, 255, "honey", 0, null);
        Assert.True(BucketUse.Changed(scoop));
        Assert.Equal("used Empty Bucket: scooped honey at (10,20)", BucketUse.Judge("Empty Bucket", scoop, stackChanged: true).Detail);
        var nothing = scoop with { AmountAfter = 255, TypeAfter = "honey" };
        var bad = BucketUse.Judge("Empty Bucket", nothing, stackChanged: false);
        Assert.False(bad.Ok);
        Assert.Contains("scooped nothing", bad.Detail);

        var pour = new LiquidOutcome(1, 2, BucketKind.Pour, 0, null, 255, "water");
        Assert.True(BucketUse.Judge("Water Bucket", pour, stackChanged: true).Ok);
        // Water poured beside honey turned into a Honey Block on the target tile: no liquid left there, still a pour.
        var block = pour with { AmountAfter = 0, TypeAfter = null };
        Assert.False(BucketUse.Changed(block));
        Assert.True(BucketUse.Changed(block, becameBlock: true));
        Assert.Contains("became a block", BucketUse.Judge("Water Bucket", block, stackChanged: false, becameBlock: true).Detail);
        Assert.False(BucketUse.Judge("Water Bucket", block, stackChanged: false).Ok);
    }

    [Fact]
    public void Pour_SaysWhetherTheLiquidStayed()
    {
        // Seen in game: a Water Bucket poured onto a Chair in a house said "poured" and the water ran off.
        var o = new LiquidOutcome(5, 6, BucketKind.Pour, 0, null, 255, "water");
        var poured = BucketUse.Judge("Water Bucket", o, stackChanged: true);
        var gone = BucketUse.Settled(poured, o, 0, "Chair");
        Assert.True(gone.Ok); // the bucket was emptied
        Assert.Contains("poured: no", gone.Detail);
        Assert.Contains("occupied by Chair", gone.Detail);
        Assert.Contains("1-wide pit", gone.Detail);
        Assert.Contains("drained away", BucketUse.Settled(poured, o, 0, null).Detail);
        Assert.Contains("partly, only 40/255", BucketUse.Settled(poured, o, 40, null).Detail);
        Assert.Contains("poured: no, nothing stayed at (5,6) (a thin film, 3/255)", BucketUse.Settled(poured, o, 3, "Chair").Detail);
        var kept = BucketUse.Settled(poured, o, 255, null);
        Assert.Contains("poured: yes", kept.Detail);
        Assert.StartsWith("used Water Bucket: poured water at (5,6)", kept.Detail);
        // A scoop or a failed pour is left as it was.
        var failed = BucketUse.Judge("Water Bucket", o with { AmountAfter = 0, TypeAfter = null }, stackChanged: false);
        Assert.Same(failed, BucketUse.Settled(failed, o, 0, null));
    }

    [Fact]
    public void Larva_IsAValuable_NotLoot()
    {
        Assert.Equal(ValuableKind.Larva, Valuables.Classify(Valuables.Larva, 0, false));
        Assert.False(Valuables.IsCollectible(ValuableKind.Larva)); // collect breaks it only with allow_boss_summon
        Assert.False(Valuables.IsLootType(Valuables.Larva)); // stays protected by type (mine_area, explore never hit it)
        Assert.True(Valuables.TryParse("larva", out var k) && k == ValuableKind.Larva);
        Assert.Contains("Queen Bee", Valuables.Name(ValuableKind.Larva, 0));
    }

    [Fact]
    public void SummonItems_SayWhyTheyDidNothing()
    {
        var night = new Combat.SummonFacts(Day: false, HardMode: true, DownedGolem: true, Corrupt: false, Crimson: false,
            Jungle: false, Snow: false, Hallow: false, Eclipse: false, BloodMoon: false, PumpkinMoon: false, FrostMoon: false,
            OldOnesArmy: false, Invasion: false, MoonLordCountdown: false, NearCultists: false, Danger: null, SameBossAlive: false);
        Assert.Contains("Jungle", Combat.SummonConditions.WhyRefused(Combat.SummonConditions.Abeemination, night));
        Assert.Contains("night", Combat.SummonConditions.WhyRefused(Combat.SummonConditions.SuspiciousLookingEye, night with { Day = true }));
        Assert.Contains("already alive", Combat.SummonConditions.WhyRefused(Combat.SummonConditions.SuspiciousLookingEye, night with { SameBossAlive = true }));
        Assert.Null(Combat.SummonConditions.WhyRefused(Combat.SummonConditions.SuspiciousLookingEye, night));
        Assert.Null(Combat.SummonConditions.WhyRefused(292, night)); // Ironskin Potion
        // Seen in instance 0: the Sigil refused with two pillars alive, no reason given.
        Assert.Contains("Nebula Pillar", Combat.SummonConditions.WhyRefused(Combat.SummonConditions.CelestialSigil, night with { Danger = "Nebula Pillar" }));
        Assert.Contains("Golem", Combat.SummonConditions.WhyRefused(Combat.SummonConditions.CelestialSigil, night with { DownedGolem = false }));
        Assert.Null(Combat.SummonConditions.WhyRefused(Combat.SummonConditions.CelestialSigil, night with { Day = true }));
    }
}

public class TileDegradeTests
{
    private static readonly Dictionary<int, int> Soil = new() { [60] = 59, [2] = 0, [179] = 1 };

    [Fact]
    public void FirstHitOnGrass_IsNotABreak()
    {
        // Seen in the engine: mine_area on Jungle Grass said mined 3/3 and left three Mud blocks.
        Assert.True(Gather.TileDegrade.IsDegraded(60, 59, Soil)); // Jungle Grass -> Mud
        Assert.True(Gather.TileDegrade.IsDegraded(179, 1, Soil)); // moss -> Stone
        Assert.False(Gather.TileDegrade.IsDegraded(59, 19, Soil)); // Mud replaced by a platform: really gone
        Assert.False(Gather.TileDegrade.IsDegraded(60, 1, Soil)); // grass replaced by something else
        Assert.False(Gather.TileDegrade.IsDegraded(59, 59, Soil));
    }
}

public class SkipReportRemoveTests
{
    [Fact]
    public void ATileThatCameIntoView_IsNoLongerCountedAsSkipped()
    {
        var r = new Gather.SkipReport("air");
        var a = new Grid.TilePoint(1, 2);
        r.Add(a, "not visible");
        r.Add(new Grid.TilePoint(3, 4), "not visible");
        Assert.True(r.Remove(a, "not visible"));
        Assert.Equal(1, r.Count);
        Assert.Equal(1, r.ByReason["not visible"]);
        Assert.DoesNotContain(r.Examples, e => e.X == 1 && e.Y == 2);
        Assert.True(r.Remove(new Grid.TilePoint(3, 4), "not visible"));
        Assert.False(r.ByReason.ContainsKey("not visible"));
        Assert.False(r.Remove(a, "not visible"));
    }
}
