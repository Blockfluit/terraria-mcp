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
                task = new MoveToTask(new TilePoint(x, y), dig, build) { Torches = torches, PlatformReserve = reserve, Defend = defend, PassingFire = passing, AllowHook = hook };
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
