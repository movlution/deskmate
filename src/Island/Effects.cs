using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SkiaSharp;

namespace Deskmate
{
    enum FlyerMode { Suck, Slide, Scatter }

    // Pre-captured pixel buffer for one Vanish batch (direct DIB memcpy, zero GDI+ Bitmap overhead)
    sealed class FlyerSlice : IDisposable
    {
        public IntPtr Bits;
        public int W, H, Stride;
        public Bitmap Fallback;

        public unsafe void CaptureFromDib(IntPtr dibBits, int dibStride, Rectangle px)
        {
            W = px.Width;
            H = px.Height;
            Stride = W * 4;
            int bytes = Stride * H;
            Bits = (IntPtr)NativeMemory.Alloc((nuint)bytes);
            byte* src = (byte*)dibBits + (long)px.Y * dibStride + (long)px.X * 4;
            byte* dst = (byte*)Bits;
            for (int y = 0; y < H; y++)
                Buffer.MemoryCopy(src + (long)y * dibStride, dst + (long)y * Stride, Stride, Stride);
        }

        public void Dispose()
        {
            if (Fallback != null) { Fallback.Dispose(); Fallback = null; }
            FreeBits();
            W = H = Stride = 0;
            GC.SuppressFinalize(this);
        }

        unsafe void FreeBits()
        {
            if (Bits != IntPtr.Zero) { NativeMemory.Free((void*)Bits); Bits = IntPtr.Zero; }
        }

        ~FlyerSlice() { FreeBits(); }
    }

    // Removed item's last picture, flying out
    class Flyer
    {
        public FlyerSlice Slice;
        // Slice part this flyer carries; tiles share
        public Rectangle Src;
        // Screen device pixels at capture
        public RectangleF From;
        public PointF Target;
        public FlyerMode Mode;
        public bool Gulp;
        public float Delay, Vx, Vy, Spin;
    }

    // Exit animations: into the trash, light horizontal slide, or scattered
    partial class Island
    {
        readonly List<Flyer> flyers = new List<Flyer>();
        readonly List<FlyerSlice> flyerSlices = new List<FlyerSlice>();
        readonly Random flyRandom = new Random();
        SKPaint flyerSkPaint;
        ImageAttributes flyerFallbackAttr;
        readonly ColorMatrix flyerFallbackMatrix = new ColorMatrix();
        DateTime flyUtc, trashGulpUtc = DateTime.MinValue;
        // Trash button centre, canvas units
        PointF trashPt;
        const double SuckSeconds = 0.22, SlideSeconds = 0.18, ScatterSeconds = 0.42;

        static double FlyerDuration(FlyerMode mode)
        {
            double baseSecs = mode == FlyerMode.Suck ? SuckSeconds : mode == FlyerMode.Slide ? SlideSeconds : ScatterSeconds;
            if (Anim.JuiceScale <= 0f || Ink.HighContrast) baseSecs *= 0.72;
            return Math.Max(0.06, Anim.Response((float)baseSecs));
        }

        // Local rect to canvas units
        RectangleF CanvasRect(RectangleF local)
        {
            local.Offset(originX, originY + hitDy);
            return local;
        }

        // Drawn row rects by hit id prefix
        List<RectangleF> RowRects(string prefix, string exclude)
        {
            var list = new List<RectangleF>();
            foreach (var h in hits)
                if (h.Id.StartsWith(prefix, StringComparison.Ordinal) && h.Id.Length > prefix.Length && char.IsDigit(h.Id[prefix.Length]) &&
                    (exclude == null || !h.Id.StartsWith(exclude, StringComparison.Ordinal)))
                    list.Add(h.Rect);
            list.Sort((a, b) => a.Y.CompareTo(b.Y));
            return list;
        }

        // Capture rows from last frame, send off
        void Vanish(IEnumerable<RectangleF> rects, bool toTrash)
        {
            if (toTrash) { VanishTo(rects, trashPt, true); return; }
            VanishTo(rects, PointF.Empty, false, FlyerMode.Scatter);
        }

        // Light single-row dismiss glide (used for notifications)
        void VanishSlide(RectangleF rect)
        {
            VanishTo(new[] { rect }, PointF.Empty, false, FlyerMode.Slide);
        }

        void VanishTo(IEnumerable<RectangleF> rects, PointF targetCanvasPt, bool gulp)
        {
            VanishTo(rects, targetCanvasPt, gulp, FlyerMode.Suck);
        }

        void VanishTo(IEnumerable<RectangleF> rects, PointF targetCanvasPt, bool gulp, FlyerMode mode)
        {
            if (Anim.Reduced || canvas == null) return;
            bool calmFx = Anim.JuiceScale <= 0f || Ink.HighContrast;
            float stagger = calmFx ? 0f : Anim.Response(0.015f);
            bool directDib = dibBits != IntPtr.Zero && canvasW > 0 && canvasH > 0;
            int dibStride = canvasW * 4;
            int i = 0;
            foreach (var r in rects)
            {
                if (r.IsEmpty) continue;
                var px = Rectangle.Intersect(Rectangle.Round(new RectangleF(r.X * scale, r.Y * scale, r.Width * scale, r.Height * scale)), new Rectangle(0, 0, canvasW, canvasH));
                if (px.Width < 4 || px.Height < 4) continue;
                var slice = new FlyerSlice();
                if (directDib)
                {
                    if (i == 0 && g != null) g.Flush(FlushIntention.Sync);
                    slice.CaptureFromDib(dibBits, dibStride, px);
                }
                else
                {
                    var img = new Bitmap(px.Width, px.Height, PixelFormat.Format32bppPArgb);
                    using (var fg = Graphics.FromImage(img))
                    {
                        fg.CompositingMode = CompositingMode.SourceCopy;
                        fg.DrawImage(canvas, new Rectangle(0, 0, px.Width, px.Height), px, GraphicsUnit.Pixel);
                    }
                    slice.Fallback = img;
                    slice.W = px.Width;
                    slice.H = px.Height;
                }
                flyerSlices.Add(slice);
                var screen = new RectangleF(lastLeft + px.X, lastTop + px.Y, px.Width, px.Height);
                if (mode == FlyerMode.Suck)
                    flyers.Add(new Flyer { Slice = slice, Src = new Rectangle(0, 0, px.Width, px.Height), From = screen, Target = targetCanvasPt, Mode = FlyerMode.Suck, Gulp = gulp, Delay = Math.Min(i, 6) * stagger });
                else if (mode == FlyerMode.Slide)
                    flyers.Add(new Flyer { Slice = slice, Src = new Rectangle(0, 0, px.Width, px.Height), From = screen, Mode = FlyerMode.Slide, Delay = 0f });
                else
                    Shatter(slice, screen);
                i++;
            }
            if (flyers.Count == 0) return;
            flyUtc = DateTime.UtcNow;
            Kick();
        }

        // Light tile burst for non-notification removals
        void Shatter(FlyerSlice slice, RectangleF screen)
        {
            int cols = Math.Max(3, Math.Min(5, slice.W / 56)), rows = Math.Max(2, Math.Min(2, slice.H / 22));
            float tw = (float)slice.W / cols, th = (float)slice.H / rows;
            float cx = screen.X + screen.Width / 2, cy = screen.Y + screen.Height / 2;
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < cols; x++)
                {
                    var src = Rectangle.Round(new RectangleF(x * tw, y * th, tw, th));
                    if (src.Width < 1 || src.Height < 1) continue;
                    var from = new RectangleF(screen.X + src.X, screen.Y + src.Y, src.Width, src.Height);
                    float dx = from.X + from.Width / 2 - cx, dy = from.Y + from.Height / 2 - cy;
                    float len = Math.Max(1, (float)Math.Sqrt(dx * dx + dy * dy));
                    float speed = (85 + (float)flyRandom.NextDouble() * 120) * scale;
                    flyers.Add(new Flyer
                    {
                        Slice = slice, Src = src, From = from, Mode = FlyerMode.Scatter,
                        Vx = dx / len * speed + ((float)flyRandom.NextDouble() - 0.5f) * 45 * scale,
                        Vy = dy / len * speed * 0.55f - (70 + (float)flyRandom.NextDouble() * 90) * scale,
                        Spin = ((float)flyRandom.NextDouble() - 0.5f) * 320,
                        Delay = (float)flyRandom.NextDouble() * 0.03f
                    });
                }
        }

        bool FlyersMoving(DateTime now) { return flyers.Count > 0 || (now - trashGulpUtc).TotalSeconds < 0.22; }

        int FlyersMaxBottomPx(DateTime now)
        {
            if (flyers.Count == 0) return 0;
            double t0 = (now - flyUtc).TotalSeconds;
            int maxB = 0;
            for (int i = 0; i < flyers.Count; i++)
            {
                var f = flyers[i];
                double dur = FlyerDuration(f.Mode);
                float t = (float)((t0 - f.Delay) / dur);
                if (t >= 1f) continue;
                t = Math.Max(0f, t);
                int bottom;
                if (f.Mode == FlyerMode.Scatter)
                    bottom = (int)Math.Ceiling(f.From.Bottom - frameTop + (f.Vy * t + 460 * scale * t * t) * (float)dur + 12 * scale);
                else
                    bottom = (int)Math.Ceiling(f.From.Bottom - frameTop + 8 * scale);
                if (bottom > maxB) maxB = bottom;
            }
            return maxB;
        }

        void ClearFlyers()
        {
            flyers.Clear();
            for (int i = 0; i < flyerSlices.Count; i++) flyerSlices[i].Dispose();
            flyerSlices.Clear();
        }

        void DisposeFlyerResources()
        {
            ClearFlyers();
            if (flyerSkPaint != null) { flyerSkPaint.Dispose(); flyerSkPaint = null; }
            if (flyerFallbackAttr != null) { flyerFallbackAttr.Dispose(); flyerFallbackAttr = null; }
        }

        void DrawFlyers(DateTime now, int pxW, int pxH)
        {
            if (flyers.Count == 0) return;
            double t0 = (now - flyUtc).TotalSeconds;
            // Flyers live in screen px; canvas origin this frame
            int left = frameLeft, top = frameTop;
            bool alive = false, gulp = false;
            bool calmFx = Anim.JuiceScale <= 0f || Ink.HighContrast;

            if (dibBits != IntPtr.Zero && canvasW > 0 && pxH > 0)
            {
                g.Flush(FlushIntention.Sync);
                if (flyerSkPaint == null) flyerSkPaint = new SKPaint { IsAntialias = true };
                var dstInfo = new SKImageInfo(canvasW, Math.Min(canvasH, pxH), SKColorType.Bgra8888, SKAlphaType.Premul);
                var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
                using (var dstSurface = SKSurface.Create(dstInfo, dibBits, canvasW * 4))
                {
                    if (dstSurface != null)
                    {
                        var c = dstSurface.Canvas;
                        c.Save();
                        c.ClipRect(new SKRect(0, 0, pxW, pxH));
                        // Cache SKImage per unique slice for this frame (1..6 slices)
                        FlyerSlice curSlice = null;
                        SKPixmap curPix = null;
                        SKImage curImg = null;
                        try
                        {
                            for (int i = 0; i < flyers.Count; i++)
                            {
                                var f = flyers[i];
                                if (f.Slice == null || f.Slice.Bits == IntPtr.Zero) continue;
                                double dur = FlyerDuration(f.Mode);
                                float t = (float)((t0 - f.Delay) / dur);
                                if (t >= 1f) continue;
                                alive = true;
                                t = Math.Max(0f, t);

                                if (!ReferenceEquals(curSlice, f.Slice))
                                {
                                    if (curImg != null) { curImg.Dispose(); curImg = null; }
                                    if (curPix != null) { curPix.Dispose(); curPix = null; }
                                    curSlice = f.Slice;
                                    var srcInfo = new SKImageInfo(curSlice.W, curSlice.H, SKColorType.Bgra8888, SKAlphaType.Premul);
                                    curPix = new SKPixmap(srcInfo, curSlice.Bits, curSlice.Stride);
                                    curImg = SKImage.FromPixels(curPix, null);
                                }
                                if (curImg == null) continue;

                                float alpha;
                                SKRect dst;
                                float spinDeg = 0f;
                                if (f.Mode == FlyerMode.Suck)
                                {
                                    float e = Ease.OutCubic(t);
                                    if (calmFx)
                                    {
                                        float dy = -12f * scale * e;
                                        dst = new SKRect(f.From.X - left, f.From.Y - top + dy, f.From.Right - left, f.From.Bottom - top + dy);
                                        alpha = 1f - e;
                                    }
                                    else
                                    {
                                        var target = new PointF(lastLeft + f.Target.X * scale, lastTop + f.Target.Y * scale);
                                        float sx = 1f - 0.86f * Ease.OutCubic(Math.Min(1f, t * 1.25f));
                                        float sy = 1f - 0.80f * e;
                                        float fx = f.From.X + f.From.Width * 0.5f, fy = f.From.Y + f.From.Height * 0.5f;
                                        float ccx = Ease.Lerp(fx, target.X, 0.35f), ccy = Math.Min(fy, target.Y) - 18f * scale;
                                        float u = 1f - e;
                                        float x = u * u * fx + 2f * u * e * ccx + e * e * target.X;
                                        float y = u * u * fy + 2f * u * e * ccy + e * e * target.Y;
                                        float w = f.From.Width * sx, h = f.From.Height * sy;
                                        dst = new SKRect(x - w * 0.5f - left, y - h * 0.5f - top, x + w * 0.5f - left, y + h * 0.5f - top);
                                        alpha = 1f - Ease.Clamp01((t - 0.50f) / 0.50f);
                                        if (f.Gulp && t > 0.72f) gulp = true;
                                    }
                                }
                                else if (f.Mode == FlyerMode.Slide)
                                {
                                    float e = Ease.OutCubic(t);
                                    float dx = (calmFx ? 16f * scale : f.From.Width * 0.36f) * e;
                                    float sc = calmFx ? 1f : 1f - 0.03f * e;
                                    float cx = f.From.X - left + f.From.Width * 0.5f + dx;
                                    float cy = f.From.Y - top + f.From.Height * 0.5f;
                                    float w = f.From.Width * sc, h = f.From.Height * sc;
                                    dst = new SKRect(cx - w * 0.5f, cy - h * 0.5f, cx + w * 0.5f, cy + h * 0.5f);
                                    alpha = (1f - e) * (1f - 0.25f * e);
                                }
                                else
                                {
                                    float x = f.From.X - left + f.Vx * t * (float)dur;
                                    float y = f.From.Y - top + (f.Vy * t + 460f * scale * t * t) * (float)dur;
                                    dst = new SKRect(x, y, x + f.From.Width, y + f.From.Height);
                                    alpha = (1f - t) * (1f - t);
                                    spinDeg = f.Spin * t;
                                }

                                byte ab = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(alpha * 255f)));
                                if (ab == 0) continue;
                                flyerSkPaint.Color = new SKColor(255, 255, 255, ab);
                                var srcR = new SKRect(f.Src.X, f.Src.Y, f.Src.Right, f.Src.Bottom);
                                if (Math.Abs(spinDeg) < 0.5f)
                                {
                                    c.DrawImage(curImg, srcR, dst, sampling, flyerSkPaint);
                                }
                                else
                                {
                                    c.Save();
                                    c.Translate(dst.MidX, dst.MidY);
                                    c.RotateDegrees(spinDeg);
                                    c.DrawImage(curImg, srcR, new SKRect(-dst.Width * 0.5f, -dst.Height * 0.5f, dst.Width * 0.5f, dst.Height * 0.5f), sampling, flyerSkPaint);
                                    c.Restore();
                                }
                            }
                        }
                        finally
                        {
                            if (curImg != null) curImg.Dispose();
                            if (curPix != null) curPix.Dispose();
                        }
                        c.Restore();
                    }
                }
            }
            else
            {
                // Fallback when drawing onto a non-DIB test Graphics
                var st = g.Save();
                g.ResetTransform();
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                if (flyerFallbackAttr == null) flyerFallbackAttr = new ImageAttributes();
                for (int i = 0; i < flyers.Count; i++)
                {
                    var f = flyers[i];
                    var img = f.Slice != null ? f.Slice.Fallback : null;
                    if (img == null) continue;
                    double dur = FlyerDuration(f.Mode);
                    float t = (float)((t0 - f.Delay) / dur);
                    if (t >= 1f) continue;
                    alive = true;
                    t = Math.Max(0f, t);
                    float e = Ease.OutCubic(t);
                    float alpha = 1f - e;
                    var dst = new RectangleF(f.From.X - left + (f.Mode == FlyerMode.Slide ? f.From.Width * 0.36f * e : 0f), f.From.Y - top, f.From.Width, f.From.Height);
                    flyerFallbackMatrix.Matrix33 = alpha;
                    flyerFallbackAttr.SetColorMatrix(flyerFallbackMatrix);
                    g.DrawImage(img, Rectangle.Round(dst), f.Src.X, f.Src.Y, f.Src.Width, f.Src.Height, GraphicsUnit.Pixel, flyerFallbackAttr);
                }
                g.Restore(st);
            }

            if (gulp && !calmFx && (now - trashGulpUtc).TotalSeconds > 0.25) trashGulpUtc = now;
            if (!alive) ClearFlyers();
        }

        // Trash gulp: light quick pulse, skipped when JuiceScale is 0 or High Contrast
        float TrashScale(DateTime now)
        {
            if (Anim.Reduced || Ink.HighContrast || Anim.JuiceScale <= 0f) return 1;
            double t = (now - trashGulpUtc).TotalSeconds / Math.Max(0.08, Anim.Response(0.20f));
            if (t >= 1) return 1;
            float amp = 0.18f * Math.Min(1.25f, Anim.JuiceScale);
            return 1 + amp * (float)Math.Sin(Math.PI * t) * (1 - (float)t * 0.4f);
        }

        // Rows below a removed one glide up crisply
        readonly Spring collapse = new Spring(0, 620, 46, 0.15f);
        string collapseList;
        int collapseFrom;

        void Collapse(string list, int index, float rowH)
        {
            if (Anim.Reduced) return;
            collapseList = list;
            collapseFrom = index;
            collapse.Snap(rowH);
            collapse.Target = 0;
        }

        float CollapseAt(string list, int index)
        {
            return list == collapseList && index >= collapseFrom && !collapse.Settled ? collapse.Value : 0;
        }

        void ShowIslandMenu(ContextMenuStrip popup)
        {
            if (popup == null || popup == islandMenu) return;
            if (islandMenu != null) islandMenu.Close();
            if (popup != menu) MenuLook.Apply(popup);
            islandMenu = popup;
            hoverTimer.Stop();
            leaveTimer.Stop();
            popup.Closed += IslandMenuClosed;
            var at = Cursor.Position;
            try { popup.Show(new Point(at.X + 6, at.Y + 6)); }
            catch { FinishIslandMenu(popup); throw; }
            if (!popup.Visible) { FinishIslandMenu(popup); return; }
            // The non-activating Island and its glass backdrop both use the topmost band.
            Native.SetWindowPos(popup.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            MenuGuard.Watch(popup);
        }

        void IslandMenuClosed(object sender, ToolStripDropDownClosedEventArgs e)
        {
            FinishIslandMenu((ContextMenuStrip)sender);
        }

        void FinishIslandMenu(ContextMenuStrip popup)
        {
            popup.Closed -= IslandMenuClosed;
            if (islandMenu == popup)
            {
                islandMenu = null;
                if (!IsDisposed && !Disposing)
                {
                    mouse = CursorInIsland();
                    pointerInside = InShape(mouse);
                    hoverId = pointerInside ? HitAt(mouse) : null;
                    if (expanded && !pointerInside) leaveTimer.Start();
                    Kick();
                }
            }
            if (popup == menu) return;
            // WinForms still uses the menu handle while dispatching Closed.
            if (popup.IsHandleCreated) popup.BeginInvoke(new Action(popup.Dispose));
            else popup.Dispose();
        }
    }
}
