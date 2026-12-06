using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Combat;

/// <summary>
/// Is a boss spinning? Read from what the player sees: its sprite's rotation. Skeletron's head turns about 0.3 rad per
/// tick while it spins and only tilts with its speed otherwise (rotation = vx / 15). On after
/// <see cref="EnterTicks"/> fast-turning ticks, off after <see cref="ExitTicks"/> slow ones (hysteresis: no flicker).
/// </summary>
public sealed class SpinDetector
{
    public const float SpinRadPerTick = 0.15f;
    public const int EnterTicks = 3, ExitTicks = 12;

    private float? _last;
    private int _fast, _slow;

    public bool Spinning { get; private set; }

    /// <summary>Ticks the current phase (spinning or not) has lasted.</summary>
    public int PhaseTicks { get; private set; }

    /// <summary>How long the last completed non-spinning phase lasted (ticks), null until one was seen whole.</summary>
    public int? LastCalmTicks { get; private set; }

    public void Reset()
    {
        _last = null;
        _fast = _slow = 0;
        Spinning = false;
        PhaseTicks = 0;
        LastCalmTicks = null;
    }

    /// <param name="rotation">The sprite's rotation (radians) this tick; null when the boss isn't visible (keeps the
    /// last state).</param>
    public bool Tick(float? rotation)
    {
        PhaseTicks++;
        if (rotation is not { } r)
        {
            _last = null;
            return Spinning;
        }
        if (_last is { } prev)
        {
            float d = MathF.Abs(Wrap(r - prev));
            if (d >= SpinRadPerTick) { _fast++; _slow = 0; }
            else { _slow++; _fast = 0; }
            if (!Spinning && _fast >= EnterTicks) Switch(true);
            else if (Spinning && _slow >= ExitTicks) Switch(false);
        }
        _last = r;
        return Spinning;
    }

    private void Switch(bool spinning)
    {
        if (spinning && PhaseTicks > 0) LastCalmTicks = PhaseTicks;
        Spinning = spinning;
        PhaseTicks = 0;
    }

    private static float Wrap(float a)
    {
        while (a > MathF.PI) a -= 2f * MathF.PI;
        while (a < -MathF.PI) a += 2f * MathF.PI;
        return a;
    }
}

/// <summary>
/// Movement against a boss that hovers over the player and now and then spins after it (Skeletron). Seen in the
/// engine (Classic): the head flies to a spot above the player much faster than the player runs (up to ~30 tiles/s),
/// so running from it while it hovers achieves nothing; while it spins (~6.7 s every ~13.3 s) it chases the player at
/// only ~5.6 tiles/s (the player runs ~9), and right after a spin it flies back up over the player from floor level
/// at up to ~20 tiles/s: the hardest hits of the fight, deadly at an arena end. A spin pushes the player ~35-40 tiles
/// across the arena, so it must start with that much runway (and some to spare) ahead.
/// <list type="bullet">
/// <item>Not spinning: stand at the nearer quarter point of the arena (back to it when more than
/// <see cref="HomeTiles"/> off), so the head settles right overhead and the next spin can run toward the far end:
/// three quarters of the arena of runway (a moving player drags the head behind it, often onto the roomy side).
/// After that spin the player is near the other quarter point, and the next one runs back.</item>
/// <item>Spinning: run away from it while the gap is under <c>keep</c> tiles (stand and shoot beyond). The direction
/// is fixed when the spin starts: toward the roomier side, even under the head when it is still high enough to pass
/// beneath it (<see cref="CanPassUnder"/>), else away from it; it flips only if the head gets past.</item>
/// <item>Right after a spin, while the head is still low and near (<see cref="LowNear"/>), keep running the same way.</item>
/// </list>
/// Evasion still overrides this plan when contact (head or hands) is predicted.
/// </summary>
public sealed class SpinnerDodge
{
    public const float HomeTiles = 3f, HomeStopTiles = 0.5f, DefaultSpinGap = 12f, OverheadTiles = 2f;

    private int _fleeDir, _homeDir;

    /// <summary>The last plan ran from the head (a spin, or the low head right after one).</summary>
    public bool Fleeing { get; private set; }

    public void Reset()
    {
        _fleeDir = _homeDir = 0;
        Fleeing = false;
    }

    /// <param name="standX">Feet-left column.</param>
    /// <param name="playerCx">Player centre (tiles); likewise <paramref name="playerCy"/>.</param>
    /// <param name="boss">The boss's (last seen) hitbox and motion.</param>
    /// <param name="spinning">From <see cref="SpinDetector"/>.</param>
    /// <param name="spinGap">Keep at least this many tiles between the hitboxes while it spins.</param>
    /// <param name="canLeft">A step left is allowed (safe and inside the arena); likewise <paramref name="canRight"/>.</param>
    public int Plan(int standX, float playerCx, float playerCy, ArenaBounds? arena, in EnemyMotion boss, bool spinning,
        float spinGap, bool canLeft, bool canRight)
    {
        bool Can(int d) => d < 0 ? canLeft : d > 0 ? canRight : true;
        const float hw = PlayerPhysics.HitboxWidth / 2f;
        float dx = playerCx - boss.CX;
        float gap = MathF.Abs(dx) - hw - boss.HalfW;
        Fleeing = spinning || (_fleeDir != 0 && LowNear(playerCy, boss, gap));
        if (Fleeing)
        {
            if (_fleeDir == 0) _fleeDir = FleeDir(playerCx, playerCy, arena, boss);
            else if (MathF.Abs(dx) > OverheadTiles && Math.Sign(dx) != _fleeDir && gap > 0f) _fleeDir = Math.Sign(dx); // it got past
            _homeDir = 0;
            return gap < spinGap && Can(_fleeDir) ? _fleeDir : 0;
        }
        _fleeDir = 0;
        if (arena is not { } a) return 0;
        // Stand at the quarter point (the head then settles right overhead, so the next spin runs to the far side);
        // walk back when more than HomeTiles off it, until within HomeStopTiles.
        float q = Home(a, playerCx), off = playerCx - q;
        if (_homeDir == 0 && MathF.Abs(off) > HomeTiles) _homeDir = off < 0 ? 1 : -1;
        else if (_homeDir != 0 && (MathF.Abs(off) <= HomeStopTiles || Math.Sign(off) == _homeDir)) _homeDir = 0;
        return _homeDir != 0 && Can(_homeDir) ? _homeDir : 0;
    }

    /// <summary>The quarter point (x, tiles) of the arena nearer to the player.</summary>
    public static float Home(ArenaBounds a, float playerCx)
    {
        float w = a.Width, left = a.X1 + w / 4f, right = a.X2 + 1 - w / 4f;
        return MathF.Abs(playerCx - left) <= MathF.Abs(playerCx - right) ? left : right;
    }

    /// <summary>Which way to run when a spin starts: the roomier side if the head isn't in the way there or can be
    /// passed under; else away from the head.</summary>
    public static int FleeDir(float playerCx, float playerCy, ArenaBounds? arena, in EnemyMotion boss)
    {
        float dx = playerCx - boss.CX;
        int away = MathF.Abs(dx) > OverheadTiles ? Math.Sign(dx) : 0;
        int roomy = RoomierSide(arena, playerCx);
        if (away == 0 || away == roomy) return roomy;
        return CanPassUnder(playerCx, playerCy, boss, roomy) ? roomy : away;
    }

    /// <summary>Player run speed (tiles/tick, vanilla 3 px/tick) and the spinning head's approach speed (seen ~5.6
    /// tiles/s) used to judge a run under it.</summary>
    public const float RunTilesPerTick = 3f / 16f, SpinTilesPerTick = 5.6f / 60f, PassMarginTiles = 1.5f;

    /// <summary>Running <paramref name="dir"/> passes under the head before it has come down to the player: the time
    /// to clear its far edge at run speed, times its approach speed, is less than the vertical gap minus a margin.</summary>
    public static bool CanPassUnder(float playerCx, float playerCy, in EnemyMotion boss, int dir)
    {
        const float hw = PlayerPhysics.HitboxWidth / 2f, hh = PlayerPhysics.HitboxHeightPx / 32f;
        float far = boss.CX + dir * boss.HalfW;
        float run = (far - playerCx) * dir + hw + 1f;
        if (run <= 0f) return true;
        float vgap = playerCy - hh - (boss.CY + boss.HalfH);
        return vgap - run / RunTilesPerTick * SpinTilesPerTick > PassMarginTiles;
    }

    public const float LowMarginTiles = 1.5f, LowNearTiles = 16f;

    /// <summary>Right after a spin the head is still down at the player's height and flies back up over the player
    /// fast (seen: 12-19 tiles/s at floor level): treat it like a spin (keep running) while its bottom is less than
    /// <see cref="LowMarginTiles"/> above the player's top and it is within <see cref="LowNearTiles"/>.</summary>
    public static bool LowNear(float playerCy, in EnemyMotion boss, float gap) =>
        boss.CY + boss.HalfH > playerCy - PlayerPhysics.HitboxHeightPx / 32f - LowMarginTiles && gap < LowNearTiles;

    private static int RoomierSide(ArenaBounds? arena, float playerCx)
    {
        if (arena is not { } a) return 1;
        return a.X2 + 1 - playerCx >= playerCx - a.X1 ? 1 : -1;
    }
}

/// <summary>Which separately-damageable part of a boss to shoot first (target_part "hands_first": Skeletron's hands
/// before the head). The visible part in line of sight with the least life left (finish one off), ties by distance;
/// null = shoot the boss itself.</summary>
public static class PartFocus
{
    public readonly record struct Part(int Id, int Life, float Dist, bool Visible, bool LineOfSight);

    public const float MaxTiles = 30f;

    public static int? Pick(IEnumerable<Part> parts)
    {
        Part? best = null;
        foreach (var p in parts)
        {
            if (!p.Visible || !p.LineOfSight || p.Life <= 0 || p.Dist > MaxTiles) continue;
            if (best is not { } b || p.Life < b.Life || (p.Life == b.Life && p.Dist < b.Dist)) best = p;
        }
        return best?.Id;
    }
}

/// <summary>attack's target_part: what to shoot in a boss fight with parts (Skeletron's hands), or which of the
/// Twins first (Spazmatism: its cursed flames are the more dangerous attack).</summary>
public enum TargetPart { Main, PartsFirst, SpazmatismFirst, RetinazerFirst }

public static class TargetParts
{
    public static readonly string[] Names = { "head", "hands_first", "spazmatism_first", "retinazer_first" };

    public static bool TryParse(string? s, out TargetPart part)
    {
        part = TargetPart.Main;
        switch (s?.Trim().ToLowerInvariant())
        {
            case "head" or "main" or "boss": part = TargetPart.Main; return true;
            case "hands_first" or "parts_first" or "hands" or "enemies_first": part = TargetPart.PartsFirst; return true;
            case "spazmatism_first" or "spazmatism" or "spaz_first": part = TargetPart.SpazmatismFirst; return true;
            case "retinazer_first" or "retinazer" or "reti_first": part = TargetPart.RetinazerFirst; return true;
            default: return false;
        }
    }

    public static string Name(TargetPart p) => Names[(int)p];
}
