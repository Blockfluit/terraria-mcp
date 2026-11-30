namespace LlmPlayer.Core.Combat;

/// <summary>Why the burn reflex moves.</summary>
public enum BurnCause { None, HotBlock, Lava, OnFire }

/// <param name="Burning">The Burning debuff is on (touching Hellstone / Meteorite without fire-block immunity).</param>
/// <param name="HotTouch">The body, standing, touches a hot block right now (floor, wall or ceiling).</param>
/// <param name="InLava">The body is in lava without lava immunity (80 damage a touch, then On Fire!).</param>
/// <param name="OnFire">The On Fire! debuff is on (4 life a second for 7 s after lava; water puts it out).</param>
/// <param name="WaterNear">A water stand is known within a few tiles (<see cref="BurnReflex.WaterTiles"/>).</param>
/// <param name="WalkRunning">The escape walk the reflex started is still running.</param>
/// <param name="WalkOk">The escape walk ended on its goal (only read on the tick <paramref name="WalkRunning"/> turns
/// false).</param>
public readonly record struct BurnInputs(bool Burning, bool HotTouch, bool InLava, bool OnFire, bool WaterNear,
    bool WalkRunning = false, bool WalkOk = false);

/// <param name="Own">The reflex owns the controls this tick (the task is paused).</param>
/// <param name="Start">Start an escape walk this tick for <paramref name="Cause"/> (to water for
/// <see cref="BurnCause.OnFire"/>, else to the nearest safe stand).</param>
/// <param name="Ended">The episode ended this tick (<paramref name="Ok"/>: on a safe stand).</param>
/// <param name="GaveUp">This tick the reflex gave up for a while after <see cref="BurnReflex.MaxTries"/> walks that
/// failed in a row: report it (the LLM must act: Obsidian Skin, blocks to stand on, a Recall).</param>
public readonly record struct BurnDecision(bool Own, bool Start = false, BurnCause Cause = BurnCause.None, bool Ended = false,
    bool Ok = false, bool GaveUp = false);

/// <summary>
/// The burn reflex's decision: when the player burns, step off at once. Instance 0 died "Burnt to a crisp" in a
/// Hellstone pit (400 life in about 25 s) while nothing reacted to the Burning debuff: 30 life a second for as long as
/// the body touches Hellstone or Meteorite (wiki "Burning"), plus 80 a touch of the lava every mined Hellstone tile
/// leaves (wiki "Hellstone", "Lava").
/// <list type="bullet">
/// <item>It fires when Burning is on (vanilla puts it on at the real touch: the hitbox test alone, with its pixel of slack,
/// fired while walking past a Hellstone Brick beside the bridge in instance 0; the box touch only bypasses the linger
/// below), or the body is in lava without immunity:
/// a walk to the nearest stand that touches nothing hot and isn't over lava; the task is paused meanwhile.</item>
/// <item>On Fire! alone (no contact any more) only moves when water is within <see cref="WaterTiles"/>: 4 life a
/// second for 7 s isn't worth a long walk.</item>
/// <item>It never holds the controls for long: a walk runs at most <see cref="MaxTicks"/>; after one that failed (no
/// safe stand, no way) the next try waits <see cref="RetryTicks"/>, and after <see cref="MaxTries"/> failures in a row
/// it gives up for <see cref="GiveUpTicks"/> (the task or the LLM gets the controls back; reported once).</item>
/// <item>Burning lingers a moment after the contact ends: for <see cref="LingerTicks"/> after a walk that reached its
/// stand the debuff alone doesn't start another one.</item>
/// </list>
/// Precedence is <see cref="ReflexArbiter"/>'s: surfacing first, then this, then the rim back-off and the fight.
/// </summary>
public sealed class BurnReflex
{
    public const int MaxTicks = 5 * 60;
    public const int RetryTicks = 45;
    public const int MaxTries = 3;
    public const int GiveUpTicks = 10 * 60;
    public const int LingerTicks = 45;
    /// <summary>How far (tiles) water is worth walking to with On Fire!.</summary>
    public const int WaterTiles = 6;

    private bool _active;
    private int _ticks, _wait, _fails, _linger;
    private bool _doused;

    public bool Active => _active;
    public BurnCause Cause { get; private set; }

    public BurnDecision Tick(in BurnInputs i)
    {
        if (_active)
        {
            if (i.WalkRunning && ++_ticks <= MaxTicks) return new BurnDecision(true, Cause: Cause);
            // The walk ended (or ran too long): hand back.
            bool ok = !i.WalkRunning && i.WalkOk;
            _active = false;
            var cause = Cause;
            Cause = BurnCause.None;
            if (ok)
            {
                _fails = 0;
                _linger = LingerTicks;
                if (cause == BurnCause.OnFire) _doused = true;
                return new BurnDecision(false, Cause: cause, Ended: true, Ok: true);
            }
            _fails++;
            bool gaveUp = _fails >= MaxTries;
            _wait = gaveUp ? GiveUpTicks : RetryTicks;
            if (gaveUp) _fails = 0;
            return new BurnDecision(false, Cause: cause, Ended: true, Ok: false, GaveUp: gaveUp);
        }
        if (_linger > 0) _linger--;
        if (_wait > 0) _wait--;
        if (!i.OnFire) _doused = false;
        var want = i.InLava ? BurnCause.Lava
            : i.Burning && (i.HotTouch || _linger == 0) ? BurnCause.HotBlock
            : i.OnFire && i.WaterNear && !_doused ? BurnCause.OnFire
            : BurnCause.None;
        if (want == BurnCause.None)
        {
            // Nothing burns any more: a later contact is a new episode.
            if (!i.Burning && !i.OnFire) _fails = 0;
            return default;
        }
        if (_wait > 0) return default;
        _active = true;
        _ticks = 0;
        Cause = want;
        return new BurnDecision(true, Start: true, Cause: want);
    }

    /// <summary>The walk couldn't even start (no safe stand in reach, no route): counts as a failed try.</summary>
    public BurnDecision NoWay()
    {
        if (!_active) return default;
        return Tick(new BurnInputs(false, false, false, false, false, WalkRunning: false, WalkOk: false));
    }

    /// <summary>The walk isn't started now for a reason that isn't a failure (a fight goes on and no cold stand is
    /// close): the episode ends without counting a try, and the next look is after <paramref name="ticks"/>.</summary>
    public void Defer(int ticks)
    {
        _active = false;
        Cause = BurnCause.None;
        _wait = ticks;
    }

    public void Reset()
    {
        _active = _doused = false;
        _ticks = _wait = _fails = _linger = 0;
        Cause = BurnCause.None;
    }
}
