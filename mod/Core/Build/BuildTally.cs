namespace LlmPlayer.Core.Build;

/// <summary>What a walk's build step was for: a bridge over a gap (same row), a climb (the body rises onto it) or a
/// descent (BuildDown: dropping down a deep shaft one platform at a time).</summary>
public enum BuildUse { Bridge, Climb, Descent }

/// <summary>Platforms and blocks placed by walks, by <see cref="BuildUse"/> (counters only; pure).</summary>
public sealed record BuildTally(
    int BridgePlatforms = 0, int ClimbPlatforms = 0, int DescentPlatforms = 0,
    int BridgeBlocks = 0, int ClimbBlocks = 0, int DescentBlocks = 0)
{
    public int Platforms => BridgePlatforms + ClimbPlatforms + DescentPlatforms;
    public int Blocks => BridgeBlocks + ClimbBlocks + DescentBlocks;

    public BuildTally Add(BuildUse use, int platforms, int blocks) => use switch
    {
        BuildUse.Bridge => this with { BridgePlatforms = BridgePlatforms + platforms, BridgeBlocks = BridgeBlocks + blocks },
        BuildUse.Climb => this with { ClimbPlatforms = ClimbPlatforms + platforms, ClimbBlocks = ClimbBlocks + blocks },
        _ => this with { DescentPlatforms = DescentPlatforms + platforms, DescentBlocks = DescentBlocks + blocks },
    };

    /// <summary>What was placed since <paramref name="before"/> (a snapshot of the same running tally).</summary>
    public BuildTally Since(BuildTally before) => new(
        BridgePlatforms - before.BridgePlatforms, ClimbPlatforms - before.ClimbPlatforms, DescentPlatforms - before.DescentPlatforms,
        BridgeBlocks - before.BridgeBlocks, ClimbBlocks - before.ClimbBlocks, DescentBlocks - before.DescentBlocks);

    /// <summary>Which use a build step serves: BuildDown is a descent; a platform step whose stand is higher than where the
    /// body stands now is a climb; anything else a bridge.</summary>
    public static BuildUse Classify(bool buildDown, int standY, int bodyY) =>
        buildDown ? BuildUse.Descent : standY < bodyY ? BuildUse.Climb : BuildUse.Bridge;
}

/// <summary>
/// A cap on the platforms one call may place (explore_caves' <c>max_platforms</c>): seen in game, explore down plus
/// explore_caves legs took 200 Wood Platforms to 18 in about a game day. <see cref="Used"/> is kept up to date by the
/// owner (platforms at the start minus now); walks plan with at most <see cref="Remaining"/> platforms and build with
/// blocks once it is 0. Pure.
/// </summary>
public sealed class PlatformBudget
{
    public PlatformBudget(int limit) => Limit = Math.Max(0, limit);

    public int Limit { get; }
    public int Used { get; set; }
    public int Remaining => Math.Max(0, Limit - Used);
    public bool Exhausted => Remaining <= 0;

    /// <summary>Platforms a walk may plan with: what the reserve allows, capped by the budget.</summary>
    public int Cap(int platformsAllowed) => Math.Min(Math.Max(0, platformsAllowed), Remaining);
}
