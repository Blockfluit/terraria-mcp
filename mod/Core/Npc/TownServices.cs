namespace LlmPlayer.Core.Npc;

/// <summary>World progress that sets the Nurse's price tier (the highest reached wins).</summary>
public readonly record struct NurseProgress(
    bool Eye, bool EvilBoss, bool SkeletronOrQueenBee, bool Hardmode, bool AnyMech, bool Plantera, bool Golem);

/// <summary>
/// The Nurse's heal price (terraria.wiki.gg/wiki/Nurse, "Price"): 1 copper per missing life point plus 1 silver per
/// debuff she removes, times the progression tier (only the highest applies: Eye 3, Eater/Brain 10, Skeletron or
/// Queen Bee 25, Hardmode 60, any mechanical boss 100, Plantera 150, Golem 200), doubled in Expert/Master, then times
/// her happiness price adjustment (0.75 .. 1.5), rounded down. No boss-alive surcharge: she heals during fights.
/// </summary>
public static class NursePrice
{
    public const int CopperPerLife = 1, CopperPerDebuff = 100;

    public static int Multiplier(NurseProgress p) =>
        p.Golem ? 200 : p.Plantera ? 150 : p.AnyMech ? 100 : p.Hardmode ? 60 : p.SkeletronOrQueenBee ? 25 : p.EvilBoss ? 10 : p.Eye ? 3 : 1;

    public static long Compute(int missingLife, int debuffs, NurseProgress progress, bool expert, double priceAdjustment)
    {
        long n = Math.Max(0, missingLife) * (long)CopperPerLife + Math.Max(0, debuffs) * (long)CopperPerDebuff;
        n *= Multiplier(progress);
        if (expert) n *= 2;
        return (long)(n * priceAdjustment);
    }

    /// <summary>Why the Nurse can't heal right now (null = she can): nothing to heal, or more than the caller's cap.</summary>
    public static string? Refusal(int missingLife, int debuffs, long price, long? maxCost)
    {
        if (missingLife <= 0 && debuffs <= 0) return "you are at full life with no debuff she can remove: nothing to heal";
        if (maxCost is { } cap && price > cap) return $"the heal costs {CoinMath.Format(price)}, more than max_cost {CoinMath.Format(cap)}";
        return null;
    }
}

/// <summary>Which inventory items sell may sell (vanilla's shift-click sell, ItemSlot.SellOrTrash, refuses favourited
/// items and coins; an item worth nothing would be given away for free, so it is refused here too).</summary>
public static class SellRules
{
    public static string? Refusal(string name, bool favorited, bool isCoin, long value)
    {
        if (isCoin) return $"{name} are money, not something to sell";
        if (favorited) return $"{name} is favorited (vanilla never sells favorited items): unfavorite it in game first";
        if (value <= 0) return $"{name} is worth nothing: no NPC pays for it";
        return null;
    }

    /// <summary>Vanilla's sell price per unit: a fifth of the value after the shop's happiness factor, at least 1 copper
    /// (Player.SellItem). Only an estimate for descriptions/tests: the task reports the coins really gained.</summary>
    public static long UnitPrice(long valueForSelling) => valueForSelling <= 0 ? 0 : Math.Max(1, valueForSelling / 5);
}

/// <summary>
/// Sleeping in a bed (terraria.wiki.gg/wiki/Bed): the head half lies down; time passes 5x while asleep, except during
/// an invasion, a Blood Moon, a Solar Eclipse, the Lunar Events, a Pumpkin/Frost Moon, while any boss is alive or an
/// Enchanted Sundial/Moondial is already fast-forwarding. A hit or a movement key wakes the player.
/// </summary>
public static class SleepRules
{
    public const int DayTicks = 54000, NightTicks = 32400, CycleTicks = DayTicks + NightTicks;
    /// <summary>Longest sleep one use_bed call allows (game seconds at 60 updates/s): a whole day is 180 s asleep.</summary>
    public const int MaxSeconds = 300;

    public readonly record struct WorldState(
        bool BossAlive, string? Boss, bool Invasion, bool BloodMoon, bool Eclipse, bool LunarEvent, bool EventMoon, bool Sundial);

    /// <summary>Why sleeping would not speed time up now (null = it would).</summary>
    public static string? NoFastTime(WorldState w) =>
        w.BossAlive ? $"a boss is alive ({w.Boss ?? "boss"})"
        : w.Invasion ? "an invasion is under way"
        : w.BloodMoon ? "it is a Blood Moon"
        : w.Eclipse ? "it is a Solar Eclipse"
        : w.LunarEvent ? "the Lunar Events are under way"
        : w.EventMoon ? "a Pumpkin/Frost Moon is under way"
        : w.Sundial ? "an Enchanted Sundial/Moondial is already moving time"
        : null;

    /// <summary>Position in the day/night cycle: 0 = dawn (4:30 AM), 54000 = dusk (7:30 PM).</summary>
    public static int CyclePos(bool dayTime, double time) =>
        (int)Math.Clamp(dayTime ? time : DayTicks + time, 0, CycleTicks - 1);

    /// <summary>The cycle position of <paramref name="until"/>: dawn, dusk, noon, midnight or a clock time H:MM
    /// (24 h, e.g. "4:30", "19:30"; or "7:30 PM"). False if it isn't one.</summary>
    public static bool TryParseTarget(string until, out int pos)
    {
        pos = 0;
        string s = until.Trim().ToLowerInvariant();
        int minutes;
        switch (s)
        {
            case "dawn": case "morning": pos = 0; return true;
            case "dusk": case "night": case "evening": pos = DayTicks; return true;
            case "noon": minutes = 12 * 60; break;
            case "midnight": minutes = 0; break;
            default:
                bool pm = s.EndsWith("pm"), am = s.EndsWith("am");
                if (pm || am) s = s[..^2].Trim();
                var parts = s.Split(':');
                if (parts.Length != 2 || !int.TryParse(parts[0], out int h) || !int.TryParse(parts[1], out int m)) return false;
                if (m is < 0 or > 59) return false;
                if (pm || am)
                {
                    if (h is < 1 or > 12) return false;
                    h %= 12;
                    if (pm) h += 12;
                }
                else if (h is < 0 or > 23) return false;
                minutes = h * 60 + m;
                break;
        }
        // Clock minutes since 4:30 AM, 60 ticks per in-game minute.
        int since = ((minutes - (4 * 60 + 30)) % 1440 + 1440) % 1440;
        pos = since * 60;
        return true;
    }

    /// <summary>Game ticks of world time from <paramref name="now"/> forward to <paramref name="target"/> (0 when equal).</summary>
    public static int TicksUntil(int now, int target) => ((target - now) % CycleTicks + CycleTicks) % CycleTicks;

    /// <summary>How long after its target a sleep counts as "already there" (3 in-game hours): a retry or a new call
    /// shortly after the target time (woken early, a plan retry after dawn) must not sleep a whole cycle to the next
    /// one unless asked (use_bed next: true).</summary>
    public const int JustPassedTicks = 3 * 3600;

    /// <summary>World-time ticks since <paramref name="target"/> when it is now or passed at most
    /// <see cref="JustPassedTicks"/> ago, else null (the target is ahead: sleep to it).</summary>
    public static int? JustPassed(int now, int target)
    {
        int since = TicksUntil(target, now);
        return since <= JustPassedTicks ? since : null;
    }

    /// <summary>World-time ticks a sleep toward <paramref name="target"/> lasts from <paramref name="now"/>: 0 when the
    /// target is now or just passed (<see cref="JustPassed"/>) unless <paramref name="next"/> asks for the next one
    /// (then a full cycle when it is exactly now).</summary>
    public static int TicksToSleep(int now, int target, bool next)
    {
        if (!next) return JustPassed(now, target) != null ? 0 : TicksUntil(now, target);
        int t = TicksUntil(now, target);
        return t == 0 ? CycleTicks : t;
    }

    /// <summary>"53 in-game minutes" style length of a tick count.</summary>
    public static string Span(int ticks)
    {
        int min = ticks / 60;
        return min < 60 ? $"{min} in-game minutes" : $"{min / 60.0:0.#} in-game hours";
    }

    /// <summary>World-time ticks between two cycle positions read one update apart (forward, wrapping at the cycle).</summary>
    public static int Advanced(int before, int after) => TicksUntil(before, after);

    /// <summary>"4:30 AM" style clock for a cycle position.</summary>
    public static string Clock(int pos)
    {
        int minutes = (pos / 60 + 4 * 60 + 30) % 1440;
        int h = minutes / 60, m = minutes % 60;
        return $"{(h % 12 == 0 ? 12 : h % 12)}:{m:00} {(h < 12 ? "AM" : "PM")}";
    }
}

/// <summary>
/// use_item's guard for items that teleport the player away (home, spawn, ocean, underworld, random): refused while
/// Horrified (the Wall of Flesh is alive: it drags you back with The Tongue, or kills you when it reaches the world's
/// edge — terraria.wiki.gg/wiki/Horrified) or while a boss that follows you across the map is alive (Queen Bee never
/// despawns for distance and charges after you, enraged outside the Jungle — terraria.wiki.gg/wiki/Queen_Bee).
/// </summary>
public static class TeleportGuard
{
    /// <summary>Internal item names of the teleporting items.</summary>
    public static readonly IReadOnlySet<string> Teleporters = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "MagicMirror", "IceMirror", "CellPhone", "RecallPotion", "PotionOfReturn", "TeleportationPotion",
        "Shellphone", "ShellphoneSpawn", "ShellphoneOcean", "ShellphoneHell", "MagicConch", "DemonConch",
    };

    /// <summary>Internal NPC names of bosses that follow a teleport (they never despawn for distance).</summary>
    public static readonly IReadOnlySet<string> Followers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "QueenBee" };

    public static string? Refusal(string itemInternal, string itemName, bool horrified, IEnumerable<string> bossesAliveInternal, bool force)
    {
        if (force || !Teleporters.Contains(itemInternal)) return null;
        if (horrified)
            return $"{itemName} refused: you are Horrified (the Wall of Flesh is alive). Teleporting doesn't escape it: The Tongue drags you back, " +
                   "or the Wall kills every Horrified player when it reaches the world's edge. Fight or run along the bridge instead (force: true to use it anyway)";
        foreach (var b in bossesAliveInternal)
            if (Followers.Contains(b))
                return $"{itemName} refused: Queen Bee is alive and follows you across the map (she never despawns for distance); " +
                       "at home, outside the Jungle, she is ENRAGED. Finish the fight where you are (force: true to use it anyway)";
        return null;
    }
}
