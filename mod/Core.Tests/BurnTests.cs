using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Npc;
using Xunit;

namespace LlmPlayer.Core.Tests;

/// <summary>
/// Instance 0 died "Burnt to a crisp" in a Hellstone pit: mine_vein stood on and against the vein (Burning: 30 life a
/// second while in contact, wiki "Burning"), nothing reacted to the debuff, the attack's retreat had nowhere to run and
/// no heal was possible (Potion Sickness). The rules that came out of it: <see cref="HotRisk"/> (stands),
/// <see cref="BurnReflex"/> (step off at once), <see cref="SafeSpot"/> (where a retreat goes),
/// <see cref="EmergencyTrigger"/> (the LLM's emergency item), and their place in <see cref="ReflexArbiter"/>.
/// </summary>
public class BurnTests
{
    // Floor at row 6; '%' = hellstone (hot). A stand's feet row is 5.
    private static ArrayTileGrid Floor(string floorRow, params string[] above)
    {
        var rows = new List<string>();
        int w = floorRow.Length;
        for (int i = 0; i < 6 - above.Length; i++) rows.Add(new string('.', w));
        rows.AddRange(above);
        rows.Add(floorRow);
        rows.Add(new string('X', w));
        return ArrayTileGrid.Parse(rows.ToArray()).Grid;
    }

    [Fact]
    public void BoxTouchWithoutTheBurningDebuff_NeverStarts()
    {
        // Instance 0: walking past a Hellstone Brick beside the bridge the hitbox test (a pixel of slack) said "touching"
        // while vanilla didn't burn the player; the reflex stepped off every time. The debuff is vanilla's own touch test.
        var b = new BurnReflex();
        for (int t = 0; t < 30; t++) Assert.False(b.Tick(new BurnInputs(false, true, false, false, false)).Own);
        Assert.True(b.Tick(new BurnInputs(true, true, false, false, false)).Start);
    }

    [Fact]
    public void Touches_FloorWallAndCeiling_NotAColdStandTwoTilesOff()
    {
        var g = Floor("XXXX%%XXXXXX");
        Assert.True(HotRisk.Touches(g, new TilePoint(4, 5)));   // both feet on it
        Assert.True(HotRisk.Touches(g, new TilePoint(3, 5)));   // one foot on it
        Assert.False(HotRisk.Touches(g, new TilePoint(2, 5)));  // beside it: the corner tile only
        Assert.True(HotRisk.Touches(g, new TilePoint(2, 5), margin: true));
        Assert.False(HotRisk.Touches(g, new TilePoint(1, 5), margin: true));
        Assert.False(HotRisk.Touches(g, new TilePoint(7, 5), margin: true));

        var wall = Floor("XXXXXXXXXXXX", "....%.......", "....%.......", "....%.......");
        Assert.True(HotRisk.Touches(wall, new TilePoint(2, 5)));   // body 2..3, the wall at 4
        Assert.True(HotRisk.Touches(wall, new TilePoint(5, 5)));   // body 5..6, the wall at 4
        Assert.False(HotRisk.Touches(wall, new TilePoint(6, 5)));

        var roof = Floor("XXXXXXXXXXXX", "....%%......", "............", "............", "............");
        Assert.True(HotRisk.Touches(roof, new TilePoint(4, 5)));   // right over the head
        Assert.False(HotRisk.Touches(roof, new TilePoint(7, 5)));
    }

    [Fact]
    public void TouchesBox_CountsEdgesAndCorners_LikeVanilla()
    {
        var g = Floor("XXXX%%XXXXXX");
        // Hitbox 20 x 42 px standing on row 6 (top at 96 px): bottom = 96.
        float top = 96f - 42f;
        Assert.True(HotRisk.TouchesBox(g, 4 * 16f, top, 20f, 42f));          // on it
        Assert.True(HotRisk.TouchesBox(g, 4 * 16f - 20f, top, 20f, 42f));    // right edge flush with the seam: the corner counts
        Assert.False(HotRisk.TouchesBox(g, 4 * 16f - 26f, top, 20f, 42f));   // 6 px off (the middle of the next stand)
        Assert.False(HotRisk.TouchesBox(g, 4 * 16f, top - 40f, 20f, 42f));   // well above it (a jump)
        Assert.Equal(new TilePoint(4, 6), HotRisk.TouchedTile(g, 4 * 16f, top, 20f, 42f));
    }

    [Fact]
    public void SafeStands_AreOffTheHotBlocks_AndOffTheLava()
    {
        // Hot strip 4..5, a lava pool 9..10 in the floor row.
        var g = Floor("XXXX%%XXXLLXXXX");
        var stands = HotRisk.SafeStands(g, new TilePoint(4, 5), 8);
        Assert.Contains(new TilePoint(1, 5), stands);
        Assert.DoesNotContain(new TilePoint(6, 5), stands);  // floor 6..7 is cold, but its corner tile 5 is hot
        Assert.Contains(new TilePoint(7, 5), stands);
        Assert.DoesNotContain(new TilePoint(4, 5), stands);
        Assert.DoesNotContain(new TilePoint(3, 5), stands);
        Assert.DoesNotContain(new TilePoint(8, 5), stands);  // one foot over the lava
        Assert.DoesNotContain(new TilePoint(9, 5), stands);
        Assert.Equal(new TilePoint(1, 5), HotRisk.Nearest(stands.Where(s => s.X < 4), new TilePoint(4, 5)));
    }

    // ---- BurnReflex --------------------------------------------------------------------------------------------

    private static BurnInputs In(bool burning = false, bool hot = false, bool lava = false, bool onFire = false, bool water = false,
        bool running = false, bool ok = false) => new(burning, hot, lava, onFire, water, running, ok);

    [Fact]
    public void Burning_StartsAWalk_OwnsTheControlsUntilItEnds()
    {
        var b = new BurnReflex();
        Assert.Equal(default, b.Tick(In()));
        var d = b.Tick(In(burning: true, hot: true));
        Assert.True(d.Start);
        Assert.True(d.Own);
        Assert.Equal(BurnCause.HotBlock, d.Cause);
        for (int t = 0; t < 30; t++)
        {
            d = b.Tick(In(burning: true, hot: true, running: true));
            Assert.True(d.Own);
            Assert.False(d.Start);
        }
        d = b.Tick(In(burning: true, running: false, ok: true));
        Assert.True(d.Ended);
        Assert.True(d.Ok);
        Assert.False(d.Own);
    }

    [Fact]
    public void BurningLingersAfterTheContact_NoSecondWalkForIt_ButANewContactStartsOne()
    {
        var b = new BurnReflex();
        b.Tick(In(burning: true, hot: true));
        b.Tick(In(burning: true, running: false, ok: true));
        // The debuff alone (vanilla keeps it a moment after the contact ends): nothing.
        for (int t = 0; t < BurnReflex.LingerTicks - 1; t++) Assert.False(b.Tick(In(burning: true)).Own);
        // Touching again: at once.
        Assert.True(b.Tick(In(burning: true, hot: true)).Start);
    }

    [Fact]
    public void Lava_WithoutImmunity_StartsAWalk_WhateverElse()
    {
        var b = new BurnReflex();
        var d = b.Tick(In(lava: true, onFire: true));
        Assert.True(d.Start);
        Assert.Equal(BurnCause.Lava, d.Cause);
    }

    [Fact]
    public void OnFireAlone_OnlyMovesWithWaterNear_AndOnlyOnce()
    {
        var b = new BurnReflex();
        Assert.False(b.Tick(In(onFire: true)).Own);
        var d = b.Tick(In(onFire: true, water: true));
        Assert.True(d.Start);
        Assert.Equal(BurnCause.OnFire, d.Cause);
        b.Tick(In(onFire: true, water: true, running: false, ok: true));
        // Still on fire for a tick or two in the water: no second walk.
        for (int t = 0; t < 200; t++) Assert.False(b.Tick(In(onFire: true, water: true)).Own);
        // Out, and on fire again later: a new one.
        b.Tick(In());
        Assert.True(b.Tick(In(onFire: true, water: true)).Start);
    }

    [Fact]
    public void AWalkThatRunsTooLong_IsDropped_AndRetriedAfterAWait()
    {
        var b = new BurnReflex();
        b.Tick(In(burning: true, hot: true));
        BurnDecision d = default;
        int t = 0;
        for (; t < 2000; t++)
        {
            d = b.Tick(In(burning: true, hot: true, running: true));
            if (d.Ended) break;
        }
        Assert.Equal(BurnReflex.MaxTicks, t);
        Assert.False(d.Ok);
        for (int w = 0; w < BurnReflex.RetryTicks - 1; w++) Assert.False(b.Tick(In(burning: true, hot: true)).Own);
        Assert.True(b.Tick(In(burning: true, hot: true)).Start);
    }

    [Fact]
    public void ThreeFailedTries_GiveUpForAWhile_SoTheControlsAreNeverHeldForGood()
    {
        var b = new BurnReflex();
        int gaveUp = 0, owned = 0;
        bool running = false;
        for (int t = 0; t < BurnReflex.GiveUpTicks; t++)
        {
            var d = b.Tick(In(burning: true, hot: true, running: running, ok: false));
            if (d.Start) { running = false; var no = b.NoWay(); if (no.GaveUp) gaveUp++; continue; } // no safe stand at all
            if (d.Own) owned++;
            if (d.GaveUp) gaveUp++;
        }
        Assert.Equal(1, gaveUp);
        Assert.Equal(0, owned);
    }

    [Fact]
    public void Deferred_IsNotAFailedTry_AndLooksAgainSoon()
    {
        // A fight goes on and no cold stand is close: the walk isn't started, without counting toward the give-up.
        var b = new BurnReflex();
        for (int round = 0; round < 10; round++)
        {
            var d = b.Tick(In(burning: true, hot: true));
            Assert.True(d.Start, $"round {round}");
            b.Defer(20);
            Assert.False(b.Active);
            for (int t = 0; t < 19; t++) Assert.False(b.Tick(In(burning: true, hot: true)).Own);
        }
    }

    // ---- ReflexArbiter: survival order -------------------------------------------------------------------------

    private static ReflexInputs Calm(TaskPhase phase = TaskPhase.Defendable) =>
        new(phase, AutoDefend: true, ThreatInReach: false, Life: 400, LifeMax: 400, HealThreshold: 0.5f, PotionSick: false,
            HasHealingPotion: true, BreathMax: 200, Breath: 200);

    [Fact]
    public void Burn_OwnsTheControls_OverTheDefence_AndOverBusyTasks()
    {
        var a = new ReflexArbiter();
        Assert.True(a.Tick(Calm() with { ThreatInReach = true }).Defend);
        var d = a.Tick(Calm() with { ThreatInReach = true, Burn = true });
        Assert.True(d.Burn);
        Assert.False(d.Defend);
        Assert.True(d.DefendEnded);
        Assert.True(d.OwnsControls);
        Assert.True(a.Tick(Calm(TaskPhase.Busy) with { Burn = true }).Burn);
        // The fire out: the defence takes over again.
        Assert.True(a.Tick(Calm() with { ThreatInReach = true }).Defend);
    }

    [Fact]
    public void Surfacing_ComesBeforeBurning_AndQuickHealStillFires()
    {
        var a = new ReflexArbiter();
        var d = a.Tick(Calm() with { HeadInLiquid = true, Breath = 20, Burn = true, Life = 100 });
        Assert.True(d.Surface);
        Assert.False(d.Burn);
        Assert.True(d.QuickHeal);
        var a2 = new ReflexArbiter();
        Assert.True(a2.Tick(Calm() with { Burn = true, Life = 100 }).QuickHeal);
    }

    [Fact]
    public void TheEmergencyItem_IsAboveEverything_WhileItsUseRuns()
    {
        var a = new ReflexArbiter();
        var d = a.Tick(Calm() with { HeadInLiquid = true, Breath = 20, Burn = true, ThreatInReach = true, Emergency = true });
        Assert.True(d.Emergency);
        Assert.False(d.Surface);
        Assert.False(d.Burn);
        Assert.False(d.Defend);
        Assert.True(d.OwnsControls);
    }

    // ---- EmergencyTrigger --------------------------------------------------------------------------------------

    [Fact]
    public void Emergency_FiresBelowTheThreshold_OncePerEmergency()
    {
        var e = new EmergencyTrigger();
        Assert.False(e.Tick(60, 400, 0.12f, hasItem: true));       // 15 %
        Assert.True(e.Tick(40, 400, 0.12f, hasItem: true));        // 10 %
        e.Used(ok: true);
        // At home with the same life: not another one.
        for (int t = 0; t < 2000; t++) Assert.False(e.Tick(40, 400, 0.12f, true));
        Assert.True(e.Spent);
        // Healed up, then low again: armed.
        Assert.False(e.Tick(300, 400, 0.12f, true));
        Assert.True(e.Tick(30, 400, 0.12f, true));
    }

    [Fact]
    public void Emergency_NoItem_OrOff_OrDead_NeverFires_AndARefusedUseIsRetriedLater()
    {
        var e = new EmergencyTrigger();
        Assert.False(e.Tick(10, 400, 0.12f, hasItem: false));
        Assert.False(e.Tick(10, 400, 0f, hasItem: true));
        Assert.False(e.Tick(0, 400, 0.12f, hasItem: true));
        Assert.True(e.Tick(10, 400, 0.12f, true));
        e.Used(ok: false, refused: true); // the teleport guard refused
        for (int t = 0; t < EmergencyTrigger.RetryTicks - 1; t++) Assert.False(e.Tick(10, 400, 0.12f, true));
        Assert.True(e.Tick(10, 400, 0.12f, true));
    }

    [Fact]
    public void Emergency_AFailedUse_IsRetriedWithinAQuarterSecond()
    {
        // Instance 0 (Basilisks): "the game didn't use Recall Potion" at 21 life, "retrying in 5 s", dead a second later.
        var e = new EmergencyTrigger();
        Assert.True(e.Tick(21, 400, 0.25f, true));
        e.Used(ok: false);
        var c = e.Check(21, 400, 0.25f, true);
        Assert.False(c.Fire);
        Assert.Contains("retrying", c.Skip);
        for (int t = 0; t < EmergencyTrigger.FailRetryTicks - 2; t++) Assert.False(e.Tick(21, 400, 0.25f, true));
        Assert.True(e.Tick(21, 400, 0.25f, true));
        Assert.True(EmergencyTrigger.FailRetryTicks <= 15);
    }

    [Fact]
    public void Emergency_FiresEarly_WhenNoHealCanHelp_AndTwoBigHitsWouldKill()
    {
        // The real sequence, Potion Sickness on, Basilisk hits of ~50: 152 -> 90 -> 26 -> dead, emergency_below 0.12.
        var e = new EmergencyTrigger();
        Assert.False(e.Tick(152, 400, 0.12f, true, recentMaxHit: 54, canHeal: false)); // 152 > 2 x 54
        var c = e.Check(90, 400, 0.12f, true, recentMaxHit: 54, canHeal: false);       // above 48, but two hits kill
        Assert.True(c.Fire);
        Assert.Contains("hits", c.Why);
        // A heal possible: the quick-heal comes first, only the LLM's threshold counts.
        var f = new EmergencyTrigger();
        Assert.False(f.Tick(90, 400, 0.12f, true, recentMaxHit: 54, canHeal: true));
        // No recent hit: only the threshold.
        Assert.False(f.Tick(90, 400, 0.12f, true, recentMaxHit: 0, canHeal: false));
    }

    [Fact]
    public void Emergency_Check_SaysWhyNot_WhileInDanger()
    {
        var e = new EmergencyTrigger();
        Assert.False(e.Check(300, 400, 0.25f, true).Danger);
        var c = e.Check(50, 400, 0.25f, hasItem: false);
        Assert.True(c.Danger);
        Assert.False(c.Fire);
        Assert.Contains("not in the inventory", c.Skip);
        Assert.True(e.Tick(50, 400, 0.25f, true));
        e.Used(ok: true);
        Assert.Contains("already used", e.Check(50, 400, 0.25f, true).Skip);
    }

    [Fact]
    public void RecentHits_MaxWithinTheWindow()
    {
        var h = new RecentHits();
        h.Note(100, 40);
        h.Note(200, 54);
        h.Note(250, 30);
        Assert.Equal(54, h.MaxSince(300, 300));
        Assert.Equal(30, h.MaxSince(520, 300)); // the 54 at 200 is 320 ticks old
        Assert.Equal(0, h.MaxSince(1000, 300));
    }

    [Fact]
    public void DecisionThrottle_LogsChanges_AndRepeatsAfterTenSeconds()
    {
        var d = new DecisionThrottle();
        Assert.True(d.ShouldLog("heal", "sick", 10));
        Assert.False(d.ShouldLog("heal", "sick", 20));
        Assert.True(d.ShouldLog("heal", "none", 21));
        Assert.True(d.ShouldLog("heal", "none", 21 + DecisionThrottle.RepeatTicks));
        d.Clear("heal");
        Assert.True(d.ShouldLog("heal", "none", 21 + DecisionThrottle.RepeatTicks + 1));
    }

    [Fact]
    public void Emergency_Teleporters_ObeyTheTeleportGuard()
    {
        // The reflex asks the same guard use_item does: never while Horrified or with Queen Bee alive.
        Assert.NotNull(TeleportGuard.Refusal("RecallPotion", "Recall Potion", horrified: true, Array.Empty<string>(), force: false));
        Assert.NotNull(TeleportGuard.Refusal("RecallPotion", "Recall Potion", horrified: false, new[] { "QueenBee" }, force: false));
        Assert.Null(TeleportGuard.Refusal("RecallPotion", "Recall Potion", horrified: false, new[] { "EyeofCthulhu" }, force: false));
        Assert.Null(TeleportGuard.Refusal("GreaterHealingPotion", "Greater Healing Potion", horrified: true, new[] { "QueenBee" }, force: false));
    }

    // ---- SafeSpot ----------------------------------------------------------------------------------------------

    [Fact]
    public void SafeSpot_InAPit_PicksAStandOutOfIt_AwayFromTheAttacker_NeverHotOrOverLava()
    {
        // A pit (x 12..17, 3 deep) in a floor at row 12; hellstone at 22..24 and lava at 27..29 on the attacker's side.
        var (g, m) = ArrayTileGrid.Parse(
            "........................................",
            "........................................",
            "........................................",
            "........................................",
            "........................................",
            "........................................",
            "........................................",
            "........................................",
            "........................................",
            "........................................",
            "........................................",
            "........................................",
            "XXXXXXXXXXXX......XXXX%%%XXLLLXXXXXXXXXX",
            "XXXXXXXXXXXX......XXXXXXXXXXXXXXXXXXXXXX",
            "XXXXXXXXXXXX..S...XXXXXXXXXXXXXXXXXXXXXX",
            "XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX");
        var here = m['S'];
        var hostiles = new List<(float X, float Y)> { (26f, 6f) };
        var picks = SafeSpot.Pick(g, here, hostiles);
        Assert.NotEmpty(picks);
        Assert.All(picks, s =>
        {
            Assert.True(HotRisk.SafeStand(g, s), $"{s} is not a safe stand");
            Assert.True(s.X < here.X, $"{s} is toward the attacker");
        });
        Assert.Equal(11, picks[0].Y); // up on the floor, out of the pit
    }

    [Fact]
    public void SafeSpot_NothingBetterThanStaying_PicksNothing()
    {
        // A 4-wide ledge between walls: every stand is as near the attacker.
        var (g, m) = ArrayTileGrid.Parse(
            "XXXXXXXXXX",
            "XXX....XXX",
            "XXX....XXX",
            "XXX.S..XXX",
            "XXXXXXXXXX");
        Assert.Empty(SafeSpot.Pick(g, m['S'], new List<(float X, float Y)> { (5f, 1f) }));
    }

    // ---- LavaDive (lava immunity and its clock) ----------------------------------------------------------------

    [Fact]
    public void LavaDive_ReflexesStandDown_OnlyForTasksThatWorkInLava_WhileTheBuffHasTime()
    {
        int plenty = 3 * 60 * 60;
        Assert.True(LavaDive.StandDown(immune: true, plenty, depth: 2, "mine_vein"));
        Assert.True(LavaDive.StandDown(true, plenty, 0, "mine_area"));
        Assert.False(LavaDive.StandDown(true, plenty, 2, "move_to"));      // in lava by accident: walk out
        Assert.False(LavaDive.StandDown(true, plenty, 2, null));           // idle
        Assert.False(LavaDive.StandDown(false, plenty, 2, "mine_vein"));   // not immune
        Assert.False(LavaDive.StandDown(true, LavaDive.LeaveTicks - 1, 0, "mine_vein")); // the buff is ending
    }

    [Fact]
    public void LavaDive_MustLeave_At30s_PlusTwoSecondsPerRowOfDepth_AndADiveNeedsAMarginOnTop()
    {
        Assert.False(LavaDive.MustLeave(inLava: true, immune: true, 31 * 60, depth: 0));
        Assert.True(LavaDive.MustLeave(true, true, 29 * 60, 0));
        Assert.True(LavaDive.MustLeave(true, true, 45 * 60, depth: 10));   // 30 + 20 s
        Assert.False(LavaDive.MustLeave(false, true, 5 * 60, 0));          // not in lava: nothing to leave
        Assert.False(LavaDive.MustLeave(true, true, int.MaxValue, 30));    // immunity without a clock
        Assert.Equal(45 * 60, LavaDive.EnterTicks(0));
        Assert.Equal((45 + 8) * 60, LavaDive.EnterTicks(4));
        Assert.True(LavaDive.EnterTicks(3) > LavaDive.LeaveAt(3));
    }

    [Fact]
    public void LavaDive_Depth_CountsTheLavaRowsOverTheHead()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "X.......X",
            "XLLLLLLLX",
            "XLLLLLLLX",
            "XLLLLLLLX",
            "XLLLLLLLX",
            "XLLSLLLLX",
            "XXXXXXXXX");
        Assert.Equal(3, LavaDive.Depth(g, m['S']));          // body rows 3..5: the head row and two more are lava
        Assert.True(LavaDive.InLava(g, new TilePoint(3, 3))); // waist-deep: feet row 3, body 1..3
        Assert.Equal(0, LavaDive.Depth(g, new TilePoint(3, 2)));
        Assert.False(LavaDive.InLava(g, new TilePoint(3, -2)));
    }

    [Fact]
    public void RimGuard_ALavaPoolsRim_IsAnEdge_UnlessLavaImmune()
    {
        // Floor at row 3, a lava pool 2 deep from column 8 on.
        var (g, m) = ArrayTileGrid.Parse(
            "................",
            "................",
            "...S............",
            "XXXXXXXXLLLLLLLL",
            "XXXXXXXXLLLLLLLL",
            "XXXXXXXXXXXXXXXX");
        var s = m['S'];
        Assert.Equal(3, RimGuard.EdgeDistance(g, s, 1, safeFall: 25));
        Assert.Equal(int.MaxValue, RimGuard.EdgeDistance(g, s, 1, safeFall: 25, lavaIsEdge: false));
    }

    [Fact]
    public void LavaDive_AStandOverOrInADeepLake_NeedsDryGroundNearItsFloor()
    {
        // A shaft 4 wide with lava at its bottom, walls 20 rows high: a platform stand in the shaft is over lava, the
        // body would end on the lake's floor, and nothing dry lies within 14 rows above that.
        var rows = new List<string>();
        rows.Add("....................");
        rows.Add("....................");
        rows.Add("....................");
        rows.Add("XXXXXXXX....XXXXXXXX"); // ground level, row 3
        for (int i = 0; i < 16; i++) rows.Add("XXXXXXXX....XXXXXXXX");
        for (int i = 0; i < 6; i++) rows.Add("XXXXXXXXLLLLXXXXXXXX");
        rows.Add("XXXXXXXXXXXXXXXXXXXX");
        var g = ArrayTileGrid.Parse(rows.ToArray()).Grid;
        var inShaft = new TilePoint(9, 6);            // a stand to be built in the shaft, a few rows down
        Assert.True(LavaDive.OverLava(g, inShaft));
        Assert.False(LavaDive.OverLava(g, new TilePoint(3, 2))); // on the ground beside it
        var bottom = LavaDive.Bottom(g, inShaft);
        Assert.Equal(new TilePoint(9, 25), bottom);
        Assert.False(LavaDive.WayOut(g, bottom!.Value));
        // The same lake only 4 rows under the ground: the bank is in reach.
        var shallow = ArrayTileGrid.Parse(
            "....................",
            "....................",
            "....................",
            "XXXXXXXXLLLLXXXXXXXX",
            "XXXXXXXXLLLLXXXXXXXX",
            "XXXXXXXXLLLLXXXXXXXX",
            "XXXXXXXXLLLLXXXXXXXX",
            "XXXXXXXXXXXXXXXXXXXX").Grid;
        var floor = LavaDive.Bottom(shallow, new TilePoint(9, 2));
        Assert.Equal(new TilePoint(9, 6), floor);
        Assert.True(LavaDive.WayOut(shallow, floor!.Value));
    }

    [Fact]
    public void LavaDive_UnseenDepthUnderAStand_CountsAsLava_AndHasNoKnownBottom()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "..S.....",
            "XX..XXXX",
            "XX??XXXX",
            "XX??XXXX");
        Assert.True(LavaDive.OverLava(g, m['S']));
        Assert.Null(LavaDive.Bottom(g, m['S']));
    }

    [Fact]
    public void StepSafety_NeverOntoOrAgainstAHotBlock()
    {
        // Floor at row 3: plain rock, then a Hellstone Brick strip from column 6.
        var (g, m) = ArrayTileGrid.Parse(
            "............",
            "............",
            "...S........",
            "XXXXXX%%%%XX");
        var s = m['S'];
        Assert.True(StepSafety.IsSafe(g, s, -1));
        Assert.True(StepSafety.IsSafe(g, new TilePoint(2, 2), 1));        // the next two columns, 4 and 5, are rock
        Assert.False(StepSafety.IsSafe(g, s, 1));                         // columns 5 and 6: 6 is hot floor
        Assert.False(StepSafety.IsSafe(g, new TilePoint(4, 2), 1));       // 6 and 7: hot floor
        // A hot block in body height (a wall to press against).
        var (w, mw) = ArrayTileGrid.Parse(
            "............",
            ".....%......",
            "..S..%......",
            "XXXXXXXXXXXX");
        Assert.False(StepSafety.IsSafe(w, new TilePoint(3, 2), 1));
        Assert.True(StepSafety.IsSafe(w, mw['S'], -1));
    }
}
