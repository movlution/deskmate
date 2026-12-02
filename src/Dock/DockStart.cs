using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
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
        sealed class StartCard : GlassSheet
        {
            static List<AppEntry> catalog;
            static DateTime catalogUtc = DateTime.MinValue;
            static readonly Dictionary<string, Bitmap> iconCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
            static readonly object iconGate = new object(), profileGate = new object(), usageGate = new object();
            static string cachedUserName, cachedPinsRaw;
            static Bitmap cachedAvatar;
            static List<AppEntry> cachedPins;
            static bool cachedProfileLoaded, importing;
            static int loadingProfile;
            static volatile StartCard profileWaiter;
            static Dictionary<string, StartUsageStat> usageMap;
            static volatile List<AppEntry> cachedRecent;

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
            Thread iconThread;
            readonly Queue<AppEntry> iconQueue = new Queue<AppEntry>();
            readonly AutoResetEvent iconWake = new AutoResetEvent(false);
            volatile bool iconRun = true;
            int iconPx = 48;
            int iconRenderPosted;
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

            void EnsureUsageLoaded()
            {
                lock (usageGate)
                {
                    if (usageMap != null) return;
                    string raw = isle != null && isle.settings != null ? isle.settings.Get("start.usage", "") : "";
                    usageMap = StartSearch.LoadUsage(raw);
                }
            }

            void RecordAppLaunch(AppEntry e)
            {
                if (e == null || e.File) return;
                string key = StartSearch.UsageKey(e);
                if (key.Length == 0) return;
                string saved;
                lock (usageGate)
                {
                    if (usageMap == null) usageMap = new Dictionary<string, StartUsageStat>(StringComparer.OrdinalIgnoreCase);
                    StartSearch.RecordLaunch(usageMap, key);
                    saved = StartSearch.SaveUsage(usageMap);
                }
                if (isle != null && isle.settings != null)
                {
                    isle.settings.Set("start.usage", saved);
                    isle.settings.Save();
                }
            }

            int LaunchCountOf(AppEntry e)
            {
                if (e == null) return 0;
                string key = StartSearch.UsageKey(e);
                if (key.Length == 0) return 0;
                lock (usageGate)
                {
                    if (usageMap == null) return 0;
                    StartUsageStat st;
                    return usageMap.TryGetValue(key, out st) ? st.Count : 0;
                }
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

            static int prewarmed;

            // Once per process, shortly after the dock is up: catalog, search index, then pin and top-used icons
            public static void Prewarm(Control owner, string pinsRaw, int px)
            {
                if (Interlocked.Exchange(ref prewarmed, 1) != 0) return;
                var t = new Thread(delegate ()
                {
                    try
                    {
                        Thread.Sleep(1500);
                        var sw = Stopwatch.StartNew();
                        SettingsPages.Prewarm();
                        if (!cachedProfileLoaded && Interlocked.CompareExchange(ref loadingProfile, 1, 0) == 0)
                        {
                            try
                            {
                                string u = UserName();
                                Bitmap av = Avatar();
                                lock (profileGate)
                                {
                                    if (cachedAvatar != null && av != null) av.Dispose();
                                    else if (cachedAvatar == null) cachedAvatar = av;
                                    cachedUserName = u;
                                    cachedProfileLoaded = true;
                                }
                            }
                            finally { Interlocked.Exchange(ref loadingProfile, 0); }
                        }
                        var list = catalog;
                        bool builtCatalog = false;
                        if (list == null)
                        {
                            list = new List<AppEntry>();
                            foreach (var kv in ShellApp.AllApps())
                            {
                                var e = new AppEntry { Name = kv.Key, Id = kv.Value, Target = ShellApp.AppsFolderOf(kv.Value) };
                                StartSearch.Index(e);
                                list.Add(e);
                            }
                            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
                            builtCatalog = true;
                        }
                        var builtPins = !string.IsNullOrEmpty(pinsRaw) ? BuildPins(pinsRaw, list) : null;
                        if (builtCatalog || builtPins != null)
                        {
                            var ready = list;
                            var readyPins = builtPins;
                            try
                            {
                                owner.BeginInvoke(new Action(delegate
                                {
                                    if (builtCatalog && catalog == null)
                                    {
                                        catalog = ready;
                                        catalogUtc = DateTime.UtcNow;
                                    }
                                    if (readyPins != null && cachedPins == null)
                                    {
                                        cachedPins = readyPins;
                                        cachedPinsRaw = pinsRaw;
                                    }
                                    else if (builtCatalog && cachedPins == null)
                                    {
                                        cachedPinsRaw = null;
                                    }
                                }));
                            }
                            catch (Exception) { }
                        }
                        var warm = new List<string>();
                        if (builtPins != null)
                            foreach (var e in builtPins) warm.Add(e.Target);
                        for (int i = 0; i < list.Count && i < 20; i++) warm.Add(list[i].Target);
                        int n = 0;
                        foreach (var target in warm)
                        {
                            bool have;
                            lock (iconGate) have = iconCache.ContainsKey(target);
                            if (have) continue;
                            var bmp = ShellApp.Icon(target, px);
                            if (bmp != null)
                            {
                                bool stored = false;
                                lock (iconGate) if (!iconCache.ContainsKey(target)) { iconCache[target] = bmp; n++; stored = true; }
                                if (!stored) bmp.Dispose();
                            }
                        }
                        if (cachedRecent == null && Interlocked.CompareExchange(ref recentBusy, 1, 0) == 0)
                        {
                            try
                            {
                                var rec = RefreshRecent();
                                foreach (var e in rec)
                                {
                                    bool have;
                                    lock (iconGate) have = iconCache.ContainsKey(e.Target);
                                    if (have) continue;
                                    var bmp = ShellApp.Icon(e.Target, px);
                                    if (bmp != null)
                                    {
                                        bool stored = false;
                                        lock (iconGate) if (!iconCache.ContainsKey(e.Target)) { iconCache[e.Target] = bmp; n++; stored = true; }
                                        if (!stored) bmp.Dispose();
                                    }
                                }
                            }
                            finally { Interlocked.Exchange(ref recentBusy, 0); }
                        }
                        if (StartFps) Log.Write("start prewarm " + list.Count + " apps, " + n + " icons in " + sw.ElapsedMilliseconds + "ms");
                    }
                    catch (Exception ex) { Log.Write("start prewarm: " + ex.Message); }
                }) { IsBackground = true, Name = "start prewarm", Priority = ThreadPriority.BelowNormal };
                t.SetApartmentState(ApartmentState.STA);
                ThreadPool.QueueUserWorkItem(delegate { t.Start(); });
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

            static int catalogBusy;

            // All apps, read & indexed off the UI thread; kept for ten minutes
            void LoadCatalog()
            {
                if (catalog != null && (DateTime.UtcNow - catalogUtc).TotalMinutes < 10) return;
                loading = catalog == null;
                if (Interlocked.CompareExchange(ref catalogBusy, 1, 0) != 0) return;
                Background(delegate
                {
                    try
                    {
                        SettingsPages.Prewarm();
                        var csw = Stopwatch.StartNew();
                        var list = new List<AppEntry>();
                        foreach (var kv in ShellApp.AllApps())
                        {
                            var e = new AppEntry { Name = kv.Key, Id = kv.Value, Target = ShellApp.AppsFolderOf(kv.Value) };
                            StartSearch.Index(e);
                            list.Add(e);
                        }
                        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
                        if (StartFps) Log.Write("start catalog " + list.Count + " apps in " + csw.ElapsedMilliseconds + "ms");
                        Post(delegate
                        {
                            catalog = list;
                            catalogUtc = DateTime.UtcNow;
                            cachedPinsRaw = null;
                            loading = false;
                            LoadPins();
                            Filter();
                            layoutDirty = true;
                            RequestRender();
                        });
                    }
                    finally { Interlocked.Exchange(ref catalogBusy, 0); }
                });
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

            // Pins live in Deskmate's settings; the first time they come from Windows' Start
            void LoadPins()
            {
                string saved = isle.settings.Get("start.pins", null);
                if (saved == null)
                {
                    if (!importing) ImportPins();
                    return;
                }
                if (saved == cachedPinsRaw && cachedPins != null)
                {
                    pins = new List<AppEntry>(cachedPins);
                    layoutDirty = true;
                    return;
                }
                string raw = saved;
                var catSnap = catalog;
                Background(delegate
                {
                    var list = BuildPins(raw, catSnap);
                    Post(delegate
                    {
                        if (isle.settings.Get("start.pins", null) != raw) return;
                        cachedPinsRaw = raw;
                        cachedPins = list;
                        pins = new List<AppEntry>(list);
                        Filter();
                        layoutDirty = true;
                        RequestRender();
                    });
                });
            }

            static List<AppEntry> BuildPins(string saved, List<AppEntry> catSnap)
            {
                var list = new List<AppEntry>();
                foreach (var part in saved.Split('|'))
                {
                    string t = part.Trim();
                    if (t.Length == 0) continue;
                    var e = EntryFor(t, catSnap);
                    if (e != null) { StartSearch.Index(e); list.Add(e); }
                }
                return list;
            }

            static AppEntry EntryFor(string target, List<AppEntry> catSnap)
            {
                if (ShellApp.IsAppsFolder(target))
                {
                    string id = ShellApp.AumidOf(target);
                    var known = catSnap != null ? catSnap.Find(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)) : null;
                    if (catSnap != null && known == null) return null;
                    return new AppEntry { Name = known != null ? known.Name : id, Id = id, Target = target };
                }
                if (!System.IO.File.Exists(target)) return null;
                string name = target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(target) : AppWatch.ExeName(target);
                return new AppEntry { Name = name, Target = target };
            }

            void ImportPins()
            {
                importing = true;
                Background(delegate
                {
                    var list = new List<string>();
                    string file = Path.Combine(Path.GetTempPath(), "deskmate-start-" + Guid.NewGuid().ToString("N") + ".json");
                    try
                    {
                        var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -Command \"Export-StartLayout -Path '" + file + "'\"") { UseShellExecute = false, CreateNoWindow = true };
                        using (var pr = Process.Start(psi)) pr.WaitForExit(20000);
                        if (System.IO.File.Exists(file))
                        {
                            var root = Json.Parse(System.IO.File.ReadAllText(file));
                            foreach (var item in Json.Arr(root, "pinnedList") ?? new object[0])
                            {
                                string link = Json.Str(item, "desktopAppLink"), pack = Json.Str(item, "packagedAppId"), desk = Json.Str(item, "desktopAppId");
                                if (!string.IsNullOrEmpty(link)) { link = Environment.ExpandEnvironmentVariables(link); if (System.IO.File.Exists(link)) list.Add(link); }
                                else if (!string.IsNullOrEmpty(pack)) list.Add(ShellApp.AppsFolderOf(pack));
                                else if (!string.IsNullOrEmpty(desk)) list.Add(ShellApp.AppsFolderOf(desk));
                            }
                        }
                    }
                    finally { try { System.IO.File.Delete(file); } catch (Exception) { } }
                    Post(delegate
                    {
                        importing = false;
                        SavePins(list);
                    });
                });
            }

            void SavePins(List<string> targets)
            {
                isle.settings.Set("start.pins", string.Join("|", targets.ToArray()));
                isle.settings.Save();
                cachedPinsRaw = null;
                LoadPins();
                Filter();
                layoutDirty = true;
                RequestRender();
            }

            List<string> PinTargets()
            {
                var list = new List<string>();
                if (isle == null || isle.settings == null) return list;
                foreach (var part in isle.settings.Get("start.pins", "").Split('|'))
                    if (part.Trim().Length > 0) list.Add(part.Trim());
                return list;
            }

            bool IsEntryPinned(AppEntry e)
            {
                if (e == null || string.IsNullOrEmpty(e.Target)) return false;
                for (int i = 0; i < pins.Count; i++)
                    if (string.Equals(pins[i].Target, e.Target, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }

            // Recent files and new shortcuts: read again only after a change in those folders (or every 30 minutes)
            static int recentBusy;
            static volatile bool recentDirty = true;
            static DateTime recentUtc = DateTime.MinValue;
            static bool recentWatchTried, recentWatching;
            static readonly List<FileSystemWatcher> recentWatchers = new List<FileSystemWatcher>();
            static Dictionary<string, KeyValuePair<DateTime, string>> linkTargets = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);

            void LoadRecent()
            {
                var had = cachedRecent;
                if (had != null)
                {
                    // Relative times keep counting while the list is cached
                    foreach (var e in had) if (e.File) e.Sub = Fmt.Ago(e.When);
                    recent = new List<AppEntry>(had);
                    layoutDirty = true;
                    if (!RecentDue()) return;
                }
                if (Interlocked.CompareExchange(ref recentBusy, 1, 0) != 0) return;
                Background(delegate
                {
                    try
                    {
                        var list = RefreshRecent();
                        Post(delegate { recent = new List<AppEntry>(list); layoutDirty = true; RequestRender(); });
                    }
                    finally { Interlocked.Exchange(ref recentBusy, 0); }
                });
            }

            static bool RecentDue()
            {
                if (recentDirty) return true;
                var age = DateTime.UtcNow - recentUtc;
                return recentWatching ? age.TotalMinutes >= 30 : age.TotalSeconds >= 15;
            }

            // Watch first, so a change during the read marks the next one due
            static List<AppEntry> RefreshRecent()
            {
                WatchRecent();
                recentDirty = false;
                var list = ScanRecent();
                cachedRecent = list;
                recentUtc = DateTime.UtcNow;
                return list;
            }

            static void WatchRecent()
            {
                lock (recentWatchers)
                {
                    if (recentWatchTried) return;
                    recentWatchTried = true;
                    try
                    {
                        AddRecentWatcher(Environment.GetFolderPath(Environment.SpecialFolder.Recent), false);
                        AddRecentWatcher(Environment.GetFolderPath(Environment.SpecialFolder.Programs), true);
                        AddRecentWatcher(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), true);
                        recentWatching = recentWatchers.Count > 0;
                    }
                    catch (Exception ex)
                    {
                        Log.Write("start recent watch: " + ex.Message);
                        foreach (var w in recentWatchers) w.Dispose();
                        recentWatchers.Clear();
                        recentWatching = false;
                    }
                }
            }

            static void AddRecentWatcher(string dir, bool sub)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                var w = new FileSystemWatcher(dir, "*.lnk") { IncludeSubdirectories = sub, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.CreationTime };
                FileSystemEventHandler mark = delegate { recentDirty = true; };
                w.Created += mark;
                w.Changed += mark;
                w.Deleted += mark;
                w.Renamed += delegate { recentDirty = true; };
                w.Error += delegate { recentDirty = true; };
                w.EnableRaisingEvents = true;
                recentWatchers.Add(w);
            }

            static List<AppEntry> ScanRecent()
            {
                var list = new List<AppEntry>();
                try
                {
                    var dir = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.Recent));
                    var links = new List<FileInfo>(dir.GetFiles("*.lnk"));
                    links.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                    int looked = 0;
                    var seen = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var f in links)
                    {
                        if (list.Count >= 8 || ++looked > 40) break;
                        string target;
                        KeyValuePair<DateTime, string> hit;
                        if (linkTargets.TryGetValue(f.FullName, out hit) && hit.Key == f.LastWriteTimeUtc)
                            target = hit.Value;
                        else
                            target = ShellApp.ReadLink(f.FullName).Target;
                        seen[f.FullName] = new KeyValuePair<DateTime, string>(f.LastWriteTimeUtc, target);
                        if (target.Length == 0 || !System.IO.File.Exists(target)) continue;
                        var e = new AppEntry { Name = Path.GetFileName(target), Target = target, File = true, When = f.LastWriteTimeUtc, Sub = Fmt.Ago(f.LastWriteTimeUtc) };
                        StartSearch.Index(e);
                        list.Add(e);
                    }
                    linkTargets = seen;
                }
                catch (Exception ex) { Log.Write("start recent: " + ex.Message); }
                var cutoff = DateTime.UtcNow.AddDays(-14);
                var added = new List<AppEntry>();
                var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
                foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms) })
                {
                    try
                    {
                        foreach (var fi in new DirectoryInfo(root).EnumerateFiles("*.lnk", opts))
                        {
                            var made = fi.CreationTimeUtc;
                            string name = Path.GetFileNameWithoutExtension(fi.Name);
                            if (made < cutoff || Extra(name)) continue;
                            var e = new AppEntry { Name = name, Target = fi.FullName, When = made, Sub = Lang.T("Baru ditambahkan") };
                            StartSearch.Index(e);
                            added.Add(e);
                        }
                    }
                    catch (Exception) { }
                }
                added.Sort((a, b) => b.When.CompareTo(a.When));
                if (list.Count > 0 && added.Count > 4) added.RemoveRange(4, added.Count - 4);
                list.AddRange(added);
                list.Sort((a, b) => b.When.CompareTo(a.When));
                if (list.Count > 8) list.RemoveRange(8, list.Count - 8);
                return list;
            }

            static bool Extra(string name)
            {
                string n = name.ToLowerInvariant();
                foreach (var w in new[] { "uninstall", "hapus instal", "help", "bantuan", "readme", "read me", "manual", "documentation", "release notes", "website", "license" })
                    if (n.Contains(w)) return true;
                return false;
            }

            static readonly bool StartFps = Environment.GetEnvironmentVariable("DESKMATE_FPS") == "1";
            int iconN, iconFail;
            long iconMs;

            void IconLoop()
            {
                bool dirty = false;
                long lastPostMs = 0;
                var sw = Stopwatch.StartNew();
                while (iconRun)
                {
                    AppEntry e = null;
                    lock (iconGate) if (iconQueue.Count > 0) e = iconQueue.Dequeue();
                    if (e == null)
                    {
                        if (dirty)
                        {
                            dirty = false;
                            lastPostMs = sw.ElapsedMilliseconds;
                            PostIconRender();
                        }
                        if (StartFps && iconN > 0) { Log.Write("start icons " + iconN + " loaded in " + iconMs + "ms, failed " + iconFail); iconN = iconFail = 0; iconMs = 0; }
                        iconWake.WaitOne();
                        continue;
                    }
                    Bitmap bmp;
                    lock (iconGate) iconCache.TryGetValue(e.Target, out bmp);
                    if (bmp == null)
                    {
                        long i0 = sw.ElapsedMilliseconds;
                        bmp = ShellApp.Icon(e.Target, iconPx);
                        lock (iconGate) if (bmp != null) iconCache[e.Target] = bmp;
                        if (StartFps) { iconN++; iconMs += sw.ElapsedMilliseconds - i0; if (bmp == null) iconFail++; }
                    }
                    lock (iconGate) e.Icon = bmp;
                    dirty = true;
                    int qCount;
                    lock (iconGate) qCount = iconQueue.Count;
                    if (qCount == 0 || sw.ElapsedMilliseconds - lastPostMs >= 45)
                    {
                        dirty = false;
                        lastPostMs = sw.ElapsedMilliseconds;
                        PostIconRender();
                    }
                }
            }

            void PostIconRender()
            {
                if (Interlocked.CompareExchange(ref iconRenderPosted, 1, 0) != 0) return;
                Post(delegate
                {
                    Interlocked.Exchange(ref iconRenderPosted, 0);
                    RequestRender();
                });
            }

            Bitmap IconOf(AppEntry e)
            {
                if (e == null) return null;
                lock (iconGate)
                {
                    if (e.Icon != null) return e.Icon;
                    Bitmap cached;
                    if (!string.IsNullOrEmpty(e.Target) && iconCache.TryGetValue(e.Target, out cached)) { e.Icon = cached; return cached; }
                }
                if (!e.Asked && !string.IsNullOrEmpty(e.Target))
                {
                    e.Asked = true;
                    lock (iconGate) iconQueue.Enqueue(e);
                    iconWake.Set();
                }
                return null;
            }

            // Ultra-fast scored fuzzy + prefix + acronym + frecency search
            void Filter()
            {
                hitsRanked.Clear();
                string q = query.Trim();
                settingHits = SettingsPages.Find(q, 6);
                if (q.Length > 0 && catalog != null)
                {
                    Dictionary<string, StartUsageStat> uSnap;
                    lock (usageGate) uSnap = usageMap;
                    StartSearch.Search(catalog, pins, uSnap, q, hitsRanked, 36);
                }
                layoutDirty = true;
            }

            List<AppEntry> CurrentCatalogList()
            {
                if (catalog == null) return null;
                if (!sortFrequent) return catalog;
                sortedCatalog.Clear();
                sortedCatalog.AddRange(catalog);
                int today = StartSearch.TodayDay();
                Dictionary<string, StartUsageStat> uSnap;
                lock (usageGate) uSnap = usageMap;
                sortedCatalog.Sort(delegate (AppEntry a, AppEntry b)
                {
                    StartUsageStat sa = default(StartUsageStat), sb = default(StartUsageStat);
                    if (uSnap != null)
                    {
                        uSnap.TryGetValue(StartSearch.UsageKey(a), out sa);
                        uSnap.TryGetValue(StartSearch.UsageKey(b), out sb);
                    }
                    int fa = StartSearch.FrecencyBonus(sa, today), fb = StartSearch.FrecencyBonus(sb, today);
                    if (fa != fb) return fb.CompareTo(fa);
                    return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
                });
                return sortedCatalog;
            }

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

            string GhostSuffix()
            {
                if (hitsRanked.Count == 0 || query.Length == 0) return "";
                string top = hitsRanked[0].Entry.Name ?? "";
                if (top.Length > query.Length && top.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                    return top.Substring(query.Length);
                return "";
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

            void Launch(AppEntry e, bool admin)
            {
                if (e.Uri == SettingsPages.DeskmatePrefs) { Done(); isle.OpenPrefs(); return; }
                RecordAppLaunch(e);
                if (e.Uri.Length > 0) Open(e.Uri, null);
                else ShellApp.Launch(e.Target, admin);
                dock.PulseLaunchedApp(DockTarget(e), e.Id);
                Done();
            }

            static string DockTarget(AppEntry e)
            {
                if (e.Id.Length == 0) return e.Target;
                string exe = ShellApp.ExpandKnown(e.Id);
                if (exe != e.Id && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(exe)) return exe;
                return e.Target;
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
