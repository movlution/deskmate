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
        // Start: Deskmate's game-inspired tactical command deck above the dock.
        // Split layout: Target Inspector on the left, Loadout / Catalog / Recent / Ranked Search on the right.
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

            // Mode tabs: 0 = Loadout (Pinned + Recent + Quick Catalog), 1 = Katalog (All Apps), 2 = Terbaru (Recent)
            int activeTab;
            bool sortFrequent;

            float scroll, scrollTo, allTop, recentTop, settingsTop, contentH;
            Bitmap avatar;
            string query = "", userName = "";
            int sel, hot = -1, inspected;
            bool loading, layoutDirty = true;
            double lastSearchMs;

            // Keep exact field names for test harness / render_surfaces.ps1 compatibility
            List<AppEntry> pins = new List<AppEntry>(), recent = new List<AppEntry>();
            readonly List<StartSearchHit> hitsRanked = new List<StartSearchHit>();
            List<AppEntry> settingHits = new List<AppEntry>();
            readonly List<AppEntry> sortedCatalog = new List<AppEntry>();

            enum TileStyle { LoadoutCard, RecentRow, CatalogTile, SearchRow }

            sealed class Tile
            {
                public string Id;
                public AppEntry Entry;
                public RectangleF Rect;
                public TileStyle Style;
                public bool Pin;
                public int SlotIndex;       // 1-based loadout slot or 1-based search rank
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
            readonly GraphicsPath bracketPath = new GraphicsPath();

            // Layout metrics (landscape 760x548 game command deck)
            const float Pad = 18f;
            const float HudTop = 14f, HudH = 44f;
            const float SearchTop = 66f, SearchH = 44f;
            const float BodyTop = 122f, Foot = 36f;
            const float InspW = 232f, SplitGap = 14f;
            const float RightX = Pad + InspW + SplitGap; // 264
            const float HeadH = 28f;
            const float LoadoutW = 152f, LoadoutH = 64f, LoadoutGap = 8f;
            const float RecentColW = 232f, RecentRowH = 50f, RecentGap = 8f;
            const float CatTileW = 112f, CatTileH = 82f, CatGap = 8f;
            const float SearchRowH = 48f, SearchGap = 6f;

            float RightW { get { return W - RightX - Pad; } } // 478
            float ViewH { get { return H - BodyTop - Foot; } }
            protected override float MinimumLayoutHeight { get { return 430f; } }
            protected override bool KeepAlive { get { return true; } }

            [DllImport("secur32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserNameEx(int format, StringBuilder name, ref int size);
            [DllImport("shell32.dll", EntryPoint = "#261", CharSet = CharSet.Unicode)] static extern int SHGetUserPicturePath(string user, uint flags, StringBuilder path, int len);

            public StartCard(Island isle, DockWindow dock) : base(isle, dock, "start", "Deskmate Start")
            {
                W = 760;
                H = 548;
            }

            protected override void Teardown()
            {
                if (profileWaiter == this) profileWaiter = null;
                iconRun = false;
                iconWake.Set();
                avatar = null;
                avatarClip.Dispose();
                bracketPath.Dispose();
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
                W = 760;
                H = 548;
                activeTab = 0;
                sortFrequent = false;
                query = "";
                sel = 0;
                hot = -1;
                inspected = 0;
                scroll = scrollTo = 0;
                hitsRanked.Clear();
                lastSearchMs = 0;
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
                        var list = catalog;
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
                            var ready = list;
                            try
                            {
                                owner.BeginInvoke(new Action(delegate
                                {
                                    if (catalog != null) return;
                                    catalog = ready;
                                    catalogUtc = DateTime.UtcNow;
                                    cachedPinsRaw = null;
                                }));
                            }
                            catch (Exception) { }
                        }
                        var warm = new List<string>();
                        if (!string.IsNullOrEmpty(pinsRaw))
                            foreach (var e in BuildPins(pinsRaw, list)) warm.Add(e.Target);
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
                var sw = Stopwatch.StartNew();
                hitsRanked.Clear();
                string q = query.Trim();
                settingHits = SettingsPages.Find(q, 6);
                if (q.Length > 0 && catalog != null)
                {
                    Dictionary<string, StartUsageStat> uSnap;
                    lock (usageGate) uSnap = usageMap;
                    StartSearch.Search(catalog, pins, uSnap, q, hitsRanked, 36);
                }
                sw.Stop();
                lastSearchMs = sw.Elapsed.TotalMilliseconds;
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

            // Rebuilds cached tile rectangles only when data/tab/query changes (zero per-frame allocs during 60fps scroll)
            float Arrange()
            {
                tiles.Clear();
                float x0 = RightX;
                float rw = RightW;
                float y = 0;

                if (query.Trim().Length > 0)
                {
                    y = HeadH;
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
                                Rect = new RectangleF(x0, y, rw, SearchRowH),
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
                    else y += 44;

                    if (settingHits.Count > 0)
                    {
                        settingsTop = y + 8;
                        y = settingsTop + HeadH;
                        for (int i = 0; i < settingHits.Count; i++)
                        {
                            var se = settingHits[i];
                            StartSearch.EnsureIndexed(se);
                            tiles.Add(new Tile
                            {
                                Id = "t" + tiles.Count,
                                Entry = se,
                                Rect = new RectangleF(x0, y, rw, SearchRowH),
                                Style = TileStyle.SearchRow,
                                SlotIndex = 0
                            });
                            y += SearchRowH + SearchGap;
                        }
                    }
                    return y + 8;
                }

                if (activeTab == 1)
                {
                    // Katalog tab: full 4-column tactical inventory grid
                    allTop = 0;
                    y = HeadH;
                    var list = CurrentCatalogList();
                    if (list != null && list.Count > 0)
                        y = ArrangeCatalogGrid(list, x0, y);
                    else y += 56;
                    return y + 10;
                }

                if (activeTab == 2)
                {
                    // Terbaru tab: full-width sleek recent rows
                    recentTop = 0;
                    y = HeadH;
                    if (recent.Count > 0)
                    {
                        for (int i = 0; i < recent.Count; i++)
                        {
                            StartSearch.EnsureIndexed(recent[i]);
                            tiles.Add(new Tile
                            {
                                Id = "t" + tiles.Count,
                                Entry = recent[i],
                                Rect = new RectangleF(x0, y, rw, 54f),
                                Style = TileStyle.RecentRow
                            });
                            y += 60f;
                        }
                    }
                    else y += 56;
                    return y + 10;
                }

                // Default Tab 0: Loadout (Pinned tactical cards + Recent drops + All Apps preview)
                y = HeadH;
                if (pins.Count > 0)
                {
                    const int lCols = 3;
                    for (int i = 0; i < pins.Count; i++)
                    {
                        StartSearch.EnsureIndexed(pins[i]);
                        int col = i % lCols, row = i / lCols;
                        tiles.Add(new Tile
                        {
                            Id = "t" + tiles.Count,
                            Entry = pins[i],
                            Rect = new RectangleF(x0 + col * (LoadoutW + LoadoutGap), y + row * (LoadoutH + LoadoutGap), LoadoutW, LoadoutH),
                            Style = TileStyle.LoadoutCard,
                            Pin = true,
                            IsPinned = true,
                            SlotIndex = i + 1,
                            Launches = LaunchCountOf(pins[i])
                        });
                    }
                    int rows = (pins.Count + lCols - 1) / lCols;
                    y += rows * (LoadoutH + LoadoutGap);
                }
                else y += 44;

                recentTop = y + 8;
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
                            Rect = new RectangleF(x0 + col * (RecentColW + RecentGap), y + row * (RecentRowH + RecentGap), RecentColW, RecentRowH),
                            Style = TileStyle.RecentRow
                        });
                    }
                    y += ((showRecent + 1) / 2) * (RecentRowH + RecentGap);
                }
                else y += 42;

                allTop = y + 8;
                y = allTop + HeadH;
                if (catalog != null && catalog.Count > 0)
                    y = ArrangeCatalogGrid(catalog, x0, y);
                else y += 44;
                return y + 10;
            }

            float ArrangeCatalogGrid(List<AppEntry> list, float x0, float y)
            {
                const int cols = 4;
                for (int i = 0; i < list.Count; i++)
                {
                    StartSearch.EnsureIndexed(list[i]);
                    int col = i % cols, row = i / cols;
                    tiles.Add(new Tile
                    {
                        Id = "t" + tiles.Count,
                        Entry = list[i],
                        Rect = new RectangleF(x0 + col * (CatTileW + CatGap), y + row * (CatTileH + CatGap), CatTileW, CatTileH),
                        Style = TileStyle.CatalogTile,
                        IsPinned = IsEntryPinned(list[i]),
                        Launches = LaunchCountOf(list[i])
                    });
                }
                return y + ((list.Count + cols - 1) / cols) * (CatTileH + CatGap);
            }

            protected override void Backdrop(RectangleF r)
            {
                // Top HUD subtle band + bottom console legend shelf
                if (!Ink.HighContrast)
                {
                    bool dark = p.T.IsDark;
                    g.FillRectangle(p.B(Ink.A(p.T.Accent, dark ? 0.055f : 0.04f)), r.X, r.Y, r.Width, SearchTop - 4);
                    g.DrawLine(p.P(p.T.Line, 1f), r.X + Pad, SearchTop - 4, r.Right - Pad, SearchTop - 4);
                }
                Shelf(r, Foot);
            }

            protected override void Draw()
            {
                if (layoutDirty)
                {
                    contentH = Arrange();
                    layoutDirty = false;
                }
                if (tiles.Count == 0) { sel = 0; inspected = -1; }
                else
                {
                    sel = Math.Max(0, Math.Min(tiles.Count - 1, sel));
                    if (inspected < 0 || inspected >= tiles.Count) inspected = sel;
                }
                scrollTo = ClampScroll(scrollTo);
                scroll = ClampScroll(scroll);

                Reveal(0);
                DrawTopHud();
                DrawSearchBar();
                Reveal(1);
                DrawInspector();
                Reveal(2);
                DrawRightDeck();
                Reveal(3);
                DrawConsoleBar();
            }

            float ClampScroll(float y) { return Math.Max(0, Math.Min(Math.Max(0, contentH - ViewH), y)); }

            void ScrollTo(float y)
            {
                scrollTo = ClampScroll(y);
                if (Anim.Reduced) scroll = scrollTo;
                else Animate();
            }

            protected override bool Animating(float dt)
            {
                float d = scrollTo - scroll;
                if (Math.Abs(d) < 0.4f) { scroll = scrollTo; return false; }
                scroll += d * (1 - (float)Math.Exp(-dt * 22));
                return true;
            }

            // Crisp tactical corner reticle brackets drawn in a single reused GraphicsPath (zero allocs)
            void DrawBrackets(RectangleF r, float radius, float arm, Color c, float stroke)
            {
                float rad = Math.Min(radius, Math.Min(r.Width, r.Height) / 3f);
                float d = rad * 2f;
                float x1 = r.X, y1 = r.Y, x2 = r.Right, y2 = r.Bottom;
                bracketPath.Reset();
                // Top-left
                bracketPath.StartFigure();
                bracketPath.AddLine(x1, y1 + rad + arm, x1, y1 + rad);
                bracketPath.AddArc(x1, y1, d, d, 180, 90);
                bracketPath.AddLine(x1 + rad, y1, x1 + rad + arm, y1);
                // Top-right
                bracketPath.StartFigure();
                bracketPath.AddLine(x2 - rad - arm, y1, x2 - rad, y1);
                bracketPath.AddArc(x2 - d, y1, d, d, 270, 90);
                bracketPath.AddLine(x2, y1 + rad, x2, y1 + rad + arm);
                // Bottom-left
                bracketPath.StartFigure();
                bracketPath.AddLine(x1, y2 - rad - arm, x1, y2 - rad);
                bracketPath.AddArc(x1, y2 - d, d, d, 180, -90);
                bracketPath.AddLine(x1 + rad, y2, x1 + rad + arm, y2);
                // Bottom-right
                bracketPath.StartFigure();
                bracketPath.AddLine(x2 - rad - arm, y2, x2 - rad, y2);
                bracketPath.AddArc(x2 - d, y2 - d, d, d, 90, -90);
                bracketPath.AddLine(x2, y2 - rad, x2, y2 - rad - arm);
                g.DrawPath(p.P(c, stroke), bracketPath);
            }

            // Game keycap chip (e.g. [ENTER], [TAB], [ESC])
            float DrawKeycap(string key, float x, float cy, bool accent, bool rightAligned)
            {
                var f = Ink.Mono(10.5f);
                float kw = Math.Max(24f, p.Measure(key, f) + 12f);
                float kx = rightAligned ? x - kw : x;
                var kr = new RectangleF(kx, cy - 10f, kw, 20f);
                if (accent)
                {
                    p.FillRound(kr, 5f, Ink.A(p.T.OnAccent, 0.18f));
                    p.StrokeRound(kr, 5f, Ink.A(p.T.OnAccent, 0.38f), 1f);
                    p.Text(key, f, p.T.OnAccent, kr.X + kw / 2, cy, kw, StringAlignment.Center);
                }
                else
                {
                    p.FillRound(kr, 5f, p.T.Fill);
                    p.StrokeRound(kr, 5f, p.T.Line, 1f);
                    p.Text(key, f, p.T.Sub, kr.X + kw / 2, cy, kw, StringAlignment.Center);
                }
                return kw;
            }

            void DrawTopHud()
            {
                float cy = HudTop + HudH / 2;

                // 1. Player Identity & Rank Module (left)
                var me = new RectangleF(Pad, HudTop + 1, InspW, HudH - 2);
                hits.Add(new KeyValuePair<RectangleF, string>(me, "me"));
                var meSq = Squish("me", me, 0.03f);
                if (hotId == "me") p.FillRound(me, 11, p.T.FillHover);

                var face = new RectangleF(me.X + 4, cy - 17, 34, 34);
                if (avatar != null)
                {
                    avatarClip.Reset();
                    Ink.AddRound(avatarClip, face, 10);
                    var s = g.Save();
                    g.SetClip(avatarClip, CombineMode.Intersect);
                    Img(avatar, face);
                    g.Restore(s);
                    p.StrokeRound(face, 10, Ink.A(p.T.Accent, 0.65f), 1.25f);
                }
                else
                {
                    p.FillRound(face, 10, Ink.HighContrast ? p.T.Fill : Ink.A(p.T.Accent, p.T.IsDark ? 0.22f : 0.14f));
                    p.StrokeRound(face, 10, Ink.A(p.T.Accent, 0.55f), 1.25f);
                    p.Icon((char)0xE77B, 14f, p.T.Accent, face.X + 17, cy);
                }
                // Live online status pip on avatar corner
                p.Circle(face.Right - 2, face.Bottom - 2, 4.2f, p.T.Bg);
                p.Circle(face.Right - 2, face.Bottom - 2, 2.8f, p.T.Positive);

                int lv = 1;
                float xpProg = 0.25f;
                string rankTitle = "";
                try
                {
                    if (isle != null)
                    {
                        lv = Math.Max(1, isle.ComboLevel);
                        xpProg = Ease.Clamp01(isle.ComboLevelProgress);
                        rankTitle = isle.ComboLevelTitle ?? "";
                    }
                }
                catch (Exception) { }

                float nx = face.Right + 10;
                string lvTag = "LV." + lv;
                var lvFont = Ink.Mono(10.5f);
                float lvW = p.Measure(lvTag, lvFont) + 12;
                float nameMaxW = Math.Max(40, me.Right - nx - lvW - 10);
                float nameActualW = Math.Min(nameMaxW, p.Measure(userName, Ink.Semi(13f)));
                p.Text(userName, Ink.Semi(13f), p.T.Text, nx, cy - 7.5f, nameMaxW, StringAlignment.Near);

                var lvPill = new RectangleF(nx + nameActualW + 6, cy - 16f, lvW, 17);
                p.FillRound(lvPill, 5, Ink.HighContrast ? p.T.Accent : Ink.A(p.T.Accent, p.T.IsDark ? 0.24f : 0.16f));
                p.StrokeRound(lvPill, 5, Ink.A(p.T.Accent, 0.5f), 0.9f);
                p.Text(lvTag, lvFont, Ink.HighContrast ? p.T.OnAccent : p.T.Accent, lvPill.X + lvW / 2, lvPill.Y + 8.5f, lvW, StringAlignment.Center);

                // Compact XP bar + rank title
                var xpTrack = new RectangleF(nx, cy + 7.5f, 64, 4.5f);
                p.FillRound(xpTrack, 2.25f, p.T.Line);
                float fillW = Math.Max(5f, xpTrack.Width * Math.Max(0.08f, xpProg));
                p.FillRound(new RectangleF(xpTrack.X, xpTrack.Y, fillW, xpTrack.Height), 2.25f, p.T.Accent);
                if (rankTitle.Length > 0)
                    p.Text(rankTitle, Ink.Small(11.5f), p.T.Sub, xpTrack.Right + 7, cy + 9.5f, me.Right - xpTrack.Right - 10, StringAlignment.Near);

                Unsquish(me, meSq);

                // 2. Center Mode Tabs OR Live Search Telemetry HUD
                float sysLeft = W - Pad - 80;
                float tabX = RightX;
                float tabAreaW = sysLeft - tabX - 12;
                var strip = new RectangleF(tabX, HudTop + 4, tabAreaW, 36);

                if (query.Trim().Length > 0)
                {
                    // Live Search Telemetry Banner
                    p.FillRound(strip, 10, Ink.HighContrast ? p.T.Fill : Ink.A(p.T.Accent, p.T.IsDark ? 0.14f : 0.10f));
                    p.StrokeRound(strip, 10, Ink.A(p.T.Accent, 0.45f), 1f);
                    p.Circle(strip.X + 16, cy, 4f, p.T.Accent);
                    int totalHits = hitsRanked.Count + settingHits.Count;
                    string summary = Lang.F("{0} target ditemukan", totalHits);
                    p.Text(summary, Ink.Semi(12f), p.T.Text, strip.X + 28, cy, strip.Width - 110, StringAlignment.Near);
                    string msText = lastSearchMs < 0.1 ? "<0.1 ms" : lastSearchMs.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms";
                    var msFont = Ink.Mono(10.5f);
                    float msW = p.Measure(msText, msFont) + 14;
                    var msPill = new RectangleF(strip.Right - msW - 8, cy - 10, msW, 20);
                    p.FillRound(msPill, 6, p.T.Fill);
                    p.Text(msText, msFont, p.T.Positive, msPill.X + msW / 2, cy, msW, StringAlignment.Center);
                }
                else
                {
                    p.FillRound(strip, 10, p.T.Fill);
                    p.StrokeRound(strip, 10, p.T.Line, 1f);
                    string[] labels = { Lang.T("Loadout"), Lang.T("Katalog"), Lang.T("Terbaru") };
                    char[] icons = { '\uE718', '\uE80A', '\uE81C' };
                    int[] counts = { pins.Count, catalog != null ? catalog.Count : 0, recent.Count };
                    float segW = (strip.Width - 6) / 3f;

                    for (int i = 0; i < 3; i++)
                    {
                        string id = "tab_" + i;
                        var sr = new RectangleF(strip.X + 3 + i * segW, strip.Y + 3, segW, strip.Height - 6);
                        hits.Add(new KeyValuePair<RectangleF, string>(sr, id));
                        bool on = activeTab == i;
                        bool hov = hotId == id;
                        var sq = Squish(id, sr, 0.04f);
                        if (on)
                        {
                            p.FillRound(sr, 7.5f, Ink.HighContrast ? p.T.Accent : Ink.A(p.T.Accent, p.T.IsDark ? 0.22f : 0.15f));
                            p.StrokeRound(sr, 7.5f, Ink.A(p.T.Accent, 0.42f), 1f);
                            // Crisp bottom accent indicator bar cleanly inset above stroke
                            p.FillRound(new RectangleF(sr.X + 18, sr.Bottom - 3.6f, sr.Width - 36, 2.2f), 1.1f, Ink.HighContrast ? p.T.OnAccent : p.T.Accent);
                        }
                        else if (hov)
                        {
                            p.FillRound(sr, 7.5f, p.T.FillHover);
                        }
                        Color fg = on ? (Ink.HighContrast ? p.T.OnAccent : p.T.Text) : (hov ? p.T.Text : p.T.Sub);
                        Color ic = on ? (Ink.HighContrast ? p.T.OnAccent : p.T.Accent) : p.T.Sub;
                        string badge = counts[i] > 0 ? " " + counts[i] : "";
                        var lf = on ? Ink.Semi(12f) : Ink.Small(12f);
                        float lw = p.Measure(labels[i], lf);
                        float bw = badge.Length > 0 ? p.Measure(badge, Ink.Mono(10f)) + 6 : 0;
                        float tot = 16 + lw + bw;
                        float sx = sr.X + (sr.Width - tot) / 2;
                        p.Icon(icons[i], 11.5f, ic, sx + 6, cy - 0.5f);
                        p.Text(labels[i], lf, fg, sx + 17, cy - 0.5f, lw + 4, StringAlignment.Near);
                        if (badge.Length > 0)
                            p.Text(badge, Ink.Mono(10f), on ? ic : p.T.Faint, sx + 18 + lw, cy, bw + 4, StringAlignment.Near);
                        Unsquish(sr, sq);
                    }
                }

                // 3. System Buttons (Settings & Power)
                var gear = new RectangleF(W - Pad - 78, HudTop + 4, 36, 36);
                var power = new RectangleF(W - Pad - 36, HudTop + 4, 36, 36);
                hits.Add(new KeyValuePair<RectangleF, string>(gear, "gear"));
                hits.Add(new KeyValuePair<RectangleF, string>(power, "power"));

                var gSq = Squish("gear", gear, 0.07f);
                p.FillRound(gear, 10, hotId == "gear" ? p.T.FillHover : p.T.Fill);
                p.StrokeRound(gear, 10, hotId == "gear" ? p.T.Accent : p.T.Line, 1f);
                p.Icon((char)0xE713, 14.5f, hotId == "gear" ? p.T.Text : p.T.Sub, gear.X + 18, cy);
                Unsquish(gear, gSq);

                var pSq = Squish("power", power, 0.07f);
                Color pBg = hotId == "power" ? (Ink.HighContrast ? p.T.FillHover : Ink.A(p.T.Negative, p.T.IsDark ? 0.24f : 0.16f)) : p.T.Fill;
                p.FillRound(power, 10, pBg);
                p.StrokeRound(power, 10, hotId == "power" ? p.T.Negative : p.T.Line, 1f);
                p.Icon((char)0xE7E8, 14.5f, hotId == "power" ? p.T.Negative : p.T.Sub, power.X + 18, cy);
                Unsquish(power, pSq);

                if (hotId == "gear") Tip(gear, Lang.T("Pengaturan Windows"));
                if (hotId == "power") Tip(power, Lang.T("Daya"));
                if (hotId == "me") Tip(me, Lang.T("Ubah pengaturan akun"));
            }

            void DrawSearchBar()
            {
                var box = new RectangleF(Pad, SearchTop, W - Pad * 2, SearchH);
                bool active = query.Length > 0;
                p.FillRound(box, 12, active ? (Ink.HighContrast ? p.T.Fill : Ink.A(p.T.Accent, p.T.IsDark ? 0.10f : 0.07f)) : p.T.Fill);
                p.StrokeRound(box, 12, active ? Ink.A(p.T.Accent, 0.78f) : p.T.Line, active ? 1.4f : 1f);
                if (!Ink.HighContrast)
                    DrawBrackets(box, 12f, 5f, Ink.A(p.T.Accent, active ? 0.95f : 0.55f), 1.6f);

                float cy = box.Y + box.Height / 2;
                // Command prompt glyph + lens
                p.Icon((char)0xE721, 15f, active ? p.T.Accent : p.T.Sub, box.X + 22, cy);

                float tx = box.X + 42;
                float rightReserve = active ? 88 : 168;
                float maxTextW = box.Width - 46 - rightReserve;
                var f = Ink.Semi(14f);

                if (query.Length == 0)
                {
                    p.Text(Lang.T("Cari cepat aplikasi, akronim, atau pengaturan…"), Ink.Text(13.5f), p.T.Sub, tx, cy, maxTextW, StringAlignment.Near);
                    // Subtle keycap hint on right
                    string hint = Lang.T("Slot cepat");
                    float hw = p.Measure(hint, Ink.Small(11f));
                    p.Text(hint, Ink.Small(11f), p.T.Faint, box.Right - 14, cy, hw + 4, StringAlignment.Far);
                    DrawKeycap("CTRL+1-6", box.Right - 14 - hw - 6, cy, false, true);
                }
                else
                {
                    p.Text(query, f, p.T.Text, tx, cy, maxTextW, StringAlignment.Near);
                    float qw = Math.Min(maxTextW - 4, p.Measure(query, f));
                    float caretX = tx + qw + 1.5f;
                    // Accent tactical caret
                    p.FillRound(new RectangleF(caretX, cy - 9.5f, 2.2f, 19f), 1f, p.T.Accent);

                    // Inline ghost autocomplete suffix when top result starts with query
                    string ghost = GhostSuffix();
                    if (ghost.Length > 0 && caretX + 6 < tx + maxTextW)
                        p.Text(ghost, f, p.T.Faint, caretX + 4, cy, tx + maxTextW - caretX - 4, StringAlignment.Near);

                    // Clear button
                    var clr = new RectangleF(box.Right - 72, cy - 13, 62, 26);
                    hits.Add(new KeyValuePair<RectangleF, string>(clr, "clear"));
                    p.FillRound(clr, 8, hotId == "clear" ? p.T.FillHover : p.T.Fill);
                    p.StrokeRound(clr, 8, p.T.Line, 0.9f);
                    p.Text("ESC", Ink.Mono(10f), hotId == "clear" ? p.T.Text : p.T.Sub, clr.X + 10, cy, 30, StringAlignment.Near);
                    p.Cross(clr.Right - 14, cy, 8f, hotId == "clear" ? p.T.Text : p.T.Sub);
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

            // Left Column: Target Inspector / Hero Spotlight Panel
            void DrawInspector()
            {
                var r = new RectangleF(Pad, BodyTop, InspW, ViewH - 8);
                p.FillRound(r, 14, p.T.Fill);
                p.StrokeRound(r, 14, p.T.Line, 1f);
                if (!Ink.HighContrast)
                    DrawBrackets(r, 14f, 8f, Ink.A(p.T.Accent, 0.85f), 1.8f);

                int idx = inspected >= 0 && inspected < tiles.Count ? inspected : (sel >= 0 && sel < tiles.Count ? sel : -1);
                if (idx < 0)
                {
                    DrawInspectorEmpty(r);
                    return;
                }

                var t = tiles[idx];
                var e = t.Entry;
                StartSearch.EnsureIndexed(e);

                bool compact = r.Height < 330f;
                float stageH = compact ? 92f : 134f;
                float actBottom = r.Bottom - 12f;
                float secH = compact ? 28f : 32f, priH = compact ? 34f : 38f;
                float secY = actBottom - secH;
                float priY = secY - 7f - priH;

                // Top header stage tint
                var stage = new RectangleF(r.X + 4, r.Y + 4, r.Width - 8, stageH);
                float pedSize = compact ? 52f : 68f;
                float pedTop = compact ? stage.Y + 30f : stage.Y + 38f;
                if (!Ink.HighContrast)
                {
                    p.FillRound(stage, 10, Ink.A(p.T.Accent, p.T.IsDark ? 0.11f : 0.08f));
                    // Subtle HUD crosshair lines behind pedestal
                    var gridPen = p.P(Ink.A(p.T.Accent, p.T.IsDark ? 0.14f : 0.12f), 1f);
                    float pcx = stage.X + stage.Width / 2, pcy = pedTop + pedSize / 2;
                    g.DrawLine(gridPen, stage.X + 18, pcy, pcx - pedSize * 0.62f, pcy);
                    g.DrawLine(gridPen, pcx + pedSize * 0.62f, pcy, stage.Right - 18, pcy);
                }

                // Top-left slot/type badge
                string tag = t.Style == TileStyle.SearchRow && t.SlotIndex > 0 ? "TARGET #" + t.SlotIndex
                    : t.Pin && t.SlotIndex > 0 ? "SLOT " + t.SlotIndex.ToString("00")
                    : e.Uri.Length > 0 ? Lang.T("PENGATURAN")
                    : e.File ? Lang.T("BERKAS")
                    : Lang.T("APLIKASI");
                var tagF = Ink.Mono(10.5f);
                float tagW = p.Measure(tag, tagF) + 12;
                var tagR = new RectangleF(stage.X + 10, stage.Y + 8, tagW, 19);
                p.FillRound(tagR, 5, Ink.HighContrast ? p.T.Accent : Ink.A(p.T.Accent, p.T.IsDark ? 0.25f : 0.18f));
                p.Text(tag, tagF, Ink.HighContrast ? p.T.OnAccent : p.T.Accent, tagR.X + tagW / 2, tagR.Y + 9.5f, tagW, StringAlignment.Center);

                // Top-right telemetry chip (match kind or launch count)
                string meta = "";
                if (t.MatchKind != StartMatchKind.None) meta = StartSearch.MatchBadge(t.MatchKind);
                else if (t.Launches > 0) meta = t.Launches + "×";
                if (meta.Length > 0)
                {
                    float mw = p.Measure(meta, tagF) + 10;
                    var mr = new RectangleF(stage.Right - mw - 10, stage.Y + 8, mw, 18);
                    p.FillRound(mr, 5, p.T.Fill);
                    p.StrokeRound(mr, 5, p.T.Line, 0.8f);
                    p.Text(meta, tagF, p.T.Sub, mr.X + mw / 2, mr.Y + 9, mw, StringAlignment.Center);
                }

                // Centered Emblem Pedestal
                float cx = r.X + r.Width / 2;
                var ped = new RectangleF(cx - pedSize / 2, pedTop, pedSize, pedSize);
                p.FillRound(ped, compact ? 13 : 16, Ink.A(p.T.Bg, p.T.IsDark ? 0.65f : 0.85f));
                p.StrokeRound(ped, compact ? 13 : 16, Ink.A(p.T.Accent, 0.55f), 1.4f);
                var icon = IconOf(e);
                float iconPad = compact ? 7f : 10f;
                var ir = new RectangleF(ped.X + iconPad, ped.Y + iconPad, pedSize - iconPad * 2, pedSize - iconPad * 2);
                DrawAppIcon(e, icon, ir, compact ? 10 : 12, compact ? 14f : 18f);

                // App Title & Subtitle — adaptively bounded above priY so text never collides at high text scales
                float availMid = priY - stage.Bottom - 8f;
                float titleH = compact ? 24f : 44f;
                var titleR = new RectangleF(r.X + 14, stage.Bottom + (compact ? 6f : 12f), r.Width - 28, Math.Min(titleH, Math.Max(20f, availMid - 16f)));
                if (compact)
                    p.Text(e.Name, Ink.Semi(14.5f), p.T.Text, cx, titleR.Y + titleR.Height / 2, r.Width - 24, StringAlignment.Center);
                else
                    p.TextBoxCenter(e.Name, Ink.Semi(15.5f), p.T.Text, titleR);

                string sub = e.Sub;
                if (string.IsNullOrEmpty(sub))
                {
                    if (t.IsPinned || t.Pin) sub = Lang.T("Tersemat di Loadout");
                    else if (t.Launches >= 3) sub = Lang.F("Sering dipakai · {0}×", t.Launches);
                    else if (e.Uri.Length > 0) sub = Lang.T("Pengaturan Windows");
                    else sub = Lang.T("Aplikasi terpasang");
                }
                float subY = titleR.Bottom + (compact ? 7f : 10f);
                if (subY + 10f < priY)
                    p.Text(sub, Ink.Small(11.5f), p.T.Sub, cx, subY, r.Width - 24, StringAlignment.Center);

                // Center tactical rule + telemetry row (only drawn when vertical room permits)
                float divY = subY + 18f;
                float infoY = divY + 18f;
                if (infoY + 14f < priY)
                {
                    g.DrawLine(p.P(p.T.Line, 1f), r.X + 24, divY, cx - 10, divY);
                    g.DrawLine(p.P(p.T.Line, 1f), cx + 10, divY, r.Right - 24, divY);
                    p.Circle(cx, divY, 2.5f, p.T.Accent);

                    if (query.Trim().Length > 0 && t.MatchKind != StartMatchKind.None)
                    {
                        int bars = t.MatchKind == StartMatchKind.Exact || t.MatchKind == StartMatchKind.Prefix ? 5
                            : t.MatchKind == StartMatchKind.Acronym || t.MatchKind == StartMatchKind.WordPrefix ? 4 : 3;
                        string sigLbl = Lang.T("Akurasi");
                        p.Text(sigLbl, Ink.Small(11f), p.T.Sub, r.X + 20, infoY, 80, StringAlignment.Near);
                        float bx = r.Right - 20 - 5 * 10;
                        for (int b = 0; b < 5; b++)
                        {
                            float bh = 6 + b * 2f;
                            var br = new RectangleF(bx + b * 10, infoY + 6 - bh, 6, bh);
                            p.FillRound(br, 2, b < bars ? p.T.Accent : p.T.Line);
                        }
                    }
                    else if (t.Pin && t.SlotIndex >= 1 && t.SlotIndex <= 6)
                    {
                        string qLbl = Lang.T("Pintasan cepat");
                        p.Text(qLbl, Ink.Small(11f), p.T.Sub, r.X + 18, infoY, 110, StringAlignment.Near);
                        DrawKeycap("CTRL+" + t.SlotIndex, r.Right - 18, infoY, false, true);
                    }
                    else
                    {
                        string tipLine = e.File ? Lang.T("Klik kanan untuk opsi") : Lang.T("Siap diluncurkan");
                        p.Text(tipLine, Ink.Small(11f), p.T.Faint, cx, infoY, r.Width - 28, StringAlignment.Center);
                    }
                }

                // Bottom Action Deck
                // Primary CTA: Launch
                var launchBtn = new RectangleF(r.X + 14, priY, r.Width - 28, priH);
                hits.Add(new KeyValuePair<RectangleF, string>(launchBtn, "insp_launch"));
                var lSq = Squish("insp_launch", launchBtn, 0.04f);
                bool lHov = hotId == "insp_launch", lDown = Down("insp_launch");
                Color lBg = lDown ? KitInk.Deepen(p.T.Accent, p.T.OnAccent, 0.20f)
                    : lHov ? KitInk.Deepen(p.T.Accent, p.T.OnAccent, 0.10f)
                    : p.T.Accent;
                p.FillRound(launchBtn, 10, lBg);
                float lcy = launchBtn.Y + priH / 2;
                p.Play(launchBtn.X + 20, lcy, 9f, p.T.OnAccent);
                p.Text(Lang.T("Luncurkan"), Ink.Semi(13f), p.T.OnAccent, launchBtn.X + 34, lcy, 100, StringAlignment.Near);
                DrawKeycap("ENTER", launchBtn.Right - 10, lcy, true, true);
                Unsquish(launchBtn, lSq);

                // Secondary Actions (Pin/Location + Admin/Menu)
                float halfW = (launchBtn.Width - 8) / 2f;
                var secL = new RectangleF(launchBtn.X, secY, halfW, secH);
                var secR = new RectangleF(secL.Right + 8, secY, halfW, secH);

                if (e.Uri.Length == 0)
                {
                    if (e.File)
                    {
                        DrawSecBtn(secL, "insp_loc", '\uE8B7', Lang.T("Lokasi"));
                        DrawSecBtn(secR, "insp_menu", '\uE712', Lang.T("Opsi"));
                    }
                    else
                    {
                        bool pinned = t.Pin || t.IsPinned || IsEntryPinned(e);
                        DrawSecBtn(secL, "insp_pin", pinned ? '\uE77A' : '\uE718', pinned ? Lang.T("Lepas pin") : Lang.T("Semat"));
                        if (!e.Target.Contains("!")) DrawSecBtn(secR, "insp_admin", '\uEA18', Lang.T("Admin"));
                        else DrawSecBtn(secR, "insp_menu", '\uE712', Lang.T("Opsi"));
                    }
                }
                else
                {
                    var fullSec = new RectangleF(launchBtn.X, secY, launchBtn.Width, secH);
                    DrawSecBtn(fullSec, "gear", '\uE713', Lang.T("Pengaturan Windows"));
                }
            }

            void DrawSecBtn(RectangleF r, string id, char glyph, string label)
            {
                hits.Add(new KeyValuePair<RectangleF, string>(r, id));
                var sq = Squish(id, r, 0.05f);
                bool hov = hotId == id, down = Down(id);
                p.FillRound(r, 9, down ? p.T.FillPressed : hov ? p.T.FillHover : p.T.Fill);
                p.StrokeRound(r, 9, hov ? p.T.Accent : p.T.Line, 1f);
                float cy = r.Y + r.Height / 2;
                var f = Ink.SmallSemi(11.5f);
                float tw = p.Measure(label, f);
                float tot = 16 + tw;
                float sx = r.X + (r.Width - tot) / 2;
                p.Icon(glyph, 11.5f, hov ? p.T.Accent : p.T.Sub, sx + 6, cy);
                p.Text(label, f, hov ? p.T.Text : p.T.Sub, sx + 16, cy, r.Width - 20, StringAlignment.Near);
                Unsquish(r, sq);
            }

            void DrawInspectorEmpty(RectangleF r)
            {
                float cx = r.X + r.Width / 2;
                float cy = r.Y + r.Height / 2 - 20;
                var orb = new RectangleF(cx - 30, cy - 42, 60, 60);
                p.FillRound(orb, 16, Ink.A(p.T.Accent, 0.14f));
                p.StrokeRound(orb, 16, Ink.A(p.T.Accent, 0.4f), 1.2f);
                p.Icon(query.Trim().Length > 0 ? '\uE721' : '\uE7FC', 24f, p.T.Accent, cx, cy - 12);

                if (query.Trim().Length > 0)
                {
                    p.Text(Lang.T("Tidak ada target"), Ink.Semi(14f), p.T.Text, cx, cy + 38, r.Width - 24, StringAlignment.Center);
                    p.Text(Lang.T("Cari langsung di File Explorer"), Ink.Small(11.5f), p.T.Sub, cx, cy + 58, r.Width - 24, StringAlignment.Center);
                    var btn = new RectangleF(r.X + 14, r.Bottom - 54, r.Width - 28, 38);
                    hits.Add(new KeyValuePair<RectangleF, string>(btn, "files"));
                    p.FillRound(btn, 10, hotId == "files" ? KitInk.Deepen(p.T.Accent, p.T.OnAccent, 0.1f) : p.T.Accent);
                    p.Text(Lang.T("Cari di berkas"), Ink.Semi(12.5f), p.T.OnAccent, btn.X + btn.Width / 2, btn.Y + 19, btn.Width - 16, StringAlignment.Center);
                }
                else
                {
                    p.Text(Lang.T("Siap diluncurkan"), Ink.Semi(14f), p.T.Text, cx, cy + 38, r.Width - 24, StringAlignment.Center);
                    p.Text(Lang.T("Pilih aplikasi atau ketik nama"), Ink.Small(11.5f), p.T.Sub, cx, cy + 58, r.Width - 24, StringAlignment.Center);
                }
            }

            // Right Column: Scrollable Loadout / Catalog / Recent / Search Deck
            void DrawRightDeck()
            {
                var st = g.Save();
                g.SetClip(new RectangleF(RightX - 4, BodyTop - 2, RightW + 10, ViewH + 2));

                if (query.Trim().Length > 0)
                {
                    SectionHeader(Lang.T("Hasil target"), 0, hitsRanked.Count > 0 ? hitsRanked.Count.ToString() : null, null, null);
                    if (loading) DeckNote(Lang.T("Memuat aplikasi…"), HeadH + 20);
                    else if (hitsRanked.Count == 0) DeckNote(Lang.F("Tidak ada aplikasi bernama \"{0}\"", query.Trim()), HeadH + 20);
                    if (settingHits.Count > 0) SectionHeader(Lang.T("Pengaturan"), settingsTop, settingHits.Count.ToString(), null, null);
                }
                else if (activeTab == 1)
                {
                    string sortLbl = sortFrequent ? Lang.T("Sering dipakai") : "A–Z";
                    SectionHeader(Lang.T("Katalog aplikasi"), 0, catalog != null ? catalog.Count.ToString() : null, sortLbl, "sort_toggle");
                    if (loading) DeckNote(Lang.T("Memuat aplikasi…"), HeadH + 34);
                }
                else if (activeTab == 2)
                {
                    SectionHeader(Lang.T("Berkas & aplikasi terbaru"), 0, recent.Count > 0 ? recent.Count.ToString() : null, null, null);
                    if (recent.Count == 0) DeckNote(Lang.T("Belum ada berkas terbaru"), HeadH + 34);
                }
                else
                {
                    string allAct = catalog != null && catalog.Count > 0 ? Lang.F("Semua ({0})", catalog.Count) : Lang.T("Semua aplikasi");
                    SectionHeader(Lang.T("Slot cepat"), 0, pins.Count > 0 ? pins.Count.ToString() : null, allAct, "tab_1");
                    if (pins.Count == 0) DeckNote(importing ? Lang.T("Memuat…") : Lang.T("Klik kanan aplikasi, lalu Sematkan ke Start"), HeadH + 20);

                    SectionHeader(Lang.T("Jejak terbaru"), recentTop, null, recent.Count > 4 ? Lang.T("Lihat semua") : null, recent.Count > 4 ? "tab_2" : null);
                    if (recent.Count == 0) DeckNote(Lang.T("Belum ada berkas terbaru"), recentTop + HeadH + 18);

                    SectionHeader(Lang.T("Semua aplikasi"), allTop, catalog != null ? catalog.Count.ToString() : null, null, null);
                    if (loading) DeckNote(Lang.T("Memuat aplikasi…"), allTop + HeadH + 24);
                }

                // Draw visible tiles
                int activeIdx = hot >= 0 && hot < tiles.Count ? hot : sel;
                for (int i = 0; i < tiles.Count; i++)
                {
                    var t = tiles[i];
                    var r = new RectangleF(t.Rect.X, t.Rect.Y + BodyTop - scroll, t.Rect.Width, t.Rect.Height);
                    if (r.Bottom < BodyTop - 4 || r.Top > H - Foot + 4) continue;

                    string id = t.Id;
                    hits.Add(new KeyValuePair<RectangleF, string>(r, id));
                    bool on = activeIdx == i;
                    var sq = Squish(id, r, t.Style == TileStyle.CatalogTile ? 0.05f : 0.025f);
                    var icon = IconOf(t.Entry);

                    switch (t.Style)
                    {
                        case TileStyle.LoadoutCard: DrawLoadoutCard(t, r, icon, on, id); break;
                        case TileStyle.RecentRow: DrawRecentRow(t, r, icon, on, id); break;
                        case TileStyle.SearchRow: DrawSearchRow(t, r, icon, on, id); break;
                        default: DrawCatalogTile(t, r, icon, on, id); break;
                    }
                    Unsquish(r, sq);
                }

                // Search footer quick link to Windows Explorer search
                if (query.Trim().Length > 0)
                {
                    float fy = BodyTop - scroll + contentH - 2;
                    var fr = new RectangleF(RightX, fy, RightW, 38);
                    if (fr.Bottom >= BodyTop && fr.Top <= H - Foot)
                    {
                        hits.Add(new KeyValuePair<RectangleF, string>(fr, "files"));
                        bool fHov = hotId == "files";
                        p.FillRound(fr, 10, fHov ? p.T.FillHover : p.T.Fill);
                        p.StrokeRound(fr, 10, fHov ? p.T.Accent : p.T.Line, 1f);
                        p.Icon((char)0xE8B7, 14f, fHov ? p.T.Accent : p.T.Sub, fr.X + 20, fr.Y + 19);
                        p.Text(Lang.F("Cari \"{0}\" di berkas", query.Trim()), Ink.Semi(12f), p.T.Text, fr.X + 38, fr.Y + 19, fr.Width - 54, StringAlignment.Near);
                    }
                }

                g.Restore(st);

                // Slim scrollbar
                float totalH = query.Trim().Length > 0 ? contentH + 46 : contentH;
                if (totalH > ViewH)
                {
                    float thumb = Math.Max(28, ViewH * ViewH / totalH);
                    float y = BodyTop + (ViewH - thumb) * scroll / Math.Max(1, totalH - ViewH);
                    p.FillRound(new RectangleF(W - 9, y, 3.5f, thumb), 1.75f, Ink.A(p.T.Accent, 0.55f));
                }
            }

            void SectionHeader(string title, float y, string count, string action, string id)
            {
                float cy = BodyTop - scroll + y + HeadH / 2 - 2;
                if (cy < BodyTop - HeadH || cy > H - Foot + HeadH) return;

                // Small vertical accent bar + title
                p.FillRound(new RectangleF(RightX, cy - 5.5f, 3f, 11f), 1.5f, p.T.Accent);
                var tf = Ink.SmallSemi(11.5f);
                string up = title.ToUpperInvariant();
                float tw = p.Measure(up, tf);
                p.Text(up, tf, p.T.Sub, RightX + 9, cy, 240, StringAlignment.Near);

                float ruleStart = RightX + 14 + tw;
                if (!string.IsNullOrEmpty(count))
                {
                    var cf = Ink.Mono(10f);
                    float cw = p.Measure(count, cf) + 10;
                    var cr = new RectangleF(RightX + 14 + tw, cy - 8, cw, 16);
                    p.FillRound(cr, 5, p.T.Fill);
                    p.Text(count, cf, p.T.Faint, cr.X + cw / 2, cy, cw, StringAlignment.Center);
                    ruleStart = cr.Right + 8;
                }

                float ruleEnd = RightX + RightW;
                if (action != null && id != null)
                {
                    var af = Ink.SmallSemi(11f);
                    float aw = p.Measure(action, af) + 30;
                    var ab = new RectangleF(RightX + RightW - aw, cy - 11, aw, 22);
                    hits.Add(new KeyValuePair<RectangleF, string>(ab, id));
                    bool hov = hotId == id;
                    p.FillRound(ab, 7, hov ? p.T.FillHover : p.T.Fill);
                    p.StrokeRound(ab, 7, hov ? p.T.Accent : p.T.Line, 0.9f);
                    p.Text(action, af, hov ? p.T.Text : p.T.Sub, ab.X + 9, cy, aw - 22, StringAlignment.Near);
                    p.Icon((char)0xE76C, 8f, hov ? p.T.Accent : p.T.Sub, ab.Right - 10, cy);
                    ruleEnd = ab.X - 8;
                }

                if (ruleEnd > ruleStart + 12)
                    g.DrawLine(p.P(p.T.Line, 1f), ruleStart, cy, ruleEnd, cy);
            }

            void DrawLoadoutCard(Tile t, RectangleF r, Bitmap icon, bool on, string id)
            {
                bool pressed = pressId == id;
                Color bg = pressed ? p.T.FillPressed
                    : on ? (Ink.HighContrast ? p.T.FillHover : Ink.A(p.T.Accent, p.T.IsDark ? 0.16f : 0.11f))
                    : p.T.Fill;
                p.FillRound(r, 11, bg);
                p.StrokeRound(r, 11, on ? p.T.Accent : p.T.Line, on ? 1.4f : 1f);
                if (on && !Ink.HighContrast)
                    p.FillRound(new RectangleF(r.X + 4f, r.Y + 13, 3f, r.Height - 26), 1.5f, p.T.Accent);

                // Icon
                var ir = new RectangleF(r.X + 12, r.Y + (r.Height - 34) / 2, 34, 34);
                DrawAppIcon(t.Entry, icon, ir, 9, 13f);

                // Slot index tag (01..06) at top-right
                if (t.SlotIndex > 0)
                {
                    string slot = t.SlotIndex.ToString("00");
                    p.Text(slot, Ink.Mono(10.5f), on ? p.T.Accent : p.T.Faint, r.Right - 8, r.Y + 11, 26, StringAlignment.Far);
                }

                // App name
                Color fg = on && Ink.HighContrast ? p.T.OnAccent : p.T.Text;
                var nameR = new RectangleF(ir.Right + 10, r.Y + 16, r.Right - ir.Right - 16, r.Height - 24);
                p.Text(t.Entry.Name, Ink.Semi(12f), fg, nameR.X, r.Y + r.Height / 2 + 2, nameR.Width, StringAlignment.Near);
            }

            void DrawRecentRow(Tile t, RectangleF r, Bitmap icon, bool on, string id)
            {
                bool pressed = pressId == id;
                Color bg = pressed ? p.T.FillPressed : on ? p.T.FillHover : p.T.Fill;
                p.FillRound(r, 10, bg);
                p.StrokeRound(r, 10, on ? p.T.Accent : p.T.Line, on ? 1.3f : 0.9f);

                var ir = new RectangleF(r.X + 10, r.Y + (r.Height - 30) / 2, 30, 30);
                DrawAppIcon(t.Entry, icon, ir, 8, 11.5f);

                float tx = ir.Right + 10;
                float tw = r.Right - tx - 10;
                Color fg = on && Ink.HighContrast ? p.T.OnAccent : p.T.Text;
                Color subC = on && Ink.HighContrast ? p.T.OnAccent : p.T.Sub;
                p.Text(t.Entry.Name, Ink.Semi(12.5f), fg, tx, r.Y + r.Height / 2 - 8f, tw, StringAlignment.Near);
                p.Text(t.Entry.Sub, Ink.Small(11.5f), subC, tx, r.Y + r.Height / 2 + 8.5f, tw, StringAlignment.Near);
            }

            void DrawCatalogTile(Tile t, RectangleF r, Bitmap icon, bool on, string id)
            {
                bool pressed = pressId == id;
                Color bg = pressed ? p.T.FillPressed
                    : on ? (Ink.HighContrast ? p.T.FillHover : Ink.A(p.T.Accent, p.T.IsDark ? 0.16f : 0.11f))
                    : p.T.Fill;
                p.FillRound(r, 11, bg);
                p.StrokeRound(r, 11, on ? p.T.Accent : Ink.A(p.T.Line, 0.7f), on ? 1.4f : 0.9f);
                if (on && !Ink.HighContrast) DrawBrackets(r, 11f, 4f, p.T.Accent, 1.5f);

                var ir = new RectangleF(r.X + (r.Width - 36) / 2, r.Y + 11, 36, 36);
                DrawAppIcon(t.Entry, icon, ir, 9, 13.5f);

                if (t.IsPinned)
                    p.Circle(r.Right - 9, r.Y + 9, 2.6f, p.T.Accent);

                Color fg = on && Ink.HighContrast ? p.T.OnAccent : p.T.Text;
                p.Text(t.Entry.Name, Ink.Small(12f), fg, r.X + r.Width / 2, r.Y + 64, r.Width - 10, StringAlignment.Center);
            }

            void DrawSearchRow(Tile t, RectangleF r, Bitmap icon, bool on, string id)
            {
                bool pressed = pressId == id;
                bool topHit = t.SlotIndex == 1;
                Color bg = pressed ? p.T.FillPressed
                    : on ? (Ink.HighContrast ? p.T.FillHover : Ink.A(p.T.Accent, p.T.IsDark ? 0.17f : 0.12f))
                    : topHit ? Ink.A(p.T.Fill, 1.25f) : p.T.Fill;
                p.FillRound(r, 10, bg);
                p.StrokeRound(r, 10, on ? p.T.Accent : p.T.Line, on ? 1.4f : 0.9f);
                if (on && !Ink.HighContrast)
                    p.FillRound(new RectangleF(r.X + 4f, r.Y + 9, 3f, r.Height - 18), 1.5f, p.T.Accent);

                float cy = r.Y + r.Height / 2;
                float cursorX = r.X + 12;

                // Rank badge (#1 in Accent pill, 02.. in subtle mono)
                if (t.SlotIndex > 0)
                {
                    string rk = t.SlotIndex == 1 ? "#1" : t.SlotIndex.ToString("00");
                    var rf = Ink.Mono(10f);
                    var rr = new RectangleF(cursorX, cy - 10, 24, 20);
                    if (topHit)
                    {
                        p.FillRound(rr, 6, p.T.Accent);
                        p.Text(rk, rf, p.T.OnAccent, rr.X + 12, cy, 24, StringAlignment.Center);
                    }
                    else
                    {
                        p.Text(rk, rf, p.T.Faint, rr.X + 12, cy, 24, StringAlignment.Center);
                    }
                    cursorX = rr.Right + 8;
                }

                // Icon
                var ir = new RectangleF(cursorX, cy - 15, 30, 30);
                DrawAppIcon(t.Entry, icon, ir, 8, 11.5f);
                float textX = ir.Right + 11;

                // Right-side badge(s)
                float rightEdge = r.Right - 10;
                if (on)
                {
                    float kw = DrawKeycap("ENTER", rightEdge, cy, false, true);
                    rightEdge -= kw + 8;
                }
                string badge = t.Entry.Uri.Length > 0 ? Lang.T("Pengaturan")
                    : t.IsPinned ? Lang.T("Loadout")
                    : t.MatchKind != StartMatchKind.None ? StartSearch.MatchBadge(t.MatchKind) : "";
                if (badge.Length > 0)
                {
                    var bf = Ink.Mono(10.5f);
                    float bw = p.Measure(badge, bf) + 12;
                    var br = new RectangleF(rightEdge - bw, cy - 9.5f, bw, 19);
                    p.FillRound(br, 5, Ink.HighContrast ? p.T.Fill : Ink.A(p.T.Accent, t.IsPinned ? 0.16f : 0.08f));
                    p.Text(badge, bf, t.IsPinned ? p.T.Accent : p.T.Sub, br.X + bw / 2, cy, bw, StringAlignment.Center);
                    rightEdge = br.X - 8;
                }

                float maxW = Math.Max(40, rightEdge - textX);
                Color fg = on && Ink.HighContrast ? p.T.OnAccent : p.T.Text;
                Color hl = on && Ink.HighContrast ? p.T.OnAccent : p.T.Accent;
                if (!string.IsNullOrEmpty(t.Entry.Sub))
                {
                    DrawHighlightedText(t.Entry.Name, t.MatchMask, Ink.Semi(13f), fg, hl, textX, cy - 8f, maxW);
                    p.Text(t.Entry.Sub, Ink.Small(11.5f), on && Ink.HighContrast ? p.T.OnAccent : p.T.Sub, textX, cy + 8.5f, maxW, StringAlignment.Near);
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
                // Check if full string fits; if truncated, fall back to plain ellipsized text so clipping stays clean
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

            // Draws the real shell icon, or a crisp styled game-monogram emblem while loading / in fixture mode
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
                    tileBg = Ink.A(baseTint, p.T.IsDark ? 0.24f : 0.16f);
                    tileFg = Ink.Label(key, !p.T.IsDark);
                    if (tileFg.IsEmpty) tileFg = p.T.Accent;
                }
                p.FillRound(r, radius, tileBg);
                p.StrokeRound(r, radius, Ink.A(tileFg, 0.32f), 1f);
                if (e.File)
                    p.Icon((char)0xE8A5, monoPx, tileFg, r.X + r.Width / 2, r.Y + r.Height / 2);
                else if (e.Uri.Length > 0)
                    p.Icon((char)0xE713, monoPx, tileFg, r.X + r.Width / 2, r.Y + r.Height / 2);
                else
                    p.Text(e.Monogram, Ink.Display(monoPx), tileFg, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width, StringAlignment.Center);
            }

            void DeckNote(string text, float y)
            {
                p.TextCenter(text, Ink.Small(12f), p.T.Sub, RightX + RightW / 2, BodyTop - scroll + y);
            }

            void DrawConsoleBar()
            {
                float cy = H - Foot / 2;
                float x = Pad;
                x = DrawHintPair("↑↓←→", Lang.T("Pilih"), x, cy);
                x = DrawHintPair("ENTER", Lang.T("Buka"), x, cy);
                if (query.Length == 0)
                {
                    x = DrawHintPair("TAB", Lang.T("Ganti tab"), x, cy);
                    x = DrawHintPair("CTRL+1-6", Lang.T("Slot cepat"), x, cy);
                }
                else
                {
                    x = DrawHintPair("CTRL+SHIFT+ENTER", Lang.T("Admin"), x, cy);
                }
                DrawHintPair("ESC", query.Length > 0 ? Lang.T("Hapus") : Lang.T("Tutup"), x, cy);

                // Right telemetry status
                int n = catalog != null ? catalog.Count : 0;
                string status = n > 0 ? Lang.F("{0} aplikasi terindeks", n) : "DESKMATE DECK";
                p.Text(status, Ink.Mono(10.5f), p.T.Faint, W - Pad - 12, cy, 220, StringAlignment.Far);
                p.Circle(W - Pad - 3, cy, 3f, p.T.Positive);
            }

            float DrawHintPair(string key, string label, float x, float cy)
            {
                float kw = DrawKeycap(key, x, cy, false, false);
                var lf = Ink.Small(11.5f);
                float lw = p.Measure(label, lf);
                p.Text(label, lf, p.T.Sub, x + kw + 5, cy, lw + 4, StringAlignment.Near);
                return x + kw + 5 + lw + 12;
            }

            static RectangleF Inset(RectangleF r, float d) { return new RectangleF(r.X + d, r.Y + d, r.Width - d * 2, r.Height - d * 2); }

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
                if (hot >= 0 && hot < tiles.Count) inspected = hot;
            }

            void SwitchTab(int tab)
            {
                tab = ((tab % 3) + 3) % 3;
                if (activeTab == tab && query.Length == 0) return;
                activeTab = tab;
                scroll = scrollTo = 0;
                sel = 0;
                inspected = 0;
                hot = -1;
                layoutDirty = true;
                RequestRender();
            }

            Tile ActiveTile()
            {
                int idx = inspected >= 0 && inspected < tiles.Count ? inspected : (sel >= 0 && sel < tiles.Count ? sel : -1);
                return idx >= 0 ? tiles[idx] : null;
            }

            protected override void Clicked(string id, MouseButtons button)
            {
                int t = TileOf(id);
                if (t >= 0 && t < tiles.Count)
                {
                    sel = inspected = t;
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
                        sel = inspected = 0;
                        layoutDirty = true;
                        RequestRender();
                        break;
                    case "insp_launch":
                        var at = ActiveTile();
                        if (at != null) Launch(at.Entry, false);
                        break;
                    case "insp_admin":
                        var aa = ActiveTile();
                        if (aa != null) Launch(aa.Entry, true);
                        break;
                    case "insp_loc":
                        var al = ActiveTile();
                        if (al != null && al.Entry.File) { Open("explorer.exe", "/select,\"" + al.Entry.Target + "\""); Done(); }
                        break;
                    case "insp_pin":
                        var ap = ActiveTile();
                        if (ap != null && ap.Entry.Uri.Length == 0 && !ap.Entry.File) TogglePin(ap.Entry);
                        break;
                    case "insp_menu":
                        var am = ActiveTile();
                        if (am != null) TileMenu(am);
                        break;
                    case "toall": SwitchTab(1); break;
                    case "files": Open("search-ms:query=" + Uri.EscapeDataString(query.Trim()), null); Done(); break;
                    case "gear": Open("ms-settings:", null); Done(); break;
                    case "power": PowerMenu(); break;
                    case "me": AccountMenu(); break;
                }
            }

            void TogglePin(AppEntry e)
            {
                var targets = PinTargets();
                bool pinned = targets.Exists(x => string.Equals(x, e.Target, StringComparison.OrdinalIgnoreCase));
                if (pinned) targets.RemoveAll(x => string.Equals(x, e.Target, StringComparison.OrdinalIgnoreCase));
                else targets.Add(e.Target);
                SavePins(targets);
            }

            protected override void Wheel(string id, int delta)
            {
                ScrollTo(scrollTo - Math.Sign(delta) * 76f);
                hot = -1;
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
                inspected = 0;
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
                inspected = sel;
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
