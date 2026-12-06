using LlmPlayer.Control;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Nav;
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
/// A drop lying in, over or right beside lava is skipped without lava immunity, named in the reason ("Gold Coin x3 lies in or next to lava at (x,y): skipped").
/// Items that don't fit because the inventory is full are handed to <see cref="InventorySpace.Notice"/>: reported
/// (event, and "inventory full: … not picked up" appended to the task's reason by TaskHost), or, with set_reflexes
/// <c>trash_when_full</c>, a listed junk stack is trashed so a valuable one fits and is collected after all.
/// Ends Succeeded when none are left, or after the time limit (default 20 s) with the count left in the reason.
/// Progress: "picked up N, M left in range[, K don't fit (inventory full)]".
/// </summary>
public sealed class PickUpTask : IGameTask<GameCtx>
{
    /// <summary>Dropped items the AI threw away on purpose (drop_item): skipped by pick_up_items. Keyed by the Item
    /// object, not slot + type: Item.NewItem puts a new object in the slot, so a later drop reusing it (same type or
    /// not, or after dev_setup clear_items) is not ignored.</summary>
    private static readonly Dictionary<int, Item> Ignored = new();

    public static void Ignore(int itemIndex)
    {
        if (itemIndex >= 0 && itemIndex < Main.maxItems) Ignored[itemIndex] = Main.item[itemIndex];
    }

    public static bool IsIgnored(int itemIndex) =>
        Ignored.TryGetValue(itemIndex, out var it) && ReferenceEquals(Main.item[itemIndex], it) && it.active;

    public const int DefaultTimeoutTicks = 20 * 60;
    private const int GrabWaitTicks = 90;

    private readonly int _radius, _timeoutTicks;
    private readonly Func<int, bool>? _filter;
    private readonly HashSet<int> _skipped = new();
    /// <summary>Targets whose plain walk failed and that get one more try through <see cref="GrabStands"/>.</summary>
    private readonly HashSet<int> _viaStands = new();
    /// <summary>Targets sealed in by blocks: a last try that digs to them (<see cref="DropRules.DigFetch"/>).</summary>
    private readonly HashSet<int> _viaDig = new();
    /// <summary>Walking back to the dry start after a pickup left the head under water (non-swimmer).</summary>
    private MoveToTask? _return;
    private bool _returned;
    private TilePoint? _centre;
    private MoveToTask? _move;
    private int _target = -1, _targetType, _elapsed, _waitTicks, _pickedUp, _targetStack;
    private string _targetName = "";
    private bool _targetWasClose;
    private string? _lastWalkReason;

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

    /// <summary>pick_up_items' targeted mode (items / max_detour_s / trash given): only the chosen items, each only with a
    /// safe route there and back within <see cref="MaxDetourSeconds"/> (<see cref="Drops.Route"/>), and a full inventory
    /// FAILS the task listing the cheapest stacks instead of leaving it to the trash_when_full reflex; stacks named in
    /// <see cref="Trash"/> (and only those) are trashed to make room.</summary>
    public bool Targeted { get; init; }

    /// <summary>Skip an item whose there-and-back route is estimated longer than this (seconds); null = no limit.</summary>
    public double? MaxDetourSeconds { get; init; }

    /// <summary>Also take items the AI threw away on purpose (<see cref="Ignore"/>): pick_up_items with items named or listed
    /// by id. Sweeps (no items, a task's own collect) leave them.</summary>
    public bool IncludeThrown { get; init; }

    private bool Skips(int i) => !IncludeThrown && IsIgnored(i);

    /// <summary>Item names the LLM allows trashing to make room for a chosen item (largest stack first).</summary>
    public IReadOnlyList<string> Trash { get; init; } = Array.Empty<string>();

    private readonly List<string> _picked = new(), _trashed = new(), _lavaNotes = new();
    private readonly List<object> _skips = new();
    private readonly Dictionary<int, int> _routeChecked = new();
    private List<int> _blockedNow = new();

    public object? Result => Targeted
        ? new { PickedUp = _picked, Skipped = _skips.Count > 0 ? _skips : null, Trashed = _trashed.Count > 0 ? _trashed : null }
        : null;

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        _centre ??= Here(p);

        // Did the current target get collected (or otherwise vanish)?
        if (_target >= 0 && !(Main.item[_target].active && Main.item[_target].type == _targetType))
        {
            if (_targetWasClose)
            {
                _pickedUp++; // it was flying in or touching us: picked up (not despawned/merged)
                _picked.Add(_targetStack > 1 ? $"{_targetName} x{_targetStack}" : _targetName);
            }
            DropTarget(ctx);
        }

        // The Encumbering Stone came into the inventory meanwhile (a sub-task of collect / a walk over it): nothing
        // will come in any more; say why instead of ending with nothing picked up.
        if (LlmPlayer.Inventory.PickupBlock.Active(p) && StoneBlocked(p))
            return Finish(ctx, GameTaskStatus.Failed, (_pickedUp > 0 ? $"picked up {_pickedUp}; " : "") + LlmPlayer.Inventory.PickupBlock.Why);
        TrackIncoming(p);
        var candidates = Candidates(p, out var blocked);
        _blockedNow = blocked;
        bool madeRoom = false;
        if (Targeted) foreach (int b in blocked) madeRoom |= TrashNamed(p, b);
        else foreach (int b in blocked) madeRoom |= InventorySpace.Notice(p, b);
        Progress = $"picked up {_pickedUp}, {candidates.Count} left in range" + (blocked.Count > 0 ? $", {blocked.Count} don't fit (inventory full)" : "");
        if (madeRoom) return GameTaskStatus.Running; // a junk stack was trashed: the item fits now
        bool checking = false;
        if (Targeted && MaxDetourSeconds is { } maxS)
        {
            var ok = new List<int>();
            foreach (int i in candidates)
            {
                var verdict = RouteOk(p, i, maxS);
                if (verdict == true) ok.Add(i);
                else if (verdict == null) checking = true; // being checked off the game thread: decide in a tick or two
            }
            candidates = ok;
        }
        if (candidates.Count == 0 && checking)
        {
            if (_target < 0) ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        if (candidates.Count == 0) return ReturnThenFinish(ctx, null);
        if (++_elapsed > _timeoutTicks)
            return ReturnThenFinish(ctx, $"time limit ({_timeoutTicks / 60} s) reached with {candidates.Count} items left");

        // Drops already flying in (vanilla's grab) come by themselves: walk on to the next one instead of standing to wait.
        var open = candidates.Where(i => !_incoming.ContainsKey(i)).ToList();
        if (open.Count == 0)
        {
            StopMove(ctx);
            _target = -1;
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        if (_target < 0 || !open.Contains(_target))
        {
            DropTarget(ctx);
            _target = open.MinBy(i => SweepCost(p, Main.item[i]));
            _targetType = Main.item[_target].type;
            _targetName = Main.item[_target].Name;
            _targetStack = Main.item[_target].stack;
        }

        var item = Main.item[_target];
        _targetWasClose = item.beingGrabbed || InGrabRange(p, item);
        if (item.beingGrabbed && open.Count > 1)
        {
            // Flying in already: it follows the player; on to the next drop without stopping.
            _incoming[_target] = (_targetType, _targetName, _targetStack, 0);
            _target = -1;
            _targetWasClose = false;
            return GameTaskStatus.Running; // the walk is dropped when the next target is picked (next tick)
        }
        if (_targetWasClose)
        {
            // Vanilla pulls it in; stand still (hover in the air) and wait.
            StopMove(ctx);
            ControlState.Pending = new ControlIntent { Jump = _fly != null && !p.wet && p.velocity.Y > 0f };
            if (++_waitTicks > GrabWaitTicks) SkipTarget(ctx);
            return GameTaskStatus.Running;
        }
        _waitTicks = 0;

        // A drop lying still that the planner can't get to won't become reachable by retrying (PlanFailure.IsFinal).
        bool resting = item.velocity.LengthSquared() < 0.01f;
        if (_move == null && FlyTo(ctx, p, item, resting)) return GameTaskStatus.Running;
        _move ??= _viaDig.Contains(_target)
            ? GrabStands(p, item, resting: false, dig: true)
            : _viaStands.Contains(_target)
            ? GrabStands(p, item, resting)
            : new MoveToTask(EntityReader.ItemIdOffset + _target, allowDig: false, allowBuild: true, tolerance: 1, name: Name)
            {
                UnreachableFinal = resting,
            };
        var s = _move.Tick(ctx);
        if (s == GameTaskStatus.Running && _viaDig.Contains(_target) && _move.PlannedDigs > DropRules.MaxDigFetchTiles)
        {
            _lastWalkReason = $"sealed in: {_move.PlannedDigs} tiles to dig > {DropRules.MaxDigFetchTiles}";
            SkipTarget(ctx);
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        if (s == GameTaskStatus.Running) return GameTaskStatus.Running;
        _lastWalkReason = _move.Reason;
        _move = null;
        ControlState.Pending = default;
        // Reached it but it didn't come in, or couldn't reach it: one more try through any spot within grab range (it
        // may lie where the body can't stop, e.g. at the bottom of a pool), then try the others.
        if (Main.item[_target].active && Main.item[_target].type == _targetType && !InGrabRange(p, Main.item[_target]))
        {
            if (_viaStands.Add(_target)) return GameTaskStatus.Running;
            var t = Main.item[_target];
            if (!_viaDig.Contains(_target) && DropRules.DigFetch(resting, _lastWalkReason, Drops.Value(t), t.rare, HeldItemLease.PickPower(p)))
            {
                _viaDig.Add(_target);
                return GameTaskStatus.Running;
            }
            SkipTarget(ctx);
        }
        return GameTaskStatus.Running;
    }

    /// <summary>Per-target budget for <see cref="FlyTo"/> (a glide down to refill and a climb back fit in it).</summary>
    private const int FlyBudgetTicks = 8 * 60;
    private AirFetch? _fly;
    private int _flyTicks;
    private readonly HashSet<int> _noFly = new();

    /// <summary>With wings, fly to a drop resting in the air with no floor under it (Lunar Fragments float up to ~25
    /// tiles over a dead pillar: the walk failed with unreachable / goal_not_standable and platforms were built up to
    /// them). Over budget: the walk (and its platforms) as before.</summary>
    private bool FlyTo(GameCtx ctx, Player p, Item item, bool resting)
    {
        if (!resting || _noFly.Contains(_target) || _viaStands.Contains(_target) || _viaDig.Contains(_target)) return false;
        if (ProfileBuilder.FlightLeft(p, false) is not { } flight || p.wingTimeMax <= 0 || p.wet) return false;
        var (x, y) = EntityReader.TileOf(item);
        if (_flyTicks == 0 && !AirFetch.Floating(ctx.Grid, x, y)) return false;
        if (++_flyTicks > FlyBudgetTicks)
        {
            _noFly.Add(_target);
            _flyTicks = 0;
            ControlState.Pending = default;
            return false;
        }
        if (_flyTicks == 1) RecentEvents.Add($"pick_up_items: flying to {item.Name} at ({x},{y}) (in the air, no floor under it)");
        _fly ??= new AirFetch();
        var k = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        var (dir, hold) = _fly.Tick(k, item.Center.X, item.Center.Y, flight);
        ControlState.Pending = new ControlIntent { Left = dir < 0, Right = dir > 0, Jump = hold };
        Progress += _fly.Refilling ? ", flying (gliding down to refill the wings)" : ", flying to a drop in the air";
        return true;
    }

    /// <summary>A walk to any standing spot whose grab range covers the item, which may be under water (the player
    /// walks back out afterwards: <see cref="ReturnThenFinish"/>). Seen in the engine test "collect a Life Crystal ...
    /// in water": the crystal dropped onto the pool floor beside a pressure plate, and the walk to the item itself was
    /// goal_not_standable (head under water), so collect ended with nothing picked up.</summary>
    private MoveToTask GrabStands(Player p, Item it, bool resting, bool dig = false)
    {
        var stands = GrabMath.Stands((int)it.position.X, (int)it.position.Y, it.width, it.height, p.GetItemGrabRange(it));
        var (x, y) = EntityReader.TileOf(it);
        return new MoveToTask(new TilePoint(x, y), allowDig: dig, allowBuild: true, tolerance: 0, name: Name)
        {
            GoalSet = stands, EndSubmergedOk = true, UnreachableFinal = resting,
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
            if (!stuckUnder) return Done(ctx, reason);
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
        return Done(ctx, reason);
    }

    /// <summary>Succeeded, or (targeted) Failed when chosen items didn't fit.</summary>
    private GameTaskStatus Done(GameCtx ctx, string? reason)
    {
        if (FullReason(ctx.Player) is { } full)
        {
            InventorySpace.BeginTask(); // this reason says it all: no second "inventory full" note
            return Finish(ctx, GameTaskStatus.Failed, string.IsNullOrEmpty(reason) ? full : $"{reason}; {full}");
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

    /// <summary>A visible drop in range (matching the filter) that only the Encumbering Stone keeps out.</summary>
    private bool StoneBlocked(Player p)
    {
        var screen = Visibility.Screen;
        var c = _centre!.Value;
        long r2 = (long)_radius * _radius;
        for (int i = 0; i < Main.maxItems; i++)
        {
            var it = Main.item[i];
            if (!it.active || it.IsAir || Skips(i) || it.playerIndexTheItemIsReservedFor != p.whoAmI) continue;
            if (_filter != null && !_filter(i)) continue;
            var (x, y) = EntityReader.TileOf(it);
            long dx = x - c.X, dy = y - c.Y;
            if (dx * dx + dy * dy > r2 || !Visibility.IsEntityVisible(it, screen, p)) continue;
            if (LlmPlayer.Inventory.PickupBlock.Blocks(p, it)) return true;
        }
        return false;
    }

    private List<int> Candidates(Player p, out List<int> blocked)
    {
        var list = new List<int>();
        blocked = new List<int>();
        var screen = Visibility.Screen;
        var c = _centre!.Value;
        long r2 = (long)_radius * _radius;
        GameTileGrid? grid = null;
        for (int i = 0; i < Main.maxItems; i++)
        {
            var it = Main.item[i];
            if (!it.active || it.IsAir || _skipped.Contains(i) || Skips(i)) continue;
            if (_filter != null && !_filter(i)) continue;
            if (it.playerIndexTheItemIsReservedFor != p.whoAmI) continue;
            // Dug junk the running digging task leaves lying (it would be trashed: InventorySpace.TrashNewJunk) is no target either.
            bool takes = p.CanAcceptItemIntoInventory(it) && p.CanPullItem(it, p.ItemSpace(it)) && !InventorySpace.LeaveJunk(p, it);
            var (x, y) = EntityReader.TileOf(it);
            long dx = x - c.X, dy = y - c.Y;
            if (dx * dx + dy * dy > r2) continue;
            if (!Visibility.IsEntityVisible(it, screen, p)) continue;
            if (takes && !p.lavaImmune && DropRules.InLava(grid ??= new GameTileGrid(p), x, y))
            {
                // Never walk into lava after a drop (seen in play: coins in a small pool, ~8 climb-outs, 400 -> 102 life).
                _skipped.Add(i);
                AddSkip(it, x, y, "lies in or next to lava (no lava immunity)");
                _lavaNotes.Add(DropRules.LavaSkip(it.Name, it.stack, x, y));
                continue;
            }
            if (takes) list.Add(i);
            else if (InventorySpace.Blocked(p, i)) blocked.Add(i);
        }
        return list;
    }

    private static bool InGrabRange(Player p, Item it) =>
        GrabMath.InGrabRange((int)p.position.X, (int)p.position.Y, p.width, p.height, p.GetItemGrabRange(it),
            (int)it.position.X, (int)it.position.Y, it.width, it.height);

    private static float Dist2(Player p, Item it) => (it.Center - p.Center).LengthSquared();

    /// <summary>Drops behind the run count this many tiles farther: a sweep picks up what lies ahead first instead of
    /// zigzagging to whatever is a tile nearer behind (each turn a full stop: "pick_up_items: 9 full stops mid-path, 40
    /// per minute of walking").</summary>
    public const float BehindPenaltyTiles = 6f;

    private static float SweepCost(Player p, Item it)
    {
        float d = (it.Center - p.Center).Length() / 16f;
        float vx = p.velocity.X;
        if (MathF.Abs(vx) >= 1f && MathF.Sign(it.Center.X - p.Center.X) == -MathF.Sign(vx)) d += BehindPenaltyTiles;
        return d;
    }

    /// <summary>Drops seen flying in (vanilla grab) while the walk went on: item slot → (type, name, stack, ticks).</summary>
    private readonly Dictionary<int, (int Type, string Name, int Stack, int Ticks)> _incoming = new();

    /// <summary>A drop that was flying in and is gone was picked up; one that stopped coming (out of grab range again for
    /// <see cref="GrabWaitTicks"/>) is a candidate again.</summary>
    private void TrackIncoming(Player p)
    {
        if (_incoming.Count == 0) return;
        foreach (var (i, e) in _incoming.ToList())
        {
            var it = Main.item[i];
            if (!(it.active && it.type == e.Type))
            {
                _incoming.Remove(i);
                _pickedUp++;
                _picked.Add(e.Stack > 1 ? $"{e.Name} x{e.Stack}" : e.Name);
                continue;
            }
            bool coming = it.beingGrabbed || InGrabRange(p, it);
            int ticks = coming ? 0 : e.Ticks + 1;
            if (ticks > GrabWaitTicks) _incoming.Remove(i);
            else _incoming[i] = e with { Ticks = ticks };
        }
    }

    private static TilePoint Here(Player p)
    {
        var (x, y) = StateReader.StandingTile(p);
        return new TilePoint(x, y);
    }

    private void SkipTarget(GameCtx ctx)
    {
        if (_target >= 0)
        {
            _skipped.Add(_target);
            var it = Main.item[_target];
            if (it.active && it.type == _targetType)
            {
                var (x, y) = EntityReader.TileOf(it);
                AddSkip(it, x, y, _lastWalkReason ?? "did not come in");
            }
        }
        _lastWalkReason = null;
        DropTarget(ctx);
    }

    private void AddSkip(Item it, int x, int y, string why)
    {
        if (_skips.Count < 10) _skips.Add(new { Name = it.Name, it.stack, X = x, Y = y, Why = why });
    }

    /// <summary>Targeted mode: a safe route there and back within <paramref name="maxS"/> (checked once per item);
    /// items without one are skipped with the reason. Null while the check is still running (<see cref="Drops.TryRoute"/>).</summary>
    private bool? RouteOk(Player p, int i, double maxS)
    {
        if (_routeChecked.TryGetValue(i, out int type) && type == Main.item[i].type) return true;
        if (Drops.TryRoute(p, i) is not { } r) return null;
        string? why = !r.Safe ? r.Why ?? "no safe route" : r.Seconds > maxS ? $"detour ~{r.Seconds:0.#} s > max_detour_s {maxS:0.#}" : null;
        if (why == null)
        {
            _routeChecked[i] = Main.item[i].type;
            return true;
        }
        var it = Main.item[i];
        var (x, y) = EntityReader.TileOf(it);
        AddSkip(it, x, y, why);
        _skipped.Add(i);
        return false;
    }

    /// <summary>Targeted mode with a full inventory: trash the largest stack of an item the LLM named in
    /// <see cref="Trash"/> (never favorited, never the held item mid-use), at most one per blocked item. True if one
    /// went to the trash slot.</summary>
    private bool TrashNamed(Player p, int blockedItem)
    {
        if (Trash.Count == 0 || _trashed.Count >= 10) return false;
        var incoming = Main.item[blockedItem];
        if (Trash.Any(n => string.Equals(n, incoming.Name, StringComparison.OrdinalIgnoreCase))) return false;
        int best = -1;
        bool busy = p.itemAnimation > 0 || p.itemTime > 0;
        for (int i = 0; i < FullInventory.MainSlots; i++)
        {
            var it = p.inventory[i];
            if (it == null || it.IsAir || it.favorited || (busy && i == p.selectedItem)) continue;
            if (!Trash.Any(n => string.Equals(n, it.Name, StringComparison.OrdinalIgnoreCase))) continue;
            if (best < 0 || it.stack > p.inventory[best].stack) best = i;
        }
        if (best < 0) return false;
        var junk = p.inventory[best];
        string what = $"{junk.Name} x{junk.stack}";
        p.trashItem = junk.Clone();
        junk.TurnToAir();
        _trashed.Add(what);
        Bridge.BridgeSystem.Emit(Bridge.EventNames.Reflex, new { Kind = "pickup_trash", Trashed = what, For = incoming.Name });
        RecentEvents.Add($"pick_up_items: trashed {what} to make room for {incoming.Name}");
        return true;
    }

    /// <summary>Targeted mode: chosen items that don't fit fail the task, naming the cheapest stacks to free.</summary>
    private string? FullReason(Player p)
    {
        if (!Targeted || _blockedNow.Count == 0) return null;
        var names = _blockedNow.Where(i => Main.item[i].active).Select(i =>
        {
            var it = Main.item[i];
            var (x, y) = EntityReader.TileOf(it);
            return (it.stack > 1 ? $"{it.Name} x{it.stack}" : it.Name) + $" ({DropRules.Coins(Drops.Value(it))}) at ({x},{y})";
        }).Take(4).ToList();
        if (names.Count == 0) return null;
        var cheapest = FullInventory.Cheapest(InventorySpace.SlotsOf(p));
        string trashNote = Trash.Count > 0 ? $" (none of trash [{string.Join(", ", Trash)}] left to trash)" : "";
        return $"inventory full: {string.Join(", ", names)} not picked up{trashNote}; cheapest stacks: {string.Join(", ", cheapest)}"
               + " — if the item is worth more to you, drop_item {item, trash: true} one of them (or pass trash: [names]) and pick_up_items again";
    }

    private void DropTarget(GameCtx ctx)
    {
        StopMove(ctx);
        _target = -1;
        _waitTicks = 0;
        _flyTicks = 0;
        _targetWasClose = false;
    }

    private void StopMove(GameCtx ctx)
    {
        _move?.OnCancel(ctx);
        _move = null;
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string? reason)
    {
        if (_lavaNotes.Count > 0) reason = string.Join("; ", new[] { reason }.Concat(_lavaNotes.Take(4)).Where(r => !string.IsNullOrEmpty(r)));
        Reason = reason;
        OnCancel(ctx);
        return status;
    }
}
