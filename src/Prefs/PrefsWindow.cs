using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        partial class PrefsWindow : KitWindow
        {
            readonly Island island;
            readonly Settings settings;
            readonly Timer preview = new Timer { Interval = 2500 };
            // Opens on Main Menu Hub; section stays "general" as default target
            string section = "general", beforeSearch = "general";
            bool inHub = true, beforeSearchInHub = true;
            // Part a caller asked for inside a merged page; Fill scrolls to it once
            string focusPart;
            readonly Dictionary<string, int> partTop = new Dictionary<string, int>();
            readonly KitScrollPanel content = new KitScrollPanel();
            readonly SettingsHub hub = new SettingsHub();
            bool building, indexing, redrawFrozen, animateNextFill, syncingPartNav, partJumpActive, initializingHandle;
            bool overClear, overBack, downBack;
            PartTabStrip partNav;
            PageHeader activeHeader;
            Color activeGroupTile;
            string[] activeParts = new string[0];
            readonly Stack<string> navBack = new Stack<string>();
            readonly Stack<string> navForward = new Stack<string>();
            readonly PageTransitionOverlay pageTransition = new PageTransitionOverlay();
            int nextEntranceDir = 1;

            // Lightweight single-bitmap viewport transition overlay: zero HWND moves, VSync-paced fade + subtle glide
            sealed class PageTransitionOverlay : Control
            {
                Bitmap snap;
                int slideDir = 1;
                float offsetPx;
                double startT;
                readonly KitPulse pulse;

                public PageTransitionOverlay()
                {
                    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                    TabStop = false;
                    Visible = false;
                    pulse = new KitPulse(Step);
                }

                // Pass clicks/scroll through to real controls underneath if user interacts mid-transition
                protected override void WndProc(ref Message m)
                {
                    if (m.Msg == 0x0084) { m.Result = (IntPtr)(-1); return; } // WM_NCHITTEST -> HTTRANSPARENT
                    base.WndProc(ref m);
                }

                public void Play(Bitmap snapshot, Rectangle bounds, int dir, float offset)
                {
                    Stop();
                    if (snapshot == null || bounds.Width < 10 || bounds.Height < 10)
                    {
                        if (snapshot != null) snapshot.Dispose();
                        return;
                    }
                    snap = snapshot;
                    slideDir = dir >= 0 ? 1 : -1;
                    offsetPx = offset;
                    startT = KitAnim.Now;
                    Bounds = bounds;
                    Visible = true;
                    BringToFront();
                    Invalidate();
                    pulse.Start();
                }

                public void Stop()
                {
                    pulse.Stop();
                    if (Visible) Visible = false;
                    if (snap != null) { snap.Dispose(); snap = null; }
                }

                bool Step(float dt)
                {
                    if (IsDisposed || snap == null || Anim.Reduced)
                    {
                        Stop();
                        return false;
                    }
                    float dur = Math.Max(0.04f, Anim.Response(0.145f));
                    float t = (float)((KitAnim.Now - startT) / dur);
                    if (t >= 1f)
                    {
                        Stop();
                        return false;
                    }
                    Invalidate();
                    return true;
                }

                protected override void OnPaint(PaintEventArgs e)
                {
                    var g = e.Graphics;
                    var w = FindForm() as KitWindow;
                    if (Ink.Tactile && Ink.PatternOn && !Ink.HighContrast)
                        SkiaKit.DrawDeskPaperPattern(g, e.ClipRectangle, w != null ? w.Ui : 1f);
                    else
                        g.Clear(KitInk.Window);
                    if (snap == null) return;
                    float dur = Math.Max(0.04f, Anim.Response(0.145f));
                    float t = Ease.Clamp01((float)((KitAnim.Now - startT) / dur));
                    float eased = Ease.OutQuart(t);
                    int dx = (int)Math.Round(slideDir * offsetPx * (1f - eased));
                    SkiaKit.BlitUnscaled(g, snap, dx, 0);
                    int veilA = (int)Math.Round((1f - eased) * 145f);
                    if (veilA > 2)
                        g.FillRectangle(KitInk.BrushOf(Color.FromArgb(veilA, KitInk.Window)), ClientRectangle);
                }

                protected override void Dispose(bool disposing)
                {
                    if (disposing)
                    {
                        Stop();
                        pulse.Dispose();
                    }
                    base.Dispose(disposing);
                }
            }

            // Double-buffered scroll host with VSync-paced smooth wheel inertia (snaps under Reduced Motion)
            sealed class KitScrollPanel : Panel
            {
                readonly KitPulse wheelPulse;
                float targetY, currentY;
                bool programmaticScroll;
                public bool IsProgrammaticScrolling { get { return programmaticScroll; } }
                public event Action UserScrolled;
                public event Action ScrollPositionChanged;

                public KitScrollPanel()
                {
                    AutoScroll = true;
                    SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
                    wheelPulse = new KitPulse(StepScroll);
                }

                protected override void OnPaintBackground(PaintEventArgs e)
                {
                    var g = e.Graphics;
                    var clip = e.ClipRectangle;
                    if (clip.Width <= 0 || clip.Height <= 0) return;
                    var w = FindForm() as KitWindow;
                    if (Ink.Tactile && Ink.PatternOn && !Ink.HighContrast)
                        SkiaKit.DrawDeskPaperPattern(g, clip, w != null ? w.Ui : 1f, AutoScrollPosition.X, AutoScrollPosition.Y);
                    else
                        g.FillRectangle(KitInk.BrushOf(KitInk.Window), clip);
                }

                void ApplyScrollY(int nextY)
                {
                    if (nextY == -AutoScrollPosition.Y) return;
                    SuspendLayout();
                    try { AutoScrollPosition = new Point(-AutoScrollPosition.X, nextY); }
                    finally { ResumeLayout(false); }
                    var ch = ScrollPositionChanged;
                    if (ch != null) ch();
                }

                bool StepScroll(float dt)
                {
                    if (IsDisposed || !Visible || Anim.Reduced)
                    {
                        programmaticScroll = false;
                        return false;
                    }
                    // Snappier inertia decay (tau = 0.042s) matches SettingsHub feel with zero rubbery tail
                    currentY += (targetY - currentY) * KitAnim.Decay(dt, 0.042f);
                    bool more = true;
                    if (Math.Abs(targetY - currentY) < 0.5f)
                    {
                        currentY = targetY;
                        programmaticScroll = false;
                        more = false;
                    }
                    ApplyScrollY((int)Math.Round(currentY));
                    return more;
                }

                public void StopScroll() { wheelPulse.Stop(); programmaticScroll = false; }

                public void SmoothScrollTo(int y)
                {
                    int maxY = Math.Max(0, VerticalScroll.Maximum - VerticalScroll.LargeChange + 1);
                    y = Math.Max(0, Math.Min(maxY, y));
                    if (Anim.Reduced || !Visible)
                    {
                        StopScroll();
                        ApplyScrollY(y);
                        return;
                    }
                    programmaticScroll = true;
                    currentY = -AutoScrollPosition.Y;
                    targetY = y;
                    if (Math.Abs(targetY - currentY) < 1f) { programmaticScroll = false; return; }
                    wheelPulse.Start();
                }

                // Handles mouse wheel and precision touchpad deltas directly from WheelFilter or OnMouseWheel.
                // Precision touchpads (|delta| < 120) apply 1:1 with zero lag; discrete wheels advance an
                // immediate first step on the input event and glide smoothly to rest.
                public bool HandleWheel(int delta)
                {
                    if (delta == 0 || !VerticalScroll.Visible) return false;
                    programmaticScroll = false;
                    var u = UserScrolled;
                    if (u != null) u();
                    int maxY = Math.Max(0, VerticalScroll.Maximum - VerticalScroll.LargeChange + 1);
                    if (maxY <= 0) return false;

                    float step = Math.Max(48f, SystemInformation.MouseWheelScrollLines * 28f);
                    float deltaPx = -(delta / 120f) * step;

                    if (Anim.Reduced || Math.Abs(delta) < 120)
                    {
                        wheelPulse.Stop();
                        currentY = Math.Max(0f, Math.Min(maxY, -AutoScrollPosition.Y + deltaPx));
                        targetY = currentY;
                        ApplyScrollY((int)Math.Round(currentY));
                        return true;
                    }

                    if (!wheelPulse.Running)
                    {
                        currentY = -AutoScrollPosition.Y;
                        targetY = currentY;
                    }
                    float nextTarget = Math.Max(0f, Math.Min(maxY, targetY + deltaPx));
                    if (Math.Abs(nextTarget - targetY) < 0.01f && Math.Abs(nextTarget - currentY) < 0.5f) return true;
                    targetY = nextTarget;
                    currentY += (targetY - currentY) * 0.28f;
                    if (Math.Abs(targetY - currentY) < 0.5f)
                    {
                        currentY = targetY;
                        wheelPulse.Stop();
                        ApplyScrollY((int)Math.Round(currentY));
                        return true;
                    }
                    ApplyScrollY((int)Math.Round(currentY));
                    wheelPulse.Start();
                    return true;
                }

                protected override void OnMouseWheel(MouseEventArgs e)
                {
                    if (HandleWheel(e.Delta))
                    {
                        var he = e as HandledMouseEventArgs;
                        if (he != null) he.Handled = true;
                        return;
                    }
                    base.OnMouseWheel(e);
                }

                protected override void OnScroll(ScrollEventArgs se)
                {
                    StopScroll();
                    var u = UserScrolled;
                    if (u != null) u();
                    base.OnScroll(se);
                    var ch = ScrollPositionChanged;
                    if (ch != null) ch();
                }

                protected override void Dispose(bool disposing)
                {
                    if (disposing) wheelPulse.Dispose();
                    base.Dispose(disposing);
                }
            }

            // { id, title, glyph, sidebar group, tile color (Ink.Labels key) }; the Deskmate card leads
            static readonly string[][] Sections =
            {
                new[] { "about", "Deskmate", "\u0001", "0", "" },
                new[] { "general", "Umum", "\uE713", "1", "slate" },
                new[] { "look", "Tampilan", "\uE790", "1", "violet" },
                new[] { "island", "Island", "\uE737", "1", "sky" },
                new[] { "dock", "Dock & Taskbar", "\uE90E", "1", "emerald" },
                new[] { "messages", "Notifikasi", "\uE8BD", "2", "coral" },
                new[] { "work", "Tugas & Kalender", "\uE73A", "2", "amber" },
                new[] { "remind", "Cuaca & Pengingat", "\uEA8F", "2", "emerald" },
                new[] { "ai", "AI & Dikte", "\uE8F2", "3", "violet" },
                new[] { "agents", "Agen Coding", "\uE756", "3", "slate" },
                new[] { "ingat", "Ingatan", "\uE81C", "3", "sky" },
                new[] { "files", "Musik & Berkas", "\uE7B8", "3", "rose" },
                new[] { "system", "Perangkat & HP", "\uE9D9", "3", "sky" },
                new[] { "game", "Gamifikasi", "\uE7FC", "4", "amber" },
                new[] { "keys", "Pintasan & Aksesibilitas", "\uE765", "4", "slate" },
            };

            // Pages that merge builders; later parts get a part title
            static readonly Dictionary<string, string[]> Parts = new Dictionary<string, string[]>
            {
                { "island", new[] { "island", "tabs" } },
                { "game", new[] { "combo", "pet" } },
                { "work", new[] { "work", "integrasi" } },
                { "ai", new[] { "ai", "dikte" } },
                { "system", new[] { "system", "phone" } },
            };

            static bool IsTabbedPage(string page) { return Parts.ContainsKey(page); }
            readonly Dictionary<string, string> activeSubTab = new Dictionary<string, string>();

            static readonly Dictionary<string, string> PartTitles = new Dictionary<string, string>
            {
                { "island", "Island" },
                { "tabs", "Tab dan kartu" },
                { "combo", "Ketikan" },
                { "pet", "Pet" },
                { "work", "Tugas & Fokus" },
                { "integrasi", "Integrasi dan kalender" },
                { "ai", "Layanan AI" },
                { "dikte", "Dikte dan rapat" },
                { "system", "Perangkat" },
                { "phone", "HP Android" },
            };

            // { glyph, tile color key, short subtitle } for each part of a merged page
            static readonly Dictionary<string, string[]> PartMeta = new Dictionary<string, string[]>
            {
                { "island", new[] { "\uE737", "sky", "Posisi, bentuk, ukuran, layar, perilaku, dan saat diam" } },
                { "tabs", new[] { "\uECA5", "violet", "Urutan tab panel dan kartu Ringkasan" } },
                { "combo", new[] { "\uE765", "amber", "Combo ketikan, efek suara, Fever Mode, XP, dan Sprint 30 detik" } },
                { "pet", new[] { "\uEB51", "emerald", "Hewan pendamping di dock, pet buatan sendiri, dan teman online" } },
                { "work", new[] { "\uE73A", "amber", "Daftar tugas lokal, catatan, fokus, dan prioritas harian" } },
                { "integrasi", new[] { "\uE71B", "sky", "Kulia, Notion, Todoist, iCal, dan Google Calendar" } },
                { "ai", new[] { "\uE8F2", "violet", "Penyedia teks, mesin suara, kunci API, dan model offline" } },
                { "dikte", new[] { "\uE720", "rose", "Tombol dikte, kamus, snippet, dan rekaman rapat" } },
                { "system", new[] { "\uE9D9", "sky", "HUD keyboard, baterai, flashdisk, unduhan, dan penjaga beban" } },
                { "phone", new[] { "\uE8EA", "emerald", "Hubungkan HP lewat Wi-Fi, kode QR, notifikasi, dan OTP" } },
            };

            static string[] PartsOf(string page) { string[] p; return Parts.TryGetValue(page, out p) ? p : new[] { page }; }

            static readonly Dictionary<string, string> SectionNotes = new Dictionary<string, string>
            {
                { "about", "Versi, pembaruan, dan tur" },
                { "general", "Bahasa, jam, startup, dan data" },
                { "look", "Tema, material, dan warna aksen" },
                { "island", "Letak, ukuran, perilaku, dan tab" },
                { "dock", "Bar aplikasi atau pengganti taskbar" },
                { "messages", "Notifikasi, VIP, dan Senyap" },
                { "work", "Tugas, fokus, catatan, dan integrasi" },
                { "remind", "Cuaca, sholat, minum, dan peregangan" },
                { "ai", "Layanan AI, dikte, dan rapat" },
                { "agents", "Claude Code, Codex, dan lainnya" },
                { "ingat", "Cari dan tanya yang sudah kamu kerjakan" },
                { "files", "Lirik, rak, clipboard, dan Downloads" },
                { "system", "HUD, baterai, flashdisk, dan HP" },
                { "game", "Combo ketikan, XP, dan pet" },
                { "keys", "Pintasan, pembaca layar, dan gerak" },
            };

            static string AliasOf(string id)
            {
                switch (id)
                {
                    case "kulia": return "integrasi";
                    case "packs": return "look";
                    case "behave":
                    case "idle": return "island";
                    case "home": return "tabs";
                    case "music": return "files";
                    case "access": return "keys";
                    case "overview":
                    case "cat:0": return "general";
                    case "cat:1": return "look";
                    case "cat:2": return "island";
                    case "cat:3": return "dock";
                    case "cat:4": return "work";
                    case "gamification": return "game";
                    case "cat:5": return "about";
                }
                return id;
            }

            // Any id, old or new, to the sidebar page that shows it
            static string NormalizeSection(string id)
            {
                if (string.IsNullOrEmpty(id)) return "general";
                id = AliasOf(id);
                foreach (var kv in Parts) if (Array.IndexOf(kv.Value, id) >= 0) return kv.Key;
                foreach (var s in Sections) if (s[0] == id) return id;
                return "general";
            }
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
            [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
            [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr rgn, uint flags);
            [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point pt);
            [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
            const int WmSetRedraw = 0x000B, WmMouseWheel = 0x020A;
            const uint GaRoot = 2;
            const uint RdwInvalidate = 0x1, RdwErase = 0x4, RdwAllChildren = 0x80, RdwUpdateNow = 0x100, RdwFrame = 0x400;

            // Routes mouse wheel and touchpad scroll directly to hub or content whenever the cursor is over
            // Settings, even if focus sits on the search box, a button, or a newly hidden panel.
            sealed class WheelFilter : IMessageFilter
            {
                readonly PrefsWindow owner;
                public WheelFilter(PrefsWindow owner) { this.owner = owner; }

                public bool PreFilterMessage(ref Message m)
                {
                    if (m.Msg != WmMouseWheel) return false;
                    if (owner.IsDisposed || !owner.Visible || !owner.Enabled || !owner.IsHandleCreated) return false;
                    int lp = unchecked((int)(long)m.LParam);
                    var screenPt = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
                    IntPtr overHwnd = WindowFromPoint(screenPt);
                    if (overHwnd == IntPtr.Zero || GetAncestor(overHwnd, GaRoot) != owner.Handle) return false;
                    Control over = Control.FromHandle(overHwnd);
                    for (Control cur = over; cur != null && cur != owner; cur = cur.Parent)
                    {
                        if (cur is CitySuggest || cur is ListBox) return false;
                        var tb = cur as TextBoxBase;
                        if (tb != null && tb.Multiline) return false;
                    }
                    int delta = (short)(((long)m.WParam >> 16) & 0xFFFF);
                    if (delta == 0) return false;
                    if (owner.inHub && owner.hub.Visible)
                    {
                        Point hp = owner.hub.PointToClient(screenPt);
                        if (!owner.hub.ClientRectangle.Contains(hp)) return false;
                        owner.hub.HandleWheel(delta, hp);
                        return true;
                    }
                    if (!owner.inHub && owner.content.Visible)
                    {
                        Point cp = owner.content.PointToClient(screenPt);
                        if (!owner.content.ClientRectangle.Contains(cp)) return false;
                        return owner.content.HandleWheel(delta);
                    }
                    return false;
                }
            }

            readonly WheelFilter wheelFilter;
            bool wheelFilterAdded;

            void EnsureWheelFilter(bool on)
            {
                if (on)
                {
                    if (!wheelFilterAdded && wheelFilter != null)
                    {
                        Application.AddMessageFilter(wheelFilter);
                        wheelFilterAdded = true;
                    }
                }
                else if (wheelFilterAdded)
                {
                    Application.RemoveMessageFilter(wheelFilter);
                    wheelFilterAdded = false;
                }
            }

            public PrefsWindow(Island island)
            {
                this.island = island;
                settings = island.settings;
                wheelFilter = new WheelFilter(this);
                Text = Lang.T("Pengaturan Deskmate");
                StartPosition = FormStartPosition.Manual;
                Icon = island.tray != null ? island.tray.Icon : null;
                preview.Tick += delegate { preview.Stop(); island.PreviewLayout(false); };
                FormClosed += delegate { EnsureWheelFilter(false); preview.Stop(); FinishPageEntrance(); content.StopScroll(); settings.FlushSave(); island.PreviewLayout(false); };
                content.UserScrolled += delegate { partJumpActive = false; FinishPageEntrance(); };
                content.ScrollPositionChanged += delegate { SyncPartNavFromScroll(); };
                search.BorderStyle = BorderStyle.None;
                searchTimer.Tick += delegate { ApplySearch(); };
                search.TextChanged += delegate
                {
                    searchTimer.Stop();
                    if (building) return;
                    PlaceSearchBox();
                    Invalidate(Rectangle.Ceiling(SearchWell()));
                    string query = search.Text.Trim();
                    if (query.Length == 0) ApplySearch();
                    else if (query != appliedSearch) searchTimer.Start();
                };
                search.GotFocus += delegate { PlaceSearchBox(); Invalidate(TopBarRect()); };
                search.LostFocus += delegate { PlaceSearchBox(); Invalidate(TopBarRect()); };
                hub.Picked += id => EnterSection(id, null, true);
                search.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Enter && searchTimer.Enabled)
                    {
                        ApplySearch();
                        e.SuppressKeyPress = true;
                    }
                    else if (e.KeyCode == Keys.Escape && search.Text.Length > 0)
                    {
                        search.Text = "";
                        e.SuppressKeyPress = true;
                    }
                };
                hub.Visible = true;
                content.Visible = false;
                Controls.Add(search);
                Controls.Add(hub);
                Controls.Add(content);
                Controls.Add(pageTransition);
            }

            void EnterSection(string id, string part, bool animate, int dir = 1)
            {
                string next = NormalizeSection(id);
                if (!inHub && section != "search" && section != next)
                {
                    navBack.Push(section);
                    navForward.Clear();
                }
                inHub = false;
                section = next;
                focusPart = part;
                building = true;
                appliedSearch = "";
                search.Text = "";
                building = false;
                hub.Visible = false;
                content.Visible = true;
                animateNextFill = animate;
                nextEntranceDir = dir;
                PlaceSearchBox();
                Invalidate(TopBarRect());
                if (IsHandleCreated) Fill();
            }

            void ShowHub(bool animate)
            {
                FinishPageEntrance();
                content.StopScroll();
                navBack.Clear();
                navForward.Clear();
                inHub = true;
                building = true;
                appliedSearch = "";
                search.Text = "";
                building = false;
                content.Visible = false;
                hub.Visible = true;
                if (!hub.HasCards) BindHub(section);
                else hub.UpdateStatuses(HubStatus);
                if (animate && IsHandleCreated && Visible) hub.PlayEntrance(section);
                PlaceSearchBox();
                Invalidate(TopBarRect());
                if (IsHandleCreated && Visible) hub.Focus();
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                if (inHub)
                {
                    hub.PlayEntrance(section);
                    hub.Focus();
                }
                BeginInvoke(new Action(delegate { island.OfferWhatsNew(this); }));
            }

            string selectedNotifAppId, selectedNotifAppName;

            public void ShowNotifApp(string id, string name)
            {
                selectedNotifAppId = id;
                selectedNotifAppName = name;
                Go("messages");
                content.AutoScrollPosition = Point.Empty;
            }

            public void RefreshNotifApps()
            {
                if (searchTimer.Enabled || inHub || (section != "messages" && section != "search")) return;
                var at = content.AutoScrollPosition;
                Fill();
                content.AutoScrollPosition = new Point(-at.X, -at.Y);
            }

            public void Go(string id)
            {
                if (id == "hub")
                {
                    ShowHub(false);
                    return;
                }
                inHub = false;
                section = NormalizeSection(id);
                focusPart = string.IsNullOrEmpty(id) ? null : AliasOf(id);
                building = true;
                appliedSearch = "";
                search.Text = "";
                building = false;
                hub.Visible = false;
                content.Visible = true;
                PlaceSearchBox();
                Invalidate(TopBarRect());
                if (IsHandleCreated) Fill();
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                EnsureWheelFilter(true);
                var area = Screen.FromHandle(Handle).WorkingArea;
                int chromeW = Width - ClientSize.Width, chromeH = Height - ClientSize.Height;
                float wantW = 960, wantH = 700;
                initializingHandle = true;
                try
                {
                    Size = new Size((int)Math.Min(wantW * Ui + chromeW, area.Width - 40), (int)Math.Min(wantH * Ui + chromeH, area.Height - 40));
                    MinimumSize = new Size((int)(680 * Ui), (int)(460 * Ui));
                    Location = new Point(area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);
                }
                finally { initializingHandle = false; }
                Relayout();
            }

            protected override void OnHandleDestroyed(EventArgs e)
            {
                EnsureWheelFilter(false);
                base.OnHandleDestroyed(e);
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                if (!IsHandleCreated || initializingHandle) return;
                Place();
                if (inHub)
                {
                    hub.Invalidate();
                }
                else
                {
                    if (content.Controls.Count == 0) Fill();
                    else ReflowContent();
                }
            }

            // Reposition existing page controls on window resize without destroying or losing scroll/state
            void ReflowContent(bool force = false)
            {
                FinishPageEntrance();
                int room = content.Width - SystemInformation.VerticalScrollBarWidth;
                int newRowW = Math.Max((int)(280 * Ui), Math.Min((int)(840 * Ui), room - (int)(52 * Ui)));
                int newLeft = Math.Max((int)(26 * Ui), (room - newRowW) / 2);
                if (!force && newRowW == rowW && newLeft == left) return;
                rowW = newRowW;
                left = newLeft;
                content.SuspendLayout();
                int heightChange = 0;
                foreach (Control c in content.Controls)
                {
                    c.Top += heightChange;
                    var head = c as PageHeader;
                    if (head != null)
                    {
                        int oldH = head.Height;
                        head.SetBounds(left, head.Top, rowW, head.PreferredHeight(Ui, rowW));
                        heightChange += head.Height - oldH;
                        head.Invalidate();
                        continue;
                    }
                    var cap = c as DeckCaption;
                    if (cap != null)
                    {
                        int oldH = cap.Height;
                        cap.Left = left;
                        cap.Reflow(rowW);
                        heightChange += cap.Height - oldH;
                        continue;
                    }
                    var banner = c as PartBanner;
                    if (banner != null)
                    {
                        int oldH = banner.Height;
                        int top;
                        if (banner.Tag is string && partTop.TryGetValue((string)banner.Tag, out top) && top > 0)
                            partTop[(string)banner.Tag] = top + heightChange;
                        banner.Left = left;
                        banner.Reflow(rowW);
                        heightChange += banner.Height - oldH;
                        continue;
                    }
                    var foot = c as SubMenuFooter;
                    if (foot != null) { foot.Left = left; foot.Width = rowW; foot.Invalidate(); continue; }
                    var empty = c as SearchEmptyCard;
                    if (empty != null) { empty.Left = left; empty.Width = rowW; continue; }
                    if (c == partNav || c is KitButton) { c.Left = left; if (c == partNav) c.Width = rowW; continue; }
                    var g = c as KitGroup;
                    if (g != null)
                    {
                        g.Left = left;
                        g.Width = rowW;
                        int top = 0;
                        foreach (Control child in g.Controls)
                        {
                            var r = child as KitRow;
                            if (r == null) continue;
                            r.Width = rowW;
                            r.Top = top;
                            LayoutRow(r);
                            top += r.Height;
                        }
                        heightChange += top - g.Height;
                        g.Height = top;
                        g.Invalidate(true);
                        continue;
                    }
                    var lbl = c as Label;
                    if (lbl != null && lbl.Tag is int)
                    {
                        lbl.Left = left + (int)lbl.Tag;
                        int oldH = lbl.Height;
                        SizeNote(lbl);
                        heightChange += lbl.Height - oldH;
                    }
                }
                y += heightChange;
                content.ResumeLayout();
            }

            // Rebuild current page content in place (preserving scroll) without clearing searchIndex
            void RefreshContent()
            {
                if (!IsHandleCreated || IsDisposed) return;
                if (inHub)
                {
                    hub.UpdateStatuses(HubStatus);
                    return;
                }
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

            void BindHub(string focusId)
            {
                var decks = new[]
                {
                    Lang.T("Dasar & tampilan"),
                    Lang.T("Harian"),
                    Lang.T("AI & agen"),
                    Lang.T("Bermain & info"),
                };
                // Deck order: hero pair leads, everyday settings stay in the first two decks
                var spec = new[]
                {
                    // Deck 0: hero pair, then Dock, Umum, and keys side by side
                    new object[] { "look", 0, true, false, true },
                    new object[] { "island", 0, true, false, false },
                    new object[] { "dock", 0, false, false, false },
                    new object[] { "general", 0, false, false, false },
                    new object[] { "keys", 0, false, false, false },
                    // Deck 1: daily
                    new object[] { "messages", 1, false, false, false },
                    new object[] { "work", 1, false, false, false },
                    new object[] { "remind", 1, false, false, false },
                    new object[] { "files", 1, false, false, false },
                    new object[] { "system", 1, false, false, false },
                    // Deck 2: AI featured (2/3) + Agents (1/3), then Memory
                    new object[] { "ai", 2, true, false, false },
                    new object[] { "agents", 2, false, false, false },
                    new object[] { "ingat", 2, false, false, false },
                    // Deck 3: play and about
                    new object[] { "game", 3, false, false, false },
                    new object[] { "about", 3, false, false, false },
                };
                var cards = new List<SettingsHub.Card>();
                for (int i = 0; i < spec.Length; i++)
                {
                    string id = (string)spec[i][0];
                    string[] sec = FindSection(id);
                    if (sec == null) continue;
                    string note;
                    SectionNotes.TryGetValue(id, out note);
                    cards.Add(new SettingsHub.Card
                    {
                        Id = id,
                        Title = Lang.T(sec[1]),
                        Subtitle = note != null ? Lang.T(note) : "",
                        Status = HubStatus(id),
                        Glyph = sec[2].Length > 0 ? sec[2][0] : '\uE713',
                        TileKey = sec[4],
                        Deck = (int)spec[i][1],
                        Featured = (bool)spec[i][2],
                        Wide = (bool)spec[i][3],
                        ShowPaletteDots = (bool)spec[i][4],
                    });
                }
                hub.Bind(cards, decks, focusId);
            }

            static string[] FindSection(string id)
            {
                for (int i = 0; i < Sections.Length; i++)
                    if (Sections[i][0] == id) return Sections[i];
                return null;
            }

            // Real-time live status badge for each Hub card (zero filler stats)
            string HubStatus(string id)
            {
                switch (id)
                {
                    case "look":
                    {
                        string stName = Ink.Tactile ? Lang.T("Taktil") : Lang.T("Kalem");
                        string theme = island.ThemeMode();
                        string tName = theme == "terang" ? Lang.T("Terang") : theme == "gelap" ? Lang.T("Gelap") : Lang.T("Sistem");
                        string mat = settings.Get("material", "frost");
                        string mName = mat == "solid" ? "Solid" : mat == "liquid" ? "Liquid" : mat == "clear" ? Lang.T("Bening") : mat == "calm" ? Lang.T("Kalem") : "Frost";
                        return stName + " · " + tName + " · " + mName;
                    }
                    case "island":
                    {
                        string mode = settings.Get("mini", "auto");
                        return mode == "always" ? Lang.T("Mini") : mode == "off" ? Lang.T("Penuh") : Lang.T("Otomatis");
                    }
                    case "dock":
                    {
                        bool on = settings.GetBool("dockbar.on", false);
                        if (!on) return Lang.T("Mati");
                        return settings.GetBool("dockbar.replace", false) ? Lang.T("Ganti taskbar") : Lang.T("Aktif");
                    }
                    case "general":
                        return (Lang.English ? "English" : "Indonesia") + " · " + (settings.GetBool("clock.24", true) ? Lang.T("24 jam") : Lang.T("12 jam"));
                    case "messages":
                        return settings.GetBool("notif", true) ? Lang.T("Aktif") : Lang.T("Mati");
                    case "work":
                    case "agents":
                    case "files":
                    case "system":
                        // No single live state worth a pill
                        return "";
                    case "remind":
                    {
                        string city = Cities.NameOf(settings.Get("pray.city", ""));
                        if (!string.IsNullOrEmpty(city)) return city;
                        return settings.GetBool("pray", false) ? Lang.T("Aktif") : "";
                    }
                    case "ai": return settings.GetBool("dictate", false) ? Lang.T("Dikte aktif") : "";
                    case "ingat":
                        return settings.GetBool("ingat", false) ? Lang.T("Aktif") : Lang.T("Mati");
                    case "game":
                    {
                        bool combo = settings.GetBool("keys.combo", false);
                        bool pet = settings.GetBool("pet.on", false);
                        if (combo && pet) return "Combo · Pet";
                        if (combo) return "Combo";
                        if (pet) return "Pet";
                        return Lang.T("Mati");
                    }
                    case "keys":
                    {
                        string feel = settings.Get("motion.feel", "bawaan");
                        return feel == "lincah" ? Lang.T("Lincah") : feel == "tenang" ? Lang.T("Tenang") : Lang.T("Bawaan");
                    }
                    case "about":
                        return "v" + AppVersion;
                }
                return "";
            }

            // Page builder: title, then groups of rows

            float y;
            int rowW, left;

            void Fill()
            {
                if (!IsHandleCreated) return;
                bool doEntrance = animateNextFill;
                animateNextFill = false;
                FinishPageEntrance();
                content.StopScroll();
                building = true;
                bool freeze = content.IsHandleCreated && content.Visible && !redrawFrozen;
                if (freeze) { redrawFrozen = true; SendMessage(content.Handle, WmSetRedraw, IntPtr.Zero, null); }
                try
                {
                    content.SuspendLayout();
                    var old = new List<Control>();
                    foreach (Control c in content.Controls) old.Add(c);
                    content.Controls.Clear();
                    foreach (var c in old) c.Dispose();
                    tabFocus.Clear();
                    content.AutoScrollPosition = Point.Empty;
                    // Outer width: the old page's scrollbar must not narrow rows. One centred column, at most 840
                    int room = content.Width - SystemInformation.VerticalScrollBarWidth;
                    rowW = Math.Max((int)(280 * Ui), Math.Min((int)(840 * Ui), room - (int)(52 * Ui)));
                    left = Math.Max((int)(26 * Ui), (room - rowW) / 2);
                    y = Ink.Sp20 * Ui;
                    partTop.Clear();
                    partNav = null;
                    partJumpActive = false;
                    activeHeader = null;
                    activeGroupTile = SectionTileColor(section);
                    activeParts = new string[0];
                    if (section == "search") FillSearch(appliedSearch);
                    else
                    {
                        section = NormalizeSection(section);
                        activeGroupTile = SectionTileColor(section);
                        Head(section);
                        var parts = PartsOf(section);
                        activeParts = parts;
                        if (IsTabbedPage(section) && parts.Length > 1)
                        {
                            string curTab = null;
                            if (!string.IsNullOrEmpty(focusPart) && Array.IndexOf(parts, focusPart) >= 0) curTab = focusPart;
                            else if (!activeSubTab.TryGetValue(section, out curTab) || Array.IndexOf(parts, curTab) < 0) curTab = parts[0];
                            activeSubTab[section] = curTab;
                            int tabIdx = Math.Max(0, Array.IndexOf(parts, curTab));
                            AddPartSwitcher(parts, tabIdx);
                            BuildTabbedPart(curTab);
                        }
                        else
                        {
                            if (parts.Length > 1) AddPartSwitcher(parts, 0);
                            for (int i = 0; i < parts.Length; i++)
                            {
                                partTop[parts[i]] = i == 0 ? 0 : Math.Max(0, (int)(y + Ink.Sp8 * Ui));
                                string[] meta;
                                if (PartMeta.TryGetValue(parts[i], out meta) && meta != null && meta[1].Length > 0)
                                {
                                    var pt = Ink.Label(meta[1], true);
                                    if (!pt.IsEmpty) activeGroupTile = pt;
                                }
                                string title;
                                if (parts.Length > 1 && PartTitles.TryGetValue(parts[i], out title))
                                    PartTitle(parts[i], Lang.T(title), i > 0);
                                Build(parts[i], new List<KitRow>(), true);
                            }
                            AddSubMenuFooter(section);
                        }
                    }
                    // Room under the last group
                    var spacer = new Panel { Location = new Point(0, (int)y), Size = new Size(1, (int)(Ink.Sp16 * Ui)), BackColor = KitInk.Window };
                    content.Controls.Add(spacer);
                    content.ResumeLayout();
                    // A caller named a later part of this page: start there, once
                    int at;
                    bool jumped = false;
                    if (!IsTabbedPage(section) && focusPart != null && focusPart != PartsOf(section)[0] && partTop.TryGetValue(focusPart, out at))
                    {
                        // WinForms scrolls only children that have a window; make them all first
                        foreach (Control c in content.Controls) if (!c.IsHandleCreated) { var h = c.Handle; }
                        content.AutoScrollPosition = new Point(0, at);
                        int idx = Array.IndexOf(activeParts, focusPart);
                        if (partNav != null && idx >= 0) { syncingPartNav = true; partNav.Selected = idx; syncingPartNav = false; }
                        jumped = true;
                    }
                    focusPart = null;
                    bool wantEntrance = doEntrance && !jumped && Visible && !Anim.Reduced;
                    if (freeze)
                    {
                        redrawFrozen = false;
                        SendMessage(content.Handle, WmSetRedraw, (IntPtr)1, null);
                        if (wantEntrance) StartPageEntrance(null, nextEntranceDir);
                        RedrawWindow(content.Handle, IntPtr.Zero, IntPtr.Zero,
                            wantEntrance ? (RdwErase | RdwFrame | RdwInvalidate | RdwAllChildren) : (RdwErase | RdwFrame | RdwInvalidate | RdwAllChildren | RdwUpdateNow));
                        freeze = false;
                    }
                    else if (wantEntrance) StartPageEntrance(null, nextEntranceDir);
                }
                finally
                {
                    building = false;
                    if (freeze)
                    {
                        redrawFrozen = false;
                        SendMessage(content.Handle, WmSetRedraw, (IntPtr)1, null);
                        RedrawWindow(content.Handle, IntPtr.Zero, IntPtr.Zero, RdwErase | RdwFrame | RdwInvalidate | RdwAllChildren | RdwUpdateNow);
                    }
                }
            }

            // Lightweight single-bitmap viewport slide+fade: controls stay at final positions with zero HWND thrash
            void StartPageEntrance(Control afterControl = null, int slideDir = 1)
            {
                FinishPageEntrance();
                if (IsDisposed || !Visible || !content.Visible || Anim.Reduced) return;
                int clipTop = afterControl != null ? Math.Max(0, afterControl.Bottom) : 0;
                int vw = content.ClientSize.Width;
                int vh = content.ClientSize.Height - clipTop;
                if (vw < 24 || vh < 24) return;
                Bitmap snap = null;
                try
                {
                    snap = new Bitmap(vw, vh, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using (var sg = Graphics.FromImage(snap))
                    {
                        sg.Clear(KitInk.Window);
                        SkiaKit.DrawDeskPaperPattern(sg, new Rectangle(0, 0, vw, vh), Ui, content.AutoScrollPosition.X, content.AutoScrollPosition.Y - clipTop);
                        foreach (Control c in content.Controls)
                        {
                            if (!c.Visible || c.Width <= 0 || c.Height <= 0) continue;
                            if (c.Bottom <= clipTop || c.Top >= content.ClientSize.Height) continue;
                            if (!c.IsHandleCreated) { var h = c.Handle; }
                            int dstY = c.Top - clipTop;
                            if (c.Left >= 0 && dstY >= 0 && c.Right <= vw && dstY + c.Height <= vh)
                            {
                                c.DrawToBitmap(snap, new Rectangle(c.Left, dstY, c.Width, c.Height));
                            }
                            else
                            {
                                using (var cb = new Bitmap(c.Width, c.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                                {
                                    c.DrawToBitmap(cb, new Rectangle(0, 0, c.Width, c.Height));
                                    sg.DrawImageUnscaled(cb, c.Left, dstY);
                                }
                            }
                        }
                    }
                    float offset = Math.Max(10f, 14f * Ui);
                    var bounds = new Rectangle(content.Left, content.Top + clipTop, vw, vh);
                    pageTransition.Play(snap, bounds, slideDir, offset);
                    snap = null;
                }
                catch (Exception)
                {
                    if (snap != null) snap.Dispose();
                }
            }

            void FinishPageEntrance()
            {
                pageTransition.Stop();
            }

            // Display changes only rebuild the visible display page; other pages keep their controls.
            internal void RefreshDisplayPicker()
            {
                if (IsDisposed || !Visible || building || inHub || section != "island") return;
                Fill();
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keys)
            {
                if (keys == (Keys.Control | Keys.F))
                {
                    search.Focus();
                    search.SelectAll();
                    return true;
                }
                if (keys == (Keys.Alt | Keys.Left))
                {
                    if (navBack.Count > 0)
                    {
                        string prev = navBack.Pop();
                        if (!inHub && section != "search") navForward.Push(section);
                        NavigateHistory(prev, -1);
                        return true;
                    }
                    if (!inHub)
                    {
                        ShowHub(true);
                        return true;
                    }
                }
                if (keys == (Keys.Alt | Keys.Right) && navForward.Count > 0)
                {
                    string next = navForward.Pop();
                    if (!inHub && section != "search") navBack.Push(section);
                    NavigateHistory(next, 1);
                    return true;
                }
                if (keys == Keys.Escape)
                {
                    if (search.Focused)
                    {
                        if (search.Text.Length > 0) search.Text = "";
                        else if (inHub) hub.Focus();
                        else content.Focus();
                        return true;
                    }
                    if (!inHub && !(ActiveControl is TextBoxBase) && !(ActiveControl is KitHotkey))
                    {
                        ShowHub(true);
                        return true;
                    }
                }
                return base.ProcessCmdKey(ref msg, keys);
            }

            void NavigateHistory(string target, int dir = 1)
            {
                inHub = false;
                section = NormalizeSection(target);
                focusPart = null;
                building = true;
                appliedSearch = "";
                search.Text = "";
                building = false;
                hub.Visible = false;
                content.Visible = true;
                PlaceSearchBox();
                Invalidate(TopBarRect());
                animateNextFill = true;
                nextEntranceDir = dir;
                Fill();
            }

            void BuildTabbedPart(string partId)
            {
                string[] meta;
                if (PartMeta.TryGetValue(partId, out meta) && meta != null && meta[1].Length > 0)
                {
                    var pt = Ink.Label(meta[1], true);
                    if (!pt.IsEmpty) activeGroupTile = pt;
                }
                Build(partId, new List<KitRow>(), true);
                AddSubMenuFooter(section);
            }

            void SwitchTabbedContent(string partId, int slideDir = 1)
            {
                if (!IsHandleCreated || IsDisposed || partNav == null || partNav.IsDisposed) return;
                FinishPageEntrance();
                content.StopScroll();
                building = true;
                bool freeze = content.IsHandleCreated && content.Visible && !redrawFrozen;
                if (freeze) { redrawFrozen = true; SendMessage(content.Handle, WmSetRedraw, IntPtr.Zero, null); }
                try
                {
                    content.SuspendLayout();
                    content.AutoScrollPosition = Point.Empty;
                    int keepIdx = content.Controls.IndexOf(partNav);
                    var drop = new List<Control>();
                    for (int i = keepIdx + 1; i < content.Controls.Count; i++) drop.Add(content.Controls[i]);
                    foreach (var c in drop) { content.Controls.Remove(c); c.Dispose(); }
                    y = partNav.Bottom + Ink.Sp16 * Ui;
                    BuildTabbedPart(partId);
                    var spacer = new Panel { Location = new Point(0, (int)y), Size = new Size(1, (int)(Ink.Sp16 * Ui)), BackColor = KitInk.Window };
                    content.Controls.Add(spacer);
                    content.ResumeLayout();
                    bool wantEntrance = Visible && !Anim.Reduced;
                    if (freeze)
                    {
                        redrawFrozen = false;
                        SendMessage(content.Handle, WmSetRedraw, (IntPtr)1, null);
                        if (wantEntrance) StartPageEntrance(partNav, slideDir);
                        RedrawWindow(content.Handle, IntPtr.Zero, IntPtr.Zero,
                            wantEntrance ? (RdwErase | RdwFrame | RdwInvalidate | RdwAllChildren) : (RdwErase | RdwFrame | RdwInvalidate | RdwAllChildren | RdwUpdateNow));
                        freeze = false;
                    }
                    else if (wantEntrance) StartPageEntrance(partNav, slideDir);
                }
                finally
                {
                    building = false;
                    if (freeze)
                    {
                        redrawFrozen = false;
                        SendMessage(content.Handle, WmSetRedraw, (IntPtr)1, null);
                        RedrawWindow(content.Handle, IntPtr.Zero, IntPtr.Zero, RdwErase | RdwFrame | RdwInvalidate | RdwAllChildren | RdwUpdateNow);
                    }
                }
            }

            // Icon-enhanced spring-gliding chapter bar right below the Hero banner on merged pages
            void AddPartSwitcher(string[] parts, int initialSelected)
            {
                var labels = new string[parts.Length];
                var glyphs = new char[parts.Length];
                var tiles = new Color[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                {
                    string t;
                    labels[i] = PartTitles.TryGetValue(parts[i], out t) ? Lang.T(t) : parts[i];
                    string[] meta;
                    if (PartMeta.TryGetValue(parts[i], out meta) && meta != null)
                    {
                        glyphs[i] = meta[0].Length > 0 ? meta[0][0] : '\0';
                        tiles[i] = meta[1].Length > 0 ? Ink.Label(meta[1], true) : KitInk.Accent;
                    }
                    else
                    {
                        glyphs[i] = '\0';
                        tiles[i] = KitInk.Accent;
                    }
                }
                int h = (int)Math.Ceiling(FitLine(38 * Ui, Ink.Semi(12.5f * Ui), 14 * Ui));
                int lastIdx = initialSelected;
                var nav = new PartTabStrip { Labels = labels, Glyphs = glyphs, Tiles = tiles, Selected = initialSelected };
                nav.SetBounds(left, (int)(y - Ink.Sp8 * Ui), rowW, h);
                nav.Changed += idx =>
                {
                    if (building || syncingPartNav || idx < 0 || idx >= parts.Length) return;
                    int dir = idx >= lastIdx ? 1 : -1;
                    lastIdx = idx;
                    if (IsTabbedPage(section))
                    {
                        activeSubTab[section] = parts[idx];
                        SwitchTabbedContent(parts[idx], dir);
                        return;
                    }
                    int targetY;
                    if (!partTop.TryGetValue(parts[idx], out targetY)) return;
                    partJumpActive = true;
                    foreach (Control c in content.Controls) if (!c.IsHandleCreated) { var hnd = c.Handle; }
                    content.SmoothScrollTo(targetY);
                };
                partNav = nav;
                content.Controls.Add(nav);
                y = nav.Bottom + Ink.Sp16 * Ui;
            }

            void SyncPartNavFromScroll()
            {
                if (partNav == null || partNav.IsDisposed || activeParts.Length < 2 || building || partJumpActive || content.IsProgrammaticScrolling || IsTabbedPage(section)) return;
                int scrollY = -content.AutoScrollPosition.Y;
                int maxScroll = Math.Max(0, content.VerticalScroll.Maximum - content.VerticalScroll.LargeChange + 1);
                int best = 0;
                int threshold = (int)(90 * Ui);
                for (int i = 1; i < activeParts.Length; i++)
                {
                    int py;
                    if (partTop.TryGetValue(activeParts[i], out py))
                    {
                        int trigger = maxScroll > 0 ? Math.Min(py, maxScroll) : py;
                        if (scrollY + threshold >= trigger) best = i;
                    }
                }
                if (partNav.Selected != best)
                {
                    syncingPartNav = true;
                    partNav.Selected = best;
                    syncingPartNav = false;
                }
            }
        }
    }
}
