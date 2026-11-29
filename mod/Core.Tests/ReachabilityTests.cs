using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class ReachabilityTests
{
    // A floor on row 20 (feet row 19), 60 columns, open sky above; the player stands at columns 30-31, rows 17-19.
    private static ITileGrid Grid(Func<int, int, char?>? edit = null)
    {
        var rows = new List<string>();
        for (int y = 0; y < 30; y++)
        {
            var row = new char[60];
            for (int x = 0; x < 60; x++)
            {
                char c = y >= 20 ? '#' : '.';
                if (edit?.Invoke(x, y) is { } e) c = e;
                row[x] = c;
            }
            rows.Add(new string(row));
        }
        return ArrayTileGrid.Parse(rows.ToArray()).Grid;
    }

    private static readonly CellRect Player = new(30, 17, 31, 19);
    private static CellRect Zombie(int x, int feet = 19) => new(x, feet - 2, x + 1, feet);

    private static bool Reach(ITileGrid g, CellRect body, ReachMove move = ReachMove.Walker, bool doors = false) =>
        new Reachability().CanReach(g, move, body, Player, doors);

    [Fact]
    public void OpenGround_Reachable() => Assert.True(Reach(Grid(), Zombie(20)));

    [Fact]
    public void TallWallOneWide_Unreachable()
    {
        var g = Grid((x, y) => x == 28 && y >= 5 ? '#' : null);
        Assert.False(Reach(g, Zombie(26)));
        Assert.False(Reach(g, Zombie(10)));
    }

    [Fact]
    public void WallWithAnOpening_Reachable()
    {
        var g = Grid((x, y) => x == 28 && y >= 5 && y < 17 ? '#' : null);
        Assert.True(Reach(g, Zombie(26)));
    }

    [Fact]
    public void LowWall_JumpedOver()
    {
        var g = Grid((x, y) => x == 28 && y >= 15 ? '#' : null); // 5 rows tall
        Assert.True(Reach(g, Zombie(24)));
    }

    [Fact]
    public void ClosedDoor_StopsWalkersThatCantOpenIt()
    {
        // A wall up to the top with a 3-tall door at rows 17-19.
        var g = Grid((x, y) => x == 28 ? y is >= 17 and < 20 ? '|' : '#' : null);
        Assert.False(Reach(g, Zombie(24)));
        Assert.True(Reach(g, Zombie(24), doors: true));
        Assert.False(Reach(g, new CellRect(24, 10, 25, 11), ReachMove.Flyer, doors: false));
    }

    [Fact]
    public void ClosedRoom_Unreachable()
    {
        // Player inside walls at 27 and 34, a roof on row 15.
        var g = Grid((x, y) => (x is 27 or 34 && y >= 15) || (y == 15 && x >= 27 && x <= 34) ? '#' : null);
        Assert.False(Reach(g, Zombie(15)));
        Assert.False(Reach(g, new CellRect(30, 8, 31, 9), ReachMove.Flyer));
        Assert.False(Reach(g, Zombie(15), ReachMove.Hopper));
        Assert.True(Reach(g, Zombie(15), ReachMove.PassesTiles));
    }

    [Fact]
    public void DeepGap_TooWideToJump_Unreachable()
    {
        // A chasm in columns 18-25, 9 rows deep: walkers fall in and can't climb out.
        var g = Grid((x, y) => x >= 18 && x <= 25 && y >= 20 && y < 29 ? '.' : null);
        Assert.False(Reach(g, Zombie(10)));
        // A zombie already at its bottom can't get out either.
        Assert.False(Reach(g, Zombie(20, 28)));
        // A flyer crosses it.
        Assert.True(Reach(g, new CellRect(10, 15, 11, 16), ReachMove.Flyer));
    }

    [Fact]
    public void NarrowHole_JumpedOver()
    {
        var g = Grid((x, y) => x >= 22 && x <= 24 && y >= 20 && y < 29 ? '.' : null);
        Assert.True(Reach(g, Zombie(15)));
    }

    [Fact]
    public void UnderTheFloor_Unreachable()
    {
        // A cave below the floor (rows 22-26), walled in.
        var g = Grid((x, y) => y >= 22 && y <= 26 && x >= 5 && x <= 55 ? '.' : null);
        Assert.False(Reach(g, Zombie(28, 26)));
        Assert.False(Reach(g, new CellRect(28, 23, 29, 24), ReachMove.Flyer));
    }

    [Fact]
    public void PlatformFloor_DroppedThroughTowardThePlayerBelow()
    {
        // The player on the floor; the zombie on a platform row 13 above it.
        var g = Grid((x, y) => y == 14 && x >= 20 && x <= 40 ? '=' : null);
        Assert.True(Reach(g, Zombie(25, 13)));
    }

    [Fact]
    public void UnknownCells_CountAsOpen()
    {
        var g = Grid((x, y) => x == 28 && y >= 5 ? y >= 17 ? '?' : '#' : null);
        Assert.True(Reach(g, Zombie(24)));
    }

    [Fact]
    public void Touching_IsReachable_AndBudgetIsBounded()
    {
        Assert.True(Reach(Grid((x, y) => x == 28 ? '#' : null), Zombie(29)));
        var r = new Reachability();
        r.CanReach(Grid(), ReachMove.Flyer, new CellRect(1, 1, 2, 2), Player, false);
        Assert.InRange(r.LastNodes, 0, Reachability.MaxNodes + 1);
    }

    [Fact]
    public void Threatens_ShortCircuitsBeforeTheWalk()
    {
        bool asked = false;
        bool Walk() { asked = true; return false; }
        Assert.True(Reachability.Threatens(true, false, false, false, false, Walk));
        Assert.True(Reachability.Threatens(false, false, false, true, false, Walk));
        Assert.True(Reachability.Threatens(false, false, false, false, true, Walk));
        Assert.True(Reachability.Threatens(false, false, true, false, false, Walk));
        Assert.False(asked);
        Assert.False(Reachability.Threatens(false, false, false, false, false, Walk));
        Assert.True(asked);
    }

    [Fact]
    public void ChasmEdge_PlayerAtTheRim_ZombiesInAndAcrossAreOut()
    {
        // Engine scenario 99-reach-gap-*: a 12-wide chasm 10 deep (columns 18-29), the player at its right rim.
        var g = Grid((x, y) => x >= 18 && x <= 29 && y >= 20 && y < 29 ? '.' : null);
        var rim = new CellRect(31, 17, 32, 19);
        var r = new Reachability();
        for (int x = 18; x <= 28; x++) Assert.False(r.CanReach(g, ReachMove.Walker, Zombie(x, 28), rim, false), $"pit {x}");
        for (int x = 2; x <= 16; x++) Assert.False(r.CanReach(g, ReachMove.Walker, Zombie(x), rim, false), $"left {x}");
    }

    [Fact]
    public void AJump_NeverReachesThroughAWall()
    {
        // The player right behind the wall at 28 (columns 29-30), the zombie pressed against its other side.
        var g = Grid((x, y) => x == 28 && y >= 5 ? '#' : null);
        Assert.False(new Reachability().CanReach(g, ReachMove.Walker, Zombie(26), new CellRect(29, 17, 30, 19), false));
    }

    [Fact]
    public void PlayerInTheAirAbove_IsReachedByAJump()
    {
        // The player 4 rows up (dodging in the air), a goblin right below it on the floor.
        var air = new CellRect(30, 13, 31, 15);
        Assert.True(new Reachability().CanReach(Grid(), ReachMove.Walker, Zombie(29), air, false));
        // Not through a ceiling over the goblin's whole floor; a slab it can walk around and jump onto, yes.
        var closed = Grid((x, y) => y == 16 ? '#' : null);
        Assert.False(new Reachability().CanReach(closed, ReachMove.Walker, new CellRect(29, 17, 30, 19), new CellRect(30, 12, 31, 14), false));
        var slab = Grid((x, y) => y == 16 && x >= 26 && x <= 34 ? '#' : null);
        Assert.True(new Reachability().CanReach(slab, ReachMove.Walker, new CellRect(29, 17, 30, 19), new CellRect(30, 12, 31, 14), false));
    }
}
