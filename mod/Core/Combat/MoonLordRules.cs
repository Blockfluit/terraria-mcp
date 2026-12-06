namespace LlmPlayer.Core.Combat;

/// <summary>Moon Lord's pieces (NPC types 396-401).</summary>
public enum MoonLordPart { Head, Hand, Core, TrueEye, Leech }

/// <summary>
/// Moon Lord (Classic, 1.4.4; wiki + engine, docs/bosses/moon-lord.md): the core (398) is the boss; the head (396,
/// 45000) and two hands (397, 25000 each) can be hurt only while their eye is open; the core (50000) only once all
/// three eyes are down. A dead eye flies on as a True Eye of Cthulhu (400, can't be hurt).
/// </summary>
public static class MoonLordRules
{
    public const int Head = 396, Hand = 397, Core = 398, TrueEye = 400, Leech = 401;

    public static MoonLordPart? PartOf(int type) => type switch
    {
        Head => MoonLordPart.Head,
        Hand => MoonLordPart.Hand,
        Core => MoonLordPart.Core,
        TrueEye => MoonLordPart.TrueEye,
        Leech => MoonLordPart.Leech,
        _ => null,
    };

    public static bool IsCore(int type) => type == Core;

    /// <summary>A head or hand whose eye was killed stays active at full life with ai[0] = -2 (engine-measured), so
    /// progress must not count it as an eye left.</summary>
    public static bool IsDeadEye(float ai0) => ai0 == -2f;

    /// <summary>A piece other than the core (an attack on it means the whole Moon Lord).</summary>
    public static bool IsPiece(int type) => type is Head or Hand or TrueEye;

    /// <param name="Attackable">Can be hurt now: an eye while it is open, the core once the eyes are down.</param>
    public readonly record struct Part(int Id, MoonLordPart Kind, bool Attackable, bool Visible, bool LineOfSight, int Life, float Dist);

    /// <summary>The piece to shoot now, or null: the head's eye while it is open (it fires the Phantasmal Deathray:
    /// the wiki's first target), else the nearest open hand eye, else the core once it can be hurt. With
    /// <paramref name="handsFirst"/> (target_part hands_first) the hands come before the head.</summary>
    public static int? Pick(IEnumerable<Part> parts, bool handsFirst)
    {
        var ok = parts.Where(p => p.Attackable && p.Visible && p.LineOfSight && p.Life > 0).ToList();
        var order = handsFirst
            ? new[] { MoonLordPart.Hand, MoonLordPart.Head, MoonLordPart.Core }
            : new[] { MoonLordPart.Head, MoonLordPart.Hand, MoonLordPart.Core };
        foreach (var kind in order)
        {
            var best = ok.Where(p => p.Kind == kind).OrderBy(p => p.Life).ThenBy(p => p.Dist).FirstOrDefault();
            if (best.Life > 0) return best.Id;
        }
        return null;
    }

    /// <summary>"head eye 80%, hands 2 left, core shut" etc., for progress.</summary>
    public static string Phase(int headLife, int headMax, bool headAlive, int hands, int handLifeSum, bool coreOpen, int trueEyes)
    {
        var bits = new List<string>();
        bits.Add(headAlive && headMax > 0 ? $"head eye {100 * headLife / headMax}%" : "head eye down");
        bits.Add(hands > 0 ? $"{hands} hand eye{(hands == 1 ? "" : "s")} left ({handLifeSum} life)" : "hands down");
        bits.Add(coreOpen ? "CORE OPEN" : "core shut (kill the eyes)");
        if (trueEyes > 0) bits.Add($"{trueEyes} True Eye{(trueEyes == 1 ? "" : "s")} (can't be hurt)");
        return ", " + string.Join(", ", bits);
    }
}

/// <summary>
/// A sweeping laser (Moon Lord's Phantasmal Deathray: a beam from the head's eye, ~3 s, sweeping ~120°), turned into
/// what <see cref="Evasion"/> already dodges: points along the beam near the player, each moving with the beam's sweep
/// (tangential speed ω·r), so the contact forecast sees the beam coming and steps, jumps or flies out of its way.
/// </summary>
public static class BeamThreat
{
    /// <summary>Points this far apart along the beam; only those within <see cref="NearTiles"/> of the player count.</summary>
    public const float StepTiles = 2f, NearTiles = 30f;
    public const int MaxPoints = 6;

    /// <param name="ox">Origin (tiles).</param>
    /// <param name="angle">The beam's direction now (radians, y down).</param>
    /// <param name="angVel">Its sweep (radians/tick, + = clockwise on screen with y down).</param>
    /// <param name="length">Its length (tiles).</param>
    /// <param name="halfWidth">Half its thickness (tiles).</param>
    public static List<EnemyMotion> Virtual(float ox, float oy, float angle, float angVel, float length, float halfWidth,
        float playerCx, float playerCy)
    {
        var pts = new List<(float D, EnemyMotion M)>();
        float cx = MathF.Cos(angle), cy = MathF.Sin(angle);
        for (float r = StepTiles; r <= length; r += StepTiles)
        {
            float x = ox + cx * r, y = oy + cy * r;
            float d = MathF.Sqrt((x - playerCx) * (x - playerCx) + (y - playerCy) * (y - playerCy));
            if (d > NearTiles) continue;
            // d/dt of (cos a, sin a)·r = (-sin a, cos a)·r·ω
            float vx = -cy * r * angVel, vy = cx * r * angVel;
            pts.Add((d, new EnemyMotion(x, y, halfWidth, halfWidth, vx, vy)));
        }
        return pts.OrderBy(p => p.D).Take(MaxPoints).Select(p => p.M).ToList();
    }

    /// <summary>A beam sweeping toward a player below its origin: which way to fly (-1 left, +1 right; always up), 0 =
    /// nothing to escape. The beam starts 60° off the player and sweeps 120°, and the Moon Lord moves with the player, so
    /// a run along the floor stays in the sweep (engine: a full-speed run the way it swept was still hit by every beam,
    /// and so was a climb straight up toward the head). Rising while moving the way it sweeps takes the player's angle
    /// around the head past the sweep's end (beside the head, ~30° off level).</summary>
    public static int EscapeDir(float ox, float oy, float angle, float angVel, float px, float py)
    {
        if (angVel == 0f || py < oy + MinClimbBelowTiles) return 0;
        float gap = MathF.Atan2(py - oy, px - ox) - angle; // the angle still to sweep to reach the player
        while (gap > MathF.PI) gap -= 2f * MathF.PI;
        while (gap < -MathF.PI) gap += 2f * MathF.PI;
        return MathF.Sign(gap) == MathF.Sign(angVel) ? -MathF.Sign(angVel) : 0; // below the origin: -sign(ω) is the sweep's way
    }

    /// <summary>Closer below the source than this (about level with it), the escape is no longer up and sideways.</summary>
    public const float MinClimbBelowTiles = 4f;

    /// <summary>The player's centre is inside the beam now (within its half-width of the segment).</summary>
    public static bool Inside(float ox, float oy, float angle, float length, float halfWidth, float px, float py)
    {
        float cx = MathF.Cos(angle), cy = MathF.Sin(angle);
        float t = Math.Clamp((px - ox) * cx + (py - oy) * cy, 0f, length);
        float qx = ox + cx * t - px, qy = oy + cy * t - py;
        return qx * qx + qy * qy <= halfWidth * halfWidth;
    }
}
