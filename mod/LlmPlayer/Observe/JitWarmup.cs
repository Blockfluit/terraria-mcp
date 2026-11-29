using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Terraria.ModLoader;

namespace LlmPlayer.Observe;

/// <summary>
/// Compiles the mod's methods on a background thread once a world is loaded, so their first use on the game thread
/// doesn't stop the game to JIT them. Measured on a test instance (get_perf's update.jit): the first run of each code
/// path (a task, a reflex branch, a command) cost 10-140 ms of main-thread JIT and type loading; warm, the same paths
/// took under 8 ms. Non-generic methods and constructors of every type in this assembly (incl. Core, which is compiled
/// into it); open generics are left to the runtime. Best effort: any failure is skipped; stops on unload.
/// </summary>
public sealed class JitWarmup : ModSystem
{
    private static volatile bool _stop;
    private static int _started;

    public override void OnModLoad()
    {
        _stop = false;
        _started = 0;
    }

    public override void Unload() => _stop = true;

    public override void OnWorldLoad()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0) return;
        var asm = typeof(JitWarmup).Assembly;
        var t = new Thread(() => Run(asm)) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "LlmPlayer JIT warmup" };
        t.Start();
    }

    private static void Run(Assembly asm)
    {
        var sw = Stopwatch.StartNew();
        int done = 0, failed = 0;
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types.Where(x => x != null).ToArray()!; }
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in types)
        {
            if (_stop) return;
            if (type.IsInterface || type.ContainsGenericParameters) continue;
            MethodBase[] methods;
            try { methods = type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)).ToArray(); }
            catch (Exception) { continue; }
            foreach (var m in methods)
            {
                if (_stop) return;
                if (m.IsAbstract || m.ContainsGenericParameters || m.IsStatic && m is ConstructorInfo) continue;
                if ((m.MethodImplementationFlags & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0) continue;
                try
                {
                    RuntimeHelpers.PrepareMethod(m.MethodHandle);
                    done++;
                }
                catch (Exception)
                {
                    failed++;
                }
            }
        }
        LlmPlayerMod.Log($"[perf] JIT warmup: {done} methods compiled in the background in {sw.ElapsedMilliseconds} ms ({failed} skipped)");
    }
}
