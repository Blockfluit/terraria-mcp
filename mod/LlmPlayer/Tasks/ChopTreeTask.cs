using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using LlmPlayer.Safety;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// Fell one tree: walk next to the trunk's bottom tile, hold the best axe and swing at that tile
/// (<see cref="TileWorker"/>) until it's gone (vanilla then fells everything above it). Afterwards it collects the
/// wood that dropped nearby (a <see cref="PickUpTask"/> limited to items that appeared during the chop, radius 12,
/// 6 s). Progress: "walking to tree (N tiles remaining)" / "chopping (x,y)" / "collecting drops: …".
/// Resolve and validate the base with <see cref="ResolveBase"/> before starting. With coordinates it also cuts a cactus
/// (vanilla: an axe tile; cutting any segment brings down the ones above it); without, it only looks for trees. A cactus
/// is cut at its lowest segment some stand reaches (<see cref="CactusCut"/>): one in a sand pit is cut above the rim
/// when its base is out of reach, and the stump left in the pit is reported.
/// Replant (<see cref="Replant"/>, default on): after a felled tree's drops are collected, an Acorn from the inventory is
/// planted (<see cref="PlaceTask"/>) on the stump's tile or the nearest tile within 3 columns where vanilla takes a
/// sapling (grass under it); the reason says where, or why not. Seen in play: the bot only ever chopped, so the forest
/// near the base thinned out.
/// </summary>
public sealed class ChopTreeTask : IGameTask<GameCtx>
{
    private const int CollectRadius = 12, CollectTicks = 6 * 60;
    /// <summary>Reach to spare when choosing where to stand: ~2 tiles from the trunk ("next to" it).</summary>
    private const float StandMargin = 3f;

    /// <summary>Trees tried in a row when no coordinates were given and the nearest can't be reached.</summary>
    public const int MaxTrees = 3;

    private TilePoint _base;
    private readonly Queue<TilePoint> _alternatives;
    private readonly int _skippedAtStart;
    private readonly string _skipText;
    private readonly List<string> _unreachable = new();
    private readonly HeldItemLease _lease = new();
    private readonly TileWorker _worker;
    private readonly bool[] _itemActiveAtStart = new bool[Main.maxItems];
    private PickUpTask? _collect;
    private bool _started;
    /// <summary>A cactus: <see cref="_cut"/> is the segment being cut (the base when it is in reach).</summary>
    private bool _cactus;
    private TilePoint _cut;
    private readonly HashSet<TilePoint> _cutTried = new();
    private int _cuts;
    private PlaceTask? _plant;
    private string? _plantNote;

    /// <summary>Plant an Acorn where the felled tree stood (chop_tree replant, default true).</summary>
    public bool Replant { get; init; } = true;

    public string Name { get; }
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }

    public ChopTreeTask(TilePoint trunkBase, string name = "chop_tree") : this(new TreeTarget(trunkBase, Array.Empty<TilePoint>(), null), name) { }

    /// <param name="target">From <see cref="ResolveBase"/>: the tree plus the next nearest ones to fall back on when
    /// it can't be reached (only when no coordinates were given).</param>
    public ChopTreeTask(TreeTarget target, string name = "chop_tree")
    {
        var trunkBase = target.Base;
        _base = _cut = trunkBase;
        _alternatives = new Queue<TilePoint>(target.Alternatives.Take(MaxTrees - 1));
        _skippedAtStart = target.Choice?.Skipped ?? 0;
        _skipText = target.Choice?.SkipText() ?? "";
        Name = name;
        _worker = new TileWorker(name, BestAxe, "axe", _lease, StandMargin);
        Progress = $"chopping {trunkBase}";
    }

    public GameTaskStatus Tick(GameCtx ctx)
    {
        if (!_started)
        {
            _started = true;
            for (int i = 0; i < Main.maxItems; i++) _itemActiveAtStart[i] = Main.item[i].active;
            _cactus = !IsTreeTile(_base.X, _base.Y) && IsCactusTile(_base.X, _base.Y);
            _cut = _cactus ? CactusTarget(ctx) ?? _base : _base;
            _worker.Begin(ctx, _cut);
        }

        if (_collect != null)
        {
            var c = _collect.Tick(ctx);
            Progress = $"tree felled; collecting drops: {_collect.Progress}";
            if (c == GameTaskStatus.Running) return GameTaskStatus.Running;
            _collect = null;
            if (!_cactus && Replant) StartReplant(ctx.Player);
            if (_plant == null) return Done(ctx);
        }

        if (_plant != null)
        {
            var st = _plant.Tick(ctx);
            Progress = $"tree felled; replanting: {_plant.Progress}";
            if (st == GameTaskStatus.Running) return GameTaskStatus.Running;
            _plantNote = st == GameTaskStatus.Succeeded ? $"planted an Acorn at {_plantAt}" : $"replant at {_plantAt} failed: {_plant.Reason}";
            _plant = null;
            return Done(ctx);
        }

        bool gone = _cactus ? !IsCactusTile(_cut.X, _cut.Y) : !IsTreeTile(_base.X, _base.Y) && !IsCactusTile(_base.X, _base.Y);
        if (!gone && Protection.IsProtected(_base.X, _base.Y))
            return Finish(ctx, GameTaskStatus.Failed, $"{_base} became protected; stopped");

        var s = _worker.Tick(ctx, gone);
        switch (s)
        {
            case GameTaskStatus.Running:
                Progress = _worker.MoveProgress is { } mp ? $"walking to {(_cactus ? "cactus" : "tree")} ({mp})" : $"chopping {_cut}";
                return GameTaskStatus.Running;
            case GameTaskStatus.Failed:
                // A cactus segment out of reach after all: the next one up (cutting it still brings the rest down).
                if (_cactus && TreePick.IsReachFailure(_worker.Reason))
                {
                    _cutTried.Add(_cut);
                    if (CactusTarget(ctx) is { } up)
                    {
                        _cut = up;
                        _worker.Begin(ctx, up);
                        return GameTaskStatus.Running;
                    }
                    if (_cuts > 0) break; // the upper part is down; the stump left is reported
                }
                if (TreePick.IsReachFailure(_worker.Reason) && NextTree(ctx)) return GameTaskStatus.Running;
                return Finish(ctx, GameTaskStatus.Failed, _worker.Reason + (SkipNote() is { } n ? $" ({n})" : ""));
            case GameTaskStatus.Succeeded when _cactus:
                // Cut above the base: what is left below may be in reach now (or from another stand).
                _cuts++;
                _cutTried.Add(_cut);
                if (CactusTarget(ctx) is { } lower)
                {
                    _cut = lower;
                    _worker.Begin(ctx, lower);
                    return GameTaskStatus.Running;
                }
                break;
        }
        _lease.Restore(ctx.Player);
        _collect = new PickUpTask(CollectRadius, CollectTicks, i => !_itemActiveAtStart[i], Name);
        Progress = "tree felled; collecting drops";
        return GameTaskStatus.Running;
    }

    private TilePoint _plantAt;

    private GameTaskStatus Done(GameCtx ctx)
    {
        string? note = _cactus ? StumpNote() : SkipNote();
        if (_plantNote != null) note = note == null ? _plantNote : $"{_plantNote}; {note}";
        return Finish(ctx, GameTaskStatus.Succeeded, note);
    }

    /// <summary>Start planting an Acorn on the stump's tile, else the nearest visible, unprotected tile within 3 columns
    /// (rows ±1) where vanilla would place a sapling; sets <see cref="_plantNote"/> when there is none.</summary>
    private void StartReplant(Player p)
    {
        int slot = -1;
        for (int i = 0; i < 58 && slot < 0; i++) if (p.inventory[i] is { IsAir: false } a && a.type == Terraria.ID.ItemID.Acorn) slot = i;
        if (slot < 0) { _plantNote = "no Acorn to replant"; return; }
        var acorn = p.inventory[slot];
        foreach (int dx in new[] { 0, -1, 1, -2, 2, -3, 3 })
            foreach (int dy in new[] { 0, -1, 1 })
            {
                int x = _base.X + dx, y = _base.Y + dy;
                if (!Visibility.IsTileVisible(x, y) || Protection.IsProtected(x, y) || !FurniturePlace.CanPlace(p, acorn, x, y)) continue;
                _plantAt = new TilePoint(x, y);
                _plant = new PlaceTask(p, slot, _plantAt);
                Progress = $"tree felled; replanting at {_plantAt}";
                return;
            }
        _plantNote = "no grass tile near the stump takes an Acorn";
    }

    /// <summary>The nearest tree couldn't be reached: go for the next one (still a tree, unprotected, visible).</summary>
    private bool NextTree(GameCtx ctx)
    {
        _unreachable.Add(_base.ToString());
        while (_alternatives.Count > 0)
        {
            var next = _alternatives.Dequeue();
            if (!IsTreeTile(next.X, next.Y) || Protection.IsProtected(next.X, next.Y) || !Visibility.IsTileVisible(next.X, next.Y)) continue;
            _base = _cut = next;
            for (int i = 0; i < Main.maxItems; i++) _itemActiveAtStart[i] = Main.item[i].active;
            _worker.Begin(ctx, next);
            Progress = $"tree at {_unreachable[^1]} unreachable; chopping {next}";
            return true;
        }
        return false;
    }

    /// <summary>The lowest segment of the cactus some stand reaches (not tried yet), or null.</summary>
    private TilePoint? CactusTarget(GameCtx ctx)
    {
        var p = ctx.Player;
        int slot = BestAxe(p);
        if (slot < 0) return null;
        var column = CactusCut.Column(IsCactusTile, _base);
        if (column.Count == 0) return null;
        var reach = new ReachSpec(Player.tileRangeX, Player.tileRangeY, p.inventory[slot].tileBoost);
        var here = NavMath.StandingTile(NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height), ctx.Grid);
        bool headUnderOk = Nav.ProfileBuilder.CanSwim(p) || Reflexes.CanBreatheInLiquid(p);
        return CactusCut.LowestReachable(ctx.Grid, here, column, reach, _cutTried, headUnderOk: headUnderOk);
    }

    /// <summary>A cactus: "left a 2-tile stump at (x,y) …" when segments stay in the column, else <see cref="SkipNote"/>.</summary>
    private string? StumpNote()
    {
        int left = CactusCut.Column(IsCactusTile, _base).Count;
        if (left == 0) return SkipNote();
        return $"cut the cactus above its base; left a {left}-tile stump at {_base} that no stand reaches (it stands in a pit: " +
               "dig the rim beside it to stand next to it, or leave it)";
    }

    /// <summary>"skipped 4 protected …; 1 unreachable: (x,y)" or null.</summary>
    private string? SkipNote()
    {
        var parts = new List<string>();
        if (_skippedAtStart > 0) parts.Add($"skipped {_skippedAtStart} nearer tree(s): {_skipText}");
        if (_unreachable.Count > 0) parts.Add($"{_unreachable.Count} unreachable: {string.Join(", ", _unreachable)}");
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    public void OnCancel(GameCtx ctx)
    {
        _collect?.OnCancel(ctx);
        _collect = null;
        _plant?.OnCancel(ctx);
        _plant = null;
        Cleanup(ctx);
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

    /// <summary>Inventory slot (0..57) of the axe with the highest axe power, or -1.</summary>
    public static int BestAxe(Player p)
    {
        int best = -1, power = 0;
        for (int i = 0; i < 58; i++)
        {
            var it = p.inventory[i];
            if (it.IsAir || it.axe <= power) continue;
            best = i;
            power = it.axe;
        }
        return best;
    }

    /// <summary>A cactus tile (TileID.Cactus): cut with an axe like a tree, but it hurts on touch.</summary>
    public static bool IsCactusTile(int x, int y)
    {
        if (!WorldGen.InWorld(x, y)) return false;
        var tile = Main.tile[x, y];
        return tile.HasTile && tile.TileType == Terraria.ID.TileID.Cactus;
    }

    public static bool IsTreeTile(int x, int y)
    {
        if (!WorldGen.InWorld(x, y)) return false;
        var tile = Main.tile[x, y];
        return tile.HasTile && TileClass.IsTree(tile.TileType);
    }

    /// <summary>
    /// The trunk base to chop. No coordinates → the nearest visible tree that isn't protected (near spawn / in an NPC
    /// house): every visible tree within <see cref="Finder.DefaultRadius"/> is ranked (<see cref="TreePick"/>), the
    /// skipped ones counted, and the next nearest kept as fallbacks if the first can't be reached. Throws
    /// <see cref="CommandError"/>: not_visible (tile or tree not visible / none in sight), bad_params (no tree there),
    /// protected_tile (in an NPC house or near spawn; without coordinates: every visible tree is), missing_item (no axe).
    /// </summary>
    public static TreeTarget ResolveBase(Player p, TilePoint? at)
    {
        if (BestAxe(p) < 0) throw new CommandError(ErrorCodes.MissingItem, "no axe in inventory");
        if (at is { } a)
        {
            if (!WorldGen.InWorld(a.X, a.Y, 10)) throw new CommandError(ErrorCodes.BadParams, $"{a} is outside the world");
            if (!Visibility.IsTileVisible(a.X, a.Y)) throw new CommandError(ErrorCodes.NotVisible, $"{a} is not visible (unexplored or dark)");
            bool cactus = !IsTreeTile(a.X, a.Y) && IsCactusTile(a.X, a.Y);
            if (!IsTreeTile(a.X, a.Y) && !cactus)
                throw new CommandError(ErrorCodes.BadParams, $"no tree or cactus at {a} (use find category=tree)");
            Func<int, int, bool> isPart = cactus ? IsCactusTile : IsTreeTile;
            string what = cactus ? "cactus" : "tree";
            var trunk = TreeMath.FindBase(isPart, a) ?? throw new CommandError(ErrorCodes.BadParams, $"no {what} at {a}");
            if (!Visibility.IsTileVisible(trunk.X, trunk.Y))
                throw new CommandError(ErrorCodes.NotVisible, $"the {(cactus ? "cactus" : "trunk")} base {trunk} is not visible");
            if (Protection.IsProtected(trunk.X, trunk.Y))
                throw new CommandError(ErrorCodes.ProtectedTile, $"the {what} at {trunk} is protected: it {Protection.Why(trunk.X, trunk.Y)}");
            return new TreeTarget(trunk, Array.Empty<TilePoint>(), null);
        }

        var found = Finder.AllTrees(p);
        if (found.Count == 0) throw new CommandError(ErrorCodes.NotVisible, $"no visible tree within {Finder.DefaultRadius} tiles");
        var (px, py) = StateReader.StandingTile(p);
        var choice = TreePick.Rank(found.Select(f => new TilePoint(f.X, f.Y)), new TilePoint(px, py),
            f => TreeMath.FindBase(IsTreeTile, f),
            b => Protection.IsProtected(b.X, b.Y),
            b => Visibility.IsTileVisible(b.X, b.Y), max: MaxTrees);
        if (choice.Bases.Count == 0)
            throw new CommandError(choice.SkippedProtected > 0 ? ErrorCodes.ProtectedTile : ErrorCodes.NotVisible,
                $"no choppable tree within {Finder.DefaultRadius} tiles: {choice.SkipText()}; walk away from spawn / NPC houses " +
                "(explore) or give x,y of a tree");
        return new TreeTarget(choice.Bases[0], choice.Bases.Skip(1).ToList(), choice);
    }
}

/// <summary>The tree chop_tree goes for, fallbacks (nearest first) and what was skipped (null with coordinates).</summary>
public sealed record TreeTarget(TilePoint Base, IReadOnlyList<TilePoint> Alternatives, TreeChoice? Choice);
