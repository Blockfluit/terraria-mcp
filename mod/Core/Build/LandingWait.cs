namespace LlmPlayer.Core.Build;

public enum LandingStep { Wait, Landed, GaveUp }

/// <summary>
/// The shelter tool started while the player is in the air (jumping, knocked back, auto-defend dodging): wait for it
/// to stand still on the ground for <see cref="SettleTicks"/> ticks in a row, at most <see cref="MaxTicks"/> (~1.5 s)
/// of the task's own ticks (ticks paused by auto-defend don't count), then plan. Still airborne after that: falling
/// into a pit, a long drop or hanging on a hook.
/// </summary>
public sealed class LandingWait
{
    public const int MaxTicks = 90, SettleTicks = 3;

    private int _ticks, _grounded;

    public int Ticks => _ticks;

    /// <param name="grounded">Standing on something this tick (no vertical speed, not on a grappling hook).</param>
    public LandingStep Step(bool grounded)
    {
        _ticks++;
        _grounded = grounded ? _grounded + 1 : 0;
        if (_grounded >= SettleTicks) return LandingStep.Landed;
        return _ticks >= MaxTicks ? LandingStep.GaveUp : LandingStep.Wait;
    }

    /// <summary>Why the wait gave up, for the task's failure reason.</summary>
    public static string GaveUpReason(bool grappling) => grappling
        ? $"still hanging on a grappling hook after {MaxTicks / 60.0:0.#} s: release it and stand on the ground, then retry shelter"
        : $"still in the air after {MaxTicks / 60.0:0.#} s (falling into a pit or down a long drop?): land first, then retry shelter";
}
