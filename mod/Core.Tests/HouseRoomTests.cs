using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Interact;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class HouseRoomTests
{
    /// <summary>An L-shaped room: a 10x4 room (x 0..9, y 0..3) with a 2-wide walled corridor going down at x 0..1 to y 40.</summary>
    private static HouseRoom LRoom()
    {
        var fill = new List<(int, int)>();
        for (int x = 0; x < 10; x++) for (int y = 0; y < 4; y++) fill.Add((x, y));
        for (int x = 0; x < 2; x++) for (int y = 4; y <= 40; y++) fill.Add((x, y));
        return new HouseRoom("the Arms Dealer", 5, 4, fill);
    }

    [Fact]
    public void ProtectsTheRoomAndItsBoundingTiles_NotTheWholeBoundingRectangle()
    {
        var r = LRoom();
        Assert.True(r.Contains(5, 2));    // inside
        Assert.True(r.Contains(10, 2));   // east wall
        Assert.True(r.Contains(5, -1));   // ceiling
        Assert.True(r.Contains(5, 4));    // floor under the room
        Assert.True(r.Contains(2, 30));   // the corridor's wall
        Assert.True(r.Contains(-1, -1));  // corner
        // Player #12: a pot well outside the house but inside the old bounding rectangle was refused as "NPC house".
        Assert.False(r.Contains(7, 30));
        Assert.False(r.Contains(9, 10));
        Assert.False(r.Contains(12, 2));
    }

    [Fact]
    public void DescribesOwnerAndHome()
    {
        var d = LRoom().Describe();
        Assert.Contains("the Arms Dealer's house", d);
        Assert.Contains("home tile (5,4)", d);
        Assert.Contains("columns -1..10", d);
    }

    [Fact]
    public void StandsAreTheFillTilesTheBodyFits()
    {
        var stands = LRoom().Stands(t => t.Y == 3);
        Assert.Equal(10, stands.Count);
        Assert.Contains(new TilePoint(4, 3), stands);
    }
}
