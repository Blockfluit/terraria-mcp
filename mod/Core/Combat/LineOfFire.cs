using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Combat;

/// <summary>
/// Can the player's own straight shot (a Musket ball, an arrow fired level) get from where it stands to a target, and
/// if not, where nearby could it? Seen in instance 0 (Hardmode caverns): a Skeleton Archer shot the bot three times
/// while it mined a Cobalt vein; its Flaming Arrows arc over a lip that the straight line between the two clips, and
/// vanilla's <c>Collision.CanHitLine</c> (the old line-of-sight test) also said yes to lines that pass a ledge's corner
/// the bullet itself hits (engine probe: an archer on a shelf above, "uptime 88 %, dealt 0" in 30 s).
/// <para>The test sweeps a projectile-sized box along the line in quarter-tile steps against solid tiles (platforms
/// let shots through), as a straight projectile flies.</para>
/// </summary>
public static class LineOfFire
{
    /// <summary>Half the size (tiles) of the swept box: a Musket ball is 4x4 px.</summary>
    public const float ShotHalfTiles = 2f / 16f;

    public const float StepTiles = 0.25f;

    /// <summary>How far (tiles, Chebyshev) a stand with a line of fire / out of the shooter's line is looked for.</summary>
    public const int SearchTiles = 10;

    /// <summary>The player's centre relative to its standing tile (feet-left, <see cref="TilePoint"/>), in tiles: the
    /// 20x42 px hitbox stands on row Y+1.</summary>
    public static (float X, float Y) Centre(TilePoint stand) => (stand.X + 0.8f, stand.Y + 1f - 42f / 32f);

    /// <summary>True when a box of half size <paramref name="half"/> swept from (x0, y0) toward (x1, y1) (tile units,
    /// tile (x, y) spans [x, x+1)) meets no solid tile before it gets within <paramref name="stopTiles"/> of the end
    /// (the target's hitbox).</summary>
    public static bool Clear(Func<int, int, bool> solid, float x0, float y0, float x1, float y1, float half = ShotHalfTiles,
        float stopTiles = 0.5f)
    {
        float dx = x1 - x0, dy = y1 - y0;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len <= stopTiles) return true;
        int steps = (int)MathF.Ceiling((len - stopTiles) / StepTiles);
        for (int i = 1; i <= steps; i++)
        {
            float t = MathF.Min(i * StepTiles, len - stopTiles) / len;
            float cx = x0 + dx * t, cy = y0 + dy * t;
            int ax = (int)MathF.Floor(cx - half), bx = (int)MathF.Floor(cx + half);
            int ay = (int)MathF.Floor(cy - half), by = (int)MathF.Floor(cy + half);
            for (int x = ax; x <= bx; x++)
                for (int y = ay; y <= by; y++)
                    if (solid(x, y)) return false;
        }
        return true;
    }

    /// <summary>Solid for a shot on the fair-vision grid: solid tiles and cells never seen block (the inside of a wall
    /// the player stands behind is unknown: counted open, the walk went to stands whose shot hit that wall), platforms
    /// don't.</summary>
    /// <param name="unknownBlocks">False for the shot from where the player stands (the defence's target test, next to
    /// vanilla's raw-tile CanHitLine): a dark gap between it and a lit shooter is no wall.</param>
    public static Func<int, int, bool> Solid(ITileGrid g, bool unknownBlocks = true) =>
        (x, y) => g.Get(x, y) is var t && (t.BlocksBody || (unknownBlocks && t.Kind == TileKind.Unknown));

    /// <summary>A stand worth walking to in a fight: holds the body on both feet, touches nothing hot, no lava or hazard
    /// (<see cref="HotRisk.SafeStand"/>), and at least <see cref="RimGuard.SafeTiles"/> of floor from a fatal drop on
    /// both sides (a hit's knockback there throws the body over the edge).</summary>
    public static bool FightStand(ITileGrid g, TilePoint s, int safeFall)
    {
        if (!HotRisk.SafeStand(g, s)) return false;
        if (!g.Get(s.X, s.Y + 1).IsStandable || !g.Get(s.X + 1, s.Y + 1).IsStandable) return false;
        var (l, r) = RimGuard.Edges(g, s, safeFall);
        return !RimGuard.NearRim(l, r);
    }

    /// <summary>The highest step up (rows) <see cref="WalkableStands"/> counts on: a plain jump clears 3 rows easily.</summary>
    public const int StepUpRows = 3;

    /// <summary>
    /// The stands within <paramref name="radius"/> of <paramref name="from"/> a walk reaches without digging or building,
    /// as a flood over the fair-vision grid: a column sideways to a stand up to <see cref="StepUpRows"/> rows higher (with
    /// head room over the body to jump) or any lower one within <paramref name="safeFall"/> rows (the body falls through
    /// open cells). Conservative on purpose (no long jumps or ropes): a goal the walk can't reach cost whole seconds in
    /// the line of fire (engine: "walk failed" toward stands behind a 4-tall pillar while the arrows kept coming).
    /// </summary>
    public static HashSet<TilePoint> WalkableStands(ITileGrid g, TilePoint from, int radius, int safeFall)
    {
        var seen = new HashSet<TilePoint> { from };
        var queue = new Queue<TilePoint>();
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            var s = queue.Dequeue();
            foreach (int dir in new[] { -1, 1 })
            {
                int nx = s.X + dir;
                if (Math.Abs(nx - from.X) > radius) continue;
                // Up: head room over the body for the jump, then the stand.
                for (int up = 0; up <= StepUpRows; up++)
                {
                    int ny = s.Y - up;
                    if (up > 0 && (g.Get(s.X, ny - 2).BlocksBody || g.Get(s.X + 1, ny - 2).BlocksBody)) break;
                    var t = new TilePoint(nx, ny);
                    if (!Nav.Pathfinder.CanStand(g, t)) continue;
                    if (Math.Abs(ny - from.Y) <= radius && seen.Add(t)) queue.Enqueue(t);
                    break;
                }
                // Down: the body slides off sideways and falls through open cells to the first floor.
                if (!BodyFits(g, nx, s.Y)) continue;
                for (int y = s.Y + 1; y <= s.Y + safeFall; y++)
                {
                    if (!BodyFits(g, nx, y)) break;
                    var t = new TilePoint(nx, y);
                    if (!Nav.Pathfinder.CanStand(g, t)) continue;
                    if (Math.Abs(y - from.Y) <= radius && seen.Add(t)) queue.Enqueue(t);
                    break;
                }
            }
        }
        seen.Remove(from);
        return seen;
    }

    private static bool BodyFits(ITileGrid g, int x, int y)
    {
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
                if (g.Get(x + dx, y - dy).BlocksBody) return false;
        return true;
    }

    /// <summary>Stands a walk reaches (<see cref="WalkableStands"/>) within <paramref name="radius"/> of <paramref name="here"/>
    /// that pass <paramref name="ok"/> and are <see cref="FightStand"/>s, nearest first (sideways counts 2, a row 3, as
    /// <see cref="HotRisk.Nearest"/>).</summary>
    public static List<TilePoint> Stands(ITileGrid g, TilePoint here, int radius, int safeFall, Func<TilePoint, bool> ok)
    {
        var list = new List<(TilePoint S, int Cost)>();
        foreach (var s in WalkableStands(g, here, radius, safeFall))
        {
            if (!FightStand(g, s, safeFall) || !ok(s)) continue;
            list.Add((s, Math.Abs(s.X - here.X) * 2 + Math.Abs(s.Y - here.Y) * 3));
        }
        list.Sort((a, b) => a.Cost.CompareTo(b.Cost));
        return list.ConvertAll(e => e.S);
    }

    /// <summary>Stands with a clear straight shot at a target centred at (<paramref name="tx"/>, <paramref name="ty"/>)
    /// no farther than <paramref name="range"/> tiles (see <see cref="Stands"/>).</summary>
    public static List<TilePoint> ShotStands(ITileGrid g, TilePoint here, float tx, float ty, float range, int safeFall,
        int radius = SearchTiles, float stopTiles = 0.5f)
    {
        var solid = Solid(g);
        return Stands(g, here, radius, safeFall, s =>
        {
            var (cx, cy) = Centre(s);
            float dx = tx - cx, dy = ty - cy;
            return dx * dx + dy * dy <= range * range && Clear(solid, cx, cy, tx, ty, ShotHalfTiles, stopTiles);
        });
    }

    /// <summary>Half the size (tiles) of a hostile arrow's hitbox (10 px) for <see cref="CoverStands"/>.</summary>
    public const float ArrowHalfTiles = 5f / 16f;

    /// <summary>How far back along an unseen shooter's shots its position is guessed (tiles): archers shoot from 20-35.</summary>
    public const float UnseenSourceTiles = 25f;

    /// <summary>Where an unseen shooter is guessed to be: <see cref="UnseenSourceTiles"/> back along the shot that hit
    /// (its velocity at impact, px/tick) from the player's centre (<paramref name="cx"/>, <paramref name="cy"/>), no
    /// steeper than 60° (a falling arrow comes in steeper than the line to its shooter).</summary>
    public static (float X, float Y) GuessSource(float cx, float cy, float vx, float vy)
    {
        float dx = -vx, dy = -vy;
        if (MathF.Abs(dx) < 0.1f && MathF.Abs(dy) < 0.1f) return (cx, cy - UnseenSourceTiles);
        float maxDy = MathF.Abs(dx) * 1.732f;
        if (MathF.Abs(dx) >= 0.1f && MathF.Abs(dy) > maxDy) dy = MathF.Sign(dy) * maxDy;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        return (cx + dx / len * UnseenSourceTiles, cy + dy / len * UnseenSourceTiles);
    }

    /// <summary>Stands (see <see cref="Stands"/>) a shot from (<paramref name="sx"/>, <paramref name="sy"/>) can't reach:
    /// a solid block lies between: cover from a shooter nobody sees.</summary>
    public static List<TilePoint> CoverStands(ITileGrid g, TilePoint here, float sx, float sy, int safeFall, int radius = SearchTiles)
    {
        var solid = Solid(g);
        return Stands(g, here, radius, safeFall, s =>
        {
            var (cx, cy) = Centre(s);
            return !Clear(solid, sx, sy, cx, cy, ArrowHalfTiles, 0.5f);
        });
    }
}

/// <summary>What the line-of-fire reflex does about a shooter that hits the player and can't be shot back from here.</summary>
public enum ShooterMove { None, ToFire, Hide }

/// <param name="Hit">A hostile projectile hit the player this tick.</param>
/// <param name="Blocked">A visible shooter that can fire at the player (vanilla's own check for its shot) is within
/// range but the player's straight shot from here can't reach it, and auto-defend has no target.</param>
/// <param name="Walking">The reflex's walk is running.</param>
public readonly record struct ShooterInputs(bool Hit, bool Blocked, bool Walking);

/// <summary>
/// The line-of-fire reflex's timing (<see cref="LineOfFire"/>): a shooter that hit the player within
/// <see cref="HitMemoryTicks"/> and can't be shot back from where it stands is a threat the fight must answer: walk to
/// the nearest stand within <see cref="LineOfFire.SearchTiles"/> with a straight line of fire (then auto-defend shoots),
/// else out of its line of fire, and tell the LLM. A walk ends after <see cref="WalkMaxTicks"/>. A task that keeps
/// walking back into the line is stopped: <see cref="LoopTries"/> episodes within <see cref="LoopTicks"/>.
/// </summary>
public sealed class ShooterAnswer
{
    public const int HitMemoryTicks = 8 * 60;
    public const int WalkMaxTicks = 6 * 60;
    /// <summary>After an episode, wait this long before the next (the defence gets its chance to shoot).</summary>
    public const int CooldownTicks = 60;
    public const int LoopTries = 3, LoopTicks = 90 * 60;

    private long _now, _lastHit = long.MinValue / 2, _lastEnd = long.MinValue / 2;
    private readonly Queue<long> _episodes = new();

    /// <summary>Episodes started since the game started.</summary>
    public int Starts { get; private set; }

    /// <summary>Advance one tick. True when an episode should start now (the caller then plans the stands).</summary>
    public bool Tick(in ShooterInputs i)
    {
        _now++;
        if (i.Hit) _lastHit = _now;
        // Quiet for a while (the shooter is gone, far or not shooting): the loop count starts over.
        if (!i.Blocked && _now - _lastHit > HitMemoryTicks) _episodes.Clear();
        if (i.Walking || !i.Blocked) return false;
        return _now - _lastHit <= HitMemoryTicks && _now - _lastEnd >= _cooldown;
    }

    /// <summary>An episode started (<paramref name="hide"/>: out of the shooter's line, no stand with a shot). True when
    /// it is the <see cref="LoopTries"/>-th hide within <see cref="LoopTicks"/>: the task keeps walking back into the
    /// shooter's line (stop it, tell the LLM). Walks to a line of fire don't count: they end in a fight.</summary>
    public bool Started(bool hide = true)
    {
        Starts++;
        if (!hide) return false;
        while (_episodes.Count > 0 && _now - _episodes.Peek() > LoopTicks) _episodes.Dequeue();
        _episodes.Enqueue(_now);
        if (_episodes.Count < LoopTries) return false;
        _episodes.Clear();
        return true;
    }

    /// <summary>After an episode in which nothing could be done (no stand at all), wait this long before the next.</summary>
    public const int NothingCooldownTicks = 5 * 60;
    private int _cooldown = CooldownTicks;

    /// <summary>The episode's walk ended (arrived, failed or timed out), or nothing could be done
    /// (<paramref name="nothing"/>: the longer <see cref="NothingCooldownTicks"/> follows).</summary>
    public void Ended(bool nothing = false)
    {
        _lastEnd = _now;
        _cooldown = nothing ? NothingCooldownTicks : CooldownTicks;
    }

    /// <summary>A new task started, or the loop gave up: walks out of the line count from zero again.</summary>
    public void ForgetLoop() => _episodes.Clear();

    /// <summary>The walk has run too long.</summary>
    public bool TimedOut(long startedAt) => _now - startedAt >= WalkMaxTicks;

    public long Now => _now;

    /// <summary>Hits from a shooter nobody sees this close together stop the task and send the player into cover.</summary>
    public const int UnseenHits = 2, UnseenWindowTicks = 5 * 60;
    private readonly Queue<long> _unseen = new();

    /// <summary>A projectile hit with no visible shooter to answer (call after <see cref="Tick"/>). True when it makes
    /// <see cref="UnseenHits"/> within <see cref="UnseenWindowTicks"/> (then the count starts over).</summary>
    /// <summary>Shots on their way in (each dodged one counts once) with no shooter in view this close together count
    /// like <see cref="UnseenHits"/> hits: the dodging alone kept tasks paused for 40 s and more in the engine.</summary>
    public const int UnseenShotsAt = 4, UnseenShotsWindowTicks = 10 * 60;
    private readonly Queue<long> _unseenAt = new();

    /// <summary>A new hostile shot on its way in with no visible shooter. True on the <see cref="UnseenShotsAt"/>-th
    /// within <see cref="UnseenShotsWindowTicks"/> (then the count starts over).</summary>
    public bool UnseenShotAt()
    {
        while (_unseenAt.Count > 0 && _now - _unseenAt.Peek() > UnseenShotsWindowTicks) _unseenAt.Dequeue();
        _unseenAt.Enqueue(_now);
        if (_unseenAt.Count < UnseenShotsAt) return false;
        _unseenAt.Clear();
        _unseen.Clear();
        return true;
    }

    public bool UnseenHit()
    {
        while (_unseen.Count > 0 && _now - _unseen.Peek() > UnseenWindowTicks) _unseen.Dequeue();
        _unseen.Enqueue(_now);
        if (_unseen.Count < UnseenHits) return false;
        _unseen.Clear();
        _unseenAt.Clear();
        return true;
    }

    /// <summary>A hit lands on the shooter / it died: forget the hits, the fight works.</summary>
    public void Answered() => _lastHit = long.MinValue / 2;
}
