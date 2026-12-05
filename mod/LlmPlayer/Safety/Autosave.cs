using System.Diagnostics;
using System.Reflection;
using LlmPlayer.Bridge;
using LlmPlayer.Core.Control;
using Terraria;
using Terraria.IO;
using Terraria.ModLoader;

namespace LlmPlayer.Safety;

/// <summary>
/// Saves the player, its map and the world while playing, the way vanilla's 10-minute autosave does
/// (Main.DoUpdate_AutoSave: WorldGen.saveToonWhilePlaying = Player.SavePlayer, which also runs Main.Map.Save, and
/// WorldGen.saveAndPlay = WorldFile.SaveWorld, both on the thread pool), but also right after a boss/event kill
/// (<see cref="AutosavePolicy"/>) and on demand (save_game). A killed game process once lost a Golem kill that only the
/// world file holds. One save at a time: our flag, vanilla's WorldFile.IOLock (vanilla's SaveWorld TryEnters it too)
/// and vanilla's autosave stopwatch is restarted so its own save never runs right on top of ours. Single player only.
/// </summary>
public sealed class Autosave : ModSystem
{
    private static readonly object? WorldIoLock =
        typeof(WorldFile).GetField("IOLock", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
    private static readonly FieldInfo? VanillaSaveTime = typeof(Main).GetField("saveTime", BindingFlags.NonPublic | BindingFlags.Static);
    private static readonly FieldInfo[] DownedFlags = typeof(NPC).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(bool) && f.Name.StartsWith("downed", StringComparison.Ordinal)).ToArray();

    private static AutosavePolicy _policy = new();
    private static int _saving;
    private static int _tick;
    private static volatile Result? _last;

    private sealed record Result(DateTime At, string Reason, string[] Saved, double Seconds, string? Error);

    private static double Now => Environment.TickCount64 / 1000.0;

    public override void OnWorldLoad()
    {
        _policy = new AutosavePolicy();
        _last = null;
    }

    public override void PostUpdateWorld()
    {
        if (Main.netMode != 0 || ++_tick % 60 != 0) return;
        bool bossAlive = Main.npc.Any(n => n.active && n.boss);
        if (_policy.Tick(Now, DownedFlags.Count(f => (bool)f.GetValue(null)!), bossAlive, Busy) is { } reason) Start(reason);
    }

    /// <summary>Our save runs or vanilla's autosave fired in the last 5 s (its world lock is checked in Run: peeking at
    /// it from here could make vanilla's own TryEnter fail and silently skip its save).</summary>
    private static bool Busy =>
        Volatile.Read(ref _saving) != 0
        || VanillaSaveTime?.GetValue(null) is Stopwatch { IsRunning: true, ElapsedMilliseconds: < 5000 };

    /// <summary>Starts a background save (main thread). False when a save already runs.</summary>
    public static bool Start(string reason)
    {
        if (Main.netMode != 0 || Main.ActivePlayerFileData is not { } file) return false;
        if (Busy || Interlocked.CompareExchange(ref _saving, 1, 0) != 0) return false;
        _policy.Saved(Now);
        if (VanillaSaveTime?.GetValue(null) is Stopwatch sw && sw.IsRunning) sw.Restart();
        ThreadPool.QueueUserWorkItem(_ => Run(reason, file));
        return true;
    }

    private static void Run(string reason, PlayerFileData file)
    {
        var clock = Stopwatch.StartNew();
        var saved = new List<string>();
        string? error = null;
        try
        {
            Player.SavePlayer(file); // vanilla saveToonWhilePlayingCallBack; also saves the map (Player.InternalSaveMap)
            saved.Add("player");
            if (Main.mapEnabled) saved.Add("map");
            if (WorldIoLock != null && !Monitor.TryEnter(WorldIoLock))
                error = "world not saved: another world save was running";
            else
                try
                {
                    WorldFile.SaveWorld(); // vanilla saveAndPlayCallBack (re-enters the lock we hold)
                    saved.Add("world");
                }
                finally
                {
                    if (WorldIoLock != null) Monitor.Exit(WorldIoLock);
                }
        }
        catch (Exception e)
        {
            error = e.Message;
        }
        finally
        {
            _last = new Result(DateTime.Now, reason, saved.ToArray(), Math.Round(clock.Elapsed.TotalSeconds, 1), error);
            Volatile.Write(ref _saving, 0);
            LlmPlayerMod.Log($"save ({reason}): {string.Join("+", saved)} in {clock.Elapsed.TotalSeconds:0.0} s{(error != null ? $", error: {error}" : "")}");
        }
    }

    /// <summary>get_state's lastSave / save_game's reply: the last finished save this session, and whether one runs.</summary>
    public static object View()
    {
        var r = _last;
        return new
        {
            Saving = Volatile.Read(ref _saving) != 0,
            At = r?.At.ToString("HH:mm:ss"),
            AgoS = r == null ? (int?)null : (int)(DateTime.Now - r.At).TotalSeconds,
            r?.Reason, r?.Saved, r?.Seconds, r?.Error,
        };
    }
}

/// <summary>save_game: what the in-game Save &amp; Exit saves (player, map, world), without exiting. Fair: not a cheat.</summary>
[CommandGroup]
public static class SaveCommands
{
    public static void Register() =>
        CommandRouter.Register("save_game", _ =>
        {
            if (Main.netMode != 0) throw new LlmPlayer.Core.Bridge.CommandError("not_single_player", "saving is only done in single player");
            bool started = Autosave.Start("manual");
            return new { Started = started, Note = started ? "saving in the background; get_state lastSave shows when it is done" : "a save is running; try again in a few seconds", LastSave = Autosave.View() };
        }, isAction: false);
}
