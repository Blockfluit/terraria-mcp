namespace LlmPlayer.Core.Combat;

/// <summary>What the running task allows reflexes to do (see <see cref="TaskPhases"/> for which task is which).
/// Idle = no task, or a task that only waits; Defendable = a task auto-defend may pause (moving, exploring, walking
/// to an NPC, gathering, placing, picking up, waiting to switch items): it is not ticked while the defence runs and
/// resumes afterwards; Busy = a task that keeps the controls (attack, or a one-shot item use already pressed).</summary>
public enum TaskPhase { Idle, Defendable, Busy }

/// <param name="ThreatInReach">A visible attackable NPC is within the current weapon's reach (and, for ranged
/// weapons, in line of sight), or touched the player within the last second and is just outside reach.</param>
/// <param name="UsingItem">The player is mid-use (itemAnimation or itemTime &gt; 0). Ending a defence waits for the
/// use to finish (at most <see cref="ReflexArbiter.MaxReleaseWaitTicks"/>) so the held item isn't swapped back
/// mid-swing.</param>
/// <param name="HeadInLiquid">The player's head is in water/honey (vanilla's drown check).</param>
/// <param name="Breath">Player.breath; with <paramref name="BreathMax"/> 0 (unknown) surfacing never fires.</param>
/// <param name="WaterBreathing">The player can't drown (gills, merfolk…): never surface.</param>
/// <param name="Trapped">The head is in liquid and no known air can be swum or waded to from here
/// (<see cref="Nav.SurfaceDirection"/> found none): getting out means building or digging, which takes longer, so
/// surfacing starts earlier (<see cref="ReflexArbiter.TrappedSurfaceBelow"/>).</param>
/// <param name="Escaping">Surfacing is walking out of the water (building/digging, <see cref="Nav.AirEscape"/>): it
/// doesn't end at <see cref="ReflexArbiter.SurfaceResumeAt"/> while that walk runs (a breath taken half-way up a
/// pillar would hand back and sink the player again).</param>
/// <param name="StartWet">A task just started (or none runs) while the head is in liquid: surface first, whatever
/// the breath (seen in play: move_to started at a flooded pool's edge and the player drowned on the way).</param>
/// <param name="Burn">The burn reflex (<see cref="BurnReflex"/>) wants the controls: the player burns (touching
/// Hellstone / Meteorite, or in lava) and a walk to a safe stand runs.</param>
/// <param name="Emergency">The emergency item (set_reflexes emergency_item) is being used: it keeps the controls until
/// the use is over, over every other reflex.</param>
/// <param name="UrgentOnly">A short task that must not be paused for air (use_item: the Magic Mirror out of a lake)
/// runs: surfacing only below <see cref="ReflexArbiter.UrgentBelow"/>, and a running surfacing hands back to it.</param>
/// <param name="NoTask">No task runs (idle, or a wait): surfacing never hands back on a steady breath and never relaxes (there is
/// nobody to hand the controls to; the player would only sink back).</param>
/// <param name="Standing">The player stands on something (not jumping, falling or sinking). Surfacing only hands back
/// standing with the head out: at the top of a water jump the player sinks straight back in.</param>
/// <param name="AirAhead">The task's own path reaches air within what the breath left covers
/// (<see cref="Nav.BreathMath.CoversAhead"/>): surfacing doesn't start (neither at a task start nor trapped nor low), the
/// task swims on.</param>
/// <param name="HitInLiquid">The head is in liquid and an NPC hurt the player by contact just now: get out to air at
/// once, whatever the breath (surfacing fires back on the way). Seen in play (instance 0, 2026-12-07): a Hallowed Mimic
/// pinned the player in a pool's corner under a rock lip; auto-defend fought on from the bottom (slow, every dodge
/// still hit) while the breath ran down, surfacing came at 45 % "no way to swim up", and the Mimic killed it.</param>
public readonly record struct ReflexInputs(
    TaskPhase Task, bool AutoDefend, bool ThreatInReach, int Life, int LifeMax, float HealThreshold, bool PotionSick,
    bool HasHealingPotion, bool UsingItem = false,
    bool HeadInLiquid = false, int Breath = 0, int BreathMax = 0, bool WaterBreathing = false, bool Trapped = false,
    bool Escaping = false, bool StartWet = false, bool Standing = true, bool Burn = false, bool Emergency = false,
    bool UrgentOnly = false, bool NoTask = false, bool AirAhead = false, bool HitInLiquid = false);

/// <param name="QuickHeal">Call Player.QuickHeal this tick (uses no controls).</param>
/// <param name="Defend">Auto-defend owns the controls this tick: the task is not ticked (paused, not cancelled).</param>
/// <param name="Surface">Surfacing owns the controls this tick (swim up for air); the task is paused. Never together
/// with Defend.</param>
public readonly record struct ReflexDecision(bool QuickHeal, bool Defend, bool DefendStarted, bool DefendEnded,
    bool Surface = false, bool SurfaceStarted = false, bool SurfaceEnded = false, bool Burn = false, bool Emergency = false)
{
    /// <summary>A reflex owns the controls: don't tick the task.</summary>
    public bool OwnsControls => Defend || Surface || Burn || Emergency;
}

/// <summary>
/// Per-tick reflex decisions while the AI drives. Precedence, so the reflexes and the task never both write the
/// controls in one tick:
/// <list type="number">
/// <item>Surfacing first, over everything (also attack and other Busy tasks): the head is in liquid, the player can't
/// breathe there and breath is below <see cref="SurfaceBelow"/> of the maximum (<see cref="TrappedSurfaceBelow"/> when
/// no swim/wade way to air is known: the way out is built or dug), or at once when a task starts (or the player is
/// idle) with the head in liquid (<see cref="ReflexInputs.StartWet"/>). It keeps the controls until breath is
/// back to <see cref="SurfaceResumeAt"/> (it refills only with the head out, 3 per tick) with the player standing and
/// the head out (or for <see cref="MaxHoldTicks"/> after the breath came back, whatever the stand), or water
/// breathing starts, then hands back and the paused task resumes. A running defence ends when surfacing starts.</item>
/// <item>The burn reflex next (<see cref="BurnReflex"/>, <see cref="ReflexInputs.Burn"/>), over every task and over the
/// defence: burning (Hellstone / Meteorite under or against the body, lava) costs 30 life a second, more than any
/// fight nearby; a running defence ends when it starts. The emergency item (<see cref="ReflexInputs.Emergency"/>) is
/// above all of them while its use runs: it is the LLM's own way out.</item>
/// <item>Quick-heal, at any time (also during Busy tasks, defending and surfacing): below
/// <c>HealThreshold × LifeMax</c>, no Potion Sickness and a healing potion in the inventory. It is a direct game call
/// (the quick-heal hotkey's action), not a control, so it conflicts with nothing. Retried at most every
/// <see cref="HealRetryTicks"/>. Not after a respawn until life drops once: vanilla respawns at half life (at least 100), so a
/// threshold above that drank a potion (and took Potion Sickness) at every respawn in town.</item>
/// <item>Auto-defend owns the controls when enabled, the task phase is Idle or Defendable (idle, moving, gathering,
/// placing, picking up, …), and a threat is in reach. It keeps them until no threat has been in reach for
/// <see cref="ReleaseGraceTicks"/> (so a slime bouncing in and out doesn't flip control every tick) and the current
/// item use has finished, then hands back and the paused task resumes where it left off.</item>
/// <item>A Busy task (attack, a pressed one-shot item use) always keeps the controls; switching to one ends a defence
/// immediately.</item>
/// <item>Otherwise the task (if any) writes the controls.</item>
/// </list>
/// </summary>
public sealed class ReflexArbiter
{
    public const int ReleaseGraceTicks = 20;
    public const int HealRetryTicks = 30;
    /// <summary>After the grace period, wait at most this long for the defender's swing to end before handing back.</summary>
    public const int MaxReleaseWaitTicks = 60;
    /// <summary>Start surfacing below this fraction of breathMax (vanilla: ~10 s of air left).</summary>
    public const float SurfaceBelow = 0.45f;
    /// <summary>Start surfacing below this fraction when <see cref="ReflexInputs.Trapped"/> (no swim/wade way to air:
    /// building or digging out needs the time).</summary>
    public const float TrappedSurfaceBelow = 0.8f;
    /// <summary>Hand back once breath is at least this fraction of breathMax.</summary>
    public const float SurfaceResumeAt = 0.9f;
    /// <summary>With the breath back, hand back after this long even without a dry stand (nowhere to stand found: the
    /// task gets the controls again rather than the reflex holding them for ever; it fires again when needed).</summary>
    public const int MaxHoldTicks = 600;

    /// <summary>Surfacing hands back after <see cref="SteadyWindows"/> windows of this many ticks in which the breath
    /// reached <see cref="SurfaceResumeAt"/> and never fell under <see cref="SteadyMin"/> (no escape walk running).</summary>
    public const int SteadyWindowTicks = 180;
    public const int SteadyWindows = 2;
    public const float SteadyMin = 0.55f;
    /// <summary>While <see cref="Relaxed"/> and trapped: surfacing starts below this fraction (under the ~77 % a jump's
    /// dip reaches in a lake, above <see cref="SurfaceBelow"/> so a trapped body still has the breath to get out).</summary>
    public const float RelaxedTrappedBelow = 0.65f;
    /// <summary>With <see cref="ReflexInputs.UrgentOnly"/>: surfacing only below this fraction of breathMax.</summary>
    public const float UrgentBelow = 0.15f;
    /// <summary>Head out of liquid this long: <see cref="Relaxed"/> ends.</summary>
    public const int DryResetTicks = 120;

    private int _breathBackTicks, _fullBreathTicks, _window, _windowMin = int.MaxValue, _windowMax, _steadyWindows, _dryTicks;

    /// <summary>The last surfacing handed back without the head out on a stand (it couldn't do better than the task):
    /// until the head is out of liquid for <see cref="DryResetTicks"/>, surfacing starts only below
    /// <see cref="RelaxedTrappedBelow"/> when trapped (else <see cref="SurfaceBelow"/>), never just because a task started.</summary>
    public bool Relaxed { get; private set; }

    private int _noThreatTicks;
    private int _releaseWait;
    private int _healCooldown;
    private bool _respawnHold;
    private int _lastLife;

    public bool Defending { get; private set; }
    public bool Surfacing { get; private set; }

    public ReflexDecision Tick(in ReflexInputs i)
    {
        bool heal = false;
        if (_healCooldown > 0) _healCooldown--;
        // Dead (life 0) -> hold healing after the respawn until real damage is taken.
        if (i.Life <= 0) _respawnHold = true;
        else if (i.Life < _lastLife) _respawnHold = false;
        _lastLife = i.Life;
        if (_healCooldown == 0 && !_respawnHold && i.Life > 0 && i.Life < i.HealThreshold * i.LifeMax && !i.PotionSick && i.HasHealingPotion)
        {
            heal = true;
            _healCooldown = HealRetryTicks;
        }

        bool surfaceStarted = false, surfaceEnded = false;
        bool canDrown = i.BreathMax > 0 && !i.WaterBreathing;
        if (!i.HeadInLiquid) _dryTicks++;
        else _dryTicks = 0;
        if (_dryTicks > DryResetTicks) Relaxed = false; // out of the water for good: the next dive starts afresh
        // A short item use (the Magic Mirror out of the water) is only interrupted when the breath is nearly gone.
        bool urgentOnly = i.UrgentOnly && i.Breath >= UrgentBelow * i.BreathMax;
        // After a surfacing that couldn't get the body out (steady breath, no stand: Relaxed) the task keeps the
        // controls until the breath is really low: no early (trapped / task-start) take-over every few seconds.
        // Idle (no task to hand back to): the reflex is the only one steering, so it never relaxes.
        bool relaxed = Relaxed && !i.NoTask;
        float startBelow = urgentOnly ? UrgentBelow : relaxed ? (i.Trapped ? RelaxedTrappedBelow : SurfaceBelow)
            : i.Trapped ? TrappedSurfaceBelow : SurfaceBelow;
        if (!Surfacing && canDrown && i.HeadInLiquid
            && ((i.HitInLiquid && !urgentOnly)
                || (!i.AirAhead && ((i.StartWet && !relaxed && !urgentOnly) || i.Breath < startBelow * i.BreathMax))))
        {
            Surfacing = surfaceStarted = true;
            _breathBackTicks = _fullBreathTicks = 0;
            _window = 0;
            _windowMin = int.MaxValue;
            _windowMax = 0;
            _steadyWindows = 0;
        }
        else if (Surfacing && urgentOnly)
        {
            Surfacing = false;
            surfaceEnded = true;
        }
        else if (Surfacing)
        {
            // Steady breath (the head comes out regularly and refills it, it never gets low) but no stand to hand back
            // on: the task can do as well as the reflex here, hand back. Seen in play (fixture jungle_lake_real): a
            // non-swimmer in a deep jungle lake kept its breath at 181-200 of 200 by jumping, the walk out was
            // unreachable, and surfacing paused every task for minutes (the hold limits reset whenever a jump's dip
            // took the breath under 90 %).
            _windowMin = Math.Min(_windowMin, i.Breath);
            _windowMax = Math.Max(_windowMax, i.Breath);
            if (++_window >= SteadyWindowTicks)
            {
                bool steady = _windowMax >= SurfaceResumeAt * i.BreathMax && _windowMin >= SteadyMin * i.BreathMax;
                _steadyWindows = steady && !i.Escaping && !i.NoTask ? _steadyWindows + 1 : 0;
                _window = 0;
                _windowMin = int.MaxValue;
                _windowMax = 0;
            }
            bool breathBack = i.Breath >= SurfaceResumeAt * i.BreathMax && !i.Escaping;
            _breathBackTicks = breathBack ? _breathBackTicks + 1 : 0;
            // The breath stays up though no dry stand is reached and walks out keep starting (and failing): hand back
            // after a while all the same; the task gets the controls and surfacing fires again when the breath is low.
            // Seen in the engine (lake floor under a sealed row, nothing to build with): jumps to the surface kept the
            // breath up, every walk out failed, and surfacing held the controls for good (a wait never ended).
            _fullBreathTicks = i.Breath >= SurfaceResumeAt * i.BreathMax ? _fullBreathTicks + 1 : 0;
            bool clean = breathBack && !i.HeadInLiquid && i.Standing;
            if (!canDrown || clean || (breathBack && _breathBackTicks > MaxHoldTicks)
                || _fullBreathTicks > 2 * MaxHoldTicks || _steadyWindows >= SteadyWindows)
            {
                Surfacing = false;
                surfaceEnded = true;
                Relaxed = canDrown && !clean;
            }
        }

        bool started = false, ended = false;
        // Survival order: the emergency item (the LLM's own way out), then air, then fire, then the rim and the fight.
        bool emergency = i.Emergency;
        bool surface = Surfacing && !emergency;
        bool burn = i.Burn && !Surfacing && !emergency;
        bool allowed = i.AutoDefend && i.Task != TaskPhase.Busy && !Surfacing && !burn && !emergency;
        if (!allowed)
        {
            ended = Defending;
            StopDefending();
        }
        else if (i.ThreatInReach)
        {
            started = !Defending;
            Defending = true;
            _noThreatTicks = 0;
            _releaseWait = 0;
        }
        else if (Defending)
        {
            if (_noThreatTicks < ReleaseGraceTicks) _noThreatTicks++;
            if (_noThreatTicks >= ReleaseGraceTicks)
            {
                if (i.UsingItem && _releaseWait < MaxReleaseWaitTicks) _releaseWait++;
                else
                {
                    StopDefending();
                    ended = true;
                }
            }
        }

        return new ReflexDecision(heal, Defending, started, ended, surface, surfaceStarted, surfaceEnded, burn, emergency);
    }

    /// <summary>Forget everything (driver change, world unload). No DefendEnded / SurfaceEnded is reported.</summary>
    public void Reset()
    {
        StopDefending();
        Surfacing = false;
        Relaxed = false;
        _breathBackTicks = 0;
        _healCooldown = 0;
    }

    /// <summary>End a running defence now (the emergency item takes the hand): true when one ran. No DefendEnded is
    /// reported for it later; the caller ends it.</summary>
    public bool StopDefense()
    {
        bool was = Defending;
        StopDefending();
        return was;
    }

    private void StopDefending()
    {
        Defending = false;
        _noThreatTicks = 0;
        _releaseWait = 0;
    }
}
