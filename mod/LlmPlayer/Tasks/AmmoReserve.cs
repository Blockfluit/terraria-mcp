using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// Ammo kept for the fights the LLM picks (set_reflexes <c>reserve_ammo</c>, e.g. Jester's Arrows for a boss).
/// Auto-defend (and its blind fire) never fires it: it fires the cheapest other stack of the class, and a weapon with
/// only reserved ammo left counts as out of ammo for it. attack fires reserved ammo only when it names it with
/// <c>ammo</c> (or when nothing else of the class is left). In memory only, like the other set_reflexes settings.
/// </summary>
public static class AmmoReserve
{
    private static readonly HashSet<int> _types = new();
    private static readonly List<string> _names = new();

    /// <summary>The reserved item types (live view; auto-defend reads it every tick).</summary>
    public static IReadOnlyCollection<int> Types => _types;

    public static IReadOnlyList<string> Names => _names;

    public static void Set(IEnumerable<Item> items)
    {
        _types.Clear();
        _names.Clear();
        foreach (var it in items)
            if (_types.Add(it.type)) _names.Add(it.Name);
    }
}
