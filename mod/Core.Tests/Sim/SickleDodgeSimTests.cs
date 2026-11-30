using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// Closed loop: a Demon Sickle (measured in the engine: 43x43 px, straight line, 0.2 px/tick speeding up ×1.06 a tick
/// to ~12) or a Burning Sphere (straight, ~5 px/tick, through blocks) fired at the player from several angles, the
/// player on a floor (wide, or a 1-row bridge with its tip) driven by <see cref="Evasion"/> each tick (as auto-defend
/// does), moved by <see cref="MiniPhysics"/>. Counts the hits.
/// </summary>
public class SickleDodgeSimTests
{
    private readonly ITestOutputHelper _out;
    public SickleDodgeSimTests(ITestOutputHelper o) => _out = o;

    private static readonly string[] Floor =
    {
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "................................................................................",
        "........................................S.......................................",
        "################################################################################",
        "################################################################################",
    };

    /// <summary>One shot fired from (dx, dy) tiles off the player's centre at it. Returns true if it hit.</summary>
    private static bool Run(float dx, float dy, float speedPx, float growth, float sizePx, bool rightOk = true, ITestOutputHelper? log = null)
    {
        var (g, m) = ArrayTileGrid.Parse(Floor);
        var sim = new MiniPhysics(g, m['S']);
        var ev = new Evasion();
        bool lastJump = false;
        float pcx() => (sim.X + MiniPhysics.W / 2f) / 16f;
        float pcy() => (sim.Y + MiniPhysics.H / 2f) / 16f;
        float sx = pcx() + dx, sy = pcy() + dy;
        float d = MathF.Sqrt(dx * dx + dy * dy);
        float vx = -dx / d * speedPx / 16f, vy = -dy / d * speedPx / 16f;
        float half = sizePx / 32f;
        for (int t = 0; t < 240; t++)
        {
            var k = sim.Kinematics;
            var shot = new EnemyMotion(sx, sy, half, half, vx, vy, Growth: growth);
            var dec = ev.Tick(new EvasionInputs(k, shot, WeaponStyle.Ranged, 0, false,
                ContactPredictor.FloorBelow(g, k), true, rightOk, RightOk: rightOk, Space: BodySpace.Scan(g, k), Shots: new[] { shot }));
            var c = new ControlIntent();
            if (dec.Evading)
            {
                c.Left = dec.Dir < 0;
                c.Right = dec.Dir > 0;
                c.Jump = JumpPulse.Next(dec.Jump, k.OnGround, sim.VY / 16f, ref lastJump);
            }
            else lastJump = false;
            log?.WriteLine($"t{t} me ({pcx():0.00},{pcy():0.00}) v({sim.VX:0.0},{sim.VY:0.0}) shot ({sx:0.00},{sy:0.00}) v {vx * 16:0.0} evade {dec.Evading} dir {dec.Dir} jump {dec.Jump} keyJ {c.Jump}");
            sim.Step(c);
            (vx, vy) = EnemyMotion.Grow(vx, vy, growth);
            sx += vx;
            sy += vy;
            float gapX = MathF.Abs(sx - pcx()) - half - MiniPhysics.W / 32f;
            float gapY = MathF.Abs(sy - pcy()) - half - MiniPhysics.H / 32f;
            if (gapX < 0f && gapY < 0f) return true;
        }
        return false;
    }

    /// <summary>Before (the dodge hopped as soon as a shot was forecast to hit within 36 ticks, and let go of the jump
    /// key when the forecast cleared mid-rise): Demon Sickle 20/30 hits, Burning Sphere 10/30. With the shot horizon,
    /// timed hops and the held jump: 0/30 each on open ground; with one side closed (a bridge's tip, RimGuard) ≤ 3/30.</summary>
    [Theory]
    [InlineData(1.06f, 0.2f, 43f, true)]   // Demon Sickle
    [InlineData(1f, 5f, 16f, true)]        // Burning Sphere
    [InlineData(1.06f, 0.2f, 43f, false)]  // Demon Sickle, no dodging right (the bridge's tip)
    [InlineData(1f, 5f, 16f, false)]       // Burning Sphere, no dodging right
    public void Shots_FromAroundThePlayer_MostlyMiss(float growth, float speed, float size, bool rightOk)
    {
        int hits = 0, n = 0;
        foreach (float dist in new[] { 8f, 12f, 16f })
            foreach (int deg in new[] { 0, 20, 40, 60, 80, 100, 120, 140, 160, 180 })
            {
                float a = deg * MathF.PI / 180f;
                bool hit = Run(MathF.Cos(a) * dist, -MathF.Sin(a) * dist, speed, growth, size, rightOk);
                n++;
                if (hit) { hits++; _out.WriteLine($"hit: dist {dist} angle {deg}"); }
            }
        _out.WriteLine($"{hits}/{n} hits");
        Assert.True(hits <= 3, $"{hits}/{n} hits");
    }
}
