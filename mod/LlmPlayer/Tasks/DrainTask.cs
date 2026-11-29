using LlmPlayer.Control;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

public enum DrainMethod { Auto, Channel, Bucket }

public sealed record DrainChannelReport(int FromX, int FromY, int IntoX, int IntoY, int Length, int Dug, int Capacity, bool CapacityOpen);

public sealed record DrainResult(string Method, string Liquid, int TilesBefore, int Drained, int Remaining, bool OpenEdge,
    DrainChannelReport? Channel, string? NoChannel, int BucketsFilled, int Poured, int ObsidianPours, float Seconds, string Note);

/// <summary>
/// drain: move a liquid body (the one holding tile x,y, as the player sees it: <see cref="LiquidBody"/>) out of the way.
/// <list type="bullet">
/// <item><b>channel</b> (gravity, the fast way for big water/honey bodies): <see cref="DrainPlanner.Channel"/> plans a
/// 1-wide channel from the body's low end down/sideways into a seen open space below it that holds the volume, never
/// into or beside the cells kept dry (the main column given by column_x/width, else the player's columns); it is mined
/// far end first (<see cref="MineTask"/>, walking within reach), the cell touching the liquid last, from the stand the
/// drain started at when that is in reach (above the water); then it waits until the body stops shrinking and walks
/// back to that stand.</item>
/// <item><b>bucket</b> (small remainders, and lava, which is never channelled): Empty Buckets scoop the body's cells in
/// reach of the stand (vanilla scoops a full tile from the cell and its neighbours, through rock: the cells need no
/// opening); filled buckets stack and are carried, or poured out at dump_at afterwards. Never next to lava without
/// lava immunity.</item>
/// <item><b>auto</b>: lava → bucket; water/honey under 10 tiles with enough buckets → bucket; else channel when one
/// exists, else bucket (partial), else fails with both reasons.</item>
/// </list>
/// </summary>
public sealed class DrainTask : IGameTask<GameCtx>
{
    public const int SmallBody = 10, SettleTicks = 240, MaxWaitTicks = 60 * 40;

    private readonly TilePoint _target;
    private readonly DrainMethod _method;
    private readonly int _maxTiles;
    private readonly int? _colX, _colW;
    private readonly TilePoint? _dumpAt;

    private LiquidBody? _body;
    private string? _noChannel;
    private string _used = "";
    private TilePoint _startStand;
    private long _startTick;
    private ChannelPlan? _plan;
    private int _phase; // channel: 0 dig, 1 back to the start stand, 2 last cell, 3 wait; bucket: 10 scoop, 11 pour
    private IGameTask<GameCtx>? _sub;
    private int _waitTicks, _lastCount, _stableTicks, _filled, _poured, _scoopFails, _remaining = -1;

    public string Name => "drain";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }

    public DrainTask(TilePoint target, DrainMethod method, int maxTiles, int? columnX, int? columnWidth, TilePoint? dumpAt)
    {
        _target = target; _method = method; _maxTiles = maxTiles; _colX = columnX; _colW = columnWidth; _dumpAt = dumpAt;
    }

    public object? Result => _body is not { } b ? null : new DrainResult(_used, b.KindName, b.Tiles, Math.Max(0, b.Tiles - Remaining()), Remaining(),
        b.OpenEdge, _plan is { } c ? new DrainChannelReport(c.Path[0].X, c.Path[0].Y, c.Into.X, c.Into.Y, c.Path.Count, c.Dig.Count, c.Capacity, c.CapacityOpen) : null,
        _noChannel, _filled, _poured, _obsidian, (Main.GameUpdateCount - _startTick) / 60f,
        _used == "channel" ? $"drained into the open space at {_plan!.Into}; the channel stays open" : _filled > _poured ? $"carrying {_filled - _poured} filled buckets" : "");

    private int Remaining()
    {
        if (_remaining >= 0) return _remaining;
        return _body == null ? 0 : Count(new GameTileGrid(Main.LocalPlayer));
    }

    /// <summary>Body cells still holding the liquid (seen as it, at least half a tile; unseen cells count as still wet).</summary>
    private int Count(ITileGrid g)
    {
        int n = 0;
        foreach (var c in _body!.Cells)
        {
            var k = g.Get(c).Kind;
            if (k == _body.Kind || k == TileKind.Unknown) n++;
        }
        return n;
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (_body == null)
        {
            _startTick = Main.GameUpdateCount;
            _startStand = Here(p, ctx.Grid);
            _body = LiquidBody.Measure(ctx.Grid, _target, 2000);
            if (_body == null) return Fail($"no liquid seen at {_target} (inspect it; a cell under half full reads as air)");
            var dry = KeepDry(p);
            int buckets = BucketCount(p, ItemID.EmptyBucket);
            ChannelPlan? plan = null;
            string channelWhy = "";
            bool small = _body.Tiles < SmallBody && !_body.OpenEdge;
            if (_method != DrainMethod.Bucket && _body.Kind != TileKind.Lava && !(_method == DrainMethod.Auto && small && buckets >= _body.Tiles))
                plan = DrainPlanner.Channel(ctx.Grid, _body, dry, HeldItemLease.PickPower(p), out channelWhy);
            else if (_body.Kind == TileKind.Lava && _method == DrainMethod.Channel)
                return Fail("lava is never channelled (a lava channel can open beside the player): method bucket, or a Water Bucket on it");
            if (plan == null && channelWhy != "") _noChannel = channelWhy;
            if (plan != null)
            {
                _plan = plan;
                _used = "channel";
                _phase = 0;
                _sub = plan.Dig.Count > 1 ? new MineTask(plan.Dig.Take(plan.Dig.Count - 1).ToList(), name: "drain") : null;
                if (_sub == null) _phase = 1;
            }
            else if (_method == DrainMethod.Channel) return Fail($"no drain channel: {channelWhy}");
            else
            {
                if (buckets <= 0)
                    return Fail($"{_body.Describe()}: no Empty Bucket to scoop it" + (channelWhy != "" ? $", and no drain channel: {channelWhy}" : "")
                                + " (wall it off with blocks, or craft Empty Buckets: 2 Iron/Lead Bars each)");
                if (_method == DrainMethod.Auto && _body.Kind != TileKind.Lava && (buckets < _body.Tiles || _body.OpenEdge))
                    return Fail($"{_body.Describe()}: no drain channel ({channelWhy}) and {buckets} Empty Buckets for {_body.Tiles}{(_body.OpenEdge ? "+" : "")} tiles"
                                + " (wall it off with blocks, light/explore the space below for a channel, method bucket for part of it, or another column)");
                if (_body.Kind == TileKind.Lava && !p.lavaImmune && TouchesLava(ctx.Grid, _startStand))
                    return Fail("standing next to the lava: step back (a stand with rock between you and it) before scooping");
                _used = "bucket";
                _phase = 10;
            }
        }
        Progress = $"draining {_body.Describe()} by {_used}";
        return _used == "channel" ? TickChannel(ctx) : TickBucket(ctx);
    }

    private Func<TilePoint, bool> KeepDry(Player p)
    {
        var here = _startStand;
        Func<TilePoint, bool> col = _colX is int cx ? DrainPlanner.KeepColumnDry(cx, _colW ?? 2) : DrainPlanner.KeepColumnDry(here.X, 2);
        return t => col(t) || (t.X >= here.X - 1 && t.X <= here.X + 2 && t.Y >= here.Y - 3 && t.Y <= here.Y + 1);
    }

    private GameTaskStatus TickChannel(GameCtx ctx)
    {
        var p = ctx.Player;
        if (_sub != null)
        {
            var st = _sub.Tick(ctx);
            if (st == GameTaskStatus.Running) return st;
            string? why = _sub.Reason;
            _sub = null;
            ControlState.Pending = default;
            if (_phase == 4) { Reason = null; return GameTaskStatus.Succeeded; } // back at the start (or as close as it got)
            if (st != GameTaskStatus.Succeeded && _phase != 1) return Fail($"digging the drain channel failed: {why}");
            _phase++;
        }
        var last = _plan!.Dig.Count > 0 ? _plan.Dig[^1] : (TilePoint?)null;
        if (_phase == 1)
        {
            // The cell touching the liquid is opened from the stand the drain started at (above the water) when that
            // reaches it; else from wherever the mine walks.
            var here = Here(p, ctx.Grid);
            _phase = 2;
            if (last is { } l && here != _startStand && InPickReach(p, _startStand, l))
            {
                _sub = new MoveToTask(_startStand, allowDig: false, tolerance: 0, name: "drain");
                _phase = 1; // ends as 2 (a failed walk is fine: the mine walks itself)
                return GameTaskStatus.Running;
            }
        }
        if (_phase == 2)
        {
            if (last is { } lc && MineTask.HasMinableTile(lc.X, lc.Y))
            {
                _sub = new MineTask(new List<TilePoint> { lc }, name: "drain");
                return GameTaskStatus.Running;
            }
            _phase = 3;
        }
        ControlState.Pending = default;
        int n = Count(ctx.Grid);
        if (n != _lastCount) { _lastCount = n; _stableTicks = 0; } else _stableTicks++;
        if (n == 0 || _stableTicks >= SettleTicks || ++_waitTicks >= MaxWaitTicks)
        {
            _remaining = n;
            Reason = null;
            // Back to the stand the drain started from (the shaft): the channel walk may have left it.
            if (Here(p, ctx.Grid) != _startStand)
            {
                _phase = 4;
                _sub = new MoveToTask(_startStand, allowDig: false, tolerance: 0, name: "drain");
                return GameTaskStatus.Running;
            }
            return GameTaskStatus.Succeeded;
        }
        Progress = $"waiting for the {_body!.KindName} to drain through the channel into {_plan.Into}: {n}/{_body.Tiles} tiles left";
        return GameTaskStatus.Running;
    }

    private int _bucketSlotType, _countBefore, _obsidian, _obsidianFails, _settle;

    /// <summary>An empty, non-solid cell right above a seen lava cell of the body, in Water Bucket reach and not touching
    /// the player's body.</summary>
    private TilePoint? ObsidianTarget(GameCtx ctx, int slot)
    {
        var p = ctx.Player;
        var here = Here(p, ctx.Grid);
        foreach (var c in _body!.Cells.OrderBy(c => c.Y))
        {
            var t = Main.tile[c.X, c.Y];
            if (t.LiquidAmount == 0 || t.LiquidType != LiquidID.Lava) continue;
            var above = new TilePoint(c.X, c.Y - 1);
            var a = Main.tile[above.X, above.Y];
            if (a.HasTile && Main.tileSolid[a.TileType]) continue;
            if (a.LiquidAmount > 0 && a.LiquidType != LiquidID.Water) continue;
            if (above.X >= here.X - 1 && above.X <= here.X + 2 && above.Y >= here.Y - 3 && above.Y <= here.Y + 1) continue;
            if (!InItemReach(p, slot, above)) continue;
            return above;
        }
        return null;
    }

    private GameTaskStatus TickBucket(GameCtx ctx)
    {
        var p = ctx.Player;
        if (_sub != null)
        {
            var st = _sub.Tick(ctx);
            if (st == GameTaskStatus.Running) return st;
            ControlState.Pending = default;
            // It worked when the bucket used up one of its kind (an empty one filled, a filled one emptied).
            bool ok = BucketCount(p, _phase == 10 ? ItemID.EmptyBucket : _phase == 12 ? ItemID.WaterBucket : _bucketSlotType) < _countBefore;
            _sub = null;
            if (_phase == 10) { if (ok) _filled++; else _scoopFails++; }
            else if (_phase == 12) { if (ok) _obsidian++; else _obsidianFails++; _settle = 30; }
            else if (ok) _poured++; else _scoopFails++;
        }
        if (_phase == 10)
        {
            int slot = Slot(p, ItemID.EmptyBucket);
            if (slot >= 0 && _filled < _maxTiles && _scoopFails < 4 && ScoopTarget(ctx) is { } aim)
            {
                _countBefore = BucketCount(p, ItemID.EmptyBucket);
                _sub = new UseItemTask(p, slot, aim);
                Progress = $"scooping {_body!.KindName} at {aim} ({_filled} buckets)";
                return GameTaskStatus.Running;
            }
            _phase = 11;
            _scoopFails = 0;
            _bucketSlotType = _body!.Kind switch { TileKind.Lava => ItemID.LavaBucket, TileKind.Honey => ItemID.HoneyBucket, _ => ItemID.WaterBucket };
        }
        if (_dumpAt is { } d && _scoopFails < 3 && _poured < _filled)
        {
            int slot = Slot(p, _bucketSlotType);
            if (slot >= 0 && InItemReach(p, slot, d))
            {
                _countBefore = BucketCount(p, _bucketSlotType);
                _sub = new UseItemTask(p, slot, d);
                Progress = $"pouring the {_body!.KindName} out at {d}";
                return GameTaskStatus.Running;
            }
        }
        // Lava left that no bucket can scoop (a thin film: vanilla wants > 100 of 255 in the 3x3): a Water Bucket poured
        // into the open cell above it turns it into Obsidian (the leftover water is a normal pocket: scoop it after).
        if (_body!.Kind == TileKind.Lava)
        {
            _phase = 12;
            if (_settle > 0) { _settle--; ControlState.Pending = default; return GameTaskStatus.Running; }
            int ws = Slot(p, ItemID.WaterBucket);
            if (ws >= 0 && _obsidianFails < 3 && _obsidian < 8 && ObsidianTarget(ctx, ws) is { } over)
            {
                _countBefore = BucketCount(p, ItemID.WaterBucket);
                _sub = new UseItemTask(p, ws, over);
                Progress = $"pouring water onto the lava at {over} (obsidian)";
                return GameTaskStatus.Running;
            }
        }
        _remaining = Count(ctx.Grid);
        ControlState.Pending = default;
        if (_filled == 0 && _obsidian == 0 && _remaining > 0)
            return Fail(Slot(p, ItemID.EmptyBucket) < 0 ? "no Empty Bucket left"
                : $"no cell of the {_body!.KindName} is in bucket reach from {Here(p, ctx.Grid)} (vanilla item reach: ~4 rows above/below, ~5 columns beside the body): stand closer (never next to lava)");
        Reason = null;
        return GameTaskStatus.Succeeded;
    }

    /// <summary>The body cell in reach with the most liquid whose 3x3 holds enough of it for vanilla's scoop (&gt; 100).</summary>
    private TilePoint? ScoopTarget(GameCtx ctx)
    {
        var p = ctx.Player;
        int slot = Slot(p, ItemID.EmptyBucket);
        int liquidId = _body!.Kind switch { TileKind.Lava => LiquidID.Lava, TileKind.Honey => LiquidID.Honey, _ => LiquidID.Water };
        TilePoint? best = null;
        int bestAmt = 0;
        var cells = new HashSet<TilePoint>(_body.Cells);
        foreach (var c in _body.Cells) { cells.Add(new TilePoint(c.X, c.Y + 1)); cells.Add(new TilePoint(c.X - 1, c.Y)); cells.Add(new TilePoint(c.X + 1, c.Y)); }
        foreach (var c in cells)
        {
            if (!WorldGen.InWorld(c.X, c.Y, 2) || !InItemReach(p, slot, c)) continue;
            var t = Main.tile[c.X, c.Y];
            if (t.LiquidAmount == 0 || t.LiquidType != liquidId) continue;
            int sum = 0;
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    var n = Main.tile[c.X + i, c.Y + j];
                    if (n.LiquidType == liquidId) sum += n.LiquidAmount;
                }
            if (sum <= 100) continue;
            if (t.LiquidAmount > bestAmt) { bestAmt = t.LiquidAmount; best = c; }
        }
        return best;
    }

    private static bool InItemReach(Player p, int slot, TilePoint t) =>
        ReachMath.InItemRange(p.position.X, p.position.Y, p.width, p.height, Player.tileRangeX, Player.tileRangeY,
            slot >= 0 ? p.inventory[slot].tileBoost : 0, t.X, t.Y);

    private static bool InPickReach(Player p, TilePoint stand, TilePoint t)
    {
        int slot = HeldItemLease.BestPickaxe(p);
        float px = stand.X * 16f, py = (stand.Y + 1) * 16f - p.height;
        return ReachMath.InItemRange(px, py, p.width, p.height, Player.tileRangeX, Player.tileRangeY, slot >= 0 ? p.inventory[slot].tileBoost : 0, t.X, t.Y);
    }

    private static bool TouchesLava(ITileGrid g, TilePoint stand)
    {
        for (int x = stand.X - 1; x <= stand.X + 2; x++)
            for (int y = stand.Y - 3; y <= stand.Y + 1; y++)
                if (g.Get(x, y).Kind == TileKind.Lava) return true;
        return false;
    }

    private static int Slot(Player p, int type)
    {
        for (int i = 0; i < 58; i++) if (!p.inventory[i].IsAir && p.inventory[i].type == type) return i;
        return -1;
    }

    private static int BucketCount(Player p, int type)
    {
        int n = 0;
        for (int i = 0; i < 58; i++) if (!p.inventory[i].IsAir && p.inventory[i].type == type) n += p.inventory[i].stack;
        return n;
    }

    private static TilePoint Here(Player p, ITileGrid g) =>
        NavMath.StandingTile(NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height), g);

    public void OnCancel(GameCtx ctx)
    {
        _sub?.OnCancel(ctx);
        ControlState.Pending = default;
    }

    private GameTaskStatus Fail(string why)
    {
        Reason = why;
        ControlState.Pending = default;
        return GameTaskStatus.Failed;
    }
}
