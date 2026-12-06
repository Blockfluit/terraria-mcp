using LlmPlayer.Control;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Npc;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>One critter caught: its item and bait power (0 = not bait).</summary>
public sealed record CaughtCritter(string Name, int BaitPower);

/// <summary>What catch reports in the task's <c>result</c>.</summary>
public sealed record CatchResult(string Net, List<CaughtCritter> Caught, int Swings, string? Stopped);

/// <summary>
/// Catch critters with a net (any item in vanilla's <c>ItemID.Sets.CatchingTool</c>), the way a player does: pick the
/// nearest visible critter (vanilla <c>npc.catchItem &gt; 0</c>, never a town NPC; optionally by name), walk within
/// the net's reach of it (<see cref="NpcApproach"/> with <see cref="Reach"/>, retargeting as it moves), then hold the
/// net, aim at the critter every tick and swing (press, release, press: nets don't auto-swing). Vanilla's
/// <c>ItemCheck_CatchCritters</c> catches whatever the swing's hitbox touches. A critter that dodges
/// <see cref="MaxSwingsPerCritter"/> swings, or that can't be reached, is skipped for the next one. Lava critters need a
/// lava-proof net (vanilla burns you otherwise) and are skipped without one.
/// </summary>
public sealed class CatchTask : IGameTask<GameCtx>
{
    public const int Reach = 2, JumpReach = 4, MaxSwingsPerCritter = 8, MaxNearTicks = 600, MaxCount = 20, PickupGraceTicks = 30;

    private readonly string? _query;
    private readonly int _count, _maxTicks, _netType;
    private readonly bool _lavaproof;
    private readonly string _netName;
    private readonly HeldItemLease _lease = new();
    private readonly HashSet<int> _skip = new();
    private readonly Dictionary<int, int> _retryAt = new(); // fliers out of reach for now (whoAmI -> tick to try again)
    private readonly List<CaughtCritter> _caught = new();
    private NpcApproach? _approach;
    private int _lostSight, _target = -1, _targetType, _catchType, _catchBefore, _goneTicks, _swingsOnTarget, _nearTicks, _swings, _ticks;
    private bool _pressed, _wasSwinging, _jumpHeld;
    private string? _stopped, _lastSkip, _noRoom;

    public string Name => "catch";
    /// <summary>Catch only this NPC (cut_plants: the bait critter it saw), -1 = any.</summary>
    public int OnlyId { get; init; } = -1;
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result => new CatchResult(_netName, _caught, _swings, _stopped);

    public CatchTask(Item net, string? query, int count, float maxSeconds)
    {
        _netType = net.type;
        _netName = net.Name;
        _lavaproof = ItemID.Sets.LavaproofCatchingTool[net.type];
        _query = query;
        _count = count;
        _maxTicks = (int)(maxSeconds * 60);
    }

    /// <summary>The net to use: a lava-proof one first, else any catching tool in slots 0-57; -1 if none.</summary>
    public static int NetSlot(Player p)
    {
        int best = -1;
        for (int i = 0; i < 58; i++)
        {
            var it = p.inventory[i];
            if (it.IsAir || !ItemID.Sets.CatchingTool[it.type]) continue;
            if (best < 0 || (ItemID.Sets.LavaproofCatchingTool[it.type] && !ItemID.Sets.LavaproofCatchingTool[p.inventory[best].type])) best = i;
        }
        return best;
    }

    /// <summary>Visible critters this net can catch (vanilla catchItem &gt; 0, not town NPCs), for picking by name.</summary>
    public static List<NpcCandidate> Catchable(Player p, bool lavaproof, ICollection<int>? skip = null)
    {
        var (px, py) = StateReader.StandingTile(p);
        var list = new List<NpcCandidate>();
        foreach (var n in Main.npc)
        {
            if (!n.active || n.catchItem <= 0 || n.townNPC || (skip?.Contains(n.whoAmI) ?? false)) continue;
            if (!lavaproof && ItemID.Sets.IsLavaBait[n.catchItem]) continue;
            if (!Visibility.IsEntityVisible(n)) continue;
            var (x, y) = EntityReader.TileOf(n);
            list.Add(new NpcCandidate(n.whoAmI, n.TypeName, n.TypeName, Math.Sqrt((double)(x - px) * (x - px) + (double)(y - py) * (y - py))));
        }
        return list;
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (++_ticks > _maxTicks) return End(ctx, $"time is up ({_maxTicks / 60}s)");

        if (_target >= 0)
        {
            var t = Main.npc[_target];
            if (!t.active || t.type != _targetType)
            {
                // CatchNPC drops the item on the player (picked up a tick later): count it once it is in the inventory.
                if (Count(p, _catchType) > _catchBefore)
                {
                    var it = new Item(_catchType);
                    _caught.Add(new CaughtCritter(it.Name, it.bait));
                    DropTarget(ctx);
                    if (_caught.Count >= _count) return End(ctx, null);
                }
                else if (++_goneTicks > PickupGraceTicks) DropTarget(ctx); // gone some other way (despawned, inventory full)
                else
                {
                    ControlState.Pending = default;
                    return GameTaskStatus.Running;
                }
            }
        }

        foreach (var id in _retryAt.Where(kv => kv.Value <= _ticks).Select(kv => kv.Key).ToList())
        {
            _retryAt.Remove(id);
            _skip.Remove(id);
        }
        if (_target < 0 && !PickTarget(p) && _retryAt.Keys.Any(id => Visibility.IsEntityVisible(Main.npc[id])))
        {
            Progress = "waiting for a flier to come within reach";
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        if (_target < 0 && _noRoom != null && (_query == null || NpcNames.Match(Catchable(p, _lavaproof), _query) >= 0))
            return End(ctx, $"inventory full: can't catch the {_noRoom} (free a slot, then catch again)");
        if (_target < 0)
            return End(ctx, (_query == null ? "no visible critter to catch" : $"no visible '{_query.Trim()}' to catch (visible: {NpcNames.List(Catchable(p, _lavaproof))})")
                            + (_skip.Count > 0 ? $"; skipped {_skip.Count} out of reach or dodging" + (_lastSkip != null ? $" (last: {_lastSkip})" : "") : "")
                            + (_lostSight > 0 ? $"; lost sight of a target {_lostSight} times" : ""));

        var npc = Main.npc[_target];
        if (!Visibility.IsEntityVisible(npc))
        {
            // Out of sight (it moved off or behind blocks): take the nearest visible one of the kind instead; this one
            // stays a candidate once it is seen again.
            _lostSight++;
            DropTarget(ctx);
            return GameTaskStatus.Running;
        }
        if (!_approach!.InReach(p, npc))
        {
            _pressed = false;
            var s = _approach.Tick(ctx, out var why);
            Progress = _approach.Progress;
            if (s == GameTaskStatus.Failed)
            {
                _lastSkip = why;
                // A Butterfly hovering high over open ground comes back down: try it again in 2 s, not never.
                if (_approach.NoStand && npc.noGravity) _retryAt[_target] = _ticks + 120;
                Skip(ctx); // can't reach this one: try the next
            }
            return GameTaskStatus.Running;
        }

        _approach.Cancel(ctx);
        int slot = Array.FindIndex(p.inventory, 0, 58, it => it.type == _netType);
        if (slot < 0) return End(ctx, $"{_netName} is no longer in the inventory");
        if (!_lease.HoldNow(p, slot))
        {
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        bool swinging = p.itemAnimation > 0;
        if (_wasSwinging && !swinging && ++_swingsOnTarget >= MaxSwingsPerCritter && npc.active)
        {
            _lastSkip = $"{npc.TypeName} dodged {MaxSwingsPerCritter} swings";
            Skip(ctx); // try the next one
            return GameTaskStatus.Running;
        }
        _wasSwinging = swinging;
        bool inSwing = NpcMath.InTalkRange(p.position.X, p.position.Y, p.width, p.height, Reach, Reach,
            (int)npc.position.X, (int)npc.position.Y, npc.width, npc.height);
        if (!inSwing && ++_nearTicks > MaxNearTicks)
        {
            _lastSkip = $"{npc.TypeName} stayed out of the net's reach";
            Skip(ctx);
            return GameTaskStatus.Running;
        }
        // A flier above the head: jump (release on landing, vanilla needs a fresh press per jump) and swing once in reach.
        bool jump = !inSwing && npc.position.Y + npc.height < p.position.Y && !(p.velocity.Y == 0 && _jumpHeld);
        _jumpHeld = jump;
        bool press = inSwing && !swinging && !_pressed; // release a tick between swings: a net doesn't auto-swing
        _pressed = press;
        if (press) _swings++;
        var (cx, cy) = ((int)(npc.Center.X / 16f), (int)(npc.Center.Y / 16f));
        ControlState.Pending = default(ControlIntent) with { UseItem = press, Jump = jump, CursorTile = new TilePoint(cx, cy) };
        Progress = $"swinging at {npc.TypeName} ({_caught.Count}/{_count} caught)";
        return GameTaskStatus.Running;
    }

    private bool PickTarget(Player p)
    {
        // A full pack: vanilla drops the catch on the ground where it can't be picked up, so don't swing at all.
        var cands = Catchable(p, _lavaproof, _skip);
        var full = cands.Where(c => !Fits(p, Main.npc[c.Id].catchItem)).ToList();
        _noRoom = full.Count > 0 ? full[0].Name : null;
        cands = cands.Except(full).Where(c => OnlyId < 0 || c.Id == OnlyId).ToList();
        int id = _query != null ? NpcNames.Match(cands, _query) : cands.OrderBy(c => c.Distance).Select(c => c.Id).DefaultIfEmpty(-1).First();
        if (id < 0) return false;
        var n = Main.npc[id];
        _target = id;
        _targetType = n.type;
        _catchType = n.catchItem;
        _catchBefore = Count(p, _catchType);
        _goneTicks = _swingsOnTarget = _nearTicks = 0;
        // Under a flier: jump to it. dig: a critter in a pocket under a 1-wide shaft is reached by digging down beside it.
        _approach = new NpcApproach(n, Name, Reach, Reach, JumpReach, dig: true, maxWalks: 30);
        return true;
    }

    /// <summary>Would a caught critter of this item type fit in the inventory?</summary>
    public static bool Fits(Player p, int itemType) => p.ItemSpace(new Item(itemType)).CanTakeItem;

    private void Skip(GameCtx ctx)
    {
        _skip.Add(_target);
        DropTarget(ctx);
    }

    private void DropTarget(GameCtx ctx)
    {
        _approach?.Cancel(ctx);
        _approach = null;
        _target = -1;
        _wasSwinging = _pressed = false;
        ControlState.Pending = default;
    }

    private static int Count(Player p, int type)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (p.inventory[i].type == type) n += p.inventory[i].stack;
        return n;
    }

    public void OnCancel(GameCtx ctx)
    {
        _approach?.Cancel(ctx);
        ControlState.Pending = default;
        _lease.Restore(ctx.Player);
    }

    private GameTaskStatus End(GameCtx ctx, string? stopped)
    {
        OnCancel(ctx);
        _stopped = stopped;
        int n = _caught.Count;
        string what = n == 0 ? "nothing" : string.Join(", ", _caught.GroupBy(c => c.Name).Select(g => $"{g.Count()} {g.Key}"));
        Reason = stopped == null ? $"caught {what}" : $"caught {what}: {stopped}";
        return n > 0 ? GameTaskStatus.Succeeded : GameTaskStatus.Failed;
    }
}
