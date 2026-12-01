using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Combat;

/// <summary>
/// Wall of Flesh movement (Classic, 1.4.4, from the engine): a screen-tall wall that sweeps across the Underworld in one
/// direction at 1.5 px/tick (5.6 tiles/s) at full life, faster as it loses life (wiki: 8 → 9 → 11 → 14 → 17 mph below
/// 75/50/25/10%; 17 mph ≈ 3.3 px/tick is faster than the player's 3 px/tick run). Touching it deals 50 and knocks
/// the player forward; falling behind it (2.5 tiles past it) means The Tongue: pulled into the mouth. The Hungry,
/// tethered to it, reach ~22 tiles ahead of its front edge.
/// <para>So the plan is one-dimensional: keep a gap of <see cref="Gap"/> tiles between the wall's front edge and the
/// player's centre (plus <see cref="LeadTicks"/> of its travel), running away (in the wall's direction of travel) when
/// the gap shrinks below it and standing still to shoot (standing shots land better) once it is <see cref="Band"/>
/// tiles wider again; once the wall is as fast as the player, running all the time. Never toward the wall.
/// When the arena (the bridge) ends ahead, there is nowhere left: <see cref="Cornered"/>.</para>
/// </summary>
public sealed class WallRunner
{
    /// <summary>Default gap (tiles) from the wall's front edge to the player's centre: beyond the attached Hungry's reach (~24 tiles in the engine) with room for its lasers' warning; the wall stays on screen (beyond ~60 tiles it doesn't).</summary>
    public const float DefaultGap = 44f;

    /// <summary>Hysteresis: once running, run until the gap is this much wider than <see cref="Gap"/>.</summary>
    public const float Band = 8f;

    /// <summary>The wall's travel speed (tiles/tick) below which its direction comes from where it is, not its motion.</summary>
    public const float MinSpeed = 0.01f;

    /// <summary>The gap also covers this many ticks of the wall's travel: a faster wall (lower life) is run from
    /// earlier, since the player needs ~40 ticks to reach full speed.</summary>
    public const float LeadTicks = 60f;

    /// <summary>The player's top run speed without accessories (tiles/tick, 3 px/tick): a wall at least this fast
    /// (below 10% life, 17 mph) gains on the player anyway, so it runs all the time. With run boots (Hermes Boots:
    /// 6 px/tick) the caller passes the real top speed: such a player still outruns the wall at 17 mph and must keep
    /// stopping to shoot (seen in the engine with the real kit: below 10% it ran the whole bridge, 350 tiles ahead and
    /// out of sight, never shooting, and died at the bridge's end).</summary>
    public const float PlayerRunSpeed = 3f / 16f;

    private bool _running;
    private int _dir;

    public WallRunner(float gap = DefaultGap) => Gap = gap;

    public float Gap { get; set; }

    /// <summary>The wall's direction of travel (-1/+1), once known.</summary>
    public int Dir => _dir;

    public bool Running => _running;

    public void Reset()
    {
        _running = false;
        _dir = 0;
    }

    /// <summary>Which way the wall travels: its velocity, else toward the player (it always comes at the player). Once
    /// known it is kept: the wall never turns around.</summary>
    public int Direction(in EnemyMotion wall, float playerCx)
    {
        if (_dir == 0)
        {
            if (MathF.Abs(wall.VX) >= MinSpeed) _dir = Math.Sign(wall.VX);
            else if (playerCx != wall.CX) _dir = Math.Sign(playerCx - wall.CX);
        }
        return _dir;
    }

    /// <summary>Gap (tiles) from the wall's front edge to the player's centre, along its direction of travel; negative
    /// = the player is behind its front edge (touching it, or about to be tongued).</summary>
    public static float GapOf(in EnemyMotion wall, int dir, float playerCx) =>
        dir == 0 ? MathF.Abs(playerCx - wall.CX) - wall.HalfW : (playerCx - (wall.CX + dir * wall.HalfW)) * dir;

    /// <summary>
    /// The direction to move this tick: <see cref="Dir"/> (away from the wall) while the gap is below
    /// <see cref="Gap"/> (and until it is <see cref="Band"/> wider), else 0 (stand and shoot). 0 too when the step away
    /// isn't allowed (<paramref name="canAway"/>: the end of the bridge or an unsafe step).
    /// </summary>
    /// <param name="keepMoving">kite: instead of standing while the gap is wide, walk back toward the wall until the gap
    /// is down to the start gap again, so the player is never a standing target (eye lasers fly at where the player
    /// is when they are fired).</param>
    /// <param name="canToward">A step toward the wall is allowed (kite only).</param>
    /// <param name="playerSpeed">The player's top ground speed (tiles/tick, run boots included).</param>
    /// <param name="sight">How far behind the player (tiles from its centre, toward the wall) the screen reaches: the
    /// gap at which the wall leaves fair vision. Null = no limit. The run then keeps the wall in sight
    /// (<see cref="StartGapIn"/>): never runs it off the screen, and stops running before the stop would carry it off.</param>
    /// <param name="playerVx">The player's horizontal speed (tiles/tick), for the stopping distance.</param>
    /// <param name="seen">The wall is in sight now. Out of sight (only its last sighting carried along is known) the
    /// player waits for it to come back into view instead of running on (seen in instance 0: the run kept the wall
    /// 50-70 tiles behind, out of sight, for 80 s without a shot), unless the carried sighting is nearer than
    /// <see cref="MinGap"/>.</param>
    public int Plan(in EnemyMotion wall, float playerCx, bool canAway, bool keepMoving = false, bool canToward = true,
        float playerSpeed = PlayerRunSpeed, float? sight = null, float playerVx = 0f, bool seen = true)
    {
        int dir = Direction(wall, playerCx);
        if (dir == 0) return 0;
        float gap = GapOf(wall, dir, playerCx), speed = MathF.Abs(wall.VX);
        float start = StartGapIn(speed, sight), band = BandIn(speed, sight);
        if (!seen && gap > MinGap) _running = false;
        else if (gap < start || speed >= MathF.Max(playerSpeed, PlayerRunSpeed) * 0.95f) _running = true;
        else if (gap >= start + band) _running = false;
        // Keep it on screen: stop while the slide to a stop still ends inside the view.
        if (_running && seen && sight is { } s && gap >= start && gap + StopTiles(playerVx * dir) >= s - SightMargin) _running = false;
        if (_running) return canAway ? dir : 0;
        return keepMoving && canToward && gap > start + 1f ? -dir : 0;
    }

    /// <summary>The gap below which it starts running: <see cref="Gap"/> plus <see cref="LeadTicks"/> of the wall's travel.</summary>
    public float StartGap(float wallSpeed) => Gap + MathF.Abs(wallSpeed) * LeadTicks;

    /// <summary>Closest the wall may come before a run starts whatever else (tiles): the attached Hungry's reach.</summary>
    public const float MinGap = 16f;

    /// <summary>Tiles kept between the farthest gap and the edge of the view.</summary>
    public const float SightMargin = 2f;

    /// <summary>The band when the view limits the gap: smaller, so the run stops while the wall is still on screen.</summary>
    public const float SightBand = 4f;

    /// <summary>The start gap within a view of <paramref name="sight"/> tiles: <see cref="StartGap"/>, lowered so the
    /// farthest point of the run (start + band + the slide to a stop) stays <see cref="SightMargin"/> inside the
    /// view; never below <see cref="MinGap"/>.</summary>
    public float StartGapIn(float wallSpeed, float? sight)
    {
        float start = StartGap(wallSpeed);
        if (sight is not { } s) return start;
        float cap = s - SightMargin - SightBand - StopTiles(TopSpeedGuess);
        return MathF.Max(MinGap, MathF.Min(start, cap));
    }

    private float BandIn(float wallSpeed, float? sight) =>
        sight is { } s && StartGap(wallSpeed) + Band > s - SightMargin ? SightBand : Band;

    /// <summary>Ground deceleration with no key held (0.2 px/tick²... vanilla runSlowdown), tiles/tick².</summary>
    public const float Slowdown = 0.2f / 16f;

    /// <summary>A typical running speed for the cap (Hermes Boots ~6 px/tick ramp; the run rarely reaches it).</summary>
    private const float TopSpeedGuess = 3f / 16f;

    /// <summary>Tiles slid before standing when the keys are let go at <paramref name="vAway"/> (tiles/tick, away from the wall).</summary>
    public static float StopTiles(float vAway) => vAway <= 0f ? 0f : vAway * vAway / (2f * Slowdown);

    /// <summary>Cornered: the arena ends less than <paramref name="needTiles"/> ahead of the player (in the wall's
    /// direction) while the wall is within <see cref="Gap"/> + <see cref="Band"/>.</summary>
    public bool Cornered(ArenaBounds? arena, in EnemyMotion wall, float playerCx, float needTiles = 6f)
    {
        if (arena is not { } a || _dir == 0) return false;
        float ahead = _dir > 0 ? a.X2 + 1f - playerCx : playerCx - a.X1;
        return ahead < needTiles && GapOf(wall, _dir, playerCx) < Gap + Band;
    }

    /// <summary>Tiles of arena left ahead of the player in the wall's direction of travel (null without an arena or
    /// before the direction is known).</summary>
    public float? RoomAhead(ArenaBounds? arena, float playerCx)
    {
        if (arena is not { } a || _dir == 0) return null;
        return _dir > 0 ? a.X2 + 1f - playerCx : playerCx - a.X1;
    }
}

/// <summary>
/// Which part of the Wall of Flesh to shoot: its two eyes (defense 0) and its mouth (defense 12) share one life pool,
/// so a visible eye in line of sight comes first (the nearer one), then the mouth.
/// </summary>
public static class WallTarget
{
    public readonly record struct Part(int Id, int Defense, float Dist, bool Visible, bool LineOfSight);

    public static int? Pick(IEnumerable<Part> parts)
    {
        Part? best = null;
        foreach (var p in parts)
        {
            if (!p.Visible || !p.LineOfSight) continue;
            if (best is not { } b || p.Defense < b.Defense || (p.Defense == b.Defense && p.Dist < b.Dist)) best = p;
        }
        return best?.Id;
    }
}

/// <summary>
/// A Voodoo Demon carries the Guide Voodoo Doll (100% drop). Killed over lava, the doll falls in and summons the Wall
/// of Flesh at once (while the Guide lives): without a bridge that is a lost fight. So attack and auto-defend hold
/// fire on a Voodoo Demon while the first thing below it is lava (as far as the player can see), unless the fight is
/// wanted. Unknown tiles below count as "maybe lava" only when the scan finds nothing within <see cref="Depth"/>.
/// </summary>
public static class VoodooGuard
{
    public const int Depth = 80;

    /// <summary>Columns either side of the demon's centre that count too: the doll pops out with some sideways speed,
    /// and arrows already in flight land a moment after the demon moved on. Seen in the engine: scenario
    /// 63-voodoo-demon-island-defend (an ash island 13 wide in a lava lake: with the centre column alone auto-defend
    /// summoned the Wall of Flesh in 2 of 3 runs), and the end-to-end benchmark 46 (a Voodoo Demon shot near the
    /// hellbridge's start: the wall came out of the lava mid-build). 4 covers both.</summary>
    public const int Drift = 4;

    /// <summary>Is the first non-air tile under (x±<paramref name="drift"/>, y..y+depth) lava (or nothing known at all)
    /// in any of those columns?</summary>
    public static bool LavaBelow(ITileGrid g, int x, int y, int depth = Depth, int drift = Drift)
    {
        for (int c = x - drift; c <= x + drift; c++)
            if (ColumnLava(g, c, y, depth)) return true;
        return false;
    }

    private static bool ColumnLava(ITileGrid g, int x, int y, int depth)
    {
        for (int yy = y; yy <= y + depth; yy++)
        {
            var k = g.Get(x, yy).Kind;
            if (k == TileKind.Air) continue;
            return k is TileKind.Lava or TileKind.Unknown;
        }
        return true;
    }

    /// <summary>Hold fire at this target? Only a Voodoo Demon over (or near) lava while the Guide lives.</summary>
    public static bool HoldFire(bool voodooDemon, bool guideAlive, bool lavaBelow) => voodooDemon && guideAlive && lavaBelow;
}
