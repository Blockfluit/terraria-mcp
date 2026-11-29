using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class ShaftGuardTests
{
    // Surface on row 8, a 2-wide shaft in columns 20/21 dug down to row 18 (the digger's feet row 18: it stands on 19).
    private static string[] Field(Func<int, int, char?>? edit = null)
    {
        var rows = new List<string>();
        for (int y = 0; y < 26; y++)
        {
            var row = new char[60];
            for (int x = 0; x < 60; x++)
            {
                char c = y < 8 ? '.' : (x is 20 or 21) && y <= 18 ? '.' : '#';
                if (edit?.Invoke(x, y) is { } e) c = e;
                row[x] = c;
            }
            rows.Add(new string(row));
        }
        return rows.ToArray();
    }

    private static ITileGrid Grid(Func<int, int, char?>? edit = null) => ArrayTileGrid.Parse(Field(edit)).Grid;
    private static readonly ShaftView Shaft = new(20, 8, 18);
    private static ShaftIntruder Zombie(float x, float feetY = 8f, float vx = 0.06f) => new(x, feetY, vx, IntruderMove.Walker, 3, Name: "Zombie");

    [Fact]
    public void WalkerOnTheSurface_HeadingForTheShaft_IsPredicted()
    {
        var t = ShaftGuard.Predict(Grid(), Shaft, new[] { Zombie(10.5f) });
        Assert.NotNull(t);
        Assert.InRange(t!.Value.Ticks, 100, 250); // ~10 columns at 0.06 tiles/tick
    }

    [Fact]
    public void WalkerFromTheOtherSide_AndTheNearestWins()
    {
        var t = ShaftGuard.Predict(Grid(), Shaft, new[] { Zombie(5.5f), Zombie(26.5f, vx: -0.06f) });
        Assert.Equal(26.5f, t!.Value.Who.X);
    }

    [Fact]
    public void FarWalker_IsBeyondTheHorizon()
    {
        Assert.Null(ShaftGuard.Predict(Grid(), Shaft, new[] { Zombie(58.5f) }));
    }

    [Fact]
    public void SmallStep_IsJumped_ButAHighWallStopsIt()
    {
        var bump = Grid((x, y) => x is 14 or 15 && y is >= 5 and < 8 ? '#' : null); // 3 rows
        Assert.NotNull(ShaftGuard.Predict(bump, Shaft, new[] { Zombie(10.5f) }));
        var wall = Grid((x, y) => x is 14 or 15 && y is >= 1 and < 8 ? '#' : null); // 7 rows
        Assert.Null(ShaftGuard.Predict(wall, Shaft, new[] { Zombie(10.5f) }));
    }

    [Fact]
    public void LedgeDown_IsWalkedOff()
    {
        // The walker starts on a pillar 4 rows above the surface and drops off it toward the shaft.
        var pillar = Grid((x, y) => x is >= 8 and <= 11 && y is >= 4 and < 8 ? '#' : null);
        Assert.NotNull(ShaftGuard.Predict(pillar, Shaft, new[] { Zombie(10.5f, feetY: 4f) }));
    }

    [Fact]
    public void BlockLid_StopsIt_PlatformLidDoesNot()
    {
        var blocks = Grid((x, y) => x is 20 or 21 && y == 10 ? '#' : null);
        Assert.True(ShaftGuard.ClosedAbove(blocks, Shaft));
        Assert.Null(ShaftGuard.Predict(blocks, Shaft, new[] { Zombie(10.5f) }));
        var platforms = Grid((x, y) => x is 20 or 21 && y == 8 ? '=' : null);
        Assert.NotNull(ShaftGuard.Predict(platforms, Shaft, new[] { Zombie(10.5f) }));
    }

    [Fact]
    public void WalkerBelowTheHead_IsIgnored()
    {
        Assert.Null(ShaftGuard.Predict(Grid(), Shaft, new[] { Zombie(10.5f, feetY: 19f) }));
    }

    [Fact]
    public void WalkerInACaveCrossingTheShaftAboveTheHead_IsPredicted()
    {
        // A tunnel on rows 11-13 crossing the shaft (floor row 14), head at row 16; the surface is far off.
        var cave = Grid((x, y) => y is >= 11 and <= 13 && x is >= 8 and <= 30 ? '.' : null);
        Assert.NotNull(ShaftGuard.Predict(cave, Shaft, new[] { Zombie(12.5f, feetY: 14f) }));
    }

    [Fact]
    public void Flyers_CountNearby_GhostsNever()
    {
        var eye = new ShaftIntruder(25f, 4f, 0.1f, IntruderMove.Flyer, 2, Name: "Demon Eye");
        Assert.NotNull(ShaftGuard.Predict(Grid(), Shaft, new[] { eye }));
        Assert.Null(ShaftGuard.Predict(Grid(), Shaft, new[] { eye with { X = 50f } }));
        Assert.Null(ShaftGuard.Predict(Grid(), Shaft, new[] { eye with { PassesTiles = true } }));
    }

    [Fact]
    public void LidRow_IsTheHighestEmptyRowInReach_AboveTheHead()
    {
        // Feet 18 (head 16): rows 8..15 are candidates; reach up to row 12.
        Assert.Equal(12, ShaftGuard.LidRow(Grid(), Shaft, (x, y) => y >= 12));
        // A rope through row 12 is skipped.
        var rope = Grid((x, y) => x == 21 && y == 12 ? '!' : null);
        Assert.Equal(13, ShaftGuard.LidRow(rope, Shaft, (x, y) => y >= 12));
        Assert.Null(ShaftGuard.LidRow(Grid(), Shaft, (x, y) => false));
        // Only 2 rows into the shaft: still on the surface, no lid.
        Assert.Null(ShaftGuard.LidRow(Grid(), Shaft with { FeetRow = 10 }, (x, y) => true));
        // 3 rows in: the top row fits above the head (feet 11, head 9, lid row 8).
        Assert.Equal(8, ShaftGuard.LidRow(Grid(), Shaft with { FeetRow = 11 }, (x, y) => true));
    }
}
