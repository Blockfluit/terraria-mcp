namespace LlmPlayer.Core.Combat;

/// <summary>
/// Learns how the player's own projectiles fall, per projectile type, from what they do in flight (no tables, no
/// decompiling): wooden and flaming arrows fly straight for a few ticks and then gain a steady downward speed each tick;
/// Jester's arrows and bullets don't fall. Each tick the task reports every own projectile's age (ticks since first
/// seen) and vertical speed; a type whose speed grows by the same amount tick after tick has that gravity, starting at
/// the age it was first seen growing. <see cref="Drop"/> then says how far a shot falls over a flight, so the aim can be
/// raised by as much (<see cref="AimLead.AimPoint"/> handles the target's motion).
/// </summary>
public sealed class Ballistics
{
    /// <summary>A gravity is trusted after this many consistent ticks (each within <see cref="Tolerance"/> of the first).</summary>
    public const int MinSamples = 4;
    public const float Tolerance = 0.02f, MinGravity = 0.02f;

    private sealed class Learn
    {
        public float G;
        public int Samples, StartAge = int.MaxValue;
        public float Speed;
    }

    private readonly Dictionary<int, Learn> _types = new();
    private readonly Dictionary<int, (int Type, int Age, float VY)> _last = new();

    /// <summary>One sighting of an own projectile (<paramref name="key"/> identifies it across ticks, e.g. its
    /// identity), its type and vertical speed (px/tick). Call once per tick per projectile.</summary>
    public void Observe(int key, int type, float vx, float vy)
    {
        int age = 0;
        if (!_last.TryGetValue(key, out var first) || first.Type != type)
        {
            Of(type).Speed = MathF.Sqrt(vx * vx + vy * vy);
            LastType = type;
        }
        if (_last.TryGetValue(key, out var prev) && prev.Type == type)
        {
            age = prev.Age + 1;
            float dv = vy - prev.VY;
            var l = Of(type);
            if (dv > MinGravity)
            {
                if (l.Samples == 0 || MathF.Abs(dv - l.G) > Tolerance)
                {
                    l.G = dv;
                    l.Samples = 1;
                }
                else l.Samples++;
                l.StartAge = Math.Min(l.StartAge, prev.Age);
            }
        }
        _last[key] = (type, age, vy);
    }

    /// <summary>Forget projectiles not seen this tick (call after the tick's observations with the keys seen).</summary>
    public void Prune(HashSet<int> seen)
    {
        foreach (var k in _last.Keys.Where(k => !seen.Contains(k)).ToList()) _last.Remove(k);
    }

    private Learn Of(int type)
    {
        if (!_types.TryGetValue(type, out var l)) _types[type] = l = new Learn();
        return l;
    }

    /// <summary>The newest projectile type seen leaving the player (what the weapon fires now), or null.</summary>
    public int? LastType { get; private set; }

    /// <summary>A type's launch speed (px/tick) as first seen, or 0.</summary>
    public float Speed(int type) => _types.TryGetValue(type, out var l) ? l.Speed : 0f;

    /// <summary>The learnt gravity (px/tick²) and the age it starts at, or null (not known yet, or it doesn't fall).</summary>
    public (float G, int StartAge)? Gravity(int type) =>
        _types.TryGetValue(type, out var l) && l.Samples >= MinSamples ? (l.G, l.StartAge) : null;

    /// <summary>How far (px) a shot of <paramref name="type"/> falls over <paramref name="flightTicks"/>.</summary>
    public float Drop(int type, float flightTicks)
    {
        if (Gravity(type) is not { } g) return 0f;
        float t = MathF.Max(0f, flightTicks - g.StartAge);
        return 0.5f * g.G * t * t;
    }

    /// <summary>
    /// Raise the aim point (px, y down) so a falling shot comes down on the target: the drop over the flight from
    /// shooter to target at <paramref name="speed"/> px/tick (capped at <paramref name="maxRaise"/> px, beyond that the
    /// target is out of a sane range for that shot).
    /// </summary>
    public float RaisedAimY(int type, float shooterX, float shooterY, float aimX, float aimY, float speed, float maxRaise = 400f)
    {
        if (speed <= 0f) return aimY;
        float dist = MathF.Sqrt((aimX - shooterX) * (aimX - shooterX) + (aimY - shooterY) * (aimY - shooterY));
        float drop = Drop(type, dist / speed);
        // A raised aim lengthens the path a little and the drop with it: one refinement step.
        float dist2 = MathF.Sqrt((aimX - shooterX) * (aimX - shooterX) + (aimY - drop - shooterY) * (aimY - drop - shooterY));
        drop = Drop(type, dist2 / speed);
        return aimY - MathF.Min(drop, maxRaise);
    }
}
