using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Inventory;

/// <summary>What a swing / use is for, and so which item it must be made with.</summary>
public enum ToolNeed { None, Pickaxe, Axe, Hammer, Build, Rope }

/// <summary>
/// The rule "a swing that breaks a tile holds the tool for it, never a placeable" (user report: the bot swung a
/// block it had just placed at a tile it meant to dig). Pure.
/// </summary>
public static class ToolRule
{
    /// <summary>The item a path step's use needs: Dig a pickaxe (an axe for a cactus), BuildPlatform / BuildDown the
    /// build item, RopeDown the rope, except while the rope climb mines a floor tile (<paramref name="ropeWantsPickaxe"/>:
    /// <see cref="RopeClimb.WantsPickaxe"/>), which takes the pickaxe. Other steps use nothing.</summary>
    public static ToolNeed ForStep(MoveKind kind, bool workIsCactus, bool ropeWantsPickaxe, bool rideWantsRope = false) => kind switch
    {
        MoveKind.Climb => rideWantsRope ? ToolNeed.Rope : ToolNeed.None,
        MoveKind.Dig => workIsCactus ? ToolNeed.Axe : ToolNeed.Pickaxe,
        MoveKind.BuildPlatform or MoveKind.BuildDown => ToolNeed.Build,
        MoveKind.RopeDown => ropeWantsPickaxe ? ToolNeed.Pickaxe : ToolNeed.Rope,
        _ => ToolNeed.None,
    };

    public static bool Breaks(ToolNeed need) => need is ToolNeed.Pickaxe or ToolNeed.Axe or ToolNeed.Hammer;

    /// <summary>May "use" be pressed for <paramref name="need"/> with an item of this pick / axe / hammer power and
    /// <paramref name="placeable"/> (it places a tile or wall) in hand? A breaking swing needs that tool's power and is
    /// never made with a placeable item.</summary>
    public static bool MaySwing(ToolNeed need, int pick, int axe, int hammer, bool placeable) => need switch
    {
        ToolNeed.Pickaxe => pick > 0,
        ToolNeed.Axe => axe > 0,
        ToolNeed.Hammer => hammer > 0,
        _ => true,
    } && !(Breaks(need) && placeable);
}
