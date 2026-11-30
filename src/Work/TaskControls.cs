using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Deskmate
{
    // Colours and text shared by the task controls. Everything derives from KitInk tokens
    static class TaskInk
    {
        public static Color Card { get { return KitInk.Group; } }
        public static Color RowHover { get { return Ink.Mix(KitInk.Group, KitInk.Hover, 0.55f); } }
        public static Color RowSelected { get { return KitInk.Hover; } }
        public static Color RowPressed { get { return Ink.HighContrast ? KitInk.Window : Ink.Mix(KitInk.Group, KitInk.Line, 0.85f); } }
        public static Color Field { get { return Ink.Mix(KitInk.Group, KitInk.Text, 0.05f); } }

        // Accent laid softly over a surface: selected rail item, today chip, empty-state tile.
        // Light paper needs a little less wash for the same presence.
        public static Color Wash(Color bg, float k) { return Ink.Mix(bg, KitInk.Accent, Ink.Light ? k * 0.85f : k); }

        // Corner of a row highlight inset into a card: the radii nest (card radius minus the inset)
        public static float RowRadius(float inset, float s) { return Math.Max(4 * s, Ink.RadiusCard * s - inset); }

        // Opaque blend: GDI text ignores alpha, so fades are mixed into the background instead
        public static Color Fade(Color bg, Color fg, float a) { return Ink.Mix(bg, fg, Math.Max(0f, Math.Min(1f, a))); }

        public static string FirstLine(string notes)
        {
            if (string.IsNullOrEmpty(notes)) return "";
            foreach (var raw in notes.Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length > 0) return l.Length > 200 ? l.Substring(0, 200) : l;
            }
            return "";
        }

        // "Hari ini", "Besok", or the date; the hour only when the task has one
        public static string DueText(DateTime d)
        {
            string day;
            if (d.Date == DateTime.Today) day = Lang.T("Hari ini");
            else if (d.Date == DateTime.Today.AddDays(1)) day = Lang.T("Besok");
            else if (d.Date == DateTime.Today.AddDays(-1)) day = Lang.T("Kemarin");
            else day = d.ToString(d.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy", Fmt.Id);
            return d.TimeOfDay == TimeSpan.Zero ? day : day + " " + Fmt.Hm(d);
        }

        // Whole-day overdue, or past the hour for a timed task
        public static bool Overdue(TodoItem t)
        {
            if (t.Done || !t.Due.HasValue) return false;
            var d = t.Due.Value;
            return d.TimeOfDay == TimeSpan.Zero ? d.Date < DateTime.Today : d < DateTime.Now;
        }

        // Checkmark inside a box, drawn to progress p (0..1) via SkiaKit.
        public static void CheckMark(Graphics g, RectangleF box, Color c, float p, float width)
        {
            if (p <= 0) return;
            var a = new PointF(box.X + box.Width * 0.27f, box.Y + box.Height * 0.53f);
            var b = new PointF(box.X + box.Width * 0.44f, box.Y + box.Height * 0.69f);
            var d = new PointF(box.X + box.Width * 0.74f, box.Y + box.Height * 0.34f);
            float l1 = (float)Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            float l2 = (float)Math.Sqrt((d.X - b.X) * (d.X - b.X) + (d.Y - b.Y) * (d.Y - b.Y));
            float run = p * (l1 + l2);
            if (run <= l1)
            {
                SkiaKit.DrawLine(g, c, width, a.X, a.Y, a.X + (b.X - a.X) * run / l1, a.Y + (b.Y - a.Y) * run / l1);
                return;
            }
            float k = Math.Min(1f, (run - l1) / l2);
            SkiaKit.DrawLines(g, c, width, new[] { a, b, new PointF(b.X + (d.X - b.X) * k, b.Y + (d.Y - b.Y) * k) });
        }

        // Rounded fill through SkiaKit
        public static void Pill(Graphics g, RectangleF r, float radius, Color c) { SkiaKit.DrawSquircleBox(g, r, radius, c); }

        // Soft accent tile with a glyph, centred above an empty state's text
        public static RectangleF EmptyTile(Graphics g, float cx, float cy, float box, Color back, string glyph, float s)
        {
            var tile = new RectangleF(cx - box / 2, cy - box / 2, box, box);
            SkiaKit.DrawSquircleBox(g, tile, Ink.RadiusControl * s, Wash(back, 0.14f));
            if (glyph != null) KitInk.Draw(g, glyph, Ink.Icons(box * 0.5f), KitInk.Accent, tile, ContentAlignment.MiddleCenter);
            return tile;
        }

        // Extra height an empty state's title and hint need beyond their 100 % boxes (24 + 22)
        public static float EmptyGrow(Font ft, string sub, float width, float s)
        {
            return EmptyTitleH(ft, s) - 24 * s + (sub.Length > 0 ? EmptySubH(sub, width, s) - 22 * s : 0);
        }

        static float EmptyTitleH(Font ft, float s) { return KitInk.LineH(ft, 24 * s, s); }
        static float EmptySubH(string sub, float width, float s)
        {
            return Ink.TextScale <= 1f ? 22 * s : Math.Max(22 * s, KitInk.WrapH(sub, Ink.Text(12.5f * s), (int)width) + 2 * s);
        }

        // Empty state's title, then its hint, which wraps at a larger Windows text size
        public static void EmptyText(Graphics g, string title, Font ft, string sub, float x, float width, float ty, float s)
        {
            float th = EmptyTitleH(ft, s);
            KitInk.Draw(g, title, ft, KitInk.Text, new RectangleF(x, ty, width, th), ContentAlignment.MiddleCenter);
            if (sub.Length == 0) return;
            var r = new RectangleF(x, ty + th, width, EmptySubH(sub, width, s));
            if (Ink.TextScale <= 1f) KitInk.Draw(g, sub, Ink.Text(12.5f * s), KitInk.Sub, r, ContentAlignment.MiddleCenter);
            else KitInk.DrawWrap(g, sub, Ink.Text(12.5f * s), KitInk.Sub, r, ContentAlignment.MiddleCenter);
        }
    }

    // Wheel that reaches a control under the cursor even while a text box has the focus
    interface IWheelTarget
    {
        void Wheel(int delta);
    }

    // Round icon button without chrome: hover pill, glyph from the icon font
    sealed class TaskIconButton : KitControl
    {
        public char Glyph = '\uE712';
        public float GlyphPx = 16;
        public Func<Color> Back;
        public bool Active;
        public Color ActiveColor = Color.Empty;
        public Color DotColor;
        bool pressed;
        public TaskIconButton()
        {
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            AccessibleRole = AccessibleRole.PushButton;
            Cursor = Cursors.Hand;
        }

        protected override bool IsInputKey(Keys key) { return key == Keys.Enter || base.IsInputKey(key); }

        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseLeave(EventArgs e) { pressed = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool fire = pressed && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location);
            pressed = false;
            Invalidate();
            if (fire) OnClick(EventArgs.Empty);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { e.Handled = true; OnClick(EventArgs.Empty); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            KitInk.Smooth(g);
            Color back = Back != null ? Back() : TaskInk.Card;
            g.Clear(back);
            var r = new RectangleF(1, 1, Width - 2.5f, Height - 2.5f);
            // Soft squircle, not a circle: icon buttons are buttons, pills are for chips
            float radius = Math.Min(r.Height / 2f, Ink.RadiusControl * Ui);
            Color actCol = ActiveColor.IsEmpty ? KitInk.Accent : ActiveColor;
            if (Enabled && (Hovered || pressed || Active))
            {
                // States step away from whatever surface the button sits on (window, card, tinted note header)
                Color fill = pressed ? Ink.Mix(back, KitInk.Text, 0.14f) : (Hovered ? Ink.Mix(back, KitInk.Text, 0.08f) : TaskInk.Wash(back, 0.16f));
                Color edge = Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : Color.Empty;
                SkiaKit.DrawSquircleBox(g, r, radius, fill, edge, 1.15f * Ui);
            }
            Color fg = !Enabled ? KitInk.Disabled : (Active ? actCol : (Hovered ? KitInk.Text : KitInk.Sub));
            KitInk.Draw(g, Glyph.ToString(), Ink.Icons(GlyphPx * Ui), fg, r, ContentAlignment.MiddleCenter);
            if (Enabled && !DotColor.IsEmpty)
            {
                float s = Ui;
                float ds = 6.5f * s;
                float dx = r.Right - ds - 3 * s;
                float dy = r.Bottom - ds - 3 * s;
                SkiaKit.DrawEllipseBox(g, new RectangleF(dx - 1.5f * s, dy - 1.5f * s, ds + 3 * s, ds + 3 * s), back);
                SkiaKit.DrawEllipseBox(g, new RectangleF(dx, dy, ds, ds), DotColor);
            }
            Ring(g, r, radius);
        }
    }

    // List title above the tasks. In a narrow window it doubles as the list switcher
    sealed class TaskTitle : KitControl
    {
        public string Title = "", Subtitle = "";
        bool compact;
        public Func<Color> Back;

        public TaskTitle() { SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false); TabStop = false; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Compact
        {
            get { return compact; }
            set { compact = value; TabStop = value; Cursor = value ? Cursors.Hand : Cursors.Default; AccessibleRole = value ? AccessibleRole.PushButton : AccessibleRole.StaticText; Invalidate(); }
        }

        protected override bool IsInputKey(Keys key) { return key == Keys.Enter || base.IsInputKey(key); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (compact && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location)) OnClick(EventArgs.Empty);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (compact && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)) { e.Handled = true; OnClick(EventArgs.Empty); }
        }

        // Title line, then the subtitle on its own line with air above it; shared with the notes header
        internal static void Lines(float s, out float titleH, out float subTop, out float subH)
        {
            titleH = KitInk.LineH(Ink.Display(22f * s), 30 * s, s);
            subTop = titleH + Ink.Sp8 * s - 2 * s;
            subH = KitInk.LineH(Ink.Text(12.5f * s), 20 * s, s);
        }

        internal static int PreferredHeight(float s)
        {
            float titleH, subTop, subH;
            Lines(s, out titleH, out subTop, out subH);
            return (int)Math.Ceiling(subTop + subH);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            KitInk.Smooth(g);
            g.Clear(Back != null ? Back() : TaskInk.Card);
            float s = Ui;
            var ft = Ink.Display(22f * s);
            var fs = Ink.Text(12.5f * s);
            float titleH, subTop, subH;
            Lines(s, out titleH, out subTop, out subH);
            float room = Width - (compact ? 26 * s : 0);
            float w = compact ? Math.Min(room, KitInk.MeasureWidth(g, Title, ft) + 2 * s) : room;
            KitInk.Draw(g, Title, ft, KitInk.Text, new RectangleF(0, 0, w, titleH), ContentAlignment.MiddleLeft);
            if (compact) KitInk.Draw(g, "\uE70D", Ink.Icons(12f * s), Hovered ? KitInk.Text : KitInk.Sub, new RectangleF(w, 0, 20 * s, titleH), ContentAlignment.MiddleCenter);
            if (Subtitle.Length > 0)
                KitInk.Draw(g, Subtitle, fs, KitInk.Sub, new RectangleF(0, subTop, Width, subH), ContentAlignment.MiddleLeft);
            if (compact) Ring(g, new RectangleF(0, 0, Math.Min(Width, w + 22 * s), titleH), Ink.RadiusControl * s);
        }
    }

    // Quiet sync line: dot and text. Clicking an error tries again
    sealed class TaskSyncStatus : KitControl
    {
        public new string Text = "";
        public bool Error, Busy;
        public Func<Color> Back;

        public TaskSyncStatus()
        {
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
        }

        public void Set(string text, bool error, bool busy)
        {
            if (text == Text && error == Error && busy == Busy) return;
            Text = text; Error = error; Busy = busy;
            AccessibleName = text;
            TabStop = error;
            Cursor = error ? Cursors.Hand : Cursors.Default;
            AccessibleRole = error ? AccessibleRole.PushButton : AccessibleRole.StaticText;
            Invalidate();
        }

        public int PreferredWidth()
        {
            float s = Ui;
            return KitInk.MeasureWidth(Text, Ink.Text(12f * s)) + (int)Math.Ceiling(18 * s);
        }

        protected override bool IsInputKey(Keys key) { return key == Keys.Enter || base.IsInputKey(key); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (Error && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location)) OnClick(EventArgs.Empty);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Error && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)) { e.Handled = true; OnClick(EventArgs.Empty); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            KitInk.Smooth(g);
            Color back = Back != null ? Back() : KitInk.Window;
            g.Clear(back);
            if (Text.Length == 0) return;
            float s = Ui;
            Color c = Error ? Ink.Base.Negative : KitInk.Sub;
            float d = 7 * s, cy = Height / 2f;
            // A busy dot breathes; reduced motion keeps it steady. Synced reads as the calm positive mint
            Color dot = Busy && !Anim.Reduced ? TaskInk.Fade(back, c, 0.45f + 0.55f * (float)(0.5 + 0.5 * Math.Sin(Environment.TickCount / 220.0))) : (Error ? c : Busy ? KitInk.Faint : Ink.Base.Positive);
            SkiaKit.DrawEllipseBox(g, new RectangleF(1 * s, cy - d / 2, d, d), dot);
            KitInk.Draw(g, Text, Ink.Text(12f * s), c, new RectangleF(d + Ink.Sp8 * s, 0, Width - d - Ink.Sp8 * s, Height), ContentAlignment.MiddleLeft);
            Ring(g, new RectangleF(0, 0, Width - 1, Height - 1), Ink.RadiusControl * s / 2);
        }
    }

    // Sidebar of views and lists
    sealed class RailItem
    {
        public const int View = 0, List = 1, Heading = 2, New = 3;
        public int Kind;
        public string Key = "", Text = "";
        public int Count = -1;
        public char Glyph;
    }

    sealed class TaskRail : KitControl, IWheelTarget
    {
        public List<RailItem> Items = new List<RailItem>();
        public event Action<string> Picked;
        public event Action<string, Point> ItemMenu;
        public event Action NewList;
        string selected = "";
        int hover = -1;
        float scroll;
        // The selection pill slides to the new pick (content coordinates); NaN when settled
        float glideY = float.NaN;
        KitGlide glide;
        float glideFrom;
        readonly Timer anim = new Timer { Interval = 15 };

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Selected
        {
            get { return selected; }
            set
            {
                if (selected == value) return;
                int from = IndexOfKey(selected);
                selected = value;
                int to = IndexOfKey(selected);
                if (from >= 0 && to >= 0 && IsHandleCreated && Visible && !Anim.Reduced)
                {
                    glideFrom = float.IsNaN(glideY) ? Cell(from).Y + scroll : glideY;
                    glideY = glideFrom;
                    glide.Begin(0);
                    anim.Start();
                }
                else { glideY = float.NaN; anim.Stop(); }
                Invalidate();
                AccessibilityNotifyClients(AccessibleEvents.Selection, 0);
            }
        }

        public TaskRail()
        {
            AccessibleRole = AccessibleRole.List;
            anim.Tick += delegate
            {
                int to = IndexOfKey(selected);
                float t = glide.Sample(1, 0.2f);
                if (to < 0 || t >= 1) { glideY = float.NaN; anim.Stop(); }
                else glideY = glideFrom + (Cell(to).Y + scroll - glideFrom) * t;
                Invalidate();
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) anim.Dispose();
            base.Dispose(disposing);
        }

        float RowH { get { return KitInk.ControlH(Ink.Semi(13.5f * Ui), (int)(36 * Ui), Ui); } }
        // Section heading: a caption with a section's worth of air above it
        float HeadLine { get { return KitInk.LineH(Ink.SmallSemi(11f * Ui), 20 * Ui, Ui); } }
        float HeadH { get { return (Ink.Sp32 + 4 - 20) * Ui + HeadLine; } }
        float Gap { get { return 2 * Ui; } }

        // Widest row: glyph column, the label in its selected weight, and its count
        public int PreferredWidth()
        {
            float s = Ui, w = 0;
            var fBold = Ink.Semi(13.5f * s);
            var fCount = Ink.Small(11.5f * s);
            foreach (var it in Items)
            {
                if (it.Kind == RailItem.Heading) continue;
                float tw = KitInk.MeasureWidth(it.Text, fBold);
                if (it.Count >= 0) tw += KitInk.MeasureWidth(it.Count.ToString(CultureInfo.InvariantCulture), fCount) + 6 * s;
                w = Math.Max(w, tw);
            }
            return (int)Math.Ceiling(w + (4 + 42 + 12 + 4 + 4) * s);
        }

        float Height2(RailItem it) { return it.Kind == RailItem.Heading ? HeadH : RowH; }

        float Total()
        {
            float y = 4 * Ui;
            foreach (var it in Items) y += Height2(it) + Gap;
            return y + 4 * Ui;
        }

        RectangleF Cell(int i)
        {
            float y = 4 * Ui - scroll;
            for (int k = 0; k < i; k++) y += Height2(Items[k]) + Gap;
            return new RectangleF(4 * Ui, y, Width - 8 * Ui, Height2(Items[i]));
        }

        int IndexAt(Point p)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i].Kind == RailItem.Heading) continue;
                if (Cell(i).Contains(p)) return i;
            }
            return -1;
        }

        int IndexOfKey(string key)
        {
            for (int i = 0; i < Items.Count; i++) if (Items[i].Kind != RailItem.Heading && Items[i].Kind != RailItem.New && Items[i].Key == key) return i;
            return -1;
        }

        public void Wheel(int delta)
        {
            float max = Math.Max(0, Total() - Height);
            scroll = Math.Max(0, Math.Min(max, scroll - delta / 120f * 48 * Ui));
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexAt(e.Location);
            if (i != hover) { hover = i; Cursor = i >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { hover = -1; base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int i = IndexAt(e.Location);
            if (i < 0) return;
            var it = Items[i];
            if (e.Button == MouseButtons.Right)
            {
                if (it.Kind == RailItem.List && ItemMenu != null) ItemMenu(it.Key, PointToScreen(e.Location));
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            Activate(it);
        }

        void Activate(RailItem it)
        {
            if (it.Kind == RailItem.New) { if (NewList != null) NewList(); return; }
            if (it.Kind == RailItem.Heading) return;
            Selected = it.Key;
            if (Picked != null) Picked(it.Key);
        }

        protected override bool IsInputKey(Keys key) { return key == Keys.Up || key == Keys.Down || key == Keys.Enter || base.IsInputKey(key); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int at = IndexOfKey(selected);
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
            {
                int step = e.KeyCode == Keys.Down ? 1 : -1;
                for (int i = at + step; i >= 0 && i < Items.Count; i += step)
                    if (Items[i].Kind == RailItem.View || Items[i].Kind == RailItem.List) { Activate(Items[i]); Reveal(i); break; }
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Apps || (e.Shift && e.KeyCode == Keys.F10))
            {
                if (at >= 0 && Items[at].Kind == RailItem.List && ItemMenu != null) { var c = Cell(at); ItemMenu(Items[at].Key, PointToScreen(new Point((int)c.X + 20, (int)c.Bottom))); }
                e.Handled = true;
            }
        }

        void Reveal(int i)
        {
            var c = Cell(i);
            if (c.Top < 0) scroll += c.Top - 4 * Ui;
            else if (c.Bottom > Height) scroll += c.Bottom - Height + 4 * Ui;
            scroll = Math.Max(0, Math.Min(Math.Max(0, Total() - Height), scroll));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            KitInk.Smooth(g);
            g.Clear(KitInk.Window);
            float s = Ui;
            SkiaKit.DrawDeskPaperPattern(g, e.ClipRectangle, s);
            var fText = Ink.Text(13.5f * s);
            var fBold = Ink.Semi(13.5f * s);
            var fHead = Ink.SmallSemi(11f * s);
            var fCount = Ink.Small(11.5f * s);
            var fIcon = Ink.Icons(15f * s);
            float radius = Ink.RadiusControl * s;
            bool gliding = !float.IsNaN(glideY);
            int selAt = IndexOfKey(selected);
            if (gliding && selAt >= 0)
            {
                var sc = Cell(selAt);
                TaskInk.Pill(g, new RectangleF(sc.X, glideY - scroll, sc.Width, sc.Height), radius, TaskInk.Wash(KitInk.Window, 0.16f));
            }
            for (int i = 0; i < Items.Count; i++)
            {
                var it = Items[i];
                var c = Cell(i);
                if (c.Bottom < 0 || c.Top > Height) continue;
                if (it.Kind == RailItem.Heading)
                {
                    // Caption in Faint, sitting on the bottom of its band, aligned with the row text
                    float hl = HeadLine;
                    KitInk.Draw(g, it.Text, fHead, KitInk.Faint, new RectangleF(c.X + Ink.Sp12 * s, c.Bottom - hl - 2 * s, c.Width - Ink.Sp12 * s, hl), ContentAlignment.MiddleLeft);
                    continue;
                }
                bool sel = it.Kind != RailItem.New && it.Key == selected;
                bool hov = i == hover;
                // Selected: a soft accent-tinted pill with accent glyph; hover: one tint step. Tactile adds ink edge + desk shadow.
                if (sel && !gliding)
                {
                    if (Ink.Tactile && !Ink.HighContrast)
                    {
                        var selR = new RectangleF(c.X, c.Y, Math.Max(8f, c.Width - 1.5f * s), Math.Max(8f, c.Height - 2f * s));
                        SkiaKit.DrawPlateBox(g, selR, radius, TaskInk.Wash(KitInk.Group, hov ? 0.24f : 0.18f), KitInk.InkEdge, 1.3f * s, shadow: true, offX: 1.2f * s, offY: 1.8f * s);
                    }
                    else SkiaKit.DrawSquircleBox(g, c, radius, TaskInk.Wash(KitInk.Window, hov ? 0.20f : 0.16f));
                }
                else if (hov && !sel)
                {
                    SkiaKit.DrawSquircleBox(g, c, radius, KitInk.Hover, Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : Color.Empty, 1f * s);
                }
                Color fg = sel ? KitInk.Text : (hov ? KitInk.Text : KitInk.Sub);
                Color glyph = sel ? KitInk.Accent : fg;
                KitInk.Draw(g, it.Glyph.ToString(), fIcon, glyph, new RectangleF(c.X + 10 * s, c.Y, 24 * s, c.Height), ContentAlignment.MiddleCenter);
                float right = c.Right - Ink.Sp12 * s;
                if (it.Count >= 0)
                {
                    string n = it.Count.ToString(CultureInfo.InvariantCulture);
                    int w = KitInk.MeasureWidth(g, n, fCount);
                    if (it.Count > 0) KitInk.Draw(g, n, fCount, sel ? KitInk.Text : KitInk.Faint, new RectangleF(right - w - 2 * s, c.Y, w + 4 * s, c.Height), ContentAlignment.MiddleRight);
                    right -= w + 6 * s;
                }
                KitInk.Draw(g, it.Text, sel ? fBold : fText, fg, new RectangleF(c.X + 42 * s, c.Y, Math.Max(10, right - (c.X + 42 * s)), c.Height), ContentAlignment.MiddleLeft);
            }
            int at = IndexOfKey(selected);
            if (at >= 0) Ring(g, Cell(at), radius);
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Access(this); }

        class Access : ControlAccessibleObject
        {
            readonly TaskRail owner;
            public Access(TaskRail owner) : base(owner) { this.owner = owner; }
            public override AccessibleRole Role { get { return AccessibleRole.List; } }
            public override int GetChildCount() { return owner.Items.Count; }
            public override AccessibleObject GetChild(int i) { return i >= 0 && i < owner.Items.Count ? new Row(owner, i) : null; }
        }

        class Row : AccessibleObject
        {
            readonly TaskRail owner;
            readonly int index;
            public Row(TaskRail owner, int index) { this.owner = owner; this.index = index; }
            RailItem Item { get { return owner.Items[index]; } }
            public override string Name { get { return Item.Count >= 0 ? Item.Text + ", " + Item.Count : Item.Text; } }
            public override AccessibleRole Role { get { return Item.Kind == RailItem.Heading ? AccessibleRole.StaticText : AccessibleRole.ListItem; } }
            public override AccessibleObject Parent { get { return owner.AccessibilityObject; } }
            public override AccessibleStates State
            {
                get { return Item.Kind == RailItem.Heading ? AccessibleStates.ReadOnly : AccessibleStates.Selectable | AccessibleStates.Focusable | (Item.Key == owner.selected && Item.Kind != RailItem.New ? AccessibleStates.Selected : 0); }
            }
            public override Rectangle Bounds { get { return owner.RectangleToScreen(Rectangle.Round(owner.Cell(index))); } }
            public override string DefaultAction { get { return Lang.T("Pilih"); } }
            public override void DoDefaultAction() { owner.Activate(Item); }
        }
    }

    // Borderless entry that hands the wheel to the task list and supports clean placeholders
    sealed class TaskAddBox : KitText
    {
        public IWheelTarget Wheel;
        public string Placeholder = "";
        int lastLen;

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if ((lastLen == 0) != (TextLength == 0)) Invalidate();
            lastLen = TextLength;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x020A && Wheel != null)
            {
                Wheel.Wheel((short)(((long)m.WParam >> 16) & 0xFFFF));
                return;
            }
            base.WndProc(ref m);
            if ((m.Msg == 0x000F || m.Msg == 0x0318) && TextLength == 0 && !string.IsNullOrEmpty(Placeholder) && IsHandleCreated)
            {
                var rect = Multiline ? new Rectangle(2, 1, Math.Max(1, Width - 4), Math.Max(1, Height - 2))
                                     : new Rectangle(2, 0, Math.Max(1, Width - 4), Math.Max(1, Height));
                var flags = Multiline
                    ? (TextFormatFlags.Top | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak)
                    : (TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                if (m.Msg == 0x0318 && m.WParam != IntPtr.Zero)
                {
                    using (var g = Graphics.FromHdc(m.WParam))
                        TextRenderer.DrawText(g, Placeholder, Font, rect, KitInk.Sub, flags);
                }
                else
                {
                    using (var g = CreateGraphics())
                        TextRenderer.DrawText(g, Placeholder, Font, rect, KitInk.Sub, flags);
                }
            }
        }
    }
}
