using System.Diagnostics;
using LlmPlayer.Control;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Observe;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Tasks;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace LlmPlayer.Observe;

/// <summary>
/// Glue for Core's <see cref="PlayMetrics"/> (get_metrics): one <see cref="Sample"/> per tick the AI drives
/// (TaskHost), one-line <c>Note…</c> calls at existing points (path adopted / dropped, hit, kill, death, stall cancel,
/// dodge, item left behind, craft dropped), and a <c>[metrics]</c> line in the client log every 5 minutes of wall
/// time. Fair: only the player's own body, controls and the tiles touching it; hostiles only when visible (the same
/// check auto-defend uses). Main thread only.
/// </summary>
public static class PlayMetricsHost
{
    public static readonly PlayMetrics M = new();

    public const double LogEveryS = 300;
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static double _lastMs = -1, _lastLogS;
    private static bool _sampledSinceLog;
    private static IGameTask<GameCtx>? _task;
    private static int _runId, _placeableSeen;
    private static readonly SwingJudge Swings = new();
    private static Weapon? _weapon;
    private static int _weaponItem = -1, _weaponAge;

    // ---- one-line hooks ---------------------------------------------------------------------------------------------

    /// <summary>The evasion ticked (Reflexes.Dodge, AttackTask).</summary>
    public static void NoteEvasion(bool started, bool evading) => M.NoteEvasion(started, evading);

    /// <summary>A movement task adopted a new path; <paramref name="replaced"/> = the follower it replaced while still
    /// being followed (null when the old one had been dropped).</summary>
    public static void NotePlan(PathFollower follower, PathFollower? replaced, bool newWalk = false)
    {
        try { M.NotePlan(follower.Remaining.Select(s => s.Pos), replaced?.Remaining.Select(s => s.Pos), newWalk); }
        catch (Exception e) { LlmPlayerMod.Log($"metrics: {e.Message}"); }
    }

    public static void NoteDropped(PathFollower follower)
    {
        try { M.NoteRouteDropped(follower.Remaining.Select(s => s.Pos)); }
        catch (Exception e) { LlmPlayerMod.Log($"metrics: {e.Message}"); }
    }

    public static void NoteHit(Player p, Player.HurtInfo info)
    {
        var r = info.DamageSource;
        var src = r.SourceProjectileType > 0 ? HitSource.Projectile : r.SourceNPCIndex >= 0 ? HitSource.Contact : HitSource.Other;
        var (x, y) = StateReader.StandingTile(p);
        M.NoteHit(info.Damage, src, ShaftShape.HitInShaft(Solid, x, y, FromAbove(p, r)), Main.GameUpdateCount);
    }

    /// <summary>The hitter was above the head: an NPC whose centre is above the body's top, or a shot coming down from
    /// above it (<see cref="ShaftShape"/>: enemies dropping into a shaft, not walking in on the same level).</summary>
    private static bool FromAbove(Player p, Terraria.DataStructures.PlayerDeathReason r)
    {
        if (r.SourceProjectileType > 0)
        {
            int i = r.SourceProjectileLocalIndex;
            return i >= 0 && i < Main.maxProjectiles && Main.projectile[i] is { active: true } pr
                   && pr.Center.Y < p.position.Y && pr.velocity.Y > 0f;
        }
        return r.SourceNPCIndex >= 0 && r.SourceNPCIndex < Main.maxNPCs && Main.npc[r.SourceNPCIndex].Center.Y < p.position.Y;
    }

    public static void NoteFinished(TaskReport r) =>
        M.NoteFinished(r.Name, r.Status == GameTaskStatus.Succeeded ? 0 : r.Status == GameTaskStatus.Failed ? 1 : 2);

    // ---- the tick ---------------------------------------------------------------------------------------------------

    /// <summary>Once per tick while the AI drives, before the reflexes and the task act: the state the last update left
    /// (velocity, the controls that were applied, the task and reflex that applied them).</summary>
    public static void Sample(Player p, IGameTask<GameCtx>? task, bool reflexOwned)
    {
        try
        {
            // Gaps (the character waiting for the LLM): a task running ends one; a death doesn't count as one.
            if (p.dead) M.NoteGapAbort();
            else if (task != null) M.NoteTaskActive(Main.GameUpdateCount);
            SampleCore(p, task, reflexOwned);
        }
        catch (Exception e)
        {
            // Never break play over a metric.
            LlmPlayerMod.Log($"metrics: sample failed: {e.Message}");
        }
    }

    private static PathFollower? _follower;
    private static int _sincePlan, _sinceReflex = 100000, _sinceWork = 100000;
    private static PathStep? _stepWas;

    private static void SampleCore(Player p, IGameTask<GameCtx>? task, bool reflexOwned)
    {
        double ms = Clock.Elapsed.TotalMilliseconds;
        double wall = _lastMs < 0 ? 0 : ms - _lastMs;
        _lastMs = ms;
        if (!ReferenceEquals(task, _task))
        {
            _task = task;
            if (task != null) _runId++;
        }
        var intent = ControlState.Pending;
        var (tx, ty) = StateReader.StandingTile(p);
        string kind = task?.Name ?? "idle";
        if (reflexOwned)
            kind = Reflexes.Defending ? "auto-defend" : Reflexes.Surfacing ? "surfacing" : AutoPickup.Active ? "auto-pickup" : "reflex";

        var follower = PathOverlayState.Follower;
        bool onPath = !reflexOwned && task != null && follower != null && follower.RemainingSteps > 0;
        // For the stop metric's causes: how long the path has been followed, how long since a reflex had the controls.
        if (!ReferenceEquals(follower, _follower))
        {
            _follower = follower;
            _sincePlan = 0;
        }
        else if (_sincePlan < 100000) _sincePlan++;
        _sinceReflex = reflexOwned ? 0 : Math.Min(100000, _sinceReflex + 1);
        string? stopCause = onPath
            ? StopCause.Of(_sincePlan, _sinceReflex, task!.Progress?.StartsWith("placing a torch", StringComparison.Ordinal) == true, follower!.Remaining)
            : null;
        // A step that worked a tile, a door, a rope or a hook just ended (the landing on a platform just placed ...).
        var stepNow = onPath ? follower!.CurrentStep : null;
        if (_stepWas is { } was && stepNow?.Pos != was.Pos && PlannedStop.IsWork(was.Kind)) _sinceWork = 0;
        else if (_sinceWork < 100000) _sinceWork++;
        _stepWas = stepNow;
        bool plannedWait = false;
        if (onPath)
        {
            var step = follower!.CurrentStep;
            plannedWait = p.itemAnimation > 0
                || step is { } st && (st.Kind is not (MoveKind.Walk or MoveKind.Jump or MoveKind.StepUp or MoveKind.Fall or MoveKind.DropThrough)
                                      || st.Pos.X == tx && st.Pos.Y != ty // straight up / down
                                      // a drop through a platform stack lands on each platform (vanilla, even with Down
                                      // held): instance 0 counted 84-106 "full stops" (DropThrough) down one shaft
                                      || st.Kind == MoveKind.DropThrough && st.Pos.X == tx)
                || follower.FinalPos is { } end && Math.Max(Math.Abs(end.X - tx), Math.Abs(end.Y - ty)) <= 3
                || PlannedStop.BeforeWork(follower.Remaining, tx, ty)
                || _sinceWork <= PlannedStop.AfterWorkTicks;
        }
        var held = p.HeldItem;
        bool weaponUse = p.itemAnimation > 0 && held != null && !held.IsAir && CombatKit.IsWeapon(held);
        int placeable = Control.AiModPlayer.PlaceableBreakSwings;
        int placeableDelta = Math.Max(0, placeable - _placeableSeen);
        _placeableSeen = placeable;

        var s = new MetricSample
        {
            Kind = kind,
            RunId = task != null ? _runId : 0,
            RunKind = task?.Name,
            X = p.position.X / 16f,
            Y = p.position.Y / 16f,
            TileX = tx,
            TileY = ty,
            VelX = p.velocity.X,
            VelY = p.velocity.Y,
            MaxSpeed = Math.Max(Math.Max(p.maxRunSpeed, p.accRunSpeed), 0.5f),
            RunAccel = Math.Max(p.runAcceleration, 0.01f),
            OnPath = onPath,
            PlannedWait = plannedWait,
            StopCause = stopCause,
            AirMode = onPath ? follower!.AirMode : null,
            OnRope = p.pulley,
            Flat = !p.wet && FlatUnder(tx, ty),
            InWeb = InWeb(p),
            Hittable = !p.dead && Hittable(p),
            Dead = p.dead,
            WeaponUse = weaponUse,
            JumpHeld = intent.Jump,
            LowCeiling = intent.Jump && p.velocity.Y == 0f && LowCeiling(tx, ty),
            NoInput = !intent.Left && !intent.Right && !intent.Jump && !intent.Down && !intent.Up && !intent.UseItem && !intent.Hook
                      && p.itemAnimation == 0,
            MoveKey = intent.Left ? -1 : intent.Right ? 1 : 0,
            PlaceableSwings = placeableDelta,
            WallMs = wall,
        };
        JudgeSwing(p, held, intent.CursorTile, kind, reflexOwned);
        M.Sample(s, Main.GameUpdateCount);
        _sampledSinceLog = true;
        if (ms / 1000 - _lastLogS >= LogEveryS)
        {
            _lastLogS = ms / 1000;
            if (_sampledSinceLog) LlmPlayerMod.Log(M.LogLine("10m"));
            _sampledSinceLog = false;
        }
    }

    /// <summary>Judge tool swings (<see cref="SwingJudge"/>): did the update just run change the tile under the cursor it
    /// used? The tile as it was before the update comes from <see cref="AfterControls"/>.</summary>
    private static void JudgeSwing(Player p, Item? held, TilePoint? cursor, string kind, bool reflex)
    {
        bool tool = held != null && !held.IsAir && (held.pick > 0 || held.axe > 0 || held.hammer > 0);
        bool landed = false;
        if (cursor is { } w && _baseTile == w && WorldGen.InWorld(w.X, w.Y))
        {
            int damage = ToolReach.TileDamage(p, w.X, w.Y), key = ToolReach.TileKey(w.X, w.Y);
            bool has = Main.tile[w.X, w.Y].HasTile;
            landed = damage > _baseDamage || key != _baseKey || has != _baseHas;
        }
        _baseTile = null; // used once (a stale one after the user drove must not count)
        // Only tools are judged: a weapon that took the hand (auto-defend, passing fire) cuts the swing under way.
        bool weapon = held != null && !held.IsAir && !tool && held.damage > 0;
        bool? ok = Swings.Observe(p.itemAnimation, tool, cursor, landed, kind, reflex, weapon);
        if (ok is { } v)
        {
            M.NoteToolSwing(v, Swings.JudgedOwner);
            // One line now and then, for finding out from a real session's log which swings those were.
            if (!v && _swingTile is { } t && Clock.Elapsed.TotalSeconds - _lastDeadLogS >= 10)
            {
                _lastDeadLogS = Clock.Elapsed.TotalSeconds;
                LlmPlayerMod.Log($"[metrics] dead tool swing ({Swings.JudgedOwner}): {_swingTool ?? held?.Name} at ({t.X},{t.Y}) " +
                    $"tile {ToolReach.TileKey(t.X, t.Y)}, from ({p.position.X / 16f:0.0},{p.position.Y / 16f:0.0}), " +
                    $"in reach {ToolReach.InReach(p, p.selectedItem, t.X, t.Y)}, protected {Safety.Protection.IsProtected(t.X, t.Y)}");
            }
        }
        if (tool && cursor != null && p.itemAnimation > _prevSwingAnim)
        {
            _swingTile = cursor; // where the next judged swing began
            _swingTool = held?.Name; // and with which tool (the hand may hold something else when it is judged)
        }
        _prevSwingAnim = p.itemAnimation;
    }

    /// <summary>After the reflexes and the task set the controls for the coming update (TaskHost, end of the tick): the
    /// tile under that cursor as it is before the update, so the next <see cref="Sample"/> sees whether the update's
    /// hit changed it.</summary>
    public static void AfterControls(Player p)
    {
        try
        {
            var c = ControlState.Pending.CursorTile;
            _baseTile = c;
            if (c is { } w && WorldGen.InWorld(w.X, w.Y))
            {
                _baseDamage = ToolReach.TileDamage(p, w.X, w.Y);
                _baseKey = ToolReach.TileKey(w.X, w.Y);
                _baseHas = Main.tile[w.X, w.Y].HasTile;
            }
        }
        catch (Exception e) { LlmPlayerMod.Log($"metrics: {e.Message}"); }
    }

    private static TilePoint? _baseTile, _swingTile;
    private static int _baseDamage, _baseKey, _prevSwingAnim;
    private static bool _baseHas;
    private static double _lastDeadLogS = -10;
    private static string? _swingTool;

    /// <summary>Feet on flat ground: no slope or half block under either foot, at least one solid.</summary>
    private static bool FlatUnder(int x, int y)
    {
        bool any = false;
        for (int c = x; c <= x + 1; c++)
        {
            if (!WorldGen.InWorld(c, y + 1)) return false;
            var t = Main.tile[c, y + 1];
            if (!t.HasTile || !(Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType])) continue;
            if (t.IsHalfBlock || t.Slope != Terraria.ID.SlopeType.Solid) return false;
            any = true;
        }
        return any;
    }

    /// <summary>A cobweb touching the hitbox (for tasks that report where their web ticks come from).</summary>
    public static bool TouchesWeb(Player p) => InWeb(p);

    /// <summary>A cobweb touching the hitbox (vanilla's sticky tile).</summary>
    private static bool InWeb(Player p)
    {
        int x0 = (int)(p.position.X / 16f), x1 = (int)((p.position.X + p.width - 1) / 16f);
        int y0 = (int)(p.position.Y / 16f), y1 = (int)((p.position.Y + p.height - 1) / 16f);
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                if (WorldGen.InWorld(x, y) && Main.tile[x, y] is { HasTile: true } t && t.TileType == TileID.Cobweb) return true;
        return false;
    }

    /// <summary>A solid tile 1-2 rows above the head (head = feet row - 2).</summary>
    private static bool LowCeiling(int x, int y)
    {
        for (int c = x; c <= x + 1; c++)
            for (int r = y - 4; r <= y - 3; r++)
                if (WorldGen.InWorld(c, r) && Main.tile[c, r] is { HasTile: true } t && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType])
                    return true;
        return false;
    }

    private static bool Solid(int x, int y) =>
        WorldGen.InWorld(x, y) && Main.tile[x, y] is { HasTile: true } t && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];

    /// <summary>A visible hostile the weapon in hand (else auto-defend's, else the best one) can hit right now
    /// (<see cref="CombatKit.NearestThreat"/>: melee reach, or ranged range with line of sight).</summary>
    private static bool Hittable(Player p)
    {
        var held = p.HeldItem;
        int key = held != null && !held.IsAir && CombatKit.IsWeapon(held) ? p.selectedItem : -1;
        if (key != _weaponItem || ++_weaponAge > 120 || _weapon != null && !ReferenceEquals(_weapon.Item, p.inventory[_weapon.Slot]))
        {
            _weaponItem = key;
            _weaponAge = 0;
            _weapon = key >= 0 && CombatKit.Candidate(p, key) is { } c ? new Weapon(key, p.inventory[key], c)
                : Reflexes.DefendWeapon is { } dw && CombatKit.Locate(p, dw) is >= 0 and var slot && CombatKit.Candidate(p, slot) is { } dc
                    ? new Weapon(slot, p.inventory[slot], dc)
                    : CombatKit.BestWeapon(p);
        }
        return _weapon != null && CombatKit.NearestThreat(p, _weapon) != null;
    }

    // ---- the command ------------------------------------------------------------------------------------------------

    public static MetricsReport Report(string window, bool reset)
    {
        var r = M.Report(window);
        if (reset) M.Reset();
        return r;
    }
}
