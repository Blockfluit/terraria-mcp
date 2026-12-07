using System.Text.Json;
using LlmPlayer.Bridge;
using LlmPlayer.Core.Npc;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Interact;
using LlmPlayer.Interact;
using LlmPlayer.Observe;
using LlmPlayer.Tasks;
using Terraria;

namespace LlmPlayer.Commands;

/// <summary>
/// Containers and beds. open_chest and use_bed start tasks (walk within reach, then right-click like vanilla);
/// chest_deposit, chest_withdraw and close_chest are instant actions on the container that is open
/// (<see cref="ChestAccess"/>). Contents are only reported once a container is open (fair vision: a player sees
/// them only then).
/// </summary>
[CommandGroup]
public static class ChestCommands
{
    public static void Register()
    {
        CommandRouter.Register("open_chest", p =>
        {
            var pl = Main.LocalPlayer;
            // Seen before, not in view now: walk within sight first, then check and open as usual.
            if (Params.Has(p, "x") && Params.Has(p, "y") && Params.Int(p, "x") is var sx && Params.Int(p, "y") is var sy
                && WorldGen.InWorld(sx, sy, 10) && SeenTiles.Remembered(sx, sy))
            {
                var walk = new SightFirstTask("open_chest", new Core.Grid.TilePoint(sx, sy), () =>
                {
                    var seen = ChestAccess.Resolve(sx, sy) ?? throw new CommandError(ErrorCodes.BadParams, $"no chest or other container at ({sx},{sy})");
                    if (ChestAccess.Refusal(Main.LocalPlayer, seen) is { } no) throw new CommandError(ErrorCodes.BadParams, no);
                    return new OpenChestTask(seen);
                });
                TaskHost.Start(walk);
                return new { Started = true, Task = walk.Name, Chest = (object?)null, SightFirst = true, Note = (string?)$"({sx},{sy}) was seen before but is not in view: walking within sight first, then opening" };
            }
            var c = Params.Has(p, "x") || Params.Has(p, "y") ? ContainerAt(p) : NearestContainer(pl);
            if (ChestAccess.Refusal(pl, c) is { } why) throw new CommandError(ErrorCodes.BadParams, why);
            var task = new OpenChestTask(c);
            TaskHost.Start(task);
            // Any tile of a 2x2 chest names the same chest: say which one (its origin, the top-left tile) was meant.
            string? note = Params.Has(p, "x") && Params.Has(p, "y") && (Params.Int(p, "x") != c.X || Params.Int(p, "y") != c.Y)
                ? $"({Params.Int(p, "x")},{Params.Int(p, "y")}) is a tile of the {ChestAccess.NameOf(c)} at ({c.X},{c.Y}) (its top-left tile, the origin every chest reply uses)"
                : null;
            return new { Started = true, Task = task.Name, Chest = (object?)new { c.X, c.Y, Name = ChestAccess.NameOf(c) }, SightFirst = false, Note = note };
        }, isAction: true);

        CommandRouter.Register("close_chest", _ =>
        {
            var pl = Main.LocalPlayer;
            var info = ChestAccess.OpenInfo(pl);
            return new { Closed = ChestAccess.Close(pl), Chest = info };
        }, isAction: true);

        CommandRouter.Register("chest_deposit", p => Transfer(p, deposit: true), isAction: true);
        CommandRouter.Register("chest_withdraw", p => Transfer(p, deposit: false), isAction: true);

        CommandRouter.Register("use_bed", p =>
        {
            var pl = Main.LocalPlayer;
            BedRef bed;
            if (Params.Has(p, "x") || Params.Has(p, "y"))
            {
                var (x, y) = Coords(p);
                bed = BedAccess.Resolve(x, y) ?? throw new CommandError(ErrorCodes.BadParams, $"no bed at ({x},{y})");
            }
            else
            {
                var hit = Finder.Find(pl, "bed", null).FirstOrDefault()
                          ?? throw new CommandError(ErrorCodes.BadParams, "no visible bed nearby (give x,y or explore)");
                bed = BedAccess.Resolve(hit.X, hit.Y) ?? throw new CommandError(ErrorCodes.BadParams, $"no bed at ({hit.X},{hit.Y})");
            }
            SleepSpec? sleep = null;
            bool wantSleep = Params.Bool(p, "sleep", false);
            if (!wantSleep && (Params.Has(p, "until") || Params.Has(p, "seconds") || Params.Has(p, "next")))
                throw new CommandError(ErrorCodes.BadParams, "until / seconds / next only go with sleep: true");
            if (wantSleep)
            {
                int? target = null;
                string? text = null;
                if (Params.Has(p, "until"))
                {
                    text = Params.String(p, "until").Trim();
                    if (!SleepRules.TryParseTarget(text, out int pos))
                        throw new CommandError(ErrorCodes.BadParams, "until must be dawn, dusk, noon, midnight or a clock time H:MM (24 h, or with AM/PM)");
                    target = pos;
                }
                double? secs = Params.Has(p, "seconds") ? Params.Float(p, "seconds") : null;
                if (secs is { } sv && (sv <= 0 || sv > SleepRules.MaxSeconds))
                    throw new CommandError(ErrorCodes.BadParams, $"seconds must be in (0, {SleepRules.MaxSeconds}]");
                if (target == null && secs == null) throw new CommandError(ErrorCodes.BadParams, "sleep: true needs until (dawn, dusk, H:MM) or seconds");
                if (UseBedTask.NoFastTime() is { } no)
                    throw new CommandError(ErrorCodes.BadParams, $"sleeping wouldn't make time pass faster now: {no}");
                bool next = Params.Bool(p, "next", false);
                if (next && target == null) throw new CommandError(ErrorCodes.BadParams, "next only goes with until");
                sleep = new SleepSpec(target, text, secs, next);
            }
            var task = new UseBedTask(bed, sleep);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Bed = new { bed.X, bed.Y }, Sleep = wantSleep };
        }, isAction: true);
    }

    private static (int X, int Y) Coords(JsonElement p)
    {
        if (!Params.Has(p, "x") || !Params.Has(p, "y")) throw new CommandError(ErrorCodes.BadParams, "give both x and y, or neither");
        int x = Params.Int(p, "x"), y = Params.Int(p, "y");
        if (!WorldGen.InWorld(x, y, 10)) throw new CommandError(ErrorCodes.BadParams, $"({x},{y}) is outside the world");
        if (!Visibility.IsTileVisible(x, y)) throw new CommandError(ErrorCodes.NotVisible, $"({x},{y}) is not visible");
        return (x, y);
    }

    private static ContainerRef ContainerAt(JsonElement p)
    {
        var (x, y) = Coords(p);
        return ChestAccess.Resolve(x, y) ?? throw new CommandError(ErrorCodes.BadParams, $"no chest or other container at ({x},{y})");
    }

    private static ContainerRef NearestContainer(Player pl)
    {
        foreach (var hit in Finder.Find(pl, "chest", null))
            if (ChestAccess.Resolve(hit.X, hit.Y) is { } c && ChestAccess.Refusal(pl, c) == null) return c;
        throw new CommandError(ErrorCodes.BadParams, "no visible chest you can open nearby (give x,y or explore)");
    }

    /// <summary>
    /// chest_deposit {item, count?} | {items: [name | {name, count}]} | {all: true} | {quick_stack: true};
    /// chest_withdraw {item, count?} | {items: [...]} | {all: true}.
    /// Returns {moved: [{name, count}], chest: {x, y, name}, items: [{slot, name, stack}]} (moved counts are what left
    /// the inventory for a deposit, what arrived for a withdrawal).
    /// </summary>
    private static object Transfer(JsonElement p, bool deposit)
    {
        var pl = Main.LocalPlayer;
        var items = ChestAccess.OpenItems(pl) ?? ChestAccess.Reopen(pl, out string why) ?? throw new CommandError(ErrorCodes.BadParams, why);
        bool all = Params.Bool(p, "all", false), quick = deposit && Params.Bool(p, "quick_stack", false);
        // items: [...]: several items in one call, each a name (all of it) or {name, count} (seen in play: a run_plan
        // step listed them and was refused; depositing a haul took one call per item).
        var list = Params.Has(p, "items")
            ? p.GetProperty("items").EnumerateArray().Select(ListEntry).Where(q => q.Query.Trim().Length > 0).ToList()
            : null;
        if (list is { Count: 0 }) throw new CommandError(ErrorCodes.BadParams, "items must name at least one item");
        bool hasItem = Params.Has(p, "item");
        if ((all ? 1 : 0) + (quick ? 1 : 0) + (hasItem ? 1 : 0) + (list != null ? 1 : 0) != 1)
            throw new CommandError(ErrorCodes.BadParams, deposit ? "give exactly one of item, items, all: true or quick_stack: true" : "give exactly one of item, items or all: true");
        int? count = null;
        if (Params.Has(p, "count"))
        {
            if (!hasItem) throw new CommandError(ErrorCodes.BadParams, "count only goes with item");
            count = Params.Int(p, "count");
            if (count < 1) throw new CommandError(ErrorCodes.BadParams, "count must be at least 1");
        }
        var queries = hasItem ? new List<(string Query, int? Count)> { (Params.String(p, "item"), count) } : list;

        var before = ChestAccess.Snapshot(items);
        var invBefore = deposit ? InventoryCounts(pl) : null;
        var missing = new List<string>();
        if (queries != null)
        {
            foreach (var (q, n) in queries)
            {
                string? error;
                if (deposit) ChestAccess.DepositItem(pl, q, n, out error);
                else ChestAccess.WithdrawItem(pl, items, q, n, out error);
                if (error != null) missing.Add(error);
            }
            if (missing.Count == queries.Count)
                throw new CommandError(missing.All(m => m.StartsWith("no '")) ? ErrorCodes.MissingItem : ErrorCodes.BadParams, string.Join("; ", missing));
        }
        else if (deposit)
        {
            if (quick) ChestAccess.QuickStack(pl);
            else ChestAccess.DepositAll(pl);
        }
        else ChestAccess.LootAll();

        items = ChestAccess.OpenItems(pl) ?? items;
        var after = ChestAccess.Snapshot(items);
        var moved = InteractMath.Diff(before, after)
            .Select(d => new ItemDelta(d.Name, deposit ? d.Count : -d.Count))
            .Where(d => d.Count > 0)
            .ToList();
        int free = items.Count(it => it == null || it.IsAir);
        // What a deposit left behind for want of room (only when the container is full now): item = the rest of what was
        // asked for; all = the main-inventory items still there (vanilla Deposit All takes slots 10-49, no favorites);
        // quick_stack = items the container holds whose stacks there are full.
        var notMoved = new List<ItemDelta>();
        if (deposit && free == 0)
        {
            var invAfter = InventoryCounts(pl, queries != null ? 0 : 10);
            if (queries != null)
            {
                foreach (var (name, had) in invBefore!)
                {
                    int left = invAfter.GetValueOrDefault(name);
                    if (left == 0) continue;
                    var q = queries.FirstOrDefault(q => InteractMath.MatchAll(new Core.Observe.ItemName?[] { new(name, name) }, q.Query).Any());
                    if (q.Query == null) continue;
                    int want = q.Count is { } c ? Math.Min(c, had) : had;
                    int miss = want - (had - left);
                    if (miss > 0) notMoved.Add(new ItemDelta(name, miss));
                }
            }
            else
                foreach (var (name, left) in invAfter)
                    if (!quick || after.Any(a => a.Name == name)) notMoved.Add(new ItemDelta(name, left));
        }
        return new
        {
            Moved = moved, Chest = ChestAccess.OpenInfo(pl), FreeSlots = free,
            NotMoved = notMoved.Count > 0 ? notMoved : null,
            Missing = missing.Count > 0 ? missing : null,
            Note = notMoved.Count > 0 ? "the container is full: notMoved didn't fit (only stacks it already holds take more)" : null,
            Items = after,
        };
    }

    /// <summary>One items entry: "Wood" (all of it) or {name, count}.</summary>
    private static (string Query, int? Count) ListEntry(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.String) return (e.GetString() ?? "", null);
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.String)
            throw new CommandError(ErrorCodes.BadParams, "each items entry is a name or {name, count}");
        int? c = null;
        if (e.TryGetProperty("count", out var ce))
            c = ce.ValueKind == JsonValueKind.Number && ce.TryGetInt32(out int v) ? v : 0;
        if (c < 1) throw new CommandError(ErrorCodes.BadParams, "items count must be at least 1");
        return (n.GetString()!, c);
    }

    /// <summary>Depositable inventory items by name from slot <paramref name="from"/> to 49 (favorites, coin/ammo slots and the item in use left out).</summary>
    private static Dictionary<string, int> InventoryCounts(Player pl, int from = 0)
    {
        var d = new Dictionary<string, int>();
        for (int i = from; i < 50; i++)
        {
            var it = pl.inventory[i];
            if (it.IsAir || it.favorited || (i == pl.selectedItem && (pl.itemAnimation > 0 || pl.channel))) continue;
            d[it.Name] = d.GetValueOrDefault(it.Name) + it.stack;
        }
        return d;
    }
}
