using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace Deskmate
{
    // A notification the island cannot show now is never dropped: the list and the count keep it, the Mini sliver carries the count,
    // and one summary toast follows when the island can show again. Windows settings are an in-memory copy here.
    static class NotifPendingCheck
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static Island isle;
        static uint nextId = 100;

        sealed class FakeRegistry : INotifRegistry
        {
            public readonly Dictionary<string, Dictionary<string, NotifValue>> Apps = new Dictionary<string, Dictionary<string, NotifValue>>(StringComparer.OrdinalIgnoreCase);
            public IList<string> AppIds() { return new List<string>(Apps.Keys); }
            public NotifValue Get(string appId, string name) { Dictionary<string, NotifValue> d; NotifValue v; return Apps.TryGetValue(appId, out d) && d.TryGetValue(name, out v) ? v : null; }
            public void Set(string appId, string name, NotifValue value) { Apps[appId][name] = value; }
            public void Delete(string appId, string name) { Apps[appId].Remove(name); }
        }

        static FieldInfo F(string n) { for (var t = typeof(Island); t != null; t = t.BaseType) { var f = t.GetField(n, Any | BindingFlags.DeclaredOnly); if (f != null) return f; } throw new MissingFieldException(n); }

        static object Call(string n, params object[] a)
        {
            try { return typeof(Island).GetMethod(n, Any | BindingFlags.DeclaredOnly).Invoke(isle, a); }
            catch (TargetInvocationException e) { throw e.InnerException; }
        }

        static void Play(int ms) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { Thread.Sleep(10); Call("Frame"); } }

        static int Int(string name) { return (int)F(name).GetValue(isle); }

        static object Toast() { return F("toast").GetValue(isle); }

        static string View() { return F("current").GetValue(isle).ToString(); }

        static float Width() { return ((RectangleF)F("shell").GetValue(isle)).Width; }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static NotifItem Item(string app, string sender, string text, bool chat)
        {
            return new NotifItem { Id = nextId++, AppId = app, AppName = app, Title = sender, Body = text, Chat = chat, Time = DateTime.UtcNow };
        }

        static void Arrive(params NotifItem[] items)
        {
            var access = Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus.Allowed;
            var all = new List<NotifItem>((List<NotifItem>)F("notifs").GetValue(isle));
            all.AddRange(items);
            Call("OnNotifs", access, all);
        }

        static void Prime()
        {
            F("notifs").SetValue(isle, new List<NotifItem>());
            F("otherNotifs").SetValue(isle, new List<NotifItem>());
            F("notifPrimed").SetValue(isle, false);
            F("unread").SetValue(isle, 0);
            F("otherUnread").SetValue(isle, 0);
            Call("ClearPending");
            Call("OnNotifs", Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus.Allowed, new List<NotifItem>());
        }

        static void CheckDismissalFile()
        {
            string path = Path.Combine(Settings.Dir, "notif-dismissed.txt"), temp = path + ".tmp";
            var first = new NotifItem { Id = 801, Tag = "first" };
            var second = new NotifItem { Id = 802, Tag = "kedua" };
            string firstLine = NotifSource.Sign(first.Id, first.AppId, first.Tag);
            string secondLine = NotifSource.Sign(second.Id, second.AppId, second.Tag);

            NotifSource.Dismiss(new[] { first });
            NotifSource.FlushDismissWrites();
            Require(Array.IndexOf(File.ReadAllLines(path), firstLine) >= 0, "the first dismissal creates the file");

            Directory.CreateDirectory(temp);
            try
            {
                NotifSource.Dismiss(new[] { second });
                NotifSource.FlushDismissWrites();
                Require(NotifSource.IsDismissed(second.Id, second.AppId, second.Tag), "a failed write still hides the notification in this session");
                var previous = File.ReadAllLines(path);
                Require(Array.IndexOf(previous, firstLine) >= 0 && Array.IndexOf(previous, secondLine) < 0, "a failed write preserves the committed file");
            }
            finally { Directory.Delete(temp); }

            NotifSource.Dismiss(new[] { second });
            NotifSource.FlushDismissWrites();
            var lines = File.ReadAllLines(path);
            Require(Array.IndexOf(lines, firstLine) >= 0 && Array.IndexOf(lines, secondLine) >= 0, "retry writes both old and new dismissals");
            Require(!File.Exists(temp), "the committed write leaves no temporary file");
        }

        public static string Run()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DESKMATE_DIR"))) throw new InvalidOperationException("DESKMATE_DIR must point at a throwaway profile");
            CheckDismissalFile();
            if (Native.DoNotDisturb()) return "notification dismissal passed; queue skipped (Windows Jangan ganggu is on)";
            using (isle = new Island())
            {
                typeof(Control).GetMethod("CreateHandle", Any).Invoke(isle, null);
                Call("CreateCanvas");
                F("windowShown").SetValue(isle, true);
                F("monitorPx").SetValue(isle, new Rectangle(0, 0, 1920, 1080));
                ((Spring)F("opacity").GetValue(isle)).Snap(1f);
                var st = isle.settings;
                st.Set("notif", true);
                st.Set("notif.banner", "deskmate");
                st.Set("mini", "auto");
                st.Set("mini.notif", false);
                st.Set("motion.juice", "seimbang");
                st.Set("motion.reduce", "0");
                Anim.Read(st);
                F("bannerReg").SetValue(isle, new FakeRegistry());

                F("miniForce").SetValue(isle, 1);
                Call("Kick");
                Play(700);
                Require(View() == "Mini", "the island is Mini");
                Prime();
                Call("Kick");
                Play(300);
                float bare = Width();

                // 1. Mini swallows the toast, but nothing is lost
                Arrive(Item("WhatsApp", "Rani", "Jadi ketemu jam 3?", true), Item("Telegram", "Tim", "Revisi sudah dikirim", true));
                Play(700);
                Require(Toast() == null, "Mini shows no toast for an ordinary message");
                Require(Int("unread") == 2 && Int("pendingCount") == 2, "both messages are counted and held");
                Require(((List<NotifItem>)F("notifs").GetValue(isle)).Count == 2, "both messages are in the list");
                Require(View() == "Mini" && Width() > bare + 20f, "the sliver widens to carry the count");
                Require(((Roller)F("unreadRoll").GetValue(isle)).Value == "2", "the count on the sliver reads 2");
                Arrive(Item("WhatsApp", "Rani", "Aku sudah di depan", true));
                Play(500);
                Require(Int("unread") == 3 && ((Roller)F("unreadRoll").GetValue(isle)).Value == "3", "the count rolls on to 3");

                // 2. The island comes back: one summary, once
                F("miniForce").SetValue(isle, -1);
                Call("Kick");
                Play(500);
                Call("PendingTick");
                var summary = Toast();
                Require(summary != null && View() == "Info", "a summary toast shows when the island can");
                string expected = Lang.F("{0} pesan dari {1} orang masuk", 3, 2);
                Require(((Toast)summary).Title == expected, "the summary uses the post-focus wording: " + ((Toast)summary).Title + " vs " + expected);
                Require(Int("pendingCount") == 0, "nothing is left waiting");
                Call("PendingTick");
                Require(ReferenceEquals(Toast(), summary), "no second summary");
                Call("DismissToast");
                Play(300);
                Call("PendingTick");
                Require(Toast() == null, "the held messages are never replayed one by one");
                Require(Int("unread") == 3 && ((List<NotifItem>)F("notifs").GetValue(isle)).Count == 3, "the messages stay in the list and the count until read");

                // 3. Read in the panel meanwhile: nothing left to say
                F("miniForce").SetValue(isle, 1);
                Call("Kick");
                Play(600);
                Prime();
                Arrive(Item("WhatsApp", "Rani", "Satu lagi", true));
                Require(Int("pendingCount") == 1, "one message waits");
                F("unread").SetValue(isle, 0);
                F("miniForce").SetValue(isle, -1);
                Call("Kick");
                Play(400);
                Call("PendingTick");
                Require(Toast() == null && Int("pendingCount") == 0, "a message read meanwhile needs no summary");

                // 4. Non-chat notifications stay out of the notch (no toast, no notch unread/pending) and go to the Dock list; system sources stay with Windows
                var reg = new FakeRegistry();
                reg.Apps["App.Z"] = new Dictionary<string, NotifValue> { { "ShowBanner", NotifValue.Dword(1) } };
                reg.Apps["Windows.SystemToast.SecurityAndMaintenance"] = new Dictionary<string, NotifValue>();
                F("bannerReg").SetValue(isle, reg);
                st.Set("notif.banner", "semua");
                F("bannerSyncUtc").SetValue(isle, DateTime.MinValue);
                Prime();
                Arrive(Item("App.Z", "Pembaruan selesai", "Berkas siap", false), Item("Windows.SystemToast.SecurityAndMaintenance", "Keamanan", "Periksa", false));
                var listedChat = (List<NotifItem>)F("notifs").GetValue(isle);
                var listedOther = (List<NotifItem>)F("otherNotifs").GetValue(isle);
                Require(!listedChat.Exists(n => n.AppId == "App.Z"), "a non-chat app stays out of notch messages");
                Require(listedOther.Exists(n => n.AppId == "App.Z"), "a non-chat app is routed to the Dock notification list");
                Require(Toast() == null && Int("unread") == 0 && Int("pendingCount") == 0, "a non-chat app does not pop in the notch or count as notch unread");
                Require(Int("otherUnread") == 1, "a non-chat app increments the Dock notification badge");
                Require(!listedChat.Exists(n => n.AppId.StartsWith("Windows.")) && !listedOther.Exists(n => n.AppId.StartsWith("Windows.")), "a system source stays with Windows");
                Require(reg.Apps["App.Z"]["ShowBanner"].Same(NotifValue.Dword(0)), "the app that just posted is switched off for next time");
                Require(reg.Apps["Windows.SystemToast.SecurityAndMaintenance"].Count == 0, "the system source was not written");
                return "notification queue and dismissal passed: held in Mini, count rolls, one summary, never replayed, read meanwhile, non-chat separated to Dock, committed file survives failure and retries";
            }
        }
    }
}
