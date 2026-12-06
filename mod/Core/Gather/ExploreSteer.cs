using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

/// <summary>explore_caves' <c>direction</c>.</summary>
public enum SteerDir { Left, Right, Up, Down }

/// <summary>explore_caves' optional bounds (inclusive tile coordinates; null = unbounded on that side).</summary>
public sealed record ExploreBounds(int? XMin = null, int? XMax = null, int? YMin = null, int? YMax = null)
{
    public bool Contains(TilePoint c) =>
        (XMin is not { } a || c.X >= a) && (XMax is not { } b || c.X <= b)
        && (YMin is not { } t || c.Y >= t) && (YMax is not { } u || c.Y <= u);

    /// <summary>The 2x3 body standing at <paramref name="feet"/> (feet-left) lies inside.</summary>
    public bool ContainsBody(TilePoint feet) =>
        Contains(new TilePoint(feet.X, feet.Y - 2)) && Contains(new TilePoint(feet.X + 1, feet.Y));

    /// <summary>Why explore_caves can't start from <paramref name="feet"/> (null = fine): every stand must hold the whole
    /// body inside, so a body sticking out finds nothing and the task would end at once.</summary>
    public string? RefuseStart(TilePoint feet) => ContainsBody(feet) ? null :
        $"the bot at ({feet.X},{feet.Y}) is outside the bounds ({this}): its body (x {feet.X}..{feet.X + 1}, y {feet.Y - 2}..{feet.Y}) "
        + "must fit inside; move_to inside them first";

    /// <summary>How many tiles a tunnel <paramref name="dir"/> from the stand can run before its corridor leaves the
    /// bounds (int.MaxValue when unbounded that way).</summary>
    public int Room(TilePoint start, TunnelDir dir) => dir switch
    {
        TunnelDir.Down => YMax is { } u ? u - start.Y : int.MaxValue,
        TunnelDir.Left => XMin is { } a ? start.X - a : int.MaxValue,
        _ => XMax is { } b ? b - (start.X + 1) : int.MaxValue,
    };

    public override string ToString() =>
        $"x {XMin?.ToString() ?? "-inf"}..{XMax?.ToString() ?? "inf"}, y {YMin?.ToString() ?? "-inf"}..{YMax?.ToString() ?? "inf"}";
}

/// <summary>
/// Steering for explore_caves (pure logic): an optional <see cref="Direction"/> with a <see cref="Bias"/> (0..1) and
/// optional <see cref="Bounds"/>. Without either, every method is neutral and the exploration behaves as before.
/// <list type="bullet">
/// <item>Frontier walks: a stand behind the player (relative to the direction) costs <see cref="BehindWeight"/> x bias
/// per tile, one ahead earns <see cref="AheadWeight"/> x bias per tile (less than the walk costs, so the nearest
/// opening ahead still wins over a far one). Openings more than <see cref="MaxBehind"/> tiles behind the
/// <see cref="Front"/> (the farthest the exploration got that way, a ratchet) are skipped altogether.</item>
/// <item>Tunnels and relocations: one in the direction gets a bonus, the opposite one a large penalty (refused at
/// bias 1, or when it would end more than <see cref="MaxBehind"/> behind the front); sideways ones are unchanged.
/// There is no tunnel up, so "up" only penalizes going down.</item>
/// <item>Bounds: frontiers, stands, the reach flood, tunnels and relocations stay inside (a tunnel is cut short at the
/// edge); outside cells count as known for the relocation's unknown-region search.</item>
/// </list>
/// </summary>
public sealed class ExploreSteer
{
    public const double DefaultBias = 0.7;
    public const int BehindWeight = 4, AheadWeight = 1, MinBehind = 10;
    public const int TunnelBonus = 20, TunnelOpposite = 40, RelocBonus = 80, RelocOpposite = 250;

    public SteerDir? Direction { get; }
    public double Bias { get; }
    public ExploreBounds? Bounds { get; }

    /// <summary>The farthest along <see cref="Direction"/> the exploration has been (see <see cref="Advance"/>).</summary>
    public int? Front { get; private set; }

    /// <summary>explore_caves' radius: sets how far back from the front it may still go (<see cref="MaxBehind"/>).</summary>
    public int Radius { get; }

    public ExploreSteer(SteerDir? direction = null, double? bias = null, ExploreBounds? bounds = null, int radius = 80)
    {
        Radius = radius;
        Direction = direction;
        Bias = direction == null ? 0 : Math.Clamp(bias ?? DefaultBias, 0, 1);
        Bounds = bounds;
    }

    /// <summary>A copy as of now (the farthest point reached included), for a search on another thread.</summary>
    public ExploreSteer Snapshot() => new(Direction, Direction == null ? null : Bias, Bounds, Radius) { Front = Front };

    public static readonly ExploreSteer None = new();

    /// <summary>explore_caves' params to a steer, or why they're wrong (an error message for bad_params).</summary>
    public static (ExploreSteer? Steer, string? Error) FromParams(string? direction, double? bias,
        int? xMin, int? xMax, int? yMin, int? yMax, int radius = 80)
    {
        SteerDir? dir = null;
        if (direction != null)
        {
            dir = direction.Trim().ToLowerInvariant() switch
            {
                "left" => SteerDir.Left,
                "right" => SteerDir.Right,
                "up" => SteerDir.Up,
                "down" => SteerDir.Down,
                _ => null,
            };
            if (dir == null) return (null, $"direction must be left, right, up or down (got '{direction}')");
        }
        if (bias != null)
        {
            if (dir == null) return (null, "bias needs a direction");
            if (bias < 0 || bias > 1 || double.IsNaN(bias.Value)) return (null, "bias must be 0..1");
        }
        if (xMin > xMax) return (null, $"x_min ({xMin}) is greater than x_max ({xMax})");
        if (yMin > yMax) return (null, $"y_min ({yMin}) is greater than y_max ({yMax})");
        var bounds = xMin == null && xMax == null && yMin == null && yMax == null ? null : new ExploreBounds(xMin, xMax, yMin, yMax);
        return (new ExploreSteer(dir, bias, bounds, radius), null);
    }
    public bool IsNone => Direction == null && Bounds == null;

    /// <summary>Signed position of <paramref name="c"/> along the direction (larger = farther that way).</summary>
    public int Along(TilePoint c) => Direction switch
    {
        SteerDir.Right => c.X,
        SteerDir.Left => -c.X,
        SteerDir.Down => c.Y,
        SteerDir.Up => -c.Y,
        _ => 0,
    };

    /// <summary>Move the front forward to where the player is (never back).</summary>
    public void Advance(TilePoint here)
    {
        if (Direction == null) return;
        int a = Along(here);
        if (Front is not { } f || a > f) Front = a;
    }

    /// <summary>How far behind the front an opening may lie: (1 − bias) x radius, at least <see cref="MinBehind"/>.</summary>
    public int MaxBehind(int radius) => Math.Max(MinBehind, (int)Math.Round((1 - Bias) * radius));

    /// <summary>A frontier cell the exploration doesn't count: outside the bounds or too far behind the front.</summary>
    public bool SkipsFrontier(TilePoint c, int radius) =>
        (Bounds != null && !Bounds.Contains(c))
        || (Direction != null && Bias > 0 && Front is { } f && f - Along(c) > MaxBehind(radius));

    /// <summary>A stand the exploration doesn't walk to: the body would stick out of the bounds, or too far behind.</summary>
    public bool SkipsStand(TilePoint s, int radius) =>
        (Bounds != null && !Bounds.ContainsBody(s))
        || (Direction != null && Bias > 0 && Front is { } f && f - Along(s) > MaxBehind(radius));

    /// <summary>Added to a stand's score (lowest wins): behind the player costs, ahead earns a little.</summary>
    public int StandPenalty(TilePoint here, TilePoint stand)
    {
        if (Direction == null || Bias <= 0) return 0;
        int d = Along(stand) - Along(here);
        return (int)Math.Round(Bias * (d < 0 ? -d * BehindWeight : -d * AheadWeight));
    }

    /// <summary>The flood may enter this cell.</summary>
    public bool MayEnter(TilePoint c) => Bounds == null || Bounds.Contains(c);

    private static SteerDir Of(TunnelDir d) => d switch
    {
        TunnelDir.Down => SteerDir.Down,
        TunnelDir.Left => SteerDir.Left,
        _ => SteerDir.Right,
    };

    private static SteerDir Opposite(SteerDir d) => d switch
    {
        SteerDir.Left => SteerDir.Right,
        SteerDir.Right => SteerDir.Left,
        SteerDir.Up => SteerDir.Down,
        _ => SteerDir.Up,
    };

    public bool IsToward(TunnelDir d) => Direction == Of(d);
    public bool IsAway(TunnelDir d) => Direction is { } s && Opposite(s) == Of(d);

    /// <summary>Why a tunnel/relocation this way is refused outright (bias 1 and the opposite way), or null.</summary>
    public string? Refuses(TunnelDir d) =>
        IsAway(d) && Bias >= 1 ? $"direction {Direction.ToString()!.ToLowerInvariant()} (bias 1): not going {d.ToString().ToLowerInvariant()}" : null;

    /// <summary>Why a tunnel/relocation of <paramref name="length"/> tiles from <paramref name="start"/> goes too far
    /// back (its end more than <see cref="MaxBehind"/> behind the <see cref="Front"/>), or null.</summary>
    public string? TooFarBack(TilePoint start, TunnelDir d, int length)
    {
        if (Direction == null || Bias <= 0 || Front is not { } f || !IsAway(d)) return null;
        int back = f - (Along(start) - length);
        int max = MaxBehind(Radius);
        return back > max
            ? $"direction {Direction.ToString()!.ToLowerInvariant()}: would end {back} tiles back from the farthest point (max {max})"
            : null;
    }

    /// <summary>Added to a short tunnel's score.</summary>
    public int TunnelAdjust(TunnelDir d) =>
        IsToward(d) ? -(int)Math.Round(Bias * TunnelBonus) : IsAway(d) ? (int)Math.Round(Bias * TunnelOpposite) : 0;

    /// <summary>Added to a relocation's score.</summary>
    public int RelocateAdjust(TunnelDir d) =>
        IsToward(d) ? -(int)Math.Round(Bias * RelocBonus) : IsAway(d) ? (int)Math.Round(Bias * RelocOpposite) : 0;

    /// <summary>Tiles a tunnel/relocation this way may run inside the bounds.</summary>
    public int Room(TilePoint start, TunnelDir dir) => Bounds?.Room(start, dir) ?? int.MaxValue;

    public override string ToString() =>
        (Direction is { } d ? $"direction {d.ToString().ToLowerInvariant()} (bias {Bias:0.##})" : "")
        + (Bounds != null ? (Direction != null ? ", " : "") + $"bounds {Bounds}" : "");
}
