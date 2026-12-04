using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Deskmate
{
    // Dock: opt-in bar of apps and live widgets
    partial class Island
    {
        // The selected island display owns taskbar/tray/Win-key integration;
        // every detected display gets an independent visual dock.
        DockWindow dockWin;
        readonly Dictionary<string, DockWindow> dockWins = new Dictionary<string, DockWindow>(StringComparer.OrdinalIgnoreCase);
        internal readonly AppWatch dockWatch = new AppWatch();
        internal readonly Dictionary<string, Bitmap> dockIcons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        readonly Timer dockLeave = new Timer { Interval = 3500 };
        readonly Timer dockSwitchPoll = new Timer { Interval = 60 };
        readonly Timer taskbarPeekTimer = new Timer();
        FileSystemWatcher pinWatch;
        readonly Timer pinSync = new Timer { Interval = 600 };
        readonly Timer taskbandPoll = new Timer { Interval = 2000 };

        // Keys apart from "dock", which glues the island to its edge
        bool DockBarOn { get { return settings.GetBool("dockbar.on", false); } }

        static readonly string[] DockWidgetIds = { "clock", "media", "ai", "timer", "weather", "battery", "system" };
        static readonly string[] DockWidgetNames = { "Jam", "Musik", "Kuota AI dan agen", "Timer", "Cuaca", "Baterai", "Sistem" };

        bool DockWidget(string id) { return settings.GetBool("dockbar.w." + id, id != "system"); }

        sealed class DockPlan
        {
            public readonly List<string> Live = new List<string>();
            public readonly List<string> Close = new List<string>();
            public string Owner = "";
        }

        // Kept pure so hot-plug reconciliation is deterministic before windows change.
        static DockPlan PlanDocks(IEnumerable<string> screens, IEnumerable<string> existing, string selected)
        {
            var plan = new DockPlan();
            foreach (var device in screens)
                if (!string.IsNullOrEmpty(device) && !plan.Live.Exists(x => string.Equals(x, device, StringComparison.OrdinalIgnoreCase))) plan.Live.Add(device);
            foreach (var device in existing)
                if (!plan.Live.Exists(x => string.Equals(x, device, StringComparison.OrdinalIgnoreCase))) plan.Close.Add(device);
            foreach (var device in plan.Live)
                if (string.Equals(device, selected, StringComparison.OrdinalIgnoreCase)) { plan.Owner = device; break; }
            if (plan.Owner.Length == 0 && plan.Live.Count > 0) plan.Owner = plan.Live[0];
            return plan;
        }

        // The pet stands on the owner dock, so it is detached before docks close and re-seated after
        void ApplyDock()
        {
            DetachPet();
            ApplyDockBars();
            ApplyPet();
        }

        void ApplyDockBars()
        {
            if (!DockBarOn) { CloseDocks(); return; }
            if (dockWins.Count == 0) { ImportTaskbarPins(false); WatchPins(true); }
            else if (PinsFollowTaskbar != taskbandPoll.Enabled) { WatchPins(true); if (PinsFollowTaskbar) SyncFromTaskbar(); }

            var screens = System.Windows.Forms.Screen.AllScreens;
            var devices = new List<string>();
            foreach (var screen in screens) devices.Add(screen.DeviceName);
            var selected = ChosenScreen();
            var plan = PlanDocks(devices, dockWins.Keys, selected != null ? selected.DeviceName : "");

            // Stop shared owner services on docks that lose them, before the new owner
            // takes over. A dock that stays owner keeps its tray: rebuilding it empties
            // the icon list, and apps that ignore TaskbarCreated never come back.
            foreach (var kv in dockWins)
                if (!string.Equals(kv.Key, plan.Owner, StringComparison.OrdinalIgnoreCase)) kv.Value.SetGlobalOwner(false);
            foreach (var device in plan.Close)
            {
                var dock = dockWins[device];
                dock.Shutdown();
                dockWins.Remove(device);
            }
            if (!settings.GetBool("dockbar.replace", false))
            {
                taskbarPeekTimer.Stop();
                Taskbar.Paused = false;
                if (!DockWindow.Dry) Taskbar.Restore(settings);
            }
            if (plan.Live.Count > 0) dockWatch.RescanIfStale(400);

            foreach (var device in plan.Live)
            {
                System.Windows.Forms.Screen target = null;
                foreach (var screen in screens)
                    if (string.Equals(screen.DeviceName, device, StringComparison.OrdinalIgnoreCase)) { target = screen; break; }
                if (target == null) continue;
                DockWindow dock;
                bool global = string.Equals(device, plan.Owner, StringComparison.OrdinalIgnoreCase);
                if (!dockWins.TryGetValue(device, out dock))
                {
                    dock = new DockWindow(this, target, global);
                    dockWins.Add(device, dock);
                    dock.Show();
                }
                else dock.Changed(global);
            }
            dockWins.TryGetValue(plan.Owner, out dockWin);
            // With raw keys the poll only runs while the switcher is up, to see Alt let go
            dockSwitchPoll.Enabled = dockWins.Count != 0 && !DockWindow.Dry && (!rawKeys || dockSwitchMonitor != IntPtr.Zero);
        }

        bool DockSwitchWatched { get { return dockWins.Count != 0 && !DockWindow.Dry; } }

        // Raw keys: Tab pressed with Alt held opens the switcher; Alt let go may close it
        void OnSwitchKey(int vk, bool up)
        {
            if (!DockSwitchWatched) return;
            const int tab = 0x09, alt = 0x12, lalt = 0xA4, ralt = 0xA5, control = 0x11, down = 0x8000;
            if (vk == tab && !up && dockSwitchMonitor == IntPtr.Zero)
            {
                // The Tab event itself is the proof; a quick tap may already be up again
                if ((GetAsyncKeyState(alt) & down) == 0 || (GetAsyncKeyState(control) & down) != 0) return;
                UpdateDockSwitch(true, Native.GetForegroundWindow());
                NudgeDock();
            }
            else if ((vk == alt || vk == lalt || vk == ralt) && up && dockSwitchMonitor != IntPtr.Zero) PollDockSwitch();
        }

        void CloseDocks()
        {
            taskbarPeekTimer.Stop();
            Taskbar.Paused = false;
            if (dockSwitchPoll != null) dockSwitchPoll.Stop();
            dockSwitchMonitor = IntPtr.Zero;
            WatchPins(false);
            if (dockWins.Count == 0)
            {
                dockWin = null;
                if (!DockWindow.Dry) Taskbar.Restore(settings);
                return;
            }
            foreach (var dock in dockWins.Values) dock.SetGlobalOwner(false);
            foreach (var dock in dockWins.Values) dock.Shutdown();
            dockWins.Clear();
            dockWin = null;
            foreach (var b in dockIcons.Values) if (b != null) b.Dispose();
            dockIcons.Clear();
            if (!DockWindow.Dry) Taskbar.Restore(settings);
        }

        // Debug: hand the real taskbar back for a chosen number of seconds. The
        // saved "replace" choice and the dock itself stay untouched.
        void PeekTaskbar(int seconds)
        {
            if (!DockBarOn || !settings.GetBool("dockbar.replace", false) || dockWins.Count == 0) return;
            bool first = !Taskbar.Paused;
            Taskbar.Paused = true;
            if (first)
            {
                foreach (var dock in dockWins.Values) dock.Changed(dock == dockWin);
                if (!DockWindow.Dry) Taskbar.Restore(settings);
            }
            taskbarPeekTimer.Stop();
            taskbarPeekTimer.Interval = Math.Max(1, seconds) * 1000;
            taskbarPeekTimer.Start();
        }

        // Timer elapsed or "Sembunyikan taskbar Windows" picked
        void EndTaskbarPeek()
        {
            taskbarPeekTimer.Stop();
            if (!Taskbar.Paused) return;
            Taskbar.Paused = false;
            foreach (var dock in dockWins.Values) dock.Changed(dock == dockWin);
        }

        ToolStripMenuItem TaskbarPeekMenuItem()
        {
            var item = new ToolStripMenuItem(Lang.T("Tampilkan taskbar Windows"));
            foreach (int seconds in new[] { 5, 10, 30, 60 })
            {
                int value = seconds;
                item.DropDownItems.Add(Lang.F("{0} detik", value), null, delegate { PeekTaskbar(value); });
            }
            return item;
        }

        void RefreshDocks()
        {
            foreach (var dock in dockWins.Values) dock.Changed(dock == dockWin);
        }

        void RefreshDockApps()
        {
            foreach (var dock in dockWins.Values) dock.Refresh(false);
        }

        // Something on screen moved: dock glass and apps look again
        const uint DockSwitchStart = 0x0014, DockSwitchEnd = 0x0015;
        IntPtr dockSwitchMonitor;

        // Some switcher sessions don't deliver SWITCHSTART while the chord is held.
        void PollDockSwitch()
        {
            const int alt = 0x12, tab = 0x09, control = 0x11, down = 0x8000;
            bool altDown = (GetAsyncKeyState(alt) & down) != 0;
            if (dockSwitchMonitor != IntPtr.Zero)
            {
                if (altDown) return;
                UpdateDockSwitch(false, Native.GetForegroundWindow());
            }
            else
            {
                if (!altDown || (GetAsyncKeyState(tab) & down) == 0 || (GetAsyncKeyState(control) & down) != 0) return;
                UpdateDockSwitch(true, Native.GetForegroundWindow());
            }
            NudgeDock();
        }

        void UpdateDockSwitch(bool switching, IntPtr hwnd)
        {
            if (switching)
            {
                if (dockSwitchMonitor != IntPtr.Zero) return;
                IntPtr foreground = Native.GetForegroundWindow();
                dockSwitchMonitor = Native.MonitorFromWindow(foreground != IntPtr.Zero ? foreground : hwnd, 1);
                if (DockSwitchWatched) dockSwitchPoll.Start();
                return;
            }
            dockSwitchMonitor = IntPtr.Zero;
            if (rawKeys) dockSwitchPoll.Stop();
            if (hwnd == IntPtr.Zero) hwnd = Native.GetForegroundWindow();
            IntPtr monitor = Native.MonitorFromWindow(hwnd, 1);
            foreach (var dock in dockWins.Values) dock.RevealAfterSwitch(monitor);
        }

        void NudgeDock() { foreach (var dock in dockWins.Values) dock.Nudge(); }

        // Dock click opens the island on a tab; closes if never visited
        void OpenFromDock(int pg)
        {
            if (!CanExpand()) return;
            if (expanded) SetPage(pg, false);
            else Expand(pg);
            dockLeave.Stop();
            dockLeave.Start();
        }

        void DockLeaveTick()
        {
            dockLeave.Stop();
            if (expanded && !pointerInside) { expanded = false; Kick(); }
        }

        List<string> DockPins()
        {
            var list = new List<string>();
            foreach (var part in settings.Get("dockbar.pins", "").Split('|'))
                if (part.Trim().Length > 0 && !list.Exists(x => string.Equals(x, part.Trim(), StringComparison.OrdinalIgnoreCase))) list.Add(part.Trim());
            return list;
        }

        void SetDockPins(List<string> pins)
        {
            settings.Set("dockbar.pins", string.Join("|", pins.ToArray()));
            settings.Save();
            RefreshDockApps();
        }

        // The dock's pins follow the Windows taskbar's; on by default
        internal bool PinsFollowTaskbar { get { return settings.GetBool("dockbar.pins.follow", true); } }

        // First run takes the Windows taskbar's pins, in its order
        void ImportTaskbarPins(bool again)
        {
            if (PinsFollowTaskbar) { SyncFromTaskbar(); return; }
            if (!again && settings.GetBool("dockbar.imported", false)) return;
            var pins = DockPins();
            foreach (var t in AppWatch.TaskbarPins())
                if (!pins.Exists(x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase))) pins.Add(t);
            settings.Set("dockbar.imported", true);
            SetDockPins(pins);
        }

        static bool SamePin(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        // Taskbar pins as last seen, so a change made while Deskmate was closed still syncs
        List<string> SeenTaskbarPins()
        {
            var list = new List<string>();
            foreach (var part in settings.Get("dockbar.pins.seen", "").Split('|'))
                if (part.Length > 0) list.Add(part);
            return list;
        }

        // Applies what changed on the taskbar since `seen` to the dock's list. Dock-only pins and
        // the dock's own order stay; new taskbar pins land beside their taskbar neighbours.
        static List<string> MergeTaskbarPins(List<string> dock, List<string> seen, List<string> now)
        {
            return MergeTaskbarPins(dock, seen, now, SamePin);
        }

        // sameApp spots a dock-only pin for an app the taskbar also pins; the taskbar's pin
        // takes its place, so the dock never shows one app twice.
        static List<string> MergeTaskbarPins(List<string> dock, List<string> seen, List<string> now, Func<string, string, bool> sameApp)
        {
            var res = new List<string>(dock);
            foreach (var s in seen)
                if (!now.Exists(x => SamePin(x, s))) res.RemoveAll(x => SamePin(x, s));

            // Reordered on the taskbar: the taskbar pins swap places within the dock's slots
            var keptSeen = seen.FindAll(s => now.Exists(x => SamePin(x, s)));
            var keptNow = now.FindAll(s => seen.Exists(x => SamePin(x, s)));
            bool reordered = false;
            for (int i = 0; i < keptSeen.Count && !reordered; i++) reordered = !SamePin(keptSeen[i], keptNow[i]);
            if (reordered)
            {
                var slots = new List<int>();
                for (int i = 0; i < res.Count; i++) if (keptNow.Exists(x => SamePin(x, res[i]))) slots.Add(i);
                var order = keptNow.FindAll(s => res.Exists(x => SamePin(x, s)));
                for (int k = 0; k < slots.Count && k < order.Count; k++) res[slots[k]] = order[k];
            }

            for (int j = 0; j < now.Count; j++)
            {
                string t = now[j];
                if (seen.Exists(x => SamePin(x, t)) || res.Exists(x => SamePin(x, t))) continue;
                int at = -1;
                for (int p = j - 1; p >= 0 && at < 0; p--)
                {
                    int i = res.FindIndex(x => SamePin(x, now[p]));
                    if (i >= 0) at = i + 1;
                }
                for (int n = j + 1; n < now.Count && at < 0; n++)
                {
                    int i = res.FindIndex(x => SamePin(x, now[n]));
                    if (i >= 0) at = i;
                }
                int twin = res.FindIndex(x => !now.Exists(y => SamePin(y, x)) && sameApp(x, t));
                if (twin >= 0) res[twin] = t;
                else if (at < 0) res.Add(t);
                else res.Insert(at, t);
            }

            // Dock-only pins for an app the taskbar already pins leave
            res.RemoveAll(x => !now.Exists(y => SamePin(y, x)) && now.Exists(y => res.Exists(r => SamePin(r, y)) && sameApp(x, y)));
            return res;
        }

        void SyncFromTaskbar()
        {
            var now = AppWatch.TaskbarPins();
            var seen = SeenTaskbarPins();
            var dock = DockPins();
            var next = MergeTaskbarPins(dock, seen, now, dockWatch.SamePinnedApp);
            settings.Set("dockbar.pins.seen", string.Join("|", now.ToArray()));
            settings.Set("dockbar.imported", true);
            bool same = next.Count == dock.Count;
            for (int i = 0; same && i < next.Count; i++) same = SamePin(next[i], dock[i]);
            if (same) settings.Save();
            else SetDockPins(next);
        }

        // Unpinned from the dock: the taskbar lets it go too, when it was the taskbar's pin
        internal void UnpinDockApp(string target)
        {
            var pins = DockPins();
            pins.RemoveAll(x => SamePin(x, target));
            SetDockPins(pins);
            if (PinsFollowTaskbar && SeenTaskbarPins().Exists(x => SamePin(x, target))) AppWatch.UnpinFromTaskbar(target);
        }

        // "Pin to taskbar" from Start and Explorer lands on the dock too
        void WatchPins(bool on)
        {
            if (!on)
            {
                if (pinWatch != null) { pinWatch.EnableRaisingEvents = false; pinWatch.Dispose(); pinWatch = null; }
                pinSync.Stop();
                taskbandPoll.Stop();
                return;
            }
            if (!pinSyncWired)
            {
                pinSync.Tick += delegate { SyncPins(); };
                taskbandPoll.Tick += delegate { PollTaskband(); };
                pinSyncWired = true;
            }
            // Order and Store apps live in the registry, not as shortcut files
            if (PinsFollowTaskbar) { lastTaskband = AppWatch.TaskbandStamp(); taskbandPoll.Start(); }
            else taskbandPoll.Stop();
            if (pinWatch != null || !Directory.Exists(AppWatch.PinnedFolder)) return;
            try
            {
                lastPinFiles = PinFiles();
                pinWatch = new FileSystemWatcher(AppWatch.PinnedFolder, "*.lnk") { NotifyFilter = NotifyFilters.FileName };
                FileSystemEventHandler h = delegate { Post(delegate { pinSync.Stop(); pinSync.Start(); }); };
                pinWatch.Created += h;
                pinWatch.Deleted += h;
                pinWatch.Renamed += delegate { Post(delegate { pinSync.Stop(); pinSync.Start(); }); };
                pinWatch.EnableRaisingEvents = true;
            }
            catch (Exception ex) { Log.Write("dock pin watch: " + ex.Message); }
        }

        HashSet<string> lastPinFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool pinSyncWired;

        static HashSet<string> PinFiles()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { foreach (var f in Directory.GetFiles(AppWatch.PinnedFolder, "*.lnk")) set.Add(f); }
            catch (Exception) { }
            return set;
        }

        string lastTaskband = "";

        void PollTaskband()
        {
            string stamp = AppWatch.TaskbandStamp();
            if (stamp == lastTaskband) return;
            lastTaskband = stamp;
            pinSync.Stop();
            pinSync.Start();
        }

        // Settled folder: new shortcuts join, removed ones leave
        void SyncPins()
        {
            pinSync.Stop();
            if (PinsFollowTaskbar) { lastPinFiles = PinFiles(); SyncFromTaskbar(); return; }
            var now = PinFiles();
            var pins = DockPins();
            bool changed = false;
            foreach (var f in now)
                if (!lastPinFiles.Contains(f) && !pins.Exists(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase))) { pins.Add(f); changed = true; }
            foreach (var f in lastPinFiles)
                if (!now.Contains(f) && pins.RemoveAll(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase)) > 0) changed = true;
            lastPinFiles = now;
            if (changed) SetDockPins(pins);
        }

        static readonly Dictionary<string, int> emptyBadgeCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> cachedBadgeCounts;
        int cachedBadgeVersion = -1, cachedBadgeTotal = -1;

        // Notification centre count per app id, and per app name as a fallback
        Dictionary<string, int> DockBadgeCounts()
        {
            if (!NotifOn || (notifs.Count == 0 && otherNotifs.Count == 0)) return emptyBadgeCounts;
            int total = notifs.Count + otherNotifs.Count;
            if (cachedBadgeCounts != null && cachedBadgeVersion == notifVersion && cachedBadgeTotal == total)
                return cachedBadgeCounts;
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            TallyBadges(notifs, map);
            TallyBadges(otherNotifs, map);
            cachedBadgeCounts = map;
            cachedBadgeVersion = notifVersion;
            cachedBadgeTotal = total;
            return map;
        }

        static void TallyBadges(List<NotifItem> list, Dictionary<string, int> map)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var n = list[i];
                if (n.AppId.StartsWith("phone:", StringComparison.Ordinal)) continue;
                int c;
                if (n.AppId.Length > 0) { map.TryGetValue(n.AppId, out c); map[n.AppId] = c + 1; }
                if (n.AppName.Length > 0) { string k = "name:" + n.AppName; map.TryGetValue(k, out c); map[k] = c + 1; }
            }
        }
    }
}
