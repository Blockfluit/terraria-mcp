using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Nav;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>A Lightning Orb out: a stop becomes a run on (BossMovement.RunOnDir).</summary>
public class RunOnTests
{
    private static PlayerKinematics At(float x, float vx) => new(x, 10f, vx, 0f, true);

    [Fact]
    public void KeepsTheWayItRuns() => Assert.Equal(-1, BossMovement.RunOnDir(At(50f, -0.2f), new ArenaBounds(0, 100)));

    [Fact]
    public void FromAStandstill_TowardTheMiddle()
    {
        Assert.Equal(1, BossMovement.RunOnDir(At(20f, 0f), new ArenaBounds(0, 100)));
        Assert.Equal(-1, BossMovement.RunOnDir(At(80f, 0f), new ArenaBounds(0, 100)));
    }

    [Fact]
    public void AtTheArenasEnd_TurnsBack() => Assert.Equal(-1, BossMovement.RunOnDir(At(98f, 0.3f), new ArenaBounds(0, 100)));
}
