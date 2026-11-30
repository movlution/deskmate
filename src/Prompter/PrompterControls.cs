using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace Deskmate
{
    // Rounded well around a plain multiline TextBox
    class ScriptWell : Panel
    {
        public readonly TextBox Box = new KitText();
        float ui = 1;

        public ScriptWell()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Box.BorderStyle = BorderStyle.None;
            Box.Multiline = true;
            Box.AcceptsReturn = true;
            Box.WordWrap = true;
            Box.ScrollBars = ScrollBars.None;
            Box.GotFocus += delegate { Invalidate(); };
            Box.LostFocus += delegate { Invalidate(); };
            // Scrollbar follows the field tone
            Box.HandleCreated += delegate { Native.ThemeScroll(Box); };
            MouseDown += delegate { Box.Focus(); };
            Controls.Add(Box);
        }

        public void Place(float ui)
        {
            this.ui = ui;
            Box.Font = Ink.Text(14f * ui);
            Box.BackColor = KitInk.Group;
            Box.ForeColor = KitInk.Text;
            Box.SetBounds((int)(16 * ui), (int)(12 * ui), Math.Max(1, Width - (int)(22 * ui)), Math.Max(1, Height - (int)(24 * ui)));
            FitBars();
            Native.ThemeScroll(Box);
            Invalidate();
        }

        // Keep the rail stable while scripts reflow at large text sizes.
        public void FitBars()
        {
            if (Ink.TextScale > 1f)
            {
                if (Box.ScrollBars != ScrollBars.Vertical) Box.ScrollBars = ScrollBars.Vertical;
                return;
            }
            bool over;
            if (Box.IsHandleCreated) over = (Box.GetLineFromCharIndex(Box.TextLength) + 1) * Box.Font.Height > Box.ClientSize.Height;
            else
            {
                // No handle yet: measure the wrap
                var flags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;
                over = TextRenderer.MeasureText(Box.Text, Box.Font, new Size(Box.Width, int.MaxValue), flags).Height > Box.Height;
            }
            var want = over ? ScrollBars.Vertical : ScrollBars.None;
            if (Box.ScrollBars != want) Box.ScrollBars = want;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            KitInk.Smooth(g);
            g.Clear(KitInk.Under(this));
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            if (Ink.Tactile && !Ink.HighContrast)
            {
                Color edge = Box.Focused ? KitInk.Accent : KitInk.InkEdge;
                SkiaKit.DrawTactilePlate(g, r, 12 * ui, KitInk.Group, ui, 0f, edge, Box.Focused ? 1.75f : 1.3f, shadow: false);
                return;
            }
            SkiaKit.DrawSquircleBox(g, r, 12 * ui, KitInk.Group, Box.Focused ? KitInk.Faint : Ink.Mix(KitInk.Group, KitInk.Text, 0.07f), Box.Focused ? 1.4f : 1f);
        }
    }

    // Shortcut rows: action left, key caps right
    class KeyList : Control
    {
        public string[][] Rows = new string[0][];
        // Shared modifiers, spoken before each key
        public string Prefix = "";

        public KeyList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
        }

        float Ui { get { var w = FindForm() as KitWindow; return w != null ? w.Ui : 1f; } }

        public string Spoken()
        {
            var sb = new StringBuilder();
            foreach (var r in Rows)
            {
                sb.Append(r[0]).Append(": ").Append(Prefix).Append(r[1]);
                for (int i = 2; i < r.Length; i++) sb.Append(" / ").Append(r[i]);
                sb.Append(". ");
            }
            return sb.ToString().Trim();
        }

        float MeasureRow(string[] row, int width, float s, Font f, Font kf, Graphics g, float y, float rowH)
        {
            float right = width - 16 * s, capH = KitInk.LineH(kf, 22 * s, s);
            float caps = 0;
            for (int k = 1; k < row.Length; k++) caps += CapWidth(row[k], kf, s, right - 16 * s) + 5 * s;
            int labelW = (int)(right - 24 * s - caps);
            bool stacked = labelW < 72 * s;
            if (stacked) labelW = (int)(right - 16 * s);
            float labelH = Math.Max(KitInk.LineH(f, 22 * s, s), KitInk.WrapH(row[0], f, labelW) + 4 * s);
            if (g != null)
            {
                var label = new RectangleF(16 * s, y, Math.Max(1, labelW), stacked ? labelH : rowH);
                KitInk.DrawWrap(g, row[0], f, KitInk.Text, label, ContentAlignment.MiddleLeft);
            }

            float x = right, capY = stacked ? y + labelH : y + (rowH - capH) / 2;
            for (int k = row.Length - 1; k >= 1; k--)
            {
                float w = CapWidth(row[k], kf, s, right - 16 * s);
                if (stacked && x < right && x - w < 16 * s) { x = right; capY += capH + 4 * s; }
                if (g != null)
                {
                    var r = new RectangleF(x - w, capY, w, capH);
                    SkiaKit.DrawSquircleBox(g, r, 6 * s, KitInk.Line, Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : Color.Empty, 1f * s);
                    KitInk.Draw(g, row[k], kf, KitInk.Text, r, ContentAlignment.MiddleCenter);
                }
                x -= w + 5 * s;
            }
            return stacked ? capY - y + capH + 6 * s : Math.Max(capH + 6 * s, labelH);
        }

        static float CapWidth(string key, Font font, float s, float available)
        {
            return Math.Min(available, Math.Max(22 * s, TextRenderer.MeasureText(key, font).Width + 8 * s));
        }

        // Height that keeps every action and key cap readable at the current text size.
        public int MinHeight(int width, float s)
        {
            Font f = Ink.Text(13f * s), kf = Ink.Small(11.5f * s);
            float tallest = 0;
            foreach (var row in Rows) tallest = Math.Max(tallest, MeasureRow(row, width, s, f, kf, null, 0, 0));
            return (int)Math.Ceiling(12 * s + tallest * Rows.Length);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            KitInk.Smooth(g);
            g.Clear(KitInk.Under(this));
            float s = Ui, rowH = (Height - 12 * s) / Math.Max(1, Rows.Length);
            if (Ink.Tactile && !Ink.HighContrast)
                SkiaKit.DrawTactilePlate(g, new RectangleF(0.75f * s, 0.75f * s, Width - 3f * s, Height - 3.5f * s), 12 * s, KitInk.Group, s, 0f, KitInk.InkEdge, 1.4f, shadow: true);
            else
                SkiaKit.DrawSquircleBox(g, new RectangleF(0, 0, Width - 1, Height - 1), 12 * s, KitInk.Group);
            Font f = Ink.Text(13f * s), kf = Ink.Small(11.5f * s);
            for (int i = 0; i < Rows.Length; i++)
                MeasureRow(Rows[i], Width, s, f, kf, g, 6 * s + i * rowH, rowH);
        }
    }
}
