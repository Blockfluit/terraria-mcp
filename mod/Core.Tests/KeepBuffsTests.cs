using LlmPlayer.Core.Combat;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class KeepBuffsTests
{
    [Fact]
    public void DrinksTheFirstMissingBuffThatIsCarried()
    {
        var wants = new[] { new KeepBuffs.Want(2349, Active: true, Slot: 9), new KeepBuffs.Want(292, Active: false, Slot: -1),
                            new KeepBuffs.Want(2348, Active: false, Slot: 12) };
        Assert.Equal(12, KeepBuffs.Next(wants, canDrink: true));
        Assert.Equal(-1, KeepBuffs.Next(wants, canDrink: false));
        Assert.Equal(-1, KeepBuffs.Next(new[] { new KeepBuffs.Want(2349, Active: true, Slot: 9) }, canDrink: true));
    }
}
