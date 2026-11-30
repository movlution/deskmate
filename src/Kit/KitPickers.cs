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
    // Curated accent swatch picker ala macOS System Settings
    class KitPalette : KitControl
    {
        public string[][] Presets = new string[0][];
        public string[][] PresetsLight = new string[0][];
        int selected = -1;
        int hovered = -1;
        float ringIndex = -1f;
        readonly Spring ringSpring = new Spring(0, 1, 1, 0.002f);
        readonly Spring popSpring = new Spring(1, 1, 1, 0.002f);
        readonly KitPulse pulse;
        public event Action<int, string> Picked;

        public KitPalette()
        {
            SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            pulse = new KitPulse(StepAnim);
        }

        bool StepAnim(float dt)
        {
            if (IsDisposed || !Visible || Anim.Reduced)
            {
                ringIndex = selected;
                ringSpring.Snap(selected);
                popSpring.Snap(1f);
                Invalidate();
                return false;
            }
            ringSpring.Step(dt);
            popSpring.Step(dt);
            ringIndex = ringSpring.Value;
            bool more = !(ringSpring.Settled && popSpring.Settled);
            if (!more)
            {
                ringIndex = selected;
                ringSpring.Snap(selected);
                popSpring.Snap(1f);
            }
            Invalidate();
            return more;
        }

        protected override void Dispose(bool disposing) { if (disposing) pulse.Dispose(); base.Dispose(disposing); }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int SelectedIndex
        {
            get { return selected; }
            set { if (selected == value) return; selected = value; ringIndex = value; ringSpring.Snap(value); popSpring.Snap(1f); pulse.Stop(); Invalidate(); }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string SelectedHex
        {
            get { return selected >= 0 && selected < Presets.Length ? Presets[selected][1] : ""; }
            set
            {
                selected = -1;
                for (int i = 0; i < Presets.Length; i++)
                {
                    if (Presets[i][1] == value || (PresetsLight != null && i < PresetsLight.Length && PresetsLight[i][1] == value))
                    {
                        selected = i;
                        break;
                    }
                }
                ringIndex = selected;
                ringSpring.Snap(selected);
                popSpring.Snap(1f);
                pulse.Stop();
                Invalidate();
            }
        }

        float ItemStep { get { return Presets.Length > 0 ? Math.Min(31f * Ui, (Width - 4f * Ui) / Presets.Length) : 31f * Ui; } }

        PointF Center(int i)
        {
            float step = ItemStep;
            float totalW = step * Presets.Length;
            float startX = (Width - totalW) / 2f + step / 2f;
            return new PointF(startX + i * step, Height / 2f);
        }

        int HitTest(Point pt)
        {
            float r = 12f * Ui;
            for (int i = 0; i < Presets.Length; i++)
            {
                var c = Center(i);
                float dx = pt.X - c.X, dy = pt.Y - c.Y;
                if (dx * dx + dy * dy <= r * r) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hit = HitTest(e.Location);
            if (hit != hovered) { hovered = hit; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = -1;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left)
            {
                int hit = HitTest(e.Location);
                if (hit >= 0) Pick(hit);
            }
        }

        void Pick(int i)
        {
            if (i < 0 || i >= Presets.Length) return;
            int prev = selected;
            selected = i;
            if (IsHandleCreated && Visible && !Anim.Reduced)
            {
                Springs.Tune(ringSpring, 0.19f, 0.86f);
                ringSpring.Value = prev >= 0 ? (ringIndex >= 0 ? ringIndex : prev) : i;
                ringSpring.Target = i;
                Springs.Tune(popSpring, 0.18f, 0.78f);
                popSpring.Value = 0.86f;
                popSpring.Velocity = 2.4f;
                popSpring.Target = 1f;
                pulse.Start();
            }
            else
            {
                ringIndex = i;
                ringSpring.Snap(i);
                popSpring.Snap(1f);
            }
            Invalidate();
            var table = Ink.Light && PresetsLight != null && PresetsLight.Length == Presets.Length ? PresetsLight : Presets;
            var h = Picked;
            if (h != null) h(i, table[i][1]);
        }

        protected override bool IsInputKey(Keys key) { return key == Keys.Left || key == Keys.Right || base.IsInputKey(key); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) Pick(Math.Max(0, (selected >= 0 ? selected : 0) - 1));
            else if (e.KeyCode == Keys.Right) Pick(Math.Min(Presets.Length - 1, (selected >= 0 ? selected : 0) + 1));
            else if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { if (selected >= 0) Pick(selected); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var under = KitInk.Under(this);
            g.Clear(under);
            var table = Ink.Light && PresetsLight != null && PresetsLight.Length == Presets.Length ? PresetsLight : Presets;
            float s = Ui;
            bool live = Enabled;
            var dots = new Color[Presets.Length];
            for (int i = 0; i < Presets.Length; i++)
            {
                Color dotColor;
                string hex = table[i][1];
                // Grafit: the graphite between canvas and ink
                if (string.IsNullOrEmpty(hex)) dotColor = Ink.Mix(under, KitInk.Text, 0.6f);
                else
                {
                    try { dotColor = ColorTranslator.FromHtml(hex); }
                    catch (Exception) { dotColor = KitInk.Text; }
                }
                dots[i] = live ? dotColor : Ink.Mix(dotColor, under, 0.55f);
            }

            bool hasSel = selected >= 0 && selected < Presets.Length;
            float idx = pulse.Running ? ringIndex : selected;
            Color selRingCol = KitInk.Accent;
            if (hasSel)
            {
                string hex = table[selected][1];
                selRingCol = string.IsNullOrEmpty(hex) ? Ink.Mix(under, KitInk.Text, 0.6f) : KitInk.Accent;
                if (!string.IsNullOrEmpty(hex)) { try { selRingCol = ColorTranslator.FromHtml(hex); } catch (Exception) { } }
                if (!live) selRingCol = Ink.Mix(selRingCol, under, 0.55f);
            }
            float pop = pulse.Running && !Anim.Reduced ? popSpring.Value : 1f;
            bool focus = Focused && ShowFocusCues && !KitInk.ByMouse && Presets.Length > 0;
            SkiaKit.DrawPalette(g, Width, Height, s, under, dots, selected, hovered, live, pop, idx, hasSel, selRingCol, focus, selected, Presets.Length);
        }
    }

    // Slider: arrows, Home/End, drag with smooth spring thumb glide
    class KitSlider : KitControl
    {
        public int Minimum, Maximum = 100, Step = 1, Value;
        public Func<int, string> Format = v => v.ToString();
        // Value text left of the track
        public bool ShowValue;
        public event Action<int> Changed;
        public event Action Committed;
        bool dragging, hasDisplay;
        float displayValue, hoverT;
        readonly Spring thumbSpring = new Spring(0, 1, 1, 0.002f);
        KitPulse pulse;

        bool AnimRunning { get { return pulse != null && pulse.Running; } }

        bool StepAnim(float dt)
        {
            float hWant = (dragging || Hovered) && Enabled ? 1f : 0f;
            if (IsDisposed || !Visible || Anim.Reduced)
            {
                displayValue = Value;
                thumbSpring.Snap(Value);
                hoverT = hWant;
                Invalidate();
                return false;
            }
            thumbSpring.Target = Value;
            thumbSpring.Step(dt);
            displayValue = thumbSpring.Value;
            hoverT += (hWant - hoverT) * KitAnim.Decay(dt, 0.062f);
            if (Math.Abs(hWant - hoverT) < 0.008f) hoverT = hWant;
            bool more = !(thumbSpring.Settled && hoverT == hWant);
            if (!more)
            {
                displayValue = Value;
                thumbSpring.Snap(Value);
            }
            Invalidate();
            return more;
        }

        void StartAnim(bool fast)
        {
            if (!IsHandleCreated || !Visible || Anim.Reduced)
            {
                displayValue = Value;
                thumbSpring.Snap(Value);
                hoverT = (dragging || Hovered) && Enabled ? 1f : 0f;
                hasDisplay = true;
                if (pulse != null) pulse.Stop();
                Invalidate();
                return;
            }
            if (!hasDisplay) { displayValue = Value; thumbSpring.Snap(Value); hasDisplay = true; }
            Springs.Tune(thumbSpring, fast ? 0.10f : 0.18f, fast ? 0.96f : 0.90f);
            thumbSpring.Value = displayValue;
            thumbSpring.Target = Value;
            if (pulse == null) pulse = new KitPulse(StepAnim);
            pulse.Start();
            Invalidate();
        }

        public void SyncValue(int v)
        {
            v = Math.Max(Minimum, Math.Min(Maximum, (int)Math.Round((double)(v - Minimum) / Step) * Step + Minimum));
            if (v == Value) return;
            Value = v;
            StartAnim(false);
        }

        void Set(int v)
        {
            v = Math.Max(Minimum, Math.Min(Maximum, (int)Math.Round((double)(v - Minimum) / Step) * Step + Minimum));
            if (v == Value) return;
            Value = v;
            StartAnim(dragging);
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            var h = Changed;
            if (h != null) h(v);
        }

        float valueW = -1, valueUi;
        int valueEpoch;

        // Value text column; at larger text it fits the widest value, so no step is cut
        internal float ValueWidth(float s)
        {
            if (!ShowValue) return 0;
            if (Ink.TextScale <= 1f) return 84 * s;
            if (valueW < 0 || valueUi != s || valueEpoch != Ink.Epoch)
            {
                var f = Ink.Text(12f * s);
                int n = Step > 0 ? Math.Max(0, (Maximum - Minimum) / Step) : 0;
                float w = TextRenderer.MeasureText(Format(Maximum), f).Width;
                for (int i = 0; i <= n; i += Math.Max(1, n / 200))
                    w = Math.Max(w, TextRenderer.MeasureText(Format(Minimum + i * Step), f).Width);
                valueW = Math.Max(84 * s, w + 2 * s);
                valueUi = s;
                valueEpoch = Ink.Epoch;
            }
            return valueW;
        }

        float LabelW { get { return ValueWidth(Ui); } }

        RectangleF Track { get { float s = Ui, l = LabelW; return new RectangleF(l + 10 * s, Height / 2f - 2 * s, Width - l - 20 * s, 4 * s); } }

        int At(int x) { var t = Track; return Minimum + (int)Math.Round((Maximum - Minimum) * Ease.Clamp01((x - t.X) / Math.Max(1, t.Width))); }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); StartAnim(true); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); StartAnim(true); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return; Focus(); dragging = true; Capture = true; Set(At(e.X)); StartAnim(true); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (dragging) Set(At(e.X)); }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && dragging) { dragging = false; StartAnim(true); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool wasDragging = dragging;
            dragging = false;
            if (Capture) Capture = false;
            StartAnim(true);
            if (wasDragging) { var c = Committed; if (c != null) c(); }
        }

        protected override bool IsInputKey(Keys key) { return key == Keys.Left || key == Keys.Right || key == Keys.Home || key == Keys.End || base.IsInputKey(key); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) Set(Value - Step);
            else if (e.KeyCode == Keys.Right) Set(Value + Step);
            else if (e.KeyCode == Keys.Home) Set(Minimum);
            else if (e.KeyCode == Keys.End) Set(Maximum);
            else return;
            var c = Committed;
            if (c != null) c();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var under = KitInk.Under(this);
            g.Clear(under);
            if (!hasDisplay || !AnimRunning) { displayValue = Value; thumbSpring.Snap(Value); hasDisplay = true; }
            float ht = AnimRunning ? hoverT : ((dragging || Hovered) && Enabled ? 1f : 0f);
            float s = Ui, f = Ease.Clamp01((displayValue - Minimum) / Math.Max(1f, Maximum - Minimum));
            var t = Track;
            float r = (8f + (dragging ? 1.5f : 1.1f) * ht) * s;
            bool focus = Focused && ShowFocusCues && !KitInk.ByMouse;
            SkiaKit.DrawSlider(g, Width, Height, s, under, t, f, r, ht, Enabled ? KitInk.Accent : KitInk.Disabled, KitInk.Line, KitInk.Knob, Enabled, Ink.HighContrast, focus);
            if (ShowValue)
                TextRenderer.DrawText(g, Format(Value), Ink.Text(12f * s), new Rectangle(0, 0, (int)LabelW, Height), Enabled ? KitInk.Sub : KitInk.DisabledText,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing) { if (disposing && pulse != null) pulse.Dispose(); base.Dispose(disposing); }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Access(this); }

        class Access : ControlAccessibleObject
        {
            readonly KitSlider owner;
            public Access(KitSlider owner) : base(owner) { this.owner = owner; }
            public override AccessibleRole Role { get { return AccessibleRole.Slider; } }
            public override string Value { get { return owner.Format(owner.Value); } set { int v; if (int.TryParse(value, out v)) owner.Set(v); } }
        }
    }

}
