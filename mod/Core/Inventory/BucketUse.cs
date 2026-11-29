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
