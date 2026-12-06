using LlmPlayer.Core.Interact;

namespace LlmPlayer.Core.Inventory;

/// <summary>use_item on an item vanilla opens with a right click in the inventory (crates, boss Treasure Bags, Goodie
/// / Herb Bags, Lock Boxes, presents, …): how many to open and what to say about it.</summary>
public static class ContainerOpen
{
    /// <summary>Opens to do: <paramref name="count"/> (null = 1), at most the stack.</summary>
    public static int Opens(int? count, int stack) => Math.Clamp(count ?? 1, 1, Math.Max(1, stack));

    /// <summary>Why a right click left the stack unchanged: vanilla opens a Golden Lock Box only with a Golden Key (used up)
    /// and an Obsidian Lock Box only with a Shadow Key (kept).</summary>
    public static string NotOpened(string name) => name switch
    {
        "Golden Lock Box" => "the game didn't open Golden Lock Box: it needs a Golden Key in the inventory",
        "Obsidian Lock Box" => "the game didn't open Obsidian Lock Box: it needs a Shadow Key in the inventory",
        _ => $"the game didn't open {name}",
    };

    /// <summary>"opened 3 Wooden Crate: +2 Iron Bar, +40 Copper Coin" from the inventory change (the opened
    /// containers' own loss left out).</summary>
    public static string Summary(string name, int opened, IReadOnlyList<ItemDelta> delta)
    {
        var got = delta.Where(d => d.Name != name).Select(d => (d.Count > 0 ? "+" : "") + $"{d.Count} {d.Name}").ToList();
        return $"opened {opened} {name}: " + (got.Count == 0 ? "nothing new in the inventory" : string.Join(", ", got));
    }
}
