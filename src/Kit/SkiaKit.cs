using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Deskmate
{
    // Modern vector, shader, and subpixel typography renderer backed by SkiaSharp on .NET 10
    static class SkiaKit
    {
        static SkiaKit()
        {
            try
            {
                NativeLibrary.SetDllImportResolver(typeof(SKSurface).Assembly, (name, asm, path) =>
                {
                    if (name.IndexOf("SkiaSharp", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
#pragma warning disable IL3000
                        string loc = typeof(SkiaKit).Assembly.Location;
#pragma warning restore IL3000
                        string dir = string.IsNullOrEmpty(loc) ? null : Path.GetDirectoryName(loc);
                        if (!string.IsNullOrEmpty(dir))
                        {
                            // A host like PowerShell can already have a different libSkiaSharp on its search path.
                            string candidate = Path.Combine(dir, "runtimes", "win-x64", "native", "libSkiaSharp.dll");
                            if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out IntPtr handle)) return handle;
                            candidate = Path.Combine(dir, "libSkiaSharp.dll");
                            if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out handle)) return handle;
                        }
                    }
                    return IntPtr.Zero;
                });
            }
            catch (InvalidOperationException) { }
        }

        public static bool IsSkiaActive { get { return true; } }

        // Cached 16px dot-grid desk paper tile for Tactile stationery mode
        static Bitmap dotTile;
        static int dotTileKey;
        static int dotGen;
        [ThreadStatic] static TextureBrush dotBrush;
        [ThreadStatic] static int dotBrushGen;
        [ThreadStatic] static ScratchBuffer scratch;
        [ThreadStatic] static bool scratchBusy;
        // Second per-thread buffer for re-entrant renders (a draw callback that renders again) and frames past the
        // main scratch limit (4K/multi-monitor sheets). Released after TrimWindow renders without being needed.
        [ThreadStatic] static ScratchBuffer spare;
        [ThreadStatic] static bool spareBusy;
        [ThreadStatic] static int spareIdle;
        const int ScratchMaxW = 2048, ScratchMaxH = 1280;
        const int SpareMaxW = 7680, SpareMaxH = 4320;
        // Renders per shrink check: a buffer sized for one huge frame drops back to what recent frames used.
        const int TrimWindow = 900;
        [ThreadStatic] static SKPaint sharedFillPaint;
        [ThreadStatic] static SKPaint sharedStrokePaint;
        [ThreadStatic] static SKPaint sharedImagePaint;
        [ThreadStatic] static SKPathBuilder sharedPathBuilder;
        [ThreadStatic] static Dictionary<SquirclePathKey, SKPath> squircleClipPaths;
        static readonly ConditionalWeakTable<Image, SKImage> squircleImages = new ConditionalWeakTable<Image, SKImage>();
        static readonly object squircleImagesLock = new object();

        readonly struct SquirclePathKey : IEquatable<SquirclePathKey>
        {
            public readonly int W, H, R;
            public SquirclePathKey(int w, int h, int r) { W = w; H = h; R = r; }
            public bool Equals(SquirclePathKey other) { return W == other.W && H == other.H && R == other.R; }
            public override bool Equals(object obj) { return obj is SquirclePathKey k && Equals(k); }
            public override int GetHashCode() { return ((W * 397) ^ H) * 397 ^ R; }
        }

        sealed class ScratchBuffer : IDisposable
        {
            public IntPtr Bits;
            public Bitmap Bmp;
            public SKSurface Surface;
            public int W, H;
            // Largest request since the last shrink check, and renders counted toward it
            public int PeakW, PeakH, Uses;

            public unsafe ScratchBuffer(int w, int h)
            {
                W = w;
                H = h;
                int stride = w * 4;
                Bits = (IntPtr)NativeMemory.AllocZeroed((nuint)(stride * h));
                Bmp = new Bitmap(w, h, stride, PixelFormat.Format32bppPArgb, Bits);
                Surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), Bits, stride);
            }

            public unsafe void ClearRect(int cw, int ch)
            {
                if (Bits == IntPtr.Zero) return;
                int stride = W * 4;
                if (cw >= W)
                {
                    NativeMemory.Clear((void*)Bits, (nuint)(stride * ch));
                    return;
                }
                int rowBytes = cw * 4;
                byte* p = (byte*)Bits;
                for (int y = 0; y < ch; y++)
                    NativeMemory.Clear(p + y * stride, (nuint)rowBytes);
            }

            public void Dispose()
            {
                if (Surface != null) { Surface.Dispose(); Surface = null; }
                if (Bmp != null) { Bmp.Dispose(); Bmp = null; }
                FreeBits();
                GC.SuppressFinalize(this);
            }

            unsafe void FreeBits()
            {
                if (Bits != IntPtr.Zero)
                {
                    NativeMemory.Free((void*)Bits);
                    Bits = IntPtr.Zero;
                }
            }

            ~ScratchBuffer() { FreeBits(); }
        }

        static SKPaint FillPaint(Color c)
        {
            var p = sharedFillPaint;
            if (p == null)
                sharedFillPaint = p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
            p.Color = ToSK(c);
            return p;
        }

        static SKPaint StrokePaint(Color c, float width, SKStrokeCap cap = SKStrokeCap.Butt, SKStrokeJoin join = SKStrokeJoin.Miter)
        {
            var p = sharedStrokePaint;
            if (p == null)
                sharedStrokePaint = p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke };
            p.Color = ToSK(c);
            p.StrokeWidth = width;
            p.StrokeCap = cap;
            p.StrokeJoin = join;
            return p;
        }

        public static void WarmTypefaces() { EnsureInterTypefaces(); }

        // Cached Inter SKTypeface instances + fallback family cache
        static readonly object typefaceLock = new object();
        static readonly Dictionary<string, SKTypeface> typefaces = new Dictionary<string, SKTypeface>(StringComparer.OrdinalIgnoreCase);
        static SKTypeface interReg, interMed, interSemi, interBold, interItalic, interBoldItalic;
        static bool interTried;

        static SKTypeface LoadResourceTypeface(string resourceName)
        {
            var asm = typeof(SkiaKit).Assembly;
            using (var stream = asm.GetManifestResourceStream(resourceName))
            {
                if (stream == null) return null;
                return SKTypeface.FromStream(stream);
            }
        }

        static void EnsureInterTypefaces()
        {
            if (interTried) return;
            lock (typefaceLock)
            {
                if (interTried) return;
                interTried = true;
                try
                {
                    interReg = LoadResourceTypeface("Inter-Regular.ttf");
                    interMed = LoadResourceTypeface("Inter-Medium.ttf");
                    interSemi = LoadResourceTypeface("Inter-SemiBold.ttf");
                    interBold = LoadResourceTypeface("Inter-Bold.ttf");
                    interItalic = LoadResourceTypeface("Inter-Italic.ttf");
                    interBoldItalic = LoadResourceTypeface("Inter-BoldItalic.ttf");
                }
                catch (Exception) { }
            }
        }

        public static SKTypeface TypefaceFor(Font f)
        {
            EnsureInterTypefaces();
            if (f == null) return interReg ?? SKTypeface.Default;
            string name = f.FontFamily != null ? f.FontFamily.Name : "";
            bool bold = (f.Style & FontStyle.Bold) != 0;
            bool italic = (f.Style & FontStyle.Italic) != 0;
            if (name.IndexOf("Inter", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (name.IndexOf("Semi", StringComparison.OrdinalIgnoreCase) >= 0) return interSemi ?? interBold ?? interReg ?? SKTypeface.Default;
                if (name.IndexOf("Med", StringComparison.OrdinalIgnoreCase) >= 0) return interMed ?? interReg ?? SKTypeface.Default;
                if (bold && italic) return interBoldItalic ?? interBold ?? interReg ?? SKTypeface.Default;
                if (bold) return interBold ?? interReg ?? SKTypeface.Default;
                if (italic) return interItalic ?? interReg ?? SKTypeface.Default;
                return interReg ?? SKTypeface.Default;
            }
            string key = name + "|" + (int)f.Style;
            lock (typefaceLock)
            {
                SKTypeface tf;
                if (!typefaces.TryGetValue(key, out tf))
                {
                    var weight = bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
                    var slant = italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
                    tf = SKTypeface.FromFamilyName(string.IsNullOrEmpty(name) ? "Segoe UI" : name, weight, SKFontStyleWidth.Normal, slant)
                        ?? interReg ?? SKTypeface.Default;
                    typefaces[key] = tf;
                }
                return tf;
            }
        }

        public static SKTypeface InterTypeface(bool bold = false, bool semibold = false, bool medium = false, bool italic = false)
        {
            EnsureInterTypefaces();
            if (bold && italic) return interBoldItalic ?? interBold ?? interReg ?? SKTypeface.Default;
            if (bold) return interBold ?? interReg ?? SKTypeface.Default;
            if (semibold) return interSemi ?? interBold ?? interReg ?? SKTypeface.Default;
            if (medium) return interMed ?? interReg ?? SKTypeface.Default;
            if (italic) return interItalic ?? interReg ?? SKTypeface.Default;
            return interReg ?? SKTypeface.Default;
        }

        // Cached checkerboard tile shader for RedactWindow
        static SKBitmap checkerTile;
        static int checkerTileKey;

        public static void InvalidateCaches()
        {
            if (dotBrush != null) { dotBrush.Dispose(); dotBrush = null; }
            dotBrushGen = 0;
            if (dotTile != null) { dotTile.Dispose(); dotTile = null; }
            dotTileKey = 0;
            dotGen++;
            if (checkerTile != null) { checkerTile.Dispose(); checkerTile = null; }
            checkerTileKey = 0;
            if (scratch != null && !scratchBusy) { scratch.Dispose(); scratch = null; }
            if (spare != null && !spareBusy) { spare.Dispose(); spare = null; }
            spareIdle = 0;
            if (sharedFillPaint != null) { sharedFillPaint.Dispose(); sharedFillPaint = null; }
            if (sharedStrokePaint != null) { sharedStrokePaint.Dispose(); sharedStrokePaint = null; }
            if (sharedImagePaint != null) { sharedImagePaint.Dispose(); sharedImagePaint = null; }
            if (sharedPathBuilder != null) { sharedPathBuilder.Dispose(); sharedPathBuilder = null; }
            if (squircleClipPaths != null)
            {
                foreach (var p in squircleClipPaths.Values) p.Dispose();
                squircleClipPaths.Clear();
            }
        }

        // Subtle 16px dot-grid stationery paper pattern (Tactile style only).
        // Optional originX/originY aligns the tiled texture with scrolled or nested containers.
        // Uses SourceCopy + NearestNeighbor because dotTile is already anti-aliased and opaque.
        public static void DrawDeskPaperPattern(Graphics g, Rectangle clip, float s, int originX = 0, int originY = 0)
        {
            if (!Ink.Tactile || !Ink.PatternOn || Ink.HighContrast) return;
            if (clip.Width <= 0 || clip.Height <= 0) return;
            int step = Math.Max(10, (int)Math.Round(16f * s));
            Color bg = KitInk.Window;
            Color dot = Ink.Light
                ? Color.FromArgb(24, KitInk.InkEdge.R, KitInk.InkEdge.G, KitInk.InkEdge.B)
                : Color.FromArgb(22, KitInk.Text.R, KitInk.Text.G, KitInk.Text.B);
            int key = bg.ToArgb() ^ (dot.ToArgb() * 397) ^ step;
            if (dotTile == null || dotTileKey != key)
            {
                if (dotBrush != null) { dotBrush.Dispose(); dotBrush = null; }
                if (dotTile != null) dotTile.Dispose();
                dotTile = BuildDotTile(step, bg, dot, Math.Max(1.1f, 1.35f * s));
                dotTileKey = key;
                dotGen++;
            }
            if (dotBrush == null || dotBrushGen != dotGen)
            {
                if (dotBrush != null) dotBrush.Dispose();
                dotBrush = new TextureBrush(dotTile, WrapMode.Tile);
                dotBrushGen = dotGen;
            }
            var prevSmooth = g.SmoothingMode;
            var prevOffset = g.PixelOffsetMode;
            var prevInterp = g.InterpolationMode;
            var prevComp = g.CompositingMode;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.CompositingMode = CompositingMode.SourceCopy;
            try
            {
                int ox = ((originX % step) + step) % step;
                int oy = ((originY % step) + step) % step;
                if (ox != 0 || oy != 0)
                {
                    dotBrush.ResetTransform();
                    dotBrush.TranslateTransform(ox, oy);
                    g.FillRectangle(dotBrush, clip);
                    dotBrush.ResetTransform();
                }
                else
                {
                    g.FillRectangle(dotBrush, clip);
                }
            }
            finally
            {
                g.SmoothingMode = prevSmooth;
                g.PixelOffsetMode = prevOffset;
                g.InterpolationMode = prevInterp;
                g.CompositingMode = prevComp;
            }
        }

        // Fast DPI-safe 1:1 integer pixel blit: avoids GDI+ Bilinear/HighQuality subpixel resampling on pre-rendered bitmaps.
        public static void BlitUnscaled(Graphics g, Bitmap bmp, int x, int y)
        {
            if (bmp == null) return;
            var prevInterp = g.InterpolationMode;
            var prevOffset = g.PixelOffsetMode;
            var prevSmooth = g.SmoothingMode;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.SmoothingMode = SmoothingMode.None;
            g.DrawImage(bmp, new Rectangle(x, y, bmp.Width, bmp.Height), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel);
            g.InterpolationMode = prevInterp;
            g.PixelOffsetMode = prevOffset;
            g.SmoothingMode = prevSmooth;
        }

        public static void BlitSlice(Graphics g, Bitmap bmp, Rectangle dst, Rectangle src)
        {
            if (bmp == null || dst.Width <= 0 || dst.Height <= 0) return;
            var prevInterp = g.InterpolationMode;
            var prevOffset = g.PixelOffsetMode;
            var prevSmooth = g.SmoothingMode;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.SmoothingMode = SmoothingMode.None;
            g.DrawImage(bmp, dst, src, GraphicsUnit.Pixel);
            g.InterpolationMode = prevInterp;
            g.PixelOffsetMode = prevOffset;
            g.SmoothingMode = prevSmooth;
        }

        static Bitmap BuildDotTile(int step, Color bg, Color dot, float dotSize)
        {
            var bmp = new Bitmap(step, step, PixelFormat.Format32bppPArgb);
            var info = new SKImageInfo(step, step, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var surface = SKSurface.Create(info))
            {
                var canvas = surface.Canvas;
                canvas.Clear(ToSK(bg));
                using (var paint = new SKPaint { IsAntialias = true, Color = ToSK(dot), Style = SKPaintStyle.Fill })
                {
                    float c = step * 0.5f;
                    canvas.DrawCircle(c, c, dotSize * 0.55f, paint);
                }
                CopySurfaceToBitmap(surface, bmp, step, step);
            }
            return bmp;
        }

        // Renders any vector scene into a premultiplied ARGB bitmap using SkiaSharp and blits to g.
        // Reuses a thread-local scratch surface/bitmap up to 2048x1280 so VSync hover/press frames do not allocate.
        public static void RenderVector(Graphics g, RectangleF bounds, Action<object, int, int> draw)
        {
            int w = Math.Max(2, (int)Math.Ceiling(bounds.Width));
            int h = Math.Max(2, (int)Math.Ceiling(bounds.Height));
            int dstX = (int)Math.Round(bounds.X), dstY = (int)Math.Round(bounds.Y);
            RenderBitmap(w, h, c => draw(c, w, h), bmp =>
                BlitSlice(g, bmp, new Rectangle(dstX, dstY, w, h), new Rectangle(0, 0, w, h)));
        }

        // Renders a logical-coordinate vector scene respecting g.Transform's active scale (Island/Dock/GlassSheet).
        public static void RenderLogical(Graphics g, RectangleF bounds, Action<object, float, float> draw)
        {
            if (g == null || bounds.Width <= 0f || bounds.Height <= 0f) return;
            using (var m = g.Transform)
            {
                var el = m.Elements;
                bool axisAligned = el[0] > 0.25f && el[3] > 0.25f && Math.Abs(el[1]) < 0.0005f && Math.Abs(el[2]) < 0.0005f;
                if (axisAligned)
                {
                    float sx = el[0], sy = el[3], tx = el[4], ty = el[5];
                    float devL = bounds.X * sx + tx;
                    float devT = bounds.Y * sy + ty;
                    float devR = bounds.Right * sx + tx;
                    float devB = bounds.Bottom * sy + ty;
                    int px0 = (int)Math.Floor(devL) - 1;
                    int py0 = (int)Math.Floor(devT) - 1;
                    int px1 = (int)Math.Ceiling(devR) + 1;
                    int py1 = (int)Math.Ceiling(devB) + 1;
                    int w = Math.Max(2, px1 - px0), h = Math.Max(2, py1 - py0);
                    float offX = devL - px0, offY = devT - py0;
                    RenderBitmap(w, h, c =>
                    {
                        c.Save();
                        c.Translate(offX, offY);
                        c.Scale(sx, sy);
                        draw(c, bounds.Width, bounds.Height);
                        c.Restore();
                    }, bmp =>
                    {
                        g.ResetTransform();
                        BlitSlice(g, bmp, new Rectangle(px0, py0, w, h), new Rectangle(0, 0, w, h));
                        g.Transform = m;
                    });
                    return;
                }

                float gsX = Math.Max(0.25f, (float)Math.Sqrt(el[0] * el[0] + el[1] * el[1]));
                float gsY = Math.Max(0.25f, (float)Math.Sqrt(el[2] * el[2] + el[3] * el[3]));
                int gpx0 = (int)Math.Floor(bounds.X * gsX) - 1;
                int gpy0 = (int)Math.Floor(bounds.Y * gsY) - 1;
                int gpx1 = (int)Math.Ceiling(bounds.Right * gsX) + 1;
                int gpy1 = (int)Math.Ceiling(bounds.Bottom * gsY) + 1;
                int gw = Math.Max(2, gpx1 - gpx0), gh = Math.Max(2, gpy1 - gpy0);
                float ox = gpx0 / gsX, oy = gpy0 / gsY;
                float lw = gw / gsX, lh = gh / gsY;
                RenderBitmap(gw, gh, c =>
                {
                    c.Save();
                    c.Scale(gsX, gsY);
                    c.Translate(bounds.X - ox, bounds.Y - oy);
                    draw(c, bounds.Width, bounds.Height);
                    c.Restore();
                }, bmp =>
                {
                    var prevInterp = g.InterpolationMode;
                    var prevOffset = g.PixelOffsetMode;
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(bmp, new RectangleF(ox, oy, lw, lh), new RectangleF(0, 0, gw, gh), GraphicsUnit.Pixel);
                    g.InterpolationMode = prevInterp;
                    g.PixelOffsetMode = prevOffset;
                });
            }
        }

        // Releases this thread's scratch buffers when idle (e.g. after a large sheet closes or on low-memory/session events).
        // Safe to call any time on the painting thread: a buffer in use is kept.
        internal static void TrimScratch()
        {
            if (scratch != null && !scratchBusy) { scratch.Dispose(); scratch = null; }
            if (spare != null && !spareBusy) { spare.Dispose(); spare = null; }
            spareIdle = 0;
        }

        static ScratchBuffer AcquireScratch(int w, int h) { return AcquireScratch(ref scratch, w, h); }

        static ScratchBuffer AcquireScratch(ref ScratchBuffer slot, int w, int h)
        {
            var sb = slot;
            if (sb != null)
            {
                if (w > sb.PeakW) sb.PeakW = w;
                if (h > sb.PeakH) sb.PeakH = h;
                if (++sb.Uses >= TrimWindow)
                {
                    // Shrink once per window when recent frames needed under half the allocated area
                    int pw = sb.PeakW, ph = sb.PeakH;
                    if ((long)pw * ph * 2 < (long)sb.W * sb.H)
                    {
                        sb.Dispose();
                        slot = sb = new ScratchBuffer(pw, ph);
                    }
                    else
                    {
                        sb.PeakW = sb.PeakH = sb.Uses = 0;
                    }
                }
            }
            if (sb == null || sb.W < w || sb.H < h)
            {
                int nw = sb != null ? Math.Max(w, sb.W) : w;
                int nh = sb != null ? Math.Max(h, sb.H) : h;
                if (sb != null) sb.Dispose();
                slot = sb = new ScratchBuffer(nw, nh);
            }
            // Clear a 2px transparent gutter past (w, h) so GDI+ bilinear edge
            // sampling never bleeds stale pixels from a previous larger scratch render.
            int clearW = Math.Min(w + 2, sb.W);
            int clearH = Math.Min(h + 2, sb.H);
            sb.ClearRect(clearW, clearH);
            return sb;
        }

        static void RenderBitmap(int w, int h, Action<SKCanvas> draw, Action<Bitmap> blit)
        {
            if (!scratchBusy && w <= ScratchMaxW && h <= ScratchMaxH)
            {
                var sb = AcquireScratch(w, h);
                scratchBusy = true;
                try { DrawClipped(sb, w, h, draw); }
                finally { scratchBusy = false; }
                blit(sb.Bmp);
                AgeSpare();
                return;
            }

            if (!spareBusy && w <= SpareMaxW && h <= SpareMaxH)
            {
                spareIdle = 0;
                var sb = AcquireScratch(ref spare, w, h);
                spareBusy = true;
                try { DrawClipped(sb, w, h, draw); }
                finally { spareBusy = false; }
                blit(sb.Bmp);
                return;
            }

            // Third nesting level or beyond 8K: rare enough that a one-off surface is cheaper than holding more memory
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
                using (var surface = SKSurface.Create(info))
                {
                    surface.Canvas.Clear(SKColors.Transparent);
                    draw(surface.Canvas);
                    CopySurfaceToBitmap(surface, bmp, w, h);
                }
                blit(bmp);
            }
        }

        static void DrawClipped(ScratchBuffer sb, int w, int h, Action<SKCanvas> draw)
        {
            var canvas = sb.Surface.Canvas;
            canvas.Save();
            canvas.ClipRect(new SKRect(0, 0, w, h));
            try { draw(canvas); }
            finally { canvas.Restore(); }
        }

        // Drop the spare once nothing has needed it for a while; huge sheets come back to it rarely
        static void AgeSpare()
        {
            if (spare == null || spareBusy) return;
            if (++spareIdle < TrimWindow) return;
            spare.Dispose();
            spare = null;
            spareIdle = 0;
        }

        // Draws style comparison card thumbnail: Tactile (Cozy Editorial Stationery) vs Calm (Spatial Glass)
        public static void DrawStylePreview(Graphics g, RectangleF rect, VisualStyle style, float s)
        {
            RenderVector(g, rect, (ctx, w, h) =>
            {
                bool tactile = style == VisualStyle.Tactile;
                bool light = Ink.Light;
                // Each card previews its own style regardless of the active one, so it reads Tone constants, not KitInk
                Color desk = tactile
                    ? (light ? Tone.TactileDesk : Tone.TactileNight)
                    : (light ? Tone.Ivory : Tone.Night);
                Color cardBg = tactile
                    ? (light ? Tone.TactileCardPaper : Ink.Mix(Tone.TactileNight, Tone.TactileNightInk, 0.24f))
                    : (light ? Ink.Mix(Tone.Ivory, Color.White, 0.85f) : Ink.Mix(Tone.Night, Tone.Ivory, 0.07f));
                Color edge = tactile
                    ? (light ? Tone.TactilePlumInk : Tone.TactileNightInk)
                    : (light ? Color.FromArgb(40, Tone.Plum) : Color.FromArgb(45, Tone.Ivory));
                Color shadow = light ? Tone.TactilePlumInk : Tone.TactileNightShadow;
                Color accent = KitInk.Accent;
                Color mint = light ? Color.FromArgb(255, 0x9C, 0xDB, 0xBA) : Color.FromArgb(255, 0x3E, 0x7A, 0x5C);
                Color coral = light ? Color.FromArgb(255, 0xF2, 0xA2, 0x9B) : Color.FromArgb(255, 0x9E, 0x47, 0x42);
                Color lineCol = light ? Color.FromArgb(140, Tone.TactilePlumInk) : Color.FromArgb(140, 0xF6, 0xF2, 0xEC);

                float rad = 9f * s;
                var c = (SKCanvas)ctx;
                using (var deskPath = SquirclePath(new SKRect(0, 0, w, h), rad))
                using (var deskPaint = new SKPaint { IsAntialias = true, Color = ToSK(desk) })
                {
                    c.Save();
                    c.ClipPath(deskPath, antialias: true);
                    c.DrawPath(deskPath, deskPaint);

                    if (tactile)
                    {
                        // Subtle dot-grid in preview
                        using (var dotP = new SKPaint { IsAntialias = true, Color = ToSK(Ink.A(edge, light ? 0.16f : 0.25f)) })
                        {
                            float step = 9f * s;
                            for (float y = step * 0.5f; y < h; y += step)
                                for (float x = step * 0.5f; x < w; x += step)
                                    c.DrawCircle(x, y, 0.7f * s, dotP);
                        }

                        // Cozy stationery card with hard offset shadow & ink outline
                        var cardR = new SKRect(10f * s, 11f * s, w * 0.62f, h - 10f * s);
                        var shR = cardR; shR.Offset(2f * s, 2.5f * s);
                        using (var pCard = SquirclePath(cardR, 6f * s))
                        using (var pSh = SquirclePath(shR, 6f * s))
                        using (var shPaint = new SKPaint { IsAntialias = true, Color = ToSK(shadow) })
                        using (var fillP = new SKPaint { IsAntialias = true, Color = ToSK(cardBg) })
                        using (var strokeP = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f * s, Color = ToSK(edge) })
                        {
                            c.DrawPath(pSh, shPaint);
                            c.DrawPath(pCard, fillP);
                            // Mini header strip
                            var hdrR = new SKRect(cardR.Left, cardR.Top, cardR.Right, cardR.Top + 11f * s);
                            c.Save();
                            c.ClipPath(pCard, antialias: true);
                            using (var hdrP = new SKPaint { IsAntialias = true, Color = ToSK(Ink.Mix(cardBg, accent, light ? 0.28f : 0.34f)) })
                                c.DrawRect(hdrR, hdrP);
                            c.Restore();
                            c.DrawPath(pCard, strokeP);

                            // Mini lines inside card
                            using (var lnP = new SKPaint { IsAntialias = true, Color = ToSK(lineCol) })
                            {
                                c.DrawRoundRect(new SKRoundRect(new SKRect(cardR.Left + 6 * s, cardR.Top + 17 * s, cardR.Right - 8 * s, cardR.Top + 19.5f * s), 1 * s), lnP);
                                c.DrawRoundRect(new SKRoundRect(new SKRect(cardR.Left + 6 * s, cardR.Top + 23 * s, cardR.Right - 16 * s, cardR.Top + 25.5f * s), 1 * s), lnP);
                            }
                        }

                        // Small coral/mint widget badge on right with ink border & offset shadow
                        var badgeR = new SKRect(w * 0.67f, 13f * s, w - 9f * s, h * 0.56f);
                        var badgeSh = badgeR; badgeSh.Offset(1.8f * s, 2f * s);
                        using (var pBadge = SquirclePath(badgeR, 5f * s))
                        using (var pBSh = SquirclePath(badgeSh, 5f * s))
                        using (var shP = new SKPaint { IsAntialias = true, Color = ToSK(shadow) })
                        using (var bFill = new SKPaint { IsAntialias = true, Color = ToSK(mint) })
                        using (var strokeP = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f * s, Color = ToSK(edge) })
                        {
                            c.DrawPath(pBSh, shP);
                            c.DrawPath(pBadge, bFill);
                            c.DrawPath(pBadge, strokeP);
                            using (var dotP = new SKPaint { IsAntialias = true, Color = ToSK(coral) })
                                c.DrawCircle(badgeR.MidX, badgeR.MidY, 4.5f * s, dotP);
                            using (var dotS = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f * s, Color = ToSK(edge) })
                                c.DrawCircle(badgeR.MidX, badgeR.MidY, 4.5f * s, dotS);
                        }

                        // Accent pill chip bottom right
                        var chipR = new SKRect(w * 0.67f, h * 0.63f, w - 9f * s, h - 10f * s);
                        var chipSh = chipR; chipSh.Offset(1.5f * s, 1.8f * s);
                        using (var pChip = SquirclePath(chipR, 4f * s))
                        using (var pCSh = SquirclePath(chipSh, 4f * s))
                        using (var shP = new SKPaint { IsAntialias = true, Color = ToSK(shadow) })
                        using (var cFill = new SKPaint { IsAntialias = true, Color = ToSK(accent) })
                        using (var strokeP = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.3f * s, Color = ToSK(edge) })
                        {
                            c.DrawPath(pCSh, shP);
                            c.DrawPath(pChip, cFill);
                            c.DrawPath(pChip, strokeP);
                        }
                    }
                    else
                    {
                        // Calm spatial glass preview: soft layered squircles, top island pill, subtle accent bar
                        var pillR = new SKRect(w * 0.30f, 7f * s, w * 0.70f, 12.5f * s);
                        using (var pPaint = new SKPaint { IsAntialias = true, Color = ToSK(light ? Color.FromArgb(220, 0x21, 0x1C, 0x2A) : Color.FromArgb(230, 0x10, 0x0E, 0x16)) })
                            c.DrawRoundRect(new SKRoundRect(pillR, pillR.Height * 0.5f), pPaint);

                        var cardR = new SKRect(12f * s, 18f * s, w - 12f * s, h - 10f * s);
                        using (var pCard = SquirclePath(cardR, 7f * s))
                        using (var filter = SKImageFilter.CreateDropShadow(0, 2f * s, 3f * s, 3f * s, ToSK(Color.FromArgb(light ? 26 : 85, 0x18, 0x14, 0x22))))
                        using (var fillP = new SKPaint { IsAntialias = true, Color = ToSK(cardBg), ImageFilter = filter })
                        {
                            c.DrawPath(pCard, fillP);
                            using (var lnP = new SKPaint { IsAntialias = true, Color = ToSK(Ink.A(lineCol, 0.45f)) })
                            {
                                c.DrawRoundRect(new SKRoundRect(new SKRect(cardR.Left + 8 * s, cardR.Top + 9 * s, cardR.Right - 14 * s, cardR.Top + 12 * s), 1.5f * s), lnP);
                                c.DrawRoundRect(new SKRoundRect(new SKRect(cardR.Left + 8 * s, cardR.Top + 16 * s, cardR.Right - 28 * s, cardR.Top + 19 * s), 1.5f * s), lnP);
                            }
                            using (var acP = new SKPaint { IsAntialias = true, Color = ToSK(accent) })
                                c.DrawRoundRect(new SKRoundRect(new SKRect(cardR.Right - 22 * s, cardR.Bottom - 10 * s, cardR.Right - 7 * s, cardR.Bottom - 5.5f * s), 2f * s), acP);
                        }
                    }
                    c.Restore();
                }
            });
        }

        // Renders theme comparison card thumbnail (System split, Light Paper, Dark Night) via SkiaSharp.
        public static void DrawThemePreview(Graphics g, RectangleF tile, int kind, Tone nightTone, Tone paperTone, float radius, float s)
        {
            RenderVector(g, tile, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var full = new SKRect(0, 0, w, h);
                using (var clip = SquirclePath(full, radius))
                {
                    c.Save();
                    c.ClipPath(clip, antialias: true);
                    if (kind == 0)
                    {
                        float half = w * 0.5f;
                        DrawDesktopPreview(c, new SKRect(0, 0, half, h), nightTone, s, true);
                        DrawDesktopPreview(c, new SKRect(half, 0, w, h), paperTone, s, true);
                    }
                    else
                    {
                        DrawDesktopPreview(c, full, kind == 2 ? nightTone : paperTone, s, false);
                    }
                    c.Restore();
                    StrokeSquircle(c, full, radius, Ink.Light ? Ink.Scrim(22) : Ink.Sheen(20), 1f);
                }
            });
        }

        static void DrawDesktopPreview(SKCanvas c, SKRect r, Tone t, float s, bool compact)
        {
            bool dark = t.IsDark;
            using (var bg = new SKPaint { IsAntialias = true, Color = ToSK(dark ? Ink.Mix(t.Bg, Color.Black, 0.18f) : Ink.Mix(t.Bg, t.Text, 0.05f)) })
                c.DrawRect(r, bg);
            using (var hz = new SKPaint { IsAntialias = true, Color = ToSK(Ink.A(KitInk.Accent, dark ? 0.16f : 0.10f)) })
                c.DrawRect(new SKRect(r.Left, r.Top + r.Height * 0.62f, r.Right, r.Bottom), hz);

            float iw = Math.Max(10f * s, r.Width * 0.34f), ih = 3.6f * s;
            FillSquircle(c, new SKRect(r.Left + (r.Width - iw) * 0.5f, r.Top + 4f * s, r.Left + (r.Width + iw) * 0.5f, r.Top + 4f * s + ih), ih * 0.5f, Ink.A(Tone.Night, 0.93f));

            float ww = Math.Max(16f * s, r.Width * (compact ? 0.58f : 0.62f));
            float wh = Math.Max(11f * s, r.Height * (compact ? 0.30f : 0.42f));
            float wx = r.Left + (r.Width - ww) * 0.5f, wy = r.Top + r.Height * (compact ? 0.40f : 0.29f);
            var win = new SKRect(wx, wy, wx + ww, wy + wh);
            float wr = (compact ? 2.4f : 3.6f) * s;
            Color winEdge = dark ? Color.FromArgb(255, 0x52, 0x48, 0x6E) : Tone.TactilePlumInk;
            var sh = win;
            if (Ink.Tactile)
            {
                sh.Offset(1.1f * s, 1.5f * s);
                FillSquircle(c, sh, wr, dark ? Color.FromArgb(255, 0x0E, 0x0B, 0x14) : Tone.TactilePlumInk);
                FillSquircle(c, win, wr, dark ? Ink.Mix(t.Bg, t.Text, 0.10f) : Color.FromArgb(255, 0xFF, 0xFD, 0xF8));
                StrokeSquircle(c, win, wr, winEdge, 1.1f * s);
            }
            else
            {
                sh.Offset(0f, 1.5f * s);
                FillSquircle(c, sh, wr, Color.FromArgb(dark ? 70 : 26, Tone.Plum));
                FillSquircle(c, win, wr, dark ? Ink.Mix(t.Bg, t.Text, 0.09f) : Ink.Mix(t.Bg, Color.White, 0.85f));
            }

            float topH = Math.Max(5f * s, win.Height * 0.24f);
            float dot = 1.2f * s;
            using (var dp = new SKPaint { IsAntialias = true, Color = ToSK(Ink.A(t.Faint, 0.8f)) })
                for (int i = 0; i < 3; i++)
                    c.DrawCircle(win.Left + 3.5f * s + i * (dot + 1.4f * s) + dot * 0.5f, win.Top + topH * 0.5f, dot * 0.5f, dp);

            float lx = win.Left + 5f * s, lw = Math.Max(4f * s, win.Width - 10f * s), lh = 1.4f * s;
            using (var lp = new SKPaint { IsAntialias = true, Color = ToSK(Ink.A(t.Faint, 0.55f)) })
            {
                c.DrawRect(new SKRect(lx, win.Top + topH + 4.5f * s, lx + lw, win.Top + topH + 4.5f * s + lh), lp);
                c.DrawRect(new SKRect(lx, win.Top + topH + 8.5f * s, lx + lw * 0.65f, win.Top + topH + 8.5f * s + lh), lp);
            }
            FillSquircle(c, new SKRect(win.Right - 12f * s, win.Bottom - 5f * s, win.Right - 4f * s, win.Bottom - 2.8f * s), 1.1f * s, KitInk.Accent);

            float dw = Math.Max(12f * s, r.Width * 0.42f), dh = 4.4f * s;
            float dx = r.Left + (r.Width - dw) * 0.5f, dy = r.Bottom - dh - 4f * s;
            var dock = new SKRect(dx, dy, dx + dw, dy + dh);
            FillSquircle(c, dock, dh * 0.5f, dark ? Ink.Mix(t.Bg, t.Text, 0.14f) : Color.White);
            using (var dotsP = new SKPaint { IsAntialias = true, Color = ToSK(Ink.A(t.Faint, 0.7f)) })
                for (int i = 0; i < 3; i++)
                    c.DrawCircle(dock.Left + dock.Width * 0.5f + (i - 1) * (dot + 1.5f * s), dock.Top + dock.Height * 0.5f, dot * 0.5f, dotsP);
        }

        // Renders material preview swatch using SkiaSharp linear gradient and glass sheen recipe.
        public static void DrawMaterialSample(Graphics g, RectangleF r, GlassKind kind, float s)
        {
            RenderVector(g, r, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                float radius = 8f * s;
                var full = new SKRect(0, 0, w, h);
                using (var clip = SquirclePath(full, radius))
                {
                    c.Save();
                    c.ClipPath(clip, antialias: true);

                    Color a = Ink.Label("sky", false), b = Ink.Label("rose", false);
                    if (!Ink.Light) { a = Ink.Mix(a, Tone.Night, 0.45f); b = Ink.Mix(b, Tone.Night, 0.45f); }
                    using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(w, h * 0.45f), new[] { ToSK(a), ToSK(b) }, SKShaderTileMode.Clamp))
                    using (var bgP = new SKPaint { IsAntialias = true, Shader = shader })
                        c.DrawRect(full, bgP);

                    using (var tintP = new SKPaint { IsAntialias = true, Color = ToSK(GlassRecipe.Tint(kind, Ink.Veil, Ink.Light, true, false)) })
                        c.DrawRect(full, tintP);

                    if (kind != GlassKind.Solid)
                    {
                        int sheen = GlassRecipe.Sheen(kind, Ink.Light);
                        if (sheen > 0)
                            using (var sp = new SKPaint { IsAntialias = true, Color = ToSK(Ink.Sheen(sheen)) })
                                c.DrawRect(new SKRect(0, 0, w, Math.Max(1f, 1.4f * s)), sp);
                        int gloss = kind == GlassKind.Liquid ? 40 : kind == GlassKind.Clear ? 26 : kind == GlassKind.Calm ? 0 : 10;
                        if (gloss > 0)
                            using (var gp = new SKPaint { IsAntialias = true, Color = ToSK(Ink.Sheen(gloss)) })
                                c.DrawRect(new SKRect(0, 0, w, h * 0.45f), gp);
                    }
                    c.Restore();
                }
                Color rim = Ink.Tactile && !Ink.HighContrast
                    ? KitInk.InkEdge
                    : (kind == GlassKind.Solid ? Color.FromArgb(GlassRecipe.Border(kind, Ink.Light), KitInk.Faint) : Ink.Sheen(GlassRecipe.Border(kind, Ink.Light)));
                StrokeSquircle(c, new SKRect(0.5f, 0.5f, w - 0.5f, h - 0.5f), radius, rim, (Ink.Tactile ? 1.25f : 1f) * s);
            });
        }

        static void FillSquircle(SKCanvas c, SKRect r, float rad, Color fill)
        {
            using (var p = SquirclePath(r, rad))
                c.DrawPath(p, FillPaint(fill));
        }

        static void StrokeSquircle(SKCanvas c, SKRect r, float rad, Color stroke, float width)
        {
            using (var p = SquirclePath(r, rad))
                c.DrawPath(p, StrokePaint(stroke, width));
        }

        static void FillStrokeSquircle(SKCanvas c, SKRect r, float rad, Color fill, Color stroke, float width)
        {
            using (var p = SquirclePath(r, rad))
            {
                if (fill.A > 0) c.DrawPath(p, FillPaint(fill));
                if (stroke.A > 0) c.DrawPath(p, StrokePaint(stroke, width));
            }
        }

        static void StrokeFocusRing(SKCanvas c, SKRect ring, float radius, Color under, float s)
        {
            float sw = Math.Max(1f, s);
            float inset = 1.5f * sw;
            if (ring.Width > inset * 2f && ring.Height > inset * 2f)
            {
                var inner = ring; inner.Inflate(-inset, -inset);
                StrokeSquircle(c, inner, Math.Max(0f, radius - inset), under, 1.25f * sw);
            }
            StrokeSquircle(c, ring, radius, KitInk.Focus, 2f * sw);
        }

        static void DrawSquircleLift(SKCanvas c, SKRect r, float rad, float liftScale)
        {
            if (Ink.Tactile)
            {
                var sh = r; sh.Offset(1.25f * liftScale, 2f * liftScale);
                FillSquircle(c, sh, rad, KitInk.HardShadow);
                return;
            }
            Color ink = Ink.Light ? Color.FromArgb(255, 0x2A, 0x20, 0x38) : Color.Black;
            int a = Ink.Light ? 26 : 90;
            FillSquircle(c, new SKRect(r.Left - 0.5f * liftScale, r.Top + 1.5f * liftScale, r.Right + 0.5f * liftScale, r.Bottom + 2f * liftScale), rad + 0.5f * liftScale, Color.FromArgb(a / 2, ink));
            FillSquircle(c, new SKRect(r.Left, r.Top + 0.75f * liftScale, r.Right, r.Bottom + 0.75f * liftScale), rad, Color.FromArgb(a, ink));
        }

        // Renders the KitPalette accent swatch row (hover rings, Tactile/Calm dots, checkmark, gliding selection & focus rings).
        public static void DrawPalette(Graphics g, int width, int height, float s, Color under, Color[] dots, int selected, int hovered, bool live, float popScale, float ringIdx, bool drawSelectionRing, Color selectionRingColor, bool showFocus, int focusIdx, int count)
        {
            RenderVector(g, new RectangleF(0, 0, width, height), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                float r = 8.5f * s;
                float step = count > 0 ? Math.Min(31f * s, (width - 4f * s) / count) : 31f * s;
                float startX = (width - step * count) * 0.5f + step * 0.5f;
                float cy = height * 0.5f;

                for (int i = 0; i < count; i++)
                {
                    float cx = startX + i * step;
                    Color dotColor = dots[i];
                    if (i == hovered && i != selected && live)
                    {
                        float ringR = r + 3.5f * s;
                        using (var hp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f * s, Color = ToSK(Color.FromArgb(110, dotColor)) })
                            c.DrawCircle(cx, cy, ringR, hp);
                    }

                    float dotR = r;
                    if (i == selected && popScale != 1f) dotR *= popScale;
                    else if (i == hovered && live) dotR += 0.8f * s;

                    using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(dotColor) })
                        c.DrawCircle(cx, cy, dotR, fp);

                    if (Ink.Tactile && !Ink.HighContrast)
                        using (var ep = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f * s, Color = ToSK(live ? KitInk.InkEdge : KitInk.Disabled) })
                            c.DrawCircle(cx, cy, dotR, ep);

                    if (i == selected)
                    {
                        Color check = Ink.On(dotColor);
                        float x = cx - 2.8f * s, y = cy + 0.2f * s;
                        using (var cp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.9f * s, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Color = ToSK(check) })
                        using (var cb = new SKPathBuilder())
                        {
                            cb.MoveTo(x, y);
                            cb.LineTo(x + 1.5f * s, y + 1.6f * s);
                            cb.LineTo(x + 4.1f * s, y - 1.8f * s);
                            using (var cpath = cb.Detach()) c.DrawPath(cpath, cp);
                        }
                    }
                }

                if (drawSelectionRing)
                {
                    float rx = startX + ringIdx * step;
                    float ringR = r + 3.5f * s;
                    using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2f * s, Color = ToSK(selectionRingColor) })
                        c.DrawCircle(rx, cy, ringR, sp);
                }

                if (showFocus && count > 0)
                {
                    float fx = startX + Math.Max(0, Math.Min(count - 1, focusIdx)) * step;
                    float ringR = r + 5.5f * s;
                    var box = SKRect.Create(fx - ringR, cy - ringR, ringR * 2f, ringR * 2f);
                    var clamped = SKRect.Create(Math.Max(1f, box.Left), Math.Max(1f, box.Top), Math.Min(w - 2f, box.Width), Math.Min(h - 2f, box.Height));
                    StrokeFocusRing(c, clamped, clamped.Height * 0.5f, under, s);
                }
            });
        }

        // Renders KitSwitch (Tactile ink-bordered pill / Calm borderless track, stretchable knob, lift shadow, and focus ring) via SkiaSharp.
        public static void DrawSwitch(Graphics g, int width, int height, float s, Color under, RectangleF track, Color trackBg, Color trackEdge, bool drawTrackEdge, Color knobColor, RectangleF dot, float r, float ht, bool live, bool hc, bool showFocus)
        {
            RenderVector(g, new RectangleF(0, 0, width, height), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var tr = new SKRect(track.Left, track.Top, track.Right, track.Bottom);
                float trackRad = tr.Height * 0.5f;
                FillSquircle(c, tr, trackRad, trackBg);
                if (drawTrackEdge) StrokeSquircle(c, tr, trackRad, trackEdge, hc ? 1f : 1.25f * s);

                var dr = new SKRect(dot.Left, dot.Top, dot.Right, dot.Bottom);
                if (live && !hc) DrawSquircleLift(c, dr, r, s * (0.6f + 0.15f * ht));

                FillSquircle(c, dr, r, knobColor);
                if (Ink.Tactile && !hc) StrokeSquircle(c, dr, r, live ? KitInk.InkEdge : KitInk.Disabled, (live ? 1.2f : 1f) * s);

                if (showFocus)
                {
                    float pad = 2.5f * s;
                    var ring = new SKRect(Math.Max(1f, tr.Left - pad), Math.Max(1f, tr.Top - pad), Math.Min(w - 1f, tr.Right + pad), Math.Min(h - 1f, tr.Bottom + pad));
                    StrokeFocusRing(c, ring, ring.Height * 0.5f, under, s);
                }
            });
        }

        // Renders KitSlider track, accent fill, Tactile/Calm thumb shadow, crisp circular thumb, and focus ring via SkiaSharp.
        public static void DrawSlider(Graphics g, int width, int height, float s, Color under, RectangleF track, float fraction, float r, float ht, Color fillColor, Color trackBg, Color thumbColor, bool live, bool hc, bool showFocus)
        {
            RenderVector(g, new RectangleF(0, 0, width, height), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var tr = new SKRect(track.Left, track.Top, track.Right, track.Bottom);
                float trackRad = tr.Height * 0.5f;
                FillSquircle(c, tr, trackRad, trackBg);
                float fillW = Math.Max(tr.Height, tr.Width * fraction);
                FillSquircle(c, SKRect.Create(tr.Left, tr.Top, fillW, tr.Height), trackRad, fillColor);
                if (Ink.Tactile && !hc) StrokeSquircle(c, tr, trackRad, live ? KitInk.InkEdge : KitInk.Disabled, 1f * s);

                float cx = tr.Left + tr.Width * fraction, cy = tr.Top + tr.Height * 0.5f;
                var knob = new SKRect(cx - r, cy - r, cx + r, cy + r);
                if (hc)
                {
                    using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(SystemColors.ButtonFace) }) c.DrawCircle(cx, cy, r, fp);
                    using (var ep = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = ToSK(live ? SystemColors.ControlText : SystemColors.GrayText) }) c.DrawCircle(cx, cy, r, ep);
                }
                else if (live)
                {
                    float liftScale = s * (1f + 0.25f * ht);
                    if (Ink.Tactile)
                    {
                        using (var shp = new SKPaint { IsAntialias = true, Color = ToSK(KitInk.HardShadow) })
                            c.DrawCircle(cx + 1.25f * liftScale, cy + 2f * liftScale, r, shp);
                    }
                    else
                    {
                        Color ink = Ink.Light ? Color.FromArgb(255, 0x2A, 0x20, 0x38) : Color.Black;
                        int a = Ink.Light ? 26 : 90;
                        FillSquircle(c, new SKRect(knob.Left - 0.5f * liftScale, knob.Top + 1.5f * liftScale, knob.Right + 0.5f * liftScale, knob.Bottom + 2f * liftScale), r + 0.5f * liftScale, Color.FromArgb(a / 2, ink));
                        FillSquircle(c, new SKRect(knob.Left, knob.Top + 0.75f * liftScale, knob.Right, knob.Bottom + 0.75f * liftScale), r, Color.FromArgb(a, ink));
                    }
                    using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(thumbColor) }) c.DrawCircle(cx, cy, r, fp);
                    if (Ink.Tactile)
                        using (var ep = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.35f * s, Color = ToSK(KitInk.InkEdge) }) c.DrawCircle(cx, cy, Math.Max(0.5f, r - 0.5f), ep);
                    else if (Ink.Light)
                        using (var ep = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = ToSK(KitInk.Line) }) c.DrawCircle(cx, cy, Math.Max(0.5f, r - 0.5f), ep);
                }
                else
                {
                    using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(KitInk.Disabled) }) c.DrawCircle(cx, cy, r, fp);
                }

                if (showFocus)
                {
                    var ring = new SKRect(1f, 1f, Math.Max(2f, w - 2f), Math.Max(2f, h - 2f));
                    StrokeFocusRing(c, ring, Ink.RadiusControl * s, under, s);
                }
            });
        }

        // Renders KitButton squircle body, Tactile offset shadow/plate or Calm surface fill, and keyboard focus ring via SkiaSharp.
        public static void DrawButton(Graphics g, int width, int height, float s, Color under, RectangleF fillRect, RectangleF bodyRect, float radius, Color fill, float press, bool enabled, bool hc, Color hcEdge, bool showFocus)
        {
            RenderVector(g, new RectangleF(0, 0, width, height), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var fr = new SKRect(fillRect.Left, fillRect.Top, fillRect.Right, fillRect.Bottom);
                if (Ink.Tactile && !hc)
                {
                    if (!enabled)
                    {
                        FillSquircle(c, fr, radius, fill);
                        StrokeSquircle(c, fr, radius, KitInk.Disabled, Math.Max(1f, 1.15f * s));
                    }
                    else
                    {
                        float p = Math.Max(0f, Math.Min(1f, press));
                        float offX = 1.5f * s, offY = 2.2f * s;
                        float pw = Math.Max(4f, fr.Width - offX), ph = Math.Max(4f, fr.Height - offY);
                        var plate = SKRect.Create(fr.Left + offX * p, fr.Top + offY * p, pw, ph);
                        if (p < 0.96f)
                            FillSquircle(c, SKRect.Create(fr.Left + offX, fr.Top + offY, pw, ph), radius, KitInk.HardShadow);
                        FillSquircle(c, plate, radius, fill);
                        StrokeSquircle(c, plate, radius, KitInk.InkEdge, Math.Max(1f, 1.5f * s));
                    }
                }
                else
                {
                    FillSquircle(c, fr, radius, fill);
                    if (hc) StrokeSquircle(c, fr, radius, hcEdge, 1f);
                }

                if (showFocus)
                {
                    float grow = 2.5f * s;
                    var ring = new SKRect(Math.Max(1f, bodyRect.Left - grow), Math.Max(1f, bodyRect.Top - grow), Math.Min(w - 1.5f, bodyRect.Right + grow), Math.Min(h - 1.5f, bodyRect.Bottom + grow));
                    StrokeFocusRing(c, ring, radius + grow, under, s);
                }
            });
        }

        // Renders KitCheck plate, rounded checkbox square, checkmark path, unchecked outline, and focus ring via SkiaSharp.
        public static void DrawCheckBox(Graphics g, int width, int height, float s, Color under, RectangleF bodyRect, float radius, Color bg, Color edgeFg, RectangleF tickRect, float corner, float tClamp, Color tickFill, Color checkColor, Color boxBorder, bool hc, bool live, bool showFocus)
        {
            RenderVector(g, new RectangleF(0, 0, width, height), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var br = new SKRect(bodyRect.Left, bodyRect.Top, bodyRect.Right, bodyRect.Bottom);
                FillSquircle(c, br, radius, bg);
                if (hc) StrokeSquircle(c, br, radius, edgeFg, 1f);
                else if (Ink.Tactile) StrokeSquircle(c, br, radius, live ? KitInk.InkEdge : KitInk.Disabled, (live ? 1.25f : 1f) * s);

                var tr = new SKRect(tickRect.Left, tickRect.Top, tickRect.Right, tickRect.Bottom);
                float cx = tr.MidX, cy = tr.MidY, box = tr.Width;
                if (tClamp > 0.02f)
                {
                    FillSquircle(c, tr, corner, tickFill);
                    if (hc) StrokeSquircle(c, tr, corner, edgeFg, 1f);
                    float x0 = cx - box * 0.26f, y0 = cy + box * 0.01f;
                    float x1 = cx - box * 0.06f, y1 = cy + box * 0.2f;
                    float x2 = cx + box * 0.27f, y2 = cy - box * 0.19f;
                    using (var cp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f * s, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Color = ToSK(checkColor) })
                    using (var cb = new SKPathBuilder())
                    {
                        if (tClamp >= 0.98f) { cb.MoveTo(x0, y0); cb.LineTo(x1, y1); cb.LineTo(x2, y2); }
                        else
                        {
                            float p1 = Ease.Clamp01(tClamp / 0.45f);
                            float p2 = Ease.Clamp01((tClamp - 0.4f) / 0.6f);
                            if (p1 > 0f) { cb.MoveTo(x0, y0); cb.LineTo(Ease.Lerp(x0, x1, p1), Ease.Lerp(y0, y1, p1)); }
                            if (p2 > 0f) { cb.MoveTo(x1, y1); cb.LineTo(Ease.Lerp(x1, x2, p2), Ease.Lerp(y1, y2, p2)); }
                        }
                        using (var path = cb.Detach()) if (!path.IsEmpty) c.DrawPath(path, cp);
                    }
                }
                if (tClamp < 0.98f)
                {
                    var outline = tr; outline.Inflate(-0.75f * s, -0.75f * s);
                    StrokeSquircle(c, outline, corner, boxBorder, 1.5f * s);
                }

                if (showFocus)
                {
                    float grow = 2.5f * s;
                    var ring = new SKRect(Math.Max(1f, br.Left - grow), Math.Max(1f, br.Top - grow), Math.Min(w - 1.5f, br.Right + grow), Math.Min(h - 1.5f, br.Bottom + grow));
                    StrokeFocusRing(c, ring, radius + grow, under, s);
                }
            });
        }

        // Renders KitSegmented track, gliding lifted thumb, Tactile ink / HC edges, and focus ring via SkiaSharp.
        public static void DrawSegmented(Graphics g, int width, int height, float s, Color under, RectangleF box, float radius, Color track, Color trackEdge, bool drawThumb, RectangleF thumb, float thumbRadius, Color thumbBg, Color thumbEdge, bool liftThumb, bool hc, bool showFocus)
        {
            RenderVector(g, new RectangleF(0, 0, width, height), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var bx = new SKRect(box.Left, box.Top, box.Right, box.Bottom);
                FillSquircle(c, bx, radius, track);
                if (hc || Ink.Tactile) StrokeSquircle(c, bx, radius, trackEdge, hc ? 1f : 1.25f * s);

                if (drawThumb)
                {
                    var th = new SKRect(thumb.Left, thumb.Top, thumb.Right, thumb.Bottom);
                    if (liftThumb) DrawSquircleLift(c, th, thumbRadius, s * 0.85f);
                    FillSquircle(c, th, thumbRadius, thumbBg);
                    if (hc || Ink.Tactile) StrokeSquircle(c, th, thumbRadius, thumbEdge, hc ? 1f : 1.25f * s);
                }

                if (showFocus)
                {
                    float grow = 2.5f * s;
                    var ring = new SKRect(Math.Max(1f, bx.Left - grow), Math.Max(1f, bx.Top - grow), Math.Min(w - 1.5f, bx.Right + grow), Math.Min(h - 1.5f, bx.Bottom + grow));
                    StrokeFocusRing(c, ring, Math.Min(radius + grow, ring.Height * 0.5f), under, s);
                }
            });
        }

        // General SkiaSharp squircle box/pill with optional crisp stroke (no background erase; Safe AA pad).
        public static void DrawSquircleBox(Graphics g, RectangleF rect, float radius, Color fill, Color stroke = default, float strokeWidth = 1f)
        {
            DrawPlateBox(g, rect, radius, fill, stroke, strokeWidth);
        }

        // Renders a squircle plate with optional Tactile offset hard shadow and optional dashed border.
        public static void DrawPlateBox(Graphics g, RectangleF rect, float radius, Color fill, Color stroke = default, float strokeWidth = 1f, bool shadow = false, float offX = 1.5f, float offY = 2.2f, float dashOn = 0f, float dashOff = 0f)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            if (!shadow && fill.A == 0 && stroke.A == 0) return;
            float padLT = Math.Max(2f, strokeWidth + 1f);
            float padR = padLT + (shadow ? Math.Max(0f, offX) : 0f);
            float padB = padLT + (shadow ? Math.Max(0f, offY) : 0f);
            float ox = (float)Math.Floor(rect.X - padLT);
            float oy = (float)Math.Floor(rect.Y - padLT);
            int w = Math.Max(2, (int)Math.Ceiling(rect.Width + padLT + padR));
            int h = Math.Max(2, (int)Math.Ceiling(rect.Height + padLT + padB));
            int dstX = (int)Math.Round(ox), dstY = (int)Math.Round(oy);
            var local = new SKRect(rect.Left - ox, rect.Top - oy, rect.Right - ox, rect.Bottom - oy);

            if (!scratchBusy && w <= ScratchMaxW && h <= ScratchMaxH)
            {
                var sb = AcquireScratch(w, h);
                scratchBusy = true;
                var c = sb.Surface.Canvas;
                c.Save();
                c.ClipRect(new SKRect(0, 0, w, h));
                try
                {
                    DrawPlateBoxCore(c, local, radius, fill, stroke, strokeWidth, shadow, offX, offY, dashOn, dashOff);
                }
                finally
                {
                    c.Restore();
                    scratchBusy = false;
                }
                BlitSlice(g, sb.Bmp, new Rectangle(dstX, dstY, w, h), new Rectangle(0, 0, w, h));
                return;
            }

            RenderVector(g, new RectangleF(ox, oy, rect.Width + padLT + padR, rect.Height + padLT + padB), (ctx, bw, bh) =>
                DrawPlateBoxCore((SKCanvas)ctx, local, radius, fill, stroke, strokeWidth, shadow, offX, offY, dashOn, dashOff));
        }

        static void DrawPlateBoxCore(SKCanvas c, SKRect local, float radius, Color fill, Color stroke, float strokeWidth, bool shadow, float offX, float offY, float dashOn, float dashOff)
        {
            if (shadow)
            {
                var sh = local; sh.Offset(offX, offY);
                FillSquircle(c, sh, radius, KitInk.HardShadow);
            }
            if (stroke.A > 0 && dashOn > 0f && dashOff > 0f)
            {
                using (var p = SquirclePath(local, radius))
                {
                    if (fill.A > 0) c.DrawPath(p, FillPaint(fill));
                    using (var eff = SKPathEffect.CreateDash(new[] { dashOn, dashOff }, 0f))
                    using (var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, strokeWidth), Color = ToSK(stroke), PathEffect = eff })
                        c.DrawPath(p, paint);
                }
                return;
            }
            if (fill.A > 0 && stroke.A > 0)
                FillStrokeSquircle(c, local, radius, fill, stroke, Math.Max(1f, strokeWidth));
            else if (fill.A > 0)
                FillSquircle(c, local, radius, fill);
            else if (stroke.A > 0)
                StrokeSquircle(c, local, radius, stroke, Math.Max(1f, strokeWidth));
        }

        // Renders a squircle card with an inner clipped top header band, divider hairline, optional shadow, and border.
        public static void DrawBandCard(Graphics g, RectangleF rect, float radius, Color fill, bool hasBand, float bandBottomY, Color bandFill, Color bandDivider, float dividerW, Color stroke = default, float strokeWidth = 1f, bool shadow = false, float offX = 1.5f, float offY = 2.2f)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            float padLT = Math.Max(2f, strokeWidth + 1f);
            float padR = padLT + (shadow ? Math.Max(0f, offX) : 0f);
            float padB = padLT + (shadow ? Math.Max(0f, offY) : 0f);
            var outer = new RectangleF((float)Math.Floor(rect.X - padLT), (float)Math.Floor(rect.Y - padLT), rect.Width + padLT + padR, rect.Height + padLT + padB);
            float ox = outer.X, oy = outer.Y;
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var local = new SKRect(rect.Left - ox, rect.Top - oy, rect.Right - ox, rect.Bottom - oy);
                if (shadow)
                {
                    var sh = local; sh.Offset(offX, offY);
                    FillSquircle(c, sh, radius, KitInk.HardShadow);
                }
                if (fill.A > 0) FillSquircle(c, local, radius, fill);
                if (hasBand && bandBottomY > rect.Top)
                {
                    float bandH = Math.Min(local.Height, bandBottomY - rect.Top);
                    c.Save();
                    using (var clipPath = SquirclePath(local, radius))
                    {
                        c.ClipPath(clipPath, antialias: true);
                        using (var bp = new SKPaint { Color = ToSK(bandFill) })
                            c.DrawRect(local.Left - 1f, local.Top - 1f, local.Width + 2f, bandH + 1f, bp);
                        if (bandDivider.A > 0)
                            using (var lp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, dividerW), Color = ToSK(bandDivider) })
                                c.DrawLine(local.Left, local.Top + bandH, local.Right, local.Top + bandH, lp);
                    }
                    c.Restore();
                }
                if (stroke.A > 0) StrokeSquircle(c, local, radius, stroke, Math.Max(1f, strokeWidth));
            });
        }

        // Renders an asymmetric speech bubble (tail corner sharper than rounded corners) via SkiaSharp.
        public static void DrawChatBubble(Graphics g, RectangleF rect, float tl, float tr, float br, float bl, Color fill)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            var outer = new RectangleF((float)Math.Floor(rect.X - 2f), (float)Math.Floor(rect.Y - 2f), rect.Width + 4f, rect.Height + 4f);
            float ox = outer.X, oy = outer.Y;
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var local = new SKRect(rect.Left - ox, rect.Top - oy, rect.Right - ox, rect.Bottom - oy);
                using (var rr = new SKRoundRect())
                using (var p = new SKPaint { IsAntialias = true, Color = ToSK(fill) })
                {
                    rr.SetRectRadii(local, new[] { new SKPoint(tl, tl), new SKPoint(tr, tr), new SKPoint(br, br), new SKPoint(bl, bl) });
                    c.DrawRoundRect(rr, p);
                }
            });
        }

        // Renders the incoming typing indicator bubble and its three animated circular dots via SkiaSharp.
        public static void DrawChatTyping(Graphics g, RectangleF rect, float r, float tail, Color fill, float a0, float a1, float a2, float s, Color textInk)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            var outer = new RectangleF((float)Math.Floor(rect.X - 2f), (float)Math.Floor(rect.Y - 2f), rect.Width + 4f, rect.Height + 4f);
            float ox = outer.X, oy = outer.Y;
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var local = new SKRect(rect.Left - ox, rect.Top - oy, rect.Right - ox, rect.Bottom - oy);
                using (var rr = new SKRoundRect())
                using (var p = new SKPaint { IsAntialias = true, Color = ToSK(fill) })
                {
                    rr.SetRectRadii(local, new[] { new SKPoint(tail, tail), new SKPoint(r, r), new SKPoint(r, r), new SKPoint(r, r) });
                    c.DrawRoundRect(rr, p);
                }
                float[] alphas = { a0, a1, a2 };
                float dotR = 3.5f * s;
                float cy = local.MidY;
                for (int k = 0; k < 3; k++)
                {
                    float cx = local.MidX + (k - 1) * 11f * s;
                    using (var dp = new SKPaint { IsAntialias = true, Color = ToSK(Ink.Mix(fill, textInk, alphas[k])) })
                        c.DrawCircle(cx, cy, dotR, dp);
                }
            });
        }

        // Renders NotePalette dot row, selection/hover halos, and "All/None" outline circle via SkiaSharp.
        public static void DrawNotePalette(Graphics g, int width, int height, float s, float r, PointF[] centers, Color[] dots, bool[] isAll, int selected, int hovered, Color back)
        {
            if (centers == null || centers.Length == 0) return;
            RenderVector(g, new RectangleF(0, 0, width, height), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                for (int i = 0; i < centers.Length; i++)
                {
                    var pt = centers[i];
                    Color dot = dots[i];
                    bool all = isAll[i];
                    Color ringCol = all ? KitInk.Sub : dot;
                    if (i == selected)
                    {
                        using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f * s, Color = ToSK(all ? KitInk.Text : dot) })
                            c.DrawCircle(pt.X, pt.Y, r + 2.8f * s, sp);
                    }
                    else if (i == hovered)
                    {
                        using (var hp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f * s, Color = ToSK(Ink.Mix(back, ringCol, 0.5f)) })
                            c.DrawCircle(pt.X, pt.Y, r + 2.4f * s, hp);
                    }
                    if (all)
                    {
                        using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(KitInk.Group) }) c.DrawCircle(pt.X, pt.Y, r, fp);
                        using (var ep = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f * s, Color = ToSK(i == selected ? KitInk.Text : KitInk.Sub) })
                            c.DrawCircle(pt.X, pt.Y, r, ep);
                    }
                    else
                    {
                        using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(dot) }) c.DrawCircle(pt.X, pt.Y, r, fp);
                    }
                }
            });
        }

        // Renders anti-aliased circular task checkbox with animated fill, outer ring, and rounded checkmark via SkiaSharp.
        public static void DrawCircleCheck(Graphics g, RectangleF circle, float ringStroke, Color ringColor, float fillScale, Color fillColor, float checkFrac, float checkWidth, Color checkColor)
        {
            float pad = Math.Max(3f, ringStroke + 2f);
            var outer = new RectangleF((float)Math.Floor(circle.X - pad), (float)Math.Floor(circle.Y - pad), circle.Width + pad * 2f, circle.Height + pad * 2f);
            float ox = outer.X, oy = outer.Y;
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                float cx = circle.X + circle.Width * 0.5f - ox, cy = circle.Y + circle.Height * 0.5f - oy;
                float r = circle.Width * 0.5f;
                if (fillScale < 1f && ringColor.A > 0)
                    using (var rp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = ringStroke, Color = ToSK(ringColor) })
                        c.DrawCircle(cx, cy, Math.Max(0.5f, r - ringStroke * 0.5f), rp);
                if (fillScale > 0f && fillColor.A > 0)
                    using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(fillColor) })
                        c.DrawCircle(cx, cy, r * fillScale, fp);
                if (checkFrac > 0.01f && checkColor.A > 0)
                {
                    float ax = cx - r * 0.42f, ay = cy + r * 0.02f;
                    float bx = cx - r * 0.12f, by = cy + r * 0.34f;
                    float dx = cx + r * 0.46f, dy = cy - r * 0.32f;
                    float f = Math.Max(0f, Math.Min(1f, checkFrac));
                    float p1 = Math.Min(1f, f / 0.45f), p2 = Math.Max(0f, Math.Min(1f, (f - 0.4f) / 0.6f));
                    using (var cp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = checkWidth, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Color = ToSK(checkColor) })
                    using (var cb = new SKPathBuilder())
                    {
                        if (p1 > 0f) { cb.MoveTo(ax, ay); cb.LineTo(Ease.Lerp(ax, bx, p1), Ease.Lerp(ay, by, p1)); }
                        if (p2 > 0f) { cb.MoveTo(bx, by); cb.LineTo(Ease.Lerp(bx, dx, p2), Ease.Lerp(by, dy, p2)); }
                        using (var path = cb.Detach()) if (!path.IsEmpty) c.DrawPath(path, cp);
                    }
                }
            });
        }

        // Renders KitRow hover surface, optional hairline divider, and icon well via SkiaSharp without erasing group background.
        public static void DrawRowChrome(Graphics g, int width, int height, float s, bool drawHover, RectangleF hoverRect, Color hoverBg, bool drawWell, RectangleF wellRect, Color wellBg, Color wellEdge, float wellEdgeW, bool drawDivider, float divX, float divY0, float divY1, Color divColor)
        {
            if (!drawHover && !drawWell && !drawDivider) return;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            if (drawHover)
            {
                minX = Math.Min(minX, hoverRect.Left); minY = Math.Min(minY, hoverRect.Top);
                maxX = Math.Max(maxX, hoverRect.Right); maxY = Math.Max(maxY, hoverRect.Bottom);
            }
            if (drawWell)
            {
                minX = Math.Min(minX, wellRect.Left); minY = Math.Min(minY, wellRect.Top);
                maxX = Math.Max(maxX, wellRect.Right); maxY = Math.Max(maxY, wellRect.Bottom);
            }
            if (drawDivider)
            {
                float halfW = Math.Max(1f, s);
                minX = Math.Min(minX, divX - halfW); minY = Math.Min(minY, Math.Min(divY0, divY1));
                maxX = Math.Max(maxX, divX + halfW); maxY = Math.Max(maxY, Math.Max(divY0, divY1));
            }
            float pad = Math.Max(2f, wellEdgeW + 1f);
            float ox = Math.Max(0f, (float)Math.Floor(minX - pad));
            float oy = Math.Max(0f, (float)Math.Floor(minY - pad));
            float rx = Math.Min(width, (float)Math.Ceiling(maxX + pad));
            float ry = Math.Min(height, (float)Math.Ceiling(maxY + pad));
            if (rx - ox <= 1f || ry - oy <= 1f) return;

            RenderVector(g, new RectangleF(ox, oy, rx - ox, ry - oy), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                if (drawHover)
                    FillSquircle(c, new SKRect(hoverRect.Left - ox, hoverRect.Top - oy, hoverRect.Right - ox, hoverRect.Bottom - oy), 9f * s, hoverBg);
                if (drawDivider)
                    c.DrawLine(divX - ox, divY0 - oy, divX - ox, divY1 - oy, StrokePaint(divColor, Math.Max(1f, s)));
                if (drawWell)
                {
                    var wr = new SKRect(wellRect.Left - ox, wellRect.Top - oy, wellRect.Right - ox, wellRect.Bottom - oy);
                    if (wellEdge.A > 0) FillStrokeSquircle(c, wr, 8f * s, wellBg, wellEdge, Math.Max(1f, wellEdgeW));
                    else FillSquircle(c, wr, 8f * s, wellBg);
                }
            });
        }

        // Renders WorkToast animated pill, action/close hover slots, and countdown bar via SkiaSharp.
        public static void DrawToastChrome(Graphics g, int width, int height, RectangleF pill, float radius, Color pillColor, bool drawAct, RectangleF act, Color actColor, bool drawClose, RectangleF close, Color closeColor, float slotR, bool drawBar, RectangleF bar, Color barColor)
        {
            RenderVector(g, new RectangleF(0, 0, width, height), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                FillSquircle(c, new SKRect(pill.Left, pill.Top, pill.Right, pill.Bottom), radius, pillColor);
                if (drawAct) FillSquircle(c, new SKRect(act.Left, act.Top, act.Right, act.Bottom), slotR, actColor);
                if (drawClose) FillSquircle(c, new SKRect(close.Left, close.Top, close.Right, close.Bottom), slotR, closeColor);
                if (drawBar)
                    using (var bp = new SKPaint { IsAntialias = true, Color = ToSK(barColor) })
                        c.DrawRect(bar.Left, bar.Top, bar.Width, bar.Height, bp);
            });
        }

        // Renders Tour step progress dots right-aligned at y via SkiaSharp.
        public static void DrawTourProgress(Graphics g, float rightX, float y, float s, int count, int active)
        {
            if (count <= 0) return;
            float r = 3f * s, gap = 6f * s, totalW = count * (r * 2f) + (count - 1) * gap + 14f * s;
            float ox = (float)Math.Floor(rightX - totalW - 4f), oy = (float)Math.Floor(y - r - 3f);
            float h = r * 2f + 6f;
            RenderVector(g, new RectangleF(ox, oy, (float)Math.Ceiling(rightX - ox + 4f), h), (ctx, w, hPx) =>
            {
                var c = (SKCanvas)ctx;
                float x = rightX - ox, cy = y - oy;
                for (int i = count - 1; i >= 0; i--)
                {
                    float wDot = i == active ? 14f * s : r * 2f;
                    x -= wDot;
                    Color dotCol = i == active ? KitInk.Accent : i < active ? KitInk.Sub : KitInk.Line;
                    FillSquircle(c, SKRect.Create(x, cy - r, wDot, r * 2f), r, dotCol);
                    x -= gap;
                }
            });
        }

        // Renders AgentPromptHeader status dot (hollow ring or live halo dot) via SkiaSharp.
        public static void DrawAgentDot(Graphics g, float cx, float cy, float s, bool ringOnly, bool halo, Color color)
        {
            float pad = 10f * s;
            float ox = (float)Math.Floor(cx - pad), oy = (float)Math.Floor(cy - pad);
            float sz = pad * 2f + 2f;
            RenderVector(g, new RectangleF(ox, oy, sz, sz), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                float lx = cx - ox, ly = cy - oy;
                if (ringOnly)
                {
                    using (var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f * s, Color = ToSK(color) })
                        c.DrawCircle(lx, ly, 3.5f * s, p);
                    return;
                }
                if (halo)
                    using (var hp = new SKPaint { IsAntialias = true, Color = ToSK(Color.FromArgb(56, color)) })
                        c.DrawCircle(lx, ly, 7f * s, hp);
                using (var dp = new SKPaint { IsAntialias = true, Color = ToSK(color) })
                    c.DrawCircle(lx, ly, 4f * s, dp);
            });
        }

        // Renders AgentPromptHeader segmented or continuous plan progress bar via SkiaSharp.
        public static void DrawPlanBar(Graphics g, RectangleF r, float s, int total, int done, int[] statuses, Color rest, Color live, Color accent)
        {
            if (r.Width <= 0f || r.Height <= 0f || total <= 0) return;
            float ox = (float)Math.Floor(r.X - 2f), oy = (float)Math.Floor(r.Y - 2f);
            RenderVector(g, new RectangleF(ox, oy, r.Width + 4f, r.Height + 4f), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var lr = SKRect.Create(r.X - ox, r.Y - oy, r.Width, r.Height);
                float rad = lr.Height * 0.5f;
                if (statuses == null || total > 14 || r.Width < (4 * total - 3) * s)
                {
                    FillSquircle(c, lr, rad, rest);
                    FillSquircle(c, SKRect.Create(lr.Left, lr.Top, Math.Max(lr.Height, lr.Width * done / total), lr.Height), rad, accent);
                    return;
                }
                float gap = 3f * s, segW = (lr.Width - gap * (total - 1)) / total;
                for (int i = 0; i < total; i++)
                {
                    int st = statuses[i];
                    FillSquircle(c, SKRect.Create(lr.Left + i * (segW + gap), lr.Top, segW, lr.Height), rad, st == 2 ? accent : st == 1 ? live : rest);
                }
            });
        }

        // Renders an anti-aliased circular quota ring + progress arc with rounded cap via SkiaSharp.
        public static void DrawQuotaGauge(Graphics g, float cx, float cy, float radius, float strokeW, Color track, Color accent, float frac)
        {
            float pad = radius + strokeW + 2f;
            float ox = (float)Math.Floor(cx - pad), oy = (float)Math.Floor(cy - pad);
            float sz = pad * 2f;
            RenderVector(g, new RectangleF(ox, oy, sz, sz), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                float lx = cx - ox, ly = cy - oy;
                using (var tp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = strokeW, Color = ToSK(track) })
                    c.DrawCircle(lx, ly, radius, tp);
                if (frac > 0f)
                {
                    float sweep = Math.Max(2f, 360f * Math.Min(1f, frac));
                    var arcRect = new SKRect(lx - radius, ly - radius, lx + radius, ly + radius);
                    using (var ap = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = strokeW, StrokeCap = SKStrokeCap.Round, Color = ToSK(accent) })
                    using (var ab = new SKPathBuilder())
                    {
                        ab.AddArc(arcRect, -90f, sweep);
                        using (var path = ab.Detach()) c.DrawPath(path, ap);
                    }
                }
            });
        }

        // Vector swatch-deck vignette for the Appearance Hero card (live palette preview)
        // Positioned in the lower-right quadrant so the top-right status pill and dots stay completely clear.
        public static void DrawAppearanceHeroArt(Graphics g, RectangleF card, float radius, float s)
        {
            if (Ink.HighContrast) return;
            float artW = Math.Min(116f * s, card.Width * 0.25f);
            float artH = card.Height;
            var artRect = new RectangleF(card.Right - artW - 10f * s, card.Y, artW, artH);
            var state = g.Save();
            g.SetClip(KitInk.Shape(card, radius), CombineMode.Intersect);
            RenderVector(g, artRect, (ctx, w, h) =>
            {
                bool tactile = Ink.Tactile;
                Color edge = tactile ? KitInk.InkEdge : KitInk.Line;
                Color sh = KitInk.HardShadow;
                Color c1 = KitInk.Window;
                Color c2 = Ink.Mix(KitInk.Group, Ink.Base.Positive, Ink.Light ? 0.45f : 0.35f);
                Color c3 = KitInk.Accent;
                float topY = Math.Max(42f * s, h * 0.46f);
                float cw = 30f * s, ch = 34f * s;
                var c = (SKCanvas)ctx;
                DrawMiniSwatchCard(c, w * 0.16f, topY + 6f * s, cw, ch, -11f, 8f * s, c1, edge, sh, tactile, s);
                DrawMiniSwatchCard(c, w * 0.39f, topY, cw, ch + 2f * s, -2f, 8f * s, c2, edge, sh, tactile, s);
                DrawMiniSwatchCard(c, w * 0.60f, topY + 5f * s, cw, ch + 2f * s, 9f, 8f * s, c3, edge, sh, tactile, s);
            });
            g.Restore(state);
        }

        static void DrawMiniSwatchCard(SKCanvas c, float x, float y, float w, float h, float deg, float rad, Color fill, Color edge, Color shadow, bool tactile, float s)
        {
            c.Save();
            c.Translate(x + w * 0.5f, y + h * 0.5f);
            c.RotateDegrees(deg);
            var r = new SKRect(-w * 0.5f, -h * 0.5f, w * 0.5f, h * 0.5f);
            using (var p = SquirclePath(r, rad))
            {
                if (tactile)
                {
                    var shR = r; shR.Offset(1.6f * s, 2.2f * s);
                    using (var pSh = SquirclePath(shR, rad))
                    using (var shP = new SKPaint { IsAntialias = true, Color = ToSK(shadow) })
                        c.DrawPath(pSh, shP);
                }
                using (var fP = new SKPaint { IsAntialias = true, Color = ToSK(fill) })
                    c.DrawPath(p, fP);
                using (var sP = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (tactile ? 1.5f : 1f) * s, Color = ToSK(edge) })
                    c.DrawPath(p, sP);
            }
            c.Restore();
        }

        // Tactile desk-plate helper via SkiaSharp (hard offset shadow + press collapse in Tactile, quiet fill in Calm).
        public static void DrawTactilePlate(Graphics g, RectangleF bounds, float radius, Color fill, float s, float press = 0f, Color? edgeColor = null, float edgeWidth = 1.5f, bool shadow = true)
        {
            if (bounds.Width <= 0f || bounds.Height <= 0f) return;
            if (Ink.HighContrast)
            {
                DrawPlateBox(g, bounds, radius, fill, edgeColor ?? SystemColors.WindowText, 1f);
                return;
            }
            if (!Ink.Tactile)
            {
                Color st = edgeColor.HasValue ? edgeColor.Value : Color.Empty;
                float sw = edgeColor.HasValue ? Math.Max(1f, edgeWidth * 0.67f * s) : 0f;
                DrawPlateBox(g, bounds, radius, fill, st, sw);
                return;
            }
            if (!shadow)
            {
                DrawPlateBox(g, bounds, radius, fill, edgeColor ?? KitInk.InkEdge, Math.Max(1f, edgeWidth * s));
                return;
            }
            float p = Math.Max(0f, Math.Min(1f, press));
            float offX = 1.5f * s, offY = 2.2f * s;
            var plate = new RectangleF(bounds.X + offX * p, bounds.Y + offY * p, Math.Max(4f, bounds.Width - offX), Math.Max(4f, bounds.Height - offY));
            DrawPlateBox(g, plate, radius, fill, edgeColor ?? KitInk.InkEdge, Math.Max(1f, edgeWidth * s), shadow: p < 0.96f, offX: offX * (1f - p), offY: offY * (1f - p));
        }

        public static void DrawLiftShadow(Graphics g, RectangleF r, float radius, float s)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            float pad = Math.Max(4f, 4f * s);
            var outer = new RectangleF((float)Math.Floor(r.X - pad), (float)Math.Floor(r.Y - pad), r.Width + pad * 2f, r.Height + pad * 2f);
            float ox = outer.X, oy = outer.Y;
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                DrawSquircleLift(c, new SKRect(r.Left - ox, r.Top - oy, r.Right - ox, r.Bottom - oy), radius, s);
            });
        }

        public static void DrawFocusRing(Graphics g, RectangleF ring, float radius, Color surface, float s)
        {
            if (ring.Width <= 0f || ring.Height <= 0f) return;
            float pad = Math.Max(3f, 3f * s);
            var outer = new RectangleF((float)Math.Floor(ring.X - pad), (float)Math.Floor(ring.Y - pad), ring.Width + pad * 2f, ring.Height + pad * 2f);
            float ox = outer.X, oy = outer.Y;
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                StrokeFocusRing(c, new SKRect(ring.Left - ox, ring.Top - oy, ring.Right - ox, ring.Bottom - oy), radius, surface, s);
            });
        }

        public static void DrawLine(Graphics g, Color color, float width, float x1, float y1, float x2, float y2)
        {
            if (color.A == 0) return;
            float minX = Math.Min(x1, x2), minY = Math.Min(y1, y2);
            float maxX = Math.Max(x1, x2), maxY = Math.Max(y1, y2);
            float pad = Math.Max(2f, width + 1f);
            var bounds = new RectangleF(minX - pad, minY - pad, (maxX - minX) + pad * 2f, (maxY - minY) + pad * 2f);
            RenderLogical(g, bounds, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                c.DrawLine(x1 - bounds.X, y1 - bounds.Y, x2 - bounds.X, y2 - bounds.Y, StrokePaint(color, Math.Max(0.5f, width), SKStrokeCap.Round));
            });
        }

        public static void DrawLines(Graphics g, Color color, float width, PointF[] pts, bool closed = false, Color fill = default)
        {
            if (pts == null || pts.Length < 2) return;
            float minX = pts[0].X, minY = pts[0].Y, maxX = minX, maxY = minY;
            for (int i = 1; i < pts.Length; i++)
            {
                if (pts[i].X < minX) minX = pts[i].X;
                if (pts[i].Y < minY) minY = pts[i].Y;
                if (pts[i].X > maxX) maxX = pts[i].X;
                if (pts[i].Y > maxY) maxY = pts[i].Y;
            }
            float pad = Math.Max(2f, width + 1f);
            var bounds = new RectangleF(minX - pad, minY - pad, (maxX - minX) + pad * 2f, (maxY - minY) + pad * 2f);
            RenderLogical(g, bounds, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var pb = new SKPathBuilder())
                {
                    pb.MoveTo(pts[0].X - bounds.X, pts[0].Y - bounds.Y);
                    for (int i = 1; i < pts.Length; i++) pb.LineTo(pts[i].X - bounds.X, pts[i].Y - bounds.Y);
                    if (closed) pb.Close();
                    using (var path = pb.Detach())
                    {
                        if (fill.A > 0)
                            using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(fill) })
                                c.DrawPath(path, fp);
                        if (color.A > 0 && width > 0f)
                            using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Color = ToSK(color) })
                                c.DrawPath(path, sp);
                    }
                }
            });
        }

        public static void DrawBezier(Graphics g, Color color, float width, PointF p0, PointF p1, PointF p2, PointF p3)
        {
            if (color.A == 0) return;
            float minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
            float minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
            float maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
            float maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
            float pad = Math.Max(2f, width + 1f);
            var bounds = new RectangleF(minX - pad, minY - pad, (maxX - minX) + pad * 2f, (maxY - minY) + pad * 2f);
            RenderLogical(g, bounds, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var pb = new SKPathBuilder())
                {
                    pb.MoveTo(p0.X - bounds.X, p0.Y - bounds.Y);
                    pb.CubicTo(p1.X - bounds.X, p1.Y - bounds.Y, p2.X - bounds.X, p2.Y - bounds.Y, p3.X - bounds.X, p3.Y - bounds.Y);
                    using (var path = pb.Detach())
                    using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeCap = SKStrokeCap.Round, Color = ToSK(color) })
                        c.DrawPath(path, sp);
                }
            });
        }

        public static void DrawEllipseBox(Graphics g, RectangleF rect, Color fill, Color stroke = default, float strokeWidth = 1f)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            if (fill.A == 0 && (stroke.A == 0 || strokeWidth <= 0f)) return;
            float pad = Math.Max(2f, strokeWidth + 1f);
            var bounds = new RectangleF(rect.X - pad, rect.Y - pad, rect.Width + pad * 2f, rect.Height + pad * 2f);
            RenderLogical(g, bounds, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var lr = new SKRect(pad, pad, pad + rect.Width, pad + rect.Height);
                if (fill.A > 0) c.DrawOval(lr, FillPaint(fill));
                if (stroke.A > 0 && strokeWidth > 0f) c.DrawOval(lr, StrokePaint(stroke, strokeWidth));
            });
        }

        public static void DrawDashedRect(Graphics g, RectangleF rect, Color stroke, float width, float dashOn, float dashOff, Color fill = default)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            float pad = Math.Max(2f, width + 1f);
            var bounds = new RectangleF(rect.X - pad, rect.Y - pad, rect.Width + pad * 2f, rect.Height + pad * 2f);
            RenderLogical(g, bounds, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var lr = new SKRect(pad, pad, pad + rect.Width, pad + rect.Height);
                if (fill.A > 0)
                    using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(fill) })
                        c.DrawRect(lr, fp);
                if (stroke.A > 0 && width > 0f)
                    using (var eff = SKPathEffect.CreateDash(new[] { Math.Max(1f, dashOn), Math.Max(1f, dashOff) }, 0f))
                    using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, Color = ToSK(stroke), PathEffect = eff })
                        c.DrawRect(lr, sp);
            });
        }

        public static void DrawDashedLine(Graphics g, PointF a, PointF b, Color stroke, float width, float dashOn, float dashOff)
        {
            if (stroke.A == 0) return;
            float minX = Math.Min(a.X, b.X), minY = Math.Min(a.Y, b.Y);
            float maxX = Math.Max(a.X, b.X), maxY = Math.Max(a.Y, b.Y);
            float pad = Math.Max(2f, width + 1f);
            var bounds = new RectangleF(minX - pad, minY - pad, (maxX - minX) + pad * 2f, (maxY - minY) + pad * 2f);
            RenderLogical(g, bounds, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var eff = SKPathEffect.CreateDash(new[] { Math.Max(1f, dashOn), Math.Max(1f, dashOff) }, 0f))
                using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, Color = ToSK(stroke), PathEffect = eff })
                    c.DrawLine(a.X - bounds.X, a.Y - bounds.Y, b.X - bounds.X, b.Y - bounds.Y, sp);
            });
        }

        public static void DrawRoundCorners(Graphics g, RectangleF rect, float tl, float tr, float br, float bl, Color fill, Color stroke = default, float strokeWidth = 1f)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            float pad = Math.Max(2f, strokeWidth + 1f);
            var bounds = new RectangleF(rect.X - pad, rect.Y - pad, rect.Width + pad * 2f, rect.Height + pad * 2f);
            RenderLogical(g, bounds, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var lr = new SKRect(pad, pad, pad + rect.Width, pad + rect.Height);
                using (var rr = new SKRoundRect())
                {
                    rr.SetRectRadii(lr, new[] { new SKPoint(tl, tl), new SKPoint(tr, tr), new SKPoint(br, br), new SKPoint(bl, bl) });
                    if (fill.A > 0)
                        using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(fill) })
                            c.DrawRoundRect(rr, fp);
                    if (stroke.A > 0 && strokeWidth > 0f)
                        using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = strokeWidth, Color = ToSK(stroke) })
                            c.DrawRoundRect(rr, sp);
                }
            });
        }

        public static void DrawLinearGradientRect(Graphics g, RectangleF rect, PointF p0, PointF p1, Color[] colors, float[] positions = null, float radius = 0f)
        {
            if (rect.Width <= 0f || rect.Height <= 0f || colors == null || colors.Length < 2) return;
            float pad = 1f;
            var bounds = new RectangleF(rect.X - pad, rect.Y - pad, rect.Width + pad * 2f, rect.Height + pad * 2f);
            RenderLogical(g, bounds, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var lr = new SKRect(pad, pad, pad + rect.Width, pad + rect.Height);
                var skCols = new SKColor[colors.Length];
                for (int i = 0; i < colors.Length; i++) skCols[i] = ToSK(colors[i]);
                var sp0 = new SKPoint(p0.X - bounds.X, p0.Y - bounds.Y);
                var sp1 = new SKPoint(p1.X - bounds.X, p1.Y - bounds.Y);
                if (Math.Abs(sp1.X - sp0.X) < 0.01f && Math.Abs(sp1.Y - sp0.Y) < 0.01f) sp1.Y += 1f;
                using (var sh = SKShader.CreateLinearGradient(sp0, sp1, skCols, positions, SKShaderTileMode.Clamp))
                using (var paint = new SKPaint { IsAntialias = true, Shader = sh })
                {
                    if (radius > 0.5f)
                        using (var path = SquirclePath(lr, radius))
                            c.DrawPath(path, paint);
                    else
                        c.DrawRect(lr, paint);
                }
            });
        }

        public static void DrawCheckBadge(Graphics g, RectangleF badge, Color fill, Color edge, float edgeW, Color check, float checkW, bool drawEdge)
        {
            if (badge.Width <= 0f || badge.Height <= 0f) return;
            float pad = Math.Max(2f, edgeW + 1f);
            var outer = new RectangleF((float)Math.Floor(badge.X - pad), (float)Math.Floor(badge.Y - pad), badge.Width + pad * 2f, badge.Height + pad * 2f);
            float ox = outer.X, oy = outer.Y;
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var lr = new SKRect(badge.Left - ox, badge.Top - oy, badge.Right - ox, badge.Bottom - oy);
                using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(fill) })
                    c.DrawOval(lr, fp);
                if (drawEdge && edge.A > 0)
                    using (var ep = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = edgeW, Color = ToSK(edge) })
                        c.DrawOval(lr, ep);
                float x = lr.Left + lr.Width * 0.29f, y = lr.Top + lr.Height * 0.52f;
                using (var cp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = checkW, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Color = ToSK(check) })
                using (var cb = new SKPathBuilder())
                {
                    cb.MoveTo(x, y);
                    cb.LineTo(x + lr.Width * 0.16f, y + lr.Height * 0.17f);
                    cb.LineTo(x + lr.Width * 0.44f, y - lr.Height * 0.20f);
                    using (var path = cb.Detach()) c.DrawPath(path, cp);
                }
            });
        }

        public static void DrawPlaceDots(Graphics g, RectangleF active, bool upright, float s, Color dotColor)
        {
            float cy = active.Y + (upright ? active.Width * 0.9f : active.Height / 2f);
            float cx = active.X + active.Width / 2f;
            float d = (upright ? 2.1f : 2.6f) * s;
            float gap = (upright ? 2.3f : 3.4f) * s;
            var outer = new RectangleF((float)Math.Floor(cx - gap - d), (float)Math.Floor(cy - d), (gap + d) * 2f + 2f, d * 2f + 2f);
            float ox = outer.X, oy = outer.Y;
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var p = new SKPaint { IsAntialias = true, Color = ToSK(dotColor) })
                {
                    c.DrawCircle(cx - gap - ox, cy - oy, d * 0.5f, p);
                    c.DrawCircle(cx + gap - ox, cy - oy, d * 0.5f, p);
                }
            });
        }

        public static void DrawGripDots(Graphics g, float cx, float cy, float s, Color dotColor)
        {
            float d = 3f * s, rx = 3f * s + d, ry = 5f * s + d;
            var outer = new RectangleF((float)Math.Floor(cx - rx - 1f), (float)Math.Floor(cy - ry - 1f), rx * 2f + 2f, ry * 2f + 2f);
            float ox = outer.X, oy = outer.Y;
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var p = new SKPaint { IsAntialias = true, Color = ToSK(dotColor) })
                    for (int x = -1; x <= 1; x += 2)
                        for (int y = -1; y <= 1; y++)
                            c.DrawCircle(cx + x * 3f * s - ox, cy + y * 5f * s - oy, d * 0.5f, p);
            });
        }

        public static void DrawPixelSprite(Graphics g, string[] rows, int x, int y, int unit, Color primary, Color secondary = default)
        {
            if (rows == null || rows.Length == 0 || unit <= 0) return;
            int cols = rows[0].Length;
            var outer = new RectangleF(x, y, cols * unit, rows.Length * unit);
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var p1 = new SKPaint { IsAntialias = false, Color = ToSK(primary) })
                using (var p2 = new SKPaint { IsAntialias = false, Color = ToSK(secondary) })
                {
                    for (int r = 0; r < rows.Length; r++)
                        for (int col = 0; col < rows[r].Length; col++)
                        {
                            char ch = rows[r][col];
                            if (ch == '.') continue;
                            c.DrawRect(col * unit, r * unit, unit, unit, ch == '#' ? p1 : p2);
                        }
                }
            });
        }

        public static void DrawSpeechBubble(Graphics g, RectangleF bodyRect, float radius, Color back, Color rim, float strokeW, float tailRoot, float tailAt, float tailHalf, float joinY, float endY, float pxScale)
        {
            float pad = Math.Max(2f, strokeW + 1f);
            float minX = Math.Min(bodyRect.Left, tailAt - tailHalf);
            float maxX = Math.Max(bodyRect.Right, tailAt + tailHalf);
            float maxY = Math.Max(bodyRect.Bottom, endY);
            var outer = new RectangleF((float)Math.Floor(minX - pad), (float)Math.Floor(bodyRect.Top - pad), (maxX - minX) + pad * 2f, (maxY - bodyRect.Top) + pad * 2f);
            float ox = outer.X, oy = outer.Y;
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var br = new SKRect(bodyRect.Left - ox, bodyRect.Top - oy, bodyRect.Right - ox, bodyRect.Bottom - oy);
                if (back.A > 0) FillSquircle(c, br, radius, back);
                StrokeSquircle(c, br, radius, rim, strokeW);
                if (tailRoot >= 0f && tailAt >= 0f)
                {
                    float inset = strokeW * 0.85f;
                    using (var nb = new SKPathBuilder())
                    {
                        nb.MoveTo(tailRoot - tailHalf + inset - ox, joinY - 3f * pxScale - oy);
                        nb.CubicTo(tailRoot - 3f * pxScale - ox, joinY + 1f * pxScale - oy, tailAt - 3f * pxScale - ox, endY - 1f * pxScale - oy, tailAt - ox, endY - oy);
                        nb.CubicTo(tailAt + 3f * pxScale - ox, endY - 1f * pxScale - oy, tailRoot + 3f * pxScale - ox, joinY + 1f * pxScale - oy, tailRoot + tailHalf - inset - ox, joinY - 3f * pxScale - oy);
                        nb.Close();
                        using (var notch = nb.Detach())
                        using (var bp = new SKPaint { IsAntialias = true, Color = ToSK(back) })
                            c.DrawPath(notch, bp);
                    }
                    using (var lb = new SKPathBuilder())
                    {
                        lb.MoveTo(tailRoot - tailHalf + inset * 0.5f - ox, joinY - oy);
                        lb.CubicTo(tailRoot - 3f * pxScale - ox, joinY + 1.5f * pxScale - oy, tailAt - 3f * pxScale - ox, endY - 1f * pxScale - oy, tailAt - ox, endY - oy);
                        lb.CubicTo(tailAt + 3f * pxScale - ox, endY - 1f * pxScale - oy, tailRoot + 3f * pxScale - ox, joinY + 1.5f * pxScale - oy, tailRoot + tailHalf - inset * 0.5f - ox, joinY - oy);
                        using (var leg = lb.Detach())
                        using (var lp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = strokeW, StrokeCap = SKStrokeCap.Round, Color = ToSK(rim) })
                            c.DrawPath(leg, lp);
                    }
                }
            });
        }

        public static void DrawCheckerboard(Graphics g, RectangleF rect, int sq, Color c1, Color c2)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            sq = Math.Max(4, sq);
            int key = c1.ToArgb() ^ (c2.ToArgb() * 397) ^ sq;
            if (checkerTile == null || checkerTileKey != key)
            {
                if (checkerTile != null) checkerTile.Dispose();
                int sz = sq * 2;
                checkerTile = new SKBitmap(sz, sz, SKColorType.Bgra8888, SKAlphaType.Premul);
                using (var tc = new SKCanvas(checkerTile))
                using (var p1 = new SKPaint { Color = ToSK(c1) })
                using (var p2 = new SKPaint { Color = ToSK(c2) })
                {
                    tc.DrawRect(0, 0, sq, sq, p1);
                    tc.DrawRect(sq, sq, sq, sq, p1);
                    tc.DrawRect(sq, 0, sq, sq, p2);
                    tc.DrawRect(0, sq, sq, sq, p2);
                }
                checkerTileKey = key;
            }
            RenderVector(g, rect, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var sh = SKShader.CreateBitmap(checkerTile, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat))
                using (var p = new SKPaint { Shader = sh })
                    c.DrawRect(0, 0, w, h, p);
            });
        }

        public static void DrawDimCutout(Graphics g, RectangleF outer, RectangleF hole, Color dimColor)
        {
            if (outer.Width <= 0f || outer.Height <= 0f) return;
            RenderVector(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var localHole = new SKRect(hole.Left - outer.Left, hole.Top - outer.Top, hole.Right - outer.Left, hole.Bottom - outer.Top);
                c.Save();
                c.ClipRect(localHole, SKClipOperation.Difference, antialias: false);
                using (var p = new SKPaint { Color = ToSK(dimColor) })
                    c.DrawRect(0, 0, w, h, p);
                c.Restore();
            });
        }

        public static void DrawFrameBackdrop(Bitmap dst, Bitmap src, float pad, float radius, Color c1, Color c2, Color c3, Color rim)
        {
            if (dst == null || src == null) return;
            int w = dst.Width, h = dst.Height;
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var surface = SKSurface.Create(info))
            {
                var c = surface.Canvas;
                var full = new SKRect(0, 0, w, h);
                float rad = (float)(40.0 * Math.PI / 180.0);
                var p1 = new SKPoint((float)(Math.Cos(rad) * w), (float)(Math.Sin(rad) * h));
                using (var sh = SKShader.CreateLinearGradient(new SKPoint(0, 0), p1, new[] { ToSK(c1), ToSK(c2), ToSK(c3) }, new[] { 0f, 0.52f, 1f }, SKShaderTileMode.Clamp))
                using (var bgP = new SKPaint { IsAntialias = true, Shader = sh })
                    c.DrawRect(full, bgP);

                var imgRect = new SKRect(pad, pad, pad + src.Width, pad + src.Height);
                float shY = pad * 0.14f;
                int[] alphas = { 4, 8, 13, 19, 26 };
                float[] spreads = { 1.0f, 0.72f, 0.48f, 0.28f, 0.14f };
                float maxSpread = Math.Max(10f, pad * 0.45f);
                for (int i = 0; i < alphas.Length; i++)
                {
                    float sp = maxSpread * spreads[i];
                    var sr = new SKRect(imgRect.Left - sp * 0.6f, imgRect.Top + shY - sp * 0.35f, imgRect.Right + sp * 0.6f, imgRect.Bottom + shY + sp * 0.9f);
                    FillSquircle(c, sr, radius + sp * 0.35f, Color.FromArgb(alphas[i], 0, 0, 0));
                }

                using (var skImg = ToSKImage(src))
                using (var clipPath = SquirclePath(imgRect, radius))
                {
                    if (skImg != null)
                    {
                        c.Save();
                        c.ClipPath(clipPath, antialias: true);
                        using (var imgP = new SKPaint { IsAntialias = true })
                            c.DrawImage(skImg, imgRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), imgP);
                        c.Restore();
                    }
                    using (var rimP = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, Color = ToSK(rim) })
                        c.DrawPath(clipPath, rimP);
                }
                CopySurfaceToBitmap(surface, dst, w, h);
            }
        }

        public static void DrawRedactStepBadge(Graphics g, RectangleF r, Color fill, Color textColor, string label, float fontSize)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            float pad = 2f;
            var outer = new RectangleF(r.X - pad, r.Y - pad, r.Width + pad * 2f, r.Height + pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var lr = new SKRect(pad, pad, pad + r.Width, pad + r.Height);
                using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(fill) })
                    c.DrawOval(lr, fp);
                using (var font = new SKFont(InterTypeface(bold: true), Math.Max(8f, fontSize)))
                using (var tp = new SKPaint { IsAntialias = true, Color = ToSK(textColor) })
                {
                    var fm = font.Metrics;
                    float cy = lr.MidY - (fm.Ascent + fm.Descent) * 0.5f;
                    c.DrawText(label, lr.MidX, cy, SKTextAlign.Center, font, tp);
                }
            });
        }

        public static void DrawPathFillStroke(Graphics g, GraphicsPath path, Color fill, Color stroke, float strokeWidth)
        {
            if (path == null || path.PointCount == 0) return;
            var b = path.GetBounds();
            if (b.Width <= 0f && b.Height <= 0f) return;
            float pad = Math.Max(2f, strokeWidth + 1f);
            var outer = new RectangleF(b.X - pad, b.Y - pad, b.Width + pad * 2f, b.Height + pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var sk = ToSKPath(path, -outer.X, -outer.Y))
                {
                    if (fill.A > 0)
                        using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(fill) })
                            c.DrawPath(sk, fp);
                    if (stroke.A > 0 && strokeWidth > 0f)
                        using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = strokeWidth, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Color = ToSK(stroke) })
                            c.DrawPath(sk, sp);
                }
            });
        }

        public static void DrawLinearStrokePath(Graphics g, GraphicsPath path, PointF p0, PointF p1, Color[] colors, float[] positions, float width)
        {
            if (path == null || path.PointCount == 0 || colors == null || colors.Length < 2) return;
            var b = path.GetBounds();
            if (b.Width <= 0f && b.Height <= 0f) return;
            bool halfOffset = g.PixelOffsetMode != PixelOffsetMode.Half && g.PixelOffsetMode != PixelOffsetMode.HighQuality;
            float pad = Math.Max(2f, width + 1.5f);
            var outer = new RectangleF(b.X - pad, b.Y - pad, b.Width + pad * 2f, b.Height + pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                if (halfOffset) c.Translate(0.5f, 0.5f);
                var skCols = new SKColor[colors.Length];
                for (int i = 0; i < colors.Length; i++) skCols[i] = ToSK(colors[i]);
                var sp0 = new SKPoint(p0.X - outer.X, p0.Y - outer.Y);
                var sp1 = new SKPoint(p1.X - outer.X, p1.Y - outer.Y);
                if (Math.Abs(sp1.X - sp0.X) < 0.01f && Math.Abs(sp1.Y - sp0.Y) < 0.01f) sp1.Y += 1f;
                using (var sk = ToSKPath(path, -outer.X, -outer.Y))
                using (var sh = SKShader.CreateLinearGradient(sp0, sp1, skCols, positions, SKShaderTileMode.Clamp))
                using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Shader = sh })
                    c.DrawPath(sk, sp);
            });
        }

        public static void DrawLinearLine(Graphics g, PointF a, PointF b, PointF g0, PointF g1, Color[] colors, float[] positions, float width)
        {
            if (colors == null || colors.Length < 2) return;
            float minX = Math.Min(a.X, b.X), minY = Math.Min(a.Y, b.Y);
            float maxX = Math.Max(a.X, b.X), maxY = Math.Max(a.Y, b.Y);
            float pad = Math.Max(2f, width + 1f);
            var outer = new RectangleF(minX - pad, minY - pad, (maxX - minX) + pad * 2f, (maxY - minY) + pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var skCols = new SKColor[colors.Length];
                for (int i = 0; i < colors.Length; i++) skCols[i] = ToSK(colors[i]);
                var sp0 = new SKPoint(g0.X - outer.X, g0.Y - outer.Y);
                var sp1 = new SKPoint(g1.X - outer.X, g1.Y - outer.Y);
                if (Math.Abs(sp1.X - sp0.X) < 0.01f && Math.Abs(sp1.Y - sp0.Y) < 0.01f) sp1.X += 1f;
                using (var sh = SKShader.CreateLinearGradient(sp0, sp1, skCols, positions, SKShaderTileMode.Clamp))
                using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeCap = SKStrokeCap.Round, Shader = sh })
                    c.DrawLine(a.X - outer.X, a.Y - outer.Y, b.X - outer.X, b.Y - outer.Y, sp);
            });
        }

        public static void DrawSquircleSplit(Graphics g, RectangleF r, float radius, float splitX, Color left, Color right)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            if (splitX <= r.X + 0.05f) { DrawPlateBox(g, r, radius, right); return; }
            if (splitX >= r.Right - 0.05f) { DrawPlateBox(g, r, radius, left); return; }
            float pad = 1f;
            var outer = new RectangleF(r.X - pad, r.Y - pad, r.Width + pad * 2f, r.Height + pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var lr = new SKRect(pad, pad, pad + r.Width, pad + r.Height);
                float sx = pad + (splitX - r.X);
                using (var path = SquirclePath(lr, radius))
                {
                    c.Save();
                    c.ClipPath(path, antialias: true);
                    if (left.A > 0)
                        using (var lp = new SKPaint { Color = ToSK(left) })
                            c.DrawRect(lr.Left - 1f, lr.Top - 1f, sx - lr.Left + 1f, lr.Height + 2f, lp);
                    if (right.A > 0)
                        using (var rp = new SKPaint { Color = ToSK(right) })
                            c.DrawRect(sx, lr.Top - 1f, lr.Right - sx + 1f, lr.Height + 2f, rp);
                    c.Restore();
                }
            });
        }

        public static void DrawModuleCard(Graphics g, RectangleF r, float radius, Color fill, bool isDark, Color highlight, Color lip, bool tactile, Color inkEdge, float alpha)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            float pad = 2f;
            var outer = new RectangleF(r.X - pad, r.Y - pad, r.Width + pad * 2f, r.Height + pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var lr = new SKRect(pad, pad, pad + r.Width, pad + r.Height);
                using (var path = SquirclePath(lr, radius))
                {
                    if (!isDark)
                    {
                        using (var fp = new SKPaint { IsAntialias = true, Color = ToSK(Ink.A(fill, alpha)) })
                            c.DrawPath(path, fp);
                        if (tactile)
                            using (var ep = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.1f, Color = ToSK(Ink.A(inkEdge, 0.72f * alpha)) })
                                c.DrawPath(path, ep);
                        return;
                    }
                    var cTop = ToSK(Ink.A(Ink.Over(highlight, fill), alpha));
                    var cBot = ToSK(Ink.A(fill, alpha));
                    using (var sh = SKShader.CreateLinearGradient(new SKPoint(lr.Left, lr.Top), new SKPoint(lr.Left, lr.Bottom), new[] { cTop, cBot }, new[] { 0f, 0.45f }, SKShaderTileMode.Clamp))
                    using (var gp = new SKPaint { IsAntialias = true, Shader = sh })
                        c.DrawPath(path, gp);
                    if (tactile)
                        using (var ep = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.1f, Color = ToSK(Ink.A(inkEdge, 0.58f * alpha)) })
                            c.DrawPath(path, ep);
                    if (lip.A > 0)
                    {
                        float e = Ink.CornerExtent(Math.Min(radius, Math.Min(r.Width, r.Height) / 2f));
                        float lw = r.Width - 2f * e;
                        if (lw >= 8f)
                        {
                            var lipEdge = ToSK(Color.FromArgb(0, lip));
                            var lipMid = ToSK(Ink.A(lip, alpha));
                            var lipRect = new SKRect(lr.Left + e, lr.Bottom - 1.4f, lr.Left + e + lw, lr.Bottom - 0.5f);
                            using (var lsh = SKShader.CreateLinearGradient(new SKPoint(lipRect.Left, 0), new SKPoint(lipRect.Right, 0), new[] { lipEdge, lipMid, lipMid, lipEdge }, new[] { 0f, 0.3f, 0.7f, 1f }, SKShaderTileMode.Clamp))
                            using (var lpp = new SKPaint { IsAntialias = true, Shader = lsh })
                                c.DrawRect(lipRect, lpp);
                        }
                    }
                }
            });
        }

        public static void DrawOrbit(Graphics g, float cx, float cy, float r, float phase, Color color, float alpha)
        {
            float pad = r + 3f;
            var outer = new RectangleF(cx - pad, cy - pad, pad * 2f, pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var box = new SKRect(pad - r, pad - r, pad + r, pad + r);
                using (var tp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f, Color = ToSK(Ink.A(color, 0.22f * alpha)) })
                    c.DrawOval(box, tp);
                float start = phase * 360f - 90f;
                for (int i = 0; i < 6; i++)
                {
                    float a = (1f - i / 6f) * alpha;
                    using (var ap = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.2f, StrokeCap = SKStrokeCap.Round, Color = ToSK(Ink.A(color, a)) })
                    using (var ab = new SKPathBuilder())
                    {
                        ab.AddArc(box, start - i * 14f, 16f);
                        using (var path = ab.Detach()) c.DrawPath(path, ap);
                    }
                }
            });
        }

        public static void DrawCheckStroke(Graphics g, float cx, float cy, float s, Color color, float progress)
        {
            if (progress <= 0f) return;
            float pad = s * 0.65f + 2f;
            var outer = new RectangleF(cx - pad, cy - pad, pad * 2f, pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                float ax = pad - s * 0.42f, ay = pad + s * 0.02f;
                float bx = pad - s * 0.12f, by = pad + s * 0.32f;
                float dx = pad + s * 0.46f, dy = pad - s * 0.32f;
                float p1 = Ease.Clamp01(progress / 0.4f), p2 = Ease.Clamp01((progress - 0.4f) / 0.6f);
                using (var cp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, s * 0.16f), StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Color = ToSK(color) })
                using (var cb = new SKPathBuilder())
                {
                    if (p1 > 0f) { cb.MoveTo(ax, ay); cb.LineTo(Ease.Lerp(ax, bx, p1), Ease.Lerp(ay, by, p1)); }
                    if (p2 > 0f) { cb.MoveTo(bx, by); cb.LineTo(Ease.Lerp(bx, dx, p2), Ease.Lerp(by, dy, p2)); }
                    using (var path = cb.Detach()) if (!path.IsEmpty) c.DrawPath(path, cp);
                }
            });
        }

        public static void DrawCrossStroke(Graphics g, float cx, float cy, float s, Color color)
        {
            float pad = s * 0.55f + 2f;
            var outer = new RectangleF(cx - pad, cy - pad, pad * 2f, pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, s * 0.15f), StrokeCap = SKStrokeCap.Round, Color = ToSK(color) })
                {
                    float d = s * 0.36f;
                    c.DrawLine(pad - d, pad - d, pad + d, pad + d, p);
                    c.DrawLine(pad + d, pad - d, pad - d, pad + d, p);
                }
            });
        }

        public static void DrawBatteryBody(Graphics g, float x, float cy, float level, Color color, float alpha)
        {
            var outer = new RectangleF(x - 2f, cy - 9f, 34f, 18f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var body = new SKRect(2f, 2f, 30f, 16f);
                StrokeSquircle(c, body, 4f, Ink.A(color, 0.55f * alpha), 1.4f);
                FillSquircle(c, new SKRect(body.Right + 1.6f, 9f - 2.6f, body.Right + 3.8f, 9f + 2.6f), 1f, Ink.A(color, 0.55f * alpha));
                float fillW = Math.Max(2f, (body.Width - 5f) * Ease.Clamp01(level));
                FillSquircle(c, new SKRect(body.Left + 2.5f, body.Top + 2.5f, body.Left + 2.5f + fillW, body.Bottom - 2.5f), 2f, Ink.A(color, alpha));
            });
        }

        public static void DrawArcRing(Graphics g, RectangleF rect, Color trackColor, float trackW, Color arcColor, float arcW, float startDeg, float sweepDeg)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            float pad = Math.Max(trackW, arcW) + 2f;
            var outer = new RectangleF(rect.X - pad, rect.Y - pad, rect.Width + pad * 2f, rect.Height + pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var lr = new SKRect(pad, pad, pad + rect.Width, pad + rect.Height);
                if (trackColor.A > 0 && trackW > 0f)
                    using (var tp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = trackW, Color = ToSK(trackColor) })
                        c.DrawOval(lr, tp);
                if (arcColor.A > 0 && arcW > 0f && Math.Abs(sweepDeg) > 0.1f)
                    using (var ap = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = arcW, StrokeCap = SKStrokeCap.Round, Color = ToSK(arcColor) })
                    using (var ab = new SKPathBuilder())
                    {
                        ab.AddArc(lr, startDeg, sweepDeg);
                        using (var path = ab.Detach()) c.DrawPath(path, ap);
                    }
            });
        }

        static SKPaint ImagePaint(byte alpha)
        {
            var p = sharedImagePaint;
            if (p == null)
                sharedImagePaint = p = new SKPaint { IsAntialias = true };
            p.Color = new SKColor(255, 255, 255, alpha);
            return p;
        }

        static SKPath CachedSquircleClip(SKRect lr, float radius)
        {
            var map = squircleClipPaths;
            if (map == null) squircleClipPaths = map = new Dictionary<SquirclePathKey, SKPath>();
            var key = new SquirclePathKey((int)Math.Round(lr.Width * 100f), (int)Math.Round(lr.Height * 100f), (int)Math.Round(radius * 100f));
            SKPath path;
            if (!map.TryGetValue(key, out path))
            {
                if (map.Count >= 64)
                {
                    foreach (var p in map.Values) p.Dispose();
                    map.Clear();
                }
                path = SquirclePath(lr, radius);
                map[key] = path;
            }
            return path;
        }

        static SKImage CachedSKImage(Image img)
        {
            SKImage skImg;
            lock (squircleImagesLock)
            {
                if (squircleImages.TryGetValue(img, out skImg)) return skImg;
            }
            skImg = ToSKImage(img);
            if (skImg == null) return null;
            lock (squircleImagesLock)
            {
                SKImage existing;
                if (squircleImages.TryGetValue(img, out existing))
                {
                    skImg.Dispose();
                    return existing;
                }
                squircleImages.Add(img, skImg);
                return skImg;
            }
        }

        public static void DrawSquircleImage(Graphics g, Image img, RectangleF r, float radius, float alpha)
        {
            DrawSquircleImage(g, img, r, radius, alpha, true);
        }

        public static void DrawSquircleImage(Graphics g, Image img, RectangleF r, float radius, float alpha, bool cacheImage)
        {
            if (img == null || r.Width <= 0f || r.Height <= 0f || alpha <= 0.005f) return;
            SKImage skImg = cacheImage ? CachedSKImage(img) : ToSKImage(img);
            if (skImg == null) return;
            try
            {
                const float pad = 1f;
                var outer = new RectangleF(r.X - pad, r.Y - pad, r.Width + pad * 2f, r.Height + pad * 2f);
                byte a = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(alpha * 255f)));
                RenderLogical(g, outer, (ctx, w, h) =>
                {
                    var c = (SKCanvas)ctx;
                    var lr = new SKRect(pad, pad, pad + r.Width, pad + r.Height);
                    var clipPath = CachedSquircleClip(lr, radius);
                    c.Save();
                    c.ClipPath(clipPath, antialias: true);
                    c.DrawImage(skImg, lr, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), ImagePaint(a));
                    c.Restore();
                });
            }
            finally { if (!cacheImage) skImg.Dispose(); }
        }

        static SKImage ToSKImage(Image img)
        {
            if (img == null) return null;
            try
            {
                if (img.Width <= 0 || img.Height <= 0) return null;
            }
            catch (ArgumentException) { return null; }
            var bmp = img as Bitmap;
            bool own = false;
            if (bmp == null) { bmp = new Bitmap(img); own = true; }
            try
            {
                if (bmp.PixelFormat == PixelFormat.Format32bppPArgb || bmp.PixelFormat == PixelFormat.Format32bppArgb)
                    return CopyToSKImage(bmp, PixelFormat.Format32bppPArgb, SKAlphaType.Premul);
                if (bmp.PixelFormat == PixelFormat.Format32bppRgb)
                    return CopyToSKImage(bmp, PixelFormat.Format32bppRgb, SKAlphaType.Opaque);
                using (var copy = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppPArgb))
                {
                    using (var cg = Graphics.FromImage(copy)) cg.DrawImage(bmp, 0, 0, bmp.Width, bmp.Height);
                    return CopyToSKImage(copy, PixelFormat.Format32bppPArgb, SKAlphaType.Premul);
                }
            }
            catch (ArgumentException) { return null; }
            finally { if (own) bmp.Dispose(); }
        }

        static SKImage CopyToSKImage(Bitmap bmp, PixelFormat lockFormat, SKAlphaType alphaType)
        {
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, lockFormat);
            try
            {
                var info = new SKImageInfo(bmp.Width, bmp.Height, SKColorType.Bgra8888, alphaType);
                using (var pix = new SKPixmap(info, data.Scan0, data.Stride))
                    return SKImage.FromPixelCopy(pix);
            }
            finally { bmp.UnlockBits(data); }
        }

        static SKPath ToSKPath(GraphicsPath path, float offsetX, float offsetY)
        {
            var pts = path.PathPoints;
            var types = path.PathTypes;
            using (var pb = new SKPathBuilder())
            {
                for (int i = 0; i < pts.Length; i++)
                {
                    byte t = types[i];
                    byte kind = (byte)(t & 0x07);
                    bool close = (t & 0x80) != 0;
                    if (kind == 0)
                        pb.MoveTo(pts[i].X + offsetX, pts[i].Y + offsetY);
                    else if (kind == 1)
                        pb.LineTo(pts[i].X + offsetX, pts[i].Y + offsetY);
                    else if (kind == 3 && i + 2 < pts.Length)
                    {
                        pb.CubicTo(
                            pts[i].X + offsetX, pts[i].Y + offsetY,
                            pts[i + 1].X + offsetX, pts[i + 1].Y + offsetY,
                            pts[i + 2].X + offsetX, pts[i + 2].Y + offsetY);
                        close = (types[i + 2] & 0x80) != 0;
                        i += 2;
                    }
                    if (close) pb.Close();
                }
                return pb.Detach();
            }
        }

        public static SKColor ToSK(Color c) { return new SKColor(c.R, c.G, c.B, c.A); }

        public static SKPath SquirclePath(SKRect r, float radius)
        {
            var builder = sharedPathBuilder;
            if (builder == null) sharedPathBuilder = builder = new SKPathBuilder();
            else builder.Reset();
            float budget = Math.Min(r.Width, r.Height) * 0.5f;
            float rad = Math.Max(0f, Math.Min(radius, budget));
            if (rad <= 0.5f) { builder.AddRect(r); return builder.Detach(); }
            // Matches Ink.AddRound (figma-squircle smoothing = 0.6)
            float s = Ink.Smoothing, len = (1f + s) * rad;
            if (len > budget) { s = Math.Max(0f, budget / rad - 1f); len = Math.Max(rad, budget); }
            float arcMeasure = 90f * (1f - s);
            float arc = (float)(Math.Sin(arcMeasure * 0.5 * Math.PI / 180.0) * rad * Math.Sqrt(2));
            float alpha = (90f - arcMeasure) * 0.5f;
            float p34 = rad * (float)Math.Tan(alpha * 0.5 * Math.PI / 180.0);
            float beta = 45f * s;
            float c = p34 * (float)Math.Cos(beta * Math.PI / 180.0);
            float d = c * (float)Math.Tan(beta * Math.PI / 180.0);
            float b = Math.Max(0f, (len - arc - c - d) / 3f);
            float a = 2f * b;

            AddSquircleCorner(builder, rad, len, a, b, c, d, arc, alpha, r.Right, r.Top, 0, true);
            AddSquircleCorner(builder, rad, len, a, b, c, d, arc, alpha, r.Right, r.Bottom, 1, false);
            AddSquircleCorner(builder, rad, len, a, b, c, d, arc, alpha, r.Left, r.Bottom, 2, false);
            AddSquircleCorner(builder, rad, len, a, b, c, d, arc, alpha, r.Left, r.Top, 3, false);
            builder.Close();
            return builder.Detach();
        }

        static void AddSquircleCorner(SKPathBuilder path, float r, float p, float a, float b, float c, float d, float arc, float alpha, float cx, float cy, int q, bool moveFirst)
        {
            float ux = q == 0 ? 1 : q == 2 ? -1 : 0, uy = q == 1 ? 1 : q == 3 ? -1 : 0;
            float vx = -uy, vy = ux;
            float sx = cx - ux * p, sy = cy - uy * p;
            if (moveFirst) path.MoveTo(sx, sy); else path.LineTo(sx, sy);
            float ex = cx - ux * (d + arc) + vx * d, ey = cy - uy * (d + arc) + vy * d;
            if (a + b + c > 0.01f)
                path.CubicTo(sx + ux * a, sy + uy * a, sx + ux * (a + b), sy + uy * (a + b), ex, ey);
            float ox = cx - ux * r + vx * r, oy = cy - uy * r + vy * r;
            path.ArcTo(new SKRect(ox - r, oy - r, ox + r, oy + r), 270f + 90f * q + alpha, 90f - 2f * alpha, false);
            float ax = cx - ux * d + vx * (d + arc), ay = cy - uy * d + vy * (d + arc);
            float px = cx + vx * p, py = cy + vy * p;
            if (a + b + c > 0.01f)
                path.CubicTo(ax + ux * d + vx * c, ay + uy * d + vy * c, ax + ux * d + vx * (b + c), ay + uy * d + vy * (b + c), px, py);
        }

        static float PixelSize(Font f)
        {
            if (f == null) return 13f;
            return f.Unit == GraphicsUnit.Point ? f.Size * (96f / 72f) : f.Size;
        }

        static void DrawEllipsisText(SKCanvas c, string text, SKRect bounds, SKFont font, SKPaint paint, SKTextAlign align)
        {
            if (string.IsNullOrEmpty(text) || bounds.Width <= 2f) return;
            string shown = text;
            if (font.MeasureText(shown) > bounds.Width)
            {
                const string dots = "…";
                float dotsW = font.MeasureText(dots);
                float avail = Math.Max(0f, bounds.Width - dotsW);
                int lo = 0, hi = shown.Length;
                while (lo < hi)
                {
                    int mid = (lo + hi + 1) / 2;
                    if (font.MeasureText(shown.Substring(0, mid)) <= avail) lo = mid;
                    else hi = mid - 1;
                }
                shown = lo > 0 ? shown.Substring(0, lo) + dots : dots;
            }
            var fm = font.Metrics;
            float cy = bounds.MidY - (fm.Ascent + fm.Descent) * 0.5f;
            float x = align == SKTextAlign.Center ? bounds.MidX : align == SKTextAlign.Right ? bounds.Right : bounds.Left;
            c.DrawText(shown, x, cy, align, font, paint);
        }

        public static void DrawLoupe(Graphics g, int width, int height, Bitmap view, Color sampledColor, string hexText, Font font,
            int pad, int grab, int zoom, Color bg, Color line, Color text, Color outerReticle, Color innerReticle)
        {
            if (width <= 0 || height <= 0) return;
            RenderVector(g, new RectangleF(0, 0, width, height), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                c.Clear(ToSK(bg));
                if (view == null) return;
                int side = grab * zoom;
                var viewRect = new SKRect(pad, pad, pad + side, pad + side);
                using (var skView = ToSKImage(view))
                {
                    if (skView != null)
                        c.DrawImage(skView, viewRect, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
                }

                // Dual-stroke reticle stays visible over arbitrary screen pixels
                int mid = pad + (grab / 2) * zoom;
                using (var outerP = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = ToSK(outerReticle) })
                    c.DrawRect(new SKRect(mid - 0.5f, mid - 0.5f, mid + zoom + 0.5f, mid + zoom + 0.5f), outerP);
                using (var innerP = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, Color = ToSK(innerReticle) })
                    c.DrawRect(new SKRect(mid + 0.25f, mid + 0.25f, mid + zoom - 0.25f, mid + zoom - 0.25f), innerP);

                var swatchRect = new SKRect(pad, pad + side + 7, pad + 14, pad + side + 21);
                using (var swFill = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill, Color = ToSK(sampledColor) })
                    c.DrawRect(swatchRect, swFill);
                using (var swEdge = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = ToSK(line) })
                    c.DrawRect(new SKRect(swatchRect.Left + 0.5f, swatchRect.Top + 0.5f, swatchRect.Right - 0.5f, swatchRect.Bottom - 0.5f), swEdge);

                using (var skFont = new SKFont(TypefaceFor(font), Math.Max(8f, PixelSize(font))))
                using (var tp = new SKPaint { IsAntialias = true, Color = ToSK(text) })
                    DrawEllipsisText(c, hexText, new SKRect(pad + 20, pad + side + 5, width - pad, pad + side + 24), skFont, tp, SKTextAlign.Left);

                using (var borderP = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = ToSK(line) })
                    c.DrawRect(new SKRect(0.5f, 0.5f, width - 0.5f, height - 0.5f), borderP);
            });
        }

        public static Bitmap CreateSwatchDotBitmap(Color fill, Color border, int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var surface = SKSurface.Create(info))
            {
                var c = surface.Canvas;
                c.Clear(SKColors.Transparent);
                var r = new SKRect(1f, 1f, size - 1f, size - 1f);
                using (var fp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = ToSK(fill) })
                    c.DrawOval(r, fp);
                using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = ToSK(border) })
                    c.DrawOval(r, sp);
                CopySurfaceToBitmap(surface, bmp, size, size);
            }
            return bmp;
        }

        public static void DrawListRow(Graphics g, Rectangle bounds, bool selected, bool current, string markGlyph,
            string primary, string secondary, Font rowFont, Font secondaryFont, bool centerOnly, bool alignSecondaryRight,
            Color rowBg, Color selectBg, Color textCol, Color subCol, Color selectTextCol, Color selectSubCol, Color outlineCol)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            RenderVector(g, bounds, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                c.Clear(ToSK(rowBg));
                if (selected)
                {
                    var pill = new SKRect(2f, 1f, w - 2f, h - 1f);
                    FillSquircle(c, pill, Math.Min(6f, pill.Height * 0.35f), selectBg);
                    if (outlineCol.A > 0)
                        StrokeSquircle(c, pill, Math.Min(6f, pill.Height * 0.35f), outlineCol, 1f);
                }

                Color fg = selected ? selectTextCol : textCol;
                Color sub = selected ? selectSubCol : subCol;
                using (var skRowFont = new SKFont(TypefaceFor(rowFont), Math.Max(8f, PixelSize(rowFont))))
                using (var rowPaint = new SKPaint { IsAntialias = true, Color = ToSK(fg) })
                {
                    if (centerOnly)
                    {
                        using (var subPaint = new SKPaint { IsAntialias = true, Color = ToSK(sub) })
                            DrawEllipsisText(c, primary, new SKRect(4f, 0f, w - 4f, h), skRowFont, subPaint, SKTextAlign.Center);
                        return;
                    }

                    int pad = Math.Max(4, h / 3);
                    float leftWidth = !string.IsNullOrEmpty(markGlyph) ? (alignSecondaryRight ? pad * 2f : h * 1.5f) : pad;
                    if (!string.IsNullOrEmpty(markGlyph))
                    {
                        if (current || !alignSecondaryRight)
                        {
                            var iconFontSrc = alignSecondaryRight ? rowFont : secondaryFont;
                            var iconColor = alignSecondaryRight ? fg : sub;
                            using (var skIconFont = new SKFont(TypefaceFor(iconFontSrc), Math.Max(8f, PixelSize(iconFontSrc))))
                            using (var iconPaint = new SKPaint { IsAntialias = true, Color = ToSK(iconColor) })
                                DrawEllipsisText(c, markGlyph, new SKRect(0f, 0f, leftWidth, h), skIconFont, iconPaint, SKTextAlign.Center);
                        }
                    }

                    if (!alignSecondaryRight || string.IsNullOrEmpty(secondary))
                    {
                        DrawEllipsisText(c, primary, new SKRect(leftWidth, 0f, Math.Max(leftWidth + 1f, w - pad * 0.5f), h),
                            skRowFont, rowPaint, SKTextAlign.Left);
                        return;
                    }

                    using (var skSecFont = new SKFont(TypefaceFor(secondaryFont), Math.Max(8f, PixelSize(secondaryFont))))
                    using (var secPaint = new SKPaint { IsAntialias = true, Color = ToSK(sub) })
                    {
                        float secWidth = Math.Min(w * 0.4f, skSecFont.MeasureText(secondary) + pad);
                        float primaryRight = Math.Max(leftWidth + 1f, w - secWidth - pad);
                        DrawEllipsisText(c, primary, new SKRect(leftWidth, 0f, primaryRight, h), skRowFont, rowPaint, SKTextAlign.Left);
                        DrawEllipsisText(c, secondary, new SKRect(w - secWidth - pad * 0.5f, 0f, w - pad * 0.5f, h),
                            skSecFont, secPaint, SKTextAlign.Right);
                    }
                }
            });
        }

        public static void DrawMenuBorder(Graphics g, int width, int height, Color border)
        {
            if (width <= 1 || height <= 1 || border.A == 0) return;
            RenderLogical(g, new RectangleF(0, 0, width, height), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var p = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = ToSK(border) })
                    c.DrawRect(new SKRect(0.5f, 0.5f, w - 0.5f, h - 0.5f), p);
            });
        }

        public static void DrawMenuItemBackground(Graphics g, RectangleF r, Color fill, Color border)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            float pad = 1f;
            var outer = new RectangleF(r.X - pad, r.Y - pad, r.Width + pad * 2f, r.Height + pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                var lr = new SKRect(pad, pad, pad + r.Width, pad + r.Height);
                FillSquircle(c, lr, 6f, fill);
                if (border.A > 0) StrokeSquircle(c, lr, 6f, border, 1f);
            });
        }

        public static void DrawMenuLeadingImage(Graphics g, int itemHeight, Image img)
        {
            if (img == null) return;
            var dst = new RectangleF(10f, (itemHeight - 16f) / 2f, 16f, 16f);
            RenderLogical(g, dst, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var skImg = ToSKImage(img))
                using (var p = new SKPaint { IsAntialias = true })
                {
                    if (skImg != null)
                        c.DrawImage(skImg, new SKRect(0f, 0f, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
                }
            });
        }

        public static void DrawMenuLeadingGlyph(Graphics g, int itemHeight, char glyph, string iconFamily, Color color)
        {
            var bounds = new RectangleF(4f, 0f, 28f, itemHeight);
            RenderLogical(g, bounds, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                SKTypeface tf = null;
                string fam = string.IsNullOrEmpty(iconFamily) ? "Segoe Fluent Icons" : iconFamily;
                lock (typefaceLock)
                {
                    string key = fam + "|0";
                    if (!typefaces.TryGetValue(key, out tf))
                    {
                        tf = SKTypeface.FromFamilyName(fam, SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
                            ?? SKTypeface.Default;
                        typefaces[key] = tf;
                    }
                }
                using (var skFont = new SKFont(tf, 16f))
                using (var p = new SKPaint { IsAntialias = true, Color = ToSK(color) })
                {
                    var fm = skFont.Metrics;
                    float cy = h * 0.5f - (fm.Ascent + fm.Descent) * 0.5f;
                    c.DrawText(glyph.ToString(), w * 0.5f, cy, SKTextAlign.Center, skFont, p);
                }
            });
        }

        public static Bitmap RenderQrBitmap(bool[,] dark, int px, Color lightColor, Color darkColor)
        {
            int n = dark.GetLength(0), side = (n + 8) * px;
            var bmp = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
            var info = new SKImageInfo(side, side, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var surface = SKSurface.Create(info))
            {
                var c = surface.Canvas;
                c.Clear(ToSK(lightColor));
                using (var p = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill, Color = ToSK(darkColor) })
                {
                    for (int y = 0; y < n; y++)
                        for (int x = 0; x < n; x++)
                            if (dark[y, x])
                                c.DrawRect((x + 4) * px, (y + 4) * px, px, px, p);
                }
                CopySurfaceToBitmap(surface, bmp, side, side);
            }
            return bmp;
        }

        public static void DrawQrControl(Graphics g, int width, int height, Bitmap image, Color quietBg, Color border)
        {
            if (width <= 0 || height <= 0) return;
            RenderVector(g, new RectangleF(0, 0, width, height), (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                c.Clear(ToSK(quietBg));
                if (image != null)
                {
                    int scale = Math.Max(1, Math.Min(w, h) / image.Width);
                    int side = image.Width * scale, x = (w - side) / 2, y = (h - side) / 2;
                    using (var skImg = ToSKImage(image))
                    {
                        if (skImg != null)
                            c.DrawImage(skImg, new SKRect(x, y, x + side, y + side), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
                    }
                }
                if (border.A > 0)
                    using (var bp = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = ToSK(border) })
                        c.DrawRect(new SKRect(0.5f, 0.5f, w - 0.5f, h - 0.5f), bp);
            });
        }

        public static Bitmap BakeMusicBackdrop(Bitmap src, int pw, int ph, Color tone, Color wash)
        {
            var baked = new Bitmap(pw, ph, PixelFormat.Format32bppPArgb);
            var info = new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var surface = SKSurface.Create(info))
            using (var skSrc = ToSKImage(src))
            {
                var c = surface.Canvas;
                c.Clear(SKColors.Transparent);
                if (skSrc != null)
                {
                    float blurRadius = Math.Min(28f, Math.Max(6f, Math.Max(pw, ph) * 0.14f));
                    using (var blur = SKImageFilter.CreateBlur(blurRadius, blurRadius, SKShaderTileMode.Clamp))
                    using (var bp = new SKPaint { IsAntialias = true, Color = new SKColor(255, 255, 255, 140), ImageFilter = blur })
                    {
                        float bleed = Math.Max(8f, blurRadius * 0.5f);
                        c.DrawImage(skSrc, new SKRect(-bleed, -bleed, pw + bleed, ph + bleed),
                            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), bp);
                    }
                }
                if (wash.A > 0)
                {
                    using (var wb = new SKPaint { Color = ToSK(Color.FromArgb(56, wash)) })
                        c.DrawRect(0, 0, pw, ph, wb);
                }
                using (var sh = SKShader.CreateLinearGradient(new SKPoint(0, -1f), new SKPoint(0, ph + 1f),
                    new[] { ToSK(Ink.A(tone, 0.2f)), ToSK(Ink.A(tone, 0.92f)) }, new[] { 0f, 1f }, SKShaderTileMode.Clamp))
                using (var gp = new SKPaint { Shader = sh })
                    c.DrawRect(0, 0, pw, ph, gp);
                CopySurfaceToBitmap(surface, baked, pw, ph);
            }
            return baked;
        }

        public static Bitmap CreateVinylDiscBitmap(int px, float r, float scale, Color body, Color grooveMajor, Color grooveMinor, Color sheen, Color rim)
        {
            var disc = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
            var info = new SKImageInfo(px, px, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var surface = SKSurface.Create(info))
            {
                var canvas = surface.Canvas;
                canvas.Clear(SKColors.Transparent);
                canvas.Scale(scale, scale);
                float c = r + 1f / scale;
                var full = new SKRect(c - r, c - r, c + r, c + r);
                using (var bp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = ToSK(body) })
                    canvas.DrawOval(full, bp);
                using (var gp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.8f })
                {
                    for (float gr = r * 0.44f; gr < r * 0.97f; gr += 2.6f)
                    {
                        gp.Color = ToSK(gr % 7.8f < 2.6f ? grooveMajor : grooveMinor);
                        canvas.DrawOval(new SKRect(c - gr, c - gr, c + gr, c + gr), gp);
                    }
                }
                using (var sp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = ToSK(sheen) })
                {
                    canvas.DrawArc(full, -60f, 28f, true, sp);
                    canvas.DrawArc(full, 120f, 28f, true, sp);
                }
                using (var rp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = ToSK(rim) })
                    canvas.DrawOval(full, rp);
                CopySurfaceToBitmap(surface, disc, px, px);
            }
            return disc;
        }

        public static Bitmap CreateVinylLabelBitmap(Bitmap src, int px)
        {
            var label = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
            var info = new SKImageInfo(px, px, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var surface = SKSurface.Create(info))
            using (var skImg = ToSKImage(src))
            {
                var c = surface.Canvas;
                c.Clear(SKColors.Transparent);
                if (skImg != null)
                {
                    var rect = new SKRect(0, 0, px, px);
                    using (var clip = new SKPathBuilder())
                    {
                        clip.AddOval(rect);
                        using (var path = clip.Detach())
                        {
                            c.Save();
                            c.ClipPath(path, antialias: true);
                            using (var p = new SKPaint { IsAntialias = true })
                                c.DrawImage(skImg, rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
                            c.Restore();
                        }
                    }
                }
                CopySurfaceToBitmap(surface, label, px, px);
            }
            return label;
        }

        public static void DrawRotatedImage(Graphics g, Bitmap img, float cx, float cy, float radius, float angleDeg, float alpha)
        {
            if (img == null || radius <= 0f || alpha <= 0.005f) return;
            float pad = 2f;
            var outer = new RectangleF(cx - radius - pad, cy - radius - pad, (radius + pad) * 2f, (radius + pad) * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var skImg = ToSKImage(img))
                {
                    if (skImg == null) return;
                    c.Save();
                    c.Translate(w * 0.5f, h * 0.5f);
                    c.RotateDegrees(angleDeg);
                    using (var p = new SKPaint { IsAntialias = true, Color = new SKColor(255, 255, 255, (byte)Math.Max(0, Math.Min(255, (int)Math.Round(alpha * 255f)))) })
                        c.DrawImage(skImg, new SKRect(-radius, -radius, radius, radius), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
                    c.Restore();
                }
            });
        }

        public static void DrawBitmapAlpha(Graphics g, Bitmap img, RectangleF dst, float alpha)
        {
            if (img == null || dst.Width <= 0f || dst.Height <= 0f || alpha <= 0.005f) return;
            RenderLogical(g, dst, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var skImg = ToSKImage(img))
                using (var p = new SKPaint { IsAntialias = true, Color = new SKColor(255, 255, 255, (byte)Math.Max(0, Math.Min(255, (int)Math.Round(alpha * 255f)))) })
                {
                    if (skImg != null)
                        c.DrawImage(skImg, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
                }
            });
        }

        public static Bitmap CreateFadedBitmap(Bitmap src, float alpha)
        {
            var faded = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
            var info = new SKImageInfo(src.Width, src.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var surface = SKSurface.Create(info))
            using (var skSrc = ToSKImage(src))
            {
                var c = surface.Canvas;
                c.Clear(SKColors.Transparent);
                if (skSrc != null)
                {
                    byte a = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(alpha * 255f)));
                    using (var p = new SKPaint { Color = new SKColor(255, 255, 255, a) })
                        c.DrawImage(skSrc, new SKRect(0, 0, src.Width, src.Height), new SKSamplingOptions(SKFilterMode.Nearest), p);
                }
                CopySurfaceToBitmap(surface, faded, src.Width, src.Height);
            }
            return faded;
        }

        public static void DrawVerticalLight(Graphics g, float x, float y, float w, float h, Color topColor)
        {
            if (w <= 0f || h <= 0.1f || topColor.A == 0) return;
            RenderLogical(g, new RectangleF(x, y, w, h), (ctx, lw, lh) =>
            {
                var c = (SKCanvas)ctx;
                using (var sh = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, lh),
                    new[] { ToSK(topColor), new SKColor(topColor.R, topColor.G, topColor.B, 0) }, new[] { 0f, 1f }, SKShaderTileMode.Clamp))
                using (var p = new SKPaint { Shader = sh })
                    c.DrawRect(0, 0, lw, lh, p);
            });
        }

        public static void DrawGlassRim(Graphics g, GraphicsPath path, RectangleF bounds, bool solid, bool tactileSolid,
            Color tactileEdge, Color lightSolidEdge, Color rimTop, Color rimSide, Color rimLip, float topPos)
        {
            if (path == null || bounds.Width <= 0f || bounds.Height <= 0f) return;
            float pad = 2f;
            var outer = new RectangleF(bounds.X - pad, bounds.Y - pad, bounds.Width + pad * 2f, bounds.Height + pad * 2f);
            RenderLogical(g, outer, (ctx, w, h) =>
            {
                var c = (SKCanvas)ctx;
                using (var skPath = ToSKPath(path, -outer.X, -outer.Y))
                {
                    if (tactileSolid)
                    {
                        c.Save();
                        c.ClipPath(skPath, antialias: true);
                        using (var ep = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.6f, Color = ToSK(tactileEdge) })
                            c.DrawPath(skPath, ep);
                        c.Restore();
                        return;
                    }
                    if (solid && lightSolidEdge.A > 0)
                    {
                        using (var ep = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1f, Color = ToSK(lightSolidEdge) })
                            c.DrawPath(skPath, ep);
                        return;
                    }

                    float gy = bounds.Y - 1f - outer.Y;
                    float gh = bounds.Height + 2f;
                    var stops = new[] { 0f, Math.Max(0.05f, Math.Min(0.6f, topPos)), 0.72f, 1f };
                    var colors = new[] { ToSK(rimTop), ToSK(rimSide), ToSK(rimSide), ToSK(rimLip) };
                    using (var sh = SKShader.CreateLinearGradient(new SKPoint(0, gy), new SKPoint(0, gy + gh), colors, stops, SKShaderTileMode.Clamp))
                    using (var rp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = solid ? 1f : 2f, Shader = sh })
                    {
                        if (solid)
                        {
                            c.DrawPath(skPath, rp);
                            return;
                        }
                        c.Save();
                        c.ClipPath(skPath, antialias: true);
                        c.DrawPath(skPath, rp);
                        c.Restore();
                    }
                }
            });
        }

        public static void DrawArrivalSheen(Graphics g, GraphicsPath clip, float w, float h, Color tintColor, float peak, float sheenW, float x, float tiltDeg, bool stripOnly, PointF[] stripPoly)
        {
            if (w <= 0f || h <= 0f || sheenW <= 0f || peak <= 0f) return;
            RectangleF outer;
            if (stripOnly && stripPoly != null && stripPoly.Length >= 3)
            {
                float minX = stripPoly[0].X, maxX = minX, minY = stripPoly[0].Y, maxY = minY;
                for (int i = 1; i < stripPoly.Length; i++)
                {
                    if (stripPoly[i].X < minX) minX = stripPoly[i].X;
                    if (stripPoly[i].X > maxX) maxX = stripPoly[i].X;
                    if (stripPoly[i].Y < minY) minY = stripPoly[i].Y;
                    if (stripPoly[i].Y > maxY) maxY = stripPoly[i].Y;
                }
                float x0 = Math.Max(0f, (float)Math.Floor(minX - 2f));
                float y0 = Math.Max(0f, (float)Math.Floor(minY - 2f));
                float x1 = Math.Min(w, (float)Math.Ceiling(maxX + 2f));
                float y1 = Math.Min(h, (float)Math.Ceiling(maxY + 2f));
                if (x1 <= x0 || y1 <= y0) return;
                outer = new RectangleF(x0, y0, x1 - x0, y1 - y0);
            }
            else
            {
                double rad = tiltDeg * Math.PI / 180.0;
                float cos = (float)Math.Cos(rad), sin = (float)Math.Sin(rad);
                if (Math.Abs(cos) > 0.05f)
                {
                    float a0 = x, a1 = x + sheenW / cos;
                    float b0 = x - h * sin / cos, b1 = x + (sheenW - h * sin) / cos;
                    float bx0 = Math.Min(Math.Min(a0, a1), Math.Min(b0, b1)) - 2f;
                    float bx1 = Math.Max(Math.Max(a0, a1), Math.Max(b0, b1)) + 2f;
                    float x0 = Math.Max(0f, (float)Math.Floor(bx0));
                    float x1 = Math.Min(w, (float)Math.Ceiling(bx1));
                    if (x1 <= x0) return;
                    outer = new RectangleF(x0, 0f, x1 - x0, h);
                }
                else
                {
                    outer = new RectangleF(0f, 0f, w, h);
                }
            }
            float ox = outer.X, oy = outer.Y;
            RenderLogical(g, outer, (ctx, lw, lh) =>
            {
                var c = (SKCanvas)ctx;
                using (var skClip = clip != null ? ToSKPath(clip, -ox, -oy) : null)
                {
                    if (skClip != null)
                    {
                        c.Save();
                        c.ClipPath(skClip, antialias: true);
                    }
                    var matrix = SKMatrix.Concat(SKMatrix.CreateTranslation(x - ox, -oy), SKMatrix.CreateRotationDegrees(tiltDeg));
                    var c0 = new SKColor(tintColor.R, tintColor.G, tintColor.B, 0);
                    var c1 = new SKColor(tintColor.R, tintColor.G, tintColor.B, (byte)Math.Max(0, Math.Min(255, (int)Math.Round(peak * 255f))));
                    using (var sh = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(sheenW, 0),
                        new[] { c0, c1, c0 }, new[] { 0f, 0.5f, 1f }, SKShaderTileMode.Clamp, matrix))
                    using (var p = new SKPaint { IsAntialias = true, Shader = sh })
                    {
                        if (!stripOnly || stripPoly == null || stripPoly.Length < 3)
                            c.DrawRect(0, 0, lw, lh, p);
                        else
                        {
                            using (var pb = new SKPathBuilder())
                            {
                                pb.MoveTo(stripPoly[0].X - ox, stripPoly[0].Y - oy);
                                for (int i = 1; i < stripPoly.Length; i++) pb.LineTo(stripPoly[i].X - ox, stripPoly[i].Y - oy);
                                pb.Close();
                                using (var poly = pb.Detach()) c.DrawPath(poly, p);
                            }
                        }
                    }
                    if (skClip != null) c.Restore();
                }
            });
        }

        internal static void CopySurfaceToBitmap(SKSurface surface, Bitmap bmp, int w, int h)
        {
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
                surface.ReadPixels(info, data.Scan0, data.Stride, 0, 0);
            }
            finally { bmp.UnlockBits(data); }
        }
    }
}
