using LlmPlayer.Control;
using Microsoft.Xna.Framework.Input;
using Terraria.GameInput;
using Terraria.ModLoader;

namespace LlmPlayer;

// Named LlmPlayerMod (not LlmPlayer) so the type doesn't shadow the LlmPlayer.* namespaces
// (e.g. LlmPlayer.Core.Bridge) inside this mod's code.
public sealed class LlmPlayerMod : Mod
{
    /// <summary>The only way to hand control to the AI and the only way to take it back. Default Insert.</summary>
    public static ModKeybind? ToggleAiControl { get; private set; }

    private static Action<string> _log = _ => { };

    private static System.Collections.Concurrent.BlockingCollection<string>? _lines;
    private static Thread? _writer;

    /// <summary>Write a line to the client log, from a background thread: the game thread only queues it. Seen on a
    /// test instance: one synchronous log write took ~20-50 ms there (the file is on the Windows side, scanned on every
    /// write), a freeze for whatever logged (the stall watchdog's line made its tick 20 ms). Order is kept; lines queued
    /// at unload are flushed for up to a second. Before Load / after Unload it writes directly.</summary>
    public static void Log(string msg)
    {
        var q = _lines;
        if (q == null || q.IsAddingCompleted || !q.TryAdd(msg)) _log(msg);
    }

    private static void StartWriter()
    {
        var q = new System.Collections.Concurrent.BlockingCollection<string>(boundedCapacity: 4096);
        var t = new Thread(() =>
        {
            foreach (var line in q.GetConsumingEnumerable())
            {
                try { _log(line); }
                catch (Exception) { /* logging is best effort */ }
            }
        }) { IsBackground = true, Name = "LlmPlayer log" };
        t.Start();
        (_lines, _writer) = (q, t);
    }

    private static void StopWriter()
    {
        var (q, t) = (_lines, _writer);
        (_lines, _writer) = (null, null);
        if (q == null) return;
        q.CompleteAdding();
        t?.Join(1000);
    }

    /// <summary>Display name of the first key bound to the toggle (as the user configured it), else "Insert".</summary>
    public static string ToggleKeyName() => ToggleKeys() is { Count: > 0 } keys ? keys[0] : "Insert";

    /// <summary>
    /// Keys bound to the toggle, or an empty list. Never throws: right after launch (the dev auto-load enters a world
    /// within a second) the keybind may not be in the input profile yet and GetAssignedKeys threw
    /// KeyNotFoundException from OnEnterWorld — a game crash ("Main engine crash", seen in game).
    /// </summary>
    public static List<string> ToggleKeys()
    {
        try
        {
            return ToggleAiControl?.GetAssignedKeys(InputMode.Keyboard) ?? new List<string>();
        }
        catch (Exception)
        {
            return new List<string>();
        }
    }

    public override void Load()
    {
        _log = msg => Logger.Info(msg);
        StartWriter();
        ToggleAiControl = KeybindLoader.RegisterKeybind(this, "ToggleAi", Keys.Insert);
    }

    public override void Unload()
    {
        ToggleAiControl = null;
        ControlState.Unload();
        StopWriter();
        _log = _ => { };
    }
}
