using LlmPlayer.Core.Npc;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class TownServicesTests
{
    private static readonly NurseProgress None = default;

    [Fact]
    public void Nurse_BaseIsOneCopperPerLifeAndOneSilverPerDebuff() =>
        Assert.Equal(100 + 2 * 100, NursePrice.Compute(100, 2, None, expert: false, priceAdjustment: 1f));

    [Theory]
    [InlineData(false, false, false, false, false, false, false, 1)]
    [InlineData(true, false, false, false, false, false, false, 3)]
    [InlineData(true, true, false, false, false, false, false, 10)]
    [InlineData(true, true, true, false, false, false, false, 25)]
    [InlineData(true, true, true, true, false, false, false, 60)]
    [InlineData(true, true, true, true, true, false, false, 100)]
    [InlineData(true, true, true, true, true, true, false, 150)]
    [InlineData(false, false, false, false, false, false, true, 200)]
    public void Nurse_OnlyTheHighestTierApplies(bool eye, bool evil, bool sk, bool hm, bool mech, bool plant, bool golem, int mult) =>
        Assert.Equal(mult, NursePrice.Multiplier(new NurseProgress(eye, evil, sk, hm, mech, plant, golem)));

    [Fact]
    public void Nurse_WikiExamples()
    {
        // 100 life after Skeletron, Classic, neutral: 25 silver; Golem tier in Expert: 4 gold; happy (0.75): 75 copper.
        Assert.Equal(25 * 100, NursePrice.Compute(100, 0, new NurseProgress(true, true, true, false, false, false, false), false, 1f));
        Assert.Equal(4 * CoinMath.Gold, NursePrice.Compute(100, 0, new NurseProgress(false, false, false, false, false, false, true), true, 1f));
        Assert.Equal(75, NursePrice.Compute(100, 0, None, false, 0.75f));
        Assert.Equal(150, NursePrice.Compute(100, 0, None, false, 1.5f));
    }

    [Fact]
    public void Nurse_Refusals()
    {
        Assert.Contains("nothing to heal", NursePrice.Refusal(0, 0, 0, null));
        Assert.Null(NursePrice.Refusal(0, 1, 100, null)); // a debuff alone is worth a heal
        Assert.Contains("max_cost", NursePrice.Refusal(50, 0, 5000, 1000));
        Assert.Null(NursePrice.Refusal(50, 0, 1000, 1000));
    }

    [Fact]
    public void Sell_RefusesCoinsFavoritesAndWorthless()
    {
        Assert.Contains("money", SellRules.Refusal("Gold Coin", false, true, 10000));
        Assert.Contains("favorited", SellRules.Refusal("Musket", true, false, 10000));
        Assert.Contains("worth nothing", SellRules.Refusal("Dirt Block", false, false, 0));
        Assert.Null(SellRules.Refusal("Ruby", false, false, 3750));
    }

    [Fact]
    public void Sell_UnitPriceIsAFifthAtLeastOneCopper()
    {
        Assert.Equal(1, SellRules.UnitPrice(7)); // Musket Ball (wiki example)
        Assert.Equal(750, SellRules.UnitPrice(3750));
        Assert.Equal(0, SellRules.UnitPrice(0));
    }

    [Theory]
    [InlineData("dawn", 0)]
    [InlineData("4:30", 0)]
    [InlineData("dusk", 54000)]
    [InlineData("19:30", 54000)]
    [InlineData("7:30 PM", 54000)]
    [InlineData("noon", 27000)]
    [InlineData("12:00 pm", 27000)]
    [InlineData("midnight", 70200)]
    [InlineData("0:00", 70200)]
    [InlineData("12:00 AM", 70200)]
    [InlineData("3:00", 86400 - 5400)]
    public void Sleep_ParsesTargets(string s, int pos)
    {
        Assert.True(SleepRules.TryParseTarget(s, out int got));
        Assert.Equal(pos, got);
    }

    [Theory]
    [InlineData("soon")]
    [InlineData("25:00")]
    [InlineData("13:00 pm")]
    [InlineData("7:61")]
    public void Sleep_RejectsBadTargets(string s) => Assert.False(SleepRules.TryParseTarget(s, out _));

    [Fact]
    public void Sleep_CycleMath()
    {
        Assert.Equal(54000 + 100, SleepRules.CyclePos(false, 100));
        Assert.Equal(5400, SleepRules.TicksUntil(SleepRules.CyclePos(false, 27000), 0)); // 3:00 AM -> dawn: 1.5 h
        Assert.Equal(0, SleepRules.TicksUntil(500, 500));
        Assert.Equal(10, SleepRules.Advanced(86395, 5)); // wrapped past dawn
        Assert.Equal("4:30 AM", SleepRules.Clock(0));
        Assert.Equal("7:30 PM", SleepRules.Clock(54000));
        Assert.Equal("12:00 AM", SleepRules.Clock(70200));
        Assert.Equal("12:00 PM", SleepRules.Clock(27000));
    }

    [Fact]
    public void Sleep_TargetJustPassedIsNotASleepToTheNextCycle()
    {
        Assert.True(SleepRules.TryParseTarget("5:23", out int at523));
        // 5:23 AM, until dawn: dawn was 53 min ago -> no sleep (the player #12 bug slept 5:23 AM -> 3:39 PM).
        Assert.Equal(53 * 60, SleepRules.JustPassed(at523, 0));
        Assert.Equal(0, SleepRules.TicksToSleep(at523, 0, next: false));
        // next: true asks for the next dawn on purpose.
        Assert.Equal(SleepRules.CycleTicks - 53 * 60, SleepRules.TicksToSleep(at523, 0, next: true));
        // Exactly at the target: 0, or a full cycle with next.
        Assert.Equal(0, SleepRules.TicksToSleep(0, 0, next: false));
        Assert.Equal(SleepRules.CycleTicks, SleepRules.TicksToSleep(0, 0, next: true));
        // 3:00 AM -> dawn is ahead: 1.5 h either way.
        Assert.True(SleepRules.TryParseTarget("3:00", out int at3));
        Assert.Null(SleepRules.JustPassed(at3, 0));
        Assert.Equal(5400, SleepRules.TicksToSleep(at3, 0, next: false));
        // Noon until dawn: dawn was 7.5 h ago -> a real sleep to the next dawn.
        Assert.Equal(SleepRules.CycleTicks - 27000, SleepRules.TicksToSleep(27000, 0, next: false));
        // Dusk + 2 h until dusk: just passed; until midnight from 9:30 PM: ahead.
        Assert.Equal(0, SleepRules.TicksToSleep(SleepRules.DayTicks + 7200, SleepRules.DayTicks, next: false));
        Assert.True(SleepRules.TryParseTarget("midnight", out int mid));
        Assert.Equal(mid - (SleepRules.DayTicks + 7200), SleepRules.TicksToSleep(SleepRules.DayTicks + 7200, mid, next: false));
        Assert.Equal("53 in-game minutes", SleepRules.Span(53 * 60));
        Assert.Equal("1.5 in-game hours", SleepRules.Span(5400));
    }

    [Fact]
    public void Sleep_NoFastTimeReasons()
    {
        Assert.Null(SleepRules.NoFastTime(default));
        Assert.Contains("Queen Bee", SleepRules.NoFastTime(new SleepRules.WorldState(true, "Queen Bee", false, false, false, false, false, false)));
        Assert.Contains("Blood Moon", SleepRules.NoFastTime(new SleepRules.WorldState(false, null, false, true, false, false, false, false)));
        Assert.Contains("invasion", SleepRules.NoFastTime(new SleepRules.WorldState(false, null, true, false, false, false, false, false)));
    }

    [Fact]
    public void Teleport_RefusedWhileHorrifiedOrQueenBee()
    {
        Assert.Contains("Horrified", TeleportGuard.Refusal("RecallPotion", "Recall Potion", true, Array.Empty<string>(), false));
        Assert.Contains("Queen Bee", TeleportGuard.Refusal("MagicMirror", "Magic Mirror", false, new[] { "QueenBee" }, false));
        Assert.Contains("Queen Bee", TeleportGuard.Refusal("CellPhone", "Cell Phone", false, new[] { "EyeofCthulhu", "QueenBee" }, false));
        Assert.Null(TeleportGuard.Refusal("IceMirror", "Ice Mirror", false, new[] { "EyeofCthulhu" }, false)); // the Eye doesn't follow
        Assert.Null(TeleportGuard.Refusal("MagicMirror", "Magic Mirror", true, new[] { "QueenBee" }, force: true));
        Assert.Null(TeleportGuard.Refusal("HealingPotion", "Healing Potion", true, new[] { "QueenBee" }, false));
    }
}
