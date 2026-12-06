using LlmPlayer.Bridge;
using LlmPlayer.Control;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Build;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Inventory;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using LlmPlayer.Safety;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>
/// shelter: make a safe spot right where the player stands, with real controls (<see cref="ShelterPlan"/>):
/// <list type="bullet">
/// <item>auto (default): box, else hole, else pillbox (<see cref="ShelterPlan.Choose"/>).</item>
/// <item>box: block in the 2×3 body (8-9 blocks on flat ground; fewer against a wall; a platform floor is sealed from
/// below, and the bridge's neighbouring platforms are mined and replaced by blocks). Cells with nothing to attach to
/// get a footing chain first (on a 1-wide pillar, a narrow ledge, a lone platform).</item>
/// <item>hole: dig <see cref="ShelterPlan.HoleDepth"/> rows down with the best pickaxe, drop in, and put the roof
/// back (2 blocks).</item>
/// <item>pillbox: the part of a box that can be built (roof first), leaving protected/unanchorable cells open.</item>
/// </list>
/// Started in the air (a jump, knockback, an auto-defend dodge) it first waits up to ~1.5 s for the landing
/// (<see cref="LandingWait"/>), still defendable meanwhile, then plans. The player never walks: it centres itself in
/// its two columns (so no wall cell overlaps the hitbox), then holds the pickaxe or block and aims at each cell from
/// where it stands (all within vanilla reach). Vanilla decides every placement. Once planned it is uninterruptible
/// (<see cref="IUninterruptibleTask"/>): auto-defend can't pull the player out half-way; quick-heal still works.
/// Blocks: the given item, else the cheapest plain block (dirt, stone, mud, ...) the player has enough of.
/// </summary>
public sealed class ShelterTask : IGameTask<GameCtx>, IUninterruptibleTask
{
    public const int DigTimeoutTicks = 8 * 60, PlaceAttemptTicks = 20, MaxPlaceAttempts = 4, MaxTicks = 40 * 60,
        CenterTicks = 60, LandTimeoutTicks = 3 * 60;

    /// <summary>What <see cref="Plan"/> decided.</summary>
    private sealed record Planned(ShelterMode Mode, int BlockType, string BlockName, List<TilePoint> Dig, int Have,
        ShelterLayout Layout, string? Fallback, TilePoint? Window, List<TilePoint> WindowCells, string? Warning = null);

    private readonly ShelterMode _requested;
    private readonly string? _itemName;
    private readonly ShelterWindow _window;
    private TilePoint? _windowCell;
    private List<TilePoint> _windowCells = new();
    private bool _windowStarted;
    private int _windowTicks;
    private ShelterMode _mode;
    private int _blockType;
    private string _blockName = "blocks";
    private readonly HeldItemLease _lease = new();
    private List<TilePoint> _dig = new();
    private readonly Dictionary<TilePoint, int> _attempts = new();
    private readonly Dictionary<TilePoint, TileInfo> _known = new();
    private int _blocksAtStart;
    private int _digIdx, _digTicks, _ticks, _centerTicks, _landTicks, _attemptTick;
    private TilePoint? _target;
    private ShelterLayout? _layout;
    private List<TilePoint>? _pillbox;
    private IReadOnlyList<TilePoint> _open = Array.Empty<TilePoint>();
    private LandingWait? _landing;

    public string Name => "shelter";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }
    /// <summary>Not while waiting to land: auto-defend may still fight then.</summary>
    public bool Uninterruptible => _landing == null;
    /// <summary>The mode in use ("auto" until a plan is made after landing).</summary>
    public string ModeName => _landing != null ? ShelterPlan.Name(_requested) : ShelterPlan.Name(_mode);
    public string? Fallback { get; private set; }
    /// <summary>Said before building: a side window will face a wall and no nearby spot is better.</summary>
    public string? Warning { get; private set; }

    private ShelterTask(ShelterMode requested, string? itemName, ShelterWindow window)
    {
        _window = window;
        _requested = requested;
        _itemName = itemName;
        _mode = requested;
    }

    private void Apply(Planned pl)
    {
        _mode = pl.Mode;
        _blockType = pl.BlockType;
        _blockName = pl.BlockName;
        _dig = pl.Dig;
        _blocksAtStart = pl.Have;
        _layout = pl.Layout;
        Fallback = pl.Fallback;
        Warning = pl.Warning;
        _open = pl.Layout.Open;
        if (pl.Mode == ShelterMode.Pillbox) _pillbox = pl.Layout.ToPlace.ToList();
        _windowCell = pl.Window;
        _windowCells = pl.WindowCells;
        Progress = pl.Mode == ShelterMode.Hole ? "digging" : "building";
    }

    /// <summary>Check everything and plan; throws a <see cref="CommandError"/> with the reason when it can't be done.
    /// In the air the plan waits for the landing (the task fails with the reason then).</summary>
    public static ShelterTask Create(Player p, GameTileGrid grid, ShelterMode mode, string? itemName,
        ShelterWindow window = ShelterWindow.None)
    {
        Precheck(p, itemName);
        // A window is a gap in a box's shell: auto means box then.
        if (window != ShelterWindow.None)
        {
            if (mode is ShelterMode.Hole or ShelterMode.Pillbox)
                throw new CommandError(ErrorCodes.BadParams, "window works with mode box (or auto, which then builds a box)");
            mode = ShelterMode.Box;
        }
        var task = new ShelterTask(mode, itemName, window);
        if (Airborne(p))
        {
            task._landing = new LandingWait();
            task.Progress = "waiting to land";
        }
        else task.Apply(Plan(p, grid, mode, itemName, window));
        return task;
    }

    private static bool Airborne(Player p) => p.velocity.Y != 0f || p.grappling[0] >= 0;

    private static void Precheck(Player p, string? itemName)
    {
        if (p.dead) throw new CommandError(ErrorCodes.PlayerDead, "the player is dead: wait for the respawn");
        if (p.noBuilding) throw new CommandError(ErrorCodes.ProtectedTile, "building isn't possible here (noBuilding)");
        if (p.mount.Active) throw new CommandError(ErrorCodes.BadParams, "dismount first");
        if (p.lavaWet) throw new CommandError(ErrorCodes.BadParams, "the player is in lava");
        if (BlockSlot(p, itemName, out string? why) < 0) throw new CommandError(ErrorCodes.MissingItem, why!);
    }

    private static Planned Plan(Player p, GameTileGrid grid, ShelterMode mode, string? itemName, ShelterWindow window)
    {
        int slot = BlockSlot(p, itemName, out string? why);
        if (slot < 0) throw new CommandError(ErrorCodes.MissingItem, why!);
        int blocks = itemName != null ? CountOf(p, p.inventory[slot].type) : MaxPlainBlocks(p);

        var (sx, sy) = StateReader.StandingTile(p);
        var stand = new TilePoint(sx, sy);
        var choice = ShelterPlan.Choose(grid, stand, mode, HeldItemLease.PickPower(p), blocks,
            NoBuild, t => Protection.IsProtected(t.X, t.Y));
        if (!choice.Ok)
        {
            string code = choice.Kind switch
            {
                ShelterRefusalKind.Protected => ErrorCodes.ProtectedTile,
                ShelterRefusalKind.MissingItem => ErrorCodes.MissingItem,
                _ => ErrorCodes.BadParams,
            };
            throw new CommandError(code, "can't build a shelter here: " + choice.Refusal);
        }
        int need = choice.BlocksNeeded;
        if (itemName == null)
        {
            int better = BlockSlot(p, null, out _, need);
            if (better >= 0) slot = better;
        }
        TilePoint? cell = ShelterPlan.WindowCell(choice.Layout!.Cavity, stand, window);
        foreach (var w in ShelterPlan.Openings(window))
            if (ShelterPlan.WindowCell(choice.Layout!.Cavity, stand, w) is { } wc
                && ShelterPlan.WindowRefusal(grid, wc, HeldItemLease.PickPower(p), NoBuild) is { } bad)
                throw new CommandError(ErrorCodes.BadParams, "can't open a window here: " + bad + " (try another window side)");
        var block = p.inventory[slot];
        var cells = ShelterPlan.WindowCells(grid, choice.Layout!.Cavity, stand, window, HeldItemLease.PickPower(p), NoBuild);
        string? warning = null;
        if (ShelterPlan.WindowFacesWall(grid, cells, window) is { } blind)
        {
            if (ShelterPlan.ClearWindowStand(grid, stand, window, HeldItemLease.PickPower(p), blocks, NoBuild,
                    t => Protection.IsProtected(t.X, t.Y)) is { } spot)
                throw new CommandError(ErrorCodes.BadParams, $"{blind}; a spot with clear windows is at ({spot.X},{spot.Y}), "
                    + $"{Math.Abs(spot.X - stand.X)} tile{(Math.Abs(spot.X - stand.X) == 1 ? "" : "s")} {(spot.X < stand.X ? "left" : "right")}: move_to it and shelter again");
            warning = $"{blind}; no spot within {ShelterPlan.WindowShift} tiles has clear windows (building anyway)";
        }
        return new Planned(choice.Mode, block.type, block.Name, choice.Dig.ToList(), CountOf(p, block.type), choice.Layout!,
            choice.Fallback, cell, cells, warning);
    }

    /// <summary>No building in an NPC house or over a protected thing (platform, furniture, torch); placing into empty
    /// space (or over grass) near the spawn breaks nothing, as for place.</summary>
    private static bool NoBuild(TilePoint t) => !WorldGen.InWorld(t.X, t.Y) || Protection.RoomAt(t.X, t.Y) != null
        || (Main.tile[t.X, t.Y] is { HasTile: true } k && !Main.tileCut[k.TileType] && Protection.IsProtected(t.X, t.Y));

    private static int MaxPlainBlocks(Player p)
    {
        var counts = new Dictionary<int, int>();
        for (int i = 0; i < 58; i++)
            if (IsPlainBlock(p.inventory[i]))
                counts[p.inventory[i].type] = counts.GetValueOrDefault(p.inventory[i].type) + p.inventory[i].stack;
        return counts.Count == 0 ? 0 : counts.Values.Max();
    }

    private static string Lower(ShelterMode m) => ShelterPlan.Name(m);

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (++_ticks > MaxTicks) return Finish(ctx, GameTaskStatus.Failed, $"not done after {MaxTicks / 60} s");

        // 0. Started in the air: wait for the landing (auto-defend may still pause us), then plan.
        if (_landing != null)
        {
            ControlState.Pending = default;
            switch (_landing.Step(!Airborne(p)))
            {
                case LandingStep.Wait:
                    Progress = $"waiting to land ({_landing.Ticks / 60.0:0.0} s)";
                    return GameTaskStatus.Running;
                case LandingStep.GaveUp:
                    _landing = null;
                    return Finish(ctx, GameTaskStatus.Failed, LandingWait.GaveUpReason(p.grappling[0] >= 0));
            }
            try
            {
                Precheck(p, _itemName);
                Apply(Plan(p, ctx.Grid, _requested, _itemName, _window));
            }
            catch (CommandError e)
            {
                _landing = null;
                return Finish(ctx, GameTaskStatus.Failed, e.Message);
            }
            _landing = null;
            return GameTaskStatus.Running;
        }

        // 1. Hole: dig the cells under the feet, top row first; the player drops in as they open.
        if (_digIdx < _dig.Count)
        {
            var c = _dig[_digIdx];
            var t = Main.tile[c.X, c.Y];
            if (!t.HasTile || Main.tileCut[t.TileType])
            {
                if (t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava)
                    return Finish(ctx, GameTaskStatus.Failed, $"lava at {c}: stopped digging");
                _digIdx++;
                _digTicks = 0;
                return Tick(ctx);
            }
            if (Protection.IsProtected(c.X, c.Y)) return Finish(ctx, GameTaskStatus.Failed, $"{c} is protected: stopped digging");
            if (++_digTicks > DigTimeoutTicks) return Finish(ctx, GameTaskStatus.Failed, $"{c} didn't break after {DigTimeoutTicks / 60} s");
            Progress = $"digging {_digIdx + 1}/{_dig.Count}";
            return Use(p, HeldItemLease.BestPickaxe(p), c, "pickaxe", ctx);
        }

        // 2. Wait until the player stands still on the floor.
        if (p.velocity.Y != 0f)
        {
            if (++_landTicks > LandTimeoutTicks) return Finish(ctx, GameTaskStatus.Failed, "the player didn't land (fell into a cave?)");
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }

        // 3. Centre the 20-px hitbox in its two columns, so the side walls don't overlap it.
        var (sx, sy) = StateReader.StandingTile(p);
        float off = p.position.X - (sx * 16f + 6f);
        if (Math.Abs(off) > 3f && _centerTicks < CenterTicks && _target == null)
        {
            _centerTicks++;
            bool tap = _centerTicks % 3 == 1 && Math.Abs(p.velocity.X) < 0.5f;
            ControlState.Pending = new ControlIntent { Left = tap && off > 0, Right = tap && off < 0 };
            return GameTaskStatus.Running;
        }

        // 4. Close every open neighbour of the cavity (re-planned each time: what is built counts). A pillbox keeps
        // the cells it chose (its block budget is spent as planned).
        var stand = new TilePoint(sx, sy);
        List<TilePoint> todo;
        var learnt = Learnt(ctx.Grid);
        if (_pillbox != null)
            todo = _pillbox.Where(c => !learnt.Get(c).IsSolid).ToList();
        else
        {
            _layout = ShelterPlan.Enclose(learnt, stand, NoBuild);
            if (_layout.Refusal != null) return Finish(ctx, GameTaskStatus.Failed, _layout.Refusal);
            todo = _layout.ToPlace.Concat(_layout.Unanchored).ToList();
        }
        // The window last: the shell is closed, then one shell cell is mined out (the blocks around it stay, vanilla
        // blocks don't need their anchor any more). Once it is open the shell isn't re-planned (it would close it).
        if (_windowCell is { } win && (todo.Count == 0 || _windowStarted))
        {
            _windowStarted = true;
            foreach (var wc in _windowCells.Count > 0 ? _windowCells : new List<TilePoint> { win })
            {
                var wt = Main.tile[wc.X, wc.Y];
                if (!wt.HasTile || (!Main.tileSolid[wt.TileType] && !TileID.Sets.Platforms[wt.TileType]) || Main.tileCut[wt.TileType]) continue;
                if (++_windowTicks > DigTimeoutTicks) return Finish(ctx, GameTaskStatus.Failed, $"the window at {wc} didn't break after {DigTimeoutTicks / 60} s");
                Progress = $"opening the window at {wc}";
                return Use(p, HeldItemLease.BestPickaxe(p), wc, "pickaxe", ctx);
            }
            return Finish(ctx, GameTaskStatus.Succeeded, Summary(p, learnt));
        }
        if (todo.Count == 0) return Finish(ctx, GameTaskStatus.Succeeded, Summary(p, learnt));
        if (_target is not { } target || !todo.Contains(target))
        {
            target = todo.FirstOrDefault(c => BuildPlatformsTask.IsAnchored(c.X, c.Y) || Main.tile[c.X, c.Y].HasTile, new TilePoint(int.MinValue, 0));
            if (target.X == int.MinValue) return Finish(ctx, GameTaskStatus.Failed, $"nothing for blocks to attach to at {string.Join(", ", todo)}");
            _target = target;
            _attemptTick = 0;
        }

        var tile = Main.tile[target.X, target.Y];
        if (tile.HasTile && !Main.tileCut[tile.TileType])
        {
            if (Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType])
            {
                _known[target] = new TileInfo(TileKind.Solid); // it was solid after all (unseen before)
                _target = null;
                return GameTaskStatus.Running;
            }
            if (TileID.Sets.Platforms[tile.TileType])
            {
                Progress = $"mining the platform at {target}";
                return Use(p, HeldItemLease.BestPickaxe(p), target, "pickaxe", ctx);
            }
            // Natural decoration (oasis plants, piles, vines…) isn't protected: mine it like a player would (seen in
            // game: an Oasis Plant on a desert lake shore made the shelter fail at dusk).
            if (!Main.tileSolid[tile.TileType] && !LlmPlayer.Safety.Protection.IsProtected(target.X, target.Y))
            {
                Progress = $"clearing {TileName(tile.TileType)} at {target}";
                return Use(p, HeldItemLease.BestPickaxe(p), target, "pickaxe", ctx);
            }
            return Finish(ctx, GameTaskStatus.Failed,
                $"{TileName(tile.TileType)} at {target} is in the way (mine it or shelter elsewhere)");
        }

        int slot = FindBlock(p);
        if (slot < 0) return Finish(ctx, GameTaskStatus.Failed, $"ran out of {_blockName}");
        if (_attemptTick >= PlaceAttemptTicks)
        {
            _attemptTick = 0;
            int n = _attempts[target] = _attempts.GetValueOrDefault(target) + 1;
            if (n >= MaxPlaceAttempts)
                return Finish(ctx, GameTaskStatus.Failed, $"the game refused a block at {target} (an enemy or item in the way?)");
            ControlState.Pending = new ControlIntent { CursorTile = target }; // release a tick, then retry
            return GameTaskStatus.Running;
        }
        _attemptTick++;
        Progress = $"placing {_blockName} at {target} ({BlocksUsed(p)} placed, {todo.Count} to go)";
        return Use(p, slot, target, _blockName, ctx);
    }

    private GameTaskStatus Use(Player p, int slot, TilePoint at, string what, GameCtx ctx)
    {
        if (slot < 0) return Finish(ctx, GameTaskStatus.Failed, $"no {what} in the inventory");
        // A pickaxe swing never with the block just placed still in hand (ToolRule).
        if (!_lease.HoldNow(p, slot) || (what == "pickaxe" && p.HeldItem.pick <= 0))
        {
            ControlState.Pending = new ControlIntent { CursorTile = at };
            return GameTaskStatus.Running;
        }
        ControlState.Pending = new ControlIntent { UseItem = true, CursorTile = at };
        return GameTaskStatus.Running;
    }

    /// <summary>The fair grid plus what placing taught us (cells found solid).</summary>
    private ITileGrid Learnt(GameTileGrid g)
    {
        var o = new OverlayGrid(g);
        foreach (var (k, v) in _known) o.Set(k, v);
        return o;
    }

    private int BlocksUsed(Player p) => Math.Max(0, _blocksAtStart - CountOf(p, _blockType));

    private int FindBlock(Player p)
    {
        for (int i = 0; i < 58; i++)
            if (!p.inventory[i].IsAir && p.inventory[i].type == _blockType) return i;
        return -1;
    }

    private string Summary(Player p, ITileGrid grid)
    {
        string? blind = ShelterPlan.WindowFacesWall(grid, _windowCells, _window);
        var cav = _layout!.Cavity;
        int x1 = cav.Min(c => c.X) - 1, x2 = cav.Max(c => c.X) + 1, y1 = cav.Min(c => c.Y) - 1, y2 = cav.Max(c => c.Y) + 1;
        var exit = new TilePoint(cav.Min(c => c.X) - 1, cav.Min(c => c.Y) + 2); // beside the feet
        Result = new
        {
            Mode = Lower(_mode),
            Block = _blockName,
            BlocksUsed = BlocksUsed(p),
            Dug = _mode == ShelterMode.Hole ? _dig.Count : 0,
            Shell = new { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 },
            Leave = _mode == ShelterMode.Hole
                ? $"mine the roof at ({cav.Min(c => c.X)},{y1}) and ({cav.Min(c => c.X) + 1},{y1}) and jump out, or just move_to (it digs)"
                : $"mine a wall block, e.g. ({exit.X},{exit.Y}) and ({exit.X},{exit.Y - 1}), or just move_to (it digs through)",
            Open = _open.Count > 0 ? _open.Select(c => new { c.X, c.Y }).ToArray() : null,
            Window = _windowCell is { } w ? new { w.X, w.Y, Side = _window.ToString().ToLowerInvariant(), Depth = Math.Max(1, _window == ShelterWindow.Sides ? _windowCells.Count / 2 : _windowCells.Count) } : null,
            Fallback,
            Warning = blind,
            Note = (_windowCell != null
                       ? "window open: Hellbats and bigger flyers can't get in; Demon Sickles and Burning Spheres still pass blocks; "
                       : "")
                   + (_open.Count > 0
                       ? $"pillbox: {_open.Count} cell(s) stay open (listed in open: protected, nothing to attach to or too few blocks), so enemies can still get in there; "
                       : "safe from walkers and flyers; ")
                   + "diggers (Devourers, worms) and some projectiles still pass blocks"
                   + (_windowCell != null
                       ? "; bullets/arrows leave only through the window, in a narrow cone (engine: a down window at the Underworld roof shot nothing in 5 min): heal, then go on"
                       : ", and arrows/bullets can't leave the shelter: a sword as auto-defend weapon (set_reflexes) hits through "
                         + "blocks. wait until morning (dawn 4:30 AM), then leave."),
        };
        return $"{Lower(_mode)} shelter done (blocks {x1}..{x2}, rows {y1}..{y2}"
               + (_open.Count > 0 ? $", {_open.Count} open" : "") + ")" + (Fallback != null ? $" [auto fallback: {Fallback}]" : "")
               + (blind != null ? $"; WARNING: {blind}" : "");
    }

    private static string TileName(int type) => TileID.Search.TryGetName(type, out var n) ? n : $"tile {type}";

    /// <summary>The block to build with: <paramref name="itemName"/> if given (a plain solid block), else the cheapest
    /// plain block in the inventory.</summary>
    /// <param name="minCount">Auto choice only: prefer a block type the player has at least this many of (seen in game:
    /// it picked 6 Dirt Block over 300 Stone Block and refused "only 6 Dirt Block").</param>
    public static int BlockSlot(Player p, string? itemName, out string? why, int minCount = 0)
    {
        why = null;
        if (itemName != null)
        {
            for (int i = 0; i < 58; i++)
            {
                var it = p.inventory[i];
                if (it.IsAir || !string.Equals(it.Name, itemName, StringComparison.OrdinalIgnoreCase)) continue;
                if (!IsPlainBlock(it)) { why = $"{it.Name} isn't a plain solid block (no platforms, sand, ores or furniture)"; return -1; }
                return i;
            }
            why = $"no {itemName} in the inventory";
            return -1;
        }
        int best = -1, bestRank = int.MaxValue;
        for (int i = 0; i < 58; i++)
        {
            var it = p.inventory[i];
            if (!IsPlainBlock(it)) continue;
            int rank = Array.IndexOf(PreferredBlocks, it.type) is var r and >= 0 ? r : PreferredBlocks.Length;
            if (minCount > 0 && CountOf(p, it.type) < minCount) rank += 1000; // enough of it beats the preference
            if (rank < bestRank) { best = i; bestRank = rank; }
        }
        if (best < 0) why = "no blocks to build with (dirt, stone, mud, wood, ...): mine some first, or go home";
        return best;
    }

    private static readonly int[] PreferredBlocks =
        { ItemID.DirtBlock, ItemID.StoneBlock, ItemID.MudBlock, ItemID.AshBlock, ItemID.ClayBlock, ItemID.EbonstoneBlock,
          ItemID.CrimstoneBlock, ItemID.Wood };

    /// <summary>A solid block that stays put and isn't worth keeping: no platforms, falling blocks (sand, silt),
    /// ores, gems or furniture.</summary>
    public static bool IsPlainBlock(Item it)
    {
        if (it.IsAir || it.createTile < 0) return false;
        int t = it.createTile;
        if (!Main.tileSolid[t] || Main.tileSolidTop[t] || TileID.Sets.Falling[t] || TileID.Sets.Ore[t]) return false;
        if (Main.tileFrameImportant[t]) return false;
        return !FullInventory.IsValuable(new ItemWorth(it.Name));
    }

    private static int CountOf(Player p, int type)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (!p.inventory[i].IsAir && p.inventory[i].type == type) n += p.inventory[i].stack;
        return n;
    }

    public void OnCancel(GameCtx ctx) => Cleanup(ctx);

    private GameTaskStatus Finish(GameCtx ctx, GameTaskStatus status, string reason)
    {
        Reason = reason;
        if (status != GameTaskStatus.Succeeded && Result == null)
            Result = new { Mode = Lower(_mode), Block = _blockName, BlocksUsed = BlocksUsed(ctx.Player), Done = false,
                Note = "partly built: the blocks placed stay; retry shelter, move a few tiles, or try the other mode" };
        Cleanup(ctx);
        return status;
    }

    private void Cleanup(GameCtx ctx)
    {
        ControlState.Pending = default;
        _lease.Restore(ctx.Player);
    }
}
