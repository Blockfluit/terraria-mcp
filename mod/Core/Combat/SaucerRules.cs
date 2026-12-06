namespace LlmPlayer.Core.Combat;

/// <summary>
/// The Martian Saucer (Classic, 1.4.4; engine, docs/bosses/martian-saucer.md): the Core (395, the boss and its health
/// bar, 10000 life) can't be hurt while any of its guns lives: two Turrets (393, Saucer Laser) and two Cannons (394,
/// rockets). The hull (392) is never a target. What to shoot: a gun in sight (least life first), then the core.
/// </summary>
public static class SaucerRules
{
    public const int Hull = 392, Turret = 393, Cannon = 394, Core = 395;

    public static bool IsGun(int type) => type is Turret or Cannon;

    /// <summary>A piece other than the core (an attack on it means the whole Saucer).</summary>
    public static bool IsPiece(int type) => type is Hull or Turret or Cannon;

    public readonly record struct Part(int Id, int Type, bool Attackable, bool Visible, bool LineOfSight, int Life);

    /// <summary>The piece to shoot now, or null (nothing hurtable in sight).</summary>
    public static int? Pick(IEnumerable<Part> parts)
    {
        var ok = parts.Where(p => p.Attackable && p.Visible && p.LineOfSight && p.Life > 0).ToList();
        var gun = ok.Where(p => IsGun(p.Type)).OrderBy(p => p.Life).FirstOrDefault();
        if (gun.Life > 0) return gun.Id;
        var core = ok.FirstOrDefault(p => p.Type == Core);
        return core.Life > 0 ? core.Id : null;
    }
}
