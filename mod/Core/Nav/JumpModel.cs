namespace LlmPlayer.Core.Nav;

/// <summary>
/// Derives the jump part of a <see cref="MovementProfile"/> from the player's physics by simulating jumps with
/// vanilla's update order (HorizontalMovement → JumpMovement → gravity → move). Everything is deliberately
/// pessimistic, so a planned jump is one the player can really make:
/// <list type="bullet">
/// <item>Standing start: no run-up speed is assumed.</item>
/// <item>Launch level h0: the lowest level at which the body can cross the whole span. Anything lower in between
/// (a wall, a pillar, the ledge itself) stops sideways motion until the feet clear it; the worst case is assumed:
/// no sideways progress until the feet are h0 tiles up, then accelerating from rest. On the way down the arc must
/// be fully over the target's columns before it sinks back to h0, or the obstacle catches it. h0 = 0 means
/// nothing in the way.</item>
/// <item>Ceiling c: with room for the body to rise only c tiles the jump is cut there (vanilla bonk: velocity.Y =
/// 0.01, jump = 0), which shortens the air time. Releasing early to stay under a platform gives a softer apex with
/// more air time, so the bonk model covers that too.</item>
/// <item>Takeoff with the hitbox left edge at <c>s.X + 0.75</c> (the follower jumps at the support edge or when
/// blocked); landing needs the hitbox left edge at <c>t.X - 0.125</c> or beyond (half a tile short of the
/// centred stance still overlaps t's support), minus a quarter-tile margin. A higher target additionally needs
/// <see cref="LedgeOverlapPx"/> of sideways travel before the feet sink below it.</item>
/// <item>Collisions are otherwise ignored; vanilla's auto step-up when falling against a ledge only helps.</item>
/// </list>
/// </summary>
public static class JumpModel
{
    private const float TakeoffX = 0.75f, LandX = -0.125f, MarginTiles = 0.25f;
    public const float LedgeOverlapPx = 4f;
    private const int MaxUpModelled = 29, MaxGapModelled = 32, MaxTicks = 900;

    /// <summary>Vanilla in water (not honey): jumpSpeed 6.01 held for jumpHeight 30 ticks, gravity 0.2, max fall 5,
    /// and the position moves by only half the velocity each tick (same constants as the MiniPhysics sim).</summary>
    public const float WaterJumpSpeed = 6.01f, WaterGravity = 0.2f, WaterMaxFall = 5f, WaterMoveFactor = 0.5f;
    public const int WaterJumpHeight = 30;

    /// <summary><see cref="WaterJumpUp"/> for vanilla (8: ~131 px).</summary>
    public const int VanillaWaterJumpUp = 8;

    /// <summary>Vanilla in honey: the land jump (jumpSpeed 5.01 held for jumpHeight 15 ticks: honey doesn't get water's
    /// stronger jump), gravity 0.1, max fall 3, and the position moves by only a quarter of the velocity each tick
    /// (Player.HoneyCollision), so a jump off the bottom rises about 3 tiles where water's rises 8. Checked in the engine
    /// (instance 2, no Flippers, a 4-wide pool with a dry rim at its surface): out of a 4-deep honey pool with one jump
    /// (the last tile above the surface, at full speed), stuck at the bottom of a 5-deep one; water: out of an 8-deep
    /// one. Seen in play: "Bot tried to drink a lake." at the bottom of an Underground Jungle honey pool (the planner
    /// took honey for water and planned 8-tile jumps out of it).</summary>
    public const float HoneyJumpSpeed = 5.01f, HoneyGravity = 0.1f, HoneyMaxFall = 3f, HoneyMoveFactor = 0.25f;
    public const int HoneyJumpHeight = 15;

    /// <summary><see cref="HoneyJumpUp"/> for vanilla (3).</summary>
    public const int VanillaHoneyJumpUp = 3;

    /// <summary>Whole tiles the feet rise in one held jump off the bottom of water (no Flippers: the only way up),
    /// while the body is still in the water the whole time.</summary>
    public static int WaterJumpUp() => (int)MathF.Floor(WaterJumpRisePx() / PlayerPhysics.TilePx);

    /// <summary><see cref="WaterJumpUp"/> in honey.</summary>
    public static int HoneyJumpUp() => (int)MathF.Floor(HoneyJumpRisePx() / PlayerPhysics.TilePx);

    /// <summary>Apex height in pixels of a held jump off the bottom of water (vanilla update order: jump, gravity,
    /// half-speed move).</summary>
    public static float WaterJumpRisePx() => LiquidJumpRisePx(WaterJumpSpeed, WaterJumpHeight, WaterGravity, WaterMaxFall, WaterMoveFactor);

    /// <summary>Apex height in pixels of a held jump off the bottom of honey (quarter-speed move).</summary>
    public static float HoneyJumpRisePx() => LiquidJumpRisePx(HoneyJumpSpeed, HoneyJumpHeight, HoneyGravity, HoneyMaxFall, HoneyMoveFactor);

    private static float LiquidJumpRisePx(float speed, int height, float gravity, float maxFall, float moveFactor)
    {
        float vy = -speed, rise = 0;
        int jump = height;
        for (int tick = 0; tick < MaxTicks; tick++)
        {
            if (tick > 0 && jump > 0)
            {
                vy = -speed;
                jump--;
            }
            vy = Math.Min(vy + gravity, maxFall);
            if (vy >= 0) break;
            rise -= vy * moveFactor;
        }
        return rise;
    }

    /// <summary>Copy of <paramref name="baseProfile"/> with MaxJumpUp, MaxJumpGap and JumpReach from physics.</summary>
    public static MovementProfile Apply(MovementProfile baseProfile, PlayerPhysics phys)
    {
        var free = Vertical(phys, float.MaxValue);
        bool wings = phys.Flight is { WingTicks: > 0, Glide: true };
        var flights = new Dictionary<(int, int), List<Sample>>();
        // Wings (PathFollower's winged jump): climb to the crossing level plus a row (under the ceiling), hold it, glide.
        // shortcut: rocket boots without wings keep the plain jump model; model their release-then-fly if they matter.
        List<Sample> V(int c, int dy, int h0, List<Sample> plain)
        {
            if (!wings) return plain;
            int level = Math.Min(Math.Max(Math.Max(h0, 1 - dy), 1) + 1, c);
            if (!flights.TryGetValue((c, level), out var f)) flights[(c, level)] = f = FlightVertical(phys, c * 16f, level * 16f);
            return f;
        }
        int maxUp = 0;
        for (int h = 1; h <= MaxUpModelled; h++)
        {
            if (Reach(V(MaxUpModelled + 1, -h, h, free), phys, dy: -h, launch: h) < 1) break;
            maxUp = h;
        }

        int width = 2 * maxUp + 1, levels = maxUp + 1;
        var reach = new int[levels * (levels + 1) * width];
        for (int c = 1; c <= levels; c++)
        {
            var v = c == levels ? free : Vertical(phys, c * 16f);
            for (int h0 = 0; h0 <= levels; h0++)
                for (int dy = -maxUp; dy <= maxUp; dy++)
                {
                    int k = h0 > c || -dy >= c ? 0 : Reach(V(c == levels ? MaxUpModelled + 1 : c, dy, h0, v), phys, dy, h0);
                    reach[MovementProfile.ReachIndex(maxUp, c, h0, dy)] = Math.Clamp(k, 0, MaxGapModelled);
                }
        }
        var (arcU, arcRise) = StandingArc(phys);
        return baseProfile with
        {
            MaxJumpUp = maxUp, MaxJumpGap = reach.Max(), JumpReach = reach, MaxWaterJumpUp = WaterJumpUp(),
            ArcU = arcU, ArcRise = arcRise, Physics = phys,
        };
    }

    /// <summary>
    /// A held jump from a standing start with the move key held toward the target from the first tick (what the follower
    /// does for a jump over an obstacle: take off standing at the edge, steer at once): per tick after the move, tiles
    /// moved forward and feet height above the takeoff (px), until the feet are <see cref="MaxUpModelled"/> + 2 tiles
    /// below it.
    /// </summary>
    public static (float[] U, float[] Rise) StandingArc(PlayerPhysics p)
    {
        var v = Vertical(p, float.MaxValue);
        var u = new float[v.Count];
        var rise = new float[v.Count];
        float x = 0, vx = 0;
        for (int i = 1; i < v.Count; i++)
        {
            vx = RunRight(vx, onGround: i == 1, p);
            x += vx;
            u[i] = x / PlayerPhysics.TilePx;
            rise[i] = v[i].Rise;
        }
        return (u, rise);
    }

    private readonly record struct Sample(float Rise, float Vy);

    /// <summary>Largest |dx| for landing dy rows lower when sideways motion starts once the feet are `launch` up.</summary>
    private static int Reach(List<Sample> v, PlayerPhysics p, int dy, int launch)
    {
        int start = 0; // ticks before this one make no sideways progress
        if (launch > 0)
        {
            start = -1;
            for (int i = 1; i < v.Count; i++)
                if (v[i].Rise >= launch * 16f) { start = i; break; }
            if (start < 0) return 0;
        }
        // The span can only be crossed at or above the launch level, so the arc must already be over the target's
        // columns (fully clear of whatever is in between) when it comes back down to that level.
        bool obstacle = launch > -dy;
        float landRise = Math.Max(-dy, launch) * 16f;
        float landX = obstacle ? 0f : LandX;
        float x = 0, vx = 0;
        for (int i = 1; i < v.Count; i++)
        {
            int tick = i - 1;
            if (tick >= start)
            {
                vx = RunRight(vx, onGround: tick == 0, p);
                x += vx;
                // Past the widest gap modelled (only a winged jump gets there; it always comes down: hover, then glide).
                if (x >= (MaxGapModelled + 2) * 16f) return MaxGapModelled;
            }
            if (v[i].Vy > 0 && v[i].Rise <= landRise && i > start)
            {
                int k = (int)MathF.Floor(x / 16f + TakeoffX - landX - MarginTiles);
                if (dy < 0) return x >= LedgeOverlapPx ? Math.Max(k, 1) : 0;
                return k;
            }
        }
        return 0;
    }

    /// <summary>Per tick after the move: feet height above takeoff and vertical velocity. A ceiling caps the rise
    /// like a head bonk does.</summary>
    private static List<Sample> Vertical(PlayerPhysics p, float ceilingPx)
    {
        var list = new List<Sample> { new(0, 0) };
        float rise = 0, vy = 0;
        int jump = 0;
        for (int tick = 0; tick < MaxTicks; tick++)
        {
            if (tick == 0)
            {
                vy = -p.JumpSpeed;
                jump = p.JumpHeight;
            }
            else if (jump > 0)
            {
                vy = -p.JumpSpeed;
                jump--;
            }
            vy = Math.Min(vy + p.Gravity, p.MaxFallSpeed);
            rise -= vy;
            if (rise > ceilingPx)
            {
                rise = ceilingPx;
                vy = 0.01f;
                jump = 0;
            }
            list.Add(new Sample(rise, vy));
            if (rise < -(MaxUpModelled + 2) * 16f) break;
        }
        return list;
    }

    /// <summary><see cref="Vertical"/> for a winged jump: the key held only while the ballistic apex is below
    /// <paramref name="levelPx"/> (PathFollower: climb to the crossing level, hover there), so after the flight time it
    /// glides down.</summary>
    private static List<Sample> FlightVertical(PlayerPhysics p, float ceilingPx, float levelPx)
    {
        var f = p.Flight!;
        var list = new List<Sample> { new(0, 0) };
        var b = new FlightBody(0f, true, new FlightNow(f.WingTicks, 0, false));
        float rise = 0;
        for (int tick = 0; tick < MaxTicks; tick++)
        {
            float v = -b.Vy;
            bool hold = rise + (v > 0 ? v * v / (2f * p.Gravity) + v / 2f : 0f) < levelPx + PathFollower.HoverAbovePx;
            FlightMath.StepVertical(ref b, hold || tick == 0, f, p);
            rise -= b.Vy;
            if (rise > ceilingPx)
            {
                rise = ceilingPx;
                b.Vy = 0.01f;
                b.JumpLeft = 0;
            }
            list.Add(new Sample(rise, b.Vy));
            if (rise < -(MaxUpModelled + 2) * 16f) break;
        }
        return list;
    }

    /// <summary>Vanilla HorizontalMovement with the right key held (no run boots: accRunSpeed == maxRunSpeed).</summary>
    internal static float RunRight(float vx, bool onGround, PlayerPhysics p)
    {
        if (vx < p.MaxRunSpeed)
        {
            if (vx < -p.RunSlowdown) vx += p.RunSlowdown;
            return vx + p.RunAcceleration;
        }
        float slow = onGround ? p.RunSlowdown : p.RunSlowdown * 0.5f;
        return vx > slow ? vx - slow : 0f;
    }
}
