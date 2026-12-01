using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Combat;

/// <summary>
/// Fighting next to a fatal drop (a chasm rim, a cliff): a hit's knockback throws the player about 4.5 px/tick away
/// from the attacker and 3.5 px/tick up (vanilla <c>Player.Hurt</c>), which with no keys pressed carries it ~4 tiles
/// sideways before it comes down again: over the edge of a chasm, a fall to death. Seen in instance 0 and in engine
/// scenario 30-chasm-dark-eaters (Eaters of Souls at a corruption chasm). Three answers, all with the player's own
/// controls and what it can see (fair vision; unknown tiles count as air, like a dark chasm):
/// <list type="number">
/// <item><see cref="EdgeDistance"/>: how many tiles of floor lie between the body and the nearest fatal drop on a side.
/// Auto-defend never steps or dodges toward a side closer than <see cref="SafeTiles"/>
/// (<see cref="DodgeAllowed"/>).</item>
/// <item><see cref="BackOffDir"/>: with hostiles about, walk away from a rim closer than <see cref="SafeTiles"/>
/// (toward the side with more floor) before fighting, so the knockback from any side lands on floor.</item>
/// <item><see cref="Recover"/>: in the air after a hit, steer against the knockback when the trajectory would end in a
/// fatal fall (air control: pressing against the motion brakes 0.28 px/tick², which halves the knockback's carry).</item>
/// </list>
/// </summary>
public static class RimGuard
{
    /// <summary>Keep at least this many tiles of floor between the body and a fatal drop while hostiles are near: the
    /// unbraked knockback carry (~4 tiles) plus a margin.</summary>
    public const int SafeTiles = 5;

    /// <summary>A dodge runs (and hops) up to ~3 tiles before the hit it may still take: dodging toward an edge needs
    /// this much floor on that side, so it ends at least <see cref="SafeTiles"/> from it.</summary>
    public const int DodgeRoomTiles = SafeTiles + 3;

    /// <summary>How far sideways (tiles) a fatal drop is looked for.</summary>
    public const int ScanTiles = DodgeRoomTiles + 2;

    /// <summary>A hostile this close (tiles) while the player is near a rim makes auto-defend back off first, even when
    /// the weapon can't reach it yet.</summary>
    public const float AlertTiles = 12f;

    /// <summary>A flying hostile (Eater of Souls, Demon Eye) this close keeps the player off the rim too: it can reach the
    /// player mid-jump over the drop, where no steering saves it (seen in 30-chasm-dark-eaters: hit over the chasm).</summary>
    public const float FlyerAlertTiles = 24f;

    /// <summary>Rows of floor rise per column the scan follows (a bump, a slope); higher is a wall that stops knockback.</summary>
    private const int MaxRise = 1;

    /// <summary>Tiles of standable floor between the body standing at <paramref name="stand"/> (feet-left tile; body
    /// stand.X..X+1) and the first fatal drop in <paramref name="dir"/> (+1 right, -1 left): 0 = the body stands on
    /// the rim. <see cref="int.MaxValue"/> when none lies within <paramref name="scan"/> tiles or a wall (two or more
    /// rows above the floor) closes that side first. A drop is fatal when two neighbouring columns (the hitbox is 1.25
    /// tiles wide: a 1-wide hole can't swallow it) have no floor within <paramref name="safeFall"/> rows below the
    /// floor level the scan has followed; liquid holds a fall.</summary>
    /// <param name="lavaIsEdge">False for a lava-immune player with time left on the buff: a lava pool's rim is no
    /// edge then (the back-off kept pulling an immune miner away from the lake it worked in).</param>
    public static int EdgeDistance(ITileGrid g, TilePoint stand, int dir, int safeFall, int scan = ScanTiles, bool lavaIsEdge = true)
    {
        if (dir == 0) return int.MaxValue;
        int y = stand.Y;
        int first = dir > 0 ? stand.X + 2 : stand.X - 1;
        bool prevFatal = false;
        for (int k = 0; k < scan; k++)
        {
            int x = first + dir * k;
            // Floor rising into the body's height: a bump the knockback rides over, or a wall that stops it.
            int rise = 0;
            while (rise <= MaxRise + 1 && g.Get(x, y - rise).BlocksBody) rise++;
            if (rise > MaxRise) return int.MaxValue;
            y -= rise;
            if (BodyBlocked(g, x, y)) return int.MaxValue;
            bool fatal = !FloorWithin(g, x, y, safeFall, out int drop, lavaHolds: !lavaIsEdge);
            // Lava right at the floor's level (in the floor row or one below) is an edge even one column wide: the
            // hitbox dips into it from a slope's low side or a stumble (seen in play, fixture lava_walk: a walk past a
            // 1-wide lava gap beside a slope touched the lava), and the reflexes must never walk toward it.
            if (lavaIsEdge && fatal && drop <= 1 && g.Get(x, y + 1 + drop).Kind == TileKind.Lava) return k;
            if (fatal && prevFatal) return Math.Max(0, k - 1);
            prevFatal = fatal;
            // Follow the floor down a step or two (a slope), not into a pit.
            if (!fatal && drop <= 2) y += drop;
        }
        return int.MaxValue;
    }

    /// <summary>The nearest fatal drop on either side (tiles of floor, see <see cref="EdgeDistance"/>).</summary>
    public static (int Left, int Right) Edges(ITileGrid g, TilePoint stand, int safeFall, int scan = ScanTiles, bool lavaIsEdge = true) =>
        (EdgeDistance(g, stand, -1, safeFall, scan, lavaIsEdge), EdgeDistance(g, stand, 1, safeFall, scan, lavaIsEdge));

    /// <summary>A dodge in <paramref name="dir"/> leaves room: the edge on that side is at least
    /// <see cref="DodgeRoomTiles"/> away (seen in the engine: three Eaters of Souls from the land side made it hop
    /// toward the chasm, and the next hit threw it in). Standing still is always allowed.</summary>
    public static bool DodgeAllowed(int dir, int edgeLeft, int edgeRight) =>
        dir == 0 || (dir < 0 ? edgeLeft : edgeRight) >= DodgeRoomTiles;

    /// <summary>The player stands closer than <see cref="SafeTiles"/> to a fatal drop.</summary>
    public static bool NearRim(int edgeLeft, int edgeRight) => Math.Min(edgeLeft, edgeRight) < SafeTiles;

    /// <summary>Which way to walk to get <see cref="SafeTiles"/> of floor between the body and every edge: away from
    /// the nearer edge, unless the floor that way ends sooner (a narrow strip: toward the middle). 0 = already safe, or
    /// nowhere better.</summary>
    public static int BackOffDir(int edgeLeft, int edgeRight)
    {
        if (!NearRim(edgeLeft, edgeRight)) return 0;
        if (edgeLeft == edgeRight) return 0;
        int away = edgeLeft < edgeRight ? 1 : -1;
        // Walking one tile changes the two distances by one each: stop at the middle of a strip.
        int near = Math.Min(edgeLeft, edgeRight), far = Math.Max(edgeLeft, edgeRight);
        return far - near >= 2 ? away : 0;
    }

    /// <summary>Horizontal knockback direction of a contact hit from an enemy whose centre is at
    /// <paramref name="enemyCX"/> (vanilla: away from it).</summary>
    public static int KnockbackDir(float playerCX, float enemyCX) => playerCX < enemyCX ? -1 : 1;

    // ---- air recovery ------------------------------------------------------------------------------------------

    /// <summary>How long (ticks) <see cref="Recover"/> follows a trajectory.</summary>
    public const int RecoverHorizon = 90;

    /// <summary>
    /// In the air: would holding left / nothing / right for the rest of the flight end in a fatal fall? Returns the
    /// direction to hold, or null when no choice ends in a fatal fall (nothing to correct) or every one does and none
    /// is better. A fall counts from <paramref name="fallStartRow"/> (vanilla's <c>fallStart</c>, the highest feet row
    /// of this flight) and is fatal when it lands more than <paramref name="safeFall"/> rows lower or not within the
    /// horizon. Among the safe choices, the one that lands farthest from a fatal edge wins (then the one that moves
    /// least), so a knockback toward a chasm is braked rather than ridden out.
    /// <paramref name="keepOffRim"/> (after a hit): also steer when holding nothing would land alive but closer than
    /// <see cref="SafeTiles"/> to a fatal edge and another choice lands farther from it. Seen in engine bench
    /// 99-rim-edge-attackers-bench: the first hit, taken 5 tiles from a cliff, was ridden out (no fatal fall in sight) and
    /// landed on the rim; the next one threw the player over. Braked, a knockback carries a little over 2 tiles.
    /// </summary>
    public static int? Recover(ITileGrid g, in PlayerKinematics me, PlayerPhysics phys, int safeFall, float fallStartRow,
        bool keepOffRim = false)
    {
        if (me.OnGround) return null;
        int? best = null;
        int bestEdge = -1, idleEdge = int.MaxValue;
        float bestMove = float.MaxValue;
        bool anyFatal = false;
        foreach (int dir in new[] { 0, -1, 1 })
        {
            var land = Fly(g, me, phys, dir, safeFall, fallStartRow);
            if (land == null)
            {
                anyFatal = true;
                continue;
            }
            var (stand, moved) = land.Value;
            var (l, r) = Edges(g, stand, safeFall, SafeTiles);
            int edge = Math.Min(l, r);
            if (dir == 0) idleEdge = edge;
            if (edge > bestEdge || (edge == bestEdge && moved < bestMove))
            {
                best = dir;
                bestEdge = edge;
                bestMove = moved;
            }
        }
        if (anyFatal) return best;
        return keepOffRim && idleEdge < SafeTiles && bestEdge > idleEdge ? best : null;
    }

    /// <summary>The feet row a fall started from, as <see cref="Fly"/>'s <c>fallStartRow</c> wants it, from vanilla's
    /// <c>Player.fallStart</c> (the hitbox top's tile row then): the 3-row body's feet are 2 rows lower. It was read as
    /// fallStart + 42/16 - 1 (0.375 rows short), which made a planned fall of exactly the safe distance (the planners'
    /// longest, taken in every shaft) count as fatal: the fall rescues hooked out of falls the walk took on purpose.</summary>
    public static float FeetRowOfFallStart(int fallStart, float heightPx = PlayerPhysics.HitboxHeightPx) =>
        fallStart + MathF.Ceiling(heightPx / PlayerPhysics.TilePx) - 1f;

    /// <summary>The fall under way ends fatally whatever the steering (no landing within the safe fall holding left,
    /// right or nothing): the fall rescues' trigger.</summary>
    public static bool FatalWhateverSteering(ITileGrid g, in PlayerKinematics me, PlayerPhysics phys, int safeFall, float fallStartRow) =>
        Fly(g, me, phys, 0, safeFall, fallStartRow) == null && Fly(g, me, phys, -1, safeFall, fallStartRow) == null
        && Fly(g, me, phys, 1, safeFall, fallStartRow) == null;

    /// <summary>Follow the hitbox through the air holding <paramref name="dir"/>: where it lands (the feet-left tile
    /// of the 2-wide body over the landing spot, and how far it moved sideways in tiles), or null for a fatal fall.</summary>
    public static (TilePoint Stand, float Moved)? Fly(ITileGrid g, in PlayerKinematics me, PlayerPhysics phys, int dir,
        int safeFall, float fallStartRow)
    {
        const float W = PlayerPhysics.HitboxWidth;
        float accel = phys.RunAcceleration / 16f, max = phys.MaxRunSpeed / 16f, slow = phys.RunSlowdown / 16f;
        float grav = phys.Gravity / 16f, maxFall = phys.MaxFallSpeed / 16f;
        float x = me.X, bottom = me.Y + 1f, vx = me.VelX, vy = me.VelY;
        float x0 = x;
        float limit = fallStartRow + 1f + safeFall;
        for (int t = 0; t < RecoverHorizon; t++)
        {
            vx = ContactPredictor.Run(vx, dir, false, accel, max, slow);
            vy = Math.Min(vy + grav, maxFall);
            float nx = x + vx;
            if (HitsWall(g, nx, bottom)) vx = 0f;
            else x = nx;
            float nb = bottom + vy;
            if (vy > 0f)
            {
                // Crossing a row boundary onto a floor tile under the hitbox.
                for (int row = (int)MathF.Floor(bottom + 0.001f); row <= (int)MathF.Floor(nb); row++)
                {
                    if (row < bottom - 0.001f) continue;
                    if (FloorUnder(g, x, W, row, out bool liquid))
                    {
                        if (!liquid && row > limit) return null;
                        int fx = (int)MathF.Floor(x + W / 2f - 1f + 0.5f);
                        return (new TilePoint(fx, row - 1), MathF.Abs(x - x0));
                    }
                }
            }
            bottom = nb;
            // Past the safe distance only water / honey can still catch the fall (any depth cancels fall damage): fly on
            // while a liquid lies below in the body's columns before any floor. (It returned null here: a planned drop
            // into a pool deeper than a safe fall read as fatal and the fall rescues hooked out of it.)
            if (bottom > limit + 1f && !LiquidBelow(g, x, W, (int)MathF.Floor(bottom), RecoverHorizon)) return null;
        }
        return null;
    }

    /// <summary>Water / honey in a column under the hitbox from <paramref name="row"/> down (within
    /// <paramref name="rows"/>), before any floor.</summary>
    private static bool LiquidBelow(ITileGrid g, float x, float w, int row, int rows)
    {
        int c0 = (int)MathF.Floor(x), c1 = (int)MathF.Floor(x + w - 0.001f);
        for (int c = c0; c <= c1; c++)
            for (int r = row; r < row + rows; r++)
            {
                var k = g.Get(c, r).Kind;
                if (k is TileKind.Water or TileKind.Honey) return true;
                if (k is TileKind.Solid or TileKind.Platform or TileKind.Lava or TileKind.Unknown) break;
            }
        return false;
    }

    private static bool FloorUnder(ITileGrid g, float x, float w, int row, out bool liquid)
    {
        liquid = false;
        int c0 = (int)MathF.Floor(x), c1 = (int)MathF.Floor(x + w - 0.001f);
        for (int c = c0; c <= c1; c++)
        {
            var k = g.Get(c, row).Kind;
            if (k is TileKind.Solid or TileKind.Platform) return true;
            if (k is TileKind.Water or TileKind.Honey) { liquid = true; return true; }
        }
        return false;
    }

    private static bool HitsWall(ITileGrid g, float x, float bottom)
    {
        const float W = PlayerPhysics.HitboxWidth, H = PlayerPhysics.HitboxHeightPx / 16f;
        int c0 = (int)MathF.Floor(x), c1 = (int)MathF.Floor(x + W - 0.001f);
        int r0 = (int)MathF.Floor(bottom - H + 0.001f), r1 = (int)MathF.Floor(bottom - 0.001f);
        for (int c = c0; c <= c1; c++)
            for (int r = r0; r <= r1; r++)
                if (g.Get(c, r).BlocksBody) return true;
        return false;
    }

    private static bool BodyBlocked(ITileGrid g, int x, int y)
    {
        for (int r = y - 2; r <= y; r++)
            if (g.Get(x, r).BlocksBody) return true;
        return false;
    }

    /// <summary>Column <paramref name="x"/> has floor (standable or liquid) within <paramref name="safeFall"/> + 1 rows
    /// below feet row <paramref name="y"/>; <paramref name="drop"/> = rows fallen before it (0 = floor right under).</summary>
    private static bool FloorWithin(ITileGrid g, int x, int y, int safeFall, out int drop, bool lavaHolds = false)
    {
        for (drop = 0; drop <= safeFall; drop++)
        {
            var k = g.Get(x, y + 1 + drop).Kind;
            if (k is TileKind.Solid or TileKind.Platform or TileKind.Water or TileKind.Honey) return true;
            if (k == TileKind.Lava && lavaHolds) return true; // lava-immune: a liquid like the others
            if (k is TileKind.Lava or TileKind.Hazard) return false;
        }
        return false;
    }
}
