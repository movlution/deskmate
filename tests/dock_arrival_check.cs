using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Threading;

namespace Deskmate
{
    // Dock card arrival: progress follows the clock and restarts at the first visible frame,
    // the sheen band is not cut by the strip it is filled through, and the idle JIT warm compiles without running anything
    public static class DockArrivalCheck
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static void SetJuice(JuiceLevel level)
        {
            typeof(Anim).GetProperty("Juice", Any).GetSetMethod(true).Invoke(null, new object[] { level });
        }

        static float Reveal(Type t, object arrival, int block, out float dy)
        {
            var args = new object[] { block, 0f };
            float e = (float)t.GetMethod("Reveal", Any).Invoke(arrival, args);
            dy = (float)args[1];
            return e;
        }

        public static string Run()
        {
            var type = typeof(Island).GetNestedType("DockArrival", BindingFlags.NonPublic);
            Assert(type != null, "DockArrival should exist");
            Anim.Reduced = false;
            SetJuice(JuiceLevel.Balanced);
            var arrival = Activator.CreateInstance(type, true);
            Assert((bool)type.GetMethod("Begin", Any).Invoke(arrival, new object[] { 400f, 300f, null }), "Balanced motion should start an arrival");

            // Setup and the first paint happen before the card shows: the clock starts over there
            Thread.Sleep(150);
            float dy;
            float late = Reveal(type, arrival, 0, out dy);
            Assert(late > 0.9f, "Reveal follows elapsed time, not frames: " + late);
            type.GetMethod("Restart", Any).Invoke(arrival, null);
            float first = Reveal(type, arrival, 0, out dy);
            Assert(first < 0.1f && dy > 4.5f, "The first visible frame starts at the beginning of the reveal: " + first + ", " + dy);
            Thread.Sleep(60);
            float next = Reveal(type, arrival, 0, out dy);
            Assert(next > first && next < 1f, "Progress only moves forward with the clock: " + first + " then " + next);

            // The sheen is filled through a tilted strip: it must match filling the whole card, which is what it replaced
            const int w = 400, h = 300;
            var brush = (LinearGradientBrush)type.GetField("sheen", Any).GetValue(arrival);
            float bandW = (float)type.GetField("sheenW", Any).GetValue(arrival);
            float reach = (float)Math.Tan(14 * Math.PI / 180) * h;
            int worst = 0, differing = 0, sampled = 0, lit = 0;
            foreach (float t in new[] { 0.15f, 0.4f, 0.65f, 0.9f })
            {
                using (var strip = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
                using (var whole = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
                using (var clip = new GraphicsPath())
                {
                    clip.AddRectangle(new RectangleF(0, 0, w, h));
                    using (var g = Graphics.FromImage(strip))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        type.GetMethod("SheenAt", Any).Invoke(arrival, new object[] { g, clip, (float)w, (float)h, t });
                    }
                    using (var g = Graphics.FromImage(whole))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.SetClip(clip);
                        brush.ResetTransform();
                        brush.RotateTransform(14f);
                        brush.TranslateTransform(Ease.Lerp(-bandW * 1.05f, w + reach + 4f, Ease.InOutCubic(t)), 0, MatrixOrder.Append);
                        g.FillRectangle(brush, 0, 0, w, h);
                    }
                    for (int y = 0; y < h; y += 2)
                        // Column 0 is the image border, where the strip's antialiased edge differs by a few levels
                        for (int x = 1; x < w; x += 2)
                        {
                            Color a = strip.GetPixel(x, y), b = whole.GetPixel(x, y);
                            int d = Math.Max(Math.Max(Math.Abs(a.R - b.R), Math.Abs(a.G - b.G)), Math.Max(Math.Abs(a.B - b.B), Math.Abs(a.A - b.A)));
                            sampled++;
                            if (b.A > 0) lit++;
                            if (d > 0) differing++;
                            worst = Math.Max(worst, d);
                        }
                }
            }
            Assert(lit > 1000, "The reference sheen should light part of the card: " + lit);
            Assert(worst <= 2 && differing * 1000 <= sampled, "Filling only the strip changes the sheen: worst " + worst + ", " + differing + " of " + sampled + " samples");
            type.GetMethod("End", Any).Invoke(arrival, null);

            var warm = typeof(Island).GetNestedType("SheetWarm", BindingFlags.NonPublic);
            Assert(warm != null, "SheetWarm should exist");
            var compile = warm.GetMethod("Compile", Any);
            int first1 = (int)compile.Invoke(null, null), second = (int)compile.Invoke(null, null);
            Assert(first1 > 100, "The idle warm should reach the card paint path: " + first1 + " methods");
            Assert(second == first1, "Compiling again finds the same methods and does nothing new");

            return "dock arrival check passed: reveal restarts at 0 (" + first.ToString("0.00") + "), sheen strip matches the full fill (worst diff " + worst + "), " + first1 + " methods warmed";
        }
    }
}
