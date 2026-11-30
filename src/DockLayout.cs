using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Deskmate
{
    partial class Island
    {
        sealed partial class DockWindow
        {
            // One spot in the centre capsule: a system button, a divider, or an app
            sealed class Slot
            {
                public string Id = "";
                public DockApp App;
                public bool Sep;
                public RectangleF Icon, Hit;
                public float Grow = 1, Show = 1;
            }

            // Height presets and manual range in DIPs
            internal const int DockMinBarH = 32;
            internal const int DockMaxBarH = 76;
            internal const int DockCompactBarH = 36;
            internal const int DockSmallBarH = 50;
            internal const int DockMediumBarH = 58;
            internal const int DockLargeBarH = 66;
            // Below 48 DIPs, widgets and the tray clock switch to a single-line compact layout
            internal const int DockCompactThresholdH = 48;

            internal static int PresetBarHeight(string size)
            {
                switch (size)
                {
                    case "compact": return DockCompactBarH;
                    case "s": return DockSmallBarH;
                    case "l": return DockLargeBarH;
                    default: return DockMediumBarH;
                }
            }

            internal static int ClampBarHeight(int height)
            {
                return Math.Max(DockMinBarH, Math.Min(DockMaxBarH, height));
            }

            internal static int ResolveBarHeight(string size, int customHeight)
            {
                return customHeight > 0 ? ClampBarHeight(customHeight) : PresetBarHeight(size);
            }

            internal static string PresetForHeight(int height)
            {
                if (height == DockCompactBarH) return "compact";
                if (height == DockSmallBarH) return "s";
                if (height == DockMediumBarH) return "m";
                if (height == DockLargeBarH) return "l";
                return "custom";
            }

            static float Lerp(float a, float b, float t) { return a + (b - a) * t; }

            internal static bool IsCompactHeight(float barH) { return barH < DockCompactThresholdH; }
            internal static float BarNormFor(float barH) { return Ease.Clamp01((barH - DockMinBarH) / (float)(DockSmallBarH - DockMinBarH)); }
            internal static float PadTopFor(float barH) { return Lerp(3f, 7f, BarNormFor(barH)); }
            internal static float PadBottomFor(float barH) { return Lerp(5f, 9f, BarNormFor(barH)); }
            internal static float IconRestFor(float barH) { return Math.Max(16f, barH - PadTopFor(barH) - PadBottomFor(barH)); }
            internal static float GlyphKFor(float barH) { return Lerp(0.70f, 0.62f, BarNormFor(barH)); }
            internal static float WidgetInFor(float barH) { return Lerp(3f, 6f, BarNormFor(barH)); }
            internal static float GapXFor(float barH) { return Lerp(4f, 8f, BarNormFor(barH)); }
            internal static float SegGapFor(float barH) { return Lerp(13f, 21f, BarNormFor(barH)); }
            internal static float EdgeFor(float barH, bool full) { return full ? 0f : Lerp(4f, 6f, BarNormFor(barH)); }
            internal static float SepInFor(float barH) { return Math.Min(12f, barH * 0.24f); }
            internal static float SepWFor(float barH) { return Lerp(9f, 13f, BarNormFor(barH)); }

            // Sizes in DIPs
            float BarH
            {
                get
                {
                    if (S == null) return DockMediumBarH;
                    return ResolveBarHeight(S.Get("dockbar.size", "m"), S.GetInt("dockbar.height", 0));
                }
            }

            float BarNorm { get { return BarNormFor(BarH); } }
            bool CompactWidgets { get { return IsCompactHeight(BarH); } }
            float PadTop { get { return PadTopFor(BarH); } }
            float PadBottom { get { return PadBottomFor(BarH); } }
            float IconRest { get { return IconRestFor(BarH); } }

            float Mag
            {
                get
                {
                    if (S == null || !S.GetBool("dockbar.magnify", true) || Anim.Reduced) return 1f;
                    return Math.Max(1f, Math.Min(2f, S.GetInt("dockbar.mag", 150) / 100f));
                }
            }

            // Share of the magnify setting that still applies when icons swell without moving neighbours
            const float InPlaceK = 0.6f;
            const float Side = 8, Hop = 18, HopSecs = 0.42f;
            float GapX { get { return GapXFor(BarH); } }
            float SegGap { get { return SegGapFor(BarH); } }
            float TrayIconW { get { return Lerp(22f, 26f, BarNorm); } }
            float TrayChevW { get { return Lerp(20f, 24f, BarNorm); } }
            // Every tile and hover plate shares this size and centre line
            float GlyphK { get { return GlyphKFor(BarH); } }
            float PlateH { get { return IconRest * 0.86f; } }
            // Corner geometry: one bar curve, and every plate nests in it. A plate's
            // radius is the bar's minus its inset, and its inset is the same from the
            // side as from the top, so inner and outer corners run parallel.
            float Curve { get { return BarH * 0.36f; } }
            // Slot to plate (as OnBar), and bar edge to an icon plate
            float PlateIn { get { return IconRest * 0.07f; } }
            float EdgeIn { get { return PadTop + PlateIn; } }
            float PlateR { get { return Math.Max(4f, Curve - EdgeIn); } }
            // Widget plates sit closer to the edge so text has room
            float WidgetIn { get { return WidgetInFor(BarH); } }
            float WidgetR { get { return Math.Max(4f, Curve - WidgetIn); } }
            // Bar text follows the Windows text size as far as a widget still fits the bar
            // (a two-line widget's foot sits 17.6 below centre at 100 %; a compact single-line widget needs 9.5)
            float TextK
            {
                get
                {
                    if (Ink.TextScale <= 1f) return 1f;
                    float denom = CompactWidgets ? 9.5f : 17.6f;
                    return Math.Max(1f, Math.Min(Ink.TextScale, (BarH / 2f - WidgetIn - 1f) / denom));
                }
            }
            // The px to ask Ink for so bar text lands at TextK
            float Tx(float px) { return px * TextK / Ink.TextScale; }
            // Radius per plate height, for plates that grow with a magnified icon
            float PlateK { get { return PlateR / PlateH; } }
            // Capsule ends: widgets and tray bring their own inset; an app slot
            // already carries PlateIn, so PadTop leaves its plate EdgeIn from the side
            float padL = 7, padR = 7;
            float PlateCy(RectangleF pill) { return pill.Y + PadTop + IconRest / 2; }
            float Edge { get { return EdgeFor(BarH, Full); } }
            // Room above the bar: magnified icons, their names, a bounce
            float Lift { get { return IconRest * (Mag - 1) + Hop + 40; } }
            float Radius { get { return Full ? 0 : Curve; } }

            readonly List<Slot> slots = new List<Slot>();
            readonly Dictionary<string, Spring> sysGrow = new Dictionary<string, Spring>();
            readonly Dictionary<string, Spring> sysPress = new Dictionary<string, Spring>();
            DateTime startPulseUtc = DateTime.MinValue;
            readonly Dictionary<string, Spring> widgetShow = new Dictionary<string, Spring>();
            bool widgetsPrimed;
            float leftPresence = 1;
            // The capsule, and the widget and tray spans inside it
            RectangleF leftPill, centerPill, rightPill;
            float sepA = float.NaN, sepB = float.NaN;
            int widgetCap = int.MaxValue;
            float barTop, barBottom, fit = 1, iconSize = 42;
            // Pointer in canvas DIPs while over the dock
            float mouseX = -10000, mouseY = -10000;
            bool inside;

            Point WindowOrigin() { return new Point(mon.Left - (Dry ? 40000 : 0), area.Bottom - ch); }

            // The floating bar leaves a transparent gap above the screen edge. That
            // gap is still part of the dock's hover target: a pointer resting on the
            // edge must keep the bar up instead of falling through to the desktop.
            float EdgeHitH { get { return Math.Max(6f, Edge); } }

            static bool InEdgeBand(Rectangle monitor, float scale, float edge, Point p)
            {
                if (monitor.IsEmpty || scale <= 0) return false;
                if (p.X < monitor.Left || p.X >= monitor.Right) return false;
                float bandDip = Math.Max(6f, edge);
                int band = (int)Math.Ceiling(bandDip * scale);
                return p.Y >= monitor.Bottom - band && p.Y < monitor.Bottom;
            }

            // Windows can leave a few px under the work area (an auto-hidden taskbar's reveal strip). That is not a taskbar:
            // the full-width bar covers it so no sliver of the desktop shows between the bar and the screen edge
            internal static int FlushSliver(float scale) { return (int)Math.Ceiling(3 * scale); }

            internal static int FlushBottom(Rectangle monitor, int bottom, float scale)
            {
                int gap = monitor.Bottom - bottom;
                return gap > 0 && gap <= FlushSliver(scale) ? monitor.Bottom : bottom;
            }

            int Flush(int bottom) { return Full ? FlushBottom(mon, bottom, scale) : bottom; }

            bool PointerOnEdge()
            {
                return HideMode != "never" && InEdgeBand(mon, scale, Edge, System.Windows.Forms.Cursor.Position);
            }

            void Place()
            {
                if (closing) return;
                int wantW = Math.Max(64, mon.Width);
                int wantH = (int)Math.Ceiling((Lift + BarH + Edge) * scale);
                var at = WindowOrigin();
                if (wantW != cw || wantH != ch) MakeCanvas(wantW, wantH);
                at = WindowOrigin();
                // Glass reads the strip under the bar
                if (frost != null && Glass)
                {
                    int top = area.Bottom - (int)Math.Ceiling((BarH + Edge) * scale);
                    var bar = Full ? new RectangleF(0, barTop, cw / scale, BarH) : centerPill;
                    if (bar.Width < 2) bar = new RectangleF(0, barTop, cw / scale, BarH);
                    var core = new Rectangle(
                        (int)Math.Round(bar.X * scale),
                        (int)Math.Round(at.Y + barTop * scale - top),
                        Math.Max(1, (int)Math.Round(bar.Width * scale)),
                        Math.Max(1, (int)Math.Round(bar.Height * scale)));
                    frost.Request(new Rectangle(at.X, top, cw, area.Bottom - top), Ink.Veil, Ink.Light, isle.Kind, true,
                        !Full, core, Full ? 0f : Radius * scale);
                }
                if (tray != null) tray.SetArea(TrayArea());
            }

            void MakeCanvas(int w, int h)
            {
                FreeCanvas();
                cw = w;
                ch = h;
                var bmi = new Native.BITMAPINFOHEADER { biSize = Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER)), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
                IntPtr screen = Native.GetDC(IntPtr.Zero);
                memDC = Native.CreateCompatibleDC(screen);
                Native.ReleaseDC(IntPtr.Zero, screen);
                IntPtr bits;
                dib = Native.CreateDIBSection(memDC, ref bmi, 0, out bits, IntPtr.Zero, 0);
                oldBmp = Native.SelectObject(memDC, dib);
                canvas = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
                g = Graphics.FromImage(canvas);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                p.G = g;
            }

            void FreeCanvas()
            {
                if (g == null) return;
                g.Dispose();
                canvas.Dispose();
                Native.SelectObject(memDC, oldBmp);
                Native.DeleteObject(dib);
                Native.DeleteDC(memDC);
                g = null;
            }

            // Screen spot of the tray corner, for apps placing flyouts
            Rectangle TrayArea()
            {
                var o = WindowOrigin();
                var r = rightPill.IsEmpty ? new RectangleF(cw / scale - 200, barTop, 200, BarH) : rightPill;
                return new Rectangle(o.X + (int)(r.X * scale), o.Y + (int)(r.Y * scale), (int)(r.Width * scale), (int)(r.Height * scale));
            }

            Rectangle ToScreen(RectangleF r)
            {
                var o = WindowOrigin();
                return Rectangle.FromLTRB(o.X + (int)Math.Floor(r.Left * scale), o.Y + (int)Math.Floor(r.Top * scale), o.X + (int)Math.Ceiling(r.Right * scale), o.Y + (int)Math.Ceiling(r.Bottom * scale));
            }

            Rectangle SlotScreenRect(string id)
            {
                foreach (var s in slots) if (s.Id == id) return ToScreen(s.Icon);
                return Rectangle.Empty;
            }

            Rectangle IconScreenRect(DockApp app)
            {
                if (app != null && app.Key == "sys:work") return SlotScreenRect("work");
                if (app != null && app.Key == "sys:suruh") return SlotScreenRect("suruh");
                foreach (var s in slots) if (s.App == app) return ToScreen(s.Icon);
                return Rectangle.Empty;
            }

            Spring SysSpring(string id)
            {
                Spring s;
                if (!sysGrow.TryGetValue(id, out s))
                {
                    s = new Spring(1, 1, 1, 0.0005f);
                    Tune(s, 900, 0.95f);
                    sysGrow[id] = s;
                }
                return s;
            }

            Spring SysPress(string id)
            {
                Spring s;
                if (!sysPress.TryGetValue(id, out s))
                {
                    s = new Spring(0, 1, 1, 0.001f);
                    Tune(s, 520, 0.85f);
                    sysPress[id] = s;
                }
                return s;
            }

            float SysPressValue(string id)
            {
                if (Anim.Reduced) return (pressId == "sys:" + id && hoverId == "sys:" + id) ? 1f : 0f;
                Spring s;
                return sysPress.TryGetValue(id, out s) ? Ease.Clamp01(s.Value) : 0f;
            }

            // Centre content: Start when replacing, then Deskmate buttons and the apps
            void CenterSlots()
            {
                slots.Clear();
                bool showWork = S != null && S.GetBool("dockbar.work", true);
                bool showSuruh = S != null && S.GetBool("dockbar.suruh", true);
                if (Replacing)
                {
                    slots.Add(new Slot { Id = "start" });
                    if (S.GetBool("dockbar.taskview", false)) slots.Add(new Slot { Id = "taskview" });
                    if (showWork || showSuruh || apps.Count > 0) slots.Add(new Slot { Id = "sep", Sep = true });
                }
                if (showWork) slots.Add(new Slot { Id = "work" });
                if (showSuruh) slots.Add(new Slot { Id = "suruh" });
                if (!Replacing && (showWork || showSuruh) && apps.Count > 0) slots.Add(new Slot { Id = "worksep", Sep = true });
                foreach (var a in apps) slots.Add(new Slot { Id = "app:" + a.Key, App = a, Show = Ease.Clamp01(a.Show.Value) });
                ShelfSlots();
                // The dragged app leaves a gap that follows the pointer
                if (dragApp != null) InsertDragGap();
            }

            float SlotW(Slot s) { return s.Sep ? SepWFor(BarH) * fit : iconSize; }

            // Where every piece of the dock sits this frame:
            // floating = one capsule, centred (widgets | Start and apps | tray and clock)
            // full     = taskbar layout across the monitor (widgets left, Start and apps centred, tray and clock right)
            void Compose()
            {
                float dipW = cw / scale, dipH = ch / scale;
                float drop = (1 - reveal.Value) * (BarH + Edge + 8);
                barBottom = dipH - Edge + drop;
                barTop = barBottom - BarH;
                CenterSlots();
                widgetCap = int.MaxValue;
                fit = 1;
                iconSize = IconRest;
                float restW = RestWidth(), wl = LeftWidth(), wr = RightWidth();
                bool full = Full;
                const float fullPadR = 4;
                // Too wide for the screen: icons shrink first, then widgets drop from the end
                float room = full ? dipW - Side - (wr > 0 ? fullPadR : Side) : dipW - Side * 2 - EdgeIn * 2;
                float sides = full
                    ? (wl > 0 ? wl + SegGap : 0) + (wr > 0 ? wr + SegGap : 0)
                    : wl + wr + SegGap * 2;
                if (sides + restW > room && restW > 1)
                {
                    fit = Math.Max(0.6f, (room - sides) / restW);
                    iconSize = IconRest * fit;
                    restW = RestWidth();
                }
                while (sides + restW > room && wl > 0)
                {
                    widgetCap = LeftWidgets().Count - 1;
                    wl = LeftWidth();
                    sides = full
                        ? (wl > 0 ? wl + SegGap : 0) + (wr > 0 ? wr + SegGap : 0)
                        : wl + wr + SegGap * 2;
                }
                // Fit by final widths, layout by springs
                AimWidgets();
                wl = LeftShown();
                bool hasL = wl > 0.5f, hasC = slots.Count > 0, hasR = wr > 0;
                float gapL = hasL && (hasC || hasR) ? SegGap * leftPresence : 0, gapR = hasR && hasC ? SegGap : 0;
                float leftBlock = hasL ? wl + gapL : 0, rightBlock = hasR ? wr + gapR : 0;
                float gap = GapX * fit;
                float originRest;
                if (full)
                {
                    float leftBound = hasL ? Side + wl + gapL : Side;
                    float rightBound = hasR ? dipW - fullPadR - wr - gapR : dipW - Side;
                    float ideal = (dipW - restW) / 2;
                    originRest = rightBound - leftBound < restW
                        ? (leftBound + rightBound - restW) / 2
                        : Math.Max(leftBound, Math.Min(rightBound - restW, ideal));
                }
                else
                {
                    originRest = dipW / 2 - (leftBlock + restW + rightBlock) / 2 + leftBlock;
                }
                // Magnification targets from rest positions: no feedback loop
                // Icons swell in place: slots, spacing and capsule never move, so a fast sweep cannot shake the row
                float mag = 1 + (Mag - 1) * InPlaceK, sigma = (iconSize + GapX * fit) * 0.7f;
                bool wave = inside && RevealReady && mouseY >= barTop - iconSize * (mag - 1) - 8 && dragApp == null;
                float x = originRest;
                foreach (var s in slots)
                {
                    float w = SlotW(s) * s.Show;
                    if (!s.Sep)
                    {
                        float d = mouseX - (x + w / 2);
                        float target = wave ? 1 + (mag - 1) * (float)Math.Exp(-(d * d) / (2 * sigma * sigma)) : 1;
                        var spring = s.App != null ? s.App.Grow : s.Id == "gap" ? null : SysSpring(s.Id);
                        if (spring != null) { spring.Target = target; s.Grow = Math.Max(0.92f, spring.Value); }
                    }
                    x += w + gap * s.Show;
                }
                float grownW = restW, originGrown = originRest;
                x = originGrown;
                float floor = barBottom - PadBottom;
                foreach (var s in slots)
                {
                    // Slot at rest; the icon grows from its bottom centre
                    float w = SlotW(s) * s.Show, gw = w * s.Grow;
                    float lift = s.App != null ? HopLift(s.App) : 0;
                    s.Icon = new RectangleF(x + (w - gw) / 2, floor - gw - lift, gw, gw);
                    if (s.Sep) { float sepIn = SepInFor(BarH); s.Icon = new RectangleF(x, barTop + sepIn, w, Math.Max(4f, BarH - sepIn * 2)); }
                    s.Hit = new RectangleF(x - gap / 2, Math.Min(s.Icon.Y, barTop), w + gap, barBottom - Math.Min(s.Icon.Y, barTop));
                    x += (w + gap) * s.Show;
                }
                if (full)
                {
                    // Full-width taskbar: widgets on the left, apps centred, tray and clock on the right
                    padL = Side;
                    padR = hasR ? fullPadR : Side;
                    leftPill = hasL ? new RectangleF(padL, barTop, wl, BarH) : RectangleF.Empty;
                    rightPill = hasR ? new RectangleF(dipW - padR - wr, barTop, wr, BarH) : RectangleF.Empty;
                    sepA = float.NaN;
                    sepB = float.NaN;
                    centerPill = new RectangleF(0, barTop, dipW, BarH);
                }
                else
                {
                    // Widgets and the tray ride on either side of the apps
                    float left = originGrown - leftBlock, right = originGrown + grownW + rightBlock;
                    leftPill = hasL ? new RectangleF(left, barTop, wl, BarH) : RectangleF.Empty;
                    rightPill = hasR ? new RectangleF(right - wr, barTop, wr, BarH) : RectangleF.Empty;
                    sepA = hasL && gapL > 0 ? left + wl + gapL / 2 : float.NaN;
                    sepB = hasR && gapR > 0 ? right - wr - gapR / 2 : float.NaN;
                    padL = hasL ? WidgetIn : PadTop;
                    padR = hasR ? EdgeIn : PadTop;
                    centerPill = right > left ? new RectangleF(left - padL, barTop, right - left + padL + padR, BarH) : RectangleF.Empty;
                }
                if (tray != null) tray.SetArea(TrayArea());
            }

            float RestWidth()
            {
                float w = 0, gap = GapX * fit;
                foreach (var s in slots) w += (SlotW(s) + gap) * s.Show;
                if (slots.Count > 0) w -= gap * slots[slots.Count - 1].Show;
                return w;
            }

            // Two-bounce elastic hop on launch; quick micro-hop on click pulse; squash & stretch + gulp swell
            static float HopLift(DockApp a) { return HopLift(a, DateTime.UtcNow); }

            static float HopLift(DockApp a, DateTime now)
            {
                if (a.Hop >= 0)
                {
                    float t = a.Hop / HopSecs;
                    bool launching = a.LaunchUtc > DateTime.MinValue && (now - a.LaunchUtc).TotalSeconds < 1.2;
                    float height = launching ? (a.Hops >= 2 ? 0.92f : 0.44f) : (a.Attention ? 0.8f : 0.6f);
                    return Hop * height * (float)Math.Sin(Math.PI * Ease.Clamp01(t));
                }
                if (a.PulseUtc > DateTime.MinValue && !Anim.Reduced)
                {
                    double pt = (now - a.PulseUtc).TotalSeconds;
                    if (pt >= 0 && pt < 0.34) return Hop * 0.28f * (float)Math.Sin(Math.PI * Ease.OutCubic((float)(pt / 0.34)));
                }
                return 0;
            }

            static void HopScale(DockApp a, DateTime now, out float sx, out float sy)
            {
                sx = 1;
                sy = 1;
                if (Anim.Reduced) return;
                if (a.Hop >= 0)
                {
                    float t = Ease.Clamp01(a.Hop / HopSecs);
                    if (t < 0.16f)
                    {
                        float k = (float)Math.Sin(Math.PI * t / 0.16f);
                        sx = 1 + 0.14f * k;
                        sy = 1 - 0.14f * k;
                    }
                    else if (t > 0.84f)
                    {
                        float k = (float)Math.Sin(Math.PI * (t - 0.84f) / 0.16f);
                        sx = 1 + 0.12f * k;
                        sy = 1 - 0.11f * k;
                    }
                    else
                    {
                        float k = (float)Math.Sin(Math.PI * (t - 0.16f) / 0.68f);
                        sx = 1 - 0.06f * k;
                        sy = 1 + 0.08f * k;
                    }
                }
                else if (a.PulseUtc > DateTime.MinValue)
                {
                    double pt = (now - a.PulseUtc).TotalSeconds;
                    if (pt >= 0 && pt < 0.34)
                    {
                        float u = (float)(pt / 0.34);
                        float s = (float)Math.Sin(Math.PI * u) * (1 - u * 0.4f);
                        sx = 1 + 0.12f * s;
                        sy = 1 + 0.12f * s;
                    }
                }
                if (a.GulpUtc > DateTime.MinValue)
                {
                    double gt = (now - a.GulpUtc).TotalSeconds;
                    if (gt >= 0 && gt < 0.38)
                    {
                        float g0 = (float)(gt / 0.38);
                        float sw = (float)Math.Sin(Math.PI * Ease.OutCubic(g0)) * (1 - g0 * 0.35f);
                        sx *= 1 + 0.20f * sw;
                        sy *= 1 + 0.20f * sw;
                    }
                }
                float motion = DockWindowMotion.Progress(a, now);
                if (motion >= 0 && motion < 1)
                {
                    float spring = DockWindowMotion.Sample(a, motion).Spring;
                    sx *= 1 + 0.12f * spring;
                    sy *= 1 - 0.16f * spring;
                }
            }

            // Springs and clocks; true while anything still moves
            bool Step(float dt)
            {
                bool moving = false;
                reveal.Step(dt);
                hover.Step(dt);
                workDot.Target = WorkDotTarget();
                workDot.Step(dt);
                suruhDot.Target = SuruhDotTarget();
                suruhDot.Step(dt);
                moving |= !reveal.Settled || !hover.Settled || !workDot.Settled || !suruhDot.Settled
                    || AppAnimMoving(workSlotApp, DateTime.UtcNow) || AppAnimMoving(suruhSlotApp, DateTime.UtcNow);
                foreach (var s in sysGrow.Values) { s.Step(dt); moving |= !s.Settled; }
                foreach (var kv in sysPress)
                {
                    string fullId = "sys:" + kv.Key;
                    bool held = pressId == fullId && hoverId == fullId;
                    if (Anim.Reduced) kv.Value.Snap(held ? 1f : 0f);
                    else
                    {
                        kv.Value.Target = held ? 1f : 0f;
                        Tune(kv.Value, held ? 520f : 420f, held ? 0.85f : 0.72f);
                        kv.Value.Step(dt);
                        moving |= !kv.Value.Settled;
                    }
                }
                if (!Anim.Reduced && startPulseUtc > DateTime.MinValue && (DateTime.UtcNow - startPulseUtc).TotalSeconds < 0.40) moving = true;
                foreach (var s in widgetShow.Values) { s.Step(dt); moving |= !s.Settled; }
                for (int i = apps.Count - 1; i >= 0; i--)
                {
                    var a = apps[i];
                    a.Grow.Step(dt);
                    if (a.Delay > 0) { a.Delay -= dt; moving = true; }
                    else a.Show.Step(dt);
                    a.Dot.Target = DotTarget(a);
                    a.Dot.Step(dt);
                    moving |= !a.Grow.Settled || !a.Show.Settled || !a.Dot.Settled;
                    if (a.Hop >= 0)
                    {
                        a.Hop += dt;
                        moving = true;
                        if (a.Hop >= HopSecs)
                        {
                            a.Hops--;
                            a.Hop = a.Hops > 0 ? 0 : -1;
                        }
                    }
                    var now = DateTime.UtcNow;
                    if (AppAnimMoving(a, now)) moving = true;
                    if (a.Leaving && a.Show.Value < 0.02f && a.Show.Target == 0) { apps.RemoveAt(i); moving = true; }
                }
                if (DockFlyersMoving(DateTime.UtcNow)) moving = true;
                if (StepDrag(dt)) moving = true;
                if (StepLabel(dt)) moving = true;
                if (StepShelf(dt)) moving = true;
                return moving;
            }

            static bool AppAnimMoving(DockApp a, DateTime now)
            {
                if (a.PulseUtc > DateTime.MinValue && (now - a.PulseUtc).TotalSeconds < 0.40) return true;
                if (a.GulpUtc > DateTime.MinValue && (now - a.GulpUtc).TotalSeconds < 0.42) return true;
                if (DockWindowMotion.Progress(a, now) < 1f) return true;
                return false;
            }

            float WorkDotTarget()
            {
                if (S == null || !S.GetBool("dockbar.work", true) || !isle.WorkOpen) return 0;
                return GetForegroundWindow() == isle.WorkHwnd ? 2 : 1;
            }

            float SuruhDotTarget()
            {
                if (S == null || !S.GetBool("dockbar.suruh", true) || !isle.SuruhOpen) return 0;
                return GetForegroundWindow() == isle.SuruhHwnd ? 2 : 1;
            }

            float DotTarget(DockApp a)
            {
                if (!a.Running) return 0;
                IntPtr fg = GetForegroundWindow();
                return a.Wins.Exists(w => w.H == fg) ? 2 : 1;
            }

            // Spans on either side of the apps
            float LeftWidth()
            {
                var ids = LeftWidgets();
                if (ids.Count == 0) return 0;
                float w = -6;
                foreach (var id in ids) w += WidgetW(id) + 6;
                return w;
            }

            Spring WidgetSpring(string id)
            {
                Spring s;
                if (!widgetShow.TryGetValue(id, out s))
                {
                    s = new Spring(0, 1, 1, 0.002f);
                    Tune(s, 240, 1f);
                    widgetShow[id] = s;
                }
                return s;
            }

            float WidgetShown(string id) { return Ease.Clamp01(WidgetSpring(id).Value); }

            // First layout snaps; later changes animate
            void AimWidgets()
            {
                var want = LeftWidgets();
                foreach (var id in DockWidgetIds)
                {
                    var s = WidgetSpring(id);
                    s.Target = want.Contains(id) ? 1 : 0;
                    if (!widgetsPrimed || Anim.Reduced) s.Snap(s.Target);
                }
                widgetsPrimed = true;
                if (WidgetsMoving()) Animate();
            }

            bool WidgetsMoving()
            {
                foreach (var s in widgetShow.Values) if (!s.Settled) return true;
                return false;
            }

            float LeftShown()
            {
                float w = 0, sum = 0;
                foreach (var id in DockWidgetIds)
                {
                    float s = WidgetShown(id);
                    w += (WidgetW(id) + 6) * s;
                    sum += s;
                }
                leftPresence = Math.Min(1, sum);
                return Math.Max(0, w - 6 * leftPresence);
            }

            float RightWidth()
            {
                if (!Replacing) return 0;
                float w = 0;
                foreach (var ic in InlineTray()) w += TrayIconW;
                if (OverflowTray().Count > 0) w += TrayChevW;
                w += StatusWidth() + 4 + ClockWidth() + 10;
                return w;
            }

            float StatusWidth() { return isle.hasBattery ? 84 : 56; }

            string clockFor = "";
            float clockW;

            float ClockWidth()
            {
                var now = DateTime.Now;
                string key = Fmt.Clock(now) + now.Date.Ticks + "|" + Ink.Epoch + "|" + BarH;
                if (key == clockFor) return clockW;
                clockFor = key;
                if (CompactWidgets)
                {
                    float a = p.Measure(Fmt.Clock(now), Ink.Semi(Tx(12f)));
                    float b = p.Measure(now.ToString("d MMM", Fmt.Id), Ink.Small(Tx(11f)));
                    return clockW = (float)Math.Ceiling(a + 6f + b) + 16f;
                }
                float t = p.Measure(Fmt.Clock(now), Ink.Semi(Tx(12.5f))), d = p.Measure(now.ToString("d MMM yyyy", Fmt.Id), Ink.Small(Tx(11f)));
                return clockW = Math.Max(t, d) + 18;
            }

            List<string> LeftWidgets()
            {
                var list = new List<string>();
                if (!Replacing && isle.DockWidget("clock")) list.Add("clock");
                if (isle.DockWidget("media") && isle.HomeHasMedia) list.Add("media");
                if (isle.DockWidget("ai") && (isle.QuotaCount(false) > 0 || isle.BusyCount() > 0)) list.Add("ai");
                if (isle.DockWidget("timer") && isle.TimerOn) list.Add("timer");
                if (isle.DockWidget("weather") && isle.WeatherOn && isle.weather != null) list.Add("weather");
                if (!Replacing && isle.DockWidget("battery") && isle.hasBattery) list.Add("battery");
                if (isle.DockWidget("system") && cpuPct >= 0) list.Add("system");
                if (list.Count > widgetCap) list.RemoveRange(widgetCap, list.Count - widgetCap);
                return list;
            }

            // Design width, wider when a line of its text needs it (larger text, 12-hour clock)
            float WidgetW(string id)
            {
                var now = DateTime.Now;
                if (CompactWidgets)
                {
                    float ring = Math.Max(7.5f, Math.Min(9.5f, (BarH - WidgetIn * 2) * 0.34f));
                    switch (id)
                    {
                        case "clock":
                            return FitInline(96, 18, 6, Fmt.Clock(now), Ink.Semi(Tx(13f)), now.ToString("ddd, d MMM", Fmt.Id), Ink.Small(Tx(11f)));
                        case "media": return 172;
                        case "ai":
                            {
                                string big, small;
                                AiText(out big, out small);
                                return FitInline(88, 16 + ring * 2 + 8, 5, big, Ink.Semi(Tx(12f)), small, Ink.Small(Tx(11f)));
                            }
                        case "timer":
                            return FitInline(84, 16 + ring * 2 + 8, 5, isle.TimerClock(), Ink.Semi(Tx(12f)), isle.TimerLabel(), Ink.Small(Tx(11f)));
                        case "weather":
                            return isle.weather == null ? 82 : FitInline(82, 36, 5, isle.weather.Temp + "°", Ink.Semi(Tx(12.5f)), WeatherWord(isle.weather.Code), Ink.Small(Tx(11f)));
                        case "system":
                            {
                                string cpu = "CPU " + (cpuPct < 0 ? "–" : Ink.Percent(cpuPct));
                                string ram = "RAM " + (ramPct < 0 ? "–" : Ink.Percent(ramPct));
                                return FitInline(112, 18, 10, cpu, Ink.SmallSemi(Tx(11f)), ram, Ink.SmallSemi(Tx(11f)));
                            }
                        case "battery":
                            return FitInline(78, 52, 0, Ink.Percent(isle.battery), Ink.Semi(Tx(12.5f)), "", Ink.Small(Tx(11f)));
                    }
                    return 76;
                }
                switch (id)
                {
                    case "clock": return Fit(86, 14, Fmt.Clock(now), Ink.Display(Tx(18f)), now.ToString("ddd, d MMM", Fmt.Id), Ink.Small(Tx(11f)));
                    case "media": return 196;
                    case "ai": { string big, small; AiText(out big, out small); return Fit(108, 44, big, Ink.Semi(Tx(13.5f)), small, Ink.Small(Tx(11f))); }
                    case "timer": return Fit(98, 42, isle.TimerClock(), Ink.Semi(Tx(13.5f)), isle.TimerLabel(), Ink.Small(Tx(11f)));
                    case "weather": return isle.weather == null ? 92 : Fit(92, 37, isle.weather.Temp + "°", Ink.Semi(Tx(14f)), WeatherWord(isle.weather.Code), Ink.Small(Tx(11f)));
                    case "system": return 106 + 64 * (TextK - 1);
                    case "battery": return Fit(112, 46, Ink.Percent(isle.battery), Ink.Semi(Tx(14f)), isle.onAc ? Lang.T("mengisi daya") : Lang.T("Baterai"), Ink.Small(Tx(11f)));
                }
                return 80;
            }

            // side: the text's left offset plus its right air; at most twice the design width, then ellipsis
            float Fit(float min, float side, string a, Font fa, string b, Font fb)
            {
                return Math.Min(min * 2, Math.Max(min, side + (float)Math.Ceiling(Math.Max(p.Measure(a, fa), p.Measure(b, fb)))));
            }

            float FitInline(float min, float side, float gap, string a, Font fa, string b, Font fb)
            {
                float wa = string.IsNullOrEmpty(a) ? 0 : p.Measure(a, fa);
                float wb = string.IsNullOrEmpty(b) ? 0 : p.Measure(b, fb);
                float textW = wa + (wa > 0 && wb > 0 ? gap : 0) + wb;
                return Math.Min(min * 2.2f, Math.Max(min, side + (float)Math.Ceiling(textW)));
            }

            // Windows' own speaker, network and power icons: the status cluster shows those
            static readonly Guid[] SystemIcons = { new Guid("7820ae73-23e3-4229-82c1-e41cb67d5b9c"), new Guid("7820ae74-23e3-4229-82c1-e41cb67d5b9c"), new Guid("7820ae75-23e3-4229-82c1-e41cb67d5b9c") };

            static bool Listed(TrayIcon ic) { return !ic.Hidden && ic.Hicon != IntPtr.Zero && Array.IndexOf(SystemIcons, ic.Guid) < 0; }

            // Tray icons Windows shows on the taskbar; the rest wait behind the arrow
            List<TrayIcon> InlineTray()
            {
                var list = new List<TrayIcon>();
                foreach (var ic in trayIcons) if (Listed(ic) && TrayPromo.Promoted(ic)) list.Add(ic);
                return list;
            }

            List<TrayIcon> OverflowTray()
            {
                var list = new List<TrayIcon>();
                var owner = TrayOwner();
                if (owner != null)
                    foreach (var ic in owner.trayIcons) if (Listed(ic) && !TrayPromo.Promoted(ic)) list.Add(ic);
                return list;
            }
        }
    }
}
