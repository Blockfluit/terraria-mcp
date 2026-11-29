namespace LlmPlayer.Core.Combat;

/// <summary>The four Celestial Pillars of the Lunar Events.</summary>
public enum Pillar { Solar, Vortex, Nebula, Stardust }

/// <summary>
/// The Lunar Events (Classic, 1.4.4; wiki + engine, docs/bosses/lunar-pillars.md): the Cultist's death raises four
/// Celestial Pillars (20000 life, defense 20, no contact damage). Each one's shield holds until 100 of its own enemies
/// died in its zone (50 after the first Moon Lord kill); then the pillar can be hurt. Its health bars (shield over life)
/// and its map icon are what the game shows, so the shield's kills left and its place are fair to report.
/// </summary>
public static class PillarRules
{
    public const int Vortex = 422, Stardust = 493, Nebula = 507, Solar = 517;
    public const int ShieldMax = 100;

    public static Pillar? PillarOf(int type) => type switch
    {
        Solar => Pillar.Solar,
        Vortex => Pillar.Vortex,
        Nebula => Pillar.Nebula,
        Stardust => Pillar.Stardust,
        _ => null,
    };

    /// <summary>What attack target "pillar" does now: kill the pillar's enemies while its shield holds, then the pillar.</summary>
    public enum Step { ClearShield, FightPillar }

    public static Step StepFor(int shieldLeft) => shieldLeft > 0 ? Step.ClearShield : Step.FightPillar;

    /// <summary>The pillar nearest to (x, y) among the living ones (their map icons show where they are), or null.</summary>
    public static (int Id, Pillar Kind)? Nearest(IEnumerable<(int Id, int Type, float X, float Y)> npcs, float x, float y)
    {
        (int, Pillar)? best = null;
        float bd = float.MaxValue;
        foreach (var n in npcs)
        {
            if (PillarOf(n.Type) is not { } k) continue;
            float d = (n.X - x) * (n.X - x) + (n.Y - y) * (n.Y - y);
            if (d < bd) { bd = d; best = (n.Id, k); }
        }
        return best;
    }

    /// <param name="Shooter">It hurts from afar (Storm Diver, Vortexian, Nebula Floater, Predictor, Evolution Beast,
    /// Stargazer, Drakomire and its rider: most of the damage at the pillars): shot first.</param>
    /// <param name="Reflecting">A Selenian rolling (it reflects most projectiles back): never shot.</param>
    public readonly record struct Enemy(int Id, float Dist, bool LineOfSight, int Life, bool Shooter = false, bool Reflecting = false);

    /// <summary>A Selenian moving faster than this (tiles/tick) is rolling with its blades out (it reflects shots then).</summary>
    public const float SelenianRollSpeed = 0.25f;

    /// <summary>While the shield holds: the nearest shooter in line of sight within <paramref name="range"/> tiles, else
    /// the nearest enemy (the near ones are the ones about to hit); never a reflecting Selenian. Null: none.</summary>
    public static int? PickEnemy(IEnumerable<Enemy> enemies, float range)
    {
        var ok = enemies.Where(e => e.LineOfSight && e.Life > 0 && e.Dist <= range && !e.Reflecting).ToList();
        var shooter = ok.Where(e => e.Shooter).OrderBy(e => e.Dist).Select(e => (int?)e.Id).FirstOrDefault();
        return shooter ?? ok.OrderBy(e => e.Dist).Select(e => (int?)e.Id).FirstOrDefault();
    }

    /// <summary>"Solar Pillar shield: 37 kills left" / "Solar Pillar shield down: 12000/20000 life", for progress.</summary>
    public static string Status(Pillar p, int shieldLeft, int life, int lifeMax) =>
        shieldLeft > 0 ? $"{Name(p)} shield: {shieldLeft} kills left (kill its enemies near it)"
                       : $"{Name(p)} shield down: {life}/{lifeMax} life";

    public static string Name(Pillar p) => p switch
    {
        Pillar.Solar => "Solar Pillar",
        Pillar.Vortex => "Vortex Pillar",
        Pillar.Nebula => "Nebula Pillar",
        _ => "Stardust Pillar",
    };
}
