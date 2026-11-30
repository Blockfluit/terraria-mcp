namespace LlmPlayer.Core.Nav;

public enum FallRescueWay { None, Rope, Hook }

/// <param name="Airborne">The body is in the air (not standing, not hanging on a rope).</param>
/// <param name="FatalFall">The fall under way ends fatally or in lava.</param>
/// <param name="RopeCatchable">A known rope is in or beside the fall line (<see cref="RopeCatch.Column"/>).</param>
/// <param name="HookBusy">A hook of the player's is latched or flying, or the hook rescue is past its first throw.</param>
/// <param name="InLava">The body is in lava (only the hook gets it out).</param>
public readonly record struct FallRescueInputs(bool Airborne, bool FatalFall, bool RopeCatchable, bool HookBusy, bool InLava);

/// <summary>
/// One decision for the two fall rescues (the rope catch and the grappling-hook rescue), so they never take turns.
/// Seen in play at the top of a roped shaft: the hook pulled the body back to the wall, it fell again past the rope, the
/// rope catch steered to the rope, the hook fired again … and move_to looped there.
/// <list type="bullet">
/// <item>A hook that is latched or flying owns the rescue until it is released: no steering to a rope meanwhile.</item>
/// <item>Else a fatal fall past a catchable rope is the rope's: catch it, the hook stays in (grabbing a rope ends the
/// fall at any speed, and the rope is where the walk wanted to be).</item>
/// <item>Else (no rope to catch, or in lava) the hook.</item>
/// <item>Hysteresis: the way chosen is kept for the whole time in the air, and for <see cref="HoldTicks"/> after it
/// ended; the other way gets a turn only when the kept one can't act for <see cref="SwitchTicks"/> in a row (the rope
/// drifted out of reach; the hook found nothing and is idle).</item>
/// </list>
/// Pure: per-tick inputs in, the way out.
/// </summary>
public sealed class FallRescueChoice
{
    public const int HoldTicks = 90, SwitchTicks = 20;

    private FallRescueWay _kept;
    private int _sinceActive, _cantAct;

    /// <summary>The way that may act this tick (None: no rescue wanted).</summary>
    public FallRescueWay Decide(in FallRescueInputs i)
    {
        bool want = i.InLava || (i.Airborne && i.FatalFall) || i.HookBusy;
        if (!want)
        {
            // On the ground / on the rope again: the kept way fades after a while.
            if (_kept != FallRescueWay.None && ++_sinceActive > HoldTicks) Reset();
            return FallRescueWay.None;
        }
        _sinceActive = 0;
        // A hook in the air or latched, and lava: the hook's, whatever was kept.
        if (i.HookBusy || i.InLava)
        {
            _kept = FallRescueWay.Hook;
            _cantAct = 0;
            return _kept;
        }
        var fresh = i.RopeCatchable ? FallRescueWay.Rope : FallRescueWay.Hook;
        if (_kept == FallRescueWay.None) _kept = fresh;
        else if (_kept != fresh)
        {
            // The kept way can't act right now (Rope kept: the rope is out of reach; Hook kept: it is idle and a rope
            // came into reach): switch only when that lasts.
            if (++_cantAct >= SwitchTicks)
            {
                _kept = fresh;
                _cantAct = 0;
            }
        }
        else _cantAct = 0;
        return _kept;
    }

    public FallRescueWay Kept => _kept;

    public void Reset()
    {
        _kept = FallRescueWay.None;
        _sinceActive = _cantAct = 0;
    }
}
