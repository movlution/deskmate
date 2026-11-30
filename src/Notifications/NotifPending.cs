using System;
using System.Collections.Generic;

namespace Deskmate
{
    // A notification the island cannot show now (Mini, a meeting, Senyap, a focus session, Windows Jangan ganggu) is never dropped:
    // the message list and the unread count keep it, and one summary toast says so once the island can show again.
    partial class Island
    {
        int pendingCount;
        readonly HashSet<string> pendingFrom = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool pendingOnlyChat = true;
        // The unread count on the pill and on the Mini sliver rolls when it changes
        readonly Roller unreadRoll = new Roller(0.25, false);

        void HoldNotifs(List<NotifItem> items)
        {
            foreach (var n in items)
            {
                pendingCount++;
                pendingFrom.Add(n.Chat && n.Title.Length > 0 ? n.Title : n.AppName);
                if (!n.Chat) pendingOnlyChat = false;
            }
        }

        void ClearPending()
        {
            pendingCount = 0;
            pendingFrom.Clear();
            pendingOnlyChat = true;
        }

        // The wording the summary after a focus session already used
        static string HeldWording(int count, int from, bool chat)
        {
            if (chat) return from > 1 ? Lang.F("{0} pesan dari {1} orang masuk", count, from) : Lang.F("{0} pesan masuk", count);
            return from > 1 ? Lang.F("{0} notifikasi dari {1} aplikasi masuk", count, from) : Lang.F("{0} notifikasi masuk", count);
        }

        // Once a second, from the clock
        void PendingTick()
        {
            if (pendingCount == 0) return;
            // Read in the panel meanwhile: nothing left to say
            if (unread == 0) { ClearPending(); return; }
            if (toast != null || expanded || Native.DoNotDisturb()) return;
            var t = ShowToast(View.Info, 8, 2, true);
            if (t == null) return;
            t.Glyph = '\uE8BD';
            t.Title = HeldWording(Math.Min(pendingCount, unread), Math.Max(1, pendingFrom.Count), pendingOnlyChat);
            t.Detail = "";
            t.Data = new Action(delegate { Show(PageMessages); });
            ClearPending();
        }

        // Off by default: the one sound Deskmate adds, a Windows system sound, only when a toast really shows
        void NotifChime()
        {
            if (!AllNotifs || !settings.GetBool("notif.chime", false)) return;
            try { System.Media.SystemSounds.Asterisk.Play(); }
            catch (Exception ex) { Log.Write("notif chime: " + ex.Message); }
        }
    }
}
