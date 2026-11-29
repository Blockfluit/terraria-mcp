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
/// <item>Climb: jump (vanilla releases the hook) and steer: away from the bridge while the body is under it, then onto
/// the stand above the target; done once standing on ground out of the lava.</item>
/// </list>
/// </summary>
public sealed class GrappleRescue
{
    public const int AttachTicks = 25, RetryTicks = 20, MaxPullTicks = 120, MaxClimbTicks = 90;
    public const float PulledTiles = 2.5f;

    public enum Phase { Idle, Firing, Pulled, Climbing }

    public Phase State { get; private set; } = Phase.Idle;
    public TilePoint? Target { get; private set; }
    public int Fired { get; private set; }
    private int _ticks, _retry;
    private int _away;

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
    public Step Tick(ITileGrid g, float cx, float cy, int feetX, int feetY, bool onGround, bool inLava, bool attached, bool need, float reach)
    {
        if (_retry > 0) _retry--;
        switch (State)
        {
            case Phase.Idle:
                if (!need || _retry > 0) return default;
                if (ChooseTarget(g, cx, cy, reach) is not { } aim)
                {
                    _retry = RetryTicks;
                    return default;
                }
                Target = aim;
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
                if (!attached && _ticks > 2 && !close)
                {
                    // Let go or broke off far from it: start over.
                    Reset();
                    return default;
                }
                if (close || _ticks > MaxPullTicks)
                {
                    State = Phase.Climbing;
                    _ticks = 0;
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
                // Under the bridge (body columns over solid row tiles, feet below the row): steer out past the end first.
                bool under = feetY >= t.Y && SolidUnder(g, feetX, t.Y);
                int dir = under ? _away : Math.Sign(t.X + 0.5f - cx);
                bool jump = _ticks < 20; // hold for the full jump height
                return new Step(true, false, null, jump, dir);
            }
        }
        return default;
    }

    public void Reset()
    {
        State = Phase.Idle;
        Target = null;
        _ticks = 0;
    }

    /// <summary>The tile to hook: solid, open on top (3 rows of air above: something to stand on), within
    /// <paramref name="reach"/> (centre to centre) and with a clear line to it; an end tile facing the player first.</summary>
    public static TilePoint? ChooseTarget(ITileGrid g, float cx, float cy, float reach)
    {
        TilePoint? best = null;
        float bestScore = float.MaxValue;
        int r = (int)MathF.Ceiling(reach);
        int x0 = (int)MathF.Floor(cx), y0 = (int)MathF.Floor(cy);
        for (int y = y0 - r; y <= y0 + r; y++)
            for (int x = x0 - r; x <= x0 + r; x++)
            {
                if (g.Get(x, y).Kind != TileKind.Solid) continue;
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy, d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > reach) continue;
                if (!OpenAbove(g, x, y)) continue;
                if (!LineClear(g, cx, cy, x, y)) continue;
                int side = Math.Sign(cx - (x + 0.5f));
                bool end = side != 0 && g.Get(x + side, y).Kind is not (TileKind.Solid or TileKind.Platform);
                float score = d + (end ? 0f : 6f);
                if (score < bestScore) { bestScore = score; best = new TilePoint(x, y); }
            }
        return best;
    }

    private static bool OpenAbove(ITileGrid g, int x, int y)
    {
        for (int k = 1; k <= 3; k++)
            if (g.Get(x, y - k).Kind is TileKind.Solid or TileKind.Lava or TileKind.Hazard) return false;
        return true;
    }

    /// <summary>No block other than the target on the straight line from the player's centre to the tile's centre.</summary>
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
            if (g.Get(x, y).Kind == TileKind.Solid) return false;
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
