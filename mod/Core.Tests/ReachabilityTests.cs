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

    /// <summary>A grid with background walls where <paramref name="wall"/> says so.</summary>
    private sealed class WallGrid(ITileGrid inner, Func<int, int, bool> wall) : ITileGrid
    {
        public TileInfo Get(int x, int y)
        {
            var t = inner.Get(x, y);
            return t.Kind == TileKind.Unknown ? t : t with { Wall = wall(x, y) };
        }
    }

    private static readonly CellRect Spider = new(20, 8, 21, 9);

    [Fact]
    public void Climber_CrawlsOverBackgroundWalls_ToThePlayer()
    {
        // A wall spider high up (rows 8-9) with background walls everywhere: it crawls down to the player.
        var g = new WallGrid(Grid(), (_, _) => true);
        var r = new Reachability();
        Assert.True(r.CanReach(g, ReachMove.Climber, Spider, Player, false));
        Assert.Equal(ReachWhy.Climb, r.LastWhy);
    }

    [Fact]
    public void Climber_BehindASolidWall_Unreachable_EvenWithBackgroundWallsEverywhere()
    {
        // A solid wall at column 28 up to row 5 (the top 5 rows open, far above): background walls don't let it through.
        var g = new WallGrid(Grid((x, y) => x == 28 && y >= 3 ? '#' : null), (_, _) => true);
        // (Only over the top: rows 0-2 are inside the search box when the spider is high up; keep it low.)
        Assert.False(new Reachability().CanReach(g, ReachMove.Climber, new CellRect(20, 16, 21, 17), Player, false));
    }

    [Fact]
    public void Climber_ClosedPocketWithWalls_Unreachable()
    {
        // A spider in a closed stone pocket (columns 10-16, rows 10-15) full of background walls, the player outside.
        var g = new WallGrid(Grid((x, y) => x >= 9 && x <= 17 && y >= 9 && y <= 16 && !(x >= 10 && x <= 16 && y >= 10 && y <= 15) ? '#' : null),
            (_, _) => true);
        Assert.False(new Reachability().CanReach(g, ReachMove.Climber, new CellRect(12, 12, 13, 13), Player, false));
    }

    [Fact]
    public void Climber_WithoutBackgroundWalls_IsAWalker_CantCrossTheAir()
    {
        // The spider on a ledge (columns 14-20, row 10) high over a deep chasm (columns 10-25 open down to row 28);
        // without walls it can only walk off, into the chasm: the player beyond the chasm is out of reach.
        var g = Grid((x, y) => (y == 10 && x >= 14 && x <= 20) ? '#' : x >= 10 && x <= 25 && y >= 20 && y < 29 ? '.' : null);
        var noWalls = new WallGrid(g, (_, _) => false);
        var spider = new CellRect(16, 8, 17, 9);
        var rim = new CellRect(27, 17, 28, 19);
        Assert.False(new Reachability().CanReach(noWalls, ReachMove.Climber, spider, rim, false));
        // With walls behind the air it crawls across.
        var walls = new WallGrid(g, (_, _) => true);
        Assert.True(new Reachability().CanReach(walls, ReachMove.Climber, spider, rim, false));
    }

    [Fact]
    public void UnknownRock_BetweenTwoLitRooms_DoesNotLetTheSearchAround()
    {
        // Solid everywhere; two lit rooms (columns 10-16 and 26-34, rows 14-19) whose faces are seen; the rock between and
        // around them never was (unknown). Before: every unknown cell open, the search went around through the rock.
        var g = Grid((x, y) =>
        {
            bool roomA = x >= 10 && x <= 16 && y >= 14 && y <= 19, roomB = x >= 26 && x <= 34 && y >= 14 && y <= 19;
            if (roomA || roomB) return '.';
            bool faceA = x >= 9 && x <= 17 && y >= 13 && y <= 20, faceB = x >= 25 && x <= 35 && y >= 13 && y <= 20;
            return faceA || faceB ? '#' : '?';
        });
        var r = new Reachability();
        Assert.False(r.CanReach(g, ReachMove.Walker, Zombie(12), Player, false));
        Assert.False(r.CanReach(g, ReachMove.Flyer, new CellRect(12, 15, 13, 16), Player, false));
        Assert.False(r.CanReach(new WallGrid(g, (_, _) => true), ReachMove.Climber, new CellRect(12, 15, 13, 16), Player, false));
    }

    [Fact]
    public void UnknownCells_NextToSeenOpenOnes_StillCountAsOpen_AndAreTheReason()
    {
        // The wall at column 28 has an unseen 3-cell gap at the player's feet: open (next to seen air), reason unknown-cells.
        var g = Grid((x, y) => x == 28 && y >= 5 ? y >= 17 ? '?' : '#' : null);
        var r = new Reachability();
        Assert.True(r.CanReach(g, ReachMove.Walker, Zombie(24), Player, false));
        Assert.Equal(ReachWhy.UnknownCells, r.LastWhy);
        Assert.True(r.CanReach(Grid(), ReachMove.Walker, Zombie(20), Player, false));
        Assert.Equal(ReachWhy.Walk, r.LastWhy);
    }

    [Fact]
    public void UnknownDarkTunnel_LongerThanTheSpan_CountsAsClosed()
    {
        // Solid rock with the player's room (columns 28-34) seen, and an unseen tunnel (rows 17-19) from column 5 to 27:
        // the zombie in a lit spot at its far end (columns 5-7, seen) can't be followed through 20 unseen cells.
        var g = Grid((x, y) =>
        {
            if (x >= 28 && x <= 34 && y >= 14 && y <= 19) return '.';
            if (x >= 4 && x <= 8 && y >= 16 && y <= 20) return x >= 5 && x <= 7 && y >= 17 && y <= 19 ? '.' : '#';
            if (x >= 27 && x <= 35 && y >= 13 && y <= 20) return '#';
            return y >= 17 && y <= 19 && x > 8 && x < 28 ? '?' : '?';
        });
        Assert.False(new Reachability().CanReach(g, ReachMove.Walker, Zombie(5), Player, false));
    }

    [Fact]
    public void BigClosedCave_FlyerNextToIt_SearchedToTheEnd_NotABudgetYes()
    {
        // A 50x9 closed cave under the floor full of air (more positions than the old 2000-node budget allowed a flyer),
        // the player on the floor above: the flyer in the cave is searched to the end and can't get out.
        var rows = new List<string>();
        for (int y = 0; y < 60; y++)
        {
            var row = new char[90];
            for (int x = 0; x < 90; x++)
                row[x] = y < 20 ? '.' : (y >= 22 && y <= 50 && x >= 4 && x <= 85) ? '.' : '#';
            rows.Add(new string(row));
        }
        var g = ArrayTileGrid.Parse(rows.ToArray()).Grid;
        var r = new Reachability();
        Assert.False(r.CanReach(g, ReachMove.Flyer, new CellRect(30, 30, 31, 31), Player, false));
        Assert.Equal(ReachWhy.None, r.LastWhy);
    }

    [Fact]
    public void Why_NamesTheShortCircuitReasons()
    {
        ReachWhy Walk() => ReachWhy.Walk;
        Assert.Equal(ReachWhy.Dig, Reachability.Why(true, false, false, false, false, Walk));
        Assert.Equal(ReachWhy.Boss, Reachability.Why(false, true, false, false, false, Walk));
        Assert.Equal(ReachWhy.Contact, Reachability.Why(false, false, true, false, false, Walk));
        Assert.Equal(ReachWhy.Shot, Reachability.Why(false, false, false, true, false, Walk));
        Assert.Equal(ReachWhy.Shot, Reachability.Why(false, false, false, false, true, Walk));
        Assert.Equal(ReachWhy.Walk, Reachability.Why(false, false, false, false, false, Walk));
    }

    [Fact]
    public void DarkChasm_ItsUnseenTopRow_IsNoBridge()
    {
        // An 8-wide chasm (columns 18-25) whose inside was never seen: before, its unseen top row counted as floor and the
        // zombie walked straight across. Now it falls in and the unseen rock under the unseen cells is no floor.
        var g = Grid((x, y) => x >= 18 && x <= 25 && y >= 20 ? '?' : null);
        var r = new Reachability();
        Assert.False(r.CanReach(g, ReachMove.Walker, Zombie(10), Player, false));
        // A 3-wide dark hole is jumped.
        var hole = Grid((x, y) => x >= 22 && x <= 24 && y >= 20 ? '?' : null);
        Assert.True(r.CanReach(hole, ReachMove.Walker, Zombie(15), Player, false));
    }

    [Fact]
    public void LitHostile_OnAnUnseenFloor_StillWalks()
    {
        // The floor under the zombie (columns 10-11, row 20) was never seen: it stands there, so it walks off it.
        var g = Grid((x, y) => y == 20 && x >= 8 && x <= 13 ? '?' : null);
        Assert.True(new Reachability().CanReach(g, ReachMove.Walker, Zombie(10), Player, false));
    }
}
