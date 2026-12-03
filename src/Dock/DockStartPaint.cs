using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Deskmate
{
    partial class Island
    {
        sealed partial class StartCard
        {
            enum TileStyle { AppTile, RecentRow, SearchRow }

            sealed class Tile
            {
                public string Id;
                public AppEntry Entry;
                public RectangleF Rect;
                public TileStyle Style;
                public bool Pin;
                public int SlotIndex;
                public ulong MatchMask;
                public StartMatchKind MatchKind;
                public int Launches;
                public bool IsPinned;
            }

            readonly List<Tile> tiles = new List<Tile>();

            readonly GraphicsPath avatarClip = new GraphicsPath();

            // Layout metrics (calm 580x548 single-column launcher aligned on a 4px grid)
            const float Pad = 20f;
            const float SearchTop = 20f, SearchH = 44f;
            const float NavTop = 74f, NavH = 30f;
            const float BodyTop = 114f, Foot = 48f;
            const float HeadH = 26f;
            const int GridCols = 5;
            const float TileW = 104f, TileH = 88f, TileGapX = 5f, TileGapY = 6f;
            const float RecentColW = 264f, RecentRowH = 48f, RecentGapX = 12f, RecentGapY = 6f;
            const float SearchRowH = 46f, SearchGap = 4f;

            float ContentW { get { return W - Pad * 2f; } } // 540
            float ViewH { get { return H - BodyTop - Foot; } }

            // Rebuilds cached tile rectangles only when data/tab/query changes (zero per-frame allocs during scroll)
            float Arrange()
            {
                tiles.Clear();
                float x0 = Pad;
                float cw = ContentW;
                float y = 2f;

                if (query.Trim().Length > 0)
                {
                    if (hitsRanked.Count > 0)
                    {
                        for (int i = 0; i < hitsRanked.Count; i++)
                        {
                            var h = hitsRanked[i];
                            StartSearch.EnsureIndexed(h.Entry);
                            tiles.Add(new Tile
                            {
                                Id = "t" + tiles.Count,
                                Entry = h.Entry,
                                Rect = new RectangleF(x0, y, cw, SearchRowH),
                                Style = TileStyle.SearchRow,
                                SlotIndex = i + 1,
                                MatchMask = h.MatchMask,
                                MatchKind = h.Kind,
                                Launches = h.Launches,
                                IsPinned = h.Pinned
                            });
                            y += SearchRowH + SearchGap;
                        }
                    }
                    else y += 44f;

                    if (settingHits.Count > 0)
                    {
                        settingsTop = y + 10f;
                        y = settingsTop + HeadH;
                        for (int i = 0; i < settingHits.Count; i++)
                        {
                            var se = settingHits[i];
                            StartSearch.EnsureIndexed(se);
                            tiles.Add(new Tile
                            {
                                Id = "t" + tiles.Count,
                                Entry = se,
                                Rect = new RectangleF(x0, y, cw, SearchRowH),
                                Style = TileStyle.SearchRow
                            });
                            y += SearchRowH + SearchGap;
                        }
                    }
                    return y + 10f;
                }

                if (activeTab == 1)
                {
                    // Semua tab: airy 5-column app grid
                    allTop = 0f;
                    var list = CurrentCatalogList();
                    if (list != null && list.Count > 0)
                        y = ArrangeAppGrid(list, x0, y, false);
                    else y += 56f;
                    return y + 10f;
                }

                if (activeTab == 2)
                {
                    // Terbaru tab: calm single-column recent list
                    recentTop = 0f;
                    if (recent.Count > 0)
                    {
                        for (int i = 0; i < recent.Count; i++)
                        {
                            StartSearch.EnsureIndexed(recent[i]);
                            tiles.Add(new Tile
                            {
                                Id = "t" + tiles.Count,
                                Entry = recent[i],
                                Rect = new RectangleF(x0, y, cw, 50f),
                                Style = TileStyle.RecentRow
                            });
                            y += 54f;
                        }
                    }
                    else y += 56f;
                    return y + 10f;
                }

                // Default Tab 0: Disematkan (Pinned grid + Recent + All Apps)
                if (pins.Count > 0)
                    y = ArrangeAppGrid(pins, x0, y, true);
                else y += 48f;

                recentTop = y + 14f;
                y = recentTop + HeadH;
                int showRecent = Math.Min(recent.Count, 4);
                if (showRecent > 0)
                {
                    for (int i = 0; i < showRecent; i++)
                    {
                        StartSearch.EnsureIndexed(recent[i]);
                        int col = i % 2, row = i / 2;
                        tiles.Add(new Tile
                        {
                            Id = "t" + tiles.Count,
                            Entry = recent[i],
                            Rect = new RectangleF(x0 + col * (RecentColW + RecentGapX), y + row * (RecentRowH + RecentGapY), RecentColW, RecentRowH),
                            Style = TileStyle.RecentRow
                        });
                    }
                    y += ((showRecent + 1) / 2) * (RecentRowH + RecentGapY);
                }
                else y += 38f;

                allTop = y + 14f;
                y = allTop + HeadH;
                if (catalog != null && catalog.Count > 0)
                    y = ArrangeAppGrid(catalog, x0, y, false);
                else y += 44f;
                return y + 10f;
            }

            float ArrangeAppGrid(List<AppEntry> list, float x0, float y, bool pinnedGrid)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    StartSearch.EnsureIndexed(list[i]);
                    int col = i % GridCols, row = i / GridCols;
                    tiles.Add(new Tile
                    {
                        Id = "t" + tiles.Count,
                        Entry = list[i],
                        Rect = new RectangleF(x0 + col * (TileW + TileGapX), y + row * (TileH + TileGapY), TileW, TileH),
                        Style = TileStyle.AppTile,
                        Pin = pinnedGrid,
                        IsPinned = pinnedGrid || IsEntryPinned(list[i]),
                        SlotIndex = pinnedGrid ? i + 1 : 0,
                        Launches = LaunchCountOf(list[i])
                    });
                }
                return y + ((list.Count + GridCols - 1) / GridCols) * (TileH + TileGapY);
            }

            protected override void Backdrop(RectangleF r)
            {
                // Single unified surface with quiet bottom shelf matching QuickSheet & CalendarSheet
                Shelf(r, Foot);
            }

            protected override void Draw()
            {
                if (layoutDirty)
                {
                    contentH = Arrange();
                    layoutDirty = false;
                }
                if (tiles.Count == 0) sel = 0;
                else sel = Math.Max(0, Math.Min(tiles.Count - 1, sel));
                scrollTo = ClampScroll(scrollTo);
                scroll = ClampScroll(scroll);

                Reveal(0);
                DrawSearchBar();
                DrawNavStrip();
                Reveal(1);
                DrawBody();
                Reveal(2);
                DrawFooter();
            }

            float TotalContentHeight() { return query.Trim().Length > 0 ? contentH + 46f : contentH; }

            float ClampScroll(float y) { return Math.Max(0, Math.Min(Math.Max(0, TotalContentHeight() - ViewH), y)); }

            // Draws a style-aware selection plate: Tactile gets an opaque stationery card + crisp ink edge + collapsing hard shadow; Calm gets a soft borderless fill.
            void DrawInteractivePlate(RectangleF r, float radius, Color fill, Color edge, bool pressed, bool active)
            {
                if (Ink.HighContrast)
                {
                    p.FillStrokeRound(r, radius, active ? p.T.Accent : fill, active ? p.T.OnAccent : p.T.Text, 1f);
                    return;
                }
                if (Ink.Tactile)
                {
                    Color solidFill = fill.A < 255 ? Ink.Over(fill, KitInk.Group) : fill;
                    Color solidEdge = edge.A < 255 ? Ink.Over(edge, KitInk.Group) : edge;
                    if (active && !pressed)
                    {
                        var sh = r; sh.Offset(1.2f, 1.8f);
                        p.FillRound(sh, radius, KitInk.HardShadow);
                    }
                    p.FillStrokeRound(r, radius, solidFill, solidEdge, active ? 1.35f : 1.15f);
                }
                else
                {
                    p.FillRound(r, radius, fill);
                }
            }

            void DrawSearchBar()
            {
                var box = new RectangleF(Pad, SearchTop, ContentW, SearchH);
                bool active = query.Length > 0;
                Color bg = active
                    ? (Ink.HighContrast ? p.T.Fill : Ink.A(p.T.Accent, p.T.IsDark ? 0.11f : 0.07f))
                    : p.T.Fill;
                if (Ink.HighContrast)
                {
                    p.FillStrokeRound(box, 12f, bg, active ? p.T.Accent : p.T.Line, active ? 1.5f : 1f);
                }
                else if (Ink.Tactile)
                {
                    Color solidBg = active ? Ink.Over(bg, KitInk.Group) : KitInk.Group;
                    var sh = box; sh.Offset(1.2f, 1.8f);
                    p.FillRound(sh, 12f, KitInk.HardShadow);
                    p.FillStrokeRound(box, 12f, solidBg, active ? p.T.Accent : KitInk.InkEdge, active ? 1.5f : 1.25f);
                }
                else
                {
                    if (active) p.FillStrokeRound(box, 12f, bg, Ink.A(p.T.Accent, 0.68f), 1.25f);
                    else p.FillRound(box, 12f, bg);
                }

                float cy = box.Y + box.Height / 2f;
                p.Icon((char)0xE721, 14.5f, active ? p.T.Accent : p.T.Sub, box.X + 20f, cy);

                float tx = box.X + 40f;
                float rightReserve = active ? 40f : 14f;
                float maxTextW = Math.Max(40f, box.Width - 40f - rightReserve);
                var f = Ink.Semi(14f);

                if (query.Length == 0)
                {
                    p.Text(Lang.T("Cari aplikasi atau pengaturan…"), Ink.Text(13.5f), p.T.Sub, tx, cy, maxTextW, StringAlignment.Near);
                }
                else
                {
                    p.Text(query, f, p.T.Text, tx, cy, maxTextW, StringAlignment.Near);
                    float qw = Math.Min(maxTextW - 4f, p.Measure(query, f));
                    float caretX = tx + qw + 1.5f;
                    p.FillRound(new RectangleF(caretX, cy - 9f, 2f, 18f), 1f, p.T.Accent);

                    string ghost = GhostSuffix();
                    if (ghost.Length > 0 && caretX + 6f < tx + maxTextW)
                        p.Text(ghost, f, p.T.Faint, caretX + 4f, cy, tx + maxTextW - caretX - 4f, StringAlignment.Near);

                    var clr = new RectangleF(box.Right - 34f, cy - 13f, 26f, 26f);
                    hits.Add(new KeyValuePair<RectangleF, string>(clr, "clear"));
                    if (hotId == "clear") p.FillRound(clr, 8f, p.T.FillHover);
                    p.Cross(clr.X + clr.Width / 2f, cy, 8f, hotId == "clear" ? p.T.Text : p.T.Sub);
                }
            }

            void DrawNavStrip()
            {
                float cy = NavTop + NavH / 2f;
                if (query.Trim().Length > 0)
                {
                    int totalHits = hitsRanked.Count + settingHits.Count;
                    string summary = totalHits == 1 ? Lang.T("1 hasil") : Lang.F("{0} hasil", totalHits);
                    p.Text(summary, Ink.Small(11.5f), p.T.Sub, Pad + 2f, cy, ContentW - 4f, StringAlignment.Near);
                    return;
                }

                string[] labels = { Lang.T("Disematkan"), Lang.T("Semua"), Lang.T("Terbaru") };
                float x = Pad;
                for (int i = 0; i < labels.Length; i++)
                {
                    string id = "tab_" + i;
                    bool on = activeTab == i;
                    bool hov = hotId == id;
                    var lf = on ? Ink.Semi(12f) : Ink.Small(12f);
                    float w = p.Measure(labels[i], Ink.Semi(12f)) + 24f;
                    var tr = new RectangleF(x, NavTop, w, NavH);
                    hits.Add(new KeyValuePair<RectangleF, string>(tr, id));

                    var sq = Squish(id, tr, 0.04f);
                    if (on)
                    {
                        Color bg = Ink.HighContrast ? p.T.Accent : Ink.A(p.T.Accent, p.T.IsDark ? 0.18f : 0.12f);
                        DrawInteractivePlate(tr, 9f, bg, Ink.A(p.T.Accent, 0.72f), pressId == id, true);
                    }
                    else if (hov)
                    {
                        p.FillRound(tr, 9f, p.T.FillHover);
                    }
                    Color fg = on ? (Ink.HighContrast ? p.T.OnAccent : p.T.Text) : (hov ? p.T.Text : p.T.Sub);
                    p.Text(labels[i], lf, fg, tr.X + w / 2f, cy, w, StringAlignment.Center);
                    Unsquish(tr, sq);
                    x += w + 6f;
                }

                if (activeTab == 1)
                {
                    string sortLbl = sortFrequent ? Lang.T("Sering dipakai") : "A-Z";
                    var sf = Ink.SmallSemi(11.5f);
                    float sw = p.Measure(sortLbl, sf) + 30f;
                    var sr = new RectangleF(W - Pad - sw, NavTop + 2f, sw, NavH - 4f);
                    hits.Add(new KeyValuePair<RectangleF, string>(sr, "sort_toggle"));
                    bool hov = hotId == "sort_toggle";
                    if (hov) p.FillRound(sr, 8f, p.T.FillHover);
                    p.Icon('\uE8CB', 11f, hov ? p.T.Text : p.T.Sub, sr.X + 12f, cy);
                    p.Text(sortLbl, sf, hov ? p.T.Text : p.T.Sub, sr.X + 22f, cy, sw - 26f, StringAlignment.Near);
                }
            }

            // Main scrollable body (single column, borderless icons at rest)
            void DrawBody()
            {
                var st = g.Save();
                g.SetClip(new RectangleF(Pad - 4f, BodyTop - 2f, ContentW + 8f, ViewH + 2f));

                if (query.Trim().Length > 0)
                {
                    if (loading) BodyNote(Lang.T("Memuat aplikasi…"), 28f);
                    else if (hitsRanked.Count == 0 && settingHits.Count == 0)
                        BodyNote(Lang.F("Tidak ada aplikasi bernama \"{0}\"", query.Trim()), 28f);
                    if (settingHits.Count > 0)
                        SectionHeader(Lang.T("Pengaturan"), settingsTop, null, null);
                }
                else if (activeTab == 1)
                {
                    if (loading) BodyNote(Lang.T("Memuat aplikasi…"), 36f);
                }
                else if (activeTab == 2)
                {
                    if (recent.Count == 0) BodyNote(Lang.T("Belum ada berkas terbaru"), 36f);
                }
                else
                {
                    if (pins.Count == 0) BodyNote(importing ? Lang.T("Memuat…") : Lang.T("Klik kanan aplikasi, lalu Sematkan ke Start"), 26f);

                    SectionHeader(Lang.T("Terbaru"), recentTop, recent.Count > 4 ? Lang.T("Lihat semua") : null, recent.Count > 4 ? "tab_2" : null);
                    if (recent.Count == 0) BodyNote(Lang.T("Belum ada berkas terbaru"), recentTop + HeadH + 16f);

                    SectionHeader(Lang.T("Semua aplikasi"), allTop, null, null);
                    if (loading) BodyNote(Lang.T("Memuat aplikasi…"), allTop + HeadH + 22f);
                }

                // Draw visible tiles
                int activeIdx = hot >= 0 && hot < tiles.Count ? hot : sel;
                bool showPinDot = query.Trim().Length == 0 && activeTab == 1;
                for (int i = 0; i < tiles.Count; i++)
                {
                    var t = tiles[i];
                    var r = new RectangleF(t.Rect.X, t.Rect.Y + BodyTop - scroll, t.Rect.Width, t.Rect.Height);
                    if (r.Bottom < BodyTop - 4f || r.Top > H - Foot + 4f) continue;

                    string id = t.Id;
                    hits.Add(new KeyValuePair<RectangleF, string>(r, id));
                    bool on = activeIdx == i;
                    var sq = Squish(id, r, t.Style == TileStyle.AppTile ? 0.045f : 0.025f);
                    var icon = IconOf(t.Entry);

                    switch (t.Style)
                    {
                        case TileStyle.AppTile: DrawAppTile(t, r, icon, on, id, showPinDot); break;
                        case TileStyle.RecentRow: DrawRecentRow(t, r, icon, on, id); break;
                        case TileStyle.SearchRow: DrawSearchRow(t, r, icon, on, id); break;
                    }
                    Unsquish(r, sq);
                }

                // Search-in-files action at the bottom of search results
                if (query.Trim().Length > 0)
                {
                    float fy = BodyTop - scroll + contentH;
                    var fr = new RectangleF(Pad, fy, ContentW, 38f);
                    if (fr.Bottom >= BodyTop && fr.Top <= H - Foot)
                    {
                        hits.Add(new KeyValuePair<RectangleF, string>(fr, "files"));
                        bool fHov = hotId == "files";
                        if (fHov)
                            DrawInteractivePlate(fr, 10f, p.T.FillHover, KitInk.InkEdge, pressId == "files", true);
                        else
                            p.FillRound(fr, 10f, p.T.Fill);
                        p.Icon((char)0xE8B7, 13.5f, fHov ? p.T.Accent : p.T.Sub, fr.X + 18f, fr.Y + 19f);
                        p.Text(Lang.F("Cari \"{0}\" di berkas", query.Trim()), Ink.SmallSemi(12f), fHov ? p.T.Text : p.T.Sub, fr.X + 36f, fr.Y + 19f, fr.Width - 48f, StringAlignment.Near);
                    }
                }

                g.Restore(st);

                // Quiet slim scrollbar (only when content exceeds viewport)
                float totalH = TotalContentHeight();
                if (totalH > ViewH)
                {
                    float thumb = Math.Max(28f, ViewH * ViewH / totalH);
                    float y = BodyTop + (ViewH - thumb) * scroll / Math.Max(1f, totalH - ViewH);
                    p.FillRound(new RectangleF(W - 8f, y, 3f, thumb), 1.5f, Ink.A(p.T.Sub, 0.36f));
                }
            }

            void SectionHeader(string title, float y, string action, string id)
            {
                float cy = BodyTop - scroll + y + HeadH / 2f - 2f;
                if (cy < BodyTop - HeadH || cy > H - Foot + HeadH) return;

                p.Text(title, Ink.SmallSemi(12f), p.T.Sub, Pad + 2f, cy, ContentW - 100f, StringAlignment.Near);

                if (action != null && id != null)
                {
                    var af = Ink.Small(11.5f);
                    float aw = p.Measure(action, af) + 18f;
                    var ab = new RectangleF(Pad + ContentW - aw, cy - 11f, aw, 22f);
                    hits.Add(new KeyValuePair<RectangleF, string>(ab, id));
                    bool hov = hotId == id;
                    if (hov) p.FillRound(ab, 7f, p.T.FillHover);
                    p.Text(action, af, hov ? p.T.Text : p.T.Sub, ab.X + 6f, cy, aw - 16f, StringAlignment.Near);
                    p.Icon((char)0xE76C, 8f, hov ? p.T.Text : p.T.Faint, ab.Right - 7f, cy);
                }
            }

            // Airy icon-first tile: borderless at rest, crisp Tactile desk-plate or Calm tint on hover/select.
            void DrawAppTile(Tile t, RectangleF r, Bitmap icon, bool on, string id, bool showPinDot)
            {
                bool pressed = pressId == id;
                if (on || pressed)
                {
                    Color bg = pressed ? p.T.FillPressed : Ink.A(p.T.Accent, p.T.IsDark ? 0.14f : 0.10f);
                    DrawInteractivePlate(r, 12f, bg, Ink.A(p.T.Accent, 0.72f), pressed, true);
                }

                var ir = new RectangleF(r.X + (r.Width - 38f) / 2f, r.Y + 12f, 38f, 38f);
                DrawAppIcon(t.Entry, icon, ir, 10f, 14f);

                if (showPinDot && t.IsPinned)
                    p.Circle(r.Right - 10f, r.Y + 10f, 2.4f, p.T.Accent);

                Color fg = on && Ink.HighContrast ? p.T.OnAccent : p.T.Text;
                var labelR = new RectangleF(r.X + 4f, r.Y + 55f, r.Width - 8f, 28f);
                p.TextBoxCenter(t.Entry.Name, on ? Ink.SmallSemi(11.5f) : Ink.Small(11.5f), fg, labelR);
            }

            void DrawRecentRow(Tile t, RectangleF r, Bitmap icon, bool on, string id)
            {
                bool pressed = pressId == id;
                if (on || pressed)
                {
                    Color bg = pressed ? p.T.FillPressed : Ink.A(p.T.Accent, p.T.IsDark ? 0.14f : 0.10f);
                    DrawInteractivePlate(r, 10f, bg, Ink.A(p.T.Accent, 0.72f), pressed, true);
                }

                var ir = new RectangleF(r.X + 10f, r.Y + (r.Height - 28f) / 2f, 28f, 28f);
                DrawAppIcon(t.Entry, icon, ir, 8f, 11.5f);

                float tx = ir.Right + 10f;
                Color fg = on && Ink.HighContrast ? p.T.OnAccent : p.T.Text;
                Color subC = on && Ink.HighContrast ? p.T.OnAccent : p.T.Sub;

                // Full-width Recent tab aligns timestamp cleanly on the right; 2-column home stacks vertically
                if (r.Width > 340f)
                {
                    string ago = t.Entry.Sub ?? "";
                    float agoW = ago.Length > 0 ? p.Measure(ago, Ink.Small(11.5f)) + 12f : 0f;
                    float nameW = Math.Max(40f, r.Right - tx - agoW - 12f);
                    p.Text(t.Entry.Name, Ink.Semi(12.5f), fg, tx, r.Y + r.Height / 2f, nameW, StringAlignment.Near);
                    if (ago.Length > 0)
                        p.Text(ago, Ink.Small(11.5f), subC, r.Right - 12f, r.Y + r.Height / 2f, agoW, StringAlignment.Far);
                }
                else
                {
                    float tw = r.Right - tx - 8f;
                    p.Text(t.Entry.Name, Ink.Semi(12f), fg, tx, r.Y + r.Height / 2f - 7.5f, tw, StringAlignment.Near);
                    p.Text(t.Entry.Sub, Ink.Small(11f), subC, tx, r.Y + r.Height / 2f + 8f, tw, StringAlignment.Near);
                }
            }

            void DrawSearchRow(Tile t, RectangleF r, Bitmap icon, bool on, string id)
            {
                bool pressed = pressId == id;
                if (on || pressed)
                {
                    Color bg = pressed ? p.T.FillPressed : Ink.A(p.T.Accent, p.T.IsDark ? 0.15f : 0.11f);
                    DrawInteractivePlate(r, 10f, bg, Ink.A(p.T.Accent, 0.72f), pressed, true);
                }

                float cy = r.Y + r.Height / 2f;
                var ir = new RectangleF(r.X + 12f, cy - 14f, 28f, 28f);
                DrawAppIcon(t.Entry, icon, ir, 8f, 11.5f);
                float textX = ir.Right + 11f;

                float rightEdge = r.Right - 12f;
                if (on)
                {
                    p.Icon('\uE751', 11.5f, Ink.HighContrast ? p.T.OnAccent : p.T.Sub, rightEdge - 6f, cy);
                    rightEdge -= 22f;
                }

                float maxW = Math.Max(40f, rightEdge - textX);
                Color fg = on && Ink.HighContrast ? p.T.OnAccent : p.T.Text;
                Color hl = on && Ink.HighContrast ? p.T.OnAccent : p.T.Accent;
                if (!string.IsNullOrEmpty(t.Entry.Sub))
                {
                    DrawHighlightedText(t.Entry.Name, t.MatchMask, Ink.Semi(13f), fg, hl, textX, cy - 7.5f, maxW);
                    p.Text(t.Entry.Sub, Ink.Small(11f), on && Ink.HighContrast ? p.T.OnAccent : p.T.Sub, textX, cy + 8.5f, maxW, StringAlignment.Near);
                }
                else
                {
                    DrawHighlightedText(t.Entry.Name, t.MatchMask, Ink.Semi(13f), fg, hl, textX, cy, maxW);
                }
            }

            // Draws app name with matched fuzzy/acronym/prefix letters highlighted in Accent!
            void DrawHighlightedText(string text, ulong mask, Font f, Color normal, Color accent, float x, float cy, float maxW)
            {
                if (string.IsNullOrEmpty(text)) return;
                if (mask == 0 || Ink.HighContrast)
                {
                    p.Text(text, f, normal, x, cy, maxW, StringAlignment.Near);
                    return;
                }
                if (p.Measure(text, f) > maxW)
                {
                    p.Text(text, f, normal, x, cy, maxW, StringAlignment.Near);
                    return;
                }
                float cx = x;
                int len = text.Length;
                int i = 0;
                while (i < len)
                {
                    bool lit = i < 64 && (mask & (1UL << i)) != 0;
                    int j = i + 1;
                    while (j < len && (j < 64 && (mask & (1UL << j)) != 0) == lit) j++;
                    string seg = text.Substring(i, j - i);
                    float w = p.Measure(seg, f);
                    p.Text(seg, f, lit ? accent : normal, cx, cy, w + 8, StringAlignment.Near);
                    cx += w;
                    i = j;
                }
            }

            // Draws the real shell icon, or a calm tinted monogram tile while loading / in fixture mode
            void DrawAppIcon(AppEntry e, Bitmap icon, RectangleF r, float radius, float monoPx)
            {
                if (icon != null)
                {
                    Img(icon, r);
                    return;
                }
                StartSearch.EnsureIndexed(e);
                Color tileBg;
                Color tileFg;
                if (Ink.HighContrast)
                {
                    tileBg = p.T.Fill;
                    tileFg = p.T.Text;
                }
                else
                {
                    string key = Ink.Labels[e.MonogramHue % Ink.Labels.Length][0];
                    Color baseTint = Ink.Label(key, false);
                    if (baseTint.IsEmpty) baseTint = p.T.Accent;
                    tileBg = Ink.A(baseTint, p.T.IsDark ? 0.22f : 0.15f);
                    tileFg = Ink.Label(key, !p.T.IsDark);
                    if (tileFg.IsEmpty) tileFg = p.T.Accent;
                }
                if (Ink.Tactile && !Ink.HighContrast)
                    p.FillStrokeRound(r, radius, tileBg, Ink.A(tileFg, 0.32f), 1f);
                else
                    p.FillRound(r, radius, tileBg);

                if (e.File)
                    p.Icon((char)0xE8A5, monoPx, tileFg, r.X + r.Width / 2f, r.Y + r.Height / 2f);
                else if (e.Uri.Length > 0)
                    p.Icon((char)0xE713, monoPx, tileFg, r.X + r.Width / 2f, r.Y + r.Height / 2f);
                else
                    p.Text(e.Monogram, Ink.Display(monoPx), tileFg, r.X + r.Width / 2f, r.Y + r.Height / 2f, r.Width, StringAlignment.Center);
            }

            void BodyNote(string text, float y)
            {
                p.TextCenter(text, Ink.Small(12f), p.T.Sub, Pad + ContentW / 2f, BodyTop - scroll + y);
            }

            // Minimalist bottom shelf: user account left, Settings & Power right.
            void DrawFooter()
            {
                float cy = H - Foot / 2f;

                // Account pill (avatar + name only)
                var nameFont = Ink.SmallSemi(12f);
                float nameW = Math.Min(220f, p.Measure(userName, nameFont));
                var me = new RectangleF(Pad - 4f, cy - 17f, Math.Max(100f, 38f + nameW + 12f), 34f);
                hits.Add(new KeyValuePair<RectangleF, string>(me, "me"));
                var meSq = Squish("me", me, 0.03f);
                if (hotId == "me") p.FillRound(me, 10f, p.T.FillHover);

                var face = new RectangleF(me.X + 4f, cy - 13f, 26f, 26f);
                if (avatar != null)
                {
                    avatarClip.Reset();
                    Ink.AddRound(avatarClip, face, 8f);
                    var s = g.Save();
                    g.SetClip(avatarClip, CombineMode.Intersect);
                    Img(avatar, face);
                    g.Restore(s);
                    if (Ink.Tactile && !Ink.HighContrast)
                        p.StrokeRound(face, 8f, KitInk.InkEdge, 1.1f);
                }
                else
                {
                    p.FillRound(face, 8f, Ink.HighContrast ? p.T.Fill : Ink.A(p.T.Accent, p.T.IsDark ? 0.20f : 0.14f));
                    p.Icon((char)0xE77B, 12f, p.T.Accent, face.X + 13f, cy);
                }
                p.Text(userName, nameFont, p.T.Text, face.Right + 9f, cy, nameW + 6f, StringAlignment.Near);
                Unsquish(me, meSq);

                // Quiet system actions on the right (Settings & Power)
                var gear = new RectangleF(W - Pad - 70f, cy - 16f, 32f, 32f);
                var power = new RectangleF(W - Pad - 32f, cy - 16f, 32f, 32f);
                hits.Add(new KeyValuePair<RectangleF, string>(gear, "gear"));
                hits.Add(new KeyValuePair<RectangleF, string>(power, "power"));

                var gSq = Squish("gear", gear, 0.06f);
                if (hotId == "gear")
                    DrawInteractivePlate(gear, 9f, p.T.FillHover, KitInk.InkEdge, pressId == "gear", true);
                p.Icon((char)0xE713, 14f, hotId == "gear" ? p.T.Text : p.T.Sub, gear.X + 16f, cy);
                Unsquish(gear, gSq);

                var pSq = Squish("power", power, 0.06f);
                if (hotId == "power")
                {
                    Color pBg = Ink.HighContrast ? p.T.FillHover : Ink.A(p.T.Negative, p.T.IsDark ? 0.20f : 0.14f);
                    DrawInteractivePlate(power, 9f, pBg, p.T.Negative, pressId == "power", true);
                }
                p.Icon((char)0xE7E8, 14f, hotId == "power" ? p.T.Negative : p.T.Sub, power.X + 16f, cy);
                Unsquish(power, pSq);

                if (hotId == "gear") Tip(gear, Lang.T("Pengaturan Windows"));
                if (hotId == "power") Tip(power, Lang.T("Daya"));
                if (hotId == "me") Tip(me, Lang.T("Ubah pengaturan akun"));
            }

            readonly ImageAttributes imgFade = new ImageAttributes();
            readonly ColorMatrix imgMatrix = new ColorMatrix();

            void Img(Image img, RectangleF r)
            {
                float a = p.Alpha;
                if (a >= 0.995f) { g.DrawImage(img, r); return; }
                if (a <= 0.01f) return;
                imgMatrix.Matrix33 = a;
                imgFade.SetColorMatrix(imgMatrix);
                g.DrawImage(img, new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Left, r.Bottom) },
                    new RectangleF(0, 0, img.Width, img.Height), GraphicsUnit.Pixel, imgFade);
            }
        }
    }
}
