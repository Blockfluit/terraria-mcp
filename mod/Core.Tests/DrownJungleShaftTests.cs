using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Fourth drowning (instance 0, Underground Jungle): explore down 500 from (5784,725), the bottom of an old 2-wide shaft
/// under the jungle base, drowned at (5778,915) ("Bot tried to drink a lake.", full life, no damage). Fixture
/// (Fixtures/RealTerrain/drown_jungle_shaft.txt, x 5740-5820, y 880-940): a cave room whose right half floors on a
/// lake's surface (row 893, x 5774-5790) over a pit flooded down to ~915 (x 5771-5781), 23 rows of water.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class DrownJungleShaftTests(ITestOutputHelper output)
{
    private const int OX = 5740, OY = 880;
    private static TilePoint P(int x, int y) => new(x - OX, y - OY);
    private static string W(TilePoint p) => $"({p.X + OX},{p.Y + OY})";
    private static ArrayTileGrid Grid() => RealTerrainFuzzTests.Grid("drown_jungle_shaft");

    private static MovementProfile Real() =>
        JumpModel.Apply(new MovementProfile(PickPower: 100, BuildItemCount: 100), PlayerPhysics.Vanilla);

    private static MovementProfile EscapeProfile() =>
        Real() with { MaxSubmergedSteps = BreathMath.MaxSteps };

    [Fact]
    public void PitBottom_AirIsOutOfTheOldRadius_TheWalkOutFindsIt()
    {
        var g = Grid();
        var body = P(5778, 914);
        // The player feels what it touches (GameTileGrid.Touching): the unseen bottom under it is the pit's floor.
        for (int y = body.Y - 3; y <= body.Y + 1; y++)
            for (int x = body.X - 1; x <= body.X + 2; x++)
                if (g.Get(x, y).Kind == TileKind.Unknown) g.Set(x, y, new TileInfo(TileKind.Solid, 55));
        Assert.True(SurfaceDirection.HeadInLiquid(g, body));
        var c = SurfaceDirection.Choose(g, body, canSwim: false, startIsAir: false);
        output.WriteLine($"swim/wade: found {c.Found} through unknown {c.ThroughUnknown} standing {c.Standing} air {(c.Air is { } ca ? W(ca) : "-")}: " + string.Join(" ", c.Path.Select(W)));
        // No way to stand with the head out (at most the top of a water jump up the pit's sloped wall, sinking back):
        // build/dig out at once, and start surfacing early (trapped).
        Assert.False(c.Known && c.Standing);
        Assert.True(AirEscape.Wanted(c.Known, 200, 200, c.Standing));
        var stands = AirEscape.StandsNear(g, body);
        var goal = AirEscape.Nearest(stands, body)!.Value;
        output.WriteLine($"goal {W(goal)}");
        var r = Pathfinder.FindPath(g, body, goal, EscapeProfile(), new PathOptions(GoalTolerance: 0, GoalSet: stands, DigUnknown: true));
        output.WriteLine($"{r.Success} {r.FailureReason} " + string.Join(" ", r.Steps.Select(st => $"{st.Kind}{W(st.Pos)}")));
        Assert.True(r.Success, r.FailureReason);
        Assert.Contains(r.Steps, st => st.Kind == MoveKind.BuildPlatform);
        Assert.False(SurfaceDirection.HeadInLiquid(g, r.Steps[^1].Pos));
    }

    [Fact]
    public void ExploreDown_FromTheRoom_LegsAndRoutesStayOutOfTheLake()
    {
        var g = Grid();
        int n = 0;
        for (int y = 0; y <= 14; y++)
            for (int x = 0; x < 60; x++)
            {
                var s = new TilePoint(x, y);
                if (!Pathfinder.CanStand(g, s) || ExploreTargets.Wet(g, s) || ExploreTargets.HasUnknown(g, s)) continue;
                var t = ExploreTargets.Ahead(g, s, 1, horizontal: false, reach: 40, lateral: 15, new MovementProfile(), Array.Empty<TilePoint>());
                if (t is not { } tt) continue;
                Assert.False(ExploreTargets.Wet(g, tt));
                var r = Pathfinder.FindPath(g, s, tt, Real(), new PathOptions(GoalTolerance: 1));
                if (!r.Success) continue;
                n++;
                Assert.True(r.MaxSubmergedRun <= Real().MaxSubmergedSteps, $"{W(s)} -> {W(tt)}: {r.MaxSubmergedRun} under");
                // Never into the lake's deep part (the pit: x 5771-5781 below its surface row 893).
                Assert.DoesNotContain(r.Steps, st => st.Pos.Y + OY > 895 && st.Pos.X + OX is >= 5771 and <= 5781);
            }
        Assert.True(n > 20);
    }
}
