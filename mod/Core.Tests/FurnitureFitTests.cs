using LlmPlayer.Core.Build;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class FurnitureFitTests
{
    private static readonly Footprint WorkBench = new(2, 1, 0, 0, NeedsFloor: true, TopFloorOk: false);
    private static readonly Footprint Table = new(3, 2, 1, 1, NeedsFloor: true, TopFloorOk: false);

    /// <summary>Grass floor at row 10 (columns 0..20), air above, the given extra tiles.</summary>
    private static Func<int, int, FitTile> World(Dictionary<(int, int), FitTile>? extra = null) => (x, y) =>
        extra != null && extra.TryGetValue((x, y), out var t) ? t
        : y >= 10 && x is >= 0 and <= 20 ? new FitTile(FitKind.Solid, "Grass")
        : new FitTile(FitKind.Empty);

    [Fact]
    public void OnTheFloorRow_Fits() => Assert.Null(FurnitureFit.Diagnose("Work Bench", WorkBench, 5, 9, World()));

    [Fact]
    public void AimedAtTheGrassFloor_SaysUseTheRowAbove()
    {
        var why = FurnitureFit.Diagnose("Work Bench", WorkBench, 5, 10, World());
        Assert.NotNull(why);
        Assert.Contains("(5,10) is Grass (solid), not open space", why);
        Assert.Contains("x,y is its left tile", why);
        Assert.Contains("the floor under column 5 is row 10, so use y = 9", why);
    }

    [Fact]
    public void OneRowTooHigh_NoFloor_SaysWhichY()
    {
        var why = FurnitureFit.Diagnose("Work Bench", WorkBench, 5, 8, World());
        Assert.Contains("no floor under (5,8): (5,9) is air", why);
        Assert.Contains("use y = 9", why);
    }

    [Fact]
    public void RightHalfOverTheEdge_NoFloor()
    {
        var why = FurnitureFit.Diagnose("Work Bench", WorkBench, 20, 9, World());
        Assert.Contains("no floor under (21,9)", why);
        Assert.Contains("columns 20..21, row 9", why);
        Assert.DoesNotContain("use y =", why); // the row is right; only the other column lacks a floor
    }

    [Fact]
    public void ObjectInTheFootprint_IsNamed()
    {
        var w = World(new() { [(6, 9)] = new FitTile(FitKind.Object, "a Sunflower") });
        var why = FurnitureFit.Diagnose("Work Bench", WorkBench, 5, 9, w);
        Assert.Contains("(6,9) holds a Sunflower", why);
        Assert.Contains("pick a spot beside it", why);
    }

    [Fact]
    public void PlantUnderneath_IsStillNoFloor()
    {
        var w = World(new() { [(5, 9)] = new FitTile(FitKind.Cuttable, "Plants") });
        Assert.Contains("(5,9) is air (only Plants)", FurnitureFit.Diagnose("Work Bench", WorkBench, 5, 8, w));
    }

    [Fact]
    public void GrassPlants_AreFine()
    {
        var w = World(new() { [(5, 9)] = new FitTile(FitKind.Cuttable, "Plants"), [(6, 9)] = new FitTile(FitKind.Cuttable, "Plants2") });
        Assert.Null(FurnitureFit.Diagnose("Work Bench", WorkBench, 5, 9, w));
    }

    [Fact]
    public void PlatformFloor_RefusedUnlessTheObjectAcceptsIt()
    {
        var w = World(new() { [(5, 10)] = new FitTile(FitKind.SolidTop, "Wood Platform"), [(6, 10)] = new FitTile(FitKind.SolidTop, "Wood Platform") });
        Assert.Contains("under it is Wood Platform", FurnitureFit.Diagnose("Work Bench", WorkBench, 5, 9, w));
        Assert.Null(FurnitureFit.Diagnose("Work Bench", WorkBench with { TopFloorOk = true }, 5, 9, w));
    }

    [Fact]
    public void SlopedFloor_SaysHammerIt()
    {
        var w = World(new() { [(6, 10)] = new FitTile(FitKind.Sloped, "Grass") });
        Assert.Contains("half block or slope", FurnitureFit.Diagnose("Work Bench", WorkBench, 5, 9, w));
    }

    [Fact]
    public void Table_OriginIsBottomMiddle()
    {
        Assert.Equal("bottom middle tile", FurnitureFit.OriginName(Table));
        Assert.Equal("left tile", FurnitureFit.OriginName(WorkBench));
        Assert.Equal("columns 4..6, rows 8..9", FurnitureFit.Covers(Table, 5, 9));
        Assert.Null(FurnitureFit.Diagnose("Table", Table, 5, 9, World()));
        Assert.Equal(9, FurnitureFit.AimYForFloor(Table, 10));
        var why = FurnitureFit.Diagnose("Table", Table, 5, 10, World());
        Assert.Contains("use y = 9", why);
    }

    [Fact]
    public void FloorRow_FromInsideTheGroundOrAbove()
    {
        Assert.Equal(10, FurnitureFit.FloorRow(World(), 5, 12, WorkBench));
        Assert.Equal(10, FurnitureFit.FloorRow(World(), 5, 7, WorkBench));
        Assert.Null(FurnitureFit.FloorRow(World(), 30, 5, WorkBench));
    }
}
