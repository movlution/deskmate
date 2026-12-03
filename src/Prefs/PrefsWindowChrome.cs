using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        // Settings chrome: top bar, page headers, chapter banners, row glyphs, and the row/control builders
        partial class PrefsWindow
        {
            public override void Relayout()
            {
                BackColor = KitInk.Window;
                Native.DarkFrame(Handle, !Ink.Light);
                // Scrollbar follows the theme
                try { SetWindowTheme(content.Handle, Ink.Light ? "Explorer" : "DarkMode_Explorer", null); } catch (Exception) { }
                Text = Lang.T("Pengaturan Deskmate");
                search.Font = Ink.Text(12.5f * Ui);
                search.BackColor = KitInk.Hover;
                search.ForeColor = KitInk.Text;
                search.AccessibleName = Lang.T("Cari pengaturan");
                // Hint stays while focused.
                SendMessage(search.Handle, 0x1501, (IntPtr)1, search.AccessibleName);
                searchHintWidth = TextRenderer.MeasureText(search.AccessibleName, search.Font).Width;
                searchKeyWidth = KeyChipWidth("Ctrl+F", 50 * Ui);
                escapeKeyWidth = KeyChipWidth("Esc", 30 * Ui);
                searchIndex.Clear();
                BindHub(section);
                Place();
                if (!inHub)
                {
                    // A setting changed in place: the page rebuilds where the reader was,
                    // drawn once when done instead of row by row from the top
                    var at = content.AutoScrollPosition;
                    bool frozen = content.IsHandleCreated && content.Visible && !redrawFrozen;
                    if (frozen) { redrawFrozen = true; SendMessage(content.Handle, WmSetRedraw, IntPtr.Zero, null); }
                    try
                    {
                        animateNextFill = false;
                        Fill();
                        if (at.Y != 0)
                        {
                            foreach (Control c in content.Controls) if (!c.IsHandleCreated) { var h = c.Handle; }
                            content.AutoScrollPosition = new Point(-at.X, -at.Y);
                        }
                    }
                    finally
                    {
                        if (frozen)
                        {
                            redrawFrozen = false;
                            SendMessage(content.Handle, WmSetRedraw, (IntPtr)1, null);
                            RedrawWindow(content.Handle, IntPtr.Zero, IntPtr.Zero, RdwErase | RdwFrame | RdwInvalidate | RdwAllChildren | RdwUpdateNow);
                        }
                    }
                }
                Invalidate(false);
                hub.Invalidate();
            }

            float searchHintWidth, searchKeyWidth, escapeKeyWidth;

            internal static float FitLine(float baseline, Font font, float pad)
            {
                return Ink.TextScale <= 1f ? baseline : Math.Max(baseline, font.Height + pad);
            }

            float KeyChipWidth(string label, float baseline)
            {
                return Ink.TextScale <= 1f ? baseline : Math.Max(baseline, TextRenderer.MeasureText(label, Ink.Semi(11f * Ui)).Width + 8 * Ui);
            }

            float SearchHeight() { return FitLine(30 * Ui, search.Font, 10 * Ui); }
            float BackHeight() { return FitLine(32 * Ui, Ink.Semi(12.5f * Ui), 12 * Ui); }
            float TopBarHeight() { return Math.Max(56 * Ui, Math.Max(SearchHeight(), BackHeight()) + 16 * Ui); }
            Rectangle TopBarRect() { return new Rectangle(0, 0, ClientSize.Width, (int)Math.Ceiling(TopBarHeight()) + 2); }

            bool ShowSearchKey(RectangleF well)
            {
                return !search.Focused && search.Text.Length == 0 &&
                    (Ink.TextScale <= 1f || searchHintWidth + searchKeyWidth + 40 * Ui <= well.Width);
            }

            void PlaceSearchBox()
            {
                float s = Ui;
                var sw = SearchWell();
                int h = search.PreferredHeight;
                float rightPad = ShowSearchKey(sw) ? searchKeyWidth + 12 * s : search.Text.Length > 0 ? 28f * s : 8f * s;
                search.SetBounds(
                    (int)(sw.X + 28 * s),
                    (int)Math.Round(sw.Y + sw.Height / 2f - h / 2f + 1 * s),
                    Math.Max(40, (int)(sw.Width - 28 * s - rightPad)),
                    h);
            }

            void Place()
            {
                int topH = (int)TopBarHeight();
                PlaceSearchBox();
                hub.SetBounds(0, topH, Math.Max(10, ClientSize.Width), Math.Max(10, ClientSize.Height - topH));
                content.SetBounds(0, topH, Math.Max(10, ClientSize.Width), Math.Max(10, ClientSize.Height - topH));
                content.BackColor = KitInk.Window;
                hub.Invalidate();
                Invalidate(TopBarRect());
            }

            RectangleF SearchWell()
            {
                float s = Ui;
                float w = Math.Max(180 * s, Math.Min(270 * s, ClientSize.Width * 0.30f));
                if (Ink.TextScale > 1f) w = Math.Max(w, Math.Min(ClientSize.Width * 0.46f, searchHintWidth + 40 * s));
                // The page title outranks the search well: it gives way down to its minimum first
                if (!inHub && ShowCrumb(w)) w = Math.Min(w, Math.Max(SearchMinW * s, ClientSize.Width - 20 * s - BackButtonRect().Right - CrumbWidth()));
                float h = SearchHeight();
                return new RectangleF(ClientSize.Width - w - 20 * s, (TopBarHeight() - h) / 2f, w, h);
            }

            RectangleF SearchClearRect()
            {
                var r = SearchWell();
                return new RectangleF(r.Right - 26 * Ui, r.Y + 2 * Ui, 24 * Ui, r.Height - 4 * Ui);
            }

            const float SearchMinW = 140;

            // A large title already appears in full on the page. Drop the duplicate rather than showing a sliver.
            bool ShowCrumb(float searchWidth)
            {
                return Ink.TextScale <= 1f || (section == "search" || 38 * Ui + BackFullWidth() + CrumbWidth() + searchWidth <= ClientSize.Width);
            }

            float BackFullWidth()
            {
                return TextRenderer.MeasureText(Lang.T("Menu utama"), Ink.Semi(12.5f * Ui)).Width + 38 * Ui + escapeKeyWidth;
            }

            // Back drops to its arrow when the page title would otherwise not fit
            bool BackCompact()
            {
                float s = Ui;
                return !inHub && (Ink.TextScale <= 1f || section == "search")
                    && 18 * s + BackFullWidth() + CrumbWidth() + SearchMinW * s + 20 * s > ClientSize.Width;
            }

            RectangleF BackButtonRect()
            {
                float s = Ui;
                float w = BackCompact() ? 34 * s : BackFullWidth();
                float h = BackHeight();
                return new RectangleF(18 * s, (TopBarHeight() - h) / 2f, w, h);
            }

            string CrumbTitle(out Font f)
            {
                f = Ink.Semi((section == "search" ? 13f : 13.5f) * Ui);
                if (section == "search") return Lang.T("Cari pengaturan");
                var sec = FindSection(section);
                return sec != null ? Lang.T(sec[1]) : null;
            }

            // Breadcrumb after the back button: chevron, tile (pages only), title
            float CrumbWidth()
            {
                if (inHub) return 0;
                Font f;
                string t = CrumbTitle(out f);
                return t == null ? 0 : (section == "search" ? 40 : 68) * Ui + TextRenderer.MeasureText(t, f).Width;
            }

            RectangleF CrumbTitleRect()
            {
                float s = Ui;
                float bx = BackButtonRect().Right + 28 * s + (section == "search" ? 0 : 28 * s);
                var searchRect = SearchWell();
                return new RectangleF(bx, 0, ShowCrumb(searchRect.Width) ? Math.Max(0, searchRect.Left - bx - 12 * s) : 0, TopBarHeight());
            }

            ToolTip crumbTip;
            string crumbTipText = "";

            // Names what the bar had to shorten: the arrow-only back, or a cut page title
            void UpdateCrumbTip(Point at, bool onBack)
            {
                string tip = "";
                if (!inHub)
                {
                    Font f;
                    string t = CrumbTitle(out f);
                    var tr = CrumbTitleRect();
                    if (onBack && BackCompact()) tip = Lang.T("Menu utama");
                    else if (t != null && tr.Contains(at) && TextRenderer.MeasureText(t, f).Width > tr.Width) tip = t;
                }
                if (tip == crumbTipText) return;
                crumbTipText = tip;
                if (crumbTip == null)
                {
                    crumbTip = new ToolTip();
                    Disposed += delegate { crumbTip.Dispose(); };
                }
                crumbTip.SetToolTip(this, tip);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                bool oClear = search.Text.Length > 0 && SearchClearRect().Contains(e.Location);
                bool oBack = !inHub && BackButtonRect().Contains(e.Location);
                UpdateCrumbTip(e.Location, oBack);
                if (oClear == overClear && oBack == overBack) return;
                overClear = oClear;
                overBack = oBack;
                Cursor = (overClear || overBack) ? Cursors.Hand : Cursors.Default;
                Invalidate(TopBarRect());
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (overClear || overBack || downBack)
                {
                    overClear = overBack = downBack = false;
                    Cursor = Cursors.Default;
                    Invalidate(TopBarRect());
                }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                if (!inHub && BackButtonRect().Contains(e.Location))
                {
                    downBack = true;
                    Invalidate(TopBarRect());
                    return;
                }
                if (SearchWell().Contains(e.Location) && !(search.Text.Length > 0 && SearchClearRect().Contains(e.Location)))
                {
                    search.Focus();
                }
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                bool wasDownBack = downBack;
                if (downBack) { downBack = false; Invalidate(TopBarRect()); }
                if (e.Button != MouseButtons.Left) return;
                if (wasDownBack && !inHub && BackButtonRect().Contains(e.Location))
                {
                    ShowHub(true);
                    return;
                }
                if (search.Text.Length > 0 && SearchClearRect().Contains(e.Location))
                {
                    search.Text = "";
                    search.Focus();
                }
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                var g = e.Graphics;
                float s = Ui;
                int topH = (int)TopBarHeight();
                g.Clear(KitInk.Window);
                g.FillRectangle(KitInk.BrushOf(KitInk.Side), 0, 0, ClientSize.Width, topH);
                g.DrawLine(KitInk.PenOf(KitInk.Line, 1f), 0, topH - 1, ClientSize.Width, topH - 1);
                KitInk.Smooth(g);

                var sw = SearchWell();

                if (inHub)
                {
                    // Brand mark + Pengaturan title + version pill
                    var ico = new RectangleF(20 * s, (topH - 26 * s) / 2f, 26 * s, 26 * s);
                    g.DrawIcon(KitWindow.AppIcon, Rectangle.Round(ico));
                    string title = Lang.T("Pengaturan");
                    Font tf = Ink.Semi(15.5f * s);
                    int tw = TextRenderer.MeasureText(title, tf).Width;
                    KitInk.Draw(g, title, tf, KitInk.Text, new RectangleF(54 * s, 0, tw + 8 * s, topH), ContentAlignment.MiddleLeft);
                    string ver = "v" + AppVersion;
                    Font vf = Ink.Semi(11f * s);
                    int vw = TextRenderer.MeasureText(ver, vf).Width;
                    float vh = FitLine(20 * s, vf, 4 * s);
                    var vr = new RectangleF(54 * s + tw + 10 * s, (topH - vh) / 2f, vw + 14 * s, vh);
                    if (vr.Right < sw.Left - 14 * s)
                    {
                        SkiaKit.DrawSquircleBox(g, vr, 10 * s, KitInk.Hover);
                        KitInk.Draw(g, ver, vf, KitInk.Sub, vr, ContentAlignment.MiddleCenter);
                    }
                }
                else
                {
                    // Tactile "← Menu Utama [Esc]" back button + breadcrumb
                    var br = BackButtonRect();
                    Color secTile = SectionTileColor(section);
                    Color bBg = downBack ? Ink.Mix(KitInk.Hover, secTile, 0.22f)
                        : overBack ? Ink.Mix(KitInk.Group, secTile, Ink.Light ? 0.10f : 0.16f)
                        : KitInk.Group;
                    Color bEdge = Ink.Tactile ? KitInk.InkEdge : (overBack || downBack ? Ink.Mix(KitInk.Line, secTile, 0.65f) : KitInk.Line);
                    SkiaKit.DrawTactilePlate(g, br, 9 * s, bBg, s, downBack ? 1f : 0f, bEdge, Ink.Tactile ? 1.4f : 1.5f);
                    KitInk.Draw(g, "\uE72B", Ink.Icons(12f * s), overBack ? secTile : KitInk.Text, new RectangleF(br.X + 8 * s, br.Y, 18 * s, br.Height), ContentAlignment.MiddleCenter);
                    if (!BackCompact())
                    {
                        KitInk.Draw(g, Lang.T("Menu utama"), Ink.Semi(12.5f * s), KitInk.Text, new RectangleF(br.X + 27 * s, br.Y, br.Width - escapeKeyWidth - 32 * s, br.Height), ContentAlignment.MiddleLeft);
                        float escH = FitLine(20 * s, Ink.Semi(11f * s), 4 * s);
                        var escR = new RectangleF(br.Right - escapeKeyWidth - 6 * s, br.Y + (br.Height - escH) / 2f, escapeKeyWidth, escH);
                        SkiaKit.DrawSquircleBox(g, escR, 5 * s, Ink.Mix(bBg, KitInk.Text, Ink.Light ? 0.06f : 0.09f), KitInk.Line, 1f * s);
                        KitInk.Draw(g, "Esc", Ink.Semi(11f * s), KitInk.Faint, escR, ContentAlignment.MiddleCenter);
                    }

                    // Breadcrumb separator + current section badge & title
                    float bx = br.Right + 10 * s;
                    var crumb = CrumbTitleRect();
                    if (crumb.Width > 0 && bx + 80 * s < sw.Left)
                    {
                        KitInk.Draw(g, "\uE76C", Ink.Icons(9.5f * s), KitInk.Faint, new RectangleF(bx, 0, 14 * s, topH), ContentAlignment.MiddleCenter);
                        bx += 18 * s;
                        if (section == "search")
                        {
                            KitInk.Draw(g, Lang.T("Cari pengaturan"), Ink.Semi(13f * s), KitInk.Sub, crumb, ContentAlignment.MiddleLeft);
                        }
                        else
                        {
                            var sec = FindSection(section);
                            if (sec != null)
                            {
                                var tileR = new RectangleF(bx, (topH - 20 * s) / 2f, 20 * s, 20 * s);
                                if (sec[2].Length > 0 && sec[2][0] == KitRow.MarkGlyph)
                                    g.DrawIcon(KitWindow.AppIcon, Rectangle.Round(tileR));
                                else if (!SettingsArt.DrawTile(g, sec[0], tileR))
                                {
                                    Color tc = sec[4].Length > 0 ? Ink.Label(sec[4], true) : Ink.Label("slate", true);
                                    SkiaKit.DrawSquircleBox(g, tileR, 5 * s, tc);
                                    KitInk.Draw(g, sec[2], Ink.Icons(11f * s), Ink.On(tc), tileR, ContentAlignment.MiddleCenter);
                                }
                                bx += 28 * s;
                                KitInk.Draw(g, Lang.T(sec[1]), Ink.Semi(13.5f * s), KitInk.Text, crumb, ContentAlignment.MiddleLeft);
                            }
                        }
                    }
                }

                // Search pill well on the right of Top Command Bar
                Color swEdge = search.Focused ? KitInk.Focus : (Ink.Tactile ? KitInk.InkEdge : KitInk.Line);
                float swW = search.Focused ? (Ink.Tactile ? 1.8f : 1.5f) * s : (Ink.Tactile ? 1.3f : 1f) * s;
                SkiaKit.DrawSquircleBox(g, sw, 9 * s, search.BackColor, swEdge, swW);
                KitInk.Draw(g, "\uE721", Ink.Icons(12f * s), KitInk.Sub, new RectangleF(sw.X + 4 * s, sw.Y, 22 * s, sw.Height), ContentAlignment.MiddleCenter);
                if (search.Text.Length > 0)
                {
                    var cr = SearchClearRect();
                    if (overClear) SkiaKit.DrawSquircleBox(g, cr, 6 * s, KitInk.Hover);
                    KitInk.Draw(g, "\uE711", Ink.Icons(10f * s), overClear ? KitInk.Text : KitInk.Sub, cr, ContentAlignment.MiddleCenter);
                }
                else if (ShowSearchKey(sw))
                {
                    float kh = FitLine(20 * s, Ink.Semi(11f * s), 4 * s);
                    var kr = new RectangleF(sw.Right - searchKeyWidth - 6 * s, sw.Y + (sw.Height - kh) / 2f, searchKeyWidth, kh);
                    SkiaKit.DrawSquircleBox(g, kr, 5 * s, KitInk.Group, KitInk.Line, 1f * s);
                    KitInk.Draw(g, "Ctrl+F", Ink.Semi(11f * s), KitInk.Faint, kr, ContentAlignment.MiddleCenter);
                }
            }

            static readonly Dictionary<string, int> labelPadCache = new Dictionary<string, int>();

            // Blank a Label draws before its first letter (cached per font + leading glyph)
            static int LabelPad(Label l)
            {
                string lead = string.IsNullOrEmpty(l.Text) ? "" : l.Text[0].ToString();
                string key = l.Font.Name + "|" + l.Font.Size.ToString("0.##", CultureInfo.InvariantCulture) + "|" + (int)l.Font.Style + "|" + lead;
                int cached;
                if (labelPadCache.TryGetValue(key, out cached)) return cached;
                var size = l.PreferredSize;
                if (size.Width <= 0 || size.Height <= 0) return 0;
                int pad = 0;
                using (var bmp = new Bitmap(size.Width, size.Height))
                {
                    l.Size = size;
                    l.DrawToBitmap(bmp, new Rectangle(Point.Empty, size));
                    var back = l.BackColor;
                    for (int x = 0; x < size.Width && pad == 0; x++)
                        for (int y = 0; y < size.Height; y++)
                        {
                            var c = bmp.GetPixel(x, y);
                            if (Math.Abs(c.R - back.R) + Math.Abs(c.G - back.G) + Math.Abs(c.B - back.B) > 90) { pad = x; break; }
                        }
                }
                if (labelPadCache.Count > 256) labelPadCache.Clear();
                labelPadCache[key] = pad;
                return pad;
            }

            Label Heading(string text)
            {
                // UseMnemonic off: an "&" in a title is text, not an access key
                var l = new Label { Text = text, Font = Ink.Display(20f * Ui), ForeColor = KitInk.Text, BackColor = KitInk.Window, AutoSize = true, UseMnemonic = false };
                // Ink on the group's edge
                int off = -LabelPad(l);
                l.Tag = off;
                l.Location = new Point(left + off, (int)y);
                content.Controls.Add(l);
                y += 46 * Ui;
                return l;
            }

            // Hero Banner matching the Hub Featured card language
            void Head(string page)
            {
                string note = null;
                string[] sec = FindSection(page);
                if (page != null) SectionNotes.TryGetValue(page, out note);
                var head = new PageHeader
                {
                    Id = page ?? "",
                    Glyph = sec != null ? sec[2][0] : '\uE713',
                    Title = sec != null ? Lang.T(sec[1]) : "",
                    Note = note != null ? Lang.T(note) : "",
                    Status = HubStatus(page),
                    Tile = sec != null && sec[4].Length > 0 ? Ink.Label(sec[4], true) : Color.Empty,
                    ShowPaletteDots = page == "look",
                };
                AddHeader(head);
                tabFocus["head"] = head;
            }

            void AddHeader(PageHeader head)
            {
                head.AccessibleName = head.Title;
                head.AccessibleDescription = head.Note;
                head.SetBounds(left, (int)y, rowW, head.PreferredHeight(Ui, rowW));
                content.Controls.Add(head);
                activeHeader = head;
                y += head.Height + Ink.Sp20 * Ui;
            }

            void RefreshHeroStatus()
            {
                if (activeHeader != null && !activeHeader.IsDisposed && !inHub && section != "search")
                {
                    string next = HubStatus(section);
                    if (activeHeader.Status != next)
                    {
                        activeHeader.Status = next;
                        activeHeader.AccessibleDescription = next.Length > 0 ? next + ". " + activeHeader.Note : activeHeader.Note;
                        if (Ink.TextScale > 1f) ReflowContent(true);
                        else activeHeader.Invalidate();
                    }
                }
            }

            // Deskmate 2.0 big, build digits tiny
            KitRow VersionRow(Control field)
            {
                var r = Row("Deskmate " + AppVersion, Lang.T("Dynamic island untuk Windows · MIT"), field);
                string[] ver = AppVersion.Split('.');
                if (ver.Length > 2) { r.Title = "Deskmate " + ver[0] + "." + ver[1]; r.Suffix = "." + string.Join(".", ver, 2, ver.Length - 2); }
                return r;
            }

            // Section deck heading: category accent pill + real child Label + trailing hairline
            void Caption(string text)
            {
                var cap = new DeckCaption(text, Ui);
                cap.Location = new Point(left, (int)y);
                cap.Reflow(rowW);
                content.Controls.Add(cap);
                y += cap.Height + 6 * Ui;
            }

            // Distinct visual part chapter banner (colored icon badge + title + subtitle)
            void PartTitle(string partId, string text, bool withDivider)
            {
                if (withDivider) y += Ink.Sp12 * Ui;
                string[] meta;
                PartMeta.TryGetValue(partId, out meta);
                char glyph = meta != null && meta[0].Length > 0 ? meta[0][0] : '\uE713';
                Color tile = meta != null && meta[1].Length > 0 ? Ink.Label(meta[1], true) : Ink.Label("slate", true);
                string sub = meta != null && meta.Length > 2 ? Lang.T(meta[2]) : "";
                var banner = new PartBanner(glyph, tile, text, sub, withDivider, Ui) { Tag = partId, Location = new Point(left, (int)y) };
                banner.Reflow(rowW);
                content.Controls.Add(banner);
                y += banner.Height + Ink.Sp12 * Ui;
            }

            // Sleek chapter banner for each part of a merged page; keeps real child Labels for a11y/tests
            sealed class PartBanner : Panel
            {
                readonly char glyph;
                readonly Color tile;
                readonly bool divider;
                readonly float ui;
                readonly Label titleLabel;
                readonly Label subLabel;
                readonly int preferredH;

                public PartBanner(char glyph, Color tile, string title, string sub, bool divider, float ui)
                {
                    this.glyph = glyph;
                    this.tile = tile;
                    this.divider = divider;
                    this.ui = ui;
                    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                    BackColor = KitInk.Window;
                    TabStop = false;

                    int topPad = divider ? (int)(16 * ui) : 0;
                    int padY = (int)(8 * ui);
                    Color stripBg = Ink.Mix(KitInk.Window, tile, Ink.Light ? 0.065f : 0.11f);
                    int badgeSize = (int)(32 * ui);
                    int tx = (int)(12 * ui) + badgeSize + (int)(11 * ui);

                    titleLabel = new Label
                    {
                        Text = title,
                        Font = Ink.Semi(14.5f * ui),
                        ForeColor = KitInk.Text,
                        BackColor = stripBg,
                        AutoSize = true,
                        UseMnemonic = false,
                        Location = new Point(tx, topPad + padY),
                    };
                    int titleH = titleLabel.PreferredHeight;
                    Controls.Add(titleLabel);

                    if (!string.IsNullOrEmpty(sub))
                    {
                        int subGap = (int)(2 * ui);
                        subLabel = new Label
                        {
                            Text = sub,
                            Font = Ink.Text(11.5f * ui),
                            ForeColor = KitInk.Sub,
                            BackColor = stripBg,
                            AutoSize = false,
                            AutoEllipsis = true,
                            UseMnemonic = false,
                            Location = new Point(tx, topPad + padY + titleH + subGap),
                        };
                        int subH = Math.Max((int)(18 * ui), subLabel.PreferredHeight);
                        subLabel.Height = subH;
                        Controls.Add(subLabel);
                        preferredH = topPad + Math.Max((int)(58 * ui), padY + titleH + subGap + subH + padY);
                    }
                    else
                    {
                        preferredH = topPad + Math.Max((int)(48 * ui), padY * 2 + titleH);
                        titleLabel.Location = new Point(tx, topPad + Math.Max(0, (preferredH - topPad - titleH) / 2));
                    }
                }

                public void Reflow(int width)
                {
                    int h = preferredH;
                    if (Ink.TextScale > 1f)
                    {
                        int topPad = divider ? (int)(16 * ui) : 0;
                        int padY = (int)(8 * ui);
                        int textW = Math.Max(1, width - titleLabel.Left - (int)(12 * ui));
                        titleLabel.MaximumSize = new Size(textW, 0);
                        if (subLabel != null)
                        {
                            subLabel.AutoEllipsis = false;
                            subLabel.Top = topPad + padY + titleLabel.Height + (int)(2 * ui);
                            subLabel.Size = new Size(textW, subLabel.GetPreferredSize(new Size(textW, 0)).Height);
                            h = Math.Max(h, subLabel.Bottom + padY);
                        }
                        else
                        {
                            h = Math.Max(h, topPad + titleLabel.Height + 2 * padY);
                            titleLabel.Top = topPad + (h - topPad - titleLabel.Height) / 2;
                        }
                    }
                    else if (subLabel != null) subLabel.Width = Math.Max(40, width - subLabel.Left - (int)(12 * ui));
                    Size = new Size(width, h);
                    Invalidate();
                }

                protected override void OnPaintBackground(PaintEventArgs e) { }

                protected override void OnPaint(PaintEventArgs e)
                {
                    var g = e.Graphics;
                    KitInk.Smooth(g);
                    g.Clear(KitInk.Window);
                    float s = ui;
                    if (Ink.Tactile && Ink.PatternOn && !Ink.HighContrast)
                    {
                        var sc = Parent as ScrollableControl;
                        int ox = (sc != null ? sc.AutoScrollPosition.X : 0) - Left;
                        int oy = (sc != null ? sc.AutoScrollPosition.Y : 0) - Top;
                        SkiaKit.DrawDeskPaperPattern(g, e.ClipRectangle, s, ox, oy);
                    }
                    if (divider)
                    {
                        SkiaKit.DrawLine(g, Ink.Mix(KitInk.Line, KitInk.Sub, 0.25f), Math.Max(1f, s), 0, 1f * s, Width - 1, 1f * s);
                    }
                    float topPad = divider ? 16f * s : 0f;
                    var strip = new RectangleF(0.5f, topPad + 0.5f, Width - 1.5f, Height - topPad - 1.5f);
                    Color stripBg = Ink.Mix(KitInk.Window, tile, Ink.Light ? 0.065f : 0.11f);
                    Color stripEdge = Ink.Mix(KitInk.Line, tile, Ink.Light ? 0.24f : 0.34f);
                    SkiaKit.DrawSquircleBox(g, strip, 11f * s, stripBg, stripEdge, 1f * s);
                    float badgeSize = 32f * s;
                    var badge = new RectangleF(12f * s, strip.Y + (strip.Height - badgeSize) / 2f, badgeSize, badgeSize);
                    SkiaKit.DrawSquircleBox(g, badge, 9f * s, tile);
                    KitInk.Draw(g, Ink.Str(glyph), Ink.Icons(15f * s), Ink.On(tile), badge, ContentAlignment.MiddleCenter);
                }
            }

            void AddSubMenuFooter(string currentPage)
            {
                int idx = Array.IndexOf(HubOrder, currentPage);
                if (idx < 0) return;
                string prevId = HubOrder[(idx - 1 + HubOrder.Length) % HubOrder.Length];
                string nextId = HubOrder[(idx + 1) % HubOrder.Length];
                var prevSec = FindSection(prevId);
                var nextSec = FindSection(nextId);
                if (prevSec == null || nextSec == null) return;
                var footer = new SubMenuFooter(
                    prevId, Lang.T(prevSec[1]), prevSec[2].Length > 0 ? prevSec[2][0] : '\uE713',
                    prevSec[4].Length > 0 ? Ink.Label(prevSec[4], true) : Color.Empty,
                    nextId, Lang.T(nextSec[1]), nextSec[2].Length > 0 ? nextSec[2][0] : '\uE713',
                    nextSec[4].Length > 0 ? Ink.Label(nextSec[4], true) : Color.Empty);
                footer.Picked += id => EnterSection(id, null, true, id == prevId ? -1 : 1);
                footer.GoHub += delegate { ShowHub(true); };
                footer.SetBounds(left, (int)(y + 4 * Ui), rowW, SubMenuFooter.PreferredHeight(Ui));
                content.Controls.Add(footer);
                y = footer.Bottom + Ink.Sp12 * Ui;
            }

            // Guidance under a heading: body weight, so it never reads as another heading
            void Note(string text)
            {
                var l = new Label { Text = text, Font = Ink.Text(12.5f * Ui), ForeColor = KitInk.Sub, BackColor = Color.Transparent, AutoSize = true, UseMnemonic = false };
                int off = (int)(4 * Ui) - LabelPad(l);
                l.Tag = off;
                l.Location = new Point(left + off, (int)y);
                SizeNote(l);
                content.Controls.Add(l);
                y += Math.Max(22 * Ui, l.Height + 4 * Ui);
            }

            void SizeNote(Label l)
            {
                int w = Math.Max(1, rowW - (int)(8 * Ui));
                var natural = l.GetPreferredSize(Size.Empty);
                l.AutoSize = natural.Width <= w;
                l.Size = l.AutoSize ? natural : new Size(w, l.GetPreferredSize(new Size(w, 0)).Height);
            }

            // Rows into one rounded category-cohesive card
            void Group(List<KitRow> rows)
            {
                if (rows.Count == 0) return;
                var g = new KitGroup { Left = left, Top = (int)y, Width = rowW };
                int top = 0;
                bool anyGlyph = rows.Exists(x => x.Glyph != '\0');
                foreach (var r in rows)
                {
                    r.AccentTile = activeGroupTile;
                    r.KeepWell = anyGlyph && r.Glyph == '\0';
                    r.Width = rowW;
                    r.Top = top;
                    r.Left = 0;
                    r.Tag = new Size(r.Field == null ? 0 : r.Field.Width, r.Height);
                    LayoutRow(r);
                    g.Controls.Add(r);
                    top += r.Height;
                }
                g.Height = top;
                content.Controls.Add(g);
                y += top + Ink.Sp20 * Ui;
            }

            void LayoutRow(KitRow r)
            {
                float s = Ui;
                var preferred = (Size)r.Tag;
                int pad = (int)Math.Ceiling(8 * s);
                var field = r.Field;
                r.StackField = false;
                int height = preferred.Height;
                if (Ink.TextScale > 1f)
                {
                    if (field != null)
                    {
                        field.Width = Math.Min(preferred.Width, Math.Max(1, r.Width - (int)(32 * s)));
                        var button = field as KitButton;
                        if (button != null && button.GetType() == typeof(KitButton))
                        {
                            int min = button.PreferredControlHeight((int)(ControlH * s), s);
                            button.WrapLabel = button.Width < preferred.Width;
                            button.Height = !button.WrapLabel ? min :
                                Math.Max(min, KitInk.WrapH(button.Text, button.Font, button.Width - (int)Math.Ceiling(26 * s)) + (int)Math.Ceiling(14 * s));
                        }
                    }
                    float textX = r.TextX(s);
                    float fullW = r.Width - 16 * s - textX;
                    float sideBySide = field == null ? fullW : r.Width - field.Width - 28 * s - textX;
                    if (field != null && r.Title.Length > 0)
                    {
                        float titleW = TextRenderer.MeasureText(r.Title, Ink.Text(13 * s)).Width;
                        if (r.Suffix.Length > 0) titleW += TextRenderer.MeasureText(r.Suffix, Ink.Text(9.5f * s)).Width;
                        float detailW = TextRenderer.MeasureText(r.Detail, Ink.Text(11.5f * s)).Width;
                        // Keep the title whole when possible; let the detail wrap beside the control.
                        r.StackField = sideBySide < Math.Min(Math.Max(titleW, Math.Min(detailW, fullW / 2)), fullW);
                    }
                    // A pixel under the painted column, so rounding never wraps one more line than measured
                    int textH = r.TextBlockHeight(s, (r.StackField ? fullW : sideBySide) - 1);
                    height = Math.Max(height, Math.Max(textH, field == null ? 0 : field.Height) + 2 * pad);
                    if (r.StackField) height = Math.Max(height, Math.Max(textH, (int)(28 * s)) + field.Height + 2 * pad);
                }
                r.Height = height;
                PlaceField(r);
            }

            void PlaceField(KitRow r)
            {
                var field = r.Field;
                if (field == null) return;
                field.Left = r.Width - field.Width - (int)(16 * Ui);
                field.Top = r.StackField ? r.Height - field.Height - (int)Math.Ceiling(8 * Ui) : (r.Height - field.Height) / 2;
                if (!r.Controls.Contains(field)) r.Controls.Add(field);
            }

            // Row icons by source title
            static readonly string[][] RowGlyphs =
            {
                new[] { "Bahasa", "\uE774" }, new[] { "Mulai bersama Windows", "\uE7E8" }, new[] { "Cek versi baru", "\uE72C" },
                new[] { "Folder data", "\uE8B7" }, new[] { "Folder paket", "\uE8B7" }, new[] { "Tema", "\uE706" }, new[] { "Material", "\uE81E" },
                new[] { "Aksen", "\uE790" }, new[] { "Paket", "\uE7B8" }, new[] { "Suara sapaan paket tema", "\uE767" },
                new[] { "Mode", "\uE8A0" }, new[] { "Notifikasi saat mini", "\uEA8F" }, new[] { "Mata", "\uE890" }, new[] { "Ikuti kursor", "\uE7C9" }, new[] { "Saat diam", "\uE890" }, new[] { "Buka panel", "\uE8A7" }, new[] { "Jeda buka", "\uE916" },
                new[] { "Menempel di tepi atas", "\uE840" }, new[] { "Menempel di tepi layar", "\uE840" }, new[] { "Sisakan ruang di tepi atas", "\uE73F" },
                new[] { "Dock", "\uE90E" }, new[] { "Sisakan ruang untuk dock", "\uE73F" }, new[] { "Perbesar ikon", "\uE71E" }, new[] { "Ganti taskbar Windows", "\uE90E" },
                new[] { "Letak", "\uE759" }, new[] { "Geser", "\uE759" }, new[] { "Jarak dari pojok", "\uE759" }, new[] { "Tinggi", "\uE759" }, new[] { "Urutan kartu", "\uE8CB" }, new[] { "Garis cahaya", "\uE781" }, new[] { "Posisi", "\uE759" }, new[] { "Lebar panel", "\uE740" }, new[] { "Layar", "\uE7F4" },
                new[] { "Dibuka di", "\uE8A7" }, new[] { "Pindah tab", "\uE8A9" },
                new[] { "Lirik di island", "\uE8D6" }, new[] { "Cari lirik online", "\uE721" }, new[] { "Visualizer", "\uE9E9" },
                new[] { "Notifikasi pesan", "\uE8BD" }, new[] { "Tampilkan isi pesan", "\uE8BD" }, new[] { "Caps Lock", "\uE765" }, new[] { "Ingatkan cabut charger", "\uE83E" }, new[] { "Cuaca dan hujan", "\uE753" }, new[] { "Mode rapat", "\uE720" },
                new[] { "Num Lock, Scroll Lock", "\uE765" }, new[] { "Bahasa input", "\uE765" }, new[] { "Combo ketikan", "\uE7FC" }, new[] { "Efek suara combo", "\uE767" }, new[] { "Kelas yang berlangsung", "\uE7BE" },
                new[] { "Progres unduhan", "\uE896" }, new[] { "Riwayat clipboard", "\uE77F" }, new[] { "Flashdisk", "\uE88E" },
                new[] { "Preview screenshot", "\uE91B" }, new[] { "Rak berkas", "\uE7B8" }, new[] { "Istirahat fokus", "\uE916" }, new[] { "Tahan notifikasi saat fokus", "\uE7E7" },
                new[] { "Claude Code", "\uE756" }, new[] { "Kuota agen", "\uEC4A" }, new[] { "Menahan izin", "\uE72E" },
                new[] { "Kulia", "\uE7BE" }, new[] { "Tugas dan jadwal", "\uE787" }, new[] { "Kolom tanggal", "\uE787" }, new[] { "Kolom selesai", "\uE73E" },
                new[] { "Belum ada database", "\uE8F1" }, new[] { "Pengingat sholat", "\uE708" }, new[] { "Sholat", "\uE708" }, new[] { "Suara adzan", "\uE767" }, new[] { "Suara sebelum waktu", "\uE767" }, new[] { "Suara minum", "\uE767" }, new[] { "Suara istirahat mata", "\uE767" }, new[] { "Suara peregangan", "\uE767" }, new[] { "Tambah ibadah", "\uE710" }, new[] { "Nama", "\uE8AC" }, new[] { "Jam", "\uE823" }, new[] { "Hari", "\uE787" }, new[] { "Kota", "\uE707" }, new[] { "Ingatkan sebelum", "\uEA8F" },
                new[] { "Minum air", "\uEB42" }, new[] { "Selang minum", "\uE916" }, new[] { "Target harian", "\uE73E" },
                new[] { "Istirahat mata 20-20-20", "\uE890" }, new[] { "Peregangan", "\uE805" }, new[] { "Selang peregangan", "\uE916" },
                new[] { "Tampil di rekaman layar", "\uE7F4" }, new[] { "Umumkan ke pembaca layar", "\uE7F5" }, new[] { "Kurangi gerak", "\uE7AD" }, new[] { "Gerak", "\uE7AD" }, new[] { "Intensitas gerak", "\uE7AD" },
                new[] { "Ringkasan", "\uE80F" }, new[] { "Musik", "\uE8D6" }, new[] { "Agen", "\uE756" }, new[] { "Kuliah", "\uE7BE" },
                new[] { "Pesan", "\uE8BD" }, new[] { "Rak", "\uE7B8" }, new[] { "Kontrol", "\uE9E9" }, new[] { "Pengingat", "\uEA8F" },
                new[] { "HP", "\uE8EA" }, new[] { "Ubah", "\uE8AB" }, new[] { "Ubah format", "\uE8AB" },
                new[] { "Hubungkan HP", "\uE8EA" }, new[] { "Notifikasi HP", "\uE8BD" }, new[] { "Kode OTP", "\uE8D7" },
                new[] { "Notion", "\uE8F1" }, new[] { "Todoist", "\uE73E" }, new[] { "Kalender iCal", "\uE787" },
                new[] { "Sembunyikan island", "\uED1A" }, new[] { "Navigasi keyboard", "\uE765" }, new[] { "Mini", "\uE898" }, new[] { "Mikrofon", "\uE720" },
                new[] { "Catatan kilat", "\uE70B" }, new[] { "Cermin kamera", "\uE714" }, new[] { "Jeda dan lanjut", "\uE769" }, new[] { "Ulang dari awal", "\uE72C" },
                new[] { "Mundur 5 detik", "\uE76B" }, new[] { "Maju 5 detik", "\uE76C" }, new[] { "Lebih cepat", "\uE710" }, new[] { "Lebih lambat", "\uE738" },
                new[] { "Buka jendela teleprompter", "\uE8A7" }, new[] { "Hentikan", "\uE71A" }, new[] { "Pintasan bawaan", "\uE765" }, new[] { "Tambah aplikasi", "\uE710" }, new[] { "Format jam", "\uE823" }, new[] { "Pakai warna sendiri", "\uE790" }, new[] { "Simpan jadi paket", "\uE74E" }, new[] { "Pindai dari HP", "\uED14" }, new[] { "Aplikasi chat tambahan", "\uE8BD" }, new[] { "Pengirim prioritas", "\uE77B" }, new[] { "Senyap ikut Windows", "\uE708" }, new[] { "Suara", "\uE767" }, new[] { "Simpan isi rak", "\uE74E" }, new[] { "Kosongkan rak otomatis", "\uE916" }, new[] { "Ambil warna", "\uE790" }, new[] { "Ekspor pengaturan", "\uEDE1" }, new[] { "Dikte", "\uE720" }, new[] { "Tombol dikte", "\uE765" }, new[] { "Bahasa ucapan", "\uE774" }, new[] { "Mesin dikte", "\uE720" }, new[] { "Key Groq", "\uE8D7" }, new[] { "Buat key Groq", "\uE774" }, new[] { "Model offline", "\uE896" }, new[] { "Siap dipakai", "\uE73E" }, new[] { "Mengunduh", "\uE896" }, new[] { "Unduh model", "\uE896" }, new[] { "Kamus dan snippet", "\uE70B" }, new[] { "Buang kata pengisi", "\uE74D" }, new[] { "Perintah baris baru", "\uE751" }, new[] { "Gaya per aplikasi", "\uE71D" }, new[] { "Kecilkan musik", "\uE8D6" }, new[] { "Tempel dikte terakhir", "\uE77F" }, new[] { "Rekam rapat", "\uE7C8" }, new[] { "Ringkasan dan to-do", "\uE8A5" }, new[] { "Folder transkrip", "\uE8B7" }, new[] { "Apa yang baru", "\uE789" }, new[] { "Tur Deskmate", "\uE7C1" }, new[] { "GitHub", "\uE943" }, new[] { "Kirim saran", "\uED15" }, new[] { "Bicara", "\uE720" }, new[] { "Suruh Deskmate", "\uE765" }, new[] { "Impor pengaturan", "\uE8B5" }, new[] { "Setel ulang pengaturan", "\uE72C" },
                new[] { "Banner pesan", "\uE8BD" }, new[] { "Banner Windows masih nyala", "\uE7BA" }, new[] { "Deskmate penerima utama", "\uEA8F" }, new[] { "Mode berbagi layar", "\uE7F4" }, new[] { "Isi kiri", "\uE8A0" }, new[] { "Isi kanan", "\uE8A0" },
                new[] { "Aplikasi dikelola", "\uE71D" }, new[] { "Akses notifikasi Windows", "\uE72E" }, new[] { "Tetap dari Windows", "\uE946" }, new[] { "Bunyi notifikasi Deskmate", "\uE767" },
                new[] { "Atur Notch", "\uE737" }, new[] { "Atur Dock", "\uE90E" }, new[] { "Beranda", "\uE80F" }, new[] { "Lokasi & Cuaca", "\uE707" }, new[] { "Tema & Gaya", "\uE790" },
                new[] { "Warna aksen", "\uE790" }, new[] { "Sinkronkan wallpaper", "\uE771" }, new[] { "Warna kustom", "\uE790" }, new[] { "Senyap", "\uE708" }, new[] { "Integrasi", "\uE71B" }, new[] { "Gamifikasi Ketikan", "\uE7FC" }, new[] { "Pembaruan", "\uE72C" }, new[] { "Layanan luar", "\uE774" },
                new[] { "Rapikan Downloads", "\uE8B7" }, new[] { "Susunan folder", "\uE8B7" }, new[] { "Tawarkan saat", "\uEA8F" }, new[] { "Rapikan sekarang", "\uE8B7" }, new[] { "Urungkan rapikan terakhir", "\uE7A7" },
                new[] { "Layanan teks", "\uE8F2" }, new[] { "Mesin suara", "\uE720" }, new[] { "Yang dikirim", "\uE72E" }, new[] { "Perbaiki teks terpilih", "\uE8AC" }, new[] { "Terjemahkan teks terpilih", "\uE8C1" },
                new[] { "Kustomisasi gamifikasi", "\uE7FC" }, new[] { "Overdrive / Fever Mode", "\uE945" }, new[] { "Finisher tombol Enter", "\uE751" },
                new[] { "Profil suara", "\uE8D6" }, new[] { "Tes suara", "\uE767" }, new[] { "Mode penalti", "\uE72E" },
                new[] { "Level, XP & Achievement", "\uE734" }, new[] { "Target ketikan harian", "\uE73E" }, new[] { "Target 100x combo harian", "\uE945" },
                new[] { "Progres & rekor", "\uE9D2" }, new[] { "Lencana", "\uE734" }, new[] { "Typing Sprint 30 detik", "\uE916" }, new[] { "Setel ulang statistik ketikan", "\uE7A7" },
                new[] { "3 prioritas hari ini", "\uE73A" }, new[] { "Statistik fokus", "\uE916" },
            };

            static Dictionary<string, char> glyphMap;
            static bool glyphMapEnglish;

            static char GlyphFor(string title)
            {
                if (string.IsNullOrEmpty(title)) return '\0';
                if (glyphMap == null || glyphMapEnglish != Lang.English)
                {
                    var map = new Dictionary<string, char>(RowGlyphs.Length * 2, StringComparer.Ordinal);
                    foreach (var g in RowGlyphs)
                    {
                        char ch = g[1][0];
                        if (!map.ContainsKey(g[0])) map[g[0]] = ch;
                        string tr = Lang.T(g[0]);
                        if (!map.ContainsKey(tr)) map[tr] = ch;
                    }
                    glyphMap = map;
                    glyphMapEnglish = Lang.English;
                }
                char found;
                if (glyphMap.TryGetValue(title, out found)) return found;
                if (title.StartsWith("Deskmate")) return KitRow.MarkGlyph;
                // No meaningful icon: no tile, rather than a generic gear
                return '\0';
            }

            KitRow Row(string title, string detail, Control field)
            {
                var r = new KitRow { Title = title, Detail = detail ?? "", Field = field, Height = (int)((string.IsNullOrEmpty(detail) ? 44 : 54) * Ui), Glyph = GlyphFor(title) };
                if (field != null)
                {
                    field.AccessibleName = title;
                    if (!string.IsNullOrEmpty(detail)) field.AccessibleDescription = detail;
                }
                return r;
            }

            // The method follows the region, so the row reports it instead of offering a choice
            string PrayerMethodDetail(bool havePlace)
            {
                if (!havePlace) return Lang.T("Pilih daerah dulu");
                var c = island.PrayCity();
                if (c == null) return Lang.T("Pilih daerah dulu");
                var prm = PrayMethods.Pick(Cities.CountryCode(c), Convert.ToDouble(c[1]));
                string convention = prm.IshaMinutes > 0
                    ? Lang.F("Isya {0} menit", prm.IshaMinutes)
                    : Lang.F("Subuh {0}°, Isya {1}°", prm.Fajr.ToString("0.#", CultureInfo.InvariantCulture), prm.Isha.ToString("0.#", CultureInfo.InvariantCulture));
                string zone = PrayZone.Label(Cities.OffsetOn(c, DateTime.Today));
                string detail = prm.Name + " · " + convention + " · " + zone;
                if (prm.AsrFactor == 2) detail += " · " + Lang.T("Ashar Hanafi");
                if (prm.HighLat > 0) detail += " · " + Lang.T("lintang tinggi");
                return detail;
            }

            // "Jawa Barat · -7.213, 107.902", or "Saudi Arabia · 21.42, 39.83 · Asia/Riyadh"
            string PlaceDetail(object[] hit)
            {
                var inv = CultureInfo.InvariantCulture;
                var parts = new List<string>();
                string region = Cities.RegionOf(hit), tzid = hit.Length > 6 ? (string)hit[6] : "";
                if (!string.IsNullOrEmpty(region)) parts.Add(region);
                parts.Add(Convert.ToDouble(hit[1]).ToString("0.###", inv) + ", " + Convert.ToDouble(hit[2]).ToString("0.###", inv));
                if (!string.IsNullOrEmpty(tzid)) parts.Add(tzid);
                return string.Join(" · ", parts);
            }

            // Plain input: no dropdown of any kind, the box is the whole control
            KitRow CityRow()
            {
                var f = new KitField(Ui, false, Lang.T("Ketik kota atau wilayah"), 60);
                f.Box.Text = Cities.NameOf(settings.Get("pray.city", ""));
                var row = Row(Lang.T("Daerah"), Lang.T("Ketik nama kota di mana saja, lalu Enter"), f);
                // Autocomplete would paint a Windows dropdown over the ring
                f.Box.AutoCompleteMode = AutoCompleteMode.None;
                f.Box.AutoCompleteSource = AutoCompleteSource.None;

                // Typing opens a pickable list right under the box
                Action save = null;
                CitySuggest suggest = null;
                f.Box.TextChanged += delegate
                {
                    if (building) return;
                    var hits = Cities.Suggest(f.Box.Text, 8);
                    if (hits.Count == 0) { if (suggest != null) suggest.Hide2(); return; }
                    // Host it in the scrolling page so it moves with the box, not on the window
                    if (suggest == null || suggest.IsDisposed)
                    {
                        suggest = new CitySuggest(Ui);
                        Control host = f.Box.Parent;
                        while (host != null && !(host is Panel && ((Panel)host).AutoScroll)) host = host.Parent;
                        if (host == null) host = TopLevelControl;
                        if (host == null) return;
                        host.Controls.Add(suggest);
                        var scrollHost = host as ScrollableControl;
                        if (scrollHost != null) scrollHost.Scroll += delegate { if (suggest != null && suggest.Visible) suggest.Hide2(); };
                        suggest.BringToFront();
                    }
                    suggest.Bind(hits.ToArray());
                    // Anchor to the field itself, not the box inside it: the field is the
                    // well the eye lines up with, and the box is inset from it on both sides
                    suggest.ShowUnder(f, delegate(string picked)
                    {
                        // Picking fills the box and commits straight away
                        f.Box.Text = picked;
                        f.Box.SelectionStart = f.Box.Text.Length;
                        save();
                        if (suggest != null) suggest.Hide2();
                    });
                };

                // Up/Down moves selection, Enter commits highlighted (or first) suggestion, Esc dismisses
                f.Box.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (suggest == null || !suggest.Visible) return;
                    if (e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; suggest.Step(1); return; }
                    if (e.KeyCode == Keys.Up) { e.SuppressKeyPress = true; suggest.Step(-1); return; }
                    if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; suggest.Hide2(); return; }
                    if (e.KeyCode != Keys.Enter) return;
                    string pick = suggest.Selected();
                    if (string.IsNullOrEmpty(pick)) return;
                    e.SuppressKeyPress = true;
                    suggest.Hide2();
                    f.Box.Text = pick;
                    f.Box.SelectionStart = f.Box.Text.Length;
                    save();
                };
                // Dismissal is handled by the list itself (outside press or Escape), never by
                // the box losing focus: the box blurs on the very press that should hit a row

                save = delegate
                {
                    string typed = (f.Box.Text ?? "").Trim();
                    if (typed.Length == 0) return;
                    // A listed name is stored as before; anything else is looked up
                    var known = Cities.Find(typed);
                    if (known != null)
                    {
                        // Saved packed, so the province survives: it is what the notch shows
                        settings.Set("pray.city", Cities.Pack((string)known[0], Convert.ToDouble(known[1]), Convert.ToDouble(known[2]),
                            Convert.ToDouble(known[3]), Cities.CountryCode(known), Cities.CountryOf(known), Cities.TzidOf(known), Cities.ProvinceOf(known)));
                        settings.Save();
                        f.Box.Text = (string)known[0];
                        row.Detail = PlaceDetail(known);
                        row.Invalidate();
                        island.prayToday = null;
                        island.RefreshWeather(true);
                        island.Kick();
                        RefreshHeroStatus();
                        return;
                    }
                    row.Detail = Lang.T("Mencari lokasi…");
                    row.Invalidate();
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate
                    {
                        string error;
                        var hits = Cities.Search(typed, out error);
                        if (IsDisposed || !IsHandleCreated) return;
                        try
                        {
                            BeginInvoke(new Action(delegate
                            {
                                if (IsDisposed || row.IsDisposed || f.IsDisposed) return;
                                if (hits.Count == 0)
                                {
                                    row.Detail = error != null ? Lang.T("Pencarian gagal, coba lagi") : Lang.T("Lokasi tidak ditemukan");
                                    row.Invalidate();
                                    return;
                                }
                                // First match wins: it is the closest name match from the service
                                var hit = hits[0];
                                string packed = Cities.Pack((string)hit[0], Convert.ToDouble(hit[1]), Convert.ToDouble(hit[2]), Convert.ToDouble(hit[3]),
                                                            (string)hit[4], (string)hit[5], (string)hit[6]);
                                Cities.Remember(packed);
                                settings.Set("pray.city", packed);
                                settings.Save();
                                f.Box.Text = (string)hit[0];
                                row.Detail = PlaceDetail(hit);
                                row.Invalidate();
                                island.prayToday = null;
                                island.RefreshWeather(true);
                                island.Kick();
                                // Weather and the ring follow the new coordinates
                                RefreshContent();
                            }));
                        }
                        catch (Exception) { }
                    });
                };

                f.Submit = save;
                f.Box.Leave += delegate { if (!building) save(); };
                return row;
            }

            // Controls with settings plumbing

            KitSwitch Switch(string key, bool fallback, Action<bool> after)
            {
                var s = new KitSwitch { Checked = settings.GetBool(key, fallback), Size = new Size((int)(38 * Ui), (int)(22 * Ui)) };
                s.CheckedChanged += delegate { if (building) return; if (after != null) after(s.Checked); else island.SetFlag(key, s.Checked); RefreshHeroStatus(); };
                return s;
            }

            KitSegmented Seg(string[] items, int selected, Action<int> changed)
            {
                float w = 0;
                Font font = Ink.Semi(12.5f * Ui);
                foreach (var it in items) w = Math.Max(w, TextRenderer.MeasureText(it, font).Width);
                var c = new KitSegmented { Items = items, Size = new Size((int)((w + 30 * Ui) * items.Length), (int)Math.Ceiling(FitLine(ControlH * Ui, font, 8 * Ui))) };
                c.Selected = selected;
                c.Changed += i => { if (!building) { changed(i); RefreshHeroStatus(); } };
                return c;
            }

            KitSlider Slider(int min, int max, int step, int value, Func<int, string> fmt, Action<int> changed)
            {
                var c = new KitSlider { Minimum = min, Maximum = max, Step = step, Value = Math.Max(min, Math.Min(max, value)), Format = fmt, ShowValue = true };
                // The track keeps its length; the value column grows to its widest text
                c.Size = new Size((int)(270 * Ui + (c.ValueWidth(Ui) - 84 * Ui)), (int)Math.Ceiling(FitLine(ControlH * Ui, Ink.Text(12 * Ui), 8 * Ui)));
                c.Changed += v => { if (!building) changed(v); };
                c.Committed += delegate { if (!building) settings.FlushSave(); };
                return c;
            }

            KitPopup Popup(string[] items, int selected, Action<int> changed)
            {
                var c = new KitPopup { Items = items, Font = Ink.Text(12.5f * Ui) };
                c.Selected = selected;
                float w = 0;
                foreach (var it in items) w = Math.Max(w, TextRenderer.MeasureText(it + "  ▾", c.Font).Width);
                c.Size = new Size((int)(Ink.TextScale <= 1f ? Math.Min(260 * Ui, w + 30 * Ui) : w + 30 * Ui),
                    c.PreferredControlHeight((int)(ControlH * Ui), Ui));
                c.Changed += i => { if (!building) { changed(i); RefreshHeroStatus(); } };
                return c;
            }

            // Comma list saved on Enter or leaving the box
            // Row says Tersimpan for a moment after a save
            KitRow ListRow(string title, string detail, string key, string cue)
            {
                var f = new KitField(Ui, false, cue, 300);
                f.Box.Text = settings.Get(key, "");
                var row = Row(title, detail, f);
                var back = new Timer { Interval = 2500 };
                back.Tick += delegate { back.Stop(); if (row.IsDisposed) return; row.Detail = detail; row.Invalidate(); };
                f.Disposed += delegate { back.Dispose(); };
                Action save = delegate
                {
                    string clean = string.Join(", ", CommaList(f.Box.Text));
                    if (clean == settings.Get(key, "")) return;
                    settings.Set(key, clean);
                    settings.Save();
                    island.ApplyNotifLists();
                    row.Detail = Lang.T("Tersimpan");
                    row.Invalidate();
                    back.Stop();
                    back.Start();
                };
                f.Submit = save;
                f.Box.LostFocus += delegate { save(); };
                return row;
            }

            // Swatch row; a pick repaints island and window
            // Starting points that read well together; the brand night, ivory, and plum ink lead
            static string[][] SwatchPresets(string key)
            {
                if (key == "bg") return new[] { new[] { "Malam", "#1C1A22" }, new[] { "Gading", "#F5F2EC" }, new[] { "Hitam", "#000000" }, new[] { "Arang", "#1C1C1E" }, new[] { "Navy", "#0E1734" }, new[] { "Hijau tua", "#0F2A22" }, new[] { "Putih", "#FFFFFF" }, new[] { "Krem", "#F5EFE6" } };
                if (key == "text") return new[] { new[] { "Gading", "#F5F2EC" }, new[] { "Plum", "#211C2A" }, new[] { "Putih", "#FFFFFF" }, new[] { "Putih lembut", "#EEF4FF" }, new[] { "Hitam", "#111111" }, new[] { "Cokelat tua", "#3B2F2F" } };
                var list = new System.Collections.Generic.List<string[]>();
                var table = Ink.Light ? Ink.LightAccents : Ink.DarkAccents;
                foreach (var a in table) if (a[1].StartsWith("#")) list.Add(a);
                return list.ToArray();
            }

            KitRow ColorRow(string key, string title, string detail)
            {
                var sw = new KitSwatch { Font = Ink.Text(12.5f * Ui), Value = island.CustomColor(key), Presets = SwatchPresets(key) };
                sw.Size = new Size(TextRenderer.MeasureText("      #DDDDDD", sw.Font).Width + (int)(32 * Ui), sw.PreferredControlHeight((int)(ControlH * Ui), Ui));
                sw.Picked += c => { island.SetCustomColor(key, c); BeginInvoke(new Action(Relayout)); };
                var row = Row(title, detail, sw);
                row.Glyph = '\uE790';
                return row;
            }

            string ContrastNote()
            {
                double c = Contrast(island.CustomColor("text"), island.CustomColor("bg"));
                string v = c.ToString("0.0", Lang.English ? System.Globalization.CultureInfo.InvariantCulture : new System.Globalization.CultureInfo("id-ID"));
                return c >= 4.5 ? Lang.F("Kontras dengan latar {0}:1", v) : Lang.F("Kontras {0}:1, teks sulit dibaca", v);
            }

            // Shortcut row: detail shows default or the clash
            KitRow HotkeyRow(HotkeyDef d)
            {
                var field = new KitHotkey { Font = Ink.Text(12.5f * Ui) };
                var row = Row(Lang.T(d.Name), HotkeyDetail(d), field);
                field.Size = new Size(TextRenderer.MeasureText("Ctrl+Alt+Shift+PageDown", field.Font).Width + (int)(32 * Ui), field.PreferredControlHeight((int)(ControlH * Ui), Ui));
                field.Combo = island.HotkeyText(d.Id);
                field.Begin = delegate { island.HoldHotkeys(true); };
                field.End = delegate { island.HoldHotkeys(false); };
                field.Commit = combo =>
                {
                    string error = island.SetHotkey(d.Id, combo);
                    field.Combo = island.HotkeyText(d.Id);
                    row.Detail = error ?? HotkeyDetail(d);
                    field.AccessibleDescription = row.Detail;
                    row.Invalidate();
                    return error == null;
                };
                return row;
            }

            string HotkeyDetail(HotkeyDef d)
            {
                if (island.HotkeyTaken(d.Id)) return Lang.T("Dipakai aplikasi lain");
                return d.Fallback.Length == 0 ? Lang.T("Tanpa pintasan bawaan") : Lang.F("Bawaan: {0}", d.Fallback);
            }

            // Row controls: the compact 30 px Settings target from DESIGN.md
            const float ControlH = 30;

            KitButton Button(string text, bool primary, Action click)
            {
                var b = new KitButton { Text = text, Primary = primary, Font = Ink.Text(12.5f * Ui) };
                b.Size = new Size(TextRenderer.MeasureText(text, b.Font).Width + (int)(32 * Ui), b.PreferredControlHeight((int)(ControlH * Ui), Ui));
                b.Click += delegate { click(); };
                return b;
            }

            void Preview()
            {
                island.PreviewLayout(true);
                preview.Stop();
                preview.Start();
            }
        }
    }
}
