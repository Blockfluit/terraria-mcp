using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Observe;
using LlmPlayer.Observe;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.Localization;
using Terraria.Map;
using Terraria.ModLoader;

namespace LlmPlayer.Inventory;

public sealed record IngredientView(string Name, int Stack);

public sealed record RecipeView(string Result, int Stack, List<IngredientView> Ingredients, List<string> Stations);

/// <param name="Crafted">Times the recipe was crafted.</param>
/// <param name="Produced">Items made: Crafted × the recipe's yield (one Wooden Arrow craft makes 25).</param>
/// <param name="Dropped">Results that went onto the ground anyway (should not happen: crafts stop when the result
/// doesn't fit), with their item ids for pick_up_items.</param>
public sealed record CraftResult(string Item, int Crafted, int Requested, int Produced, string? Reason, int DroppedAtFeet,
    List<DroppedView>? Dropped = null);

public sealed record DroppedView(string Item, int Stack, int X, int Y, int Id);

public sealed record CraftedStep(string Item, int Crafted, int Planned);

/// <summary>craft with_intermediates: the requested item's outcome plus every intermediate craft, in order.</summary>
public sealed record ChainCraftResult(string Item, int Crafted, int Requested, List<CraftedStep> Intermediates, string? Reason, int DroppedAtFeet,
    List<DroppedView>? Dropped = null);

/// <summary>
/// Reading and crafting recipes exactly as the crafting UI does. Main thread only.
/// <para>Availability is always the game's own: <see cref="Recipe.FindRecipes"/> fills <c>Main.availableRecipe</c>
/// from the player's items (inventory, void bag, open chest), <c>Player.adjTile</c> (stations in range, refreshed
/// by <see cref="Refresh"/> before every lookup), recipe conditions (water, biome, …) and
/// <c>RecipeLoader.RecipeAvailable</c>.
/// A craft is only attempted for a recipe in that list.</para>
/// <para>A craft mirrors <c>Main.CraftItem</c> (the method behind clicking a recipe), except the result goes into the
/// inventory instead of the mouse cursor: clone <c>createItem</c>, roll its prefix, <see cref="Recipe.Create"/>
/// (consumes ingredients through <c>RecipeLoader.ConsumeIngredient</c>, so alchemy-table savings and mod consumption
/// hooks apply, then re-runs FindRecipes), then <c>RecipeLoader.OnCraft</c>. The result is handed to
/// <see cref="Player.GetItem"/>. Before every craft the result must fit (<see cref="CraftRoom.Fits"/>: a stack with room or
/// a free slot, after the ingredients are used): otherwise nothing more is crafted, and the reply says so listing the
/// cheapest stacks (refused with inventory_full when not even one fits; the LLM decides what to free). Anything that
/// still doesn't fit is dropped at the player's feet and reported with its position and id.</para>
/// <para>While a guide item sits in the Guide's slot, FindRecipes lists the guide's recipes instead of craftable
/// ones, so the guide slot is emptied for the duration of the call and restored afterwards (no frame passes).</para>
/// </summary>
public static class Crafting
{
    public const int MaxListed = 50;
    public const int MaxCraftCount = 999;

    // ---- listing -----------------------------------------------------------------------------------------------

    public static (List<RecipeView> Recipes, int Total) List(bool craftableOnly, string? name)
    {
        var views = new List<RecipeView>();
        int total = 0;
        WithoutGuideItem(() =>
        {
            Refresh(Main.LocalPlayer);
            foreach (var r in craftableOnly ? AvailableRecipes() : AllRecipes())
            {
                if (!RecipeMath.NameFilter(ResultName(r), name)) continue;
                total++;
                if (views.Count < MaxListed) views.Add(View(r));
            }
        });
        return (views, total);
    }

    public static RecipeView View(Recipe r) => new(
        r.createItem.Name,
        r.createItem.stack,
        r.requiredItem.Where(i => !i.IsAir).Select(i => new IngredientView(IngredientName(r, i), i.stack)).ToList(),
        r.requiredTile.Where(t => t >= 0).Select(StationName).Concat(r.Conditions.Select(c => c.Description.Value)).ToList());

    // ---- crafting ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Craft <paramref name="query"/> up to <paramref name="count"/> times. Throws missing_item (no recipe makes it,
    /// or ingredients short), missing_station (stations/conditions unmet) when not even one craft is possible.
    /// </summary>
    /// <param name="items">Instead of <paramref name="count"/>: craft until at least this many items are made (seen in
    /// play: count 999 of Wooden Arrow made 9725 arrows and used up all the wood; count is crafts, not items).</param>
    public static CraftResult Craft(Player p, string query, int count, int? items = null)
    {
        CraftResult? result = null;
        WithoutGuideItem(() => result = CraftInner(p, query, count, items));
        return result!;
    }

    private static CraftResult CraftInner(Player p, string query, int count, int? items)
    {
        Refresh(p);
        var candidates = AllRecipes().ToList();
        var matches = RecipeMath.MatchResults(candidates.Select(ResultName).ToList(), query);
        if (matches.Count == 0)
            throw new CommandError(ErrorCodes.MissingItem, $"no recipe makes '{query.Trim()}' (check the item name with list_recipes)");

        var available = new HashSet<int>(AvailableRecipes().Select(r => r.RecipeIndex));
        var recipes = matches.Select(i => candidates[i]).ToList();
        var picked = recipes[RecipeMath.PickRecipe(recipes.Select(r => new RecipeCandidate(
            available.Contains(r.RecipeIndex), MissingStations(p, r).Count == 0, RecipeMath.Missing(Ingredients(p, r)).Count)).ToList())];

        if (!available.Contains(picked.RecipeIndex)) throw Unavailable(p, picked);
        if (items is int wanted)
            count = Math.Clamp((wanted + Math.Max(1, picked.createItem.stack) - 1) / Math.Max(1, picked.createItem.stack), 1, MaxCraftCount);

        // Craft one at a time while the game still offers the recipe (alchemy savings can stretch ingredients past
        // a precomputed maximum, so the game's availability is the stop condition).
        int crafted = 0, dropped = 0;
        var drops = new List<DroppedView>();
        bool full = false;
        while (crafted < count && IsAvailable(picked))
        {
            if (!ResultFits(p, picked)) { full = true; break; }
            dropped += CraftOnce(p, picked, drops);
            crafted++;
        }
        if (full && crafted == 0)
            throw new CommandError(ErrorCodes.BadParams, FullReason(p, picked, 0, count));

        var (_, reason) = RecipeMath.PlanCount(count, crafted);
        if (full)
            reason = FullReason(p, picked, crafted, count);
        else if (reason != null)
        {
            var missing = RecipeMath.Missing(Ingredients(p, picked));
            var stations = MissingStations(p, picked);
            reason += missing.Count > 0 ? $" (next one needs {RecipeMath.Describe(missing)})"
                : stations.Count > 0 ? $" (missing {string.Join(", ", stations)})"
                : " (recipe no longer available)";
        }
        if (dropped > 0)
            reason = (reason == null ? "" : reason + "; ") + DroppedNote(drops);
        return new CraftResult(picked.createItem.Name, crafted, count, crafted * Math.Max(1, picked.createItem.stack), reason, dropped,
            drops.Count > 0 ? drops : null);
    }

    /// <summary>
    /// craft with_intermediates: like <see cref="Craft"/>, but ingredients the player is short of are crafted first from
    /// their own recipes when possible (<see cref="CraftChain"/> plans it from the items the player has and the stations
    /// in range now). Every craft, intermediate or final, is a normal <see cref="CraftOnce"/> of a recipe the game lists
    /// as available at that moment; if one isn't (the plan was off, e.g. a hidden condition), it stops there and reports
    /// what was crafted. Throws like <see cref="Craft"/> when no plan works (missing_station if the item's own recipe
    /// lacks a station, else missing_item with the chain explanation).
    /// </summary>
    public static ChainCraftResult CraftWithIntermediates(Player p, string query, int count)
    {
        ChainCraftResult? result = null;
        WithoutGuideItem(() => result = ChainInner(p, query, count));
        return result!;
    }

    private static ChainCraftResult ChainInner(Player p, string query, int count)
    {
        Refresh(p);
        var all = AllRecipes().ToList();
        var matches = RecipeMath.MatchResults(all.Select(ResultName).ToList(), query);
        if (matches.Count == 0)
            throw new CommandError(ErrorCodes.MissingItem, $"no recipe makes '{query.Trim()}' (check the item name with list_recipes)");

        var byResult = all.GroupBy(r => r.createItem.type).ToDictionary(g => g.Key, g => g.ToList());
        var chainCache = new Dictionary<int, ChainRecipe>();
        ChainRecipe ToChainCached(Recipe r) => chainCache.TryGetValue(r.RecipeIndex, out var c) ? c : chainCache[r.RecipeIndex] = ToChain(p, r);
        IReadOnlyList<ChainRecipe> RecipesFor(int type) =>
            byResult.TryGetValue(type, out var list) ? list.Select(ToChainCached).ToList() : Array.Empty<ChainRecipe>();

        // Candidates in the same preference order as plain craft (available, then stations met, then fewest missing).
        var available = new HashSet<int>(AvailableRecipes().Select(r => r.RecipeIndex));
        var candidates = matches.Select(i => all[i])
            .OrderByDescending(r => available.Contains(r.RecipeIndex))
            .ThenByDescending(r => MissingStations(p, r).Count == 0)
            .ThenBy(r => RecipeMath.Missing(Ingredients(p, r)).Count)
            .ToList();

        var owned = OwnedItems(p);
        ChainPlan? firstFailure = null;
        foreach (var r in candidates)
        {
            var plan = CraftChain.Plan(ToChainCached(r), count, owned, RecipesFor);
            if (plan.Ok) return Execute(p, r, count, plan);
            firstFailure ??= plan;
        }
        var best = candidates[0];
        var stations = MissingStations(p, best);
        if (stations.Count > 0)
            throw new CommandError(ErrorCodes.MissingStation,
                $"{best.createItem.Name} needs: {string.Join(", ", stations)} (stand near it; stations count within a few tiles)");
        throw new CommandError(ErrorCodes.MissingItem, $"can't craft {best.createItem.Name} x{count}, even with intermediates: {firstFailure!.Problem}");
    }

    private static ChainCraftResult Execute(Player p, Recipe top, int count, ChainPlan plan)
    {
        var steps = new List<CraftedStep>();
        var drops = new List<DroppedView>();
        int dropped = 0, topCrafted = 0;
        string? reason = null;
        for (int si = 0; si < plan.Steps.Count; si++)
        {
            var step = plan.Steps[si];
            var r = Main.recipe[step.RecipeId];
            int crafted = 0;
            bool full = false;
            while (crafted < step.Times && IsAvailable(r))
            {
                if (!ResultFits(p, r)) { full = true; break; }
                dropped += CraftOnce(p, r, drops);
                crafted++;
            }
            bool isTop = si == plan.Steps.Count - 1; // the plan always ends with the requested recipe
            if (isTop) topCrafted = crafted;
            else steps.Add(new CraftedStep(r.createItem.Name, crafted, step.Times));
            if (full)
            {
                // Nothing at all crafted yet: refuse like a plain craft (no ingredients used).
                if (si == 0 && crafted == 0) throw new CommandError(ErrorCodes.BadParams, FullReason(p, r, 0, step.Times));
                reason = $"stopped at {r.createItem.Name}: " + FullReason(p, r, crafted, step.Times);
                break;
            }
            if (crafted < step.Times)
            {
                var missing = RecipeMath.Missing(Ingredients(p, r));
                var lacking = MissingStations(p, r);
                reason = $"stopped at {r.createItem.Name}: crafted {crafted} of {step.Times}" +
                    (missing.Count > 0 ? $" (next one needs {RecipeMath.Describe(missing)})"
                    : lacking.Count > 0 ? $" (missing {string.Join(", ", lacking)})"
                    : " (recipe no longer available)");
                break;
            }
        }
        if (dropped > 0)
            reason = (reason == null ? "" : reason + "; ") + DroppedNote(drops);
        return new ChainCraftResult(top.createItem.Name, topCrafted, count, steps, reason, dropped, drops.Count > 0 ? drops : null);
    }

    /// <summary>The planner's view of a recipe: ingredients with every item type they accept (recipe groups), and
    /// whether its stations and conditions are met right now.</summary>
    private static ChainRecipe ToChain(Player p, Recipe r)
    {
        var ings = new List<ChainIngredient>();
        foreach (var req in r.requiredItem)
        {
            if (req.IsAir) continue;
            var accepted = new HashSet<int> { req.type };
            foreach (int g in r.acceptedGroups)
                if (RecipeGroup.recipeGroups.TryGetValue(g, out var group) && group.ContainsItem(req.type))
                    accepted.UnionWith(group.ValidItems);
            ings.Add(new ChainIngredient(IngredientName(r, req), req.type, accepted, req.stack));
        }
        var missing = MissingStations(p, r);
        return new ChainRecipe(r.RecipeIndex, r.createItem.Name, r.createItem.type, r.createItem.stack, ings, missing.Count == 0, missing);
    }

    /// <summary>Would one more craft of <paramref name="r"/> fit into the inventory (<see cref="CraftRoom.Fits"/>)? Coins
    /// go to their own slots and always fit.</summary>
    private static bool ResultFits(Player p, Recipe r)
    {
        var result = r.createItem;
        if (result.IsACoin) return true;
        var slots = new List<SlotStack>();
        for (int i = 0; i < 58 && i < p.inventory.Length; i++)
        {
            var it = p.inventory[i];
            slots.Add(it == null || it.IsAir ? new SlotStack(i, 0, 0, 0) : new SlotStack(i, it.type, it.stack, it.maxStack));
        }
        var consumes = new List<Consumption>();
        foreach (var req in r.requiredItem)
        {
            if (req.IsAir) continue;
            var accepted = new HashSet<int> { req.type };
            foreach (int g in r.acceptedGroups)
                if (RecipeGroup.recipeGroups.TryGetValue(g, out var group) && group.ContainsItem(req.type))
                    accepted.UnionWith(group.ValidItems);
            consumes.Add(new Consumption(accepted, req.stack));
        }
        return CraftRoom.Fits(slots, result.type, result.maxStack, result.ammo > 0 && !result.notAmmo, Math.Max(1, result.stack), consumes);
    }

    /// <summary><see cref="CraftRoom.FullReason"/> with the cheapest stacks that aren't this recipe's own ingredients.</summary>
    private static string FullReason(Player p, Recipe r, int crafted, int requested)
    {
        var ingredients = new HashSet<int>();
        foreach (var req in r.requiredItem)
        {
            if (req.IsAir) continue;
            ingredients.Add(req.type);
            foreach (int g in r.acceptedGroups)
                if (RecipeGroup.recipeGroups.TryGetValue(g, out var group) && group.ContainsItem(req.type))
                    ingredients.UnionWith(group.ValidItems);
        }
        var slots = InventorySpace.SlotsOf(p).Where(s => !ingredients.Contains(p.inventory[s.Slot].type)).ToList();
        return CraftRoom.FullReason(r.createItem.Name, Math.Max(1, r.createItem.stack), crafted, requested, FullInventory.Cheapest(slots));
    }

    private static string DroppedNote(List<DroppedView> drops) =>
        CraftRoom.DroppedNote(drops.Select(d => (d.Item, d.Stack, d.X, d.Y, d.Id)).ToList());

    /// <summary>One craft, as Main.CraftItem. Returns how many result items had to be dropped (inventory full); each drop
    /// goes into <paramref name="drops"/> with its position and item id.</summary>
    private static int CraftOnce(Player p, Recipe r, List<DroppedView> drops)
    {
        var item = r.createItem.Clone();
        item.Prefix(-1);
        r.Create(); // consumes ingredients (RecipeLoader.ConsumeIngredient), notifies achievements, FindRecipes
        RecipeLoader.OnCraft(item, r, new Item()); // destination: an empty mouse cursor, like a normal craft
        PopupText.NewText(PopupTextContext.ItemCraft, item, item.stack);
        SoundEngine.PlaySound(SoundID.Grab);

        var left = p.GetItem(p.whoAmI, item, GetItemSettings.InventoryUIToInventorySettingsShowAsNew);
        if (left == null || left.IsAir) return 0;
        int n = left.stack;
        Observe.PlayMetricsHost.M.NoteCraftDropped(n); // the result really drops here (CraftRoom refuses most of these first)
        int id = p.QuickSpawnItem(p.GetSource_Misc("LlmPlayer:craft"), left, n);
        var (tx, ty) = id >= 0 && id < Main.maxItems ? EntityReader.TileOf(Main.item[id]) : StateReader.StandingTile(p);
        drops.Add(new DroppedView(left.Name, n, tx, ty, id));
        return n;
    }

    /// <summary>"; Furnace at (4217,548) 6 tiles away" for each missing station the player can see, else a hint.</summary>
    private static string NearestStations(Player p, List<string> stations)
    {
        var parts = new List<string>();
        foreach (var name in stations)
        {
            try
            {
                var near = Observe.Finder.Find(p, "station", name, 60);
                if (near.Count > 0) parts.Add($"{near[0].Name} at ({near[0].X},{near[0].Y}) {near[0].Distance:0} tiles away");
            }
            catch (CommandError)
            {
                // Conditions like "Near honey" aren't stations: point at the nearest visible pool of that liquid.
                string? liquid = new[] { "honey", "water", "lava", "shimmer" }.FirstOrDefault(l => name.Contains(l, StringComparison.OrdinalIgnoreCase));
                if (liquid == null) continue;
                var pool = Observe.Finder.Find(p, "liquid", liquid, 60);
                parts.Add(pool.Count > 0
                    ? $"{liquid} at ({pool[0].X},{pool[0].Y}) {pool[0].Distance:0} tiles away (stand within 4 tiles beside / 3 above or below it)"
                    : $"no {liquid} visible (find category=liquid name={liquid})");
            }
        }
        return parts.Count > 0 ? "; nearest: " + string.Join(", ", parts) + " (move_to next to it)" : "; none visible nearby (craft and place one)";
    }

    private static CommandError Unavailable(Player p, Recipe r)
    {
        var stations = MissingStations(p, r);
        if (stations.Count > 0)
            return new CommandError(ErrorCodes.MissingStation,
                $"{r.createItem.Name} needs: {string.Join(", ", stations)}" + (r.requiredTile.Any(t => t >= 0 && !p.adjTile[t])
                    ? $" — stations count within 4 tiles left/right and 3 up/down of the player's centre{NearestStations(p, stations)}" : ""));
        var missing = RecipeMath.Missing(Ingredients(p, r));
        if (missing.Count > 0)
            return new CommandError(ErrorCodes.MissingItem, $"{r.createItem.Name} needs {RecipeMath.Describe(missing)}{PlainOnlyNote(p, r)}");
        return new CommandError(ErrorCodes.MissingItem, $"{r.createItem.Name} can't be crafted right now (a mod or hidden condition blocks it)");
    }

    /// <summary>
    /// Re-detect the stations in range, then the craftable recipes. Vanilla only calls <c>Player.AdjTiles</c> from
    /// <c>Player.Update</c> while the inventory is open, and the AI never opens it, so without this
    /// <c>Player.adjTile</c> stays stale and a Work Bench right next to the player doesn't count.
    /// </summary>
    private static void Refresh(Player p)
    {
        p.AdjTiles();
        Recipe.FindRecipes();
    }

    // ---- recipe facts ------------------------------------------------------------------------------------------

    private static IEnumerable<Recipe> AvailableRecipes()
    {
        for (int i = 0; i < Main.numAvailableRecipes; i++)
            yield return Main.recipe[Main.availableRecipe[i]];
    }

    private static IEnumerable<Recipe> AllRecipes()
    {
        for (int i = 0; i < Recipe.numRecipes; i++)
        {
            var r = Main.recipe[i];
            if (r != null && !r.Disabled && !r.createItem.IsAir) yield return r;
        }
    }

    private static bool IsAvailable(Recipe r)
    {
        for (int i = 0; i < Main.numAvailableRecipes; i++)
            if (Main.availableRecipe[i] == r.RecipeIndex) return true;
        return false;
    }

    private static ItemName ResultName(Recipe r) => new(r.createItem.Name, ItemLookup.InternalName(r.createItem.type));

    /// <summary>Unmet stations (by name) and unmet conditions (by description, e.g. "Near Water").</summary>
    public static List<string> MissingStations(Player p, Recipe r)
    {
        var list = new List<string>();
        foreach (int t in r.requiredTile)
            if (t >= 0 && !p.adjTile[t]) list.Add(StationName(t));
        foreach (var c in r.Conditions)
            if (!c.IsMet()) list.Add(c.Description.Value + LiquidHint(p, c));
        return list;
    }

    /// <summary>For an unmet Near Water/Lava/Honey: vanilla's rule and the nearest full enough tile seen (<see cref="NearLiquid"/>).</summary>
    private static string LiquidHint(Player p, Condition c)
    {
        int kind = c == Condition.NearWater ? LiquidID.Water : c == Condition.NearLava ? LiquidID.Lava : c == Condition.NearHoney ? LiquidID.Honey : -1;
        if (kind < 0) return "";
        int cx = (int)(p.Center.X / 16f), standRow = (int)((p.position.Y + p.height) / 16f);
        return NearLiquid.Hint(kind == LiquidID.Water ? "water" : kind == LiquidID.Lava ? "lava" : "honey", cx, standRow, (x, y) =>
            !WorldGen.InWorld(x, y, 1) || !Visibility.IsTileVisible(x, y) ? null
            : Main.tile[x, y] is var t && t.LiquidType == kind ? t.LiquidAmount : 0);
    }

    /// <summary>Per ingredient: need for one craft, and how many the player has (recipe groups count every member).</summary>
    public static List<Ingredient> Ingredients(Player p, Recipe r)
    {
        var owned = OwnedItems(p);
        var list = new List<Ingredient>();
        foreach (var req in r.requiredItem)
        {
            if (req.IsAir) continue;
            int have = 0;
            foreach (var (type, stack) in owned)
                if (type == req.type || r.AcceptedByItemGroups(type, req.type)) have += stack;
            list.Add(new Ingredient(IngredientName(r, req), req.stack, have));
        }
        return list;
    }

    /// <summary>Items FindRecipes crafts from: inventory 0-57, the void bag if active, and the open chest/bank.</summary>
    private static Dictionary<int, int> OwnedItems(Player p)
    {
        var owned = new Dictionary<int, int>();
        void Add(Item[]? items, int n)
        {
            if (items == null) return;
            for (int i = 0; i < n && i < items.Length; i++)
                if (items[i] is { IsAir: false } it) owned[it.type] = owned.GetValueOrDefault(it.type) + it.stack;
        }
        Add(p.inventory, 58);
        if (p.useVoidBag()) Add(p.bank4.item, p.bank4.item.Length);
        var open = p.chest switch
        {
            >= 0 when p.chest < Main.chest.Length => Main.chest[p.chest]?.item,
            -2 => p.bank.item,
            -3 => p.bank2.item,
            -4 => p.bank3.item,
            -5 when !p.useVoidBag() => p.bank4.item,
            _ => null,
        };
        Add(open, open?.Length ?? 0);
        return owned;
    }

    /// <summary>" (this recipe takes Wood itself: your Ebonwood doesn't count, as in vanilla)" for an ingredient the recipe
    /// doesn't accept a group for while the player holds other members of a group it belongs to. Seen in play: Wood Fishing
    /// Pole "needs Wood x8" with 86 Ebonwood in the pack read like a bug; vanilla's own recipe takes plain Wood only.</summary>
    private static string PlainOnlyNote(Player p, Recipe r)
    {
        var owned = OwnedItems(p);
        var notes = new List<string>();
        foreach (var req in r.requiredItem)
        {
            if (req.IsAir || IngredientName(r, req) != req.Name) continue; // group ingredients ("Any Wood") take every member
            var others = RecipeGroup.recipeGroups.Values.Where(g => g.ContainsItem(req.type))
                .SelectMany(g => g.ValidItems).Where(t => t != req.type && owned.ContainsKey(t)).Distinct()
                .Select(t => Lang.GetItemNameValue(t)).ToList();
            if (others.Count > 0) notes.Add($"{req.Name} itself: your {string.Join(", ", others)} doesn't count");
        }
        return notes.Count > 0 ? $" (this recipe takes {string.Join("; ", notes)}, as in vanilla)" : "";
    }

    private static string IngredientName(Recipe r, Item req)
    {
        foreach (int g in r.acceptedGroups)
            if (RecipeGroup.recipeGroups.TryGetValue(g, out var group) && group.ContainsItem(req.type)) return group.GetText();
        return req.Name;
    }

    /// <summary>The station's name as the crafting UI shows it ("Work Bench", "Iron Anvil").</summary>
    public static string StationName(int tile)
    {
        string name = Lang.GetMapObjectName(MapHelper.TileToLookup(tile, Recipe.GetRequiredTileStyle(tile)));
        if (!string.IsNullOrWhiteSpace(name)) return name;
        if (TileLoader.GetTile(tile) is { } mt) return mt.Name;
        return TileID.Search.TryGetName(tile, out var n) ? n : $"tile {tile}";
    }

    private static void WithoutGuideItem(Action action)
    {
        var guide = Main.guideItem;
        bool swap = guide != null && !guide.IsAir;
        if (swap) Main.guideItem = new Item();
        try
        {
            action();
        }
        finally
        {
            if (swap)
            {
                Main.guideItem = guide!;
                Recipe.FindRecipes();
            }
        }
    }
}
