using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;
using Windows.ApplicationModel;
using Windows.Storage.Streams;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Deskmate
{
    class NotifItem
    {
        public uint Id;
        public string AppId = "", AppName = "", Title = "", Body = "";
        // Toast identifier inside its app; needed to drop it from Action Center
        public string Tag = "", Group = "";
        public DateTime Time;
        public bool Chat, Held;
        public Bitmap Logo;
    }

    // Notification centre; change key gates re-listing
    static class NotifSource
    {
        static readonly string[] ChatApps = { "whatsapp", "telegram", "teams", "discord", "slack", "signal", "messenger", "instagram",
                                              "yourphone", "phone link", "outlook", "windowscommunicationsapps", "thunderbird", "zoom", "line" };
        static readonly string[] Browsers = { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi" };
        static readonly string[] ChatSites = { "whatsapp", "telegram", "discord", "slack", "messenger", "instagram", "mail.google", "outlook" };
        static readonly Dictionary<string, Bitmap> logos = new Dictionary<string, Bitmap>();
        static readonly Dictionary<string, (long Length, long Ticks)> failedLogoFiles = new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications");

        // WinRT only serves a process with package identity; Deskmate ships as a loose exe
        static bool? packaged;
        public static bool Packaged
        {
            get
            {
                if (packaged == null)
                {
                    try { var _ = Package.Current.Id.FamilyName; packaged = true; }
                    catch (Exception) { packaged = false; }
                }
                return packaged.Value;
            }
        }

        public static UserNotificationListenerAccessStatus Access()
        {
            // Unpackaged: the listener cannot be consulted at all, and the database
            // needs no permission, so there is nothing for the panel to report
            if (!Packaged) return UserNotificationListenerAccessStatus.Allowed;
            return UserNotificationListener.Current.GetAccessStatus();
        }

        public static void RequestAccess(Action done)
        {
            if (!Packaged) { if (done != null) done(); return; }
            var op = UserNotificationListener.Current.RequestAccessAsync();
            op.Completed = delegate { done(); };
        }

        // Packaged builds talk to the listener; loose builds read the database
        public static List<NotifItem> Read()
        {
            List<NotifItem> list;
            if (Packaged)
            {
                list = ReadWinRt();
                var liveIds = new HashSet<uint>();
                foreach (var n in list) liveIds.Add(n.Id);
                PruneDismissed(liveIds);
            }
            else
            {
                list = ReadDbInternal(out var liveDbIds, out bool dbOk);
                if (dbOk) PruneDismissed(liveDbIds);
            }
            SkipClearing(list);
            // A cleared toast stays cleared even while the database still holds it
            return FilterDismissed(list);
        }

        public static List<NotifItem> ReadWinRt()
        {
            var list = new List<NotifItem>();
            foreach (var n in MediaService.Await(UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast)))
            {
                var item = new NotifItem { Id = n.Id, Time = n.CreationTime.UtcDateTime };
                try
                {
                    item.AppId = n.AppInfo.AppUserModelId ?? "";
                    item.AppName = n.AppInfo.DisplayInfo.DisplayName ?? "";
                }
                catch (Exception) { }
                if (item.AppName.Length == 0) item.AppName = item.AppId;
                var texts = new List<string>();
                try
                {
                    var binding = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                    if (binding != null)
                        foreach (var t in binding.GetTextElements())
                        {
                            string s = Fmt.OneLine(t.Text, 300);
                            if (s.Length > 0) texts.Add(s);
                        }
                }
                catch (Exception ex) { Log.Write("notif text: " + ex.Message); }
                if (texts.Count > 0) item.Title = texts[0];
                if (texts.Count > 1) item.Body = string.Join(" · ", texts.GetRange(1, texts.Count - 1));
                item.Chat = IsChat(item.AppId + " " + item.AppName, string.Join(" ", texts));
                item.Logo = LogoFor(item.AppId, n.AppInfo);
                list.Add(item);
            }
            list.Sort((a, b) => b.Time.CompareTo(a.Time));
            return list;
        }

        // Clearing works on Deskmate's own list for any build: the listener can only drop
        // toasts for a packaged process, and this is the only path that always works
        public static bool CanRemove { get { return true; } }

        static readonly object dismissedGate = new object();
        static readonly object writeGate = new object();
        static readonly ManualResetEventSlim writeIdle = new ManualResetEventSlim(true);
        static HashSet<string> dismissed;
        static bool dismissedDirty, writeScheduled;
        static long dismissedGen;

        static string DismissFile { get { return Path.Combine(Settings.Dir, "notif-dismissed.txt"); } }

        // One line per cleared toast, so it stays gone after the DB still holds it
        static HashSet<string> Dismissed
        {
            get
            {
                lock (dismissedGate)
                {
                    if (dismissed != null) return dismissed;
                    dismissed = new HashSet<string>(StringComparer.Ordinal);
                    try
                    {
                        if (File.Exists(DismissFile))
                            foreach (var line in File.ReadAllLines(DismissFile))
                                if (line.Length > 0) dismissed.Add(line);
                    }
                    catch (Exception ex) { Log.Write("notif dismissed read: " + ex.Message); }
                    return dismissed;
                }
            }
        }

        public static string Sign(uint id, string appId, string tag) { return id + "\t" + appId + "\t" + tag; }

        public static bool IsDismissed(uint id, string appId, string tag)
        {
            lock (dismissedGate) return Dismissed.Contains(Sign(id, appId, tag));
        }

        static List<NotifItem> FilterDismissed(List<NotifItem> list)
        {
            lock (dismissedGate)
            {
                var set = Dismissed;
                if (set.Count == 0) return list;
                return list.FindAll(n => !set.Contains(Sign(n.Id, n.AppId, n.Tag)));
            }
        }

        public static void Dismiss(IEnumerable<NotifItem> items)
        {
            bool changed = false;
            bool needWrite;
            lock (dismissedGate)
            {
                var set = Dismissed;
                foreach (var n in items)
                    if (set.Add(Sign(n.Id, n.AppId, n.Tag))) changed = true;
                if (changed)
                {
                    dismissedDirty = true;
                    dismissedGen++;
                }
                needWrite = dismissedDirty;
            }
            if (needWrite) ScheduleDismissWrite();
            if (!changed) return;
            // Action Center is best effort; the local list already dropped it
            ThreadPool.QueueUserWorkItem(delegate
            {
                foreach (var n in items) DropFromHistory(n);
            });
        }

        static void ScheduleDismissWrite()
        {
            lock (writeGate)
            {
                if (writeScheduled) return;
                writeScheduled = true;
                writeIdle.Reset();
            }
            ThreadPool.QueueUserWorkItem(delegate { RunDismissWriter(); });
        }

        static void RunDismissWriter()
        {
            while (true)
            {
                string[] snapshot;
                long gen;
                lock (dismissedGate)
                {
                    if (!dismissedDirty || dismissed == null)
                    {
                        lock (writeGate)
                        {
                            writeScheduled = false;
                            writeIdle.Set();
                        }
                        return;
                    }
                    gen = dismissedGen;
                    snapshot = new string[dismissed.Count];
                    dismissed.CopyTo(snapshot);
                }

                bool ok = false;
                try
                {
                    Directory.CreateDirectory(Settings.Dir);
                    string path = DismissFile, temp = path + ".tmp";
                    File.WriteAllLines(temp, snapshot);
                    File.Move(temp, path, overwrite: true);
                    ok = true;
                }
                catch (Exception ex) { Log.Write("notif dismissed write: " + ex.Message); }

                lock (dismissedGate)
                {
                    if (ok && dismissedGen == gen) dismissedDirty = false;
                    if (!ok || !dismissedDirty)
                    {
                        lock (writeGate)
                        {
                            writeScheduled = false;
                            writeIdle.Set();
                        }
                        return;
                    }
                }
            }
        }

        // Waits for the pending write; a set left dirty by a failed write gets one more try first
        internal static void FlushDismissWrites(int timeoutMs = 5000)
        {
            bool dirty;
            lock (dismissedGate) dirty = dismissedDirty;
            if (dirty) ScheduleDismissWrite();
            writeIdle.Wait(timeoutMs);
        }

        static void PruneDismissed(HashSet<uint> liveIds)
        {
            if (liveIds == null) return;
            bool changed = false;
            lock (dismissedGate)
            {
                var set = Dismissed;
                if (set.Count == 0) return;
                List<string> stale = null;
                foreach (var sig in set)
                {
                    int t1 = sig.IndexOf('\t');
                    if (t1 <= 0) { (stale ??= new List<string>()).Add(sig); continue; }
                    int t2 = sig.IndexOf('\t', t1 + 1);
                    string appId = t2 > t1 ? sig.Substring(t1 + 1, t2 - t1 - 1) : sig.Substring(t1 + 1);
                    if (appId.StartsWith("phone:", StringComparison.Ordinal)) continue;
                    uint id;
                    if (!uint.TryParse(sig.Substring(0, t1), out id) || !liveIds.Contains(id))
                        (stale ??= new List<string>()).Add(sig);
                }
                if (stale != null)
                {
                    foreach (var s in stale) set.Remove(s);
                    dismissedDirty = true;
                    dismissedGen++;
                    changed = true;
                }
            }
            if (changed) ScheduleDismissWrite();
        }

        // Everything the database holds, not just what a page happens to show
        static readonly object clearGate = new object();
        static readonly List<NotifItem> clearing = new List<NotifItem>();
        static readonly Queue<bool?> clearQueue = new Queue<bool?>();
        static bool clearWorker;

        // A request made while another runs is queued for the same worker, never dropped
        public static void ClearAll(bool? chatOnly = null)
        {
            lock (clearGate)
            {
                if (!clearQueue.Contains(chatOnly)) clearQueue.Enqueue(chatOnly);
                if (clearWorker) return;
                clearWorker = true;
            }
            ThreadPool.QueueUserWorkItem(delegate { DrainClears(); });
        }

        static void DrainClears()
        {
            while (true)
            {
                bool? chatOnly;
                lock (clearGate)
                {
                    if (clearQueue.Count == 0)
                    {
                        // Dismissed set covers these from here on
                        clearing.Clear();
                        clearWorker = false;
                        return;
                    }
                    chatOnly = clearQueue.Dequeue();
                }
                try
                {
                    // Unfiltered: this must reach past the page limit
                    var all = ReadDb();
                    if (chatOnly.HasValue) all = all.FindAll(n => n.Chat == chatOnly.Value);
                    lock (clearGate) clearing.AddRange(all);
                    Dismiss(all);
                }
                catch (Exception ex) { Log.Write("notif clear all: " + ex.Message); }
            }
        }

        // Read() runs on the notif thread and drops what ClearAll just covered
        static void SkipClearing(List<NotifItem> list)
        {
            lock (clearGate)
            {
                if (clearing.Count == 0) return;
                var done = new HashSet<uint>();
                foreach (var n in clearing) done.Add(n.Id);
                list.RemoveAll(n => done.Contains(n.Id));
            }
        }

        // Packaged only: the listener refuses to touch toasts without package identity
        public static void Remove(uint id)
        {
            if (!Packaged) return;
            UserNotificationListener.Current.RemoveNotification(id);
        }

        // Same-package rule means this usually fails for other apps; never report it
        static void DropFromHistory(NotifItem n)
        {
            if (n.AppId.Length == 0) return;
            try
            {
                if (n.Tag.Length > 0)
                    ToastNotificationManager.History.Remove(n.Tag, n.Group.Length > 0 ? n.Group : "", n.AppId);
                else
                    ToastNotificationManager.History.Clear(n.AppId);
            }
            catch (ArgumentException) { }
            catch (Exception ex) { Log.Write("notif history drop: " + ex.GetType().Name); }
        }

        // Windows keeps its notifications in a database Deskmate opens read-only; false means nothing can be shown
        public static bool DbReadable()
        {
            IntPtr h;
            try
            {
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(Path.Combine(Dir, "wpndatabase.db") + "\0"), out h, 1, IntPtr.Zero) != 0)
                {
                    if (h != IntPtr.Zero) sqlite3_close(h);
                    return false;
                }
                sqlite3_close(h);
                return true;
            }
            catch (Exception) { return false; }
        }

        // Direct read of wpndatabase.db: no permission, no WinRT, no hang
        public static List<NotifItem> ReadDb()
        {
            return ReadDbInternal(out _, out _);
        }

        static List<NotifItem> ReadDbInternal(out HashSet<uint> liveDbIds, out bool dbOk)
        {
            var list = new List<NotifItem>();
            liveDbIds = null;
            dbOk = false;
            IntPtr h;
            if (sqlite3_open_v2(Encoding.UTF8.GetBytes(Path.Combine(Dir, "wpndatabase.db") + "\0"), out h, 2, IntPtr.Zero) != 0)
            {
                if (h != IntPtr.Zero) sqlite3_close(h);
                return list;
            }
            sqlite3_busy_timeout(h, 300);
            try
            {
                IntPtr stmt;
                // Handler row turns the toast's HandlerId into an app id
                const string sql = "select n.Id, n.Payload, n.ArrivalTime, coalesce(hh.PrimaryId, ''), n.Tag, n.[Group] from Notification n " +
                                   "left join NotificationHandler hh on hh.RecordId = n.HandlerId " +
                                   "where n.Type = 'toast' order by n.Id desc limit 60";
                if (sqlite3_prepare16_v2(h, sql, -1, out stmt, IntPtr.Zero) != 0) return list;
                int stepRc = 0;
                try
                {
                    while ((stepRc = sqlite3_step(stmt)) == 100)
                    {
                        var item = new NotifItem { Id = (uint)sqlite3_column_int64(stmt, 0) };
                        string payload = Column16(stmt, 1);
                        long arrival = sqlite3_column_int64(stmt, 2);
                        item.AppId = Column16(stmt, 3) ?? "";
                        // ArrivalTime is a FILETIME, so it is already UTC like the rest of Deskmate
                        try { item.Time = DateTime.FromFileTimeUtc(arrival); }
                        catch (Exception) { item.Time = DateTime.UtcNow; }
                        string logoFile = ParseToast(payload, item);
                        if (item.Title.Length == 0 && item.Body.Length == 0) continue;
                        if (item.AppName.Length == 0) item.AppName = NiceAppId(item.AppId);
                        item.Tag = Column16(stmt, 4) ?? "";
                        item.Group = Column16(stmt, 5) ?? "";
                        item.Chat = IsChat(item.AppId + " " + item.AppName, item.Title + " " + item.Body);
                        // Phone Link files each Android app under a sub-id the shell cannot
                        // resolve; its toast carries that app's real icon instead
                        item.Logo = LogoForFile(logoFile) ?? LogoForId(item.AppId);
                        list.Add(item);
                    }
                }
                finally { sqlite3_finalize(stmt); }

                if (stepRc == 101 && Dismissed.Count > 0)
                {
                    IntPtr idStmt;
                    if (sqlite3_prepare16_v2(h, "select Id from Notification where Type = 'toast'", -1, out idStmt, IntPtr.Zero) == 0)
                    {
                        var ids = new HashSet<uint>();
                        int idRc = 0;
                        try
                        {
                            while ((idRc = sqlite3_step(idStmt)) == 100)
                                ids.Add((uint)sqlite3_column_int64(idStmt, 0));
                        }
                        finally { sqlite3_finalize(idStmt); }
                        if (idRc == 101)
                        {
                            liveDbIds = ids;
                            dbOk = true;
                        }
                    }
                }
            }
            finally { sqlite3_close(h); }
            list.Sort((a, b) => b.Time.CompareTo(a.Time));
            return list;
        }

        // Text straight from the toast XML; first line is the title.
        // Returns the local appLogoOverride image, if the toast names one.
        static string ParseToast(string xml, NotifItem item)
        {
            string logo = null;
            if (string.IsNullOrEmpty(xml)) return null;
            try
            {
                var doc = new XmlDocument { XmlResolver = null };
                doc.LoadXml(xml);
                var nodes = doc.GetElementsByTagName("text");
                var texts = new List<string>();
                for (int i = 0; i < nodes.Count && texts.Count < 6; i++)
                {
                    var n = nodes[i];
                    if (n == null) continue;
                    string s = Fmt.OneLine(n.InnerText, 300);
                    if (s.Length > 0) texts.Add(s);
                }
                if (texts.Count > 0) item.Title = texts[0];
                if (texts.Count > 1) item.Body = string.Join(" · ", texts.GetRange(1, texts.Count - 1));
                foreach (XmlNode img in doc.GetElementsByTagName("image"))
                {
                    var el = img as XmlElement;
                    if (el == null || el.GetAttribute("placement") != "appLogoOverride") continue;
                    Uri uri;
                    // Local files only: never fetch a remote URL from a toast
                    if (Uri.TryCreate(el.GetAttribute("src"), UriKind.Absolute, out uri) && uri.IsFile) logo = uri.LocalPath;
                    break;
                }
            }
            catch (Exception ex) { Log.Write("notif payload: " + ex.Message); }
            return logo;
        }

        // Icon file named by the toast, cached by path like the app-id logos
        static Bitmap LogoForFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string key = "file:" + path;
            lock (logos)
            {
                Bitmap cached;
                if (logos.TryGetValue(key, out cached)) return cached;
            }
            Bitmap logo = null;
            long len = 0, ticks = 0;
            bool checkedMeta = false;
            try
            {
                var fi = new FileInfo(path);
                // Read bytes so the file is not locked while Phone Link rewrites it
                if (fi.Exists && fi.Length > 0 && fi.Length < 2 * 1024 * 1024)
                {
                    len = fi.Length;
                    ticks = fi.LastWriteTimeUtc.Ticks;
                    checkedMeta = true;
                    lock (logos)
                    {
                        if (failedLogoFiles.TryGetValue(path, out var fail) && fail.Length == len && fail.Ticks == ticks)
                            return null;
                    }
                    using (var ms = new MemoryStream(File.ReadAllBytes(path)))
                    using (var src = Image.FromStream(ms))
                        logo = Ink.Grayscale(src, 48, true);
                }
            }
            catch (Exception ex)
            {
                Log.Write("notif toast logo: " + ex.Message);
                logo = null;
                if (checkedMeta)
                {
                    lock (logos)
                    {
                        if (failedLogoFiles.Count >= 64) failedLogoFiles.Clear();
                        failedLogoFiles[path] = (len, ticks);
                    }
                }
            }
            // A missing file is retried next read; only a decoded icon is cached
            if (logo != null)
            {
                lock (logos)
                {
                    failedLogoFiles.Remove(path);
                    if (logos.Count >= 64)
                    {
                        var stale = new List<string>();
                        foreach (var k in logos.Keys) if (k.StartsWith("file:", StringComparison.Ordinal)) stale.Add(k);
                        foreach (var k in stale) logos.Remove(k);
                    }
                    logos[key] = logo;
                }
            }
            return logo;
        }

        // com.squirrel.Discord.Discord -> Discord, Microsoft.ScreenSketch_x!App -> ScreenSketch
        static string NiceAppId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            int bang = id.IndexOf('!');
            string s = bang > 0 ? id.Substring(0, bang) : id;
            int us = s.IndexOf('_');
            if (us > 0) s = s.Substring(0, us);
            int dot = s.LastIndexOf('.');
            if (dot >= 0 && dot + 1 < s.Length) s = s.Substring(dot + 1);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            return s;
        }

        static string Column16(IntPtr stmt, int col)
        {
            IntPtr p = sqlite3_column_text16(stmt, col);
            int bytes = sqlite3_column_bytes16(stmt, col);
            if (p == IntPtr.Zero || bytes <= 0) return "";
            return Marshal.PtrToStringUni(p, bytes / 2) ?? "";
        }

        // Off: Windows drops it after ~6 s
        public static bool Kept(string appId)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\" + appId))
                    return k == null || Convert.ToInt32(k.GetValue("ShowInActionCenter", 1)) != 0;
            }
            catch (Exception) { return true; }
        }

        // notif.apps, lowercased
        public static volatile string[] ExtraApps = new string[0];

        // Chat app by id alone; browsers carry more than chat
        public static bool ChatAppId(string appId)
        {
            string low = appId.ToLowerInvariant();
            foreach (var b in Browsers) if (low.Contains(b)) return false;
            return IsChat(appId, "");
        }

        static bool IsChat(string app, string text)
        {
            app = app.ToLowerInvariant();
            // Short names match whole words: "line" not "online"
            var words = app.Split(new[] { ' ', '.', '_', '!', '-', '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var c in ChatApps)
                if (c.Length <= 4 ? Array.IndexOf(words, c) >= 0 : app.Contains(c)) return true;
            foreach (var c in ExtraApps) if (app.Contains(c)) return true;
            bool browser = false;
            foreach (var b in Browsers) if (app.Contains(b)) browser = true;
            if (!browser) return false;
            text = text.ToLowerInvariant();
            foreach (var s in ChatSites) if (text.Contains(s)) return true;
            return false;
        }

        // Browser AUMID behind a site toast id, or null when the id is not a site
        static string SiteBrowser(string appId)
        {
            int bang = appId.IndexOf('!');
            if (bang <= 0 || appId.IndexOf("://", bang, StringComparison.Ordinal) < 0) return null;
            string owner = appId.Substring(0, bang);
            // Edge's package id is not its AppsFolder entry; other browsers use their own
            return owner.StartsWith("Microsoft.MicrosoftEdge", StringComparison.OrdinalIgnoreCase) ? "MSEdge" : owner;
        }

        // App icon by app id alone: the shell knows both packaged and packed-in apps
        static Bitmap LogoForId(string appId)
        {
            if (string.IsNullOrEmpty(appId)) return null;
            lock (logos)
            {
                Bitmap cached;
                if (logos.TryGetValue(appId, out cached)) return cached;
            }
            Bitmap logo = null;
            try
            {
                // shell:AppsFolder resolves an AUMID; a plain path resolves a file
                string item = appId.IndexOf(':') >= 0 ? appId : ShellApp.AppsFolderOf(appId);
                // A site toast is filed as "<browser>!https://site/"; the shell has no
                // entry for that, so show the browser, as Action Center does
                string browser = SiteBrowser(appId);
                if (browser != null) item = ShellApp.AppsFolderOf(browser);
                using (var raw = ShellApp.Icon(item, 48) ?? ShellApp.Icon(appId, 48))
                    if (raw != null) logo = Ink.Grayscale(raw, 48, true);
            }
            catch (Exception ex) { Log.Write("notif logo: " + ex.Message); logo = null; }
            lock (logos) logos[appId] = logo;
            return logo;
        }

        static Bitmap LogoFor(string appId, AppInfo info)
        {
            lock (logos)
            {
                Bitmap cached;
                if (logos.TryGetValue(appId, out cached)) return cached;
            }
            Bitmap logo = null;
            try
            {
                var reference = info.DisplayInfo.GetLogo(new Windows.Foundation.Size(64, 64));
                using (var stream = MediaService.Await(reference.OpenReadAsync()))
                {
                    ulong size = stream.Size;
                    if (size > 0 && size < 2 * 1024 * 1024)
                        using (var reader = new DataReader(stream.GetInputStreamAt(0)))
                        {
                            uint n = MediaService.Await(reader.LoadAsync((uint)size));
                            var bytes = new byte[n];
                            reader.ReadBytes(bytes);
                            using (var ms = new MemoryStream(bytes))
                            using (var src = Image.FromStream(ms))
                                logo = Ink.Grayscale(src, 48, true);
                        }
                }
            }
            catch (Exception) { logo = null; }
            lock (logos) logos[appId] = logo;
            return logo;
        }

        [DllImport("winsqlite3.dll")] static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_close(IntPtr db);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport("winsqlite3.dll", CharSet = CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr stmt, IntPtr tail);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_step(IntPtr stmt);
        [DllImport("winsqlite3.dll")] static extern long sqlite3_column_int64(IntPtr stmt, int col);
        [DllImport("winsqlite3.dll")] static extern IntPtr sqlite3_column_text16(IntPtr stmt, int col);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_column_bytes16(IntPtr stmt, int col);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_finalize(IntPtr stmt);
        internal static void CloseChangeKey(ref IntPtr db)
        {
            if (db == IntPtr.Zero) return;
            sqlite3_close(db);
            db = IntPtr.Zero;
        }

        // Changes on toast add/remove; null if unreadable
        internal static string ChangeKey(ref IntPtr db)
        {
            try
            {
                if (db == IntPtr.Zero)
                {
                    IntPtr h;
                    if (sqlite3_open_v2(Encoding.UTF8.GetBytes(Path.Combine(Dir, "wpndatabase.db") + "\0"), out h, 1, IntPtr.Zero) != 0)
                    {
                        if (h != IntPtr.Zero) sqlite3_close(h);
                        return null;
                    }
                    db = h;
                    sqlite3_busy_timeout(db, 300);
                }
                IntPtr stmt;
                if (sqlite3_prepare16_v2(db, "select count(*), coalesce(max(Id), 0) from Notification where Type = 'toast'", -1, out stmt, IntPtr.Zero) != 0)
                {
                    CloseChangeKey(ref db);
                    return null;
                }
                try
                {
                    if (sqlite3_step(stmt) != 100) return null;
                    return sqlite3_column_int64(stmt, 0) + ":" + sqlite3_column_int64(stmt, 1);
                }
                finally { sqlite3_finalize(stmt); }
            }
            catch (Exception ex) { Log.Write("notif key: " + ex.Message); return null; }
        }
    }

    class NotifWatcher : IDisposable
    {
        public event Action<UserNotificationListenerAccessStatus, List<NotifItem>> Updated;
        // Fires once per failure streak, not once per retry
        public event Action<string> Failed;

        readonly object state = new object();
        AutoResetEvent wake;
        FileSystemWatcher watcher;
        string lastKey;
        bool force = true;
        volatile bool enabled = true, disposed;
        int failures;
        string failure;
        DateTime retryUtc = DateTime.MinValue;

        // The panel shows an error state instead of "no messages"
        public bool Failing { get { lock (state) return failures > 0; } }
        public string Error { get { lock (state) return failure; } }

        public void Start()
        {
            lock (state)
            {
                if (disposed || wake != null) return;
                wake = new AutoResetEvent(true);
                try
                {
                    if (NotifSource.Access() == UserNotificationListenerAccessStatus.Unspecified)
                        NotifSource.RequestAccess(Refresh);
                }
                catch (Exception ex) { Log.Write("notif access: " + ex.Message); }
                if (Directory.Exists(NotifSource.Dir))
                {
                    try
                    {
                        watcher = new FileSystemWatcher(NotifSource.Dir, "wpndatabase.db*") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size };
                        watcher.Changed += WakeForChange;
                        watcher.Created += WakeForChange;
                        watcher.EnableRaisingEvents = true;
                    }
                    catch (Exception ex)
                    {
                        watcher?.Dispose();
                        watcher = null;
                        Log.Write("notif watch: " + ex.Message);
                    }
                }
                int pollMs = watcher != null ? 15000 : 1000;
                var t = new Thread(Prof.Wrap(() => Run(pollMs))) { IsBackground = true, Name = "notif" };
                t.SetApartmentState(ApartmentState.MTA);
                t.Start();
            }
        }

        public bool Enabled { set { enabled = value; if (value) Refresh(); } }

        void WakeForChange(object sender, FileSystemEventArgs e)
        {
            lock (state) if (!disposed) wake?.Set();
        }

        // User tapped "Coba lagi": drop the backoff and try at once
        public void Refresh()
        {
            lock (state)
            {
                if (disposed) return;
                retryUtc = DateTime.MinValue;
                force = true;
                wake?.Set();
            }
        }

        public void Dispose()
        {
            FileSystemWatcher oldWatcher;
            lock (state)
            {
                if (disposed) return;
                disposed = true;
                oldWatcher = watcher;
                watcher = null;
                Updated = null;
                Failed = null;
                wake?.Set();
            }
            oldWatcher?.Dispose();
        }

        void Run(int pollMs)
        {
            IntPtr db = IntPtr.Zero;
            try { Watch(pollMs, ref db); }
            finally
            {
                NotifSource.CloseChangeKey(ref db);
                lock (state)
                {
                    wake.Dispose();
                    wake = null;
                }
            }
        }

        void Watch(int pollMs, ref IntPtr db)
        {
            DateTime nextFull = DateTime.MinValue;
            while (!disposed)
            {
                // Rollups and settings writes can miss the watched files.
                int wait = enabled ? pollMs : Math.Max(pollMs, 15000);
                DateTime retry;
                lock (state) retry = retryUtc;
                if (enabled && retry != DateTime.MinValue)
                {
                    // A failing read retries slower each time instead of every 20 s
                    double ms = (retry - DateTime.UtcNow).TotalMilliseconds;
                    wait = (int)Math.Max(250, Math.Min(wait, ms));
                }
                if (wake.WaitOne(wait) && !disposed) Thread.Sleep(350);
                if (disposed) break;
                if (!enabled) continue;
                bool refresh;
                lock (state)
                {
                    retry = retryUtc;
                    if (retry != DateTime.MinValue && DateTime.UtcNow < retry) continue;
                    refresh = force;
                    force = false;
                }
                // A pending backoff means "try again even if the DB key looks unchanged"
                bool retryDue = retry != DateTime.MinValue;
                try
                {
                    string key = NotifSource.ChangeKey(ref db);
                    bool changed = key == null ? DateTime.UtcNow >= nextFull : key != lastKey;
                    if (disposed || (!refresh && !changed && !retryDue)) continue;
                    var access = NotifSource.Access();
                    List<NotifItem> list = access == UserNotificationListenerAccessStatus.Allowed ? NotifSource.Read() : null;
                    // Listing rewrites the DB; keep prior key
                    lastKey = key;
                    nextFull = DateTime.UtcNow.AddSeconds(20);
                    bool wasFailing;
                    lock (state)
                    {
                        wasFailing = failures > 0;
                        failures = 0;
                        failure = null;
                        retryUtc = DateTime.MinValue;
                    }
                    if (wasFailing) Log.Write("notif read: recovered");
                    var h = Updated;
                    if (h != null) h(access, list);
                }
                catch (Exception ex)
                {
                    int n;
                    lock (state)
                    {
                        failures++;
                        n = failures;
                        failure = ex.Message;
                        // 10 s, 20 s, 40 s, 80 s, then 120 s
                        retryUtc = DateTime.UtcNow.AddSeconds(Math.Min(120, 10 << Math.Min(4, n - 1)));
                    }
                    Log.Write("notif read: " + ex.Message);
                    if (n == 1)
                    {
                        var f = Failed;
                        if (f != null) f(ex.Message);
                    }
                }
            }
        }
    }
}
