using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Deskmate
{
    // Grid-fitted text re-hints at every scale, so a surface that zooms while it opens makes its
    // words jump a whole pixel size back and forth. Drawing the frame at rest size into this layer
    // and scaling the finished pixels keeps the text exactly as it will settle.
    sealed class ZoomLayer : IDisposable
    {
        IntPtr bits;
        Bitmap bmp;
        Graphics lg;
        int width, height;

        // A cleared surface the size of the target, drawing like `like` does
        public unsafe Graphics Begin(Graphics like, int w, int h)
        {
            int nw = Math.Max(1, w), nh = Math.Max(1, h);
            if (bmp == null || width != nw || height != nh)
            {
                Dispose();
                width = nw;
                height = nh;
                int stride = nw * 4;
                bits = (IntPtr)NativeMemory.AllocZeroed((nuint)(stride * nh));
                bmp = new Bitmap(nw, nh, stride, PixelFormat.Format32bppPArgb, bits);
                lg = Graphics.FromImage(bmp);
            }
            else
            {
                lg.Flush(FlushIntention.Sync);
                NativeMemory.Clear((void*)bits, (nuint)(width * height * 4));
            }
            lg.ResetTransform();
            lg.ResetClip();
            lg.CompositingMode = like.CompositingMode;
            lg.CompositingQuality = like.CompositingQuality;
            lg.SmoothingMode = like.SmoothingMode;
            lg.TextRenderingHint = like.TextRenderingHint;
            lg.InterpolationMode = like.InterpolationMode;
            lg.PixelOffsetMode = like.PixelOffsetMode;
            return lg;
        }

        // The layer's pixels scaled by `zoom` about device point (cx, cy), through dst's current clip
        public void Draw(Graphics dst, float cx, float cy, float zoom)
        {
            if (bmp == null) return;
            var keep = dst.Save();
            dst.ResetTransform();
            dst.CompositingMode = CompositingMode.SourceOver;
            if (Math.Abs(zoom - 1f) < 0.0005f)
            {
                dst.InterpolationMode = InterpolationMode.NearestNeighbor;
                dst.PixelOffsetMode = PixelOffsetMode.Half;
                dst.DrawImage(bmp, new Rectangle(0, 0, width, height), 0, 0, width, height, GraphicsUnit.Pixel);
            }
            else
            {
                dst.InterpolationMode = InterpolationMode.Bilinear;
                dst.PixelOffsetMode = PixelOffsetMode.Half;
                float x = cx - cx * zoom, y = cy - cy * zoom;
                dst.DrawImage(bmp, new RectangleF(x, y, width * zoom, height * zoom), new RectangleF(0, 0, width, height), GraphicsUnit.Pixel);
            }
            dst.Restore(keep);
        }

        // Zero-copy SIMD scale directly into an unclipped premultiplied BGRA32 target buffer (used by GlassSheet)
        public unsafe void DrawToBuffer(IntPtr dstBits, int dstW, int dstH, float dstX, float dstY, float dstDrawW, float dstDrawH, bool exact)
        {
            if (bmp == null || bits == IntPtr.Zero || dstBits == IntPtr.Zero || dstW <= 0 || dstH <= 0) return;
            lg.Flush(FlushIntention.Sync);
            int dstStride = dstW * 4;
            NativeMemory.Clear((void*)dstBits, (nuint)(dstStride * dstH));
            var dstInfo = new SKImageInfo(dstW, dstH, SKColorType.Bgra8888, SKAlphaType.Premul);
            var srcInfo = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var dstSurface = SKSurface.Create(dstInfo, dstBits, dstStride))
            using (var pix = new SKPixmap(srcInfo, bits, width * 4))
            using (var srcImg = SKImage.FromPixels(pix, null))
            {
                if (dstSurface == null || srcImg == null) return;
                var sampling = exact
                    ? new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None)
                    : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
                dstSurface.Canvas.DrawImage(srcImg,
                    new SKRect(0, 0, width, height),
                    new SKRect(dstX, dstY, dstX + dstDrawW, dstY + dstDrawH),
                    sampling);
            }
        }

        public void Dispose()
        {
            if (lg != null) { lg.Dispose(); lg = null; }
            if (bmp != null) { bmp.Dispose(); bmp = null; }
            FreeBits();
            width = height = 0;
            GC.SuppressFinalize(this);
        }

        unsafe void FreeBits()
        {
            if (bits != IntPtr.Zero)
            {
                NativeMemory.Free((void*)bits);
                bits = IntPtr.Zero;
            }
        }

        ~ZoomLayer() { FreeBits(); }
    }
}
