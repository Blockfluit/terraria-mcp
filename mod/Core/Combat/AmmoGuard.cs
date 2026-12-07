namespace LlmPlayer.Core.Combat;

public enum AmmoWatchEvent
{
    None,
    /// <summary>The stack dropped below the warning threshold (once per dip; re-armed at the threshold again).</summary>
    Low,
    /// <summary>None of it left (once per run-out).</summary>
    Out,
    /// <summary>Some is back after a run-out (picked up, crafted, bought).</summary>
    Back,
}

/// <summary>
/// The ammo the LLM chose for auto-defend (set_reflexes <c>ammo</c>) is the only ammo it fires while some is left. It
/// warns early (<see cref="Low"/>); when the ammo is gone the same weapon fires other unreserved ammo of the class
/// (real death 2026-12-07: Chlorophyte Bullets ran out with 1179 Musket Balls in the pack and auto-defend went to the
/// Nimbus Rod; set_reflexes reserve_ammo keeps boss ammo out of it), and only with none left the fallback weapon
/// (<see cref="WeaponFallback.PickDefend"/>) until the ammo is back. Pure; fed the total count
/// of the chosen ammo item every tick.
/// </summary>
public sealed class AmmoWatch
{
    public const int DefaultLowBelow = 50;

    private bool _seeded, _lowSaid, _outSaid;

    public AmmoWatch(int lowBelow = DefaultLowBelow) => LowBelow = lowBelow;

    public int LowBelow { get; }

    /// <summary>The last count seen.</summary>
    public int Left { get; private set; }

    public bool Out => _seeded && Left <= 0;
    public bool Low => _seeded && Left > 0 && Left < LowBelow;

    public AmmoWatchEvent Update(int count)
    {
        count = Math.Max(0, count);
        _seeded = true;
        Left = count;
        if (count <= 0)
        {
            if (_outSaid) return AmmoWatchEvent.None;
            _outSaid = true;
            _lowSaid = true;
            return AmmoWatchEvent.Out;
        }
        if (_outSaid)
        {
            _outSaid = false;
            _lowSaid = count < LowBelow;
            return AmmoWatchEvent.Back;
        }
        if (count >= LowBelow)
        {
            _lowSaid = false;
            return AmmoWatchEvent.None;
        }
        if (_lowSaid) return AmmoWatchEvent.None;
        _lowSaid = true;
        return AmmoWatchEvent.Low;
    }

    public void Reset()
    {
        _seeded = _lowSaid = _outSaid = false;
        Left = 0;
    }

    public static string LowMessage(string ammo, int left, int below, string who = "auto-defend") =>
        $"{who}: only {left} {ammo} left (below {below}); when it is gone it fires other unreserved ammo of the class, then the fallback weapon — restock, or set_reflexes ammo / reserve_ammo / fallback_weapon";

    /// <param name="using">The weapon it fights with now, or null (none usable).</param>
    public static string OutMessage(string ammo, string? @using, string who = "auto-defend") =>
        @using != null
            ? $"{who}: {ammo} ran out, using {@using}"
            : $"{who}: {ammo} ran out and no other weapon is usable: it can't fight until you restock or set_reflexes weapon/ammo";

    public static string BackMessage(string ammo, int left, string? @using, string who = "auto-defend") =>
        $"{who}: {ammo} restocked ({left}), " + (@using != null ? $"back to {@using}" : "firing it again");

    /// <summary>attack's stop reason when the ammo it was told to fire runs out mid-fight.</summary>
    public static string AttackOutReason(string ammo, string? ammoClass) =>
        $"{ammo} ran out and no other unreserved {ammoClass ?? "ammo"} is left: attack again with " +
        "another weapon, or restock";
}

/// <summary>
/// Don't shoot at a target its own shots in flight already kill: the hits of every own projectile still flying at it
/// (vanilla: damage minus half the defense, at least 1) cover its life. Engine scenario 242 (Hallowed Repeater, jungle
/// corridor): ~5% of the arrows flew on after their target had died. A shot that misses leaves the sum and fire resumes.
/// </summary>
public static class Overkill
{
    public static bool Covered(int life, int defense, IEnumerable<int> damageInFlight)
    {
        long sum = 0;
        foreach (int d in damageInFlight) sum += Math.Max(1, d - defense / 2);
        return life > 0 && sum >= life;
    }
}
