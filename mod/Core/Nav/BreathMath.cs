namespace LlmPlayer.Core.Nav;

/// <summary>
/// How far the player may go with its head under water/honey. Vanilla: breath drops by 1 every
/// <c>breathCDMax</c> ticks (7 without gear; Breathing Reed / Diving Helmet raise it) while the head is in liquid,
/// so the player has <c>breathMax × breathCDMax</c> ticks (200 × 7 = 1400, ~23 s) before drowning; out of liquid
/// breath refills by 3 per tick.
/// </summary>
public static class BreathMath
{
    public const int VanillaBreathMax = 200, VanillaTicksPerBreath = 7;

    /// <summary>Planning estimate for one submerged path step: moving in liquid runs at half speed (~11 ticks per
    /// tile) and without Flippers rising means jumping off the bottom, so a step is often slower.</summary>
    public const int TicksPerSubmergedStep = 12;

    /// <summary>Only plan on a tenth of the air: the player may dive with less than full breath, get knocked back,
    /// retry jumps, and the surfacing reflex needs air left to get out.</summary>
    public const int SafetyFactor = 10;

    public const int MinSteps = 4, MaxSteps = 60;

    /// <summary>11 for vanilla's 200 breath.</summary>
    public const int VanillaMaxSubmergedSteps = VanillaBreathMax * VanillaTicksPerBreath / (TicksPerSubmergedStep * SafetyFactor);

    /// <summary>Extra submerged steps a build step under water counts (a jump off the bottom, the placement, the landing:
    /// measured in the engine, a 3-row platform climb in water took ~57 ticks, about five planned steps' worth).</summary>
    public const int BuildUnderwaterSteps = 2;

    /// <summary>Submerged steps already used up when the head is under now with <paramref name="breath"/> of
    /// <paramref name="breathMax"/> left: the start of a plan made under water (a replan mid-dive) carries them, so a
    /// replan can't grant a fresh breath's worth of diving (seen in game: a walk replanned in a lake and drowned).
    /// 0 with full breath.</summary>
    public static int UsedSteps(int breath, int breathMax, int ticksPerBreath)
    {
        if (breathMax <= 0 || breath >= breathMax) return 0;
        long per = (long)TicksPerSubmergedStep * SafetyFactor;
        long ticks = Math.Max(1, ticksPerBreath);
        int full = (int)Math.Clamp(breathMax * ticks / per, MinSteps, MaxSteps);
        int left = (int)Math.Clamp(Math.Max(0, breath) * ticks / per, 0, MaxSteps);
        return Math.Max(0, full - left);
    }

    /// <summary>Submerged steps a plan starting with the head under always keeps for the way out.</summary>
    public const int StartStepsLeft = 2;

    /// <summary>The submerged run a path starting with the head under begins with: what the breath used up
    /// (<see cref="UsedSteps"/>), at least 1, leaving <see cref="StartStepsLeft"/> of <paramref name="maxSub"/> (never
    /// none: the path should still lead out; the surfacing reflex covers the breath).</summary>
    public static int StartRun(int usedSteps, int maxSub) => Math.Max(1, Math.Min(usedSteps, maxSub - StartStepsLeft));

    /// <summary>Most consecutive submerged path steps for this much breath.</summary>
    public static int MaxSubmergedSteps(int breathMax, int ticksPerBreath)
    {
        long air = (long)Math.Max(0, breathMax) * Math.Max(1, ticksPerBreath);
        return (int)Math.Clamp(air / (TicksPerSubmergedStep * SafetyFactor), MinSteps, MaxSteps);
    }
    /// <summary>Estimate margin and breath kept in reserve for <see cref="CoversAhead"/>.</summary>
    public const int AheadMargin = 2;
    public const float AheadReserve = 0.25f;

    /// <summary>The breath left covers <paramref name="wetSteps"/> more submerged steps twice over and still keeps a
    /// quarter of the maximum: the task swims on to the air ahead instead of the surfacing reflex turning back to the
    /// nearest air (often behind) and the walk diving in again. Seen in play: move_to through a flooded pocket kept being
    /// paused on "surfacing for air" without getting through.</summary>
    public static bool CoversAhead(int wetSteps, int breath, int breathMax, int ticksPerBreath) =>
        (long)wetSteps * TicksPerSubmergedStep * AheadMargin <= (breath - (long)(AheadReserve * breathMax)) * Math.Max(1, ticksPerBreath);
}
