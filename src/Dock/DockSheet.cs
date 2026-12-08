using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        // Glass card above the dock
        abstract class GlassSheet : Form
        {
            public readonly string Kind;
            protected readonly Island isle;
            protected readonly DockWindow dock;
            protected readonly Painter p = new Painter();
            protected float scale = 1, W = 360, H = 400;
            protected string hotId, pressId;
            bool dragging;
            PointF downAt;
            string tipText;
            RectangleF tipAt;
            protected bool menuOpen;
            protected Graphics g;
            protected readonly List<KeyValuePair<RectangleF, string>> hits = new List<KeyValuePair<RectangleF, string>>();
            protected readonly Spring open = new Spring(0, 1, 1, 0.003f);
            static readonly int FrameMsg = Taskbar.RegisterWindowMessage("DeskmateSheetFrame");
            IntPtr memDC, dib, oldBmp, canvasBits;
            Bitmap canvas;
            int cw, ch, baseX, baseY;
            bool allowClose, leaving, firstAnimFrame;
            readonly Stopwatch clock = Stopwatch.StartNew();
            double lastT;
            DockPacer pacer;
            volatile bool pacerActive;
            DateTime lastStep = DateTime.UtcNow;
            readonly Dictionary<string, Spring> squish = new Dictionary<string, Spring>();
            sealed class SheetFlyer
            {
                public Bitmap Img;
                public Rectangle Src;
                public RectangleF From;
                public float Vx, Vy, Spin, Delay;
            }
            readonly List<SheetFlyer> sheetFlyers = new List<SheetFlyer>();
            readonly List<Bitmap> sheetFlyerImgs = new List<Bitmap>();
            DateTime sheetFlyUtc = DateTime.MinValue;
            const double SheetScatterSecs = 0.42;
            // Arrival, only while Anim.JuiceScale > 0: a spring pop drawn at scale on a canvas with room to overshoot
            readonly DockArrival arrive = new DockArrival();
            // Transparent margin around the card: on the canvas for the sheet's life, on the window only while it pops
            int canvasPad, stagePad;
            float stageDx, stageDy, stageS;
            GraphicsState revealState;
            float revealAlpha;
            bool revealOn;
            // Start is rebuilt on every press otherwise (window, canvas, GPU glass, frame thread); a kept sheet hides instead
            protected virtual bool KeepAlive { get { return false; } }
            bool parked;
            DateTime parkedUtc = DateTime.MinValue;
            // Bumped per open, so a deactivation queued by an earlier open cannot close this one
            int openGen;
            // Frees the canvas of a sheet left parked, so an idle Start holds no pixel buffer
            System.Windows.Forms.Timer releaseLater;
            const int ReleaseAfterMs = 30000;
            // Reopened this soon after closing: plain fade and rise, the arrival steps already played moments ago
            const double QuickReopenMs = 2000;
            // Only opacity and rise change: present the finished frame with a constant alpha instead of repainting it
            bool fadeOnly, contentDirty;
            // The canvas holds a complete frame at full strength, so a fade-out can reuse it without painting
            bool fullFrame;

            // Fading out: no more input
            protected bool Leaving { get { return leaving; } }


            protected GlassSheet(Island isle, DockWindow dock, string kind, string title)
            {
                Kind = kind;
                this.isle = isle;
                this.dock = dock;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                AutoScaleMode = AutoScaleMode.None;
                KeyPreview = true;
                Text = title;
                Bounds = new Rectangle(-32000, -32000, 10, 10);
                Tune(open, 420, 0.86f);
            }

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.Style = Native.WS_POPUP;
                    cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
                    return cp;
                }
            }

            protected override void OnPaintBackground(PaintEventArgs e) { }
            protected override bool ShowWithoutActivation { get { return DockWindow.Dry; } }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                pacer = new DockPacer(Handle, FrameMsg);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == FrameMsg && FrameMsg != 0) { OnFrame(); return; }
                base.WndProc(ref m);
                if (m.Msg == 0x0047 && sheetBackdrop != null && Visible && !leaving)
                    sheetBackdrop.SyncOrder(Handle);
            }

            // Sinks and fades, then closes
            public void Dismiss()
            {
                if (leaving || parked) return;
                if (!Visible || Anim.Reduced || g == null || open.Value < 0.05f) { Finish(); return; }
                EndArrival();
                leaving = true;
                Tune(open, 760, 0.96f);
                open.Target = 0;
                lastStep = DateTime.UtcNow;
                // Prepare the fade buffer on the next frame so closing one sheet cannot delay opening another.
                fadeOnly = sheetFlyers.Count == 0;
                if (fadeOnly && (!fullFrame || renderQueued)) contentDirty = true;
                Animate();
            }

            void Finish()
            {
                if (KeepAlive && !IsDisposed && !dock.IsDisposed && !dock.IsClosing) { Park(); return; }
                allowClose = true;
                Close();
                Dispose();
            }

            // Hidden with its window, canvas, glass and frame thread kept; the next OpenAt shows it again
            void Park()
            {
                parked = true;
                parkedUtc = DateTime.UtcNow;
                leaving = false;
                fadeOnly = contentDirty = false;
                pacerActive = false;
                if (pacer != null) pacer.Done(false);
                EndArrival();
                ClearSheetFlyers();
                squish.Clear();
                hotId = pressId = null;
                dragging = false;
                tipText = null;
                Parking();
                if (sheetBackdrop != null) sheetBackdrop.HideBackdrop();
                Hide();
                if (releaseLater == null)
                {
                    releaseLater = new System.Windows.Forms.Timer { Interval = ReleaseAfterMs };
                    releaseLater.Tick += delegate
                    {
                        releaseLater.Stop();
                        if (parked && !IsDisposed) Free();
                    };
                }
                releaseLater.Stop();
                releaseLater.Start();
            }

            // Really closes a kept sheet: its dock is going away
            public void Destroy()
            {
                if (IsDisposed) return;
                parked = false;
                allowClose = true;
                Close();
                if (!IsDisposed) Dispose();
            }

            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                if (!allowClose && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; }
                base.OnFormClosing(e);
            }

            protected override void OnFormClosed(FormClosedEventArgs e)
            {
                pacerActive = false;
                if (pacer != null) pacer.Stop();
                if (releaseLater != null) { releaseLater.Dispose(); releaseLater = null; }
                if (sheetBackdrop != null) { sheetBackdrop.Dispose(); sheetBackdrop = null; }
                arrive.Dispose();
                Teardown();
                Free();
                p.Dispose();
                base.OnFormClosed(e);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    pacerActive = false;
                    if (pacer != null) pacer.Stop();
                    if (releaseLater != null) { releaseLater.Dispose(); releaseLater = null; }
                    if (sheetBackdrop != null) { sheetBackdrop.Dispose(); sheetBackdrop = null; }
                }
                base.Dispose(disposing);
            }

            // Focus left: close
            protected override void OnDeactivate(EventArgs e)
            {
                base.OnDeactivate(e);
                if (menuOpen || allowClose || parked) return;
                int gen = openGen;
                BeginInvoke(new Action(delegate { if (gen == openGen && !parked && Form.ActiveForm != this) Done(); }));
            }

            protected virtual void Opening(Rectangle mon, int barTop) { }
            protected virtual void Parking() { }
            protected virtual void Teardown() { }
            protected abstract void Draw();
            protected virtual void Backdrop(RectangleF r) { }
            protected virtual void Clicked(string id, MouseButtons button) { }
            protected virtual bool Drag(string id, PointF at) { return false; }
            protected virtual string DragTarget(string id, PointF from, PointF at) { return null; }
            protected virtual void Wheel(string id, int delta) { }
            protected virtual void HoverMoved(string id) { }
            // Own motion; true while running
            protected virtual bool Animating(float dt) { return false; }
            // Optional fast-path: composite own motion directly onto the DIB without repainting static sheet chrome
            protected virtual bool CanCompositeOwnMotion() { return false; }
            protected virtual bool CompositeOwnMotion() { return false; }
            protected virtual void OnFullFrameDrawn() { }
            protected virtual void OnCanvasFreed() { }
            protected IntPtr CanvasBits { get { return canvasBits; } }
            protected int CanvasWidth { get { return cw; } }
            protected int CanvasHeight { get { return ch; } }
            protected int CanvasPad { get { return canvasPad; } }
            protected int CanvasFullWidth { get { return canvas != null ? canvas.Width : 0; } }
            protected int CanvasFullHeight { get { return canvas != null ? canvas.Height : 0; } }
            protected bool SheetSettled { get { return open.Settled && !arrive.Active && !leaving; } }
            // App icon whose dominant colour tints the arrival sheen and hairline
            protected virtual Image TintSource() { return null; }

            bool renderQueued;
            double lastRenderSec = -1;

            protected void Animate()
            {
                if (IsDisposed || pacer == null) return;
                pacerActive = true;
                if (pacer.Want()) lastT = clock.Elapsed.TotalSeconds - 1 / 60.0;
            }

            protected void RequestRender()
            {
                if (IsDisposed || parked) return;
                if (pacerActive && pacer != null) { contentDirty = true; return; }
                double now = clock.Elapsed.TotalSeconds;
                if (!renderQueued && (now - lastRenderSec) >= 0.011)
                {
                    Render();
                    return;
                }
                if (renderQueued) return;
                renderQueued = true;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        renderQueued = false;
                        if (!IsDisposed && !(pacerActive && pacer != null)) Render();
                    }));
                }
                catch (Exception) { renderQueued = false; }
            }

            // Fixed sheets fit their complete layout; a scrolling sheet can offer a shorter viewport.
            protected virtual float MinimumLayoutHeight { get { return H; } }

            // Zoom the laid-out sheet, including its hit targets, only as far as the screen allows.
            void FitLayout(Rectangle mon, int barTop)
            {
                if (Ink.TextScale <= 1f)
                {
                    H = Math.Max(80, Math.Min(H, (barTop - mon.Top) / scale - 40));
                    return;
                }
                float fitWidth = mon.Width / (W + 16);
                float room = Math.Max(1, barTop - mon.Top);
                float minimum = MinimumLayoutHeight;
                scale = Math.Min(scale * Ink.TextScale, Math.Min(fitWidth, room / (minimum + 40)));
                if (minimum < H) H = Math.Max(minimum, Math.Min(H, room / scale - 40));
            }

            // Over its button, within the dock
            public void OpenAt(Rectangle anchor, Rectangle span, Rectangle mon, int barTop, float sc)
            {
                var tw = System.Diagnostics.Stopwatch.StartNew();
                // A kept sheet still fading out turns around where it is; one parked a moment ago skips the arrival steps
                bool revive = Visible && leaving;
                bool quick = revive || (parked && (DateTime.UtcNow - parkedUtc).TotalMilliseconds < QuickReopenMs);
                openGen++;
                parked = false;
                leaving = false;
                fadeOnly = contentDirty = false;
                if (releaseLater != null) releaseLater.Stop();
                hotId = pressId = null;
                tipText = null;
                dragging = false;
                menuOpen = false;
                Tune(open, 420, 0.86f);
                scale = sc;
                // Keep Opening's measurements in the same logical coordinates as Render.
                using (new Ink.LayoutText(true)) Opening(mon, barTop);
                double tOpening = tw.Elapsed.TotalMilliseconds;
                FitLayout(mon, Ink.TextScale > 1f ? Math.Min(barTop, anchor.Top) : barTop);
                if (!IsHandleCreated) CreateHandle();
                int pw = (int)Math.Ceiling(W * scale), ph = (int)Math.Ceiling(H * scale);
                int want = anchor.X + anchor.Width / 2 - pw / 2;
                // Wider than the dock: centred
                if (!span.IsEmpty) want = pw <= span.Width ? Math.Max(span.Left, Math.Min(span.Right - pw, want)) : span.Left + (span.Width - pw) / 2;
                int left = Math.Max(mon.Left + (int)(8 * scale), Math.Min(mon.Right - (int)(8 * scale) - pw, want));
                baseX = left;
                baseY = Math.Min(barTop, anchor.Top) - (int)(10 * scale) - ph;
                if (quick) { EndArrival(); stagePad = 0; }
                else BeginArrival(pw, ph, mon);
                fadeOnly = !arrive.Active && !Anim.Reduced;
                MakeCanvas(pw, ph, stagePad);
                if (Anim.Reduced) open.Snap(1);
                else { if (!revive) open.Snap(0.65f); open.Target = 1; }
                lastStep = DateTime.UtcNow;
                Bounds = new Rectangle(baseX - stagePad, baseY + Rise() - stagePad, pw + stagePad * 2, ph + stagePad * 2);
                double tSetup = tw.Elapsed.TotalMilliseconds;
                Render();
                double tRender = tw.Elapsed.TotalMilliseconds;
                // Position and show the GPU glass backdrop before showing the sheet so frame 0 never flashes transparent
                SyncSheetBackdrop(baseX - stagePad, baseY + Rise() - stagePad, true);
                Show();
                if (sheetBackdrop != null) sheetBackdrop.SyncOrder(Handle);
                double tShow = tw.Elapsed.TotalMilliseconds;
                // Test runs leave the user's focus alone
                if (!DockWindow.Dry)
                {
                    // Activate BEFORE starting the arrival clock and frame pacer so foreground focus
                    // handoff never burns the opening spring/sheen duration.
                    ShellApp.Activate(Handle);
                    Activate();
                    if (sheetBackdrop != null) sheetBackdrop.SyncOrder(Handle);
                }
                arrive.Restart();
                firstAnimFrame = !Anim.Reduced;
                if (!Anim.Reduced) Animate();
                if (Environment.GetEnvironmentVariable("DESKMATE_FPS") == "1")
                    Log.Write("sheet open " + Kind + " opening=" + tOpening.ToString("0.0") + " setup=" + (tSetup - tOpening).ToString("0.0") + " render=" + (tRender - tSetup).ToString("0.0") +
                              " show=" + (tShow - tRender).ToString("0.0") + " activate=" + (tw.Elapsed.TotalMilliseconds - tShow).ToString("0.0") + " " + cw + "x" + ch);
            }
            // GPU glass settings changed while the sheet was open
            public void GlassChanged()
            {
                if (IsDisposed || !Visible || cw <= 0 || ch <= 0) return;
                OnCanvasFreed();
                if (sheetBackdrop != null) sheetBackdrop.HideBackdrop();
                Render();
            }


            int Rise() { return (int)Math.Round((1 - open.Value) * 14 * scale); }

            void BeginArrival(int pw, int ph, Rectangle mon)
            {
                stagePad = 0;
                if (!arrive.Begin(W, H, TintSource())) return;
                // Same damping as the Bouncy preset, with today's arrival time
                Springs.Tune(open, 0.34f, Springs.BouncyDamping);
                stagePad = (int)Math.Ceiling(Math.Max(pw, ph) * 0.03f * arrive.Juice) + 2;
                // The window keeps the monitor margin the card keeps, so a sheet at the edge pops with less room
                int room = Math.Min(baseX - (mon.Left + (int)(8 * scale)), mon.Right - (int)(8 * scale) - (baseX + pw));
                stagePad = Math.Max(0, Math.Min(stagePad, room));
            }

            // Grows from the bottom edge, nearest the dock icon; the overshoot is gained so a 2 percent peak is visible
            float ArriveScale()
            {
                float dev = open.Value - 1;
                return 1 + arrive.Juice * (dev < 0 ? 0.06f * dev : 0.7f * dev);
            }

            bool StepArrival()
            {
                if (!arrive.Active) return false;
                bool settled = open.Settled;
                if (settled && arrive.Finished) { EndArrival(); return false; }
                return true;
            }

            void EndArrival()
            {
                arrive.End();
                if (popLayer != null) { popLayer.Dispose(); popLayer = null; }
            }

            // Staggered arrival of the block drawn after this call; ends with the next call or when Draw returns
            protected void Reveal(int i)
            {
                EndReveal();
                float dy;
                float e = arrive.Reveal(i, out dy);
                if (e >= 1f) return;
                revealAlpha = p.Alpha;
                revealState = g.Save();
                revealOn = true;
                p.Alpha = revealAlpha * (0.5f + 0.5f * e);
                // Whole device pixels: the block moves as one, its text never snaps apart from its plate
                g.TranslateTransform(0, scale > 0 ? (float)Math.Round(dy * scale) / scale : dy);
            }

            void EndReveal()
            {
                if (!revealOn) return;
                revealOn = false;
                g.Restore(revealState);
                p.Alpha = revealAlpha;
            }

            void Step()
            {
                var now = DateTime.UtcNow;
                float dt = (float)Math.Min(0.05, Math.Max(0.001, (now - lastStep).TotalSeconds));
                lastStep = now;
                StepFrame(dt);
            }

            void OnFrame()
            {
                if (IsDisposed) return;
                if (parked) { pacerActive = false; if (pacer != null) pacer.Done(false); return; }
                double t = clock.Elapsed.TotalSeconds;
                float dt = (float)Math.Min(0.05, Math.Max(0.001, t - lastT));
                if (firstAnimFrame)
                {
                    firstAnimFrame = false;
                    arrive.Restart();
                    dt = Math.Min(dt, 1f / 60f);
                }
                lastT = t;
                bool more = false;
                try { more = StepFrame(dt); }
                finally
                {
                    pacerActive = more;
                    if (pacer != null) pacer.Done(more);
                }
            }

            bool StepFrame(float dt)
            {
                var now = DateTime.UtcNow;
                open.Step(dt);
                bool arriving = StepArrival();
                bool moreSquish = StepSquish(dt);
                bool moreFly = SheetFlyersMoving(now);
                if (leaving && open.Value < 0.03f && !moreFly)
                {
                    pacerActive = false;
                    Finish();
                    return false;
                }
                bool ownMotion = !leaving && Animating(dt);
                bool more = !leaving && (ownMotion || moreSquish || moreFly);
                // Opened and still: one last paint at full quality, then ordinary renders take over
                if (fadeOnly && !leaving && open.Settled) fadeOnly = false;
                if (fadeOnly && !contentDirty && !more && !moreSquish && !moreFly) Present();
                else if (ownMotion && open.Settled && !arrive.Active && !contentDirty && !moreSquish && !moreFly && CanCompositeOwnMotion() && CompositeOwnMotion()) Present();
                else Render();
                return !open.Settled || more || arriving || (leaving && open.Value >= 0.03f);
            }

            bool StepSquish(float dt)
            {
                if (squish.Count == 0) return false;
                List<string> drop = null;
                foreach (var kv in squish)
                {
                    bool held = pressId == kv.Key && hotId == kv.Key;
                    if (held) { Tune(kv.Value, 520, 0.85f); kv.Value.Target = 1; }
                    else { Tune(kv.Value, 360, 0.50f); kv.Value.Target = 0; }
                    kv.Value.Step(dt);
                    if (kv.Value.Settled && kv.Value.Target == 0)
                    {
                        if (drop == null) drop = new List<string>();
                        drop.Add(kv.Key);
                    }
                }
                if (drop != null) foreach (var k in drop) squish.Remove(k);
                return squish.Count > 0;
            }

            protected RectangleF Squish(string id, RectangleF r, float depth = 0.06f)
            {
                if (Anim.Reduced || id == null) return new RectangleF(0, 0, 1, 1);
                bool held = pressId == id && hotId == id;
                Spring sp;
                if (!squish.TryGetValue(id, out sp))
                {
                    if (!held) return new RectangleF(0, 0, 1, 1);
                    sp = new Spring(0, 1, 1, 0.0005f);
                    Tune(sp, 520, 0.85f);
                    sp.Target = 1;
                    squish[id] = sp;
                    Animate();
                }
                float s = 1 - depth * sp.Value;
                if (Math.Abs(s - 1) < 0.0005f) return new RectangleF(0, 0, 1, 1);
                float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
                g.TranslateTransform(cx, cy);
                g.ScaleTransform(s, s);
                g.TranslateTransform(-cx, -cy);
                return new RectangleF(cx, cy, s, s);
            }

            protected void Unsquish(RectangleF r, RectangleF s)
            {
                if (Math.Abs(s.Width - 1) < 0.0005f) return;
                g.TranslateTransform(s.X, s.Y);
                g.ScaleTransform(1 / s.Width, 1 / s.Height);
                g.TranslateTransform(-s.X, -s.Y);
            }

            bool SheetFlyersMoving(DateTime now)
            {
                if (sheetFlyers.Count == 0) return false;
                if ((now - sheetFlyUtc).TotalSeconds < SheetScatterSecs + 0.1) return true;
                ClearSheetFlyers();
                return false;
            }

            void ClearSheetFlyers()
            {
                sheetFlyers.Clear();
                foreach (var b in sheetFlyerImgs) b.Dispose();
                sheetFlyerImgs.Clear();
            }

            protected void VanishRect(RectangleF r)
            {
                if (Anim.Reduced || canvas == null) return;
                var px = Rectangle.Intersect(Rectangle.Round(new RectangleF(r.X * scale, r.Y * scale, r.Width * scale, r.Height * scale)), new Rectangle(0, 0, cw, ch));
                if (px.Width < 8 || px.Height < 8) return;
                var img = new Bitmap(px.Width, px.Height, PixelFormat.Format32bppPArgb);
                using (var bg = Graphics.FromImage(img))
                {
                    bg.CompositingMode = CompositingMode.SourceCopy;
                    bg.DrawImage(canvas, new Rectangle(0, 0, px.Width, px.Height), new Rectangle(px.X + canvasPad, px.Y + canvasPad, px.Width, px.Height), GraphicsUnit.Pixel);
                }
                sheetFlyerImgs.Add(img);
                const int cols = 4, rows = 4;
                float dw = r.Width / cols, dh = r.Height / rows;
                float sw = (float)img.Width / cols, sh = (float)img.Height / rows;
                for (int y = 0; y < rows; y++)
                {
                    for (int x = 0; x < cols; x++)
                    {
                        float nx = (x + 0.5f) / cols - 0.5f;
                        float ny = (y + 0.5f) / rows - 0.5f;
                        float hash = ((x * 7 + y * 13) % 9) / 9f - 0.5f;
                        sheetFlyers.Add(new SheetFlyer
                        {
                            Img = img,
                            Src = Rectangle.Round(new RectangleF(x * sw, y * sh, sw, sh)),
                            From = new RectangleF(r.X + x * dw, r.Y + y * dh, dw, dh),
                            Vx = nx * 165 + hash * 45,
                            Vy = ny * 105 - 90 - Math.Abs(hash) * 45,
                            Spin = nx * 240 + hash * 100,
                            Delay = Math.Abs(nx) * 0.03f
                        });
                    }
                }
                sheetFlyUtc = DateTime.UtcNow;
                Animate();
            }

            void DrawSheetFlyers(DateTime now)
            {
                if (sheetFlyers.Count == 0) return;
                double t0 = (now - sheetFlyUtc).TotalSeconds;
                bool alive = false;
                var keepMode = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.Bilinear;
                using (var ia = new ImageAttributes())
                {
                    var cm = new ColorMatrix();
                    foreach (var f in sheetFlyers)
                    {
                        float t = (float)((t0 - f.Delay) / SheetScatterSecs);
                        if (t >= 1) continue;
                        alive = true;
                        t = Math.Max(0, t);
                        float x = f.From.X + f.Vx * t * (float)SheetScatterSecs;
                        float y = f.From.Y + (f.Vy * t + 360 * t * t) * (float)SheetScatterSecs;
                        float alpha = (1 - t) * (1 - t);
                        cm.Matrix33 = alpha;
                        ia.SetColorMatrix(cm);
                        var dst = new RectangleF(x, y, f.From.Width, f.From.Height);
                        var st = g.Save();
                        g.TranslateTransform(dst.X + dst.Width / 2, dst.Y + dst.Height / 2);
                        g.RotateTransform(f.Spin * t);
                        var pts = new[] { new PointF(-dst.Width / 2, -dst.Height / 2), new PointF(dst.Width / 2, -dst.Height / 2), new PointF(-dst.Width / 2, dst.Height / 2) };
                        g.DrawImage(f.Img, pts, f.Src, GraphicsUnit.Pixel, ia);
                        g.Restore(st);
                    }
                }
                g.InterpolationMode = keepMode;
                if (!alive) ClearSheetFlyers();
            }

            void MakeCanvas(int w, int hh) { MakeCanvas(w, hh, 0); }

            void MakeCanvas(int w, int hh, int pad)
            {
                // A kept sheet reopening at the same size keeps its canvas; a wider margin than asked is harmless
                if (g != null && canvas != null && cw == w && ch == hh && canvasPad >= pad) { ClearSheetFlyers(); return; }
                Free();
                cw = w;
                ch = hh;
                canvasPad = pad;
                int bw = w + pad * 2, bh = hh + pad * 2;
                var bmi = new Native.BITMAPINFOHEADER { biSize = Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER)), biWidth = bw, biHeight = -bh, biPlanes = 1, biBitCount = 32 };
                IntPtr screen = Native.GetDC(IntPtr.Zero);
                memDC = Native.CreateCompatibleDC(screen);
                Native.ReleaseDC(IntPtr.Zero, screen);
                IntPtr bits;
                dib = Native.CreateDIBSection(memDC, ref bmi, 0, out bits, IntPtr.Zero, 0);
                canvasBits = bits;
                oldBmp = Native.SelectObject(memDC, dib);
                canvas = new Bitmap(bw, bh, bw * 4, PixelFormat.Format32bppPArgb, bits);
                g = Graphics.FromImage(canvas);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                p.G = g;
            }

            GraphicsPath cardPath;
            int cardPathW, cardPathH;
            float cardPathScale;

            void Free()
            {
                OnCanvasFreed();
                ClearSheetFlyers();
                if (popLayer != null) { popLayer.Dispose(); popLayer = null; }
                if (cardPath != null) { cardPath.Dispose(); cardPath = null; cardPathW = cardPathH = 0; }
                if (g == null) return;
                g.Dispose();
                canvas.Dispose();
                Native.SelectObject(memDC, oldBmp);
                Native.DeleteObject(dib);
                Native.DeleteDC(memDC);
                canvasBits = IntPtr.Zero;
                g = null;
                // A parked sheet keeps its window after this, so OnPaint must not reach the freed bitmap
                canvas = null;
            }

            protected void Render()
            {
                if (g == null || IsDisposed || parked) return;
                contentDirty = false;
                fullFrame = false;
                lastRenderSec = clock.Elapsed.TotalSeconds;
                hits.Clear();
                revealOn = false;
                p.T = dock.Glass ? Ink.Base.OnGlass() : Ink.Base;
                p.Shadow = dock.Glass && isle != null && GlassRecipe.NeedsShadow(isle.Kind);
                p.HalfPx = 0.5f / scale;
                float fade = fadeOnly ? 1f : Ease.Clamp01(open.Value);
                p.Alpha = fade;
                g.ResetTransform();
                bool moving = !open.Settled || arrive.Active || pacerActive;
                g.InterpolationMode = moving ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBilinear;
                // The card is drawn where the pop puts it; at rest that is the canvas margin, so pixels match a plain canvas
                float pop = stagePad > 0 && arrive.Active && !open.Settled ? ArriveScale() : 1f;
                stageS = pop;
                stageDx = canvasPad + (cw - cw * pop) / 2;
                stageDy = canvasPad + (ch - ch * pop);
                // The pop scales finished pixels: drawn at rest size, grid-fitted text never re-hints
                // while the spring swings past 1
                Graphics main = g;
                // Decided by the arrival, not by how close pop is to 1, so the layer never blinks off mid-spring
                bool popped = stagePad > 0 && canvasPad > 0 && arrive.Active && !open.Settled;
                if (popped)
                {
                    if (popLayer == null) popLayer = new ZoomLayer();
                    g = popLayer.Begin(main, cw, ch);
                    p.G = g;
                }
                try
                {
                if (!popped && canvasPad > 0) g.TranslateTransform(stageDx, stageDy);
                g.ScaleTransform(scale * (popped ? 1f : pop), scale * (popped ? 1f : pop));
                var r = new RectangleF(0.5f, 0.5f, cw / scale - 1, ch / scale - 1);
                bool gpu = dock.Glass && CompGlass.Available;
                GlassKind kind = isle != null ? isle.Kind : GlassKind.Frost;
                if (cardPath == null || cardPathW != cw || cardPathH != ch || Math.Abs(cardPathScale - scale) > 0.0005f)
                {
                    if (cardPath != null) cardPath.Dispose();
                    cardPath = Ink.Round(r, 20);
                    cardPathW = cw; cardPathH = ch; cardPathScale = scale;
                }
                var path = cardPath;
                {
                    if (!popped) g.Clear(Color.Transparent);
                    if (gpu)
                    {
                        float veil = Math.Max(GlassRecipe.Overlay(kind, true, false), GlassRecipe.PanelScrim(kind, Ink.Light, true));
                        g.FillPath(p.B(Ink.A(Ink.Veil, Math.Max(0.02f, veil * fade))), path);
                    }
                    else
                    {
                        g.FillPath(p.B(Ink.A(Ink.Veil, 0.95f)), path);
                    }
                    var st = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    // Solid paper sheets stay one flat tone; only the night keeps a faint top light
                    int topWash = dock.Glass ? GlassRecipe.TopWash(kind, Ink.Light) : (Ink.Light ? 0 : 22);
                    if (topWash > 0)
                        SkiaKit.DrawLinearGradientRect(g, new RectangleF(r.X, r.Y, r.Width, 54),
                            new PointF(r.X, r.Y - 1), new PointF(r.X, r.Y + 57),
                            new[] { Color.FromArgb((int)(fade * topWash), p.T.Highlight), Color.FromArgb(0, p.T.Highlight) });
                    Backdrop(r);
                    arrive.Sheen(g, path, cw / scale, ch / scale);
                    g.Restore(st);
                    int borderA = dock.Glass ? GlassRecipe.Border(kind, Ink.Light) : (Ink.Light ? 70 : 40);
                    if (Ink.Tactile && !dock.Glass && !Ink.HighContrast)
                    {
                        var stEdge = g.Save();
                        g.SetClip(path, CombineMode.Intersect);
                        g.DrawPath(p.P(KitInk.InkEdge, 2.6f), path);
                        g.Restore(stEdge);
                    }
                    else
                    {
                        g.DrawPath(p.P(Color.FromArgb(borderA, arrive.Edge(p.T.Highlight)), 1f), path);
                    }
                }
                using (new Ink.LayoutText(true))
                {
                    tipText = null;
                    Draw();
                    EndReveal();
                    if (tipText != null) DrawTip();
                }
                DrawSheetFlyers(DateTime.UtcNow);
                p.Alpha = 1;
                }
                finally
                {
                    if (popped)
                    {
                        g = main;
                        p.G = main;
                        g.ResetTransform();
                        if (canvasBits != IntPtr.Zero)
                        {
                            g.Flush(FlushIntention.Sync);
                            popLayer.DrawToBuffer(canvasBits, canvas.Width, canvas.Height, stageDx, stageDy, cw * pop, ch * pop, Math.Abs(pop - 1f) < 0.0005f);
                        }
                        else
                        {
                            g.Clear(Color.Transparent);
                            popLayer.Draw(g, canvasPad + cw / 2f, canvasPad + ch, pop);
                        }
                    }
                }
                fullFrame = fade >= 0.999f && !popped && !arrive.Active;
                if (fullFrame && !leaving && canvasBits != IntPtr.Zero) OnFullFrameDrawn();
                Present();
            }

            ZoomLayer popLayer;

            void Present()
            {
                if (g == null || IsDisposed || parked) return;
                g.Flush(FlushIntention.Sync);
                if (!IsHandleCreated || cw <= 0 || ch <= 0) return;
                var dst = new Native.POINT(baseX - stagePad, baseY + Rise() - stagePad);
                var size = new Native.SIZE(cw + stagePad * 2, ch + stagePad * 2);
                var src = new Native.POINT(canvasPad - stagePad, canvasPad - stagePad);
                byte alpha = fadeOnly ? (byte)Math.Round(255f * Ease.Clamp01(open.Value)) : (byte)255;
                var blend = new Native.BLENDFUNCTION { SourceConstantAlpha = alpha, AlphaFormat = 1 };
                Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, memDC, ref src, 0, ref blend, Native.ULW_ALPHA);
                SyncSheetBackdrop(dst.X, dst.Y);
            }

            CompGlass.CompBackdrop sheetBackdrop;
            readonly CompGlass.PillSpec[] sheetPills = new CompGlass.PillSpec[1];

            void SyncSheetBackdrop(int x, int y, bool forceVisible = false)
            {
                float fade = Ease.Clamp01(open.Value);
                if (!dock.Glass || !CompGlass.Available || (!Visible && !forceVisible) || fade <= 0.01f)
                {
                    if (sheetBackdrop != null) sheetBackdrop.HideBackdrop();
                    return;
                }
                if (sheetBackdrop == null) sheetBackdrop = new CompGlass.CompBackdrop { PassInput = true };
                GlassKind kind = isle != null ? isle.Kind : GlassKind.Frost;
                var spec = CompGlass.Spec(kind, true, scale, fade);
                int ww = cw, hh = ch;
                float s = 1, ox = 0, oy = 0;
                if (stagePad > 0) { ww += stagePad * 2; hh += stagePad * 2; s = stageS; ox = stageDx; oy = stageDy; }
                sheetPills[0] = new CompGlass.PillSpec(ox + 0.5f * scale * s, oy + 0.5f * scale * s, (cw - scale) * s, (ch - scale) * s, 20f * scale * s);
                sheetBackdrop.Sync(Handle, new Rectangle(x, y, ww, hh), true, spec, sheetPills, 1, null, null, scale, "");
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (canvas != null) e.Graphics.DrawImageUnscaled(canvas, stagePad - canvasPad, stagePad - canvasPad);
            }

            // Darker footer shelf
            protected void Shelf(RectangleF r, float height)
            {
                GlassKind kind = isle != null ? isle.Kind : GlassKind.Frost;
                float shelfA = dock.Glass ? GlassRecipe.Shelf(kind) : 0.35f;
                g.FillRectangle(p.B(Ink.A(Ink.Veil, shelfA)), r.X, H - height, r.Width, height);
                // Solid: a hairline marks the footer
                if (!dock.Glass) p.DrawLine(Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : p.T.Line, Ink.Tactile ? 1.2f : 1f, r.X, H - height, r.Right, H - height);
            }

            protected void Hit(RectangleF r, string id) { hits.Add(new KeyValuePair<RectangleF, string>(r, id)); }

            protected PointF Local(Point pt) { return new PointF((pt.X - stagePad) / scale, (pt.Y - stagePad) / scale); }

            protected string HitAt(Point pt)
            {
                var d = Local(pt);
                for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Key.Contains(d)) return hits[i].Value;
                return null;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (leaving) return;
                if (e.Button == MouseButtons.None && (pressId != null || dragging)) { pressId = null; dragging = false; }
                if (pressId != null && e.Button == MouseButtons.Left)
                {
                    var at = Local(e.Location);
                    if (!dragging)
                    {
                        string promoted = DragTarget(pressId, downAt, at);
                        if (promoted != null)
                        {
                            pressId = promoted;
                            dragging = Drag(pressId, at);
                            if (dragging) Capture = true;
                        }
                    }
                    else if (Drag(pressId, at))
                    {
                        RequestRender();
                        return;
                    }
                    if (dragging) { RequestRender(); return; }
                }
                string id = HitAt(e.Location);
                HoverMoved(id);
                if (id == hotId) return;
                hotId = id;
                RequestRender();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (leaving || dragging) return;
                hotId = null;
                pressId = null;
                HoverMoved(null);
                if (squish.Count > 0) Animate();
                RequestRender();
            }

            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                base.OnMouseCaptureChanged(e);
                if (!Capture && dragging)
                {
                    dragging = false;
                    pressId = null;
                    RequestRender();
                }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (leaving) return;
                downAt = Local(e.Location);
                pressId = HitAt(e.Location);
                dragging = pressId != null && e.Button == MouseButtons.Left && Drag(pressId, downAt);
                if (dragging) Capture = true;
                if (pressId != null || squish.Count > 0) Animate();
                RequestRender();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (leaving) return;
                bool wasDragging = dragging;
                dragging = false;
                if (Capture) Capture = false;
                string id = HitAt(e.Location), was = pressId;
                pressId = null;
                if (squish.Count > 0) Animate();
                if (wasDragging || id == null || id != was) { RequestRender(); return; }
                Clicked(id, e.Button);
                if (!IsDisposed) RequestRender();
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                if (leaving) return;
                Wheel(HitAt(e.Location), e.Delta);
                RequestRender();
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (leaving) return true;
                if (keyData == Keys.Escape) { Done(); return true; }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            protected void ShowMenu(ContextMenuStrip m)
            {
                MenuLook.Apply(m);
                menuOpen = true;
                m.Closed += delegate
                {
                    menuOpen = false;
                    BeginInvoke(new Action(delegate
                    {
                        m.Dispose();
                        if (!IsDisposed && Form.ActiveForm != this) Done();
                    }));
                };
                MenuGuard.Watch(m);
                m.Show(Cursor.Position);
            }

            protected static void Open(string what, string args)
            {
                try { Process.Start(new ProcessStartInfo(what, args ?? "") { UseShellExecute = true }); }
                catch (Exception ex) { Log.Write("sheet open " + what + ": " + ex.Message); }
            }

            protected void Done() { dock.SheetDone(this); }

            protected bool Down(string id) { return pressId == id && hotId == id; }

            // Deskmate's controls, in the island's look
            // More: the label opens a list
            protected void Toggle(float cx, float cy, float d, char glyph, bool on, bool available, string label, string id, string more = null)
            {
                float r = d / 2;
                if (available) Hit(new RectangleF(cx - 44, cy - r - 6, 88, more != null ? d + 10 : d + 32), id);
                bool hover = available && hotId == id, down = available && pressId == id;
                var circle = new RectangleF(cx - r, cy - r, d, d);
                Color fill = on ? (down ? KitInk.Deepen(p.T.Accent, p.T.OnAccent, 0.22f) : hover ? KitInk.Deepen(p.T.Accent, p.T.OnAccent, 0.1f) : p.T.Accent)
                                : down ? p.T.FillPressed : hover ? p.T.FillHover : p.T.Fill;
                var sq = Squish(id, circle, 0.08f);
                if (on)
                {
                    if (Ink.Tactile && !Ink.HighContrast && !down)
                        p.Circle(cx + 1f, cy + 1.5f, r, KitInk.HardShadow);
                    p.Circle(cx, cy, r, fill);
                    if (Ink.Tactile && !Ink.HighContrast)
                        p.StrokeRound(circle, r, KitInk.InkEdge, 1.25f);
                }
                else p.Module(circle, r, fill);
                p.Icon(glyph, 17f, on ? p.T.OnAccent : available ? p.T.Text : p.T.Quaternary, cx, cy);
                Unsquish(circle, sq);
                if (more == null || !available)
                {
                    p.TextCenter(label, Ink.Caption, available ? p.T.Sub : p.T.Faint, cx, cy + r + 13);
                    return;
                }
                float tw = p.Measure(label, Ink.Caption);
                var chip = new RectangleF(cx - tw / 2 - 10, cy + r + 3, tw + 30, 21);
                Hit(chip, more);
                if (hotId == more) p.FillRound(chip, 10.5f, pressId == more ? p.T.FillPressed : p.T.FillHover);
                p.TextCenter(label, Ink.Caption, hotId == more ? p.T.Text : p.T.Sub, cx - 5, cy + r + 13);
                p.Icon((char)0xE70D, 8f, p.T.Sub, cx + tw / 2 + 7, cy + r + 13.5f);
            }

            protected void Slider(RectangleF r, string id, float value, char glyph, string label, string tail, string iconId)
            {
                value = Ease.Clamp01(value);
                Hit(r, id);
                bool hover = pressId == id || hotId == id || (iconId != null && hotId == iconId);
                float radius = Math.Min(Ink.RadiusModule, r.Height / 2), cy = r.Y + r.Height / 2;
                float at = r.X + r.Width * value, ix = r.X + 25;
                p.Module(r, radius, hover ? p.T.FillHover : p.T.Fill);
                if (value > 0.001f) p.FillRoundSplit(r, radius, at, p.T.Accent, Color.Transparent);
                if (iconId != null)
                {
                    Hit(new RectangleF(r.X + 3, r.Y + 3, 44, r.Height - 6), iconId);
                    if (hotId == iconId) p.Circle(ix, cy, 16, pressId == iconId ? Ink.A(p.T.Text, 0.1f) : Ink.A(p.T.Text, 0.14f));
                }
                p.SplitIcon(glyph, 17f, at, p.T.OnAccent, p.T.Text, ix, cy);
                if (label != null) p.SplitText(label, Ink.Semi(13.5f), at, p.T.OnAccent, p.T.Text, r.X + 46, cy, r.Width - 110, StringAlignment.Near);
                if (tail != null) p.SplitText(tail, Ink.Semi(12.5f), at, Ink.A(p.T.OnAccent, 0.72f), p.T.Sub, r.Right - 16, cy, 60, StringAlignment.Far);
            }

            protected static float SliderValue(RectangleF r, PointF at) { return Ease.Clamp01((at.X - r.X) / r.Width); }

            // Name of an icon button, shown on hover
            protected void Tip(RectangleF r, string text)
            {
                tipText = text;
                tipAt = r;
            }

            void DrawTip()
            {
                var f = Ink.Semi(12f);
                float w = Math.Min(W - 16, p.Measure(tipText, f) + 22), hh = 26;
                float cx = Math.Max(8 + w / 2, Math.Min(W - 8 - w / 2, tipAt.X + tipAt.Width / 2));
                float top = tipAt.Y - 6 - hh;
                if (top < 6) top = tipAt.Bottom + 6;
                var r = new RectangleF(cx - w / 2, top, w, hh);
                p.FillRound(r, 9, Ink.A(Ink.Base.Bg, 0.92f));
                p.StrokeRound(r, 9, p.T.Line, 1f);
                p.Text(tipText, f, p.T.Text, cx, top + hh / 2, w - 22, StringAlignment.Center);
            }

            protected void Button(RectangleF r, string id, char glyph, string tip = null)
            {
                Hit(r, id);
                if (tip != null && hotId == id) Tip(r, tip);
                bool down = Down(id);
                var sq = Squish(id, r, 0.08f);
                if (down) r.Offset(0, 0.75f);
                if (hotId == id) p.FillRound(r, 10, down ? p.T.FillPressed : p.T.FillHover);
                p.Icon(glyph, 15f, hotId == id ? p.T.Text : p.T.Sub, r.X + r.Width / 2, r.Y + r.Height / 2);
                Unsquish(r, sq);
            }

            protected void Caption(string text, float x, float cy)
            {
                p.Text(text, Ink.Semi(14f), p.T.Text, x, cy, W - x - 20, StringAlignment.Near);
            }
        }
    }
}
