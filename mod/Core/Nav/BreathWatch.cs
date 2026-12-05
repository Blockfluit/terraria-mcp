using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>Where a followed path keeps the head under water longer than the breath allows (<see cref="BreathWatch"/>).</summary>
/// <param name="Step">Index into the remaining steps of the step that runs out of breath.</param>
/// <param name="At">That step's position.</param>
/// <param name="Run">Submerged steps the run has used by then (the planner's units).</param>
/// <param name="Allowed">What the breath allows (<see cref="MovementProfile.MaxSubmergedSteps"/>).</param>
public readonly record struct BreathShortfall(int Step, TilePoint At, int Run, int Allowed)
{
    public string Describe() => $"water ahead: the path keeps the head under for {Run} steps by {At}, breath allows {Allowed}";
}

/// <summary>
/// move_to's breath re-check of the path being followed, against the live tiles and the breath left now (pure). The
/// planner caps every dive (<see cref="Pathfinder"/>: <see cref="MovementProfile.MaxSubmergedSteps"/>), but on the tiles
/// it copied when it planned: water that flows in afterwards (a lake floor just mined open pours into the tunnel the
/// path runs through, a hole being climbed floods) or a dive that takes longer than planned (stuck jumps under water)
/// is never seen again unless something replans. Seen in game: after mine_area opened a tunnel under a lake, move_to
/// went up through the water and the player drowned. This counts the remaining steps exactly like the planner (same
/// per-tile, work and honey costs; the current position starts with what the breath has used up,
/// <see cref="BreathMath.UsedSteps"/>), so a path the planner would refuse now is replanned.
/// </summary>
public static class BreathWatch
{
    /// <summary>Ticks between checks while following.</summary>
    public const int IntervalTicks = 10;

    /// <summary>Remaining steps looked at (a dive longer than this is caught when it gets closer).</summary>
    public const int Lookahead = 80;

    /// <summary>The head (top body row, either column) at body position <paramref name="p"/> is in water/honey, a thin
    /// film included (<see cref="TileInfo.ThinLiquid"/>), as the pathfinder counts it.</summary>
    public static bool HeadWet(ITileGrid g, TilePoint p) => Wet(g.Get(p.X, p.Y - 2)) || Wet(g.Get(p.X + 1, p.Y - 2));

    private static bool Wet(TileInfo t) => t.Kind is TileKind.Water or TileKind.Honey || t.ThinLiquid;

    private static bool HeadHoney(ITileGrid g, TilePoint p) =>
        g.Get(p.X, p.Y - 2).Kind == TileKind.Honey || g.Get(p.X + 1, p.Y - 2).Kind == TileKind.Honey;

    /// <summary>The first step of <paramref name="remaining"/> (followed from <paramref name="here"/>) whose submerged run
    /// exceeds <paramref name="maxSub"/>, or null. <paramref name="usedNow"/>: submerged steps the breath has used up
    /// (<see cref="MovementProfile.BreathUsedSteps"/>), counted only while the head is under at <paramref name="here"/>.</summary>
    public static BreathShortfall? Check(ITileGrid g, TilePoint here, IEnumerable<PathStep> remaining, int maxSub, int usedNow,
        bool waterBreathing = false)
    {
        if (waterBreathing) return null;
        maxSub = Math.Max(0, maxSub);
        int sub = HeadWet(g, here) ? BreathMath.StartRun(usedNow, maxSub) : 0;
        var prev = here;
        int i = 0, digs = 0;
        foreach (var s in remaining)
        {
            if (i >= Lookahead) break;
            if (s.Kind == MoveKind.Dig)
            {
                digs++; // the planner charges digs to the move they open (Pathfinder.SubmergedCost)
                i++;
                continue;
            }
            if (s.Kind is MoveKind.OpenDoor or MoveKind.CloseDoor) { i++; continue; }
            if (HeadWet(g, s.Pos))
            {
                int tiles = sub > 0 ? Math.Max(1, Math.Max(Math.Abs(s.Pos.X - prev.X), Math.Abs(s.Pos.Y - prev.Y))) : 1;
                int work = (s.Kind is MoveKind.BuildPlatform or MoveKind.BuildDown ? BreathMath.BuildUnderwaterSteps : 0) + digs;
                sub += (HeadHoney(g, s.Pos) ? 2 : 1) * tiles + work;
                if (sub > maxSub) return new BreathShortfall(i, s.Pos, sub, maxSub);
            }
            else sub = 0;
            digs = 0;
            prev = s.Pos;
            i++;
        }
        return null;
    }
    /// <summary>Head-wet steps (honey twice) the path from <paramref name="here"/> has left before its first step with the
    /// head dry: the rest of the underwater stretch. Null when the head is dry here, or the path stays under to its end or
    /// past the lookahead (no air ahead to count on).</summary>
    public static int? WetRunAhead(ITileGrid g, TilePoint here, IEnumerable<PathStep> remaining)
    {
        if (!HeadWet(g, here)) return null;
        int sub = 0, i = 0;
        var prev = here;
        foreach (var s in remaining)
        {
            if (i++ >= Lookahead) return null;
            if (s.Kind is MoveKind.Dig or MoveKind.OpenDoor or MoveKind.CloseDoor) continue;
            if (!HeadWet(g, s.Pos)) return sub;
            sub += (HeadHoney(g, s.Pos) ? 2 : 1) * Math.Max(1, Math.Max(Math.Abs(s.Pos.X - prev.X), Math.Abs(s.Pos.Y - prev.Y)));
            prev = s.Pos;
        }
        return null;
    }
}
