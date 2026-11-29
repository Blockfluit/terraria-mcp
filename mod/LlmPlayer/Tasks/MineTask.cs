using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using LlmPlayer.Safety;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>
/// Mine a list of tiles in the given order (<see cref="MiningOrder"/> for areas) with the best pickaxe, by walking
/// within reach and swinging at each one (<see cref="TileWorker"/>). Tiles that are already gone when their turn
/// comes are counted as done. Fails on the first tile it can't reach or break. A tile that becomes protected fails a
/// single-tile mine; an area mine (constructed with a <see cref="SkipReport"/>) skips it and goes on.
/// Progress: "mined 3/9" (+ "walking: N tiles remaining"). Validate with <see cref="Validate"/> before starting.
/// Area mines report <c>{mined, skipped, skippedReasons, skippedTiles}</c> as the task result.
/// </summary>
public sealed class MineTask : IGameTask<GameCtx>
{
    private readonly IReadOnlyList<TilePoint> _tiles;
    private readonly HashSet<TilePoint> _pending;
    private readonly HeldItemLease _lease = new();
    private readonly TileWorker _worker;
    private readonly SkipReport? _skips;
    private readonly Dictionary<TilePoint, ushort> _typeAtStart = new();
    private int _index = -1, _mined, _failsInARow;
    /// <summary>Area mines: dropped items that existed before the task (index → type); anything else is its own drop.</summary>
    private readonly Dictionary<int, int> _itemsAtStart = new();
    private PickUpTask? _sweep;
    private string? _sweepFor;
    private GameTaskStatus _sweepStatus;
    private int _sweptUp;
    /// <summary>Radius and time limit of the final sweep for drops (tiles, ticks).</summary>
    private const int SweepRadius = 12, SweepTicks = 10 * 60;
    private string? _lastFailure;
    private const int MaxFailsInARow = 5;

    /// <summary>"can't reach (x,y): goal_not_standable: …" → "unreachable"; else the reason's first clause.</summary>
    private static string ShortReason(string? reason) => reason switch
    {
        null => "failed",
        _ when reason.StartsWith("can't reach") || reason.StartsWith("couldn't get within reach") => "unreachable",
        _ when reason.Contains("didn't break") => "didn't break",
        _ => reason.Split(':')[0],
    };

    public string Name { get; }
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }

    public object? Result => _skips == null ? null : new
    {
        Mined = _mined,
        TorchesPlaced = _worker.TorchesPlaced,
        SweptUp = _sweptUp,
        Skipped = _skips.Count,
        SkippedReasons = _skips.ByReason,
        SkippedTiles = _skips.Examples,
    };

    /// <param name="skips">Area mode: tiles skipped by <see cref="Validate"/>; tiles that become protected are added.</param>
    /// <param name="torches">Light the walks between tiles with torches (<see cref="MoveToTask.Torches"/>).</param>
    private readonly bool _allowBed;

    public MineTask(IReadOnlyList<TilePoint> tiles, string name = "mine", SkipReport? skips = null, bool torches = false, bool allowBed = false)
    {
        _skips = skips;
        _allowBed = allowBed;
        _tiles = tiles;
        _pending = new HashSet<TilePoint>(tiles);
        foreach (var t in tiles)
            if (WorldGen.InWorld(t.X, t.Y) && Main.tile[t.X, t.Y].HasTile) _typeAtStart[t] = Main.tile[t.X, t.Y].TileType;
        Name = name;
        _worker = new TileWorker(name, HeldItemLease.BestPickaxe, "pickaxe", _lease) { Torches = torches, LavaGuard = true };
        Progress = $"mined 0/{tiles.Count}";
        if (skips != null)
            for (int i = 0; i < Main.maxItems; i++)
                if (Main.item[i].active) _itemsAtStart[i] = Main.item[i].type;
    }

    /// <summary>A dropped item the mining made (not lying there before the task started).</summary>
    private bool IsOwnDrop(int i) =>
        Main.item[i].active && !(_itemsAtStart.TryGetValue(i, out int type) && type == Main.item[i].type);

    public GameTaskStatus Tick(GameCtx ctx)
    {
        if (_sweep != null) return TickSweep(ctx);
        if (_index < 0) Next(ctx);
        while (_index < _tiles.Count)
        {
            var t = _tiles[_index];
            // Gone also when a different tile now sits there: walking to a stand spot can dig the tile out and put a
            // platform in its place (seen in game mining a vein beside a shaft: it then tried to mine its own platform).
            bool gone = !HasMinableTile(t.X, t.Y)
                        || (_typeAtStart.TryGetValue(t, out var type0) && Main.tile[t.X, t.Y].TileType != type0);
            if (!gone && Protection.IsProtected(t.X, t.Y) && !(_allowBed && Main.tile[t.X, t.Y].TileType == Terraria.ID.TileID.Beds))
            {
                if (_skips == null) return Finish(ctx, GameTaskStatus.Failed, $"{t} became protected; stopped");
                _skips.Add(t, "protected");
                _mined--; // Next counts the tile as done
                Next(ctx);
                continue;
            }

            var s = _worker.Tick(ctx, gone);
            if (s == GameTaskStatus.Running)
            {
                Progress = _worker.MoveProgress is { } mp ? $"mined {_index}/{_tiles.Count}, next {t} (walking: {mp})" : $"mined {_index}/{_tiles.Count}, next {t}";
                return GameTaskStatus.Running;
            }
            if (s == GameTaskStatus.Failed)
            {
                // An area mine skips a tile it can't reach or break and goes on (seen in game: one tile beside a
                // shaft with no floor to stand on failed the whole vein). Give up after several in a row.
                if (_skips == null) return Finish(ctx, GameTaskStatus.Failed, _worker.Reason);
                _skips.Add(t, ShortReason(_worker.Reason));
                _lastFailure = _worker.Reason;
                // A lava-risk skip is a decision, not a failure: it doesn't count toward giving up.
                bool lava = _worker.Reason?.StartsWith(TileWorker.LavaRiskReason) == true;
                if (!lava && ++_failsInARow >= MaxFailsInARow)
                    return StartSweep(ctx, GameTaskStatus.Failed, $"{MaxFailsInARow} tiles in a row failed; last: {_worker.Reason}");
                _mined--; // Next counts the tile as done
                Next(ctx);
                continue;
            }
            _failsInARow = 0;
            Next(ctx); // succeeded: tile gone; move on in the same tick
        }
        Progress = $"mined {_mined}/{_tiles.Count}";
        if (_skips != null && _mined == 0 && _lastFailure != null)
            return Finish(ctx, GameTaskStatus.Failed, $"nothing could be mined; last: {_lastFailure}");
        return StartSweep(ctx, GameTaskStatus.Succeeded, null);
    }

    /// <summary>
    /// Area mines end by collecting their own drops still lying around (pick_up_items limited to them, 12 tiles,
    /// 10 s): ore that fell into the pit the vein left wasn't grabbed while mining (engine scenario 50: 2-5 of 15
    /// Hellstone lay in the lava-filled hole; pick_up_items' grab stands reach them from the dry rim).
    /// </summary>
    private GameTaskStatus StartSweep(GameCtx ctx, GameTaskStatus status, string? reason)
    {
        if (_skips == null || !Enumerable.Range(0, Main.maxItems).Any(IsOwnDrop)) return Finish(ctx, status, reason);
        _worker.Cancel(ctx);
        _sweepStatus = status;
        _sweepFor = reason;
        _sweep = new PickUpTask(SweepRadius, SweepTicks, IsOwnDrop, Name);
        return GameTaskStatus.Running;
    }

    private GameTaskStatus TickSweep(GameCtx ctx)
    {
        var s = _sweep!.Tick(ctx);
        Progress = $"mined {_mined}/{_tiles.Count}, collecting drops: {_sweep.Progress}";
        if (s == GameTaskStatus.Running) return s;
        _sweptUp = SweptCount(_sweep.Progress);
        _sweep = null;
        return Finish(ctx, _sweepStatus, _sweepFor);
    }

    /// <summary>"picked up N, …" → N.</summary>
    private static int SweptCount(string? progress)
    {
        if (progress == null || !progress.StartsWith("picked up ")) return 0;
        var num = new string(progress.Substring(10).TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(num, out int n) ? n : 0;
    }

    public void OnCancel(GameCtx ctx)
    {
        _sweep?.OnCancel(ctx);
        _sweep = null;
        Cleanup(ctx);
    }

    private void Next(GameCtx ctx)
    {
        if (_index >= 0 && _index < _tiles.Count)
        {
            _pending.Remove(_tiles[_index]);
            _mined++;
        }
        _index++;
        if (_index < _tiles.Count) _worker.Begin(ctx, _tiles[_index], _pending);
    }

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string? reason)
    {
        Reason = reason;
        Cleanup(ctx);
        return status;
    }

    private void Cleanup(GameCtx ctx)
    {
        _worker.Cancel(ctx);
        _lease.Restore(ctx.Player);
    }

    /// <summary>Is there something a pickaxe can break at (x,y)? (A tile that isn't a tree/axe or hammer-only tile.)</summary>
    public static bool HasMinableTile(int x, int y)
    {
        if (!WorldGen.InWorld(x, y)) return false;
        var tile = Main.tile[x, y];
        return tile.HasTile && !Main.tileAxe[tile.TileType] && !Main.tileHammer[tile.TileType];
    }

    /// <summary>
    /// Check tiles before mining. Single tile (<paramref name="area"/> false): throws <see cref="CommandError"/> for the
    /// first offender: outside the world or air → bad_params; not visible → not_visible; protected (or holding up an
    /// object vanilla won't let break) → protected_tile; tree or hammer-only tile → bad_params; too hard for the best
    /// pickaxe (or no pickaxe) → missing_item with the pick power needed.
    /// Area: every such tile is skipped instead and recorded in <paramref name="skipped"/> with its reason ("air",
    /// "not visible", "protected", "locked" (holds up an object), "tree" / "hammer-only", "too hard (needs pick power N)").
    /// Outside the world and having no pickaxe at all still throw. Returns the tiles to mine, in the given order.
    /// </summary>
    public static List<TilePoint> Validate(Player p, IEnumerable<TilePoint> tiles, bool area, out SkipReport skipped, bool allowBed = false)
    {
        skipped = new SkipReport("air");
        var result = new List<TilePoint>();
        var grid = new GameTileGrid(p);
        int power = HeldItemLease.PickPower(p);
        if (area && power <= 0) throw new CommandError(ErrorCodes.MissingItem, "no pickaxe in inventory");
        foreach (var t in tiles)
        {
            if (!WorldGen.InWorld(t.X, t.Y, 10))
                throw new CommandError(ErrorCodes.BadParams, $"{t} is outside the world");
            if (!Visibility.IsTileVisible(t.X, t.Y))
            {
                if (area) { skipped.Add(t, "not visible"); continue; }
                throw new CommandError(ErrorCodes.NotVisible, $"{t} is not visible (unexplored or dark)");
            }

            var tile = Main.tile[t.X, t.Y];
            if (!tile.HasTile)
            {
                if (area) { skipped.Add(t, "air"); continue; }
                throw new CommandError(ErrorCodes.BadParams, $"nothing to mine at {t} (air)");
            }
            string name = TileClass.Name(tile.TileType);
            if (Protection.IsProtected(t.X, t.Y) && !(allowBed && tile.TileType == TileID.Beds))
            {
                if (area) { skipped.Add(t, "protected"); continue; }
                throw new CommandError(ErrorCodes.ProtectedTile, $"{t} ({name}) is protected (furniture, station, door, NPC house or near spawn)");
            }
            if (Main.tileAxe[tile.TileType] || Main.tileHammer[tile.TileType])
            {
                if (area) { skipped.Add(t, Main.tileAxe[tile.TileType] ? "tree" : "hammer-only"); continue; }
                throw new CommandError(ErrorCodes.BadParams,
                    Main.tileAxe[tile.TileType] ? $"{t} ({name}) needs an axe: use chop_tree x={t.X} y={t.Y}" : $"{t} ({name}) needs a hammer, not a pickaxe");
            }
            if (!WorldGen.CanKillTile(t.X, t.Y))
            {
                if (area) { skipped.Add(t, "locked (holds up an object)"); continue; }
                throw new CommandError(ErrorCodes.ProtectedTile, $"{t} ({name}) can't be broken right now (it holds up an object or is otherwise locked)");
            }
            int need = grid.Get(t.X, t.Y).PickPowerRequired;
            if (need > power)
            {
                string what = need == int.MaxValue ? "can't be mined with a pickaxe" : $"needs pick power {need}";
                if (area) { skipped.Add(t, need == int.MaxValue ? "unminable" : $"too hard ({what})"); continue; }
                string has = power > 0 ? $"best pickaxe has {power}" : "no pickaxe in inventory";
                throw new CommandError(ErrorCodes.MissingItem, $"{t} ({name}) {what} ({has})");
            }
            if (power <= 0) throw new CommandError(ErrorCodes.MissingItem, "no pickaxe in inventory");
            result.Add(t);
        }
        return result;
    }
}
