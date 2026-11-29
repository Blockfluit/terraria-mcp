using LlmPlayer.Control;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>
/// Place a block, wall, platform, torch or furniture item at a tile, the way a player does: walk within reach
/// (<see cref="MoveToTask"/> sub-task), hold the item, aim at the tile and use it. Vanilla ItemCheck/PlaceThing
/// decides whether the placement is valid (anchors, floor for furniture, overlap with creatures, lava, …) and
/// consumes the item. The command validated visibility, emptiness and protection before starting.
/// <list type="bullet">
/// <item>Reach: vanilla's item range (<see cref="ReachMath.InItemRange"/> with <c>Player.tileRangeX/Y</c> and the
/// item's <c>tileBoost</c>). Out of reach → move to within 3 tiles of the target.</item>
/// <item>A solid block whose tile overlaps the player's body can't be placed: step aside first
/// (<see cref="ReachMath.StepAsideGoal"/>).</item>
/// <item>Succeeds once the target holds the item's tile (or wall) for <see cref="ConfirmTicks"/> ticks in a row and the
/// inventory count of the item changed (one was used; seen in game: place reported "succeeded" for a Work Bench that
/// still sat in the inventory, with no bench in the world). Placed and gone again within those ticks (it broke at
/// once) fails with the reason; a target that already held the tile at the start succeeds at once ("already there").
/// Furniture the game refuses fails with <see cref="FurniturePlace.Refusal"/>'s reason (which tile is in the way,
/// which floor is missing, the y to use, spots where it fits). Each attempt holds "use" for
/// <see cref="AttemptTicks"/> then releases for a tick; fails after <see cref="MaxAttempts"/> attempts, or after
/// <see cref="MaxMoves"/> moves that still leave the target out of reach.</item>
/// <item>Grass seeds (<see cref="Core.Observe.GrassSeeds.SoilFor"/>: Jungle Grass Seeds on Mud, Grass Seeds on Dirt, …) are
/// aimed at the soil tile itself, which turns into the grass; succeeds once the tile is that grass.</item>
/// </list>
/// </summary>
public sealed class PlaceTask : IGameTask<GameCtx>
{
    public const int MaxAttempts = 3, AttemptTicks = 30, MaxMoves = 3, HoldTimeoutTicks = 300, ConfirmTicks = 3;

    private readonly TilePoint _target;
    private int _slot;
    private readonly Item _item;
    /// <summary>A copy of the item as it was (the slot's Item turns to air when the last one is placed).</summary>
    private readonly Item _proto;
    private readonly int _itemType;
    private readonly string _itemName;
    private readonly int _createTile, _createWall;
    /// <summary>Grass seeds: the soil tile they turn into grass (-1 for anything else).</summary>
    private readonly int _soil;
    private readonly HeldItemLease _lease = new();
    private MoveToTask? _move;
    private int _moves, _attempts, _attemptTick, _holdTicks;
    /// <summary>The target held the tile before this task did anything; inventory count of the item at the start;
    /// ticks the target has held the placed tile in a row.</summary>
    private readonly bool _heldAtStart;
    private readonly int _countAtStart;
    private int _confirmed;

    public string Name => "place";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }

    /// <summary>Where to walk when out of reach (a planned stand, e.g. plant's); null = near the target.</summary>
    private readonly TilePoint? _stand;

    public PlaceTask(Player p, int slot, TilePoint target, TilePoint? stand = null)
    {
        _stand = stand;
        _slot = slot;
        _item = p.inventory[slot];
        _proto = _item.Clone();
        _itemName = _item.Name;
        _itemType = _item.type;
        _createTile = _item.createTile;
        _createWall = _item.createWall;
        _soil = Core.Observe.GrassSeeds.SoilFor(_createTile);
        _target = target;
        _heldAtStart = Placed();
        _countAtStart = CountOf(p, _itemType);
    }

    /// <summary>How many of <paramref name="type"/> the inventory holds (main, coins, ammo, the cursor slot).</summary>
    private static int CountOf(Player p, int type)
    {
        int n = 0;
        for (int i = 0; i <= 58 && i < p.inventory.Length; i++)
            if (p.inventory[i] is { IsAir: false } it && it.type == type) n += it.stack;
        return n;
    }

    private string Footprint()
    {
        if (!PlacesTile || FurniturePlace.Of(_proto) is not { } f) return "";
        return $" (covers {Core.Build.FurnitureFit.Covers(f, _target.X, _target.Y)})";
    }

    private bool PlacesTile => _createTile >= 0;

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (_heldAtStart && Placed()) return Finish(ctx, GameTaskStatus.Succeeded, $"{_target} already holds {_itemName}");
        if (Placed())
        {
            if (++_confirmed < ConfirmTicks) return Hold(aimOnly: true);
            // Unchanged count = nothing was used (more than at the start: a pickup on the way, not counted against it).
            int now = CountOf(p, _itemType);
            if (now == _countAtStart)
                return Finish(ctx, GameTaskStatus.Failed, $"{_target} holds {_itemName} now, but none was used from the inventory " +
                    $"(still {now}): it isn't this placement (check with inspect)");
            return Finish(ctx, GameTaskStatus.Succeeded, $"placed {_itemName} at {_target}{Footprint()}");
        }
        if (_confirmed > 0)
            return Finish(ctx, GameTaskStatus.Failed, $"{_itemName} appeared at {_target} but broke right away" +
                (FurniturePlace.Refusal(p, _proto, _target) is { } why ? $": {why}" : " (nothing holds it: it needs a solid floor or an adjacent block)"));
        if (BlockedBy() is { } what) return Finish(ctx, GameTaskStatus.Failed, $"{_target} is now occupied by {what}");
        // The item may have moved since the command picked its slot (a cancelled task's lease swapping back, the
        // auto-defend reflex): follow it (SlotTracking).
        if (!_lease.IsHeld(p, _slot))
        {
            int now = TaskItems.Track(p, _slot, _item, _itemType);
            if (now < 0) return Finish(ctx, GameTaskStatus.Failed, $"no {_itemName} left in the inventory");
            _slot = now;
        }
        var item = p.inventory[_slot];

        if (_move != null)
        {
            var st = _move.Tick(ctx);
            if (st == GameTaskStatus.Running)
            {
                Progress = $"moving within reach ({_move.Progress})";
                return GameTaskStatus.Running;
            }
            var why = _move.Reason;
            _move = null;
            if (st == GameTaskStatus.Failed)
                return Finish(ctx, GameTaskStatus.Failed, $"couldn't get within reach of {_target}: {why}");
        }

        bool inReach = ReachMath.InItemRange(p.position.X, p.position.Y, p.width, p.height,
            Player.tileRangeX, Player.tileRangeY, item.tileBoost, _target.X, _target.Y);
        bool overlaps = PlacesTile && _soil < 0 && Main.tileSolid[_createTile] && !Main.tileSolidTop[_createTile]
            && ReachMath.OverlapsBody(p.position.X, p.position.Y, p.width, p.height, _target.X, _target.Y);
        if (!inReach || overlaps)
        {
            if (p.itemAnimation > 0) return Hold(aimOnly: true); // finish any swing before walking
            if (_moves >= MaxMoves)
                return Finish(ctx, GameTaskStatus.Failed, overlaps
                    ? $"couldn't step off {_target} to place a solid block there"
                    : $"still out of reach of {_target} after {_moves} moves");
            _moves++;
            _attemptTick = 0;
            var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
            var here = NavMath.StandingTile(k, ctx.Grid);
            _move = overlaps
                ? new MoveToTask(ReachMath.StepAsideGoal(here, _target), tolerance: 1, name: Name)
                : _stand is { } st && _moves == 1 ? new MoveToTask(st, tolerance: 0, name: Name)
                : new MoveToTask(_target, tolerance: 3, name: Name);
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }

        // Vanilla only switches items between uses: wait (bounded) for the current swing/use to end.
        if (!_lease.Hold(p, _slot))
        {
            if (++_holdTicks > HoldTimeoutTicks)
                return Finish(ctx, GameTaskStatus.Failed, $"couldn't switch to {_itemName}: the current item use didn't end within " +
                    $"{HoldTimeoutTicks / 60} s (itemAnimation {p.itemAnimation}, itemTime {p.itemTime}, channel {p.channel})");
            Progress = "waiting for the current item use to end";
            return Hold(aimOnly: true);
        }

        // Attempt cycle: hold "use" for AttemptTicks, then release one tick (re-triggers non-autoReuse items).
        if (_attemptTick >= AttemptTicks)
        {
            _attemptTick = 0;
            if (++_attempts >= MaxAttempts && PlacesTile && _soil < 0 && FurniturePlace.Refusal(p, _proto, _target) is { } furnitureNo)
                return Finish(ctx, GameTaskStatus.Failed, $"{_itemName} wasn't placed at {_target}: {furnitureNo}");
            if (_attempts >= MaxAttempts)
                return Finish(ctx, GameTaskStatus.Failed,
                    $"{_itemName} wasn't placed at {_target} after {MaxAttempts} attempts (the game refused: blocks need an " +
                    "adjacent block or wall, furniture needs solid floor and room, nothing may stand in the way, no lava)"
                    + (_createTile == TileID.Bottles
                        ? $"; a Bottle only stands on a platform or a table/work bench, not on a plain block: place a platform on the floor at ({_target.X},{_target.Y + 1}) first"
                        : ""));
            return Hold(aimOnly: true);
        }
        _attemptTick++;
        Progress = $"placing (attempt {_attempts + 1}/{MaxAttempts})";
        return Hold(aimOnly: false);
    }

    public void OnCancel(GameCtx ctx)
    {
        _move?.OnCancel(ctx);
        _move = null;
        Cleanup(ctx);
    }

    private GameTaskStatus Hold(bool aimOnly)
    {
        ControlState.Pending = default(ControlIntent) with { UseItem = !aimOnly, CursorTile = _target };
        return GameTaskStatus.Running;
    }

    private bool Placed()
    {
        var t = Main.tile[_target.X, _target.Y];
        return PlacesTile ? t.HasTile && t.TileType == _createTile : t.WallType == _createWall;
    }

    /// <summary>Something else took the spot (seeds: the soil is gone or became something else) (a different tile, or a wall when placing a wall). Cuttable plants
    /// don't count: placing replaces them.</summary>
    private string? BlockedBy()
    {
        var t = Main.tile[_target.X, _target.Y];
        if (_soil >= 0)
            return !t.HasTile ? $"nothing (seeds go on a {TileName(_soil)} tile)"
                : t.TileType != _soil && t.TileType != _createTile ? TileName(t.TileType) : null;
        if (PlacesTile)
            return t.HasTile && t.TileType != _createTile && !Main.tileCut[t.TileType] ? TileName(t.TileType) : null;
        return t.WallType != WallID.None && t.WallType != _createWall ? "another wall" : null;
    }

    private static string TileName(int type) =>
        TileID.Search.TryGetName(type, out var n) ? n : $"tile {type}";

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string reason)
    {
        Reason = reason;
        _move?.OnCancel(ctx);
        _move = null;
        Cleanup(ctx);
        return status;
    }

    private void Cleanup(GameCtx ctx)
    {
        ControlState.Pending = default;
        _lease.Restore(ctx.Player);
    }
}
