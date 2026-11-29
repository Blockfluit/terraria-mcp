using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// User report: "when the bot walks it sometimes slows down when going over an edge, even though a jump could have
/// cleared the height difference without losing speed." Plan → follower → MiniPhysics over single features (a step up
/// or down of 1..5 tiles, a small gap, a lip) between long flat runs, with and without Hermes Boots: the time lost
/// against a flat run of the same width.
/// </summary>
public class MomentumTests(ITestOutputHelper output)
{
    private static readonly FlightStats Hermes = new(0, 0, 3f, 6f, FlightStats.SprintAccelFactor * 0.08f, false);
    private const int Ground = 30, Width = 140, FeatureX = 60, StartX = 2, GoalX = 120;

    private static MovementProfile Profile() =>
        JumpModel.Apply(new MovementProfile(PickPower: 0, BuildItemCount: 0, BuildPlatformCount: 0), PlayerPhysics.Vanilla);

    /// <summary>A course: flat ground at <see cref="Ground"/>, the feature at <see cref="FeatureX"/>, the goal on the far side.</summary>
    internal static GridBuilder Course(string feature)
    {
        var b = new GridBuilder(Width, Ground + 12).Fill(0, Ground, Width - 1, Ground + 11, '#');
        int goalRow = Ground - 1;
        switch (feature)
        {
            case "flat": break;
            case var f when f.StartsWith("up"):
            {
                int h = int.Parse(f[2..]);
                b.Fill(FeatureX, Ground - h, Width - 1, Ground - 1, '#');
                goalRow = Ground - 1 - h;
                break;
            }
            case var f when f.StartsWith("down"):
            {
                int h = int.Parse(f[4..]);
                b.Fill(0, Ground - h, FeatureX - 1, Ground - 1, '#');
                break;
            }
            case var f when f.StartsWith("gap"):
            {
                int w = int.Parse(f[3..]);
                b.Fill(FeatureX, Ground, FeatureX + w - 1, Ground + 11, '.');
                b.Fill(FeatureX, Ground + 10, FeatureX + w - 1, Ground + 11, '#'); // a floor 10 down: not fatal
                break;
            }
            case var f when f.StartsWith("lip"):
            {
                // A bump h tall and w wide on the flat.
                int h = f[3] - '0', w = f[4] - '0';
                b.Fill(FeatureX, Ground - h, FeatureX + w - 1, Ground - 1, '#');
                break;
            }
            case "hill":
            {
                // Up 1, 2, 3, 2 and down 2, 1 at 8-tile intervals.
                int[] hs = { 1, 3, 6, 8, 6, 5 };
                for (int i = 0; i < hs.Length; i++) b.Fill(FeatureX - 20 + i * 8, Ground - hs[i], FeatureX - 13 + i * 8, Ground - 1, '#');
                break;
            }
            default: throw new ArgumentException(feature);
        }
        if (feature.StartsWith("down"))
        {
            int h = int.Parse(feature[4..]);
            return b.Put(StartX, Ground - 1 - h, 'S').Put(GoalX, Ground - 1, 'G');
        }
        return b.Put(StartX, Ground - 1, 'S').Put(GoalX, goalRow, 'G');
    }

    internal readonly record struct Result(int Ticks, bool Arrived, string? Hurt, float MinSpeedPx, int Replans);

    internal static Result Run(GridBuilder b, bool hermes, bool mirrored, Action<string>? log = null)
    {
        var rows = mirrored ? b.Rows.Select(FollowerIntegrationTests.Mirror).ToArray() : b.Rows;
        var (g, m) = ArrayTileGrid.Parse(rows);
        TilePoint start = m['S'], goal = m['G'];
        if (mirrored)
        {
            start = start with { X = start.X - 1 };
            goal = goal with { X = goal.X - 1 };
        }
        var phys = hermes ? PlayerPhysics.Vanilla with { Flight = Hermes } : PlayerPhysics.Vanilla;
        var profile = Profile();
        var plan = Pathfinder.FindPath(g, start, goal, profile, new PathOptions(AllowDig: false, AllowBuild: false));
        Assert.True(plan.Success, plan.FailureReason);
        log?.Invoke("plan: " + string.Join(" ", plan.Steps.Select(s => $"{s.Kind}{s.Pos}")));
        var sim = new MiniPhysics(g, start) { Flight = hermes ? Hermes : null };
        var f = new PathFollower(plan.Steps, start: start, physics: phys);
        float minSpeed = float.MaxValue;
        bool moving = false;
        int replans = 0;
        for (int t = 0; t < 3000; t++)
        {
            var o = f.Tick(sim.Kinematics, g);
            if (o.Status == FollowerStatus.Arrived) return new(t, true, sim.Hurt, minSpeed, replans);
            if (o.Status != FollowerStatus.Running)
            {
                if (++replans > 3) return new(t, false, $"{o.Status} at {o.Current}", minSpeed, replans);
                plan = Pathfinder.FindPath(g, sim.StandingTile, goal, profile, new PathOptions(AllowDig: false, AllowBuild: false));
                f = new PathFollower(plan.Steps, start: sim.StandingTile, physics: phys);
                continue;
            }
            sim.Step(o.Intent);
            if (sim.Hurt != null) return new(t, false, sim.Hurt, minSpeed, replans);
            float sp = Math.Abs(sim.VX);
            if (sp >= 0.98f * RunningArc.TopSpeedPx(phys)) moving = true;
            // The slowest the run got between reaching full speed and the last 40 tiles' braking for the goal.
            float distToGoal = Math.Abs(sim.X / 16f - (goal.X + PlayerPhysics.CenterOffset));
            if (moving && distToGoal > 12) minSpeed = Math.Min(minSpeed, sp);
            if (log != null && Math.Abs(sim.X / 16f - FeatureX) < 8) log($"t={t} {sim} | {o.Current?.Kind}{o.Current?.Pos} L{o.Intent.Left} R{o.Intent.Right} J{o.Intent.Jump}");
        }
        return new(3000, false, "timeout", minSpeed, replans);
    }

    public static readonly string[] Features =
    {
        "up1", "up2", "up3", "up4", "up5", "down1", "down2", "down3", "down4", "down5", "gap2", "gap3", "gap4",
        "lip11", "lip21", "lip22", "lip31", "hill",
    };

    /// <summary>Before the fix every step up of 2+ tiles, drop of 2+ and gap stopped the player (min speed 0): vanilla
    /// +31..+48 ticks each, Hermes Boots +75..+94 (753 / 1566 ticks over the whole list). Now vanilla loses at most a
    /// few ticks per feature; with Hermes Boots the jumps still cost the air friction (vanilla: a sprint above
    /// maxRunSpeed decays by 0.1 px/tick in the air and takes ~90 ticks to build up again), never a stop.</summary>
    [Fact]
    public void KeepsSpeedOverLedgesDropsAndGaps()
    {
        foreach (bool hermes in new[] { false, true })
        {
            var flat = Run(Course("flat"), hermes, false);
            output.WriteLine($"{(hermes ? "Hermes" : "vanilla")}: flat {flat.Ticks} ticks");
            int total = 0;
            foreach (var feat in Features)
            {
                var r = Run(Course(feat), hermes, false);
                var rm = Run(Course(feat), hermes, true);
                total += r.Ticks - flat.Ticks;
                output.WriteLine($"  {feat,-6} {r.Ticks,5} (+{r.Ticks - flat.Ticks,4})  mirrored {rm.Ticks,5}  min speed {r.MinSpeedPx:0.00} px/t" +
                                 $"{(r.Arrived ? "" : " FAILED " + r.Hurt)}{(r.Replans > 0 ? $" replans {r.Replans}" : "")}");
                Assert.True(r.Arrived && rm.Arrived, $"{feat}: {r.Hurt} / {rm.Hurt}");
                Assert.Null(r.Hurt);
                Assert.Equal(0, r.Replans);
                Assert.True(Math.Abs(r.Ticks - rm.Ticks) <= 20, $"{feat}: {r.Ticks} vs mirrored {rm.Ticks}");
                Assert.True(r.MinSpeedPx >= 2.5f, $"{feat}: slowed to {r.MinSpeedPx:0.00} px/tick");
                if (!hermes && feat != "hill") Assert.True(r.Ticks - flat.Ticks <= 6, $"{feat}: +{r.Ticks - flat.Ticks} ticks");
            }
            output.WriteLine($"  total extra {total}");
            Assert.True(total <= (hermes ? 480 : 40), $"total extra {total}");
        }
    }
}
