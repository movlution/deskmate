using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        // Visual style picker: Tactile (Cozy Editorial Stationery) vs Calm (Spatial Glass),
        // rendered via SkiaKit vector previews so each card shows the real surface grammar.
        class StylePresetPicker : KitControl
        {
            public int SelectedIndex;
            public event Action<int> Picked;
            int hover = -1, press = -1, drawnIndex = -1;
            readonly float[] lift = new float[2];
            readonly Spring badgePop = new Spring(1, 1, 1, 0.004f);
            readonly KitPulse pulse;
            readonly Bitmap[] previewCache = new Bitmap[2];
            int previewKey, previewW, previewH;

            static readonly string[] Labels = { "Taktil", "Kalem" };

            public StylePresetPicker()
            {
                pulse = new KitPulse(StepAnim);
            }

            bool StepAnim(float dt)
            {
                if (IsDisposed || !Visible || Anim.Reduced)
                {
                    for (int i = 0; i < lift.Length; i++) lift[i] = i == hover && Enabled ? 1f : 0f;
                    badgePop.Snap(1f);
                    Invalidate();
                    return false;
                }
                badgePop.Step(dt);
                float rate = KitAnim.Decay(dt, 0.068f);
                bool moving = !badgePop.Settled;
                for (int i = 0; i < lift.Length; i++)
                {
                    float want = i == hover && Enabled ? 1f : 0f;
                    lift[i] += (want - lift[i]) * rate;
                    if (Math.Abs(want - lift[i]) < 0.008f) lift[i] = want;
                    else moving = true;
                }
                if (!moving) badgePop.Snap(1f);
                Invalidate();
                return moving;
            }

            void KickAnim()
            {
                if (!IsHandleCreated || !Visible || Anim.Reduced)
                {
                    for (int i = 0; i < lift.Length; i++) lift[i] = i == hover && Enabled ? 1f : 0f;
                    badgePop.Snap(1f);
                    pulse.Stop();
                    Invalidate();
                    return;
                }
                pulse.Start();
                Invalidate();
            }

            void ClearPreviewCache()
            {
                for (int i = 0; i < previewCache.Length; i++)
                {
                    if (previewCache[i] != null) { previewCache[i].Dispose(); previewCache[i] = null; }
                }
            }

            Bitmap EnsureStylePreview(int i, RectangleF tile, float s)
            {
                int pw = Math.Max(2, (int)Math.Ceiling(tile.Width));
                int ph = Math.Max(2, (int)Math.Ceiling(tile.Height));
                int key = unchecked(((Ink.Light ? 1 : 0) * 31 + KitInk.Accent.ToArgb()) * 31 + (int)Math.Round(s * 100f));
                if (previewCache[i] != null && previewW == pw && previewH == ph && previewKey == key)
                    return previewCache[i];
                if (previewW != pw || previewH != ph || previewKey != key)
                {
                    ClearPreviewCache();
                    previewW = pw;
                    previewH = ph;
                    previewKey = key;
                }
                var bmp = new Bitmap(pw, ph, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var bg = Graphics.FromImage(bmp))
                {
                    bg.Clear(Color.Transparent);
                    SkiaKit.DrawStylePreview(bg, new RectangleF(0, 0, tile.Width, tile.Height), i == 0 ? VisualStyle.Tactile : VisualStyle.Calm, s);
                }
                previewCache[i] = bmp;
                return bmp;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { ClearPreviewCache(); pulse.Dispose(); }
                base.Dispose(disposing);
            }

            float LabelH { get { return PrefsWindow.FitLine(15f * Ui, Ink.Semi(11f * Ui), 2 * Ui); } }
            float LabelGap { get { return 4f * Ui; } }

            internal static Size SettingsSize(float s) { return PreviewPickerSize(Labels, 252, 84, 8, s); }

            RectangleF TileRect(int i)
            {
                float s = Ui;
                float gap = 8 * s;
                float w = (Width - gap) / 2f;
                float h = Math.Max(1f, Height - LabelH - LabelGap);
                return new RectangleF(i * (w + gap), 0, w, h);
            }

            RectangleF LabelRect(int i)
            {
                var t = TileRect(i);
                return new RectangleF(t.X, t.Bottom + LabelGap, t.Width, Math.Max(1f, Height - t.Bottom - LabelGap));
            }

            RectangleF HitRect(int i)
            {
                var t = TileRect(i);
                return new RectangleF(t.X, 0, t.Width, Height);
            }

            void Choose(int i)
            {
                i = Math.Max(0, Math.Min(Labels.Length - 1, i));
                bool changed = SelectedIndex != i;
                SelectedIndex = i;
                drawnIndex = i;
                if (changed && IsHandleCreated && Visible && !Anim.Reduced)
                {
                    Springs.Tune(badgePop, 0.19f, 0.78f);
                    badgePop.Value = 0.55f;
                    badgePop.Velocity = 2.6f;
                    badgePop.Target = 1f;
                    KickAnim();
                }
                else Invalidate();
                if (changed)
                {
                    AccessibilityNotifyClients(AccessibleEvents.Selection, i);
                    var h = Picked;
                    if (h != null) h(i);
                }
            }

            protected override AccessibleObject CreateAccessibilityInstance() { return new Access(this); }

            class Access : ControlAccessibleObject
            {
                readonly StylePresetPicker owner;
                public Access(StylePresetPicker owner) : base(owner) { this.owner = owner; }
                public override AccessibleRole Role { get { return AccessibleRole.PageTabList; } }
                public override int GetChildCount() { return Labels.Length; }
                public override AccessibleObject GetChild(int i) { return i >= 0 && i < Labels.Length ? new Item(owner, i) : null; }
                public override AccessibleObject GetSelected() { return GetChild(owner.SelectedIndex); }
                public override AccessibleObject GetFocused() { return owner.Focused ? GetSelected() : null; }
            }

            class Item : AccessibleObject
            {
                readonly StylePresetPicker owner;
                readonly int index;
                public Item(StylePresetPicker owner, int index) { this.owner = owner; this.index = index; }
                public override string Name { get { return Lang.T(Labels[index]); } }
                public override string Description
                {
                    get
                    {
                        return index == 0
                            ? Lang.T("Kertas hangat, outline tinta tegas, dan bayangan desk")
                            : Lang.T("Bidang netral tenang dan kaca spasial");
                    }
                }
                public override AccessibleRole Role { get { return AccessibleRole.RadioButton; } }
                public override AccessibleObject Parent { get { return owner.AccessibilityObject; } }
                public override AccessibleStates State
                {
                    get
                    {
                        return AccessibleStates.Selectable | AccessibleStates.Focusable |
                            (!owner.Enabled ? AccessibleStates.Unavailable : 0) |
                            (owner.Focused && index == owner.SelectedIndex ? AccessibleStates.Focused : 0) |
                            (index == owner.SelectedIndex ? AccessibleStates.Selected | AccessibleStates.Checked : 0);
                    }
                }
                public override Rectangle Bounds { get { return owner.RectangleToScreen(Rectangle.Round(owner.HitRect(index))); } }
                public override string DefaultAction { get { return Lang.T("Pilih"); } }
                public override void DoDefaultAction() { if (owner.Enabled) owner.Choose(index); }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int h = -1;
                for (int i = 0; i < Labels.Length; i++) if (HitRect(i).Contains(e.Location)) h = i;
                if (h != hover) { hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; KickAnim(); }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (!Enabled || e.Button != MouseButtons.Left) return;
                int p = -1;
                for (int i = 0; i < Labels.Length; i++) if (HitRect(i).Contains(e.Location)) p = i;
                if (p != press) { press = p; Invalidate(); }
            }

            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; press = -1; Cursor = Cursors.Default; KickAnim(); }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                int wasPress = press;
                press = -1;
                if (!Enabled || e.Button != MouseButtons.Left) { Invalidate(); return; }
                Focus();
                for (int i = 0; i < Labels.Length; i++)
                {
                    if (HitRect(i).Contains(e.Location))
                    {
                        Choose(i);
                        return;
                    }
                }
                if (wasPress >= 0) Invalidate();
            }

            protected override bool IsInputKey(Keys keyData)
            {
                switch (keyData & Keys.KeyCode)
                {
                    case Keys.Left:
                    case Keys.Right:
                    case Keys.Up:
                    case Keys.Down:
                    case Keys.Home:
                    case Keys.End:
                        return true;
                    default:
                        return base.IsInputKey(keyData);
                }
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (!Enabled) { base.OnKeyDown(e); return; }
                if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Up) { Choose(SelectedIndex - 1); e.Handled = true; return; }
                if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Down) { Choose(SelectedIndex + 1); e.Handled = true; return; }
                if (e.KeyCode == Keys.Home) { Choose(0); e.Handled = true; return; }
                if (e.KeyCode == Keys.End) { Choose(Labels.Length - 1); e.Handled = true; return; }
                base.OnKeyDown(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                KitInk.Smooth(g);
                var under = KitInk.Under(this);
                g.Clear(under);
                float s = Ui, radius = Ink.RadiusControl * s;
                var labelFont = Ink.Text(11f * s);
                var selectedFont = Ink.Semi(11f * s);

                if (drawnIndex != SelectedIndex) { drawnIndex = SelectedIndex; badgePop.Snap(1f); }
                for (int i = 0; i < Labels.Length; i++)
                {
                    var baseTile = TileRect(i);
                    bool sel = i == SelectedIndex;
                    bool pressed = i == press && Enabled;
                    var tile = new RectangleF(baseTile.X + (Ink.Tactile ? 0.5f * s : 0f), baseTile.Y + (Ink.Tactile ? 0.5f * s : 0f),
                        Math.Max(4f, baseTile.Width - (Ink.Tactile ? 2.5f * s : 0f)), Math.Max(4f, baseTile.Height - (Ink.Tactile ? 3f * s : 0f)));
                    if (Ink.Tactile && !Ink.HighContrast)
                    {
                        if (!pressed)
                        {
                            var sh = tile; sh.Offset(1.5f * s, 2f * s);
                            SkiaKit.DrawSquircleBox(g, sh, radius, KitInk.HardShadow);
                        }
                        else tile.Offset(1.5f * s, 2f * s);
                    }
                    else if (pulse.Running)
                    {
                        tile.Offset(0, -1.5f * s * lift[i]);
                    }

                    var previewBmp = EnsureStylePreview(i, tile, s);
                    SkiaKit.BlitUnscaled(g, previewBmp, (int)Math.Round(tile.X), (int)Math.Round(tile.Y));

                    if (sel)
                    {
                        float inset = 1.1f * s;
                        SkiaKit.DrawSquircleBox(g, RectangleF.Inflate(tile, -inset, -inset), radius - inset, Color.Empty, KitInk.Accent, 2f * s);
                        DrawCheck(g, tile, s);
                    }
                    else if (Ink.Tactile && !Ink.HighContrast)
                    {
                        SkiaKit.DrawSquircleBox(g, tile, radius, Color.Empty, i == hover ? KitInk.Text : KitInk.InkEdge, (i == hover ? 1.6f : 1.3f) * s);
                    }
                    else if (i == hover && Enabled)
                    {
                        SkiaKit.DrawSquircleBox(g, RectangleF.Inflate(tile, -0.5f * s, -0.5f * s), radius, Color.Empty, KitInk.Faint, 1f * s);
                    }

                    KitInk.Draw(g, Lang.T(Labels[i]), sel ? selectedFont : labelFont, sel || i == hover ? KitInk.Text : KitInk.Sub, LabelRect(i), ContentAlignment.MiddleCenter);
                    if (sel && Focused && ShowFocusCues && !KitInk.ByMouse)
                    {
                        var ring = KitControl.Inside(RectangleF.Inflate(tile, 2.5f * s, 2.5f * s), Width, Height);
                        SkiaKit.DrawFocusRing(g, ring, radius + 2.5f * s, under, s);
                    }
                }
            }

            void DrawCheck(Graphics g, RectangleF tile, float s)
            {
                float scale = pulse.Running && !Anim.Reduced ? Math.Max(0.2f, badgePop.Value) : 1f;
                float baseD = 14 * s, d = baseD * scale;
                float cx = tile.Right - baseD / 2f - 5 * s, cy = tile.Top + baseD / 2f + 5 * s;
                var badge = new RectangleF(cx - d / 2f, cy - d / 2f, d, d);
                SkiaKit.DrawCheckBadge(g, badge, KitInk.Accent, KitInk.InkEdge, 1.1f * s, KitInk.OnAccent, 1.8f * s * Math.Min(1f, scale), Ink.Tactile && !Ink.HighContrast);
            }
        }

        // Windows keeps appearance choices as three small desktop previews:
        // System sits first, then Light and Dark. The label lives outside the
        // thumbnail so a split preview never fights its own text.
        class ThemeCardPicker : KitControl
        {
            public int SelectedIndex;
            public event Action<int> Picked;
            int hover = -1, drawnIndex = -1;
            readonly float[] lift = new float[3];
            readonly Spring badgePop = new Spring(1, 1, 1, 0.004f);
            readonly KitPulse pulse;
            readonly Bitmap[] thumbCache = new Bitmap[3];
            int thumbKey, thumbW, thumbH;

            static readonly string[] Labels = { "Sistem", "Terang", "Gelap" };

            public ThemeCardPicker()
            {
                pulse = new KitPulse(StepAnim);
            }

            bool StepAnim(float dt)
            {
                if (IsDisposed || !Visible || Anim.Reduced)
                {
                    for (int i = 0; i < lift.Length; i++) lift[i] = i == hover && Enabled ? 1f : 0f;
                    badgePop.Snap(1f);
                    Invalidate();
                    return false;
                }
                badgePop.Step(dt);
                float rate = KitAnim.Decay(dt, 0.068f);
                bool moving = !badgePop.Settled;
                for (int i = 0; i < lift.Length; i++)
                {
                    float want = i == hover && Enabled ? 1f : 0f;
                    lift[i] += (want - lift[i]) * rate;
                    if (Math.Abs(want - lift[i]) < 0.008f) lift[i] = want;
                    else moving = true;
                }
                if (!moving) badgePop.Snap(1f);
                Invalidate();
                return moving;
            }

            void KickAnim()
            {
                if (!IsHandleCreated || !Visible || Anim.Reduced)
                {
                    for (int i = 0; i < lift.Length; i++) lift[i] = i == hover && Enabled ? 1f : 0f;
                    badgePop.Snap(1f);
                    pulse.Stop();
                    Invalidate();
                    return;
                }
                pulse.Start();
                Invalidate();
            }

            void ClearThumbCache()
            {
                for (int i = 0; i < thumbCache.Length; i++)
                {
                    if (thumbCache[i] != null) { thumbCache[i].Dispose(); thumbCache[i] = null; }
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { ClearThumbCache(); pulse.Dispose(); }
                base.Dispose(disposing);
            }

            // Previews paint the active style's real tones, so the cards always match the windows they choose
            static Tone NightTone { get { return Ink.Tactile ? Tone.TactileDark() : Tone.Dark(); } }
            static Tone PaperTone { get { return Ink.Tactile ? Tone.TactilePaper() : Tone.Paper(); } }

            float LabelH { get { return PrefsWindow.FitLine(15f * Ui, Ink.Semi(11f * Ui), 2 * Ui); } }
            float LabelGap { get { return 4f * Ui; } }

            internal static Size SettingsSize(float s) { return PreviewPickerSize(Labels, 252, 84, 7, s); }

            RectangleF TileRect(int i)
            {
                float s = Ui;
                float gap = 7 * s;
                float w = (Width - gap * 2) / 3f;
                float h = Math.Max(1f, Height - LabelH - LabelGap);
                return new RectangleF(i * (w + gap), 0, w, h);
            }

            RectangleF LabelRect(int i)
            {
                var t = TileRect(i);
                return new RectangleF(t.X, t.Bottom + LabelGap, t.Width, Math.Max(1f, Height - t.Bottom - LabelGap));
            }

            RectangleF HitRect(int i)
            {
                var t = TileRect(i);
                return new RectangleF(t.X, 0, t.Width, Height);
            }

            void Choose(int i)
            {
                i = Math.Max(0, Math.Min(Labels.Length - 1, i));
                bool changed = SelectedIndex != i;
                SelectedIndex = i;
                drawnIndex = i;
                if (changed && IsHandleCreated && Visible && !Anim.Reduced)
                {
                    Springs.Tune(badgePop, 0.19f, 0.78f);
                    badgePop.Value = 0.55f;
                    badgePop.Velocity = 2.6f;
                    badgePop.Target = 1f;
                    KickAnim();
                }
                else Invalidate();
                if (changed)
                {
                    AccessibilityNotifyClients(AccessibleEvents.Selection, i);
                    var h = Picked;
                    if (h != null) h(i);
                }
            }

            protected override AccessibleObject CreateAccessibilityInstance() { return new Access(this); }

            class Access : ControlAccessibleObject
            {
                readonly ThemeCardPicker owner;
                public Access(ThemeCardPicker owner) : base(owner) { this.owner = owner; }
                public override AccessibleRole Role { get { return AccessibleRole.PageTabList; } }
                public override int GetChildCount() { return Labels.Length; }
                public override AccessibleObject GetChild(int i) { return i >= 0 && i < Labels.Length ? new Item(owner, i) : null; }
                public override AccessibleObject GetSelected() { return GetChild(owner.SelectedIndex); }
                public override AccessibleObject GetFocused() { return owner.Focused ? GetSelected() : null; }
            }

            class Item : AccessibleObject
            {
                readonly ThemeCardPicker owner;
                readonly int index;
                public Item(ThemeCardPicker owner, int index) { this.owner = owner; this.index = index; }
                public override string Name { get { return Lang.T(Labels[index]); } }
                public override string Description { get { return index == 0 ? Lang.T("Mengikuti mode aplikasi Windows") : null; } }
                public override AccessibleRole Role { get { return AccessibleRole.RadioButton; } }
                public override AccessibleObject Parent { get { return owner.AccessibilityObject; } }
                public override AccessibleStates State
                {
                    get
                    {
                        return AccessibleStates.Selectable | AccessibleStates.Focusable |
                            (!owner.Enabled ? AccessibleStates.Unavailable : 0) |
                            (owner.Focused && index == owner.SelectedIndex ? AccessibleStates.Focused : 0) |
                            (index == owner.SelectedIndex ? AccessibleStates.Selected | AccessibleStates.Checked : 0);
                    }
                }
                public override Rectangle Bounds { get { return owner.RectangleToScreen(Rectangle.Round(owner.HitRect(index))); } }
                public override string DefaultAction { get { return Lang.T("Pilih"); } }
                public override void DoDefaultAction() { if (owner.Enabled) owner.Choose(index); }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int h = -1;
                for (int i = 0; i < Labels.Length; i++) if (HitRect(i).Contains(e.Location)) h = i;
                if (h != hover) { hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; KickAnim(); }
            }

            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Cursor = Cursors.Default; KickAnim(); }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (!Enabled || e.Button != MouseButtons.Left) return;
                Focus();
                for (int i = 0; i < Labels.Length; i++)
                {
                    if (HitRect(i).Contains(e.Location))
                    {
                        Choose(i);
                        return;
                    }
                }
            }

            protected override bool IsInputKey(Keys keyData)
            {
                switch (keyData & Keys.KeyCode)
                {
                    case Keys.Left:
                    case Keys.Right:
                    case Keys.Up:
                    case Keys.Down:
                    case Keys.Home:
                    case Keys.End:
                        return true;
                    default:
                        return base.IsInputKey(keyData);
                }
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (!Enabled) { base.OnKeyDown(e); return; }
                if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Up) { Choose(SelectedIndex - 1); e.Handled = true; return; }
                if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Down) { Choose(SelectedIndex + 1); e.Handled = true; return; }
                if (e.KeyCode == Keys.Home) { Choose(0); e.Handled = true; return; }
                if (e.KeyCode == Keys.End) { Choose(Labels.Length - 1); e.Handled = true; return; }
                base.OnKeyDown(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                KitInk.Smooth(g);
                var under = KitInk.Under(this);
                g.Clear(under);
                float s = Ui, radius = Ink.RadiusControl * s;
                var labelFont = Ink.Text(11f * s);
                var selectedFont = Ink.Semi(11f * s);

                if (drawnIndex != SelectedIndex) { drawnIndex = SelectedIndex; badgePop.Snap(1f); }
                for (int i = 0; i < Labels.Length; i++)
                {
                    var baseTile = TileRect(i);
                    float dy = pulse.Running ? -1.5f * s * lift[i] : 0f;
                    if (dy != 0f) baseTile.Offset(0, dy);
                    bool sel = i == SelectedIndex;
                    var tile = Ink.Tactile && !Ink.HighContrast
                        ? new RectangleF(baseTile.X + 0.5f * s, baseTile.Y + 0.5f * s, Math.Max(4f, baseTile.Width - 2f * s), Math.Max(4f, baseTile.Height - 2.5f * s))
                        : baseTile;
                    if (Ink.Tactile && !Ink.HighContrast)
                    {
                        var sh = tile; sh.Offset(1.4f * s, 2f * s);
                        SkiaKit.DrawSquircleBox(g, sh, radius, KitInk.HardShadow);
                    }
                    DrawThumb(g, tile, i, radius, s);

                    if (sel)
                    {
                        float inset = 1.25f * s;
                        SkiaKit.DrawSquircleBox(g, RectangleF.Inflate(tile, -inset, -inset), radius - inset, Color.Empty, KitInk.Accent, 2f * s);
                        DrawCheck(g, tile, s);
                    }
                    else if (Ink.Tactile && !Ink.HighContrast)
                        SkiaKit.DrawSquircleBox(g, tile, radius, Color.Empty, i == hover && Enabled ? KitInk.Text : KitInk.InkEdge, (i == hover ? 1.6f : 1.25f) * s);
                    else if (i == hover && Enabled)
                        SkiaKit.DrawSquircleBox(g, RectangleF.Inflate(tile, -0.5f * s, -0.5f * s), radius, Color.Empty, KitInk.Faint, 1f * s);

                    KitInk.Draw(g, Lang.T(Labels[i]), sel ? selectedFont : labelFont, sel || i == hover ? KitInk.Text : KitInk.Sub, LabelRect(i), ContentAlignment.MiddleCenter);
                    if (sel && Focused && ShowFocusCues && !KitInk.ByMouse)
                    {
                        var ring = KitControl.Inside(RectangleF.Inflate(tile, 2.5f * s, 2.5f * s), Width, Height);
                        SkiaKit.DrawFocusRing(g, ring, radius + 2.5f * s, under, s);
                    }
                }
            }

            // A selected tile gets one small accent seal, not a double outline.
            void DrawCheck(Graphics g, RectangleF tile, float s)
            {
                float scale = pulse.Running && !Anim.Reduced ? Math.Max(0.2f, badgePop.Value) : 1f;
                float baseD = 14 * s, d = baseD * scale;
                float cx = tile.Right - baseD / 2f - 5 * s, cy = tile.Top + baseD / 2f + 5 * s;
                var badge = new RectangleF(cx - d / 2f, cy - d / 2f, d, d);
                SkiaKit.DrawCheckBadge(g, badge, KitInk.Accent, KitInk.InkEdge, 1.1f * s, KitInk.OnAccent, 1.8f * s * Math.Min(1f, scale), Ink.Tactile && !Ink.HighContrast);
            }

            void DrawThumb(Graphics g, RectangleF tile, int kind, float radius, float s)
            {
                int pw = Math.Max(2, (int)Math.Ceiling(tile.Width));
                int ph = Math.Max(2, (int)Math.Ceiling(tile.Height));
                int key = unchecked((((Ink.Light ? 1 : 0) | (Ink.Tactile ? 2 : 0) | (Ink.HighContrast ? 4 : 0)) * 31
                    + KitInk.Accent.ToArgb()) * 31 + (int)Math.Round(s * 100f));
                if (thumbW != pw || thumbH != ph || thumbKey != key)
                {
                    ClearThumbCache();
                    thumbW = pw;
                    thumbH = ph;
                    thumbKey = key;
                }
                var bmp = thumbCache[kind];
                if (bmp == null)
                {
                    bmp = new Bitmap(pw, ph, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using (var bg = Graphics.FromImage(bmp))
                    {
                        bg.Clear(Color.Transparent);
                        SkiaKit.DrawThemePreview(bg, new RectangleF(0, 0, tile.Width, tile.Height), kind, NightTone, PaperTone, radius, s);
                    }
                    thumbCache[kind] = bmp;
                }
                SkiaKit.BlitUnscaled(g, bmp, (int)Math.Round(tile.X), (int)Math.Round(tile.Y));
            }
        }

        // Four actual material samples, using the same recipe as the island and
        // dock. The previews are derived from the recipe, not from a parallel
        // palette, so tuning a material never leaves Settings out of date.
        class MaterialPicker : KitControl
        {
            public int SelectedIndex;
            public string[] Notes = new string[0];
            public event Action<int> Picked;
            int hover = -1, drawnIndex = -1;
            readonly Spring selSpring = new Spring(0, 1, 1, 0.002f);
            readonly KitPulse pulse;
            readonly Bitmap[] sampleCache = new Bitmap[5];
            int sampleKey, sampleW, sampleH;

            static readonly GlassKind[] Kinds = { GlassKind.Clear, GlassKind.Liquid, GlassKind.Frost, GlassKind.Calm, GlassKind.Solid };
            static readonly string[] Labels = { "Bening", "Liquid", "Frost", "Kalem", "Solid" };

            public MaterialPicker()
            {
                pulse = new KitPulse(StepAnim);
            }

            bool StepAnim(float dt)
            {
                if (IsDisposed || !Visible || Anim.Reduced)
                {
                    selSpring.Snap(SelectedIndex);
                    Invalidate();
                    return false;
                }
                selSpring.Step(dt);
                bool more = !selSpring.Settled;
                if (!more) selSpring.Snap(SelectedIndex);
                Invalidate();
                return more;
            }

            void ClearSampleCache()
            {
                for (int i = 0; i < sampleCache.Length; i++)
                {
                    if (sampleCache[i] != null) { sampleCache[i].Dispose(); sampleCache[i] = null; }
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { ClearSampleCache(); pulse.Dispose(); }
                base.Dispose(disposing);
            }

            float Gap { get { return 5f * Ui; } }

            internal static Size SettingsSize(float s) { return PreviewPickerSize(Labels, 300, 64, 5, s); }

            RectangleF CellRect(int i)
            {
                float w = (Width - Gap * (Kinds.Length - 1)) / Kinds.Length;
                return new RectangleF(i * (w + Gap), 0, w, Height);
            }

            void Choose(int i)
            {
                i = Math.Max(0, Math.Min(Kinds.Length - 1, i));
                bool changed = SelectedIndex != i;
                int prev = SelectedIndex;
                SelectedIndex = i;
                drawnIndex = i;
                if (changed && IsHandleCreated && Visible && !Anim.Reduced)
                {
                    Springs.Tune(selSpring, 0.19f, 0.86f);
                    if (!pulse.Running) selSpring.Snap(prev);
                    selSpring.Target = i;
                    pulse.Start();
                }
                else selSpring.Snap(i);
                Invalidate();
                if (changed)
                {
                    AccessibilityNotifyClients(AccessibleEvents.Selection, i);
                    var h = Picked;
                    if (h != null) h(i);
                }
            }

            protected override AccessibleObject CreateAccessibilityInstance() { return new Access(this); }

            class Access : ControlAccessibleObject
            {
                readonly MaterialPicker owner;
                public Access(MaterialPicker owner) : base(owner) { this.owner = owner; }
                public override AccessibleRole Role { get { return AccessibleRole.PageTabList; } }
                public override int GetChildCount() { return Labels.Length; }
                public override AccessibleObject GetChild(int i) { return i >= 0 && i < Labels.Length ? new Item(owner, i) : null; }
                public override AccessibleObject GetSelected() { return GetChild(owner.SelectedIndex); }
                public override AccessibleObject GetFocused() { return owner.Focused ? GetSelected() : null; }
            }

            class Item : AccessibleObject
            {
                readonly MaterialPicker owner;
                readonly int index;
                public Item(MaterialPicker owner, int index) { this.owner = owner; this.index = index; }
                public override string Name { get { return Lang.T(Labels[index]); } }
                public override string Description
                {
                    get
                    {
                        if (owner.Notes != null && index < owner.Notes.Length) return owner.Notes[index];
                        return index == 0 ? Lang.T("Bening: blur paling kuat, warna latar paling terlihat") : null;
                    }
                }
                public override AccessibleRole Role { get { return AccessibleRole.RadioButton; } }
                public override AccessibleObject Parent { get { return owner.AccessibilityObject; } }
                public override AccessibleStates State
                {
                    get
                    {
                        return AccessibleStates.Selectable | AccessibleStates.Focusable |
                            (!owner.Enabled ? AccessibleStates.Unavailable : 0) |
                            (owner.Focused && index == owner.SelectedIndex ? AccessibleStates.Focused : 0) |
                            (index == owner.SelectedIndex ? AccessibleStates.Selected | AccessibleStates.Checked : 0);
                    }
                }
                public override Rectangle Bounds { get { return owner.RectangleToScreen(Rectangle.Round(owner.CellRect(index))); } }
                public override string DefaultAction { get { return Lang.T("Pilih"); } }
                public override void DoDefaultAction() { if (owner.Enabled) owner.Choose(index); }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int h = -1;
                for (int i = 0; i < Kinds.Length; i++) if (CellRect(i).Contains(e.Location)) h = i;
                if (h != hover) { hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            }

            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Cursor = Cursors.Default; Invalidate(); }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (!Enabled || e.Button != MouseButtons.Left) return;
                Focus();
                for (int i = 0; i < Kinds.Length; i++)
                {
                    if (CellRect(i).Contains(e.Location))
                    {
                        Choose(i);
                        return;
                    }
                }
            }

            protected override bool IsInputKey(Keys keyData)
            {
                switch (keyData & Keys.KeyCode)
                {
                    case Keys.Left:
                    case Keys.Right:
                    case Keys.Home:
                    case Keys.End:
                        return true;
                    default:
                        return base.IsInputKey(keyData);
                }
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (!Enabled) { base.OnKeyDown(e); return; }
                if (e.KeyCode == Keys.Left) { Choose(SelectedIndex - 1); e.Handled = true; return; }
                if (e.KeyCode == Keys.Right) { Choose(SelectedIndex + 1); e.Handled = true; return; }
                if (e.KeyCode == Keys.Home) { Choose(0); e.Handled = true; return; }
                if (e.KeyCode == Keys.End) { Choose(Kinds.Length - 1); e.Handled = true; return; }
                base.OnKeyDown(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                KitInk.Smooth(g);
                var under = KitInk.Under(this);
                g.Clear(under);
                float s = Ui, radius = Ink.RadiusControl * s;
                var labelFont = Ink.Text(11f * s);
                var selectedFont = Ink.Semi(11f * s);

                if (drawnIndex != SelectedIndex) { drawnIndex = SelectedIndex; selSpring.Snap(SelectedIndex); }
                float cellW = (Width - Gap * (Kinds.Length - 1)) / Kinds.Length;
                float glideIdx = pulse.Running ? Math.Max(-0.08f, Math.Min(Kinds.Length - 0.92f, selSpring.Value)) : SelectedIndex;
                var activeCard = new RectangleF(glideIdx * (cellW + Gap) + 0.75f * s, 1.75f * s, cellW - (Ink.Tactile ? 2.5f : 1.5f) * s, Height - (Ink.Tactile ? 4.5f : 3.5f) * s);
                bool tactileShadow = Ink.Tactile && !Ink.HighContrast;
                SkiaKit.DrawPlateBox(g, activeCard, radius, Ink.Mix(under, KitInk.Accent, Ink.Light ? 0.10f : 0.14f), Color.Empty, 0f,
                    shadow: tactileShadow, offX: 1.2f * s, offY: 1.8f * s);

                for (int i = 0; i < Kinds.Length; i++)
                {
                    var cell = CellRect(i);
                    var card = new RectangleF(cell.X + 0.75f * s, cell.Y + 1.75f * s, cell.Width - 1.5f * s, cell.Height - 3.5f * s);
                    bool sel = i == SelectedIndex;
                    if (!sel && i == hover && Enabled) SkiaKit.DrawSquircleBox(g, card, radius, KitInk.Hover);

                    var sample = new RectangleF(cell.X + 6 * s, cell.Y + 6 * s, cell.Width - 12 * s, 30 * s);
                    DrawSample(g, sample, Kinds[i], s);

                    float labelH = PrefsWindow.FitLine(15f * s, selectedFont, 2 * s);
                    var label = new RectangleF(cell.X, sample.Bottom + 2 * s, cell.Width, labelH);
                    KitInk.Draw(g, Lang.T(Labels[i]), sel ? selectedFont : labelFont, sel || i == hover ? KitInk.Text : KitInk.Sub, label, ContentAlignment.MiddleCenter);

                    if (sel && Focused && ShowFocusCues && !KitInk.ByMouse)
                    {
                        var ring = KitControl.Inside(RectangleF.Inflate(card, 2f * s, 2f * s), Width, Height);
                        SkiaKit.DrawFocusRing(g, ring, radius + 2f * s, under, s);
                    }
                }
                SkiaKit.DrawSquircleBox(g, activeCard, radius, Color.Empty, KitInk.Accent, 1.5f * s);
            }

            void DrawSample(Graphics g, RectangleF r, GlassKind kind, float s)
            {
                int idx = Array.IndexOf(Kinds, kind);
                if (idx < 0) { SkiaKit.DrawMaterialSample(g, r, kind, s); return; }
                int pw = Math.Max(2, (int)Math.Ceiling(r.Width));
                int ph = Math.Max(2, (int)Math.Ceiling(r.Height));
                int key = unchecked((((((Ink.Light ? 1 : 0) | (Ink.Tactile ? 2 : 0) | (Ink.HighContrast ? 4 : 0)) * 31
                    + Ink.Veil.ToArgb()) * 31 + KitInk.InkEdge.ToArgb()) * 31 + KitInk.Faint.ToArgb()) * 31 + (int)Math.Round(s * 100f));
                if (sampleW != pw || sampleH != ph || sampleKey != key)
                {
                    ClearSampleCache();
                    sampleW = pw;
                    sampleH = ph;
                    sampleKey = key;
                }
                var bmp = sampleCache[idx];
                if (bmp == null)
                {
                    bmp = new Bitmap(pw, ph, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using (var bg = Graphics.FromImage(bmp))
                    {
                        bg.Clear(Color.Transparent);
                        SkiaKit.DrawMaterialSample(bg, new RectangleF(0, 0, r.Width, r.Height), kind, s);
                    }
                    sampleCache[idx] = bmp;
                }
                SkiaKit.BlitUnscaled(g, bmp, (int)Math.Round(r.X), (int)Math.Round(r.Y));
            }

        }

        static Size PreviewPickerSize(string[] labels, int width, int height, int gap, float s)
        {
            if (Ink.TextScale <= 1f) return new Size((int)(width * s), (int)(height * s));
            var font = Ink.Semi(11f * s);
            float widest = 0;
            foreach (string label in labels) widest = Math.Max(widest, TextRenderer.MeasureText(Lang.T(label), font).Width);
            float preferredW = Math.Max(width * s, (widest + 6 * s) * labels.Length + (labels.Length - 1) * gap * s);
            float preferredH = (height - 15) * s + PrefsWindow.FitLine(15 * s, font, 2 * s);
            return new Size((int)Math.Ceiling(preferredW), (int)Math.Ceiling(preferredH));
        }
    }
}
