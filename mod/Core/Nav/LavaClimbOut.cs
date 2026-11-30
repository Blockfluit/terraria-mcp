namespace LlmPlayer.Core.Nav;

/// <param name="InLava">The body is in lava.</param>
/// <param name="Immune">Lava immunity with time to spare (then the lava-immune escape walks out instead).</param>
/// <param name="OtherReflex">The hook rescue or the burn walk is acting (they come first).</param>
/// <param name="OnGround">Standing (velocity.Y == 0) on something.</param>
/// <param name="Vy">Vertical speed, tiles/tick (+ = down).</param>
/// <param name="BelowFeetPlaceable">The cell right under the feet (centre column) is empty air without liquid: a block
/// placed there is a stand out of the lava.</param>
/// <param name="HasBlock">A block or platform to place.</param>
/// <param name="Dir">Which way to swim: toward a dry stand nearby, or under a hook target so it comes in reach (0: stay).</param>
public readonly record struct LavaClimbInputs(bool InLava, bool Immune, bool OtherReflex, bool OnGround, float Vy,
    bool BelowFeetPlaceable, bool HasBlock, int Dir);

/// <param name="Active">The reflex owns the controls.</param>
/// <param name="Place">Place the block under the feet now.</param>
/// <param name="Done">Out of the lava, standing: the episode is over.</param>
public readonly record struct LavaClimbStep(bool Active, bool Jump, int Dir, bool Place, bool Done = false);

/// <summary>
/// In lava without immunity and nothing else getting the body out (no hook, or nothing in its reach; no dry stand the
/// burn walk can reach): swim up with jump pulses (a body left alone sinks to the bottom of the pool, out of every
/// reach: engine scenario 140-lava-bridge-fall-pit, the instance-0 death "Bot likes to play in magma": knocked off the
/// Wall of Flesh bridge into a pool 16 rows below, it sank and took 5 lava touches of 71), toward a dry stand or under
/// the bridge, and at the top of a jump out of the lava place a block under the feet: a stand over the lava (vanilla
/// places no block into lava, but into the air right above it). Never fights from the lava: while active it owns the
/// controls. Pure: per-tick inputs in, controls out.
/// </summary>
public sealed class LavaClimbOut
{
    /// <summary>Jump is held this many ticks, then released for one (a new jump in liquid needs a fresh press).</summary>
    public const int PulseTicks = 12;
    /// <summary>After leaving the lava, the reflex keeps the controls this long to land (on the placed block).</summary>
    public const int TailTicks = 45;
    /// <summary>A dry stand this many rows above the feet at most counts as a shore to head for (a jump off a pool's
    /// bottom rises about 6 rows in lava, seen in the engine).</summary>
    public const int ReachRows = 7;

    private int _tick, _tail;
    public bool Active { get; private set; }
    /// <summary>Episodes started / blocks placed since the game started.</summary>
    public int Started { get; private set; }

    public LavaClimbStep Tick(in LavaClimbInputs i)
    {
        if (i.Immune || i.OtherReflex)
        {
            Reset();
            return default;
        }
        if (i.InLava)
        {
            if (!Active) Started++;
            Active = true;
            _tail = TailTicks;
        }
        else if (Active)
        {
            if (i.OnGround || --_tail <= 0)
            {
                bool ok = i.OnGround;
                Reset();
                return new LavaClimbStep(false, false, 0, false, Done: ok);
            }
        }
        else return default;
        _tick++;
        // Out of the lava at the top of a jump (rising slowly or falling back): the block goes under the feet.
        bool place = !i.InLava && i.HasBlock && i.BelowFeetPlaceable;
        bool jump = _tick % PulseTicks != 0;
        return new LavaClimbStep(true, jump && !place, i.Dir, place);
    }

    public void Reset()
    {
        Active = false;
        _tick = 0;
        _tail = 0;
    }
}
