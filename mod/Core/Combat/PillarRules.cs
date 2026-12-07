using LlmPlayer.Core.Nav;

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

    /// <summary>Shield down: the kite stays within this many tiles of the pillar's column (on screen, in range).</summary>
    public const int PillarSideTiles = 30;

    /// <summary>The arena to kite in: with the shield down, the given one clipped to <see cref="PillarSideTiles"/> around
    /// the pillar (engine, Hallowed Repeater on a 380-wide floor: the kite ran laps 70-260 tiles from the pillar, off
    /// screen, and shot it 0% in most lives); else the given one.</summary>
    public static ArenaBounds? FightArena(ArenaBounds? arena, float pillarX, bool shieldDown)
    {
        if (!shieldDown || arena is not { } a) return arena;
        int lo = (int)MathF.Floor(pillarX) - PillarSideTiles, hi = (int)MathF.Ceiling(pillarX) + PillarSideTiles;
        int x1 = Math.Max(a.X1, lo), x2 = Math.Min(a.X2, hi);
        return x2 - x1 + 1 >= ArenaBounds.MinWidth ? new ArenaBounds(x1, x2) : new ArenaBounds(lo, hi);
    }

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
    /// <param name="Blocked">A Selenian is in the line of fire (<see cref="InLineOfFire"/>): a shot would come back.</param>
    /// <param name="Stray">Not a Celestial enemy (a jungle Derpling, a critter-hunting slime): its kill doesn't count for
    /// the shield, so it is shot only within <see cref="StrayTiles"/> (instance 0: ~285 s of a shield-up attack spent on
    /// jungle Derplings while no Nebula enemy came).</param>
    public readonly record struct Enemy(int Id, float Dist, bool LineOfSight, int Life, bool Shooter = false, bool Reflecting = false,
        bool Blocked = false, bool Stray = false);

    /// <summary>A non-Celestial enemy (<see cref="Enemy.Stray"/>) is shot while the shield holds only this close (tiles):
    /// about to reach the player.</summary>
    public const float StrayTiles = 12f;

    /// <summary>The Celestial enemies of the four pillars (1.4.4 NPC ids 402-429 without the Vortex Pillar 422, the
    /// Drakanian 518 and Solar Goop 519): only their kills take the shields down.</summary>
    public static bool IsCelestialEnemy(int type) => type is >= 402 and <= 429 and not Vortex or 518 or 519;

    /// <summary>Shield up, a pillar farther than this (tiles) and none of its enemies in range: attack walks toward it
    /// (<see cref="Approach"/>) until <see cref="ApproachStopTiles"/>.</summary>
    public const float ApproachStartTiles = 110f, ApproachStopTiles = 90f;

    /// <summary>Walk toward the pillar now (a pathfinding walk, firing in passing)? Shield down: while it is beyond
    /// <see cref="DownApproachStartTiles"/>. Shield up: only while none of its enemies is in range: the fight's kite never pathfinds and keeps to ±50 tiles around where the attack started
    /// (instance 0: an attack 234 tiles from the Nebula Pillar stood at the zone's edge, where few of its enemies came and
    /// the zone flag flickered). Shield down the fight's arena is clipped around the pillar and the kite walks in fighting.
    /// <paramref name="approaching"/>: already walking (stops only within <see cref="ApproachStopTiles"/>).</summary>
    public static bool Approach(float distTiles, bool shieldDown, bool enemyInRange, bool approaching) => shieldDown
        ? distTiles > (approaching ? DownApproachStopTiles : DownApproachStartTiles)
        : !enemyInRange && distTiles > (approaching ? ApproachStopTiles : ApproachStartTiles);

    /// <summary>Shield down, the pillar farther than this (tiles): walk toward it (whatever enemies are about: they are
    /// always about) until <see cref="DownApproachStopTiles"/>, in the Repeater's reach. The kite never pathfinds and stood
    /// "stuck: no progress for 20 s" on real terrain 100+ tiles out (instance 0, Vortex).</summary>
    public const float DownApproachStartTiles = ApproachStartTiles, DownApproachStopTiles = 45f;

    /// <summary>The walk's move_to tolerance (tiles): short of the stop distance so the walk doesn't end before it.</summary>
    public static int ApproachTolerance(bool shieldDown) => (int)(shieldDown ? DownApproachStopTiles : ApproachStopTiles) - 10;

    /// <summary>A Selenian this close (tiles) to the line from the gun to the target (where it is and where it rolls in
    /// <see cref="ReflectorLeadTicks"/>) catches the shot (engine: bullets,
    /// grenades and even Rocket I came back at the player, ~40% of the Solar hits).</summary>
    public const float ReflectorLineTiles = 4f, ReflectorLeadTicks = 15f;

    /// <summary>Ticks a Selenian winds up (slowing down) before its spin (1.4.4 AI_003: ai[2] counts -1 to -6, then it
    /// lunges at the player's head at 16 px/tick).</summary>
    public const int SelenianWindupTicks = 6;

    /// <summary>Does a Selenian send back a shot that reaches it in <paramref name="flightTicks"/>? Only its spin
    /// reflects (1.4.4 AI_003, type 419). After landing it walks for a 60-tick cooldown
    /// (<paramref name="cooldownTicks"/>, its ai[2] counting down: the visible "landed and walking" pause the wiki gives
    /// as 1.1 s), then winds up and spins as soon as it faces the player with a clear line. So a walking Selenian is a
    /// fair target when the shot lands before its cooldown runs out; before, every Selenian was skipped and their
    /// contact hits were most of the Solar damage (engine: 7-17 of ~25 hits a life).</summary>
    public static bool SelenianReflects(bool spinning, float cooldownTicks, float flightTicks) =>
        spinning || cooldownTicks <= flightTicks + SelenianWindupTicks;

    /// <summary>Ticks until a Selenian that isn't spinning leaps (1 = the next tick), from its ai[2] (1.4.4 AI_003 type
    /// 419): a cooldown counting down after a landing (> 0; the visible walk), 0 = ready (it winds up as soon as it faces
    /// the player with a clear line), -1 to -6 = winding up (it leaps when ai[2] reaches -6); below -6 it is spinning (null:
    /// its real motion is the forecast).</summary>
    public static int? SelenianLungeIn(float ai2) => ai2 < -SelenianWindupTicks ? null
        : ai2 > 0f ? (int)MathF.Ceiling(ai2) + SelenianWindupTicks : ai2 == 0f ? SelenianWindupTicks + 1 : SelenianWindupTicks + 1 + (int)ai2;

    /// <summary>A Selenian's leap: 16 px/tick at 30 px over the player's head; landed, it slides on at ×0.85 a tick (its
    /// walk AI's brake above its 6 px/tick walk).</summary>
    public static Lunge SelenianLunge(int at) => new(at, 1f, 30f / 16f, 0f, 0.85f);

    /// <summary>Ticks until a curling Sroller (1.4.4 AI_039 type 417: ai[0] = 1 for 30 ticks, ai[1] counting) rolls at the
    /// player; null when it isn't curling.</summary>
    public static int? SrollerRollIn(float ai0, float ai1) => ai0 == 1f ? Math.Max(1, 31 - (int)ai1) : null;

    /// <summary>A Sroller's roll: 16 px/tick at the player's head, 0.2 × the horizontal distance higher (a lob).</summary>
    public static Lunge SrollerRoll(int at) => new(at, 1f, 0f, 0.2f);

    /// <summary>A rolling Sroller bounces off what it hits with 0.9 of its speed (Collision_MoveSolarSroller), 2-4 times.</summary>
    public const float SrollerBounce = 0.9f;

    /// <summary>Ticks a shot at <paramref name="shotSpeed"/> px/tick needs for <paramref name="distTiles"/> (a slow or
    /// unknown speed counts as 8 px/tick).</summary>
    public static float FlightTicks(float distTiles, float shotSpeed) => distTiles * 16f / Math.Max(shotSpeed, 8f);

    /// <summary>(<paramref name="sx"/>, <paramref name="sy"/>) is within <paramref name="radius"/> tiles of the segment from
    /// the player (<paramref name="px"/>, <paramref name="py"/>) to the target (<paramref name="tx"/>, <paramref name="ty"/>).</summary>
    public static bool InLineOfFire(float px, float py, float tx, float ty, float sx, float sy, float radius = ReflectorLineTiles)
    {
        float dx = tx - px, dy = ty - py, len2 = dx * dx + dy * dy;
        float t = len2 < 1e-6f ? 0f : Math.Clamp(((sx - px) * dx + (sy - py) * dy) / len2, 0f, 1f);
        float qx = px + dx * t - sx, qy = py + dy * t - sy;
        return qx * qx + qy * qy <= radius * radius;
    }


    /// <summary>While the shield holds: the nearest shooter in line of sight within <paramref name="range"/> tiles, else
    /// the nearest enemy (the near ones are the ones about to hit); never a reflecting Selenian, and a stray (non-Celestial)
    /// one only within <see cref="StrayTiles"/>. Null: none.</summary>
    public static int? PickEnemy(IEnumerable<Enemy> enemies, float range)
    {
        var ok = enemies.Where(e => e.LineOfSight && e.Life > 0 && e.Dist <= range && !e.Reflecting && !e.Blocked
                                    && (!e.Stray || e.Dist <= StrayTiles)).ToList();
        var shooter = ok.Where(e => e.Shooter).OrderBy(e => e.Dist).Select(e => (int?)e.Id).FirstOrDefault();
        return shooter ?? ok.OrderBy(e => e.Dist).Select(e => (int?)e.Id).FirstOrDefault();
    }

    /// <summary>Ticks until a Storm Diver (425) fires its 4 Vortex Lasers, null = not charging. 1.4.4 AI_003: ai[3] counts
    /// up by 1 a tick while the player is within 800 px (centres), at most 45° above or below it (|dy| ≤ |dx|) and in a
    /// clear line, down by 1 otherwise (clamped 0..30); at 30 it fires and cools down (ai[3] = -150). So a charging Diver
    /// fires in 30 - ai[3] ticks if the aim holds: the dodge can start before the lasers (30 px/tick, ~10 ticks from 20
    /// tiles: too fast to dodge once seen; engine: 60-70% of the damage at the Vortex Pillar).</summary>
    public static int? StormDiverFireIn(float ai3, float dxPx, float dyPx, bool clearLine) =>
        ai3 >= 0f && ai3 < 30f && clearLine && MathF.Abs(dyPx) <= MathF.Abs(dxPx) && dxPx * dxPx + dyPx * dyPx < 800f * 800f
            ? Math.Max(1, (int)MathF.Ceiling(30f - ai3)) : null;

    /// <summary>The lasers' flight: 10 px an update × 3 updates = 30 px/tick at the player's centre (their lead, a quarter
    /// of the player's speed, is left out).</summary>
    public static Lunge StormDiverLaser(int at) => new(at, 30f / 16f, -PlayerPhysics.HitboxHeightPx / 32f);

    /// <summary>The muzzle: 30 px in front of the Diver's centre (toward the player), 2 px lower (tiles from its centre).</summary>
    public static (float DX, float DY) StormDiverMuzzle(int dir) => (dir * 30f / 16f, 2f / 16f);

    /// <summary>Alien Goop (projectile 581, the Alien Queen's shot; 1.4.4 AI_001): flies straight for 15 ticks (ai[0]
    /// counting), then falls at 0.1 px/tick². The Queen aims it with that drop already in (Utils.FactorAcceleration), so a
    /// straight forecast passes over the player's head until the fall shows. Forecast from a virtual launch k = 15 - ai[0]
    /// ticks back that falls from tick 0: same path from tick k on (within 0.5·g·k² ≤ 11 px before). Returns the centre's
    /// y, the vertical speed and the gravity to forecast with (tiles, tiles/tick, tiles/tick²).</summary>
    public static (float CY, float VY, float Gravity) GoopForecast(float ai0, float cy, float vy)
    {
        const float g = 0.1f / 16f;
        float k = Math.Clamp(15f - ai0, 0f, 15f);
        return (cy + 0.5f * g * k * k, vy - g * k, g);
    }

    /// <summary>May auto-defend pause a walk (move_to) to fight? Not with defend false, and not inside a pillar's zone
    /// (<paramref name="inPillarZone"/>: the game's own tower-zone flag, its coloured sky): the zone sends enemies
    /// without end, so the walk never got on (engine 225, shield down, 330-tile walk-in: move_to defend true died on the
    /// walk in 11 of 12 runs, defend false in 1 of 12).</summary>
    public static bool WalkUninterruptible(bool defend, bool inPillarZone) => !defend || inPillarZone;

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
