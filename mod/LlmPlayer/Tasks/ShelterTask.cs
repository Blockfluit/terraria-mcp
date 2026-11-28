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
/// <item>box: block in the 2×3 body (8 blocks on flat ground; fewer against a wall; a platform floor is sealed from
/// below, and the bridge's neighbouring platforms are mined and replaced by blocks).</item>
/// <item>hole: dig <see cref="ShelterPlan.HoleDepth"/> rows down with the best pickaxe, drop in, and put the roof
/// back (2 blocks).</item>
/// </list>
/// The player never walks: it centres itself in its two columns (so no wall cell overlaps the hitbox), then holds the
/// pickaxe or block and aims at each cell from where it stands (all within vanilla reach). Vanilla decides every
/// placement. It is uninterruptible (<see cref="IUninterruptibleTask"/>): auto-defend can't pull the player out
/// half-way; quick-heal still works. Blocks: the given item, else the cheapest plain block (dirt, stone, mud, ...).
/// </summary>
public sealed class ShelterTask : IGameTask<GameCtx>, IUninterruptibleTask
{
    public const int DigTimeoutTicks = 8 * 60, PlaceAttemptTicks = 20, MaxPlaceAttempts = 4, MaxTicks = 40 * 60,
        CenterTicks = 60, LandTimeoutTicks = 3 * 60;

    private readonly ShelterMode _mode;
    private readonly int _blockType;
    private readonly string _blockName;
    private readonly HeldItemLease _lease = new();
    private readonly List<TilePoint> _dig;
    private readonly Dictionary<TilePoint, int> _attempts = new();
    private readonly Dictionary<TilePoint, TileInfo> _known = new();
    private readonly int _blocksAtStart;
    private int _digIdx, _digTicks, _ticks, _centerTicks, _landTicks, _attemptTick;
    private TilePoint? _target;
    private ShelterLayout? _layout;

    public string Name => "shelter";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }
    public bool Uninterruptible => true;

    private ShelterTask(ShelterMode mode, int blockType, string blockName, List<TilePoint> dig, int blocksAtStart)
    {
        _blocksAtStart = blocksAtStart;
        _mode = mode;
        _blockType = blockType;
        _blockName = blockName;
        _dig = dig;
        Progress = mode == ShelterMode.Hole ? "digging" : "building";
    }

    /// <summary>Check everything and plan; throws a <see cref="CommandError"/> with the reason when it can't be done.</summary>
    public static ShelterTask Create(Player p, GameTileGrid grid, ShelterMode mode, string? itemName)
    {
        if (p.dead) throw new CommandError(ErrorCodes.BadParams, "the player is dead");
        if (p.noBuilding) throw new CommandError(ErrorCodes.ProtectedTile, "building isn't possible here (noBuilding)");
        if (p.mount.Active) throw new CommandError(ErrorCodes.BadParams, "dismount first");
        if (p.velocity.Y != 0f || p.grappling[0] >= 0)
            throw new CommandError(ErrorCodes.BadParams, "stand on the ground first (the player is in the air)");
        if (p.lavaWet) throw new CommandError(ErrorCodes.BadParams, "the player is in lava");

        int slot = BlockSlot(p, itemName, out string? why);
        if (slot < 0) throw new CommandError(ErrorCodes.MissingItem, why!);
        var block = p.inventory[slot];
        int have = CountOf(p, block.type);

        var (sx, sy) = StateReader.StandingTile(p);
        var stand = new TilePoint(sx, sy);
        bool AreaProtected(TilePoint t) => Protection.IsProtectedArea(t.X, t.Y);
        var dig = new List<TilePoint>();
        ShelterLayout layout;
        if (mode == ShelterMode.Hole)
        {
            var (d, refusal) = ShelterPlan.HoleDig(grid, stand, HeldItemLease.PickPower(p),
                t => Protection.IsProtected(t.X, t.Y));
            if (refusal != null) throw new CommandError(refusal.Contains("protected") ? ErrorCodes.ProtectedTile : ErrorCodes.BadParams, "can't dig a hole: " + refusal);
            dig.AddRange(d);
            layout = ShelterPlan.Enclose(ShelterPlan.AfterDig(grid, d), ShelterPlan.HoleBottom(stand), AreaProtected);
        }
        else layout = ShelterPlan.Enclose(grid, stand, AreaProtected);
        if (layout.Refusal != null)
            throw new CommandError(layout.Refusal.Contains("protected") ? ErrorCodes.ProtectedTile : ErrorCodes.BadParams, "can't build a shelter here: " + layout.Refusal);
        if (layout.Unanchored.Count > 0)
            throw new CommandError(ErrorCodes.BadParams,
                $"can't build a shelter here: nothing for blocks to attach to at {string.Join(", ", layout.Unanchored)} (stand on wider ground or next to a wall)");
        int need = layout.ToPlace.Count;
        if (need > have && itemName == null)
        {
            int better = BlockSlot(p, null, out _, need);
            if (better >= 0 && CountOf(p, p.inventory[better].type) >= need)
            {
                slot = better;
                block = p.inventory[slot];
                have = CountOf(p, block.type);
            }
        }
        if (need > have)
            throw new CommandError(ErrorCodes.MissingItem, $"a {Lower(mode)} here needs {need} blocks, only {have} {block.Name} in the inventory");
        if (layout.ToPlace.Any(t => grid.Get(t).Kind == TileKind.Platform) && HeldItemLease.BestPickaxe(p) < 0)
            throw new CommandError(ErrorCodes.MissingItem, "the platforms next to the spot must be mined first and there is no pickaxe (step off the bridge)");
        return new ShelterTask(mode, block.type, block.Name, dig, have);
    }

    private static string Lower(ShelterMode m) => m == ShelterMode.Hole ? "hole" : "box";

    public GameTaskStatus Tick(GameCtx ctx)
    {
        var p = ctx.Player;
        if (++_ticks > MaxTicks) return Finish(ctx, GameTaskStatus.Failed, $"not done after {MaxTicks / 60} s");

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

        // 4. Close every open neighbour of the cavity (re-planned each time: what is built counts).
        var stand = new TilePoint(sx, sy);
        _layout = ShelterPlan.Enclose(Learnt(ctx.Grid), stand, t => Protection.IsProtectedArea(t.X, t.Y));
        if (_layout.Refusal != null) return Finish(ctx, GameTaskStatus.Failed, _layout.Refusal);
        var todo = _layout.ToPlace.Concat(_layout.Unanchored).ToList();
        if (todo.Count == 0) return Finish(ctx, GameTaskStatus.Succeeded, Summary(p));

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
        if (!_lease.Hold(p, slot))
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

    private string Summary(Player p)
    {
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
            Note = "safe from walkers and flyers; diggers (Devourers, worms) and some projectiles still pass blocks, and "
                   + "arrows/bullets can't leave the shelter: a sword as auto-defend weapon (set_reflexes) hits through "
                   + "blocks. wait until morning (dawn 4:30 AM), then leave.",
        };
        return $"{Lower(_mode)} shelter done (blocks {x1}..{x2}, rows {y1}..{y2})";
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
