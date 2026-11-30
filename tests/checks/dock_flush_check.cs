using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Deskmate
{
    // The full-width bar reaches the monitor's bottom and right edges: a few px Windows leaves under the work area
    // are covered, a real taskbar (tens of px) is not, and the GPU glass clip region does not drop the last px
    public static class DockFlushCheck
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr hrgn, out Native.RECT lprc);
        [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr hrgn, int x, int y);

        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static void CheckClipRegion(Rectangle rect, int diameter)
        {
            IntPtr rgn = CompGlass.CompBackdrop.CreateClipRegion(rect, diameter);
            Assert(rgn != IntPtr.Zero, "Clip region must be created for " + rect + " d=" + diameter);
            try
            {
                Native.RECT box;
                GetRgnBox(rgn, out box);
                Assert(box.Left == rect.Left && box.Top == rect.Top && box.Right == rect.Right && box.Bottom == rect.Bottom,
                    "Clip region box must match " + rect + " exactly for d=" + diameter + ", got (" + box.Left + "," + box.Top + "," + box.Right + "," + box.Bottom + ")");
                int midX = (rect.Left + rect.Right) / 2;
                int midY = (rect.Top + rect.Bottom) / 2;
                Assert(PtInRegion(rgn, rect.Right - 1, midY), "Rightmost pixel must stay inside clip region for d=" + diameter);
                Assert(PtInRegion(rgn, midX, rect.Bottom - 1), "Bottommost pixel must stay inside clip region for d=" + diameter);
                if (diameter == 0)
                    Assert(PtInRegion(rgn, rect.Right - 1, rect.Bottom - 1), "Bottom-right corner must stay inside full-width clip region");
            }
            finally
            {
                Native.DeleteObject(rgn);
            }
        }

        public static string Run()
        {
            var dock = typeof(Island).GetNestedType("DockWindow", BindingFlags.NonPublic);
            Assert(dock != null, "DockWindow should exist");
            var flush = dock.GetMethod("FlushBottom", Any);
            Assert(flush != null, "DockWindow.FlushBottom should exist");
            foreach (var monitor in new[] { new Rectangle(0, 0, 1366, 768), new Rectangle(0, 0, 1920, 1080), new Rectangle(-2560, 120, 2560, 1440) })
            {
                foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
                {
                    int reach = (int)Math.Ceiling(3 * scale);
                    Func<int, int> at = gap => (int)flush.Invoke(null, new object[] { monitor, monitor.Bottom - gap, scale });
                    Assert(at(0) == monitor.Bottom, "No gap stays flush at " + scale);
                    for (int gap = 1; gap <= reach; gap++)
                        Assert(at(gap) == monitor.Bottom, "A " + gap + " px sliver is covered at " + scale + " on " + monitor);
                    Assert(at(reach + 1) == monitor.Bottom - reach - 1, "Past the sliver limit the edge is left alone at " + scale);
                    Assert(at((int)Math.Ceiling(48 * scale)) == monitor.Bottom - (int)Math.Ceiling(48 * scale), "A visible taskbar is never covered at " + scale);
                    Assert(at(-4) == monitor.Bottom + 4, "A bottom past the monitor is left alone");
                }
            }
            CheckClipRegion(new Rectangle(0, 100, 1920, 58), 0);
            CheckClipRegion(new Rectangle(0, 99, 1365, 73), 0);
            CheckClipRegion(new Rectangle(200, 100, 800, 58), 42);
            return "dock flush passed: 1 to 3 px slivers covered at 100, 125, 150 and 200 percent, clip regions cover bottom and right edges cleanly";
        }
    }
}
