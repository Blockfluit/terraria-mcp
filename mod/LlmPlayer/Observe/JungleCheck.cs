using LlmPlayer.Core.Observe;
using Terraria;

namespace LlmPlayer.Observe;

/// <summary>
/// check_biome: is the player (and a planned arena) in the Underground Jungle, by the game's own rule
/// (<see cref="JungleZone"/>). At the player's position it reports the game's scene-metrics jungle count (fair: the
/// biome music and background already tell the player whether it is enough); for arena samples it counts only tiles the
/// player has seen (map-revealed or in sight), a lower bound.
/// </summary>
public static class JungleCheck
{
    public static int ScanWidth => Main.buffScanAreaWidth;
    public static int ScanHeight => Main.buffScanAreaHeight;

    /// <summary>The game's jungle tile count around the player (last scene-metrics scan).</summary>
    public static int GameCount => Main.SceneMetrics.JungleTileCount;

    public static int Threshold => Terraria.SceneMetrics.JungleTileThreshold;

    public static int SeenCount(Player p, int centerX, int centerY)
    {
        var screen = Visibility.Screen;
        var r = JungleZone.ScanRect(centerX, centerY, ScanWidth, ScanHeight, Main.maxTilesX, Main.maxTilesY);
        return JungleZone.Count(r, (x, y) =>
        {
            var t = Main.tile[x, y];
            return t.HasTile && Visibility.IsTileVisible(x, y, screen, p) ? t.TileType : -1;
        });
    }

    public static object Read(Player p, int? x1, int? x2, int? row)
    {
        var (sx, sy) = StateReader.StandingTile(p);
        int cx = (int)(p.Center.X / 16f), cy = (int)(p.Center.Y / 16f);
        int threshold = Threshold;
        bool above = p.position.Y < Main.worldSurface * 16.0;
        var here = new
        {
            X = sx, Y = sy,
            Biome = StateReader.Biome(p),
            ZoneJungle = p.ZoneJungle,
            JungleTiles = GameCount,
            SeenJungleTiles = SeenCount(p, cx, cy),
            Threshold = threshold,
            AboveSurface = above,
            QueenBeeEnraged = !p.ZoneJungle || above,
        };
        object? arena = null;
        if (x1 is { } a && x2 is { } b)
        {
            int y = row ?? sy;
            var samples = new List<JungleZone.Sample>();
            foreach (int x in JungleZone.SampleXs(a, b))
            {
                var (scx, scy) = JungleZone.ScanCenter(x, y);
                int seen = SeenCount(p, scx, scy);
                samples.Add(new JungleZone.Sample(x, y, seen, seen >= threshold, JungleZone.AboveSurface(y, Main.worldSurface)));
            }
            var worst = samples.OrderBy(s => s.SeenJungleTiles).First();
            // Tiles inside every sample's scan rectangle count for the whole arena: add jungle tiles there.
            var rects = samples.Select(s => JungleZone.ScanRect(JungleZone.ScanCenter(s.X, y).X, JungleZone.ScanCenter(s.X, y).Y,
                ScanWidth, ScanHeight, Main.maxTilesX, Main.maxTilesY)).ToList();
            var shared = new { X1 = rects.Max(r => r.Left), Y1 = rects.Max(r => r.Top), X2 = rects.Min(r => r.Right), Y2 = rects.Min(r => r.Bottom) };
            arena = new
            {
                X1 = Math.Min(a, b), X2 = Math.Max(a, b), Y = y,
                Samples = samples.Select(s => new { s.X, Seen = s.SeenJungleTiles, s.Enough }).ToList(),
                MinSeen = worst.SeenJungleTiles, MinAt = worst.X,
                AllEnough = samples.All(s => s.Enough),
                CountsForAll = shared,
                Verdict = JungleZone.ArenaVerdict(samples, threshold),
            };
        }
        return new
        {
            Here = here,
            Scan = new { Width = ScanWidth, Height = ScanHeight, Counts = "Jungle Grass, jungle plants, Jungle Vines, Hive, Lihzahrd Brick (not Mud)" },
            SurfaceLine = new
            {
                Y = Math.Round(Main.worldSurface, 1),
                MinFeetRow = JungleZone.MinFeetRowBelowSurface(Main.worldSurface),
                SafeFloorRow = JungleZone.SafeFloorRow(Main.worldSurface),
            },
            Arena = arena,
        };
    }
}
