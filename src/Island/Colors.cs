using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace Deskmate
{
    // Own colours: three picks, palette derived like the pack site
    partial class Island
    {
        Dictionary<string, string> packColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static readonly string[] PaletteKeys =
        {
            "bg", "text", "sub", "faint", "fill", "fillHover", "line", "accent", "onAccent", "progress",
            "card.bg", "card.text", "card.sub", "card.faint", "card.fill", "card.fillHover", "card.line", "card.accent", "card.onAccent",
        };

        bool CustomOn { get { return settings.GetBool("look.custom", false); } }

        // Pick, or the look on screen now
        public Color CustomColor(string key)
        {
            Color c;
            if (ParseHex(settings.Get("look." + key, ""), out c)) return c;
            return key == "bg" ? Ink.Base.Bg : key == "text" ? Ink.Base.Text : Ink.Base.Accent;
        }

        public void SetCustom(bool on)
        {
            if (on)
                foreach (var k in new[] { "bg", "text", "accent" })
                    if (settings.Get("look." + k, "").Length == 0) settings.Set("look." + k, HexOf(CustomColor(k)));
            settings.Set("look.custom", on);
            settings.Save();
            RefreshColors();
        }

        public void SetCustomColor(string key, Color c)
        {
            settings.Set("look." + key, HexOf(c));
            settings.Save();
            RefreshColors();
        }

        // Pack colours, then own colours on top
        Dictionary<string, string> MergedColors()
        {
            var colors = new Dictionary<string, string>(packColors, StringComparer.OrdinalIgnoreCase);
            if (CustomOn)
                foreach (var kv in DerivePalette(CustomColor("bg"), CustomColor("text"), CustomColor("accent"))) colors[kv.Key] = kv.Value;
            return colors;
        }

        // Live preview without reloading pack images
        void RefreshColors()
        {
            Ink.SetPack(MergedColors());
            Ink.Apply(Ink.Light);
            WallApply();
            ResetFrost();
            Kick();
        }

        public static Color EnforceContrast(Color c, Color bg, double minContrast)
        {
            if (Contrast(c, bg) >= minContrast) return c;
            Color white = Color.FromArgb(255, 255, 255, 255);
            Color dark = Color.FromArgb(255, 0, 0, 0);
            Color target = Contrast(white, bg) >= Contrast(dark, bg) ? white : dark;
            Color res = c;
            for (int i = 0; i < 24 && Contrast(res, bg) < minContrast; i++)
                res = MixRound(res, target, 0.15);
            if (Contrast(res, bg) < minContrast && Contrast(target, bg) > Contrast(res, bg))
                res = target;
            return res;
        }

        // Same maths as derive() in pack.js
        public static Dictionary<string, string> DerivePalette(Color bg, Color text, Color accent)
        {
            var white = Color.White;
            var dark = Color.FromArgb(255, 0, 0, 0);
            var d = new Dictionary<string, string>();

            // 1. Enforce Primary Text Floor (min 7.0:1 so sub and faint have headroom, fallback >= 4.5)
            text = EnforceContrast(text, bg, 7.0);
            if (Contrast(text, bg) < 4.5) text = EnforceContrast(text, bg, 4.5);

            // 2. Derive and enforce Sub (>= 4.5:1) and Faint (>= 3.0:1)
            Color sub = EnforceContrast(MixRound(text, bg, 0.24), bg, 4.5);
            Color faint = EnforceContrast(MixRound(text, bg, 0.44), bg, 3.0);

            // 3. Enforce Accent Floor (>= 3.5:1 against bg)
            accent = EnforceContrast(accent, bg, 3.5);

            // 4. OnAccent contrast guarantee (>= 4.5:1)
            Color onAccent = Contrast(white, accent) >= Contrast(dark, accent) ? white : dark;
            onAccent = EnforceContrast(onAccent, accent, 4.5);

            d["bg"] = HexOf(bg);
            d["text"] = HexOf(text);
            d["accent"] = d["progress"] = HexOf(accent);
            d["sub"] = HexOf(sub);
            d["faint"] = HexOf(faint);
            var tint = MixRound(accent, white, 0.2);
            d["fill"] = AlphaHex(tint, 0x2E);
            d["fillHover"] = AlphaHex(tint, 0x4A);
            d["line"] = AlphaHex(tint, 0x3A);
            d["onAccent"] = HexOf(onAccent);

            // 5. Card Palette Derivation with Symmetric Floors
            Color cbg = text;
            Color ctext = EnforceContrast(bg, cbg, 7.0);
            if (Contrast(ctext, cbg) < 4.5) ctext = EnforceContrast(ctext, cbg, 4.5);
            Color csub = EnforceContrast(MixRound(ctext, cbg, 0.24), cbg, 4.5);
            Color cfaint = EnforceContrast(MixRound(ctext, cbg, 0.44), cbg, 3.0);
            Color ca = EnforceContrast(accent, cbg, 3.5);
            Color conAccent = Contrast(white, ca) >= Contrast(dark, ca) ? white : dark;
            conAccent = EnforceContrast(conAccent, ca, 4.5);

            d["card.bg"] = HexOf(cbg);
            d["card.text"] = HexOf(ctext);
            d["card.sub"] = HexOf(csub);
            d["card.faint"] = HexOf(cfaint);
            d["card.accent"] = HexOf(ca);
            d["card.fill"] = AlphaHex(ca, 0x1E);
            d["card.fillHover"] = AlphaHex(ca, 0x35);
            d["card.line"] = AlphaHex(ca, 0x30);
            d["card.onAccent"] = HexOf(conAccent);
            return d;
        }

        static Color MixRound(Color a, Color b, double k)
        {
            Func<int, int, int> m = (x, y) => (int)Math.Round(x + (y - x) * k, MidpointRounding.AwayFromZero);
            return Color.FromArgb(255, m(a.R, b.R), m(a.G, b.G), m(a.B, b.B));
        }

        // WCAG relative luminance
        static double Luminance(Color c)
        {
            Func<int, double> ch = v => { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); };
            return 0.2126 * ch(c.R) + 0.7152 * ch(c.G) + 0.0722 * ch(c.B);
        }

        public static double Contrast(Color a, Color b)
        {
            double x = Luminance(a), y = Luminance(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        public static string HexOf(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

        static string AlphaHex(Color c, int a) { return "#" + a.ToString("X2") + HexOf(c).Substring(1); }

        static bool ParseHex(string v, out Color c)
        {
            c = Color.Empty;
            int n;
            if (v == null || v.Length != 7 || v[0] != '#' || !int.TryParse(v.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n)) return false;
            c = Color.FromArgb(255, (n >> 16) & 255, (n >> 8) & 255, n & 255);
            return true;
        }

        // Full palette as a pack; returns the folder name
        public string SaveCustomPack()
        {
            string name = Lang.T("Warnaku"), dir = Path.Combine(ThemesDir, name);
            for (int i = 2; Directory.Exists(dir); i++) dir = Path.Combine(ThemesDir, name + " " + i);
            Directory.CreateDirectory(dir);
            var palette = DerivePalette(CustomColor("bg"), CustomColor("text"), CustomColor("accent"));
            var sb = new StringBuilder("# Deskmate " + AppVersion + "\r\n");
            foreach (var k in PaletteKeys) sb.Append(k).Append('=').Append(palette[k]).Append("\r\n");
            File.WriteAllText(Path.Combine(dir, "theme.ini"), sb.ToString(), new UTF8Encoding(false));
            return Path.GetFileName(dir);
        }
    }

    // Colour chip: presets, screen pick, or the full dialog
    class KitSwatch : KitButton
    {
        Color color;
        public event Action<Color> Picked;
        // Name and hex per preset
        public string[][] Presets = new string[0][];

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color Value
        {
            get { return color; }
            set { color = value; Text = "      " + Island.HexOf(value); AccessibleDescription = Island.HexOf(value); Invalidate(); }
        }

        void Choose(Color c)
        {
            Value = Color.FromArgb(255, c);
            var h = Picked;
            if (h != null) h(color);
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            var m = new ContextMenuStrip();
            var dots = new List<Image>();
            Color dotBorder = Ink.HighContrast ? SystemColors.WindowText : Ink.A(KitInk.Text, 0.43f);
            foreach (var p in Presets)
            {
                var c = ColorTranslator.FromHtml(p[1]);
                var dot = SkiaKit.CreateSwatchDotBitmap(c, dotBorder, 14);
                dots.Add(dot);
                m.Items.Add(new ToolStripMenuItem(Lang.T(p[0]), dot, delegate { Choose(c); }) { Checked = Island.HexOf(c) == Island.HexOf(color) });
            }
            if (m.Items.Count > 0) m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Lang.T("Ambil dari layar"), null, delegate
            {
                var picker = new PickerOverlay();
                picker.Picked += Choose;
                picker.Show();
                picker.Activate();
            });
            m.Items.Add(Lang.T("Warna lain…"), null, delegate
            {
                using (var dlg = new ColorDialog { Color = color, FullOpen = true, AnyColor = true })
                    if (dlg.ShowDialog(FindForm()) == DialogResult.OK) Choose(dlg.Color);
            });
            MenuLook.Apply(m);
            m.Closed += delegate
            {
                BeginInvoke(new Action(delegate
                {
                    m.Dispose();
                    foreach (var d in dots) d.Dispose();
                }));
            };
            m.Show(this, new Point(0, Height));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            float s = Height / 30f, r = 7 * s;
            float cx = 15 * s, cy = Height / 2f;
            Color rim = Ink.HighContrast ? SystemColors.WindowText : Ink.A(KitInk.Text, 0.35f);
            SkiaKit.DrawEllipseBox(e.Graphics, new RectangleF(cx - r, cy - r, r * 2, r * 2), color, rim, 1f);
        }
    }
}
