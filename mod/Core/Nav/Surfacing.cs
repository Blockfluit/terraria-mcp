using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>Where to go for air: <see cref="Path"/> runs from the body's position (exclusive) to <see cref="Air"/>,
/// the nearest position whose head row is known and dry. Dx/Up summarise the next few tiles of it.</summary>
public sealed record SurfaceChoice(TilePoint? Air, IReadOnlyList<TilePoint> Path, int Dx, bool Up)
{
    public bool Found => Air != null;

    /// <summary>The body can stand at <see cref="Air"/> (ground or a platform under it) and keep breathing; false when
    /// the air is only reached at the top of a water jump (or swum to, with nothing to stand on): the player sinks
    /// back, so the reflex walks out instead (<see cref="AirEscape.Wanted"/>: build a platform, pillar up).</summary>
    public bool Standing { get; init; } = true;

    /// <summary>The way to <see cref="Air"/> crosses unseen cells (likely rock): not a way to count on. Seen in a
    /// test (fixture drown_jungle_shaft): at the bottom of a pit flooded 23 rows deep the search "found" air through
    /// the unseen rock beside the pit, so the reflex kept jumping toward it instead of building out, until the breath
    /// was too low to climb 23 rows.</summary>
    public bool ThroughUnknown { get; init; }

    /// <summary>A known way: found, and not through unseen cells.</summary>
    public bool Known => Found && !ThroughUnknown;
}

/// <summary>
/// Picks the way to the nearest air for a player whose head is under water (pure; fair-vision grid). Searches body
/// positions (2x3, feet-left like the pathfinder) through every cell that isn't solid, lava or a hazard, 8-way with
/// no corner cutting, within <see cref="MaxRadius"/> tiles. Unknown cells may be crossed at a higher cost (they are
/// likely rock) but are never the air target. The target is a position whose head row (both cells) is known and
/// holds no water/honey. Ties go up first, then sideways: the cost of a step up is the lowest.
/// <para>That free 8-way search is for swimmers (<see cref="MovementProfile.CanSwim"/>). Without swimming (vanilla
/// default: the player sinks and can only jump off the bottom) the search follows the player's real options, like
/// the pathfinder's non-swimmer water model: walk along the bottom (stepping up or down it), rise only in a water jump
/// from ground (at most <c>waterJumpUp</c> tiles), sink everywhere else. So from the bottom of a lake too deep to jump
/// the head out of, it walks along the floor toward the shallow end (the shore slope) or to where a jump reaches air.
/// Standing with the head out beats a head out only at a jump's apex (<see cref="ApexPenalty"/>).</para>
/// </summary>
public static class SurfaceDirection
{
    public const int MaxRadius = 24;
    /// <summary>A swimmer's search reach: across a cavern lake to its shore (the one seen in play was ~34 wide).</summary>
    public const int SwimRadius = 36;
    /// <summary>Swimmers: extra cost of a step with the head under, so the way to a stand goes up first and along the
    /// surface (breathing) rather than along the bottom.</summary>
    private const int WetExtra = 6;
    /// <summary>How many path tiles <see cref="SurfaceChoice.Dx"/> / <see cref="SurfaceChoice.Up"/> look at.</summary>
    public const int Lookahead = 3;
    private const int UpCost = 9, SideCost = 10, DownCost = 11, DiagExtra = 4, UnknownExtra = 20;
    /// <summary>Non-swimmers: extra cost of air reached only at the top of a water jump (the player sinks back
    /// after a few breaths) over air it can stand in.</summary>
    public const int ApexPenalty = 80;
    private const int Sinking = -1;
    /// <summary>How much cheaper (cost units, ~10 per tile) another air must be to replace the one being steered for.</summary>
    public const int KeepBonus = 25;

    /// <summary>Rough ticks under water for a path of this cost (~10 per tile, <see cref="BreathMath.TicksPerSubmergedStep"/> each).</summary>
    public static int TicksFor(int cost) => cost * BreathMath.TicksPerSubmergedStep / SideCost;

    public static bool IsLiquid(TileKind k) => k is TileKind.Water or TileKind.Honey;

    /// <summary>Either head cell (top body row) holds water/honey.</summary>
    public static bool HeadInLiquid(ITileGrid g, TilePoint body) => Wet(g.Get(body.X, body.Y - 2)) || Wet(g.Get(body.X + 1, body.Y - 2));

    /// <summary>
    /// The body at <paramref name="body"/> rests only on floor slopes / half blocks (no full-top floor under either
    /// column): the real hitbox then sits up to half a tile (a slope: up to a tile) lower than the grid body, and vanilla's
    /// head check (<c>Collision.DrownCollision</c>: the top 12 px of the hitbox) reaches into the row under the head row.
    /// Seen in play (fixture wedge_pocket_real): in a pool whose water reached row 742, the body on a stone half block
    /// at row 744 read as "head in row 741, dry", but the game had the head under; the surfacing reflex steered for that
    /// "air" one tile away for 60-130 s at a time and handed back with the head still under, over and over.
    /// </summary>
    public static bool SunkOnLowTop(ITileGrid g, TilePoint body)
    {
        bool low = false;
        for (int x = body.X; x <= body.X + 1; x++)
        {
            var f = g.Get(x, body.Y + 1);
            if (!f.IsStandable) continue;
            if (!f.IsLowTop) return false;
            low = true;
        }
        return low;
    }

    /// <summary>The game would have the head under at <paramref name="body"/>: <see cref="HeadInLiquid"/>, or the body
    /// sinks onto a floor slope / half block (<see cref="SunkOnLowTop"/>) with liquid in the row under the head row.</summary>
    public static bool HeadWetAt(ITileGrid g, TilePoint body) =>
        HeadInLiquid(g, body)
        || (SunkOnLowTop(g, body) && (Wet(g.Get(body.X, body.Y - 1)) || Wet(g.Get(body.X + 1, body.Y - 1))));

    /// <summary>A head in this cell is under: water/honey, or liquid held in a passable tile (<see cref="TileInfo.ThinLiquid"/>:
    /// a platform, a rubble pile or a pot on a lake's floor).</summary>
    public static bool Wet(TileInfo t) => IsLiquid(t.Kind) || t.ThinLiquid;

    private static bool Breathable(ITileGrid g, TilePoint body)
    {
        for (int x = body.X; x <= body.X + 1; x++)
        {
            var t = g.Get(x, body.Y - 2);
            if (t.Kind == TileKind.Unknown || Wet(t)) return false;
        }
        return !HeadWetAt(g, body);
    }

    /// <summary>-1 blocked, 0 open, 1 open but some cell unknown.</summary>
    private static int Body(ITileGrid g, TilePoint p)
    {
        int unknown = 0;
        for (int y = p.Y - 2; y <= p.Y; y++)
            for (int x = p.X; x <= p.X + 1; x++)
            {
                var k = g.Get(x, y).Kind;
                if (k is TileKind.Solid or TileKind.Lava or TileKind.Hazard) return -1;
                if (k == TileKind.Unknown) unknown = 1;
            }
        return unknown;
    }

    /// <summary>Some body cell holds honey: a jump off the bottom there rises only honeyJumpUp tiles.</summary>
    private static bool InHoney(ITileGrid g, TilePoint p)
    {
        for (int y = p.Y - 2; y <= p.Y; y++)
            for (int x = p.X; x <= p.X + 1; x++)
                if (g.Get(x, y).Kind == TileKind.Honey) return true;
        return false;
    }

    private static bool Supported(ITileGrid g, TilePoint p) =>
        g.Get(p.X, p.Y + 1).IsStandable || g.Get(p.X + 1, p.Y + 1).IsStandable;

    /// <param name="canSwim">The player can swim up anywhere (<see cref="MovementProfile.CanSwim"/>); otherwise only
    /// the bottom and water jumps from it are used.</param>
    /// <param name="waterJumpUp">Tiles one jump off the bottom rises (<see cref="MovementProfile.MaxWaterJumpUp"/>).</param>
    /// <param name="honeyJumpUp">The same in honey (<see cref="MovementProfile.MaxHoneyJumpUp"/>).</param>
    /// <param name="startIsAir">False when the game says the head is under (vanilla's drown check) though the grid
    /// shows the head row dry: the body's own position is then never the answer (seen in play: a no-op "escape" to
    /// the body's own position every tick while the player drowned).</param>
    /// <param name="prefer">The air chosen last time: kept unless another is more than <see cref="KeepBonus"/> cheaper
    /// (re-made every tile moved, two near-equal targets otherwise flip the steering back and forth: seen in play, the
    /// reflex swam between two neighbouring floor cells until the player drowned).</param>
    /// <param name="breathTicks">Ticks of breath left. Non-swimmers: air to stand in that is farther than this (about
    /// <see cref="BreathMath.TicksPerSubmergedStep"/> per tile) loses to the nearest air at the top of a water jump,
    /// which is reached sooner (a breath there beats drowning on the way to the shore).</param>
    public static SurfaceChoice Choose(ITileGrid g, TilePoint body, int maxRadius = MaxRadius, bool canSwim = false,
        int waterJumpUp = JumpModel.VanillaWaterJumpUp, int honeyJumpUp = JumpModel.VanillaHoneyJumpUp, bool startIsAir = true,
        TilePoint? prefer = null, int breathTicks = int.MaxValue)
    {
        // A swimmer floating with the head out but nothing to stand on goes on to a stand (below).
        if (startIsAir && Breathable(g, body) && (!canSwim || Supported(g, body)))
            return new SurfaceChoice(body, Array.Empty<TilePoint>(), 0, false);
        if (!canSwim)
        {
            var w = ChooseWading(g, body, maxRadius, waterJumpUp, Math.Min(honeyJumpUp, waterJumpUp), prefer, breathTicks);
            // In honey with air only through unseen cells (likely rock): jump straight up for a breath instead. Seen in the
            // engine (dark hive pit, 244-honey-pit-hive-idle): it steered at "air" 24 rows down through the pit's wall,
            // never jumped, and drowned.
            return w.ThroughUnknown && InHoney(g, body) ? new SurfaceChoice(null, Array.Empty<TilePoint>(), 0, true) : w;
        }
        maxRadius = Math.Max(maxRadius, SwimRadius);
        int keep = prefer != null ? KeepBonus : 0, bestCost = int.MaxValue;
        TilePoint? fastest = null; // the first air reached, standing or not
        int fastestCost = 0;

        var dist = new Dictionary<TilePoint, int> { [body] = 0 };
        var parent = new Dictionary<TilePoint, TilePoint>();
        var open = new PriorityQueue<TilePoint, (int, int)>();
        int seq = 0;
        open.Enqueue(body, (0, seq++));
        TilePoint? found = null;
        while (open.TryDequeue(out var p, out var pr))
        {
            if (pr.Item1 != dist[p]) continue; // stale
            if ((long)pr.Item1 >= (long)bestCost + keep) break;
            if ((p != body || startIsAir) && Breathable(g, p))
            {
                if (fastest == null)
                {
                    fastest = p;
                    fastestCost = pr.Item1;
                }
                // Air with something to stand on ends the way. Air over open water doesn't: swim on along the surface to
                // the shore. Seen in play (a Hallow cavern lake ~34x17, winged player): the reflex swam straight up to the
                // surface, stopped there with nothing to stand on, sank to the floor and swam up again until a Recall Potion.
                if (Supported(g, p))
                {
                    int c = pr.Item1 - (p == prefer ? keep : 0);
                    if (c < bestCost)
                    {
                        bestCost = c;
                        found = p;
                    }
                    continue;
                }
            }
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var t = new TilePoint(p.X + dx, p.Y + dy);
                    if (Math.Abs(t.X - body.X) > maxRadius || Math.Abs(t.Y - body.Y) > maxRadius) continue;
                    int b = Body(g, t);
                    if (b < 0) continue;
                    if (dy < 0 && !WaterWithin(g, t, SwimJumpUp)) continue; // out of the water only as high as a jump
                    if (dx != 0 && dy != 0 && Body(g, new TilePoint(t.X, p.Y)) < 0 && Body(g, new TilePoint(p.X, t.Y)) < 0)
                        continue; // no corner cutting
                    int c = (dy < 0 ? UpCost : dy > 0 ? DownCost : SideCost) + (dx != 0 && dy != 0 ? DiagExtra : 0)
                            + b * UnknownExtra + (HeadWetAt(g, t) ? WetExtra : 0);
                    int nd = dist[p] + c;
                    if (dist.TryGetValue(t, out int od) && od <= nd) continue;
                    dist[t] = nd;
                    parent[t] = p;
                    open.Enqueue(t, (nd, seq++));
                }
        }

        // No stand in reach, or the way to it stays under longer than the breath: the nearest air first.
        if (found is { } stand && fastest is { } f && f != stand && fastestCost < WetPrefix(stand) && TicksFor(WetPrefix(stand)) > breathTicks)
            found = f;
        found ??= fastest;
        if (found is not { } air) return new SurfaceChoice(null, Array.Empty<TilePoint>(), 0, true); // just try up
        var path = new List<TilePoint>();
        for (var q = air; q != body; q = parent[q]) path.Add(q);
        path.Reverse();
        if (path.Count == 0) return new SurfaceChoice(body, path, 0, false);

        var look = path[Math.Min(Lookahead, path.Count) - 1];
        bool up = false;
        for (int i = 0; i < Math.Min(Lookahead, path.Count); i++) up |= path[i].Y < body.Y;
        return new SurfaceChoice(air, path, Math.Sign(look.X - body.X), up)
            { Standing = Supported(g, air), ThroughUnknown = path.Any(q => Body(g, q) > 0) };

        // Cost of the way to q up to its first position with the head out (the part under water).
        int WetPrefix(TilePoint q)
        {
            var first = q;
            for (var r = q; r != body; r = parent[r])
                if (Breathable(g, r)) first = r;
            return fastest == body ? 0 : dist[first];
        }
    }

    /// <summary>Rows a swimmer gets above the water: a jump out of it (Flippers: a normal jump; wings fly higher, but the
    /// way out of a lake is the shore, not the sky).</summary>
    public const int SwimJumpUp = 6;

    /// <summary>Liquid in the body at <paramref name="p"/> or within <paramref name="rows"/> rows under its feet (both
    /// columns, until a solid tile).</summary>
    private static bool WaterWithin(ITileGrid g, TilePoint p, int rows)
    {
        for (int x = p.X; x <= p.X + 1; x++)
            for (int y = p.Y - 2; y <= p.Y + rows; y++)
            {
                var t = g.Get(x, y);
                if (Wet(t)) return true;
                if (y > p.Y && t.Kind == TileKind.Solid) break;
            }
        return false;
    }

    /// <summary>Non-swimmer search over (position, water-jump state): 0 = on ground, 1..waterJumpUp = tiles risen
    /// in a jump from ground, <see cref="Sinking"/>. Up is set only when the very next step rises (jump now: a jump
    /// started early drifts into whatever is above the bottom on the way).</summary>
    private static SurfaceChoice ChooseWading(ITileGrid g, TilePoint body, int maxRadius, int waterJumpUp, int honeyJumpUp,
        TilePoint? prefer, int breathTicks)
    {
        int keep = prefer != null ? KeepBonus : 0;
        (TilePoint P, int R)? fastest = null; // the first air reached, standing or not
        int fastestCost = 0;
        var startKey = (body, Supported(g, body) ? 0 : Sinking);
        var dist = new Dictionary<(TilePoint P, int R), int> { [startKey] = 0 };
        var parent = new Dictionary<(TilePoint P, int R), (TilePoint P, int R)>();
        var open = new PriorityQueue<(TilePoint P, int R), (int, int)>();
        int seq = 0, bestCost = int.MaxValue;
        (TilePoint P, int R)? best = null;
        open.Enqueue(startKey, (0, seq++));
        while (open.TryDequeue(out var s, out var pr))
        {
            if (pr.Item1 != dist[s]) continue; // stale
            if ((long)pr.Item1 >= (long)bestCost + keep) break;
            var p = s.P;
            if (p != body && Breathable(g, p))
            {
                if (fastest == null)
                {
                    fastest = s;
                    fastestCost = pr.Item1;
                }
                int c = pr.Item1 + (s.R == 0 ? 0 : ApexPenalty) - (p == prefer ? keep : 0);
                if (c < bestCost)
                {
                    bestCost = c;
                    best = s;
                }
                continue;
            }
            int r = s.R;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nr = Sinking;
                    if (dy < 0)
                    {
                        if (r < 0 || r >= (InHoney(g, p) ? honeyJumpUp : waterJumpUp)) continue;
                        // A water jump drifts sideways at half speed at most: one column per two rows risen (measured
                        // on a test instance: ~5 columns over the 8 rows). One per row "found" air 20 rows up a pit's
                        // sloped wall (fixture drown_jungle_shaft) that no jump reaches, so the reflex kept jumping.
                        if (dx != 0 && r % 2 == 0 && r > 0) continue;
                        nr = r + 1;
                    }
                    var t = new TilePoint(p.X + dx, p.Y + dy);
                    if (Math.Abs(t.X - body.X) > maxRadius || Math.Abs(t.Y - body.Y) > maxRadius) continue;
                    int b = Body(g, t);
                    if (b < 0) continue;
                    if (dx != 0 && dy != 0 && Body(g, new TilePoint(t.X, p.Y)) < 0 && Body(g, new TilePoint(p.X, t.Y)) < 0)
                        continue; // no corner cutting
                    // Rising diagonally the body rises faster than it drifts: the column straight above must be open too
                    // (as the pathfinder's Wade).
                    if (dx != 0 && dy < 0 && Body(g, new TilePoint(p.X, t.Y)) < 0) continue;
                    bool supported = Supported(g, t);
                    if (dy == 0 && r < 0 && !supported) continue; // no drifting sideways while sinking
                    if (supported) nr = 0;
                    int c = (dy < 0 ? UpCost : dy > 0 ? DownCost : SideCost) + (dx != 0 && dy != 0 ? DiagExtra : 0)
                            + b * UnknownExtra;
                    int nd = pr.Item1 + c;
                    var key = (t, nr);
                    if (dist.TryGetValue(key, out int od) && od <= nd) continue;
                    dist[key] = nd;
                    parent[key] = s;
                    open.Enqueue(key, (nd, seq++));
                }
        }

        if (best is not { } air) return new SurfaceChoice(null, Array.Empty<TilePoint>(), 0, true); // just try up
        // Not enough breath for the way to the stand: the nearest air (a jump's apex) first, the stand after a breath.
        if (fastest is { } f && f != air && TicksFor(dist[air]) > breathTicks && fastestCost < dist[air]) air = f;
        var path = new List<TilePoint>();
        for (var q = air; q != startKey; q = parent[q]) path.Add(q.P);
        path.Reverse();
        var look = path[Math.Min(Lookahead, path.Count) - 1];
        return new SurfaceChoice(air.P, path, Math.Sign(look.X - body.X), path[0].Y < body.Y)
            { Standing = air.R == 0, ThroughUnknown = path.Any(q => Body(g, q) > 0) };
    }
}

/// <summary>
/// Steers a submerged player to air with <see cref="SurfaceDirection"/>. No Flippers (<c>canSwim</c> false): rising
/// means jumping off the bottom, so like the follower's Swim step: press jump on the ground after releasing it, hold
/// it while rising; the choice is re-made (whenever the body moves to another tile, and at least every
/// <see cref="RechooseTicks"/>) only while not rising, since mid-jump the search would see a sinking body, and
/// while rising it steers for the chosen air. With swimming, jump is pressed again whenever the player stops rising.
/// </summary>
public sealed class Surfacer
{
    private readonly bool _canSwim;
    private readonly int _waterJumpUp;

    public bool CanSwim => _canSwim;

    public Surfacer(bool canSwim = false, int waterJumpUp = JumpModel.VanillaWaterJumpUp)
    {
        _canSwim = canSwim;
        _waterJumpUp = waterJumpUp;
    }

    public const int RechooseTicks = 15;
    private const float Tolerance = 0.2f;

    private SurfaceChoice? _choice;
    private TilePoint _at;
    private int _age;
    private bool _jumpHeld;

    public SurfaceChoice? Choice => _choice;

    /// <summary>Times the air steered for changed to another one (a flip-flop shows up here).</summary>
    public int Switches { get; private set; }

    /// <param name="headWet">The game says the head is under (vanilla's drown check): the body's own position is not
    /// air even when the grid shows its head row dry (<see cref="SurfaceDirection.Choose"/>'s startIsAir).</param>
    /// <param name="breathTicks">Ticks of breath left (<see cref="SurfaceDirection.Choose"/>).</param>
    public ControlIntent Tick(ITileGrid grid, PlayerKinematics k, bool headWet = false, int breathTicks = int.MaxValue)
    {
        var body = NavMath.StandingTile(k, grid);
        bool rising = !_canSwim && !k.OnGround && k.VelY < 0 && _jumpHeld;
        if (_choice == null || (!rising && (body != _at || ++_age >= RechooseTicks)))
        {
            var last = _choice?.Air;
            _choice = SurfaceDirection.Choose(grid, body, canSwim: _canSwim, waterJumpUp: _waterJumpUp, startIsAir: !headWet,
                prefer: last, breathTicks: breathTicks);
            if (last != null && _choice.Air != null && _choice.Air != last) Switches++;
            _at = body;
            _age = 0;
        }

        var intent = default(ControlIntent);
        var c = _choice;
        if (c.Path.Count > 0)
        {
            var look = rising && c.Air is { } air ? air : c.Path[Math.Min(SurfaceDirection.Lookahead, c.Path.Count) - 1];
            float tx = look.X + PlayerPhysics.CenterOffset;
            if (k.X < tx - Tolerance) intent.Right = true;
            else if (k.X > tx + Tolerance) intent.Left = true;
        }
        if (rising) intent.Jump = true; // keep holding to the top of the water jump
        else if (c.Up)
        {
            if (k.OnGround) intent.Jump = !_jumpHeld; // a new jump needs the key released first
            else if (_canSwim) intent.Jump = k.VelY < 0 ? _jumpHeld : !_jumpHeld; // swim stroke again
        }
        _jumpHeld = intent.Jump;
        return intent;
    }

    public void Reset()
    {
        _choice = null;
        _age = 0;
        _jumpHeld = false;
        Switches = 0;
    }
}
