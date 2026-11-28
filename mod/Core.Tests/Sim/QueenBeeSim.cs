using LlmPlayer.Core.Combat;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>A projectile in the boss sim (px, px/tick): flies straight for <see cref="StraightTicks"/>, then falls.</summary>
public sealed class SimShot
{
    public float X, Y, VX, VY, Gravity;
    public int Age, StraightTicks, Damage;
    public const float Half = 6f;

    /// <summary>What the task sees: position and velocity, and the fall it would estimate from the last two ticks.</summary>
    public EnemyMotion Motion => new(X / 16f, Y / 16f, Half / 16f, Half / 16f, VX / 16f, VY / 16f,
        Age > StraightTicks ? Gravity / 16f : 0f, MaxFall: 1f, GroundFriction: 0f);

    public void Step()
    {
        Age++;
        if (Age > StraightTicks) VY += Gravity;
        X += VX;
        Y += VY;
    }

    public bool Touches(float left, float top, float w, float h) =>
        left < X + Half && left + w > X - Half && top < Y + Half && top + h > Y - Half;
}

/// <summary>
/// A Queen-Bee-like boss for <see cref="MiniPhysics"/>, from what the engine showed (normal mode, Underground Jungle,
/// so not enraged; positions and velocities sampled in a test instance):
/// <list type="bullet">
/// <item>Charges: 3 in a row. Before each she lines up level with the player's centre on one side (it takes
/// <see cref="LineUpTicks"/>), then flies straight across at <see cref="ChargeSpeed"/> (12 px/tick) until
/// <see cref="Overshoot"/> px past the player, and waits <see cref="PauseTicks"/> there (off-screen in the game).</item>
/// <item>Stingers: hovers <see cref="HoverAbove"/> px above the player, swooping a little, and every
/// <see cref="StingerEvery"/> ticks fires a stinger aimed at the player at 8 px/tick that starts falling (0.1 px/tick²)
/// after 10 ticks; 22 damage.</item>
/// <item>Then charges again, and so on. Contact 30 (here: damage is counted per hit, immunity in the test).</item>
/// </list>
/// Hitbox 66x66 px. Deterministic.
/// </summary>
public sealed class QueenBeeSim
{
    public float ChargeSpeed = 12f, Overshoot = 40 * 16f, HoverAbove = 14 * 16f;
    /// <summary>Stingers break on the ground (px, y of its top edge).</summary>
    public float FloorY = float.MaxValue;
    public int LineUpTicks = 40, PauseTicks = 50, StingerTicks = 360, StingerEvery = 30;

    public readonly SimFlyer Bee = new() { Id = 0, HalfW = 33, HalfH = 33, Life = 3400, Contact = 30 };
    public readonly List<SimShot> Shots = new();
    public int ChargesStarted { get; private set; }
    public int StingersFired { get; private set; }

    private enum State { LineUp, Charge, Pause, Stinger }
    private State _state = State.LineUp;
    private int _stateT, _chargesLeft = 3, _side = 1;

    public QueenBeeSim(float x, float y)
    {
        Bee.X = x;
        Bee.Y = y;
    }

    public void Step(float pcx, float pcy)
    {
        _stateT++;
        var b = Bee;
        switch (_state)
        {
            case State.LineUp:
            {
                // Glide to a point 30 tiles to one side, level with the player.
                float tx = pcx + _side * 30 * 16f, ty = pcy;
                b.VX = Math.Clamp((tx - b.X) / 8f, -10f, 10f);
                b.VY = Math.Clamp((ty - b.Y) / 6f, -10f, 10f);
                if (_stateT >= LineUpTicks)
                {
                    b.Y = pcy; // level with the player when the charge starts
                    b.VX = -_side * ChargeSpeed;
                    b.VY = 0f;
                    ChargesStarted++;
                    Go(State.Charge);
                }
                break;
            }
            case State.Charge:
                if ((b.VX > 0 && b.X > pcx + Overshoot) || (b.VX < 0 && b.X < pcx - Overshoot))
                {
                    b.VX = b.VY = 0f;
                    _side = -_side;
                    Go(State.Pause);
                }
                break;
            case State.Pause:
                if (_stateT >= PauseTicks)
                {
                    if (--_chargesLeft > 0)
                    {
                        // Next charge from where she is: level up with the player, then across again.
                        // Level up with the player, then charge back across from the side she overshot to.
                        b.Y = pcy;
                        b.VX = b.X > pcx ? -ChargeSpeed : ChargeSpeed;
                        ChargesStarted++;
                        Go(State.Charge);
                    }
                    else Go(State.Stinger);
                }
                break;
            case State.Stinger:
            {
                float tx = pcx + 6 * 16f * MathF.Sin(_stateT / 40f), ty = pcy - HoverAbove;
                b.VX = Math.Clamp((tx - b.X) / 20f, -6f, 6f);
                b.VY = Math.Clamp((ty - b.Y) / 20f, -6f, 6f);
                if (_stateT % StingerEvery == 0)
                {
                    float dx = pcx - b.X, dy = pcy - b.Y, l = MathF.Max(1f, MathF.Sqrt(dx * dx + dy * dy));
                    Shots.Add(new SimShot { X = b.X, Y = b.Y + 20, VX = dx / l * 8f, VY = dy / l * 8f, Gravity = 0.1f, StraightTicks = 10, Damage = 22 });
                    StingersFired++;
                }
                if (_stateT >= StingerTicks)
                {
                    _chargesLeft = 3;
                    _side = b.X > pcx ? 1 : -1;
                    Go(State.LineUp);
                }
                break;
            }
        }
        b.X += b.VX;
        b.Y += b.VY;
        foreach (var s in Shots) s.Step();
        Shots.RemoveAll(s => s.Age > 180 || s.Y > FloorY);
    }

    private void Go(State s)
    {
        _state = s;
        _stateT = 0;
    }
}
