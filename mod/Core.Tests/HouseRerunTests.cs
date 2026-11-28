using LlmPlayer.Core.Build;
using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Tests;

/// <summary>build_house fixes from play in the jungle: fix suggestions when no spot fits, a work bench placed inside,
/// shaped blocks that won't hammer flat, idempotent reruns on a half-built house, and place_bed.</summary>
public class HouseRerunTests
{
    private static readonly SiteCell Ground = new(SiteTile.Solid, Natural: true);
    private static readonly SiteCell Block = new(SiteTile.Solid); // a placed block (not natural ground)
    private static readonly SiteCell Air = new(SiteTile.Air);
    private static readonly SiteCell Tree = new(SiteTile.Tree);
    private static readonly SiteCell DoorCell = new(SiteTile.Object, Door: true);

    private static Func<int, int, SiteCell> Terrain(int groundY, Dictionary<TilePoint, SiteCell>? extra = null) => (x, y) =>
        extra != null && extra.TryGetValue(new TilePoint(x, y), out var c) ? c : y >= groundY ? Ground : Air;

    // ---- 1. refusal names the cheapest fix --------------------------------------------------------------------

    [Fact]
    public void SuggestFix_TreesEverywhere_NamesTheTreesToChop()
    {
        // Jungle: a tree trunk every 6 columns (tall), so no 10-wide plot is free of trees.
        var extra = new Dictionary<TilePoint, SiteCell>();
        for (int x = -60; x <= 60; x += 6)
            for (int y = 0; y <= 19; y++) extra[new(x, y)] = Tree;
        var cell = Terrain(20, extra);
        var player = new TilePoint(1, 19);
        Assert.Null(HouseSite.FindWithCheck(player, 10, 6, cell, 20));

        var fix = HouseSite.SuggestFix(player, 10, 6, cell, 20);
        Assert.NotNull(fix);
        Assert.Equal(20, fix!.Layout.FloorY); // on the ground, no floor to lay
        Assert.Null(fix.Floor);
        Assert.NotEmpty(fix.Trees);
        Assert.All(fix.Trees, t => Assert.Equal(0, t.X % 6));
        Assert.All(fix.Trees, t => Assert.Equal(19, t.Y)); // the lowest tile in the plot: the trunk's base
        string text = fix.Text("Stone Block");
        Assert.Contains($"chop_tree {{x: {fix.Trees[0].X}, y: 19}}", text);
        Assert.Contains($"then build_house {{x: {fix.Layout.X}, y: 20, door: ", text);
        Assert.DoesNotContain("build_platforms", text);
        // The fixed spot passes once the trees are gone.
        var chopped = new Dictionary<TilePoint, SiteCell>(extra);
        foreach (var t in fix.Check.Trees!) chopped.Remove(t);
        Assert.True(HouseSite.Check(fix.Layout, Terrain(20, chopped), strict: true).Ok);
    }

    [Fact]
    public void SuggestFix_FloorOverADrop_LaysAFloorWithBuildPlatforms()
    {
        // A narrow ledge (x 0..3) over a deep chasm: every spot has floor over a drop.
        Func<int, int, SiteCell> cell = (x, y) => x is >= 0 and <= 3 && y >= 20 ? Ground : Air;
        var player = new TilePoint(1, 19);
        var report = new SiteSearchReport();
        Assert.Null(HouseSite.FindWithCheck(player, 10, 6, cell, 15, report));

        var fix = HouseSite.SuggestFix(player, 10, 6, cell, 15);
        Assert.NotNull(fix);
        Assert.Equal(20, fix!.Layout.FloorY);
        var f = fix.Floor!.Value;
        Assert.Equal(20, f.Y);
        Assert.True(f.X1 <= f.X2);
        Assert.All(fix.Check.LayFloor!, t => Assert.Equal(Air, cell(t.X, t.Y)));
        string text = fix.Text("Stone Block");
        Assert.Contains($"build_platforms {{x1: {f.X1}, x2: {f.X2}, y: 20, item: \"Stone Block\"}}", text);
        Assert.Contains($"then build_house {{x: {fix.Layout.X}, y: 20", text);

        // After laying the floor (and the exit's ground) the spot is fine for the strict search too.
        var laid = new HashSet<TilePoint>(fix.Check.LayFloor!);
        Func<int, int, SiteCell> after = (x, y) => laid.Contains(new TilePoint(x, y)) ? Block : cell(x, y);
        var c = HouseSite.Check(fix.Layout, after, strict: true);
        Assert.True(c.Ok, c.Problem);
    }

    [Fact]
    public void SuggestFix_NothingNearAnyGround_IsNull()
    {
        Func<int, int, SiteCell> sky = (_, _) => Air;
        Assert.Null(HouseSite.SuggestFix(new TilePoint(0, 0), 10, 6, sky, 8));
    }

    [Fact]
    public void FloorItem_PrefersNonWoodBlocksThatCover()
    {
        var wood = new BlockStock(9, "Wood", 200, WallSource.Wood);
        var stone = new BlockStock(3, "Stone Block", 40, WallSource.Stone);
        var dirt = new BlockStock(2, "Dirt Block", 5, WallSource.Dirt);
        Assert.Equal("Stone Block", SiteFix.FloorItem(new[] { wood, stone, dirt }, 12));
        Assert.Equal("Wood", SiteFix.FloorItem(new[] { wood, stone }, 50));
        Assert.Equal("Stone Block", SiteFix.FloorItem(Array.Empty<BlockStock>(), 10));
    }

    // ---- 2. work bench inside on the new floor ----------------------------------------------------------------

    [Fact]
    public void Plan_BenchInside_IsTheTable_SoNoTableIsCrafted()
    {
        // Seen in play: "Stone Wall, Wooden Door, Wooden Chair, Wooden Table must be crafted at a Work Bench: none is in
        // range and there's no flat, visible 2-wide spot beside the house".
        var stock = new HouseStock(0, 0, 0, 1, 0,
            new[] { new BlockStock(9, "Wood", 40, WallSource.Wood), new BlockStock(3, "Stone Block", 60, WallSource.Stone) }, 0, false);
        var outside = HouseMaterials.Plan(15, 32, stock);
        Assert.Contains(outside.BenchCrafts, c => c.Item == "Wooden Table");

        var inside = HouseMaterials.Plan(15, 32, stock, bench: BenchPlacement.Inside);
        Assert.True(inside.Ok, inside.MissingText());
        Assert.True(inside.PlaceBench);
        Assert.Equal(new[] { new CraftOrder("Work Bench", 1) }, inside.Crafts);
        Assert.DoesNotContain(inside.BenchCrafts, c => c.Item.Contains("Table"));
        Assert.Contains(new CraftOrder("Wooden Door", 1), inside.BenchCrafts);
        Assert.Contains(new CraftOrder("Wooden Chair", 1), inside.BenchCrafts);

        // A bench already standing in the house: nothing to craft or place for it.
        var existing = HouseMaterials.Plan(0, 32, stock, new HouseHave(Table: true, Bench: new TilePoint(5, 5)), BenchPlacement.Existing);
        Assert.True(existing.Ok, existing.MissingText());
        Assert.DoesNotContain(existing.Crafts, c => c.Item == "Work Bench");
        Assert.DoesNotContain(existing.BenchCrafts, c => c.Item.Contains("Table"));
    }

    [Fact]
    public void Steps_BenchInside_AfterFrameAndFlatten_BeforeDoorAndWalls_NoTableStep()
    {
        var l = new HouseLayout(10, 20, 10, 6, DoorSide.Left);
        var frame = new HashSet<TilePoint>(l.FrameTiles().Where(t => t.Y < 20));
        var walls = new HashSet<TilePoint>(l.InteriorTiles());
        var flatten = new HashSet<TilePoint> { new(16, 20) };
        var steps = HousePlan.Steps(l, frame, walls, t => t.Y >= 20, _ => false, out var problem, flatten, l.TableAim, benchInside: true);
        Assert.Null(problem);
        var parts = steps.Select(s => s.Part).ToList();
        int bench = parts.IndexOf(HousePart.Bench);
        Assert.Equal(l.TableAim, steps[bench].Target);
        Assert.True(parts.LastIndexOf(HousePart.Frame) < bench);
        Assert.True(parts.LastIndexOf(HousePart.Flatten) < bench);
        Assert.True(bench < parts.IndexOf(HousePart.Door));
        Assert.True(bench < parts.IndexOf(HousePart.BackWall));
        Assert.DoesNotContain(HousePart.Table, parts);
        Assert.Contains(HousePart.Chair, parts);
    }

    // ---- 3. shaped blocks that won't hammer flat --------------------------------------------------------------

    [Fact]
    public void Flatten_OneHitPerPress_ReleaseBetweenSwings()
    {
        int rel = FlattenPolicy.ReleaseTicks;
        Assert.Equal(FlattenAction.Swing, FlattenPolicy.Next(false, 0, 0, 0, rel, true));        // press
        Assert.Equal(FlattenAction.Swing, FlattenPolicy.Next(false, 0, 0, 1, rel, true));        // keep it held a few ticks
        Assert.Equal(FlattenAction.Release, FlattenPolicy.Next(false, 0, 0, FlattenPolicy.HoldInSwingTicks, rel, true));
        Assert.Equal(FlattenAction.Release, FlattenPolicy.Next(false, 1, 0, 0, 0, true));        // swing over: stay released
        Assert.Equal(FlattenAction.Swing, FlattenPolicy.Next(false, 1, 0, 0, rel, true));        // then press again
        Assert.Equal(FlattenAction.Done, FlattenPolicy.Next(true, 3, 0, 0, 0, true));
    }

    [Fact]
    public void Flatten_FallsBackToMineAndReplace()
    {
        int rel = FlattenPolicy.ReleaseTicks;
        // Swings that change nothing (the game ignores the hammer here): replace after 2.
        Assert.Equal(FlattenAction.Swing, FlattenPolicy.Next(false, 1, 1, 0, rel, true));
        Assert.Equal(FlattenAction.Replace, FlattenPolicy.Next(false, 2, FlattenPolicy.MaxDeadSwings, 0, rel, true));
        // Shape keeps changing but never gets full within a whole cycle: replace.
        Assert.Equal(FlattenAction.Swing, FlattenPolicy.Next(false, FlattenPolicy.MaxSwings - 1, 0, 0, rel, true));
        Assert.Equal(FlattenAction.Replace, FlattenPolicy.Next(false, FlattenPolicy.MaxSwings, 0, 0, rel, true));
        // No pickaxe: give up (the furniture step then fails with the reason).
        Assert.Equal(FlattenAction.GiveUp, FlattenPolicy.Next(false, FlattenPolicy.MaxSwings, 0, 0, rel, false));
        // A swing in progress always finishes first.
        Assert.Equal(FlattenAction.Release, FlattenPolicy.Next(false, FlattenPolicy.MaxSwings, 5, 10, 0, true));
        // A whole shape cycle (6 states) fits before giving up on the hammer.
        Assert.True(FlattenPolicy.MaxSwings >= 6);
    }

    // ---- 4. reruns on a half-built house ----------------------------------------------------------------------

    /// <summary>A finished 10x6 house at (10,20), door left: placed frame, door, walls, table, chair, torch.</summary>
    private static Dictionary<TilePoint, SiteCell> BuiltHouse(HouseLayout l, bool table = true, bool chair = true, bool torch = true,
        bool door = true, bool walls = true)
    {
        var d = new Dictionary<TilePoint, SiteCell>();
        foreach (var t in l.FrameTiles()) d[t] = t.Y == l.FloorY ? Ground : Block;
        foreach (var t in l.InteriorTiles()) d[t] = new SiteCell(SiteTile.Air, walls ? WallState.House : WallState.None);
        if (door) foreach (var t in l.DoorTiles) d[t] = DoorCell;
        var wall = walls ? WallState.House : WallState.None;
        if (table) foreach (var t in l.TableFootprint()) d[t] = new SiteCell(SiteTile.Object, wall, Role: HouseRole.Table);
        if (chair)
        {
            d[l.ChairAim] = new SiteCell(SiteTile.Object, wall, Role: HouseRole.Chair);
            d[new(l.ChairAim.X, l.ChairAim.Y - 1)] = new SiteCell(SiteTile.Object, wall, Role: HouseRole.Chair);
        }
        if (torch) d[l.TorchTile] = new SiteCell(SiteTile.Object, wall, Role: HouseRole.Torch);
        return d;
    }

    [Fact]
    public void Rerun_OwnDoorAndFurniture_CountAsDone()
    {
        // Seen in play: rerunning at the same x,y refused: "door spot (5778,605) isn't empty (furniture or another object)".
        var l = new HouseLayout(10, 20, 10, 6, DoorSide.Left);
        var cell = Terrain(20, BuiltHouse(l));
        var c = HouseSite.Check(l, cell, strict: false);
        Assert.True(c.Ok, c.Problem);
        Assert.Empty(c.FrameToPlace);
        Assert.Empty(c.WallsToPlace);
        Assert.Equal(new HouseHave(true, true, true, true), c.Existing);
        var steps = HousePlan.Steps(l, c.FrameToPlace, c.WallsToPlace, t => cell(t.X, t.Y).IsBlock, _ => true, out var problem, have: c.Existing);
        Assert.Null(problem);
        Assert.Empty(steps);
        var bill = HouseMaterials.Plan(0, 0, new HouseStock(0, 0, 0, 0, 0, Array.Empty<BlockStock>(), 0, false), c.Existing);
        Assert.True(bill.Ok, bill.MissingText());
        Assert.Empty(bill.Crafts);
        Assert.False(bill.PlaceBench);
        // The door is where it was, whichever side the player stands on.
        Assert.Equal(DoorSide.Left, HouseSite.DefaultDoor(10, 20, 10, 6, new TilePoint(40, 19), cell));
    }

    [Fact]
    public void Rerun_PartialBuild_PlacesOnlyWhatIsMissing()
    {
        var l = new HouseLayout(10, 20, 10, 6, DoorSide.Right);
        var house = BuiltHouse(l, table: false, chair: false, torch: false, walls: false);
        house.Remove(new TilePoint(l.Left, l.CeilingY)); // one frame block missing too
        house[new TilePoint(l.Left, l.CeilingY)] = Air;
        var cell = Terrain(20, house);
        var c = HouseSite.Check(l, cell, strict: false);
        Assert.True(c.Ok, c.Problem);
        Assert.Equal(new HashSet<TilePoint> { new(l.Left, l.CeilingY) }, c.FrameToPlace);
        Assert.Equal(l.InteriorTiles().Count(), c.WallsToPlace.Count);
        Assert.True(c.Existing.Door);
        Assert.False(c.Existing.Table);
        var steps = HousePlan.Steps(l, c.FrameToPlace, c.WallsToPlace, t => cell(t.X, t.Y).IsBlock, _ => true, out var problem, have: c.Existing);
        Assert.Null(problem);
        var parts = steps.Select(s => s.Part).ToList();
        Assert.DoesNotContain(HousePart.Door, parts);
        Assert.Equal(1, parts.Count(p => p == HousePart.Frame));
        Assert.Contains(HousePart.Table, parts);
        Assert.Contains(HousePart.Chair, parts);
        Assert.Contains(HousePart.Torch, parts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rerun_OwnDoorStandingOpen_IsNotSomeoneElsesDoor(bool inward)
    {
        var l = new HouseLayout(10, 20, 10, 6, DoorSide.Left);
        var house = BuiltHouse(l);
        int swing = inward ? l.DoorX + 1 : l.DoorX - 1;
        foreach (var t in l.DoorTiles) house[new(swing, t.Y)] = DoorCell with { Wall = inward ? WallState.House : WallState.None };
        var c = HouseSite.Check(l, Terrain(20, house), strict: false);
        Assert.True(c.Ok, c.Problem);
        Assert.True(c.Existing.Door);
        Assert.True(c.CanExit);
    }

    [Fact]
    public void Rerun_KeptFurnitureOnAMissingPartsSpot_IsAProblem()
    {
        var l = new HouseLayout(10, 20, 10, 6, DoorSide.Left);
        var house = BuiltHouse(l, table: false);
        house[l.TableAim] = new SiteCell(SiteTile.Object, WallState.House, Role: HouseRole.Torch); // a lamp on the table's spot
        var c = HouseSite.Check(l, Terrain(20, house), strict: false);
        Assert.Contains("where the table goes", c.Problem);

        // Any other object inside (a chest) is still a problem.
        var chest = BuiltHouse(l);
        chest[new TilePoint(l.InnerLeft + 1, l.InnerBottom)] = new SiteCell(SiteTile.Object, WallState.House);
        Assert.Contains("isn't empty", HouseSite.Check(l, Terrain(20, chest), strict: false).Problem);
    }

    [Fact]
    public void Rerun_ExistingWorkBench_IsTheTableAndTheStation()
    {
        var l = new HouseLayout(10, 20, 10, 6, DoorSide.Left);
        var house = BuiltHouse(l, table: false, door: false);
        var bench = new SiteCell(SiteTile.Object, WallState.House, Role: HouseRole.Table, Bench: true);
        house[l.TableAim] = bench;
        house[new(l.TableAim.X + 1, l.TableAim.Y)] = bench;
        var c = HouseSite.Check(l, Terrain(20, house), strict: false);
        Assert.True(c.Ok, c.Problem);
        Assert.True(c.Existing.Table);
        Assert.Equal(l.TableAim, c.Existing.Bench);
        Assert.False(c.Existing.Door);
    }

    // ---- 5. place_bed -----------------------------------------------------------------------------------------

    [Theory]
    [InlineData(DoorSide.Left, 10)]
    [InlineData(DoorSide.Right, 10)]
    [InlineData(DoorSide.Left, 12)]
    [InlineData(DoorSide.Right, 14)]
    public void Bed_FitsBetweenDoorAndTable_OnTheFloor(DoorSide side, int width)
    {
        var l = new HouseLayout(10, 20, width, 6, side);
        var bed = l.BedFootprint()!;
        Assert.Equal(8, bed.Count);
        var furniture = new HashSet<TilePoint>(l.TableFootprint()) { l.ChairAim, new(l.ChairAim.X, l.ChairAim.Y - 1), l.TorchTile };
        Assert.All(bed, t => Assert.True(l.IsInterior(t), $"{t}"));
        Assert.All(bed, t => Assert.DoesNotContain(t, furniture));
        Assert.All(bed, t => Assert.True(t.Y >= l.InnerBottom - 1));
        Assert.Equal(new TilePoint(l.BedLeft!.Value + 1, l.InnerBottom), l.BedAim);
        // Wider houses keep a free column next to the door (a door can't swing into furniture).
        int nextToDoor = side == DoorSide.Left ? l.InnerLeft : l.InnerRight;
        if (width >= 11) Assert.DoesNotContain(bed, t => t.X == nextToDoor);
    }

    [Fact]
    public void Bed_TooNarrow_And_StepsPutTheBedLast()
    {
        var narrow = new HouseLayout(10, 20, 9, 7, DoorSide.Left);
        Assert.Null(narrow.BedFootprint());
        Assert.Contains("no room for a bed", HouseSite.Check(narrow, Terrain(20), strict: false, bed: true).Problem);

        var l = new HouseLayout(10, 20, 10, 6, DoorSide.Left);
        var c = HouseSite.Check(l, Terrain(20), strict: false, bed: true);
        Assert.True(c.Ok, c.Problem);
        var steps = HousePlan.Steps(l, c.FrameToPlace, c.WallsToPlace, t => t.Y >= 20, _ => false, out var problem, bed: l.BedAim);
        Assert.Null(problem);
        Assert.Equal(new HouseStep(HousePart.Bed, l.BedAim!.Value), steps[^1]);

        // A bed already there: kept, no bed step.
        var house = BuiltHouse(l);
        foreach (var t in l.BedFootprint()!) house[t] = new SiteCell(SiteTile.Object, WallState.House, Role: HouseRole.Bed);
        var rerun = HouseSite.Check(l, Terrain(20, house), strict: false, bed: true);
        Assert.True(rerun.Ok, rerun.Problem);
        Assert.True(rerun.Existing.Bed);
        Assert.DoesNotContain(HousePlan.Steps(l, rerun.FrameToPlace, rerun.WallsToPlace, _ => true, _ => true, out _, bed: l.BedAim, have: rerun.Existing),
            s => s.Part == HousePart.Bed);
    }
}
