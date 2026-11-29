using LlmPlayer.Control;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Tasks;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// Shared engine of the gathering tasks: get within tool reach of one tile, hold the tool, and swing at the tile
/// (UseItem with the cursor on it) until the caller says it's done. Nothing is broken directly; vanilla ItemCheck
/// applies reach, tool power and use time.
/// <list type="bullet">
/// <item>Reach = <c>Player.tileRangeX/Y</c> + the tool's <c>tileBoost</c> (vanilla <c>IsTargetTileInItemRange</c>,
/// <see cref="Reach"/>), checked every tick against the real hitbox.</item>
/// <item>Out of reach → a <see cref="MoveToTask"/> sub-task to the spot <see cref="StandFinder"/> picks (with
/// <c>approachMargin</c> tiles of reach to spare), abandoned as soon as the tile is in reach. At most
/// <see cref="MaxApproaches"/> approaches per tile.</item>
/// <item>In reach → stand still, hold the tool (<see cref="HeldItemLease"/>, owned by the caller and restored when
/// its task ends), swing. Fails if the tile survives <see cref="SwingTimeoutTicks"/> of swinging.</item>
/// <item>Swings that do no damage (<see cref="SwingProgress"/>: <see cref="SwingProgress.MaxIdleSwings"/> whole swings
/// and the tile's recorded damage unchanged) mean the reach model was wrong here: step closer (one more tile of reach
/// to spare, up to <see cref="MaxCloser"/>), then give up with a reason instead of swinging until the timeout.</item>
/// </list>
/// </summary>
internal sealed class TileWorker
{
    public const int MaxApproaches = 4;
    public const int SwingTimeoutTicks = 15 * 60;

    private readonly string _name;
    private readonly Func<Player, int> _toolSlot;
    private readonly string _toolName;
    private readonly HeldItemLease _lease;
    private readonly float _approachMargin;

    /// <summary>Times the worker steps closer after swings that did nothing.</summary>
    public const int MaxCloser = 2;
    private readonly SwingProgress _swings = new();
    private int _closer;

    private TilePoint _target;
    private IReadOnlySet<TilePoint>? _pending;
    private MoveToTask? _move;
    private int _approaches, _swingTicks, _settleWait, _noWalkWait;

    /// <summary>Ticks to let the player come to rest after arriving before judging reach again.</summary>
    private const int SettleTicks = 20;
    private bool _working;

    public string? Reason { get; private set; }

    /// <summary>Light the walks to the tiles with torches (<see cref="MoveToTask.Torches"/>).</summary>
    public bool Torches { get; init; }

    /// <summary>Never stand where lava the tile lets loose could reach (<see cref="LavaRisk"/>: Hellstone mined in the
    /// Underworld, or a tile touching lava), unless the player is lava-immune (Obsidian Skin). A tile with no safe stand
    /// in reach fails with a reason starting "lava risk".</summary>
    public bool LavaGuard { get; init; }

    /// <summary>With <see cref="LavaGuard"/> and no lava immunity: never work from or walk to a stand that is itself over
    /// lava (<see cref="LavaRisk.UnsafeStand"/>: a platform over a pool, the edge of a pit with lava in it), whatever the
    /// tile; a tile with only such stands fails with a "lava risk" reason. For the LLM's own mining commands.</summary>
    public bool DryStands { get; init; }

    /// <summary>Never walk: a tile out of reach from where the player stands (once it has come to rest) fails at once
    /// (dig_column: the body stays in its column; walking there built platforms in the shaft).</summary>
    public bool NoWalk { get; init; }

    /// <summary>Falling-block awareness (<see cref="FallingBlocks"/>): prefer a stand out from under the sand/silt/slush
    /// the tile lets fall. On for every tile task; off for a column dig (the body stays in its column).</summary>
    public bool FallGuard { get; init; } = true;
    private bool _fallNoted, _fallMove, _fallSkip;
    /// <summary>Times a worker stepped out from under falling blocks before mining, since the game started.</summary>
    public static int SteppedAside { get; private set; }

    /// <summary>Reason prefix of a tile given up because every stand in reach is in lava's way.</summary>
    public const string LavaRiskReason = "lava risk";

    /// <summary>Torches placed by the walks so far.</summary>
    public int TorchesPlaced { get; private set; }

    /// <summary>Walking right now (for progress strings): the move sub-task's progress, else null.</summary>
    public string? MoveProgress => _move?.Progress;

    /// <param name="toolSlot">Inventory slot of the tool to use (-1: none).</param>
    /// <param name="approachMargin">Tiles of reach to spare when choosing where to stand (larger = closer).</param>
    public TileWorker(string name, Func<Player, int> toolSlot, string toolName, HeldItemLease lease, float approachMargin = 1f)
    {
        _name = name;
        _toolSlot = toolSlot;
        _toolName = toolName;
        _lease = lease;
        _approachMargin = approachMargin;
    }

    /// <summary>Work on a new tile. <paramref name="pending"/>: other tiles still to be broken (not stood on if avoidable).</summary>
    public void Begin(GameCtx ctx, TilePoint target, IReadOnlySet<TilePoint>? pending = null)
    {
        StopMove(ctx);
        _target = target;
        _pending = pending;
        _approaches = _swingTicks = _settleWait = _closer = _noWalkWait = 0;
        _swings.Reset();
        _working = false;
        _fallNoted = _fallSkip = false;
        Reason = null;
        LastLavaRegion = null;
    }

    /// <summary>Where lava from the current tile may go once it breaks (<see cref="LavaRisk.FlowRegion"/>, computed
    /// before the first swing from the stand), or null when the tile lets no lava loose.</summary>
    public IReadOnlySet<TilePoint>? LastLavaRegion { get; private set; }

    /// <summary>Running until <paramref name="done"/> is true (Succeeded) or it gives up (Failed, see <see cref="Reason"/>).</summary>
    public GameTaskStatus Tick(GameCtx ctx, bool done)
    {
        var p = ctx.Player;
        if (done)
        {
            StopMove(ctx);
            ControlState.Pending = default;
            return GameTaskStatus.Succeeded;
        }
        int slot = _toolSlot(p);
        if (slot < 0) return Fail(ctx, $"no {_toolName} in inventory");
        if (p.noBuilding) return Fail(ctx, "tools can't be used here (noBuilding)");

        var reach = new ReachSpec(Player.tileRangeX, Player.tileRangeY, p.inventory[slot].tileBoost);
        // Hysteresis: start swinging with a little reach to spare, keep swinging until truly out of reach. Standing
        // still on the ground nothing drifts, so the exact vanilla reach counts: tiles at the very edge of reach
        // (e.g. two rows below the feet with a copper/tin pickaxe, tileBoost -1) were otherwise never worked.
        bool settled = p.velocity.X == 0f && p.velocity.Y == 0f;
        float margin = (_working || settled ? 0f : 0.25f) + _closer;
        bool inReach = Reach.InRange(p.position.X / 16f, p.position.Y / 16f, p.width / 16f, p.height / 16f, _target, reach, margin);

        // Lava: the stand we're on must stay out of the lava's way once the tile breaks. Checked before the first swing
        // from a stand (the region is recomputed then; once swinging from a safe stand it stays safe). Lava-immune
        // (Obsidian Skin) still prefers a dry stand, since move_to never walks through lava and a flooded pit leaves
        // nowhere to stand (engine scenario 54), but works from a wet one when no dry stand is left.
        bool immune = p.lavaImmune;
        Func<TilePoint, bool>? lavaAvoid = null;
        if (LavaGuard && (!inReach || !_working))
        {
            bool releases = ReleasesLava(_target);
            LastLavaRegion = null;
            if (LavaRisk.IsSource(ctx.Grid, _target, releases))
            {
                var region = LavaRisk.FlowRegion(ctx.Grid, _target, releases);
                LastLavaRegion = region;
                var t0 = _target;
                var grid = ctx.Grid;
                lavaAvoid = s => LavaRisk.Endangers(region, t0, s, grid);
            }
        }
        // Whatever the tile: never work from a stand that is itself over lava (a platform laid over a pool, the edge
        // of a pit with lava in it) when a dry one is in reach, and never walk to one (LavaRisk.UnsafeStand).
        Func<TilePoint, bool>? standAvoid = LavaGuard && DryStands && !immune ? s => LavaRisk.UnsafeStand(ctx.Grid, s) : null;
        Func<TilePoint, bool>? liquidAvoid = lavaAvoid == null ? standAvoid
            : standAvoid == null ? lavaAvoid
            : s => lavaAvoid!(s) || standAvoid!(s);
        // Falling blocks (FallingBlocks): a tile that holds sand/silt/slush over the body, or touches a mass of it that
        // hangs over the body, is mined from a stand out from under it (a death in play: buried by silt, Suffocation).
        // A preference: with no such stand it is mined from where it can be (the dig-out reflex covers that).
        Func<TilePoint, bool>? fallAvoid = null;
        if (FallGuard && !_fallSkip && (!inReach || !_working) && (FallingBlocks.StackOn(ctx.Grid, _target) > 0 || FallingBlocks.TouchesFalling(ctx.Grid, _target)))
        {
            var t0 = _target;
            var grid = ctx.Grid;
            fallAvoid = s => FallingBlocks.Endangers(grid, t0, s);
        }
        Func<TilePoint, bool>? avoid = fallAvoid == null ? liquidAvoid
            : liquidAvoid == null ? fallAvoid
            : s => liquidAvoid!(s) || fallAvoid!(s);
        var kNow = NavMath.FromPixels(p.position.X, p.position.Y, p.velocity.X, p.velocity.Y, p.height);
        var here = NavMath.StandingTile(kNow, ctx.Grid);
        // Only judged standing on the ground: a walk that jumps over the pit came into reach mid-air, swung from a "safe"
        // airborne spot and then landed in the flooding trench (engine scenario 55, mining an Obsidian crust).
        bool grounded = p.velocity.Y == 0f && Math.Abs(p.velocity.X) < 0.5f;
        // (Lava-immune: no grounded rule; floating in a flooded pit it never stands still and would never swing.)
        if (inReach && lavaAvoid != null && ((!grounded && !immune) || (lavaAvoid(here) && (!immune || FindStand(lavaAvoid) != null))))
            inReach = false; // in reach, but airborne or in the lava's way: go to (or land on) a dry stand
        // Standing over lava (checked before the first swing from a stand): move to a dry stand if one is in reach.
        if (inReach && !_working && standAvoid != null && grounded && standAvoid(here) && FindStand(avoid) != null)
            inReach = false;

        // Under what the tile lets fall (checked before the first swing from a stand): step aside if a stand allows.
        // The walk to that stand is finished, not dropped once moving (the tile is in reach all the way).
        if (inReach && _fallMove && _move != null) inReach = false;
        else if (inReach && !_working && fallAvoid != null && grounded && fallAvoid(here) && FindStand(avoid) != null)
        {
            inReach = false;
            _fallMove = true;
            if (!_fallNoted)
            {
                _fallNoted = true;
                SteppedAside++;
                Bridge.BridgeSystem.Emit(Bridge.EventNames.Reflex, new { Kind = "falling_blocks_step_aside", Tile = new { _target.X, _target.Y }, Task = _name });
            }
        }

        if (inReach)
        {
            StopMove(ctx);
            _working = true;
            // Never break a tile with anything but the tool itself (a placed block or torch still in hand: ToolRule).
            if (!_lease.HoldNow(p, slot) || !ReferenceEquals(p.HeldItem, p.inventory[slot])
                || p.HeldItem.createTile >= 0 || p.HeldItem.createWall >= 0)
            {
                ControlState.Pending = default; // waiting for the current swing to end before switching items
                return GameTaskStatus.Running;
            }
            if (++_swingTicks > SwingTimeoutTicks)
                return Fail(ctx, $"{_target} didn't break after {SwingTimeoutTicks / 60} s of swinging");
            if (_swings.Observe(_target, p.itemAnimation, ToolReach.TileDamage(p, _target.X, _target.Y), ToolReach.TileKey(_target.X, _target.Y)))
            {
                // The game ignores these swings: out of its real reach after all, or the tool can't work this tile.
                if (++_closer > MaxCloser)
                    return Fail(ctx, $"swinging the {_toolName} at {_target} did nothing (no damage after {SwingProgress.MaxIdleSwings} swings, even from closer)");
                _swings.Reset();
                _working = false;
                ControlState.Pending = default;
                return GameTaskStatus.Running; // next tick: out of reach with the bigger margin → approach closer
            }
            ControlState.Pending = new ControlIntent { UseItem = true, CursorTile = _target };
            return GameTaskStatus.Running;
        }

        _working = false;
        _swings.Reset();
        // Just arrived: while still sliding the 0.25-tile margin applies, so a tile at the very edge of reach looks
        // out of reach for a few ticks. Re-approaching then "arrived" instantly and burned every approach within a
        // few ticks of stopping (seen in game). Wait for the player to settle first.
        if (_move == null && _settleWait > 0 && !settled)
        {
            _settleWait--;
            ControlState.Pending = default;
            return GameTaskStatus.Running;
        }
        if (_move == null && NoWalk)
        {
            ControlState.Pending = default;
            if (!settled && ++_noWalkWait < 120) return GameTaskStatus.Running; // falling to the next floor first
            return Fail(ctx, lavaAvoid != null
                ? $"{LavaRiskReason}: lava could reach the stand once {_target} breaks (this task doesn't walk to another stand)"
                : $"{_target} is out of reach from {here} (this task doesn't walk)");
        }
        if (_move == null)
        {
            if (++_approaches > MaxApproaches) return Fail(ctx, $"couldn't get within reach of {_target}");
            var stand = FindStand(avoid);
            // No stand out from under the falling blocks: any stand the lava rules allow.
            if (stand == null && fallAvoid != null) stand = FindStand(liquidAvoid);
            if (stand == null && lavaAvoid != null)
            {
                // Digging toward the tile itself would walk into the lava's way.
                if (!immune)
                    return Fail(ctx, $"{LavaRiskReason}: lava from {_target} would reach every stand in reach, or the stand is over lava (mine it from above or beside with a block between, or drink an Obsidian Skin Potion for lava immunity)");
                stand = FindStand(null);
            }
            else if (stand == null && standAvoid != null && FindStand(null) != null)
                // Stands exist, but each is over lava (a platform over a pool, a pit's edge): no walking out there.
                return Fail(ctx, $"{LavaRiskReason}: every stand in reach of {_target} is over lava (mine it from solid ground beside or above it, or drink an Obsidian Skin Potion for lava immunity)");
            // No known spot (e.g. the tile is buried in rock): head for the tile itself and let the pathfinder dig.
            // A stand spot is exact: it can sit at the very edge of reach, and stopping a tile short (tolerance 1)
            // left the tile out of reach while every re-approach "arrived" instantly at the same spot (seen in game:
            // "couldn't get within reach" after 4 approaches from far away).
            _move = stand is { } st
                ? new MoveToTask(st, allowDig: true, allowBuild: true, tolerance: 0, name: _name) { Torches = Torches }
                // No spot at all (the tile is out of reach behind rock): dig toward it; the path digs the body out,
                // usually through the target itself (seen in game: ore 4 tiles into a shaft wall).
                : new MoveToTask(_target, allowDig: true, allowBuild: true, tolerance: 1, name: _name) { DigToGoal = true, Torches = Torches };
        }

        var status = _move.Tick(ctx);
        if (status == GameTaskStatus.Running) return GameTaskStatus.Running;
        string? why = _move.Reason;
        TorchesPlaced += _move.TorchesPlaced;
        _move = null; // it cleaned up after itself
        bool aside = _fallMove;
        _fallMove = false;
        ControlState.Pending = default;
        if (status == GameTaskStatus.Failed && aside)
        {
            _fallSkip = true; // no way out from under: mine it from here (the dig-out reflex covers the rest)
            return GameTaskStatus.Running;
        }
        if (status == GameTaskStatus.Failed) return Fail(ctx, $"can't reach {_target}: {why}");
        _settleWait = SettleTicks;
        return GameTaskStatus.Running; // arrived: re-check reach once settled

        // Prefer a spot with reach to spare; fall back to the exact edge of reach before giving up on stands.
        // A non-swimmer can't use a spot with the head under water (move_to refuses it: it would drown).
        TilePoint? FindStand(Func<TilePoint, bool>? avoid)
        {
            bool headUnderOk = Nav.ProfileBuilder.CanSwim(p) || Reflexes.CanBreatheInLiquid(p);
            bool canBuild = HeldItemLease.BuildItemCount(p) > 0;
            float approach = _approachMargin + _closer;
            return StandFinder.Best(ctx.Grid, here, _target, reach, _pending, approach, headUnderOk: headUnderOk, avoid: avoid)
                   ?? (approach > 1f ? StandFinder.Best(ctx.Grid, here, _target, reach, _pending, Math.Max(1f, _closer), headUnderOk: headUnderOk, avoid: avoid) : null)
                   ?? StandFinder.Best(ctx.Grid, here, _target, reach, _pending, margin: _closer, headUnderOk: headUnderOk, avoid: avoid)
                   // Nowhere to stand (e.g. ore beside a 2-wide shaft, loot at the bottom of a pool): a spot whose
                   // floor move_to can build, with reach to spare if there is one.
                   ?? (canBuild
                       ? StandFinder.Best(ctx.Grid, here, _target, reach, _pending, approach, buildSupport: true, headUnderOk: headUnderOk, avoid: avoid)
                         ?? StandFinder.Best(ctx.Grid, here, _target, reach, _pending, margin: _closer, buildSupport: true, headUnderOk: headUnderOk, avoid: avoid)
                       : null);
        }
    }

    /// <summary>Hellstone mined in the Underworld leaves half a tile of lava (wiki "Hellstone"; engine scenario 50).
    /// A few rows of margin above the layer's top: better a needless detour than a burn.</summary>
    public static bool ReleasesLava(TilePoint t) =>
        WorldGen.InWorld(t.X, t.Y) && Main.tile[t.X, t.Y].HasTile && Main.tile[t.X, t.Y].TileType == Terraria.ID.TileID.Hellstone
        && t.Y >= Main.UnderworldLayer - 10;

    public void Cancel(GameCtx ctx)
    {
        StopMove(ctx);
        ControlState.Pending = default;
    }

    private GameTaskStatus Fail(GameCtx ctx, string reason)
    {
        Reason = reason;
        Cancel(ctx);
        return GameTaskStatus.Failed;
    }

    private void StopMove(GameCtx ctx)
    {
        TorchesPlaced += _move?.TorchesPlaced ?? 0;
        _move?.OnCancel(ctx);
        _move = null;
        _fallMove = false;
    }
}
