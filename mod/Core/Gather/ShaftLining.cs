using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

public enum LiningKind { Rope, Platform, Clear }

/// <summary>One piece of lining work: place a rope / platform into <see cref="At"/>, or clear it (a torch or plant in
/// the rope's column would break the chain).</summary>
public readonly record struct LiningJob(LiningKind Kind, TilePoint At);

/// <summary>
/// Lines a main shaft while it is dug (dig_shaft): a rope down one of its columns, all the way, so the shaft is climbed
/// both ways (the pathfinder's Climb step, move_to's <see cref="Nav.RopeExpress"/>), and optionally a platform stop
/// every N rows in the other column (a stand to rest on, a partial plan's target, a place to get off). How players
/// build a hellevator (terraria.wiki.gg Guide:Hellevator, Rope): a rope line to catch onto, ropes are extended from the
/// top down without standing at the bottom, torches and other placed items in the rope's column break the line.
/// <list type="bullet">
/// <item>Rope column: the shaft's left column (<see cref="Col"/>; explore's rope descents use the same one: the column
/// beside the left wall). Rows from <see cref="Top"/> (3 above the stand the shaft starts from, so the rope can be
/// grabbed from the surface) down to the feet: the next missing row below the chain, when vanilla reach allows.</item>
/// <item>A shaft that moved over (a sidestep tunnel around liquid) starts a new rope segment in the body's column, from
/// the head row down.</item>
/// <item>Platform stops: rows <see cref="StartFeet"/> + k·N + 1 (the stand above them is a body hanging height in the
/// shaft), in the column beside the rope, placed once the body is below them (from under them: the body never lands on
/// them while digging).</item>
/// </list>
/// Pure: the caller places (PlaceTask) or clears (MineTask) what <see cref="Next"/> returns.
/// </summary>
public sealed class ShaftLining
{
    /// <summary>Rows a platform stop may move down when its row is taken (a torch).</summary>
    public const int StopSlack = 3;
    public int Col { get; private set; }
    public int Top { get; private set; }
    public int StartFeet { get; }
    public int PlatformsEvery { get; }
    public bool Rope { get; }
    /// <summary>Rope segments started (1 + sidesteps).</summary>
    public int Segments { get; private set; } = 1;
    private readonly HashSet<TilePoint> _refused = new();

    public ShaftLining(int col, int startFeet, bool rope, int platformsEvery)
    {
        Col = col;
        StartFeet = startFeet;
        Top = startFeet - 3;
        Rope = rope;
        PlatformsEvery = Math.Max(0, platformsEvery);
    }

    /// <summary>The game refused this cell (placement or clearing failed): skip it from now on.</summary>
    public void Refused(TilePoint t) => _refused.Add(t);

    private static bool Holds(TileInfo t) => t.IsStandable || t.Rope;

    private static bool Anchored(ITileGrid g, TilePoint p) =>
        Holds(g.Get(p.X, p.Y - 1)) || Holds(g.Get(p.X, p.Y + 1)) || Holds(g.Get(p.X - 1, p.Y)) || Holds(g.Get(p.X + 1, p.Y));

    private static bool Free(TileInfo t) => t.Kind == TileKind.Air && !t.Occupied && !t.Rope;

    /// <summary>The lowest row of the rope chain in <see cref="Col"/> from <see cref="Top"/> down (Top - 1: none yet).</summary>
    public int RopeBottom(ITileGrid g)
    {
        int r = Top;
        while (g.Get(Col, r).Rope && r - Top < 8192) r++;
        return r - 1;
    }

    /// <summary>The next piece of work from the stand <paramref name="here"/>, or null (nothing in reach to do).</summary>
    /// <param name="ropeReach">Is the cell within the rope item's reach?</param>
    /// <param name="platformReach">Is the cell within the platform item's reach?</param>
    public LiningJob? Next(ITileGrid g, TilePoint here, Func<TilePoint, bool> ropeReach, Func<TilePoint, bool> platformReach)
    {
        bool inBody = here.X == Col || here.X + 1 == Col;
        if (!inBody && g.Get(Col, here.Y).IsSolid && g.Get(Col, here.Y - 1).IsSolid)
        {
            // The shaft goes on in other columns (a sidestep): a new segment in the body's left column, from the head down.
            Col = Nav.RopeLookup.Column(g, here, here.X); // a rope already hanging there: that one
            Top = here.Y - 2;
            Segments++;
            inBody = true;
        }
        if (Rope && inBody)
        {
            for (int r = Top; r <= here.Y; r++)
            {
                var t = g.Get(Col, r);
                if (t.Rope) continue;
                var at = new TilePoint(Col, r);
                if (_refused.Contains(at)) continue;
                if (Free(t))
                {
                    // Vanilla places a rope only next to a tile or rope: the top rows above the ground go in from the
                    // ground up (each held by the one below), the rest from the chain down.
                    if (Anchored(g, at) && ropeReach(at)) return new LiningJob(LiningKind.Rope, at);
                    continue;
                }
                if (t.Kind == TileKind.Air && t.Occupied)
                {
                    if (ropeReach(at)) return new LiningJob(LiningKind.Clear, at);
                    continue;
                }
                if (t.IsSolid && r < here.Y - 2) { Top = r + 1; continue; } // rock above the segment: start below it
                break;
            }
        }
        if (PlatformsEvery > 0 && inBody)
        {
            int other = Col == here.X ? here.X + 1 : here.X;
            for (int k = 1; ; k++)
            {
                int stop = StartFeet + k * PlatformsEvery + 1;
                if (stop > here.Y - 3) break;
                if (stop + StopSlack < here.Y - 8) continue;
                // A torch (explore lights the shaft from its other column) or a refusal there: a row or two lower.
                bool done = false;
                for (int row = stop; row <= stop + StopSlack && !done; row++) done = g.Get(other, row).Kind == TileKind.Platform;
                if (done) continue;
                for (int row = stop; row <= stop + StopSlack && row <= here.Y - 3; row++)
                {
                    var at = new TilePoint(other, row);
                    if (_refused.Contains(at) || !Free(g.Get(at)) || !g.Get(other + (other > Col ? 1 : -1), row).IsSolid) continue;
                    if (platformReach(at)) return new LiningJob(LiningKind.Platform, at);
                }
            }
        }
        return null;
    }
}
