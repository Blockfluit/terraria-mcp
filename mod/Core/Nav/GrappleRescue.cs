using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>
/// Knocked off the hellbridge over a lava sea (engine benchmark 46: the last losses of the end-to-end plan), the vanilla
/// way back is a grappling hook: fire it at the bridge while still falling (or from the lava, if the bridge is in reach),
/// get pulled up to it, jump off the hook and land on top. Pure: target choice and the per-tick steps; the game glue
/// presses the hook key (vanilla QuickGrapple aims at the cursor) and reads whether a hook is attached.
/// <list type="number">
/// <item>Aim: a solid tile within <c>reach</c> of the player's centre whose top is open (a bridge tile you could stand on),
/// the line to it clear of other blocks; an end tile (open on the side facing the player) first, then the nearest.</item>
/// <item>Fire: press the hook for a tick; if nothing attaches within <see cref="AttachTicks"/>, try again (another
/// target) after <see cref="RetryTicks"/>.</item>
/// <item>Pulled: no keys until the pull ends (the body is within <see cref="PulledTiles"/> of the target or the pull
/// stalls), at most <see cref="MaxPullTicks"/>.</item>
/// <item>Climb: jump (vanilla releases the hook) and steer: away from the bridge while the body is under it, straight up
/// while it is beside the bridge's end and below its top (steering in there put the head under the bridge: engine
/// scenario 140-lava-bridge-fall-pit lost 3 of 5 runs that way, the body fell into the lava pit and sank), then onto the
/// stand above the target; a second jump (Cloud in a Bottle) when falling back below the top; done once standing on
/// ground out of the lava.</item>
/// <item>In lava with no stand in reach (a pit 16 rows under the bridge, the bank a sheer wall): hook a wall tile high up
/// (<see cref="ChooseAnchor"/>) to get out of the lava, hang there (<see cref="Phase.Hanging"/>, no keys) and throw again
/// at a stand as soon as one is in reach from the hang, else at a wall tile higher up the face (vanilla: a new throw
/// replaces the latched hook).</item>
/// </list>
/// </summary>
public sealed class GrappleRescue
{
    public const int AttachTicks = 25, RetryTicks = 20, MaxPullTicks = 120, MaxClimbTicks = 90;
    public const float PulledTiles = 2.5f;
    /// <summary>A wall anchor's row must be at least this many rows above the player's centre (out of the lava).</summary>
    public const int AnchorRise = 4;
    /// <summary>Hanging from a wall anchor: look for a stand in reach every this many ticks (a new throw each time one is found).</summary>
    public const int HangLookTicks = 10;
    /// <summary>Hanging longer than this with no stand in reach: let go (and wait <see cref="HangRetryTicks"/>), the
    /// paused task or the LLM decides.</summary>
    public const int MaxHangTicks = 20 * 60, HangRetryTicks = 10 * 60;

    /// <summary>A hook line may meet the target's face this many rows below it (it latches there; the climb clears them).</summary>
    public const int FaceRows = 3;
    /// <summary>The pull counts as over when the body has hung still this long (latched on the face below the target).</summary>
    public const int StallTicks = 12;

    public enum Phase { Idle, Firing, Pulled, Climbing, Hanging }

    /// <summary>The target is a wall anchor (hang there), not a stand (climb onto it).</summary>
    public bool AnchorTarget { get; private set; }

    public Phase State { get; private set; } = Phase.Idle;
    public TilePoint? Target { get; private set; }
    public int Fired { get; private set; }
    private int _ticks, _retry;
    private int _away, _still, _fallTick = -1;

    /// <summary>One tick's controls (and whether the rescue owns them).</summary>
    public readonly record struct Step(bool Active, bool Hook, TilePoint? Aim, bool Jump, int Dir, bool Done = false);

    /// <param name="cx">Player centre x (tiles).</param>
    /// <param name="cy">Player centre y (tiles).</param>
    /// <param name="feetX">Feet-left tile column.</param>
    /// <param name="feetY">Feet row.</param>
    /// <param name="onGround">Standing (velocity.Y == 0) on something.</param>
    /// <param name="inLava">The body is in lava.</param>
    /// <param name="attached">A hook of the player's is attached (vanilla grappling[0] &gt;= 0).</param>
    /// <param name="need">Rescue wanted: the fall ends in lava / fatally, or the body is in lava.</param>
    /// <param name="reach">The hook's reach in tiles.</param>
    /// <param name="vy">Vertical speed (tiles/tick, + = down): a second jump when falling back during the climb.</param>
    public Step Tick(ITileGrid g, float cx, float cy, int feetX, int feetY, bool onGround, bool inLava, bool attached, bool need, float reach,
        float vy = 0f)
    {
        if (_retry > 0) _retry--;
        switch (State)
        {
            case Phase.Idle:
                if (!need || _retry > 0) return default;
                bool anchor = false;
                int limit = inLava ? SurfaceLimit(g, cx, cy) : int.MaxValue;
                if (ChooseTarget(g, cx, cy, reach, limit) is not { } aim)
                {
                    if (!inLava || ChooseAnchor(g, cx, cy, reach) is not { } wall)
                    {
                        _retry = RetryTicks;
                        return default;
                    }
                    aim = wall;
                    anchor = true;
                }
                Target = aim;
                AnchorTarget = anchor;
                State = Phase.Firing;
                _ticks = 0;
                Fired++;
                return new Step(true, Hook: true, Aim: aim, Jump: false, Dir: 0);
            case Phase.Firing:
                _ticks++;
                if (attached)
                {
                    State = Phase.Pulled;
                    _ticks = 0;
                    _still = 0;
                    return new Step(true, false, Target, false, 0);
                }
                if (_ticks > AttachTicks)
                {
                    Reset();
                    _retry = RetryTicks;
                    return default;
                }
                return new Step(true, false, Target, false, 0);
            case Phase.Pulled:
            {
                _ticks++;
                var t = Target!.Value;
                float dx = t.X + 0.5f - cx, dy = t.Y + 0.5f - cy;
                bool close = dx * dx + dy * dy <= PulledTiles * PulledTiles;
                _still = attached && MathF.Abs(vy) < 0.02f ? _still + 1 : 0;
                if (_still >= StallTicks && _ticks > StallTicks) close = true;
                if (!attached && _ticks > 2 && !close)
                {
                    // Let go or broke off far from it: start over.
                    Reset();
                    return default;
                }
                if (AnchorTarget && (close || _ticks > MaxPullTicks || (attached && _ticks > 20 && !inLava)))
                {
                    State = Phase.Hanging;
                    _ticks = 0;
                    return new Step(true, false, null, false, 0);
                }
                if (close || _ticks > MaxPullTicks)
                {
                    State = Phase.Climbing;
                    _ticks = 0;
                    _fallTick = -1;
                    _away = OpenSide(g, t, cx);
                    return new Step(true, false, null, Jump: true, Dir: _away);
                }
                return new Step(true, false, Target, false, 0);
            }
            case Phase.Climbing:
            {
                _ticks++;
                var t = Target!.Value;
                if (onGround && !inLava && feetY < t.Y + 1 && _ticks > 2)
                {
                    Reset();
                    return new Step(false, false, null, false, 0, Done: true);
                }
                if (_ticks > MaxClimbTicks)
                {
                    Reset();
                    _retry = RetryTicks;
                    return default;
                }
                // Falling back past the bridge, out from under it: throw again at once while it is still in reach (no retry
                // wait). Not while still under it: a new throw from there pulled the body back under the bridge, where the
                // jump hits its underside (seen in the engine: 12 throws in a row under a bridge's end).
                if (_ticks > 10 && _fallTick >= 0 && _ticks - _fallTick > 8 && vy > 0.1f && feetY > t.Y + 2 && !SolidUnder(g, feetX, t.Y))
                {
                    Reset();
                    return default;
                }
                // Under the bridge (body columns over solid row tiles, feet below the row): steer out past the end first;
                // beside its end and still below its top: straight up (a step toward it puts the head under it).
                int toward = Math.Sign(t.X + 0.5f - cx);
                bool below = feetY >= t.Y;
                bool under = below && SolidUnder(g, feetX, t.Y);
                // (Seen in the engine: pulled to 2 columns beside the end, a step toward it went under it at once.)
                int dir = under ? _away : below ? 0 : toward;
                // Hold for the full jump height; falling back while still below the top: jump again (a double jump, if any).
                // (Releasing a hook gives a short jump: holding the key on into the fall used up the window for the second
                // one, seen in the engine with the bridge 19 rows over lava: 17 throws in a row, never on top.)
                bool rising = _ticks <= 2 || vy < 0f;
                if (!rising && _fallTick < 0) _fallTick = _ticks;
                bool jump = rising || (below && (_ticks - _fallTick) % 2 == 1);
                return new Step(true, false, null, jump, dir);
            }
            case Phase.Hanging:
            {
                _ticks++;
                if (!attached)
                {
                    // Let go or broke off: start over (in lava a new anchor or stand is looked for).
                    Reset();
                    return default;
                }
                // A stand in reach: throw at it. Else a wall tile higher up (up the bank's face, a throw at a time).
                if (_ticks % HangLookTicks == 0 && (ChooseTarget(g, cx, cy, reach) ?? ChooseAnchor(g, cx, cy, reach)) is { } next)
                {
                    AnchorTarget = ChooseTarget(g, cx, cy, reach) == null;
                    Target = next;
                    State = Phase.Firing;
                    _ticks = 0;
                    Fired++;
                    return new Step(true, Hook: true, Aim: next, Jump: false, Dir: 0);
                }
                if (_ticks > MaxHangTicks)
                {
                    Reset();
                    _retry = HangRetryTicks;
                    return default;
                }
                return new Step(true, false, null, false, 0);
            }
        }
        return default;
    }

    public void Reset()
    {
        State = Phase.Idle;
        Target = null;
        AnchorTarget = false;
        _ticks = 0;
    }

    /// <summary>In lava with no stand in reach: a solid tile to hang from, at least <see cref="AnchorRise"/> rows above
    /// the player's centre, with an open cell on the side facing the player (or under it) and a clear line to it; the
    /// highest such tile, then the nearest.</summary>
    public static TilePoint? ChooseAnchor(ITileGrid g, float cx, float cy, float reach)
    {
        TilePoint? best = null;
        float bestScore = float.MaxValue;
        int r = (int)MathF.Ceiling(reach);
        int x0 = (int)MathF.Floor(cx), y0 = (int)MathF.Floor(cy);
        for (int y = y0 - r; y <= y0 - AnchorRise; y++)
            for (int x = x0 - r; x <= x0 + r; x++)
            {
                if (g.Get(x, y).Kind != TileKind.Solid) continue;
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy, d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > reach) continue;
                int side = Math.Sign(cx - (x + 0.5f));
                bool faceOpen = (side != 0 && Open(g.Get(x + side, y).Kind)) || Open(g.Get(x, y + 1).Kind);
                if (!faceOpen || NearLava(g, x, y) || !LineClear(g, cx, cy, x, y)) continue;
                float score = y * 4f + d; // higher first (a row is worth 4 tiles of distance)
                if (score < bestScore) { bestScore = score; best = new TilePoint(x, y); }
            }
        return best;
    }

    private static bool Open(TileKind k) => k is TileKind.Air or TileKind.Unknown;



    /// <summary>The tile to hook: solid, open on top (3 rows of air above: something to stand on), within
    /// <paramref name="reach"/> (centre to centre) and with a clear line to it; an end tile facing the player first.</summary>
    /// <param name="maxRow">In lava: only tiles on this row or higher (above the lava's surface, see <see cref="SurfaceLimit"/>).</param>
    public static TilePoint? ChooseTarget(ITileGrid g, float cx, float cy, float reach, int maxRow = int.MaxValue)
    {
        TilePoint? best = null;
        float bestScore = float.MaxValue;
        int r = (int)MathF.Ceiling(reach);
        int x0 = (int)MathF.Floor(cx), y0 = (int)MathF.Floor(cy);
        for (int y = y0 - r; y <= y0 + r; y++)
            for (int x = x0 - r; x <= x0 + r; x++)
            {
                if (y > maxRow || g.Get(x, y).Kind != TileKind.Solid) continue;
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy, d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > reach) continue;
                if (!OpenAbove(g, x, y) || NearLava(g, x, y)) continue;
                if (!LineClear(g, cx, cy, x, y)) continue;
                int side = Math.Sign(cx - (x + 0.5f));
                bool OpenAt(int dx) => g.Get(x + dx, y).Kind is not (TileKind.Solid or TileKind.Platform);
                // An end facing the player first; an end open on the other side next (from under the bridge the pull to
                // its end tile brings the body out from under it); then the nearest tile.
                bool end = side != 0 && OpenAt(side);
                bool farEnd = !end && (OpenAt(-1) || OpenAt(1));
                float score = d + (end ? 0f : farEnd ? 2f : 6f);
                if (score < bestScore) { bestScore = score; best = new TilePoint(x, y); }
            }
        return best;
    }

    /// <summary>Lava in the tile's own row or the 3 rows over it, in its column or beside it: a stand at (or in) the lava's
    /// surface. Seen in instance 0 (death "Bot likes to play in magma", the bridge 19 rows over a pool): in the lava the
    /// rescue hooked a tile at the pool's surface (3957,2271) instead of anything above it, and the body stayed in the lava.</summary>
    /// <summary>In lava: the lowest row a hook target may be on: 2 rows above the lava's top over the body's centre (a
    /// stand at the pool's edge, level with its surface, keeps the body in the lava; the rescue must pull it up).</summary>
    public static int SurfaceLimit(ITileGrid g, float cx, float cy)
    {
        int x = (int)MathF.Floor(cx), y = (int)MathF.Floor(cy);
        for (int i = 0; i < 40 && g.Get(x, y - 1).Kind == TileKind.Lava; i++) y--;
        return y - 2;
    }

    public static bool NearLava(ITileGrid g, int x, int y)
    {
        for (int r = y - 3; r <= y; r++)
            for (int c = x - 1; c <= x + 1; c++)
                if (g.Get(c, r).Kind == TileKind.Lava) return true;
        return false;
    }

    private static bool OpenAbove(ITileGrid g, int x, int y)
    {
        for (int k = 1; k <= 3; k++)
            if (g.Get(x, y - k).Kind is TileKind.Solid or TileKind.Lava or TileKind.Hazard) return false;
        return true;
    }

    /// <summary>No block other than the target (or one right next to it, where the hook then latches: from a hang on a
    /// bank's face its top is only reached along the face) on the straight line from the player's centre to the tile's
    /// centre.</summary>
    private static bool LineClear(ITileGrid g, float cx, float cy, int tx, int ty)
    {
        float ex = tx + 0.5f, ey = ty + 0.5f;
        float len = MathF.Sqrt((ex - cx) * (ex - cx) + (ey - cy) * (ey - cy));
        int n = Math.Max(1, (int)(len * 3));
        for (int i = 1; i < n; i++)
        {
            float f = i / (float)n;
            int x = (int)MathF.Floor(cx + (ex - cx) * f), y = (int)MathF.Floor(cy + (ey - cy) * f);
            if (x == tx && y == ty) return true;
            // A block right next to the target, or on the face below it (the same bank or bridge), is where the hook
            // latches: as good (the climb from there clears the top).
            if (g.Get(x, y).Kind == TileKind.Solid) return Math.Abs(x - tx) <= 1 && y >= ty - 1 && y - ty <= FaceRows;
        }
        return true;
    }

    /// <summary>Which way the bridge is open next to the target (the end's open side, else the player's side).</summary>
    private static int OpenSide(ITileGrid g, TilePoint t, float cx)
    {
        bool left = g.Get(t.X - 1, t.Y).Kind is not (TileKind.Solid or TileKind.Platform);
        bool right = g.Get(t.X + 1, t.Y).Kind is not (TileKind.Solid or TileKind.Platform);
        if (left && !right) return -1;
        if (right && !left) return 1;
        return cx < t.X + 0.5f ? -1 : 1;
    }

    private static bool SolidUnder(ITileGrid g, int feetX, int row) =>
        g.Get(feetX, row).Kind is TileKind.Solid or TileKind.Platform || g.Get(feetX + 1, row).Kind is TileKind.Solid or TileKind.Platform;
}
