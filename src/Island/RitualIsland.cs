using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Deskmate
{
    // Completion rituals on the island: XP bar spring, level-up sheen, timer ring finish, priority tick.
    // Every one is one-shot and does nothing when Anim.JuiceScale is 0.
    partial class Island
    {
        readonly Spring xpBar = new Spring(0, 1, 1, 0.002f);
        bool xpBarSet;
        int xpBarLevel;

        readonly DockArrival levelFx = new DockArrival();
        DateTime levelFxAt = DateTime.MinValue;
        GraphicsPath levelClip;
        float levelClipW, levelClipH;

        const double RingFinishSeconds = 0.68;
        readonly RitualBurst ringBurst = new RitualBurst();
        DateTime ringDoneUtc = DateTime.MinValue;

        readonly DateTime[] prioTickUtc = new DateTime[3];
        readonly RitualBurst prioBurst = new RitualBurst();
        int prioBurstIdx = -1;
        const double PriorityTickSeconds = 0.2;

        readonly Roller streakRoller = new Roller(0.25);

        void StepRitual(float dt)
        {
            StepXpBar(dt);
            if (levelFx.Active && levelFx.Finished) levelFx.End();
        }

        bool RitualMoving(DateTime now)
        {
            if (levelFx.Active || streakRoller.Moving(now) || prioBurst.Running(now) || RingFinishing(now)) return true;
            for (int i = 0; i < prioTickUtc.Length; i++)
                if ((now - prioTickUtc[i]).TotalSeconds < PriorityTickSeconds) return true;
            return xpBarSet && !xpBar.Settled;
        }

        // The bar follows XP with a spring; a level-up fills it, then restarts from empty
        float XpBarShown()
        {
            float prog = ComboLevelProgress;
            if (!xpBarSet || Anim.JuiceScale <= 0f)
            {
                xpBar.Snap(prog);
                xpBarLevel = ComboLevel;
                xpBarSet = true;
                return prog;
            }
            return Ease.Clamp01(xpBar.Value);
        }

        void StepXpBar(float dt)
        {
            if (!xpBarSet || Anim.JuiceScale <= 0f) return;
            int level = ComboLevelFor(comboXp);
            float prog = ComboLevelProgressFor(comboXp);
            Springs.Snappy(xpBar);
            if (level < xpBarLevel) { xpBar.Snap(prog); xpBarLevel = level; return; }
            xpBar.Target = level > xpBarLevel ? 1f : prog;
            xpBar.Step(dt);
            if (level > xpBarLevel && xpBar.Value >= 0.985f)
            {
                xpBar.Snap(0f);
                xpBarLevel = level;
                xpBar.Target = prog;
            }
        }

        // One sheen over the level-up toast, from the shared arrival sheen
        void LevelSheen(float w, float h)
        {
            if (Anim.JuiceScale <= 0f) return;
            if (levelFxAt != toast.LevelUpUtc) { levelFxAt = toast.LevelUpUtc; levelFx.Begin(w, h, null); }
            if (!levelFx.Active) return;
            if (levelClip == null || levelClipW != w || levelClipH != h)
            {
                if (levelClip != null) levelClip.Dispose();
                levelClip = Ink.Round(new RectangleF(0, 0, w, h), Math.Min(20f, h / 2f));
                levelClipW = w;
                levelClipH = h;
            }
            levelFx.Sheen(g, levelClip, w, h);
        }

        // The focus streak: the day count rolls when it changes, and rests as the plain line
        void DrawStreakLine(float x, float cy, float room, string whole, int rest)
        {
            string tpl = Lang.T("Streak {0} hari");
            int k = tpl.IndexOf("{0}", StringComparison.Ordinal);
            var f = Ink.Caption;
            Color ink = p.T.Accent;
            string days = FocusStreakDays.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (streakRoller.Value.Length == 0) streakRoller.Snap(days);
            else streakRoller.Set(days);
            var now = DateTime.UtcNow;
            if (!streakRoller.Moving(now))
            {
                p.Text(whole, f, ink, x, cy, room, StringAlignment.Near);
                return;
            }
            string pre = tpl.Substring(0, k), post = tpl.Substring(k + 3) + " · " + Lang.F("Istirahat {0} mnt", rest);
            float x0 = x;
            p.Text(pre, f, ink, x, cy, room, StringAlignment.Near);
            x += p.Measure(pre, f);
            streakRoller.Draw(p, f, ink, x, cy, StringAlignment.Near, DateTime.UtcNow);
            x += streakRoller.Width(p, f);
            p.Text(post, f, ink, x, cy, Math.Max(0f, room - (x - x0)), StringAlignment.Near);
        }

        // Called when a focus or free timer runs out
        void RingFinished(DateTime now)
        {
            if (Anim.JuiceScale <= 0f) return;
            ringDoneUtc = now;
            ringBurst.Start(0.22, RingFinishSeconds - 0.22);
        }

        bool RingFinishing(DateTime now)
        {
            return ringDoneUtc != DateTime.MinValue && (now - ringDoneUtc).TotalSeconds < RingFinishSeconds;
        }

        // The ring fills to 100 percent, then one ring widens away from it with a few dots
        void RingRitual(float cx, float cy, float r, Color c, float width)
        {
            var now = DateTime.UtcNow;
            if (!RingFinishing(now)) return;
            float t = (float)((now - ringDoneUtc).TotalSeconds / RingFinishSeconds);
            float fill = Ease.OutCubic(Ease.Clamp01(t / 0.35f)), keep = 1f - Ease.Clamp01((t - 0.55f) / 0.3f);
            if (keep > 0f)
                g.DrawArc(p.P(Ink.A(c, keep), width), cx - r, cy - r, r * 2, r * 2, -90, 360f * fill);
            float k = Ease.Clamp01((t - 0.3f) / 0.7f);
            if (k > 0f)
            {
                float rr = r + r * 0.9f * Ease.OutCubic(k);
                g.DrawEllipse(p.P(Ink.A(c, (1f - k) * 0.8f), width * 0.7f), cx - rr, cy - rr, rr * 2, rr * 2);
            }
            float reach = Math.Max(10f, r * 1.3f) * (0.8f + 0.2f * ringBurst.Amp);
            for (int i = 0; i < ringBurst.Count; i++)
            {
                BurstDot d;
                if (!ringBurst.Dot(now, i, out d)) continue;
                float dist = r + reach * d.Reach;
                g.FillEllipse(p.B(Ink.A(c, d.Alpha)), cx + (float)Math.Cos(d.Angle) * dist - d.Radius, cy + (float)Math.Sin(d.Angle) * dist - d.Radius, d.Radius * 2, d.Radius * 2);
            }
        }

        internal void PriorityTick(int index)
        {
            if (Anim.JuiceScale <= 0f || index < 0 || index >= prioTickUtc.Length) return;
            prioTickUtc[index] = DateTime.UtcNow;
            prioBurstIdx = index;
            // The last priority has its own bigger moment
            if (PrioritiesAllDone) prioBurst.Stop();
            else prioBurst.Start(PriorityTickSeconds * 0.8, 0.55);
        }

        float PriorityTickProgress(int index)
        {
            if (Anim.JuiceScale <= 0f) return 1f;
            return Ease.Clamp01((float)((DateTime.UtcNow - prioTickUtc[index]).TotalSeconds / PriorityTickSeconds));
        }

        void PriorityDots(int index, float cx, float cy)
        {
            if (index != prioBurstIdx) return;
            var now = DateTime.UtcNow;
            for (int i = 0; i < prioBurst.Count; i++)
            {
                BurstDot d;
                if (!prioBurst.Dot(now, i, out d)) continue;
                float dist = 7f + 13f * prioBurst.Amp * d.Reach;
                g.FillEllipse(p.B(Ink.A(prioBurst.Tint(i), d.Alpha)), cx + (float)Math.Cos(d.Angle) * dist - d.Radius, cy + (float)Math.Sin(d.Angle) * dist - d.Radius, d.Radius * 2, d.Radius * 2);
            }
        }
    }
}
