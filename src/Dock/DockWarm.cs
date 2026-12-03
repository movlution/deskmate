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
                        // Shortly after the first frame is out, before the user clicks Start, Dock popups, Pet chat, or Settings
                        Thread.Sleep(1200);
                        var sw = Stopwatch.StartNew();
                        DockPacer.EnsureStarted();
                        SkiaKit.WarmTypefaces();
                        SettingsArt.Warm();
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
                var seen = new HashSet<Type>();
                foreach (var root in Types())
                    n += CompileTypeTree(root, seen);
                return n;
            }

            static int CompileTypeTree(Type type, HashSet<Type> seen)
            {
                if (type == null || !seen.Add(type)) return 0;
                int n = 0;
                const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                if (!type.IsGenericTypeDefinition)
                {
                    foreach (var m in type.GetMethods(all))
                        if (Prepare(m, m.MethodHandle, m.IsAbstract, m.ContainsGenericParameters)) n++;
                    foreach (var c in type.GetConstructors(all))
                        if (Prepare(c, c.MethodHandle, false, false)) n++;
                }
                foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                    n += CompileTypeTree(nested, seen);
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
                    if (typeof(GlassSheet).IsAssignableFrom(t) || t == typeof(DockCard) || t == typeof(DockArrival) || t == typeof(DockPacer)) yield return t;
                yield return typeof(Painter);
                yield return typeof(Ink);
                yield return typeof(SkiaKit);
                yield return typeof(ZoomLayer);
                yield return typeof(CompGlass);
                yield return typeof(Spring);
                yield return typeof(Springs);
                yield return typeof(Ease);
                yield return typeof(GlassRecipe);
                yield return typeof(StartSearch);
                yield return typeof(SettingsPages);
                yield return typeof(PetChatInput);
                yield return typeof(PetChatButton);
                yield return typeof(PetChatLog);
                yield return typeof(PetChatBubble);
                yield return typeof(PetWellnessBubble);
                yield return typeof(BubbleButton);
                yield return typeof(PetActionBar);
                yield return typeof(PetIcons);
                yield return typeof(KitInk);
                yield return typeof(KitControl);
                yield return typeof(KitButton);
                yield return typeof(KitCheck);
                yield return typeof(KitPopup);
                yield return typeof(KitGroup);
                yield return typeof(KitRow);
                yield return typeof(KitText);
                yield return typeof(KitSwitch);
                yield return typeof(KitSegmented);
                yield return typeof(KitPalette);
                yield return typeof(KitSlider);
                yield return typeof(KitWindow);
                yield return typeof(KitPulse);
                yield return typeof(KitAnim);
                yield return typeof(MenuLook);
                yield return typeof(PrefsWindow);
                yield return typeof(SettingsHub);
                yield return typeof(System.Windows.Forms.TextRenderer);
            }
        }
    }
}
