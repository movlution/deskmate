using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using SkiaSharp;

namespace Deskmate
{
    // Values travel in the "prank" packet; add new ones at the end
    enum PetPrank { Fire = 0, Crack = 1, Paint = 2, Snow = 3 }

    // One prank per friend per Cooldown. The sender locks its buttons with it, and the receiver
    // applies the same rule per sender, so a modified client still can't spam.
    sealed class PetPrankGate
    {
        public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(30);
        readonly Dictionary<string, DateTime> readyAt = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        public int SecondsLeft(string key, DateTime nowUtc)
        {
            DateTime at;
            if (string.IsNullOrEmpty(key) || !readyAt.TryGetValue(key, out at) || at <= nowUtc) return 0;
            return (int)Math.Ceiling((at - nowUtc).TotalSeconds);
        }

        // True and starts the cooldown when key is free; false while it is still cooling down
        public bool TryUse(string key, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(key) || SecondsLeft(key, nowUtc) > 0) return false;
            readyAt[key] = nowUtc + Cooldown;
            return true;
        }
    }

    // Harmless mischief a friend's pet plays on this screen: a click-through overlay that never
    // takes focus or the pointer, and clears itself after a few seconds.
    partial class Island
    {
        PetPrankOverlay prankOverlay;
        DateTime prankUntilUtc = DateTime.MinValue;
        // Pranks this device sent, by target friend, and received, by sender
        readonly PetPrankGate prankSent = new PetPrankGate();
        readonly PetPrankGate prankReceived = new PetPrankGate();

        int PrankWait(string peerId) { return prankSent.SecondsLeft(peerId, DateTime.UtcNow); }

        internal bool PetAllowPranks { get { return settings.GetBool("pet.link.prank", true); } }

        static bool IsPrank(int kind) { return kind >= 0 && kind <= (int)PetPrank.Snow; }

        static string PrankLabel(PetPrank kind)
        {
            switch (kind)
            {
                case PetPrank.Fire: return Lang.T("Bakar");
                case PetPrank.Crack: return Lang.T("Retakkan");
                case PetPrank.Paint: return Lang.T("Lempar cat");
                default: return Lang.T("Bekukan");
            }
        }

        static string PrankLine(PetPrank kind)
        {
            switch (kind)
            {
                case PetPrank.Fire: return Lang.T("Membakar layarmu!");
                case PetPrank.Crack: return Lang.T("Meretakkan layarmu!");
                case PetPrank.Paint: return Lang.T("Melempar cat ke layarmu!");
                default: return Lang.T("Membekukan layarmu!");
            }
        }

        void SendPetPrank(string peerId, PetPrank kind)
        {
            if (petRoom == null || petRoom.Mode != PetRoomMode.Connected || string.IsNullOrEmpty(peerId)) return;
            if (!prankSent.TryUse(peerId, DateTime.UtcNow)) return;
            petRoom.SendPrank(peerId, (int)kind);
            if (pet != null && !pet.IsDisposed) pet.PopEmote(PetEmote.Bang);
            PetWindow win;
            if (remotePets.TryGetValue(peerId, out win) && !win.IsDisposed)
            {
                if (pet != null && !pet.IsDisposed) pet.FacePoint(win.DrawnCenterX);
                win.PopEmote(PetEmote.Bang);
            }
        }

        void OnRemotePrankReceived(string peerId, int kind)
        {
            if (!IsPrank(kind) || !PetAllowPranks || !PetOn) return;
            PetWindow win;
            if (!remotePets.TryGetValue(peerId, out win) || win.IsDisposed) return;
            // One at a time, with a short breather, so a room can't stack them up
            if (DateTime.UtcNow < prankUntilUtc) return;
            if (prankOverlay != null && !prankOverlay.IsDisposed) return;
            // Each friend waits out the cooldown between pranks, whatever their app allows
            if (!prankReceived.TryUse(peerId, DateTime.UtcNow)) return;

            var p = (PetPrank)kind;
            PetPeerProfile prof;
            string sender = remoteProfiles.TryGetValue(peerId, out prof) ? prof.Name : (win.PeerName ?? Lang.T("Teman"));
            win.PopEmote(PetEmote.Bang);
            win.ShowChatBubble(sender, PrankLine(p), Sharing, () => OpenPetChatInput(win));

            // Never over a shared screen, while Deskmate is hidden, or for reduced motion
            if (Sharing || dormant || hiddenByUser || Anim.Reduced) return;
            var dock = dockWin != null && !dockWin.IsDisposed ? dockWin : null;
            var screen = dock != null && dock.PetScreen != null ? dock.PetScreen : ChosenScreen();
            if (screen == null) return;
            prankUntilUtc = DateTime.UtcNow.AddSeconds(PetPrankOverlay.Duration + 4);
            try
            {
                prankOverlay = new PetPrankOverlay(p, screen.Bounds, peerId.GetHashCode() ^ Environment.TickCount);
                prankOverlay.FormClosed += delegate { prankOverlay = null; };
                prankOverlay.Play();
            }
            catch (Exception ex)
            {
                Log.Write("pet prank: " + ex.Message);
                if (prankOverlay != null && !prankOverlay.IsDisposed) prankOverlay.Dispose();
                prankOverlay = null;
            }
        }

        void ClosePrankOverlay()
        {
            if (prankOverlay != null && !prankOverlay.IsDisposed) prankOverlay.Close();
            prankOverlay = null;
        }

        sealed class PetPrankOverlay : Form
        {
            public const double Duration = 6.0;
            const double FadeIn = 0.25, FadeOut = 1.1;

            readonly PetPrank kind;
            readonly Rectangle area;
            readonly Random rng;
            readonly float k;
            readonly Stopwatch clock = new Stopwatch();
            readonly Timer timer = new Timer { Interval = 33 };
            IntPtr memDC, dib, oldBmp, bits;
            SKSurface skSurface;
            SKCanvas skCanvas;
            readonly SKPaint fillPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
            readonly SKPaint strokePaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Butt, StrokeJoin = SKStrokeJoin.Round };
            readonly SKPaint gradPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
            double lastT;
            int staticStage = -1;

            public PetPrankOverlay(PetPrank kind, Rectangle screen, int seed)
            {
                this.kind = kind;
                rng = new Random(seed);
                // The fire only needs the lower part of the screen, which keeps the bitmap small
                area = kind == PetPrank.Fire
                    ? new Rectangle(screen.Left, screen.Bottom - screen.Height * 11 / 20, screen.Width, screen.Height * 11 / 20)
                    : screen;
                k = Math.Max(0.5f, screen.Height / 1080f);

                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                AutoScaleMode = AutoScaleMode.None;
                Text = "Deskmate prank";
                Bounds = area;
                timer.Tick += delegate { Tick(); };

                switch (kind)
                {
                    case PetPrank.Crack: SetupCracks(); break;
                    case PetPrank.Paint: SetupPaint(); break;
                    case PetPrank.Snow: SetupSnow(); break;
                }
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    // Layered + transparent: every click, scroll and hover passes to the windows underneath
                    cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE |
                                  Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
                    return cp;
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; } // HTTRANSPARENT
                if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
                base.WndProc(ref m);
            }

            public void Play()
            {
                Build();
                CreateHandle();
                clock.Start();
                Render(0);
                Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
                Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                timer.Start();
            }

            void Build()
            {
                int w = Math.Max(1, area.Width), h = Math.Max(1, area.Height);
                var bmi = new Native.BITMAPINFOHEADER
                {
                    biSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER)),
                    biWidth = w,
                    biHeight = -h,
                    biPlanes = 1,
                    biBitCount = 32
                };
                IntPtr screen = Native.GetDC(IntPtr.Zero);
                memDC = Native.CreateCompatibleDC(screen);
                Native.ReleaseDC(IntPtr.Zero, screen);
                dib = Native.CreateDIBSection(memDC, ref bmi, 0, out bits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero || bits == IntPtr.Zero) throw new InvalidOperationException("no bitmap for the overlay");
                oldBmp = Native.SelectObject(memDC, dib);
                var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
                skSurface = SKSurface.Create(info, bits, w * 4);
                if (skSurface == null) throw new InvalidOperationException("no Skia surface for the overlay");
                skCanvas = skSurface.Canvas;
            }

            void Tick()
            {
                if (IsDisposed) return;
                double t = clock.Elapsed.TotalSeconds;
                if (t >= Duration) { Close(); return; }
                Render(t);
            }

            void Render(double t)
            {
                if (skCanvas == null) return;
                float dt = (float)Math.Max(0, Math.Min(0.1, t - lastT));
                lastT = t;
                bool redraw = true;
                switch (kind)
                {
                    case PetPrank.Fire: DrawFire(t, dt); break;
                    case PetPrank.Crack: redraw = DrawCracks(t); break;
                    case PetPrank.Paint: DrawPaint(t); break;
                    default: DrawSnow(t, dt); break;
                }
                if (redraw) skCanvas.Flush();

                double fade = Math.Min(1, t / FadeIn) * Math.Min(1, Math.Max(0, (Duration - t) / FadeOut));
                var dst = new Native.POINT(area.Left, area.Top);
                var src = new Native.POINT(0, 0);
                var size = new Native.SIZE(area.Width, area.Height);
                var blend = new Native.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = (byte)Math.Round(255 * fade), AlphaFormat = 1 };
                Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, memDC, ref src, 0, ref blend, Native.ULW_ALPHA);
            }

            float R(float a, float b) { return a + (float)rng.NextDouble() * (b - a); }

            // ---- Fire: flames licking up from the bottom edge, with embers ----

            struct Flame { public float X, Y, Vx, Vy, Size, Life, Max, Phase; public bool Ember; }
            readonly List<Flame> flames = new List<Flame>();
            float spawnDebt;

            void DrawFire(double t, float dt)
            {
                int w = area.Width, h = area.Height;
                // Grows for a second, then the fire runs out of fuel near the end
                float fuel = (float)(Math.Min(1, t / 1.0) * Math.Min(1, Math.Max(0, (Duration - 0.8 - t) / 1.2)));
                spawnDebt += dt * 480f * (w / 1920f) * fuel;
                while (spawnDebt >= 1 && flames.Count < 900)
                {
                    spawnDebt -= 1;
                    bool ember = rng.NextDouble() < 0.12;
                    flames.Add(new Flame
                    {
                        X = R(-20 * k, w + 20 * k),
                        Y = h + R(0, 18 * k),
                        Vx = R(-14, 14) * k,
                        Vy = -(ember ? R(220, 420) : R(110, 240)) * k * (0.6f + 0.4f * fuel),
                        Size = ember ? R(2.5f, 5f) * k : R(36, 80) * k,
                        Max = ember ? R(1.4f, 2.4f) : R(0.7f, 1.35f),
                        Phase = R(0, 6.28f),
                        Ember = ember
                    });
                }
                if (spawnDebt > 1) spawnDebt = 1;

                skCanvas.Clear(SKColors.Transparent);
                // Heat glow along the bottom
                int glowH = Math.Max(2, (int)(h * (0.35f + 0.25f * fuel)));
                var glowRect = new SKRect(0, h - glowH, w, h);
                using (var sh = SKShader.CreateLinearGradient(new SKPoint(0, h - glowH - 1), new SKPoint(0, h + 1),
                    new[] { new SKColor(255, 90, 10, 0), new SKColor(255, 110, 20, (byte)(170 * fuel + 30)) },
                    new[] { 0f, 1f }, SKShaderTileMode.Clamp))
                {
                    gradPaint.Shader = sh;
                    skCanvas.DrawRect(glowRect, gradPaint);
                    gradPaint.Shader = null;
                }

                float flick = (float)t * 7f;
                for (int i = flames.Count - 1; i >= 0; i--)
                {
                    var f = flames[i];
                    f.Life += dt;
                    if (f.Life >= f.Max || f.Y < -f.Size) { flames.RemoveAt(i); continue; }
                    f.X += (f.Vx + (float)Math.Sin(flick + f.Phase) * 26 * k) * dt;
                    f.Y += f.Vy * dt;
                    flames[i] = f;
                    float u = f.Life / f.Max;
                    if (f.Ember)
                    {
                        fillPaint.Color = new SKColor(255, 220, 120, (byte)Math.Max(0, Math.Min(255, (int)(240 * (1 - u)))));
                        skCanvas.DrawOval(new SKRect(f.X, f.Y, f.X + f.Size, f.Y + f.Size), fillPaint);
                        continue;
                    }
                    float s = f.Size * (1 - 0.65f * u);
                    fillPaint.Color = FlameColor(u);
                    skCanvas.DrawOval(new SKRect(f.X - s / 2, f.Y - s, f.X + s / 2, f.Y + s), fillPaint);
                }
            }

            // White-yellow core, through orange and red, into thin smoke
            static SKColor FlameColor(float u)
            {
                if (u < 0.18f) return Lerp(new SKColor(255, 245, 190, 210), new SKColor(255, 190, 60, 200), u / 0.18f);
                if (u < 0.45f) return Lerp(new SKColor(255, 190, 60, 200), new SKColor(255, 105, 20, 175), (u - 0.18f) / 0.27f);
                if (u < 0.75f) return Lerp(new SKColor(255, 105, 20, 175), new SKColor(200, 40, 15, 120), (u - 0.45f) / 0.3f);
                return Lerp(new SKColor(200, 40, 15, 120), new SKColor(50, 35, 30, 0), (u - 0.75f) / 0.25f);
            }

            static SKColor Lerp(SKColor a, SKColor b, float t)
            {
                t = Math.Max(0, Math.Min(1, t));
                return new SKColor(
                    (byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t),
                    (byte)(a.Blue + (b.Blue - a.Blue) * t), (byte)(a.Alpha + (b.Alpha - a.Alpha) * t));
            }

            // ---- Cracked glass: two hits, drawn once each ----

            sealed class Impact { public SKPoint At; public List<SKPath> Paths = new List<SKPath>(); public List<SKPath> Shards = new List<SKPath>(); public double When; }
            readonly List<Impact> impacts = new List<Impact>();

            static SKPath PolylinePath(List<SKPoint> pts, bool closed)
            {
                using (var pb = new SKPathBuilder())
                {
                    pb.MoveTo(pts[0]);
                    for (int i = 1; i < pts.Count; i++) pb.LineTo(pts[i]);
                    if (closed) pb.Close();
                    return pb.Detach();
                }
            }

            void SetupCracks()
            {
                for (int n = 0; n < 2; n++)
                {
                    var imp = new Impact
                    {
                        At = new SKPoint(R(area.Width * 0.2f, area.Width * 0.8f), R(area.Height * 0.2f, area.Height * 0.75f)),
                        When = n * 0.7
                    };
                    int rays = rng.Next(13, 20);
                    float baseAng = R(0, 6.28f);
                    var angles = new float[rays];
                    var lens = new float[rays];
                    for (int i = 0; i < rays; i++)
                    {
                        angles[i] = baseAng + i * 6.2832f / rays + R(-0.18f, 0.18f);
                        lens[i] = R(220, 720) * k * (n == 0 ? 1f : 0.7f);
                        var pts = new List<SKPoint> { imp.At };
                        float a = angles[i], d = 0;
                        while (d < lens[i])
                        {
                            d += R(22, 60) * k;
                            a += R(-0.22f, 0.22f);
                            pts.Add(new SKPoint(imp.At.X + (float)Math.Cos(a) * d, imp.At.Y + (float)Math.Sin(a) * d));
                        }
                        imp.Paths.Add(PolylinePath(pts, false));
                        if (pts.Count >= 3) imp.Shards.Add(PolylinePath(new List<SKPoint> { pts[0], pts[1], pts[2] }, true));
                    }
                    // Jagged rings joining the rays at a few distances
                    float[] radii = { 28 * k, 70 * k, 140 * k, 230 * k };
                    foreach (float r in radii)
                    {
                        var ring = new List<SKPoint>();
                        for (int i = 0; i < rays; i++)
                        {
                            if (lens[i] < r) { if (ring.Count > 1) imp.Paths.Add(PolylinePath(ring, false)); ring = new List<SKPoint>(); continue; }
                            float rr = r * R(0.85f, 1.15f);
                            ring.Add(new SKPoint(imp.At.X + (float)Math.Cos(angles[i]) * rr, imp.At.Y + (float)Math.Sin(angles[i]) * rr));
                        }
                        if (ring.Count > 1)
                        {
                            bool close = ring.Count == rays;
                            imp.Paths.Add(PolylinePath(ring, close));
                        }
                    }
                    impacts.Add(imp);
                }
            }

            bool DrawCracks(double t)
            {
                int stage = 0;
                for (int i = 0; i < impacts.Count; i++) if (t >= impacts[i].When) stage = i + 1;
                if (stage == staticStage) return false;
                staticStage = stage;
                skCanvas.Clear(SKColors.Transparent);
                for (int n = 0; n < stage; n++)
                {
                    var imp = impacts[n];
                    float c = 16 * k;
                    fillPaint.Color = new SKColor(20, 24, 30, 90);
                    skCanvas.DrawOval(new SKRect(imp.At.X - c / 2, imp.At.Y - c / 2, imp.At.X + c / 2, imp.At.Y + c / 2), fillPaint);
                    fillPaint.Color = new SKColor(255, 255, 255, 40);
                    foreach (var shard in imp.Shards) skCanvas.DrawPath(shard, fillPaint);

                    strokePaint.Color = new SKColor(0, 0, 0, 110);
                    strokePaint.StrokeWidth = 3.2f * k;
                    foreach (var path in imp.Paths) skCanvas.DrawPath(path, strokePaint);
                    strokePaint.Color = new SKColor(255, 255, 255, 225);
                    strokePaint.StrokeWidth = 1.3f * k;
                    foreach (var path in imp.Paths) skCanvas.DrawPath(path, strokePaint);
                }
                return true;
            }

            // ---- Paint: splats thrown one after another, dripping down ----

            sealed class Splat { public double When; public SKPoint At; public float Size; public SKColor Color; public SKPath BlobPath; public SKRect[] Drops; public float[] DripX, DripW, DripLen; }
            readonly List<Splat> splats = new List<Splat>();

            static SKPath ClosedSplinePath(SKPoint[] pts, float tension)
            {
                int n = pts.Length;
                float factor = tension / 3f;
                using (var pb = new SKPathBuilder())
                {
                    pb.MoveTo(pts[0]);
                    for (int i = 0; i < n; i++)
                    {
                        var pPrev = pts[(i - 1 + n) % n];
                        var p0 = pts[i];
                        var p1 = pts[(i + 1) % n];
                        var p2 = pts[(i + 2) % n];
                        var c1 = new SKPoint(p0.X + (p1.X - pPrev.X) * factor, p0.Y + (p1.Y - pPrev.Y) * factor);
                        var c2 = new SKPoint(p1.X - (p2.X - p0.X) * factor, p1.Y - (p2.Y - p0.Y) * factor);
                        pb.CubicTo(c1, c2, p1);
                    }
                    pb.Close();
                    return pb.Detach();
                }
            }

            void SetupPaint()
            {
                SKColor[] palette =
                {
                    new SKColor(255, 70, 140, 235), new SKColor(120, 220, 60, 235), new SKColor(40, 190, 255, 235),
                    new SKColor(160, 80, 255, 235), new SKColor(255, 205, 40, 235), new SKColor(255, 120, 30, 235)
                };
                int count = 7;
                for (int n = 0; n < count; n++)
                {
                    var s = new Splat
                    {
                        When = n * 0.32,
                        At = new SKPoint(R(area.Width * 0.08f, area.Width * 0.92f), R(area.Height * 0.08f, area.Height * 0.8f)),
                        Size = R(70, 150) * k,
                        Color = palette[rng.Next(palette.Length)]
                    };
                    int pts = 22;
                    var blob = new SKPoint[pts];
                    for (int i = 0; i < pts; i++)
                    {
                        float a = i * 6.2832f / pts;
                        float r = s.Size * (i % 2 == 0 ? R(0.75f, 1.25f) : R(0.55f, 0.9f));
                        if (rng.NextDouble() < 0.2) r *= 1.45f;
                        blob[i] = new SKPoint((float)Math.Cos(a) * r, (float)Math.Sin(a) * r);
                    }
                    s.BlobPath = ClosedSplinePath(blob, 0.35f);
                    int drops = rng.Next(8, 15);
                    s.Drops = new SKRect[drops];
                    for (int i = 0; i < drops; i++)
                    {
                        float a = R(0, 6.28f), d = s.Size * R(1.3f, 2.4f), r = s.Size * R(0.05f, 0.16f);
                        float cx = (float)Math.Cos(a) * d, cy = (float)Math.Sin(a) * d;
                        s.Drops[i] = new SKRect(cx - r, cy - r, cx + r, cy + r);
                    }
                    int drips = rng.Next(2, 5);
                    s.DripX = new float[drips]; s.DripW = new float[drips]; s.DripLen = new float[drips];
                    for (int i = 0; i < drips; i++)
                    {
                        s.DripX[i] = R(-0.6f, 0.6f) * s.Size;
                        s.DripW[i] = R(0.12f, 0.22f) * s.Size;
                        s.DripLen[i] = R(1.2f, 3.2f) * s.Size;
                    }
                    splats.Add(s);
                }
            }

            void DrawPaint(double t)
            {
                skCanvas.Clear(SKColors.Transparent);
                foreach (var s in splats)
                {
                    double age = t - s.When;
                    if (age < 0) continue;
                    // Pops slightly past full size, then settles
                    float pop = age < 0.12 ? (float)(age / 0.12) * 1.12f : age < 0.22 ? 1.12f - (float)((age - 0.12) / 0.1) * 0.12f : 1f;
                    if (pop < 0.05f) continue;
                    skCanvas.Save();
                    skCanvas.Translate(s.At.X, s.At.Y);
                    skCanvas.Scale(pop, pop);
                    fillPaint.Color = s.Color;
                    float grow = (float)Math.Min(1, Math.Max(0, (age - 0.2) / 3.0));
                    grow = 1 - (1 - grow) * (1 - grow);
                    for (int i = 0; i < s.DripX.Length; i++)
                    {
                        float len = s.DripLen[i] * grow, w = s.DripW[i];
                        if (len <= 1) continue;
                        skCanvas.DrawRect(s.DripX[i] - w / 2, 0, w, len, fillPaint);
                        skCanvas.DrawOval(new SKRect(s.DripX[i] - w * 0.65f, len - w * 0.65f, s.DripX[i] + w * 0.65f, len + w * 0.65f), fillPaint);
                    }
                    skCanvas.DrawPath(s.BlobPath, fillPaint);
                    foreach (var d in s.Drops) skCanvas.DrawOval(d, fillPaint);
                    fillPaint.Color = new SKColor(255, 255, 255, 70);
                    skCanvas.DrawOval(new SKRect(-s.Size * 0.45f, -s.Size * 0.5f, -s.Size * 0.05f, -s.Size * 0.22f), fillPaint);
                    skCanvas.Restore();
                }
            }

            // ---- Snow: flakes drifting down while frost creeps in from the edges ----

            struct Flake { public float X, Y, Vy, Size, Phase, Sway; }
            Flake[] flakes;

            void SetupSnow()
            {
                int n = (int)Math.Min(700, 320 * (area.Width / 1920f) * (area.Height / 1080f) + 60);
                flakes = new Flake[n];
                for (int i = 0; i < n; i++)
                    flakes[i] = new Flake
                    {
                        X = R(0, area.Width),
                        Y = R(-area.Height * 0.5f, area.Height),
                        Vy = R(70, 190) * k,
                        Size = R(2.5f, 8f) * k,
                        Phase = R(0, 6.28f),
                        Sway = R(10, 40) * k
                    };
            }

            void DrawSnow(double t, float dt)
            {
                int w = area.Width, h = area.Height;
                skCanvas.Clear(SKColors.Transparent);
                float frost = (float)Math.Min(1, t / 2.5);
                int edge = Math.Max(2, (int)(Math.Min(w, h) * (0.06f + 0.1f * frost)));
                byte a = (byte)Math.Max(0, Math.Min(255, (int)(150 * frost)));
                FillEdge(new SKRect(0, 0, w, edge), a, false, false);
                FillEdge(new SKRect(0, h - edge, w, h), a, false, true);
                FillEdge(new SKRect(0, 0, edge, h), a, true, false);
                FillEdge(new SKRect(w - edge, 0, w, h), a, true, true);

                fillPaint.Color = new SKColor(255, 255, 255, 225);
                for (int i = 0; i < flakes.Length; i++)
                {
                    var f = flakes[i];
                    f.Y += f.Vy * dt;
                    if (f.Y > h + 10) { f.Y = -10; f.X = R(0, w); }
                    flakes[i] = f;
                    if (f.Y < -f.Size) continue;
                    float x = f.X + (float)Math.Sin(t * 1.6 + f.Phase) * f.Sway;
                    skCanvas.DrawOval(new SKRect(x, f.Y, x + f.Size, f.Y + f.Size), fillPaint);
                }
            }

            void FillEdge(SKRect r, byte alpha, bool horizontal, bool towardEnd)
            {
                if (r.Width <= 0 || r.Height <= 0 || alpha == 0) return;
                var ice = new SKColor(215, 240, 255, alpha);
                var clear = new SKColor(215, 240, 255, 0);
                SKPoint p0 = horizontal ? new SKPoint(r.Left - 1f, 0) : new SKPoint(0, r.Top - 1f);
                SKPoint p1 = horizontal ? new SKPoint(r.Right + 1f, 0) : new SKPoint(0, r.Bottom + 1f);
                using (var sh = SKShader.CreateLinearGradient(p0, p1,
                    new[] { towardEnd ? clear : ice, towardEnd ? ice : clear }, new[] { 0f, 1f }, SKShaderTileMode.Clamp))
                {
                    gradPaint.Shader = sh;
                    skCanvas.DrawRect(r, gradPaint);
                    gradPaint.Shader = null;
                }
            }

            protected override void OnFormClosed(FormClosedEventArgs e)
            {
                timer.Stop();
                Free();
                base.OnFormClosed(e);
            }

            void Free()
            {
                skCanvas = null;
                if (skSurface != null) { skSurface.Dispose(); skSurface = null; }
                fillPaint.Dispose();
                strokePaint.Dispose();
                gradPaint.Dispose();
                foreach (var imp in impacts)
                {
                    foreach (var p in imp.Paths) p.Dispose();
                    foreach (var sh in imp.Shards) sh.Dispose();
                }
                impacts.Clear();
                foreach (var s in splats)
                    if (s.BlobPath != null) { s.BlobPath.Dispose(); s.BlobPath = null; }
                splats.Clear();
                if (memDC != IntPtr.Zero)
                {
                    if (oldBmp != IntPtr.Zero) Native.SelectObject(memDC, oldBmp);
                    Native.DeleteDC(memDC);
                    memDC = IntPtr.Zero;
                }
                if (dib != IntPtr.Zero) { Native.DeleteObject(dib); dib = IntPtr.Zero; }
                bits = IntPtr.Zero;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) timer.Dispose();
                Free();
                base.Dispose(disposing);
            }
        }
    }
}
