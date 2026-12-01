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
    public void LooseTilesInsideTheRoomAreNotItsFrame()
    {
        // Room air x 0..9, y 0..2; floor blocks at y 3; a row of boxes on the floor at x 2..5 (y 3 is the floor under them).
        var fill = new List<(int, int)>();
        for (int x = 0; x <= 9; x++) for (int y = 0; y <= 2; y++) if (!(y == 2 && x is >= 2 and <= 5)) fill.Add((x, y));
        var r = new HouseRoom("the Guide", 1, 2, fill);
        bool Blocks(int x, int y) => y == 3 || (y == 2 && x is >= 2 and <= 5) || x is -1 or 10 || y == -1;
        Assert.True(r.IsLoose(3, 2, Blocks));   // a box in the row: air above, boxes beside, floor under
        Assert.True(r.IsLoose(2, 2, Blocks));   // the row's end: air on one side
        Assert.False(r.IsLoose(4, 1, Blocks));  // room air
        // A floor tile with open air under it (a platform floor) is the frame: mining it opens the room.
        Assert.False(r.IsLoose(7, 3, (x, y) => y != 4 && Blocks(x, y)));
        Assert.False(r.IsLoose(20, 20, Blocks)); // touches no room air
    }

    [Fact]
    public void StandsAreTheFillTilesTheBodyFits()
    {
        var stands = LRoom().Stands(t => t.Y == 3);
        Assert.Equal(10, stands.Count);
        Assert.Contains(new TilePoint(4, 3), stands);
    }
}
