using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tests.Sim;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Seen in play (instance 0, two drownings and a Nymph death at one cavern lake): the player collected Life Crystals on
/// the floor of a lake 10 rows deep (x3905-3980, y1354-1363) under a row it had built at y1353 (Stone Block over
/// x3938-3946 when the platforms ran out, platforms x3947-3980). The surfacing reflex logged "no way to swim up" and
/// walked out toward (3942,1363) / (3943,1363) in turn, both on the lake's floor, while the breath went from 200 to 0.
/// Cause: rubble piles, pots and platforms on the floor hold water, but the grid read them as dry tiles (their kind
/// was returned before the liquid was looked at), so the reflex saw air pockets there. Fixture
/// (Fixtures/RealTerrain/drown_lake_floor.txt): the fair-vision tiles after the death, those cells marked as holding water.
/// </summary>
[Collection(RealTerrainCollection.Name)]
public class DrownLakeFloorTests(ITestOutputHelper output)
{
    private const int OX = 3900, OY = 1300;
    private static TilePoint P(int x, int y) => new(x - OX, y - OY);
    private static string W(TilePoint p) => $"({p.X + OX},{p.Y + OY})";
    private static ArrayTileGrid Grid() => RealTerrainFuzzTests.Grid("drown_lake_floor");

    private static bool HeadDryOnGrid(ITileGrid g, TilePoint body) =>
        !SurfaceDirection.HeadInLiquid(g, body) && g.Get(body.X, body.Y - 2).Kind != TileKind.Unknown
        && g.Get(body.X + 1, body.Y - 2).Kind != TileKind.Unknown;

    [Theory]
    [InlineData(3942, 1363)]
    [InlineData(3943, 1363)]
    [InlineData(3939, 1362)]
    [InlineData(3957, 1363)]
    [InlineData(3941, 1360)]
    public void FloorPockets_AreNotAir(int x, int y)
    {
        var g = Grid();
        var body = P(x, y);
        foreach (bool swim in new[] { false, true })
        {
            var c = SurfaceDirection.Choose(g, body, canSwim: swim, startIsAir: false);
            output.WriteLine($"swim={swim} air={(c.Air is { } a ? W(a) : "-")} standing={c.Standing} known={c.Known}");
            if (c.Air is { } air)
            {
                Assert.True(HeadDryOnGrid(g, air), $"target {W(air)} has its head under");
                Assert.True(air.Y <= 1355 - OY, $"target {W(air)} below the lake's surface");
            }
        }
        var stands = AirEscape.StandsNear(g, body);
        Assert.NotEmpty(stands);
        Assert.All(stands, s => Assert.True(HeadDryOnGrid(g, s), $"stand {W(s)} has its head under"));
        // Dry stands lie above the lake or in the dry tunnel east of its wall (x 3963+), never on its floor.
        Assert.All(stands, s => Assert.False(s.X + OX < 3962 && s.Y + OY > 1355, $"stand {W(s)} on the lake's floor"));
    }

    [Fact]
    public void FixtureGlyphs_RoundTrip()
    {
        var g = Grid();
        Assert.True(g.Get(P(3942, 1362)).ThinLiquid);
        Assert.Equal(TileKind.Platform, g.Get(P(3942, 1362)).Kind);
        Assert.Equal('+', ArrayTileGrid.GlyphOf(g.Get(P(3942, 1362))));
        Assert.Equal(',', ArrayTileGrid.GlyphOf(g.Get(P(3943, 1362))));
        Assert.Equal('.', ArrayTileGrid.GlyphOf(g.Get(P(3920, 1350))));
    }

    /// <summary>The walk out (build/dig, as the reflex runs it) from the floor where the player drowned gets the head
    /// into real air well within the breath the reflex starts with when trapped (80 % of 200 x 7 ticks).</summary>
    [Theory]
    [InlineData(3942, 1363, true)]
    [InlineData(3943, 1363, true)]
    [InlineData(3939, 1362, true)]
    [InlineData(3957, 1363, true)]
    [InlineData(3942, 1363, false)]
    [InlineData(3957, 1363, false)]
    public void Sim_WalkOut_ReachesRealAir(int x, int y, bool platforms)
    {
        var g = Grid();
        var body = P(x, y);
        var stands = AirEscape.StandsNear(g, body);
        var goal = AirEscape.Nearest(stands, body)!.Value;
        var profile = JumpModel.Apply(new MovementProfile(PickPower: 65, BuildItemCount: 50,
            BuildPlatformCount: platforms ? 50 : 0, MaxSubmergedSteps: BreathMath.MaxSteps), PlayerPhysics.Vanilla);
        var sim = new MiniPhysics(g, body) { PickPower = 65, Platforms = platforms ? 50 : 0, Blocks = platforms ? 0 : 50 };
        var move = new MoveToSim(g, sim, goal, profile, new PathOptions(GoalTolerance: 0, GoalSet: stands, DigUnknown: true),
            tolerance: 0, log: output.WriteLine);
        var outcome = move.Run(2000);
        output.WriteLine($"goal {W(goal)}: {outcome} {move.Reason} after {sim.Ticks} ticks at {W(sim.StandingTile)}");
        Assert.Equal(MoveOutcome.Arrived, outcome);
        Assert.True(HeadDryOnGrid(g, sim.StandingTile));
        Assert.True(sim.Ticks < 0.8 * BreathMath.VanillaBreathMax * BreathMath.VanillaTicksPerBreath, $"{sim.Ticks} ticks");
    }

    /// <summary>A pond 8 rows deep (a water jump off its floor gets the head out at the top) with stairs up its left end:
    /// rows 0..4 air, water x 3..44 rows 5..12, floor row 13, stairs x 3..10 rising to the shore (row 5) at x 0..2.</summary>
    private static ArrayTileGrid Pond()
    {
        var b = new GridBuilder(48, 18).Fill(0, 0, 47, 17, '#').Fill(0, 0, 47, 4, '.').Fill(3, 5, 44, 12, '~');
        for (int x = 3; x <= 10; x++) b.Fill(x, 13 - (11 - x), x, 12, '#'); // step x rises one row per column to the left
        return b.Parse().Grid;
    }

    [Fact]
    public void LowBreath_TakesTheNearAirAtAJumpsTop_OverTheFarShore()
    {
        var g = Pond();
        var body = new TilePoint(15, 12);
        var full = SurfaceDirection.Choose(g, body, canSwim: false, startIsAir: false);
        var low = SurfaceDirection.Choose(g, body, canSwim: false, startIsAir: false, breathTicks: 40);
        output.WriteLine($"full: {full.Air} standing {full.Standing}; low: {low.Air} standing {low.Standing}");
        Assert.True(full.Standing, "with the breath for it: the shore, where it can stand and breathe");
        Assert.False(low.Standing, "low breath: the nearest air (the top of a water jump) first");
        Assert.True(low.Air!.Value.Y < 7);
    }

    [Fact]
    public void Prefer_KeepsTheAirBeingSteeredFor_WhenAnotherIsBarelyCheaper()
    {
        // Two dry stands at equal distance on either side of a submerged body: the one chosen before stays chosen.
        var b = new GridBuilder(30, 14).Fill(0, 0, 29, 13, '#').Fill(1, 1, 28, 10, '.').Fill(1, 4, 28, 10, '~');
        var g = b.Parse().Grid;
        var body = new TilePoint(14, 10);
        foreach (bool swim in new[] { false, true })
        {
            var free = SurfaceDirection.Choose(g, body, canSwim: swim, startIsAir: false);
            var mirror = new TilePoint(2 * body.X - free.Air!.Value.X, free.Air.Value.Y);
            var kept = SurfaceDirection.Choose(g, body, canSwim: swim, startIsAir: false, prefer: mirror);
            output.WriteLine($"swim={swim} free {free.Air} mirror {mirror} kept {kept.Air}");
            Assert.Equal(mirror, kept.Air);
        }
    }

    /// <summary>The Surfacer in the MiniPhysics sim from the floor of the fixture's lake (no Flippers): it never
    /// flips between targets more than a couple of times and gets the head into real air.</summary>
    [Theory]
    [InlineData(3942, 1363)]
    [InlineData(3920, 1363)]
    public void Sim_Surfacer_GetsTheHeadOut_WithoutFlipFlopping(int x, int y)
    {
        var g = Grid();
        var sim = new MiniPhysics(g, P(x, y));
        var s = new Surfacer(canSwim: false);
        int t = 0;
        for (; t < 900; t++)
        {
            if (!SurfaceDirection.HeadInLiquid(g, sim.StandingTile) && sim.StandingTile.Y + OY < 1356) break;
            var it = s.Tick(g, sim.Kinematics, headWet: true, breathTicks: 1400 - t);
            if (t % 20 == 0) output.WriteLine($"  t={t} {sim} air {(s.Choice?.Air is { } ca ? W(ca) : "-")} L{it.Left} R{it.Right} J{it.Jump}");
            sim.Step(it);
        }
        output.WriteLine($"t={t} at {W(sim.StandingTile)} switches {s.Switches} air {(s.Choice?.Air is { } a ? W(a) : "-")}");
        Assert.True(t < 900, $"still under after {t} ticks at {W(sim.StandingTile)}");
        Assert.True(s.Switches <= 3, $"{s.Switches} target switches");
    }

    /// <summary>A walk over a pond with only blocks left never puts one into the water's top row or right on it (that
    /// row would seal it: seen in play, a Stone row over a lake drowned the player under it), unless SealLiquid: it
    /// bridges a row higher, leaving air over the water; platforms still bridge right on it.</summary>
    [Theory]
    [InlineData(0, false, false)]
    [InlineData(0, true, true)]
    [InlineData(20, false, true)]
    public void BlocksNeverSealAWaterSurface(int platforms, bool seal, bool mayTouchWater)
    {
        // Ground row 8 at x 0..9 and 30..39, a pond x 10..29 rows 8..12 (surface row 8, air above), rock below.
        var b = new GridBuilder(40, 16).Fill(0, 8, 39, 15, '#').Fill(10, 8, 29, 12, '~');
        var g = b.Parse().Grid;
        var profile = JumpModel.Apply(new MovementProfile(BuildItemCount: 30, BuildPlatformCount: platforms, SealLiquid: seal),
            PlayerPhysics.Vanilla);
        var r = Pathfinder.FindPath(g, new TilePoint(3, 7), new TilePoint(35, 7), profile, new PathOptions(GoalTolerance: 0));
        output.WriteLine($"{r.Success} {r.FailureReason}: " + string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{st.WorkTile}")));
        Assert.True(r.Success, r.FailureReason);
        bool Wet(int x, int y) => g.Get(x, y).Kind == TileKind.Water;
        bool touches = r.Steps.Any(st => st.Kind == MoveKind.BuildPlatform && st.WorkTile is { } w
                                         && !Wet(w.X, w.Y - 1) && (Wet(w.X, w.Y) || Wet(w.X, w.Y + 1)));
        if (!mayTouchWater) Assert.False(touches, "a block on the water's surface");
        else Assert.True(touches, "the cheap bridge right on the water");
    }

    [Fact]
    public void BlocksOnly_NoRoomAboveTheWater_FailsOutOfPlatforms()
    {
        // As above, but rock down to row 6 over the pond: the only bridge is in the water's top row.
        var b = new GridBuilder(40, 16).Fill(0, 8, 39, 15, '#').Fill(10, 8, 29, 12, '~').Fill(8, 0, 31, 4, '#');
        var g = b.Parse().Grid;
        var profile = JumpModel.Apply(new MovementProfile(BuildItemCount: 30, BuildPlatformCount: 0), PlayerPhysics.Vanilla);
        var r = Pathfinder.FindPath(g, new TilePoint(3, 7), new TilePoint(35, 7), profile, new PathOptions(GoalTolerance: 0));
        output.WriteLine($"{r.Success} {r.FailureReason}: " + string.Join(" ", r.Steps.Select(st => $"{st.Kind}{st.Pos}{st.WorkTile}")));
        if (r.Success)
            Assert.DoesNotContain(r.Steps, st => st.Kind == MoveKind.BuildPlatform && st.WorkTile is { } w && w.Y >= 7);
        else Assert.Contains("out of platforms", r.FailureReason);
    }
}
