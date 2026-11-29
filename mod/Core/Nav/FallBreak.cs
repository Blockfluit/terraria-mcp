namespace LlmPlayer.Core.Nav;

/// <summary>
/// Fall damage and how to avoid it (vanilla 1.4.4, measured in the engine, instance 2, no armour):
/// <list type="bullet">
/// <item>Damage = 10 × (rows fallen − 25 − extraFall), rows = the hitbox top's tile row at landing minus
/// <c>Player.fallStart</c> (set every tick the player isn't falling: standing, rising, on a rope). Measured drops of the
/// feet: 22-25 rows 0 damage, 26 rows 8, 27 rows 18, 30 rows 38, 35 rows 98, 41 rows 158 (defence takes a little).</item>
/// <item>No damage with <c>noFallDmg</c> (Lucky Horseshoe and its upgrades: a 35-row drop took 0), with wings, landing in
/// liquid, or after a rope / hook catches the player (the fall counts from there).</item>
/// <item>An extra jump (Cloud in a Bottle and the other bottles, Fart in a Jar …) pressed in mid-fall gives upward speed,
/// which resets fallStart at its apex: a 41-row fall with a Cloud jump ~15 rows above the floor took 0 damage, one ~25
/// rows above took 58 (the rest of the fall from the apex was 30 rows).</item>
/// </list>
/// </summary>
public static class FallBreak
{
    /// <summary>Rows (feet drop) vanilla lets the player fall without damage: 25 + extraFall.</summary>
    public const int VanillaFreeRows = 25;

    /// <summary>The planners' safe fall: vanilla's damage-free rows minus a 1-row margin (a landing on a slope or a
    /// knock in mid-air can add a row). It was 25 - 5 = 20: a 21-row drop into a cave was refused in game.</summary>
    public static int SafeFallRows(int extraFall) => Math.Max(0, VanillaFreeRows + extraFall - 1);

    /// <summary>Safe fall with an extra jump ready: any drop onto a floor in view, the fall-break jump
    /// (<see cref="ShouldJump"/>) resets the fall a few rows above it. Capped (the landing must be known that far).</summary>
    public const int ExtraJumpSafeFall = 150;

    /// <summary>Press the extra jump this many feet rows above the landing (or fewer): the apex is ~5 rows higher, so the
    /// rest of the fall is short whatever came before.</summary>
    public const int TriggerRows = 8;

    /// <summary>
    /// While falling with an extra jump ready: press it now? <paramref name="fallenRows"/> = hitbox top row now minus
    /// fallStart; <paramref name="rowsToLanding"/> = landing feet row minus the feet row now (a known floor below the
    /// hitbox; liquid landings never hurt and don't count); <paramref name="extraFall"/> = vanilla's bonus rows.
    /// </summary>
    public static bool ShouldJump(int fallenRows, int rowsToLanding, int extraFall, int trigger = TriggerRows) =>
        rowsToLanding >= 0 && rowsToLanding <= trigger && fallenRows + rowsToLanding > VanillaFreeRows + extraFall;
}
