using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Observe;

namespace LlmPlayer.Core.Tests;

/// <summary>PlayMetrics: the bot's own efficiency numbers and flags, fed synthetic ticks that rebuild the behaviours
/// the user had to point out (slowing at ledges, wading through webs, dodging without attacking, …) next to the fixed
/// behaviour, which must stay unflagged.</summary>
public class PlayMetricsTests
{
    private long _tick = 1000;

    private static MetricSample Walk(string kind = "move_to", float vx = 3f, int run = 1) => new()
    {
        Kind = kind, RunId = run, VelX = vx, MaxSpeed = 3f, RunAccel = 0.08f, OnPath = true, Flat = true, WallMs = 16.7,
    };

    /// <summary>n ticks of walking; the position follows the velocity.</summary>
    private void Run(PlayMetrics m, int n, Func<int, MetricSample> at)
    {
        for (int i = 0; i < n; i++)
        {
            var s = at(i);
            _x += s.VelX / 16f;
            s.X = _x;
            s.TileX = (int)_x;
            m.Sample(s, _tick++);
        }
    }

    private float _x;

    [Fact]
    public void FullSpeedWalkIsNotFlagged()
    {
        var m = new PlayMetrics();
        Run(m, 30, i => Walk(vx: i * 0.1f)); // start-up acceleration is within the grace
        Run(m, 1200, _ => Walk());
        var r = m.Report();
        Assert.Equal(0, r.Kinds["move_to"].GetValueOrDefault("slowTicks"));
        Assert.DoesNotContain(r.Flags, f => f.Contains("half speed"));
        Assert.Equal(1230, m.Get("move_to", Metric.Ticks));
    }

    [Fact]
    public void SlowingDownAtEveryLedgeIsFlagged()
    {
        // The old behaviour: 25 ticks at 0.8 px/tick before each jump, every 90 ticks.
        var m = new PlayMetrics();
        Run(m, 1800, i => Walk(vx: i % 90 < 25 && i > 60 ? 0.8f : 3f));
        var r = m.Report();
        Assert.True(r.Kinds["move_to"]["slowPct"] > 20, $"slowPct {r.Kinds["move_to"]["slowPct"]}");
        Assert.Contains(r.Flags, f => f.StartsWith("move_to:") && f.Contains("below half speed on flat ground") && f.Contains("e.g. at ("));
    }

    [Fact]
    public void StopsMidPathCountButPlannedWaitsDoNot()
    {
        var m = new PlayMetrics();
        // Five stops: 60 ticks running, 30 standing still.
        Run(m, 450, i => Walk(vx: i % 90 < 60 ? 3f : 0f));
        Assert.Equal(5, m.Get("move_to", Metric.Stops));
        // Digging (a planned wait): standing still there is expected.
        var m2 = new PlayMetrics();
        Run(m2, 450, i => i % 90 < 60 ? Walk() : Walk(vx: 0f) with { PlannedWait = true });
        Assert.Equal(0, m2.Get("move_to", Metric.Stops));
        Assert.Equal(0, m2.Get("move_to", Metric.SlowTicks));
    }

    [Fact]
    public void KnockbackFromAHitIsNotTheWalksSlowdown()
    {
        var m = new PlayMetrics();
        Run(m, 100, _ => Walk());
        m.NoteHit(10, HitSource.Contact, false, _tick);
        Run(m, 30, _ => Walk(vx: -2f)); // knocked back
        Run(m, 100, _ => Walk());
        Assert.Equal(0, m.Get("move_to", Metric.SlowTicks));
        Assert.Equal(0, m.Get("move_to", Metric.Stops));
    }

    [Fact]
    public void WadingThroughCobwebsIsFlagged()
    {
        var m = new PlayMetrics();
        Run(m, 200, _ => Walk());
        Run(m, 120, _ => Walk(vx: 1f) with { InWeb = true });
        var r = m.Report();
        Assert.Equal(120, m.Get("move_to", Metric.WebTicks));
        Assert.Equal(0, m.Get("move_to", Metric.SlowTicks)); // webs are their own number, not "slow on flat ground"
        Assert.Contains(r.Flags, f => f.Contains("cobwebs"));
        // Cut on the way (the fix): no web ticks, no flag.
        var ok = new PlayMetrics();
        Run(ok, 320, _ => Walk());
        Assert.DoesNotContain(ok.Report().Flags, f => f.Contains("cobwebs"));
    }

    [Fact]
    public void WingedJumpsClimbingFarAboveBothEndsAreFlagged()
    {
        // A level jump (feet row 50 to 50): a held plain jump peaks 5.8 up, a winged one held to its apex ~40.
        void Hop(PlayMetrics m, float peak)
        {
            Run(m, 40, i => Walk() with { Y = 50f - peak * MathF.Sin(i / 40f * MathF.PI), VelY = -1f, Flat = false });
            Run(m, 5, _ => Walk() with { Y = 50f });
        }
        var bad = new PlayMetrics();
        for (int i = 0; i < 3; i++) Hop(bad, 40f);
        Assert.Equal(3, bad.Get("move_to", Metric.Overshoots));
        Assert.Contains(bad.Report().Flags, f => f.Contains("climbed more than 6 tiles"));
        var ok = new PlayMetrics();
        for (int i = 0; i < 3; i++) Hop(ok, 5.8f);
        Assert.Equal(0, ok.Get("move_to", Metric.Overshoots));
    }

    [Fact]
    public void LeftRightReversalsInTheAirAreFlagged()
    {
        // 2 s airborne on a path: pressing Left and Right on alternate ticks (the sprite flutters) vs one steady key.
        var bad = new PlayMetrics();
        Run(bad, 120, i => Walk() with { VelY = -5f, Flat = false, MoveKey = i % 2 == 0 ? 1 : -1 });
        Assert.Equal(119, bad.Get("move_to", Metric.AirFlips));
        Assert.Contains(bad.Report().Flags, f => f.Contains("Left/Right reversals"));
        var ok = new PlayMetrics();
        Run(ok, 120, i => Walk() with { VelY = -5f, Flat = false, MoveKey = i < 100 ? 1 : 0 });
        Assert.Equal(0, ok.Get("move_to", Metric.AirFlips));
        Assert.Equal(120, ok.Get("move_to", Metric.AirTicks));
    }

    [Fact]
    public void WallAndCeilingBumpsInFlightAreFlagged()
    {
        // Airborne on a path: running into a wall (3 px/tick to 0 in a tick) or rising into a ceiling (-5 to 0.01), six
        // times; an air brake (-0.28 a tick) and a landing are no bumps.
        var bad = new PlayMetrics();
        for (int i = 0; i < 3; i++)
        {
            Run(bad, 5, _ => Walk() with { VelX = 3f, VelY = -4f, Flat = false });
            Run(bad, 2, _ => Walk() with { VelX = 0f, VelY = -4f, Flat = false });
            Run(bad, 5, _ => Walk() with { VelX = 0f, VelY = -5f, Flat = false });
            Run(bad, 2, _ => Walk() with { VelX = 0f, VelY = 0.01f, Flat = false, AirMode = "carry jump" });
        }
        Assert.Equal(6, bad.Get("move_to", Metric.AirBumps));
        // The example names the last bump's kind and what the follower was doing in the air.
        Assert.Contains(bad.Report().Flags, f => f.Contains("bumps in flight") && f.Contains("ceiling, carry jump"));
        var ok = new PlayMetrics();
        Run(ok, 12, i => Walk() with { VelX = 3f - 0.28f * i, VelY = 2f, Flat = false });
        Run(ok, 5, _ => Walk() with { VelX = 3f, VelY = 0f });
        // A rope grab while falling sideways (the snap zeroes vx) and the stop at a rope's top are no bumps.
        Run(ok, 2, _ => Walk() with { VelX = 2f, VelY = 3f, Flat = false });
        Run(ok, 2, _ => Walk() with { VelX = 0f, VelY = 3f, Flat = false, OnRope = true });
        Run(ok, 2, _ => Walk() with { VelX = 0f, VelY = -3f, Flat = false, OnRope = true });
        Run(ok, 2, _ => Walk() with { VelX = 0f, VelY = 0.01f, Flat = false, OnRope = true });
        Assert.Equal(0, ok.Get("move_to", Metric.AirBumps));
    }

    [Fact]
    public void AttackWalkingPastAHittableGoblinShowsLowUptime()
    {
        var m = new PlayMetrics();
        // attack walks somewhere for 10 s while a goblin is in reach, swinging a third of the time.
        Run(m, 600, i => Walk("attack") with { Hittable = true, WeaponUse = i % 3 == 0 });
        var r = m.Report();
        Assert.Equal(33.3, r.Kinds["attack"]["uptimePct"], 1);
        Assert.Contains(r.Flags, f => f.StartsWith("attack: attack uptime 33%") && f.Contains("hittable 600 ticks"));
        // Swinging whenever hittable: no flag.
        var ok = new PlayMetrics();
        Run(ok, 600, _ => Walk("attack") with { Hittable = true, WeaponUse = true });
        Assert.DoesNotContain(ok.Report().Flags, f => f.Contains("uptime"));
    }

    [Fact]
    public void DodgingWithoutAttackingAndDodgesEndingInHitsAreFlagged()
    {
        var m = new PlayMetrics();
        for (int d = 0; d < 5; d++)
        {
            for (int i = 0; i < 40; i++)
            {
                m.NoteEvasion(started: i == 0, evading: true);
                m.Sample(new MetricSample { Kind = "auto-defend", Hittable = true, WeaponUse = i % 4 == 0, WallMs = 16 }, _tick++);
                if (i == 20 && d < 3) m.NoteHit(12, HitSource.Contact, false, _tick);
            }
            Run(m, 60, _ => new MetricSample { Kind = "auto-defend", Hittable = true, WeaponUse = true });
        }
        Assert.Equal(5, m.Get("auto-defend", Metric.Dodges));
        Assert.Equal(3, m.Get("auto-defend", Metric.DodgeHits));
        Assert.Equal(150, m.Get("auto-defend", Metric.DodgeNoAttackTicks));
        var r = m.Report();
        Assert.Contains(r.Flags, f => f.StartsWith("auto-defend: 75% of dodge ticks without attacking"));
        Assert.Contains(r.Flags, f => f.StartsWith("auto-defend: 3 of 5 dodges still ended in a hit"));
        Assert.Equal(3, r.Kinds["auto-defend"]["contactHits"]);
    }

    [Fact]
    public void DeadTicksAreNotMeasured()
    {
        // Respawn time near the Vortex Pillar: the reflex "defends" the corpse, no weapon can be used.
        var m = new PlayMetrics();
        for (int i = 0; i < 600; i++)
        {
            m.NoteEvasion(started: i % 60 == 0, evading: true);
            m.Sample(new MetricSample { Kind = "auto-defend", Hittable = true, Dead = true, WallMs = 16 }, _tick++);
        }
        Assert.Equal(0, m.Get("auto-defend", Metric.HittableTicks));
        Assert.Equal(0, m.Get("auto-defend", Metric.DodgeTicks));
        Assert.Equal(0, m.Get("auto-defend", Metric.Dodges));
        Assert.DoesNotContain(m.Report().Flags, f => f.Contains("uptime") || f.Contains("dodge"));
    }

    [Fact]
    public void DodgeJumpsUnderALowCeilingAreCounted()
    {
        var m = new PlayMetrics();
        for (int i = 0; i < 200; i++)
        {
            m.NoteEvasion(false, true);
            m.Sample(new MetricSample { Kind = "auto-defend", JumpHeld = i % 20 < 5, LowCeiling = true }, _tick++);
        }
        Assert.Equal(10, m.Get("auto-defend", Metric.CeilingJumps));
        Assert.Contains(m.Report().Flags, f => f.Contains("dodge jumps under a low ceiling"));
    }

    private static IEnumerable<TilePoint> Line(int x0, int x1, int y) =>
        Enumerable.Range(0, Math.Abs(x1 - x0) + 1).Select(i => new TilePoint(x0 + Math.Sign(x1 - x0) * i, y));

    private static IEnumerable<TilePoint> Upper(int x0, int x1) => Line(x0, x1, -20); // route A: over the hill
    private static IEnumerable<TilePoint> Lower(int x0, int x1) => Line(x0, x1, 0); // route B: through the cave

    [Fact]
    public void RouteSwitchesAndOscillationsAreCounted()
    {
        var m = new PlayMetrics();
        Run(m, 1, _ => Walk());
        m.NotePlan(Upper(0, 60), null); // first plan: A
        Run(m, 30, _ => Walk());
        m.NotePlan(Lower(3, 60), Upper(3, 60)); // switch to B a few tiles in
        Run(m, 30, _ => Walk());
        m.NotePlan(Upper(6, 60), Lower(6, 60)); // back to A
        Run(m, 30, _ => Walk());
        m.NotePlan(Upper(9, 60), Upper(9, 60)); // the same route again: no switch
        Assert.Equal(3, m.Get("move_to", Metric.Replans));
        Assert.Equal(2, m.Get("move_to", Metric.RouteSwitches));
        Assert.Equal(1, m.Get("move_to", Metric.Oscillations));
        Assert.Contains(m.Report().Flags, f => f.Contains("route oscillation"));
    }

    [Fact]
    public void AReplanAfterTheOldPathWasCompletedIsNoSwitch()
    {
        var m = new PlayMetrics();
        Run(m, 1, _ => Walk());
        m.NotePlan(Lower(0, 30), null);
        m.NoteRouteDropped(Array.Empty<TilePoint>()); // arrived at the partial target
        m.NotePlan(Upper(30, 90), null);
        Assert.Equal(1, m.Get("move_to", Metric.Replans));
        Assert.Equal(0, m.Get("move_to", Metric.RouteSwitches));
        // Dropped while stuck with steps left: the next plan is compared with them.
        m.NoteRouteDropped(Upper(40, 90));
        m.NotePlan(Lower(40, 90), null);
        Assert.Equal(1, m.Get("move_to", Metric.RouteSwitches));
        // Dropped before a step was walked (explore_caves puts an opening off once it knows the builds its walk needs):
        // the next plan elsewhere is no route switch.
        m.NoteRouteDropped(Lower(40, 90));
        m.NoteRouteUnwalked();
        m.NotePlan(Upper(40, 90), null);
        Assert.Equal(1, m.Get("move_to", Metric.RouteSwitches));
    }

    [Fact]
    public void AFightsMovementIsNoDetour()
    {
        var m = new PlayMetrics();
        _x = 0;
        Run(m, 1, _ => Walk("attack"));
        m.NotePlan(Line(0, 40, 0), null);
        Run(m, 320, _ => Walk("attack", vx: 2f));
        Run(m, 320, _ => Walk("attack", vx: -2f));
        Run(m, 320, _ => Walk("attack", vx: 2f));
        m.NoteFinished("attack", 0);
        Assert.Equal(120, m.Report().Kinds["attack"]["walked"]);
        Assert.DoesNotContain(m.Report().Flags, f => f.Contains("first planned route"));
    }

    [Fact]
    public void WalkedDistanceIsComparedWithTheRouteAtTheEndOfARun()
    {
        var m = new PlayMetrics();
        _x = 0;
        Run(m, 1, _ => Walk());
        m.NotePlan(Line(0, 40, 0), null);
        // There and back and there again: 120 tiles for 40.
        Run(m, 320, _ => Walk(vx: 2f)); // 40 tiles
        Run(m, 320, _ => Walk(vx: -2f));
        Run(m, 320, _ => Walk(vx: 2f));
        m.NoteFinished("move_to", 0);
        var v = m.Report().Kinds["move_to"];
        Assert.Equal(1, v["runs"]);
        Assert.Equal(40, v["route"]);
        Assert.Equal(120, v["walked"]);
        Assert.Equal(3.0, v["walkPerRoute"], 1);
        Assert.Contains(m.Report().Flags, f => f.Contains("walked 3.0x the first planned route"));
    }

    [Fact]
    public void APausingReflexDoesNotEndTheRun()
    {
        var m = new PlayMetrics();
        _x = 0;
        Run(m, 1, _ => Walk());
        m.NotePlan(Line(0, 20, 0), null);
        Run(m, 160, _ => Walk());
        Run(m, 60, _ => new MetricSample { Kind = "auto-defend", RunId = 1 });
        Run(m, 160, _ => Walk());
        m.NoteFinished("move_to", 0);
        Assert.InRange(m.Get("move_to", Metric.WalkedCt), 5950, 6050); // 2 x 160 ticks at 3 px/tick
        Assert.Equal(60, m.Get("auto-defend", Metric.Ticks));
    }

    [Fact]
    public void ToolSwingsThatDoNothingAndPlaceableSwingsAreFlagged()
    {
        var judge = new SwingJudge();
        var m = new PlayMetrics();
        var t = new TilePoint(5, 5);
        for (int i = 0; i < 400; i++)
        {
            int anim = 20 - i % 20; // a swing every 20 ticks
            // The first 4 swings work (a hit lands mid-swing), then the tile takes none (out of real reach).
            bool landed = i % 20 == 5 && i < 80;
            if (judge.Observe(anim, tool: true, t, landed, "mine") is { } ok) m.NoteToolSwing(ok, judge.JudgedOwner);
            m.Sample(new MetricSample { Kind = "mine", RunId = 3, WallMs = 16 }, _tick++);
        }
        Assert.Equal(19, m.Get("mine", Metric.ToolSwings)); // the 20th is still open
        Assert.Equal(15, m.Get("mine", Metric.DeadSwings));
        m.Sample(new MetricSample { Kind = "mine", RunId = 3, PlaceableSwings = 2 }, _tick++);
        var r = m.Report();
        Assert.Contains(r.Flags, f => f.StartsWith("mine: 15 of 19 tool swings did no damage"));
        Assert.Contains(r.Flags, f => f.StartsWith("mine: 2 swing(s) with a placeable item"));
    }

    [Fact]
    public void SwingJudgeCreditsTheHitAtTheCursorOfTheUpdateNotTheTileTheAnimationStartedOn()
    {
        // Engine trace (Nightmare Pickaxe: a hit every 15 ticks, an animation every 19, digging down): the animation
        // restarted on the update whose hit broke the tile above; the cursor then moved to the tile below, where the
        // next hit landed 15 ticks later. The old judge watched the broken tile and counted that swing dead.
        var j = new SwingJudge();
        var above = new TilePoint(1, 1);
        var below = new TilePoint(1, 2);
        Assert.Null(j.Observe(19, true, above, landed: true, "move_to")); // a fresh swing: its first hit on its first update
        for (int a = 18; a >= 1; a--) Assert.Null(j.Observe(a, true, above, landed: false, "move_to"));
        Assert.True(j.Observe(19, true, above, landed: true, "move_to")); // restarts as the hit breaks the tile: the old swing's
        Assert.Null(j.Observe(18, true, null, landed: false, "move_to")); // the walk advances a step (no cursor for a tick)
        bool? v = null;
        for (int a = 17; a >= 1; a--) v ??= j.Observe(a, true, below, landed: a == 4, "move_to"); // hits the tile below
        Assert.Null(v);
        Assert.True(j.Observe(19, true, below, landed: false, "move_to"));
        Assert.Equal("move_to", j.JudgedOwner);
    }

    [Fact]
    public void SwingJudgeCutsASwingTakenOverBeforeItHitAndCountsItForWhoStartedIt()
    {
        var j = new SwingJudge();
        var t = new TilePoint(3, 3);
        Assert.Null(j.Observe(19, true, t, landed: true, "move_to"));
        Assert.Null(j.Observe(1, true, t, landed: false, "move_to"));
        Assert.True(j.Observe(19, true, t, landed: false, "move_to")); // first swing hit; the second opens
        Assert.Null(j.Observe(18, true, t, landed: false, "auto-defend", reflex: true)); // taken over before its hit: cut
        Assert.False(j.Open);
        for (int a = 17; a >= 0; a--) Assert.Null(j.Observe(a, true, t, false, "auto-defend")); // no new start while "use" is released
        // A swing that already hit when the driver changed keeps its verdict, counted for the kind that started it.
        Assert.Null(j.Observe(19, true, t, landed: true, "move_to"));
        Assert.Null(j.Observe(18, true, t, landed: false, "auto-defend", reflex: true));
        bool? v = null;
        for (int i = 0; i <= SwingJudge.JudgeTicks && v == null; i++) v = j.Observe(17, true, t, false, "auto-defend", reflex: true);
        Assert.True(v);
        Assert.Equal("move_to", j.JudgedOwner);
        // A task that ends after a swing that hit nothing (no reflex involved): still judged, dead, for that task.
        var k = new SwingJudge();
        Assert.Null(k.Observe(19, true, t, landed: false, "use_item"));
        v = null;
        for (int i = 0; i <= SwingJudge.JudgeTicks + 1 && v == null; i++) v = k.Observe(Math.Max(0, 18 - i), false, null, false, "idle");
        Assert.False(v);
        Assert.Equal("use_item", k.JudgedOwner);
    }

    [Fact]
    public void SwingJudgeOnlyJudgesToolsAWeaponShotDuringADigIsNotADeadSwing()
    {
        // Instance 0: "[metrics] dead tool swing (dig_column): Musket at (...) tile -1": the pickaxe's swing restarted as
        // its hit broke the tile, then passing fire took the hand (same task, no reflex) and shot the Musket.
        var j = new SwingJudge();
        var t = new TilePoint(3, 3);
        Assert.Null(j.Observe(19, true, t, landed: true, "dig_column"));
        Assert.Null(j.Observe(1, true, t, landed: false, "dig_column"));
        Assert.True(j.Observe(19, true, t, landed: true, "dig_column")); // broke the tile; the next swing opens
        Assert.Null(j.Observe(18, true, t, landed: false, "dig_column"));
        Assert.Null(j.Observe(36, false, t, landed: false, "dig_column")); // the Musket fires: the tool swing is cut
        Assert.False(j.Open);
        for (int a = 35; a >= 0; a--) Assert.Null(j.Observe(a, false, t, false, "dig_column"));
        for (int i = 0; i < SwingJudge.JudgeTicks + 5; i++) Assert.Null(j.Observe(0, false, null, false, "dig_column"));
        // A weapon's own use never opens a swing, and one that already hit keeps its verdict.
        Assert.Null(j.Observe(36, false, t, landed: false, "dig_column"));
        Assert.False(j.Open);
        Assert.Null(j.Observe(0, false, null, landed: false, "dig_column"));
        Assert.Null(j.Observe(19, true, t, landed: true, "dig_column"));
        Assert.True(j.Open);
        Assert.Null(j.Observe(0, true, t, landed: false, "dig_column"));
        Assert.True(j.Observe(36, false, t, landed: false, "dig_column") ?? j.Observe(35, false, t, false, "dig_column") ?? Drain(j));
        // The weapon in the hand before it fires (waiting for a line of sight) cuts the open swing too.
        var k = new SwingJudge();
        Assert.Null(k.Observe(19, true, t, landed: true, "mine"));
        Assert.Null(k.Observe(1, true, t, landed: false, "mine"));
        Assert.True(k.Observe(19, true, t, landed: false, "mine")); // the first swing hit; the second opens
        Assert.Null(k.Observe(0, false, t, landed: false, "mine", weapon: true));
        Assert.False(k.Open);
    }

    private static bool? Drain(SwingJudge j)
    {
        bool? v = null;
        for (int i = 0; i <= SwingJudge.JudgeTicks + 1 && v == null; i++) v = j.Observe(0, false, null, false, "dig_column");
        return v;
    }

    [Fact]
    public void SwingJudgeCountsASwingAtATileThatNeverChangesAsDead()
    {
        var j = new SwingJudge();
        var t = new TilePoint(1, 1);
        Assert.Null(j.Observe(10, true, t, false, "move_to")); // starts
        Assert.Null(j.Observe(5, true, t, false, "move_to"));
        Assert.False(j.Observe(10, true, t, false, "move_to")); // nothing changed: dead
        Assert.Null(j.Observe(5, true, t, true, "move_to")); // grass -> mud, or broken: landed
        Assert.True(j.Observe(10, true, t, false, "move_to"));
        Assert.Null(new SwingJudge().Observe(10, false, null, false, "idle")); // no tool: no swing
    }

    [Fact]
    public void ItemsCraftsAndDeathsAreFlagged()
    {
        var m = new PlayMetrics();
        Run(m, 10, _ => new MetricSample { Kind = "explore_caves", RunId = 4 });
        m.NoteDroppedFull();
        m.NoteCraftDropped(2);
        m.NoteDeath("Spiked Jungle Slime", 10, 20);
        var r = m.Report();
        Assert.Contains(r.Flags, f => f.StartsWith("explore_caves: 1 item(s) left on the ground (inventory full)"));
        Assert.Contains(r.Flags, f => f.StartsWith("craft: 2 crafted result(s) dropped"));
        Assert.Contains(r.Flags, f => f.StartsWith("1 death(s): Spiked Jungle Slime at (10,20)"));
        Assert.Equal("1 death(s): Spiked Jungle Slime at (10,20)", r.Flags[0]); // deaths come first
    }

    [Fact]
    public void HitsInAShaftAndWhileWalkingAreFlagged()
    {
        var m = new PlayMetrics();
        Run(m, 10, _ => new MetricSample { Kind = "dig_shaft", RunId = 5 });
        for (int i = 0; i < 4; i++) m.NoteHit(10, HitSource.Contact, inShaft: true, _tick);
        var r = m.Report();
        Assert.Contains(r.Flags, f => f.StartsWith("dig_shaft: 4 hits taken in a shaft"));
        Assert.Contains(r.Flags, f => f.StartsWith("dig_shaft: 4 hits taken while not fighting"));
    }

    [Fact]
    public void StandingStillWithNoInputIsFlagged()
    {
        var m = new PlayMetrics();
        Run(m, 1200, i => new MetricSample { Kind = "mine", RunId = 6, NoInput = i % 2 == 0 });
        Assert.Contains(m.Report().Flags, f => f.StartsWith("mine: 50% of ticks standing still with no input"));
        // wait is meant to stand still.
        var w = new PlayMetrics();
        Run(w, 1200, _ => new MetricSample { Kind = "wait", RunId = 6, NoInput = true });
        Assert.Empty(w.Report().Flags);
    }

    [Fact]
    public void IdleControlTimeIsFlagged()
    {
        var m = new PlayMetrics();
        Run(m, 2400, _ => new MetricSample { Kind = "idle" });
        Run(m, 2400, _ => Walk());
        Assert.Contains(m.Report().Flags, f => f.StartsWith("idle: 50% of AI-control time"));
    }

    [Fact]
    public void TheTenMinuteWindowForgetsOlderPlay()
    {
        var m = new PlayMetrics();
        Run(m, 3600 * 15, _ => Walk(vx: 0.5f) with { InWeb = true }); // 15 min in webs
        Run(m, 3600 * 12, _ => Walk()); // then 12 min clean
        Assert.Equal(3600 * 15, m.Get("move_to", Metric.WebTicks));
        Assert.Equal(0, m.Get("move_to", Metric.WebTicks, "10m"));
        Assert.True(m.Get("move_to", Metric.Ticks, "10m") is >= 3600 * 10 and <= 3600 * 11);
        Assert.DoesNotContain(m.Report("10m").Flags, f => f.Contains("cobwebs"));
        Assert.Contains(m.Report("session").Flags, f => f.Contains("cobwebs"));
        m.Reset();
        Assert.Equal(0, m.Get("move_to", Metric.Ticks));
        Assert.Empty(m.Report().Flags);
    }

    [Fact]
    public void ALoadedWorldWithAnEarlierTickCounterKeepsTheSession()
    {
        var m = new PlayMetrics();
        Run(m, 100, _ => Walk());
        _tick = 5;
        Run(m, 100, _ => Walk());
        Assert.Equal(200, m.Get("move_to", Metric.Ticks));
        Assert.Equal(100, m.Get("move_to", Metric.Ticks, "10m"));
    }

    [Fact]
    public void SampleDoesNotAllocate()
    {
        var m = new PlayMetrics();
        var kinds = new[] { "move_to", "auto-defend", "idle", "mine" };
        for (int i = 0; i < 4000; i++)
        {
            m.NoteEvasion(i % 50 == 0, i % 7 == 0);
            m.Sample(Walk(kinds[i / 1000]) with { Hittable = i % 3 == 0, InWeb = i % 11 == 0 }, _tick++);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20000; i++)
        {
            m.NoteEvasion(i % 50 == 0, i % 7 == 0);
            m.Sample(Walk(kinds[i % 4], vx: i % 9) with { Hittable = i % 3 == 0, InWeb = i % 11 == 0, X = i * 0.1f }, _tick++);
        }
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1024, "Sample allocated");
    }

    [Fact]
    public void LogLineIsCompact()
    {
        var m = new PlayMetrics();
        Run(m, 1800, i => Walk(vx: i % 90 < 25 && i > 60 ? 0.8f : 3f));
        string line = m.LogLine();
        Assert.StartsWith("[metrics] 10m: 30 s under AI control; move_to 30s | gaps: plan 0, task 0, chained 0 | flags: move_to:", line);
        Assert.DoesNotContain("\n", line);
    }
}
