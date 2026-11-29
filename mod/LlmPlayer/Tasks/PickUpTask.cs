using LlmPlayer.Control;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Inventory;
using LlmPlayer.Observe;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// Collect visible dropped items within <c>radius</c> tiles of where the task started, nearest first, by walking to
/// them (<see cref="MoveToTask"/> following the item, no digging). Vanilla does the actual pickup: once an item is
/// inside the player's grab range (<see cref="GrabMath"/>, <c>Player.GetItemGrabRange</c>) it flies in by itself, so
/// the player stops and waits for it instead of chasing it.
/// Only items vanilla would let this player take are considered (reserved for this player, room in the inventory,
/// <c>CanPullItem</c>). An item that can't be reached or won't come in is skipped.
/// Items that don't fit because the inventory is full are handed to <see cref="InventorySpace.Notice"/>: reported
/// (event, and "inventory full: … not picked up" appended to the task's reason by TaskHost), or, with set_reflexes
/// <c>trash_when_full</c>, a listed junk stack is trashed so a valuable one fits and is collected after all.
/// Ends Succeeded when none are left, or after the time limit (default 20 s) with the count left in the reason.
/// Progress: "picked up N, M left in range[, K don't fit (inventory full)]".
/// </summary>
public sealed class PickUpTask : IGameTask<GameCtx>
{
    /// <summary>Dropped-item slots the AI threw away on purpose (drop_item): skipped by pick_up_items. A slot reused
    /// by another item type is no longer ignored.</summary>
    private static readonly Dictionary<int, int> Ignored = new();

    public static void Ignore(int itemIndex)
    {
        if (itemIndex >= 0 && itemIndex < Main.maxItems) Ignored[itemIndex] = Main.item[itemIndex].type;
    }

    public static bool IsIgnored(int itemIndex) =>
        Ignored.TryGetValue(itemIndex, out int type) && Main.item[itemIndex].active && Main.item[itemIndex].type == type;

    public const int DefaultTimeoutTicks = 20 * 60;
    private const int GrabWaitTicks = 90;

    private readonly int _radius, _timeoutTicks;
    private readonly Func<int, bool>? _filter;
    private readonly HashSet<int> _skipped = new();
    /// <summary>Targets whose plain walk failed and that get one more try through <see cref="GrabStands"/>.</summary>
    private readonly HashSet<int> _viaStands = new();
    /// <summary>Walking back to the dry start after a pickup left the head under water (non-swimmer).</summary>
    private MoveToTask? _return;
    private bool _returned;
    private TilePoint? _centre;
    private MoveToTask? _move;
    private int _target = -1, _targetType, _elapsed, _waitTicks, _pickedUp;
    private bool _targetWasClose;

    public string Name { get; }
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }

    /// <param name="filter">Optional: only Main.item indices for which this returns true.</param>
    public PickUpTask(int radius, int timeoutTicks = DefaultTimeoutTicks, Func<int, bool>? filter = null, string name = "pick_up_items")
    {
        _radius = radius;
        _timeoutTicks = timeoutTicks;
        _filter = filter;
        Name = name;
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        _centre ??= Here(p);

        // Did the current target get collected (or otherwise vanish)?
        if (_target >= 0 && !(Main.item[_target].active && Main.item[_target].type == _targetType))
        {
            if (_targetWasClose) _pickedUp++; // it was flying in or touching us: picked up (not despawned/merged)
            DropTarget(ctx);
        }

        var candidates = Candidates(p, out var blocked);
        bool madeRoom = false;
        foreach (int b in blocked) madeRoom |= InventorySpace.Notice(p, b);
        Progress = $"picked up {_pickedUp}, {candidates.Count} left in range" + (blocked.Count > 0 ? $", {blocked.Count} don't fit (inventory full)" : "");
        if (madeRoom) return GameTaskStatus.Running; // a junk stack was trashed: the item fits now
        if (candidates.Count == 0) return ReturnThenFinish(ctx, null);
        if (++_elapsed > _timeoutTicks)
            return ReturnThenFinish(ctx, $"time limit ({_timeoutTicks / 60} s) reached with {candidates.Count} items left");

        if (_target < 0 || !candidates.Contains(_target))
        {
            DropTarget(ctx);
            _target = candidates.MinBy(i => Dist2(p, Main.item[i]));
            _targetType = Main.item[_target].type;
        }

        var item = Main.item[_target];
        _targetWasClose = item.beingGrabbed || InGrabRange(p, item);
        if (_targetWasClose)
        {
            // Vanilla pulls it in; stand still and wait.
            StopMove(ctx);
            ControlState.Pending = default;
            if (++_waitTicks > GrabWaitTicks) SkipTarget(ctx);
            return GameTaskStatus.Running;
        }
        _waitTicks = 0;

        // An item lying in lava (an Obsidian drop that fell into the pool beside a mined crust): never walk after it
        // (seen in an engine test: the walk followed it into the lava); only a dry stand within grab range will do.
        bool inLava = !p.lavaImmune && InLava(EntityReader.TileOf(item).X, EntityReader.TileOf(item).Y);
        if (inLava) _viaStands.Add(_target);
        _move ??= _viaStands.Contains(_target)
            ? GrabStands(p, item, submergedOk: !inLava)
            : new MoveToTask(EntityReader.ItemIdOffset + _target, allowDig: false, allowBuild: true, tolerance: 1, name: Name);
        if (_move == null)
        {
            SkipTarget(ctx);
            return GameTaskStatus.Running;
        }
        var s = _move.Tick(ctx);
        if (s == GameTaskStatus.Running) return GameTaskStatus.Running;
        _move = null;
        ControlState.Pending = default;
        // Reached it but it didn't come in, or couldn't reach it: one more try through any spot within grab range (it
        // may lie where the body can't stop, e.g. at the bottom of a pool), then try the others.
        if (Main.item[_target].active && Main.item[_target].type == _targetType && !InGrabRange(p, Main.item[_target]))
        {
            if (_viaStands.Add(_target)) return GameTaskStatus.Running;
            SkipTarget(ctx);
        }
        return GameTaskStatus.Running;
    }

    /// <summary>A walk to any standing spot whose grab range covers the item, which may be under water (the player
    /// walks back out afterwards: <see cref="ReturnThenFinish"/>). Seen in the engine test "collect a Life Crystal ...
    /// in water": the crystal dropped onto the pool floor beside a pressure plate, and the walk to the item itself was
    /// goal_not_standable (head under water), so collect ended with nothing picked up.</summary>
    private MoveToTask? GrabStands(Player p, Item it, bool submergedOk = true)
    {
        var stands = GrabMath.Stands((int)it.position.X, (int)it.position.Y, it.width, it.height, p.GetItemGrabRange(it));
        var (x, y) = EntityReader.TileOf(it);
        bool lavaNear = !submergedOk && !p.lavaImmune;
        if (lavaNear)
        {
            // A drop in lava: only dry stands, and no bridging out to them (engine scenario 64: the sweep after mining a
            // crust walked onto a platform over the pool for an Obsidian drop and dropped into the lava).
            var grid = new GameTileGrid(p);
            stands.RemoveWhere(s => Core.Gather.LavaRisk.UnsafeStand(grid, s, oneBlockHolds: true));
            if (stands.Count == 0) return null; // no dry stand in grab range: leave it
        }
        return new MoveToTask(new TilePoint(x, y), allowDig: false, allowBuild: !lavaNear, tolerance: 0, name: Name)
        {
            GoalSet = stands, EndSubmergedOk = submergedOk,
        };
    }

    /// <summary>Finish, but first walk back to where the task started if the player is left with the head under water
    /// and can't swim or breathe there (it started dry: it walked in to grab something).</summary>
    private GameTaskStatus ReturnThenFinish(GameCtx ctx, string? reason)
    {
        var p = ctx.Player;
        if (!_returned && _return == null)
        {
            bool stuckUnder = Collision.DrownCollision(p.position, p.width, p.height, p.gravDir)
                              && !Nav.ProfileBuilder.CanSwim(p) && !Reflexes.CanBreatheInLiquid(p);
            if (!stuckUnder) return Finish(ctx, GameTaskStatus.Succeeded, reason);
            StopMove(ctx);
            _return = new MoveToTask(_centre!.Value, allowDig: false, allowBuild: true, tolerance: 1, name: Name);
        }
        if (_return != null)
        {
            Progress = $"picked up {_pickedUp}; walking back out of the water";
            if (_return.Tick(ctx) == GameTaskStatus.Running) return GameTaskStatus.Running;
            _return = null;
            _returned = true;
            ControlState.Pending = default;
        }
        return Finish(ctx, GameTaskStatus.Succeeded, reason);
    }

    public void OnCancel(GameCtx ctx)
    {
        _return?.OnCancel(ctx);
        _return = null;
        StopMove(ctx);
        ControlState.Pending = default;
    }

    private List<int> Candidates(Player p, out List<int> blocked)
    {
        var list = new List<int>();
        blocked = new List<int>();
        var screen = Visibility.Screen;
        var c = _centre!.Value;
        long r2 = (long)_radius * _radius;
        for (int i = 0; i < Main.maxItems; i++)
        {
            var it = Main.item[i];
            if (!it.active || it.IsAir || _skipped.Contains(i) || IsIgnored(i)) continue;
            if (_filter != null && !_filter(i)) continue;
            if (it.playerIndexTheItemIsReservedFor != p.whoAmI) continue;
            bool takes = p.CanAcceptItemIntoInventory(it) && p.CanPullItem(it, p.ItemSpace(it));
            var (x, y) = EntityReader.TileOf(it);
            long dx = x - c.X, dy = y - c.Y;
            if (dx * dx + dy * dy > r2) continue;
            if (!Visibility.IsEntityVisible(it, screen, p)) continue;
            if (takes) list.Add(i);
            else if (InventorySpace.Blocked(p, i)) blocked.Add(i);
        }
        return list;
    }

    /// <summary>Lava in the item's tile, under it, or beside it (it floats in or sank into a pool). Seen in the engine
    /// test "bucket Obsidian on a flush lava pool": an Obsidian drop fell into the pool beside the mined crust and the
    /// sweep after mine_vein walked after it into the lava (died 1 run in 3).</summary>
    private static bool InLava(int x, int y)
    {
        for (int dy = 0; dy <= 2; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (!WorldGen.InWorld(x + dx, y + dy) || !Visibility.IsTileVisible(x + dx, y + dy)) continue;
                var t = Main.tile[x + dx, y + dy];
                if (t.LiquidAmount > 0 && t.LiquidType == Terraria.ID.LiquidID.Lava) return true;
            }
        return false;
    }

    private static bool InGrabRange(Player p, Item it) =>
        GrabMath.InGrabRange((int)p.position.X, (int)p.position.Y, p.width, p.height, p.GetItemGrabRange(it),
            (int)it.position.X, (int)it.position.Y, it.width, it.height);

    private static float Dist2(Player p, Item it) => (it.Center - p.Center).LengthSquared();

    private static TilePoint Here(Player p)
    {
        var (x, y) = StateReader.StandingTile(p);
        return new TilePoint(x, y);
    }

    private void SkipTarget(GameCtx ctx)
    {
        if (_target >= 0) _skipped.Add(_target);
        DropTarget(ctx);
    }

    private void DropTarget(GameCtx ctx)
    {
        StopMove(ctx);
        _target = -1;
        _waitTicks = 0;
        _targetWasClose = false;
    }

    private void StopMove(GameCtx ctx)
    {
        _move?.OnCancel(ctx);
        _move = null;
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string? reason)
    {
        Reason = reason;
        OnCancel(ctx);
        return status;
    }
}
