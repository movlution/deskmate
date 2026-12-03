using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Deskmate
{
    // Lock, sleep, sign out, restart, shut down
    static class SessionPower
    {
        [DllImport("user32.dll")] static extern bool LockWorkStation();
        [DllImport("user32.dll")] static extern bool ExitWindowsEx(uint flags, uint reason);
        [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);

        public static void Lock() { LockWorkStation(); }
        public static void Sleep() { SetSuspendState(false, false, false); }
        public static void SignOut() { ExitWindowsEx(0, 0); }
        public static void Restart() { Run("/r /t 0"); }
        public static void ShutDown() { Run("/s /t 0"); }

        // Apps still get their chance to save or object
        static void Run(string args)
        {
            try { Process.Start(new ProcessStartInfo("shutdown.exe", args) { UseShellExecute = false, CreateNoWindow = true }); }
            catch (Exception ex) { Log.Write("power: " + ex.Message); }
        }
    }

    partial class Island
    {
        // Start: minimalist single-column app launcher above the dock.
        // Search leads at the top, followed by quiet Pinned / All / Recent views and a calm bottom shelf.
        sealed partial class StartCard : GlassSheet
        {
            static string cachedUserName, cachedPinsRaw;
            static Bitmap cachedAvatar;

            static bool cachedProfileLoaded, importing;
            static int loadingProfile;
            static volatile StartCard profileWaiter;

            // Mode tabs: 0 = Disematkan (Pinned + Recent + All), 1 = Semua (All Apps), 2 = Terbaru (Recent)
            int activeTab;
            bool sortFrequent;

            float scroll, scrollTo, allTop, recentTop, settingsTop, contentH;
            Bitmap avatar;
            string query = "", userName = "";
            int sel, hot = -1;
            bool loading, layoutDirty = true;

            // Keep exact field names for test harness / render_surfaces.ps1 compatibility
            List<AppEntry> pins = new List<AppEntry>(), recent = new List<AppEntry>();
            readonly List<StartSearchHit> hitsRanked = new List<StartSearchHit>();
            List<AppEntry> settingHits = new List<AppEntry>();
            readonly List<AppEntry> sortedCatalog = new List<AppEntry>();

            protected override float MinimumLayoutHeight { get { return 420f; } }
            protected override bool KeepAlive { get { return true; } }

            [DllImport("secur32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserNameEx(int format, StringBuilder name, ref int size);
            [DllImport("shell32.dll", EntryPoint = "#261", CharSet = CharSet.Unicode)] static extern int SHGetUserPicturePath(string user, uint flags, StringBuilder path, int len);

            public StartCard(Island isle, DockWindow dock) : base(isle, dock, "start", "Deskmate Start")
            {
                W = 580;
                H = 548;
            }

            protected override void Teardown()
            {
                if (profileWaiter == this) profileWaiter = null;
                iconRun = false;
                iconWake.Set();
                avatar = null;
                avatarClip.Dispose();
                imgFade.Dispose();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { iconRun = false; iconWake.Set(); }
                base.Dispose(disposing);
            }

            protected override void Opening(Rectangle mon, int barTop)
            {
                // A kept card opens fresh every time: full size, first tab, empty query, top of the list
                W = 580;
                H = 548;
                activeTab = 0;
                sortFrequent = false;
                query = "";
                sel = 0;
                hot = -1;
                scroll = scrollTo = 0;
                hitsRanked.Clear();
                iconPx = Math.Max(40, (int)Math.Ceiling(48 * scale));
                EnsureUsageLoaded();
                lock (profileGate)
                {
                    userName = cachedUserName ?? Environment.UserName;
                    avatar = cachedAvatar;
                }
                if (!cachedProfileLoaded)
                {
                    profileWaiter = this;
                    if (Interlocked.CompareExchange(ref loadingProfile, 1, 0) == 0)
                    {
                        Background(delegate
                        {
                            string u = UserName();
                            Bitmap av = Avatar();
                            lock (profileGate)
                            {
                                if (cachedAvatar != null && av != null) av.Dispose();
                                else if (cachedAvatar == null) cachedAvatar = av;
                                cachedUserName = u;
                                cachedProfileLoaded = true;
                                Interlocked.Exchange(ref loadingProfile, 0);
                            }
                            var w = profileWaiter;
                            if (w != null)
                            {
                                w.Post(delegate
                                {
                                    lock (profileGate)
                                    {
                                        w.userName = cachedUserName ?? Environment.UserName;
                                        w.avatar = cachedAvatar;
                                    }
                                    w.RequestRender();
                                });
                            }
                        });
                    }
                }
                if (iconThread == null)
                {
                    iconThread = new Thread(IconLoop) { IsBackground = true, Name = "start icons" };
                    iconThread.SetApartmentState(ApartmentState.STA);
                    var it = iconThread;
                    ThreadPool.QueueUserWorkItem(delegate { it.Start(); });
                }
                LoadCatalog();
                LoadPins();
                LoadRecent();
                layoutDirty = true;
            }

            static string UserName()
            {
                var sb = new StringBuilder(256);
                int size = sb.Capacity;
                if (GetUserNameEx(3, sb, ref size) && sb.Length > 0) return sb.ToString();
                return Environment.UserName;
            }

            // The account picture Windows shows, when there is one
            static Bitmap Avatar()
            {
                try
                {
                    var sb = new StringBuilder(520);
                    if (SHGetUserPicturePath(null, 0x80000000, sb, sb.Capacity) == 0 && System.IO.File.Exists(sb.ToString()))
                        using (var img = Image.FromFile(sb.ToString())) return new Bitmap(img, 96, 96);
                }
                catch (Exception) { }
                try
                {
                    string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
                    using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\" + sid))
                    {
                        string file = k == null ? null : (k.GetValue("Image96") ?? k.GetValue("Image192")) as string;
                        if (file != null && System.IO.File.Exists(file)) using (var img = Image.FromFile(file)) return new Bitmap(img, 96, 96);
                    }
                }
                catch (Exception) { }
                return null;
            }

            void Background(ThreadStart work)
            {
                var t = new Thread(delegate () { try { work(); } catch (Exception ex) { Log.Write("start: " + ex.Message); } }) { IsBackground = true, Name = "start load" };
                t.SetApartmentState(ApartmentState.STA);
                ThreadPool.QueueUserWorkItem(delegate { t.Start(); });
            }

            void Post(Action a)
            {
                try { if (!IsDisposed) BeginInvoke(a); } catch (Exception) { }
            }

            void ScrollTo(float y)
            {
                scrollTo = ClampScroll(y);
                if (Anim.Reduced) scroll = scrollTo;
                else Animate();
            }

            protected override bool Animating(float dt)
            {
                float d = scrollTo - scroll;
                if (Math.Abs(d) < 0.45f) { scroll = scrollTo; return false; }
                scroll += d * KitAnim.Decay(dt, 0.042f);
                return true;
            }

            string GhostSuffix()
            {
                if (hitsRanked.Count == 0 || query.Length == 0) return "";
                string top = hitsRanked[0].Entry.Name ?? "";
                if (top.Length > query.Length && top.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                    return top.Substring(query.Length);
                return "";
            }

            static int TileOf(string id)
            {
                int i;
                return id != null && id.Length > 1 && id[0] == 't' && int.TryParse(id.Substring(1), out i) ? i : -1;
            }

            protected override void HoverMoved(string id)
            {
                hot = TileOf(id);
            }

            void SwitchTab(int tab)
            {
                tab = ((tab % 3) + 3) % 3;
                if (activeTab == tab && query.Length == 0) return;
                activeTab = tab;
                scroll = scrollTo = 0;
                sel = 0;
                hot = -1;
                layoutDirty = true;
                RequestRender();
            }

            Tile ActiveTile()
            {
                int idx = hot >= 0 && hot < tiles.Count ? hot : (sel >= 0 && sel < tiles.Count ? sel : -1);
                return idx >= 0 ? tiles[idx] : null;
            }

            protected override void Clicked(string id, MouseButtons button)
            {
                int t = TileOf(id);
                if (t >= 0 && t < tiles.Count)
                {
                    sel = t;
                    if (button == MouseButtons.Right) TileMenu(tiles[t]);
                    else if (button == MouseButtons.Left) Launch(tiles[t].Entry, false);
                    return;
                }
                switch (id)
                {
                    case "tab_0": SwitchTab(0); break;
                    case "tab_1": SwitchTab(1); break;
                    case "tab_2": SwitchTab(2); break;
                    case "clear": SetQuery(""); break;
                    case "sort_toggle":
                        sortFrequent = !sortFrequent;
                        scroll = scrollTo = 0;
                        sel = 0;
                        layoutDirty = true;
                        RequestRender();
                        break;
                    case "toall": SwitchTab(1); break;
                    case "files": Open("search-ms:query=" + Uri.EscapeDataString(query.Trim()), null); Done(); break;
                    case "gear": Open("ms-settings:", null); Done(); break;
                    case "power": PowerMenu(); break;
                    case "me": AccountMenu(); break;
                }
            }

            protected override void Wheel(string id, int delta)
            {
                if (delta == 0) return;
                hot = -1;
                float step = -(delta / 120f) * 84f;
                if (Anim.Reduced || Math.Abs(delta) < 120)
                {
                    scroll = scrollTo = ClampScroll(scroll + step);
                    RequestRender();
                    return;
                }
                float next = ClampScroll(scrollTo + step);
                if (Math.Abs(next - scrollTo) < 0.01f && Math.Abs(next - scroll) < 0.5f) return;
                scrollTo = next;
                scroll += (scrollTo - scroll) * 0.28f;
                Animate();
                RequestRender();
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys key)
            {
                if (Leaving) return true;

                // Quick-launch Loadout slots 1..6 via Ctrl+1..6 or Alt+1..6
                Keys mods = key & Keys.Modifiers;
                Keys code = key & Keys.KeyCode;
                if ((mods == Keys.Control || mods == Keys.Alt) && code >= Keys.D1 && code <= Keys.D6)
                {
                    int slot = (int)(code - Keys.D1);
                    if (slot >= 0 && slot < pins.Count) { Launch(pins[slot], false); return true; }
                }

                switch (key)
                {
                    case Keys.Escape:
                        if (query.Length > 0) { SetQuery(""); return true; }
                        Done();
                        return true;
                    case Keys.Tab:
                        if (query.Length == 0) SwitchTab(activeTab + 1);
                        else
                        {
                            string ghost = GhostSuffix();
                            if (ghost.Length > 0) SetQuery(query + ghost);
                            else Pick(0, 1);
                        }
                        return true;
                    case Keys.Shift | Keys.Tab:
                        if (query.Length == 0) SwitchTab(activeTab - 1);
                        else Pick(0, -1);
                        return true;
                    case Keys.Enter:
                        var chosen = ActiveTile();
                        if (chosen != null) Launch(chosen.Entry, false);
                        else if (query.Trim().Length > 0) { Open("search-ms:query=" + Uri.EscapeDataString(query.Trim()), null); Done(); }
                        return true;
                    case Keys.Control | Keys.Shift | Keys.Enter:
                        var chosenAdmin = ActiveTile();
                        if (chosenAdmin != null) Launch(chosenAdmin.Entry, true);
                        return true;
                    case Keys.Left: Pick(-1, 0); return true;
                    case Keys.Right: Pick(1, 0); return true;
                    case Keys.Up: Pick(0, -1); return true;
                    case Keys.Down: Pick(0, 1); return true;
                    case Keys.Back:
                        if (query.Length > 0) SetQuery(query.Substring(0, query.Length - 1));
                        return true;
                    case Keys.Control | Keys.Back:
                        SetQuery("");
                        return true;
                    case Keys.Control | Keys.V:
                        try { if (Clipboard.ContainsText()) SetQuery(query + Clipboard.GetText().Replace("\r", " ").Replace("\n", " ")); } catch (Exception) { }
                        return true;
                }
                return base.ProcessCmdKey(ref msg, key);
            }

            protected override void OnKeyPress(KeyPressEventArgs e)
            {
                base.OnKeyPress(e);
                if (e.KeyChar < ' ' || Leaving) return;
                SetQuery(query + e.KeyChar);
                e.Handled = true;
            }

            void SetQuery(string q)
            {
                query = q.Length > 80 ? q.Substring(0, 80) : q;
                sel = 0;
                scroll = scrollTo = 0;
                hot = -1;
                Filter();
                RequestRender();
            }

            void Pick(int dx, int dy)
            {
                if (tiles.Count == 0) return;
                sel = Math.Max(0, Math.Min(tiles.Count - 1, sel));
                if (dx != 0) sel = Math.Max(0, Math.Min(tiles.Count - 1, sel + dx));
                else
                {
                    var from = tiles[sel].Rect;
                    float cx = from.X + from.Width / 2;
                    int best = -1;
                    float bestRow = float.MaxValue, bestDx = float.MaxValue;
                    for (int i = 0; i < tiles.Count; i++)
                    {
                        var r = tiles[i].Rect;
                        float rowGap = dy > 0 ? r.Y - from.Y : from.Y - r.Y;
                        if (rowGap <= 1) continue;
                        float d = Math.Abs(r.X + r.Width / 2 - cx);
                        if (rowGap < bestRow - 1 || (Math.Abs(rowGap - bestRow) <= 1 && d < bestDx)) { best = i; bestRow = rowGap; bestDx = d; }
                    }
                    if (best >= 0) sel = best;
                }
                var t = tiles[sel].Rect;
                if (t.Y - HeadH < scrollTo) ScrollTo(t.Y - HeadH);
                else if (t.Bottom > scrollTo + ViewH) ScrollTo(t.Bottom - ViewH + 8);
                hot = -1;
                RequestRender();
            }

            void TileMenu(Tile t)
            {
                var e = t.Entry;
                var m = new ContextMenuStrip();
                m.Items.Add(new ToolStripMenuItem(e.Name) { Enabled = false });
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add(Lang.T("Buka"), null, delegate { Launch(e, false); });
                if (e.Uri.Length > 0) { ShowMenu(m); return; }
                if (e.File)
                {
                    m.Items.Add(Lang.T("Buka lokasi berkas"), null, delegate { Open("explorer.exe", "/select,\"" + e.Target + "\""); Done(); });
                    ShowMenu(m);
                    return;
                }
                if (!e.Target.Contains("!")) m.Items.Add(Lang.T("Jalankan sebagai administrator"), null, delegate { Launch(e, true); });
                var targets = PinTargets();
                bool pinned = targets.Exists(x => string.Equals(x, e.Target, StringComparison.OrdinalIgnoreCase));
                if (pinned)
                {
                    m.Items.Add(Lang.T("Lepas dari Start"), null, delegate
                    {
                        VanishRect(new RectangleF(t.Rect.X, t.Rect.Y + BodyTop - scroll, t.Rect.Width, t.Rect.Height));
                        targets.RemoveAll(x => string.Equals(x, e.Target, StringComparison.OrdinalIgnoreCase));
                        SavePins(targets);
                    });
                    if (t.Pin) m.Items.Add(Lang.T("Pindah ke depan"), null, delegate { targets.RemoveAll(x => string.Equals(x, e.Target, StringComparison.OrdinalIgnoreCase)); targets.Insert(0, e.Target); SavePins(targets); });
                }
                else m.Items.Add(Lang.T("Sematkan ke Start"), null, delegate { targets.Add(e.Target); SavePins(targets); });
                string dt = DockTarget(e);
                if (dock.IsPinned(dt)) m.Items.Add(Lang.T("Lepas dari Dock"), null, delegate { dock.SetPinned(dt, false); });
                else m.Items.Add(Lang.T("Sematkan di Dock"), null, delegate { dock.SetPinned(dt, true); });
                ShowMenu(m);
            }

            void AccountMenu()
            {
                var m = new ContextMenuStrip();
                m.Items.Add(Lang.T("Ubah pengaturan akun"), null, delegate { Open("ms-settings:yourinfo", null); Done(); });
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add(Lang.T("Kunci"), null, delegate { Done(); SessionPower.Lock(); });
                m.Items.Add(Lang.T("Keluar"), null, delegate { Done(); SessionPower.SignOut(); });
                ShowMenu(m);
            }

            void PowerMenu()
            {
                var m = new ContextMenuStrip();
                m.Items.Add(Lang.T("Tidur"), null, delegate { Done(); SessionPower.Sleep(); });
                m.Items.Add(Lang.T("Mulai ulang"), null, delegate { Done(); SessionPower.Restart(); });
                m.Items.Add(Lang.T("Matikan"), null, delegate { Done(); SessionPower.ShutDown(); });
                ShowMenu(m);
            }
        }
    }
}
