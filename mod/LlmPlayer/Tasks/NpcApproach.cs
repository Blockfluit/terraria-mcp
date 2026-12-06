using LlmPlayer.Control;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Npc;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// The walk of talk_to_npc and buy: get within vanilla talk range of a town NPC. Plans to the nearest reachable stand
/// from which the NPC is in range (<see cref="TalkStands"/>, through walls as vanilla allows) rather than to the NPC
/// itself, so an NPC inside a house the pathfinder can't enter is still talked to from outside. While the NPC wanders,
/// the stands are recomputed and the walk retargeted (<see cref="MoveToTask.Retarget"/>) every
/// <see cref="RetargetTicks"/> ticks. Fails when no known stand is in range, the walk fails (with a hint), the NPC is out
/// of sight, or it is still out of range after <see cref="MaxWalks"/> walks.
/// </summary>
internal sealed class NpcApproach
{
    public const int MaxWalks = 6, RetargetTicks = 60;

    private readonly int _npc, _rangeX, _rangeY, _jumpUp, _maxWalks;
    private readonly bool _dig;
    private readonly string _npcName, _taskName;
    private MoveToTask? _move;
    private int _walks, _sinceRetarget;
    private TilePoint _plannedFor;

    public string? Progress { get; private set; }
    /// <summary>The last failure was "no known spot to stand within range" (e.g. a flier hovering high over open ground).</summary>
    public bool NoStand { get; private set; }

    /// <param name="rangeX">Range half-widths in tiles around the player's centre (default: vanilla talk range;
    /// catch passes the Bug Net's reach).</param>
    /// <param name="jumpUp">Extra reach above the head, <paramref name="dig"/>: stands to dig out (<see cref="TalkStands.Find"/>).</param>
    /// <param name="maxWalks">Walks before giving up (default <see cref="MaxWalks"/>). Catch passes more: a Grasshopper
    /// hops off every time you arrive, so 6 walks ran out before the net was ever in reach.</param>
    public NpcApproach(NPC npc, string taskName, int rangeX = -1, int rangeY = -1, int jumpUp = 0, bool dig = false,
        int maxWalks = MaxWalks)
    {
        _maxWalks = maxWalks;
        _jumpUp = jumpUp;
        _dig = dig;
        _npc = npc.whoAmI;
        _rangeX = rangeX > 0 ? rangeX : Player.tileRangeX;
        _rangeY = rangeY > 0 ? rangeY : Player.tileRangeY;
        _npcName = npc.GivenOrTypeName;
        _taskName = taskName;
    }

    public static bool InRange(Player p, NPC npc) =>
        NpcMath.InTalkRange(p.position.X, p.position.Y, p.width, p.height, Player.tileRangeX, Player.tileRangeY,
            (int)npc.position.X, (int)npc.position.Y, npc.width, npc.height);

    /// <summary>Is the NPC within this approach's range (talk range unless given)?</summary>
    public bool InReach(Player p, NPC npc) =>
        NpcMath.InReach(p.position.X, p.position.Y, p.width, p.height, _rangeX, _rangeY, _jumpUp,
            (int)npc.position.X, (int)npc.position.Y, npc.width, npc.height);

    /// <summary>One tick of walking (call only while out of range). Running, or Failed with <paramref name="reason"/>;
    /// Succeeded means a walk ended at a stand: check the range again next tick.</summary>
    public GameTaskStatus Tick(GameCtx ctx, out string? reason)
    {
        reason = null;
        var npc = Main.npc[_npc];
        if (!Visibility.IsEntityVisible(npc))
        {
            reason = $"{_npcName} is no longer visible";
            return GameTaskStatus.Failed;
        }
        var (nx, ny) = EntityReader.TileOf(npc);
        var npcTile = new TilePoint(nx, ny);

        if (_move == null)
        {
            if (_walks >= _maxWalks)
            {
                reason = $"could not get within talk range of {_npcName} (it keeps moving)";
                return GameTaskStatus.Failed;
            }
            var stands = Stands(ctx, npc);
            if (stands.Count == 0)
            {
                NoStand = true;
                reason = $"no known spot to stand within range of {_npcName} at {npcTile} (range: {_rangeX} tiles across, " +
                         $"{_rangeY} up/down from your centre): explore around it, wait for it to come outside, or build a platform nearby";
                return GameTaskStatus.Failed;
            }
            _walks++;
            _move = new MoveToTask(npcTile, tolerance: 0, name: _taskName) { GoalSet = stands };
            _plannedFor = npcTile;
            _sinceRetarget = 0;
        }
        else if (++_sinceRetarget >= RetargetTicks && Chebyshev(npcTile, _plannedFor) > 1)
        {
            var stands = Stands(ctx, npc);
            if (stands.Count > 0)
            {
                _move.Retarget(npcTile, stands);
                _plannedFor = npcTile;
            }
            _sinceRetarget = 0;
        }

        var s = _move.Tick(ctx);
        Progress = $"walking to {_npcName}" + (_move.Progress is { } mp ? $": {mp}" : "");
        if (s == GameTaskStatus.Running) return GameTaskStatus.Running;
        var why = _move.Reason;
        _move = null; // finished cleanly on its own
        ControlState.Pending = default;
        if (s == GameTaskStatus.Succeeded) return GameTaskStatus.Succeeded;
        reason = $"no reachable spot within talk range of {_npcName} at {npcTile} ({why ?? "walk failed"}). " +
                 "Talking works through walls, but every stand within range is cut off: if it is shut in its house, wait for it " +
                 "to come outside (town NPCs wander by day), or open a way (door, platforms/blocks to stand on within " +
                 $"{Player.tileRangeX} tiles across and {Player.tileRangeY} up/down of it)";
        return GameTaskStatus.Failed;
    }

    public void Cancel(GameCtx ctx)
    {
        _move?.OnCancel(ctx);
        _move = null;
    }

    /// <summary>Stands well inside talk range (one tile of margin, so a wandering NPC is still in range on arrival) when
    /// there are any, else every stand in range. Without the margin, walks kept ending on the range's edge just as a
    /// Merchant in the open stepped out of it ("keeps moving" after 6 walks, engine scenario 83-town-sell).</summary>
    private HashSet<TilePoint> Stands(GameCtx ctx, NPC npc)
    {
        int x = (int)npc.position.X, y = (int)npc.position.Y, rx = _rangeX, ry = _rangeY;
        // Not for catch (dig): a 1-tile margin of the net's 2-tile reach left only stands in the pocket's water that the
        // walk can't dig to, while a ledge 2 tiles off was reachable (engine scenario 83-catch-grubby-shaft-pocket).
        var inner = _dig ? new HashSet<TilePoint>() : TalkStands.Find(ctx.Grid, x, y, npc.width, npc.height, rx - 1, ry - 1, _jumpUp);
        return inner.Count > 0 ? inner : TalkStands.Find(ctx.Grid, x, y, npc.width, npc.height, rx, ry, _jumpUp, _dig);
    }

    private static int Chebyshev(TilePoint a, TilePoint b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}
