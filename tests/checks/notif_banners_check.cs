using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Deskmate
{
    // "Semua notifikasi" writes to Windows' per-app notification settings. Everything here runs against an in-memory copy:
    // the real HKCU is never read or written.
    static class NotifBannersCheck
    {
        sealed class FakeRegistry : INotifRegistry
        {
            public readonly Dictionary<string, Dictionary<string, NotifValue>> Apps = new Dictionary<string, Dictionary<string, NotifValue>>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Written = new List<string>();
            // Throws on this write, counting from 1; 0 never throws
            public int FailAt;
            int writes;

            public FakeRegistry Add(string id, params object[] pairs)
            {
                var d = new Dictionary<string, NotifValue>();
                for (int i = 0; i < pairs.Length; i += 2)
                    d[(string)pairs[i]] = pairs[i + 1] is int ? NotifValue.Dword((int)pairs[i + 1]) : NotifValue.Str((string)pairs[i + 1]);
                Apps[id] = d;
                return this;
            }

            public IList<string> AppIds() { return Apps.Keys.ToList(); }

            public NotifValue Get(string appId, string name)
            {
                Dictionary<string, NotifValue> d;
                NotifValue v;
                return Apps.TryGetValue(appId, out d) && d.TryGetValue(name, out v) ? v : null;
            }

            public void Set(string appId, string name, NotifValue value)
            {
                if (++writes == FailAt) throw new IOException("simulated crash");
                Written.Add(appId + "/" + name);
                Apps[appId][name] = value;
            }

            public void Delete(string appId, string name)
            {
                Written.Add(appId + "/" + name + " (delete)");
                Apps[appId].Remove(name);
            }

            public string Snapshot()
            {
                return string.Join("\n", Apps.OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(a => a.Key + ": " + string.Join(", ", a.Value.OrderBy(v => v.Key).Select(v => v.Key + "=" + v.Value.Pack()).ToArray())).ToArray());
            }
        }

        static FakeRegistry Sample()
        {
            return new FakeRegistry()
                .Add("App.A")
                .Add("App.B", "ShowBanner", 1, "SoundFile", "ms-winsoundevent:Notification.IM")
                .Add("App.C", "ShowBanner", 0)
                .Add("App.Off", "Enabled", 0)
                .Add("Windows.SystemToast.SecurityAndMaintenance")
                .Add("Windows.Defender.SecurityCenter")
                .Add("Microsoft.WindowsAlarms_8wekyb3d8bbwe!App")
                .Add("Microsoft.SecHealthUI_8wekyb3d8bbwe!SecHealthUI")
                .Add("MicrosoftWindows.Client.CBS_cw5n1h2txyewy!App");
        }

        public static string Run()
        {
            // Settings are written to DESKMATE_DIR; without it the check would touch the real profile
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DESKMATE_DIR"))) throw new InvalidOperationException("DESKMATE_DIR must point at a throwaway profile");
            string dir = Path.Combine(Path.GetTempPath(), "dm-notif-banners-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "notif-backup.json");
                RoundTrip(path);
                NewAppsAndKeep(path);
                UserChangeWins(path);
                CrashLeavesTheOriginals(path);
                OlderMuteAndUninstall(path, dir);
                EmptyBackupMarker(path);
                PackRoundTrip();
                return "notification banners passed: round trip, new apps, exceptions, user edits, crash recovery, older mute, uninstall";
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        static void Reset(string path) { if (File.Exists(path)) File.Delete(path); }

        static void RoundTrip(string path)
        {
            Reset(path);
            var reg = Sample();
            string before = reg.Snapshot();
            int n = NotifBanners.Apply(reg, path, new HashSet<string>(), new HashSet<string>());
            Require(n == 3, "three ordinary apps are switched off, got " + n);
            foreach (string id in new[] { "App.A", "App.B", "App.C" })
            {
                Require(reg.Get(id, "ShowBanner").Same(NotifValue.Dword(0)), id + ": banner off");
                Require(reg.Get(id, "SoundFile").Same(NotifValue.Str("")), id + ": sound off");
            }
            Require(reg.Get("App.Off", "ShowBanner") == null && reg.Get("App.Off", "SoundFile") == null, "an app Windows has disabled is left alone");
            foreach (string id in new[] { "Windows.SystemToast.SecurityAndMaintenance", "Windows.Defender.SecurityCenter", "Microsoft.WindowsAlarms_8wekyb3d8bbwe!App", "Microsoft.SecHealthUI_8wekyb3d8bbwe!SecHealthUI", "MicrosoftWindows.Client.CBS_cw5n1h2txyewy!App" })
                Require(reg.Get(id, "ShowBanner") == null && reg.Get(id, "SoundFile") == null, id + ": critical system source untouched");
            Require(!reg.Written.Any(w => w.Contains("/Enabled")), "Enabled is never written");
            Require(NotifBanners.Managed(reg, path) == 3, "status counts the managed apps");
            Require(NotifBanners.HasBackup(path), "the originals are on disk");

            int back = NotifBanners.Restore(reg, path);
            Require(back == 3, "three apps restored");
            Require(reg.Snapshot() == before, "restore equals the original exactly");
            Require(!NotifBanners.HasBackup(path), "the backup is gone once everything is back");
        }

        static void NewAppsAndKeep(string path)
        {
            Reset(path);
            var reg = Sample();
            string before = reg.Snapshot();
            NotifBanners.Apply(reg, path, new HashSet<string>(), new HashSet<string>());
            reg.Add("App.New", "ShowBanner", 1);
            string withNew = Sample().Add("App.New", "ShowBanner", 1).Snapshot();
            Require(NotifBanners.Apply(reg, path, new HashSet<string>(), new HashSet<string>()) == 1, "an app that appears later is picked up");
            Require(reg.Get("App.New", "ShowBanner").Same(NotifValue.Dword(0)) && reg.Get("App.New", "SoundFile") != null, "the new app has banner and sound off");
            Require(NotifBanners.Apply(reg, path, new HashSet<string>(), new HashSet<string>()) == 0, "nothing is done twice");

            // An exception the user adds: that app goes back at once and is left alone after
            var keep = new HashSet<string> { "App.B" };
            NotifBanners.Apply(reg, path, keep, new HashSet<string>());
            Require(reg.Get("App.B", "ShowBanner").Same(NotifValue.Dword(1)) && reg.Get("App.B", "SoundFile").Same(NotifValue.Str("ms-winsoundevent:Notification.IM")), "a kept app is back to its original banner and sound");
            Require(reg.Get("App.A", "ShowBanner").Same(NotifValue.Dword(0)), "the others stay managed");

            NotifBanners.Restore(reg, path);
            Require(reg.Snapshot() == withNew, "everything, including the app added later, returns to how it was");

            // An app kept from the start is never written
            Reset(path);
            var reg2 = Sample();
            NotifBanners.Apply(reg2, path, new HashSet<string> { "App.A" }, new HashSet<string>());
            Require(reg2.Get("App.A", "ShowBanner") == null, "a kept app is not switched off");
            Require(before == Sample().Snapshot(), "the sample is stable");
        }

        static void UserChangeWins(string path)
        {
            Reset(path);
            var reg = Sample();
            NotifBanners.Apply(reg, path, new HashSet<string>(), new HashSet<string>());
            // The user turns the banner back on in Windows Settings while Deskmate is managing it
            reg.Set("App.A", "ShowBanner", NotifValue.Dword(1));
            NotifBanners.Restore(reg, path);
            Require(reg.Get("App.A", "ShowBanner").Same(NotifValue.Dword(1)), "a value the user changed since is not overwritten");
            Require(reg.Get("App.A", "SoundFile") == null, "the value Deskmate wrote is still taken back");
        }

        static void CrashLeavesTheOriginals(string path)
        {
            Reset(path);
            var reg = Sample();
            string before = reg.Snapshot();
            reg.FailAt = 3;
            NotifBanners.Apply(reg, path, new HashSet<string>(), new HashSet<string>());
            Require(NotifBanners.HasBackup(path), "the backup was written before the first change");
            reg.FailAt = 0;
            NotifBanners.Restore(reg, path);
            Require(reg.Snapshot() == before, "after a failed run, the next start restores everything");

            // A stale backup with the mode off: undone on the next start
            Reset(path);
            var stale = Sample();
            string original = stale.Snapshot();
            NotifBanners.Apply(stale, path, new HashSet<string>(), new HashSet<string>());
            Require(NotifBanners.HasBackup(path) && NotifBanners.Restore(stale, path) == 3 && stale.Snapshot() == original, "a stale backup is recovered");
        }

        static void OlderMuteAndUninstall(string path, string dir)
        {
            Reset(path);
            // "Deskmate penerima utama" had set ShowBanner to 0 for this app, which had it on before
            var reg = Sample();
            reg.Apps["App.C"]["ShowBanner"] = NotifValue.Dword(0);
            var s = new Settings();
            s.Set("notif.banner", "semua");
            s.Set("notif.muted", "App.C");
            NotifBanners.Apply(reg, path, new HashSet<string>(), new HashSet<string> { "App.C" });
            int back = NotifBanners.RestoreAll(reg, path, s);
            Require(reg.Get("App.C", "ShowBanner").Same(NotifValue.Dword(1)), "an app the older mute silenced gets its banner back");
            Require(s.Get("notif.muted", "x") == "" && s.Get("notif.banner", "") == "auto", "the mute list is cleared and the mode returns to Otomatis");
            Require(!NotifBanners.HasBackup(path), "uninstall leaves no backup");
            Require(reg.Get("App.A", "ShowBanner") == null && reg.Get("App.B", "ShowBanner").Same(NotifValue.Dword(1)), "the other apps are as they were");
            Require(back >= 3, "uninstall reports what it restored");
        }

        static void EmptyBackupMarker(string path)
        {
            Reset(path);
            var onlySystem = new FakeRegistry().Add("Windows.SystemToast.AutoPlay").Add("Microsoft.WindowsAlarms_8wekyb3d8bbwe!App");
            Require(NotifBanners.Apply(onlySystem, path, new HashSet<string>(), new HashSet<string>()) == 0, "only system apps: nothing to switch off");
            Require(NotifBanners.HasBackup(path), "an empty backup still says the mode was turned on here");
            Require(onlySystem.Written.Count == 0, "nothing was written");
        }

        static void PackRoundTrip()
        {
            foreach (var v in new[] { NotifValue.Dword(0), NotifValue.Dword(1), NotifValue.Str(""), NotifValue.Str("ms-winsoundevent:Notification.Default"), NotifValue.Str("a:b|c") })
                Require(NotifValue.Unpack(v.Pack()).Same(v), "pack and unpack keep " + v.Pack());
            Require(NotifValue.Unpack("-") == null, "an absent value stays absent");
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
