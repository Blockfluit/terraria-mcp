using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Two dashing eyes (a stand-in for the Twins' phase 1: what the engine showed is dashes at ~13 px/tick from 5-15
/// tiles, re-aimed at the player each time) against <see cref="BossMovement"/> as AttackTask wires it, in the sim:
/// kite on foot (Lightning Boots) vs fly_kite with Angel Wings + Lightning Boots. Contact hits count with vanilla's
/// 40-tick immunity.
/// </summary>
public class TwinsSimTests(ITestOutputHelper output)
{
    private const int Ground = 90, X1 = 10, X2 = 210, ImmunityTicks = 40;

    /// <summary>A dashing eye: hovers toward a point beside/above the player, then 3 dashes (each re-aimed at the
    /// player's centre: <see cref="DashSpeed"/> for 12 ticks, then ×0.9 for 15), then hovers again.</summary>
    private sealed class Dasher
    {
        public readonly SimFlyer Eye;
        public float DashSpeed = 13f, OffX, OffY;
        public int HoverTicks;
        private int _t, _left;
        private int _state; // 0 hover, 1 dash, 2 slow
        public int State => _state;
        public int Dashes;

        public Dasher(int id, float x, float y, float offX, float offY, int hoverTicks)
        {
            Eye = new SimFlyer { Id = id, X = x, Y = y, HalfW = 40, HalfH = 40, Life = 1, Contact = 50 };
            OffX = offX;
            OffY = offY;
            HoverTicks = hoverTicks;
        }

        public void Step(float pcx, float pcy)
        {
            var e = Eye;
            _t++;
            switch (_state)
            {
                case 0:
                {
                    float dx = pcx + OffX - e.X, dy = pcy + OffY - e.Y, l = MathF.Max(1f, MathF.Sqrt(dx * dx + dy * dy));
                    e.VX = Math.Clamp(e.VX + dx / l * 0.4f, -9f, 9f);
                    e.VY = Math.Clamp(e.VY + dy / l * 0.4f, -9f, 9f);
                    if (_t >= HoverTicks) { _left = 3; Dash(pcx, pcy); }
                    break;
                }
                case 1:
                    if (_t >= 12) { _state = 2; _t = 0; }
                    break;
                default:
                    e.VX *= 0.9f;
                    e.VY *= 0.9f;
                    if (_t >= 15)
                    {
                        if (_left > 0) Dash(pcx, pcy);
                        else { _state = 0; _t = 0; }
                    }
                    break;
            }
            e.X += e.VX;
            e.Y += e.VY;
        }

        private void Dash(float pcx, float pcy)
        {
            var e = Eye;
            float dx = pcx - e.X, dy = pcy - e.Y, l = MathF.Max(1f, MathF.Sqrt(dx * dx + dy * dy));
            e.VX = dx / l * DashSpeed;
            e.VY = dy / l * DashSpeed;
            _left--;
            Dashes++;
            _state = 1;
            _t = 0;
        }
    }

    private static ArrayTileGrid Arena() =>
        new GridBuilder(230, 100).Fill(0, Ground, 229, 99, '#').Fill(0, 0, 1, 99, 'X').Fill(228, 0, 229, 99, 'X')
            .Fill(X1, Ground - 8, X2, Ground - 8, '=').Fill(X1, Ground - 16, X2, Ground - 16, '=').Parse().Grid;

    public int[] HitsByState = new int[3];

    private (int Hits, int Dashes, int AirTicks) Fight(bool wings, AttackStrategy strategy, int seed, int ticks = 3600)
    {
        var g = Arena();
        var f = wings
            ? new FlightStats(142, 0, 6.75f, 6.75f, FlightStats.SprintAccelFactor * 0.08f, true)
            : new FlightStats(0, 0, 3f, 6.75f, FlightStats.SprintAccelFactor * 0.08f, false);
        var phys = new PlayerPhysics(Flight: f);
        var sim = new MiniPhysics(g, new TilePoint(110, Ground - 1)) { Flight = f };
        var rng = new Random(seed);
        var a = new Dasher(0, 110 * 16 - 200, (Ground - 15) * 16, -160, -120, 70 + rng.Next(30));
        var b = new Dasher(1, 110 * 16 + 300, (Ground - 20) * 16, 200, -200, 100 + rng.Next(40));
        var move = new BossMovement(phys);
        var arena = new ArenaBounds(X1, X2);
        bool lastJump = false, armed = false;
        int hits = 0, immune = 0, air = 0;
        for (int t = 0; t < ticks; t++)
        {
            var k = sim.Kinematics;
            if (k.OnGround) armed = false;
            FlightNow? now = wings ? new FlightNow(sim.WingLeft, sim.RocketLeft, armed) : null;
            var near = a.Eye.Motion;
            float pcx = sim.X + MiniPhysics.W / 2f, pcy = sim.Y + MiniPhysics.H / 2f;
            var other = b.Eye.Motion;
            if (MathF.Abs(b.Eye.X - pcx) + MathF.Abs(b.Eye.Y - pcy) < MathF.Abs(a.Eye.X - pcx) + MathF.Abs(a.Eye.Y - pcy))
                (near, other) = (other, near);
            var d = move.Tick(new BossMoveInputs(k, g, arena, near, new[] { other }, WeaponStyle.Ranged, 20f, true, true,
                strategy, 20f, Flight: now, Dashers: new[] { a.Eye.Motion, b.Eye.Motion }));
            bool jump;
            if (d.Flying)
            {
                bool want = d.Jump || (d.Hover && sim.VY > 0f);
                jump = k.OnGround ? JumpPulse.Next(want, true, k.VelY, ref lastJump) : (lastJump = want);
            }
            else jump = JumpPulse.Next(d.Jump, k.OnGround, k.VelY, ref lastJump);
            if (!k.OnGround && !jump) armed = true;
            sim.Step(new ControlIntent(d.Dir < 0, d.Dir > 0, jump, d.Drop, false, null));
            if (!sim.Kinematics.OnGround) air++;
            pcx = sim.X + MiniPhysics.W / 2f;
            pcy = sim.Y + MiniPhysics.H / 2f;
            a.Step(pcx, pcy);
            b.Step(pcx, pcy);
            if (immune > 0) immune--;
            else if (a.Eye.Touches(sim.X, sim.Y, MiniPhysics.W, MiniPhysics.H) || b.Eye.Touches(sim.X, sim.Y, MiniPhysics.W, MiniPhysics.H))
            {
                if (strategy == AttackStrategy.FlyKite)
                    HitsByState[a.Eye.Touches(sim.X, sim.Y, MiniPhysics.W, MiniPhysics.H) ? a.State : b.State]++;
                hits++;
                immune = ImmunityTicks;
            }
        }
        return (hits, a.Dashes + b.Dashes, air);
    }

    /// <summary>Over a minute against two 13 px/tick dashers (harsher than the engine's Twins: three dashes every
    /// ~2 s each), flying (fly_kite with wings) takes fewer contact hits than kiting on foot with the same boots, and
    /// stays mostly airborne.</summary>
    [Fact]
    public void FlyKite_TakesFarFewerDashHits_ThanKitingOnFoot()
    {
        int foot = 0, fly = 0, kiteWings = 0, dashes = 0, airTicks = 0;
        for (int seed = 0; seed < 6; seed++)
        {
            var f0 = Fight(false, AttackStrategy.Kite, seed);
            var f1 = Fight(true, AttackStrategy.FlyKite, seed);
            var f2 = Fight(true, AttackStrategy.Kite, seed);
            output.WriteLine($"seed {seed}: on foot {f0.Hits} hits, fly_kite {f1.Hits} hits ({f1.AirTicks} ticks airborne), kite with wings {f2.Hits}; dashes {f1.Dashes}");
            foot += f0.Hits;
            fly += f1.Hits;
            kiteWings += f2.Hits;
            dashes += f1.Dashes;
            airTicks += f1.AirTicks;
        }
        output.WriteLine($"fly_kite hits by eye state: hover {HitsByState[0]}, dash {HitsByState[1]}, slowing {HitsByState[2]}");
        output.WriteLine($"total: on foot {foot}, fly_kite {fly}, kite with wings {kiteWings}, dashes {dashes}");
        Assert.True(fly < foot * 0.85, $"fly_kite {fly} hits vs on foot {foot}");
        Assert.True(airTicks > 6 * 3600 * 0.5, $"airborne {airTicks} of {6 * 3600} ticks");
    }

    /// <summary>The real sky arena (3 platform rows 8 apart, no walls, ~55 rows of air to the ground). Engine: 2 of 10
    /// Twins runs with wings were knocked / dodged off an end (or through the bottom row) while cornered, fell to the
    /// ground and died there. Falling under the row last stood on with nothing to land on, kite flies back up and in.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the eye that pinned it right there: the dodge from it must not win over the way back
    public void Kite_WithWings_KnockedOffTheArenaEnd_FliesBackOntoTheRows(bool eyeNear)
    {
        const int row = 40;
        var g = new GridBuilder(230, 100).Fill(0, 96, 229, 99, '#')
            .Fill(X1, row, X2, row, '=').Fill(X1, row - 8, X2, row - 8, '=').Fill(X1, row - 16, X2, row - 16, '=').Parse().Grid;
        var f = new FlightStats(100, 0, 6.75f, 6.75f, FlightStats.SprintAccelFactor * 0.08f, true); // Angel Wings: 1.67 s
        var sim = new MiniPhysics(g, new TilePoint(X1 + 1, row - 1)) { Flight = f };
        var move = new BossMovement(new PlayerPhysics(Flight: f));
        var eye = new SimFlyer { X = (X1 + 40) * 16, Y = (row - 20) * 16, HalfW = 40, HalfH = 40, Life = 1 };
        if (eyeNear) { eye.X = (X1 + 2) * 16; eye.Y = (row - 4) * 16; }
        bool lastJump = false, armed = false;
        int lowest = 0;
        for (int t = 0; t < 600; t++)
        {
            if (t == 5) { sim.X = (X1 - 4) * 16; sim.Y -= 2 * 16; sim.VX = -3f; sim.VY = 2f; } // knocked off the west end
            var k = sim.Kinematics;
            if (k.OnGround) armed = false;
            var d = move.Tick(new BossMoveInputs(k, g, new ArenaBounds(X1, X2), eye.Motion, null, WeaponStyle.Ranged, 20f,
                true, true, AttackStrategy.Kite, 28f, Flight: new FlightNow(sim.WingLeft, 0, armed)));
            bool want = d.Jump || (d.Hover && sim.VY > 0f);
            bool jump = k.OnGround ? JumpPulse.Next(want, true, k.VelY, ref lastJump) : (lastJump = want);
            if (!k.OnGround && !jump) armed = true;
            sim.Step(new ControlIntent(d.Dir < 0, d.Dir > 0, jump, d.Drop, false, null));
            if (eyeNear) { eye.X += Math.Sign(sim.X + MiniPhysics.W / 2f - eye.X) * 2f; eye.Y += Math.Sign(sim.Y - eye.Y) * 2f; } // follows slowly
            lowest = Math.Max(lowest, (int)((sim.Y + MiniPhysics.H) / 16f));
        }
        var end = sim.Kinematics;
        output.WriteLine($"lowest feet row {lowest} (bottom row {row}), end at x{end.X:F1} y{end.Y:F1} on ground {end.OnGround}");
        Assert.True(end.OnGround && end.Y <= row && end.X >= X1 - 1 && end.X <= X2, $"ended at x{end.X:F1} y{end.Y:F1}");
        Assert.True(lowest < row + 20, $"fell to row {lowest}");
    }
}
