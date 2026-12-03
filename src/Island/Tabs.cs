using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Deskmate
{
    // Panel structure: tabs, segments, heights, scrolling
    partial class Island
    {
        const int PageHome = 0, PageMusic = 1, PageAgents = 2, PageClass = 3, PageMessages = 4, PageShelf = 5, PageControl = 6, PageRemind = 7, PagePhone = 8;
        // Ids for settings; names for labels
        static readonly string[] PageIds = { "home", "music", "agents", "class", "messages", "shelf", "control", "remind", "phone", "convert", "suara", "tools" };
        static readonly string[] PageNames = { "Ringkasan", "Musik", "Agen", "Kerja", "Pesan", "Rak", "Kontrol", "Pengingat", "HP", "Ubah", "Bicara", "Alat" };
        static readonly string[] PageTabHits = Array.ConvertAll(PageIds, id => "tab" + Array.IndexOf(PageIds, id));
        readonly Action[] pageTabActions = new Action[PageIds.Length];
        // Seven tabs keep the strip short; the rest are one switch away in Settings. HP joins once a phone is linked
        const string DefaultTabs = "home,music,class,messages,shelf,control,tools";
        // The 2.x default: an install that never saved its own list keeps what it showed
        const string TenTabs = "home,music,agents,class,messages,shelf,control,remind,convert,suara,tools";
        const float PanelTop = 54, SegTop = 36;
        float panelW = 560;
        float PanelW { get { return panelW; } }
        int[] tabs = { 0, 1, 2, 3, 4, 5, 6, 7 };
        // Segments: Kerja tasks/schedule/pomodoro, Rak files/clipboard
        int classSeg, shelfSeg;
        // Hit offset under a segment bar
        float hitDy;

        // Width, shift and tab order from settings
        void LoadLayout()
        {
            panelW = Clamp(settings.GetInt("panel.width", 560), 440, 640);
            shiftPct = Math.Max(-ShiftMax, Math.Min(ShiftMax, settings.GetInt("position", 0)));
            MigrateTabs();
            AddConvertTab();
            AddVoiceTab();
            AddToolsTab();
            var list = new List<int>();
            foreach (var part in settings.Get("panel.tabs", DefaultTabs).Split(','))
            {
                int v = Array.IndexOf(PageIds, part.Trim());
                if (v >= 0 && !list.Contains(v)) list.Add(v);
            }
            if (list.Count == 0) list.Add(PageHome);
            tabs = list.ToArray();
            LoadHome();
            LoadPlace();
        }

        // 1.x: 3 tasks, 5 schedule, 6 clipboard. 3: the six-tab default, and the pager no longer collapses to dots
        void MigrateTabs()
        {
            int version = settings.GetInt("settings.v", 1);
            if (version >= 3) return;
            if (version < 2 && !settings.Has("panel.tabs"))
            {
                string[] old = { "home", "music", "agents", "class", "messages", "class", "shelf" };
                if (settings.Has("tabs"))
                {
                    var ids = new List<string>();
                    foreach (var part in settings.Get("tabs", "").Split(','))
                    {
                        int v;
                        if (int.TryParse(part.Trim(), out v) && v >= 0 && v < old.Length && !ids.Contains(old[v])) ids.Add(old[v]);
                    }
                    foreach (var add in new[] { "shelf", "control", "remind" }) if (!ids.Contains(add)) ids.Add(add);
                    settings.Set("panel.tabs", string.Join(",", ids.ToArray()));
                }
                int first = settings.GetInt("panel.page", -1);
                if (first >= 0 && first < old.Length) settings.Set("panel.first", old[first]);
            }
            else if (!settings.Has("panel.tabs")) settings.Set("panel.tabs", TenTabs);
            settings.Remove("tabs.intro");
            settings.Remove("tabs.style");
            settings.Set("settings.v", 3);
            settings.Save();
        }

        string TabIds(IEnumerable<int> pages)
        {
            var ids = new List<string>();
            foreach (int pg in pages) if (pg >= 0 && pg < PageIds.Length) ids.Add(PageIds[pg]);
            return string.Join(",", ids.ToArray());
        }

        DateTime panelOpenedUtc, pageSwitchUtc, segSwitchUtc;
        const float PageTransitionSeconds = 0.23f, SegmentTransitionSeconds = 0.14f, RowTransitionSeconds = 0.16f;
        const int RowStaggerLimit = 4;
        const float RowStaggerSeconds = 0.014f;
        int prevPage, prevSeg;
        bool drawingOutgoing;
        readonly Spring agentScroll = new Spring(0, 300, 34, 0.2f), taskScroll = new Spring(0, 300, 34, 0.2f), notifScroll = new Spring(0, 300, 34, 0.2f), controlScroll = new Spring(0, 300, 34, 0.2f);
        readonly Spring classSegX = new Spring(0, 460, 43, 0.004f), shelfSegX = new Spring(0, 460, 43, 0.004f);

        // Deep links into segments
        void ShowTasks() { SetSegment(PageClass, 0, true); Show(PageClass); }
        void ShowPomodoro() { SetSegment(PageClass, 1, true); Show(PageClass); }
        void ExpandPomodoro() { SetSegment(PageClass, 1, true); Expand(PageClass); }
        void ShowSchedule() { SetSegment(PageClass, 2, true); Show(PageClass); }
        void ShowClips() { SetSegment(PageShelf, 1, true); Show(PageShelf); }
        void Show(int pg) { if (expanded) SetPage(pg, false); else Expand(pg); }

        bool SegmentPage(int pg) { return pg == PageClass || pg == PageShelf; }

        // Height follows each tab's content
        float PanelHeight() { return PageHeight(page); }

        float SegmentPageHeight(int pg, int seg)
        {
            if (pg == PageClass) return Math.Min(MaxH, SegTop + (seg == 0 ? TasksHeight() : seg == 1 ? PomodoroHeight() : ScheduleHeight()));
            return Math.Min(MaxH, SegTop + (seg == 0 ? ShelfHeight() : ClipGalleryH));
        }

        float PageHeight(int pg)
        {
            switch (pg)
            {
                case PageHome: return HomeHeight();
                case PageMusic: return MusicHeight();
                case PageAgents: return AgentsHeight();
                case PageClass: return SegmentPageHeight(PageClass, classSeg);
                case PageShelf: return SegmentPageHeight(PageShelf, shelfSeg);
                case PageControl: return ControlHeight();
                case PageRemind: return RemindHeight();
                case PagePhone: return PhoneHeight();
                case PageConvert: return ConvertPageHeight();
                case PageVoice: return VoicePageHeight();
                case PageTools: return ToolsHeight();
                default: return MessagesHeight();
            }
        }

        float MusicHeight() { return mediaInfo.Present && mediaInfo.Title.Length > 0 ? 340 : 214; }

        float AgentsHeight()
        {
            return Clamp(PanelTop + 14 + AgentsPageContentH(), 150, 360);
        }

        float TasksHeight()
        {
            var state = TaskState();
            // Room for the button
            if (state == DataState.Off || state == DataState.Failed) return 252;
            if (state != DataState.Ready) return 214;
            int n = FilteredTasks().Count;
            if (n == 0) return 214;
            return Clamp(PanelTop + TaskBarH + 14 + n * 54 + TaskFoot(), 170, 372);
        }

        float MessagesHeight()
        {
            if (!NotifOn || notifs.Count == 0) return 214;
            if (notifAccess != Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus.Allowed) return 252;
            return Clamp(PanelTop + 14 + notifs.Count * 50, 150, 372);
        }

        int DefaultPage(bool hover)
        {
            int want = Array.IndexOf(PageIds, settings.Get("panel.first", ""));
            return Array.IndexOf(tabs, want) >= 0 ? want : tabs[0];
        }

        void SetPage(int pg, bool snap)
        {
            if (pg != page)
            {
                if (page == PageControl) StopControlScans();
                prevPage = page;
                page = pg;
                pageSwitchUtc = DateTime.UtcNow;
                TabGlideStart(prevPage, pg, snap);
            }
            else if (pg != PageControl)
            {
                StopControlScans();
            }
            if (snap) prevPage = pg;
            if (pg == PageMessages) unread = 0;
            if (pg == PageClass && classSeg != 1) RefreshTasksIfStale();
            if (pg == PageShelf) ShelfClipCheck();
            if (pg == PageControl)
            {
                if (controlMode == 2 && !ctlWifiScanning) StartControlWifiScan();
                else if (controlMode == 3 && !ctlBtScanning) StartControlBtScan();
            }
            Kick();
        }

        void SetSegment(int pg, int seg, bool snap)
        {
            var sx = pg == PageClass ? classSegX : shelfSegX;
            int was = pg == PageClass ? classSeg : shelfSeg;
            if (pg == PageClass) classSeg = seg; else shelfSeg = seg;
            if (snap) { sx.Snap(seg); return; }
            if (was == seg) return;
            prevSeg = was;
            if (Anim.Reduced) sx.Snap(seg);
            else sx.Target = seg;
            segSwitchUtc = DateTime.UtcNow;
            if (pg == PageClass && seg != 1) RefreshTasksIfStale();
            Kick();
        }

        void RefreshTasksIfStale()
        {
            if (kulia != null && kulia.SignedIn && (DateTime.UtcNow - tasksAtUtc).TotalMinutes > 2) RefreshTasks(false);
            if (sources != null) sources.Stale(TimeSpan.FromMinutes(2));
        }

        void StepPanel(float dt)
        {
            classSegX.Step(dt); shelfSegX.Step(dt);
            agentScroll.Step(dt); taskScroll.Step(dt); notifScroll.Step(dt); controlScroll.Step(dt); plainScroll.Step(dt); scheduleScroll.Step(dt); clipScroll.Step(dt); clipLift.Step(dt); shelfScroll.Step(dt); convScroll.Step(dt); homeScroll.Step(dt); toolsScroll.Step(dt);
            // Rubber band: let go after a beat
            if (rubber != null && (DateTime.UtcNow - rubberUtc).TotalSeconds > 0.14)
            {
                rubber.Target = Math.Max(0, Math.Min(rubberMax, rubber.Target));
                rubber = null;
            }
            StepMusic(dt);
        }

        bool PanelMoving()
        {
            var now = DateTime.UtcNow;
            const float rowEnd = RowTransitionSeconds + RowStaggerLimit * RowStaggerSeconds;
            bool contentMoving = current == View.Panel && !Anim.Reduced &&
                ((now - pageSwitchUtc).TotalSeconds < PageTransitionSeconds ||
                 (now - panelOpenedUtc).TotalSeconds < rowEnd ||
                 (now - segSwitchUtc).TotalSeconds < SegmentTransitionSeconds);
            return !classSegX.Settled || !shelfSegX.Settled ||
                   !agentScroll.Settled || !taskScroll.Settled || !notifScroll.Settled || !controlScroll.Settled || !plainScroll.Settled || !scheduleScroll.Settled || !clipScroll.Settled || !shelfScroll.Settled || !homeScroll.Settled || !toolsScroll.Settled ||
                   (current == View.Panel && page == PageShelf && shelfSeg == 1 && !clipLift.Settled) ||
                   contentMoving || MusicMoving(now) || (current == View.Panel && TabGlideMoving(now)) ||
                   (page == PageAgents && (now - agentFocusUtc).TotalSeconds < 1.6);
        }

        Spring rubber;
        float rubberMax;
        DateTime rubberUtc;

        // Past an edge: stretch, spring back
        void ScrollTo(Spring s, float want, float max)
        {
            if (Anim.Reduced || (want >= 0 && want <= max)) { s.Target = Math.Max(0, Math.Min(max, want)); return; }
            float over = want < 0 ? want : want - max;
            s.Target = (want < 0 ? 0 : max) + Math.Sign(over) * Math.Min(28, Math.Abs(over) * 0.35f);
            rubber = s;
            rubberMax = max;
            rubberUtc = DateTime.UtcNow;
        }

        // Staggered row entry; dy is remaining drop
        float RowIn(int i, DateTime now, out float dy)
        {
            if (drawingOutgoing) { dy = 0; return 1; }
            var since = pageSwitchUtc > panelOpenedUtc ? pageSwitchUtc : panelOpenedUtc;
            float t = ((float)(now - since).TotalSeconds - Math.Min(i, RowStaggerLimit) * RowStaggerSeconds) / RowTransitionSeconds;
            if (Anim.Reduced || t >= 1) { dy = 0; return 1; }
            float k = Ease.OutCubic(t);
            // Whole device pixels: grid-fitted text snaps there anyway, so the row's plate, ring and text rise together
            dy = SnapPx((1 - k) * 4);
            return Ease.Lerp(0.72f, 1, k);
        }

        bool ScrollPanel(int delta)
        {
            // Visible list height under tabs (and segments)
            float view = PanelHeight() - PanelTop - 20 - (SegmentPage(page) ? SegTop : 0);
            Spring s;
            float content, step;
            if (page == PageHome && !HomeQuiet) { s = homeScroll; content = homeContentH; view = HomeView(); step = 72; }
            else if (page == PageAgents) { s = agentScroll; content = AgentsPageContentH(); view = AgentsHeight() - PanelTop - 14; step = 84; }
            else if (page == PageClass && classSeg == 0) { s = taskScroll; content = FilteredTasks().Count * 54 + TaskFoot(); view -= TaskBarH; step = 81; }
            else if (page == PageClass && classSeg == 2) { s = scheduleScroll; content = ScheduleContentH() + EventFoot(); step = ClassRowH * 1.5f; }
            else if (page == PageMessages) { s = notifScroll; content = notifs.Count * 50; step = 75; }
            else if (page == PageShelf && shelfSeg == 1) return ScrollClipCards(-Math.Sign(delta));
            else if (page == PageShelf) { s = shelfScroll; content = ShelfContentH(); step = 60; }
            else if (page == PageVoice) { s = voiceScroll; content = VoiceContentH(VoiceItems(), PanelW); view = VoiceListView(PanelHeight()); step = VoiceRowH * 1.5f; }
            else if (page == PageTools) { s = toolsScroll; content = ToolsContentH(); view = ToolsView(PanelHeight()); step = ToolCardH + Ink.ModuleGap; }
            else if (page == PageConvert && ConvertSetting) { s = convScroll; content = convHistory.Count * ConvRowH; view = ConvListView(PanelHeight()); step = ConvRowH * 1.5f; }
            else if (page == PageControl && (controlMode == 2 || controlMode == 3))
            {
                s = controlScroll;
                content = ControlSubContentH();
                view = ControlSubViewH();
                step = CtlSubRowPitch * 1.5f;
            }
            else if (page == PageMusic && lyrics != null && lyrics.State == LyricState.Plain && lyrics.Key == mediaInfo.Key)
            {
                s = plainScroll;
                content = lyrics.Lines.Count * PlainLineH;
                view = 150;
                step = PlainLineH * 3;
            }
            else return false;
            // Content fits: wheel changes tabs instead (inline Wi-Fi/BT sub-views absorb wheel)
            if (content - view <= 1 && s.Target <= 0.5f)
                return page == PageControl && (controlMode == 2 || controlMode == 3);
            ScrollTo(s, s.Target - delta / 120f * step, Math.Max(0, content - view));
            Kick();
            return true;
        }

        int wheelAcc;
        DateTime wheelTabUtc;

        // One tab per notch, no skipping
        void WheelTab(int delta)
        {
            if ((DateTime.UtcNow - wheelTabUtc).TotalSeconds > 0.5) wheelAcc = 0;
            wheelAcc += delta;
            if (Math.Abs(wheelAcc) < 100 || (DateTime.UtcNow - wheelTabUtc).TotalSeconds < 0.18) return;
            int step = Math.Sign(wheelAcc);
            wheelAcc = 0;
            wheelTabUtc = DateTime.UtcNow;
            int at = Array.IndexOf(tabs, page);
            int next = at + step;
            // Stop at the ends, like paging
            if (at < 0 || next < 0 || next >= tabs.Length) { if (!Anim.Reduced) tabNudge.Velocity += step * 220; Kick(); return; }
            SetPage(tabs[next], false);
            Announce(Lang.T(PageNames[tabs[next]]));
        }

        void DrawPanel(float w, float h, DateTime now)
        {
            float k = Anim.Reduced || prevPage == page ? 1 : Ease.OutCubic((float)((now - pageSwitchUtc).TotalSeconds / PageTransitionSeconds));
            float musicVis = BackdropShown(now) ? 1 : 0;
            double t0 = Prof.T();
            if (mediaInfo.Present) DrawBackdrop(musicVis);
            Prof.Add("backdrop", t0);
            t0 = Prof.T();
            DrawTabs(w, now);
            Prof.Add("tabs", t0);
            t0 = Prof.T();
            int dir = Math.Sign(Array.IndexOf(tabs, page) - Array.IndexOf(tabs, prevPage));
            var area = new RectangleF(0, PanelTop - 6, w, Math.Max(0, h - PanelTop + 6));
            var st = g.Save();
            g.IntersectClip(area);
            float alpha = p.Alpha;
            // Lively travels further; Calm and Balanced keep the base slide
            float slide = 14 * Math.Max(1f, Anim.JuiceScale);
            // Outgoing page, skipped once faded
            float outAlpha = alpha * (1 - Ease.Clamp01(k * 2.2f));
            if (k < 1 && prevPage != page && outAlpha >= 0.04f)
            {
                p.Alpha = outAlpha;
                var s1 = g.Save();
                g.TranslateTransform(SnapPx(-dir * k * slide), 0);
                bool hold = hitsOn;
                hitsOn = false;
                drawingOutgoing = true;
                DrawPage(prevPage, w, PageHeight(prevPage), now);
                drawingOutgoing = false;
                hitsOn = hold;
                g.Restore(s1);
            }
            p.Alpha = alpha * Ease.Clamp01(k * 1.3f);
            var s2 = g.Save();
            g.TranslateTransform(SnapPx(dir * (1 - k) * slide), 0);
            if (k < 0.85f) hitsOn = false;
            DrawPage(page, w, PageHeight(page), now);
            g.Restore(s2);
            p.Alpha = alpha;
            g.Restore(st);
            DrawTabTip(w);
            Prof.Add("page", t0);
        }

        // Cover backdrop swaps mid-fade
        bool BackdropShown(DateTime now)
        {
            bool mid = Anim.Reduced || (now - pageSwitchUtc).TotalSeconds >= PageTransitionSeconds * 0.45;
            if (page == PageMusic) return prevPage == PageMusic || mid;
            return prevPage == PageMusic && !mid;
        }

        void DrawPage(int pg, float w, float h, DateTime now)
        {
            switch (pg)
            {
                case PageHome: DrawHome(w, h, now); break;
                case PageMusic: DrawMusicPage(w, h, now); break;
                case PageAgents: DrawAgentsPage(w, h, now); break;
                case PageClass:
                case PageShelf: DrawSegmentPage(pg, w, h, now); break;
                case PageMessages: DrawMessagesPage(w, h, now); break;
                case PageControl: DrawControlPage(w, h, now); break;
                case PageRemind: DrawRemindPage(w, h, now); break;
                case PagePhone: DrawPhonePage(w, h, now); break;
                case PageConvert: DrawConvertPage(w, h, now); break;
                case PageVoice: DrawVoicePage(w, h, now); break;
                case PageTools: DrawToolsPage(w, h, now); break;
            }
        }

        // Segments

        void DrawSegmentPage(int pg, float w, float h, DateTime now)
        {
            bool isClass = pg == PageClass;
            int seg = isClass ? classSeg : shelfSeg;
            if (isClass)
            {
                string taskTab = tasks != null && tasks.Count > 0 ? Lang.T("Tugas") + " · " + tasks.Count : Lang.T("Tugas");
                DrawSegments(w, pg, taskTab, Lang.T("Pomodoro"), Lang.T("Jadwal"));
            }
            else DrawSegments(w, pg, Lang.T("Berkas"), Lang.T("Clipboard"));
            float k = Anim.Reduced || pg != page || prevSeg == seg ? 1 : Ease.OutCubic((float)((now - segSwitchUtc).TotalSeconds / SegmentTransitionSeconds));
            var st = g.Save();
            g.IntersectClip(new RectangleF(0, PanelTop + SegTop - 6, w, Math.Max(0, h - PanelTop - SegTop + 6)));
            float alpha = p.Alpha, keepDy = hitDy;
            bool hold = hitsOn;
            float outAlpha = alpha * (1 - Ease.Clamp01(k * 2.2f));
            if (k < 1 && prevSeg != seg && outAlpha >= 0.04f)
            {
                p.Alpha = outAlpha;
                var s1 = g.Save();
                g.TranslateTransform(0, SegTop);
                hitsOn = false;
                bool wasOut = drawingOutgoing;
                drawingOutgoing = true;
                DrawSub(pg, prevSeg, w, SegmentPageHeight(pg, prevSeg) - SegTop, now);
                drawingOutgoing = wasOut;
                g.Restore(s1);
            }
            p.Alpha = alpha * Ease.Clamp01(k * 1.3f);
            var s2 = g.Save();
            g.TranslateTransform(0, SegTop);
            hitsOn = hold && k >= 0.85f;
            hitDy = keepDy + SegTop;
            DrawSub(pg, seg, w, SegmentPageHeight(pg, seg) - SegTop, now);
            hitDy = keepDy;
            hitsOn = hold;
            g.Restore(s2);
            p.Alpha = alpha;
            g.Restore(st);
        }

        void DrawSub(int pg, int seg, float w, float h, DateTime now)
        {
            if (pg == PageClass)
            {
                if (seg == 0) DrawTasksPage(w, h, now);
                else if (seg == 1) DrawPomodoroPage(w, h, now);
                else DrawSchedulePage(w, h, now);
            }
            else { if (seg == 0) DrawShelfPage(w, h, now); else DrawClipsPage(w, h, now); }
        }

        // Segmented switch with a sliding thumb
        void DrawSegments(float w, int pg, params string[] labels)
        {
            int n = labels.Length;
            int seg = pg == PageClass ? classSeg : shelfSeg;
            var sx = pg == PageClass ? classSegX : shelfSegX;
            float boxW = n <= 2 ? 224 : Math.Min(w - 32, n * 106f);
            var box = new RectangleF(w / 2 - boxW / 2, PanelTop, boxW, 28);
            // Kit look: squircle track, raised lifted thumb (as KitSegmented)
            float tr = Math.Min(box.Height * 0.35f, Ink.RadiusControl);
            bool hc = Ink.HighContrast;
            p.FillRound(box, tr, hc ? SystemColors.Window : p.T.Fill);
            if (hc) p.StrokeRound(box, tr, SystemColors.WindowText, 1f);
            float segW = (box.Width - 4) / n;
            var thumb = new RectangleF(box.X + 2 + segW * (hc ? seg : Math.Max(0f, Math.Min(n - 1, sx.Value))), box.Y + 2, segW, box.Height - 4);
            if (hc)
            {
                p.FillRound(thumb, Math.Max(2f, tr - 2), p.T.Accent);
                p.StrokeRound(thumb, Math.Max(2f, tr - 2), SystemColors.WindowText, 1f);
            }
            else SegThumb(thumb, Math.Max(2f, tr - 2));
            for (int i = 0; i < n; i++)
            {
                var r = new RectangleF(box.X + 2 + segW * i, box.Y + 2, segW, box.Height - 4);
                string id = "seg" + pg + "_" + i;
                int to = i;
                AddHit(r, id, delegate { SetSegment(pg, to, false); });
                bool dot = pg == PageClass && ((i == 1 && TimerOn) || (i == 2 && ClassNow() != null));
                Color ink = hc && i == seg ? p.T.OnAccent : i == seg || Hover(id) ? p.T.Text : p.T.Sub;
                float cy = r.Y + r.Height / 2;
                if (dot)
                {
                    float tw = p.Measure(labels[i], Ink.Semi(12f));
                    float cx = r.X + r.Width / 2;
                    p.Circle(cx - tw / 2 - 5, cy, 2.8f, hc ? ink : p.T.Accent);
                    p.TextCenter(labels[i], Ink.Semi(12f), ink, cx + 4, cy);
                }
                else
                {
                    p.TextCenter(labels[i], Ink.Semi(12f), ink, r.X + r.Width / 2, cy);
                }
            }
        }

        // Tabs keep equal cells and always show their icons. The lit tab (or the chip) names the page;
        // hovering or focusing a tab shows its name in a small tip under the strip.

        const float TabIcon = 32, TabH = 28, TabGap = 4, TabY = 10, TabGlyph = 0.86f;
        // Hit rows reach the 36 px target above and below the 28 px pills
        const float TabHitPad = 4;
        // Tab under the pointer or keyboard focus, and its centre; drawn after the page so it floats
        int tabTip = -1;
        float tabTipX;
        // Wheel past last tab: bar leans back
        readonly Spring tabNudge = new Spring(0, 420, 18, 0.05f);
        float tabLayoutW;
        // A page outside the enabled tabs: a temporary labeled chip after the strip
        const float ChipGap = 10, ChipIconW = 30, ChipPadR = 12;

        string TabLabel(int pg) { return Lang.T(PageNames[pg]); }

        // Room for the chip (gap included), or 0 when the page is one of the tabs
        float ChipReserve(float w)
        {
            if (Array.IndexOf(tabs, page) >= 0 || page < 0 || page >= PageNames.Length) return 0;
            float natural = ChipIconW + p.Measure(TabLabel(page), Ink.Semi(12f)) + ChipPadR + ChipGap;
            // Narrows to the room left of full-size tabs, never below the icon
            return Math.Min(natural, Math.Max(TabIcon + ChipGap, w - 110 - (TabIcon + TabGap) * tabs.Length));
        }

        // Centred on the panel; a chip only pushes the strip left when it would not fit beside it
        RectangleF TabStrip(float w, float chip)
        {
            float room = w - 110 - chip;
            float pitch = Math.Min(TabIcon + TabGap, room / Math.Max(1, tabs.Length));
            float total = pitch * tabs.Length;
            return new RectangleF(Math.Min((w - total) / 2, w - 92 - total - chip), 0, total, TabY + TabH);
        }

        // Accent pill edges in cell units: where the last glide started, and the tab it is heading to
        float tabFromL, tabFromR, tabGlideSecs;
        int tabGlideAt = -1;
        DateTime tabGlideUtc;
        const float TabGlideSeconds = 0.18f;

        // A tab choice mid-glide starts from the displayed edges; no glide under Calm, Reduced or High Contrast
        void TabGlideStart(int from, int to, bool snap)
        {
            int a = Array.IndexOf(tabs, from), b = Array.IndexOf(tabs, to);
            if (snap || Anim.JuiceScale <= 0f || Ink.HighContrast || a < 0 || b < 0 || !expanded || current != View.Panel)
            {
                tabGlideAt = b;
                tabGlideSecs = 0;
                return;
            }
            var now = DateTime.UtcNow;
            float l, r;
            TabEdges(now, a, out l, out r);
            tabFromL = l;
            tabFromR = r;
            tabGlideAt = b;
            tabGlideUtc = now;
            tabGlideSecs = TabGlideSeconds * Anim.Pace;
        }

        bool TabGlideMoving(DateTime now) { return tabGlideSecs > 0 && (now - tabGlideUtc).TotalSeconds < tabGlideSecs; }

        // The leading edge runs ahead of the trailing one, so the pill stretches in transit and is exact at rest
        void TabEdges(DateTime now, int at, out float l, out float r)
        {
            float t = tabGlideSecs > 0 ? (float)((now - tabGlideUtc).TotalSeconds / tabGlideSecs) : 1f;
            if (at != tabGlideAt || t >= 1f) { l = at; r = at + 1; return; }
            float lead = Ease.OutQuart(t), lag = lead + (Ease.OutCubic(t) - lead) * Math.Min(2f, Anim.JuiceScale);
            bool right = at >= tabFromL;
            l = tabFromL + (at - tabFromL) * (right ? lag : lead);
            r = tabFromR + (at + 1 - tabFromR) * (right ? lead : lag);
        }

        void DrawTabs(float w, DateTime now)
        {
            tabLayoutW = w;
            int n = tabs.Length;
            float chip = ChipReserve(w);
            var strip = TabStrip(w, chip);
            DrawHeaderClock(strip);
            float pitch = strip.Width / Math.Max(1, n);
            tabTip = -1;
            DrawTabTrack(strip);
            int at = Array.IndexOf(tabs, page);
            float gl, gr;
            TabEdges(now, at, out gl, out gr);
            bool gliding = gl != at || gr != at + 1;
            for (int i = 0; i < n; i++)
            {
                int to = tabs[i];
                string id = PageTabHits[to];
                var cell = new RectangleF(strip.X + i * pitch, TabY, pitch, TabH);
                var hit = RectangleF.Inflate(cell, 0, TabHitPad);
                AddHit(hit, id, PageTabAction(to));
                bool hot = Hover(id);
                var pill = RectangleF.Inflate(cell, -2, 0);
                pill.X += tabNudge.Value;
                if (hot || (keyboardMode && focusId == id)) { tabTip = to; tabTipX = pill.X + pill.Width / 2; }
                if (hot && i != at) p.FillRound(pill, TabH / 2, Pressed(id) ? p.T.FillPressed : p.T.FillHover);
            }
            if (at >= 0)
                p.FillRound(new RectangleF(strip.X + gl * pitch + 2 + tabNudge.Value, TabY, (gr - gl) * pitch - 4, TabH), TabH / 2, p.T.Accent);
            for (int i = 0; i < n; i++)
            {
                int to = tabs[i];
                bool hot = Hover(PageTabHits[to]), active = i == at;
                float cx = strip.X + i * pitch + pitch / 2 + tabNudge.Value;
                float cover = !gliding ? (active ? 1f : 0f) : Ease.Clamp01(Math.Min(gr, i + 1) - Math.Max(gl, i));
                Color rest = hot ? (Ink.HighContrast ? p.T.OnAccent : p.T.Text) : TabInk();
                if (cover >= 0.999f || (cover >= 0.5f && to == PageAgents)) DrawTabIconFast(to, cx, TabY + TabH / 2, p.T.OnAccent, true);
                else if (cover <= 0.001f || to == PageAgents) DrawTabIconFast(to, cx, TabY + TabH / 2, rest, true);
                else
                {
                    // Both inks are the cached glyphs; only the opacity changes
                    float keep = p.Alpha;
                    p.Alpha = keep * (1 - cover);
                    DrawTabIconFast(to, cx, TabY + TabH / 2, rest, true);
                    p.Alpha = keep * cover;
                    DrawTabIconFast(to, cx, TabY + TabH / 2, p.T.OnAccent, true);
                    p.Alpha = keep;
                }

                bool mark = (to == PageMessages && unread > 0) ||
                    (to == PageAgents && approvals.Count + BusyCount() > 0 && !active);
                if (mark)
                {
                    p.Circle(cx + 8, TabY + 6, 4.2f, p.T.Bg);
                    p.Circle(cx + 8, TabY + 6, 3f, p.T.Text);
                }
            }
            if (chip > 0) DrawPageChip(new RectangleF(strip.Right + ChipGap, TabY, chip - ChipGap, TabH));
            DrawTabAction(w);
        }

        Action PageTabAction(int to)
        {
            return pageTabActions[to] ?? (pageTabActions[to] = delegate { SetPage(to, false); });
        }

        // The current page when it is not an enabled tab: lit like an active tab, with its name.
        // It is a tab region like the others ("tab" + page), so it reads as a PageTab to screen readers.
        void DrawPageChip(RectangleF r)
        {
            AddHit(RectangleF.Inflate(r, 0, TabHitPad), PageTabHits[page], PageTabAction(page));
            p.FillRound(r, TabH / 2, p.T.Accent);
            bool label = r.Width >= ChipIconW + 24;
            float icx = label ? r.X + ChipIconW / 2 + 1 : r.X + r.Width / 2;
            DrawTabIconFast(page, icx, r.Y + TabH / 2, p.T.OnAccent, true);
            if (label) p.Text(TabLabel(page), Ink.Semi(12f), p.T.OnAccent, r.X + ChipIconW, r.Y + TabH / 2, r.Width - ChipIconW - ChipPadR, StringAlignment.Near);
        }

        // Name of the hovered or focused tab, floating over the top of the page
        void DrawTabTip(float w)
        {
            if (tabTip < 0) return;
            string name = TabLabel(tabTip);
            var font = Ink.Semi(12f);
            float tw = p.Measure(name, font) + 20, th = 24;
            float x = Math.Max(12, Math.Min(w - 12 - tw, tabTipX - tw / 2));
            var r = new RectangleF(x, TabY + TabH + 4, tw, th);
            p.FillRound(r, th / 2, Color.FromArgb(255, p.T.Bg));
            p.FillRound(r, th / 2, p.T.FillHover);
            if (Ink.HighContrast) p.StrokeRound(r, th / 2, p.T.Text, 1f);
            p.TextCenter(name, font, p.T.Text, r.X + tw / 2, r.Y + th / 2);
        }

        // Time and date fill the empty corner left of the strip; the quiet Overview hero already shows them.
        // A narrow corner keeps the time and lets the date go.
        void DrawHeaderClock(RectangleF strip)
        {
            const float x = 24;
            float room = strip.X - 4 - 12 - x;
            if (page == PageHome && HomeQuiet) return;
            var local = DateTime.Now;
            string time = Fmt.Clock(local), date = local.ToString("ddd, d MMM", Fmt.Id);
            var big = Ink.Display(17f);
            if (p.Measure(time, big) > room) return;
            bool withDate = p.Measure(date, Ink.Small(11f)) <= room;
            p.Text(time, big, p.T.Text, x, withDate ? TabY + TabH / 2 - 2 : TabY + TabH / 2, room, StringAlignment.Near);
            if (withDate) p.Text(date, Ink.Small(11f), p.T.Sub, x, 40, room, StringAlignment.Near);
        }

        // Idle tab glyphs: a step above Sub so the strip reads on any glass
        Color TabInk() { return Ink.Mix(p.T.Sub, p.T.Text, 0.35f); }

        // One quiet capsule groups the tabs into a single control
        void DrawTabTrack(RectangleF strip)
        {
            float h = TabH + 2, cy = TabY + TabH / 2;
            p.FillRound(new RectangleF(strip.X - 4 + tabNudge.Value, cy - h / 2, strip.Width + 8, h), h / 2, p.T.Fill);
        }

        // Static glyphs use the same raster at every reveal opacity.
        readonly Dictionary<long, Bitmap> tabIcons = new Dictionary<long, Bitmap>();
        readonly PointF[] tabIconPoint = new PointF[1];
        float tabIconScale;
        int tabIconEpoch = -1;
        const float TabIconBox = 24f;

        void DrawTabIconFast(int i, float cx, float cy, Color c, bool spin)
        {
            // Busy agents: spark spins, still under pill
            if (i == PageAgents && BusyCount() > 0)
            {
                if (spin) LiveRect(new RectangleF(cx - 12, cy - 12, 24, 24), LiveFps, t => DrawTabIcon(i, cx, cy, c));
                else DrawTabIcon(i, cx, cy, c);
                return;
            }
            if (tabIconScale != scale || tabIconEpoch != Ink.Epoch || tabIcons.Count > 48)
            {
                foreach (var b in tabIcons.Values) b.Dispose();
                tabIcons.Clear();
                tabIconScale = scale;
                tabIconEpoch = Ink.Epoch;
            }
            long key = ((long)i << 32) | (uint)c.ToArgb();
            Bitmap bmp;
            if (!tabIcons.TryGetValue(key, out bmp))
            {
                int px = (int)Math.Ceiling(TabIconBox * scale) + 2;
                bmp = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
                Graphics keepG = g, bg = Graphics.FromImage(bmp);
                float keepAlpha = p.Alpha;
                try
                {
                    bg.SmoothingMode = SmoothingMode.AntiAlias;
                    bg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    bg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    bg.ScaleTransform(scale, scale);
                    g = bg;
                    p.G = bg;
                    p.Alpha = 1f;
                    DrawTabIcon(i, TabIconBox / 2, TabIconBox / 2, c);
                }
                finally { g = keepG; p.G = keepG; p.Alpha = keepAlpha; bg.Dispose(); }
                tabIcons[key] = bmp;
            }
            // Snap in screen coordinates so an odd canvas-origin delta cannot flip a half-pixel tie.
            tabIconPoint[0] = new PointF(cx - TabIconBox / 2, cy - TabIconBox / 2);
            g.TransformPoints(CoordinateSpace.Device, CoordinateSpace.World, tabIconPoint);
            int x = (int)Math.Round(frameLeft + (double)tabIconPoint[0].X) - frameLeft;
            int y = (int)Math.Round(frameTop + (double)tabIconPoint[0].Y) - frameTop;
            var st = g.Save();
            g.ResetTransform();
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            p.ImagePixels(bmp, new Rectangle(x, y, bmp.Width, bmp.Height));
            g.Restore(st);
        }

        void DrawTabIcon(int i, float cx, float cy, Color c)
        {
            // Glyphs a touch smaller than drawn
            var iconState = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(TabGlyph, TabGlyph);
            cx = 0;
            cy = 0;
            switch (i)
            {
                case PageHome:
                    // Overview: a 2x2 grid of tiles
                    for (int gy = 0; gy < 2; gy++)
                        for (int gx = 0; gx < 2; gx++)
                            p.StrokeRound(new RectangleF(cx - 7.5f + gx * 8.5f, cy - 7.5f + gy * 8.5f, 6.5f, 6.5f), 2f, c, 1.5f);
                    break;
                case PageClass:
                    p.Icon('\uE821', 15f, c, cx, cy);
                    break;
                case PageShelf:
                    // Tray with a lip
                    p.StrokeRound(new RectangleF(cx - 8, cy - 5.5f, 16, 12), 3.5f, c, 1.7f);
                    p.DrawLines(c, 1.7f, new[] { new PointF(cx - 8, cy + 0.5f), new PointF(cx - 3.2f, cy + 0.5f), new PointF(cx - 2, cy + 2.6f), new PointF(cx + 2, cy + 2.6f), new PointF(cx + 3.2f, cy + 0.5f), new PointF(cx + 8, cy + 0.5f) });
                    break;
                case PageVoice:
                    p.Icon(Ink.IcoMic, 15f, c, cx, cy);
                    break;
                case PageRemind:
                    p.Icon('\uE823', 15f, c, cx, cy);
                    break;
                case PagePhone:
                    p.Icon(IcoPhone, 15f, c, cx, cy);
                    break;
                case PageConvert:
                    // Two opposing arrows
                    p.DrawLine(c, 1.7f, cx - 7, cy - 3.5f, cx + 7, cy - 3.5f);
                    p.DrawLines(c, 1.7f, new[] { new PointF(cx + 3.5f, cy - 7), new PointF(cx + 7, cy - 3.5f), new PointF(cx + 3.5f, cy) });
                    p.DrawLine(c, 1.7f, cx + 7, cy + 3.5f, cx - 7, cy + 3.5f);
                    p.DrawLines(c, 1.7f, new[] { new PointF(cx - 3.5f, cy), new PointF(cx - 7, cy + 3.5f), new PointF(cx - 3.5f, cy + 7) });
                    break;
                case PageTools:
                    // Wrench: an open jaw on a diagonal handle
                    DrawWrench(c);
                    break;
                case PageControl:
                    // Two sliders
                    p.DrawLine(c, 1.7f, cx - 7.5f, cy - 3.5f, cx + 7.5f, cy - 3.5f);
                    p.DrawLine(c, 1.7f, cx - 7.5f, cy + 3.5f, cx + 7.5f, cy + 3.5f);
                    p.Circle(cx - 2.5f, cy - 3.5f, 2.6f, c);
                    p.Circle(cx + 3.5f, cy + 3.5f, 2.6f, c);
                    break;
                case PageMusic:
                    p.DrawLine(c, 1.7f, cx - 3.5f, cy + 4.5f, cx - 3.5f, cy - 5.5f);
                    p.DrawLine(c, 1.7f, cx + 5.5f, cy + 3f, cx + 5.5f, cy - 7f);
                    p.FillPolygon(c, new[] { new PointF(cx - 4.3f, cy - 5.6f), new PointF(cx + 6.3f, cy - 7.4f), new PointF(cx + 6.3f, cy - 4.4f), new PointF(cx - 4.3f, cy - 2.6f) });
                    SkiaKit.DrawEllipseBox(g, new RectangleF(cx - 8.6f, cy + 2.4f, 5.6f, 4.4f), Ink.A(c, p.Alpha));
                    SkiaKit.DrawEllipseBox(g, new RectangleF(cx + 0.4f, cy + 0.9f, 5.6f, 4.4f), Ink.A(c, p.Alpha));
                    break;
                case PageAgents:
                    // Spark turns while an agent works
                    float spin = BusyCount() > 0 ? orbitPhase * 360f : 0f;
                    for (int k = 0; k < 8; k++)
                    {
                        double a = (spin + k * 45) * Math.PI / 180;
                        float len = k % 2 == 0 ? 8f : 5.2f;
                        p.DrawLine(c, 2f, cx + (float)Math.Cos(a) * 1.6f, cy + (float)Math.Sin(a) * 1.6f, cx + (float)Math.Cos(a) * len, cy + (float)Math.Sin(a) * len);
                    }
                    break;
                default:
                    p.StrokeRound(new RectangleF(cx - 8.5f, cy - 7f, 17, 12.5f), 4.6f, c, 1.7f);
                    p.DrawLines(c, 1.7f, new[] { new PointF(cx - 5.5f, cy + 5.4f), new PointF(cx - 6.8f, cy + 9f), new PointF(cx - 1.8f, cy + 5.4f) });
                    for (int d = -1; d <= 1; d++) p.Circle(cx + d * 3.6f, cy - 0.8f, 1.15f, c);
                    break;
            }
            g.Restore(iconState);
        }

        // Click always switches; hover may too; the wheel always does
        bool TabsByHover { get { return settings.Get("tabs.trigger", "click") == "hover"; } }
        readonly Timer tabHover = new Timer { Interval = 140 };
        bool tabHoverWired;

        // Pointer rests on a tab a moment: open it
        void TabHoverCheck(string id)
        {
            bool onTab = id != null && id.Length > 3 && id.StartsWith("tab", StringComparison.Ordinal) && char.IsDigit(id[3]);
            tabHover.Stop();
            if (!onTab || !TabsByHover) return;
            if (!tabHoverWired)
            {
                tabHoverWired = true;
                tabHover.Tick += delegate
                {
                    tabHover.Stop();
                    int pg;
                    if (hoverId != null && hoverId.StartsWith("tab", StringComparison.Ordinal) && int.TryParse(hoverId.Substring(3), out pg) && pg != page) SetPage(pg, false);
                };
            }
            tabHover.Start();
        }

        // Gear, far right: settings without right-click
        void DrawPrefsButton(float w)
        {
            var r = new RectangleF(w - 52, TabY, 34, TabH);
            AddHit(r, "prefsOpen", openPrefsAct ?? (openPrefsAct = delegate { int pg = page; BeginInvoke(new Action(delegate { OpenPrefsForPage(pg); })); }));
            if (Hover("prefsOpen")) p.FillRound(r, TabH / 2, Pressed("prefsOpen") ? p.T.FillPressed : p.T.FillHover);
            p.Icon('', 13f, Hover("prefsOpen") ? Ink.HighContrast ? p.T.OnAccent : p.T.Text : p.T.Sub, r.X + 17, r.Y + TabH / 2);
        }

        Action openPrefsAct;

        void OpenPrefsForPage(int pg)
        {
            string target = "overview";
            if (pg == PageHome) target = "tabs";
            else if (pg == PageMusic || pg == PageShelf || pg == PageConvert) target = "files";
            else if (pg == PageAgents) target = "agents";
            else if (pg == PageClass) target = "integrasi";
            else if (pg == PageMessages) target = "messages";
            else if (pg == PageRemind) target = "remind";
            else if (pg == PagePhone) target = "phone";
            else if (pg == PageVoice) target = "dikte";
            else if (pg == PageTools) target = "keys";
            OpenPrefs(target);
        }

        // Round action button; trash swallows flyers
        void TabButton(string id, char glyph, Action act, bool trash)
        {
            var r = new RectangleF(tabLayoutW - 88, TabY, 34, TabH);
            AddHit(r, id, act);
            if (Hover(id)) p.FillRound(r, TabH / 2, Pressed(id) ? p.T.FillPressed : p.T.FillHover);
            if (trash) { var c = CanvasRect(r); trashPt = new PointF(c.X + c.Width / 2, c.Y + c.Height / 2); }
            float s = trash ? TrashScale(DateTime.UtcNow) : 1;
            p.Icon(glyph, 13f * s, Hover(id) || s > 1.01f ? p.T.Text : p.T.Sub, r.X + 17, r.Y + TabH / 2);
        }

        // Contextual action right of tabs
        void DrawTabAction(float w)
        {
            DrawPrefsButton(w);
            var r = new RectangleF(w - 88, TabY, 34, TabH);
            if (page == PageMusic && mediaInfo.Present && mediaInfo.Title.Length > 0)
            {
                bool album = AlbumMode();
                AddHit(r, "musicView", delegate { ToggleMusicView(); });
                if (Hover("musicView")) p.FillRound(r, TabH / 2, Pressed("musicView") ? p.T.FillPressed : p.T.FillHover);
                Color c = Hover("musicView") ? p.T.Text : p.T.Sub;
                float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
                if (album)
                {
                    // Lyrics glyph: ragged text lines
                    p.DrawLine(c, 1.7f, cx - 7, cy - 5, cx + 7, cy - 5);
                    p.DrawLine(c, 1.7f, cx - 7, cy, cx + 3, cy);
                    p.DrawLine(c, 1.7f, cx - 7, cy + 5, cx + 5.5f, cy + 5);
                }
                else
                {
                    // Record glyph
                    p.DrawArcRing(new RectangleF(cx - 8, cy - 8, 16, 16), c, 1.7f, Color.Empty, 0f, 0f, 0f);
                    p.DrawArcRing(new RectangleF(cx - 5, cy - 5, 10, 10), Color.Empty, 0f, c, 1.2f, 200f, 70f);
                    p.Circle(cx, cy, 2f, c);
                }
            }
            else if (page == PageClass && classSeg != 1 && (classSeg == 0 ? TaskState() : ScheduleState()) != DataState.Off)
            {
                int what = classSeg == 0 ? 1 : 2;
                if (tasksLoading && classSeg == 0) p.Orbit(r.X + 17, r.Y + TabH / 2, 6.5f, orbitPhase, p.T.Sub);
                else TabButton("refresh", Ink.IcoRefresh, delegate { if (!tasksLoading) RefreshAll(what); }, false);
            }
            else if (page == PageMessages && notifs.Count > 0)
                TabButton("clearAll", '', delegate
                {
                    Vanish(RowRects("notif", "notifDel"), true);
                    notifScroll.Snap(0);
                    var shown = new List<NotifItem>(notifs);
                    RemoveNotifs(shown);
                    // The page only holds the newest rows; clear remaining chat notifications too
                    NotifSource.ClearAll(true);
                }, true);
            else if (page == PageShelf && shelfSeg == 1 && VisibleClips.Count > 0)
                TabButton("clearClips", '', delegate { Vanish(RowRects("clip", null), true); clipScroll.Snap(0); ClearClips(VisibleClips); Kick(); }, true);
            else if (page == PageShelf && shelfSeg == 0 && shelf.Count > 0)
                TabButton("clearShelf", '', delegate { Vanish(new List<RectangleF>(shelfCells.Values), true); shelfScroll.Snap(0); ClearShelf(); }, true);
            else if (page == PageVoice)
                TabButton("voiceFolder", '\uE8B7', OpenRapatFolder, false);
            else if (page == PageConvert && ConvertSetting && convHistory.Count > 0)
                TabButton("clearConv", '', ClearConvertHistory, true);
        }
    }
}
