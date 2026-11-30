using System;
using System.Drawing;

namespace Deskmate
{
    struct BurstDot
    {
        public float Angle, Reach, Radius, Alpha;
    }

    // One-shot completion burst: a few dots flying out of a point. Inert when Anim.JuiceScale is 0.
    sealed class RitualBurst
    {
        static int counter;
        DateTime startUtc = DateTime.MinValue;
        double seconds;
        float amp;
        int seed;

        public int Count { get { return amp >= 1.6f ? 8 : 6; } }
        public float Amp { get { return amp; } }

        // Dots start after delay, so the burst can wait for a tick to land
        public void Start(double delay, double length)
        {
            amp = Anim.JuiceScale;
            if (amp <= 0f) { startUtc = DateTime.MinValue; return; }
            seconds = length;
            seed = ++counter;
            startUtc = DateTime.UtcNow.AddSeconds(delay);
        }

        public void Stop() { startUtc = DateTime.MinValue; }

        public bool Running(DateTime now)
        {
            return startUtc != DateTime.MinValue && (now - startUtc).TotalSeconds < seconds;
        }

        // False before the dots start and after they are gone. Reach is 0 to 1 of the caller's distance.
        public bool Dot(DateTime now, int i, out BurstDot d)
        {
            d = new BurstDot();
            double t = (now - startUtc).TotalSeconds / seconds;
            if (startUtc == DateTime.MinValue || t <= 0 || t >= 1) return false;
            float e = Ease.OutCubic((float)t);
            d.Angle = (float)((i + (seed % 5) * 0.3) * (Math.PI * 2 / Count) + ((i * 7 + seed) % 5) * 0.12);
            d.Reach = e * (0.6f + ((i * 3 + seed) % 4) * 0.13f);
            d.Radius = 2.4f * (1f - (float)t * 0.7f);
            d.Alpha = 1f - (float)(t * t);
            return true;
        }

        public Color Tint(int i) { return Ink.FxConfetti[(i + seed) % Ink.FxConfetti.Length]; }
    }
}
