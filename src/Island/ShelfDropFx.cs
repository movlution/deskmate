using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Deskmate
{
    // Landing of files dropped on "Taruh di rak" or "Ubah format": up to three icons fly to the slot, then one ripple.
    // Cosmetic only; the real action has already happened. Inert when Anim.JuiceScale is 0.
    partial class Island
    {
        sealed class DropFly
        {
            public Bitmap Img;
            public float Delay;
        }

        readonly List<DropFly> dropFlies = new List<DropFly>();
        ImageAttributes dropAttr;
        ColorMatrix dropMatrix;
        DateTime dropFxUtc = DateTime.MinValue;
        PointF dropFxFrom, dropFxSlot;
        View dropFxView;
        const double DropFlySeconds = 0.32, DropFlyStagger = 0.04, DropRippleSeconds = 0.42;
        const float DropIcon = 34;

        // The animation only starts when the drop was accepted
        void LandDrop(string[] files, int screenX, int screenY, bool convert)
        {
            ClearDropFx();
            if (Anim.JuiceScale <= 0f || canvas == null) return;
            float w = shell.Width, h = shell.Height, lx = 34;
            if (DropSplit)
            {
                float bw = (w - 26) / 2;
                lx = 10 + (convert ? bw + 6 : 0) + bw / 2;
            }
            dropFxSlot = new PointF(shell.X + lx, shell.Y + h / 2);
            dropFxFrom = new PointF(screenX, screenY);
            int px = (int)Math.Ceiling(DropIcon * scale);
            foreach (var raw in files)
            {
                if (dropFlies.Count == 3) break;
                if (!ShelfSafe(raw)) continue;
                Bitmap icon = null;
                try { icon = ShellThumbs.Icon(raw, px); }
                catch (Exception ex) { Log.Write("drop icon: " + ex.Message); }
                dropFlies.Add(new DropFly { Img = icon, Delay = dropFlies.Count * (float)DropFlyStagger });
            }
            if (dropFlies.Count == 0) return;
            dropFxView = convert ? View.Convert : View.ShelfDrop;
            dropFxUtc = DateTime.UtcNow;
            dropAttr = new ImageAttributes();
            dropMatrix = new ColorMatrix();
            Kick();
        }

        bool DropFxMoving() { return dropFlies.Count > 0; }

        void ClearDropFx()
        {
            foreach (var f in dropFlies) if (f.Img != null) f.Img.Dispose();
            dropFlies.Clear();
            if (dropAttr != null) { dropAttr.Dispose(); dropAttr = null; }
        }

        // The landing only belongs to the view the drop led to; anything else ends it
        void DrawDropFx(DateTime now)
        {
            if (dropFlies.Count == 0) return;
            double t0 = (now - dropFxUtc).TotalSeconds, flyEnd = DropFlySeconds + (dropFlies.Count - 1) * DropFlyStagger;
            float js = Math.Min(Anim.JuiceScale, 1.6f);
            if (js <= 0f || current != dropFxView || dropActive || opacity.Target <= 0f || t0 >= flyEnd + DropRippleSeconds) { ClearDropFx(); return; }
            var st = g.Save();
            g.ResetTransform();
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            var from = new PointF(dropFxFrom.X - frameLeft, dropFxFrom.Y - frameTop);
            var to = new PointF(dropFxSlot.X * scale, dropFxSlot.Y * scale);
            float arc = 26 * scale * js, midX = (from.X + to.X) / 2, midY = Math.Min(from.Y, to.Y) - arc;
            // Back to front, so the first file ends up on top of the stack
            for (int i = dropFlies.Count - 1; i >= 0; i--)
            {
                var f = dropFlies[i];
                float t = Ease.Clamp01((float)((t0 - f.Delay) / DropFlySeconds));
                if (t >= 1f) continue;
                float e = Ease.OutCubic(t), u = 1 - e;
                float x = u * u * from.X + 2 * u * e * midX + e * e * to.X, y = u * u * from.Y + 2 * u * e * midY + e * e * to.Y;
                float size = DropIcon * scale * (1 - 0.4f * e), off = i * 4 * scale * u, alpha = 1 - Ease.Clamp01((t - 0.8f) / 0.2f);
                var dst = new RectangleF(x - size / 2 + off, y - size / 2 + off, size, size);
                if (f.Img != null)
                {
                    dropMatrix.Matrix33 = alpha;
                    dropAttr.SetColorMatrix(dropMatrix);
                    g.DrawImage(f.Img, Rectangle.Round(dst), 0, 0, f.Img.Width, f.Img.Height, GraphicsUnit.Pixel, dropAttr);
                }
                else p.FillRound(dst, 6 * scale, Ink.A(p.T.Text, 0.35f * alpha));
            }
            // One hairline ring where the last icon lands
            double rt = (t0 - flyEnd + 0.06) / DropRippleSeconds;
            if (rt > 0 && rt < 1)
            {
                float r = (6 + 14 * js) * scale * Ease.OutCubic((float)rt);
                g.DrawEllipse(p.P(Ink.A(p.T.Accent, 0.38f * (1f - (float)rt)), 1.2f * scale), to.X - r, to.Y - r, r * 2, r * 2);
            }
            g.Restore(st);
        }
    }
}
