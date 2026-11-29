using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

/// <summary>
/// User report: "When it jumps it knows where it is going to land and it stops at that block for a fraction of a second.
/// I want the movement to be smoother: instead of stopping it continues walking." Plan → follower → MiniPhysics over
/// courses of landings followed by something else than a plain walk the same way: another jump (chained), a step-up,
/// a turn, a drop, landings on platforms / half blocks / slopes. Measured per course: ticks, full stops (standing still
/// on the ground with path remaining; the turn itself is not one) and ticks standing still.
/// </summary>
public class FlowTransitionTests(ITestOutputHelper output)
{
    private const int Ground = 60, Width = 150;

    private static MovementProfile Profile() =>
        JumpModel.Apply(new MovementProfile(PickPower: 0, BuildItemCount: 0, BuildPlatformCount: 0), PlayerPhysics.Vanilla);

    private static GridBuilder Base() => new GridBuilder(Width, Ground + 6).Fill(0, Ground, Width - 1, Ground + 5, '#');

    /// <summary>Courses by name. S/G = start/goal (feet-left tiles).</summary>
    internal static GridBuilder Course(string name)
    {
        var b = Base();
        int x = 20, top = Ground;
        switch (name)
        {
            case "stairs-up2-tread3":
            case "stairs-up2-tread4":
            case "stairs-up2-tread6":
            case "stairs-up3-tread4":
            case "stairs-up4-tread5":
            {
                int h = name[9] - '0', tread = name[^1] - '0';
                for (int i = 0; i < 6; i++, x += tread) b.Fill(x, top - (i + 1) * h, Width - 1, top - 1, '#');
                return b.Put(2, Ground - 1, 'S').Put(x + 25, top - 6 * h - 1, 'G');
            }
            case "stairs-down2-tread3":
            case "stairs-down3-tread4":
            case "stairs-down4-tread3":
            {
                int h = name[11] - '0', tread = name[^1] - '0';
                for (int i = 0; i < 6; i++, x += tread) b.Fill(0, top - (6 - i) * h, x - 1, top - 1, '#');
                return b.Put(2, top - 6 * h - 1, 'S').Put(x + 25, Ground - 1, 'G');
            }
            case "gaps3-island3":
            case "gaps3-island4":
            case "gaps4-island6":
            case "gaps2-island2":
            {
                int w = name[4] - '0', island = name[^1] - '0';
                for (int i = 0; i < 5; i++, x += w + island) b.Fill(x, Ground, x + w - 1, Ground + 3, '.');
                return b.Put(2, Ground - 1, 'S').Put(x + 25, Ground - 1, 'G');
            }
            case "up2-then-step1":
            case "up3-then-step1":
            {
                // A ledge, and 3 tiles after its edge a 1-tile step (the landing is followed by a StepUp); three times.
                int h = name[2] - '0';
                for (int i = 0; i < 3; i++, x += 9)
                {
                    top -= h;
                    b.Fill(x, top, Width - 1, Ground - 1, '#');
                    top -= 1;
                    b.Fill(x + 3, top, Width - 1, Ground - 1, '#');
                }
                return b.Put(2, Ground - 1, 'S').Put(x + 20, top - 1, 'G');
            }
            case "gap3-then-up2":
            {
                // A gap, 3 tiles of ground, a 2-tile ledge, 3 tiles, a gap ...
                for (int i = 0; i < 3; i++, x += 12)
                {
                    b.Fill(x, top, x + 2, Ground + 3, '.');
                    top -= 2;
                    b.Fill(x + 6, top, Width - 1, Ground - 1, '#');
                }
                return b.Put(2, Ground - 1, 'S').Put(x + 20, top - 1, 'G');
            }
            case "zigzag-up5":
            {
                // Ledges on alternating sides of a narrow room (1 open column between them): from the lowest right ledge
                // jump up to the left one, turn, jump up to the right one ... (landing, then a turn).
                int h = 5, l = 40, r = 50;
                b.Fill(l - 4, 0, l - 1, Ground - 1, '#').Fill(r + 1, 0, r + 4, Ground - 1, '#');
                for (int i = 0; i < 6; i++)
                {
                    int row = Ground - (i + 1) * h;
                    if (i % 2 == 0) b.Fill(r - 4, row, r, row, '#'); else b.Fill(l, row, l + 4, row, '#');
                }
                return b.Put(r - 2, Ground - h - 1, 'S').Put(l + 1, Ground - 6 * h - 1, 'G');
            }
            case "zigzag-down4":
            {
                int h = 4, l = 40, r = 50;
                b.Fill(l - 4, 0, l - 1, Ground - 4, '#').Fill(r + 1, 0, r + 4, Ground - 1, '#');
                for (int i = 0; i < 6; i++)
                {
                    int row = Ground - (i + 1) * h;
                    if (i % 2 == 0) b.Fill(r - 4, row, r, row, '#'); else b.Fill(l, row, l + 3, row, '#');
                }
                return b.Put(l + 1, Ground - 6 * h - 1, 'S').Put(r - 20, Ground - 1, 'G');
            }
            case "platform-stairs":
            {
                // Platform rows, each 3 up and 4 across (jump up onto a platform, run on, jump again).
                for (int i = 0; i < 6; i++, x += 4) b.Fill(x, top - (i + 1) * 3, x + 5, top - (i + 1) * 3, '=');
                b.Fill(x, top - 18, Width - 1, top - 18, '=');
                return b.Put(2, Ground - 1, 'S').Put(x + 20, top - 19, 'G');
            }
            case "halfblock-stairs":
            {
                // 2-tile ledges whose first two tiles are half blocks (the landing is on a low top).
                for (int i = 0; i < 5; i++, x += 6)
                {
                    b.Fill(x, top - (i + 1) * 2, Width - 1, top - 1, '#');
                    b.Fill(x, top - (i + 1) * 2, x + 1, top - (i + 1) * 2, '_');
                }
                return b.Put(2, Ground - 1, 'S').Put(x + 20, top - 11, 'G');
            }
            case "slope-ledges":
            {
                // 3-tile ledges with a slope tile on the lip.
                for (int i = 0; i < 5; i++, x += 7)
                {
                    b.Fill(x, top - (i + 1) * 3, Width - 1, top - 1, '#');
                    b.Put(x, top - (i + 1) * 3, '/');
                }
                return b.Put(2, Ground - 1, 'S').Put(x + 20, top - 16, 'G');
            }
            case "drop-then-back":
            {
                // Off a ledge, then back under it (a landing followed by a turn), twice.
                b.Fill(0, Ground - 12, 40, Ground - 12, '#');           // top shelf
                b.Fill(30, Ground - 6, 70, Ground - 6, '#');            // middle shelf (reached by dropping off the top one at x=41)
                b.Fill(0, Ground - 11, 29, Ground - 1, '.');
                return b.Put(20, Ground - 13, 'S').Put(10, Ground - 1, 'G');
            }
            default: throw new ArgumentException(name);
        }
    }

    public static readonly string[] Courses =
    {
        "stairs-up2-tread3", "stairs-up2-tread4", "stairs-up2-tread6", "stairs-up3-tread4", "stairs-up4-tread5",
        "stairs-down2-tread3", "stairs-down3-tread4", "stairs-down4-tread3",
        "gaps2-island2", "gaps3-island3", "gaps3-island4", "gaps4-island6",
        "up2-then-step1", "up3-then-step1", "gap3-then-up2", "zigzag-up5", "zigzag-down4",
        "platform-stairs", "halfblock-stairs", "slope-ledges", "drop-then-back",
    };

    internal readonly record struct Result(int Ticks, bool Arrived, string? Hurt, int Stops, int StillTicks, int SlowTicks, int Replans, int Turns, int Ideal = 0);

    internal static Result Run(GridBuilder b, bool mirrored, Action<string>? log = null)
    {
        var rows = mirrored ? b.Rows.Select(FollowerIntegrationTests.Mirror).ToArray() : b.Rows;
        var (g, m) = ArrayTileGrid.Parse(rows);
        TilePoint start = m['S'], goal = m['G'];
        if (mirrored)
        {
            start = start with { X = start.X - 1 };
            goal = goal with { X = goal.X - 1 };
        }
        var phys = PlayerPhysics.Vanilla;
        var profile = Profile();
        var opts = new PathOptions(AllowDig: false, AllowBuild: false);
        var plan = Pathfinder.FindPath(g, start, goal, profile, opts);
        if (!plan.Success) return new(0, false, "no plan: " + plan.FailureReason, 0, 0, 0, 0, 0);
        log?.Invoke("plan: " + string.Join(" ", plan.Steps.Select(s => $"{s.Kind}{s.Pos}")));
        int turns = 0;
        float ideal = 20f;
        {
            var p = start;
            int last = 0;
            foreach (var s in plan.Steps)
            {
                int d = Math.Sign(s.Pos.X - p.X);
                if (d != 0 && last != 0 && d != last) turns++;
                if (d != 0) last = d;
                ideal += Math.Abs(s.Pos.X - p.X) * 16f / 3f;
                p = s.Pos;
            }
        }
        var sim = new MiniPhysics(g, start);
        var f = new PathFollower(plan.Steps, start: start, physics: phys);
        int replans = 0, stops = 0, still = 0, slow = 0;
        bool moved = false, wasStill = true;
        for (int t = 0; t < 6000; t++)
        {
            var o = f.Tick(sim.Kinematics, g);
            if (o.Status == FollowerStatus.Arrived) return new(t, true, sim.Hurt, stops, still, slow, replans, turns, (int)ideal);
            if (o.Status != FollowerStatus.Running)
            {
                log?.Invoke($"t={t} {o.Status} at {o.Current}");
                if (++replans > 6) return new(t, false, $"{o.Status} at {o.Current}", stops, still, slow, replans, turns);
                plan = Pathfinder.FindPath(g, sim.StandingTile, goal, profile, opts);
                if (!plan.Success) return new(t, false, "replan: " + plan.FailureReason, stops, still, slow, replans, turns);
                f = new PathFollower(plan.Steps, start: sim.StandingTile, physics: phys);
                continue;
            }
            sim.Step(o.Intent);
            if (sim.Hurt != null) return new(t, false, sim.Hurt, stops, still, slow, replans, turns);
            float sp = Math.Abs(sim.VX);
            bool ground = sim.VY == 0f;
            float distToGoal = Math.Abs(sim.X / 16f - (goal.X + PlayerPhysics.CenterOffset)) + Math.Abs(sim.Y / 16f + 2 - goal.Y);
            bool isStill = ground && sp < 0.2f;
            if (sp > 1f) moved = true;
            if (moved && distToGoal > 1.5f)
            {
                if (isStill) still++;
                if (isStill && !wasStill) stops++;
                if (sp < 2.7f) slow++;
            }
            wasStill = isStill;
            log?.Invoke($"t={t} {sim} | {o.Current?.Kind}{o.Current?.Pos} L{o.Intent.Left} R{o.Intent.Right} J{o.Intent.Jump}");
        }
        return new(6000, false, "timeout", stops, still, slow, replans, turns);
    }

    /// <summary>
    /// Measured (ticks over the ideal = path length at top speed; full stops): before the flowhook change (feat/v1
    /// e6f3992) 9328 ticks, 14 stops, 38 still ticks over the list; after 8381 ticks, 8 stops (4 of them the turns of
    /// zigzag-up5, 1 each in zigzag-down4 / drop-then-back: a turn; 2 in halfblock-stairs). Per course before → after:
    /// stairs-down3-tread4 533 → 379, stairs-down4-tread3 540 → 346, gaps3-island3 479 → 411, up2-then-step1 469 → 368,
    /// platform-stairs 430 → 351, halfblock-stairs 559 → 459, stairs-up2-tread3 536 → 463 (3 stops → 0). Tight stairs
    /// up (2-3 rows every 3-4 tiles) still lose speed against the next step's wall: there is no room for the run-up.
    /// </summary>
    [Fact]
    public void LandingsFlowIntoTheNextMove()
    {
        int total = 0, totalStops = 0, totalStill = 0;
        foreach (var c in Courses)
        {
            var r = Run(Course(c), false);
            var rm = Run(Course(c), true);
            total += r.Ticks;
            totalStops += r.Stops;
            totalStill += r.StillTicks;
            Assert.True(r.Arrived && rm.Arrived, $"{c}: {r.Hurt} / {rm.Hurt}");
            Assert.Null(r.Hurt);
            Assert.Equal(0, r.Replans);
            Assert.True(r.Stops <= Math.Max(r.Turns, c == "halfblock-stairs" ? 3 : 0), $"{c}: {r.Stops} full stops ({r.Turns} turns)");
            if (c.StartsWith("stairs-down") && c != "stairs-down2-tread3" || c.StartsWith("gaps") || c.Contains("then-step") || c == "platform-stairs")
                Assert.True(r.Ticks - r.Ideal <= 15, $"{c}: +{r.Ticks - r.Ideal} ticks over the ideal");
            output.WriteLine($"{c,-22} {r.Ticks,5} ticks (+{r.Ticks - r.Ideal,4})  stops {r.Stops,2} (turns {r.Turns})  still {r.StillTicks,3}  below 90% {r.SlowTicks,3}  mirrored {rm.Ticks,5}/{rm.Stops}" +
                             $"{(r.Arrived ? "" : " FAILED " + r.Hurt)}{(rm.Arrived ? "" : " MIRROR FAILED " + rm.Hurt)}{(r.Replans > 0 ? $" replans {r.Replans}" : "")}");
        }
        output.WriteLine($"total {total} ticks, {totalStops} stops, {totalStill} still ticks");
        Assert.True(total <= 8700, $"total {total} ticks");
    }

    [Theory]
    [InlineData("stairs-up2-tread3")]
    public void Trace(string course)
    {
        if (Environment.GetEnvironmentVariable("FLOW_TRACE") is not { } want) return;
        Run(Course(want.Length > 1 ? want : course), false, output.WriteLine);
    }
}
