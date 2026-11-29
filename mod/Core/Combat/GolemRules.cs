namespace LlmPlayer.Core.Combat;

/// <summary>Golem's separately damageable pieces (NPC types 245-249).</summary>
public enum GolemPart { Body, Head, Fist, FreeHead }

/// <summary>
/// Golem (Classic, 1.4.4; wiki + engine probes in a test altar room, docs/bosses/golem.md):
/// <list type="bullet">
/// <item>Body (245, the boss and its health bar, 15000 life, defense 26, contact 72): can't be hurt
/// (<c>dontTakeDamage</c>) while the head sits on it; it hops around the room.</item>
/// <item>Head (246, 25000 life, defense 20, contact 64): shoots Fireballs (18) and later eye lasers. Killing it frees it:
/// a Free Head (249) flies on, the body can be hurt from then on.</item>
/// <item>Fists (247/248, 10000 each, defense 28, contact 59): punch out at the player on chains.</item>
/// </list>
/// The fight is won when the body dies (the parts go with it). What to shoot: the head while it can be hurt, then the
/// body (target_part hands_first: a fist first, least life first); parts that can't be hurt are only dodged.
/// Golem enrages while the player is not in front of a Lihzahrd Brick Wall (outside the temple, wiki 1.4).
/// </summary>
public static class GolemRules
{
    public const int Body = 245, Head = 246, FistLeft = 247, FistRight = 248, FreeHead = 249;
    /// <summary>WallID.LihzahrdBrickUnsafe: the temple's natural background wall.</summary>
    public const int TempleWall = 87;

    public static GolemPart? PartOf(int type) => type switch
    {
        Body => GolemPart.Body,
        Head => GolemPart.Head,
        FistLeft or FistRight => GolemPart.Fist,
        FreeHead => GolemPart.FreeHead,
        _ => null,
    };

    /// <summary>A piece other than the body (an attack on it means the whole Golem).</summary>
    public static bool IsPiece(int type) => type is Head or FistLeft or FistRight or FreeHead;

    /// <param name="Attackable">Can be hurt now (not dontTakeDamage).</param>
    public readonly record struct Part(int Id, GolemPart Kind, bool Attackable, bool Visible, bool LineOfSight, int Life, float Dist);

    /// <summary>Beyond this the fists aren't worth turning to (they punch from close up).</summary>
    public const float FistTiles = 30f;

    /// <summary>The piece to shoot now, or null (nothing hurtable in sight).</summary>
    /// <param name="fistsFirst">target_part hands_first: a fist in sight first (least life first).</param>
    public static int? Pick(IEnumerable<Part> parts, bool fistsFirst)
    {
        var ok = parts.Where(p => p.Attackable && p.Visible && p.LineOfSight && p.Life > 0).ToList();
        if (fistsFirst)
        {
            var fist = ok.Where(p => p.Kind == GolemPart.Fist && p.Dist <= FistTiles)
                .OrderBy(p => p.Life).ThenBy(p => p.Dist).FirstOrDefault();
            if (fist.Life > 0) return fist.Id;
        }
        foreach (var kind in new[] { GolemPart.Head, GolemPart.Body, GolemPart.FreeHead, GolemPart.Fist })
        {
            var best = ok.Where(p => p.Kind == kind).OrderBy(p => p.Dist).FirstOrDefault();
            if (best.Life > 0) return best.Id;
        }
        return null;
    }

    /// <summary>Golem enrages while the player's centre tile has no Lihzahrd Brick Wall (outside the temple).</summary>
    public static bool Enraged(int wallTypeAtPlayer) => wallTypeAtPlayer != TempleWall;

    public const string EnragedNote =
        ", GOLEM ENRAGED: no Lihzahrd Brick Wall behind you (you are outside the temple): fight in the altar room";

    /// <summary>"head 80%" / "head down, body 60%": where the fight stands, for progress.</summary>
    public static string Phase(int headLife, int headLifeMax, bool headAlive, int bodyLife, int bodyLifeMax) =>
        headAlive && headLifeMax > 0
            ? $"head {100 * headLife / headLifeMax}% (body can't be hurt until the head is down)"
            : $"head down, body {(bodyLifeMax > 0 ? 100 * bodyLife / bodyLifeMax : 0)}%";
}

/// <summary>
/// Summoning Golem: a right-click on the Lihzahrd Altar with a Lihzahrd Power Cell anywhere in the inventory (vanilla's
/// altar branch of the tile interaction: Hardmode, Plantera defeated, no Golem alive; one cell is used up). Golem then
/// appears over the altar (engine: right above it, near the room's ceiling; with the player ~30+ tiles away nothing
/// spawned, so stand by the altar).
/// </summary>
public static class GolemSummon
{
    /// <summary>Why the altar would do nothing now, or null when it summons.</summary>
    public static string? Refusal(bool hardMode, bool plantDefeated, bool golemAlive, int powerCells) =>
        !hardMode ? "the Lihzahrd Altar only works in Hardmode"
        : !plantDefeated ? "the Lihzahrd Altar only works after Plantera is defeated"
        : golemAlive ? "Golem is already alive"
        : powerCells <= 0 ? "no Lihzahrd Power Cell in the inventory (they drop from temple enemies and lie in Lihzahrd Chests)"
        : null;
}
