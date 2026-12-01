using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Deskmate
{
    // Grid-fitted text re-hints at every scale, so a surface that zooms while it opens makes its
    // words jump a whole pixel size back and forth. Drawing the frame at rest size into this layer
    // and scaling the finished pixels keeps the text exactly as it will settle.
    sealed class ZoomLayer : IDisposable
    {
        Bitmap bmp;
        Graphics lg;

        // A cleared surface the size of the target, drawing like `like` does
        public Graphics Begin(Graphics like, int w, int h)
        {
            if (bmp == null || bmp.Width != w || bmp.Height != h)
            {
                Dispose();
                bmp = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppPArgb);
                lg = Graphics.FromImage(bmp);
            }
            lg.ResetTransform();
            lg.ResetClip();
            lg.CompositingMode = CompositingMode.SourceCopy;
            lg.Clear(Color.Transparent);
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
            dst.InterpolationMode = InterpolationMode.Bilinear;
            dst.PixelOffsetMode = PixelOffsetMode.Half;
            float x = cx - cx * zoom, y = cy - cy * zoom;
            dst.DrawImage(bmp, new RectangleF(x, y, bmp.Width * zoom, bmp.Height * zoom), new RectangleF(0, 0, bmp.Width, bmp.Height), GraphicsUnit.Pixel);
            dst.Restore(keep);
        }

        public void Dispose()
        {
            if (lg != null) { lg.Dispose(); lg = null; }
            if (bmp != null) { bmp.Dispose(); bmp = null; }
        }
    }
}
