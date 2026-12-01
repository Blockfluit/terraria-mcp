using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Gather;

/// <summary>What explore_caves' memory blocks right now, copied so a search on another thread can ask
/// (<see cref="ExploreMemory.View"/>).</summary>
public sealed record MemoryView(TilePoint[] Stands, TilePoint[] Frontiers, (TunnelDir Dir, TilePoint Start)[] Tunnels)
{
    public static readonly MemoryView None = new(Array.Empty<TilePoint>(), Array.Empty<TilePoint>(), Array.Empty<(TunnelDir, TilePoint)>());

    public bool StandBlocked(TilePoint s)
    {
        foreach (var w in Stands)
            if (CaveFrontier.Chebyshev(w, s) <= ExploreMemory.StandRadius) return true;
        return false;
    }

    public bool FrontierBlocked(TilePoint f)
    {
        foreach (var c in Frontiers)
            if (CaveFrontier.Chebyshev(c, f) <= ExploreMemory.FrontierRadius) return true;
        return false;
    }

    public bool TunnelBlocked(TunnelDir dir, TilePoint start)
    {
        foreach (var t in Tunnels)
            if (t.Dir == dir && CaveFrontier.Chebyshev(t.Start, start) <= ExploreMemory.TunnelRadius) return true;
        return false;
    }
}

/// <summary>A place explore_caves keeps away from: <see cref="Why"/> is a trap kind (<see cref="CaveHazards"/>) or
/// "biome:name". <see cref="FrontiersOnly"/>: the avoided biome the call started in, which the walks have to cross to get
/// out: stands (and walks through it) are fine, and of the openings inside it only those leading out count: not deeper
/// than <see cref="At"/> (+<see cref="CaveSurvey.LeaveSlack"/>) and not nearer to it than the player is.</summary>
public readonly record struct KeepAway(TilePoint At, int Radius, string Why, bool FrontiersOnly = false);

/// <summary>
/// Traps a player can see without wiring tools (terraria.wiki.gg: Pressure Plates, Explosives, Traps, Boulder, Land
/// Mine are ordinary visible tiles; wire is invisible without a wiring tool in hand, so it is never used) and how far
/// explore_caves stays away from each: Explosives blow up everything within about 10 tiles when any plate wired to them
/// is stepped on (also by an enemy), so its stands keep out of that; a plate, a mine or a boulder only needs not to be
/// touched.
/// </summary>
public static class CaveHazards
{
    public const string PressurePlate = "pressure_plate", Explosives = "explosives", Trap = "trap", Boulder = "boulder", LandMine = "land_mine";
    public const int ExplosivesRadius = 12, TouchRadius = 2, MaxListed = 30;

    public static int Radius(string kind) => kind == Explosives ? ExplosivesRadius : kind == Trap ? 0 : TouchRadius;
}

/// <summary>
/// One explore_caves decision's inputs, all copied (nothing here refers to live game or task state), so
/// <see cref="CaveSurvey.Run"/> can run on the thread pool against a <see cref="GridSnapshot"/>.
/// <list type="bullet">
/// <item>Stands: <see cref="Rejected"/> (failed or visited, within <see cref="NearRejected"/>), <see cref="Deferred"/>
/// (openings that need building, put off) and the memory's failed walks are skipped.</item>
/// <item>Frontiers: the surface layer (above <see cref="WorldSurface"/>), the task's own shafts and tunnels
/// (<see cref="Corridors"/>), frontiers the memory blocks and those <see cref="Accept"/> refuses don't count.</item>
/// <item><see cref="Deep"/>: also choose a tunnel (<see cref="CaveTunnel.Choose"/>, unless <see cref="TunnelLimit"/>)
/// and a relocation (<see cref="CaveRelocate.Choose"/>, unless <see cref="RelocLimit"/>; read from <c>relocGrid</c>).</item>
/// </list>
/// </summary>
public sealed record SurveyRequest(TilePoint Here, TilePoint Origin, int Radius, int PickPower)
{
    public const int NearRejected = 2;

    public IReadOnlyList<TilePoint> Rejected { get; init; } = Array.Empty<TilePoint>();
    public IReadOnlyList<TilePoint>? Deferred { get; init; }
    /// <summary>The frontier cells of the walks put off: frontier cells within <see cref="DeferRadius"/> of one are the
    /// same opening (a neighbouring stand would be planned and put off again), so they don't count either.</summary>
    public IReadOnlyList<TilePoint>? DeferredFrontiers { get; init; }
    public const int DeferRadius = 6;
    /// <summary>Openings a walk of this call already failed to reach (gave up, stuck): frontier cells within
    /// <see cref="DeferRadius"/> of one don't count for the rest of the call (a neighbouring stand of the same opening
    /// failed the same way: seen in engine runs, two or three 8-30 s walks in a row at one opening).</summary>
    public IReadOnlyList<TilePoint>? FailedFrontiers { get; init; }
    /// <summary>Places to stay away from (a visible trap's blast or trigger area, a biome the caller avoids): stands and
    /// frontier cells within the radius of one don't count.</summary>
    public IReadOnlyList<KeepAway> KeepAway { get; init; } = Array.Empty<KeepAway>();

    /// <summary>Biome blocks of the biomes the caller avoids (<see cref="BiomeMask.For(IEnumerable{string})"/>): the
    /// survey works out where those biomes lie (<see cref="BiomeMask.Build"/>, into <see cref="Avoided"/>).</summary>
    public BiomeTile AvoidBiomes { get; init; }
    /// <summary>The avoided biomes' cells (set by <see cref="CaveSurvey.Run"/>): no stand and no opening in them, and no
    /// tunnel or relocation into them. Standing inside one (started there, or a walk crossed in), stands inside still
    /// count (the walk out may end there) but openings inside don't: what is left leads out.</summary>
    public CellMask? Avoided { get; init; }

    private bool InAvoided(TilePoint c, bool stand) =>
        Avoided is { } m && m.Contains(c) && !(stand && m.HasBody(Here.X, Here.Y));

    public bool InKeepAway(TilePoint c, bool stand = false)
    {
        if (InAvoided(c, stand)) return true;
        foreach (var k in KeepAway)
        {
            if (CaveFrontier.Chebyshev(k.At, c) > k.Radius) continue;
            if (!k.FrontiersOnly) return true;
            if (stand) continue;
            // Leading out of the biome the call started in: no opening deeper down or back toward where it started.
            if (c.Y > k.At.Y + CaveSurvey.LeaveSlack || CaveFrontier.Chebyshev(k.At, c) < CaveFrontier.Chebyshev(k.At, Here)) return true;
        }
        return false;
    }
    public MemoryView Memory { get; init; } = MemoryView.None;
    public IReadOnlyList<(TilePoint Start, TunnelDir Dir, int Length)> Corridors { get; init; } = Array.Empty<(TilePoint, TunnelDir, int)>();
    public double WorldSurface { get; init; } = double.MinValue;
    /// <summary>A pure extra frontier test (e.g. <see cref="CaveRelocate.Beyond"/> of an immutable choice), or null.</summary>
    public Func<TilePoint, bool>? Accept { get; init; }
    public ExploreSteer? Steer { get; init; }
    /// <summary>False: no stand is picked (the pocket is exhausted); the nearest frontier is still found.</summary>
    public bool Pick { get; init; } = true;
    public bool Deep { get; init; }
    public bool TunnelLimit { get; init; }
    public bool RelocLimit { get; init; }
    public IReadOnlyList<(TilePoint Start, TunnelDir Dir)> TriedTunnels { get; init; } = Array.Empty<(TilePoint, TunnelDir)>();
    public IReadOnlyList<(TilePoint Start, TunnelDir Dir)> TriedRelocs { get; init; } = Array.Empty<(TilePoint, TunnelDir)>();

    public bool StandRejected(TilePoint s)
    {
        foreach (var r in Rejected)
            if (CaveFrontier.Chebyshev(r, s) <= NearRejected) return true;
        if (InKeepAway(s, stand: true)) return true;
        if (Deferred != null)
            foreach (var d in Deferred)
                if (CaveFrontier.Chebyshev(d, s) <= NearRejected) return true;
        return Memory.StandBlocked(s);
    }

    public bool FrontierIgnored(TilePoint c)
    {
        if (c.Y <= WorldSurface) return true;
        foreach (var k in Corridors)
            if (CaveTunnel.InCorridor(k.Start, k.Dir, k.Length, c)) return true;
        if (InKeepAway(c)) return true;
        if (DeferredFrontiers != null)
            foreach (var d in DeferredFrontiers)
                if (CaveFrontier.Chebyshev(d, c) <= DeferRadius) return true;
        if (FailedFrontiers != null)
            foreach (var d in FailedFrontiers)
                if (CaveFrontier.Chebyshev(d, c) <= DeferRadius) return true;
        return Memory.FrontierBlocked(c) || (Accept != null && !Accept(c));
    }

    public bool TunnelTried(TunnelDir dir, TilePoint s) => Tried(TriedTunnels, dir, s) || Memory.TunnelBlocked(dir, s)
                                                            || IntoAvoided(dir, s, CaveTunnel.MaxTiles + CaveTunnel.LookBeyond);
    public bool RelocTried(TunnelDir dir, TilePoint s) => Tried(TriedRelocs, dir, s) || Memory.TunnelBlocked(dir, s)
                                                           || IntoAvoided(dir, s, CaveRelocate.MaxTravel);

    /// <summary>A tunnel or relocation from <paramref name="s"/> that way starts in or crosses an avoided biome within
    /// <paramref name="reach"/> tiles (as far as <see cref="Avoided"/> covers: past it nothing is known to avoid).
    /// Seen in an engine run: a relocation started 50 tiles from a desert, ran 92 tiles toward it. One that starts inside
    /// (the player is in the biome) counts once it has left it: it must leave within the reach and not come back.</summary>
    private bool IntoAvoided(TunnelDir dir, TilePoint s, int reach)
    {
        if (Avoided is not { } m) return false;
        var (dx, dy) = dir switch { TunnelDir.Down => (0, 1), TunnelDir.Left => (-1, 0), _ => (1, 0) };
        bool left = !m.HasBody(s.X, s.Y);
        for (int i = 0; i <= reach; i += 2)
        {
            int x = s.X + dx * i, y = s.Y + dy * i;
            if (x < m.X0 || x >= m.X0 + m.Width || y < m.Y0 || y > m.Y0 + m.Height) break; // past what was worked out
            bool inside = m.HasBody(x, y);
            if (inside && left) return true;
            if (!inside) left = true;
        }
        return !left;
    }

    private static bool Tried(IReadOnlyList<(TilePoint Start, TunnelDir Dir)> list, TunnelDir dir, TilePoint s)
    {
        foreach (var t in list)
            if (t.Dir == dir && CaveFrontier.Chebyshev(t.Start, s) <= NearRejected) return true;
        return false;
    }
}

/// <summary>What <see cref="CaveSurvey.Run"/> found: the next walk (<see cref="Pick"/>), the nearest frontier to aim a
/// torch at, and for a deep survey the tunnel and relocation decisions (null when not asked or over the limit).</summary>
public sealed record SurveyResult(SurveyRequest Request, FrontierPick? Pick, TilePoint? Nearest, TunnelDecision? Tunnel, RelocateDecision? Reloc)
{
    /// <summary>The avoided biomes' cells this survey worked out (<see cref="SurveyRequest.Avoided"/>), or null.</summary>
    public CellMask? Avoided => Request.Avoided;
}

/// <summary>
/// explore_caves' decision as one pure function over copied inputs (<see cref="SurveyRequest"/>), and the tile windows
/// it reads (<see cref="Region"/>, <see cref="DeepFrame"/>, <see cref="RelocStrips"/>). Seen in game: the same searches
/// run inside one tick on live tiles took 14-70 ms (a visible freeze every few seconds).
/// </summary>
public static class CaveSurvey
{
    /// <summary>Rows below a <see cref="KeepAway.FrontiersOnly"/> area's centre an opening may lie and still count as
    /// leading out (a cave floor dips a little).</summary>
    public const int LeaveSlack = 4;

    /// <summary>Tiles past the radius the frontier search reads (unknown counts, lava margins, stand checks).</summary>
    public const int Margin = 8;
    /// <summary>Tiles past the radius a tunnel evaluation reads (its length, the unknown mass beyond, lava margins).</summary>
    public const int DeepMargin = CaveTunnel.MaxTiles + CaveTunnel.LookBeyond + CaveTunnel.LavaMargin + 3;

    public static GridRect Region(TilePoint origin, int radius) => GridRect.Around(origin, radius + Margin);

    /// <summary>The four strips around <see cref="Region"/> a tunnel choice also reads.</summary>
    public static GridRect[] DeepFrame(TilePoint origin, int radius)
    {
        var inner = Region(origin, radius);
        var outer = GridRect.Around(origin, radius + DeepMargin);
        return new[]
        {
            new GridRect(outer.X0, outer.Y0, outer.X1, inner.Y0 - 1),
            new GridRect(outer.X0, inner.Y1 + 1, outer.X1, outer.Y1),
            new GridRect(outer.X0, inner.Y0, inner.X0 - 1, inner.Y1),
            new GridRect(inner.X1 + 1, inner.Y0, outer.X1, inner.Y1),
        };
    }

    /// <summary>The windows <see cref="CaveRelocate.Choose"/> reads from <paramref name="here"/>: a strip left and
    /// right, and one down.</summary>
    public static GridRect[] RelocStrips(TilePoint here, int maxScan = CaveRelocate.MaxScan)
    {
        int reach = maxScan + CaveRelocate.Along + 2, half = CaveRelocate.Across / 2, m = CaveTunnel.LavaMargin + 2;
        return new[]
        {
            new GridRect(here.X - reach - m, here.Y - 1 - half - m, here.X + 1 + reach + m, here.Y - 1 + half + m),
            new GridRect(here.X - half - m, here.Y - 2 - m, here.X + 1 + half + m, here.Y + reach + m),
        };
    }

    /// <param name="g">The grid around the origin (<see cref="Region"/>, plus <see cref="DeepFrame"/> when deep).</param>
    /// <param name="relocGrid">The grid of <see cref="RelocStrips"/> (deep surveys); null: <paramref name="g"/>.</param>
    public static SurveyResult Run(ITileGrid g, SurveyRequest q, ITileGrid? relocGrid = null)
    {
        if (q.AvoidBiomes != BiomeTile.None && q.Avoided == null)
            q = q with { Avoided = BiomeMask.Build(g, Region(q.Origin, q.Radius), q.AvoidBiomes) };
        var (pick, nearest) = CaveFrontier.Survey(g, q.Here, q.Origin, q.Radius, q.StandRejected, q.PickPower,
            ignoreFrontier: q.FrontierIgnored, steer: q.Steer, pick: q.Pick);
        TunnelDecision? tunnel = null;
        RelocateDecision? reloc = null;
        if (q.Deep && pick == null && q.PickPower > 0)
        {
            if (!q.TunnelLimit) tunnel = CaveTunnel.Choose(g, q.Here, q.Origin, q.Radius, q.PickPower, q.TunnelTried, steer: q.Steer);
            if (tunnel?.Choice == null && !q.RelocLimit)
                reloc = CaveRelocate.Choose(relocGrid ?? g, q.Here, q.PickPower, q.RelocTried, steer: q.Steer);
        }
        return new SurveyResult(q, pick, nearest, tunnel, reloc);
    }
}
