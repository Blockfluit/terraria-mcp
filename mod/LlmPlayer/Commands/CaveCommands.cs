using System.Text.Json;
using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Nav;
using LlmPlayer.Core.Observe;
using LlmPlayer.Interact;
using LlmPlayer.Observe;
using LlmPlayer.Tasks;
using Terraria;

namespace LlmPlayer.Commands;

/// <summary>Cave loot: collect (break a pot / life crystal / … and pick up the drops), loot_chest (open + Loot All +
/// close) and explore_caves (frontier exploration with stop_on). All start tasks.</summary>
[CommandGroup]
public static class CaveCommands
{
    public const int MaxRadius = 200, DefaultRadius = 80, MaxSeconds = 600, DefaultSeconds = 120;

    /// <summary>explore_caves avoid: biome names as get_state reports them, with underscores.</summary>
    public static readonly string[] AvoidBiomes =
    {
        "underground_desert", "desert", "jungle", "corruption", "crimson", "hallow", "snow", "dungeon", "glowing_mushroom", "hive",
        "underworld", "meteorite", "shimmer",
    };

    public static void Register()
    {
        CommandRouter.Register("collect", p =>
        {
            // The Lihzahrd Altar: not broken but right-clicked with a Lihzahrd Power Cell (summons Golem).
            if (LihzahrdAltarTarget(p) is { } altar)
            {
                var at = new LihzahrdAltarTask(altar);
                TaskHost.Start(at);
                return new { Started = true, Task = at.Name, Target = new { altar.X, altar.Y, Name = "Lihzahrd Altar (summons Golem)" } };
            }
            var target = CollectTask.Resolve(Main.LocalPlayer, Params.Int(p, "x"), Params.Int(p, "y"),
                allowOrb: Params.Has(p, "allow_orb") && Params.Bool(p, "allow_orb"),
                allowBossSummon: Params.Has(p, "allow_boss_summon") && Params.Bool(p, "allow_boss_summon"),
                allowAltar: Params.Has(p, "allow_altar") && Params.Bool(p, "allow_altar"));
            var task = new CollectTask(target, torches: Params.Bool(p, "torches", true));
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Target = new { target.At.X, target.At.Y, target.Name } };
        }, isAction: true);

        // The only path that may use explosives: safety-checked and planned in Core (BlastSafety, BlastPlanner).
        CommandRouter.Register("blast", p =>
        {
            var s = BlastTask.Resolve(Main.LocalPlayer, Params.Int(p, "x"), Params.Int(p, "y"), Params.StringOrNull(p, "item"),
                allowOrb: Params.Has(p, "allow_orb") && Params.Bool(p, "allow_orb"),
                allowBossSummon: Params.Has(p, "allow_boss_summon") && Params.Bool(p, "allow_boss_summon"));
            var task = new BlastTask(s);
            TaskHost.Start(task);
            var r = s.Report;
            return new
            {
                Started = true, Task = task.Name, Item = s.Spec.Name, Target = new { s.Target.X, s.Target.Y, Name = s.TargetName },
                Stand = new { s.Plan.Stand.X, s.Plan.Stand.Y },
                PredictedExplosion = new { s.Plan.DetTile.X, s.Plan.DetTile.Y, Miss = MathF.Round(s.Plan.Miss, 1) },
                Radius = s.Spec.TileRadius, FuseSeconds = MathF.Round(s.Spec.FuseTicks / 60f, 1),
                ExpectedDestroyed = new
                {
                    Count = r.Destroys.Count, ByName = r.DestroysByName,
                    Tiles = r.Destroys.Take(40).Select(t => new { t.X, t.Y }).ToList(),
                    Unseen = r.UnseenInRadius, WallsInRadius = r.Walls, r.Orbs,
                },
            };
        }, isAction: true);

        CommandRouter.Register("loot_chest", p =>
        {
            var pl = Main.LocalPlayer;
            ContainerRef c;
            if (Params.Has(p, "x") || Params.Has(p, "y"))
            {
                if (!Params.Has(p, "x") || !Params.Has(p, "y")) throw new CommandError(ErrorCodes.BadParams, "give both x and y, or neither");
                int x = Params.Int(p, "x"), y = Params.Int(p, "y");
                if (!WorldGen.InWorld(x, y, 10)) throw new CommandError(ErrorCodes.BadParams, $"({x},{y}) is outside the world");
                // Seen before, not in view now: walk within sight first, then check and loot as usual.
                if (SeenTiles.Remembered(x, y))
                {
                    var walk = new SightFirstTask("loot_chest", new Core.Grid.TilePoint(x, y), () =>
                    {
                        var seen = ChestAccess.Resolve(x, y) ?? throw new CommandError(ErrorCodes.BadParams, $"no chest or other container at ({x},{y})");
                        if (ChestAccess.Refusal(Main.LocalPlayer, seen) is { } no) throw new CommandError(ErrorCodes.BadParams, no);
                        return new LootChestTask(seen);
                    });
                    TaskHost.Start(walk);
                    return new { Started = true, Task = walk.Name, Chest = (object?)null, SightFirst = true, Note = (string?)$"({x},{y}) was seen before but is not in view: walking within sight first, then looting" };
                }
                if (!Visibility.IsTileVisible(x, y)) throw new CommandError(ErrorCodes.NotVisible, $"({x},{y}) is not visible (never seen: explore toward it first)");
                c = ChestAccess.Resolve(x, y) ?? throw new CommandError(ErrorCodes.BadParams, $"no chest or other container at ({x},{y})");
            }
            else
            {
                c = Finder.Find(pl, "chest", null)
                        .Select(h => ChestAccess.Resolve(h.X, h.Y))
                        .FirstOrDefault(r => r is { } cr && ChestAccess.Refusal(pl, cr) == null)
                    ?? throw new CommandError(ErrorCodes.BadParams, "no visible chest you can open nearby (give x,y or explore_caves)");
            }
            if (ChestAccess.Refusal(pl, c) is { } why) throw new CommandError(ErrorCodes.BadParams, why);
            var task = new LootChestTask(c);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Chest = (object?)new { c.X, c.Y, Name = ChestAccess.NameOf(c) }, SightFirst = false, Note = (string?)null };
        }, isAction: true);

        CommandRouter.Register("explore_caves", p =>
        {
            int radius = Params.Int(p, "radius", DefaultRadius);
            if (radius < 10 || radius > MaxRadius) throw new CommandError(ErrorCodes.BadParams, $"radius must be 10..{MaxRadius}");
            int seconds = Params.Int(p, "max_seconds", DefaultSeconds);
            if (seconds < 5 || seconds > MaxSeconds) throw new CommandError(ErrorCodes.BadParams, $"max_seconds must be 5..{MaxSeconds}");
            var (stopOn, oreFilter) = StopOn(p);
            int maxPlatforms = Params.Int(p, "max_platforms", ExploreCavesTask.DefaultMaxPlatforms);
            if (maxPlatforms < 0 || maxPlatforms > 9999) throw new CommandError(ErrorCodes.BadParams, "max_platforms must be 0..9999");
            var (steer, err) = ExploreSteer.FromParams(Params.StringOrNull(p, "direction"),
                Params.Has(p, "bias") ? Params.Float(p, "bias") : null,
                OptInt(p, "x_min"), OptInt(p, "x_max"), OptInt(p, "y_min"), OptInt(p, "y_max"), radius);
            if (err != null) throw new CommandError(ErrorCodes.BadParams, err);
            if (steer!.Bounds is { } bounds)
            {
                var pl = Main.LocalPlayer;
                var at = NavMath.StandingTile(NavMath.FromPixels(pl.position.X, pl.position.Y, pl.velocity.X, pl.velocity.Y, pl.height));
                if (!bounds.Contains(at))
                    throw new CommandError(ErrorCodes.BadParams, $"you are at ({at.X},{at.Y}), outside the bounds ({bounds}): move_to inside them first");
            }
            var avoid = new List<string>();
            if (Params.Has(p, "avoid"))
            {
                var v = p.GetProperty("avoid");
                if (v.ValueKind != JsonValueKind.Array) throw new CommandError(ErrorCodes.BadParams, $"avoid must be an array of: {string.Join(", ", AvoidBiomes)}");
                foreach (var e in v.EnumerateArray())
                {
                    string b = (e.GetString() ?? "").Trim().ToLowerInvariant().Replace(' ', '_');
                    if (!AvoidBiomes.Contains(b)) throw new CommandError(ErrorCodes.BadParams, $"avoid: unknown biome '{b}' (one of: {string.Join(", ", AvoidBiomes)})");
                    avoid.Add(b);
                }
            }
            int maxDamage = Params.Int(p, "max_damage", -1);
            if (maxDamage < -1) throw new CommandError(ErrorCodes.BadParams, "max_damage must be >= 0 (0 = no limit)");
            var ignore = Ignore(p);
            var task = new ExploreCavesTask(radius, seconds, stopOn, Params.Bool(p, "collect_pots", false), Params.Bool(p, "torches", true), maxPlatforms, steer)
                { Ignore = ignore, IgnoreJunk = Params.Bool(p, "ignore_junk", true), Avoid = avoid, MaxDamage = maxDamage, OreFilter = oreFilter };
            TaskHost.Start(task);
            return new
            {
                Started = true, Task = task.Name, Radius = radius, MaxSeconds = seconds, StopOn = stopOn.Select(k => k == ValuableKind.Ore && oreFilter != null ? oreFilter.ToString() : Valuables.Key(k)), MaxPlatforms = maxPlatforms,
                Steer = steer.IsNone ? null : steer.ToString(),
            };
        }, isAction: true);
    }

    private static int? OptInt(JsonElement p, string name) => Params.Has(p, name) ? Params.Int(p, name) : null;

    /// <summary>ignore: [{x, y}, ...] valuables that never stop the call (still listed in found), e.g. a Life Crystal
    /// already known under a lake. Seen in play: explore_caves kept stopping on the same underwater crystal.</summary>
    private static List<Core.Grid.TilePoint> Ignore(JsonElement p)
    {
        var list = new List<Core.Grid.TilePoint>();
        if (!Params.Has(p, "ignore")) return list;
        var v = p.GetProperty("ignore");
        if (v.ValueKind != JsonValueKind.Array) throw new CommandError(ErrorCodes.BadParams, "ignore must be an array of {x, y}");
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("x", out var x) || !e.TryGetProperty("y", out var y)
                || !x.TryGetInt32(out int xi) || !y.TryGetInt32(out int yi))
                throw new CommandError(ErrorCodes.BadParams, "ignore: each entry is {x, y}");
            if (list.Count < 50) list.Add(new Core.Grid.TilePoint(xi, yi));
        }
        return list;
    }

    /// <summary>stop_on: an array of kind keys (default <see cref="Valuables.DefaultStopOn"/>; [] = never stop early);
    /// "ore:Cobalt,Mythril" / "ore:hardmode" stop only on those ores (<see cref="OreStopFilter"/>).</summary>
    private static (List<ValuableKind> Kinds, OreStopFilter? Ores) StopOn(JsonElement p)
    {
        if (!Params.Has(p, "stop_on")) return (Valuables.DefaultStopOn.ToList(), null);
        var v = p.GetProperty("stop_on");
        string keys = $"{string.Join(", ", Valuables.AllKeys)}, or ore:<names> (e.g. ore:Cobalt,Palladium or ore:hardmode)";
        if (v.ValueKind != JsonValueKind.Array)
            throw new CommandError(ErrorCodes.BadParams, $"stop_on must be an array of: {keys}");
        var list = new List<ValuableKind>();
        OreStopFilter? ores = null;
        bool anyOre = false;
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind == JsonValueKind.String && e.GetString() is { } str && str.Trim().StartsWith(OreStopFilter.Prefix, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    if (ores == null) OreStopFilter.TryParse(str, out ores);
                    else ores.Add(str.Trim().Substring(OreStopFilter.Prefix.Length));
                }
                catch (ArgumentException ex) { throw new CommandError(ErrorCodes.BadParams, $"stop_on: {ex.Message}"); }
                if (!list.Contains(ValuableKind.Ore)) list.Add(ValuableKind.Ore);
                continue;
            }
            if (e.ValueKind != JsonValueKind.String || !Valuables.TryParse(e.GetString(), out var k))
                throw new CommandError(ErrorCodes.BadParams, $"stop_on: unknown kind {e}; use {keys}");
            if (k == ValuableKind.Ore) anyOre = true;
            if (!list.Contains(k)) list.Add(k);
        }
        return (list, anyOre ? null : ores); // plain "ore" next to a list: every ore
    }

    /// <summary>collect on a Lihzahrd Altar: its top-left tile when allowed (allow_boss_summon, the game's own
    /// conditions met), null when (x, y) isn't an altar; throws with why not otherwise.</summary>
    private static Core.Grid.TilePoint? LihzahrdAltarTarget(System.Text.Json.JsonElement p)
    {
        int x = Params.Int(p, "x"), y = Params.Int(p, "y");
        if (!Interact.AltarAccess.IsLihzahrdAltar(x, y)) return null;
        if (!Observe.Visibility.IsTileVisible(x, y)) throw new CommandError(ErrorCodes.NotVisible, $"({x},{y}) is not visible (unexplored or dark)");
        if (!(Params.Has(p, "allow_boss_summon") && Params.Bool(p, "allow_boss_summon")))
            throw new CommandError(ErrorCodes.BadParams,
                $"({x},{y}) is the Lihzahrd Altar: using a Lihzahrd Power Cell on it summons Golem at once (pass allow_boss_summon to do it on purpose, buffs drunk; see get_boss_info golem)");
        if (Interact.AltarAccess.Refusal(Main.LocalPlayer) is { } why) throw new CommandError(ErrorCodes.BadParams, why);
        var (ox, oy) = Observe.TileClass.ObjectOrigin(x, y, Main.tile[x, y]);
        if (!Interact.AltarAccess.IsLihzahrdAltar(ox, oy)) (ox, oy) = (x, y);
        return new Core.Grid.TilePoint(ox, oy);
    }
}
