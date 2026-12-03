using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        sealed partial class PetWindow
        {
            PetWellnessBubble wellness;
            public bool WellnessOpen { get { return wellness != null; } }

            bool WellnessAllowed()
            {
                return Isle != null && !Isle.IsDisposed && Isle.PetOn && placed && !hidden && !closing &&
                    !Isle.PrompterOn && !Isle.QuietToast(View.Remind, 2) &&
                    (away == null || !away()) && !Native.IsFullscreenOn(monitor);
            }

            public bool TryWellness(RemindKind kind, string detail)
            {
                if (WellnessOpen || !WellnessAllowed() || !Visible || sheet == null || memDC == IntPtr.Zero ||
                    drawnX == int.MinValue) return false;

                PetWellnessBubble b = null;
                try
                {
                    var isle = Isle;
                    Action main = kind == RemindKind.Drink ? (Action)isle.Drank : null;
                    b = new PetWellnessBubble(kind, detail, scale, work.Width, WellnessAllowed, main, () => isle.Snooze(15));
                    if (!PositionWellness(b)) return false;
                    b.FormClosed += delegate
                    {
                        if (wellness != b) return;
                        wellness = null;
                        if (!isle.IsDisposed && (isle.toast == null || !IsReminder(isle.toast.View))) isle.StopRemind();
                        // Free to wander again once the user has dismissed the reminder
                        if (!closing && placed) { lastT = clock.Elapsed.TotalSeconds; Frame(); }
                    };
                    b.Show(this);
                    if (!b.Visible) return false;
                    wellness = b;
                    brain.Attending = true;
                    return true;
                }
                catch (Win32Exception ex)
                {
                    Log.Write("pet reminder: " + ex.Message);
                    return false;
                }
                catch (InvalidOperationException ex)
                {
                    Log.Write("pet reminder: " + ex.Message);
                    return false;
                }
                finally
                {
                    if (b != null && wellness != b) b.Dispose();
                }
            }

            public void CloseWellness(RemindKind kind = RemindKind.None)
            {
                if (wellness != null && (kind == RemindKind.None || wellness.Kind == kind)) wellness.Close();
            }

            bool PositionWellness(PetWellnessBubble b)
            {
                // Use the standing height for Y so hopping or breathing doesn't jiggle the buttons.
                int x = drawnX + cw / 2;
                int y = StandY - (BasePx - TopPx);
                return b.MoveAbove(work, new Point(x, y));
            }

            void PlaceWellness()
            {
                if (wellness != null && !PositionWellness(wellness)) CloseWellness();
            }
        }

        sealed class BubbleButton : KitButton
        {
            readonly float scale;
            readonly Color secRest, secHover, secPress, secDisabled, secText, secFaint;

            public BubbleButton(float scale, Color surface, Color secRest, Color secHover, Color secPress,
                Color secDisabled, Color secText, Color secFaint)
            {
                this.scale = scale > 0 ? scale : 1f;
                this.secRest = secRest;
                this.secHover = secHover;
                this.secPress = secPress;
                this.secDisabled = secDisabled;
                this.secText = secText;
                this.secFaint = secFaint;
                BackColor = surface.A == 255 ? surface : KitInk.Window;
                Cursor = Cursors.Hand;
            }

            protected override void OnEnabledChanged(EventArgs e)
            {
                Cursor = Enabled ? Cursors.Hand : Cursors.Default;
                base.OnEnabledChanged(e);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
                base.WndProc(ref m);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                KitInk.Smooth(g);
                var under = BackColor.A == 255 ? BackColor : KitInk.Under(this);
                g.Clear(under);
                float s = scale;
                var r = RingOn
                    ? new RectangleF(3.5f * s, 3.5f * s, Width - 7 * s, Height - 7 * s)
                    : new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
                float ht = Anim.Reduced ? (hovered ? 1f : 0f) : (hovered ? Math.Max(HoverFactor, 0.35f) : HoverFactor);
                float pt = Anim.Reduced ? (pressed ? 1f : 0f) : (pressed ? Math.Max(PressFactor, 0.65f) : PressFactor);
                bool hc = Ink.HighContrast;
                Color bg, fg;
                if (hc)
                {
                    KitInk.ButtonColors(Enabled, Primary || hovered || pressed, out bg, out fg);
                }
                else if (!Enabled)
                {
                    bg = secDisabled;
                    fg = secFaint;
                }
                else if (Primary)
                {
                    bg = KitInk.Deepen(KitInk.Accent, KitInk.OnAccent, Math.Max(ht * 0.1f, pt * 0.2f));
                    fg = KitInk.OnAccent;
                }
                else
                {
                    Color restOrHover = Ink.Mix(secRest, secHover, ht);
                    bg = Ink.Mix(restOrHover, secPress, pt);
                    fg = secText;
                }

                float radius = Radius(r, s);
                if (Ink.Tactile && !hc)
                {
                    SkiaKit.DrawButton(g, Width, Height, s, under, r, r, radius, bg, pt, Enabled, false, Color.Empty, RingOn);
                    float offX = Enabled ? 1.5f * s : 0f, offY = Enabled ? 2.2f * s : 0f;
                    var textRect = Enabled && pt > 0.01f
                        ? new RectangleF(r.X + offX * pt, r.Y + offY * pt, Math.Max(4f, r.Width - offX), Math.Max(4f, r.Height - offY))
                        : new RectangleF(r.X, r.Y, Math.Max(4f, r.Width - offX), Math.Max(4f, r.Height - offY));
                    KitInk.Draw(g, Text, Font, fg, textRect, ContentAlignment.MiddleCenter);
                    return;
                }

                if (pt > 0.01f && Enabled) r.Offset(0, 0.75f * s * pt);
                SkiaKit.DrawButton(g, Width, Height, s, under, r, r, radius, bg, pt, Enabled, hc, Enabled ? SystemColors.WindowText : fg, RingOn);
                KitInk.Draw(g, Text, Font, fg, r, ContentAlignment.MiddleCenter);
            }
        }

        sealed class PetWellnessBubble : Form
        {
            readonly float scale;
            readonly Timer timer = new Timer { Interval = 1000 };
            readonly Stopwatch clock = new Stopwatch();
            readonly Func<bool> allowed;
            readonly string detailText;
            readonly Font titleFont, detailFont, timeFont;
            readonly Rectangle titleRect, detailRect, timeRect, trackRect;
            readonly int bodyH, pad, eyeBtnW;
            readonly bool hasCountdown;
            readonly Color tint, sticker, timerTrack, fore, detailInk, secRest, secHover, secPress, secDisabled, secFaint, rim;
            readonly float rimWidth;
            Bitmap backdropCache;
            int cacheW, cacheH, cacheTailAt, cacheTailRoot;
            int tailAt = -1, tailRoot = -1, seconds = WellnessSeconds;

            // Hand-drawn at the same pixel rhythm as the dock pet: drop, eye, stretch.
            static readonly string[] Drop = {
                "...#...", "...##..", "..####.", ".##+##.", ".#+###.", ".#####.", "..###.."
            };
            static readonly string[] Eye = {
                ".......", "..###..", ".##+##.", "##+#+##", ".##+##.", "..###..", "......."
            };
            static readonly string[] Stretch = {
                "...#...", "#.....#", ".#...#.", "..###..", "...#...", "..#.#..", ".#...#."
            };

            public RemindKind Kind { get; private set; }
            int Px(float v) { return (int)Math.Round(v * scale); }

            public PetWellnessBubble(RemindKind kind, string detail, float scale, int availableWidth,
                Func<bool> allowed, Action main, Action later)
            {
                Kind = kind;
                this.scale = scale > 0 ? scale : 1f;
                this.allowed = allowed;
                detailText = detail ?? "";
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                AutoScaleMode = AutoScaleMode.None;
                DoubleBuffered = true;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

                bool hc = Ink.HighContrast;
                var tone = Ink.Base;
                bool dark = tone.IsDark;
                if (hc)
                {
                    tint = SystemColors.WindowText;
                    BackColor = SystemColors.Window;
                    fore = SystemColors.WindowText;
                    detailInk = SystemColors.WindowText;
                    sticker = SystemColors.ButtonFace;
                    timerTrack = SystemColors.ButtonFace;
                    secRest = SystemColors.ButtonFace;
                    secHover = SystemColors.Highlight;
                    secPress = SystemColors.Highlight;
                    secDisabled = SystemColors.ButtonFace;
                    secFaint = SystemColors.GrayText;
                    rim = SystemColors.WindowText;
                    rimWidth = Math.Max(1.25f, 1.5f * this.scale);
                }
                else
                {
                    tint = Ink.Label(kind == RemindKind.Drink ? "sky" :
                        kind == RemindKind.Eyes ? "violet" : "emerald", !dark);
                    if (Ink.Tactile)
                    {
                        BackColor = Ink.Mix(KitInk.Group, tint, dark ? 0.06f : 0.035f);
                        fore = KitInk.Text;
                        sticker = Ink.Mix(BackColor, tint, dark ? 0.19f : 0.14f);
                        timerTrack = Ink.Mix(BackColor, tint, dark ? 0.24f : 0.18f);
                        secRest = Ink.Mix(BackColor, fore, dark ? 0.11f : 0.065f);
                        secHover = Ink.Mix(BackColor, fore, dark ? 0.18f : 0.11f);
                        secPress = Ink.Mix(BackColor, fore, dark ? 0.24f : 0.16f);
                        secDisabled = Ink.Mix(BackColor, fore, dark ? 0.06f : 0.04f);
                        secFaint = EnforceContrast(Ink.Mix(BackColor, fore, dark ? 0.68f : 0.72f), secDisabled, 4.5);
                        rim = KitInk.InkEdge;
                        rimWidth = Math.Max(1.25f, 1.5f * this.scale);
                    }
                    else
                    {
                        BackColor = Ink.Mix(Ink.Mix(tone.Bg, tone.Text, dark ? 0.08f : 0.015f),
                            tint, dark ? 0.08f : 0.04f);
                        fore = Color.FromArgb(255, tone.Text.R, tone.Text.G, tone.Text.B);
                        sticker = Ink.Mix(BackColor, tint, dark ? 0.17f : 0.12f);
                        timerTrack = Ink.Mix(BackColor, tint, dark ? 0.22f : 0.18f);
                        secRest = Ink.Mix(BackColor, fore, dark ? 0.12f : 0.10f);
                        secHover = Ink.Mix(BackColor, fore, dark ? 0.19f : 0.16f);
                        secPress = Ink.Mix(BackColor, fore, dark ? 0.25f : 0.22f);
                        secDisabled = Ink.Mix(BackColor, fore, dark ? 0.06f : 0.05f);
                        secFaint = EnforceContrast(Ink.Mix(BackColor, fore, dark ? 0.66f : 0.69f), secDisabled, 4.5);
                        rim = Ink.Mix(BackColor, fore, dark ? 0.14f : 0.11f);
                        rimWidth = Math.Max(1f, this.scale);
                    }
                    detailInk = EnforceContrast(Ink.Mix(BackColor, fore, 0.78f), BackColor, 4.5);
                }

                Text = Title(kind);
                AccessibleName = Text;
                AccessibleDescription = detailText;

                int windowW = Math.Max(Px(246), Math.Min(Px(278), availableWidth - Px(12)));
                pad = Px(14);
                int width = windowW - 2 * pad;
                int textX = Px(52), textW = windowW - textX - pad;
                titleFont = Ink.Semi(Px(14.5f));
                detailFont = Ink.Text(Px(12));
                var btnFont = Ink.Semi(Px(12.5f));
                int btnH = KitInk.ControlH(btnFont, Px(36), this.scale);
                int titleH, detailH, primaryW, minSecW = 0;
                string primaryText = Lang.T(kind == RemindKind.Drink ? "+1 gelas" : "Selesai");
                string laterText = Lang.T("Tunda 15 menit");
                using (var dc = Graphics.FromHwnd(IntPtr.Zero))
                {
                    titleH = Math.Max(Px(22), WrappedHeight(dc, Text, titleFont, textW));
                    detailH = Math.Max(Px(19), WrappedHeight(dc, detailText, detailFont, textW));
                    primaryW = Math.Max(Px(84), Math.Min(Px(108), TextWidth(dc, primaryText, btnFont) + Px(28)));
                    if (kind != RemindKind.Eyes)
                        minSecW = Math.Max(Px(116), TextWidth(dc, laterText, btnFont) + Px(24));
                }

                int extra = titleH - Px(22) + detailH - Px(19);
                int extraBtn = Math.Max(0, btnH - Px(36));
                bodyH = Px(112) + extra + extraBtn;
                ClientSize = new Size(windowW, bodyH + Px(12));

                titleRect = new Rectangle(textX, Px(12), textW, titleH);
                detailRect = new Rectangle(textX, Px(12) + titleH, textW, detailH);

                int row = Px(62) + extra;
                SuspendLayout();
                if (kind == RemindKind.Eyes)
                {
                    hasCountdown = true;
                    eyeBtnW = primaryW;
                    timeFont = Ink.Semi(Px(15));
                    int timeH = Math.Max(Px(23), (int)Math.Ceiling(KitInk.LineH(timeFont, Px(23), this.scale)));
                    int timeW = Math.Max(Px(80), width - eyeBtnW - Px(14));
                    timeRect = new Rectangle(pad, row + Px(2), timeW, timeH);
                    int trackW = Math.Max(Px(88), ClientSize.Width - pad * 2 - eyeBtnW - Px(14));
                    trackRect = new Rectangle(pad, timeRect.Bottom + Px(5), trackW, Px(4));
                    AddAction(primaryText, ClientSize.Width - pad - eyeBtnW, row, eyeBtnW, btnH, btnFont, true, main, 0);
                }
                else
                {
                    primaryW = Math.Min(primaryW, Math.Max(Px(76), width - Px(8) - minSecW));
                    AddAction(primaryText, pad, row, primaryW, btnH, btnFont, true, main, 0);
                    AddAction(laterText, pad + primaryW + Px(8), row, width - primaryW - Px(8), btnH, btnFont, false, later, 1);
                }
                ResumeLayout(false);

                timer.Tick += delegate
                {
                    int left = SecondsLeft(clock.Elapsed.TotalSeconds);
                    if (left == 0 || !this.allowed()) { Close(); return; }
                    if (hasCountdown && seconds != left)
                    {
                        seconds = left;
                        Invalidate(Rectangle.Union(timeRect, Rectangle.Inflate(trackRect, 2, 2)));
                    }
                };
            }

            public static string Title(RemindKind kind)
            {
                return Lang.T(kind == RemindKind.Drink ? "Yuk, minum air!" :
                    kind == RemindKind.Eyes ? "Lihat jauh dulu, ya." : "Yuk, regangkan badan!");
            }

            public static int SecondsLeft(double elapsed)
            {
                return Math.Max(0, (int)Math.Ceiling(WellnessSeconds - elapsed));
            }

            static string SecondsText(int n) { return Lang.F("{0} detik", n); }

            static int TextWidth(Graphics dc, string text, Font font)
            {
                return TextRenderer.MeasureText(dc, text, font, Size.Empty,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            }

            static int WrappedHeight(Graphics dc, string text, Font font, int width)
            {
                return TextRenderer.MeasureText(dc, text, font, new Size(Math.Max(1, width), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            }

            void AddAction(string text, int x, int y, int width, int height, Font font, bool primary, Action action, int tabIndex)
            {
                var b = new BubbleButton(scale, BackColor, secRest, secHover, secPress, secDisabled, fore, secFaint)
                {
                    Text = text,
                    AccessibleName = text,
                    Primary = primary,
                    Font = font,
                    TabIndex = tabIndex,
                    Bounds = new Rectangle(x, y, width, height)
                };
                b.Click += delegate { Close(); if (action != null) action(); };
                Controls.Add(b);
            }

            void ClearBackdrop()
            {
                if (backdropCache != null) { backdropCache.Dispose(); backdropCache = null; }
            }

            Bitmap EnsureBackdrop()
            {
                int w = ClientSize.Width, h = ClientSize.Height;
                if (w <= 1 || h <= 1) return null;
                if (backdropCache != null && cacheW == w && cacheH == h && cacheTailAt == tailAt && cacheTailRoot == tailRoot)
                    return backdropCache;

                ClearBackdrop();
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    KitInk.Smooth(g);
                    g.Clear(BackColor);

                    float inset = Math.Max(0.75f, 0.85f * scale);
                    var bodyRect = new RectangleF(inset, inset, w - 2 * inset, bodyH - 2 * inset);
                    SkiaKit.DrawSpeechBubble(g, bodyRect, Math.Max(0, Px(Ink.RadiusCard) - inset), BackColor, rim, rimWidth,
                        tailRoot, tailAt, Px(10), bodyH - inset, h - inset, scale);

                    bool hc = Ink.HighContrast;
                    Color stickerEdge = hc ? SystemColors.WindowText : Ink.Tactile ? KitInk.InkEdge : Color.Empty;
                    float stickerEdgeW = hc ? 1f : 1.15f * scale;
                    SkiaKit.DrawSquircleBox(g, new RectangleF(pad, Px(16), Px(30), Px(30)), Px(9), sticker, stickerEdge, stickerEdgeW);

                    var mark = Kind == RemindKind.Drink ? Drop : Kind == RemindKind.Eyes ? Eye : Stretch;
                    // Draw on whole screen pixels so the miniature stays crisp at fractional DPI.
                    int unit = Math.Max(1, (int)Math.Round(2 * scale));
                    int x = pad + Px(15) - 7 * unit / 2, y = Px(31) - 7 * unit / 2;
                    SkiaKit.DrawPixelSprite(g, mark, x, y, unit, tint, sticker);

                    KitInk.DrawWrap(g, Text, titleFont, fore, BackColor, titleRect, ContentAlignment.MiddleLeft);
                    KitInk.DrawWrap(g, detailText, detailFont, detailInk, BackColor, detailRect, ContentAlignment.MiddleLeft);
                }
                KitInk.FixOpaqueAlpha(bmp, new List<RectangleF> { titleRect, detailRect });
                backdropCache = bmp;
                cacheW = w;
                cacheH = h;
                cacheTailAt = tailAt;
                cacheTailRoot = tailRoot;
                return bmp;
            }

            protected override void OnPaintBackground(PaintEventArgs e) { }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                var cache = EnsureBackdrop();
                if (cache != null)
                    SkiaKit.BlitUnscaled(g, cache, 0, 0);
                else
                    g.Clear(BackColor);

                if (!hasCountdown) return;
                KitInk.Smooth(g);
                KitInk.Draw(g, SecondsText(seconds), timeFont, fore, BackColor, timeRect, ContentAlignment.MiddleLeft);
                var fill = new RectangleF(trackRect.X, trackRect.Y, trackRect.Width * seconds / (float)WellnessSeconds, trackRect.Height);
                bool hc = Ink.HighContrast;
                SkiaKit.DrawSquircleBox(g, trackRect, trackRect.Height / 2f, timerTrack, hc ? SystemColors.WindowText : Color.Empty, 1f);
                if (fill.Width > 0.5f)
                    SkiaKit.DrawSquircleBox(g, fill, Math.Min(fill.Height, fill.Width) / 2f, hc ? SystemColors.Highlight : tint);
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData == Keys.Escape) { Close(); return true; }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            // Clamp the body to the monitor; keep the tail aligned with the pet as it walks.
            public static Rectangle BoundsAbove(Rectangle area, Point anchor, Size size, int margin)
            {
                int left = area.Left + margin, right = area.Right - margin - size.Width;
                int top = anchor.Y - margin - size.Height;
                if (right < left || top < area.Top + margin || top + size.Height > area.Bottom - margin)
                    return Rectangle.Empty;
                return new Rectangle(Math.Max(left, Math.Min(right, anchor.X - size.Width / 2)), top, size.Width, size.Height);
            }

            public bool MoveAbove(Rectangle area, Point anchor)
            {
                var r = BoundsAbove(area, anchor, Size, Px(6));
                if (r.IsEmpty) return false;
                int tip = Math.Max(Px(8), Math.Min(r.Width - Px(8), anchor.X - r.Left));
                if (tip != tailAt)
                {
                    tailAt = tip;
                    int half = Px(10);
                    tailRoot = Math.Max(Px(26) + half, Math.Min(r.Width - Px(26) - half, tip));
                    using (var path = Ink.Round(new RectangleF(0, 0, r.Width, bodyH), Px(Ink.RadiusCard)))
                    using (var tail = new GraphicsPath())
                    {
                        int join = bodyH - Px(3), end = r.Height;
                        tail.AddBezier(tailRoot - Px(11), join, tailRoot - Px(3), join + Px(2),
                            tip - Px(3), end - Px(1), tip, end);
                        tail.AddBezier(tip, end, tip + Px(3), end - Px(1),
                            tailRoot + Px(3), join + Px(2), tailRoot + Px(11), join);
                        tail.CloseFigure();
                        var old = Region;
                        var shape = new Region(path);
                        shape.Union(tail);
                        Region = shape;
                        if (old != null) old.Dispose();
                    }
                    ClearBackdrop();
                    Invalidate();
                }
                if (Bounds != r) Bounds = r;
                return true;
            }

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST
                        | Native.WS_EX_COMPOSITED;
                    return cp;
                }
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
                base.WndProc(ref m);
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                // Synchronously composite the bubble and every child button on frame 0 so no
                // hollow cutouts or late-arriving buttons can ever reach the screen.
                Native.RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero,
                    Native.RDW_INVALIDATE | Native.RDW_UPDATENOW | Native.RDW_ALLCHILDREN);
                clock.Start();
                timer.Start();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    ClearBackdrop();
                    timer.Dispose();
                }
                base.Dispose(disposing);
            }
        }
    }
}
