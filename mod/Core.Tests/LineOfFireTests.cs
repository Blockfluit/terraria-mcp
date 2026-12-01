using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class LineOfFireTests
{
    // A cave floor at row 12 with a 2-tall bump at x 8 next to the player (S): the archer stands on the floor far right.
    private static (ArrayTileGrid G, Dictionary<char, TilePoint> M) Bump() => ArrayTileGrid.Parse(
        "########################################",
        "#......................................#",
        "#......................................#",
        "#......................................#",
        "#......................................#",
        "#......................................#",
        "#......................................#",
        "#......................................#",
        "#......................................#",
        "#.......#..............................#",
        "#.......#..............................#",
        "#....S..#..............................#",
        "########################################",
        "########################################");

    private static readonly (float X, float Y) Archer = (34.5f, 10.7f);

    [Fact]
    public void Clear_OpenLine_IsClear_ABlockOnIt_IsNot()
    {
        var (g, m) = Bump();
        var solid = LineOfFire.Solid(g);
        Assert.True(LineOfFire.Clear(solid, 12f, 10.7f, Archer.X, Archer.Y));
        var (cx, cy) = LineOfFire.Centre(m['S']);
        Assert.False(LineOfFire.Clear(solid, cx, cy, Archer.X, Archer.Y)); // the bump
        Assert.False(LineOfFire.Clear(solid, 20f, 11f, 20f, 13.5f)); // into the floor
    }

    [Fact]
    public void Clear_TheBoxCatchesACornerTheCentreLineMisses()
    {
        // A line passing 0.1 tile over a block's top: the centre misses it, the shot's box doesn't.
        Func<int, int, bool> solid = (x, y) => x == 5 && y == 5;
        Assert.True(LineOfFire.Clear(solid, 0f, 4.9f, 10f, 4.9f, half: 0f));
        Assert.False(LineOfFire.Clear(solid, 0f, 4.9f, 10f, 4.9f));
    }

    [Fact]
    public void Clear_ThroughAOneTileBunkerWindow()
    {
        // A stone box's wall at column 2 with a 1-tile window at row 9 (the body's middle row, player centre 9.69):
        // a level shot gets out to a pirate at the same height, a shot at one 6 rows lower hits the wall below.
        var stand = new TilePoint(3, 10);
        Func<int, int, bool> solid = (x, y) => x == 2 && y is >= 7 and <= 11 && y != 9;
        var (cx, cy) = LineOfFire.Centre(stand);
        Assert.True(LineOfFire.Clear(solid, cx, cy, -10f, 9.75f, stopTiles: 0.56f));
        Assert.False(LineOfFire.Clear(solid, cx, cy, -10f, 15.75f, stopTiles: 0.56f));
    }

    [Fact]
    public void ShotStands_StepsPastTheBump_NearestFirst()
    {
        var (g, m) = Bump();
        var here = m['S'];
        var stands = LineOfFire.ShotStands(g, here, Archer.X, Archer.Y, 40f, safeFall: 20);
        Assert.NotEmpty(stands);
        var solid = LineOfFire.Solid(g);
        Assert.All(stands, s =>
        {
            var (cx, cy) = LineOfFire.Centre(s);
            Assert.True(LineOfFire.Clear(solid, cx, cy, Archer.X, Archer.Y));
        });
        Assert.Equal(new TilePoint(9, 11), stands[0]);
        Assert.DoesNotContain(stands, s => s.X < 8);
    }

    [Fact]
    public void ShotStands_TargetOutOfRange_None()
    {
        var (g, m) = Bump();
        Assert.Empty(LineOfFire.ShotStands(g, m['S'], Archer.X, Archer.Y, 15f, safeFall: 20));
    }

    [Fact]
    public void FightStand_NeverNextToAFatalDrop()
    {
        // Floor at row 6 with a deep chasm at x 12..17.
        var rows = new List<string>();
        for (int y = 0; y < 6; y++) rows.Add("#" + new string('.', 28) + "#");
        for (int y = 6; y < 40; y++) rows.Add("############......############");
        rows.Add("##############################");
        var (g, _) = ArrayTileGrid.Parse(rows.ToArray());
        Assert.False(LineOfFire.FightStand(g, new TilePoint(10, 5), safeFall: 10)); // on the rim
        Assert.True(LineOfFire.FightStand(g, new TilePoint(3, 5), safeFall: 10)); // far from it
    }

    [Fact]
    public void ShooterAnswer_StartsOnlyAfterAHit_WithABlockedShooter_ThenCoolsDown()
    {
        var a = new ShooterAnswer();
        Assert.False(a.Tick(new ShooterInputs(Hit: false, Blocked: true, Walking: false))); // never hit: nothing
        Assert.True(a.Tick(new ShooterInputs(Hit: true, Blocked: true, Walking: false)));
        Assert.False(a.Started(hide: false));
        Assert.False(a.Tick(new ShooterInputs(false, true, Walking: true))); // walking
        a.Ended();
        Assert.False(a.Tick(new ShooterInputs(false, true, false))); // cooldown
        for (int i = 0; i < ShooterAnswer.CooldownTicks; i++) a.Tick(new ShooterInputs(false, false, false));
        Assert.True(a.Tick(new ShooterInputs(false, true, false))); // still within the hit memory
        a.Answered();
        Assert.False(a.Tick(new ShooterInputs(false, true, false))); // a hit landed on it: the fight works
    }

    [Fact]
    public void ShooterAnswer_HitsForgottenAfterTheMemory()
    {
        var a = new ShooterAnswer();
        a.Tick(new ShooterInputs(true, false, false));
        for (int i = 0; i < ShooterAnswer.HitMemoryTicks; i++) a.Tick(new ShooterInputs(false, false, false));
        Assert.False(a.Tick(new ShooterInputs(false, true, false)));
    }

    [Fact]
    public void ShooterAnswer_ALoopOfEpisodes_GivesUp()
    {
        var a = new ShooterAnswer();
        for (int k = 0; k < 10; k++) Assert.False(a.Started(hide: false)); // walks to a line of fire never count
        for (int k = 1; k < ShooterAnswer.LoopTries; k++) Assert.False(a.Started());
        Assert.True(a.Started());
        Assert.False(a.Started()); // counting starts over
    }

    [Fact]
    public void GuessSource_BackAlongTheShot_NoSteeperThan60Degrees()
    {
        var (x, y) = LineOfFire.GuessSource(10f, 10f, -11f, 0f); // flying left: it came from the right
        Assert.Equal(10f + LineOfFire.UnseenSourceTiles, x, 2);
        Assert.Equal(10f, y, 2);
        var (x2, y2) = LineOfFire.GuessSource(10f, 10f, -1f, 12f); // falling steeply from the upper right
        Assert.True(x2 > 10f && y2 < 10f);
        Assert.True((10f - y2) <= (x2 - 10f) * 1.74f);
    }

    [Fact]
    public void CoverStands_BehindTheBump_FromAShooterOnTheRight()
    {
        var (g, m) = Bump();
        var cover = LineOfFire.CoverStands(g, new TilePoint(10, 11), Archer.X, Archer.Y, safeFall: 20);
        Assert.NotEmpty(cover);
        Assert.All(cover, s => Assert.True(s.X < 8, $"{s} is not behind the bump"));
        Assert.Equal(new TilePoint(6, 11), cover[0]);
    }

    [Fact]
    public void UnseenHit_TwoWithinTheWindow()
    {
        var a = new ShooterAnswer();
        a.Tick(default);
        Assert.False(a.UnseenHit());
        for (int i = 0; i < ShooterAnswer.UnseenWindowTicks + 1; i++) a.Tick(default);
        Assert.False(a.UnseenHit()); // the first one is too old
        a.Tick(default);
        Assert.True(a.UnseenHit());
        Assert.False(a.UnseenHit()); // starts over
    }

    [Fact]
    public void WalkableStands_NotPastAFourTallPillar_ButOverALowStep()
    {
        var (g, m) = ArrayTileGrid.Parse(
            "############################",
            "#..........................#",
            "#..........................#",
            "#..........................#",
            "#.....#............#.......#",
            "#.....#............#.......#",
            "#.....#.......#....#.......#",
            "#.....#.....S.#....#.......#",
            "############################");
        var w = LineOfFire.WalkableStands(g, m['S'], 20, safeFall: 10);
        Assert.Contains(new TilePoint(14, 5), w); // up onto the 2-tall step
        Assert.Contains(new TilePoint(16, 7), w); // and down behind it
        Assert.DoesNotContain(new TilePoint(3, 7), w); // past the 4-tall pillar on the left
        Assert.DoesNotContain(new TilePoint(22, 7), w); // nor the one on the right
    }

    [Fact]
    public void ShooterAnswer_LoopCount_ForgottenForANewTask_AndWhenQuiet()
    {
        var a = new ShooterAnswer();
        a.Tick(new ShooterInputs(true, true, false));
        for (int k = 1; k < ShooterAnswer.LoopTries; k++) Assert.False(a.Started());
        a.ForgetLoop(); // the LLM started another task
        for (int k = 1; k < ShooterAnswer.LoopTries; k++) Assert.False(a.Started());
        // Quiet (no hit, no blocked shooter) for longer than the hit memory: the count starts over too.
        for (int t = 0; t <= ShooterAnswer.HitMemoryTicks + 1; t++) a.Tick(new ShooterInputs(false, false, false));
        for (int k = 1; k < ShooterAnswer.LoopTries; k++) Assert.False(a.Started());
        Assert.True(a.Started());
    }

    [Fact]
    public void ShooterAnswer_NothingToDo_WaitsLonger()
    {
        var a = new ShooterAnswer();
        Assert.True(a.Tick(new ShooterInputs(true, true, false)));
        a.Ended(nothing: true);
        for (int t = 0; t < ShooterAnswer.CooldownTicks + 5; t++) Assert.False(a.Tick(new ShooterInputs(true, true, false)));
        for (int t = 0; t < ShooterAnswer.NothingCooldownTicks; t++) a.Tick(new ShooterInputs(true, true, false));
        Assert.True(a.Tick(new ShooterInputs(true, true, false)));
    }
}
