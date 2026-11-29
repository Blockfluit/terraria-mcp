using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Interact;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Tests;

/// <summary>loot_chest / open_chest / move_to at a chest: stand anywhere within vanilla's interaction range.</summary>
public class InteractStandsTests
{
    // The real case (a Gold Chest in a pocket 2 tiles high, 'C' its bottom-left tile, 'c' the rest): the body (3 tall)
    // fits nowhere within 3 tiles of the chest's floor; the corridor on the left is 3 high.
    private static readonly string[] LowPocket =
    {
        "####################",
        "####################",
        "S......#############",
        ".......#.cc....#####",
        ".......#.Cc....#####",
        "####################",
        "####################",
    };

    private static ArrayTileGrid Grid(string[] rows, out Dictionary<char, TilePoint> marks)
    {
        // 'c' is not a marker glyph: the chest's other tiles are plain air to the grid (furniture doesn't block).
        var (g, m) = ArrayTileGrid.Parse(rows.Select(r => r.Replace('c', '.').Replace('C', 'A')).ToArray());
        marks = m;
        return g;
    }

    [Fact]
    public void InRangeFrom_HoldsForEveryPositionThatRoundsToTheTile()
    {
        const int ox = 20, oy = 10;
        int inRange = 0;
        for (int x = 8; x <= 32; x++)
            for (int y = 2; y <= 20; y++)
            {
                var t = new TilePoint(x, y);
                if (!InteractStands.InRangeFrom(t, ox, oy, 2, 2, 5, 4)) continue;
                inRange++;
                float top = (y + 1) * 16f - 42;
                for (float left = x * 16 - 1.5f; left < x * 16 + 14; left += 0.5f)
                {
                    Assert.Equal(t, NavMath.StandingTile(NavMath.FromPixels(left, top, 0, 0)));
                    bool any = false;
                    for (int ty = oy; ty < oy + 2; ty++)
                        for (int tx = ox; tx < ox + 2; tx++)
                            any |= InteractMath.InTileInteractionRange(left, top, 20, 42, 5, 4, tx, ty);
                    Assert.True(any, $"{t} left={left}");
                }
            }
        Assert.True(inRange > 60, $"{inRange} stands in range");
        Assert.True(InteractStands.InRangeFrom(new TilePoint(15, 11), ox, oy, 2, 2, 5, 4));   // 5 tiles left of the chest
        Assert.False(InteractStands.InRangeFrom(new TilePoint(14, 11), ox, oy, 2, 2, 5, 4));  // 6 left: not from everywhere in that tile
        Assert.False(InteractStands.InRangeFrom(new TilePoint(20, 2), ox, oy, 2, 2, 5, 4));   // far above
    }

    [Fact]
    public void ChestInALowPocket_PlainGoalIsNotStandable_AStandInReachIs()
    {
        var g = Grid(LowPocket, out var m);
        var chest = m['A'];
        // The old walk: the chest's floor tile, tolerance 2.
        var plain = Pathfinder.FindPath(g, m['S'], chest, new MovementProfile(), new PathOptions(AllowDig: false, GoalTolerance: 2));
        Assert.False(plain.Success);
        Assert.StartsWith("goal_not_standable", plain.FailureReason);

        var stands = InteractStands.Find(g, chest.X, chest.Y - 1, 2, 2, 5, 4);
        Assert.NotEmpty(stands);
        Assert.All(stands, s => Assert.True(Pathfinder.CanStand(g, s)));
        Assert.Contains(new TilePoint(5, 4), stands); // the corridor's end, 4 columns left of the chest, behind the wall
        var r = Pathfinder.FindPath(g, m['S'], chest, new MovementProfile(), new PathOptions(AllowDig: false, GoalTolerance: 0, GoalSet: stands));
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(r.Steps[^1].Pos, stands);
    }

    [Fact]
    public void ChestWalledIn_NoKnownStand_DigToGoalDigsOne()
    {
        // No open cell in reach at all: the walk digs the body a place at the chest (the rows above it).
        string[] rows =
        {
            "####################",
            "S...################",
            "....################",
            "....########cc######",
            "....########Cc######",
            "####################",
            "####################",
        };
        var g = Grid(rows, out var m);
        var chest = m['A'];
        Assert.Empty(InteractStands.Find(g, chest.X, chest.Y - 1, 2, 2, 5, 4).Where(s => s.X > 4));
        var profile = new MovementProfile { PickPower = 100 };
        var r = Pathfinder.FindPath(g, m['S'], chest, profile, new PathOptions(AllowDig: true, GoalTolerance: 0, DigToGoal: true));
        Assert.True(r.Success, r.FailureReason);
        var end = r.Steps[^1].Pos;
        Assert.True(InteractStands.InRangeFrom(end, chest.X, chest.Y - 1, 2, 2, 5, 4), $"ends at {end}");
        Assert.Contains(r.Steps, s => s.Kind == MoveKind.Dig);
    }

    [Fact]
    public void ExplainWalkFailure_TurnsGoalNotStandableIntoAdvice()
    {
        string s = InteractStands.ExplainWalkFailure("goal_not_standable: no standable position within 3 tiles of (5,5)", "Gold Chest at (5,4)", 5, 4);
        Assert.StartsWith("no place to stand within reach of Gold Chest at (5,4) (5 tiles across, 4 up/down)", s);
        Assert.Equal("unreachable: searched 9 nodes", InteractStands.ExplainWalkFailure("unreachable: searched 9 nodes", "x", 5, 4));
    }
}
