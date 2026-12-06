namespace LlmPlayer.Core.Combat;

/// <summary>What a Lunatic Cultist fight NPC is (NPC types 437-440, 454-459, 521-523, 379).</summary>
public enum CultistPart { Boss, Decoy, Dragon, Vision, Light, Devotee, Archer, Tablet }

/// <summary>
/// The Lunatic Cultist (Classic, 1.4.4; wiki + engine probes on a sky floor, docs/bosses/lunatic-cultist.md):
/// <list type="bullet">
/// <item>The ritual: after Skeletron and Golem a Mysterious Tablet (437, can't be hurt) with Lunatic Devotees (438, 400
/// life, harmless) and Cultist Archers (379, arrows) stands at the Dungeon entrance; when every devotee is dead the
/// Cultist (439, 32000 life, defense 42 / 27 below half) rises from the tablet, can't be hurt for the animation, then
/// teleports above the player between attacks (fireballs, Ice Mist, Lightning Orb; Ancient Light below half).</item>
/// <item>Its own ritual: it vanishes and two or more Ancient Cultists (decoys, 440) circle a rune with the real one. A hit
/// on a decoy kills it and finishes the ritual (a Phantasm Dragon 454-459, or an Ancient Vision 521 if a dragon is
/// alive); a hit on the real one breaks it (Classic: every decoy goes). The real one looks different (pointed eyes, a
/// line on the hood, no light) and its hover shows its true life; decoys show 10000/10000.</item>
/// </list>
/// What to shoot: always the real Cultist when it is in sight and line of sight; never a decoy. Its summons (dragon,
/// vision, Ancient Light) are dodged, and with kill_minions shot when nothing else is.
/// </summary>
public static class CultistRules
{
    public const int Tablet = 437, Devotee = 438, Boss = 439, Decoy = 440, Archer = 379;
    public const int DragonHead = 454, DragonTail = 459, Vision = 521, Light = 522, Doom = 523;

    public static CultistPart? PartOf(int type) => type switch
    {
        Boss => CultistPart.Boss,
        Decoy => CultistPart.Decoy,
        >= DragonHead and <= DragonTail => CultistPart.Dragon,
        Vision => CultistPart.Vision,
        Light or Doom => CultistPart.Light,
        Devotee => CultistPart.Devotee,
        Archer => CultistPart.Archer,
        Tablet => CultistPart.Tablet,
        _ => null,
    };

    /// <summary>Never shot: a hit on a decoy finishes the ritual (and summons a dragon or a vision).</summary>
    public static bool NeverShoot(int type) => type == Decoy;

    /// <param name="Attackable">Can be hurt now (not dontTakeDamage).</param>
    public readonly record struct Part(int Id, CultistPart Kind, bool Attackable, bool Visible, bool LineOfSight, int Life, float Dist);

    /// <summary>The NPC to shoot now, or null: the real Cultist in sight and line of sight; with
    /// <paramref name="killSummons"/> (kill_minions) otherwise its nearest summon (Ancient Light first: it explodes on
    /// contact, then the Vision, then the dragon). Decoys never.</summary>
    public static int? Pick(IEnumerable<Part> parts, bool killSummons)
    {
        var ok = parts.Where(p => p.Attackable && p.Visible && p.LineOfSight && p.Life > 0 && p.Kind != CultistPart.Decoy).ToList();
        var boss = ok.Where(p => p.Kind == CultistPart.Boss).OrderBy(p => p.Dist).FirstOrDefault();
        if (boss.Life > 0) return boss.Id;
        if (!killSummons) return null;
        foreach (var kind in new[] { CultistPart.Light, CultistPart.Vision, CultistPart.Dragon })
        {
            var best = ok.Where(p => p.Kind == kind).OrderBy(p => p.Dist).FirstOrDefault();
            if (best.Life > 0) return best.Id;
        }
        return null;
    }

    /// <summary>Its <c>ai[0]</c> while it holds the ritual (the rune and the decoys circling, which the player sees).</summary>
    public const int RitualAi = 5;

    /// <summary>How far out from the ritual's ring (beyond the real one) the player goes to shoot it: from there no decoy
    /// is between the gun and the real one.</summary>
    public const float RitualStandOff = 14f;
    /// <summary>Out of sight this long (ticks): go and look where it was last seen.</summary>
    public const int LookAfterTicks = 30, LookForTicks = 600;
    public const float LookWithin = 24f, RitualWithin = 3f;

    /// <summary>Where the player heads instead of kiting, or null (kite as usual).
    /// <list type="bullet">
    /// <item>The ritual in sight: to the far side of the real one (from the ring's centre through it, <see cref="RitualStandOff"/>
    /// tiles out), so the shots reach it before any decoy. The ritual ends in ~7 s with a summon unless the real one is hit.</item>
    /// <item>Out of sight for <see cref="LookAfterTicks"/> (it teleports above the player, often just off screen): toward
    /// where it was last seen, flying up until within <see cref="LookWithin"/> tiles below it.</item>
    /// </list></summary>
    /// <param name="ring">The centre of the decoys in sight (null: none seen).</param>
    public static MoveGoal? Goal(bool visible, bool ritual, float x, float y, (float X, float Y)? ring, uint unseenTicks)
    {
        if (visible && ritual)
        {
            if (ring is not { } c) return new MoveGoal(x, y + RitualStandOff, RitualWithin);
            float ox = x - c.X, oy = y - c.Y, len = MathF.Sqrt(ox * ox + oy * oy);
            if (len < 0.5f) return new MoveGoal(x, y + RitualStandOff, RitualWithin);
            return new MoveGoal(x + ox / len * RitualStandOff, y + oy / len * RitualStandOff, RitualWithin);
        }
        if (!visible && unseenTicks >= LookAfterTicks && unseenTicks < LookForTicks) return new MoveGoal(x, y, LookWithin);
        return null;
    }

    /// <summary>"ritual: 2 decoys" / "summons: dragon, vision": what the fight shows right now, for progress.</summary>
    public static string Phase(bool ritual, int decoys, bool dragon, int visions, int lights)
    {
        var bits = new List<string>();
        if (ritual) bits.Add($"RITUAL ({decoys} decoys): shooting the real one breaks it, a decoy hit or 7 s more summon a dragon/vision");
        else if (decoys > 0) bits.Add($"{decoys} decoys in formation (can't be hurt)");
        var s = new List<string>();
        if (dragon) s.Add("Phantasm Dragon");
        if (visions > 0) s.Add(visions == 1 ? "an Ancient Vision" : $"{visions} Ancient Visions");
        if (lights > 0) s.Add($"{lights} Ancient Light");
        if (s.Count > 0) bits.Add("summons: " + string.Join(", ", s));
        return bits.Count == 0 ? "" : ", " + string.Join("; ", bits);
    }
}

/// <summary>Bosses that stay attack's target while they can't be hurt for a while: Golem's body (until its head is
/// down), the Lunatic Cultist (its rise from the tablet), Moon Lord's core (until its eyes are down) and the Celestial
/// Pillars (while their shield is up), the Martian Saucer's core (while a gun lives). <c>target "boss"</c> finds them anyway.</summary>
public static class LongBosses
{
    public static bool StaysTarget(int type) =>
        type is GolemRules.Body or CultistRules.Boss || MoonLordRules.IsCore(type) || PillarRules.PillarOf(type) != null
        || type == SaucerRules.Core;
}
