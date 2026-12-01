namespace LlmPlayer.Core.Combat;

/// <param name="RangedHit">The player took a hit from a hostile projectile this tick (not a contact hit).</param>
/// <param name="FromDir">Which side that projectile came from: -1 left, +1 right (opposite to its horizontal velocity
/// at impact), 0 unknown / straight down. Fair: the spike touched the body.</param>
/// <param name="HitLanded">The player hit an NPC this tick (any weapon): the shooter can be fought.</param>
/// <param name="Targeting">Auto-defend has a target it can shoot at this tick (visible, in reach and line of sight).</param>
/// <param name="CanLight">A torch could be placed toward the shooter (one in the inventory, a free spot in reach, no
/// torch already lighting that side).</param>
/// <param name="X">The player's tile column (for the retreat distance).</param>
/// <param name="LightDone">The torch placement this guard asked for ended (placed or failed).</param>
/// <param name="RetreatBlocked">The retreat can't go on that way (a wall it can't step over, a drop, a hazard).</param>
/// <param name="CanShoot">A ranged weapon with ammo (auto-defend's) can shoot back blind toward the shooter.</param>
public readonly record struct FireInputs(bool RangedHit, int FromDir, bool HitLanded, bool Targeting, bool CanLight,
    int X, bool LightDone = false, bool RetreatBlocked = false, bool CanShoot = false);

public enum FireAction { None, Light, Shoot, Retreat }

/// <param name="Action">What the reflex should do this tick: nothing, place a torch toward <see cref="Dir"/>, shoot
/// back blind toward <see cref="Dir"/> (where the projectiles come from), or walk toward <see cref="Dir"/> (away from
/// the shooter). Light, Shoot and Retreat own the controls.</param>
/// <param name="Dir">Light, Shoot: the shooter's side. Retreat: the way to walk (away from the shooter).</param>
/// <param name="Alert">This tick an episode started: tell the LLM once (event + recent line).</param>
/// <param name="RetreatStarted">This tick a retreat started.</param>
/// <param name="RetreatEnded">This tick a retreat ended (far enough, timed out or blocked).</param>
public readonly record struct FireDecision(FireAction Action, int Dir, bool Alert = false, bool RetreatStarted = false,
    bool RetreatEnded = false);

/// <summary>
/// Taking fire from a shooter the player can't hit back. Seen in game (instance 0, Underground Jungle): a Spiked Jungle
/// Slime sat in the dark ~12 tiles away shooting Jungle Spikes (16-22 damage each, one per ~1 s while it has line of
/// sight within ~12 tiles); fair vision never showed it (unlit), so auto-defend had no target, and the player stood
/// there through ten hits and died, twice.
/// <para>An episode starts after <see cref="HitsToReact"/> projectile hits within <see cref="WindowTicks"/> without the
/// player hitting anything since the first of them. Then, in order:</para>
/// <list type="number">
/// <item>Light: when auto-defend has no target and a torch can be placed toward the shooter (<see cref="FireInputs.CanLight"/>),
/// place one there (once per episode): that is what usually shows the shooter, and auto-defend then shoots it.</item>
/// <item>Shoot blind: the next projectile hit while auto-defend still has no target (or at once without a torch), with a
/// ranged weapon: shoot back along the way the projectiles come in, like a player firing into the dark. Each hit landed
/// keeps it going (the shooter is being hurt); it stops <see cref="ShootQuietTicks"/> after the last projectile hit or
/// hit landed (the shooter died or lost sight), when auto-defend gets a target, or, after
/// <see cref="ShootNoHitTicks"/> without landing anything, gives way to a retreat (after which it may try again).</item>
/// <item>Retreat: the next projectile hit with still nothing hit back (while auto-defend is shooting it gets
/// <see cref="DefendGraceTicks"/> after the light first), or when nothing else is possible: walk away from the shooter until
/// <see cref="RetreatTiles"/> from where the retreat started (out of its reach), <see cref="RetreatMaxTicks"/> passed,
/// or the way is blocked. Each later hit starts another retreat, at most <see cref="MaxRetreats"/> per episode
/// (then the guard only watches: the LLM was told).</item>
/// </list>
/// Hitting an NPC ends the episode (the fight works) unless it is the blind fire's own hit; so do
/// <see cref="QuietEndTicks"/> without a projectile hit.
/// </summary>
public sealed class UnderFire
{
    public const int HitsToReact = 2;
    /// <summary>Two unanswered hits this close together start an episode. Was 8 s; a Skeleton Archer 25-33 tiles off
    /// in instance 0 (Hardmode caverns) hit six times in ~6 minutes (46-66 each, arrows ~20-40 s apart) and nothing
    /// reacted.</summary>
    public const int WindowTicks = 40 * 60;
    public const int QuietEndTicks = 10 * 60;
    public const int DefendGraceTicks = 2 * 60;
    public const int LightTimeoutTicks = 2 * 60;
    public const int RetreatTiles = 16;
    public const int RetreatMaxTicks = 6 * 60;
    public const int MaxRetreats = 3;
    public const int ShootQuietTicks = 3 * 60;
    public const int ShootNoHitTicks = 5 * 60;

    private readonly Queue<long> _hits = new();
    private const long Never = -1_000_000;
    private long _now, _lastRanged = Never, _lightEnded = Never, _retreatStart, _lightStart, _shootStart, _lastLanded = Never;
    private int _dir, _retreatDir, _retreatFromX;
    private bool _lit, _shootFailed;

    public bool Active { get; private set; }
    public bool Lighting { get; private set; }
    public bool Retreating { get; private set; }
    public bool Shooting { get; private set; }

    /// <summary>Hits landed by the blind fire in this episode.</summary>
    public int BlindHits { get; private set; }
    public int Retreats { get; private set; }

    /// <summary>The shooter's side in the current episode (-1 left, +1 right, 0 unknown).</summary>
    public int ShooterSide => _dir;

    public FireDecision Tick(in FireInputs i)
    {
        _now++;
        if (i.HitLanded && !Shooting)
        {
            bool wasRetreating = Retreating;
            Reset();
            return new FireDecision(FireAction.None, 0, RetreatEnded: wasRetreating);
        }
        if (i.HitLanded)
        {
            _lastLanded = _now;
            BlindHits++;
            _hits.Clear(); // answered: a later episode needs new hits
        }
        if (i.RangedHit)
        {
            _hits.Enqueue(_now);
            _lastRanged = _now;
            if (i.FromDir != 0) _dir = i.FromDir;
        }
        while (_hits.Count > 0 && _now - _hits.Peek() > WindowTicks) _hits.Dequeue();

        bool alert = false;
        if (!Active)
        {
            if (_hits.Count < HitsToReact) return default;
            Active = alert = true;
        }

        if (Lighting)
        {
            if (!i.LightDone && _now - _lightStart < LightTimeoutTicks) return new FireDecision(FireAction.Light, _dir, alert);
            Lighting = false;
            _lightEnded = _now;
        }

        if (Retreating)
        {
            bool far = Math.Abs(i.X - _retreatFromX) >= RetreatTiles;
            if (far || i.RetreatBlocked || _now - _retreatStart >= RetreatMaxTicks)
            {
                Retreating = false;
                _shootFailed = false; // a new spot, a new angle: blind fire may try again on the next hit
                return new FireDecision(FireAction.None, 0, alert, RetreatEnded: true);
            }
            return new FireDecision(FireAction.Retreat, _retreatDir, alert);
        }

        bool retreatNow = false;
        if (Shooting)
        {
            long since = Math.Max(_lastRanged, _lastLanded);
            if (i.Targeting || _now - since >= ShootQuietTicks) Shooting = false;
            else if (_now - Math.Max(_shootStart, _lastLanded) >= ShootNoHitTicks)
            {
                Shooting = false;
                _shootFailed = retreatNow = true;
            }
            else return new FireDecision(FireAction.Shoot, _dir, alert);
        }

        if (_now - _lastRanged >= QuietEndTicks)
        {
            Reset();
            return default;
        }

        if (!_lit && !i.Targeting && i.CanLight && _dir != 0)
        {
            _lit = Lighting = true;
            _lightStart = _now;
            return new FireDecision(FireAction.Light, _dir, alert);
        }

        // Retreat on a hit that comes after the episode's start (the alert hit itself only lights, if it can), or on
        // the alert hit when there is nothing to light with. While auto-defend shoots, give it a moment first.
        bool hitNow = i.RangedHit && (!alert || !_lit);
        if (hitNow && !i.Targeting && i.CanShoot && !_shootFailed && _dir != 0)
        {
            Shooting = true;
            _shootStart = _now;
            return new FireDecision(FireAction.Shoot, _dir, alert);
        }
        bool defendGrace = i.Targeting && _now - Math.Max(_lightEnded, _hits.Count > 0 ? _hits.Peek() : _now) < DefendGraceTicks;
        if ((hitNow || retreatNow) && !defendGrace && _dir != 0 && Retreats < MaxRetreats)
        {
            Retreating = true;
            Retreats++;
            _retreatDir = -_dir;
            _retreatFromX = i.X;
            _retreatStart = _now;
            return new FireDecision(FireAction.Retreat, _retreatDir, alert, RetreatStarted: true);
        }
        return new FireDecision(FireAction.None, 0, alert);
    }

    public void Reset()
    {
        _hits.Clear();
        _lastRanged = _lightEnded = _lastLanded = Never;
        _dir = _retreatDir = 0;
        _lit = Active = Lighting = Retreating = Shooting = _shootFailed = false;
        Retreats = BlindHits = 0;
    }
}
