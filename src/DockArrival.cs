using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Deskmate
{
    partial class Island
    {
        // One-shot arrival of a dock card: blocks step in, one sheen pass, a brief app-tinted hairline.
        // Inactive (and costing nothing) when Anim.JuiceScale is 0 or Windows is in High Contrast.
        sealed class DockArrival : IDisposable
        {
            // Everything below finishes inside this
            public const double Total = 0.5;
            const double SheenFrom = 0.06, SheenSecs = 0.38, RevealGap = 0.035, RevealSecs = 0.18;
            // Later blocks share the sixth block's timing
            const int RevealMax = 5;
            const float SheenTilt = 14f;

            readonly Stopwatch clock = new Stopwatch();
            LinearGradientBrush sheen;
            float sheenW;
            Color tint;
            bool hasTint;

            public bool Active { get; private set; }
            public float Juice { get; private set; }
            public double Elapsed { get { return clock.Elapsed.TotalSeconds; } }
            public bool Finished { get { return Elapsed >= Total; } }

            // False when the card should arrive exactly as before
            public bool Begin(float width, float height, Image tintSource)
            {
                End();
                Juice = Ink.HighContrast ? 0f : Anim.JuiceScale;
                if (Juice <= 0f) return false;
                hasTint = tintSource != null && HuePick(tintSource, out tint);
                // Low enough that Faint text keeps its floor under the band
                float peak = Math.Min(0.07f, 0.045f * Juice);
                Color c = Ink.Sheen(255);
                if (hasTint) c = Ink.Mix(c, tint, 0.3f);
                sheenW = width * 0.45f;
                // Gradient brushes cannot clamp: the tile is longer than any sweep, so no second band shows
                float span = 2f * (width + (float)Math.Tan(SheenTilt * Math.PI / 180) * height + 2f * sheenW);
                sheen = new LinearGradientBrush(new RectangleF(0, 0, span, 64), Color.Transparent, Color.Transparent, LinearGradientMode.Horizontal);
                sheen.InterpolationColors = new ColorBlend(4)
                {
                    Colors = new[] { Color.FromArgb(0, c), Color.FromArgb((int)(peak * 255), c), Color.FromArgb(0, c), Color.FromArgb(0, c) },
                    Positions = new[] { 0f, sheenW / 2f / span, sheenW / span, 1f }
                };
                clock.Restart();
                Active = true;
                return true;
            }

            // Setup and the first paint come before the card is visible, so the clock starts again there
            public void Restart() { if (Active) clock.Restart(); }

            public void End()
            {
                Active = false;
                hasTint = false;
                if (sheen != null) { sheen.Dispose(); sheen = null; }
            }

            public void Dispose() { End(); }

            // 0 to 1 for block i, and how far it still has to rise
            public float Reveal(int i, out float dy) { return Active ? RevealAt(Elapsed, i, out dy) : NoReveal(out dy); }

            static float NoReveal(out float dy) { dy = 0; return 1f; }

            // The same step for anything that arrives in blocks, given seconds since it began
            public static float RevealAt(double elapsed, int i, out float dy)
            {
                dy = 0;
                float t = (float)((elapsed - Math.Min(i, RevealMax) * RevealGap) / RevealSecs);
                if (t >= 1f) return 1f;
                float e = Ease.OutCubic(t);
                dy = (1 - e) * 6f;
                return e;
            }

            // The hairline carries the app colour for the first half second, then is the plain edge again
            public Color Edge(Color plain)
            {
                if (!Active || !hasTint) return plain;
                float k = 0.5f * (1f - Ease.Clamp01((float)(Elapsed / Total)));
                return k <= 0f ? plain : Ink.Mix(plain, tint, k);
            }

            readonly PointF[] sheenBand = new PointF[4];

            // Under the content, so text keeps its contrast; one pass, never repeated
            public void Sheen(Graphics g, GraphicsPath clip, float w, float h)
            {
                if (!Active || sheen == null) return;
                SheenAt(g, clip, w, h, (float)((Elapsed - SheenFrom) / SheenSecs));
            }

            void SheenAt(Graphics g, GraphicsPath clip, float w, float h, float t)
            {
                if (t <= 0f || t >= 1f) return;
                // Tilted, so the lower end of the band trails the top by reach; both ends start and finish clear of the card
                float reach = (float)Math.Tan(SheenTilt * Math.PI / 180) * h;
                float x = Ease.Lerp(-sheenW * 1.05f, w + reach + 4f, Ease.InOutCubic(t));
                var st = g.Save();
                g.SetClip(clip, CombineMode.Intersect);
                sheen.ResetTransform();
                sheen.RotateTransform(SheenTilt);
                sheen.TranslateTransform(x, 0, MatrixOrder.Append);
                // The colour lives in a tilted strip; filling the whole card spent half the pass on clear pixels
                float run = sheenW / (float)Math.Cos(SheenTilt * Math.PI / 180) + 2f;
                sheenBand[0] = new PointF(x - 1f, 0);
                sheenBand[1] = new PointF(x + run, 0);
                sheenBand[2] = new PointF(x + run - reach, h);
                sheenBand[3] = new PointF(x - 1f - reach, h);
                g.FillPolygon(sheen, sheenBand);
                g.Restore(st);
            }
        }
    }
}
