namespace LlmPlayer.Core.Inventory;

/// <summary>What a liquid item does: scoop liquid up (Empty Bucket, sponges) or pour it out (Water / Lava / Honey
/// Bucket, the bottomless ones).</summary>
public enum BucketKind { None, Scoop, Pour }

/// <summary>A liquid item aimed at a tile: the target's liquid before and after the use (amount 0..255, type name).
/// Fair: the tile is the one the player aims at, inside vanilla reach.</summary>
public sealed record LiquidOutcome(int X, int Y, BucketKind Kind, int AmountBefore, string? TypeBefore, int AmountAfter, string? TypeAfter);

/// <summary>
/// Buckets in vanilla act in the middle of the use animation, not when it starts: <c>Player.ItemCheck_UseBuckets</c>
/// runs only while <c>itemTime == 0 &amp;&amp; itemAnimation &gt; 0 &amp;&amp; controlUseItem</c>, and the use
/// starts with itemTime set, so the bucket scoops or pours a few ticks later, and only if "use" is still held then.
/// Seen in the engine: use_item released "use" the tick the animation began, the Empty Bucket animated and nothing
/// was scooped ("used Empty Bucket", still 3 empty). Pure rules for holding the press and judging the result.
/// </summary>
public static class BucketUse
{
    /// <summary>Keep "use" pressed during the animation of a bucket until it acted (its item time was applied again,
    /// i.e. it went from 0 back up, or the held stack changed), releasing before the animation's last tick so an
    /// auto-reusing bucket doesn't start a second use.</summary>
    public static bool KeepPressed(BucketKind kind, int itemAnimation, bool acted) =>
        kind != BucketKind.None && !acted && itemAnimation > 1;

    /// <summary>The liquid at the target changed the way the bucket works: less of it (scoop) or more (pour; a pour that
    /// met another liquid can also leave a block and no liquid: the caller passes AmountAfter 0 with a block as a
    /// change, see <see cref="Judge"/> with <paramref name="becameBlock"/>).</summary>
    public static bool Changed(LiquidOutcome o, bool becameBlock = false) => o.Kind switch
    {
        BucketKind.Scoop => o.AmountAfter < o.AmountBefore,
        BucketKind.Pour => o.AmountAfter > o.AmountBefore || o.TypeAfter != o.TypeBefore || becameBlock,
        _ => false,
    };

    /// <summary>Ticks a pour is watched after it acted before saying whether the liquid stayed at the target (it
    /// spreads to the sides or runs into a hole within about a second).</summary>
    public const int SettleTicks = 60;

    /// <summary>Less than this (of 255) left at the target counts as nothing: a film spread over a floor.</summary>
    public const int FilmAmount = 32;

    /// <summary>Hint for a pour whose liquid did not stay.</summary>
    public const string HoldHint = "to keep liquid in one place pour it into a 1-wide pit with solid sides and floor (mine one tile out of the floor)";

    /// <summary>
    /// A successful pour, judged again once the liquid settled: does the target still hold it? Seen in game: a Water
    /// Bucket poured onto a Chair inside a house reported "poured" while the water spread over the floor and ran off.
    /// <paramref name="amountSettled"/> = the target's liquid <see cref="SettleTicks"/> after the pour;
    /// <paramref name="occupant"/> = the non-solid tile there (a Chair), if any.
    /// </summary>
    public static UseResult Settled(UseResult poured, LiquidOutcome o, int amountSettled, string? occupant)
    {
        if (!poured.Ok || o.Kind != BucketKind.Pour) return poured;
        string at = $"({o.X},{o.Y})";
        if (amountSettled >= 200) return poured with { Detail = $"{poured.Detail}; poured: yes, it stays there ({amountSettled}/255)" };
        string where = occupant != null ? $" (the tile holds a {occupant})" : "";
        if (amountSettled >= o.AmountBefore + FilmAmount)
            return poured with { Detail = $"{poured.Detail}; poured: partly, only {amountSettled}/255 stayed at {at}{where}, the rest spread out; {HoldHint}" };
        string film = amountSettled > o.AmountBefore ? $" (a thin film, {amountSettled}/255)" : "";
        return poured with
        {
            Detail = $"used {poured.Item}: poured: no, nothing stayed at {at}{film}: " +
                     (occupant != null ? $"tile occupied by {occupant}, the liquid spread out or drained away" : "drained away (nothing holds it there)") +
                     $"; {HoldHint}",
        };
    }

    /// <summary>Success detail or the reason it failed (vanilla's conditions, so the LLM can fix the aim).</summary>
    public static UseResult Judge(string item, LiquidOutcome o, bool stackChanged, bool becameBlock = false)
    {
        bool ok = Changed(o, becameBlock) || stackChanged;
        string at = $"({o.X},{o.Y})";
        if (ok)
            return new UseResult(item, true, o.Kind == BucketKind.Scoop
                ? $"used {item}: scooped {o.TypeBefore ?? "liquid"} at {at}"
                : becameBlock ? $"used {item}: poured at {at}, it met another liquid and became a block"
                : $"used {item}: poured {o.TypeAfter ?? "liquid"} at {at}");
        return new UseResult(item, false, o.Kind == BucketKind.Scoop
            ? $"{item} scooped nothing at {at}: aim at a tile of liquid with enough liquid around it (vanilla wants more than 100 of 255 in the 3x3 around the tile), within reach"
            : $"{item} poured nothing at {at}: aim at an empty, non-solid tile (or one holding the same liquid), within reach; a tile holding a different liquid refuses it");
    }
}
