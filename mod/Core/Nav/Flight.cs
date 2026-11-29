namespace LlmPlayer.Core.Nav;

/// <summary>
/// What the player's wings / rocket boots can do, in pixels and ticks. Measured in the engine (tModLoader 1.4.4,
/// test instance, <c>dev_controls</c> traces; docs/bosses/flight.md): every standard wing climbs the same way and
/// only the flight time and the horizontal speed differ.
/// <list type="bullet">
/// <item>Angel / Demon Wings 100 ticks, 6.25 px/tick in the air; Frozen 130, 6.75; Leaf 160, 7.5; Fledgling 25, no
/// speed bonus (3). Rocket / Spectre / Lightning boots worn with wings add 6 ticks per rocket unit (7 → +42).</item>
/// <item>Rocket boots without wings: 10 ticks per unit (70), and only after the jump key was released in the air
/// (holding it from the ground jump never lights them).</item>
/// </list>
/// </summary>
/// <param name="WingTicks">Flight ticks from a refill (wingTimeMax incl. the boots' bonus); 0 = no wings.</param>
/// <param name="RocketTicks">Rocket-only flight ticks (boots without wings), 0 otherwise.</param>
/// <param name="AirSpeed">Horizontal speed the player reaches in the air with wings (the larger of the wings' and the
/// boots' sprint speed); without wings the run speed.</param>
/// <param name="SprintSpeed">Run boots' top speed on the ground (accRunSpeed; = run speed without boots).</param>
/// <param name="SprintAccel">px/tick² beyond the run speed toward the sprint/air speed (measured 0.4 × runAcceleration).</param>
/// <param name="Glide">Wings: holding jump while falling with no flight time left glides (a third of gravity and
/// of the fall speed).</param>
public sealed record FlightStats(int WingTicks, int RocketTicks, float AirSpeed, float SprintSpeed, float SprintAccel,
    bool Glide)
{
    /// <summary>Climb speed cap: 1.5 × jumpSpeed (7.52 px/tick in vanilla).</summary>
    public const float MaxAscentFactor = 1.5f;

    /// <summary>Change of velocity.Y per flying tick (no gravity then): −<see cref="BaseLift"/>, then a further
    /// −<see cref="FallingLift"/> if still falling, or −<see cref="SlowLift"/> if rising slower than jumpSpeed/2 (net:
    /// falling −0.6, slow −0.2, fast −0.1).</summary>
    public const float BaseLift = 0.1f, FallingLift = 0.5f, SlowLift = 0.1f;

    public const int RocketTicksPerUnit = 10, RocketWingBonusPerUnit = 6;

    /// <summary>Sprint acceleration as a share of runAcceleration (measured: 0.0345 with 0.0864, 0.032 with 0.08).</summary>
    public const float SprintAccelFactor = 0.4f;

    public bool CanFly => WingTicks > 0 || RocketTicks > 0;
}

/// <summary>Flight resources left right now: wing ticks, rocket ticks, and whether the rockets are armed (the jump
/// key was released in the air since leaving the ground).</summary>
public readonly record struct FlightNow(float WingLeft, int RocketLeft, bool RocketArmed)
{
    public bool CanFly => WingLeft > 0f || (RocketLeft > 0 && RocketArmed);
}

/// <summary>The vertical state <see cref="FlightMath.StepVertical"/> advances: velocity.Y (px/tick), on the ground,
/// the jump's sustain left, flight time left, rockets armed, and whether the key was released since the last jump.</summary>
public struct FlightBody
{
    public float Vy, Wing;
    public int JumpLeft, Rocket;
    public bool OnGround, Armed, Released;

    public FlightBody(float vy, bool onGround, FlightNow now, int jumpLeft = 0, bool released = true)
    {
        Vy = vy;
        OnGround = onGround;
        Wing = now.WingLeft;
        Rocket = now.RocketLeft;
        Armed = now.RocketArmed;
        JumpLeft = onGround || vy >= 0f ? 0 : jumpLeft;
        Released = released;
    }

    /// <summary>Touch down: stop falling and refill the flight time (vanilla refills it while standing).</summary>
    public void Land(FlightStats f)
    {
        Vy = 0f;
        OnGround = true;
        Wing = f.WingTicks;
        Rocket = f.RocketTicks;
        Armed = false;
        JumpLeft = 0;
    }
}

/// <summary>The vertical flight rules, one tick at a time (px/tick, y down), written from the measured traces.</summary>
public static class FlightMath
{
    /// <summary>
    /// The next velocity.Y while airborne and not in a jump's sustain, with the jump key <paramref name="hold"/>.
    /// Flying (held, flight time left): <see cref="FlightStats.BaseLift"/> plus <see cref="FlightStats.FallingLift"/> /
    /// <see cref="FlightStats.SlowLift"/> up to the climb cap, one tick of wing time (else rocket time) used. Right
    /// after a held ground jump (<paramref name="afterJump"/>, velocity.Y = −jumpSpeed) the first flying tick gives −5.11.
    /// Held without time while falling
    /// with wings: glide. Otherwise plain gravity.
    /// </summary>
    /// <returns>Whether this tick flew.</returns>
    public static bool StepVy(ref float vy, bool hold, bool afterJump, ref float wingLeft, ref int rocketLeft, bool rocketArmed,
        FlightStats f, PlayerPhysics phys)
    {
        float js = phys.JumpSpeed;
        if (hold && (wingLeft > 0f || (rocketLeft > 0 && rocketArmed)))
        {
            if (wingLeft > 0f) wingLeft = Math.Max(0f, wingLeft - 1f);
            else rocketLeft--;
            // Measured: −0.1, then −0.5 more if still falling or −0.1 more if slower than jumpSpeed/2; no gravity.
            vy -= FlightStats.BaseLift;
            if (vy > 0f) vy -= FlightStats.FallingLift;
            else if (vy > -js / 2f) vy -= FlightStats.SlowLift;
            vy = Math.Max(vy, -js * FlightStats.MaxAscentFactor);
            return true;
        }
        if (hold && f.Glide && vy > 0f) vy = Math.Min(vy + phys.Gravity / 3f, phys.MaxFallSpeed / 3f); // clamps at once (measured)
        else vy = Math.Min(vy + phys.Gravity, Math.Max(vy, phys.MaxFallSpeed));
        return false;
    }

    /// <summary>The next velocity.X (px/tick) for run direction <paramref name="dir"/>: vanilla run physics up to
    /// maxRunSpeed, then (on the ground with run boots, or in the air with wings) <see cref="FlightStats.SprintAccel"/>
    /// toward the sprint / air speed.</summary>
    public static float StepVx(float vx, int dir, bool onGround, PlayerPhysics phys)
    {
        float max = phys.MaxRunSpeed, accel = phys.RunAcceleration, slow = phys.RunSlowdown;
        var f = phys.Flight;
        float top = f == null ? max : onGround ? f.SprintSpeed : f.WingTicks > 0 ? f.AirSpeed : max;
        if (dir != 0)
        {
            float v = vx * dir;
            if (v < max)
            {
                if (v < -slow) v += slow;
                v += accel;
            }
            else if (v < top) v = Math.Min(v + f!.SprintAccel, top);
            else
            {
                // At the top speed: vanilla's friction branch (just under maxRunSpeed without a sprint).
                float s = onGround ? slow : slow * 0.5f;
                v = top > max ? Math.Max(v - s, top) : v > s ? v - s : 0f;
            }
            return v * dir;
        }
        float fr = onGround ? slow : slow * 0.5f;
        return vx > fr ? vx - fr : vx < -fr ? vx + fr : 0f;
    }

    /// <summary>
    /// One tick of the vertical motion with the jump key <paramref name="hold"/> (px/tick, y down), as the engine does it:
    /// a jump from the ground (only with the key released since the last one) sustains −jumpSpeed for jumpHeight ticks
    /// while held; in the air <see cref="StepVy"/>. Landing is the caller's (<see cref="FlightBody.Land"/>).
    /// </summary>
    public static void StepVertical(ref FlightBody b, bool hold, FlightStats f, PlayerPhysics phys)
    {
        if (!hold) b.Released = true;
        if (hold && b.OnGround && b.Released)
        {
            b.Vy = -phys.JumpSpeed + phys.Gravity;
            b.JumpLeft = phys.JumpHeight;
            b.OnGround = b.Released = false;
            return;
        }
        if (hold && b.JumpLeft > 0)
        {
            if (--b.JumpLeft > 0)
            {
                b.Vy = -phys.JumpSpeed + phys.Gravity;
                return;
            }
            // The sustain's last tick: vanilla sets −jumpSpeed once more, and the wings take over in the same tick.
            b.Vy = -phys.JumpSpeed;
            StepVy(ref b.Vy, hold, true, ref b.Wing, ref b.Rocket, b.Armed, f, phys);
            return;
        }
        b.JumpLeft = 0;
        if (b.OnGround)
        {
            b.Vy = 0f;
            return;
        }
        if (!hold) b.Armed = true;
        StepVy(ref b.Vy, hold, false, ref b.Wing, ref b.Rocket, b.Armed, f, phys);
    }

    /// <summary>The hover rule: hold the key only while falling (velocity.Y &gt; 0). Keeps the height within about
    /// a tile while flight time lasts (every other tick flies: twice the hover time), then glides.</summary>
    public static bool HoverHold(float vy) => vy > 0f;
}
