using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// explore's surface mode in the sim: legs to <see cref="ExploreTargets.Surface"/> targets, each walked by a
/// <see cref="MoveToSim"/> (the same loop the fuzz measures), like ExploreTask does in game. Seen in game (instance 0):
/// explore left surface:true over the corrupt surface died falling ~140 tiles into a chasm.
/// </summary>
public class ExploreSurfaceSimTests(ITestOutputHelper output)
{
    /// <summary>Surface travel over a chasm never drops into it: the falls left are the terrain's own steps (and
    /// before the fix, legs took a ledge 20+ rows down inside a chasm as the surface).</summary>
    private const int MaxDrop = 12;

    internal sealed record ExploreRun(int Covered, int Legs, int MaxFall, string? Hurt, string? Stop, int Ticks, int Dug, int Placed);

    /// <summary>Surface explore from <paramref name="start"/> along <paramref name="sign"/> for <paramref name="distance"/>
    /// tiles. <paramref name="fog"/>: the player's view (null = sees everything).</summary>
    internal static ExploreRun Run(ArrayTileGrid g, TilePoint start, int sign, int distance, FogGrid? fog = null,
        Action<string>? log = null, int maxLegs = 30, bool surface = true, int platforms = 150)
    {
        var sim = new MiniPhysics(g, start) { PickPower = 35, Platforms = platforms };
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 35, BuildItemCount: platforms), PlayerPhysics.Vanilla);
        ITileGrid view = (ITileGrid?)fog ?? g;
        var failed = new HashSet<TilePoint>();
        int legs = 0, stalls = 0, best = 0;
        string? stop = null;
        for (; legs < maxLegs; legs++)
        {
            var here = sim.StandingTile;
            fog?.Reveal(here);
            int along = (here.X - start.X) * sign;
            best = Math.Max(best, along);
            if (along >= distance - 1) break;
            int reach = Math.Min(40, Math.Max(1, distance - along));
            var target = surface
                ? ExploreTargets.Surface(view, here, sign, reach, new MovementProfile(), failed)
                : ExploreTargets.Ahead(view, here, sign, true, reach, 15, new MovementProfile(), failed);
            if (target is not { } t)
            {
                stop = $"no target at {here}";
                break;
            }
            log?.Invoke($"leg {legs}: {here} -> {t}");
            var move = new MoveToSim(g, sim, t, profile, new PathOptions(), log: null, fog: fog);
            var outcome = move.Run(sim.Ticks + 6000);
            log?.Invoke($"  {outcome} at {sim.StandingTile} {move.Reason}");
            if (sim.Hurt != null) break;
            if (outcome != MoveOutcome.Arrived) failed.Add(t);
            int now = (sim.StandingTile.X - start.X) * sign;
            if (now > best) stalls = 0;
            else if (++stalls >= 5)
            {
                stop = "no progress";
                break;
            }
        }
        int covered = (sim.StandingTile.X - start.X) * sign;
        return new ExploreRun(covered, legs, sim.MaxFallTiles, sim.Hurt, stop, sim.Ticks, sim.Mined.Count, sim.Placed.Count);
    }

    /// <summary>Everything above row <paramref name="skyRow"/> (the lit sky and the surface) is known, the rest is
    /// revealed around the player as it moves (dark chasms stay Unknown until the player is near).</summary>
    internal static FogGrid SkyFog(ArrayTileGrid g, int skyRow, int radius = 10)
    {
        var known = new bool[g.Width, g.Height];
        for (int y = 0; y < Math.Min(skyRow, g.Height); y++)
            for (int x = 0; x < g.Width; x++)
                known[x, y] = true;
        // The surface's top layer is lit too: a column's first solid tile and the air above it.
        for (int x = 0; x < g.Width; x++)
            for (int y = 0; y < g.Height; y++)
            {
                known[x, y] = true;
                if (g.Get(x, y).Kind != TileKind.Air) break;
            }
        return new FogGrid(g, known, radius);
    }

    public static IEnumerable<object[]> ChasmCases()
    {
        foreach (var f in new[] { "corruption_chasm", "corruption_chasm/m" })
            foreach (bool fog in new[] { false, true })
                yield return new object[] { f, fog };
    }

    [Theory]
    [MemberData(nameof(ChasmCases))]
    public void Surface_explore_over_corruption_chasms_never_falls_far(string fixture, bool fog)
    {
        var g = RealTerrainFuzzTests.Grid(fixture);
        int sign = 1;
        var start = ExploreTargets.SurfaceAt(g, 1, 15, new MovementProfile()) ?? throw new Exception("no start");
        var r = Run(g, start, sign, g.Width - 6, fog ? SkyFog(g, 15) : null, output.WriteLine);
        output.WriteLine($"{fixture} fog={fog}: {r}");
        Assert.Null(r.Hurt);
        Assert.True(r.MaxFall <= MaxDrop, $"fell {r.MaxFall} tiles");
    }

    /// <summary>Flat ground (row 20) with a chasm <paramref name="width"/> wide and 125 deep at x 50.., optionally with
    /// 1-tile ledges on its walls (corruption chasms have them); mirrored left-right on request.</summary>
    internal static ArrayTileGrid Chasm(int width, bool ledges, bool mirrored)
    {
        var b = new GridBuilder(120, 150).Fill(0, 20, 119, 149, '#').Fill(50, 20, 49 + width, 145, '.');
        if (ledges)
            for (int y = 30; y < 140; y += 15)
            {
                b.Put(50, y, '#');
                b.Fill(48 + width, y + 7, 49 + width, y + 7, '#'); // 2 wide: the body fits on it
            }
        var rows = mirrored ? b.Rows.Select(FollowerIntegrationTests.Mirror).ToArray() : b.Rows;
        return ArrayTileGrid.Parse(rows).Grid;
    }

    public static IEnumerable<object[]> SyntheticChasms()
    {
        foreach (int w in new[] { 5, 7, 9, 12 })
            foreach (bool ledges in new[] { false, true })
                foreach (int platforms in new[] { 0, 150 })
                    foreach (bool fog in new[] { false, true })
                        yield return new object[] { w, ledges, platforms, fog };
    }

    [Theory]
    [MemberData(nameof(SyntheticChasms))]
    public void Surface_explore_over_a_deep_chasm_never_falls_far(int width, bool ledges, int platforms, bool fog)
    {
        foreach (bool mirrored in new[] { false, true })
        {
            var g = Chasm(width, ledges, mirrored);
            var start = new TilePoint(mirrored ? 116 : 2, 19);
            var r = Run(g, start, mirrored ? -1 : 1, 100, fog ? SkyFog(g, 20) : null, output.WriteLine, platforms: platforms);
            output.WriteLine($"w={width} ledges={ledges} platforms={platforms} fog={fog} mirrored={mirrored}: {r}");
            Assert.Null(r.Hurt);
            Assert.True(r.MaxFall <= MaxDrop, $"fell {r.MaxFall} tiles");
        }
    }

    /// <summary>Engine scenario 30 (scripts/engine-test/scenarios/30-chasm-dark-*.json) offline: two chasms 7 and 10
    /// wide with ledges. Seen in the engine: a leg's target was a 1-wide ledge 19 rows down inside the 10-wide chasm
    /// (the pit test only looked 6 columns for the rim), so the walk built down into it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Surface_explore_over_scenario_30_chasms_stays_on_top(bool mirrored)
    {
        var b = new GridBuilder(140, 200).Fill(0, 40, 139, 170, 'X').Fill(50, 40, 56, 166, '.').Fill(80, 40, 89, 166, '.');
        for (int y = 12; y < 120; y += 15)
        {
            b.Put(50, 40 + y, 'X');
            b.Put(56, 40 + y + 7, 'X');
            b.Fill(80, 40 + y, 81, 40 + y, 'X');
            b.Put(89, 40 + y + 7, 'X');
        }
        var rows = mirrored ? b.Rows.Select(FollowerIntegrationTests.Mirror).ToArray() : b.Rows;
        var g = ArrayTileGrid.Parse(rows).Grid;
        var r = Run(g, new TilePoint(mirrored ? 125 : 13, 39), mirrored ? -1 : 1, 100, null, output.WriteLine, platforms: 100);
        output.WriteLine($"{r}");
        Assert.Null(r.Hurt);
        Assert.True(r.Covered >= 99, $"covered {r.Covered}");
        Assert.True(r.MaxFall <= 6, $"fell {r.MaxFall} tiles (flat ground: only jump arcs, nothing to fall into but the chasms)");
    }
}
