namespace LlmPlayer.Core.Combat;

/// <param name="Engaged">Auto-defend would hold the controls this tick (a target in reach, a hostile within
/// <see cref="ThreatRules.DangerTiles"/>, or a rim alert), before this guard.</param>
/// <param name="TaskPaused">A task is running that the defence pauses (phase Defendable). Idle/wait is never released:
/// there is nothing to resume.</param>
/// <param name="Nearest">Distance (tiles) to the nearest visible hostile that could reach the player (line of sight,
/// or it passes through blocks), +∞ if none: Eaters of Souls bobbing against a shelter roof come and go by 2 tiles
/// every second without ever getting in, so they must not count.</param>
/// <param name="HitLanded">The player hit an NPC this tick (any weapon, any projectile).</param>
/// <param name="Hurt">The player took a contact hit this tick. Projectile hits don't count: a shooter the defence can't
/// hit kept it standing in the line of fire; <see cref="UnderFire"/> answers those.</param>
/// <param name="Target">The defence has a target this tick: a hostile that can reach the player
/// (<see cref="Reachability"/>) in the weapon's reach / range with the hit getting through. Fighting it is never a
/// stall, even while the shots miss (seen in game: pick_up_items went on collecting while zombies and goblin archers
/// attacked and nothing fought back).</param>
/// <param name="HurtRecently">A hostile that can reach the player hurt it by contact within
/// <see cref="ThreatRules.ReachContactTicks"/>.</param>
public readonly record struct StallInputs(bool Engaged, bool TaskPaused, float Nearest, bool HitLanded, bool Hurt,
    bool Target = false, bool HurtRecently = false);

/// <param name="Suppress">Don't let auto-defend take (or keep) the controls this tick: the task runs.</param>
/// <param name="Released">This tick the guard released the task (once per stall; see <see cref="DefendStall.FirstRelease"/>).</param>
/// <param name="Reengaged">This tick a released stall ended because a threat closed in / landed a hit.</param>
public readonly record struct StallDecision(bool Suppress, bool Released, bool Reengaged);

/// <summary>
/// Keeps a defence that can't do anything from pausing a task forever. Seen in game: after a night in a
/// <c>shelter {mode:"hole"}</c>, five Eaters of Souls hovered 4-6 tiles above the roof; the bow had no line of sight,
/// the sword no reach, but "a hostile within <see cref="ThreatRules.DangerTiles"/>" kept auto-defend on and explore
/// stayed paused for a whole in-game day.
/// <para>While the defence is engaged and pauses a task, a tick is <i>useful</i> when the player landed a hit, took a
/// hit, a hostile that could reach it is within <see cref="ImminentTiles"/> (contact is near), or the nearest such hostile came at least
/// <see cref="CloseInTiles"/> closer than it was at the last useful tick (a hostile bobbing about at the same distance is not closing in). After
/// <see cref="StallTicks"/> engaged ticks without a useful one the guard releases the task (<see cref="StallDecision.Suppress"/>):
/// it runs (digs out, walks on) while the hostiles stay where they are; the next useful tick re-engages the defence
/// and the count starts over. The episode (and with it <see cref="FirstRelease"/>) ends once the defence has not
/// been engaged for <see cref="EpisodeEndTicks"/>.</para>
/// </summary>
public sealed class DefendStall
{
    public const int StallTicks = 4 * 60;
    public const float ImminentTiles = 2.5f;
    public const float CloseInTiles = 1f;
    public const int EpisodeEndTicks = 60;

    private int _stalled, _calm;
    private float _closest = float.PositiveInfinity;

    /// <summary>The task is released (the defence stays off until a threat closes in).</summary>
    public bool Released { get; private set; }

    /// <summary>True on the first release of an episode: report it to the LLM once, not every cycle.</summary>
    public bool FirstRelease { get; private set; }

    /// <summary>Releases in the current episode.</summary>
    public int Releases { get; private set; }

    /// <summary>Engaged ticks without a useful one so far.</summary>
    public int StalledTicks => _stalled;

    public StallDecision Tick(in StallInputs i)
    {
        FirstRelease = false;
        if (!i.Engaged || !i.TaskPaused)
        {
            if (++_calm >= EpisodeEndTicks || !i.TaskPaused) Reset();
            return default;
        }
        _calm = 0;
        bool useful = i.HitLanded || i.Hurt || i.Target || i.HurtRecently || i.Nearest <= ImminentTiles
            || (!float.IsPositiveInfinity(i.Nearest) && (float.IsPositiveInfinity(_closest) || i.Nearest <= _closest - CloseInTiles));
        if (useful)
        {
            bool reengaged = Released;
            Released = false;
            _stalled = 0;
            _closest = i.Nearest;
            return new StallDecision(false, false, reengaged);
        }
        if (Released) return new StallDecision(true, false, false);
        if (++_stalled < StallTicks) return default;
        Released = true;
        Releases++;
        FirstRelease = Releases == 1;
        return new StallDecision(true, true, false);
    }

    public void Reset()
    {
        _stalled = _calm = 0;
        _closest = float.PositiveInfinity;
        Released = FirstRelease = false;
        Releases = 0;
    }
}
