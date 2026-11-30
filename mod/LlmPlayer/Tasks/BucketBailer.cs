using LlmPlayer.Control;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Tasks;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

public enum BailStatus { Running, Dry, Stuck }

/// <summary>
/// Removes water/honey with two Empty Buckets and no place to pour it out ("the evaporator"), one bucket use at a time.
/// Vanilla behaviour it relies on (measured in the engine, instance 2):
/// <list type="bullet">
/// <item>A block placed into a liquid cell keeps the liquid inside it; an Empty Bucket scoops it out through the block
/// (the block is dry afterwards and mining it releases nothing).</item>
/// <item>A filled bucket pours only into a non-solid cell holding less than 200/255, and the pour SETS the cell to a
/// full tile: what was in it is lost. Three Water Buckets poured into a closed 2-cell basin leave under 2 tiles.</item>
/// <item>A scoop takes a full tile from the cell and its 8 neighbours when they hold more than 100/255 together.</item>
/// </list>
/// So: the <c>basin</c> (the column's cells at the feet row: a closed 2-3 cell trough on the floor the player stands
/// on) is poured into while a cell of it holds under 200 (losing what it held), and scooped back down with the second
/// bucket when it is full; about four bucket uses delete one tile, and at most a puddle under one row deep stays at
/// the feet. With an open side (a cave) the poured water just runs off.
/// </summary>
internal sealed class BucketBailer
{
    public const int PourBelow = 200, ScoopSum = 100, SettleTicks = 45;

    private readonly int _liquid, _filledItem;
    private UseItemTask? _use;
    private int _kind, _countBefore, _fails, _dryTicks, _uses, _unpours;

    /// <summary>The task is over: what is left at the feet goes into the empty buckets (carried; the next round pours
    /// it out again), so the finished column's floor is dry. True while it is still at it.</summary>
    public bool Mop(GameCtx ctx, IReadOnlyList<TilePoint> basin)
    {
        var p = ctx.Player;
        if (_use != null)
        {
            if (_use.Tick(ctx) == GameTaskStatus.Running) return true;
            _use = null;
            ControlState.Pending = default;
            if (Count(p, ItemID.EmptyBucket) >= _countBefore && ++_fails >= 2) return false;
        }
        if (Count(p, ItemID.EmptyBucket) == 0) return false;
        var puddle = basin.Where(c => !SolidAt(c) && Amount(c) >= 64 && Scoopable(c) && InReach(p, c)).OrderByDescending(Amount).FirstOrDefault(new TilePoint(-1, -1));
        if (puddle.X < 0) return false;
        Use(p, Slot(p, ItemID.EmptyBucket), puddle, 2, $"scooping up the puddle at the feet {puddle}");
        return true;
    }

    /// <summary>Tiles scooped out of the targets (not counting the basin's own back-and-forth).</summary>
    public int Scooped { get; private set; }
    public int Uses => _uses;
    public string? Stuck { get; private set; }
    public string? Doing { get; private set; }

    public BucketBailer(int liquidId)
    {
        _liquid = liquidId;
        _filledItem = liquidId == LiquidID.Honey ? ItemID.HoneyBucket : ItemID.WaterBucket;
    }

    public static int Count(Player p, int type)
    {
        int n = 0;
        for (int i = 0; i < 58; i++) if (!p.inventory[i].IsAir && p.inventory[i].type == type) n += p.inventory[i].stack;
        return n;
    }

    private static int Slot(Player p, int type)
    {
        for (int i = 0; i < 58; i++) if (!p.inventory[i].IsAir && p.inventory[i].type == type) return i;
        return -1;
    }

    private int Amount(TilePoint c)
    {
        if (!WorldGen.InWorld(c.X, c.Y, 2)) return 0;
        var t = Main.tile[c.X, c.Y];
        return t.LiquidAmount > 0 && t.LiquidType == _liquid ? t.LiquidAmount : 0;
    }

    private static bool SolidAt(TilePoint c)
    {
        var t = Main.tile[c.X, c.Y];
        return t.HasTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
    }

    /// <summary>A scoop here takes a whole tile: the cell holds the liquid and its 3x3 a full bucket of it. (Vanilla
    /// fills the bucket from as little as 100/255 around the cell: scooping thin water MAKES water, and a
    /// scoop-and-pour round on a shallow puddle then grows it instead of drying it. Seen in the engine.)</summary>
    private bool Scoopable(TilePoint c)
    {
        if (Amount(c) == 0) return false;
        int sum = 0;
        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++) sum += Amount(new TilePoint(c.X + i, c.Y + j));
        return sum >= 255;
    }

    private static bool InReach(Player p, TilePoint t) =>
        ReachMath.InItemRange(p.position.X, p.position.Y, p.width, p.height, Player.tileRangeX, Player.tileRangeY, 0, t.X, t.Y);

    /// <param name="targets">Cells to get dry (liquid inside blocks, or open cells).</param>
    /// <param name="basin">The trough to evaporate in: the column's cells at the feet row.</param>
    /// <param name="refill">The targets are open to a body that flows back in (a drain): dry only after
    /// <see cref="SettleTicks"/> without liquid in them.</param>
    public BailStatus Tick(GameCtx ctx, IReadOnlyList<TilePoint> targets, IReadOnlyList<TilePoint> basin, bool refill)
    {
        var p = ctx.Player;
        if (Stuck != null) return BailStatus.Stuck;
        if (_use != null)
        {
            var st = _use.Tick(ctx);
            if (st == GameTaskStatus.Running) return BailStatus.Running;
            _use = null;
            ControlState.Pending = default;
            int now = Count(p, _kind == 1 ? _filledItem : ItemID.EmptyBucket);
            bool ok = now < _countBefore;
            _uses++;
            if (ok) { _fails = 0; if (_kind == 0) Scooped++; }
            else if (++_fails >= 4)
            {
                Stuck = _kind == 1 ? "the bucket wouldn't pour at the feet" : "the bucket scooped nothing (the liquid is out of bucket reach, or too thin)";
                return BailStatus.Stuck;
            }
            return BailStatus.Running;
        }
        int empty = Count(p, ItemID.EmptyBucket), filled = Count(p, _filledItem);
        // The puddle on the basin's floor is never a target by itself (scooping and pouring it back loses nothing):
        // basin cells count only while water stands above the floor row.
        bool deep = basin.Any(c => c.Y != basin[0].Y && Amount(c) >= 128);
        bool Target(TilePoint t) => deep || !basin.Contains(t);
        var wet = targets.Where(t => Target(t) && Scoopable(t) && InReach(p, t)).OrderByDescending(Amount).ThenBy(t => t.Y).ToList();
        // 1. Pour into the basin cell holding the most under 200 (what it held is lost).
        if (filled > 0)
        {
            TilePoint? into = null;
            int best = -1;
            foreach (var c in basin)
            {
                if (SolidAt(c) || !InReach(p, c)) continue;
                var t = Main.tile[c.X, c.Y];
                if (t.LiquidAmount > 0 && t.LiquidType != _liquid) continue;
                if (t.LiquidAmount >= PourBelow) continue;
                // An empty cell only on the floor (the first, lowest basin row): poured into the air above a full
                // puddle the water would just fall onto it and nothing is lost.
                if (t.LiquidAmount == 0 && c.Y != basin[0].Y) continue;
                // The fullest cell under 200 loses the most; among empty ones the lowest (the feet row comes first).
                if (t.LiquidAmount > best) { best = t.LiquidAmount; into = c; }
            }
            if (into is { } cell) return Use(p, Slot(p, _filledItem), cell, 1, $"pouring at the feet {cell} (it evaporates what was there)");
            // 2. The basin is full: a second bucket takes it down again (or takes open water standing in the column).
            if (empty > 0)
            {
                var open = wet.FirstOrDefault(t => !SolidAt(t) && basin.Contains(t), new TilePoint(-1, -1));
                if (open.X >= 0) return Use(p, Slot(p, ItemID.EmptyBucket), open, 0, $"scooping {open}");
                var from = basin.Where(c => Scoopable(c) && InReach(p, c)).OrderByDescending(Amount).FirstOrDefault(new TilePoint(-1, -1));
                if (from.X >= 0) return Use(p, Slot(p, ItemID.EmptyBucket), from, 2, $"scooping the puddle at the feet {from}");
            }
            if (wet.Count == 0) return Done(refill); // carrying the last bucket: fine
            // Every bucket full and the puddle full: one bucket is poured into the air over the puddle (nothing is
            // lost, but the new top row is only part full, so the next pour into it loses that part).
            if (empty == 0)
            {
                var over = basin.Where(c => !SolidAt(c) && InReach(p, c) && Main.tile[c.X, c.Y].LiquidAmount == 0).OrderByDescending(c => c.Y).FirstOrDefault(new TilePoint(-1, -1));
                if (over.X >= 0 && ++_unpours <= 20) return Use(p, Slot(p, _filledItem), over, 1, $"pouring over the puddle {over}");
            }
            Stuck = empty == 0
                ? $"the puddle at the feet is full and every bucket holds liquid ({filled}): a second Empty Bucket is needed to go on (3 Iron/Lead Bars at an Anvil)"
                : "nowhere to pour at the feet";
            return BailStatus.Stuck;
        }
        // 3. Scoop the next wet target.
        if (wet.Count > 0)
        {
            if (empty == 0) { Stuck = "no Empty Bucket (3 Iron/Lead Bars at an Anvil)"; return BailStatus.Stuck; }
            _dryTicks = 0;
            return Use(p, Slot(p, ItemID.EmptyBucket), wet[0], 0, $"scooping {wet[0]}");
        }
        if (targets.Any(t => Target(t) && Scoopable(t) && !InReach(p, t)))
        {
            Stuck = "the liquid is out of bucket reach from here";
            return BailStatus.Stuck;
        }
        return Done(refill);
    }

    private BailStatus Done(bool refill)
    {
        ControlState.Pending = default;
        if (refill && ++_dryTicks < SettleTicks) { Doing = "waiting for the liquid to settle"; return BailStatus.Running; }
        return BailStatus.Dry;
    }

    private BailStatus Use(Player p, int slot, TilePoint at, int kind, string doing)
    {
        if (slot < 0) { Stuck = "no bucket"; return BailStatus.Stuck; }
        _kind = kind;
        _countBefore = Count(p, kind == 1 ? _filledItem : ItemID.EmptyBucket);
        _use = new UseItemTask(p, slot, at);
        Doing = doing;
        return BailStatus.Running;
    }

    public void Cancel(GameCtx ctx)
    {
        _use?.OnCancel(ctx);
        _use = null;
        ControlState.Pending = default;
    }
}
