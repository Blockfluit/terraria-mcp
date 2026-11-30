using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Combat;

/// <summary>How a hostile gets to the player, for <see cref="Reachability"/>.</summary>
public enum ReachMove
{
    /// <summary>Fighter AI (Zombies, Skeletons, goblins): walks, jumps up to <see cref="Reachability.WalkerStepUp"/>
    /// rows when blocked and over short holes, walks off ledges, drops through platforms toward a player below.</summary>
    Walker,
    /// <summary>Slime AI: hops higher and farther than a walker jumps.</summary>
    Hopper,
    /// <summary>noGravity but stopped by tiles (Demon Eyes, Eaters of Souls, bats): flies through air only.</summary>
    Flyer,
    /// <summary>noTileCollide (ghosts, worms): no block stops it.</summary>
    PassesTiles,
    /// <summary>Wall-climbing spiders (Wall Creeper, Black Recluse, Blood Crawler, Jungle Creeper, Desert Scorpion; vanilla
    /// spider AI and their walking forms): they crawl in any direction over cells with a background wall (around their
    /// body's centre) and walk like a <see cref="Walker"/> where there is none. Solid tiles stop them like anything else.</summary>
    Climber,
}

/// <summary>Why a hostile counts as able to get at the player (<see cref="Reachability.Why"/>), for the log line
/// auto-defend writes when it engages (<c>reachable by walk</c>, ...).</summary>
public enum ReachWhy
{
    /// <summary>It can't get at the player.</summary>
    None,
    /// <summary>Its body already touches the player's.</summary>
    Touching,
    /// <summary>A walk (or a slime's hops) gets there.</summary>
    Walk,
    /// <summary>A flight through open cells gets there.</summary>
    Fly,
    /// <summary>A crawl over background walls (and walks) gets there.</summary>
    Climb,
    /// <summary>It passes through tiles (worms dig, ghosts drift): no block stops it.</summary>
    Dig,
    /// <summary>It touched the player within <see cref="ThreatRules.ReachContactTicks"/>.</summary>
    Contact,
    /// <summary>A boss.</summary>
    Boss,
    /// <summary>Its projectiles get to the player (through tiles, or along a clear line).</summary>
    Shot,
    /// <summary>The search ran out of positions before deciding (unsure = threat).</summary>
    Budget,
    /// <summary>Too far apart for the search box (unsure = threat).</summary>
    Far,
    /// <summary>The route found runs through cells the player hasn't seen (counted as open near seen open cells).</summary>
    UnknownCells,
}

/// <summary>A cell rectangle, inclusive (tiles): columns X0..X1, rows Y0..Y1 (y down).</summary>
public readonly record struct CellRect(int X0, int Y0, int X1, int Y1)
{
    public int Width => X1 - X0 + 1;
    public int Height => Y1 - Y0 + 1;

    /// <summary>Do the two rectangles overlap or share an edge (no cell between them)?</summary>
    public bool Touches(CellRect o) => X0 <= o.X1 + 1 && o.X0 <= X1 + 1 && Y0 <= o.Y1 + 1 && o.Y0 <= Y1 + 1;
}

/// <summary>
/// Can a visible hostile physically get to the player soon? User report: "Auto defense sometimes triggers even though
/// the enemy can't physically reach me since there is a wall in between." A bounded breadth-first walk over the
/// fair-vision grid from the hostile's body to one touching the player's body, within <see cref="MaxSteps"/> moves and
/// <see cref="MaxNodes"/> expanded positions (enough for every position of the largest search box, so it doesn't run
/// out; if it did, that would count as reachable: unsure = threat).
/// Unknown cells (never seen, not lit) count as open only within <see cref="UnknownSpan"/> cells of a seen open cell
/// (or of the hostile's own body, which is open by definition), else as rock. User report after the first fix: "the bot
/// still sometimes thinks it's being attacked even though the enemy can't reach him because of a wall": with every
/// unknown cell open, the search went around the lit rooms through the unlit rock between them (a cave's rock interior
/// is never revealed), so a hostile in the next cave counted as reachable. A dark tunnel deeper than the span is
/// treated as closed until it is lit; a hostile coming through it is engaged once it is near (or hits).
/// <list type="bullet">
/// <item>Walkers (fighter AI): a column at a time; blocked, they jump up to <see cref="WalkerStepUp"/> rows (with
/// headroom over their own column), jump holes up to <see cref="WalkerJumpCols"/> columns, fall off ledges, drop
/// through platforms. A closed door stops them unless <paramref name="opensDoors"/> (vanilla: most fighters always,
/// zombies and skeletons only in a Blood Moon, wiki Fighter AI; the Goblin Peon breaks them).</item>
/// <item>Hoppers (slimes): the same with <see cref="HopperStepUp"/> / <see cref="HopperJumpCols"/>.</item>
/// <item>Flyers: any of the 4 neighbouring positions whose cells are open for the whole body; closed doors stop them.</item>
/// <item>Climbers (wall spiders): flyer moves where a background wall is behind their centre (an unseen open cell is
/// assumed to have one), walker moves elsewhere; falling, they catch the first wall.</item>
/// <item>Tile passers: always reachable.</item>
/// </list>
/// Liquid counts as open and as something to stand on (they swim across). Not thread-safe (reuses its buffers).
/// </summary>
public sealed class Reachability
{
    public const int WalkerStepUp = 6, WalkerJumpCols = 4;
    public const int HopperStepUp = 7, HopperJumpCols = 7;
    /// <summary>Moves (about a column or a cell each) a hostile is followed: about 8 s of a Zombie's walk.</summary>
    public const int MaxSteps = 48;
    /// <summary>Positions expanded per check before giving up (and calling it reachable): every position of the largest
    /// box, so a closed region of the box is always searched to the end. Was 2000: a flyer next to a big cave (a cave bat,
    /// a spider on its walls) ran out in that cave and counted as reachable.</summary>
    public const int MaxNodes = MaxBoxW * MaxBoxH + 64;
    /// <summary>An unknown cell counts as open within this many cells (any direction) of a seen open cell or of the
    /// hostile's body, else as solid.</summary>
    public const int UnknownSpan = 2;
    private const int MaxFall = 60;

    /// <summary>Cells beyond the hostile's and the player's bodies the search may use (the rest counts as blocked):
    /// a route out that far is not "soon".</summary>
    public const int Margin = 8;
    /// <summary>A search box wider or taller than this (a hostile far away) is not searched: reachable.</summary>
    public const int MaxBoxW = 96, MaxBoxH = 64;

    private readonly HashSet<long> _seen = new();
    private readonly Queue<(int X, int Y, int D)> _queue = new();
    // The search box's cells, read from the grid at most once each: 0 = not read yet, else 1 + TileKind, +0x80 a door,
    // +0x40 a background wall.
    private byte[] _cells = new byte[MaxBoxW * MaxBoxH];
    // Unknown cells resolved: 0 = not yet, 1 = open (near a seen open cell), 2 = counted as solid.
    private byte[] _unknown = new byte[MaxBoxW * MaxBoxH];
    private CellRect _hostile;
    private readonly HashSet<long> _viaUnknown = new();
    private int _bx, _by, _bw, _bh;
    private ITileGrid _g = null!;

    /// <summary>Grid cells read by the last check.</summary>
    public int LastReads { get; private set; }

    /// <summary>Ticks a <see cref="CanReach"/> answer is kept per hostile before it is worked out again.</summary>
    public const int CacheTicks = 12;

    /// <summary>
    /// Does a visible hostile threaten the player, i.e. may auto-defend engage, dodge, turn or back off for it? Yes when
    /// no block stops it (<paramref name="passesTiles"/>), it is a boss, it touched the player within
    /// <see cref="ThreatRules.ReachContactTicks"/>, its projectiles pass through tiles (<paramref name="shotsPassTiles"/>:
    /// Demons' sickles, Goblin Sorcerers' Chaos Balls), it shoots tile-bound projectiles and has a clear line for them
    /// (<paramref name="shooterClearShot"/>: vanilla Collision.CanHit from it to the player), or its body can get to the
    /// player (<paramref name="canReach"/>, only asked when nothing else decides).
    /// </summary>
    public static bool Threatens(bool passesTiles, bool boss, bool recentContact, bool shotsPassTiles, bool shooterClearShot,
        Func<bool> canReach) =>
        passesTiles || boss || recentContact || shotsPassTiles || shooterClearShot || canReach();

    /// <summary><see cref="Threatens"/> with the reason (<see cref="ReachWhy.None"/>: no threat); the walk's reason
    /// comes from <paramref name="walk"/> (<see cref="LastWhy"/> of a <see cref="CanReach"/>).</summary>
    public static ReachWhy Why(bool passesTiles, bool boss, bool recentContact, bool shotsPassTiles, bool shooterClearShot,
        Func<ReachWhy> walk) =>
        passesTiles ? ReachWhy.Dig : boss ? ReachWhy.Boss : recentContact ? ReachWhy.Contact
        : shotsPassTiles || shooterClearShot ? ReachWhy.Shot : walk();

    /// <summary>Why the last <see cref="CanReach"/> said yes (<see cref="ReachWhy.None"/> when it said no).</summary>
    public ReachWhy LastWhy { get; private set; }

    /// <summary>The reason a yes of the given move gets (a found route).</summary>
    private static ReachWhy RouteWhy(ReachMove move) => move switch
    {
        ReachMove.Flyer => ReachWhy.Fly,
        ReachMove.Climber => ReachWhy.Climb,
        ReachMove.PassesTiles => ReachWhy.Dig,
        _ => ReachWhy.Walk,
    };

    /// <summary>Positions expanded by the last <see cref="CanReach"/> (for tests and perf).</summary>
    public int LastNodes { get; private set; }

    /// <param name="body">The hostile's body cells now (feet = <see cref="CellRect.Y1"/>).</param>
    /// <param name="player">The player's body cells.</param>
    public bool CanReach(ITileGrid g, ReachMove move, CellRect body, CellRect player, bool opensDoors)
    {
        bool r = Search(g, move, body, player, opensDoors, out var why);
        LastWhy = r ? why : ReachWhy.None;
        return r;
    }

    private bool Search(ITileGrid g, ReachMove move, CellRect body, CellRect player, bool opensDoors, out ReachWhy why)
    {
        LastNodes = LastReads = 0;
        why = RouteWhy(move);
        if (move == ReachMove.PassesTiles) return true;
        if (body.Touches(player)) { why = ReachWhy.Touching; return true; }
        int w = Math.Max(1, body.Width), h = Math.Max(1, body.Height);
        int up = move == ReachMove.Hopper ? HopperStepUp : WalkerStepUp;
        _bx = Math.Min(body.X0, player.X0) - Margin;
        _by = Math.Min(body.Y0, player.Y0) - Margin - up;
        _bw = Math.Max(body.X1, player.X1) + Margin - _bx + 1;
        _bh = Math.Max(body.Y1, player.Y1) + Margin - _by + 1;
        if (_bw > MaxBoxW || _bh > MaxBoxH) { why = ReachWhy.Far; return true; }
        Array.Clear(_cells, 0, _bw * _bh);
        Array.Clear(_unknown, 0, _bw * _bh);
        _g = g;
        _hostile = body;
        _climber = move == ReachMove.Climber;
        _seen.Clear();
        _queue.Clear();
        _viaUnknown.Clear();
        int sx = body.X0, sy = body.Y1;
        if (!Clear(g, sx, sy, w, h, opensDoors))
        {
            // Rounding put a cell of the hitbox into a block: a free neighbour position, else the body as it is.
            foreach (var (dx, dy) in Nudges)
                if (Clear(g, sx + dx, sy + dy, w, h, opensDoors)) { sx += dx; sy += dy; break; }
        }
        if (move != ReachMove.Flyer) sy = Fall(g, sx, sy, w, h, opensDoors);
        _w = w;
        _h = h;
        Push(sx, sy, 0, false);
        while (_queue.Count > 0)
        {
            var (x, y, d) = _queue.Dequeue();
            bool viaUnknown = _viaUnknown.Contains(Key(x, y));
            if (new CellRect(x, y - h + 1, x + w - 1, y).Touches(player)) return Found(viaUnknown, ref why);
            if (move is not ReachMove.Flyer && JumpTouches(x, y, w, h, up, player, opensDoors)) return Found(viaUnknown, ref why);
            if (++LastNodes > MaxNodes) { why = ReachWhy.Budget; return true; } // unsure: a threat
            if (d >= MaxSteps) continue;
            _from = viaUnknown;
            if (move == ReachMove.Flyer) ExpandFlyer(g, x, y, d, w, h, opensDoors);
            else
            {
                if (_climber && OnWall(x, y, w, h)) ExpandFlyer(g, x, y, d, w, h, opensDoors);
                ExpandWalker(g, x, y, d, w, h, opensDoors, move == ReachMove.Hopper);
            }
        }
        return false;
    }

    private bool _climber, _from;
    private int _w, _h;

    private bool Found(bool viaUnknown, ref ReachWhy why)
    {
        if (viaUnknown) why = ReachWhy.UnknownCells;
        return true;
    }

    private static long Key(int x, int y) => ((long)x << 32) | (uint)y;

    /// <summary>A climber at this position has a background wall behind its body's centre (the 3x3 cells around it; an
    /// unseen open cell counts as one: unsure = it can climb).</summary>
    private bool OnWall(int x, int y, int w, int h)
    {
        int cx = x + (w - 1) / 2, cy = y - (h - 1) / 2;
        for (int c = cx - 1; c <= cx + 1; c++)
            for (int r = cy - 1; r <= cy + 1; r++)
            {
                var k = Kind(c, r, out _, out bool wall);
                if (wall || k == TileKind.Unknown) return true;
            }
        return false;
    }

    /// <summary>A jump from this stand reaches the player: straight up (headroom clear) up to
    /// <paramref name="up"/> rows, the body a column either side of its stand (seen: goblins under a player dodging in
    /// the air were judged unable to reach it, so auto-defend stopped swinging at them).</summary>
    private bool JumpTouches(int x, int y, int w, int h, int up, CellRect player, bool doors)
    {
        if (!HasFloor(_g, x, y, w)) return false;
        for (int k = 1; k <= up; k++)
        {
            if (!Clear(_g, x, y - k, w, h, doors)) return false;
            for (int dx = -1; dx <= 1; dx++)
                if (new CellRect(x + dx, y - k - h + 1, x + dx + w - 1, y - k).Touches(player) && Clear(_g, x + dx, y - k, w, h, doors))
                    return true;
        }
        return false;
    }

    private static readonly (int, int)[] Nudges = { (0, -1), (-1, 0), (1, 0), (-1, -1), (1, -1), (0, 1) };

    private void Push(int x, int y, int d) => Push(x, y, d, _from || BodyUnknown(x, y));

    /// <summary>A body at this position stands in an unknown cell counted as open.</summary>
    private bool BodyUnknown(int x, int y)
    {
        for (int c = x; c < x + _w; c++)
            for (int r = y - _h + 1; r <= y; r++)
                if (Kind(c, r, out _) == TileKind.Unknown) return true;
        return false;
    }

    private void Push(int x, int y, int d, bool viaUnknown)
    {
        if (!_seen.Add(Key(x, y))) return;
        _queue.Enqueue((x, y, d));
        if (viaUnknown) _viaUnknown.Add(Key(x, y));
    }

    private void ExpandFlyer(ITileGrid g, int x, int y, int d, int w, int h, bool doors)
    {
        if (Clear(g, x + 1, y, w, h, doors)) Push(x + 1, y, d + 1);
        if (Clear(g, x - 1, y, w, h, doors)) Push(x - 1, y, d + 1);
        if (Clear(g, x, y + 1, w, h, doors)) Push(x, y + 1, d + 1);
        if (Clear(g, x, y - 1, w, h, doors)) Push(x, y - 1, d + 1);
    }

    private void ExpandWalker(ITileGrid g, int x, int y, int d, int w, int h, bool doors, bool hopper)
    {
        int stepUp = hopper ? HopperStepUp : WalkerStepUp, jump = hopper ? HopperJumpCols : WalkerJumpCols;
        // Resting on unseen rock (fell through unseen open cells): nothing known to walk on, a dead end.
        if (!HasFloor(g, x, y, w)) return;
        for (int dir = -1; dir <= 1; dir += 2)
        {
            int nx = x + dir;
            if (Clear(g, nx, y, w, h, doors))
            {
                int land = Fall(g, nx, y, w, h, doors);
                Push(nx, land, d + 1);
                // A hole ahead: jump it (rising a row, clear all the way across).
                if (land > y)
                    for (int k = 2; k <= jump; k++)
                    {
                        int jx = x + dir * k;
                        if (!Clear(g, jx, y - 1, w, h, doors)) break;
                        Push(jx, Fall(g, jx, y - 1, w, h, doors), d + k);
                    }
            }
            else
            {
                // Blocked: jump up onto it, with headroom above its own column.
                for (int up = 1; up <= stepUp; up++)
                {
                    if (!Clear(g, x, y - up, w, h, doors)) break;
                    if (Clear(g, nx, y - up, w, h, doors))
                    {
                        Push(nx, Fall(g, nx, y - up, w, h, doors), d + up);
                        break;
                    }
                }
            }
            // A ledge overhead (a floating floor, the top of a slab): jump up and land on it.
            for (int up = 1; up <= stepUp; up++)
            {
                if (!Clear(g, x, y - up, w, h, doors)) break;
                if (Clear(g, nx, y - up, w, h, doors) && HasFloor(g, nx, y - up, w) && !HasFloor(g, x, y - up, w))
                    Push(nx, y - up, d + up);
            }
        }
        // Through a platform it stands on, toward a player below.
        if (OnPlatformOnly(g, x, y, w)) Push(x, Fall(g, x, y + 1, w, h, doors), d + 1);
    }

    /// <summary>Where a body at feet row <paramref name="y"/> comes to rest falling straight down.</summary>
    private int Fall(ITileGrid g, int x, int y, int w, int h, bool doors)
    {
        for (int i = 0; i < MaxFall && !HasFloor(g, x, y, w) && Clear(g, x, y + 1, w, h, doors) && !(_climber && OnWall(x, y, w, h)); i++) y++;
        return y;
    }

    private bool HasFloor(ITileGrid g, int x, int y, int w)
    {
        for (int c = x; c < x + w; c++)
            if (Floor(Kind(c, y + 1, out _))) return true;
        return false;
    }

    private bool OnPlatformOnly(ITileGrid g, int x, int y, int w)
    {
        bool platform = false;
        for (int c = x; c < x + w; c++)
        {
            var k = Kind(c, y + 1, out _);
            if (k == TileKind.Platform) platform = true;
            else if (k != TileKind.Air) return false;
        }
        return platform;
    }

    /// <summary>The cell's kind (outside the search box: solid), read from the grid once per check. An unknown cell
    /// comes back as Unknown (open) within <see cref="UnknownSpan"/> of a seen open cell or the hostile's body, else as
    /// Solid.</summary>
    private TileKind Kind(int x, int y, out bool door) => Kind(x, y, out door, out _);

    private TileKind Kind(int x, int y, out bool door, out bool wall)
    {
        var k = Raw(x, y, out door, out wall);
        if (k != TileKind.Unknown) return k;
        int i = (y - _by) * _bw + (x - _bx);
        if (_unknown[i] == 0) _unknown[i] = (byte)(UnderHostile(x, y) ? 3 : NearKnownOpen(x, y) ? 1 : 2);
        return _unknown[i] switch { 2 => Void, 3 => TileKind.Solid, _ => TileKind.Unknown };
    }

    /// <summary>Unknown cells nothing can enter or stand on (far from every seen open cell).</summary>
    private const TileKind Void = (TileKind)100;

    /// <summary>The row right under the hostile's body: it stands there (an unseen floor under a lit hostile).</summary>
    private bool UnderHostile(int x, int y) => y == _hostile.Y1 + 1 && x >= _hostile.X0 && x <= _hostile.X1;

    private bool NearKnownOpen(int x, int y)
    {
        var near = new CellRect(x - UnknownSpan, y - UnknownSpan, x + UnknownSpan, y + UnknownSpan);
        if (near.X0 <= _hostile.X1 && _hostile.X0 <= near.X1 && near.Y0 <= _hostile.Y1 && _hostile.Y0 <= near.Y1) return true;
        for (int c = near.X0; c <= near.X1; c++)
            for (int r = near.Y0; r <= near.Y1; r++)
                if (Raw(c, r, out _, out _) is not (TileKind.Solid or TileKind.Unknown)) return true;
        return false;
    }

    private TileKind Raw(int x, int y, out bool door, out bool wall)
    {
        door = wall = false;
        int lx = x - _bx, ly = y - _by;
        if (lx < 0 || ly < 0 || lx >= _bw || ly >= _bh) return TileKind.Solid;
        int i = ly * _bw + lx;
        byte c = _cells[i];
        if (c == 0)
        {
            var t = _g.Get(x, y);
            LastReads++;
            c = (byte)((1 + (int)t.Kind) | (t.Door ? 0x80 : 0) | (t.Wall ? 0x40 : 0));
            _cells[i] = c;
        }
        door = (c & 0x80) != 0;
        wall = (c & 0x40) != 0;
        return (TileKind)((c & 0x3f) - 1);
    }

    // (Not Unknown: an unseen cell is no floor, so a dark chasm or pit is never walked across on its unseen top row;
    // a body falls through unseen open cells and is stuck on the unseen rock under them.)
    private static bool Floor(TileKind t) => t is TileKind.Solid or TileKind.Platform or TileKind.Water
        or TileKind.Honey or TileKind.Lava;

    private bool Clear(ITileGrid g, int x, int feet, int w, int h, bool doors)
    {
        for (int c = x; c < x + w; c++)
            for (int r = feet - h + 1; r <= feet; r++)
            {
                var k = Kind(c, r, out bool door);
                if (k == Void || (k == TileKind.Solid && !(doors && door))) return false;
            }
        return true;
    }
}
