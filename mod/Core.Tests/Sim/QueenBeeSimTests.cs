using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// The boss fight movement (<see cref="BossMovement"/>, as AttackTask wires it, with the stingers handed to evasion
/// through <see cref="ProjectileThreats"/>) against a Queen-Bee-like boss (<see cref="QueenBeeSim"/>: level charges at
/// 12 px/tick, stinger volleys from above) on <see cref="BossSimTests.PlatformArena"/> (ground, or ground + 2 rows),
/// one minute. Hits count with vanilla's 40-tick immunity.
/// </summary>
public class QueenBeeSimTests(ITestOutputHelper output)
{
    private const int Ground = 40, ImmunityTicks = 40;
    private static readonly ArenaBounds Arena = new(20, 100);

    public sealed record Outcome(int ChargeHits, int StingerHits, int Damage, int Charges, int Stingers, int Dodges,
        bool LeftArena, string? Hurt);

    private Outcome Fight(bool move, bool dodgeShots, int rows, AttackStrategy strategy = AttackStrategy.Kite,
        int ticks = 3600, int startX = 60)
    {
        var g = BossSimTests.PlatformArena(rows);
        var sim = new MiniPhysics(g, new TilePoint(startX, Ground - 1));
        var boss = new QueenBeeSim(startX * 16f + 30 * 16f, (Ground - 12) * 16f) { FloorY = Ground * 16f };
        var m = new BossMovement();
        bool lastJump = false, leftArena = false;
        int chargeHits = 0, stingerHits = 0, damage = 0, dodges = 0, immune = 0;
        for (int t = 0; t < ticks; t++)
        {
            var k = sim.Kinematics;
            float pcx = sim.X + MiniPhysics.W / 2f, pcy = sim.Y + MiniPhysics.H / 2f;
            if (move)
            {
                var others = dodgeShots
                    ? ProjectileThreats.Select(boss.Shots.Select(s => s.Motion), pcx / 16f, pcy / 16f)
                    : new List<EnemyMotion>();
                var d = m.Tick(new BossMoveInputs(k, g, Arena, boss.Bee.Motion, others, WeaponStyle.Ranged, 15f, true, true,
                    strategy, 12f));
                if (d.DodgeStarted) dodges++;
                bool blocked = k.OnGround && d.Dir != 0 && MathF.Abs(k.VelX) < 0.005f && t > 0;
                bool jump = JumpPulse.Next(d.Jump || blocked, k.OnGround, k.VelY, ref lastJump);
                if (d.CutJump && !k.OnGround) jump = lastJump = false;
                sim.Step(new ControlIntent(d.Dir < 0, d.Dir > 0, jump, d.Drop, false, null));
            }
            else sim.Step(default);
            pcx = sim.X + MiniPhysics.W / 2f;
            pcy = sim.Y + MiniPhysics.H / 2f;
            boss.Step(pcx, pcy);
            if (sim.X < Arena.X1 * 16f || sim.X + MiniPhysics.W > (Arena.X2 + 1) * 16f) leftArena = true;

            if (immune > 0)
            {
                immune--;
                continue;
            }
            if (boss.Bee.Touches(sim.X, sim.Y, MiniPhysics.W, MiniPhysics.H))
            {
                chargeHits++;
                damage += boss.Bee.Contact;
                immune = ImmunityTicks;
            }
            else if (boss.Shots.FirstOrDefault(s => s.Touches(sim.X, sim.Y, MiniPhysics.W, MiniPhysics.H)) is { } shot)
            {
                stingerHits++;
                damage += shot.Damage;
                boss.Shots.Remove(shot);
                immune = ImmunityTicks;
            }
        }
        return new Outcome(chargeHits, stingerHits, damage, boss.ChargesStarted, boss.StingersFired, dodges, leftArena, sim.Hurt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Kiting_TakesFarLessThanStandingStill(int rows)
    {
        var still = Fight(move: false, dodgeShots: false, rows);
        var kite = Fight(move: true, dodgeShots: true, rows);
        output.WriteLine($"still {still}\nkite  {kite}");
        Assert.False(kite.LeftArena);
        Assert.Null(kite.Hurt);
        Assert.True(kite.Damage <= still.Damage / 2, $"kite {kite.Damage} vs still {still.Damage}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void DodgingStingers_TakesFewerStingerHits(int rows)
    {
        var blind = Fight(move: true, dodgeShots: false, rows);
        var dodging = Fight(move: true, dodgeShots: true, rows);
        output.WriteLine($"blind   {blind}\ndodging {dodging}");
        Assert.True(dodging.StingerHits < blind.StingerHits || blind.StingerHits == 0,
            $"stinger hits {dodging.StingerHits} vs {blind.StingerHits} without dodging them");
        Assert.True(dodging.Damage <= blind.Damage, $"damage {dodging.Damage} vs {blind.Damage}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void LevelCharges_AreMostlyDodged(int rows)
    {
        var kite = Fight(move: true, dodgeShots: true, rows);
        output.WriteLine($"kite {kite}");
        Assert.True(kite.ChargeHits * 4 <= kite.Charges, $"{kite.ChargeHits} of {kite.Charges} charges hit");
    }
}
