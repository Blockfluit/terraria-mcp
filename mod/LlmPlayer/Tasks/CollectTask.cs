using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Interact;
using LlmPlayer.Core.Observe;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using LlmPlayer.Safety;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>A collectible to break: its top-left tile, tile type and name.</summary>
public readonly record struct CollectTarget(TilePoint At, ushort Type, ValuableKind Kind, string Name);

/// <summary>What collect reports in the task's result.</summary>
/// <param name="Blessing">Altars: the ore the smash added, as the game's chat line says ("Cobalt Ore"), with
/// <c>AltarsSmashed</c> = the world's count after it.</param>
public sealed record CollectResult(string Broke, int X, int Y, List<ItemDelta> PickedUp, int TorchesPlaced = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Blessing = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? AltarsSmashed = null);

/// <summary>
/// Break one piece of natural loot (pot, life crystal, life fruit, the Enchanted Sword shrine's sword in stone) with
/// the best pickaxe (a Shadow Orb / Crimson Heart with allow_orb, or a Demon / Crimson Altar with allow_altar: with the
/// best hammer), through <see cref="TileWorker"/> (walk within vanilla reach, real swings: one hit breaks a pot),
/// then collect what dropped like chop_tree does (a <see cref="PickUpTask"/> limited to items that appeared since the
/// task started, radius 12, 6 s). Result: <see cref="CollectResult"/> with the inventory gain per item name.
/// Resolve with <see cref="Resolve"/> before starting.
/// </summary>
public sealed class CollectTask : IGameTask<GameCtx>
{
    private const int CollectRadius = 12, CollectTicks = 6 * 60;

    private readonly CollectTarget _t;
    private readonly HeldItemLease _lease = new();
    private readonly TileWorker _worker;
    private readonly bool[] _itemActiveAtStart = new bool[Main.maxItems];
    private List<SlotItem>? _invBefore;
    private PickUpTask? _collect;
    private bool _started;
    private int _altarsBefore;

    public string Name { get; }
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }

    /// <param name="torches">Light the walk there with torches (<see cref="MoveToTask.Torches"/>).</param>
    public CollectTask(CollectTarget target, string name = "collect", bool torches = false)
    {
        _t = target;
        Name = name;
        _worker = _t.Kind is ValuableKind.Orb or ValuableKind.Altar
            ? new TileWorker(name, BestHammer, "hammer", _lease) { Torches = torches } // vanilla: orbs and altars break only to hammers
            : new TileWorker(name, HeldItemLease.BestPickaxe, "pickaxe", _lease) { Torches = torches };
        Progress = $"breaking {_t.Name} at {_t.At}";
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        if (!_started)
        {
            _started = true;
            for (int i = 0; i < Main.maxItems; i++) _itemActiveAtStart[i] = Main.item[i].active;
            _invBefore = InventorySnapshot(ctx.Player);
            _altarsBefore = WorldGen.altarCount;
            _worker.Begin(ctx, _t.At);
        }

        if (_collect != null)
        {
            var c = _collect.Tick(ctx);
            Progress = $"{_t.Name} broken; collecting drops: {_collect.Progress}";
            if (c == GameTaskStatus.Running) return GameTaskStatus.Running;
            _collect = null;
            var gained = InteractMath.Diff(_invBefore!, InventorySnapshot(ctx.Player)).Where(d => d.Count > 0).ToList();
            if (_t.Kind == ValuableKind.Altar)
            {
                string? ore = AltarBlessing(_altarsBefore);
                Result = new CollectResult(_t.Name, _t.At.X, _t.At.Y, gained, _worker.TorchesPlaced, ore, WorldGen.altarCount);
                int tier = AltarSmash.NextTier(_altarsBefore);
                return Finish(ctx, GameTaskStatus.Succeeded,
                    $"smashed the {_t.Name}: the world has been blessed with {ore ?? AltarSmash.TierName(tier)} (pick power {AltarSmash.TierPickPower(tier)}); "
                    + "Wraiths may spawn: deal with them before the next altar");
            }
            Result = new CollectResult(_t.Name, _t.At.X, _t.At.Y, gained, _worker.TorchesPlaced);
            return Finish(ctx, GameTaskStatus.Succeeded, gained.Count == 0 ? $"broke {_t.Name}; nothing picked up" : $"broke {_t.Name}");
        }

        bool gone = !Present(_t);
        if (!gone && (_t.Kind is ValuableKind.Orb or ValuableKind.Larva or ValuableKind.PlanteraBulb or ValuableKind.Altar ? Protection.IsProtectedArea(_t.At.X, _t.At.Y) : Protection.IsProtected(_t.At.X, _t.At.Y)))
            return Finish(ctx, GameTaskStatus.Failed, $"{_t.Name} at {_t.At} became protected; stopped");

        var s = _worker.Tick(ctx, gone);
        switch (s)
        {
            case GameTaskStatus.Running:
                Progress = _worker.MoveProgress is { } mp ? $"walking to {_t.Name} ({mp})" : $"breaking {_t.Name} at {_t.At}";
                return GameTaskStatus.Running;
            case GameTaskStatus.Failed:
                return Finish(ctx, GameTaskStatus.Failed, _worker.Reason);
        }
        _lease.Restore(ctx.Player);
        _collect = new PickUpTask(CollectRadius, CollectTicks, i => !_itemActiveAtStart[i], Name);
        Progress = $"{_t.Name} broken; collecting drops";
        return GameTaskStatus.Running;
    }

    public void OnCancel(GameCtx ctx)
    {
        _collect?.OnCancel(ctx);
        _collect = null;
        Cleanup(ctx);
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string? reason)
    {
        Reason = reason;
        Cleanup(ctx);
        return status;
    }

    private void Cleanup(GameCtx ctx)
    {
        _worker.Cancel(ctx);
        _lease.Restore(ctx.Player);
    }

    private static bool Present(CollectTarget t) =>
        WorldGen.InWorld(t.At.X, t.At.Y) && Main.tile[t.At.X, t.At.Y] is { HasTile: true } tile && tile.TileType == t.Type;

    /// <summary>The ore the smash added (what the game's chat line names): the world's ore of that tier
    /// (<c>WorldGen.SavedOreTiers</c>, chosen at the first smash), or null if the game hasn't picked it.</summary>
    private static string? AltarBlessing(int altarsBefore)
    {
        int type = AltarSmash.NextTier(altarsBefore) switch
        {
            1 => WorldGen.SavedOreTiers.Cobalt,
            2 => WorldGen.SavedOreTiers.Mythril,
            _ => WorldGen.SavedOreTiers.Adamantite,
        };
        return type > 0 ? TileClass.Name(type) : null;
    }

    /// <summary>Main inventory, coins and ammo (slots 0..57) as name/stack pairs.</summary>
    internal static List<SlotItem> InventorySnapshot(Player p)
    {
        var list = new List<SlotItem>();
        for (int i = 0; i < 58; i++)
            if (p.inventory[i] is { IsAir: false } it) list.Add(new SlotItem(i, it.Name, it.stack));
        return list;
    }

    /// <summary>
    /// The collectible at (x,y) (any of its tiles). Throws <see cref="CommandError"/>: bad_params (outside the world,
    /// nothing there, not loot: orbs/altars/chests/blocks get a hint), not_visible, protected_tile (NPC house or near
    /// spawn), missing_item (no pickaxe).
    /// </summary>
    /// <summary>Inventory slot of the item with the most hammer power, or -1.</summary>
    public static int BestHammer(Player p)
    {
        int best = -1, power = 0;
        for (int i = 0; i < 58; i++)
            if (!p.inventory[i].IsAir && p.inventory[i].hammer > power) { best = i; power = p.inventory[i].hammer; }
        return best;
    }

    /// <param name="allowOrb">Break a Shadow Orb / Crimson Heart (normal progression: the first drops a Musket; the
    /// third summons the Eater of Worlds / Brain of Cthulhu, refused unless <paramref name="allowBossSummon"/>).</param>
    /// <param name="allowAltar">Smash a Demon / Crimson Altar with the best hammer (Hardmode, hammer power 80+:
    /// <see cref="AltarSmash"/>): adds a tier of hardmode ore to the world and may spawn Wraiths.</param>
    public static CollectTarget Resolve(Player p, int x, int y, bool allowOrb = false, bool allowBossSummon = false,
        bool allowAltar = false)
    {
        if (!WorldGen.InWorld(x, y, 10)) throw new CommandError(ErrorCodes.BadParams, $"({x},{y}) is outside the world");
        if (!Visibility.IsTileVisible(x, y)) throw new CommandError(ErrorCodes.NotVisible, $"({x},{y}) is not visible (unexplored or dark)");
        var tile = Main.tile[x, y];
        if (!tile.HasTile) throw new CommandError(ErrorCodes.BadParams, $"nothing at ({x},{y}) (find category=valuable)");
        var kind = TileClass.Valuable(tile);
        string tileName = TileClass.Name(tile.TileType);
        bool orb = kind == ValuableKind.Orb && allowOrb;
        // The Bee Larva: one hit summons Queen Bee right there (vanilla: when a player is within 300 tiles). Never by
        // accident: only on purpose with allow_boss_summon. Like an orb it stays protected by type everywhere else.
        // Plantera's Bulb likewise: breaking it summons Plantera (Hardmode, after the three mechanical bosses).
        bool summon = kind is { } sk && Valuables.IsBossSummon(sk);
        if (kind == ValuableKind.Larva && !allowBossSummon)
            throw new CommandError(ErrorCodes.BadParams,
                $"({x},{y}) is a Bee Larva: breaking it summons Queen Bee at once, right here (pass allow_boss_summon to do it on purpose; fight her in a room >= 90 wide, see get_boss_info)");
        if (kind == ValuableKind.PlanteraBulb && !allowBossSummon)
            throw new CommandError(ErrorCodes.BadParams,
                $"({x},{y}) is Plantera's Bulb: breaking it summons Plantera at once, nearby (pass allow_boss_summon to do it on purpose, with the arena dug and the potions drunk; fight her in the Underground Jungle or she enrages, see get_boss_info plantera)");
        orb |= summon;
        bool altar = kind == ValuableKind.Altar && allowAltar && tile.TileType != Valuables.LihzahrdAltar;
        if (altar && AltarSmash.Refusal(Main.hardMode, BestHammer(p) is int hs and >= 0 ? p.inventory[hs].hammer : 0) is { } altarWhy)
            throw new CommandError(Main.hardMode ? ErrorCodes.MissingItem : ErrorCodes.BadParams, altarWhy);
        if (orb && WorldGen.shadowOrbCount >= 2 && !allowBossSummon)
            throw new CommandError(ErrorCodes.BadParams,
                $"{WorldGen.shadowOrbCount} orbs were already broken: the next one summons the Eater of Worlds / Brain of Cthulhu (pass allow_boss_summon to do it on purpose)");
        if (!orb && !altar && (kind is not { } k0 || !Valuables.IsCollectible(k0)))
        {
            string hint = kind switch
            {
                ValuableKind.Chest => ": it's a chest; use loot_chest",
                ValuableKind.Orb => ": breaking a Shadow Orb / Crimson Heart has world effects (the first drops a Musket, the third summons a boss); pass allow_orb to break it",
                ValuableKind.Altar when tile.TileType == Valuables.LihzahrdAltar => ": the Lihzahrd Altar never breaks (use a Lihzahrd Power Cell on it to summon Golem)",
                ValuableKind.Altar => Main.hardMode
                    ? ": smashing an altar adds hardmode ore to the world (and may spawn Wraiths); pass allow_altar to smash it with your best hammer (Pwnhammer, power 80)"
                    : ": altars can't be broken before Hardmode (they're a crafting station for boss summons)",
                _ => "; collect takes pots, life crystals, life fruit and the sword in stone (use mine for blocks)",
            };
            throw new CommandError(ErrorCodes.BadParams, $"({x},{y}) ({tileName}) isn't loot to collect{hint}");
        }
        var k = kind!.Value;
        var (ox, oy) = TileClass.ObjectOrigin(x, y, tile);
        var origin = Main.tile[ox, oy];
        if (!origin.HasTile || origin.TileType != tile.TileType) (ox, oy) = (x, y);
        string name = Valuables.Name(k, Main.tile[ox, oy].TileFrameX);
        bool prot = orb || altar ? Protection.IsProtectedArea(ox, oy) : Protection.IsProtected(ox, oy) || Protection.IsProtected(x, y);
        if (prot)
        {
            string why = (orb || altar ? null : Protection.Explain(ox, oy) ?? Protection.Explain(x, y))
                         ?? (Protection.RoomAt(ox, oy) is { } room ? $"is in {room.Describe()}" : "is in the spawn area");
            throw new CommandError(ErrorCodes.ProtectedTile, $"{name} at ({ox},{oy}) is protected: it {why}");
        }
        if (orb && !summon && BestHammer(p) < 0) throw new CommandError(ErrorCodes.MissingItem, "no hammer in inventory (orbs break only to hammers: craft a Wooden Hammer, 8 Wood at a Work Bench)");
        if ((!orb || summon) && !altar && HeldItemLease.BestPickaxe(p) < 0) throw new CommandError(ErrorCodes.MissingItem, "no pickaxe in inventory (collect breaks things with a pickaxe)");
        return new CollectTarget(new TilePoint(ox, oy), tile.TileType, k, name);
    }
}
