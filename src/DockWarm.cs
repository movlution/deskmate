using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Deskmate
{
    partial class Island
    {
        // The first card of a session compiles its whole paint path on the UI thread (hundreds of ms); do it once, idle and off-thread
        static class SheetWarm
        {
            static int started;

            public static void Start()
            {
                if (Interlocked.Exchange(ref started, 1) != 0) return;
                var t = new Thread(delegate ()
                {
                    try
                    {
                        // After the first dock frames and the Start catalog prewarm
                        Thread.Sleep(3000);
                        var sw = Stopwatch.StartNew();
                        int n = Compile();
                        if (Environment.GetEnvironmentVariable("DESKMATE_FPS") == "1") Log.Write("sheet jit " + n + " methods in " + sw.ElapsedMilliseconds + "ms");
                    }
                    catch (Exception ex) { Log.Write("sheet jit: " + ex.Message); }
                }) { IsBackground = true, Name = "sheet jit", Priority = ThreadPriority.BelowNormal };
                ThreadPool.QueueUserWorkItem(delegate { t.Start(); });
            }

            // Compiles without running anything; safe on any thread
            internal static int Compile()
            {
                int n = 0;
                foreach (var type in Types())
                {
                    if (type.IsGenericTypeDefinition) continue;
                    const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                    foreach (var m in type.GetMethods(all))
                        if (Prepare(m, m.MethodHandle, m.IsAbstract, m.ContainsGenericParameters)) n++;
                    foreach (var c in type.GetConstructors(all))
                        if (Prepare(c, c.MethodHandle, false, false)) n++;
                }
                return n;
            }

            static bool Prepare(MethodBase m, RuntimeMethodHandle handle, bool isAbstract, bool generic)
            {
                if (isAbstract || generic) return false;
                try
                {
                    if (m.GetMethodBody() == null) return false;
                    RuntimeHelpers.PrepareMethod(handle);
                    return true;
                }
                catch (Exception) { return false; }
            }

            static IEnumerable<Type> Types()
            {
                foreach (var t in typeof(Island).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                    if (typeof(GlassSheet).IsAssignableFrom(t) || t == typeof(DockCard) || t == typeof(DockArrival)) yield return t;
                yield return typeof(Painter);
                yield return typeof(Ink);
                yield return typeof(Spring);
                yield return typeof(Springs);
                yield return typeof(Ease);
                yield return typeof(GlassRecipe);
            }
        }
    }
}
