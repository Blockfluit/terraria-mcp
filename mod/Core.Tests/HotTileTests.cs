using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in the engine (hellbridge build without Obsidian Skin): a walk over a hellstone hill burnt the player to death.
/// Hot blocks ('%', <see cref="TileInfo.Hot"/>: Hellstone / Meteorite without fire-block immunity) are solid ground,
/// but never stepped onto or against: a detour, a short tunnel or a platform bridge over them wins, and with no cold
/// way the walk is refused (instance 0 died "Burnt to a crisp": 30 life a second while in contact). Only a walk that
/// starts in contact goes on through them, to get off (<see cref="Pathfinder.HotTouchPenalty"/> a step).
/// </summary>
public class HotTileTests(ITestOutputHelper output)
{
    private static MovementProfile Real(int pick = 0, int builds = 0) =>
        JumpModel.Apply(new MovementProfile(PickPower: pick, BuildItemCount: builds), PlayerPhysics.Vanilla);

    private PathResult Plan(ArrayTileGrid g, TilePoint s, TilePoint goal, MovementProfile p, PathOptions? o = null)
    {
        var r = Pathfinder.FindPath(g, s, goal, p, o ?? new PathOptions(AllowBuild: false));
        output.WriteLine(r.Success
            ? string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{(st.WorkTile is { } w ? "w" + w : "")}"))
            : r.FailureReason);
        return r;
    }

    /// <summary>Positions along the path (start excluded) whose body touches a hot tile: the floor under the feet or
    /// a tile beside the body.</summary>
    private static int HotTouches(ITileGrid g, PathResult r) => r.Steps.Count(st => Touches(g, st.Pos));

    private static bool Touches(ITileGrid g, TilePoint p)
    {
        if (g.Get(p.X, p.Y + 1).Hot || g.Get(p.X + 1, p.Y + 1).Hot) return true;
        for (int y = p.Y - 2; y <= p.Y; y++)
            if (g.Get(p.X - 1, y).Hot || g.Get(p.X + 2, y).Hot) return true;
        return false;
    }

    [Fact]
    public void Parse_Percent_IsHotSolidGround_AndRoundTrips()
    {
        var (g, _) = ArrayTileGrid.Parse("%");
        var t = g.Get(0, 0);
        Assert.True(t.Hot);
        Assert.True(t.IsStandable);
        Assert.True(t.LavaSource);
        Assert.Equal('%', ArrayTileGrid.GlyphOf(t));
    }

    /// <summary>Hot floor straight ahead, a cold way round on a shelf above (step-ups): the walk takes the shelf.</summary>
    [Fact]
    public void HotFloorStraightAhead_ColdShelfAbove_TakesTheShelf()
    {
        var (g, m) = new GridBuilder(40, 14).Fill(0, 12, 39, 13, 'X').Fill(8, 12, 30, 12, '%')
            .Fill(6, 9, 32, 9, '=')
            .Put(2, 11, 'S').Put(36, 11, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real());
        Assert.True(r.Success, r.FailureReason);
        Assert.True(HotTouches(g, r) <= 2, $"touches {HotTouches(g, r)}");
    }

    [Fact]
    public void SameStripOfPlainRock_IsJustWalked()
    {
        var (g, m) = new GridBuilder(40, 14).Fill(0, 12, 39, 13, 'X')
            .Fill(6, 9, 32, 9, '=')
            .Put(2, 11, 'S').Put(36, 11, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real());
        Assert.True(r.Success, r.FailureReason);
        Assert.All(r.Steps, st => Assert.Equal(MoveKind.Walk, st.Kind));
    }

    /// <summary>Since the instance-0 death "Burnt to a crisp": with no cold way the walk is refused, with the remedy.</summary>
    [Fact]
    public void LongHotFloor_WithNoOtherWay_IsRefusedWithTheRemedy()
    {
        var (g, m) = new GridBuilder(50, 12).Fill(0, 10, 49, 11, 'X').Fill(8, 10, 40, 10, '%')
            .Put(2, 9, 'S').Put(45, 9, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real());
        Assert.False(r.Success);
        Assert.Contains("burning blocks", r.FailureReason);
        Assert.Contains("Obsidian Skin Potion", r.FailureReason);
    }

    /// <summary>The same floor with platforms to build with: a bridge one row above it, never touching it.</summary>
    [Fact]
    public void LongHotFloor_WithPlatforms_BridgesOverIt()
    {
        var (g, m) = new GridBuilder(50, 12).Fill(0, 10, 49, 11, 'X').Fill(8, 10, 40, 10, '%')
            .Put(2, 9, 'S').Put(45, 9, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real(builds: 99), new PathOptions(AllowBuild: true));
        Assert.True(r.Success, r.FailureReason);
        Assert.Equal(0, HotTouches(g, r));
        Assert.Contains(r.Steps, st => st.Kind == MoveKind.BuildPlatform);
    }

    /// <summary>A walk that starts on the hot floor may go on over it, to get off: by the shortest way, and never back on.</summary>
    [Fact]
    public void StartingOnHotFloor_WalksOffTheShortWay()
    {
        var (g, m) = new GridBuilder(50, 12).Fill(0, 10, 49, 11, 'X').Fill(8, 10, 40, 10, '%')
            .Put(12, 9, 'S').Put(2, 9, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real());
        Assert.True(r.Success, r.FailureReason);
        Assert.Equal(m['G'], r.Steps[^1].Pos);
        // Hot positions only at the front of the path.
        bool left = false;
        foreach (var st in r.Steps)
        {
            bool hot = Touches(g, st.Pos);
            if (!hot) left = true;
            Assert.False(hot && left, $"back onto the hot floor at {st.Pos}");
        }
    }

    /// <summary>A goal on a hot floor resolves to the nearest cold stand; the walk never ends in contact.</summary>
    [Fact]
    public void GoalOnHotFloor_EndsOnAColdStandBeside()
    {
        var (g, m) = new GridBuilder(40, 12).Fill(0, 10, 39, 11, 'X').Fill(20, 10, 30, 10, '%')
            .Put(2, 9, 'S').Put(20, 9, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real());
        Assert.True(r.Success, r.FailureReason);
        var end = r.Steps[^1].Pos;
        Assert.False(Touches(g, end));
        Assert.False(g.Get(end.X + 2, end.Y + 1).Hot); // not even the floor's corner tile
        Assert.Equal(0, HotTouches(g, r));
    }

    /// <summary>Engine scenario 118: a jump over a vein's last two tiles, flush with the floor, landed on them (30 life
    /// each time). A flight that passes low over hot tiles is not planned.</summary>
    [Fact]
    public void JumpOverAHotStripFlushWithTheFloor_IsNotPlanned()
    {
        var (g, m) = new GridBuilder(30, 12).Fill(0, 10, 29, 11, 'X').Fill(12, 10, 13, 10, '%')
            .Put(4, 9, 'S').Put(22, 9, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real());
        Assert.False(r.Success);
        Assert.Contains("burning blocks", r.FailureReason);
    }

    /// <summary>A low hill capped with hellstone over an ash core (the hellbridge test's death: walked over the cap).
    /// With a pickaxe the walk tunnels through the ash and never touches the cap.</summary>
    [Fact]
    public void HellstoneCappedAshHill_WithAPickaxe_TunnelsThroughTheAsh()
    {
        var (g, m) = new GridBuilder(40, 16).Fill(0, 12, 39, 15, 'X')
            .Fill(14, 8, 23, 8, '%').Fill(14, 9, 23, 11, '#')
            .Put(4, 11, 'S').Put(32, 11, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real(pick: 100));
        Assert.True(r.Success, r.FailureReason);
        Assert.Equal(0, HotTouches(g, r));
        Assert.Contains(r.Steps, st => st.Kind == MoveKind.Dig);
    }

    [Fact]
    public void SameHill_FireImmune_ClimbsOverWithoutDigging()
    {
        // Fire immune: the cap is plain rock to the planner (GameTileGrid sets Hot only without fireWalk).
        var (g, m) = new GridBuilder(40, 16).Fill(0, 12, 39, 15, 'X')
            .Fill(14, 8, 23, 8, 'X').Fill(14, 9, 23, 11, '#')
            .Put(4, 11, 'S').Put(32, 11, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real(pick: 100));
        Assert.True(r.Success, r.FailureReason);
        Assert.DoesNotContain(r.Steps, st => st.Kind == MoveKind.Dig);
    }

    [Fact]
    public void SameHill_NoPickaxe_IsRefused()
    {
        var (g, m) = new GridBuilder(40, 16).Fill(0, 12, 39, 15, 'X')
            .Fill(14, 8, 23, 8, '%').Fill(14, 9, 23, 11, '#')
            .Put(4, 11, 'S').Put(32, 11, 'G').Parse();
        var r = Plan(g, m['S'], m['G'], Real());
        Assert.False(r.Success);
        Assert.Contains("burning blocks", r.FailureReason);
    }
}
