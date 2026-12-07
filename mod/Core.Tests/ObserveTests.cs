using LlmPlayer.Core.Observe;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class GameClockTests
{
    [Theory]
    [InlineData(true, 0, "day 4:30 AM")]
    [InlineData(true, 7200, "day 6:30 AM")]
    [InlineData(true, 27000, "day 12:00 PM")]
    [InlineData(true, 53999, "day 7:29 PM")]
    [InlineData(false, 0, "night 7:30 PM")]
    [InlineData(false, 16200, "night 12:00 AM")]
    [InlineData(false, 18000, "night 12:30 AM")]
    [InlineData(false, 32399, "night 4:29 AM")]
    public void Formats(bool day, double time, string expected) =>
        Assert.Equal(expected, GameClock.Format(day, time));
}

public class DepthLayerTests
{
    // worldSurface 300, rockLayer 400, underworld 1100. Space is y <= 300*0.3499999940395355 (just under 105).
    [Theory]
    [InlineData(0, "space")]
    [InlineData(104, "space")]
    [InlineData(105, "surface")]
    [InlineData(300, "surface")]
    [InlineData(301, "underground")]
    [InlineData(400, "underground")]
    [InlineData(401, "cavern")]
    [InlineData(1100, "cavern")]
    [InlineData(1101, "underworld")]
    public void Classifies(int y, string expected) =>
        Assert.Equal(expected, DepthLayer.Classify(y, 300, 400, 1100));
}

public class ScreenRectTests
{
    [Fact]
    public void FromPixels_AddsMarginInTiles()
    {
        // Screen at pixel (160,320), 800x480 → tiles x 10..59, y 20..49 (inclusive), plus 4 margin.
        var r = ScreenRect.FromPixels(160, 320, 800, 480, marginTiles: 4);
        Assert.Equal(6, r.Left);
        Assert.Equal(16, r.Top);
        Assert.Equal(63, r.Right);
        Assert.Equal(53, r.Bottom);
        Assert.True(r.Contains(6, 16));
        Assert.True(r.Contains(63, 53));
        Assert.False(r.Contains(5, 30));
        Assert.False(r.Contains(30, 54));
    }

    [Fact]
    public void The_world_view_is_the_window_at_the_forced_minimum_zoom()
    {
        // Instance 0's window: 1363x1360 is drawn at 1360/1200 = 1.133, ~1203 px = 75 tiles across.
        float z = ViewMath.Zoom(1363, 1360, 1f);
        Assert.Equal(1360f / 1200f, z, 3);
        var (w, _) = ViewMath.WorldView(1363, 1360, z);
        Assert.InRange(w / 16f, 75f, 75.3f);
        Assert.Equal(1f, ViewMath.Zoom(1920, 1080, 1f));          // the old dev window: 120 tiles across
        Assert.Equal(1.5f, ViewMath.Zoom(1920, 1080, 1.5f));      // the player's zoom setting
        Assert.Equal(1f, ViewMath.Zoom(1363, 1360, 1f, removeForced: true));
        var r = ScreenRect.Centered(1600f, 800f, w, 1200f, 4);    // centred on tile 100: ±37.6 + 4
        Assert.InRange(r.Left, 58, 59);
        Assert.InRange(r.Right, 141, 142);
    }

    [Fact]
    public void FromPixels_PartialTilesIncluded()
    {
        var r = ScreenRect.FromPixels(8, 8, 16, 16, marginTiles: 0);
        Assert.Equal(0, r.Left);
        Assert.Equal(0, r.Top);
        Assert.Equal(1, r.Right);
        Assert.Equal(1, r.Bottom);
    }
}

public class NearestTests
{
    [Fact]
    public void SortsByDistanceAndCaps()
    {
        var items = Enumerable.Range(0, 100).Select(i => (Id: i, D: (double)(100 - i))).ToList();
        var picked = Nearest.Take(items, x => x.D, 30);
        Assert.Equal(30, picked.Count);
        Assert.Equal(99, picked[0].Id);
        Assert.Equal(70, picked[29].Id);
    }

    [Fact]
    public void TiesKeepInputOrder()
    {
        var items = new[] { ("a", 1.0), ("b", 1.0), ("c", 0.5) };
        var picked = Nearest.Take(items, x => x.Item2, 30);
        Assert.Equal(new[] { "c", "a", "b" }, picked.Select(p => p.Item1));
    }

    [Fact]
    public void EntityCapIs30() => Assert.Equal(30, Nearest.EntityCap);
}

public class FindSelectorTests
{
    [Fact]
    public void LimitsToTenNearest()
    {
        var cands = Enumerable.Range(1, 50).Select(i => new FindCandidate("Copper Ore", i * 10, 0)).ToList();
        var res = FindSelector.Select(cands, 0, 0, max: 10, clusterRadius: 0);
        Assert.Equal(10, res.Count);
        Assert.Equal(10, res[0].X);
        Assert.Equal(10.0, res[0].Distance);
        Assert.Equal(100, res[9].X);
    }

    [Fact]
    public void ClustersSameNameWithinRadius()
    {
        var cands = new List<FindCandidate>
        {
            new("Copper Ore", 10, 0), new("Copper Ore", 11, 0), new("Copper Ore", 12, 1),
            new("Tin Ore", 11, 1), new("Copper Ore", 30, 0),
        };
        var res = FindSelector.Select(cands, 0, 0, max: 10, clusterRadius: 3);
        Assert.Equal(new[] { ("Copper Ore", 10), ("Tin Ore", 11), ("Copper Ore", 30) },
            res.Select(r => (r.Name, r.X)));
    }

    [Fact]
    public void NameFilterIsCaseInsensitiveSubstring()
    {
        var cands = new List<FindCandidate> { new("Copper Ore", 1, 0), new("Tin Ore", 2, 0) };
        var res = FindSelector.Select(cands, 0, 0, max: 10, clusterRadius: 0, name: "tin");
        Assert.Single(res);
        Assert.Equal("Tin Ore", res[0].Name);
    }

    [Theory]
    [InlineData("Pink Brick", true)]
    [InlineData("pinkbrick", true)]
    [InlineData("PINK  brick", true)]
    [InlineData("Dungeon Brick", true)]
    [InlineData("dungeon bricks", true)]
    [InlineData("dungeon", true)]
    [InlineData("PinkDungeonBrick", true)]
    [InlineData("Blue Brick", false)]
    public void NameFilter_MatchesItemOrTileName_IgnoringCaseSpacesAndPlural(string query, bool hit)
    {
        // Seen in game: find block "Pink Brick" found nothing beside the Dungeon; the tile is named "PinkDungeonBrick".
        var cands = new[] { new FindCandidate("Pink Brick", 5, 0, "PinkDungeonBrick", "PinkDungeonBrick") };
        var res = FindSelector.Select(cands, 0, 0, max: 10, clusterRadius: 0, name: query);
        Assert.Equal(hit, res.Count == 1);
        if (hit) Assert.Equal(("Pink Brick", "PinkDungeonBrick"), (res[0].Name, res[0].Tile));
    }

    [Fact]
    public void DungeonBrick_MatchesAllThreeColours()
    {
        var cands = new[]
        {
            new FindCandidate("Blue Brick", 1, 0, "BlueDungeonBrick"), new FindCandidate("Green Brick", 2, 0, "GreenDungeonBrick"),
            new FindCandidate("Pink Brick", 3, 0, "PinkDungeonBrick"), new FindCandidate("Gray Brick", 4, 0, "GrayBrick"),
        };
        var res = FindSelector.Select(cands, 0, 0, max: 10, clusterRadius: 0, name: "Dungeon Brick");
        Assert.Equal(new[] { "Blue Brick", "Green Brick", "Pink Brick" }, res.Select(r => r.Name));
    }

    [Fact]
    public void TileIsOmittedWhenItEqualsTheName()
    {
        var res = FindSelector.Select(new[] { new FindCandidate("Copper Ore", 1, 0, null, "Copper Ore") }, 0, 0);
        Assert.Null(res[0].Tile);
    }

    [Fact]
    public void DistanceRoundedToOneDecimal()
    {
        var res = FindSelector.Select(new[] { new FindCandidate("x", 1, 1) }, 0, 0, max: 10, clusterRadius: 0);
        Assert.Equal(1.4, res[0].Distance);
    }
}

public class ItemMatcherTests
{
    private static readonly ItemName?[] Slots =
    {
        new("Copper Pickaxe", "CopperPickaxe"),
        null,
        new("Wood", "Wood"),
        new("Torch", "Torch"),
        new("Lesser Healing Potion", "LesserHealingPotion"),
    };

    [Theory]
    [InlineData("wood", 2)]
    [InlineData("WOOD", 2)]
    [InlineData("Copper Pickaxe", 0)]
    [InlineData("LesserHealingPotion", 4)]
    [InlineData("lesserhealingpotion", 4)]
    [InlineData("Gold Pickaxe", -1)]
    [InlineData("", -1)]
    public void MatchesDisplayThenInternal(string query, int expected) =>
        Assert.Equal(expected, ItemMatcher.Find(Slots, query));

    [Fact]
    public void DisplayNameBeatsEarlierInternalMatch()
    {
        var slots = new ItemName?[] { new("Foo Display", "Bar"), new("Bar", "Other") };
        Assert.Equal(1, ItemMatcher.Find(slots, "bar"));
    }
}

public class EventLogTests
{
    [Fact]
    public void KeepsMostRecentUpToCapacity()
    {
        var log = new EventLog(capacity: 3);
        for (int i = 0; i < 5; i++) log.Add($"e{i}");
        Assert.Equal(new[] { "e2", "e3", "e4" }, log.Recent());
    }

    [Fact]
    public void DrainEmptiesLog()
    {
        var log = new EventLog(capacity: 10);
        log.Add("a");
        log.Add("b");
        Assert.Equal(new[] { "a", "b" }, log.Drain());
        Assert.Empty(log.Recent());
    }

    [Fact]
    public void CollapsesRepeatsOfTheSameMessage()
    {
        var log = new EventLog(capacity: 10);
        log.Add("picked up Wood");
        log.Add("picked up Wood");
        log.Add("picked up Wood");
        log.Add("killed Green Slime");
        Assert.Equal(new[] { "picked up Wood (x3)", "killed Green Slime" }, log.Recent());
    }

    [Fact]
    public void Upsert_KeepsOneLinePerKey()
    {
        var log = new EventLog(capacity: 5);
        log.Add("killed Zombie");
        log.Upsert("trash:Dirt Block", "trashed Dirt Block x1");
        log.Add("picked up Iron Ore");
        for (int i = 2; i <= 143; i++) log.Upsert("trash:Dirt Block", $"trashed Dirt Block x{i}");
        log.Upsert("trash:Mud Block", "trashed Mud Block x1");
        Assert.Equal(new[] { "killed Zombie", "picked up Iron Ore", "trashed Dirt Block x143", "trashed Mud Block x1" }, log.Recent());
    }

    [Fact]
    public void RepeatWindow_CountsPerWindow()
    {
        var w = new RepeatWindow(3600);
        var a = w.Note("Dirt Block", 999, 100);
        Assert.True(a.First);
        var b = w.Note("Dirt Block", 50, 1000);
        Assert.False(b.First);
        Assert.Equal(2, b.Times);
        Assert.Equal(1049, b.Items);
        Assert.Equal(15, b.Seconds(1000));
        Assert.True(w.Note("Mud Block", 10, 1000).First); // keys are separate
        var c = w.Note("Dirt Block", 7, 100 + 3600); // window over: a new one
        Assert.True(c.First);
        Assert.Equal(1, c.Times);
    }

    [Fact]
    public void StickyDeathLine_SurvivesAFloodOfOtherLines()
    {
        var log = new EventLog(capacity: 5);
        log.Add("took 10 damage from Zombie");
        log.Add("died: Bot was slain by a Zombie", sticky: true);
        for (int i = 0; i < 30; i++) log.Add($"reflex: auto-defend vs Zombie {i}");
        var r = log.Recent();
        Assert.Equal(5, r.Count);
        Assert.Equal("died: Bot was slain by a Zombie", r[0]);
        Assert.Equal("reflex: auto-defend vs Zombie 29", r[4]);
    }

    [Fact]
    public void OnlyStickyLines_StillCapped()
    {
        var log = new EventLog(capacity: 2);
        for (int i = 0; i < 4; i++) log.Add($"died {i}", sticky: true);
        Assert.Equal(new[] { "died 2", "died 3" }, log.Recent());
    }
}

public class DeathLogTests
{
    [Fact]
    public void KeepsLastDeathsNewestFirst_WithSecondsAgo()
    {
        var log = new DeathLog(capacity: 3);
        for (int i = 0; i < 5; i++) log.Add(new DeathRecord($"death {i}", "Zombie", i, 10, "night 1:00 AM", Tick: i * 600));
        var v = log.View(nowTick: 3000);
        Assert.Equal(new[] { "death 4", "death 3", "death 2" }, v.Select(d => d.Text));
        Assert.Equal(new long[] { 10, 20, 30 }, v.Select(d => d.SecondsAgo));
        Assert.Equal("Zombie", v[0].Killer);
    }

    [Fact]
    public void ViewDoesNotDrain_AndClockGoingBackShowsZero()
    {
        var log = new DeathLog();
        log.Add(new DeathRecord("x", null, 0, 0, "day", Tick: 1000));
        Assert.Single(log.View(500));
        Assert.Equal(0, log.View(500)[0].SecondsAgo);
        log.Clear();
        Assert.Empty(log.View(0));
    }
}

public class TouchSenseTests
{
    [Theory]
    [InlineData(100f, 100f, true)]   // overlapping the body
    [InlineData(120f + 15f, 100f, true)]  // 15 px right of the body's right edge
    [InlineData(120f + 17f, 100f, false)] // more than a tile away
    [InlineData(100f, 142f + 15f, true)]  // under the feet, in the floor
    [InlineData(100f, 60f - 17f - 30f, false)] // a tile+ above the head
    public void Touches_within_one_tile_of_the_hitbox(float ex, float ey, bool expected)
    {
        // Player hitbox 20x42 at (100,100); entity 30x30.
        Assert.Equal(expected, TouchSense.Touches(100f, 100f, 20f, 42f, ex, ey, 30f, 30f));
    }
}
