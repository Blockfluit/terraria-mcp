using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Combat;

/// <summary>
/// How fast each seen segment of a worm boss moves, from where the player saw it tick after tick. The Destroyer's body
/// and tail segments report no velocity of their own (the game moves them along behind the head; measured in the
/// engine: velocity 0 while they travel 20+ tiles/s), so leading a shot at one needs its motion from its positions.
/// Per segment: the last seen centre and tick and a smoothed velocity (tiles/tick). A segment not seen on the previous
/// tick starts over (no velocity across a gap in sight).
/// </summary>
public sealed class SegmentTracker
{
    /// <summary>Weight of the newest step in the smoothed velocity.</summary>
    public const float Smoothing = 0.5f;

    private readonly Dictionary<int, (float X, float Y, uint Tick, float VX, float VY, bool HasV)> _seen = new();

    public void Reset() => _seen.Clear();

    /// <summary>Record segment <paramref name="id"/> seen at centre (<paramref name="x"/>, <paramref name="y"/>) tiles on
    /// <paramref name="tick"/>; returns its estimated velocity (tiles/tick; 0 until seen on two consecutive ticks).</summary>
    public (float VX, float VY) Observe(int id, float x, float y, uint tick)
    {
        float vx = 0f, vy = 0f;
        bool has = false;
        if (_seen.TryGetValue(id, out var s) && tick > s.Tick && tick - s.Tick <= 2)
        {
            float dt = tick - s.Tick;
            float nx = (x - s.X) / dt, ny = (y - s.Y) / dt;
            if (s.HasV)
            {
                vx = s.VX + Smoothing * (nx - s.VX);
                vy = s.VY + Smoothing * (ny - s.VY);
            }
            else
            {
                vx = nx;
                vy = ny;
            }
            has = true;
        }
        else if (_seen.TryGetValue(id, out s) && tick == s.Tick) return (s.VX, s.VY);
        _seen[id] = (x, y, tick, vx, vy, has);
        return (vx, vy);
    }

    /// <summary>The velocity last estimated for a segment (tiles/tick), or (0,0).</summary>
    public (float VX, float VY) Velocity(int id) => _seen.TryGetValue(id, out var s) ? (s.VX, s.VY) : (0f, 0f);

    /// <summary>Forget segments not seen since <paramref name="tick"/> minus a few ticks.</summary>
    public void Prune(uint tick)
    {
        if (_seen.Count == 0) return;
        foreach (var id in _seen.Where(kv => tick - kv.Value.Tick > 10).Select(kv => kv.Key).ToList()) _seen.Remove(id);
    }
}

/// <summary>
/// Which segment of a worm boss that shares one life pool (the Destroyer: head defense 0, body 30, tail 35) to shoot.
/// Every segment takes the damage; what differs is the defense (damage per hit), the flight (a near segment is hit
/// sooner and more surely) and how many other segments are close by (a piercing arrow or a Daedalus Stormbow volley
/// that misses one hits its neighbours).
/// Score = effective damage (shot damage minus half the defense, at least 1) × (1 + segments within
/// <see cref="ClusterTiles"/>) / (1 + distance / <see cref="DistanceScale"/>). Only visible segments in line of sight
/// (or, for a weapon that shoots from the sky, any visible one) within the fire range count.
/// </summary>
public static class WormTarget
{
    public const float ClusterTiles = 4f, DistanceScale = 20f, DefaultFireTiles = 45f;

    public readonly record struct Part(int Id, int Defense, float CX, float CY, float Dist, bool Visible, bool LineOfSight);

    /// <param name="shotDamage">Damage of one shot before defense (the weapon's, with ammo).</param>
    /// <param name="fromSky">The weapon's shots come down from above the screen (Daedalus Stormbow): the player's own
    /// line of sight doesn't matter.</param>
    public static int? Pick(IReadOnlyList<Part> parts, float shotDamage, bool fromSky = false, float fireTiles = DefaultFireTiles)
    {
        int? best = null;
        float bestScore = float.NegativeInfinity;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (!p.Visible || p.Dist > fireTiles || (!fromSky && !p.LineOfSight)) continue;
            int near = 0;
            for (int j = 0; j < parts.Count; j++)
            {
                if (j == i || !parts[j].Visible) continue;
                float dx = parts[j].CX - p.CX, dy = parts[j].CY - p.CY;
                if (dx * dx + dy * dy <= ClusterTiles * ClusterTiles) near++;
            }
            float eff = MathF.Max(1f, shotDamage - p.Defense / 2f);
            float score = eff * (1 + near) / (1f + p.Dist / DistanceScale);
            if (score > bestScore || (score == bestScore && best is { } b && p.Id < b))
            {
                bestScore = score;
                best = p.Id;
            }
        }
        return best;
    }
}

/// <summary>
/// The Daedalus Stormbow's arrows don't leave the player: each volley starts high above it and flies down at the
/// cursor. To lead a moving target the flight must be measured from there: <see cref="Origin"/> (pixels) is where
/// a volley starts on average, learnt from the arrows seen leaving (<see cref="Observe"/>) as an offset from the
/// player's centre (height) and the cursor (sideways), with a default before any were seen.
/// </summary>
public sealed class SkyVolley
{
    /// <summary>Before any arrow was seen: 600 px above the player's centre, straight above the cursor.</summary>
    public const float DefaultRisePx = 600f;

    private float _rise = DefaultRisePx, _side;
    private int _samples;

    public int Samples => _samples;
    public float RisePx => _rise;
    public float SidePx => _side;

    /// <summary>A freshly spawned arrow at (<paramref name="x"/>, <paramref name="y"/>) px while the player's centre
    /// was at <paramref name="playerY"/> and the cursor at <paramref name="cursorX"/>.</summary>
    public void Observe(float x, float y, float playerY, float cursorX)
    {
        float rise = playerY - y, side = x - cursorX;
        if (rise < 100f) return; // not a sky arrow
        _samples++;
        float w = 1f / Math.Min(_samples, 20);
        _rise += w * (rise - _rise);
        _side += w * (side - _side);
    }

    public (float X, float Y) Origin(float playerCenterY, float aimX) => (aimX + _side, playerCenterY - _rise);

    /// <summary>Aim point (px) for a target at (<paramref name="tx"/>, <paramref name="ty"/>) moving
    /// (<paramref name="vx"/>, <paramref name="vy"/>) px/tick: the flight from the volley's origin above to the aim point, iterated
    /// because the origin follows the aim sideways.</summary>
    public (float X, float Y) AimPoint(float playerCenterY, float tx, float ty, float vx, float vy, float speed, float maxLeadTicks)
    {
        if (speed <= 0f) return (tx, ty);
        float ax = tx, ay = ty;
        for (int it = 0; it < 6; it++)
        {
            // Flight from the volley's origin (which follows the aim sideways) to where the target will be.
            var (ox, oy) = Origin(playerCenterY, ax);
            float dx = ax - ox, dy = ay - oy;
            float t = MathF.Min(MathF.Sqrt(dx * dx + dy * dy) / speed, maxLeadTicks);
            ax = tx + vx * t;
            ay = ty + vy * t;
        }
        return (ax, ay);
    }
}

/// <summary>
/// The Destroyer's Probes (released by hit body segments) hover around the player at a distance and fire lasers: in the
/// engine benchmarks they did as much damage as the worm's own lasers, and a minion focus that only takes what is
/// closing in (<see cref="MinionFocus"/>, 12 tiles) never shoots them. With kill_minions the worm fight shoots the
/// nearest Probe in sight and line of sight within <see cref="Range"/> first; it stays the focus until it dies or
/// leaves <see cref="KeepRange"/> or the sight line.
/// </summary>
public sealed class ProbeFocus
{
    public const float Range = 30f, KeepRange = 36f;

    public readonly record struct Probe(int Id, float Dist, bool Visible, bool LineOfSight);

    private int? _id;

    public int? Current => _id;

    public void Reset() => _id = null;

    public int? Tick(IReadOnlyList<Probe> probes)
    {
        if (_id is { } cur)
        {
            foreach (var p in probes)
                if (p.Id == cur && p.Visible && p.LineOfSight && p.Dist <= KeepRange) return cur;
            _id = null;
        }
        float best = float.MaxValue;
        foreach (var p in probes)
        {
            if (!p.Visible || !p.LineOfSight || p.Dist > Range) continue;
            if (p.Dist < best || (p.Dist == best && p.Id < _id))
            {
                best = p.Dist;
                _id = p.Id;
            }
        }
        return _id;
    }
}

/// <summary>
/// Segmented enemies that share one life pool (vanilla's <c>realLife</c>: the Destroyer, Wyverns, Bone Serpents,
/// Diggers, Giant Worms, Tomb Crawlers, Dune Splicers; also the Wall of Flesh's eyes, which point at its mouth): every
/// segment takes the damage, the pool and the loot are the head's (a Wyvern's Souls of Flight drop at its head). The
/// head is the fight's target; a segment's own <c>life</c> is meaningless.
/// </summary>
public static class SegmentLinks
{
    /// <summary>The NPC whose life a hit on <paramref name="id"/> takes: <paramref name="realLife"/> when it points at
    /// another NPC, else the NPC itself.</summary>
    public static int HeadOf(int id, int realLife) => realLife >= 0 && realLife != id ? realLife : id;

    /// <summary><paramref name="id"/> is <paramref name="headId"/> itself or one of its linked segments.</summary>
    public static bool IsPartOf(int id, int realLife, int headId) => id == headId || (realLife == headId && realLife >= 0);

    /// <summary>Body/tail segments of a worm are moved along behind the head by the game and report no velocity of
    /// their own (the Destroyer's: 0 while travelling 20+ tiles/s). A linked segment whose reported velocity is ~0 takes
    /// the velocity seen from its positions (<see cref="SegmentTracker"/>); anything else keeps its own.</summary>
    public static (float VX, float VY) Velocity(bool linkedSegment, float reportedVX, float reportedVY, float seenVX, float seenVY) =>
        linkedSegment && MathF.Abs(reportedVX) < 1e-4f && MathF.Abs(reportedVY) < 1e-4f ? (seenVX, seenVY) : (reportedVX, reportedVY);
}

/// <summary>
/// What a fight outside a boss arena keeps clear of besides its target: the nearest other visible hostiles (a Wyvern's
/// other 14 segments, a Harpy flock, a Goblin Army's crowd) and the hostile projectiles about to pass close
/// (<see cref="ProjectileThreats"/>: Harpy feathers, Goblin Archers' arrows, Chaos Balls). Before, a plain attack's
/// evasion forecast only its one target, while auto-defend's already covered every hostile nearby.
/// </summary>
public static class NearbyThreats
{
    /// <summary>Hostiles farther than this (tiles) aren't forecast (auto-defend's <c>DodgeTiles</c>).</summary>
    public const float Tiles = 16f;

    /// <summary>At most this many others (the nearest), so a worm's many segments can't crowd out what is closest.</summary>
    public const int Max = 8;

    /// <summary>The nearest <see cref="Max"/> of <paramref name="near"/> within <see cref="Tiles"/>, nearest first.</summary>
    public static List<EnemyMotion> Nearest(IEnumerable<(float Dist, EnemyMotion Motion)> near, float tiles = Tiles, int max = Max) =>
        near.Where(t => t.Dist <= tiles).OrderBy(t => t.Dist).Take(max).Select(t => t.Motion).ToList();
}

/// <summary>
/// The Destroyer's arena height. Its segments fly freely while inside blocks and only arc and fall through open air, so
/// ground close under the platforms lets the whole worm hunt the player from below. Engine, the real 400-life kit
/// (Cobalt Repeater + Unholy Arrows, Ironskin/Regeneration/Endurance/Archery/Swiftness), 3 platform rows 360 wide, 5 runs
/// each (scenario 169): rows ~13 tiles above the ground lost every fight (the bot ended up on the ground under them,
/// dead within 60-360 s); a flat stone floor ~60 tiles below: no kill in 10 (9-47% left at dawn); ~72 tiles of open air
/// below won 4 of 5 (~7 min, the fifth at 5% at dawn).
/// A solid floor instead of the bottom row kept the bot alive all night but never killed it (31-53% left).
/// </summary>
public static class WormArena
{
    /// <summary>Open rows wanted under the stand: 13 and ~60 never killed it, ~72 won 4 of 5.</summary>
    public const int MinAirBelow = 70;

    /// <summary>How far down <see cref="AirBelow"/> looks.</summary>
    public const int ScanDepth = 80;

    /// <summary>
    /// Rows of open air (air or platforms) under the standing row <paramref name="standRow"/> (the row the feet rest
    /// on) below the 2-wide body at <paramref name="x"/>..x+1, down to the first solid block either column meets; null
    /// when no solid block is known within <paramref name="maxDepth"/> rows (unknown tiles end the scan: fair vision).
    /// </summary>
    public static int? AirBelow(ITileGrid g, int x, int standRow, int maxDepth = ScanDepth)
    {
        for (int d = 1; d <= maxDepth; d++)
        {
            bool unknown = false;
            for (int cx = x; cx <= x + 1; cx++)
            {
                var t = g.Get(cx, standRow + d);
                if (t.IsSolid) return d - 1;
                if (t.Kind == TileKind.Unknown) unknown = true;
            }
            if (unknown) return null;
        }
        return null;
    }

    /// <summary>A warning for attack's progress / a recent event when known ground lies fewer than
    /// <see cref="MinAirBelow"/> rows under the stand; null when the arena is high enough or nothing is known below.</summary>
    public static string? LowArena(int? airRows) =>
        airRows is { } r && r < MinAirBelow
            ? $"LOW ARENA for the Destroyer: the ground is only {r} rows under you. Its segments fly freely through blocks and "
              + "only fall through open air, so near the ground the whole worm hunts you from below (engine, same kit: rows ~13 "
              + "above the ground lost 5 of 5, ~60 above a floor never killed it, ~72 above won 4 of 5). Build the platform rows 75+ "
              + "tiles above the ground with open air under them, then summon there"
            : null;
}
