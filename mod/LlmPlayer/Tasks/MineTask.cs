using LlmPlayer.Control;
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
    private readonly List<TilePoint> _tiles;
    /// <summary>Area mines: tiles skipped as "not visible" at the start. Digging lights and reveals the rock behind
    /// (seen in the engine: an 8x24 block of mud beside a lit cave had 40 of 192 tiles visible), so they are checked
    /// again when the list runs out and mined if they came into view (fair vision: only what the player now sees).</summary>
    private readonly List<TilePoint> _deferred;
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
        // Tiles left because no cold stand reaches them: what gets them (the LLM decides: potion, accessory, blocks).
        Hint = _skips.ByReason.ContainsKey(HotRisk.Reason)
            ? $"\"{HotRisk.Reason}\" tiles: every stand in reach touches a burning block (Hellstone / Meteorite, Burning 30 life/s): {HotRisk.Remedy}"
            : _skips.ByReason.ContainsKey(TileWorker.LavaEndingPrefix)
                ? $"\"{TileWorker.LavaEndingPrefix}\" tiles: the Obsidian Skin buff had too little time left for work in the lava (the player is taken out of the lava at {LavaDive.LeaveTicks / 60} s left): drink another potion and run it again"
            : _skips.ByReason.ContainsKey(TileWorker.LavaRiskReason)
                ? $"\"{TileWorker.LavaRiskReason}\" tiles: no stand in reach is out of the lava's way and off the burning blocks: an Obsidian Skin Potion (lava and fire-block immunity) gets them, or mine from blocks placed above / beside"
                : null,
    };

    /// <param name="skips">Area mode: tiles skipped by <see cref="Validate"/>; tiles that become protected are added.</param>
    /// <param name="torches">Light the walks between tiles with torches (<see cref="MoveToTask.Torches"/>).</param>
    /// <param name="notVisible">Area mode: tiles <see cref="Validate"/> skipped as not visible (retried later).</param>
    /// <param name="dryStands">The LLM's mine / mine_vein / mine_area: never work from a stand over lava
    /// (<see cref="TileWorker.DryStands"/>) and never end over lava (steps back to a dry stand first). Off for the
    /// sub-mines of other tasks (a bridge built over lava clears its way standing on the bridge).</param>
    private readonly bool _allowBed, _allowStation, _dryStands;

    public MineTask(IReadOnlyList<TilePoint> tiles, string name = "mine", SkipReport? skips = null, bool torches = false,
        bool allowBed = false, IReadOnlyList<TilePoint>? notVisible = null, bool allowStation = false, bool dryStands = false,
        bool noWalk = false, IReadOnlyList<Core.Nav.TileRect>? noBuildZones = null, bool walkOnly = false)
    {
        _dryStands = dryStands;
        _skips = skips;
        _allowBed = allowBed;
        _allowStation = allowStation;
        _tiles = tiles.ToList();
        _deferred = notVisible?.ToList() ?? new List<TilePoint>();
        _pending = new HashSet<TilePoint>(tiles);
        foreach (var t in tiles)
            if (WorldGen.InWorld(t.X, t.Y) && Main.tile[t.X, t.Y].HasTile) _typeAtStart[t] = Main.tile[t.X, t.Y].TileType;
        Name = name;
        _worker = new TileWorker(name, HeldItemLease.BestPickaxe, "pickaxe", _lease) { Torches = torches, LavaGuard = true, DryStands = dryStands, NoWalk = noWalk, WalkOnly = walkOnly, FallGuard = !noWalk, NoBuildZones = noBuildZones };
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
        if (_retreat != null) return TickRetreat(ctx);
        if (_settle != null) return TickSettle(ctx);
        if (_sweep != null) return TickSweep(ctx);
        if (_index < 0) Next(ctx);
        while (_index < _tiles.Count)
        {
            var t = _tiles[_index];
            // Gone also when a different tile now sits there: walking to a stand spot can dig the tile out and put a
            // platform in its place (seen in game mining a vein beside a shaft: it then tried to mine its own platform).
            // A first hit on grass/moss turns it into its soil (TileDegrade): keep mining that instead of calling it gone.
            if (HasMinableTile(t.X, t.Y) && _typeAtStart.TryGetValue(t, out var typeWas)
                && TileDegrade.IsDegraded(typeWas, Main.tile[t.X, t.Y].TileType, SoilOf))
                _typeAtStart[t] = Main.tile[t.X, t.Y].TileType;
            bool gone = !HasMinableTile(t.X, t.Y)
                        || (_typeAtStart.TryGetValue(t, out var type0) && Main.tile[t.X, t.Y].TileType != type0);
            if (!gone && Protection.IsProtected(t.X, t.Y) && !Exempt(t.X, t.Y, _allowBed, _allowStation))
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
                bool lava = _worker.Reason?.StartsWith(TileWorker.LavaRiskReason) == true
                            || _worker.Reason?.StartsWith(TileWorker.LavaEndingPrefix) == true
                            || _worker.Reason?.StartsWith(HotRisk.Reason + ":") == true; // no cold stand: also a decision
                if (!lava && ++_failsInARow >= MaxFailsInARow)
                    return StartSweep(ctx, GameTaskStatus.Failed, $"{MaxFailsInARow} tiles in a row failed; last: {_worker.Reason}");
                _mined--; // Next counts the tile as done
                Next(ctx);
                continue;
            }
            _failsInARow = 0;
            var region = _worker.LastLavaRegion;
            Next(ctx); // succeeded: tile gone; move on in the same tick
            // (Not after the last tile: its drops would sink into the lava meanwhile, and the sweep's and the step back's
            // walks plan against the live lava anyway; engine scenario 51 lost its only Obsidian that way.)
            if (_dryStands && !ctx.Player.lavaImmune && region is { Count: > 1 } && _index < _tiles.Count
                && LavaRisk.FloodsAFloor(ctx.Grid, region))
            {
                // Lava got loose: let it come to rest before the next walk is planned. A walk planned right away saw
                // the hole still dry and stepped into it as the lava flowed in (engine scenario 86: the shore's floor
                // tiles beside a pool, one 72-damage touch in 4 of 10 runs).
                _settle = region;
                _settleTicks = _settleStill = 0;
                _settleSum = -1;
                Progress = $"mined {_index}/{_tiles.Count}, waiting for the lava to settle";
                ControlState.Pending = default;
                return GameTaskStatus.Running;
            }
        }
        if (TakeNowVisible(ctx.Player) > 0)
        {
            _worker.Begin(ctx, _tiles[_index], _pending);
            Progress = $"mined {_index}/{_tiles.Count}";
            return GameTaskStatus.Running;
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
        _retreat?.OnCancel(ctx);
        _retreat = null;
        _sweep?.OnCancel(ctx);
        _sweep = null;
        Cleanup(ctx);
    }

    /// <summary>Move deferred tiles that are visible now into the list (validated like the rest, nearest-top first);
    /// ones now skipped for another reason change their skip reason. Returns how many were appended.</summary>
    private int TakeNowVisible(Player p)
    {
        if (_skips == null || _deferred.Count == 0) return 0;
        var visible = _deferred.Where(t => Visibility.IsTileVisible(t.X, t.Y)).ToList();
        if (visible.Count == 0) return 0;
        foreach (var t in visible)
        {
            _deferred.Remove(t);
            _skips.Remove(t, "not visible");
        }
        var (px, py) = StateReader.StandingTile(p);
        var ordered = MiningOrder.Order(visible, new TilePoint(px, py));
        List<TilePoint> ok;
        SkipReport again;
        try { ok = Validate(p, ordered, area: true, out again, _allowBed, allowStation: _allowStation); }
        catch (CommandError) { return 0; } // no pickaxe any more: leave them skipped
        foreach (var t in ordered.Except(ok))
        {
            // The reason it is skipped now ("air" when a walk dug it, "protected", "too hard", ...).
            string reason = "air";
            try { Validate(p, new[] { t }, area: true, out var one, _allowBed, allowStation: _allowStation); reason = one.ByReason.Keys.FirstOrDefault() ?? reason; }
            catch (CommandError) { }
            _skips.Add(t, reason);
        }
        foreach (var t in ok)
        {
            _tiles.Add(t);
            _pending.Add(t);
            if (Main.tile[t.X, t.Y].HasTile) _typeAtStart[t] = Main.tile[t.X, t.Y].TileType;
        }
        return ok.Count;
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
        // Never end over lava: a mine (or the sweep after it) that left the player on a platform over a pool or at the
        // edge of a pit with lava in it steps back to the nearest dry stand first (seen in the engine test "Underworld
        // end to end": the task ended on a platform's edge over the just-mined crust and the player dropped into the
        // pool before the next command came).
        if (!_retreated && StartRetreat(ctx, status, reason)) return GameTaskStatus.Running;
        Reason = reason;
        Cleanup(ctx);
        return status;
    }

    private IReadOnlySet<TilePoint>? _settle;
    private int _settleTicks, _settleStill;
    private long _settleSum;
    /// <summary>Lava counts as settled after this many ticks with no change in its flow region (capped by
    /// <see cref="SettleMaxTicks"/>).</summary>
    private const int SettleStillTicks = 30, SettleMaxTicks = 5 * 60;

    /// <summary>Stand still until the liquid in the last tile's flow region stops changing.</summary>
    private GameTaskStatus TickSettle(GameCtx ctx)
    {
        ControlState.Pending = default;
        long sum = 0;
        foreach (var c in _settle!)
            if (WorldGen.InWorld(c.X, c.Y)) sum += Main.tile[c.X, c.Y].LiquidAmount;
        _settleStill = sum == _settleSum ? _settleStill + 1 : 0;
        _settleSum = sum;
        if (++_settleTicks >= SettleMaxTicks || _settleStill >= SettleStillTicks) _settle = null;
        return GameTaskStatus.Running;
    }

    private MoveToTask? _retreat;
    private bool _retreated;
    private GameTaskStatus _retreatStatus;
    private string? _retreatFor;
    /// <summary>Time limit of the step back from lava (ticks).</summary>
    private const int RetreatTicks = 8 * 60;
    private int _retreatTicks;

    private bool StartRetreat(GameCtx ctx, GameTaskStatus status, string? reason)
    {
        _retreated = true;
        var p = ctx.Player;
        if (!_dryStands || p.lavaImmune || p.dead) return false;
        var grid = ctx.Grid;
        var k = Core.Nav.NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        var here = Core.Nav.NavMath.StandingTile(k, grid);
        if (!LavaRisk.UnsafeStand(grid, here)) return false;
        if (LavaRisk.NearestSafeStand(grid, here) is not { } safe) return false;
        _worker.Cancel(ctx);
        _retreatStatus = status;
        _retreatFor = reason;
        _retreatTicks = 0;
        _retreat = new MoveToTask(safe, allowDig: false, allowBuild: false, tolerance: 0, name: Name);
        Progress = $"mined {_mined}/{_tiles.Count}, stepping back from lava to {safe}";
        return true;
    }

    private GameTaskStatus TickRetreat(GameCtx ctx)
    {
        var s = ++_retreatTicks > RetreatTicks ? GameTaskStatus.Failed : _retreat!.Tick(ctx);
        if (s == GameTaskStatus.Running) return s;
        if (s == GameTaskStatus.Failed) _retreat!.OnCancel(ctx);
        _retreat = null;
        return Finish(ctx, _retreatStatus, _retreatFor);
    }

    private void Cleanup(GameCtx ctx)
    {
        _worker.Cancel(ctx);
        _lease.Restore(ctx.Player);
    }

    /// <summary>Grass and moss types → the soil a pickaxe hit turns them into (<see cref="TileDegrade"/>).</summary>
    private static readonly Dictionary<int, int> SoilOf = new()
    {
        [Terraria.ID.TileID.Grass] = Terraria.ID.TileID.Dirt,
        [Terraria.ID.TileID.CorruptGrass] = Terraria.ID.TileID.Dirt,
        [Terraria.ID.TileID.CrimsonGrass] = Terraria.ID.TileID.Dirt,
        [Terraria.ID.TileID.HallowedGrass] = Terraria.ID.TileID.Dirt,
        [Terraria.ID.TileID.JungleGrass] = Terraria.ID.TileID.Mud,
        [Terraria.ID.TileID.MushroomGrass] = Terraria.ID.TileID.Mud,
        [Terraria.ID.TileID.CorruptJungleGrass] = Terraria.ID.TileID.Mud,
        [Terraria.ID.TileID.CrimsonJungleGrass] = Terraria.ID.TileID.Mud,
        [Terraria.ID.TileID.AshGrass] = Terraria.ID.TileID.Ash,
        [Terraria.ID.TileID.GreenMoss] = Terraria.ID.TileID.Stone,
        [Terraria.ID.TileID.BrownMoss] = Terraria.ID.TileID.Stone,
        [Terraria.ID.TileID.RedMoss] = Terraria.ID.TileID.Stone,
        [Terraria.ID.TileID.BlueMoss] = Terraria.ID.TileID.Stone,
        [Terraria.ID.TileID.PurpleMoss] = Terraria.ID.TileID.Stone,
        [Terraria.ID.TileID.LavaMoss] = Terraria.ID.TileID.Stone,
        [Terraria.ID.TileID.KryptonMoss] = Terraria.ID.TileID.Stone,
        [Terraria.ID.TileID.XenonMoss] = Terraria.ID.TileID.Stone,
        [Terraria.ID.TileID.ArgonMoss] = Terraria.ID.TileID.Stone,
        [Terraria.ID.TileID.VioletMoss] = Terraria.ID.TileID.Stone,
        [Terraria.ID.TileID.RainbowMoss] = Terraria.ID.TileID.Stone,
    };

    /// <summary>The LLM's opt-ins (<see cref="MineOptIn"/>): a Bed with allow_bed, a station with allow_station.</summary>
    private static bool Exempt(int x, int y, bool allowBed, bool allowStation)
    {
        if (!allowBed && !allowStation) return false;
        var tile = Main.tile[x, y];
        int type = tile.TileType;
        return MineOptIn.Exempt(type == TileID.Beds, TileClass.IsStation(type), TileClass.IsContainer(type),
            TileClass.IsDoor(type), Protection.IsProtectedArea(x, y), allowBed, allowStation);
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
    public static List<TilePoint> Validate(Player p, IEnumerable<TilePoint> tiles, bool area, out SkipReport skipped,
        bool allowBed = false, List<TilePoint>? notVisible = null, bool allowStation = false)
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
                if (area) { skipped.Add(t, "not visible"); notVisible?.Add(t); continue; }
                throw new CommandError(ErrorCodes.NotVisible, $"{t} is not visible (unexplored or dark)");
            }

            var tile = Main.tile[t.X, t.Y];
            if (!tile.HasTile)
            {
                if (area) { skipped.Add(t, "air"); continue; }
                throw new CommandError(ErrorCodes.BadParams, $"nothing to mine at {t} (air)");
            }
            string name = TileClass.Name(tile.TileType);
            if (Protection.IsProtected(t.X, t.Y) && !Exempt(t.X, t.Y, allowBed, allowStation))
            {
                if (area) { skipped.Add(t, "protected"); continue; }
                throw new CommandError(ErrorCodes.ProtectedTile, tile.TileType == TileID.DemonAltar
                    ? $"{t} ({name}) is an altar: smash it with collect x={t.X} y={t.Y} allow_altar=true (Hardmode, Pwnhammer)"
                    : TileClass.IsStation(tile.TileType) && !Protection.IsProtectedArea(t.X, t.Y)
                        ? $"{t} ({name}) is a crafting station (protected): pass allow_station=true to break it and take it along"
                        : $"{t} ({name}) {Protection.Explain(t.X, t.Y) ?? "is protected"}");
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
