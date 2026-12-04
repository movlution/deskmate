// Compile: dotnet build Deskmate.csproj -c Release -p:ExtraCompile=tests\checks\notification_emoji_check.cs -o <dir>
// Load Deskmate.dll without launching it, then call Deskmate.NotificationEmojiCheck.Run().
using System;
using System.Drawing;
using System.Runtime.ExceptionServices;

namespace Deskmate
{
    public static class NotificationEmojiCheck
    {
        static void Check(bool value, string label)
        {
            if (!value) throw new Exception(label);
        }

        public static string Run()
        {
            string[] emojis = { "\U0001F3A4", "\U0001F50A", "\U0001F469\u200D\U0001F4BB",
                "\U0001F44D\U0001F3FD", "\U0001F1EE\U0001F1E9", "1\uFE0F\u20E3" };
            foreach (string emoji in emojis)
            {
                Check(Painter.NotifEmoji(emoji, 0), "Emoji detection");
                Check(Painter.NotifElementLength(emoji, 0) == emoji.Length, "Whole emoji boundary");
                Check(Fmt.OneLine("\u2068" + emoji + "\u2069", 300) == emoji, "Joiners preserved");
            }
            Check(!Painter.NotifEmoji("Hello", 0), "Ordinary text");
            Check(Fmt.OneLine("\u2068Raven\u2069\n message", 300) == "Raven message", "Direction controls removed");
            Check(Fmt.OneLine("ab\U0001F3A4", 3) == "ab", "Truncation keeps whole emoji");
            Check(Fmt.OneLine("a\U0001F469\u200D\U0001F4BB", 4) == "a", "Truncation keeps whole ZWJ emoji");
            Check(Fmt.OneLine("ab\u200Dcd", 3) == "ab", "Truncation drops trailing joiner");
            Check(Fmt.OneLine("\U0001F3A4", 0) == "", "Empty truncation");
            using (var image = new Bitmap(420, 80))
            using (var g = Graphics.FromImage(image))
            using (var p = new Painter())
            using (var font = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                p.G = g;
                foreach (var align in new[] { StringAlignment.Near, StringAlignment.Center, StringAlignment.Far })
                foreach (float width in new[] { 4f, 18f, 70f, 300f })
                {
                    g.Clear(Color.Transparent);
                    var transform = g.Transform;
                    var clip = g.ClipBounds;
                    p.Alpha = 0.6f;
                    p.Shadow = true;
                    p.NotifText("Discord " + string.Join(" ", emojis) + " message", font, Color.White, 50, 35, width, align);
                    Check(g.ClipBounds == clip, "Graphics clip restored");
                    Check(g.Transform.Equals(transform), "Graphics transform restored");
                    transform.Dispose();
                }
                g.Clear(Color.Transparent);
                p.NotifText("\U0001F3A4", font, Color.White, 20, 35, 100, StringAlignment.Near);
                bool painted = false;
                for (int y = 0; y < image.Height; y++)
                    for (int x = 0; x < image.Width; x++) painted |= image.GetPixel(x, y).A != 0;
                Check(painted, "Emoji produces visible pixels");

                // Degenerate transforms and ZWNJ+ZWJ sequences must never throw out of paint
                g.ScaleTransform(1e-10f, 1e-10f);
                p.NotifText("Discord " + string.Join(" ", emojis) + " message", font, Color.White, 50, 35, 180, StringAlignment.Near);
                p.NotifText("Plain text under near-zero scale", font, Color.White, 50, 35, 180, StringAlignment.Near);
                g.ResetTransform();
                g.ScaleTransform(1e10f, 1e10f);
                p.NotifText("Huge scale \U0001F3A4", font, Color.White, 20, 35, 180, StringAlignment.Near);
                p.NotifText("Huge scale plain", font, Color.White, 20, 35, 180, StringAlignment.Near);
                g.ResetTransform();

                Ink.Init();
                using (new Ink.LayoutText(true))
                {
                    p.NotifText("a\u200C\u200Db \U0001F3A4", Ink.Callout, Color.White, 20, 35, 180, StringAlignment.Near);
                    p.NotifText("a\u200C\u200Db", Ink.Caption, Color.White, 20, 35, 180, StringAlignment.Near);

                    // A line GDI+ refuses is laid out once without its joiners, not refused again on every frame
                    int thrown = 0;
                    EventHandler<FirstChanceExceptionEventArgs> count = (o, e) => thrown++;
                    AppDomain.CurrentDomain.FirstChanceException += count;
                    try
                    {
                        for (int i = 0; i < 20; i++)
                        {
                            p.NotifText("a\u200C\u200Db \U0001F3A4", Ink.Callout, Color.White, 20, 35, 180, StringAlignment.Near);
                            p.NotifText("a\u200C\u200Db", Ink.Caption, Color.White, 20, 35, 180, StringAlignment.Near);
                        }
                    }
                    finally { AppDomain.CurrentDomain.FirstChanceException -= count; }
                    Check(thrown == 0, "Refused joiner lines throw on every frame, got " + thrown);
                }

                // Steady-state NotifText allocates ~0 bytes after warm-up
                const string plainSample = "Meeting reminder in room 4B at 09:30 AM tomorrow morning with team";
                string emojiSample = "Discord " + string.Join(" ", emojis) + " message trimmed at narrow width";
                p.Shadow = false;
                for (int i = 0; i < 16; i++)
                {
                    p.NotifText(plainSample, font, Color.White, 20, 35, 220, StringAlignment.Near);
                    p.NotifText(emojiSample, font, Color.White, 20, 35, 120, StringAlignment.Near);
                }
                long plainBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 500; i++)
                    p.NotifText(plainSample, font, Color.White, 20, 35, 220, StringAlignment.Near);
                long plainPerCall = (GC.GetAllocatedBytesForCurrentThread() - plainBefore) / 500;
                Check(plainPerCall <= 32, "Steady-state plain NotifText allocates ~0 bytes, got " + plainPerCall);

                long emojiBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 500; i++)
                    p.NotifText(emojiSample, font, Color.White, 20, 35, 120, StringAlignment.Near);
                long emojiPerCall = (GC.GetAllocatedBytesForCurrentThread() - emojiBefore) / 500;
                Check(emojiPerCall <= 128, "Steady-state emoji NotifText allocates near-zero bytes (G.Save only), got " + emojiPerCall);
            }
            return "PASS: emoji boundaries, sanitizer, clipping, alignment, degenerate safety, and steady-state cache";
        }
    }
}
