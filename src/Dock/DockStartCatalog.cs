using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        sealed partial class StartCard
        {
            static List<AppEntry> catalog;
            static DateTime catalogUtc = DateTime.MinValue;
            static readonly Dictionary<string, Bitmap> iconCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
            static readonly object iconGate = new object(), profileGate = new object(), usageGate = new object();

            static List<AppEntry> cachedPins;

            static Dictionary<string, StartUsageStat> usageMap;
            static volatile List<AppEntry> cachedRecent;

            Thread iconThread;
            readonly Queue<AppEntry> iconQueue = new Queue<AppEntry>();
            readonly AutoResetEvent iconWake = new AutoResetEvent(false);
            volatile bool iconRun = true;
            int iconPx = 48;
            int iconRenderPosted;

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
        }
    }
}
