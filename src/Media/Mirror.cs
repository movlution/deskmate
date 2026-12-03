using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using SkiaSharp;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace Deskmate
{
    // Webcam frames, mirrored, newest only
    class CameraMirror
    {
        MediaCapture cap;
        MediaFrameReader reader;
        // gate guards which frame the UI may read; work guards the reusable buffers against Stop
        readonly object gate = new object();
        readonly object work = new object();
        Bitmap latest;
        DateTime lastUtc;
        public volatile bool Failed;
        public volatile int Count;
        float radius;
        bool stopped;
        public event Action Frame;

        // Reused at 30 fps; reallocated only when the frame size changes
        int bufW, bufH;
        byte[] raw;
        IBuffer rawBuffer;
        SKImage rawImage;
        SKPath roundClip;
        readonly MirrorFrame[] frames = new MirrorFrame[2];
        int back;

        // One display-sized premultiplied frame: GDI+ Bitmap and Skia surface over the same pinned pixels
        sealed class MirrorFrame : IDisposable
        {
            public readonly Bitmap Bmp;
            public readonly SKSurface Surface;
            // Holds the pinned memory both wrappers point into for the frame's lifetime
            public readonly byte[] Pixels;

            public MirrorFrame(int w, int h)
            {
                int stride = w * 4;
                Pixels = GC.AllocateArray<byte>(stride * h, pinned: true);
                IntPtr scan0 = Marshal.UnsafeAddrOfPinnedArrayElement(Pixels, 0);
                Bmp = new Bitmap(w, h, stride, PixelFormat.Format32bppPArgb, scan0);
                Surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), scan0, stride);
            }

            public void Dispose()
            {
                if (Surface != null) Surface.Dispose();
                Bmp.Dispose();
            }
        }

        // Blocking; call off the UI thread
        public void Start(int width, int height, float cornerPx)
        {
            radius = cornerPx;
            try
            {
                MediaFrameSourceGroup group = null;
                MediaFrameSourceInfo info = null;
                foreach (var g in MediaService.Await(MediaFrameSourceGroup.FindAllAsync()))
                {
                    foreach (var s in g.SourceInfos)
                        if (s.SourceKind == MediaFrameSourceKind.Color) { group = g; info = s; break; }
                    if (group != null) break;
                }
                if (group == null) { Failed = true; return; }
                // Own the camera for a small raw format; share if a call has it
                cap = Open(group, MediaCaptureSharingMode.ExclusiveControl) ?? Open(group, MediaCaptureSharingMode.SharedReadOnly);
                if (cap == null) { Failed = true; return; }
                var source = cap.FrameSources[info.Id];
                PickSmall(source, width);
                // Windows scales in the pipeline, not us
                reader = MediaService.Await(cap.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8, new BitmapSize { Width = (uint)width, Height = (uint)height }));
                reader.FrameArrived += OnFrame;
                if (MediaService.Await(reader.StartAsync()) != MediaFrameReaderStartStatus.Success) { Failed = true; Stop(); }
            }
            catch (Exception ex) { Log.Write("mirror: " + ex.Message); Failed = true; Stop(); }
        }

        static MediaCapture Open(MediaFrameSourceGroup group, MediaCaptureSharingMode mode)
        {
            var c = new MediaCapture();
            try
            {
                Wait(c.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    SourceGroup = group,
                    SharingMode = mode,
                    MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                    StreamingCaptureMode = StreamingCaptureMode.Video
                }));
                return c;
            }
            catch (Exception) { c.Dispose(); return null; }
        }

        // Smallest uncompressed format at least this wide
        static void PickSmall(MediaFrameSource source, int width)
        {
            MediaFrameFormat best = null;
            foreach (var f in source.SupportedFormats)
            {
                string sub = f.Subtype.ToUpperInvariant();
                if (f.VideoFormat == null || (sub != "NV12" && sub != "YUY2")) continue;
                uint w = f.VideoFormat.Width;
                if (w < width) continue;
                if (best == null || w < best.VideoFormat.Width) best = f;
            }
            if (best == null) return;
            try { Wait(source.SetFormatAsync(best)); } catch (Exception) { }
        }

        static void Wait(IAsyncAction op)
        {
            using (var done = new ManualResetEvent(false))
            {
                op.Completed = delegate { try { done.Set(); } catch (ObjectDisposedException) { } };
                if (op.Status == AsyncStatus.Started && !done.WaitOne(10000)) throw new TimeoutException("camera timeout");
            }
            if (op.Status != AsyncStatus.Completed) throw new InvalidOperationException("camera " + op.Status);
        }

        void OnFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
        {
            // 30 fps is plenty for a mirror
            if ((DateTime.UtcNow - lastUtc).TotalMilliseconds < 30) return;
            lastUtc = DateTime.UtcNow;
            try
            {
                using (var f = sender.TryAcquireLatestFrame())
                {
                    if (f == null || f.VideoMediaFrame == null || f.VideoMediaFrame.SoftwareBitmap == null) return;
                    var sb = f.VideoMediaFrame.SoftwareBitmap;
                    SoftwareBitmap bgra = sb.BitmapPixelFormat == BitmapPixelFormat.Bgra8 ? sb : SoftwareBitmap.Convert(sb, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                    bool drawn;
                    try { drawn = Render(bgra); }
                    finally { if (!ReferenceEquals(bgra, sb)) bgra.Dispose(); }
                    if (!drawn) return;
                    Count++;
                }
                var h = Frame;
                if (h != null) h();
            }
            catch (Exception ex) { Log.Write("mirror frame: " + ex.Message); }
        }

        // Display-sized: flip and round once, here, into the back buffer, then swap it in
        bool Render(SoftwareBitmap sb)
        {
            int w = sb.PixelWidth, h = sb.PixelHeight;
            if (w <= 0 || h <= 0) return false;
            lock (work)
            {
                if (stopped) return false;
                if (w != bufW || h != bufH) Resize(w, h);
                // Copies straight into the pinned array that rawImage reads; no staging buffer
                sb.CopyToBuffer(rawBuffer);
                var frame = frames[back];
                var c = frame.Surface.Canvas;
                c.Clear(SKColors.Transparent);
                c.Save();
                c.ClipPath(roundClip, SKClipOperation.Intersect, true);
                c.Translate(w, 0);
                c.Scale(-1, 1);
                c.DrawImage(rawImage, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
                c.Restore();
                // The UI only reads `latest` under gate, so the other frame is free to draw next time
                lock (gate) latest = frame.Bmp;
                back ^= 1;
                return true;
            }
        }

        // Caller holds work
        void Resize(int w, int h)
        {
            lock (gate) latest = null;
            ReleaseBuffers();
            raw = GC.AllocateArray<byte>(w * h * 4, pinned: true);
            rawBuffer = raw.AsBuffer();
            // Camera alpha is undefined for Bgra8 frames: read it as opaque
            rawImage = SKImage.FromPixels(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque), Marshal.UnsafeAddrOfPinnedArrayElement(raw, 0), w * 4);
            roundClip = SkiaKit.SquirclePath(new SKRect(0, 0, w, h), radius);
            frames[0] = new MirrorFrame(w, h);
            frames[1] = new MirrorFrame(w, h);
            back = 0;
            bufW = w;
            bufH = h;
        }

        // Caller holds work, and latest is already cleared
        void ReleaseBuffers()
        {
            for (int i = 0; i < frames.Length; i++)
                if (frames[i] != null) { frames[i].Dispose(); frames[i] = null; }
            if (rawImage != null) { rawImage.Dispose(); rawImage = null; }
            if (roundClip != null) { roundClip.Dispose(); roundClip = null; }
            rawBuffer = null;
            raw = null;
            bufW = bufH = 0;
        }

        // Caller holds nothing; copy-free peek
        public void Use(Action<Bitmap> draw)
        {
            lock (gate) { if (latest != null) draw(latest); }
        }

        public void Stop()
        {
            var r = reader;
            var c = cap;
            reader = null;
            cap = null;
            try
            {
                if (r != null) { r.FrameArrived -= OnFrame; Wait(r.StopAsync()); r.Dispose(); }
                if (c != null) c.Dispose();
            }
            catch (Exception ex) { Log.Write("mirror stop: " + ex.Message); }
            lock (work)
            {
                stopped = true;
                lock (gate) latest = null;
                ReleaseBuffers();
            }
        }
    }

    partial class Island
    {
        const int MirrorHotkey = 14;
        // Inner picture stays 16:9
        const float MirrorW = 384, MirrorH = 223;
        CameraMirror mirror;
        DateTime mirrorUntilUtc;
        Action<DateTime> mirrorPaint;
        Func<int> mirrorSig;
        Action<Bitmap> mirrorBlit;
        readonly PointF[] mirrorPt = new PointF[1];
        RectangleF mirrorAt;

        bool MirrorOn { get { return mirror != null; } }

        void ToggleMirror()
        {
            if (mirror != null) { CloseMirror(); return; }
            mirror = new CameraMirror();
            mirror.Frame += () => { if (mirror != null && mirror.Failed) Post(CloseMirror); };
            mirrorUntilUtc = DateTime.UtcNow.AddMinutes(2);
            expanded = false;
            var m = mirror;
            // Camera setup blocks; keep frames smooth
            ThreadPool.QueueUserWorkItem(delegate
            {
                m.Start((int)Math.Round((MirrorW - 16) * scale), (int)Math.Round((MirrorH - 16) * scale), 20 * scale);
                if (m.Failed) Post(() => { if (ReferenceEquals(m, mirror)) { CloseMirror(); ShowInfo(Ink.IcoCam, Lang.T("Kamera tidak bisa dibuka"), "", true); } });
            });
            Kick();
        }

        void CloseMirror()
        {
            if (mirror == null) return;
            var m = mirror;
            mirror = null;
            ThreadPool.QueueUserWorkItem(delegate { m.Stop(); });
            Kick();
        }

        // Two minutes, then the camera goes back
        void TickMirror() { if (mirror != null && DateTime.UtcNow > mirrorUntilUtc) CloseMirror(); }

        void DrawMirror(float w, float h)
        {
            mirrorAt = new RectangleF(8, 8, w - 16, h - 16);
            if (mirrorPaint == null)
            {
                // Pre-rounded and pixel-sized: a 1:1 device-pixel blit, no resampling or half-pixel shift
                mirrorBlit = b =>
                {
                    var gr = p.G;
                    mirrorPt[0] = mirrorAt.Location;
                    gr.TransformPoints(System.Drawing.Drawing2D.CoordinateSpace.Device, System.Drawing.Drawing2D.CoordinateSpace.World, mirrorPt);
                    var state = gr.Save();
                    gr.ResetTransform();
                    SkiaKit.BlitUnscaled(gr, b, (int)Math.Round(mirrorPt[0].X), (int)Math.Round(mirrorPt[0].Y));
                    gr.Restore(state);
                };
                mirrorPaint = t =>
                {
                    var m = mirror;
                    if (m != null) m.Use(mirrorBlit);
                };
                mirrorSig = () => mirror == null ? -1 : mirror.Count;
            }
            p.FillRound(mirrorAt, 20, p.T.Fill);
            p.TextCenter(Lang.T("Membuka kamera…"), Ink.Text(12.5f), p.T.Sub, w / 2, h / 2);
            // Redraw only when a frame came
            LiveRect(mirrorAt, 30, mirrorSig, mirrorPaint);
            AddHit(new RectangleF(0, 0, w, h), "mirrorClose", CloseMirror);
        }
    }
}
