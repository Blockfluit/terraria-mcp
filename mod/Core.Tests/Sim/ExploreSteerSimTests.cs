using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// explore_caves' decision loop over a generated cave world (Core sim): the player sees only what a
/// <see cref="FogGrid"/> has revealed around where it stood. Each step it picks a frontier stand
/// (<see cref="CaveFrontier.Pick"/>) and goes there (the walk itself is move_to's job, tested elsewhere), or, with the
/// pocket exhausted, digs the tunnel <see cref="CaveTunnel.Choose"/> picks, else the relocation
/// <see cref="CaveRelocate.Choose"/> picks (carving the true grid tile by tile, stopping where it breaks into open
/// space, falling to the floor), like ExploreCavesTask. Measures where the newly revealed tiles lie.
/// </summary>
public class ExploreSteerSimTests
{
    private const int W = 420, H = 150, Power = 35, Radius = 80, Steps = 90;
    private static readonly TilePoint Start = new(210, 50);
    private readonly ITestOutputHelper _out;

    public ExploreSteerSimTests(ITestOutputHelper output) => _out = output;

    /// <summary>Rock with worm caves (3-5 tall, wandering mostly sideways) and a few rooms; a pocket at the start.</summary>
    internal static ArrayTileGrid Caves(int seed)
    {
        var rnd = new Random(seed);
        var t = new TileInfo[W, H];
        for (int x = 0; x < W; x++)
            for (int y = 0; y < H; y++)
                t[x, y] = x < 2 || y < 2 || x >= W - 2 || y >= H - 2 ? TileInfo.Unbreakable : new TileInfo(TileKind.Solid);
        void Carve(int cx, int cy, int hw, int hh)
        {
            for (int x = cx - hw; x <= cx + hw; x++)
                for (int y = cy - hh; y <= cy + hh; y++)
                    if (x > 3 && y > 3 && x < W - 4 && y < H - 4) t[x, y] = TileInfo.Air;
        }
        for (int i = 0; i < 70; i++)
        {
            double x = rnd.Next(10, W - 10), y = rnd.Next(10, H - 10), a = rnd.NextDouble() * Math.PI * 2;
            int len = rnd.Next(20, 70);
            for (int k = 0; k < len; k++)
            {
                a += (rnd.NextDouble() - 0.5) * 0.6;
                x += Math.Cos(a) * 1.5;
                y += Math.Sin(a) * 0.6;
                Carve((int)x, (int)y, 1, rnd.Next(1, 3));
            }
        }
        for (int i = 0; i < 25; i++) Carve(rnd.Next(10, W - 10), rnd.Next(10, H - 10), rnd.Next(3, 8), rnd.Next(2, 4));
        Carve(Start.X + 1, Start.Y - 2, 5, 2); // the start pocket: air x 206..216, y 46..50
        for (int x = Start.X - 6; x <= Start.X + 8; x++) t[x, Start.Y + 1] = new TileInfo(TileKind.Solid);
        return new ArrayTileGrid(0, 0, t);
    }

    internal sealed record Run(double CentroidX, double CentroidY, int Revealed, List<TilePoint> Bodies, List<TilePoint> Dug,
        int Walks, int Tunnels, int Relocations);

    internal static Run Explore(int seed, ExploreSteer steer, Action<string>? log = null)
    {
        var truth = Caves(seed);
        var known = new bool[W, H];
        var fog = new FogGrid(truth, known, radius: 10);
        fog.Reveal(Start);
        var before = (bool[,])known.Clone();
        var here = Start;
        var origin = Start;
        var visited = new List<TilePoint>();
        var triedTunnels = new List<(TunnelDir Dir, TilePoint At)>();
        var bodies = new List<TilePoint> { here };
        var dug = new List<TilePoint>();
        int walks = 0, tunnels = 0, relocs = 0;
        bool Tried(TunnelDir d, TilePoint s) => triedTunnels.Any(t => t.Dir == d && CaveFrontier.Chebyshev(t.At, s) <= 2);

        for (int step = 0; step < Steps; step++)
        {
            steer.Advance(here);
            var pick = CaveFrontier.Pick(fog, here, origin, Radius, s => visited.Any(v => CaveFrontier.Chebyshev(v, s) <= 2),
                Power, steer: steer);
            if (pick != null)
            {
                visited.Add(pick.Stand);
                here = pick.Stand;
                fog.Reveal(here);
                bodies.Add(here);
                walks++;
                continue;
            }
            var tunnel = CaveTunnel.Choose(fog, here, origin, Radius, Power, Tried, steer: steer).Choice;
            TunnelDir dir;
            TilePoint from;
            int length;
            if (tunnel != null) { (dir, from, length) = (tunnel.Dir, tunnel.Start, tunnel.Length); tunnels++; }
            else if (CaveRelocate.Choose(fog, here, Power, Tried, steer: steer).Choice is { } r)
            {
                (dir, from, length) = (r.Dir, r.Start, r.Distance);
                relocs++;
            }
            else
            {
                log?.Invoke($"step {step}: nothing left at {here}");
                break;
            }
            triedTunnels.Add((dir, from));
            log?.Invoke($"step {step}: {(tunnel != null ? "tunnel" : "relocate")} {dir} {length} from {from}");
            here = Dig(truth, fog, from, dir, length, bodies, dug);
            origin = here;
        }
        double sx = 0, sy = 0;
        int n = 0;
        for (int x = 0; x < W; x++)
            for (int y = 0; y < H; y++)
                if (known[x, y] && !before[x, y]) { sx += x; sy += y; n++; }
        return new Run(n == 0 ? Start.X : sx / n, n == 0 ? Start.Y : sy / n, n, bodies, dug, walks, tunnels, relocs);
    }

    /// <summary>Dig <paramref name="length"/> tiles <paramref name="dir"/> from <paramref name="from"/>, stopping once
    /// a section was open already (broke into a cave); then fall to the floor. Returns where the player stands.</summary>
    private static TilePoint Dig(ArrayTileGrid truth, FogGrid fog, TilePoint from, TunnelDir dir, int length,
        List<TilePoint> bodies, List<TilePoint> dug)
    {
        var at = from;
        for (int k = 1; k <= length; k++)
        {
            var section = CaveTunnel.Section(from, dir, k);
            if (section.Any(c => truth.Get(c).Kind is not (TileKind.Air or TileKind.Solid))) break; // never into liquid/edges
            if (section.Any(c => truth.Get(c).PickPowerRequired > Power)) break;
            bool open = section.All(c => truth.Get(c).Kind == TileKind.Air);
            foreach (var c in section)
                if (truth.Get(c).Kind == TileKind.Solid)
                {
                    truth.Set(c.X, c.Y, TileInfo.Air);
                    dug.Add(c);
                }
            at = dir switch
            {
                TunnelDir.Down => new TilePoint(from.X, from.Y + k),
                TunnelDir.Left => new TilePoint(from.X - k, from.Y),
                _ => new TilePoint(from.X + k, from.Y),
            };
            at = Fall(truth, at);
            fog.Reveal(at);
            bodies.Add(at);
            if (open && k > 2) break;
        }
        return at;
    }

    private static TilePoint Fall(ArrayTileGrid truth, TilePoint at)
    {
        while (at.Y < H - 3 && !Pathfinder.CanStand(truth, at)) at = new TilePoint(at.X, at.Y + 1);
        return at;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(42)]
    public void DirectionRightMovesTheExploredCentroidRight(int seed)
    {
        var none = Explore(seed, new ExploreSteer());
        var right = Explore(seed, new ExploreSteer(SteerDir.Right));
        var left = Explore(seed, new ExploreSteer(SteerDir.Left));
        _out.WriteLine($"seed {seed}: none x {none.CentroidX:0} y {none.CentroidY:0} ({none.Revealed} tiles, {none.Walks}/{none.Tunnels}/{none.Relocations}); "
                       + $"right x {right.CentroidX:0} ({right.Revealed}, {right.Walks}/{right.Tunnels}/{right.Relocations}); "
                       + $"left x {left.CentroidX:0} ({left.Revealed}, {left.Walks}/{left.Tunnels}/{left.Relocations})");
        Assert.True(right.Revealed > 500, $"right revealed only {right.Revealed}");
        Assert.True(right.CentroidX > Start.X + 15, $"right centroid x {right.CentroidX:0}, start {Start.X}");
        Assert.True(right.CentroidX > none.CentroidX + 10, $"right {right.CentroidX:0} vs none {none.CentroidX:0}");
        Assert.True(left.CentroidX < Start.X - 15, $"left centroid x {left.CentroidX:0}, start {Start.X}");
        // Where the player ended up, too.
        Assert.True(right.Bodies[^1].X > Start.X + 20, $"right ended at {right.Bodies[^1]}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(42)]
    public void BoundsAreNeverLeft(int seed)
    {
        var bounds = new ExploreBounds(XMin: Start.X - 10, XMax: Start.X + 70);
        var run = Explore(seed, new ExploreSteer(SteerDir.Right, bounds: bounds), _out.WriteLine);
        _out.WriteLine($"seed {seed}: {run.Walks} walks, {run.Tunnels} tunnels, {run.Relocations} relocations, {run.Revealed} revealed, {run.Dug.Count} dug");
        Assert.True(run.Walks + run.Tunnels > 3);
        Assert.All(run.Bodies, b => Assert.True(bounds.ContainsBody(b), $"body at {b} outside {bounds}"));
        Assert.All(run.Dug, c => Assert.True(bounds.Contains(c), $"dug {c} outside {bounds}"));
    }
}
