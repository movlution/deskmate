using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Deskmate
{
    // One value of a Windows notification setting, as a DWORD or a string
    sealed class NotifValue
    {
        public readonly bool IsText;
        public readonly int Number;
        public readonly string Text;

        NotifValue(bool isText, int number, string text) { IsText = isText; Number = number; Text = text; }

        public static NotifValue Dword(int n) { return new NotifValue(false, n, null); }

        public static NotifValue Str(string s) { return new NotifValue(true, 0, s ?? ""); }

        public bool Same(NotifValue other)
        {
            return other != null && IsText == other.IsText && (IsText ? Text == other.Text : Number == other.Number);
        }

        // The backup file keeps "-" for a value that was absent
        public string Pack() { return IsText ? "s:" + Text : "d:" + Number; }

        public static NotifValue Unpack(string s)
        {
            if (string.IsNullOrEmpty(s) || s == "-") return null;
            if (s.StartsWith("s:")) return Str(s.Substring(2));
            int n;
            return s.StartsWith("d:") && int.TryParse(s.Substring(2), out n) ? Dword(n) : null;
        }
    }

    // The per-app notification settings Windows keeps for the user; checks swap in a copy
    interface INotifRegistry
    {
        IList<string> AppIds();

        // Null when the value is absent
        NotifValue Get(string appId, string name);

        void Set(string appId, string name, NotifValue value);

        void Delete(string appId, string name);
    }

    sealed class WinNotifRegistry : INotifRegistry
    {
        public const string Root = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

        public IList<string> AppIds()
        {
            using (var root = Registry.CurrentUser.OpenSubKey(Root))
                return root == null ? new string[0] : root.GetSubKeyNames();
        }

        public NotifValue Get(string appId, string name)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + appId))
            {
                if (k == null) return null;
                object v = k.GetValue(name, null);
                if (v == null) return null;
                if (k.GetValueKind(name) == RegistryValueKind.String) return NotifValue.Str((string)v);
                return NotifValue.Dword(Convert.ToInt32(v));
            }
        }

        public void Set(string appId, string name, NotifValue value)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + appId, true))
            {
                if (k == null) return;
                if (value.IsText) k.SetValue(name, value.Text, RegistryValueKind.String);
                else k.SetValue(name, value.Number, RegistryValueKind.DWord);
            }
        }

        public void Delete(string appId, string name)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + appId, true))
                if (k != null) k.DeleteValue(name, false);
        }
    }

    // Windows banner and sound off for every app, so Deskmate is the one place a notification shows.
    // Only ShowBanner and SoundFile are written, and only after the originals are on disk.
    // Enabled is never touched: Windows keeps an app it was told to disable disabled even after the value is put back.
    static class NotifBanners
    {
        public const string ShowBanner = "ShowBanner", SoundFile = "SoundFile";

        static readonly string[] CriticalPrefixes =
        {
            "Windows.", "MicrosoftWindows.", "Microsoft.Windows", "Microsoft.SecHealth", "Microsoft.Defender", "windows.immersivecontrolpanel"
        };

        static readonly string[] CriticalParts = { "Defender", "WindowsUpdate", "SecurityHealth", "SecurityAndMaintenance" };

        public static string BackupPath { get { return System.IO.Path.Combine(Settings.Dir, "notif-backup.json"); } }

        // Security, updates, system prompts, alarms and the Settings app stay with Windows
        public static bool Critical(string appId)
        {
            if (string.IsNullOrEmpty(appId)) return true;
            foreach (var p in CriticalPrefixes) if (appId.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (var p in CriticalParts) if (appId.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // app id -> setting name -> original, packed ("-" when it was absent)
        sealed class Backup
        {
            public int V = 1;
            public Dictionary<string, Dictionary<string, string>> Apps = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        }

        static Backup Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    var b = new JavaScriptSerializer().Deserialize<Backup>(File.ReadAllText(path));
                    if (b != null && b.Apps != null) return b;
                }
            }
            catch (Exception ex) { Log.Write("notif backup read: " + ex.Message); }
            return new Backup();
        }

        // Replaced whole, so a crash leaves the old file or the new one
        static void Save(string path, Backup b)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(b));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        static NotifValue Ours(string name) { return name == ShowBanner ? NotifValue.Dword(0) : NotifValue.Str(""); }

        public static bool HasBackup(string path) { return File.Exists(path); }

        // Turns banner and sound off for each app that is not managed yet. Returns how many were added.
        // muted: apps the older "Deskmate penerima utama" already silenced, whose banner was on before that.
        public static int Apply(INotifRegistry reg, string path, ICollection<string> keep, ICollection<string> muted)
        {
            var b = Load(path);
            var fresh = new List<string>();
            var all = reg.AppIds();
            foreach (string id in all)
            {
                if (Critical(id) || (keep != null && keep.Contains(id)) || b.Apps.ContainsKey(id)) continue;
                var enabled = reg.Get(id, "Enabled");
                if (enabled != null && !enabled.IsText && enabled.Number == 0) continue;
                var saved = new Dictionary<string, string>();
                var banner = reg.Get(id, ShowBanner);
                saved[ShowBanner] = muted != null && muted.Contains(id) ? NotifValue.Dword(1).Pack() : banner == null ? "-" : banner.Pack();
                var sound = reg.Get(id, SoundFile);
                saved[SoundFile] = sound == null ? "-" : sound.Pack();
                b.Apps[id] = saved;
                fresh.Add(id);
            }
            // Apps the user took out of the list go back to what they were
            var released = new List<string>();
            foreach (var id in new List<string>(b.Apps.Keys))
                if (keep != null && keep.Contains(id)) released.Add(id);
            if (fresh.Count == 0 && released.Count == 0)
            {
                // An empty backup still says "turned on here"
                if (!File.Exists(path)) Save(path, b);
                return 0;
            }
            // The originals first: if Deskmate dies between two writes, the next start can still undo them
            Save(path, b);
            int done = 0;
            foreach (string id in fresh)
            {
                try
                {
                    reg.Set(id, ShowBanner, Ours(ShowBanner));
                    reg.Set(id, SoundFile, Ours(SoundFile));
                    done++;
                }
                catch (Exception ex) { Log.Write("notif banner off " + id + ": " + ex.Message); }
            }
            foreach (string id in released) RestoreApp(reg, b, id);
            Save(path, b);
            return done;
        }

        // Puts one app back, unless the user changed that value since: theirs wins
        static bool RestoreApp(INotifRegistry reg, Backup b, string id)
        {
            Dictionary<string, string> saved;
            if (!b.Apps.TryGetValue(id, out saved)) return true;
            bool ok = true;
            foreach (var pair in saved)
            {
                try
                {
                    var now = reg.Get(id, pair.Key);
                    if (now == null || !now.Same(Ours(pair.Key))) continue;
                    var original = NotifValue.Unpack(pair.Value);
                    if (original == null) reg.Delete(id, pair.Key);
                    else reg.Set(id, pair.Key, original);
                }
                catch (Exception ex) { ok = false; Log.Write("notif banner back " + id + ": " + ex.Message); }
            }
            if (ok) b.Apps.Remove(id);
            return ok;
        }

        public static int Restore(INotifRegistry reg, string path)
        {
            var b = Load(path);
            int back = 0;
            foreach (string id in new List<string>(b.Apps.Keys))
                if (RestoreApp(reg, b, id)) back++;
            if (b.Apps.Count == 0) { try { File.Delete(path); } catch (Exception ex) { Log.Write("notif backup delete: " + ex.Message); } }
            else Save(path, b);
            return back;
        }

        public static bool RestoreOne(INotifRegistry reg, string path, string id)
        {
            var b = Load(path);
            if (!b.Apps.ContainsKey(id)) return false;
            bool ok = RestoreApp(reg, b, id);
            // Kept even when empty: it says the mode was turned on here
            Save(path, b);
            return ok;
        }

        // Apps whose banner and sound are off because of Deskmate, right now
        public static int Managed(INotifRegistry reg, string path)
        {
            int n = 0;
            foreach (var pair in Load(path).Apps)
            {
                var v = reg.Get(pair.Key, ShowBanner);
                if (v != null && v.Same(Ours(ShowBanner))) n++;
            }
            return n;
        }

        // Apps Deskmate leaves to Windows: system sources, and the ones the user kept
        public static int Left(INotifRegistry reg, ICollection<string> keep, out int system)
        {
            int user = 0;
            system = 0;
            foreach (string id in reg.AppIds())
            {
                var enabled = reg.Get(id, "Enabled");
                if (enabled != null && !enabled.IsText && enabled.Number == 0) continue;
                if (Critical(id)) system++;
                else if (keep != null && keep.Contains(id)) user++;
            }
            return user;
        }

        // Everything Deskmate switched off goes back, and the mode returns to Otomatis. Used by the button, a stale backup and the uninstaller.
        public static int RestoreAll(INotifRegistry reg, string path, Settings s)
        {
            int back = Restore(reg, path);
            var muted = s.Get("notif.muted", "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
            RestoreMuted(reg, muted);
            s.Set("notif.muted", "");
            s.Set("notif.banner", "auto");
            s.Save();
            return back + muted.Length;
        }

        // The older mute: its apps had the banner on before, so ShowBanner goes back to 1
        public static void RestoreMuted(INotifRegistry reg, IEnumerable<string> ids)
        {
            foreach (string id in ids)
                try { reg.Set(id, ShowBanner, NotifValue.Dword(1)); }
                catch (Exception ex) { Log.Write("banner kembali: " + ex.Message); }
        }
    }
}
