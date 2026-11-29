using LlmPlayer.Core.Gather;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class MineOptInTests
{
    [Fact]
    public void NothingWithoutOptIn()
    {
        Assert.False(MineOptIn.Exempt(isBed: true, isStation: false, isContainer: false, isDoor: false, inProtectedArea: false, allowBed: false, allowStation: false));
        Assert.False(MineOptIn.Exempt(false, true, false, false, false, allowBed: false, allowStation: false));
    }

    [Fact]
    public void Bed_EvenInTheSpawnArea() =>
        Assert.True(MineOptIn.Exempt(isBed: true, isStation: false, isContainer: false, isDoor: false, inProtectedArea: true, allowBed: true, allowStation: false));

    [Fact]
    public void Station_OutsideHousesAndSpawn() =>
        Assert.True(MineOptIn.Exempt(isBed: false, isStation: true, isContainer: false, isDoor: false, inProtectedArea: false, allowBed: false, allowStation: true));

    [Fact]
    public void Station_InAnNpcHouseOrSpawnArea_StaysProtected() =>
        Assert.False(MineOptIn.Exempt(false, isStation: true, false, false, inProtectedArea: true, allowBed: false, allowStation: true));

    [Fact]
    public void ContainersAndDoors_NeverByAllowStation()
    {
        Assert.False(MineOptIn.Exempt(false, isStation: true, isContainer: true, isDoor: false, inProtectedArea: false, allowBed: false, allowStation: true));
        Assert.False(MineOptIn.Exempt(false, isStation: true, isContainer: false, isDoor: true, inProtectedArea: false, allowBed: false, allowStation: true));
    }

    [Fact]
    public void AllowStation_DoesNotCoverBeds() =>
        Assert.False(MineOptIn.Exempt(isBed: true, isStation: false, false, false, false, allowBed: false, allowStation: true));
}
