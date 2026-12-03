using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;

namespace Deskmate
{
    static class NotchMenuTextCheck
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        public static string Run()
        {
            bool keepReduced = Anim.Reduced;
            float keepScale = Ink.TextScale;
            using (new Ink.LayoutText(true))
            try
            {
                CheckPanelMenuHeightStability();
                CheckSegmentHeightStability();
                CheckControlAndOriginSnapping();
                CheckCompactHoverKinAndToast();
                CheckConvertHoverTextStability();
                CheckWifiHoverTextStability();
                CheckCompactPressAndSideHover();
                CheckControlUncachedWarmUpAndRise();
                CheckPlacementTopCornersOpening();
                CheckLyricsScrollSnapping();
                CheckVoiceRowHoverTextStability();
                return "Notch menu/text stability check passed across 1.25x and 1.5x DPI (panel heights, segments, control rise, compact swell/press, side hover, top corners, lyrics scroll, voice hover, Convert/Wi-Fi hover)";
            }
            finally
            {
                Anim.Reduced = keepReduced;
                Ink.TextScale = keepScale;
            }
        }

        static Island SetupIsland(float scale)
        {
            var isle = new Island();
            // Island reads the Windows motion preference during construction.
            Anim.Reduced = false;
            Call(isle, "SetPlace", 0);
            Field("monitorPx").SetValue(isle, new Rectangle(0, 0, 1920, 1080));
            Field("monitorWorkPx").SetValue(isle, new Rectangle(0, 0, 1920, 1080));
            Field("monitorDpi").SetValue(isle, 1f);
            Ink.TextScale = scale;
            Call(isle, "ResizeIslandCanvas");
            return isle;
        }

        static Bitmap RenderContentToBitmap(Island isle, float shellW, float shellH, DateTime now, Tone tone)
        {
            var canvas = (Bitmap)Field("canvas").GetValue(isle);
            int pxW = canvas.Width;
            int pxH = canvas.Height;
            float s = (float)Field("scale").GetValue(isle);
            float cx = pxW / s / 2f;
            float gap = (float)Field("topGap").GetValue(isle).GetType().GetField("Value").GetValue(Field("topGap").GetValue(isle));
            if (gap < 0) gap = 0;
            int left = (int)Call(isle, "CanvasLeft", pxW, shellW);
            Field("frameLeft").SetValue(isle, left);
            var shell = new RectangleF(cx - shellW / 2f, gap, shellW, shellH);
            Field("shell").SetValue(isle, shell);

            var bmp = new Bitmap(pxW, pxH, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(tone.Bg);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.ScaleTransform(s, s);
                g.SetClip(shell);
                Field("g").SetValue(isle, g);
                Field("frameNow").SetValue(isle, now);
                Field("backdropInSurface").SetValue(isle, true);
                var painter = (Painter)Field("p").GetValue(isle);
                painter.G = g;
                painter.HalfPx = 0.5f / s;
                painter.Alpha = 1f;
                painter.T = tone;
                Call(isle, "DrawContent", now, tone, false);
                painter.G = null;
                Field("g").SetValue(isle, null);
            }
            return bmp;
        }

        static void CheckPanelMenuHeightStability()
        {
            var tone = Tone.TactileDark();
            var now = DateTime.UtcNow;
            using (var isle = SetupIsland(1.25f))
            {
                Field("expanded").SetValue(isle, true);
                Field("current").SetValue(isle, View.Panel);
                Field("previous").SetValue(isle, View.Panel);
                Field("switchedUtc").SetValue(isle, now.AddSeconds(-2));
                Field("pageSwitchUtc").SetValue(isle, now.AddSeconds(-2));
                Field("panelOpenedUtc").SetValue(isle, now.AddSeconds(-2));

                // 1) EmptyState tab (Remind) must not drift vertically while panel height opens 220 -> target
                int remindPage = (int)Field("PageRemind").GetValue(isle);
                Field("page").SetValue(isle, remindPage);
                Field("prevPage").SetValue(isle, remindPage);
                float targetW = ((SizeF)Call(isle, "ViewSize", View.Panel)).Width;
                float targetH = (float)Call(isle, "PageHeight", remindPage);
                SetSpring(isle, "sw", targetW, targetW);
                SetSpring(isle, "sh", targetH, targetH);
                Call(isle, "ResizeIslandCanvas");

                float s = (float)Field("scale").GetValue(isle);
                float gap = (float)Field("topGap").GetValue(isle).GetType().GetField("Value").GetValue(Field("topGap").GetValue(isle));
                float panelTop = (float)Field("PanelTop").GetValue(isle);

                using (var settled = RenderContentToBitmap(isle, targetW, targetH, now, tone))
                {
                    SetSpring(isle, "sh", 220f, targetH);
                    using (var opening = RenderContentToBitmap(isle, targetW, 220f, now, tone))
                    {
                        int y0 = (int)Math.Ceiling((gap + panelTop + 6) * s);
                        int y1 = (int)Math.Floor((gap + 210) * s);
                        var diff = DiffInRect(settled, opening, new Rectangle(0, y0, settled.Width, Math.Max(1, y1 - y0)), tone.Bg);
                        Require(diff.ForegroundA > 40, "Remind EmptyState must draw visible content in top band");
                        Require(diff.DiffPixels == 0, "Remind EmptyState shifted vertically during panel height open: diff=" + diff.DiffPixels);
                    }
                }

                // 2) Music page (Control 208 -> Music 340) must keep album/title stationary and ProgressRow out of upper zone
                int musicPage = (int)Field("PageMusic").GetValue(isle);
                Field("page").SetValue(isle, musicPage);
                Field("prevPage").SetValue(isle, musicPage);
                var cover = new Bitmap(48, 48);
                using (var cg = Graphics.FromImage(cover)) cg.Clear(Color.Coral);
                Field("mediaInfo").SetValue(isle, new MediaInfo
                {
                    Present = true,
                    Playing = true,
                    Title = "Lagu Uji Stabilitas Notch",
                    Artist = "Artis Uji",
                    Key = "test-music",
                    DurationMs = 180000,
                    PositionMs = 30000,
                    PositionAtUtc = now,
                    Cover = cover
                });
                Field("musicModeUtc").SetValue(isle, now.AddSeconds(-2));
                targetH = (float)Call(isle, "PageHeight", musicPage);
                SetSpring(isle, "sw", targetW, targetW);
                SetSpring(isle, "sh", targetH, targetH);
                Call(isle, "ResizeIslandCanvas");

                // Warm cover & palette caches so UtcNow-based cover crossfade is settled before capturing frames
                using (var _ = RenderContentToBitmap(isle, targetW, targetH, now, tone)) { }
                DateTime drawAt = now.AddSeconds(2);
                Field("switchedUtc").SetValue(isle, drawAt.AddSeconds(-2));
                Field("pageSwitchUtc").SetValue(isle, drawAt.AddSeconds(-2));
                Field("panelOpenedUtc").SetValue(isle, drawAt.AddSeconds(-2));
                Field("musicModeUtc").SetValue(isle, drawAt.AddSeconds(-2));
                Field("toneUtc").SetValue(isle, drawAt.AddSeconds(-2));
                Field("coverSwapUtc").SetValue(isle, drawAt.AddSeconds(-2));

                using (var settled = RenderContentToBitmap(isle, targetW, targetH, drawAt, tone))
                {
                    SetSpring(isle, "sh", 225f, targetH);
                    using (var mid = RenderContentToBitmap(isle, targetW, 225f, drawAt, tone))
                    {
                        int y0 = (int)Math.Ceiling((gap + panelTop + 4) * s);
                        int y1 = (int)Math.Floor((gap + 205) * s);
                        var diff = DiffInRect(settled, mid, new Rectangle(0, y0, settled.Width, Math.Max(1, y1 - y0)), tone.Bg);
                        Require(diff.ForegroundA > 100, "Music upper zone must render cover/title");
                        Require(diff.DiffPixels == 0, "Music upper zone / ProgressRow collided or drifted during height transition: diff=" + diff.DiffPixels + " bounds=" + diff.Box);
                    }
                }
                cover.Dispose();
            }
        }

        static void CheckSegmentHeightStability()
        {
            var tone = Tone.TactileDark();
            var now = DateTime.UtcNow;
            using (var isle = SetupIsland(1.25f))
            {
                int classPage = (int)Field("PageClass").GetValue(isle);
                Field("expanded").SetValue(isle, true);
                Field("current").SetValue(isle, View.Panel);
                Field("previous").SetValue(isle, View.Panel);
                Field("page").SetValue(isle, classPage);
                Field("prevPage").SetValue(isle, classPage);
                Field("switchedUtc").SetValue(isle, now.AddSeconds(-2));
                Field("pageSwitchUtc").SetValue(isle, now.AddSeconds(-2));
                Field("panelOpenedUtc").SetValue(isle, now.AddSeconds(-2));

                float targetW = ((SizeF)Call(isle, "ViewSize", View.Panel)).Width;
                float s = (float)Field("scale").GetValue(isle);
                float panelTop = (float)Field("PanelTop").GetValue(isle);
                float segTop = (float)Field("SegTop").GetValue(isle);
                float gap = (float)Field("topGap").GetValue(isle).GetType().GetField("Value").GetValue(Field("topGap").GetValue(isle));

                // Settled Tugas (seg 0) center Y of EmptyState
                Field("classSeg").SetValue(isle, 0);
                Field("prevSeg").SetValue(isle, 0);
                Field("segSwitchUtc").SetValue(isle, now.AddSeconds(-2));
                float h0 = (float)Call(isle, "PageHeight", classPage);
                SetSpring(isle, "sw", targetW, targetW);
                SetSpring(isle, "sh", h0, h0);
                Call(isle, "ResizeIslandCanvas");

                float restMidY;
                int subY0 = (int)Math.Ceiling((gap + panelTop + segTop + 8) * s);
                using (var settled0 = RenderContentToBitmap(isle, targetW, h0, now, tone))
                {
                    restMidY = ForegroundCentroidY(settled0, new Rectangle(0, subY0, settled0.Width, settled0.Height - subY0), tone.Bg);
                    Require(restMidY > subY0, "Tugas EmptyState should render inside segment region");
                }

                // Switch Tugas (0) -> Jadwal (2, taller): at t=0.008s outgoing Tugas is ~98% opaque while incoming Jadwal is ~3%
                Field("prevSeg").SetValue(isle, 0);
                Field("classSeg").SetValue(isle, 2);
                Field("segSwitchUtc").SetValue(isle, now.AddMilliseconds(-8));
                float h2 = (float)Call(isle, "PageHeight", classPage);
                SetSpring(isle, "sw", targetW, targetW);
                SetSpring(isle, "sh", h2, h2);
                Call(isle, "ResizeIslandCanvas");

                using (var switching = RenderContentToBitmap(isle, targetW, h2, now, tone))
                {
                    float outMidY = ForegroundCentroidY(switching, new Rectangle(0, subY0, switching.Width, switching.Height - subY0), tone.Bg);
                    Require(Math.Abs(outMidY - restMidY) <= 2.5f,
                        "Outgoing segment Tugas jumped vertically when switching to Jadwal: restY=" + restMidY + " vs switchY=" + outMidY);
                }
            }
        }

        static void CheckControlAndOriginSnapping()
        {
            var tone = Tone.TactileDark();
            var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
            foreach (float scale in new[] { 1.25f, 1.5f })
            {
                using (var isle = SetupIsland(scale))
                {
                    int ctlPage = (int)Field("PageControl").GetValue(isle);
                    Field("expanded").SetValue(isle, true);
                    Field("current").SetValue(isle, View.Panel);
                    Field("previous").SetValue(isle, View.Panel);
                    Field("page").SetValue(isle, ctlPage);
                    Field("prevPage").SetValue(isle, ctlPage);
                    Field("switchedUtc").SetValue(isle, now.AddSeconds(-2));
                    Field("pageSwitchUtc").SetValue(isle, now.AddSeconds(-2));
                    Field("panelOpenedUtc").SetValue(isle, now.AddSeconds(-2));

                    // Warm Wi-Fi sub mode (mode 2) height, then transition 2 -> 0
                    Field("controlMode").SetValue(isle, 2);
                    Field("prevControlMode").SetValue(isle, 2);
                    Field("devicesUtc").SetValue(isle, now.AddSeconds(-2));
                    Field("ctlWifiStatus").SetValue(isle, Wifi.ScanStatus.NoAdapter);
                    float targetW = ((SizeF)Call(isle, "ViewSize", View.Panel)).Width;
                    float h2 = (float)Call(isle, "PageHeight", ctlPage);
                    SetSpring(isle, "sw", targetW, targetW);
                    SetSpring(isle, "sh", h2, h2);
                    Call(isle, "ResizeIslandCanvas");
                    using (var w0 = RenderContentToBitmap(isle, targetW, h2, now, tone))
                    using (var w1 = RenderContentToBitmap(isle, targetW, h2, now, tone))
                    {
                        var wd = DiffInRect(w0, w1, new Rectangle(0, 0, w0.Width, w0.Height), tone.Bg);
                        Require(wd.DiffPixels == 0, "Immediate repeat of Control 2 differed at scale " + scale + ": diff=" + wd.DiffPixels + " box=" + wd.Box);
                    }
                    using (var settledWifi = RenderContentToBitmap(isle, targetW, h2, now, tone))
                    {
                        float gap = (float)Field("topGap").GetValue(isle).GetType().GetField("Value").GetValue(Field("topGap").GetValue(isle));
                        float panelTop = (float)Field("PanelTop").GetValue(isle);
                        int y0 = (int)Math.Ceiling((gap + panelTop + 4) * scale);
                        var content = new Rectangle(0, y0, settledWifi.Width, settledWifi.Height - y0);

                        // At t=0 the incoming grid is transparent, so the comparison measures only the outgoing Wi-Fi panel.
                        Field("prevControlMode").SetValue(isle, 2);
                        Field("controlMode").SetValue(isle, 0);
                        Field("devicesUtc").SetValue(isle, now);
                        float h0 = (float)Call(isle, "PageHeight", ctlPage);
                        SetSpring(isle, "sh", h0, h0);
                        using (var fading = RenderContentToBitmap(isle, targetW, h2, now, tone))
                        {
                            var diff = DiffInRect(settledWifi, fading, content, tone.Bg);
                            Require(diff.ForegroundA > 40, "Outgoing Wi-Fi panel must render visible content at scale " + scale);
                            Require(diff.DiffPixels == 0,
                                "Outgoing Wi-Fi panel changed on the first grid transition frame at scale " + scale + ": " + diff.Box);
                        }
                    }

                    // Verify Control mode 0->2 rise stops cleanly when Anim.Reduced is true
                    bool prevRed = Anim.Reduced;
                    Anim.Reduced = true;
                    try
                    {
                        Field("prevControlMode").SetValue(isle, 0);
                        Field("controlMode").SetValue(isle, 2);
                        Field("devicesUtc").SetValue(isle, now.AddMilliseconds(-60));
                        float h2Again = (float)Call(isle, "PageHeight", ctlPage);
                        SetSpring(isle, "sh", h2Again, h2Again);
                        using (var restBefore = RenderContentToBitmap(isle, targetW, h2Again, now, tone))
                        {
                            Field("devicesUtc").SetValue(isle, now.AddMilliseconds(-60));
                            using (var redFrame = RenderContentToBitmap(isle, targetW, h2Again, now, tone))
                            {
                                Field("devicesUtc").SetValue(isle, now.AddSeconds(-2));
                                using (var restAfter = RenderContentToBitmap(isle, targetW, h2Again, now, tone))
                                {
                                    var d12 = DiffInRect(restBefore, redFrame, new Rectangle(0, 0, restBefore.Width, restBefore.Height), tone.Bg);
                                    var d23 = DiffInRect(redFrame, restAfter, new Rectangle(0, 0, redFrame.Width, redFrame.Height), tone.Bg);
                                    var d13 = DiffInRect(restBefore, restAfter, new Rectangle(0, 0, restBefore.Width, restBefore.Height), tone.Bg);
                                    Require(d13.DiffPixels == 0, "Back-to-back settled Control frames differed at scale " + scale + ": d12=" + d12.DiffPixels + "(" + d12.Box + ") d23=" + d23.DiffPixels + "(" + d23.Box + ") d13=" + d13.DiffPixels);
                                    Require(d12.DiffPixels == 0, "Anim.Reduced must skip rise/fade on Control mode switch at scale " + scale + ": diff=" + d12.DiffPixels + " box=" + d12.Box);
                                }
                            }
                        }
                    }
                    finally { Anim.Reduced = prevRed; }
                }
            }
        }

        static void CheckCompactHoverKinAndToast()
        {
            var tone = Tone.TactileDark();
            var now = DateTime.UtcNow;
            using (var isle = SetupIsland(1.25f))
            {
                float s = (float)Field("scale").GetValue(isle);
                var cover = new Bitmap(40, 40);
                using (var cg = Graphics.FromImage(cover)) cg.Clear(Color.DeepSkyBlue);
                Field("mediaInfo").SetValue(isle, new MediaInfo
                {
                    Present = true,
                    Playing = true,
                    Title = "Judul Lagu Uji Stabilitas Notch Yang Panjang Sekali",
                    Artist = "Artis Pengujian",
                    Key = "media-kin",
                    DurationMs = 180000,
                    PositionMs = 30000,
                    PositionAtUtc = now,
                    Cover = cover
                });

                // 1) Compact Media hover swell: interior title pixels must move 0 px
                Field("expanded").SetValue(isle, false);
                Field("current").SetValue(isle, View.Media);
                Field("previous").SetValue(isle, View.Media);
                Field("switchedUtc").SetValue(isle, now.AddSeconds(-2));
                var mediaSz = (SizeF)Call(isle, "ViewSize", View.Media);
                SetSpring(isle, "sw", mediaSz.Width, mediaSz.Width);
                SetSpring(isle, "sh", mediaSz.Height, mediaSz.Height);
                Call(isle, "ResizeIslandCanvas");

                using (var _ = RenderContentToBitmap(isle, mediaSz.Width, mediaSz.Height, now, tone)) { }
                DateTime mediaAt = DateTime.UtcNow.AddSeconds(2);
                Field("switchedUtc").SetValue(isle, mediaAt.AddSeconds(-2));
                Field("toneUtc").SetValue(isle, mediaAt.AddSeconds(-2));
                Field("coverSwapUtc").SetValue(isle, mediaAt.AddSeconds(-2));

                float gap = (float)Field("topGap").GetValue(isle).GetType().GetField("Value").GetValue(Field("topGap").GetValue(isle));
                using (var baseMedia = RenderContentToBitmap(isle, mediaSz.Width, mediaSz.Height, mediaAt, tone))
                {
                    Field("pointerInside").SetValue(isle, true);
                    SetSpring(isle, "sw", mediaSz.Width + 4f, mediaSz.Width + 8f);
                    SetSpring(isle, "sh", mediaSz.Height + 1f, mediaSz.Height + 2f);
                    using (var swelledMedia = RenderContentToBitmap(isle, mediaSz.Width + 4f, mediaSz.Height + 1f, mediaAt, tone))
                    {
                        int pad = (int)Math.Ceiling(26 * s);
                        int y0 = (int)Math.Ceiling((gap + 5) * s);
                        int hBand = (int)Math.Floor((mediaSz.Height - 10) * s);
                        var inner = new Rectangle(baseMedia.Width / 2 - (int)(mediaSz.Width * s / 2) + pad, y0, (int)(mediaSz.Width * s) - 2 * pad, hBand);
                        var diff = DiffInRect(baseMedia, swelledMedia, inner, tone.Bg);
                        Require(diff.ForegroundA > 40, "Media compact title must render visible text");
                        Require(diff.DiffPixels == 0, "Compact Media text jittered/shifted on hover swell: diff=" + diff.DiffPixels + " box=" + diff.Box);
                    }
                    Field("pointerInside").SetValue(isle, false);
                }

                // 2) Media -> Lyric (Kin) width expansion: interior lyric pixels must stay anchored & not re-truncate
                var lyrics = new Lyrics
                {
                    Key = "media-kin",
                    State = LyricState.Synced,
                    Lines = new List<LyricLine>
                    {
                        new LyricLine { AtMs = 0, Text = "Baris lirik uji coba yang panjang supaya terlihat di tengah notch" }
                    }
                };
                DateTime lyricAt = DateTime.UtcNow;
                Field("lyrics").SetValue(isle, lyrics);
                Field("lyricIndex").SetValue(isle, 0);
                Field("lyricPrev").SetValue(isle, -1);
                Field("lyricSwitchUtc").SetValue(isle, lyricAt.AddSeconds(-2));
                Field("previous").SetValue(isle, View.Media);
                Field("current").SetValue(isle, View.Lyric);
                Field("switchedUtc").SetValue(isle, lyricAt.AddSeconds(-1));
                var lyricSz = (SizeF)Call(isle, "ViewSize", View.Lyric);
                SetSpring(isle, "sw", lyricSz.Width, lyricSz.Width);
                SetSpring(isle, "sh", lyricSz.Height, lyricSz.Height);
                Call(isle, "ResizeIslandCanvas");

                using (var settledLyric = RenderContentToBitmap(isle, lyricSz.Width, lyricSz.Height, lyricAt, tone))
                {
                    float nearW = (float)Math.Ceiling(lyricSz.Width * 0.965f);
                    SetSpring(isle, "sw", nearW, lyricSz.Width);
                    using (var expandingNear = RenderContentToBitmap(isle, nearW, lyricSz.Height, lyricAt, tone))
                    {
                        int halfSpan = (int)(90 * s);
                        int y0 = (int)Math.Ceiling((gap + 6) * s);
                        int hBand = (int)Math.Floor((lyricSz.Height - 12) * s);
                        var inner = new Rectangle(settledLyric.Width / 2 - halfSpan, y0, halfSpan * 2, hBand);
                        var diff = DiffInRect(settledLyric, expandingNear, inner, tone.Bg);
                        Require(diff.ForegroundA > 30, "Lyric view must render visible lyric pixels");
                        Require(diff.DiffPixels == 0, "Media->Lyric text shifted or re-truncated mid-growth: diff=" + diff.DiffPixels + " box=" + diff.Box);
                    }

                    // Earlier mid-growth (84% width): bounding box of lit glyphs must remain identical (no sideways slide)
                    float midLyricW = Math.Max(290f, lyricSz.Width * 0.84f);
                    SetSpring(isle, "sw", midLyricW, lyricSz.Width);
                    using (var expandingMid = RenderContentToBitmap(isle, midLyricW, lyricSz.Height, lyricAt, tone))
                    {
                        int halfSpan = (int)(90 * s);
                        int y0 = (int)Math.Ceiling((gap + 6) * s);
                        int hBand = (int)Math.Floor((lyricSz.Height - 12) * s);
                        var inner = new Rectangle(settledLyric.Width / 2 - halfSpan, y0, halfSpan * 2, hBand);
                        var boxSettled = ForegroundBox(settledLyric, inner, tone.Bg, 25);
                        var boxMid = ForegroundBox(expandingMid, inner, tone.Bg, 15);
                        Require(!boxSettled.IsEmpty && !boxMid.IsEmpty, "Expected visible lyric glyphs during mid-expansion");
                        Require(Math.Abs(boxSettled.Left - boxMid.Left) <= 1 && Math.Abs(boxSettled.Right - boxMid.Right) <= 1 && Math.Abs(boxSettled.Top - boxMid.Top) <= 1 && Math.Abs(boxSettled.Bottom - boxMid.Bottom) <= 1,
                            "Media->Lyric glyph bounds shifted mid-growth: settled=" + boxSettled + " vs mid=" + boxMid);
                    }
                }

                // 3) Idle -> Notif toast expansion: interior title/body must stay anchored while toast widens
                DateTime notifAt = DateTime.UtcNow;
                var notif = new NotifItem
                {
                    Id = 1,
                    AppName = "Deskmate",
                    Title = "Notifikasi Uji",
                    Body = "Teks isi tidak boleh berubah potongan atau bergeser saat notch terbuka lebar",
                    Time = notifAt
                };
                var tObj = new Toast
                {
                    View = View.Notif,
                    Data = notif,
                    ShownUtc = notifAt.AddSeconds(-0.45),
                    Priority = 1
                };
                Field("toast").SetValue(isle, tObj);
                Field("previous").SetValue(isle, View.Idle);
                Field("current").SetValue(isle, View.Notif);
                Field("switchedUtc").SetValue(isle, notifAt.AddSeconds(-0.45));

                var notifSz = (SizeF)Call(isle, "ViewSize", View.Notif);
                SetSpring(isle, "sw", notifSz.Width, notifSz.Width);
                SetSpring(isle, "sh", notifSz.Height, notifSz.Height);
                Call(isle, "ResizeIslandCanvas");

                using (var settledNotif = RenderContentToBitmap(isle, notifSz.Width, notifSz.Height, notifAt, tone))
                {
                    float nearW = (float)Math.Ceiling(notifSz.Width * 0.965f);
                    SetSpring(isle, "sw", nearW, notifSz.Width);
                    SetSpring(isle, "sh", notifSz.Height - 2f, notifSz.Height);
                    using (var openingNear = RenderContentToBitmap(isle, nearW, notifSz.Height - 2f, notifAt, tone))
                    {
                        int halfSpan = (int)((nearW * 0.5f - 28f) * s);
                        int y0 = (int)Math.Ceiling((gap + 12) * s);
                        int hBand = (int)Math.Floor((notifSz.Height - 28) * s);
                        var inner = new Rectangle(settledNotif.Width / 2 - halfSpan, y0, halfSpan * 2, hBand);
                        var diff = DiffInRect(settledNotif, openingNear, inner, tone.Bg);
                        Require(diff.ForegroundA > 60, "Notif toast must render visible body pixels");
                        Require(diff.DiffPixels == 0, "Idle->Notif toast text shifted/re-truncated mid-growth: diff=" + diff.DiffPixels + " box=" + diff.Box);
                    }
                }
                cover.Dispose();
            }
        }

        static void CheckConvertHoverTextStability()
        {
            var tone = Tone.TactileDark();
            var now = DateTime.UtcNow;
            using (var isle = SetupIsland(1.25f))
            {
                int convPage = (int)Field("PageConvert").GetValue(isle);
                Field("expanded").SetValue(isle, true);
                Field("current").SetValue(isle, View.Panel);
                Field("previous").SetValue(isle, View.Panel);
                Field("page").SetValue(isle, convPage);
                Field("prevPage").SetValue(isle, convPage);
                Field("switchedUtc").SetValue(isle, now.AddSeconds(-2));
                Field("pageSwitchUtc").SetValue(isle, now.AddSeconds(-2));
                Field("panelOpenedUtc").SetValue(isle, now.AddSeconds(-2));

                var convHist = (System.Collections.IList)Field("convHistory").GetValue(isle);
                var doneType = typeof(Island).GetNestedType("ConvDone", Any);
                var d = Activator.CreateInstance(doneType);
                doneType.GetField("Item").SetValue(d, new ShelfItem
                {
                    Id = 99,
                    Name = "Dokumen_Laporan_Akhir_Keuangan_Tahunan_Deskmate_2026_Sangat_Panjang.pdf",
                    AddedUtc = now
                });
                doneType.GetField("From").SetValue(d, "DOCX");
                doneType.GetField("To").SetValue(d, "PDF");
                doneType.GetField("Utc").SetValue(d, now.AddMinutes(-2));
                convHist.Add(d);

                float targetW = ((SizeF)Call(isle, "ViewSize", View.Panel)).Width;
                float targetH = (float)Call(isle, "PageHeight", convPage);
                float s = (float)Field("scale").GetValue(isle);
                float gap = (float)Field("topGap").GetValue(isle).GetType().GetField("Value").GetValue(Field("topGap").GetValue(isle));
                float panelTop = (float)Field("PanelTop").GetValue(isle);
                SetSpring(isle, "sw", targetW, targetW);
                SetSpring(isle, "sh", targetH, targetH);
                Call(isle, "ResizeIslandCanvas");

                using (var idleRow = RenderContentToBitmap(isle, targetW, targetH, now, tone))
                {
                    Field("hoverId").SetValue(isle, "convh99");
                    using (var hoveredRow = RenderContentToBitmap(isle, targetW, targetH, now, tone))
                    {
                        // Check filename text column well inside reserved tr (= row.Right - 44), skipping hover plate pixels by filtering text luminance
                        int left = idleRow.Width / 2 - (int)((targetW * 0.5f - 68) * s);
                        int right = idleRow.Width / 2 + (int)((targetW * 0.5f - 60) * s);
                        int y0 = (int)Math.Ceiling((gap + panelTop + 8) * s);
                        int y1 = Math.Min(idleRow.Height - 4, (int)Math.Floor((gap + panelTop + 62) * s));
                        int brightDiff = DiffBrightTextInRect(idleRow, hoveredRow, new Rectangle(left, y0, right - left, y1 - y0));
                        Require(brightDiff == 0, "Convert row filename re-truncated or jumped on hover: diff=" + brightDiff);
                    }
                }
            }
        }

        static void CheckWifiHoverTextStability()
        {
            var tone = Tone.TactileDark();
            var now = DateTime.UtcNow;
            using (var isle = SetupIsland(1.25f))
            {
                int ctlPage = (int)Field("PageControl").GetValue(isle);
                Field("expanded").SetValue(isle, true);
                Field("current").SetValue(isle, View.Panel);
                Field("previous").SetValue(isle, View.Panel);
                Field("page").SetValue(isle, ctlPage);
                Field("prevPage").SetValue(isle, ctlPage);
                Field("controlMode").SetValue(isle, 2);
                Field("prevControlMode").SetValue(isle, 2);
                Field("switchedUtc").SetValue(isle, now.AddSeconds(-2));
                Field("pageSwitchUtc").SetValue(isle, now.AddSeconds(-2));
                Field("panelOpenedUtc").SetValue(isle, now.AddSeconds(-2));
                Field("devicesUtc").SetValue(isle, now.AddSeconds(-2));

                var radios = Field("radios").GetValue(isle);
                radios.GetType().GetField("HasWifi", Any).SetValue(radios, true);
                radios.GetType().GetField("WifiOn", Any).SetValue(radios, true);
                Field("ctlWifiStatus").SetValue(isle, Wifi.ScanStatus.Ok);
                var wifiList = (List<Wifi.Net>)Field("ctlWifiNets").GetValue(isle);
                wifiList.Add(new Wifi.Net
                {
                    Ssid = "Jaringan_Kantor_Deskmate_Super_Panjang_5GHz_Enterprise_Room",
                    Signal = 82,
                    Secured = true,
                    Connected = false,
                    Known = true
                });

                float targetW = ((SizeF)Call(isle, "ViewSize", View.Panel)).Width;
                float targetH = (float)Call(isle, "PageHeight", ctlPage);
                float s = (float)Field("scale").GetValue(isle);
                float gap = (float)Field("topGap").GetValue(isle).GetType().GetField("Value").GetValue(Field("topGap").GetValue(isle));
                float panelTop = (float)Field("PanelTop").GetValue(isle);
                SetSpring(isle, "sw", targetW, targetW);
                SetSpring(isle, "sh", targetH, targetH);
                Call(isle, "ResizeIslandCanvas");

                using (var idleRow = RenderContentToBitmap(isle, targetW, targetH, now, tone))
                {
                    Field("hoverId").SetValue(isle, "ctlW0");
                    using (var hoveredRow = RenderContentToBitmap(isle, targetW, targetH, now, tone))
                    {
                        int left = idleRow.Width / 2 - (int)((targetW * 0.5f - 68) * s);
                        int right = idleRow.Width / 2 + (int)((targetW * 0.5f - 150) * s);
                        int y0 = (int)Math.Ceiling((gap + panelTop + 42) * s);
                        int y1 = Math.Min(idleRow.Height - 4, (int)Math.Floor((gap + panelTop + 102) * s));
                        var bIdle = ForegroundBox(idleRow, new Rectangle(left, y0, right - left, y1 - y0), tone.Bg, 195);
                        var bHot = ForegroundBox(hoveredRow, new Rectangle(left, y0, right - left, y1 - y0), tone.Bg, 195);
                        Require(!bIdle.IsEmpty && !bHot.IsEmpty, "Expected Wi-Fi SSID glyphs in text band");
                        Require(Math.Abs(bIdle.Left - bHot.Left) <= 1 && Math.Abs(bIdle.Right - bHot.Right) <= 1 && Math.Abs(bIdle.Top - bHot.Top) <= 1 && Math.Abs(bIdle.Bottom - bHot.Bottom) <= 1,
                            "Wi-Fi SSID bounds shifted or re-truncated on hover: idle=" + bIdle + " hot=" + bHot);
                        // Also verify 100%-opaque glyph stem pixels (>= 230, unaffected by FillHover background blend) are identical
                        int coreDiff = DiffCoreBright(idleRow, hoveredRow, new Rectangle(left, y0, right - left, y1 - y0), 230);
                        Require(coreDiff == 0, "Wi-Fi SSID core glyph pixels changed on hover: diff=" + coreDiff);
                    }
                }
            }
        }

        static void CheckCompactPressAndSideHover()
        {
            var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            var tone = Ink.Base;

            // 1. Compact pill mouse press (shellDown) must keep text & baseline pinned instead of shrinking layout (w, h)
            var isle = SetupIsland(1.25f);
            Field("current").SetValue(isle, View.Media);
            Field("previous").SetValue(isle, View.Media);
            Field("switchedUtc").SetValue(isle, now.AddSeconds(-1.0));
            Field("mediaInfo").SetValue(isle, new MediaInfo
            {
                Present = true,
                Playing = true,
                Key = "press-1",
                Title = "Midnight Reverie Extended Symphony Version Live At The Conservatory",
                Artist = "Philharmonic Orchestra",
                DurationMs = 180000,
                PositionMs = 45000,
                PositionAtUtc = now
            });
            var rest = (SizeF)Call(isle, "ViewSize", View.Media);
            Field("pointerInside").SetValue(isle, true);
            Field("hoverId").SetValue(isle, "media");
            Field("shellDown").SetValue(isle, false);
            var hoverSz = (SizeF)Call(isle, "Lifted", rest);
            Require(hoverSz.Width > rest.Width && hoverSz.Height > rest.Height, "Expected Swells() active during hover");
            SetSpring(isle, "sw", hoverSz.Width, hoverSz.Width);
            SetSpring(isle, "sh", hoverSz.Height, hoverSz.Height);

            using (var hovered = RenderContentToBitmap(isle, hoverSz.Width, hoverSz.Height, now, tone))
            {
                Field("shellDown").SetValue(isle, true);
                var downSz = (SizeF)Call(isle, "Lifted", rest);
                Require(downSz.Width < rest.Width && downSz.Height < rest.Height, "Expected Lifted squish on shellDown");
                SetSpring(isle, "sw", downSz.Width, downSz.Width);
                SetSpring(isle, "sh", downSz.Height, downSz.Height);
                using (var pressed = RenderContentToBitmap(isle, downSz.Width, downSz.Height, now, tone))
                {
                    float s = (float)Field("scale").GetValue(isle);
                    int cyPx = (int)Math.Round(hovered.Width / 2f);
                    var textStrip = new Rectangle(cyPx - (int)(130 * s), (int)(8 * s), (int)(260 * s), (int)(22 * s));
                    int diff = DiffCoreBright(hovered, pressed, textStrip, 175);
                    Require(diff <= 4,
                        "Compact Media mouse-press (shellDown) shifted/re-truncated text (" + diff + " core bright px diffs)");
                }
            }

            // 2. Upright side Media pill hover/press must not shift vertical centroid or resize inner layout
            foreach (int place in new[] { 3, 4 })
            {
                var sideIsle = SetupIsland(1.25f);
                Call(sideIsle, "SetPlace", place);
                Field("current").SetValue(sideIsle, View.Media);
                Field("previous").SetValue(sideIsle, View.Media);
                Field("switchedUtc").SetValue(sideIsle, now.AddSeconds(-1.0));
                Field("mediaInfo").SetValue(sideIsle, new MediaInfo
                {
                    Present = true,
                    Playing = true,
                    Key = "side-1",
                    Title = "Side Capsule",
                    Artist = "Artist",
                    DurationMs = 120000,
                    PositionMs = 30000,
                    PositionAtUtc = now
                });
                var sideRest = (SizeF)Call(sideIsle, "ViewSize", View.Media);
                SetSpring(sideIsle, "sw", sideRest.Width, sideRest.Width);
                SetSpring(sideIsle, "sh", sideRest.Height, sideRest.Height);

                using (var baseSide = RenderContentToBitmap(sideIsle, sideRest.Width, sideRest.Height, now, tone))
                {
                    Field("pointerInside").SetValue(sideIsle, true);
                    Field("hoverId").SetValue(sideIsle, "media");
                    var sideLifted = (SizeF)Call(sideIsle, "Lifted", sideRest);
                    Require(sideLifted.Height > sideRest.Height, "Expected Side Media to swell on hover");
                    SetSpring(sideIsle, "sw", sideLifted.Width, sideLifted.Width);
                    SetSpring(sideIsle, "sh", sideLifted.Height, sideLifted.Height);
                    using (var hovSide = RenderContentToBitmap(sideIsle, sideLifted.Width, sideLifted.Height, now, tone))
                    {
                        // Bottom progress bar (at h - 14) must stay at fixed resting height inside the shell rather than jumping +8 px down
                        var r = new Rectangle(0, 0, baseSide.Width, baseSide.Height);
                        float cyA = ForegroundCentroidY(baseSide, r, tone.Bg);
                        float cyB = ForegroundCentroidY(hovSide, new Rectangle(0, 0, hovSide.Width, hovSide.Height), tone.Bg);
                        Require(cyA > 0 && cyB > 0, "Expected visible content in Side Media pill");
                        float expectedDeltaY = ((sideLifted.Height - sideRest.Height) / 2f) * (float)Field("scale").GetValue(sideIsle);
                        float actualDeltaY = cyB - cyA;
                        Require(Math.Abs(actualDeltaY - expectedDeltaY) <= 0.75f,
                            "Side Media hover stretched/shifted internal layout vertically at place=" + place + " (deltaY=" + actualDeltaY.ToString("0.00") + " vs expected centered " + expectedDeltaY.ToString("0.00") + ")");
                    }
                }
            }
        }

        static void CheckControlUncachedWarmUpAndRise()
        {
            var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            var tone = Ink.Base;

            // 1. ControlModeHeight(2) must be accurate without prior mode-2 render, and unaffected by DrawControlPage height (WarmUp)
            var isle = SetupIsland(1.25f);
            var radios = (RadioService)Field("radios").GetValue(isle);
            radios.HasWifi = true;
            radios.WifiOn = true;
            var wifiList = (List<Wifi.Net>)Field("ctlWifiNets").GetValue(isle);
            wifiList.Clear();
            for (int i = 0; i < 4; i++) wifiList.Add(new Wifi.Net { Ssid = "CorpNet-" + i, Signal = 80, Secured = true });
            Field("ctlWifiStatus").SetValue(isle, Wifi.ScanStatus.Ok);
            // Switch from unrendered controlMode=2 to controlMode=0 WITHOUT calling ControlModeHeight(2) first
            Field("controlMode").SetValue(isle, 2);
            float expectedMode2H = (float)Call(isle, "ControlHeight");
            //Wait: don't populate cache! Compute expected height independently via formula or use ControlSubRows(2) equivalent:
            // Reset fresh island so controlModeHeights[2] == 0!
            isle = SetupIsland(1.25f);
            radios = (RadioService)Field("radios").GetValue(isle);
            radios.HasWifi = true;
            radios.WifiOn = true;
            wifiList = (List<Wifi.Net>)Field("ctlWifiNets").GetValue(isle);
            for (int i = 0; i < 4; i++) wifiList.Add(new Wifi.Net { Ssid = "CorpNet-" + i, Signal = 80, Secured = true });
            Field("ctlWifiStatus").SetValue(isle, Wifi.ScanStatus.Ok);
            Field("controlMode").SetValue(isle, 2);
            Call(isle, "SwitchControlMode", 0);
            float unrenderedPrevH = (float)Call(isle, "ControlModeHeight", 2);
            Require(unrenderedPrevH > 260f,
                "ControlModeHeight(2) returned fallback 240/zero rows before mode 2 was rendered (" + unrenderedPrevH + ")");

            // WarmUp simulation: drawing ControlPage at arbitrary panel height 340 while controlMode == 2 must not poison ControlHeight()
            Field("controlMode").SetValue(isle, 2);
            Field("current").SetValue(isle, View.Panel);
            Field("page").SetValue(isle, 6);
            Field("prevPage").SetValue(isle, 6);
            Field("devicesUtc").SetValue(isle, now.AddSeconds(-1.0));
            using (var _ = RenderContentToBitmap(isle, 560f, 340f, now, tone)) { }
            float afterArbitraryDrawH = (float)Call(isle, "ControlHeight");
            Require(Math.Abs(expectedMode2H - afterArbitraryDrawH) < 0.01f,
                "ControlHeight poisoned by prior off-size DrawControlPage (" + expectedMode2H + " vs " + afterArbitraryDrawH + ")");

            // 2. Rising Wi-Fi sub-page must translate header & centered notice rigidly (not squeeze listH by rise)
            var riseIsle = SetupIsland(1.25f);
            Field("current").SetValue(riseIsle, View.Panel);
            Field("previous").SetValue(riseIsle, View.Panel);
            Field("switchedUtc").SetValue(riseIsle, now.AddSeconds(-1.0));
            Field("panelOpenedUtc").SetValue(riseIsle, now.AddSeconds(-1.0));
            Field("page").SetValue(riseIsle, 6);
            Field("prevPage").SetValue(riseIsle, 6);
            Field("pageSwitchUtc").SetValue(riseIsle, now.AddSeconds(-1.0));
            Field("prevControlMode").SetValue(riseIsle, 2);
            Field("controlMode").SetValue(riseIsle, 2);
            Field("ctlWifiStatus").SetValue(riseIsle, Wifi.ScanStatus.NoAdapter);
            Call(riseIsle, "GrowCanvas");
            float h2 = (float)Call(riseIsle, "ControlHeight");
            SetSpring(riseIsle, "sw", 560f, 560f);
            SetSpring(riseIsle, "sh", h2, h2);

            float s = (float)Field("scale").GetValue(riseIsle);
            Field("devicesUtc").SetValue(riseIsle, now.AddSeconds(-0.04));
            using (var rising = RenderContentToBitmap(riseIsle, 560f, h2, now, tone))
            {
                Field("devicesUtc").SetValue(riseIsle, now.AddSeconds(-1.0));
                using (var settled = RenderContentToBitmap(riseIsle, 560f, h2, now, tone))
                {
                    float cxPx = rising.Width / 2f;
                    float sx = cxPx - 280f * s;
                    float sy = ((RectangleF)Field("shell").GetValue(riseIsle)).Y * s;
                    var headRect = new Rectangle((int)(sx + 105 * s), (int)(sy + 58 * s), (int)(160 * s), (int)(40 * s));
                    var noticeRect = new Rectangle((int)(cxPx - 180 * s), (int)(sy + 175 * s), (int)(360 * s), (int)(45 * s));
                    float hA = BrightTextCentroidY(rising, headRect, 75);
                    float hB = BrightTextCentroidY(settled, headRect, 75);
                    float nA = BrightTextCentroidY(rising, noticeRect, 75);
                    float nB = BrightTextCentroidY(settled, noticeRect, 75);
                    Require(hA > 0 && hB > 0 && nA > 0 && nB > 0,
                        "Expected Wi-Fi header and notice glyphs (hA=" + hA + " hB=" + hB + " nA=" + nA + " nB=" + nB + ")");
                    Require(hA - hB > 3.0f, "Expected header to rise from offset position (" + (hA - hB).ToString("0.00") + ")");
                    float gapDrift = Math.Abs((nA - hA) - (nB - hB));
                    Require(gapDrift <= 1.0f,
                        "Control sub-page squeezed notice during rise (hA=" + hA.ToString("0.00") + " hB=" + hB.ToString("0.00") + " nA=" + nA.ToString("0.00") + " nB=" + nB.ToString("0.00") + " gap rising=" + (nA - hA).ToString("0.00") + " vs settled=" + (nB - hB).ToString("0.00") + ")");
                }
            }
        }

        static void CheckPlacementTopCornersOpening()
        {
            var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            var tone = Ink.Base;

            foreach (int place in new[] { 1, 2 })
            {
                var isle = SetupIsland(1.25f);
                Call(isle, "SetPlace", place);
                var notif = new NotifItem
                {
                    Id = 77,
                    AppName = "Slack",
                    Title = "Quarterly Architecture Review Starts Soon",
                    Body = "Conference Room B with platform engineering leads",
                    Time = now
                };
                var toast = new Toast
                {
                    View = View.Notif,
                    Priority = 2,
                    Interactive = true,
                    ShownUtc = now.AddSeconds(-0.35),
                    Data = notif
                };
                Field("toast").SetValue(isle, toast);
                Field("current").SetValue(isle, View.Notif);
                Field("previous").SetValue(isle, View.Idle);
                Field("switchedUtc").SetValue(isle, now.AddSeconds(-0.35));

                var sz = (SizeF)Call(isle, "ViewSize", View.Notif);
                SetSpring(isle, "sw", sz.Width, sz.Width);
                SetSpring(isle, "sh", sz.Height, sz.Height);

                using (var settled = RenderContentToBitmap(isle, sz.Width, sz.Height, now, tone))
                {
                    float midW = (float)Math.Round(sz.Width * 0.90f);
                    SetSpring(isle, "sw", midW, sz.Width);
                    using (var opening = RenderContentToBitmap(isle, midW, sz.Height, now, tone))
                    {
                        float s = (float)Field("scale").GetValue(isle);
                        int shift = (int)Math.Round(((sz.Width - midW) / 2f) * s);
                        // In PlaceTopLeft (1), left anchor stays steady when CanvasLeft aligns left edge; in RenderContentToBitmap shell is centered in pxW
                        // Verify foreground text still appears unclipped in central core and zero vertical centroid drift
                        var fullA = new Rectangle(0, 0, settled.Width, settled.Height);
                        var fullB = new Rectangle(0, 0, opening.Width, opening.Height);
                        float cyA = ForegroundCentroidY(settled, fullA, tone.Bg);
                        float cyB = ForegroundCentroidY(opening, fullB, tone.Bg);
                        Require(cyA > 0 && cyB > 0 && Math.Abs(cyA - cyB) <= 1.0f,
                            "Top corner (" + place + ") Notif opening shifted vertical centroid (" + cyA.ToString("0.00") + " vs " + cyB.ToString("0.00") + ", shift=" + shift + ")");
                    }
                }
            }
        }

        static void CheckLyricsScrollSnapping()
        {
            var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            var tone = Ink.Base;

            // Plain lyrics scroll tail (1.60f == 2.00 px vs 1.85f == 2.3125 px at 1.25x) must snap cleanly to 2 device px
            var isle = SetupIsland(1.25f);
            Field("current").SetValue(isle, View.Panel);
            Field("previous").SetValue(isle, View.Panel);
            Field("switchedUtc").SetValue(isle, now.AddSeconds(-1.0));
            Field("panelOpenedUtc").SetValue(isle, now.AddSeconds(-1.0));
            Field("page").SetValue(isle, 1);
            Field("prevPage").SetValue(isle, 1);
            Field("pageSwitchUtc").SetValue(isle, now.AddSeconds(-1.0));
            Call(isle, "GrowCanvas");
            var settings = (Settings)Field("settings").GetValue(isle);
            settings.Set("music.view", "lyrics");
            Field("mediaInfo").SetValue(isle, new MediaInfo
            {
                Present = true,
                Playing = false,
                Key = "plain-snap",
                Title = "Afternoon Tea",
                Artist = "Quartet"
            });
            Field("lyrics").SetValue(isle, new Lyrics
            {
                Key = "plain-snap",
                State = LyricState.Plain,
                Lines = new List<LyricLine>
                {
                    new LyricLine { AtMs = 0, Text = "Silent shadows drift across the quiet morning window" },
                    new LyricLine { AtMs = 3000, Text = "Sunlight traces patterns on the warm wooden desk" }
                }
            });
            Field("plainKey").SetValue(isle, "plain-snap");
            SetSpring(isle, "sw", 560f, 560f);
            SetSpring(isle, "sh", 340f, 340f);
            float s = (float)Field("scale").GetValue(isle);
            SetSpring(isle, "plainScroll", 1.60f, 1.60f);
            using (var snapA = RenderContentToBitmap(isle, 560f, 340f, now, tone))
            {
                float sx = snapA.Width / 2f - 280f * s;
                float sy = ((RectangleF)Field("shell").GetValue(isle)).Y * s;
                var area = new Rectangle((int)(sx + 160 * s), (int)(sy + 135 * s), (int)(360 * s), (int)(110 * s));
                SetSpring(isle, "plainScroll", 1.85f, 1.60f);
                using (var snapB = RenderContentToBitmap(isle, 560f, 340f, now, tone))
                {
                    var diff = DiffInRect(snapA, snapB, area, tone.Bg);
                    Require(diff.ForegroundA > 150, "Expected visible plain lyric text in area");
                    Require(diff.DiffPixels == 0,
                        "Plain lyrics scroll failed SnapPx snapping at 1.25x DPI (" + diff.DiffPixels + " pixel diffs across 2.00 vs 2.3125 dev px)");
                }

                // Synced teleprompter scroll tail at 1.25x
                Field("lyrics").SetValue(isle, new Lyrics
                {
                    Key = "sync-snap",
                    State = LyricState.Synced,
                    Lines = new List<LyricLine>
                    {
                        new LyricLine { AtMs = 0, Text = "First line ringing steadily at baseline" },
                        new LyricLine { AtMs = 4000, Text = "Second line drifting softly across glass" }
                    }
                });
                Field("mediaInfo").SetValue(isle, new MediaInfo
                {
                    Present = true,
                    Playing = false,
                    Key = "sync-snap",
                    Title = "Afternoon Tea",
                    Artist = "Quartet",
                    DurationMs = 120000,
                    PositionMs = 500,
                    PositionAtUtc = now
                });
                Field("lyricSwitchUtc").SetValue(isle, now.AddSeconds(-1.0));
                SetSpring(isle, "lyricScroll", 1.60f, 1.60f);
                using (var syncA = RenderContentToBitmap(isle, 560f, 340f, now, tone))
                {
                    SetSpring(isle, "lyricScroll", 1.85f, 1.60f);
                    using (var syncB = RenderContentToBitmap(isle, 560f, 340f, now, tone))
                    {
                        var diff = DiffInRect(syncA, syncB, area, tone.Bg);
                        Require(diff.ForegroundA > 100, "Expected visible synced lyric text in area");
                        Require(diff.DiffPixels == 0,
                            "Synced teleprompter scroll failed SnapPx snapping at 1.25x DPI (" + diff.DiffPixels + " pixel diffs across 2.00 vs 2.3125 dev px)");
                    }
                }
            }
        }

        static void CheckVoiceRowHoverTextStability()
        {
            var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            var tone = Ink.Base;
            var isle = SetupIsland(1.25f);
            Field("current").SetValue(isle, View.Panel);
            Field("previous").SetValue(isle, View.Panel);
            Field("switchedUtc").SetValue(isle, now.AddSeconds(-1.0));
            Field("panelOpenedUtc").SetValue(isle, now.AddSeconds(-1.0));
            Field("page").SetValue(isle, 10);
            Field("prevPage").SetValue(isle, 10);
            Field("pageSwitchUtc").SetValue(isle, now.AddSeconds(-1.0));
            Call(isle, "GrowCanvas");

            var log = (List<VoiceEntry>)Field("voiceLog").GetValue(isle);
            log.Clear();
            log.Add(new VoiceEntry
            {
                Kind = "suruh",
                Text = "Jadwalkan rapat koordinasi desain dan arsitektur produk untuk rilis pekan depan",
                Detail = "Menambahkan pengingat ke kalender lokal serta mengirim ringkasan agenda kepada seluruh tim",
                Utc = now.AddMinutes(-3)
            });

            float h = (float)Call(isle, "VoicePageHeight");
            SetSpring(isle, "sw", 560f, 560f);
            SetSpring(isle, "sh", h, h);
            float s = (float)Field("scale").GetValue(isle);

            Field("hoverId").SetValue(isle, null);
            using (var idleRow = RenderContentToBitmap(isle, 560f, h, now, tone))
            {
                float sx = idleRow.Width / 2f - 280f * s;
                float sy = ((RectangleF)Field("shell").GetValue(isle)).Y * s;
                // Measure row text region to the left of trailing time/delete slot (covers truncation edge around x=440..492)
                var textRect = new Rectangle((int)(sx + 56 * s), (int)(sy + 54 * s), (int)(410 * s), (int)(84 * s));
                Field("hoverId").SetValue(isle, "voice0");
                using (var hovRow = RenderContentToBitmap(isle, 560f, h, now, tone))
                {
                    int diff = DiffCoreBright(idleRow, hovRow, textRect, 120);
                    Require(diff <= 4,
                        "Voice row hover re-truncated title/detail text (" + diff + " core bright px diffs)");
                }
            }
        }

        struct DiffStats { public int DiffPixels, ForegroundA; public string Box; }

        static DiffStats DiffInRect(Bitmap a, Bitmap b, Rectangle r, Color bg)
        {
            r = Rectangle.Intersect(r, new Rectangle(0, 0, Math.Min(a.Width, b.Width), Math.Min(a.Height, b.Height)));
            var stats = new DiffStats();
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            string sample = "";
            int nSample = 0;
            for (int y = r.Top; y < r.Bottom; y++)
            {
                for (int x = r.Left; x < r.Right; x++)
                {
                    Color ca = a.GetPixel(x, y), cb = b.GetPixel(x, y);
                    if (Math.Abs(ca.R - bg.R) + Math.Abs(ca.G - bg.G) + Math.Abs(ca.B - bg.B) > 25)
                        stats.ForegroundA++;
                    if (Math.Abs(ca.R - cb.R) > 3 || Math.Abs(ca.G - cb.G) > 3 || Math.Abs(ca.B - cb.B) > 3)
                    {
                        stats.DiffPixels++;
                        if (x < minX) minX = x; if (y < minY) minY = y;
                        if (x > maxX) maxX = x; if (y > maxY) maxY = y;
                        if (nSample < 3 || (y > 60 && nSample < 6)) { sample += " (" + x + "," + y + ":" + ca.R + "," + ca.G + "," + ca.B + "->" + cb.R + "," + cb.G + "," + cb.B + ")"; nSample++; }
                    }
                }
            }
            stats.Box = maxX >= 0 ? (minX + "," + minY + "-" + maxX + "," + maxY + sample) : "none";
            return stats;
        }

        static int DiffBrightTextInRect(Bitmap a, Bitmap b, Rectangle r)
        {
            r = Rectangle.Intersect(r, new Rectangle(0, 0, Math.Min(a.Width, b.Width), Math.Min(a.Height, b.Height)));
            int diffs = 0, bright = 0;
            for (int y = r.Top; y < r.Bottom; y++)
            {
                for (int x = r.Left; x < r.Right; x++)
                {
                    Color ca = a.GetPixel(x, y), cb = b.GetPixel(x, y);
                    bool ba = Math.Max(ca.R, Math.Max(ca.G, ca.B)) > 150;
                    bool bb = Math.Max(cb.R, Math.Max(cb.G, cb.B)) > 150;
                    if (ba) bright++;
                    if (ba != bb) diffs++;
                }
            }
            Require(bright > 25, "Expected bright text glyphs in Convert row filename region");
            return diffs;
        }

        static int DiffCoreBright(Bitmap a, Bitmap b, Rectangle r, int minLuma)
        {
            r = Rectangle.Intersect(r, new Rectangle(0, 0, Math.Min(a.Width, b.Width), Math.Min(a.Height, b.Height)));
            int diffs = 0, core = 0;
            for (int y = r.Top; y < r.Bottom; y++)
            {
                for (int x = r.Left; x < r.Right; x++)
                {
                    Color ca = a.GetPixel(x, y), cb = b.GetPixel(x, y);
                    bool ba = Math.Max(ca.R, Math.Max(ca.G, ca.B)) >= minLuma;
                    bool bb = Math.Max(cb.R, Math.Max(cb.G, cb.B)) >= minLuma;
                    if (ba) core++;
                    if (ba != bb) diffs++;
                }
            }
            Require(core > 25, "Expected core bright text glyphs in rect " + r);
            return diffs;
        }

        static Rectangle ForegroundBox(Bitmap bmp, Rectangle r, Color bg, int threshold)
        {
            r = Rectangle.Intersect(r, new Rectangle(0, 0, bmp.Width, bmp.Height));
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            for (int y = r.Top; y < r.Bottom; y++)
            {
                for (int x = r.Left; x < r.Right; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B) > threshold)
                    {
                        if (x < minX) minX = x; if (y < minY) minY = y;
                        if (x > maxX) maxX = x; if (y > maxY) maxY = y;
                    }
                }
            }
            return maxX >= 0 ? Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1) : Rectangle.Empty;
        }

        static float ForegroundCentroidY(Bitmap bmp, Rectangle r, Color bg)
        {
            r = Rectangle.Intersect(r, new Rectangle(0, 0, bmp.Width, bmp.Height));
            double sum = 0, wsum = 0;
            for (int y = r.Top; y < r.Bottom; y++)
            {
                for (int x = r.Left; x < r.Right; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    int d = Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B);
                    if (d > 30) { sum += y * d; wsum += d; }
                }
            }
            return wsum > 0 ? (float)(sum / wsum) : -1f;
        }

        static float BrightTextCentroidY(Bitmap bmp, Rectangle r, int minLuma)
        {
            r = Rectangle.Intersect(r, new Rectangle(0, 0, bmp.Width, bmp.Height));
            double sum = 0, wsum = 0;
            for (int y = r.Top; y < r.Bottom; y++)
            {
                for (int x = r.Left; x < r.Right; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    int l = Math.Max(c.R, Math.Max(c.G, c.B));
                    if (l >= minLuma) { sum += y * l; wsum += l; }
                }
            }
            return wsum > 0 ? (float)(sum / wsum) : -1f;
        }

        static void SetSpring(Island isle, string name, float val, float target)
        {
            var s = (Spring)Field(name).GetValue(isle);
            s.Value = val;
            s.Target = target;
            s.Velocity = 0f;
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
                if (m.Name != name || m.GetParameters().Length != args.Length) continue;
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
