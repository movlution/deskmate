using System;
using System.Drawing;

namespace Deskmate
{
    // Glance numbers (battery, quota, plan and task counts) roll when their value changes.
    // First sight, Calm and Reduced show the number as it is, and at rest the line is one plain string.
    partial class Island
    {
        readonly Roller batteryRoll = new Roller(0.25, false), powerRoll = new Roller(0.25, false),
                        taskCountRoll = new Roller(0.25, false), dueTodayRoll = new Roller(0.25, false);

        // Only the first run of digits at or after from rolls; the rest of the line stays put
        void DrawRolled(Roller r, string whole, int from, Font f, Color c, float x, float cy, float room, StringAlignment align, DateTime now)
        {
            int at = from;
            while (at < whole.Length && !char.IsDigit(whole[at])) at++;
            int len = 0;
            while (at + len < whole.Length && char.IsDigit(whole[at + len])) len++;
            if (len == 0) { p.Text(whole, f, c, x, cy, room, align); return; }
            bool same = r.Value.Length == len && string.CompareOrdinal(whole, at, r.Value, 0, len) == 0;
            if (!same)
            {
                string num = whole.Substring(at, len);
                if (r.Value.Length == 0 || Anim.JuiceScale <= 0f) r.Snap(num);
                else r.Set(num);
            }
            if (!r.Moving(now)) { p.Text(whole, f, c, x, cy, room, align); return; }
            string pre = whole.Substring(0, at), post = whole.Substring(at + len);
            float preW = p.Measure(pre, f), rollW = r.Width(p, f), total = preW + rollW + p.Measure(post, f);
            float left = align == StringAlignment.Far ? x - total : align == StringAlignment.Center ? x - total / 2 : x;
            if (pre.Length > 0) p.Text(pre, f, c, left, cy, room, StringAlignment.Near);
            r.Draw(p, f, c, left + preW, cy, StringAlignment.Near, now);
            if (post.Length > 0) p.Text(post, f, c, left + preW + rollW, cy, room, StringAlignment.Near);
        }

        bool RollMoving(DateTime now)
        {
            if (batteryRoll.Moving(now) || powerRoll.Moving(now) || taskCountRoll.Moving(now) || dueTodayRoll.Moving(now) || notifRoll.Moving(now) || unreadRoll.Moving(now)) return true;
            foreach (var q in quotas)
                foreach (var w in q.W)
                    if (w.PctRoll.Moving(now)) return true;
            foreach (var s in sessions.Values)
                if (s.PlanRoll.Moving(now)) return true;
            return false;
        }
    }
}
