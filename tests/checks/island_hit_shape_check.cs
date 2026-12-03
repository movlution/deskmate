using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Deskmate
{
    // Test builds steer the pointer through this hook
    partial class Island
    {
        public static Point? PilotCursor;

        partial void PilotPointer(ref Native.POINT at, ref bool down)
        {
            if (PilotCursor.HasValue) at = new Native.POINT(PilotCursor.Value.X, PilotCursor.Value.Y);
        }
    }

    // The island window is larger than what it draws and its shadow carries alpha. The pointer must see only the drawn
    // shape: inside it the island answers, outside it (shadow, rounded corner cutouts, margin) the window turns click-through.
    // The drawn shape also changes: while the panel closes, the pill becomes Mini and a bubble leaves, what answers shrinks with it.
    static class IslandHitShapeCheck
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        const int WM_NCHITTEST = 0x0084, HTCLIENT = 1, HTTRANSPARENT = -1, ExStyle = -20, ExTransparent = 0x20, ExLayered = 0x80000;
        // Logical px the pointer may reach past the drawn shape
        const float Tol = 3f;

        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int index);

        static float idleW, idleH, idleR;

        public static string Run()
        {
            Island.PilotCursor = new Point(-5000, -5000);
            try
            {
                using (var isle = new Island())
                {
                    typeof(Control).GetMethod("CreateHandle", Any).Invoke(isle, null);
                    Call(isle, "CreateCanvas");
                    Field(isle, "windowShown").SetValue(isle, true);
                    Field(isle, "monitorPx").SetValue(isle, new Rectangle(0, 0, 1920, 1080));
                    Spr(isle, "opacity").Snap(1f);
                    idleW = Spr(isle, "sw").Value; idleH = Spr(isle, "sh").Value; idleR = Spr(isle, "sr").Value;
                    string idle = Probe(isle, false, false);
                    string panel = Probe(isle, true, false);
                    string bubble = Probe(isle, false, true);
                    string glass = Backdrop(isle);
                    string motion = Motion(isle);
                    return "island hit shape passed: " + idle + "; " + panel + "; " + bubble + "; " + glass + "; " + motion;
                }
            }
            finally { Island.PilotCursor = null; }
        }

        static string Probe(Island isle, bool expanded, bool withBubble)
        {
            var view = expanded ? "Panel" : "Idle";
            View(isle, view);
            Field(isle, "expanded").SetValue(isle, expanded);
            Snap(isle, expanded ? 560f : idleW, expanded ? 248f : idleH, expanded ? 28f : idleR);
            if (expanded) Call(isle, "GrowCanvas");
            Spr(isle, "bubble").Snap(withBubble ? 1f : 0f);
            Frames(isle, 3);
            string name = withBubble ? "bubble" : view;
            var shell = Shell(isle);
            Require(!shell.IsEmpty, name + " draws a shell");

            Require(Hit(isle, shell.X + shell.Width / 2, shell.Y + shell.Height / 2) == HTCLIENT, name + ": the middle of the shape answers");
            Require(Hit(isle, shell.X + 1.5f, shell.Bottom - 1.5f) == HTTRANSPARENT, name + ": the rounded corner cutout passes through");
            Require(Hit(isle, shell.X + shell.Width / 2, shell.Bottom + 4f) == HTTRANSPARENT, name + ": the shadow below passes through");
            Require(Hit(isle, shell.X - 4f, shell.Y + shell.Height / 2) == HTTRANSPARENT, name + ": the shadow beside passes through");
            Require(Hit(isle, shell.X + shell.Width / 2, shell.Bottom + 60f) == HTTRANSPARENT, name + ": the margin below passes through");
            Require(Hit(isle, shell.X + shell.Width / 2, shell.Bottom - 2f) == HTCLIENT, name + ": the flat bottom edge still answers");

            // The area under the shape is where users click through to the app behind; none of it may answer or open the panel
            for (float dy = 3f; dy <= 50f; dy += 4f)
                for (float dx = -60f; dx <= shell.Width + 60f; dx += 8f)
                {
                    float x = shell.X + dx, y = shell.Bottom + dy;
                    Require(Hit(isle, x, y) == HTTRANSPARENT, name + ": under the shape at " + dx + "," + dy + " passes through");
                    Require(!Over(isle, x, y), name + ": under the shape at " + dx + "," + dy + " does not open the panel");
                }
            Require(Over(isle, shell.X + shell.Width / 2, shell.Y + shell.Height / 2), name + ": the middle of the shape is the hover target");
            Require(!Over(isle, shell.Right + 6f, shell.Y + shell.Height / 2), name + ": beside the shape is not the hover target");

            // The first pass-through answer already arms click-through, so the click that follows goes to the app behind
            Call(isle, "ThroughMargin", false);
            Hit(isle, shell.X + shell.Width / 2, shell.Bottom + 20f);
            Require((GetWindowLong(isle.Handle, ExStyle) & ExTransparent) != 0, name + ": the first hit in the margin arms click-through");

            var bubbleRect = (RectangleF)Field(isle, "bubbleRect").GetValue(isle);
            if (withBubble)
            {
                Require(!bubbleRect.IsEmpty, "the bubble is drawn");
                Require(Hit(isle, bubbleRect.X + bubbleRect.Width / 2, bubbleRect.Y + bubbleRect.Height / 2) == HTCLIENT, "the bubble answers");
                Require(Hit(isle, bubbleRect.X + 1.5f, bubbleRect.Y + 1.5f) == HTTRANSPARENT, "the bubble's corner passes through");
            }

            // A pass-through answer turns the window click-through for other processes, and clearing it restores clicks
            IntPtr h = isle.Handle;
            Hit(isle, shell.X + shell.Width / 2, shell.Bottom + 4f);
            Require((GetWindowLong(h, ExStyle) & ExTransparent) != 0, name + ": over the shadow the window is click-through");
            Call(isle, "ThroughMargin", false);
            Require((GetWindowLong(h, ExStyle) & ExTransparent) == 0, name + ": back on the shape the window takes clicks");
            return name + " ok";
        }

        // Real frames, as the motion pacer runs them: what answers must never exceed the shape drawn at that moment
        static string Motion(Island isle)
        {
            var settings = isle.settings;
            Spr(isle, "bubble").Snap(0f);
            Snap(isle, idleW, idleH, idleR);
            Field(isle, "expanded").SetValue(isle, false);
            View(isle, "Idle");
            Call(isle, "Kick");
            Play(isle, 20, null);

            int page = (int)Invoke(isle, "DefaultPage", false);
            Call(isle, "Expand", page);
            Play(isle, 45, i => { if (i % 3 == 0) Sample(isle, "opening"); });
            Require(Shell(isle).Width > 400f, "the panel opened");

            // A pointer left where the panel was: the frame that shrinks the shell away from it must already let its click through
            var shell = Shell(isle);
            float scale = (float)Field(isle, "scale").GetValue(isle);
            int left = (int)Field(isle, "frameLeft").GetValue(isle), top = (int)Field(isle, "frameTop").GetValue(isle);
            var park = new Point(left + (int)Math.Round((shell.X + shell.Width / 2) * scale), top + (int)Math.Round(50 * scale));
            Island.PilotCursor = park;
            Play(isle, 2, null);
            Require(HitAtScreen(isle, park.X, park.Y) == HTCLIENT, "the parked pointer starts on the open panel");
            Field(isle, "expanded").SetValue(isle, false);
            Call(isle, "Kick");
            int away = 0;
            Play(isle, 80, i =>
            {
                if (FrameRect(isle).Contains(park))
                {
                    bool armed = (GetWindowLong(isle.Handle, ExStyle) & ExTransparent) != 0;
                    bool owned = HitAtScreen(isle, park.X, park.Y) == HTCLIENT;
                    Require(armed != owned, "closing frame " + i + ": click-through follows the shrinking shape under a still pointer");
                    if (!owned) away++;
                }
                if (i % 3 == 0) Sample(isle, "closing");
            });
            Require(away > 0, "the shell shrank away from the parked pointer");
            Require(FrameRect(isle).Contains(park), "the pill frame still covers the parked pointer");
            Require((GetWindowLong(isle.Handle, ExStyle) & ExTransparent) != 0, "after closing, a still pointer under the pill sits on click-through");
            Island.PilotCursor = new Point(-5000, -5000);
            Call(isle, "ThroughMargin", false);
            Require(Shell(isle).Width < 200f, "the panel closed to a pill");
            Sample(isle, "pill");

            // And the other way: a panel growing over a still pointer takes the clicks back on the frame that covers it
            Island.PilotCursor = park;
            Play(isle, 3, null);
            Require(HitAtScreen(isle, park.X, park.Y) == HTTRANSPARENT, "the parked pointer is in the margin under the pill");
            Call(isle, "Expand", page);
            int back = 0;
            Play(isle, 45, i =>
            {
                if (!FrameRect(isle).Contains(park)) return;
                bool armed = (GetWindowLong(isle.Handle, ExStyle) & ExTransparent) != 0;
                bool owned = HitAtScreen(isle, park.X, park.Y) == HTCLIENT;
                Require(armed != owned, "opening frame " + i + ": click-through follows the growing shape under a still pointer");
                if (owned) back++;
            });
            Require(back > 0, "the panel grew over the parked pointer");
            Island.PilotCursor = new Point(-5000, -5000);
            Field(isle, "expanded").SetValue(isle, false);
            Call(isle, "Kick");
            Play(isle, 80, null);
            Call(isle, "ThroughMargin", false);

            // Mini on click-to-open still takes the click, but only on the sliver
            settings.Set("mini", "auto");
            settings.Set("panel.open", "click");
            Field(isle, "miniForce").SetValue(isle, 1);
            Call(isle, "Kick");
            Play(isle, 60, i => { if (i % 3 == 0) Sample(isle, "entering Mini"); });
            Require(Field(isle, "current").GetValue(isle).ToString() == "Mini", "the island became Mini");
            Call(isle, "ThroughMargin", false);
            Require((GetWindowLong(isle.Handle, ExStyle) & ExTransparent) == 0, "a clickable Mini takes clicks on the sliver");
            shell = Shell(isle);
            Require(shell.Height < 20f, "Mini is a sliver");
            Require(Hit(isle, shell.X + shell.Width / 2, shell.Y + shell.Height / 2) == HTCLIENT, "the sliver answers");
            Require(Hit(isle, shell.X + shell.Width / 2, shell.Bottom + 6f) == HTTRANSPARENT, "just under the sliver passes through");
            Require(Hit(isle, shell.Right + 8f, shell.Y + shell.Height / 2) == HTTRANSPARENT, "beside the sliver passes through");
            string zone = MiniZone(isle, 0);

            // A count on the sliver widens the shell, and what answers still follows it
            float bareWidth = Shell(isle).Width;
            Field(isle, "unread").SetValue(isle, 3);
            Call(isle, "Kick");
            Play(isle, 40, i => { if (i % 4 == 0) Sample(isle, "Mini with a count"); });
            Require(Shell(isle).Width > bareWidth + 10f, "the count widens the sliver");
            Require(Hit(isle, Shell(isle).Right - 8f, Shell(isle).Y + Shell(isle).Height / 2) == HTCLIENT, "the count answers");
            Require(Hit(isle, Shell(isle).Right + 8f, Shell(isle).Y + Shell(isle).Height / 2) == HTTRANSPARENT, "beside the count passes through");
            Field(isle, "unread").SetValue(isle, 0);
            Call(isle, "Kick");
            Play(isle, 40, null);

            // Mini that does not take clicks is click-through as a whole, whatever the margin logic does
            settings.Set("panel.open", "hover");
            Call(isle, "Kick");
            Call(isle, "ThroughMargin", false);
            Require((GetWindowLong(isle.Handle, ExStyle) & ExTransparent) != 0, "a plain Mini is click-through");

            settings.Set("panel.open", "click");
            Field(isle, "miniForce").SetValue(isle, -1);
            Call(isle, "Kick");
            Play(isle, 60, i => { if (i % 3 == 0) Sample(isle, "leaving Mini"); });
            Require(Field(isle, "current").GetValue(isle).ToString() != "Mini", "the island left Mini");
            Call(isle, "ThroughMargin", false);
            Require((GetWindowLong(isle.Handle, ExStyle) & ExTransparent) == 0, "after Mini the pill takes clicks again");
            Require(Shell(isle).Width > 80f, "the pill is back");

            // A bubble leaving takes its area with it
            Spr(isle, "bubble").Snap(1f);
            Call(isle, "Kick");
            Play(isle, 40, i => { if (i % 3 == 0) Sample(isle, "bubble leaving"); });
            Require(((RectangleF)Field(isle, "bubbleRect").GetValue(isle)).IsEmpty, "the bubble is gone");
            Sample(isle, "after the bubble");

            string toasts = ToastMotion(isle);

            // Corners and sides: the same shapes, the same Mini zone, along the edge the island sits on
            foreach (int place in new[] { 1, 2, 3, 4 })
            {
                Field(isle, "placeMode").SetValue(isle, place);
                Call(isle, "Kick");
                Play(isle, 50, i => { if (i % 5 == 0) Sample(isle, "place " + place); });
                Field(isle, "miniForce").SetValue(isle, 1);
                Call(isle, "Kick");
                Play(isle, 60, i => { if (i % 5 == 0) Sample(isle, "place " + place + " entering Mini"); });
                Require(Field(isle, "current").GetValue(isle).ToString() == "Mini", "place " + place + ": the island became Mini");
                MiniZone(isle, place);
                Field(isle, "miniForce").SetValue(isle, -1);
                Call(isle, "Kick");
                Play(isle, 50, i => { if (i % 5 == 0) Sample(isle, "place " + place + " leaving Mini"); });
                Call(isle, "ThroughMargin", false);
            }
            return "motion ok (" + zone + "; " + toasts + ")";
        }

        // A toast grows out of the pill and shrinks back into it; what answers follows the drawn shell on every frame of both
        static string ToastMotion(Island isle)
        {
            var settings = isle.settings;
            settings.Set("mini", "normal");
            settings.Set("motion.juice", "seimbang");
            settings.Set("motion.reduce", "0");
            Anim.Read(settings);
            Island.PilotCursor = new Point(-5000, -5000);
            Call(isle, "DismissToast");
            Play(isle, 40, null);

            var info = (Toast)Invoke(isle, "ShowToast", Deskmate.View.Info, 4.0, 2, false, true);
            Require(info != null, "an info toast can show");
            info.Glyph = '\uE734'; info.Title = "Timer selesai"; info.Detail = "Fokus";
            Play(isle, 45, i => { if (i % 3 == 0) Sample(isle, "toast entering"); });
            Require(Shell(isle).Width > 150f, "the toast grew past the pill");

            // Blocks step in one after another, never ahead of the one before, and are whole once the entrance is over
            for (int block = 0; block < 4; block++)
            {
                float before = 0f;
                for (double t = 0; t <= 0.7; t += 0.01)
                {
                    float dy;
                    float a = Stage(isle, block, info.ShownUtc.AddSeconds(t), out dy);
                    Require(a >= 0f && a <= 1f && dy >= 0f && dy <= 6f, "block " + block + " stays within bounds at " + t);
                    Require(a >= before - 1e-6f, "block " + block + " never fades back out at " + t);
                    before = a;
                    if (block > 0)
                    {
                        float dy0;
                        Require(a <= Stage(isle, block - 1, info.ShownUtc.AddSeconds(t), out dy0) + 1e-6f, "block " + block + " is never ahead of the block before at " + t);
                    }
                }
                float end;
                Require(Stage(isle, block, info.ShownUtc.AddSeconds(0.7), out end) >= 1f && end == 0f, "block " + block + " rests whole and in place");
            }

            // The hairline is the real lifetime: it drains, and an interactive toast under the pointer holds it for a bounded time
            Field(isle, "pointerInside").SetValue(isle, false);
            info.Interactive = true;
            info.Seconds = 4;
            var t0 = DateTime.UtcNow;
            info.LifeUtc = t0; info.HeldSeconds = 0; info.HoldFrom = DateTime.MinValue;
            Require(Math.Abs(Elapsed(isle, t0.AddSeconds(1)) - 1) < 0.01, "the clock counts real seconds");
            Field(isle, "pointerInside").SetValue(isle, true);
            Call(isle, "ToastHoldSync", t0.AddSeconds(1));
            double held = Elapsed(isle, t0.AddSeconds(1));
            for (double s = 1.25; s <= 2.5; s += 0.25) Call(isle, "ToastHoldSync", t0.AddSeconds(s));
            Require(Math.Abs(Elapsed(isle, t0.AddSeconds(2.5)) - held) < 0.3, "the clock holds under the pointer");
            for (double s = 2.75; s <= 4; s += 0.25) Call(isle, "ToastHoldSync", t0.AddSeconds(s));
            Require(Elapsed(isle, t0.AddSeconds(4)) > held + 0.5, "the hold ends after its limit and the clock runs again");
            Field(isle, "pointerInside").SetValue(isle, false);

            Call(isle, "DismissToast");
            Play(isle, 60, i => { if (i % 3 == 0) Sample(isle, "toast leaving"); });
            Require(Shell(isle).Width < 200f, "the toast shrank back into the pill");

            // A message that replaces another crossfades inside the same shell: one toast, no jump in size
            var first = (Toast)Invoke(isle, "ShowToast", Deskmate.View.Notif, 5.5, 2, true, true);
            first.Data = new NotifItem { Id = 1, AppId = "a", AppName = "WhatsApp", Title = "Rani", Body = "Jadi ketemu jam 3?" };
            Play(isle, 45, i => { if (i % 3 == 0) Sample(isle, "message entering"); });
            float width = Shell(isle).Width;
            var again = (Toast)Invoke(isle, "ShowToast", Deskmate.View.Notif, 5.5, 2, true, true);
            Field(isle, "notifBurst").SetValue(isle, 2);
            again.Data = new NotifItem { Id = 2, AppId = "a", AppName = "WhatsApp", Title = "Rani", Body = "Aku sudah di depan" };
            bool crossfaded = false;
            Play(isle, 30, i =>
            {
                if (Field(isle, "notifPrev").GetValue(isle) != null) crossfaded = true;
                Require(Math.Abs(Shell(isle).Width - width) < 1f, "the shell keeps its size while a message swaps");
                if (i % 3 == 0) Sample(isle, "message swap");
            });
            Require(crossfaded, "the replaced message crossfaded out");
            Require(ReferenceEquals(Field(isle, "toast").GetValue(isle), first), "a second message reuses the toast instead of stacking another");
            Call(isle, "DismissToast");
            Play(isle, 60, null);

            // Calm and Reduced motion draw nothing extra and never move blocks
            foreach (var mode in new[] { "tenang", "reduce" })
            {
                settings.Set("motion.juice", mode == "tenang" ? "tenang" : "seimbang");
                settings.Set("motion.reduce", mode == "reduce" ? "1" : "0");
                Anim.Read(settings);
                var calm = (Toast)Invoke(isle, "ShowToast", Deskmate.View.Info, 4.0, 2, false, true);
                float dy;
                Require(Stage(isle, 2, calm.ShownUtc, out dy) >= 1f && dy == 0f, mode + ": blocks are in place from the first frame");
                Require(!(bool)typeof(Island).GetProperty("ToastLifeShown", Any | BindingFlags.DeclaredOnly).GetValue(isle, null), mode + ": no lifetime hairline");
                Call(isle, "DismissToast");
                Play(isle, 40, null);
            }
            settings.Set("motion.juice", "seimbang");
            settings.Set("motion.reduce", "0");
            Anim.Read(settings);
            settings.Set("mini", "auto");
            return "toasts ok";
        }

        static float Stage(Island isle, int block, DateTime now, out float dy)
        {
            var args = new object[] { block, now, 0f };
            float a;
            try { a = (float)typeof(Island).GetMethod("ToastStage", Any | BindingFlags.DeclaredOnly).Invoke(isle, args); }
            catch (TargetInvocationException ex) { throw ex.InnerException; }
            dy = (float)args[2];
            return a;
        }

        static double Elapsed(Island isle, DateTime now) { return (double)Invoke(isle, "ToastElapsed", now); }

        // A still pointer wakes Mini, and a held file opens it, only within a few px of the sliver
        static string MiniZone(Island isle, int place)
        {
            var s = (Rectangle)Invoke(isle, "ShellOnScreen", 0);
            var mon = (Rectangle)Field(isle, "monitorPx").GetValue(isle);
            float scale = (float)Field(isle, "scale").GetValue(isle);
            int reach = (int)Math.Ceiling(3 * scale);
            bool side = place == 3 || place == 4;
            int lo = side ? s.Top : s.Left, hi = side ? s.Bottom : s.Right, mid = (lo + hi) / 2;
            int outward = place == 3 ? s.Right - mon.Left : place == 4 ? mon.Right - s.Left : s.Bottom - mon.Top;
            Func<int, int, bool> zone = (along, depth) =>
            {
                int x = !side ? along : place == 3 ? mon.Left + depth : mon.Right - 1 - depth;
                int y = side ? along : mon.Top + depth;
                return InZone(isle, x, y, s);
            };
            string at = "place " + place + ": ";
            Require(zone(mid, 0), at + "the edge beside the sliver wakes it");
            Require(zone(mid, outward / 2), at + "the sliver itself is in the zone");
            Require(zone(hi - 1, 0), at + "the end of the sliver is in the zone");
            Require(zone(hi + reach - 1, 0), at + "a few px past the sliver still counts");
            Require(!zone(hi + 10, 0), at + "10 px past the sliver does not wake it");
            Require(!zone(lo - 10, 0), at + "10 px before the sliver does not wake it");
            Require(!zone(hi + 25, 0), at + "25 px past the sliver does not wake it");
            Require(zone(mid, outward + reach), at + "a few px off the sliver still counts");
            Require(!zone(mid, outward + 12), at + "12 px off the sliver does not wake it");
            return "Mini zone ok";
        }

        static bool InZone(Island isle, int x, int y, Rectangle s)
        {
            var args = new object[] { new Native.POINT(x, y), s, false };
            try { return (bool)typeof(Island).GetMethod("InMiniZone", Any | BindingFlags.DeclaredOnly).Invoke(isle, args); }
            catch (TargetInvocationException ex) { throw ex.InnerException; }
        }

        // Every pixel that answers lies within the bounds of the shape drawn now (shell with its notch shoulders, bubble and the strip joining them) plus a few px
        static void Sample(Island isle, string phase)
        {
            var frame = FrameRect(isle);
            float scale = (float)Field(isle, "scale").GetValue(isle);
            int left = (int)Field(isle, "frameLeft").GetValue(isle), top = (int)Field(isle, "frameTop").GetValue(isle);
            var shell = Shell(isle);
            float radius = (float)Field(isle, "lastRadius").GetValue(isle);
            RectangleF shapeBound;
            using (var path = (System.Drawing.Drawing2D.GraphicsPath)Invoke(isle, "ShellPath", shell, radius)) shapeBound = RectangleF.Inflate(path.GetBounds(), Tol, Tol);
            var bubble = (RectangleF)Field(isle, "bubbleRect").GetValue(isle);
            var bubbleBound = bubble.IsEmpty ? RectangleF.Empty : RectangleF.Inflate(bubble, Tol, Tol);
            var bridgeBound = bubble.IsEmpty ? RectangleF.Empty : RectangleF.Inflate(RectangleF.FromLTRB(bubble.Left + bubble.Width / 2, bubble.Top, shell.Left, bubble.Bottom), Tol, Tol);
            int owned = 0;
            for (int sy = frame.Top; sy < frame.Bottom; sy += 4)
                for (int sx = frame.Left; sx < frame.Right; sx += 4)
                {
                    var pt = new PointF((sx - left) / scale, (sy - top) / scale);
                    if (HitAtScreen(isle, sx, sy) == HTCLIENT)
                    {
                        owned++;
                        Require(shapeBound.Contains(pt) || (!bubbleBound.IsEmpty && bubbleBound.Contains(pt)) || (!bridgeBound.IsEmpty && bridgeBound.Contains(pt)),
                            phase + ": the island answers at " + pt.X.ToString("0.0") + "," + pt.Y.ToString("0.0") + " outside its shape " + shell);
                    }
                    if (Over(isle, pt.X, pt.Y))
                        Require(pt.X >= shell.Left - Tol && pt.X <= shell.Right + Tol && pt.Y <= shell.Bottom + Tol,
                            phase + ": the hover target reaches " + pt.X.ToString("0.0") + "," + pt.Y.ToString("0.0") + " outside its shape " + shell);
                }
            Require(owned > 0, phase + ": nothing answers");
        }

        // The same step the motion pacer runs
        static void Play(Island isle, int frames, Action<int> each)
        {
            for (int i = 0; i < frames; i++)
            {
                Thread.Sleep(16);
                Call(isle, "Frame");
                if (each != null) each(i);
            }
        }

        static void Frames(Island isle, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Call(isle, "BeginHitFrame");
                try { Call(isle, "Render", DateTime.UtcNow); }
                finally { Call(isle, "AbortHitFrame"); }
            }
        }

        static void Snap(Island isle, float w, float h, float r)
        {
            Spr(isle, "sw").Snap(w); Spr(isle, "sh").Snap(h); Spr(isle, "sr").Snap(r);
        }

        static void View(Island isle, string name)
        {
            var viewType = typeof(Island).Assembly.GetType("Deskmate.View");
            Field(isle, "current").SetValue(isle, Enum.Parse(viewType, name));
            Field(isle, "previous").SetValue(isle, Enum.Parse(viewType, name));
        }

        static Spring Spr(Island isle, string name) { return (Spring)Field(isle, name).GetValue(isle); }

        static RectangleF Shell(Island isle) { return (RectangleF)Field(isle, "shell").GetValue(isle); }

        static Rectangle FrameRect(Island isle) { return (Rectangle)Field(isle, "frameRect").GetValue(isle); }

        static bool Over(Island isle, float x, float y)
        {
            var m = typeof(Island).GetMethod("OverHoverTarget", Any | BindingFlags.DeclaredOnly);
            return (bool)m.Invoke(isle, new object[] { new PointF(x, y) });
        }

        // The glass companion sits under the whole frame, so the one the island creates must never be hit-testable itself
        static string Backdrop(Island isle)
        {
            if (!CompGlass.Available) return "backdrop skipped (composition unavailable)";
            var field = Field(isle, "islandBackdrop");
            Spr(isle, "opacity").Snap(1f);
            if (!(bool)typeof(Island).GetProperty("GpuGlassOn", Any | BindingFlags.DeclaredOnly).GetValue(isle, null)) return "backdrop skipped (glass off here)";
            if (field.GetValue(isle) == null) Call(isle, "SyncIslandBackdrop", -20000, -20000, 128, 68, 17f, false);
            var own = (CompGlass.CompBackdrop)field.GetValue(isle);
            Require(own != null && own.Handle != IntPtr.Zero, "the island creates its glass companion");
            int ex = GetWindowLong(own.Handle, ExStyle);
            Require((ex & ExLayered) != 0 && (ex & ExTransparent) != 0, "the glass companion is layered and transparent so other apps get the click");
            return "backdrop ok";
        }

        static int Hit(Island isle, float x, float y)
        {
            float scale = (float)Field(isle, "scale").GetValue(isle);
            int left = (int)Field(isle, "frameLeft").GetValue(isle), top = (int)Field(isle, "frameTop").GetValue(isle);
            return HitAtScreen(isle, left + (int)Math.Round(x * scale), top + (int)Math.Round(y * scale));
        }

        static int HitAtScreen(Island isle, int sx, int sy)
        {
            IntPtr lp = (IntPtr)(((sy & 0xFFFF) << 16) | (sx & 0xFFFF));
            return (int)(long)SendMessage(isle.Handle, WM_NCHITTEST, IntPtr.Zero, lp);
        }

        static FieldInfo Field(Island isle, string name)
        {
            for (var t = typeof(Island); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            throw new MissingFieldException(name);
        }

        static void Call(Island isle, string name, params object[] args) { Invoke(isle, name, args); }

        static object Invoke(Island isle, string name, params object[] args)
        {
            try { return typeof(Island).GetMethod(name, Any | BindingFlags.DeclaredOnly).Invoke(isle, args); }
            catch (TargetInvocationException ex) { throw ex.InnerException; }
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
