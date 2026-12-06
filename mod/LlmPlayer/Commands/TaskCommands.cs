using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Grid;
using LlmPlayer.Observe;
using LlmPlayer.Tasks;
using Terraria;

namespace LlmPlayer.Commands;

/// <summary>move_to, explore, cancel_task (actions) and get_task (observation).</summary>
[CommandGroup]
public static class TaskCommands
{
    /// <summary>
    /// move_to aimed at a visible chest (any container) with nowhere to stand at it (a chest walled into rock, a pocket
    /// too low for the body): the goal becomes any stand within vanilla's interaction range of it
    /// (<see cref="Core.Interact.InteractStands"/>), or with allow_dig the walk digs the body a place at the chest; null
    /// for every other goal (the plain walk). Seen in the real game: "goal_not_standable: no standable position within
    /// 3 tiles" for a Gold Chest, from move_to and loot_chest alike.
    /// </summary>
    private static (TilePoint Goal, int Tolerance, IReadOnlySet<TilePoint>? Stands, Func<string?, string?> Explain)? ChestWalk(int x, int y, bool dig, bool build)
    {
        if (!Visibility.IsTileVisible(x, y) || LlmPlayer.Interact.ChestAccess.Resolve(x, y) is not { } c) return null;
        var pl = Main.LocalPlayer;
        var grid = new GameTileGrid(pl);
        var floor = new TilePoint(c.X, c.Y + c.Height - 1);
        if (Core.Interact.InteractStands.PlainGoalStandable(grid, floor) || Core.Interact.InteractStands.PlainGoalStandable(grid, new TilePoint(x, y)))
            return null;
        int rows = c.Kind == LlmPlayer.Interact.ContainerKind.Dresser ? 1 : c.Height;
        var stands = Core.Interact.InteractStands.Find(grid, c.X, c.Y, c.Width, rows, Player.tileRangeX, Player.tileRangeY);
        string label = $"the {LlmPlayer.Interact.ChestAccess.NameOf(c)} at ({c.X},{c.Y})";
        string? Explain(string? why) => Core.Interact.InteractStands.ExplainWalkFailure(why, label, Player.tileRangeX, Player.tileRangeY)
                                        + (dig ? "" : " (allow_dig is off)");
        return (floor, 0, stands.Count > 0 ? stands : null, Explain);
    }

    /// <summary>
    /// move_to aimed into a housed town NPC's house (<see cref="Protection.RoomAt"/>; the room's tiles, walls, door or
    /// furniture): the house is protected, so it is never dug into and the only way in is a door. With no standing spot
    /// near the goal itself (a wall or furniture tile, a dark corner), any spot inside the room counts as arrived; a failed
    /// walk names the house and its doors. Seen in play (player #12): move_to (4436,556) to the Arms Dealer failed
    /// "unreachable" while talk_to_npc / buy reached him. Null for goals outside NPC houses.
    /// </summary>
    private static (IReadOnlySet<TilePoint>? Stands, Func<string?, string?> Explain)? HouseWalk(int x, int y)
    {
        if (LlmPlayer.Safety.Protection.RoomAt(x, y) is not { } room) return null;
        var grid = new GameTileGrid(Main.LocalPlayer);
        IReadOnlySet<TilePoint>? stands = null;
        if (!Core.Interact.InteractStands.PlainGoalStandable(grid, new TilePoint(x, y)))
        {
            var set = room.Stands(t => Core.Interact.InteractStands.Standable(grid, t));
            if (set.Count > 0) stands = set;
        }
        var doors = new SortedSet<(int, int)>();
        foreach (var (fx, fy) in room.Fill)
            for (int dx = -1; dx <= 1; dx++)
            {
                int tx = fx + dx;
                if (WorldGen.InWorld(tx, fy) && Main.tile[tx, fy].HasTile && TileClass.IsDoor(Main.tile[tx, fy].TileType) && Visibility.IsTileVisible(tx, fy))
                    doors.Add((tx, fy));
            }
        var doorCols = doors.GroupBy(d => d.Item1).Select(g => $"({g.Key},{g.Max(d => d.Item2)})").ToList();
        string? Explain(string? why) => why == null ? null
            : $"{why} — ({x},{y}) is in {room.Describe()}: an NPC house is never dug into, so the way in is a door"
              + (doorCols.Count > 0 ? $" (seen: {string.Join(", ", doorCols)}; move_to just outside it, then in)" : " (none seen: find its door with get_map / inspect)")
              + "; talk_to_npc, buy and sell reach the NPC from outside the walls";
        return (stands, Explain);
    }

    public static void Register()
    {
        CommandRouter.Register("move_to", p =>
        {
            bool dig = Params.Bool(p, "allow_dig", true), build = Params.Bool(p, "allow_build", true), torches = Params.Bool(p, "torches", true),
                defend = Params.Bool(p, "defend", true), passing = Params.Bool(p, "passing_fire", true), hook = Params.Bool(p, "allow_hook", true);
            int reserve = Params.Has(p, "platform_reserve") ? Params.Int(p, "platform_reserve") : MoveToTask.DefaultPlatformReserve;
            if (reserve < 0 || reserve > 9999) throw new CommandError(ErrorCodes.BadParams, "platform_reserve must be 0..9999");
            MoveToTask task;
            if (Params.Has(p, "entity_id"))
            {
                int id = Params.Int(p, "entity_id");
                if (!EntityReader.TryResolve(id, out var e))
                    throw new CommandError(ErrorCodes.BadParams, $"no entity {id} (ids come from get_entities)");
                if (!Visibility.IsEntityVisible(e))
                    throw new CommandError(ErrorCodes.NotVisible, $"entity {id} is not visible");
                task = new MoveToTask(id, dig, build) { Torches = torches, PlatformReserve = reserve, Defend = defend, PassingFire = passing, AllowHook = hook };
            }
            else
            {
                if (!Params.Has(p, "x") || !Params.Has(p, "y"))
                    throw new CommandError(ErrorCodes.BadParams, "give x and y, or entity_id");
                int x = Params.Int(p, "x"), y = Params.Int(p, "y");
                if (!WorldGen.InWorld(x, y, 10))
                    throw new CommandError(ErrorCodes.BadParams, $"({x},{y}) is outside the world");
                task = ChestWalk(x, y, dig, build) is { } chest
                    ? new MoveToTask(chest.Goal, dig, build, chest.Tolerance)
                    {
                        Torches = torches, PlatformReserve = reserve, Defend = defend, PassingFire = passing,
                        AllowHook = hook, GoalSet = chest.Stands, DigToGoal = chest.Stands == null && dig, ExplainFailure = chest.Explain,
                    }
                    : HouseWalk(x, y) is { } house
                    ? new MoveToTask(new TilePoint(x, y), dig, build)
                    {
                        Torches = torches, PlatformReserve = reserve, Defend = defend, PassingFire = passing, AllowHook = hook,
                        GoalSet = house.Stands, ExplainFailure = house.Explain,
                    }
                    : new MoveToTask(new TilePoint(x, y), dig, build) { Torches = torches, PlatformReserve = reserve, Defend = defend, PassingFire = passing, AllowHook = hook };
            }
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name };
        }, isAction: true);

        CommandRouter.Register("explore", p =>
        {
            var dir = Params.String(p, "direction").Trim().ToLowerInvariant() switch
            {
                "left" => ExploreDirection.Left,
                "right" => ExploreDirection.Right,
                "down" => ExploreDirection.Down,
                "up" => ExploreDirection.Up,
                var d => throw new CommandError(ErrorCodes.BadParams, $"direction must be left, right, down or up (got '{d}')"),
            };
            int distance = Params.Int(p, "distance", 50);
            if (distance < 1 || distance > 500) throw new CommandError(ErrorCodes.BadParams, "distance must be 1..500");
            var task = new ExploreTask(dir, distance, Params.Bool(p, "allow_dig", true), Params.Bool(p, "torches", true),
                Params.Bool(p, "surface", false)) { IgnoreJunk = Params.Bool(p, "ignore_junk", false) };
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name };
        }, isAction: true);

        CommandRouter.Register("dig_shaft", p =>
        {
            int? x = Params.Has(p, "x") ? Params.Int(p, "x") : null;
            int? y = Params.Has(p, "y") ? Params.Int(p, "y") : null;
            int? toY = Params.Has(p, "to_y") ? Params.Int(p, "to_y") : null;
            if (y != null && x == null) throw new CommandError(ErrorCodes.BadParams, "y needs x");
            if (x is int xx && !WorldGen.InWorld(xx, y ?? 100, 10)) throw new CommandError(ErrorCodes.BadParams, $"x {xx} is outside the world");
            if (toY is int ty && (ty < 10 || ty >= Main.maxTilesY - 10)) throw new CommandError(ErrorCodes.BadParams, $"to_y {ty} is outside the world");
            int every = Params.Int(p, "platforms_every", 0);
            if (every != 0 && (every < 10 || every > 200)) throw new CommandError(ErrorCodes.BadParams, "platforms_every must be 0 (none) or 10..200");
            var task = new DigShaftTask(x, y, toY, Params.Bool(p, "rope", true), every, Params.Bool(p, "torches", true),
                Params.Bool(p, "ignore_junk", true));
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name };
        }, isAction: true);

        CommandRouter.Register("dig_column", p =>
        {
            int x = Params.Int(p, "x");
            int width = Params.Int(p, "width", 2);
            if (width is < 2 or > 3) throw new CommandError(ErrorCodes.BadParams, "width must be 2 or 3");
            int? fromY = Params.Has(p, "from_y") ? Params.Int(p, "from_y") : null;
            int toY = Params.Int(p, "to_y");
            if (!WorldGen.InWorld(x, fromY ?? 100, 10)) throw new CommandError(ErrorCodes.BadParams, $"x {x} is outside the world");
            if (toY < 10 || toY >= Main.maxTilesY - 10) throw new CommandError(ErrorCodes.BadParams, $"to_y {toY} is outside the world");
            int every = Params.Int(p, "torches_every", 0);
            if (every < 0 || every > 500) throw new CommandError(ErrorCodes.BadParams, "torches_every must be 0..500");
            int ropeBottom = Params.Int(p, "rope_bottom", 0);
            if (ropeBottom < 0 || ropeBottom > 60) throw new CommandError(ErrorCodes.BadParams, "rope_bottom must be 0..60");
            int margin = Params.Int(p, "lava_margin", 2);
            if (margin is < 1 or > 4) throw new CommandError(ErrorCodes.BadParams, "lava_margin must be 1..4");
            string drops = Params.Has(p, "drops") ? Params.String(p, "drops").Trim().ToLowerInvariant() : "stop";
            if (drops is not ("stop" or "rope")) throw new CommandError(ErrorCodes.BadParams, "drops must be \"stop\" or \"rope\"");
            string liquid = Params.Has(p, "liquid") ? Params.String(p, "liquid").Trim().ToLowerInvariant() : Params.Bool(p, "wall_liquid", false) ? "caisson" : "stop";
            var mode = liquid switch
            {
                "stop" => LlmPlayer.Core.Gather.LiquidMode.Stop,
                "caisson" or "wall" or "drain" => LlmPlayer.Core.Gather.LiquidMode.Caisson,
                _ => throw new CommandError(ErrorCodes.BadParams, "liquid must be \"stop\" or \"caisson\""),
            };
            DigColumnTask.Debug = Params.Bool(p, "debug", false);
            int maxDrain = Params.Int(p, "max_drain_tiles", 40);
            if (maxDrain is < 0 or > 200) throw new CommandError(ErrorCodes.BadParams, "max_drain_tiles must be 0..200");
            var task = new DigColumnTask(x, width, fromY, toY, every, mode, drops == "rope", ropeBottom, margin, maxDrain);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name };
        }, isAction: true);

        // clear_column: an existing shaft made fallable again (dig_column's descent over what is already open: it mines
        // the platforms, blocks and ropes left inside the column and digs nothing new below to_y).
        CommandRouter.Register("clear_column", p =>
        {
            int x = Params.Int(p, "x");
            int width = Params.Int(p, "width", 2);
            if (width is < 2 or > 3) throw new CommandError(ErrorCodes.BadParams, "width must be 2 or 3");
            int? fromY = Params.Has(p, "from_y") ? Params.Int(p, "from_y") : null;
            int toY = Params.Int(p, "to_y");
            if (!WorldGen.InWorld(x, fromY ?? 100, 10)) throw new CommandError(ErrorCodes.BadParams, $"x {x} is outside the world");
            if (toY < 10 || toY >= Main.maxTilesY - 10) throw new CommandError(ErrorCodes.BadParams, $"to_y {toY} is outside the world");
            int keep = Params.Int(p, "keep_rope_bottom", 12);
            if (keep < 0 || keep > 60) throw new CommandError(ErrorCodes.BadParams, "keep_rope_bottom must be 0..60");
            var task = new DigColumnTask(x, width, fromY, toY, 0, LlmPlayer.Core.Gather.LiquidMode.Stop, ropeDrops: true, ropeBottom: keep, lavaMargin: 2, clear: true)
                { TaskName = "clear_column" };
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name };
        }, isAction: true);

        CommandRouter.Register("drain", p =>
        {
            int x = Params.Int(p, "x"), y = Params.Int(p, "y");
            if (!WorldGen.InWorld(x, y, 10)) throw new CommandError(ErrorCodes.BadParams, $"({x},{y}) is outside the world");
            var method = (Params.Has(p, "method") ? Params.String(p, "method").Trim().ToLowerInvariant() : "auto") switch
            {
                "auto" => DrainMethod.Auto,
                "channel" => DrainMethod.Channel,
                "bucket" => DrainMethod.Bucket,
                var m => throw new CommandError(ErrorCodes.BadParams, $"method must be auto, channel or bucket (got '{m}')"),
            };
            int max = Params.Int(p, "max_tiles", 60);
            if (max < 1 || max > 500) throw new CommandError(ErrorCodes.BadParams, "max_tiles must be 1..500");
            int? cx = Params.Has(p, "column_x") ? Params.Int(p, "column_x") : null;
            int? cw = Params.Has(p, "column_width") ? Params.Int(p, "column_width") : null;
            if (cw is int w && (w < 1 || w > 6)) throw new CommandError(ErrorCodes.BadParams, "column_width must be 1..6");
            TilePoint? dump = null;
            if (Params.Has(p, "dump_x") || Params.Has(p, "dump_y"))
            {
                if (!Params.Has(p, "dump_x") || !Params.Has(p, "dump_y")) throw new CommandError(ErrorCodes.BadParams, "give dump_x and dump_y together");
                dump = new TilePoint(Params.Int(p, "dump_x"), Params.Int(p, "dump_y"));
            }
            var task = new DrainTask(new TilePoint(x, y), method, max, cx, cw, dump);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name };
        }, isAction: true);

        CommandRouter.Register("cancel_task", _ =>
        {
            // From a client, cancel_task ends a running plan with its step's task (a plan's own cancel_task step doesn't).
            if (PlanRunner.Running && !PlanRunner.Dispatching)
            {
                PlanRunner.Stop("cancelled");
                return new { Cancelled = true, Task = Core.Control.CommandPlan.DefaultName };
            }
            var name = TaskHost.Cancel("cancelled");
            // Nothing running: say how the last task ended (a get_state read alongside a wait_for_task can show a task the
            // wait then reports ended; seen in play as "cancel_task couldn't cancel it").
            string? note = name == null && TaskHost.LastFinished is { } lf
                ? $"no task running; the last one ({lf.Name}) already ended {lf.Status.ToString().ToLowerInvariant()}: {lf.Reason}" : null;
            return new { Cancelled = name != null, Task = name, Note = note };
        }, isAction: true);

        CommandRouter.Register("get_task", p =>
        {
            var current = TaskHost.CurrentReport;
            // An instant action (no task) came after lastFinished: that report is an EARLIER task's, not the action's.
            var instant = current == null ? TaskHost.InstantSinceFinished : null;
            if (!Params.Has(p, "wake")) return new { Current = current, LastFinished = TaskHost.LastFinished, InstantActionSince = instant };
            // wait_for_task's wake (Core PlanWake): should a wait on the running plan return now? since = the marks the
            // first poll of the wait returned (absent: now).
            var wake = Core.Control.PlanWake.Parse(Params.StringOrNull(p, "wake"), out var bad) ?? throw new CommandError(ErrorCodes.BadParams, bad!);
            var marks = PlanRunner.Marks;
            Core.Control.PlanMarks? since = Params.Has(p, "since") ? MarksOf(p.GetProperty("since")) : marks;
            string? why = marks is { } m && since is { } s ? wake.Check(m, s) : null;
            return new
            {
                Current = current, LastFinished = TaskHost.LastFinished, InstantActionSince = instant,
                Wake = new { Wake = wake.ToString(), Early = why != null, Why = why, Marks = marks },
            };
        }, isAction: false);
    }

    /// <summary>get_task's since: the wake.marks {plan, finished, pending} of an earlier get_task {wake} reply.</summary>
    private static Core.Control.PlanMarks MarksOf(System.Text.Json.JsonElement v)
    {
        if (v.ValueKind != System.Text.Json.JsonValueKind.Object || !v.TryGetProperty("plan", out var pl) || pl.ValueKind != System.Text.Json.JsonValueKind.Number || !pl.TryGetInt64(out long plan))
            throw new CommandError(ErrorCodes.BadParams, "since must be the wake.marks object {plan, finished, pending} of an earlier get_task {wake} reply");
        return new Core.Control.PlanMarks(plan, Params.Int(v, "finished", 0), Params.Int(v, "pending", 0));
    }
}
