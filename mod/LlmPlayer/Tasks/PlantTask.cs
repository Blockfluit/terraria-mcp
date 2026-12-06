using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Observe;
using LlmPlayer.Core.Tasks;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// plant: grass seeds (e.g. Jungle Grass Seeds) on every chosen exposed soil tile of an area (herb seeds: the empty
/// tile above each Planter Box / Clay Pot), one
/// <see cref="PlaceTask"/> per spot (walks within reach, aims at the soil, vanilla turns it into grass). The spots
/// (visible soil touching air, thinned to <c>spacing</c>, nearest-first chain) are picked by the command from what the
/// player sees (<see cref="GrassSeeds.Spots"/>). A spot that can't be reached or planted is skipped and reported; the
/// task stops when the seeds run out.
/// </summary>
public sealed class PlantTask : IGameTask<GameCtx>
{
    /// <summary>Give up after this many failed spots in a row (unreachable side of the area).</summary>
    public const int MaxFailsInARow = 6;

    private readonly int _itemType;
    private readonly string _itemName;
    private readonly Queue<(TilePoint Spot, TilePoint Stand)> _spots;
    private readonly int _total;
    private PlaceTask? _cur;
    private TilePoint _curSpot;
    private int _planted, _failsInARow;
    private readonly List<string> _skipped = new();

    public string Name => "plant";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result => new { Planted = _planted, Spots = _total, Skipped = _skipped.Count, SkippedDetail = _skipped.Take(8).ToList(), SeedsLeft = SeedsLeft(Main.LocalPlayer) };

    public PlantTask(Player p, int slot, IEnumerable<(TilePoint Spot, TilePoint Stand)> spots)
    {
        _itemType = p.inventory[slot].type;
        _itemName = p.inventory[slot].Name;
        _spots = new Queue<(TilePoint, TilePoint)>(spots);
        _total = _spots.Count;
    }

    private int SeedsLeft(Player p)
    {
        int n = 0;
        for (int i = 0; i < 58; i++) if (p.inventory[i].type == _itemType && !p.inventory[i].IsAir) n += p.inventory[i].stack;
        return n;
    }

    private int SlotOf(Player p)
    {
        for (int i = 0; i < 58; i++) if (p.inventory[i].type == _itemType && !p.inventory[i].IsAir) return i;
        return -1;
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (_cur != null)
        {
            var st = _cur.Tick(ctx);
            if (st == GameTaskStatus.Running)
            {
                Progress = $"{_planted}/{_total} planted, at {_curSpot}: {_cur.Progress}";
                return GameTaskStatus.Running;
            }
            if (st == GameTaskStatus.Succeeded) { _planted++; _failsInARow = 0; }
            else { _skipped.Add($"{_curSpot}: {_cur.Reason}"); _failsInARow++; }
            _cur = null;
            if (_failsInARow >= MaxFailsInARow)
                return Done(_planted > 0 ? GameTaskStatus.Succeeded : GameTaskStatus.Failed,
                    $"stopped after {MaxFailsInARow} spots in a row failed (last: {_skipped[^1]})");
        }

        while (_spots.Count > 0)
        {
            var (s, stand) = _spots.Dequeue();
            var t = Main.tile[s.X, s.Y];
            int slot = SlotOf(p);
            if (slot < 0) return Done(_planted > 0 ? GameTaskStatus.Succeeded : GameTaskStatus.Failed, $"out of {_itemName}");
            int createTile = p.inventory[slot].createTile;
            if (t.HasTile && t.TileType == createTile) continue; // grass already (spread meanwhile)
            if (createTile == Terraria.ID.TileID.ImmatureHerbs ? t.HasTile : !t.HasTile || t.TileType != GrassSeeds.SoilFor(createTile)) continue;
            _curSpot = s;
            _cur = new PlaceTask(p, slot, s, stand);
            Progress = $"{_planted}/{_total} planted, next {s}";
            return GameTaskStatus.Running;
        }
        return Done(_planted > 0 || _total == 0 ? GameTaskStatus.Succeeded : GameTaskStatus.Failed, null);
    }

    private GameTaskStatus Done(GameTaskStatus st, string? why)
    {
        Reason = $"planted {_itemName} on {_planted} of {_total} spots" + (_skipped.Count > 0 ? $", {_skipped.Count} skipped" : "")
                 + (why != null ? $"; {why}" : "") + $"; {SeedsLeft(Main.LocalPlayer)} left";
        return st;
    }

    public void OnCancel(GameCtx ctx)
    {
        _cur?.OnCancel(ctx);
        _cur = null;
    }
}
