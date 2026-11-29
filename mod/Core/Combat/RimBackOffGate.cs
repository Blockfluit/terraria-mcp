namespace LlmPlayer.Core.Combat;

/// <param name="WantDir">Which way <see cref="RimGuard.BackOffDir"/> says to walk off a rim this tick (0 = none: safe,
/// no hostile about, or nowhere to go).</param>
/// <param name="ThreatSide">The side (-1 / +1) of the hostile the defence fights (or the nearest one), 0 if none.</param>
/// <param name="ThreatClose">That hostile is within <see cref="RimBackOffGate.BlockTiles"/>: walking toward it walks
/// into its contact.</param>
/// <param name="Hurt">The player took a hit this tick (informational: a hit doesn't end a back-off).</param>
/// <param name="Critical">The drop is closer than <see cref="RimBackOffGate.CriticalTiles"/>: one braked knockback
/// reaches it, so the cooldown doesn't hold a back-off (it still never walks into a hostile close on that side).</param>
public readonly record struct RimGateInputs(int WantDir, int ThreatSide, bool ThreatClose, bool Hurt, bool Critical = false);

/// <param name="Dir">Walk this way off the rim this tick (0 = let the fight own the movement).</param>
/// <param name="Started">A back-off began this tick (report it).</param>
/// <param name="Aborted">A back-off was given up before safe floor (the hostile in the way, too long).</param>
public readonly record struct RimGateDecision(int Dir, bool Started, bool Aborted);

/// <summary>
/// Keeps the rim back-off (<see cref="RimGuard"/>) from fighting the defence. Seen in instance 0: a Nymph and a Giant
/// Shelly attacked at a lake edge; every hit's knockback put the player back near the edge, the back-off started
/// again ("rim_back_off edgeLeft 3" over and over) and walked it into the attackers, alternating with the defence
/// (28 engagements) until it died. Now a back-off runs once: it starts unless the hostile stands close on the side it
/// would walk to; it ends once the rim is safe (a later knockback back to the rim may start another), and is given up
/// (handing the movement to the fight, whose dodges still never go toward the edge) when the hostile gets close on that
/// side, the way flips or it has walked <see cref="MaxTicks"/>; after giving up, no new back-off for
/// <see cref="CooldownTicks"/> (hysteresis). Except right at the edge (<see cref="RimGateInputs.Critical"/>): there the
/// next hit throws the player over, so it walks off whenever the way is free, without a new report (seen in engine
/// bench 99-rim-edge-attackers-bench: knocked onto the rim, the attacker 4 tiles away, it stood there for the whole
/// cooldown and the next hit was a fall to death).
/// </summary>
public sealed class RimBackOffGate
{
    public const int MaxTicks = 90;
    public const int CooldownTicks = 240;
    public const float BlockTiles = 3f;

    /// <summary>Fewer floor tiles than this to the drop: a knockback braked in the air (a little over 2 tiles) reaches it.</summary>
    public const int CriticalTiles = 3;

    private bool _active, _quiet;
    private int _ticks, _cooldown, _dir;

    public bool Active => _active;

    public RimGateDecision Tick(in RimGateInputs i)
    {
        if (_active)
        {
            _ticks++;
            bool blocked = i.ThreatClose && i.ThreatSide == _dir;
            if (i.WantDir == 0)
            {
                // Safe floor reached: done; pushed back to the rim later, it may back off again.
                _active = false;
                return default;
            }
            // Walking into the attacker, or not getting anywhere: the fight takes over, and no new back-off for a while.
            // A hit alone doesn't end it: its knockback is what the back-off is there for (a chasm's Eaters of Souls).
            if (i.WantDir != _dir || blocked || _ticks > MaxTicks)
            {
                Stop();
                return new RimGateDecision(0, false, !_quiet);
            }
            return new RimGateDecision(_dir, false, false);
        }
        if (_cooldown > 0) _cooldown--;
        if (i.WantDir == 0 || (_cooldown > 0 && !i.Critical)) return default;
        if (i.ThreatClose && i.ThreatSide == i.WantDir) return default;
        // During the cooldown (right at the edge only): the same episode goes on, nothing new to report.
        _quiet = _cooldown > 0;
        _active = true;
        _ticks = 0;
        _dir = i.WantDir;
        return new RimGateDecision(_dir, !_quiet, false);
    }

    private void Stop()
    {
        _active = false;
        _cooldown = CooldownTicks;
    }

    public void Reset()
    {
        _active = _quiet = false;
        _ticks = _cooldown = _dir = 0;
    }
}
