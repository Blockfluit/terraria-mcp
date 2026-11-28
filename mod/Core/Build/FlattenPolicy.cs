namespace LlmPlayer.Core.Build;

/// <summary>What to do next with a half block / slope build_house wants flat.</summary>
public enum FlattenAction
{
    /// <summary>The block is a full block: done.</summary>
    Done,
    /// <summary>Press use with the hammer until a swing starts (and the block's shape changes).</summary>
    Swing,
    /// <summary>Let go of use until the swing is over: vanilla pounds a block only once per press
    /// (<c>Player.poundRelease</c>), so holding the button through several swings changes the shape only once.</summary>
    Release,
    /// <summary>Hammering isn't getting there: mine the block and place a full block in its place.</summary>
    Replace,
    /// <summary>Neither works (no pickaxe): leave it; a door or furniture on it fails later with the reason.</summary>
    GiveUp,
}

/// <summary>
/// Flattening a shaped block with a hammer, decided per tick (build_house's <c>Flatten</c> step). Vanilla's hammer
/// cycles a block through its shapes (full, half block, four slopes: 6 states) one step per hit, and only hits again
/// after the use button was released. Seen in play: a Wooden Hammer held on a sloped Wood block "couldn't hammer flat"
/// after 10 timed attempts. So: one swing per press, then release until the animation is over; after
/// <see cref="MaxSwings"/> swings (a whole cycle) without reaching a full block, or <see cref="MaxDeadSwings"/>
/// swings that changed nothing, mine the block and place a full one instead (a pickaxe is needed for that).
/// </summary>
public static class FlattenPolicy
{
    /// <summary>A whole shape cycle (6 states) and one to spare.</summary>
    public const int MaxSwings = 7;
    /// <summary>Swings in a row that didn't change the shape at all (the game ignores the hammer here).</summary>
    public const int MaxDeadSwings = 2;
    /// <summary>Ticks to hold use for a swing to start; longer counts as a dead swing (it never started).</summary>
    public const int PressTicks = 30;
    /// <summary>Ticks with use released between swings (after the animation ended).</summary>
    public const int ReleaseTicks = 3;

    /// <summary>Ticks to keep use held once the swing started, so the hit lands (vanilla hits while use is held).</summary>
    public const int HoldInSwingTicks = 4;

    /// <param name="flat">The block is a full block (or gone).</param>
    /// <param name="swings">Completed swings so far.</param>
    /// <param name="deadSwings">Swings in a row after which the shape was the same as before.</param>
    /// <param name="swingTicks">Ticks the hammer's use animation has been running (0 = not swinging).</param>
    /// <param name="releasedTicks">Ticks use has been released with the animation over.</param>
    /// <param name="hasPickaxe">A pickaxe to mine the block with.</param>
    public static FlattenAction Next(bool flat, int swings, int deadSwings, int swingTicks, int releasedTicks, bool hasPickaxe)
    {
        if (flat) return FlattenAction.Done;
        if (swingTicks > 0) return swingTicks < HoldInSwingTicks ? FlattenAction.Swing : FlattenAction.Release;
        if (swings >= MaxSwings || deadSwings >= MaxDeadSwings) return hasPickaxe ? FlattenAction.Replace : FlattenAction.GiveUp;
        return releasedTicks >= ReleaseTicks ? FlattenAction.Swing : FlattenAction.Release;
    }
}
