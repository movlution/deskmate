using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        // Speech bubble above a pet for incoming/outgoing multiplayer chat messages.
        sealed class PetChatBubble : Form
        {
            readonly float scale;
            readonly Timer timer = new Timer { Interval = 250 };
            readonly Func<bool> allowed;
            readonly Action onReply;
            readonly string senderName, bodyText;
            readonly Font nameFont, msgFont;
            readonly Rectangle nameRect, msgRect;
            readonly int bodyH, pad;
            readonly Color fore, accent, rim;
            readonly float rimWidth;
            Bitmap backdropCache;
            int cacheW, cacheH, cacheTailAt, cacheTailRoot;
            int tailAt = -1, tailRoot = -1;
            double remainingSec;
            bool hovered;

            int Px(float v) { return (int)Math.Round(v * scale); }

            public PetChatBubble(string sender, string text, bool masked, float scale, int availableWidth,
                Func<bool> allowed, Action onReply)
            {
                this.scale = scale > 0 ? scale : 1f;
                this.allowed = allowed;
                this.onReply = onReply;

                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                AutoScaleMode = AutoScaleMode.None;
                DoubleBuffered = true;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Cursor = onReply != null ? Cursors.Hand : Cursors.Default;

                bool hc = Ink.HighContrast;
                var tone = Ink.Base;
                bool dark = tone.IsDark;
                if (hc)
                {
                    BackColor = SystemColors.Window;
                    fore = SystemColors.WindowText;
                    accent = SystemColors.WindowText;
                    rim = SystemColors.WindowText;
                    rimWidth = Math.Max(1.25f, 1.5f * this.scale);
                }
                else
                {
                    Color rawAccent = tone.Accent;
                    if (Ink.Tactile)
                    {
                        BackColor = Ink.Mix(KitInk.Group, rawAccent, dark ? 0.06f : 0.03f);
                        fore = KitInk.Text;
                        rim = KitInk.InkEdge;
                        rimWidth = Math.Max(1.25f, 1.5f * this.scale);
                    }
                    else
                    {
                        BackColor = Ink.Mix(Ink.Mix(tone.Bg, tone.Text, dark ? 0.08f : 0.015f), rawAccent, dark ? 0.07f : 0.03f);
                        fore = Color.FromArgb(255, tone.Text.R, tone.Text.G, tone.Text.B);
                        rim = Ink.Mix(BackColor, fore, dark ? 0.16f : 0.12f);
                        rimWidth = Math.Max(1f, this.scale);
                    }
                    accent = EnforceContrast(Color.FromArgb(255, rawAccent.R, rawAccent.G, rawAccent.B), BackColor, 4.5);
                }

                bodyText = masked ? Lang.T("Pesan baru dari pet") : (text ?? "");
                senderName = string.IsNullOrEmpty(sender) ? Lang.T("Teman") : sender;
                Text = senderName + ": " + bodyText;
                AccessibleName = Text;

                remainingSec = Math.Max(6.0, Math.Min(12.0, 5.0 + bodyText.Length * 0.06));

                pad = Px(12);
                int maxW = Math.Max(Px(160), Math.Min(Px(264), availableWidth - Px(16)));
                nameFont = Ink.Semi(Px(11.5f));
                msgFont = Ink.Text(Px(13f));

                int nameW, msgLineW, contentW, nameH, msgH;
                using (var dc = Graphics.FromHwnd(IntPtr.Zero))
                {
                    nameW = TextRenderer.MeasureText(dc, senderName, nameFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
                    msgLineW = TextRenderer.MeasureText(dc, bodyText, msgFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
                    contentW = Math.Min(maxW - pad * 2, Math.Max(Px(110), Math.Max(nameW, msgLineW) + Px(4)));
                    nameH = Math.Max(Px(16), TextRenderer.MeasureText(dc, senderName, nameFont, new Size(contentW, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Height);
                    msgH = Math.Max(Px(19), TextRenderer.MeasureText(dc, bodyText, msgFont, new Size(contentW, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height);
                }

                int winW = contentW + pad * 2;
                bodyH = pad + nameH + Px(3) + msgH + pad;
                ClientSize = new Size(winW, bodyH + Px(11));
                nameRect = new Rectangle(pad, pad, contentW, nameH);
                msgRect = new Rectangle(pad, pad + nameH + Px(3), contentW, msgH);

                Click += delegate
                {
                    var cb = this.onReply;
                    Close();
                    if (cb != null) cb();
                };
                MouseEnter += delegate { hovered = true; };
                MouseLeave += delegate { hovered = false; };

                timer.Tick += delegate
                {
                    if (this.allowed != null && !this.allowed()) { Close(); return; }
                    if (hovered) return;
                    remainingSec -= 0.25;
                    if (remainingSec <= 0) Close();
                };
            }

            // Answers stay longer than chat lines; hovering still holds them
            [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
            public double Seconds { set { remainingSec = value; } }

            public static Rectangle BoundsAbove(Rectangle area, Point anchor, Size size, int margin)
            {
                int left = area.Left + margin, right = area.Right - margin - size.Width;
                int top = anchor.Y - margin - size.Height;
                if (right < left || top < area.Top + margin || top + size.Height > area.Bottom - margin)
                    return Rectangle.Empty;
                return new Rectangle(Math.Max(left, Math.Min(right, anchor.X - size.Width / 2)), top, size.Width, size.Height);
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
                        tailRoot, tailAt, Px(9), bodyH - inset, h - inset, scale);
                    KitInk.Draw(g, senderName, nameFont, accent, BackColor, nameRect, ContentAlignment.MiddleLeft);
                    KitInk.DrawWrap(g, bodyText, msgFont, fore, BackColor, msgRect, ContentAlignment.TopLeft);
                }
                KitInk.FixOpaqueAlpha(bmp, new List<RectangleF> { nameRect, msgRect });
                backdropCache = bmp;
                cacheW = w;
                cacheH = h;
                cacheTailAt = tailAt;
                cacheTailRoot = tailRoot;
                return bmp;
            }

            public bool MoveAbove(Rectangle area, Point anchor)
            {
                var r = BoundsAbove(area, anchor, Size, Px(6));
                if (r.IsEmpty) return false;
                int tip = Math.Max(Px(8), Math.Min(r.Width - Px(8), anchor.X - r.Left));
                if (tip != tailAt)
                {
                    tailAt = tip;
                    int half = Px(9);
                    tailRoot = Math.Max(Px(20) + half, Math.Min(r.Width - Px(20) - half, tip));
                    using (var path = Ink.Round(new RectangleF(0, 0, r.Width, bodyH), Px(Ink.RadiusCard)))
                    using (var tail = new GraphicsPath())
                    {
                        int join = bodyH - Px(3), end = r.Height;
                        tail.AddBezier(tailRoot - Px(10), join, tailRoot - Px(3), join + Px(2),
                            tip - Px(3), end - Px(1), tip, end);
                        tail.AddBezier(tip, end, tip + Px(3), end - Px(1),
                            tailRoot + Px(3), join + Px(2), tailRoot + Px(10), join);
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

            protected override void OnPaintBackground(PaintEventArgs e) { }

            protected override void OnPaint(PaintEventArgs e)
            {
                var cache = EnsureBackdrop();
                if (cache != null)
                    SkiaKit.BlitUnscaled(e.Graphics, cache, 0, 0);
                else
                    e.Graphics.Clear(BackColor);
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData == Keys.Escape) { Close(); return true; }
                return base.ProcessCmdKey(ref msg, keyData);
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
                Native.RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero,
                    Native.RDW_INVALIDATE | Native.RDW_UPDATENOW | Native.RDW_ALLCHILDREN);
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
