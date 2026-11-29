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
    public static void Register()
    {
        CommandRouter.Register("move_to", p =>
        {
            bool dig = Params.Bool(p, "allow_dig", true), build = Params.Bool(p, "allow_build", true), torches = Params.Bool(p, "torches", true),
                defend = Params.Bool(p, "defend", true), passing = Params.Bool(p, "passing_fire", true);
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
                task = new MoveToTask(id, dig, build) { Torches = torches, PlatformReserve = reserve, Defend = defend, PassingFire = passing };
            }
            else
            {
                if (!Params.Has(p, "x") || !Params.Has(p, "y"))
                    throw new CommandError(ErrorCodes.BadParams, "give x and y, or entity_id");
                int x = Params.Int(p, "x"), y = Params.Int(p, "y");
                if (!WorldGen.InWorld(x, y, 10))
                    throw new CommandError(ErrorCodes.BadParams, $"({x},{y}) is outside the world");
                task = new MoveToTask(new TilePoint(x, y), dig, build) { Torches = torches, PlatformReserve = reserve, Defend = defend, PassingFire = passing };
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
            var task = new DigColumnTask(x, width, fromY, toY, every, Params.Bool(p, "wall_liquid", false), drops == "rope", ropeBottom, margin);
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
            return new { Cancelled = name != null, Task = name };
        }, isAction: true);

        CommandRouter.Register("get_task", _ => new
        {
            Current = TaskHost.CurrentReport,
            LastFinished = TaskHost.LastFinished,
        }, isAction: false);
    }
}
