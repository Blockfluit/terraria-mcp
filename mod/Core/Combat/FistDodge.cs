using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Combat;

/// <summary>
/// Golem's fists (decompiled <c>AI_047_GolemFist</c>): a fist winds up beside the body for 30 ticks, then punches in a
/// straight line at the player's centre as it was at launch (12-20 px/tick, through blocks). Engine (real kit, row 28):
/// ~15 punches a fight landed and almost all of them on a player standing nearly still on the row (≤2 px/tick), never
/// while it ran. So while a fist winds up the player keeps running (the punch then aims at a spot it has left), and
/// against a punch on its way it picks the horizontal direction whose path the fist misses (no turning back into it).
/// Fists are passed as <see cref="EnemyMotion"/>: one at rest is winding up, a moving one is punching or flying home
/// (the way home crosses the row again: a third of the hits once the punches missed).
/// </summary>
public static class FistDodge
{
    /// <summary>A fist slower than this (tiles/tick) is winding up; faster, punching.</summary>
    public const float WindupMaxSpeed = 0.1f;
    /// <summary>A fist flying home faster than this (px/tick) is still a threat (it goes home at 14-32 px/tick; one
    /// riding along beside the body moves at the body's speed, a few px/tick).</summary>
    public const float HomeFlightPx = 8f;
    /// <summary>How far ahead a punch is followed (ticks) and the clearance kept around the fist (tiles).</summary>
    public const int HorizonTicks = 60;
    public const float MarginTiles = 0.5f;
    /// <summary>The run the forecast assumes (vanilla walk without boots, px/tick and px/tick²: conservative).</summary>
    public const float RunPx = 3f, AccelPx = 0.08f, BrakePx = 0.2f;

    private const float PlayerHalfW = PlayerPhysics.HitboxWidth / 2f, PlayerHalfH = PlayerPhysics.HitboxHeightPx / 32f;

    /// <summary>While it must keep moving the player sweeps back and forth over the body out to <see cref="BandShare"/> x
    /// keep_distance either side (tiles, its centre to the body's; 28: 12.6 tiles, about the 25-tile fire range from a
    /// row 28 up; running to the arena's end halved the damage dealt). Each turn is slow (Hermes Boots accelerate past
    /// 3 px/tick only slowly): a band 9 tiles wide on one side turned every ~50 ticks and the Eye Beams hit in the turns.</summary>
    public const float BandShare = 0.45f;

    /// <summary>The direction to run (-1 / 0 / 1), or null when no fist threatens (the plan stands).</summary>
    /// <param name="plan">What the strategy would do.</param>
    /// <param name="bodyCX">The body's centre (tiles): the shuttle band's middle; null = keep the way it runs.</param>
    /// <param name="keepTiles">attack's keep_distance: sets the band (<see cref="BandShare"/>).</param>
    /// <param name="keepMoving">Something can fire straight at the player any moment (Golem's head: Eye Beams cross
    /// 8-25 tiles in 6-18 ticks, too fast to start running from a standstill): never stand, shuttle in the band.</param>
    public static int? Plan(in PlayerKinematics me, IReadOnlyList<EnemyMotion>? fists, int plan, bool canLeft, bool canRight,
        float? bodyCX = null, float keepTiles = Strategies.DefaultKeepTiles, bool keepMoving = false)
    {
        fists ??= Array.Empty<EnemyMotion>();
        if (fists.Count == 0 && !keepMoving) return null;
        bool windup = false, punch = false;
        foreach (var f in fists)
            if (MathF.Abs(f.VX) + MathF.Abs(f.VY) < WindupMaxSpeed) windup = true;
            else punch = true;

        int moving = MathF.Abs(me.VelX) > 0.05f ? Math.Sign(me.VelX) : 0;
        int pref = moving;
        if (bodyCX is { } bx)
        {
            float off = me.X + PlayerPhysics.HitboxWidth / 2f - bx, a = MathF.Abs(off);
            int side = off == 0f ? (moving != 0 ? moving : 1) : Math.Sign(off);
            pref = a > keepTiles * BandShare || moving == 0 ? -side : moving;
        }
        // A wind-up aims at a player that stands still: run (the band's way first). Only shots and punches on their way:
        // the plan if their paths miss it, else the band's way, the other way, standing.
        var order = new List<int>();
        bool run = windup || keepMoving;
        foreach (int d in run ? new[] { pref, -pref, 1, -1 } : new[] { plan, pref, -pref, 1, -1, 0 })
            if (!order.Contains(d) && (run ? d != 0 : true) && (d == 0 || (d < 0 ? canLeft : canRight))) order.Add(d);
        if (order.Count == 0) return 0;

        int best = order[0];
        float bestGap = float.NegativeInfinity;
        foreach (int d in order)
        {
            float gap = Math.Min(punch ? MinGap(me, fists, d) : float.PositiveInfinity, windup ? WindupGap(me, fists, d) : float.PositiveInfinity);
            if (gap >= MarginTiles) return d;
            if (gap > bestGap) (best, bestGap) = (d, gap);
        }
        return best;
    }

    /// <summary>A fist (not a small shot: at least <see cref="FistMinHalfW"/> tiles half-wide) that punched up past the
    /// player's height steeply: the column (tiles) where it crossed that height. It stops at the ceiling or ~44 tiles out
    /// and flies home along nearly the same line (engine: half the fist hits were on the way back), so that column stays
    /// dangerous; null for anything else.</summary>
    public static float? PassedUp(in EnemyMotion f, float pcy) =>
        f.HalfW >= FistMinHalfW && f.VY < 0f && f.CY < pcy && MathF.Abs(f.VY) > MathF.Abs(f.VX)
            ? f.CX + f.VX * (pcy - f.CY) / f.VY : null;

    public const float FistMinHalfW = 1f;

    /// <summary>The punch speed a wind-up is assumed to launch at (px/tick: 12 at full life, up to 20).</summary>
    public const float PunchPx = 14f;
    /// <summary>The wind-up's length (ticks): its launch may come at any tick within it.</summary>
    public const int WindupTicks = 30;

    /// <summary>Against fists winding up: the punch launches within <see cref="WindupTicks"/> at where the player's
    /// centre is then and crosses its height ~distance / <see cref="PunchPx"/> later. The smallest clearance (tiles,
    /// sideways across the punch line, hitbox edge to edge) over every launch tick for the player running
    /// <paramref name="dir"/>: turning round mid-wind-up brings it back to where it was aimed at.</summary>
    public static float WindupGap(in PlayerKinematics me, IReadOnlyList<EnemyMotion> fists, int dir)
    {
        float pcx = me.X + PlayerPhysics.HitboxWidth / 2f, pcy = me.Y + 1f - PlayerPhysics.HitboxHeightPx / 32f;
        var xs = Run(me, dir, WindupTicks + HorizonTicks);
        float min = float.PositiveInfinity;
        foreach (var f in fists)
        {
            if (MathF.Abs(f.VX) + MathF.Abs(f.VY) >= WindupMaxSpeed) continue;
            float dx = pcx - f.CX, dy = pcy - f.CY, dist = MathF.Sqrt(dx * dx + dy * dy);
            if (dist < 0.01f) continue;
            int travel = Math.Min(HorizonTicks, (int)(dist * PlayerPhysics.TilePx / PunchPx));
            float across = MathF.Abs(dy) / dist; // a sideways run's share across the punch line
            for (int tau = 0; tau <= WindupTicks; tau++)
                min = Math.Min(min, MathF.Abs(xs[tau + travel] - xs[tau]) * across - f.HalfW - PlayerHalfW);
        }
        return min;
    }

    /// <summary>The player's centre offset (tiles) tick by tick running <paramref name="dir"/> from its velocity now
    /// (index 0 = now).</summary>
    private static float[] Run(in PlayerKinematics me, int dir, int ticks)
    {
        var xs = new float[ticks + 1];
        float vx = me.VelX * PlayerPhysics.TilePx, x = 0f;
        for (int t = 1; t <= ticks; t++)
        {
            float target = dir * Math.Max(RunPx, MathF.Abs(vx) * (Math.Sign(vx) == dir ? 1f : 0f));
            float a = vx != 0f && Math.Sign(vx) != Math.Sign(target) ? BrakePx : AccelPx;
            vx = vx < target ? Math.Min(target, vx + a) : Math.Max(target, vx - a);
            xs[t] = x += vx / PlayerPhysics.TilePx;
        }
        return xs;
    }

    /// <summary>The smallest clearance (tiles, hitbox edge to edge, the larger axis) between the player running
    /// <paramref name="dir"/> and every punching fist over <see cref="HorizonTicks"/>; +∞ when none comes near.</summary>
    public static float MinGap(in PlayerKinematics me, IReadOnlyList<EnemyMotion> fists, int dir)
    {
        float pcx = me.X + PlayerPhysics.HitboxWidth / 2f, pcy = me.Y + 1f - PlayerPhysics.HitboxHeightPx / 32f;
        var xs = Run(me, dir, HorizonTicks);
        float min = float.PositiveInfinity;
        for (int t = 1; t <= HorizonTicks; t++)
        {
            float x = xs[t];
            foreach (var f in fists)
            {
                if (MathF.Abs(f.VX) + MathF.Abs(f.VY) < WindupMaxSpeed) continue;
                if (PassedUp(f, pcy) is { } col)
                {
                    // It comes back down its own line to the body: that column is kept clear.
                    min = Math.Min(min, MathF.Abs(col - (pcx + x)) - f.HalfW - PlayerHalfW);
                    continue;
                }
                float gx = MathF.Abs(f.CX + f.VX * t - (pcx + x)) - f.HalfW - PlayerHalfW;
                float gy = MathF.Abs(f.CY + f.VY * t - pcy) - f.HalfH - PlayerHalfH;
                min = Math.Min(min, Math.Max(gx, gy));
            }
        }
        return min;
    }
}
