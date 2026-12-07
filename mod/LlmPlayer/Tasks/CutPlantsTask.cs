using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Observe;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>What cut_plants reports in the task's <c>result</c>.</summary>
public sealed record CutPlantsResult(int Cut, List<CaughtCritter> Caught, string? Stopped);

/// <summary>
/// cut_plants: make bait the vanilla way. Cuts the visible bait plants (<see cref="BaitPlants"/>: grass, jungle plants,
/// rubble piles; never solid blocks, herbs or mushrooms) in a rectangle a few at a time with <see cref="MineTask"/>
/// (the best pickaxe, from a stand within vanilla reach that a walk gets to without digging or building: plants on a
/// ledge only a dig reaches are skipped), and between batches catches every bait critter in sight with
/// <see cref="CatchTask"/> (by name, one at a time). Stops at <c>count</c> bait caught, when no plant is left and no
/// bait critter is in sight, or at <c>max_seconds</c>.
/// </summary>
public sealed class CutPlantsTask : IGameTask<GameCtx>, Inventory.IFullInventoryPolicy
{
    public const int Batch = 6, CatchSeconds = 15, CritterRadius = 25;

    /// <summary>Bait to catch and rectangle size per call (seen in play: 20 and 4000 tiles were too small for a real bait run).</summary>
    public const int MaxCount = 100, MaxArea = 12000;

    private readonly int _x1, _y1, _x2, _y2, _count, _maxTicks;
    private readonly Item? _net;
    private readonly HashSet<TilePoint> _tried = new();
    private readonly HashSet<int> _failed = new(); // critters a catch gave up on
    private readonly List<CaughtCritter> _caught = new();
    private IGameTask<GameCtx>? _sub;
    private int _cut, _ticks, _catching = -1;
    private string? _stopped;

    public string Name => "cut_plants";
    // Dug junk (Mud, Dirt…) never takes one of the last free slots (seen in play: the pack filled, 30 drops left lying).
    public bool IgnoreJunk => true;
    public bool PauseWhenFull => false;
    public string TaskName => Name;
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result => new CutPlantsResult(_cut, _caught, _stopped);

    public CutPlantsTask(int x1, int y1, int x2, int y2, Item? net, int count, float maxSeconds)
    {
        (_x1, _x2) = (Math.Min(x1, x2), Math.Max(x1, x2));
        (_y1, _y2) = (Math.Min(y1, y2), Math.Max(y1, y2));
        _net = net;
        _count = count;
        _maxTicks = (int)(maxSeconds * 60);
    }

    /// <summary>Visible bait plants in the rectangle not tried yet, nearest first.</summary>
    public static List<TilePoint> Plants(Player p, int x1, int y1, int x2, int y2, ICollection<TilePoint>? skip = null)
    {
        var (px, py) = StateReader.StandingTile(p);
        var list = new List<TilePoint>();
        for (int y = y1; y <= y2; y++)
        for (int x = x1; x <= x2; x++)
        {
            if (!WorldGen.InWorld(x, y)) continue;
            var t = Main.tile[x, y];
            if (!t.HasTile || BaitPlants.Of(t.TileType, t.TileFrameX, t.TileFrameY) == null) continue;
            var tp = new TilePoint(x, y);
            if (skip?.Contains(tp) == true || !Visibility.IsTileVisible(x, y) || NearHarvest(x, y)) continue;
            list.Add(tp);
        }
        return list.OrderBy(t => Math.Abs(t.X - px) + Math.Abs(t.Y - py)).ToList();
    }

    /// <summary>A mushroom, spore or herb within <see cref="BaitPlants.HarvestGap"/> tiles: the swing would cut it too.</summary>
    private static bool NearHarvest(int x, int y)
    {
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -BaitPlants.HarvestGap; dx <= BaitPlants.HarvestGap; dx++)
        {
            if (!WorldGen.InWorld(x + dx, y + dy)) continue;
            var t = Main.tile[x + dx, y + dy];
            if (t.HasTile && BaitPlants.IsHarvest(t.TileType, t.TileFrameX)) return true;
        }
        return false;
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (++_ticks > _maxTicks) return End(ctx, $"time is up ({_maxTicks / 60}s)");
        if (_sub != null)
        {
            var s = _sub.Tick(ctx);
            Progress = $"{_sub.Name}: {_sub.Progress} ({_cut} cut, {_caught.Count}/{_count} bait)";
            if (s == GameTaskStatus.Running) return s;
            if (_sub is CatchTask c && c.Result is CatchResult r)
            {
                _caught.AddRange(r.Caught);
                if (r.Caught.Count == 0) _failed.Add(_catching);
                if (r.Stopped?.StartsWith("inventory full") == true) return End(ctx, r.Stopped);
            }
            _sub = null;
            if (_caught.Count >= _count) return End(ctx, null);
        }

        // A bait critter in sight first: they hop off.
        if (_net != null && BaitCritter(p) is { } n)
        {
            _catching = n.whoAmI;
            _sub = new CatchTask(_net, null, 1, CatchSeconds) { OnlyId = n.whoAmI };
            return GameTaskStatus.Running;
        }
        var plants = Plants(p, _x1, _y1, _x2, _y2, _tried);
        if (plants.Count == 0) return End(ctx, "no bait plant left in sight in the area");
        var batch = MineTask.Validate(p, plants.Take(Batch), area: true, out _);
        foreach (var t in plants.Take(Batch)) _tried.Add(t);
        if (batch.Count == 0) return GameTaskStatus.Running; // those were protected / out of reach: try the next ones
        _cut += batch.Count;
        _sub = new MineTask(batch, Name, dryStands: true, walkOnly: true);
        return GameTaskStatus.Running;
    }

    /// <summary>The nearest visible bait critter (its catch is bait) the net can take and the pack has room for.</summary>
    private NPC? BaitCritter(Player p)
    {
        bool lavaproof = Terraria.ID.ItemID.Sets.LavaproofCatchingTool[_net!.type];
        var c = CatchTask.Catchable(p, lavaproof, _failed)
            .Where(c => c.Distance <= CritterRadius)
            .Where(c => Terraria.ID.ContentSamples.ItemsByType[Main.npc[c.Id].catchItem].bait > 0)
            .OrderBy(c => c.Distance).FirstOrDefault();
        return c.Name == null ? null : Main.npc[c.Id];
    }

    public void OnCancel(GameCtx ctx)
    {
        _sub?.OnCancel(ctx);
        _sub = null;
    }

    private GameTaskStatus End(GameCtx ctx, string? stopped)
    {
        OnCancel(ctx);
        _stopped = stopped;
        string what = _caught.Count == 0 ? "no bait" : string.Join(", ", _caught.GroupBy(c => c.Name).Select(g => $"{g.Count()} {g.Key}"));
        Reason = $"cut {_cut} plants, caught {what}" + (stopped != null ? $": {stopped}" : "");
        return _cut > 0 && stopped?.StartsWith("inventory full") != true ? GameTaskStatus.Succeeded : GameTaskStatus.Failed;
    }
}
