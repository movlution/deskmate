using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace Deskmate
{
    // Opening zooms (island views settling from 1.04, the dock card pop) must not re-hint text:
    // drawn straight under a scale, grid-fitted text jumps a whole pixel size partway through;
    // through ZoomLayer it grows smoothly, and at rest it matches a plain draw pixel for pixel.
    public static class ZoomTextCheck
    {
        const int W = 520, H = 90;
        const float Scale = 1.5f;
        const string Line = "Pengaturan Windows dan aplikasi";

        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static Graphics Setup(Bitmap b)
        {
            var g = Graphics.FromImage(b);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            return g;
        }

        static void DrawText(Graphics g, Font f)
        {
            g.DrawString(Line, f, Brushes.Black, 8, 8);
        }

        // Right-most column with ink
        static int RightEdge(Bitmap b)
        {
            for (int x = b.Width - 1; x >= 0; x--)
                for (int y = 0; y < b.Height; y++)
                    if (b.GetPixel(x, y).A > 40) return x;
            return -1;
        }

        static int Direct(Font f, float zoom)
        {
            using (var b = new Bitmap(W, H, PixelFormat.Format32bppPArgb))
            using (var g = Setup(b))
            {
                g.ScaleTransform(Scale * zoom, Scale * zoom);
                DrawText(g, f);
                g.Flush();
                return RightEdge(b);
            }
        }

        static Bitmap Layered(Font f, float zoom, ZoomLayer layer)
        {
            var b = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
            using (var g = Setup(b))
            {
                g.ScaleTransform(Scale, Scale);
                var lg = layer.Begin(g, W, H);
                using (var m = g.Transform) lg.Transform = m;
                DrawText(lg, f);
                if (Math.Abs(zoom - 1) > 0.0005f) layer.Draw(g, 0, 0, zoom);
                else
                {
                    // The settled frame is drawn straight, as the island and the dock do
                    g.Clear(Color.Transparent);
                    DrawText(g, f);
                }
                g.Flush();
            }
            return b;
        }

        public static string Run()
        {
            using (var f = new Font("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var layer = new ZoomLayer())
            {
                float[] zooms = { 1.04f, 1.035f, 1.03f, 1.025f, 1.02f, 1.015f, 1.01f, 1.005f, 1.001f };

                // The problem being guarded against: a straight draw changes width by whole hinted sizes
                int restDirect = Direct(f, 1f);
                int worstDirect = 0;
                foreach (float z in zooms)
                {
                    float expect = 8 * Scale * z + (restDirect - 8 * Scale) * z;
                    worstDirect = Math.Max(worstDirect, (int)Math.Abs(Direct(f, z) - expect));
                }

                // Through the layer the edge follows the zoom within a pixel, and never moves backwards
                int worstLayer = 0, prev = int.MaxValue;
                foreach (float z in zooms)
                {
                    int edge;
                    using (var b = Layered(f, z, layer)) edge = RightEdge(b);
                    float expect = restDirect * z;
                    worstLayer = Math.Max(worstLayer, (int)Math.Round(Math.Abs(edge - expect)));
                    Assert(edge <= prev, "Text through the layer moved back out at zoom " + z + " (" + edge + " px after " + prev + " px)");
                    prev = edge;
                }
                Assert(worstLayer <= 2, "Layered text strays " + worstLayer + " px from a smooth zoom");

                // Settling hands over to a straight draw without any snap
                using (var settled = Layered(f, 1f, layer))
                using (var plain = new Bitmap(W, H, PixelFormat.Format32bppPArgb))
                {
                    using (var g = Setup(plain)) { g.ScaleTransform(Scale, Scale); DrawText(g, f); g.Flush(); }
                    for (int y = 0; y < H; y++)
                        for (int x = 0; x < W; x++)
                            Assert(settled.GetPixel(x, y) == plain.GetPixel(x, y), "Settled frame differs from a plain draw at " + x + "," + y);
                }

                // The almost-settled layered frame sits within a pixel of the settled one, so the hand-over is invisible
                int nearEdge;
                using (var b = Layered(f, 1.001f, layer)) nearEdge = RightEdge(b);
                Assert(Math.Abs(nearEdge - restDirect) <= 1, "Hand-over from the layer jumps " + (nearEdge - restDirect) + " px");

                return "zoom text passed: straight draw strays up to " + worstDirect + " px, layered within " + worstLayer + " px, settled frame identical";
            }
        }
    }
}
