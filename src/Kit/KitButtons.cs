using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Deskmate
{
    // Soft squircle drawn over a real Button for focus, readers
    class KitButton : Button
    {
        public bool Primary;
        // Destructive confirm: Negative fill, canvas ink held to >= 4.5:1 in both themes
        public bool Danger;
        internal bool WrapLabel;
        protected bool hovered, pressed;
        float hoverT, pressT;
        // Body scale on press, driven only while it moves
        readonly Spring squash = new Spring(1, 1, 1, 0.002f);
        KitPulse pulse;

        public KitButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            UseVisualStyleBackColor = false;
        }

        // KitButton and all subclasses clear their full client area with KitInk.Under(this) in OnPaint;
        // skipping PaintTransparentBackground avoids re-painting parent KitRow and KitGroup per button.
        protected override void OnPaintBackground(PaintEventArgs e) { }

        bool StepStateAnim(float dt)
        {
            if (IsDisposed || !Visible || Anim.Reduced)
            {
                hoverT = hovered ? 1f : 0f;
                pressT = pressed ? 1f : 0f;
                squash.Snap(1f);
                Invalidate();
                return false;
            }
            float hWant = hovered ? 1f : 0f, pWant = pressed ? 1f : 0f;
            hoverT += (hWant - hoverT) * KitAnim.Decay(dt, 0.065f);
            pressT += (pWant - pressT) * KitAnim.Decay(dt, 0.042f);
            if (Math.Abs(hWant - hoverT) < 0.008f) hoverT = hWant;
            if (Math.Abs(pWant - pressT) < 0.008f) pressT = pWant;
            squash.Step(dt);
            bool squashing = !squash.Settled;
            if (!squashing) squash.Snap(squash.Target);
            Invalidate();
            return hoverT != hWant || pressT != pWant || squashing;
        }

        void AimSquash()
        {
            float js = Anim.JuiceScale;
            if (js <= 0f || !Enabled) { squash.Snap(1f); return; }
            Springs.Interactive(squash);
            squash.Target = pressed ? (js > 1f ? 0.95f : 0.97f) : 1f;
            // Lively release rings past rest once; Calm feel keeps no bounce
            if (!pressed && js > 1f && Anim.Bounce > 0f) squash.D = 2f * 0.3f * (float)Math.Sqrt(squash.K);
        }

        protected override void OnEnabledChanged(EventArgs e) { squash.Snap(1f); base.OnEnabledChanged(e); }

        protected void KickStateAnim()
        {
            AimSquash();
            if (!IsHandleCreated || !Visible || Anim.Reduced)
            {
                hoverT = hovered ? 1f : 0f;
                pressT = pressed ? 1f : 0f;
                squash.Snap(1f);
                if (pulse != null) pulse.Stop();
                Invalidate();
                return;
            }
            if (pulse == null) pulse = new KitPulse(StepStateAnim);
            pulse.Start();
            Invalidate();
        }

        protected float HoverFactor { get { return pulse != null && pulse.Running ? hoverT : (hovered ? 1f : 0f); } }
        protected float PressFactor { get { return pulse != null && pulse.Running ? pressT : (pressed ? 1f : 0f); } }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; KickStateAnim(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            KitInk.ByMouse = true;
            if (e.Button == MouseButtons.Left) { pressed = true; KickStateAnim(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (pressed) { pressed = false; KickStateAnim(); }
        }
        protected override void OnKeyUp(KeyEventArgs e) { if (KitInk.ByMouse) { KitInk.ByMouse = false; Invalidate(); } base.OnKeyUp(e); }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            if (pressed) { pressed = false; }
            KickStateAnim();
        }

        protected override void Dispose(bool disposing) { if (disposing && pulse != null) pulse.Dispose(); base.Dispose(disposing); }

        // Window scale, else derived from a 32px control height
        protected float UiScale
        {
            get
            {
                var kw = FindForm() as KitWindow;
                float s = kw != null ? kw.Ui : (Height > 0 ? Height / 32f : 1f);
                return s > 0 ? s : 1f;
            }
        }

        protected bool RingOn { get { return Focused && ShowFocusCues && !KitInk.ByMouse; } }

        // Focused body shrinks so the ring sits outside it, clear of the fill
        protected RectangleF Body(float s)
        {
            return RingOn ? new RectangleF(3.5f * s, 3.5f * s, Width - 7 * s, Height - 7 * s) : new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        }

        // Soft squircle at any height: 36 px keeps 12, compact 30 px controls get 10, never a capsule
        protected static float Radius(RectangleF r, float s) { return Math.Min(r.Height * 0.35f, Ink.RadiusControl * s); }

        internal int PreferredControlHeight(int minHeight, float s)
        {
            return KitInk.ControlH(Font, minHeight, s);
        }

        protected void DrawRing(Graphics g, RectangleF body, float s)
        {
            if (!RingOn) return;
            float grow = 2.5f * s;
            SkiaKit.DrawFocusRing(g, RectangleF.Inflate(body, grow, grow), Radius(body, s) + grow, KitInk.Under(this), s);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            KitInk.Smooth(g);
            g.Clear(KitInk.Under(this));
            float s = UiScale;
            var r = Body(s);
            float ht = HoverFactor, pt = PressFactor;
            Color bg, fg;
            bool hc = Ink.HighContrast;
            if (hc) KitInk.ButtonColors(Enabled, Primary || Danger || hovered || pressed, out bg, out fg);
            else if (!Enabled) { bg = KitInk.Line; fg = KitInk.DisabledText; }
            else if (Danger)
            {
                Color neg = Color.FromArgb(255, Ink.Base.Negative);
                Color ink = Island.EnforceContrast(KitInk.Window, neg, 4.5);
                bg = KitInk.Deepen(neg, ink, Math.Max(ht * 0.1f, pt * 0.2f));
                fg = ink;
            }
            else if (Primary)
            {
                // Hover and press move away from the label ink: contrast only grows
                float depth = Math.Max(ht * 0.1f, pt * 0.2f);
                bg = KitInk.Deepen(KitInk.Accent, KitInk.OnAccent, depth);
                fg = KitInk.OnAccent;
            }
            else
            {
                Color restOrHover = Ink.Mix(KitInk.Line, KitInk.Tint(0.17f), ht);
                bg = Ink.Mix(restOrHover, KitInk.Tint(0.22f), pt);
                fg = KitInk.Text;
            }

            var body = r;
            if (Ink.Tactile && !hc)
            {
                Color restFill = Primary || Danger ? bg : Ink.Mix(KitInk.Group, KitInk.Hover, ht);
                if (!Enabled) restFill = KitInk.Line;
                SkiaKit.DrawButton(g, Width, Height, s, KitInk.Under(this), r, body, Radius(r, s), restFill, pt, Enabled, false, Color.Empty, RingOn);
                float offX = Enabled ? 1.5f * s : 0f, offY = Enabled ? 2.2f * s : 0f;
                var textRect = Enabled && pt > 0.01f ? new RectangleF(r.X + offX * pt, r.Y + offY * pt, Math.Max(4f, r.Width - offX), Math.Max(4f, r.Height - offY))
                    : new RectangleF(r.X, r.Y, Math.Max(4f, r.Width - offX), Math.Max(4f, r.Height - offY));
                if (WrapLabel)
                    KitInk.DrawWrap(g, Text, Font, fg, RectangleF.Inflate(textRect, -9 * s, 0), ContentAlignment.MiddleCenter);
                else KitInk.Draw(g, Text, Font, fg, textRect, ContentAlignment.MiddleCenter);
                return;
            }
            if (Anim.JuiceScale > 0f)
            {
                if (Enabled && squash.Value != 1f)
                {
                    float k = squash.Value;
                    r = new RectangleF(r.X + r.Width * (1 - k) / 2, r.Y + r.Height * (1 - k) / 2, r.Width * k, r.Height * k);
                }
            }
            else if (pt > 0.01f && Enabled) r.Offset(0, 0.75f * s * pt);
            SkiaKit.DrawButton(g, Width, Height, s, KitInk.Under(this), r, body, Radius(r, s), bg, pt, Enabled, hc, Enabled ? SystemColors.WindowText : fg, RingOn);
            if (WrapLabel)
                KitInk.DrawWrap(g, Text, Font, fg, RectangleF.Inflate(r, -9 * s, 0), ContentAlignment.MiddleCenter);
            else KitInk.Draw(g, Text, Font, fg, r, ContentAlignment.MiddleCenter);
        }
    }

    // Check row: soft body with a drawn box, so no native CheckBox box leaks in
    class KitCheck : KitButton
    {
        bool on;
        readonly Spring pop = new Spring(0, 1, 1, 0.004f);
        KitPulse checkPulse;

        public event EventHandler CheckedChanged;

        bool StepCheckAnim(float dt)
        {
            if (IsDisposed || !Visible || Anim.Reduced)
            {
                pop.Snap(on ? 1f : 0f);
                Invalidate();
                return false;
            }
            pop.Step(dt);
            bool more = !pop.Settled;
            if (!more) pop.Snap(pop.Target);
            Invalidate();
            return more;
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Checked
        {
            get { return on; }
            set
            {
                if (on == value) return;
                on = value;
                if (IsHandleCreated && Visible && !Anim.Reduced)
                {
                    Springs.Tune(pop, 0.18f, 0.82f);
                    pop.Target = on ? 1f : 0f;
                    if (checkPulse == null) checkPulse = new KitPulse(StepCheckAnim);
                    checkPulse.Start();
                }
                else
                {
                    pop.Snap(on ? 1f : 0f);
                    if (checkPulse != null) checkPulse.Stop();
                }
                var h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
                Invalidate();
            }
        }

        protected override void OnClick(EventArgs e) { base.OnClick(e); Checked = !on; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            KitInk.Smooth(g);
            g.Clear(KitInk.Under(this));
            float s = UiScale;
            var r = Body(s);
            bool live = Enabled;
            float ht = live ? HoverFactor : 0f, pt = live ? PressFactor : 0f;
            bool hc = Ink.HighContrast;
            Color fg = live ? KitInk.Text : KitInk.DisabledText;
            Color bg;
            if (hc) KitInk.ButtonColors(live, false, out bg, out fg);
            else if (Ink.Tactile) bg = live ? Ink.Mix(Ink.Mix(KitInk.Group, KitInk.Hover, ht), KitInk.Tint(0.22f), pt) : KitInk.Line;
            else bg = Ink.Mix(Ink.Mix(KitInk.Line, KitInk.Tint(0.17f), ht), KitInk.Tint(0.22f), pt);
            bool running = checkPulse != null && checkPulse.Running;
            float t = running ? pop.Value : (on ? 1f : 0f);
            float tClamp = hc ? (on ? 1f : 0f) : Ease.Clamp01(t);
            // Subtle spring bounce scale on check
            float scale = running && !Anim.Reduced ? 1f + Math.Max(0f, (t - 0.85f) * 0.45f) : 1f;
            float box = Math.Min(16f * s, r.Height - 8f * s) * scale, cy = r.Y + r.Height / 2f, cx = r.X + 9f * s + Math.Min(16f * s, r.Height - 8f * s) / 2f;
            var tick = new RectangleF(cx - box / 2, cy - box / 2, box, box);
            float corner = 5f * s;
            Color tickFill = live ? KitInk.Accent : hc ? bg : KitInk.Disabled;
            if (tClamp > 0.02f && tClamp < 0.99f) tickFill = Ink.Mix(bg, tickFill, tClamp);
            Color checkColor = live ? KitInk.OnAccent : hc ? fg : KitInk.Line;
            Color boxBorder = Ink.A(hc ? fg : live ? KitInk.Sub : KitInk.Disabled, 1f - tClamp);
            SkiaKit.DrawCheckBox(g, Width, Height, s, KitInk.Under(this), r, Radius(r, s), bg, fg, tick, corner, tClamp, tickFill, checkColor, boxBorder, hc, live, RingOn);
            KitInk.Draw(g, Text, Font, fg, new RectangleF(r.X + 9f * s + Math.Min(16f * s, r.Height - 8f * s) + 8f * s, r.Y, r.Width - (9f * s + Math.Min(16f * s, r.Height - 8f * s) + 23f * s), r.Height), ContentAlignment.MiddleLeft);
        }

        protected override void Dispose(bool disposing) { if (disposing && checkPulse != null) checkPulse.Dispose(); base.Dispose(disposing); }
    }

    // List choice: button opening styled menu
    class KitPopup : KitButton
    {
        public string[] Items = new string[0];
        int selected;
        public event Action<int> Changed;
        // Just before the menu opens: a chance to refresh Items and Selected
        public event Action Opening;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Selected { get { return selected; } set { selected = value; Text = (value >= 0 && value < Items.Length ? Items[value] : "") + "  ▾"; } }

        public void Pick(int i)
        {
            if (i < 0 || i >= Items.Length || i == selected) return;
            Selected = i;
            var h = Changed;
            if (h != null) h(i);
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            var o = Opening;
            if (o != null) o();
            var m = new ContextMenuStrip();
            for (int i = 0; i < Items.Length; i++)
            {
                int at = i;
                m.Items.Add(new ToolStripMenuItem(Items[i], null, delegate
                {
                    Selected = at;
                    var h = Changed;
                    if (h != null) h(at);
                }) { Checked = i == selected });
            }
            MenuLook.Apply(m);
            m.Closed += delegate { BeginInvoke(new Action(m.Dispose)); };
            m.Show(this, new Point(0, Height));
        }
    }

    // Soft card of rows with crisp border and hairline separators
    class KitGroup : Panel
    {
        Bitmap cardCache;
        int cacheW, cacheH, cacheTheme, cacheRows;

        public KitGroup()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = KitInk.Group;
        }

        void ClearCache()
        {
            if (cardCache != null) { cardCache.Dispose(); cardCache = null; }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            ClearCache();
            base.OnSizeChanged(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ClearCache();
            base.Dispose(disposing);
        }

        int ComputeThemeKey(float s)
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + KitInk.Group.ToArgb();
                h = h * 31 + KitInk.Line.ToArgb();
                h = h * 31 + KitInk.InkEdge.ToArgb();
                h = h * 31 + KitInk.HardShadow.ToArgb();
                h = h * 31 + ((Ink.Tactile ? 1 : 0) | (Ink.HighContrast ? 2 : 0) | (Ink.Light ? 4 : 0));
                h = h * 31 + (int)Math.Round(s * 100f);
                return h;
            }
        }

        int ComputeRowsKey(float s)
        {
            unchecked
            {
                int h = Controls.Count;
                for (int i = 1; i < Controls.Count; i++)
                {
                    var c = Controls[i];
                    var row = c as KitRow;
                    h = h * 31 + c.Top;
                    h = h * 31 + (row != null ? (int)Math.Round(row.TextX(s) * 4f) : 0);
                }
                return h;
            }
        }

        Bitmap EnsureCardCache(float s)
        {
            int w = Width, h = Height;
            if (w <= 1 || h <= 1) return null;
            int tKey = ComputeThemeKey(s);
            int rKey = ComputeRowsKey(s);
            if (cardCache != null && cacheW == w && cacheH == h && cacheTheme == tKey && cacheRows == rKey)
                return cardCache;

            ClearCache();
            var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var bg = Graphics.FromImage(bmp))
            {
                KitInk.Smooth(bg);
                bg.Clear(Color.Transparent);
                float rad = 13f * s;
                if (Ink.Tactile)
                {
                    var plate = new RectangleF(0.75f * s, 0.75f * s, w - 3f * s, h - 3.5f * s);
                    SkiaKit.DrawPlateBox(bg, plate, rad, KitInk.Group, KitInk.InkEdge, 1.5f * s, shadow: true, offX: 1.5f * s, offY: 2.2f * s);
                }
                else
                {
                    var card = new RectangleF(0.5f, 0.5f, w - 1.5f, h - 1.5f);
                    SkiaKit.DrawSquircleBox(bg, card, rad, KitInk.Group);
                }
                var pen = KitInk.PenOf(KitInk.Line, 1f);
                for (int i = 1; i < Controls.Count; i++)
                {
                    int y = Controls[i].Top;
                    var row = Controls[i] as KitRow;
                    // Hairline starts where the text starts
                    float from = row != null ? row.TextX(s) : 16 * s;
                    bg.DrawLine(pen, from, y, w - 16 * s, y);
                }
            }
            cardCache = bmp;
            cacheW = w;
            cacheH = h;
            cacheTheme = tKey;
            cacheRows = rKey;
            return bmp;
        }

        void PaintPaperUnder(Graphics g, Rectangle clip, float s, int extraX, int extraY)
        {
            if (Ink.Tactile && Ink.PatternOn && !Ink.HighContrast)
            {
                var sc = Parent as ScrollableControl;
                int ox = (sc != null ? sc.AutoScrollPosition.X : 0) - Left - extraX;
                int oy = (sc != null ? sc.AutoScrollPosition.Y : 0) - Top - extraY;
                SkiaKit.DrawDeskPaperPattern(g, clip, s, ox, oy);
            }
            else
            {
                Color under = Parent != null ? Parent.BackColor : KitInk.Window;
                g.FillRectangle(KitInk.BrushOf(under), clip);
            }
        }

        internal void PaintRowBackground(Graphics g, Rectangle rowBounds, Rectangle rowClip, float s)
        {
            if (rowClip.Width <= 0 || rowClip.Height <= 0) return;
            int srcX = rowBounds.X + rowClip.X;
            int srcY = rowBounds.Y + rowClip.Y;
            int margin = (int)Math.Ceiling(16f * s);
            bool touchesOuter = srcX < margin || srcY < margin || srcX + rowClip.Width > Width - margin || srcY + rowClip.Height > Height - margin;
            if (touchesOuter)
                PaintPaperUnder(g, rowClip, s, rowBounds.X, rowBounds.Y);
            var bmp = EnsureCardCache(s);
            if (bmp != null)
            {
                var src = new Rectangle(srcX, srcY, rowClip.Width, rowClip.Height);
                var valid = Rectangle.Intersect(src, new Rectangle(0, 0, bmp.Width, bmp.Height));
                if (valid.Width > 0 && valid.Height > 0)
                {
                    var dst = new Rectangle(rowClip.X + (valid.X - srcX), rowClip.Y + (valid.Y - srcY), valid.Width, valid.Height);
                    SkiaKit.BlitSlice(g, bmp, dst, valid);
                }
            }
            else if (!touchesOuter)
            {
                g.FillRectangle(KitInk.BrushOf(KitInk.Group), rowClip);
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var clip = e.ClipRectangle;
            if (clip.Width <= 0 || clip.Height <= 0) return;
            var g = e.Graphics;
            var w = FindForm() as KitWindow;
            float s = w != null ? w.Ui : 1f;
            PaintPaperUnder(g, clip, s, 0, 0);
            var bmp = EnsureCardCache(s);
            if (bmp != null)
                SkiaKit.BlitSlice(g, bmp, clip, clip);
        }
    }

    // Setting row: icon well, title, detail, control right; tactile hover & whole-row switch toggle
    class KitRow : Panel
    {
        public string Title = "", Detail = "";
        // Tiny tail after the title, e.g. ".0.2"
        public string Suffix = "";
        public Control Field;
        internal bool StackField;
        // Icon tile before the title
        public char Glyph;
        public const char MarkGlyph = '\u0001';
        // Room left of the icon, e.g. a grip
        public float Lead;
        public bool Divider;
        public Color AccentTile;
        bool hovered;
        bool pressedSwitch;

        public KitRow()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        // Blit directly from parent KitGroup's cached card surface instead of WinForms PaintTransparentBackground.
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var grp = Parent as KitGroup;
            if (grp != null)
            {
                var w = FindForm() as KitWindow;
                grp.PaintRowBackground(e.Graphics, Bounds, e.ClipRectangle, w != null ? w.Ui : 1f);
                return;
            }
            base.OnPaintBackground(e);
        }

        bool IsClickableSwitch()
        {
            var sw = Field as KitSwitch;
            return Enabled && sw != null && sw.Enabled;
        }

        void UpdateHover(bool inside)
        {
            if (inside == hovered) return;
            hovered = inside;
            Cursor = hovered && IsClickableSwitch() ? Cursors.Hand : Cursors.Default;
            Invalidate(true);
        }

        void HookMouse(Control c)
        {
            if (c == null) return;
            c.MouseEnter += delegate { UpdateHover(true); };
            c.MouseLeave += delegate
            {
                if (!IsDisposed && IsHandleCreated)
                    UpdateHover(ClientRectangle.Contains(PointToClient(Cursor.Position)));
            };
            c.ControlAdded += delegate(object s, ControlEventArgs args) { HookMouse(args.Control); };
            foreach (Control child in c.Controls) HookMouse(child);
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            if (e.Control == null) return;
            HookMouse(e.Control);
            var sw = e.Control as KitSwitch;
            if (sw != null) sw.CheckedChanged += delegate { if (!IsDisposed) Invalidate(); };
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            UpdateHover(true);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!IsDisposed && IsHandleCreated)
                UpdateHover(ClientRectangle.Contains(PointToClient(Cursor.Position)));
            else
                UpdateHover(false);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && IsClickableSwitch())
            {
                pressedSwitch = true;
                Invalidate(true);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool fire = pressedSwitch && e.Button == MouseButtons.Left && IsClickableSwitch() && ClientRectangle.Contains(e.Location);
            pressedSwitch = false;
            if (fire)
            {
                var sw = (KitSwitch)Field;
                sw.Checked = !sw.Checked;
            }
            Invalidate(true);
        }

        // Prevent leaking an unparented Field (e.g. search-filtered rows)
        protected override void Dispose(bool disposing)
        {
            if (disposing && Field != null && !Field.IsDisposed && Field.Parent == null)
                Field.Dispose();
            base.Dispose(disposing);
        }

        Color EffectiveTile() { return AccentTile.IsEmpty ? KitInk.Accent : AccentTile; }

        public Color SurfaceColor()
        {
            if (Ink.HighContrast || !(hovered && Enabled)) return KitInk.Group;
            Color tile = EffectiveTile();
            return pressedSwitch
                ? Ink.Mix(KitInk.Group, tile, Ink.Light ? 0.09f : 0.14f)
                : Ink.Mix(KitInk.Group, tile, Ink.Light ? 0.045f : 0.08f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var w = FindForm() as KitWindow;
            float s = w != null ? w.Ui : 1;
            KitInk.Smooth(g);

            Color tile = EffectiveTile();
            bool drawHover = hovered && Enabled;
            RectangleF hoverRect = drawHover ? new RectangleF(5f * s, 3f * s, Width - 10f * s, Height - 6f * s) : RectangleF.Empty;
            float area = StackField && Field != null ? Field.Top : Height;
            bool drawWell = Glyph != '\0' && Glyph != MarkGlyph;
            RectangleF wellRect = RectangleF.Empty;
            Color wellBg = Color.Empty, wellEdge = Color.Empty, glyphInk = Enabled ? KitInk.Text : KitInk.DisabledText;
            float wellEdgeW = 0f;
            if (drawWell)
            {
                float wellSize = 28f * s;
                wellRect = new RectangleF((13 + Lead) * s, area > 80 * s ? 9 * s : (area - wellSize) / 2, wellSize, wellSize);
                var sw = Field as KitSwitch;
                if (Enabled && sw != null && sw.Enabled && sw.Checked)
                {
                    wellBg = Ink.HighContrast ? KitInk.Accent : Ink.Mix(KitInk.Group, tile, Ink.Tactile ? (Ink.Light ? 0.22f : 0.30f) : (Ink.Light ? 0.16f : 0.26f));
                    wellEdge = Ink.HighContrast ? KitInk.Line : Ink.Tactile ? KitInk.InkEdge : Ink.Mix(KitInk.Line, tile, Ink.Light ? 0.32f : 0.42f);
                    wellEdgeW = (Ink.Tactile ? 1.25f : 1f) * s;
                    glyphInk = Ink.HighContrast ? KitInk.OnAccent : Ink.Light ? Ink.Mix(tile, Color.Black, 0.20f) : Ink.Mix(tile, Color.White, 0.26f);
                }
                else
                {
                    wellBg = !Ink.HighContrast && hovered && Enabled ? Ink.Mix(KitInk.Hover, tile, Ink.Light ? 0.08f : 0.14f) : KitInk.Hover;
                    if (Ink.Tactile && !Ink.HighContrast) { wellEdge = Enabled ? KitInk.InkEdge : KitInk.Disabled; wellEdgeW = 1.15f * s; }
                }
            }
            SkiaKit.DrawRowChrome(g, Width, Height, s,
                drawHover, hoverRect, drawHover ? SurfaceColor() : Color.Empty,
                drawWell, wellRect, wellBg, wellEdge, wellEdgeW,
                Divider, (Lead - 2) * s, Height * 0.3f, Height * 0.7f, Ink.Mix(KitInk.Line, KitInk.Sub, 0.45f));

            float right = Field != null && !StackField ? Field.Left - 12 * s : Width - 16 * s;
            float x = TextX(s);
            float textArea = StackField && Field != null ? Field.Top : Height;
            if (Glyph == MarkGlyph)
            {
                float mSize = 24f * s;
                var mBox = new RectangleF((14 + Lead) * s, area > 80 * s ? 9 * s : (area - mSize) / 2, mSize, mSize);
                g.DrawIcon(KitWindow.AppIcon, Rectangle.Round(mBox));
            }
            else if (drawWell)
                KitInk.Draw(g, Ink.Str(Glyph), Ink.Icons(14f * s), glyphInk, wellRect, ContentAlignment.MiddleCenter);
            Font f = Ink.Text(13f * s), d = Ink.Text(11.5f * s);
            bool two = Detail.Length > 0;
            // Keep default metrics, but allow larger Windows text to set both line boxes.
            float tw = Math.Max(0, right - x);
            if (tw <= 0) return;
            float th = TitleHeight(f, tw, s), dh = two ? DetailHeight(d, tw, s) : 0;
            float top = textArea > 80 * s ? 8 * s : Math.Max(0, (textArea - th - dh) / 2);
            var tr = new RectangleF(x, two ? top : 0, tw, two ? th : textArea);
            Color ink = Enabled ? KitInk.Text : KitInk.DisabledText;
            if (Ink.TextScale > 1f && Suffix.Length == 0)
                KitInk.DrawWrap(g, Title, f, ink, tr, ContentAlignment.MiddleLeft);
            else KitInk.Draw(g, Title, f, ink, tr, ContentAlignment.MiddleLeft);
            if (Suffix.Length > 0) DrawSuffix(g, f, tr, s);
            if (two)
            {
                var dr = new RectangleF(x, top + th - s, right - x, dh);
                Color dc = Enabled ? KitInk.Sub : KitInk.DisabledText;
                if (Ink.TextScale > 1f) KitInk.DrawWrap(g, Detail, d, dc, dr, ContentAlignment.MiddleLeft);
                else KitInk.Draw(g, Detail, d, dc, dr, ContentAlignment.MiddleLeft);
            }
        }

        // Text column: after the icon well when there is one
        // Glyphless row in a group with glyphs keeps the shared text column
        public bool KeepWell;
        public float TextX(float s) { return ((Glyph != '\0' || KeepWell ? 50 : 16) + Lead) * s; }

        static float TextLineHeight(Font font, float min, float s)
        {
            return KitInk.LineH(font, min, s);
        }

        float TitleHeight(Font f, float width, float s)
        {
            float h = TextLineHeight(f, 20 * s, s);
            return Ink.TextScale <= 1f || Suffix.Length != 0 ? h : Math.Max(h, KitInk.WrapH(Title, f, (int)width) + 2 * s);
        }

        // Detail line box; at larger text the detail wraps to the text column
        float DetailHeight(Font d, float width, float s)
        {
            float dh = TextLineHeight(d, 18 * s, s);
            return Ink.TextScale <= 1f || Detail.Length == 0 ? dh : Math.Max(dh, KitInk.WrapH(Detail, d, (int)width) + 2 * s);
        }

        internal int TextBlockHeight(float s, float textWidth)
        {
            return (int)Math.Ceiling(TitleHeight(Ink.Text(13f * s), textWidth, s)
                + (Detail.Length == 0 ? 0 : DetailHeight(Ink.Text(11.5f * s), textWidth, s)));
        }

        // Small text on the title's baseline
        void DrawSuffix(Graphics g, Font f, RectangleF tr, float s)
        {
            const TextFormatFlags tight = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            var small = Ink.Text(9.5f * s);
            int padded = TextRenderer.MeasureText(g, Title, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            int bare = TextRenderer.MeasureText(g, Title, f, Size.Empty, tight).Width;
            float x = tr.X + (padded - bare) / 2f + bare + 1 * s;
            float baseline = tr.Y + (tr.Height - f.Height) / 2f + Ascent(f);
            if (x < tr.Right)
                TextRenderer.DrawText(g, Suffix, small, new Rectangle((int)Math.Round(x), (int)Math.Round(baseline - Ascent(small)),
                    (int)Math.Ceiling(tr.Right - x), small.Height), Enabled ? KitInk.Sub : KitInk.DisabledText, tight);
        }

        static float Ascent(Font f) { return f.Size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style); }
    }
}
