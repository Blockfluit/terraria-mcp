using LlmPlayer.Control;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>
/// Use an item once, like one click: hold it (<see cref="HeldItemLease"/>: hotbar select, or swap a main-inventory
/// item into the selected hotbar slot), aim at the target tile every tick, wait for any swing/use still running to
/// end, press "use" until the game starts the use, then release and wait for the animation to finish. The previously
/// held item comes back afterwards.
/// <list type="bullet">
/// <item>Verified (<see cref="UseOutcome"/>): a consumable must have lost one from its stack, a buff item must have
/// its buff; otherwise the use fails with a reason instead of reporting success.</item>
/// <item>Queue: use_item while another use_item runs is appended (<see cref="TryEnqueue"/>) instead of cancelling it.
/// Seen in game: three potions used in a row before a boss, the first call was replaced by the second before it
/// pressed and its buff never came. The report lists every use; the task fails if any of them failed.</item>
/// <item>Fails a use for potion sickness (a potion while <c>Player.potionDelay</c> &gt; 0).</item>
/// <item>The hand switched away while "use" is pressed (before the game started the use): held again, at most
/// <see cref="MaxReholds"/> times.</item>
/// <item>Fails a use if the game doesn't start it within <see cref="StartTimeoutTicks"/> of pressing (another
/// cooldown, an unmet condition, a target out of reach, …). Vanilla ItemCheck enforces reach, tool power and
/// cooldowns; nothing here bypasses it.</item>
/// <item>The aim (a tile) is applied every tick, during the press and the whole animation, so a swing never follows
/// the real mouse. Without an explicit target the aim is two tiles in front of the player.</item>
/// <item>Auto-defend may pause it only while it waits to switch items; from the first press on it is
/// <see cref="Uninterruptible"/> (pausing then could repeat the use, or move the aim mid-animation).</item>
/// </list>
/// </summary>
public sealed class UseItemTask : IGameTask<GameCtx>, IUninterruptibleTask
{
    public const int StartTimeoutTicks = 60, MaxAnimationTicks = 600, HoldTimeoutTicks = 300, MaxQueued = 10, MaxReholds = 5;

    private sealed class Use(int slot, Item item, TilePoint? aim)
    {
        public int Slot = slot;
        public readonly Item Item = item;
        public readonly int Type = item.type;
        public readonly string Name = item.Name;
        public readonly bool Consumable = item.consumable;
        public readonly bool Potion = item.potion;
        public readonly int BuffType = item.buffType;
        public readonly TilePoint? Aim = aim;
        public int PressTicks, AnimTicks, HoldTicks, GraceTicks, StackBefore, LifeBefore, Reholds;
        /// <summary>A pickaxe/axe aimed at a tile that is there: the tile and its recorded damage at the press.</summary>
        public bool ToolOnTile;
        public int TileTypeBefore, DamageBefore;
        public bool Started, Ended;
        /// <summary>A bucket (<see cref="BucketUse"/>): "use" stays held into the animation until it acted.</summary>
        public readonly BucketKind Bucket = Buckets.Kind(item.type);
        public bool SawItemTimeZero, BucketActed;
        public int LiquidBefore;
        public string? LiquidTypeBefore;
        public bool SolidBefore;
        /// <summary>A pour that acted: its result, held back <see cref="BucketUse.SettleTicks"/> to see whether the liquid stayed.</summary>
        public UseResult? Poured;
        public LiquidOutcome? PourOutcome;
        public int SettleTicks;
    }

    private readonly Queue<Use> _queue = new();
    private Use? _cur;
    private readonly List<UseResult> _results = new();
    private readonly HeldItemLease _lease = new();

    public string Name => "use_item";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result => _results.Count > 0 ? new { Used = _results } : null;

    /// <summary>"Use" was pressed: keep the controls until the use is over.</summary>
    public bool Uninterruptible => _cur is { } u && (u.PressTicks > 0 || u.Started);

    public UseItemTask(Player p, int slot, TilePoint? aim) => _cur = new Use(slot, p.inventory[slot], aim);

    /// <summary>Queue another use behind the current one(s); false when the queue is full.</summary>
    public bool TryEnqueue(Player p, int slot, TilePoint? aim)
    {
        if (_queue.Count >= MaxQueued) return false;
        _queue.Enqueue(new Use(slot, p.inventory[slot], aim));
        return true;
    }

    public int Queued => _queue.Count + (_cur != null ? 1 : 0);

    public GameTaskStatus Tick(GameCtx ctx)
    {
        if (_cur == null && !_queue.TryDequeue(out _cur)) return Done(ctx);
        var u = _cur!;
        var r = TickUse(ctx.Player, u);
        if (r == null) return GameTaskStatus.Running;
        _results.Add(r);
        _cur = null;
        ControlState.Pending = default;
        if (_queue.Count == 0) return Done(ctx);
        return GameTaskStatus.Running;
    }

    /// <summary>One tick of the current use; its result once it is over.</summary>
    private UseResult? TickUse(Player p, Use u)
    {
        var aim = u.Aim ?? InFront(p);
        string tag = _queue.Count > 0 || _results.Count > 0 ? $"{u.Name}: " : "";

        if (u.Ended)
        {
            // Consumption / buff land within the use; a few more ticks cover a late frame before calling it failed.
            ControlState.Pending = default(ControlIntent) with { CursorTile = aim };
            if (u.Bucket != BucketKind.None && u.Aim is { } ba)
            {
                var (after, typeAfter) = Buckets.Liquid(ba.X, ba.Y);
                if (u.Poured is { } poured)
                {
                    if (++u.SettleTicks < BucketUse.SettleTicks && after > 0) return null;
                    var t = Main.tile[ba.X, ba.Y];
                    string? occupant = t.HasTile && !Main.tileSolid[t.TileType] ? TileClass.Name(t.TileType) : null;
                    return BucketUse.Settled(poured, u.PourOutcome!, after, occupant);
                }
                var lo = new LiquidOutcome(ba.X, ba.Y, u.Bucket, u.LiquidBefore, u.LiquidTypeBefore, after, typeAfter);
                bool stackChanged = u.Item.IsAir || u.Item.type != u.Type || u.Item.stack != u.StackBefore;
                bool becameBlock = u.Bucket == BucketKind.Pour && !u.SolidBefore && Main.tile[ba.X, ba.Y].HasTile && Main.tileSolid[Main.tile[ba.X, ba.Y].TileType];
                if (BucketUse.Changed(lo, becameBlock) || stackChanged || ++u.GraceTicks > UseOutcome.GraceTicks)
                {
                    var r = BucketUse.Judge(u.Name, lo, stackChanged, becameBlock);
                    if (!r.Ok || u.Bucket != BucketKind.Pour || becameBlock) return r;
                    u.Poured = r; // watch the target a moment: does the liquid stay there?
                    u.PourOutcome = lo;
                    Progress = tag + "watching the poured liquid";
                    return null;
                }
                return null;
            }
            var o = Observe(p, u);
            if (UseOutcome.Happened(o) || ++u.GraceTicks > UseOutcome.GraceTicks)
            {
                var r = UseOutcome.Judge(o);
                // Bloody Spine / Gelatin Crystal / Deer Thing animate outside their biome but summon nothing.
                return !r.Ok && SummonWhy(p, u.Item) is { } why ? r with { Detail = $"{r.Detail}: {why}" } : r;
            }
            return null;
        }

        if (u.Started)
        {
            // Release "use" (one use only) but keep aiming until the animation ends. A bucket acts mid-animation and
            // only while "use" is held (BucketUse): hold it until it scooped/poured.
            if (u.Bucket != BucketKind.None)
            {
                if (p.itemTime == 0) u.SawItemTimeZero = true;
                else if (u.SawItemTimeZero) u.BucketActed = true;
                if (u.Item.IsAir || u.Item.type != u.Type || u.Item.stack != u.StackBefore) u.BucketActed = true;
            }
            ControlState.Pending = default(ControlIntent) with
            {
                CursorTile = aim, UseItem = BucketUse.KeepPressed(u.Bucket, p.itemAnimation, u.BucketActed),
            };
            if ((p.itemAnimation == 0 && p.itemTime == 0) || ++u.AnimTicks > MaxAnimationTicks) u.Ended = true;
            return null;
        }

        if (u.PressTicks > 0 && UseBegan(p, u))
        {
            u.Started = true;
            Progress = tag + "using";
            ControlState.Pending = default(ControlIntent) with { CursorTile = aim };
            return null;
        }

        if (u.PressTicks > 0 && !_lease.IsHeld(p, u.Slot))
        {
            // Something switched the hand while "use" was pressed and before the game started the use (another
            // reflex's or task's hand going back): pressing on would use the wrong item, or nothing, until the start
            // timeout ("the game didn't use Recall Potion" at 21 life in instance 0). Hold it again.
            if (++u.Reholds > MaxReholds)
                return new UseResult(u.Name, false, $"the hand was switched away from {u.Name} {u.Reholds - 1} times before the use started");
            u.PressTicks = 0;
        }

        if (u.PressTicks == 0)
        {
            if (!TaskItems.StillHas(p, u.Item))
            {
                // Merged into another stack or replaced: follow the same item type.
                int slot = TaskItems.Track(p, u.Slot, u.Item, u.Type);
                if (slot < 0) return new UseResult(u.Name, false, $"{u.Name} is no longer in the inventory");
                _cur = new Use(slot, p.inventory[slot], u.Aim) { HoldTicks = u.HoldTicks, Reholds = u.Reholds };
                return null;
            }
            if (u.Potion && p.potionDelay > 0)
                return new UseResult(u.Name, false, $"potion sickness: can't drink {u.Name} for another {(p.potionDelay + 59) / 60}s");

            // Follow the item if something moved it since the command picked its slot (see SlotTracking).
            if (!_lease.IsHeld(p, u.Slot) && !ReferenceEquals(p.inventory[u.Slot], u.Item))
                u.Slot = TaskItems.Track(p, u.Slot, u.Item, u.Type);
            if (u.Slot < 0) return new UseResult(u.Name, false, $"{u.Name} is no longer in the inventory");
            // Hold it, and let any swing or use still under way finish first: pressing during it would be ignored (or
            // count the old animation as this use).
            if (!_lease.Hold(p, u.Slot) || p.itemAnimation > 0 || p.itemTime > 0 || p.channel)
            {
                ControlState.Pending = default(ControlIntent) with { CursorTile = aim };
                Progress = tag + "waiting to switch items";
                if (++u.HoldTicks > HoldTimeoutTicks)
                    return new UseResult(u.Name, false, $"couldn't switch to {u.Name} (busy using another item)");
                return null;
            }
            u.StackBefore = u.Item.stack;
            u.LifeBefore = p.statLife;
            if (u.Aim is { } a && (u.Item.pick > 0 || u.Item.axe > 0) && WorldGen.InWorld(a.X, a.Y) && Main.tile[a.X, a.Y].HasTile)
            {
                u.ToolOnTile = true;
                u.TileTypeBefore = Main.tile[a.X, a.Y].TileType;
                u.DamageBefore = ToolReach.TileDamage(p, a.X, a.Y);
            }
            if (u.Bucket != BucketKind.None && u.Aim is { } la && WorldGen.InWorld(la.X, la.Y))
            {
                (u.LiquidBefore, u.LiquidTypeBefore) = Buckets.Liquid(la.X, la.Y);
                u.SolidBefore = Main.tile[la.X, la.Y].HasTile && Main.tileSolid[Main.tile[la.X, la.Y].TileType];
            }
        }

        if (++u.PressTicks > StartTimeoutTicks)
            return new UseResult(u.Name, false, SummonWhy(p, u.Item) is { } why
                ? $"the game didn't use {u.Name}: {why}"
                : $"the game didn't use {u.Name} (on cooldown, conditions not met, or target out of reach/invalid)");
        Progress = tag + "pressing use";
        ControlState.Pending = default(ControlIntent) with { UseItem = true, CursorTile = aim };
        return null;
    }

    public void OnCancel(GameCtx ctx) => Cleanup(ctx);

    /// <summary>The vanilla condition blocking a boss/event summon item now (<see cref="SummonConditions"/>), else null.</summary>
    private static string? SummonWhy(Player p, Item item)
    {
        string? danger = null;
        foreach (var n in Main.npc)
            if (n.active && (n.boss || NPCID.Sets.DangerThatPreventsOtherDangers[n.type])) { danger = n.FullName; break; }
        var f = new SummonFacts(Main.IsItDay(), Main.hardMode, NPC.downedGolemBoss, p.ZoneCorrupt, p.ZoneCrimson, p.ZoneJungle,
            p.ZoneSnow, p.ZoneHallow, Main.eclipse, Main.bloodMoon, Main.pumpkinMoon, Main.snowMoon, DD2Event.Ongoing,
            Main.invasionType > 0, NPC.MoonLordCountdown > 0, NPC.AnyoneNearCultists(), danger, !p.SummonItemCheck(item));
        return SummonConditions.WhyRefused(item.type, f);
    }

    private static bool UseBegan(Player p, Use u) =>
        p.itemAnimation > 0 || p.itemTime > 0 || u.Item.stack < u.StackBefore || u.Item.IsAir;

    private static UseObservation Observe(Player p, Use u)
    {
        int idx = u.BuffType > 0 ? p.FindBuffIndex(u.BuffType) : -1;
        int stackAfter = u.Item.IsAir ? 0 : u.Item.stack; // the same Item object: vanilla decrements it (air at 0)
        ToolTileOutcome? tile = null;
        if (u.ToolOnTile && u.Aim is { } a)
        {
            var t = Main.tile[a.X, a.Y];
            tile = new ToolTileOutcome(a.X, a.Y, !t.HasTile || t.TileType != u.TileTypeBefore, u.DamageBefore,
                ToolReach.TileDamage(p, a.X, a.Y));
        }
        return new UseObservation(u.Name, u.Consumable, u.StackBefore, stackAfter, u.BuffType, idx >= 0,
            idx >= 0 ? p.buffTime[idx] / 60 : 0, u.BuffType > 0 ? Lang.GetBuffName(u.BuffType) : null,
            u.LifeBefore, p.statLife, u.Started, tile);
    }

    private static TilePoint InFront(Player p) =>
        new((int)(p.Center.X / 16f) + 2 * p.direction, (int)(p.Center.Y / 16f));

    private GameTaskStatus Done(GameCtx ctx)
    {
        Reason = _results.Count == 1 ? _results[0].Detail : UseOutcome.Summary(_results);
        Cleanup(ctx);
        return _results.All(r => r.Ok) ? GameTaskStatus.Succeeded : GameTaskStatus.Failed;
    }

    private void Cleanup(GameCtx ctx)
    {
        ControlState.Pending = default;
        _lease.Restore(ctx.Player);
    }
}

/// <summary>Small inventory helpers shared by item-using tasks.</summary>
public static class TaskItems
{
    /// <summary>The slot holding <paramref name="item"/> now (<see cref="Core.Inventory.SlotTracking"/>): the
    /// remembered slot, else wherever that Item object moved, else the first stack of the same type; -1 if gone.</summary>
    public static int Track(Player p, int slot, Item item, int type) =>
        Core.Inventory.SlotTracking.Resolve<Item>(p.inventory.Take(58).ToArray(), slot, item, it => it.IsAir, (a, _) => a.type == type);

    /// <summary>Is this exact Item object still a non-empty stack somewhere in inventory slots 0-57?</summary>
    public static bool StillHas(Player p, Item item)
    {
        if (item.IsAir) return false;
        for (int i = 0; i < 58; i++)
            if (ReferenceEquals(p.inventory[i], item)) return true;
        return false;
    }
}

/// <summary>Vanilla liquid items (<see cref="BucketKind"/>) and the liquid on a tile, for <see cref="BucketUse"/>.</summary>
public static class Buckets
{
    public static BucketKind Kind(int type) => type switch
    {
        Terraria.ID.ItemID.EmptyBucket or Terraria.ID.ItemID.SuperAbsorbantSponge or Terraria.ID.ItemID.LavaAbsorbantSponge
            or Terraria.ID.ItemID.HoneyAbsorbantSponge or Terraria.ID.ItemID.UltraAbsorbantSponge => BucketKind.Scoop,
        Terraria.ID.ItemID.WaterBucket or Terraria.ID.ItemID.LavaBucket or Terraria.ID.ItemID.HoneyBucket
            or Terraria.ID.ItemID.BottomlessBucket or Terraria.ID.ItemID.BottomlessLavaBucket
            or Terraria.ID.ItemID.BottomlessHoneyBucket or Terraria.ID.ItemID.BottomlessShimmerBucket => BucketKind.Pour,
        _ => BucketKind.None,
    };

    /// <summary>Liquid amount (0..255) and its name ("water", "lava", "honey", "shimmer"; null when none).</summary>
    public static (int Amount, string? Type) Liquid(int x, int y)
    {
        var t = Main.tile[x, y];
        if (t.LiquidAmount == 0) return (0, null);
        return (t.LiquidAmount, LiquidName(t.LiquidType));
    }

    public static string LiquidName(int liquidType) => liquidType switch
    {
        Terraria.ID.LiquidID.Lava => "lava",
        Terraria.ID.LiquidID.Honey => "honey",
        Terraria.ID.LiquidID.Shimmer => "shimmer",
        _ => "water",
    };
}
