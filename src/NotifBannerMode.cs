using System;
using System.Collections.Generic;
using Windows.UI.Notifications.Management;

namespace Deskmate
{
    // "Semua notifikasi": Windows banner and sound off for every app except the ones Windows must keep,
    // and Deskmate shows what arrives. Backup, restore and the check for new apps live in NotifBanners.
    partial class Island
    {
        readonly INotifRegistry bannerReg = new WinNotifRegistry();
        DateTime bannerSyncUtc = DateTime.MinValue;

        bool AllNotifs { get { return BannerMode == "semua"; } }

        static HashSet<string> IdSet(string raw)
        {
            return new HashSet<string>(raw.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
        }

        HashSet<string> NotifKeep() { return IdSet(settings.Get("notif.keep", "")); }

        // In "Semua", what a notification from this app shows in Deskmate; system sources stay with Windows
        bool DeskmateOwns(string appId) { return AllNotifs && !NotifBanners.Critical(appId) && !NotifKeep().Contains(appId); }

        int ApplyBanners()
        {
            try { return NotifBanners.Apply(bannerReg, NotifBanners.BackupPath, NotifKeep(), IdSet(settings.Get("notif.muted", ""))); }
            catch (Exception ex) { Log.Write("notif banners: " + ex.Message); return 0; }
        }

        // Called from Settings; returns how many apps were switched off
        public int SetBannerMode(string mode)
        {
            string old = BannerMode;
            if (mode == old) return 0;
            if (mode == "semua")
            {
                settings.Set("notif.banner", "semua");
                settings.Save();
                return ApplyBanners();
            }
            if (old == "semua") BackToWindows();
            settings.Set("notif.banner", mode);
            settings.Save();
            return 0;
        }

        // The originals go back, and apps the older mute had silenced stop being listed as muted
        void BackToWindows()
        {
            try { NotifBanners.Restore(bannerReg, NotifBanners.BackupPath); }
            catch (Exception ex) { Log.Write("notif banners back: " + ex.Message); }
            var muted = new List<string>(settings.Get("notif.muted", "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
            muted.RemoveAll(id =>
            {
                try { var v = bannerReg.Get(id, NotifBanners.ShowBanner); return v == null || v.IsText || v.Number != 0; }
                catch (Exception) { return false; }
            });
            settings.Set("notif.muted", string.Join("|", muted.ToArray()));
        }

        // "Kembalikan semua banner Windows"
        public int RestoreEveryBanner()
        {
            int n = 0;
            try { n = NotifBanners.RestoreAll(bannerReg, NotifBanners.BackupPath, settings); }
            catch (Exception ex) { Log.Write("notif banners all: " + ex.Message); }
            return n;
        }

        // An app the user wants to keep on Windows goes back at once; taking it off the list lets the next check manage it again
        public void KeepWindowsBanner(string appId, bool keep)
        {
            var set = NotifKeep();
            if (keep) set.Add(appId); else set.Remove(appId);
            settings.Set("notif.keep", string.Join("|", new List<string>(set).ToArray()));
            settings.Save();
            if (keep)
                try { NotifBanners.RestoreOne(bannerReg, NotifBanners.BackupPath, appId); }
                catch (Exception ex) { Log.Write("notif banner keep: " + ex.Message); }
            else if (AllNotifs) ApplyBanners();
        }

        public bool KeepsWindowsBanner(string appId) { return NotifKeep().Contains(appId); }

        // Apps added since the last check; a modest interval, and at once for an app that just posted
        void SyncBanners(bool force)
        {
            if (!AllNotifs) return;
            var now = DateTime.UtcNow;
            if (!force && (now - bannerSyncUtc).TotalSeconds < 20) return;
            bannerSyncUtc = now;
            int n = ApplyBanners();
            if (n > 0) Log.Write("notif banners: " + n + " new apps");
        }

        // At start: a backup left by a crash or a mode change made elsewhere is undone, or the mode is brought up to date.
        // A "semua" with no backup was not turned on here (an imported profile, say), so it is not applied silently.
        void BannersStart()
        {
            try
            {
                bool backup = NotifBanners.HasBackup(NotifBanners.BackupPath);
                if (AllNotifs && backup) SyncBanners(true);
                else if (AllNotifs)
                {
                    settings.Set("notif.banner", "auto");
                    settings.Save();
                    Log.Write("notif banners: mode reset to Otomatis, no backup on this machine");
                }
                else if (backup)
                {
                    int n = NotifBanners.Restore(bannerReg, NotifBanners.BackupPath);
                    Log.Write("notif banners: restored " + n + " apps from an old backup");
                }
            }
            catch (Exception ex) { Log.Write("notif banners start: " + ex.Message); }
        }

        // What Settings shows: apps managed now, apps left to Windows, and whether Deskmate can read the notifications at all
        public void BannerStatus(out int managed, out int kept, out int system, out bool readable)
        {
            managed = 0; kept = 0; system = 0;
            try
            {
                managed = NotifBanners.Managed(bannerReg, NotifBanners.BackupPath);
                kept = NotifBanners.Left(bannerReg, NotifKeep(), out system);
            }
            catch (Exception ex) { Log.Write("notif status: " + ex.Message); }
            readable = notifAccess == UserNotificationListenerAccessStatus.Allowed && NotifSource.DbReadable();
        }
    }
}
