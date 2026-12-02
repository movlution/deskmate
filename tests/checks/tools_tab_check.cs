using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;

namespace Deskmate
{
    // Alat tab: registered once, laid out without clipping or overlap at every panel width and style,
    // spoken by keyboard navigation, translated, and the tray keeps the tools one level down.
    static class ToolsTabCheck
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        static readonly string[] ToolIds = { "toolPicker", "toolMirror", "toolOcr", "toolPrompter", "toolNote", "toolCombo", "toolRapat", "toolSuruh" };
        static readonly string[] Titles = { "Ambil warna", "Cermin kamera", "Teks dari layar", "Teleprompter", "Catatan kilat", "Combo ketikan", "Rekam rapat", "Suruh Deskmate" };

        public static string Run()
        {
            var keepStyle = Ink.Style;
            bool keepLight = Ink.Light, keepEnglish = Lang.English, keepReduced = Anim.Reduced;
            var keepBase = Ink.Base;
            int layouts = 0;
            try
            {
                Anim.Reduced = true;
                CheckRegistration();
                CheckMigration();
                foreach (var style in new[] { VisualStyle.Tactile, VisualStyle.Calm })
                    foreach (bool light in new[] { false, true })
                        foreach (bool english in new[] { false, true })
                            foreach (float w in new[] { 440f, 560f, 640f })
                            {
                                Look(style, light);
                                Lang.English = english;
                                CheckLayout(w, style + (light ? "/light" : "/dark") + (english ? "/en" : "/id") + "/" + w);
                                layouts++;
                            }
                Look(VisualStyle.Calm, false);
                Lang.English = false;
                CheckHoverTextStable();
                CheckTray();
            }
            finally
            {
                Ink.Style = keepStyle;
                Ink.Apply(keepLight);
                Ink.Base = keepBase;
                Lang.English = keepEnglish;
                Anim.Reduced = keepReduced;
            }
            return "Tools tab check passed: registration, one-time migration, " + layouts + " layouts (Tactile/Calm, dark/light, id/en, 440-640 px) with 8 labelled tools, hover text stable, tray Alat submenu";
        }

        static void CheckRegistration()
        {
            int pg = (int)Field("PageTools").GetValue(null);
            var ids = (string[])Field("PageIds").GetValue(null);
            var names = (string[])Field("PageNames").GetValue(null);
            Require(pg == 11 && ids.Length == 12 && names.Length == 12, "PageTools is the twelfth page");
            Require(ids[pg] == "tools" && names[pg] == "Alat", "PageTools id/name: " + ids[pg] + "/" + names[pg]);
            Require(Array.IndexOf(((string)Field("DefaultTabs").GetValue(null)).Split(','), "tools") >= 0, "New installs show the Alat tab");
            Require(Array.IndexOf(((string)Field("TenTabs").GetValue(null)).Split(','), "tools") >= 0, "2.x layouts get the Alat tab");
            bool keep = Lang.English;
            try
            {
                Lang.English = true;
                Require(Lang.T("Alat") == "Tools", "Alat reads Tools in English");
            }
            finally { Lang.English = keep; }
        }

        // Existing layouts gain the tab once; taking it away afterwards sticks
        static void CheckMigration()
        {
            using (var isle = new Island())
            {
                var settings = (Settings)Field("settings").GetValue(isle);
                settings.Set("panel.tabs", "home,music,control");
                settings.Remove("tabs.tools");
                Call(isle, "AddToolsTab");
                Require(settings.Get("panel.tabs", "") == "home,music,control,tools", "AddToolsTab appends tools: " + settings.Get("panel.tabs", ""));
                Require(settings.GetBool("tabs.tools", false), "AddToolsTab remembers it ran");
                settings.Set("panel.tabs", "home,music,control");
                Call(isle, "AddToolsTab");
                Require(settings.Get("panel.tabs", "") == "home,music,control", "A user who removed Alat does not get it back");
                Call(isle, "LoadLayout");
                var tabs = (int[])Field("tabs").GetValue(isle);
                Require(Array.IndexOf(tabs, 11) < 0, "LoadLayout honours the removal");
            }
        }

        // The Island constructor applies the saved style and theme, so the wanted look goes on after it
        static VisualStyle wantStyle = VisualStyle.Tactile;
        static bool wantLight;

        static void Look(VisualStyle style, bool light)
        {
            wantStyle = style;
            wantLight = light;
            Ink.Style = style;
            Ink.Apply(light);
        }

        static Island Setup(out Bitmap bmp, out Graphics g, float w, float h)
        {
            var isle = new Island();
            Look(wantStyle, wantLight);
            Field("scale").SetValue(isle, 1.25f);
            bmp = new Bitmap((int)Math.Ceiling(w * 1.25f), (int)Math.Ceiling(h * 1.25f), PixelFormat.Format32bppArgb);
            g = Graphics.FromImage(bmp);
            g.Clear(Color.FromArgb(255, Ink.Base.Bg));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(1.25f, 1.25f);
            var p = (Painter)Field("p").GetValue(isle);
            p.G = g;
            p.T = Ink.Base;
            p.Alpha = 1f;
            p.HalfPx = 0.5f / 1.25f;
            Field("g").SetValue(isle, g);
            Field("hitsOn").SetValue(isle, true);
            Field("page").SetValue(isle, 11);
            Field("prevPage").SetValue(isle, 11);
            Field("panelW").SetValue(isle, w);
            return isle;
        }

        static void Draw(Island isle, float w, float h)
        {
            ((List<Hit>)Field("hits").GetValue(isle)).Clear();
            Call(isle, "DrawPage", 11, w, h, DateTime.UtcNow);
        }

        static void CheckLayout(float w, string where)
        {
            Bitmap bmp; Graphics g;
            float h = 0;
            using (var probe = new Island()) h = (float)Call(probe, "PageHeight", 11);
            float maxH = (float)Field("MaxH").GetValue(null);
            Require(h > 0 && h <= maxH, where + ": page height " + h + " within MaxH " + maxH);
            using (var isle = Setup(out bmp, out g, w, h))
            using (bmp)
            using (g)
            {
                Require(Math.Abs((float)Call(isle, "ToolsHeight") - h) < 0.01f, where + ": PageHeight routes to ToolsHeight");
                Require(Ink.Style == wantStyle && Ink.Light == wantLight && ((Painter)Field("p").GetValue(isle)).T.IsDark == !wantLight, where + ": rendered in the wanted style and theme");
                // Warm-up pass: drawn with hits off, as the offscreen tab warmer and the outgoing page do
                Field("hitsOn").SetValue(isle, false);
                Draw(isle, w, h);
                Require(((List<Hit>)Field("hits").GetValue(isle)).Count == 0, where + ": no hits while hits are off");
                Field("hitsOn").SetValue(isle, true);
                Draw(isle, w, h);
                var hits = new List<Hit>((List<Hit>)Field("hits").GetValue(isle));
                var cards = new List<RectangleF>();
                foreach (var id in ToolIds)
                {
                    var hit = hits.Find(x => x.Id == id);
                    Require(hit != null, where + ": missing tool " + id);
                    var r = hit.Rect;
                    Require(r.Left >= 0 && r.Right <= w + 0.01f && r.Top >= 54 && r.Bottom <= h + 0.01f, where + ": " + id + " inside the page " + r);
                    Require(r.Height >= 36 && r.Width >= 120, where + ": " + id + " target size " + r.Size);
                    foreach (var other in cards)
                    {
                        var ix = RectangleF.Intersect(other, r);
                        Require(ix.Width * ix.Height < 0.01f, where + ": " + id + " overlaps another tool");
                    }
                    cards.Add(r);
                    string label = (string)Call(isle, "Label", id);
                    Require(!string.IsNullOrEmpty(label), where + ": " + id + " has no spoken label");
                }
                // WCAG AA on the card plate (resting and hovered): titles and hints 4.5:1, accent glyph ink 4.5:1
                var t = ((Painter)Field("p").GetValue(isle)).T;
                var bg = Color.FromArgb(255, t.Bg);
                foreach (var plate in new[] { Ink.Over(t.Fill, bg), Ink.Over(t.FillHover, bg) })
                {
                    Require(Island.Contrast(Ink.Over(t.Text, plate), plate) >= 4.5, where + ": title contrast " + Island.Contrast(t.Text, plate).ToString("0.00"));
                    Require(Island.Contrast(Ink.Over(t.Sub, plate), plate) >= 4.5, where + ": hint contrast " + Island.Contrast(Ink.Over(t.Sub, plate), plate).ToString("0.00"));
                }
                Require(Island.Contrast(t.OnAccent, Color.FromArgb(255, t.Accent)) >= 4.5, where + ": active glyph on accent");
                // Titles fit their line: card minus the 12 px inset, 32 px well, 12 px gap and 12 px end pad
                var p = (Painter)Field("p").GetValue(isle);
                for (int i = 0; i < ToolIds.Length; i++)
                {
                    var r = hits.Find(x => x.Id == ToolIds[i]).Rect;
                    float room = r.Width - 68;
                    float tw = p.Measure(Lang.T(Titles[i]), Ink.Semi(13f));
                    Require(tw <= room, where + ": title '" + Lang.T(Titles[i]) + "' (" + tw.ToString("0.0") + " px) clips in " + room.ToString("0.0") + " px");
                }
            }
        }

        // Hover changes the plate, never the title glyphs
        static void CheckHoverTextStable()
        {
            const float w = 560;
            float h;
            using (var probe = new Island()) h = (float)Call(probe, "PageHeight", 11);
            Bitmap a, b; Graphics ga, gb;
            using (var isleA = Setup(out a, out ga, w, h))
            using (var isleB = Setup(out b, out gb, w, h))
            using (a) using (b) using (ga) using (gb)
            {
                Field("hoverId").SetValue(isleA, null);
                Draw(isleA, w, h);
                Field("hoverId").SetValue(isleB, "toolNote");
                Draw(isleB, w, h);
                var hit = ((List<Hit>)Field("hits").GetValue(isleB)).Find(x => x.Id == "toolNote");
                var r = hit.Rect;
                var text = Rectangle.Round(new RectangleF((r.X + 56) * 1.25f, (r.Y + 10) * 1.25f, (r.Width - 68) * 1.25f, 20 * 1.25f));
                // Glyph ink centroid: a moved or re-truncated title shifts it, a lighter plate under it does not
                PointF ca = InkCentroid(a, text), cb = InkCentroid(b, text);
                Require(ca.X >= 0 && cb.X >= 0, "Expected title glyphs in the Catatan kilat card");
                Require(Math.Abs(ca.X - cb.X) < 0.2f && Math.Abs(ca.Y - cb.Y) < 0.2f,
                    "Hover moved the Catatan kilat title (" + ca + " -> " + cb + ")");
            }
        }

        static PointF InkCentroid(Bitmap bmp, Rectangle r)
        {
            double sx = 0, sy = 0, sw = 0;
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++)
                {
                    var c = bmp.GetPixel(x, y);
                    int l = Math.Max(c.R, Math.Max(c.G, c.B));
                    if (l < 150) continue;
                    sx += x * l; sy += y * l; sw += l;
                }
            return sw > 0 ? new PointF((float)(sx / sw), (float)(sy / sw)) : new PointF(-1, -1);
        }

        // Tray and right-click: one Alat entry; its submenu opens the tab then lists every tool
        static void CheckTray()
        {
            using (var isle = new Island())
            {
                Call(isle, "BuildTray");
                var tray = (NotifyIcon)Field("tray").GetValue(isle);
                tray.Visible = false;
                try
                {
                    var menu = (ContextMenuStrip)Field("menu").GetValue(isle);
                    ToolStripMenuItem tools = null;
                    foreach (ToolStripItem item in menu.Items)
                    {
                        Require(Array.IndexOf(Titles, item.Text) < 0 && item.Text != "Salin teks dari layar" && item.Text != "Suruh Deskmate…", "Top-level menu still lists " + item.Text);
                        if (item.Text == "Alat") tools = item as ToolStripMenuItem;
                    }
                    Require(tools != null, "Menu has an Alat submenu");
                    var sub = tools.DropDownItems;
                    Require(sub.Count == 10 && sub[0].Text == "Buka di island" && sub[1] is ToolStripSeparator, "Alat opens with Buka di island and a separator");
                    var want = new[] { "Cermin kamera", "Ambil warna", "Salin teks dari layar", "Teleprompter", "Catatan kilat", "Combo ketikan", "Rekam rapat", "Suruh Deskmate…" };
                    for (int i = 0; i < want.Length; i++) Require(sub[i + 2].Text == want[i], "Alat item " + i + ": " + sub[i + 2].Text);
                    Require(ReferenceEquals(sub[7], Field("trayComboItem").GetValue(isle)), "Combo keeps its synced tray item");
                    Require(((ToolStripDropDownMenu)tools.DropDown).ShowCheckMargin, "Alat submenu shows checks");
                }
                finally { tray.Dispose(); }
            }
        }

        static FieldInfo Field(string name)
        {
            for (var t = typeof(Island); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            throw new MissingFieldException(name);
        }

        static object Call(Island isle, string name, params object[] args)
        {
            foreach (var m in typeof(Island).GetMethods(Any | BindingFlags.DeclaredOnly))
            {
                var ps = m.GetParameters();
                if (m.Name != name || ps.Length != args.Length) continue;
                bool fits = true;
                for (int i = 0; i < ps.Length; i++)
                    if (args[i] != null && !ps[i].ParameterType.IsInstanceOfType(args[i])) fits = false;
                if (!fits) continue;
                try { return m.Invoke(isle, args); }
                catch (TargetInvocationException ex) { throw ex.InnerException; }
            }
            throw new MissingMethodException(typeof(Island).Name, name + "/" + args.Length);
        }

        static void Require(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException(msg);
        }
    }
}
