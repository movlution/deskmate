using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;

namespace Deskmate
{
    // Always shown keeps the dock's strip out of the work area, and the claim survives what Windows does to registrations.
    // A fake shell stands in for Windows, so nothing here touches the real desktop.
    public static class DockReserveCheck
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        // Work area = monitor minus the strips of registered, positioned bars; a bar never counts itself when asked
        sealed class FakeShell : IAppBarShell
        {
            public readonly Dictionary<IntPtr, Rectangle> Monitors = new Dictionary<IntPtr, Rectangle>();
            public readonly Dictionary<IntPtr, Rectangle> Strips = new Dictionary<IntPtr, Rectangle>();
            public readonly HashSet<IntPtr> Registered = new HashSet<IntPtr>();
            public readonly Dictionary<IntPtr, IntPtr> Home = new Dictionary<IntPtr, IntPtr>();
            public int Adds;

            public bool Add(IntPtr hwnd, int callbackMessage) { Adds++; Registered.Add(hwnd); return true; }
            public void Remove(IntPtr hwnd) { Registered.Remove(hwnd); Strips.Remove(hwnd); }

            public Rectangle Query(IntPtr hwnd, Rectangle wanted)
            {
                var rc = wanted;
                foreach (var kv in Strips)
                    if (kv.Key != hwnd && Registered.Contains(kv.Key) && kv.Value.IntersectsWith(rc))
                        rc.Y = kv.Value.Top - rc.Height;
                return rc;
            }

            public void Set(IntPtr hwnd, Rectangle strip)
            {
                // Windows ignores the position of a window that is not registered
                if (Registered.Contains(hwnd)) Strips[hwnd] = strip;
            }

            public Rectangle Work(IntPtr monitor)
            {
                Rectangle m;
                if (!Monitors.TryGetValue(monitor, out m)) return Rectangle.Empty;
                int bottom = m.Bottom;
                foreach (var kv in Strips)
                    if (Registered.Contains(kv.Key) && m.IntersectsWith(kv.Value) && kv.Value.Top < bottom) bottom = kv.Value.Top;
                return Rectangle.FromLTRB(m.Left, m.Top, m.Right, bottom);
            }

            // Explorer restarts: every registration is gone
            public void ExplorerRestarts() { Registered.Clear(); Strips.Clear(); }
        }

        static readonly IntPtr Main = new IntPtr(100), Second = new IntPtr(200);

        static DockReserve New(FakeShell shell) { return new DockReserve(shell, 0x8032); }

        public static string Run()
        {
            var monitor = new Rectangle(0, 0, 1920, 1080);
            var shell = new FakeShell();
            shell.Monitors[Main] = monitor;
            var dock = New(shell);
            var window = new IntPtr(1);

            // Switching to Always shown takes the strip at once
            Assert(shell.Work(Main).Bottom == 1080 && dock.Honored(Main), "Nothing is claimed yet");
            var strip = dock.Claim(window, monitor, 58);
            Assert(strip == new Rectangle(0, 1022, 1920, 58) && dock.Top == 1022, "The strip is the dock height on the bottom edge: " + strip);
            Assert(shell.Work(Main).Bottom == 1022, "Maximized windows stop above the dock: " + shell.Work(Main));
            Assert(dock.Honored(Main) && dock.Registered, "The claim is honored");

            // Claiming again (any setting change) does not stack
            dock.Claim(window, monitor, 58);
            dock.Claim(window, monitor, 58);
            Assert(shell.Work(Main).Bottom == 1022, "A repeated claim reserves once: " + shell.Work(Main));

            // A taller dock (size changed) reserves the new height
            dock.Claim(window, monitor, 74);
            Assert(shell.Work(Main).Bottom == 1006, "A size change moves the reservation: " + shell.Work(Main));
            dock.Claim(window, monitor, 58);

            // Auto and When covered give the space back
            dock.Release();
            Assert(shell.Work(Main).Bottom == 1080 && !dock.Registered && dock.Top == 0, "Auto gives the work area back: " + shell.Work(Main));
            dock.Release();
            Assert(shell.Work(Main).Bottom == 1080, "Releasing twice is harmless");

            // ... and Always shown takes it again, in either order
            dock.Claim(window, monitor, 58);
            Assert(shell.Work(Main).Bottom == 1022, "Back to Always shown reserves again");

            // Explorer restarts: Windows drops the registration without telling the dock
            shell.ExplorerRestarts();
            Assert(shell.Work(Main).Bottom == 1080, "The work area is whole again after the restart");
            Assert(!dock.Honored(Main), "The dock notices the work area stopped short of its strip");
            dock.Claim(window, monitor, 58);
            Assert(shell.Work(Main).Bottom == 1022 && dock.Honored(Main), "Claiming again registers again: " + shell.Work(Main));

            // The window handle is recreated: the old registration goes, the new one holds
            var recreated = new IntPtr(2);
            dock.Claim(recreated, monitor, 58);
            Assert(!shell.Registered.Contains(window) && shell.Registered.Contains(recreated), "Only the current handle stays registered");
            Assert(shell.Work(Main).Bottom == 1022, "One strip after a handle change: " + shell.Work(Main));
            dock.Release();

            // A Windows taskbar that is shown: the dock stands above it
            var taskbar = new IntPtr(7);
            shell.Registered.Add(taskbar);
            shell.Strips[taskbar] = new Rectangle(0, 1040, 1920, 40);
            var above = dock.Claim(window, monitor, 58, 3);
            Assert(above.Bottom == 1040 && dock.Top == 982, "The dock sits above a visible taskbar: " + above);
            Assert(dock.Honored(Main), "The claim above a taskbar is honored");
            dock.Release();

            // An auto-hidden taskbar's 2 px reveal strip: full-width dock covers it and leaves no gap under maximized windows
            shell.Strips[taskbar] = new Rectangle(0, 1078, 1920, 2);
            var flushed = dock.Claim(window, monitor, 58, 3);
            Assert(flushed == new Rectangle(0, 1022, 1920, 58), "Full-width dock covers the 2 px reveal strip: " + flushed);
            Assert(shell.Work(Main).Bottom == 1022 && dock.Top == 1022, "Work area stops directly on the dock top with no gap: " + shell.Work(Main));
            Assert(dock.Honored(Main), "Flushed claim stays honored");
            dock.Release();
            shell.Remove(taskbar);

            // Two monitors: each dock reserves only its own edge
            var rightMonitor = new Rectangle(1920, 0, 1366, 768);
            shell.Monitors[Second] = rightMonitor;
            var other = New(shell);
            var otherWindow = new IntPtr(3);
            dock.Claim(window, monitor, 58);
            other.Claim(otherWindow, rightMonitor, 50);
            Assert(shell.Work(Main).Bottom == 1022 && shell.Work(Second).Bottom == 718, "Each monitor loses only its own strip: " + shell.Work(Main) + " " + shell.Work(Second));
            other.Release();
            Assert(shell.Work(Main).Bottom == 1022 && shell.Work(Second).Bottom == 768, "Releasing one dock leaves the other reserved");
            dock.Release();

            // A dock that closes leaves no strip behind
            dock.Claim(window, monitor, 58);
            dock.Release();
            Assert(shell.Strips.Count == 0 && shell.Registered.Count == 0, "Nothing is left registered");

            // The dock wires it in: one reservation per dock window, checked by the tick, and AppBar messages bypass TrayHost
            var dockType = typeof(Island).GetNestedType("DockWindow", BindingFlags.NonPublic);
            Assert(dockType.GetField("reserve", Any) != null && dockType.GetMethod("KeepReserved", Any) != null, "DockWindow owns a reservation and keeps it");
            Assert(typeof(Native).GetMethod("AppBarMessage", Any) != null, "Native.AppBarMessage must exist so AppBar calls bypass TrayHost");
            int nested = TrayHost.WithExplorerAppBar(() => TrayHost.WithExplorerAppBar(() => 42));
            Assert(nested == 42, "TrayHost.WithExplorerAppBar must be re-entrant");
            return "dock reserve passed: claim on switch, no stacking, size change, release, Explorer restart, handle change, visible taskbar, two monitors, TrayHost bypass";
        }
    }
}
