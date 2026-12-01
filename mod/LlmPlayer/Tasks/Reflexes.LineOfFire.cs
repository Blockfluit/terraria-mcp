using LlmPlayer.Bridge;
using LlmPlayer.Control;
using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Tasks;
using LlmPlayer.Observe;
using Terraria;

namespace LlmPlayer.Tasks;

public static partial class Reflexes
{
    // ---- line of fire (ShooterAnswer) -------------------------------------------------------------------------

    private static readonly ShooterAnswer Shooter = new();
    private static MoveToTask? _shooterWalk;
    private static ShooterMove _shooterMove;
    private static long _shooterWalkStart;
    private static int _shooterId = -1;
    private static uint _shooterSeenShot, _shotAtTick;
    private static bool _shotAtLast;
    private static (uint Tick, int Id) _fireArrived = (0, -1);
    private const int FireArrivedTicks = 5 * 60;

    /// <summary>Line-of-fire walks since the game started: to a stand with a straight shot / out of the shooter's line.</summary>
    public static int LineOfFireSteps { get; private set; }
    public static int LineOfFireHides { get; private set; }

    /// <summary>True while the line-of-fire reflex walks (the paused task waits; DefendStall does not release it).</summary>
    public static bool ShooterActive => _shooterWalk != null;

    /// <summary>
    /// A shooter that hit (or shot at: an incoming projectile) the player within <see cref="ShooterAnswer.HitMemoryTicks"/> and that the defence can't shoot
    /// from here (its arrows arc over a lip the straight shot hits, a ledge's corner is in the way): walk to the nearest
    /// stand within <see cref="LineOfFire.SearchTiles"/> with a straight line of fire (<see cref="LineOfFire.ShotStands"/>;
    /// safe, off rims, no digging), where auto-defend then shoots it; with none, walk out of its line of fire (a stand
    /// it can't shoot at, vanilla's own check) and tell the LLM (sticky recent event). Over idle, wait and every task
    /// auto-defend pauses (mine_vein, explore_caves, move_to...): the task waits and resumes after. Seen in instance 0:
    /// a Skeleton Archer hit the bot three times at a Cobalt vein; the defence had no target ("engaged without a target:
    /// shot"), the stall guard released the task ("can't reach them") and nothing shot back. Hits from a shooter nobody
    /// sees stop the task and take cover (<see cref="StartCoverWalk"/>). True = owns the controls.
    /// </summary>
    private static bool ShooterTick(Player p, IGameTask<GameCtx>? task, NPC? threat, bool shotAt, bool allowed, bool nearRim)
    {
        var shot = CombatKit.LastShotHit;
        bool hit = shot.Tick != 0 && shot.Tick != _shooterSeenShot && shot.Tick <= Main.GameUpdateCount;
        if (hit) _shooterSeenShot = shot.Tick;
        bool realHit = hit;
        // A hostile shot on its way in counts too (it may miss: the next one may not).
        bool newShotAt = shotAt && !_shotAtLast;
        _shotAtLast = shotAt;
        if (shotAt) { hit = true; _shotAtTick = Main.GameUpdateCount; }
        if (CombatKit.TicksSinceHitNpc <= 1) Shooter.Answered();
        if (!allowed || p.dead)
        {
            if (_shooterWalk != null) EndShooterWalk(p, "interrupted");
            Shooter.Tick(new ShooterInputs(hit, false, false));
            return false;
        }

        if (_shooterWalk != null)
        {
            Shooter.Tick(new ShooterInputs(hit, false, true));
            var n = _shooterId >= 0 ? Main.npc[_shooterId] : null;
            bool gone = n == null || !n.active || n.life <= 0;
            // The defence has a target with a clear shot now (this stand, or one on the way): stop and let it shoot.
            if (_shooterMove == ShooterMove.ToFire && (threat != null || gone))
            {
                EndShooterWalk(p, gone ? "shooter gone" : "line of fire");
                return false;
            }
            if (Shooter.TimedOut(_shooterWalkStart))
            {
                EndShooterWalk(p, "timed out");
                return false;
            }
            var ctx = new GameCtx { Player = p, Grid = new GameTileGrid(p) };
            var st = _shooterWalk.Tick(ctx);
            NotePause(task, "line of fire", n?.GivenOrTypeName);
            if (st == GameTaskStatus.Running) return true;
            _shooterWalk = null; // it cleaned up after itself
            bool ok = st == GameTaskStatus.Succeeded;
            var was = _shooterMove;
            if (ok && was == ShooterMove.ToFire) _fireArrived = (Main.GameUpdateCount, _shooterId);
            EndShooterWalk(p, ok ? "arrived" : "walk failed");
            ControlState.Pending = default;
            // No way to any stand with a shot (they were up on a ledge, across a gap): out of its line instead.
            if (!ok && was == ShooterMove.ToFire && !gone) StartShooterWalk(p, task, n!, hideOnly: true);
            return true;
        }

        // The cheap gate first: no projectile hit in a while, nothing to do.
        bool recent = (shot.Tick != 0 && Main.GameUpdateCount - shot.Tick <= ShooterAnswer.HitMemoryTicks)
            || (_shotAtTick != 0 && Main.GameUpdateCount - _shotAtTick <= ShooterAnswer.HitMemoryTicks);
        NPC? s = recent && threat == null && _weapon is { Style: WeaponStyle.Ranged } ? BlockedShooter(p, shot) : null;
        bool start = Shooter.Tick(new ShooterInputs(hit, s != null, false));
        // Hits keep coming from a shooter nobody sees (a Skeleton Archer in a dark cavern: instance 0 took 6 hits, ~340
        // life, in ~10 s while explore_caves kept tunnelling): stop the task and get behind cover at once.
        // Not next to a fatal drop (a hellbridge's tip): the rim back-off and the under-fire reflex's rules hold there.
        if ((realHit || newShotAt) && !nearRim && threat == null && s == null && !AnyShooterVisible(p)
            && (realHit ? Shooter.UnseenHit() : Shooter.UnseenShotAt()))
            return StartCoverWalk(p, task, realHit ? shot : IncomingAsShot());
        if (!start || s == null) return false;
        // Just arrived at a stand that was meant to have a shot at this one and still none (it moved, the line was
        // misjudged): out of its line instead of walking from stand to stand (seen in the engine: 20 walks, no shot).
        bool again = _fireArrived.Id == s.whoAmI && Main.GameUpdateCount - _fireArrived.Tick < FireArrivedTicks;
        return StartShooterWalk(p, task, s, hideOnly: again);
    }

    /// <summary>The nearest visible hostile projectile coming at the player, as a <see cref="CombatKit.ShotHit"/> (its
    /// velocity gives the direction it comes from); the last hit if none.</summary>
    private static CombatKit.ShotHit IncomingAsShot()
    {
        var p = Main.LocalPlayer;
        var screen = Visibility.Screen;
        Projectile? best = null;
        float bd = float.MaxValue;
        foreach (var pr in Main.projectile)
        {
            if (!pr.active || !pr.hostile || pr.damage <= 0 || !Visibility.IsEntityVisible(pr, screen, p)) continue;
            float d = (pr.Center - p.Center).Length();
            if (d < bd) { bd = d; best = pr; }
        }
        if (best == null) return CombatKit.LastShotHit;
        return new CombatKit.ShotHit(Main.GameUpdateCount, Terraria.Lang.GetProjectileName(best.type).Value, 0,
            (int)(best.Center.X / 16f), (int)(best.Center.Y / 16f), best.velocity.X, best.velocity.Y);
    }

    /// <summary>A visible hostile shooter within the shooter range (the defence or the line-of-fire walk answers it).</summary>
    private static bool AnyShooterVisible(Player p)
    {
        var screen = Visibility.Screen;
        foreach (var n in Main.npc)
            if (n.active && n.life > 0 && (CombatKit.IsShooter(n) || CombatKit.LosShooter(n)) && Visibility.IsEntityVisible(n, screen, p)
                && CombatKit.Offset(p, n).Length() <= ThreatRules.RangedShooterDefendTiles) return true;
        return false;
    }

    /// <summary>Times the player took cover from an unseen shooter since the game started.</summary>
    public static int UnseenCovers { get; private set; }

    /// <summary>
    /// <see cref="ShooterAnswer.UnseenHits"/> projectile hits within <see cref="ShooterAnswer.UnseenWindowTicks"/> and no
    /// shooter in view: the running task is stopped and the player walks to the nearest stand within
    /// <see cref="LineOfFire.SearchTiles"/> with a solid block between it and where the shots come from
    /// (<see cref="LineOfFire.GuessSource"/>: back along the last arrow's flight, which is fair: the arrow touched the
    /// body), then a sticky recent event tells the LLM the direction (light toward it, or leave). Without cover nearby
    /// the under-fire reflex (torch, blind fire, backing off) goes on as before.
    /// </summary>
    private static bool StartCoverWalk(Player p, IGameTask<GameCtx>? task, CombatKit.ShotHit shot)
    {
        var grid = new GameTileGrid(p);
        var here = Standing(p, grid);
        float cx = p.Center.X / 16f, cy = p.Center.Y / 16f;
        var (sx, sy) = LineOfFire.GuessSource(cx, cy, shot.VX, shot.VY);
        int dx = (int)MathF.Round(sx - cx), dy = (int)MathF.Round(sy - cy);
        var cover = LineOfFire.CoverStands(grid, here, sx, sy, SafeFall(p));
        string stopped = "";
        if (task != null && PhaseOf(task) == TaskPhase.Defendable)
        {
            stopped = $"; {task.Name} was stopped";
            TaskHost.Cancel($"under fire from an unseen shooter ({shot.Name}) from direction ({dx},{dy}): taking cover");
            task = null;
        }
        UnseenCovers++;
        string where = cover.Count > 0 ? $"taking cover at ({cover[0].X},{cover[0].Y})" : $"no cover within {LineOfFire.SearchTiles} tiles";
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "unseen_shooter", Source = shot.Name, Dx = dx, Dy = dy, X = here.X, Y = here.Y,
            Cover = cover.Count > 0 ? new { cover[0].X, cover[0].Y } : null, Stopped = stopped.Length > 0 });
        RecentEvents.Add($"unseen shooter: {shot.Name}s keep coming (hits or dodged shots) at ({here.X},{here.Y}), " +
            $"coming from direction ({dx},{dy}) and nothing in view to shoot back{stopped}; {where} - light toward it (place a torch that way), " +
            "go around, or leave this area", sticky: true);
        LlmPlayerMod.Log($"[reach] unseen shooter {shot.Name} from ({dx},{dy}) at ({here.X},{here.Y}): {where}{stopped}");
        if (cover.Count == 0) return false;
        _shooterWalk = new MoveToTask(cover[0], allowDig: false, allowBuild: false, tolerance: 0, name: "take_cover")
        {
            GoalSet = new HashSet<TilePoint>(cover), PlatformReserve = 0,
        };
        _shooterMove = ShooterMove.Hide;
        _shooterId = -1;
        _shooterWalkStart = Shooter.Now;
        StopFire();
        return true;
    }

    /// <summary>The visible shooter (<see cref="CombatKit.IsShooter"/> / <see cref="CombatKit.LosShooter"/>) within the
    /// shooter range that can shoot the player (vanilla's Collision.CanHit, or it is on the side the last shot came from)
    /// but the player's straight shot can't reach (<see cref="CombatKit.ShotClear"/>); nearest first. Null if none.</summary>
    private static NPC? BlockedShooter(Player p, CombatKit.ShotHit shot)
    {
        var screen = Visibility.Screen;
        NPC? best = null;
        float bd = float.MaxValue;
        foreach (var n in Main.npc)
        {
            if (!n.active || n.life <= 0 || n.boss || !(CombatKit.IsShooter(n) || CombatKit.LosShooter(n))) continue;
            if (!TargetRules.IsAttackable(CombatKit.Traits(n)) || !Visibility.IsEntityVisible(n, screen, p)) continue;
            float d = CombatKit.Offset(p, n).Length();
            if (d > ThreatRules.RangedShooterDefendTiles || d >= bd) continue;
            int side = Math.Sign(n.Center.X - p.Center.X);
            bool canShoot = Collision.CanHit(n.position, n.width, n.height, p.position, p.width, p.height)
                || shot.FromDir == 0 || shot.FromDir == side;
            if (!canShoot || (CombatKit.LineOfSight(p, n) && CombatKit.ShotClear(p, n))) continue;
            best = n;
            bd = d;
        }
        return best;
    }

    private static bool StartShooterWalk(Player p, IGameTask<GameCtx>? task, NPC n, bool hideOnly = false)
    {
        var grid = new GameTileGrid(p);
        var here = Standing(p, grid);
        int safeFall = SafeFall(p);
        string name = n.GivenOrTypeName;
        int nx = (int)(n.position.X / 16f), ny = (int)((n.position.Y + n.height) / 16f) - 1;
        float stop = Math.Min(n.width, n.height) / 32f;
        var fire = hideOnly ? new List<TilePoint>() : LineOfFire.ShotStands(grid, here, n.Center.X / 16f, n.Center.Y / 16f,
            ThreatRules.RangedShooterDefendTiles, safeFall, LineOfFire.SearchTiles, stop);
        // The raw-tile line check the defence's own target test uses (vanilla CanHitLine) must agree too.
        fire.RemoveAll(st =>
        {
            var (cx, cy) = LineOfFire.Centre(st);
            var pos = new Microsoft.Xna.Framework.Vector2(cx * 16f - p.width / 2f, cy * 16f - p.height / 2f);
            return !Collision.CanHitLine(pos, p.width, p.height, n.position, n.width, n.height);
        });
        var move = ShooterMove.ToFire;
        List<TilePoint> goals = fire;
        if (goals.Count == 0)
        {
            move = ShooterMove.Hide;
            goals = LineOfFire.Stands(grid, here, LineOfFire.SearchTiles, safeFall, st =>
            {
                var (cx, cy) = LineOfFire.Centre(st);
                var pos = new Microsoft.Xna.Framework.Vector2(cx * 16f - p.width / 2f, cy * 16f - p.height / 2f);
                return !Collision.CanHit(n.position, n.width, n.height, pos, p.width, p.height);
            });
        }
        // A task that keeps walking back into the line of a shooter nobody can hit from here is stopped (hides only).
        if (move == ShooterMove.Hide && Shooter.Started(hide: true) && task != null && PhaseOf(task) == TaskPhase.Defendable)
        {
            string why = $"{name} at ({nx},{ny}) kept shooting {task.Name} from where no straight shot reaches it " +
                $"({ShooterAnswer.LoopTries} times in {ShooterAnswer.LoopTicks / 60} s, no stand within {LineOfFire.SearchTiles} tiles has a shot at it): dig toward it, attack it from another side, or leave";
            RecentEvents.Add($"{task.Name} was stopped - {why}", sticky: true);
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "line_of_fire_give_up", Name = name, X = nx, Y = ny, Stopped = task.Name });
            TaskHost.Cancel(why);
            task = null;
        }
        else if (move == ShooterMove.ToFire) Shooter.Started(hide: false);
        if (goals.Count == 0)
        {
            Shooter.Ended();
            Report(new { Kind = "line_of_fire", Name = name, X = nx, Y = ny, Move = "none", Paused = task?.Name },
                $"reflex: {name} at ({nx},{ny}) shoots you; no stand within {LineOfFire.SearchTiles} tiles has a straight shot at it or is out of its line - dig toward it, place a block between, or leave");
            return false;
        }
        var goal = goals[0];
        _shooterWalk = new MoveToTask(goal, allowDig: false, allowBuild: false, tolerance: 0, name: "line_of_fire")
        {
            GoalSet = new HashSet<TilePoint>(goals), PlatformReserve = 0,
        };
        _shooterMove = move;
        _shooterId = n.whoAmI;
        _shooterWalkStart = Shooter.Now;
        StopFire();
        if (move == ShooterMove.ToFire)
        {
            LineOfFireSteps++;
            Report(new { Kind = "line_of_fire", Name = name, X = nx, Y = ny, Move = "to_fire", Goal = new { goal.X, goal.Y }, Stands = goals.Count, Paused = task?.Name },
                $"reflex: {name} at ({nx},{ny}) shoots you and no straight shot reaches it from here - stepping to ({goal.X},{goal.Y}) to shoot back"
                + (task != null ? $" (paused {task.Name})" : ""));
        }
        else
        {
            LineOfFireHides++;
            BridgeSystem.Emit(EventNames.Reflex, new { Kind = "line_of_fire", Name = name, X = nx, Y = ny, Move = "hide", Goal = new { goal.X, goal.Y }, Paused = task?.Name });
            RecentEvents.Add($"line of fire: {name} at ({nx},{ny}) shoots you and no stand within {LineOfFire.SearchTiles} tiles has a straight shot at it - " +
                $"stepping out of its line to ({goal.X},{goal.Y})" + (task != null ? $" (paused {task.Name}, it resumes after)" : "") +
                "; dig toward it, attack it from another side, or leave", sticky: true);
        }
        NotePause(task, "line of fire", name);
        return true;
    }

    private static void EndShooterWalk(Player p, string how)
    {
        _shooterWalk?.OnCancel(new GameCtx { Player = p, Grid = new GameTileGrid(p) });
        _shooterWalk = null;
        Shooter.Ended();
        var (x, y) = StateReader.StandingTile(p);
        BridgeSystem.Emit(EventNames.Reflex, new { Kind = "line_of_fire_end", How = how, Move = _shooterMove.ToString(), X = x, Y = y });
        LlmPlayerMod.Log($"[reach] line of fire {_shooterMove} ended: {how} at ({x},{y})");
    }
}
