using System;
using System.Drawing;

namespace Deskmate
{
    // Notifications: content steps in as the toast arrives, a toast that times out shows how long it has left,
    // and a message that replaces another crossfades into it. All of it is off when Anim.JuiceScale is 0
    // (Calm or Reduced motion) and in High Contrast, and those render exactly as before.
    partial class Island
    {
        bool ToastFx { get { return !Ink.HighContrast && Anim.JuiceScale > 0f; } }

        // Blocks start after the shell has begun to move, then 35 ms apart (the shared dock reveal step)
        const double ToastStageFrom = 0.06, ToastHoldMax = 1.5, ToastSwapSeconds = 0.22;

        // Block i of the toast now: how visible it is and how far it still has to rise
        float ToastStage(int i, DateTime now, out float dy)
        {
            dy = 0;
            if (toast == null || !ToastFx) return 1f;
            return DockArrival.RevealAt((now - toast.ShownUtc).TotalSeconds - ToastStageFrom, i, out dy);
        }

        // Draw one block of a toast between these two; the fade and offset are undone after
        void BeginStage(int i, out float alpha, out float dy)
        {
            alpha = p.Alpha;
            float a = ToastStage(i, DateTime.UtcNow, out dy);
            dy = SnapPx(dy);
            if (a >= 1f) return;
            p.Alpha = alpha * a;
            g.TranslateTransform(0, dy);
        }

        // Slides land on whole device pixels: grid-fitted text snaps there anyway, so the shapes
        // around it step with it instead of gliding past
        float SnapPx(float v) { return v == 0f || scale <= 0f ? v : (float)Math.Round(v * scale) / scale; }

        void EndStage(float alpha, float dy)
        {
            if (dy != 0f) g.TranslateTransform(0, -dy);
            p.Alpha = alpha;
        }

        // A toast's life starts when it arrived, or when the message that replaced its content did
        DateTime ToastStart { get { return toast.LifeUtc > toast.ShownUtc ? toast.LifeUtc : toast.ShownUtc; } }

        // Seconds of the toast's life used up. An interactive toast under the pointer holds its clock, within the short grace it always had.
        double ToastElapsed(DateTime now)
        {
            double used = (now - ToastStart).TotalSeconds - toast.HeldSeconds;
            if (toast.HoldFrom != DateTime.MinValue) used -= (now - toast.HoldFrom).TotalSeconds;
            return used;
        }

        void ToastHoldSync(DateTime now)
        {
            double held = toast.HeldSeconds + (toast.HoldFrom == DateTime.MinValue ? 0 : (now - toast.HoldFrom).TotalSeconds);
            bool hold = ToastFx && toast.Interactive && pointerInside && held < ToastHoldMax;
            if (hold && toast.HoldFrom == DateTime.MinValue) toast.HoldFrom = now;
            else if (!hold && toast.HoldFrom != DateTime.MinValue)
            {
                toast.HeldSeconds += (now - toast.HoldFrom).TotalSeconds;
                toast.HoldFrom = DateTime.MinValue;
            }
        }

        // Cards that time out on their own; HUD feedback and reminders that wait to be closed show none
        bool ToastLifeShown
        {
            get
            {
                return toast != null && ToastFx && current == toast.View && !toast.Hold && toast.Seconds >= 3 &&
                    !Fleeting(toast.View) && !IsReminder(toast.View);
            }
        }

        bool ToastLifeRunning(DateTime now) { return ToastLifeShown && ToastElapsed(now) < toast.Seconds; }

        // A hairline along the bottom edge that drains over the toast's real lifetime
        void DrawToastLife(float w, float h, DateTime now)
        {
            if (!ToastLifeShown) return;
            ToastHoldSync(now);
            double left = 1 - ToastElapsed(now) / toast.Seconds;
            if (left <= 0) return;
            float inset = Math.Max(18f, Math.Min(Ink.RadiusShell, h / 2f) * 0.9f);
            g.FillRectangle(p.B(p.T.Sub), inset, h - 3f, (w - 2 * inset) * (float)Math.Min(1, left), 1.25f);
        }

        // The message on show and the one it replaced, while they trade places
        NotifItem notifSeen, notifPrev;
        string notifSeenMeta = "", notifPrevMeta = "";
        DateTime notifSeenToast = DateTime.MinValue, notifSwapUtc = DateTime.MinValue;
        readonly Roller notifRoll = new Roller(0.25, false);

        bool NotifSwapping(DateTime now)
        {
            return notifPrev != null && (now - notifSwapUtc).TotalSeconds < ToastSwapSeconds;
        }

        // 0 to 1 over the crossfade; 1 when nothing is changing
        float NotifSwap(NotifItem item, string meta, DateTime now)
        {
            if (!ReferenceEquals(item, notifSeen))
            {
                // A message that lands on a toast that is already up replaces it; a fresh toast simply arrives
                bool replace = ToastFx && notifSeen != null && toast.ShownUtc == notifSeenToast &&
                    (now - toast.ShownUtc).TotalSeconds > ToastStageFrom + 0.3;
                notifPrev = replace ? notifSeen : null;
                notifPrevMeta = notifSeenMeta;
                notifSwapUtc = now;
                notifSeen = item;
                notifSeenToast = toast.ShownUtc;
            }
            notifSeenMeta = meta;
            if (notifPrev == null) return 1f;
            float k = (float)((now - notifSwapUtc).TotalSeconds / ToastSwapSeconds);
            if (k >= 1f) { notifPrev = null; return 1f; }
            return Ease.OutCubic(k);
        }
    }
}
