using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using Xunit;
using Xunit.Abstractions;

namespace LlmPlayer.Core.Tests.Sim;

public class TmpDesertTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("desert_surface", true, 1)]
    [InlineData("desert_surface", false, 1)]
    [InlineData("desert_surface", true, -1)]
    [InlineData("desert_surface", false, -1)]
    public void Run(string f, bool surface, int sign)
    {
        var g = RealTerrainFuzzTests.Grid(f);
        int sx = sign > 0 ? 1 : g.Width - 4;
        var start = ExploreTargets.SurfaceAt(g, sx, 40, new MovementProfile()) ?? throw new Exception("no start");
        var r = ExploreSurfaceSimTests.Run(g, start, sign, g.Width - 8, ExploreSurfaceSimTests.SkyFog(g, 30), output.WriteLine, surface: surface);
        output.WriteLine($"{r}");
    }
}
