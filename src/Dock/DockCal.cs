using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SkiaSharp;

namespace Deskmate
{
    partial class Island
    {
        // Notifications and calendar card (Win+N)
        sealed class CalendarSheet : GlassSheet
        {
            readonly Timer refresh = new Timer { Interval = 1000 };
            int month, rows, first;
            string pressedId;
            DateTime? _selectedDay;
            [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
            public DateTime? selectedDay { get { return _selectedDay; } set { _selectedDay = value; } }
            [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
            public DateTime? SelectedDay { get { return _selectedDay; } set { _selectedDay = value; } }
            float notifH, EventAreaH;

            const float Pad = 20, RowH = 58, Cell = 44, CellH = 38, Foot = 52, MaxRows = 4;
            static readonly string[] DayNums = {
                "", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10",
                "11", "12", "13", "14", "15", "16", "17", "18", "19", "20",
                "21", "22", "23", "24", "25", "26", "27", "28", "29", "30", "31"
            };
            static readonly string[] NotifHitIds = InitHitIds("n", 64);
            static readonly string[] NotifDelIds = InitHitIds("x", 64);
            static string[] InitHitIds(string prefix, int count)
            {
                var arr = new string[count];
                for (int i = 0; i < count; i++) arr[i] = prefix + i;
                return arr;
            }
            static string NotifId(int index) { return (uint)index < (uint)NotifHitIds.Length ? NotifHitIds[index] : "n" + index; }
            static string DelId(int index) { return (uint)index < (uint)NotifDelIds.Length ? NotifDelIds[index] : "x" + index; }

            DateTime cachedToday;
            int cachedMonthKey = int.MinValue;
            bool cachedEn;
            string cachedTodayText, cachedMonthText;
            readonly string[] cachedDow = new string[7];
            readonly string[] cachedDayIds = new string[42];

            protected override bool KeepAlive { get { return true; } }

            public CalendarSheet(Island isle, DockWindow dock) : base(isle, dock, "cal", "Deskmate Calendar")
            {
                W = 360;
                isle.ControlActs();
                refresh.Tick += delegate
                {
                    if (isle.otherNotifs.Count > 0 || DateTime.Today != cachedToday) RequestRender();
                };
            }

            public bool Pressed(string id) { return Down(id); }
            public new bool Down(string id) { return (pressedId == id || pressId == id) && hotId == id; }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) pressedId = HitAt(e.Location);
                base.OnMouseDown(e);
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                pressedId = null;
                base.OnMouseUp(e);
            }
            protected override void OnMouseLeave(EventArgs e)
            {
                pressedId = null;
                base.OnMouseLeave(e);
            }

            protected override void Opening(Rectangle mon, int barTop)
            {
                month = 0;
                _selectedDay = null;
                pressedId = null;
                first = 0;
                ghosts.Clear();
                shifts.Clear();
                cheered = false;
                cheerT0 = clearBtnT0 = -10;
                ReleaseAnimBuffers();
                isle.otherUnread = 0;
                var list = isle.otherNotifs;
                rows = isle.NotifOn ? (int)Math.Min(MaxRows, Math.Max(1, list.Count)) : 0;
                notifH = isle.NotifOn ? 46 + (list.Count == 0 ? 44 : rows * RowH) + 8 : 0;
                EventAreaH = ((isle.classes != null && isle.classes.Count > 0) || isle.GoogleCalendarConnected) ? 96f : 0f;
                H = notifH + 76 + 24 + 6 * CellH + 12 + EventAreaH + Foot;
                refresh.Start();
            }

            protected override void Parking()
            {
                refresh.Stop();
                month = 0;
                _selectedDay = null;
                pressedId = null;
                first = 0;
                ghosts.Clear();
                shifts.Clear();
                cheered = false;
                cheerT0 = clearBtnT0 = -10;
                ReleaseAnimBuffers();
            }

            protected override void Teardown()
            {
                refresh.Stop();
                refresh.Dispose();
                ReleaseAnimBuffers();
                DisposeSkiaTools();
            }

            protected override void OnCanvasFreed()
            {
                bandValid = false;
                ReleaseAnimBuffers();
            }

            protected override void Backdrop(RectangleF r) { Shelf(r, Foot); }

            protected override void Draw()
            {
                if (isle.NotifOn) DrawNotifs();
                DrawMonth(notifH);
                if (EventAreaH > 0) DrawDayEvents(notifH + 76 + 24 + 6 * CellH + 8);
                DrawFoot();
            }

            internal List<ClassSlot> EventsForDay(DateTime day)
            {
                var list = new List<ClassSlot>();
                if (isle.classes == null) return list;
                DateTime d = day.Date;
                DateTime next = d.AddDays(1);
                for (int i = 0; i < isle.classes.Count; i++)
                {
                    var c = isle.classes[i];
                    if (c == null) continue;
                    bool match = c.AllDay
                        ? (c.Start.Date <= d && c.End.Date > d)
                        : (c.Start < next && (c.End > c.Start ? c.End > d : c.Start.Date == d));
                    if (match) list.Add(c);
                }
                return list;
            }

            bool DayEventFlags(DateTime day, out bool hasHoliday)
            {
                hasHoliday = false;
                if (isle.classes == null || isle.classes.Count == 0) return false;
                bool any = false;
                DateTime d = day.Date;
                DateTime next = d.AddDays(1);
                for (int i = 0; i < isle.classes.Count; i++)
                {
                    var c = isle.classes[i];
                    if (c == null) continue;
                    bool match = c.AllDay
                        ? (c.Start.Date <= d && c.End.Date > d)
                        : (c.Start < next && (c.End > c.Start ? c.End > d : c.Start.Date == d));
                    if (!match) continue;
                    any = true;
                    if (c.Source == "holiday" || c.Kind == "libur") { hasHoliday = true; return true; }
                }
                return any;
            }

            // Clearing motion: rows glide out cleanly, remaining rows close the gap, a crisp check confirms all-clear
            sealed class Ghost { public NotifItem Item; public float Y; public double T0; public bool Lit; public int Slot = -1; }
            sealed class Shift { public float From; public double T0; }
            readonly List<Ghost> ghosts = new List<Ghost>();
            readonly Dictionary<uint, Shift> shifts = new Dictionary<uint, Shift>();
            readonly Dictionary<uint, int> shiftSlots = new Dictionary<uint, int>();
            readonly System.Diagnostics.Stopwatch fx = System.Diagnostics.Stopwatch.StartNew();
            double cheerT0 = -10, clearBtnT0 = -10;
            bool cheered, wasNotifAnim;
            const float FlySecs = 0.20f, ShiftSecs = 0.20f, CheerSecs = 0.36f, BtnSecs = 0.14f, Stagger = 0.025f;

            // Reusable native band cache + pre-baked row atlas for sub-millisecond clear animation frames
            sealed class NativeBand : IDisposable
            {
                public IntPtr Bits;
                public int Stride, Rows, Capacity;

                public unsafe void Capture(IntPtr src, int stride, int rows)
                {
                    int bytes = stride * rows;
                    if (bytes <= 0 || src == IntPtr.Zero) return;
                    if (bytes > Capacity || Bits == IntPtr.Zero)
                    {
                        Free();
                        Bits = (IntPtr)NativeMemory.Alloc((nuint)bytes);
                        Capacity = bytes;
                    }
                    Stride = stride;
                    Rows = rows;
                    Buffer.MemoryCopy((void*)src, (void*)Bits, bytes, bytes);
                }

                public unsafe void Restore(IntPtr dst, int dstStride, int dstHeight)
                {
                    if (Bits == IntPtr.Zero || dst == IntPtr.Zero || Stride != dstStride || Rows <= 0 || Rows > dstHeight) return;
                    int bytes = Stride * Rows;
                    Buffer.MemoryCopy((void*)Bits, (void*)dst, bytes, bytes);
                }

                unsafe void Free()
                {
                    if (Bits != IntPtr.Zero) { NativeMemory.Free((void*)Bits); Bits = IntPtr.Zero; }
                    Stride = Rows = Capacity = 0;
                }

                public void Dispose() { Free(); GC.SuppressFinalize(this); }
                ~NativeBand() { Free(); }
            }

            sealed class RowAtlas : IDisposable
            {
                public IntPtr Bits;
                public Bitmap Bmp;
                public Graphics G;
                public Painter P;
                public int W, H, SlotW, SlotH, UsedH;
                public float Scale;

                public unsafe bool Prepare(int slotW, int slotH, int slots, float sc)
                {
                    int needW = Math.Max(4, slotW);
                    int needH = Math.Max(4, slotH * Math.Max(1, slots));
                    if (Bits == IntPtr.Zero || W < needW || H < needH)
                    {
                        Dispose();
                        W = needW;
                        H = needH;
                        int stride = W * 4;
                        Bits = (IntPtr)NativeMemory.AllocZeroed((nuint)(stride * H));
                        Bmp = new Bitmap(W, H, stride, PixelFormat.Format32bppPArgb, Bits);
                        G = Graphics.FromImage(Bmp);
                        G.SmoothingMode = SmoothingMode.AntiAlias;
                        G.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        G.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        G.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        P = new Painter { G = G };
                    }
                    else
                    {
                        G.Flush(FlushIntention.Sync);
                        NativeMemory.Clear((void*)Bits, (nuint)(W * 4 * needH));
                    }
                    SlotW = needW;
                    SlotH = slotH;
                    UsedH = needH;
                    Scale = sc;
                    return true;
                }

                public void Dispose()
                {
                    if (P != null) { P.Dispose(); P = null; }
                    if (G != null) { G.Dispose(); G = null; }
                    if (Bmp != null) { Bmp.Dispose(); Bmp = null; }
                    FreeBits();
                    W = H = SlotW = SlotH = UsedH = 0;
                    GC.SuppressFinalize(this);
                }

                unsafe void FreeBits()
                {
                    if (Bits != IntPtr.Zero) { NativeMemory.Free((void*)Bits); Bits = IntPtr.Zero; }
                }

                ~RowAtlas() { FreeBits(); }
            }

            NativeBand baseBand;
            RowAtlas rowAtlas;
            bool bandValid, deferOverlay;
            int bandNotifCount, bandMonth, clearBtnSlot = -1;
            RectangleF clearBtnRect;
            string bandHotId, bandPressId;
            DateTime? bandSelectedDay;
            bool bandQuiet;
            SKPaint skImgPaint, skFillPaint, skStrokePaint;
            SKFont skCheerFont;

            void ReleaseAnimBuffers()
            {
                bandValid = false;
                deferOverlay = false;
                clearBtnSlot = -1;
                shiftSlots.Clear();
                if (baseBand != null) { baseBand.Dispose(); baseBand = null; }
                if (rowAtlas != null) { rowAtlas.Dispose(); rowAtlas = null; }
            }

            void DisposeSkiaTools()
            {
                if (skImgPaint != null) { skImgPaint.Dispose(); skImgPaint = null; }
                if (skFillPaint != null) { skFillPaint.Dispose(); skFillPaint = null; }
                if (skStrokePaint != null) { skStrokePaint.Dispose(); skStrokePaint = null; }
                if (skCheerFont != null) { skCheerFont.Dispose(); skCheerFont = null; }
            }

            void EnsureSkiaTools()
            {
                if (skImgPaint == null) skImgPaint = new SKPaint { IsAntialias = true };
                if (skFillPaint == null) skFillPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
                if (skStrokePaint == null) skStrokePaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
                if (skCheerFont == null) skCheerFont = new SKFont(SkiaKit.InterTypeface(medium: true), 12f) { Subpixel = true, Edging = SKFontEdging.Antialias };
            }

            double Now { get { return fx.Elapsed.TotalSeconds; } }
            static float Dur(float secs) { return Math.Max(0.05f, Anim.Response(secs)); }
            float FlyDuration() { return Anim.JuiceScale <= 0f || Ink.HighContrast ? Dur(0.14f) : Dur(FlySecs); }
            float ShiftDuration() { return Dur(ShiftSecs); }
            float CheerDuration() { return Anim.JuiceScale <= 0f || Ink.HighContrast ? Dur(0.20f) : Dur(CheerSecs); }
            float BtnDuration() { return Dur(BtnSecs); }

            bool HasActiveNotifAnim(double now)
            {
                return ghosts.Count > 0 || shifts.Count > 0 ||
                    (cheered && now - cheerT0 < CheerDuration()) ||
                    (now - clearBtnT0 < BtnDuration());
            }

            float ShiftOf(uint id, double now)
            {
                Shift s;
                if (!shifts.TryGetValue(id, out s)) return 0;
                float t = (float)((now - s.T0) / ShiftDuration());
                return s.From * (1 - Ease.OutCubic(t));
            }

            protected override bool Animating(float dt)
            {
                double now = Now;
                float fly = FlyDuration();
                float shift = ShiftDuration();
                ghosts.RemoveAll(gh => now - gh.T0 >= fly);
                List<uint> done = null;
                foreach (var kv in shifts)
                    if (now - kv.Value.T0 >= shift) { if (done == null) done = new List<uint>(); done.Add(kv.Key); }
                if (done != null) foreach (var k in done) shifts.Remove(k);
                bool running = HasActiveNotifAnim(now);
                if (wasNotifAnim && !running)
                {
                    wasNotifAnim = false;
                    // Drop cached band so the final resting frame paints crisp with live hit boxes
                    ReleaseAnimBuffers();
                }
                else if (running)
                {
                    wasNotifAnim = true;
                }
                return running;
            }

            void BakeNotifAtlas(bool includeClearBtn)
            {
                if (scale <= 0f) return;
                var list = isle.otherNotifs;
                int shiftCount = shifts.Count > 0 ? Math.Min(rows, Math.Max(0, list.Count - first)) : 0;
                int totalSlots = ghosts.Count + shiftCount + (includeClearBtn ? 1 : 0);
                clearBtnSlot = -1;
                shiftSlots.Clear();
                if (totalSlots <= 0) return;

                float rowW = W - Pad * 2 + 16;
                float rowH = RowH - 4;
                int slotW = (int)Math.Ceiling(rowW * scale) + 2;
                int slotH = (int)Math.Ceiling(rowH * scale) + 2;
                if (rowAtlas == null) rowAtlas = new RowAtlas();
                rowAtlas.Prepare(slotW, slotH, totalSlots, scale);

                var ap = rowAtlas.P;
                var ag = rowAtlas.G;
                ap.T = dock.Glass ? Ink.Base.OnGlass() : Ink.Base;
                ap.Shadow = dock.Glass && isle != null && GlassRecipe.NeedsShadow(isle.Kind);
                ap.HalfPx = 0.5f / scale;
                ap.Alpha = 1f;

                using (new Ink.LayoutText(true))
                {
                    int slot = 0;
                    for (int i = 0; i < ghosts.Count; i++)
                    {
                        var gh = ghosts[i];
                        gh.Slot = slot;
                        ag.ResetTransform();
                        ag.TranslateTransform(1f, slot * slotH + 1f);
                        ag.ScaleTransform(scale, scale);
                        var local = new RectangleF(0, 0, rowW, rowH);
                        ap.Alpha = 1f;
                        ap.FillRound(local, 14, ap.T.Fill);
                        DrawRowFace(ap, gh.Item, local, !gh.Lit);
                        slot++;
                    }

                    for (int i = 0; i < shiftCount; i++)
                    {
                        int idx = first + i;
                        var item = list[idx];
                        shiftSlots[item.Id] = slot;
                        ag.ResetTransform();
                        ag.TranslateTransform(1f, slot * slotH + 1f);
                        ag.ScaleTransform(scale, scale);
                        var local = new RectangleF(0, 0, rowW, rowH);
                        ap.Alpha = 1f;
                        DrawRowFace(ap, item, local, true);
                        slot++;
                    }

                    if (includeClearBtn)
                    {
                        var f = Ink.Small(12f);
                        string label = Lang.T("Hapus semua");
                        float bw = ap.Measure(label, f) + 24;
                        clearBtnRect = new RectangleF(W - Pad - bw, 13, bw, 26);
                        clearBtnSlot = slot;
                        ag.ResetTransform();
                        ag.TranslateTransform(1f, slot * slotH + 1f);
                        ag.ScaleTransform(scale, scale);
                        var b = new RectangleF(0, 0, bw, 26);
                        ap.Alpha = 1f;
                        ap.FillRound(b, 8, ap.T.Fill);
                        ap.TextCenter(label, f, ap.T.Text, bw / 2, 13);
                    }
                }

                ag.Flush(FlushIntention.Sync);
            }

            void ClearAllFx()
            {
                var list = isle.otherNotifs;
                double now = Now;
                cheered = true;
                shifts.Clear();
                shiftSlots.Clear();
                bandValid = false;
                if (Anim.Reduced)
                {
                    ghosts.Clear();
                    ReleaseAnimBuffers();
                    cheerT0 = now - CheerDuration();
                    return;
                }
                ghosts.Clear();
                int shown = Math.Min(rows, Math.Max(0, list.Count - first));
                float stagger = Anim.JuiceScale <= 0f || Ink.HighContrast ? 0f : Dur(Stagger);
                for (int i = 0; i < shown; i++)
                {
                    int k = first + i;
                    ghosts.Add(new Ghost { Item = list[k], Y = 46 + i * RowH, T0 = now + i * stagger, Lit = hotId == "n" + k || hotId == "x" + k });
                }
                clearBtnT0 = now;
                cheerT0 = now + Math.Max(0, shown - 1) * stagger + FlyDuration() * 0.35f;
                first = 0;
                EnsureSkiaTools();
                BakeNotifAtlas(true);
                wasNotifAnim = true;
                Animate();
            }

            void RemoveOneFx(int x)
            {
                var list = isle.otherNotifs;
                var item = list[x];
                int oldFirst = first;
                isle.RemoveNotifs(new List<NotifItem> { item });
                bandValid = false;
                if (Anim.Reduced)
                {
                    if (list.Count == 0) { cheered = true; cheerT0 = Now - CheerDuration(); }
                    return;
                }
                double now = Now;
                ghosts.Add(new Ghost { Item = item, Y = 46 + (x - oldFirst) * RowH, T0 = now, Lit = true });
                int newFirst = Math.Max(0, Math.Min(oldFirst, list.Count - rows));
                first = newFirst;
                // Everyone below (or above, when the window slid back) closes the gap right away
                for (int j = 0; j < list.Count; j++)
                {
                    int was = j < x ? j : j + 1;
                    float delta = ((was - oldFirst) - (j - newFirst)) * RowH;
                    if (delta == 0) continue;
                    uint id = list[j].Id;
                    shifts[id] = new Shift { From = ShiftOf(id, now) + delta, T0 = now };
                }
                bool clearedLast = list.Count == 0;
                if (clearedLast) { cheered = true; cheerT0 = now + FlyDuration() * 0.35f; clearBtnT0 = now; }
                BakeNotifAtlas(clearedLast);
                wasNotifAnim = true;
                Animate();
            }

            protected override bool CanCompositeOwnMotion()
            {
                if (!bandValid || baseBand == null || CanvasBits == IntPtr.Zero || !isle.NotifOn) return false;
                if (bandNotifCount != isle.otherNotifs.Count || bandHotId != hotId || bandPressId != pressId ||
                    bandMonth != month || bandSelectedDay != _selectedDay || bandQuiet != isle.QuietSwitch)
                    return false;
                return HasActiveNotifAnim(Now);
            }

            protected override bool CompositeOwnMotion()
            {
                if (!CanCompositeOwnMotion()) return false;
                int stride = CanvasFullWidth * 4;
                baseBand.Restore(CanvasBits, stride, CanvasFullHeight);
                CompositeNotifOverlay(Now);
                return true;
            }

            protected override void OnFullFrameDrawn()
            {
                if (!deferOverlay) return;
                deferOverlay = false;
                int stride = CanvasFullWidth * 4;
                int rowsPx = Math.Min(CanvasFullHeight, CanvasPad + (int)Math.Ceiling(notifH * scale) + 2);
                if (stride <= 0 || rowsPx <= 0 || CanvasBits == IntPtr.Zero) return;
                g.Flush(FlushIntention.Sync);
                if (baseBand == null) baseBand = new NativeBand();
                baseBand.Capture(CanvasBits, stride, rowsPx);
                bandNotifCount = isle.otherNotifs.Count;
                bandHotId = hotId;
                bandPressId = pressId;
                bandMonth = month;
                bandSelectedDay = _selectedDay;
                bandQuiet = isle.QuietSwitch;
                bandValid = true;
                CompositeNotifOverlay(Now);
            }

            void CompositeNotifOverlay(double now)
            {
                if (CanvasBits == IntPtr.Zero || CanvasFullWidth <= 0 || CanvasFullHeight <= 0) return;
                EnsureSkiaTools();
                var dstInfo = new SKImageInfo(CanvasFullWidth, CanvasFullHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
                using (var surface = SKSurface.Create(dstInfo, CanvasBits, CanvasFullWidth * 4))
                {
                    if (surface == null) return;
                    var c = surface.Canvas;
                    c.Save();
                    c.Translate(CanvasPad, CanvasPad);
                    c.Scale(scale, scale);

                    SKImage atlasImg = null;
                    SKPixmap atlasPix = null;
                    if (rowAtlas != null && rowAtlas.Bits != IntPtr.Zero && rowAtlas.UsedH > 0)
                    {
                        var srcInfo = new SKImageInfo(rowAtlas.W, rowAtlas.UsedH, SKColorType.Bgra8888, SKAlphaType.Premul);
                        atlasPix = new SKPixmap(srcInfo, rowAtlas.Bits, rowAtlas.W * 4);
                        atlasImg = SKImage.FromPixels(atlasPix, null);
                    }
                    try
                    {
                        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);

                        // Fading "Hapus semua" button
                        if (isle.otherNotifs.Count == 0 && clearBtnSlot >= 0 && atlasImg != null)
                        {
                            float btnDur = BtnDuration();
                            float bt = (float)((now - clearBtnT0) / btnDur);
                            if (bt >= 0f && bt < 1f)
                            {
                                float a = 1f - Ease.OutCubic(bt);
                                float s = 0.90f + 0.10f * a;
                                float bw = clearBtnRect.Width, bh = clearBtnRect.Height;
                                float cx = clearBtnRect.X + bw * 0.5f, cy = clearBtnRect.Y + bh * 0.5f;
                                var srcR = new SKRect(1f, clearBtnSlot * rowAtlas.SlotH + 1f, 1f + bw * scale, clearBtnSlot * rowAtlas.SlotH + 1f + bh * scale);
                                var dstR = new SKRect(cx - bw * s * 0.5f, cy - bh * s * 0.5f, cx + bw * s * 0.5f, cy + bh * s * 0.5f);
                                skImgPaint.Color = new SKColor(255, 255, 255, (byte)Math.Max(0, Math.Min(255, (int)Math.Round(a * 255f))));
                                c.DrawImage(atlasImg, srcR, dstR, sampling, skImgPaint);
                            }
                        }

                        var clipArea = new SKRect(1.5f, 44f, W - 1.5f, Math.Max(44f, notifH - 4f));
                        c.Save();
                        c.ClipRect(clipArea);

                        // Shifting remaining rows (RemoveOneFx)
                        if (shifts.Count > 0 && atlasImg != null && isle.otherNotifs.Count > 0)
                        {
                            var list = isle.otherNotifs;
                            float rowW = W - Pad * 2 + 16, rowH = RowH - 4;
                            skImgPaint.Color = SKColors.White;
                            for (int i = 0; i < rows && first + i < list.Count; i++)
                            {
                                var item = list[first + i];
                                int slot;
                                if (!shiftSlots.TryGetValue(item.Id, out slot)) continue;
                                float y = 46 + i * RowH + ShiftOf(item.Id, now);
                                var srcR = new SKRect(1f, slot * rowAtlas.SlotH + 1f, 1f + rowW * scale, slot * rowAtlas.SlotH + 1f + rowH * scale);
                                var dstR = new SKRect(Pad - 8, y, Pad - 8 + rowW, y + rowH);
                                c.DrawImage(atlasImg, srcR, dstR, sampling, skImgPaint);
                            }
                        }

                        // Gliding departing ghosts
                        if (ghosts.Count > 0 && atlasImg != null)
                        {
                            float fly = FlyDuration();
                            float rowW = W - Pad * 2 + 16, rowH = RowH - 4;
                            bool calmFx = Anim.JuiceScale <= 0f || Ink.HighContrast;
                            for (int i = 0; i < ghosts.Count; i++)
                            {
                                var gh = ghosts[i];
                                if (gh.Slot < 0) continue;
                                float t = (float)((now - gh.T0) / fly);
                                if (t >= 1f) continue;
                                t = Math.Max(0f, t);
                                float e = Ease.OutCubic(t);
                                float dx = calmFx ? e * 18f : e * (W * 0.42f);
                                float s = calmFx ? 1f : 1f - 0.03f * e;
                                float fade = (1f - e) * (1f - 0.25f * e);
                                if (fade <= 0.005f) continue;
                                float cx = (Pad - 8) + rowW * 0.5f + dx;
                                float cy = gh.Y + rowH * 0.5f;
                                var srcR = new SKRect(1f, gh.Slot * rowAtlas.SlotH + 1f, 1f + rowW * scale, gh.Slot * rowAtlas.SlotH + 1f + rowH * scale);
                                var dstR = new SKRect(cx - rowW * s * 0.5f, cy - rowH * s * 0.5f, cx + rowW * s * 0.5f, cy + rowH * s * 0.5f);
                                skImgPaint.Color = new SKColor(255, 255, 255, (byte)Math.Max(0, Math.Min(255, (int)Math.Round(fade * 255f))));
                                c.DrawImage(atlasImg, srcR, dstR, sampling, skImgPaint);
                            }
                        }

                        c.Restore();

                        // All-clear check confirmation
                        if (isle.otherNotifs.Count == 0 && cheered)
                            DrawCheerOnCanvas(c, now, 1f);
                    }
                    finally
                    {
                        if (atlasImg != null) atlasImg.Dispose();
                        if (atlasPix != null) atlasPix.Dispose();
                    }

                    c.Restore();
                }
            }

            static void DrawLogo(Painter pt, Image img, RectangleF r)
            {
                pt.DrawImageAlpha(img, r);
            }

            void DrawRowFace(NotifItem item, RectangleF row, bool showTime)
            {
                DrawRowFace(p, item, row, showTime);
            }

            void DrawRowFace(Painter pt, NotifItem item, RectangleF row, bool showTime)
            {
                float cy = row.Y + row.Height / 2;
                var logo = new RectangleF(row.X + 10, cy - 16, 32, 32);
                if (item.Logo != null) DrawLogo(pt, item.Logo, logo);
                else
                {
                    pt.FillRound(logo, 9, pt.T.FillHover);
                    char ch = item.AppName.Length > 0 ? char.ToUpperInvariant(item.AppName[0]) : '?';
                    pt.TextCenter(Ink.Str(ch), Ink.Semi(13f), pt.T.Text, logo.X + 16, cy);
                }
                float tx = row.X + 52;
                pt.NotifText(isle.NotifTitle(item), Ink.Semi(12.5f), pt.T.Text, tx, cy - 9, row.Right - tx - 74, StringAlignment.Near);
                pt.NotifText(isle.NotifBody(item), Ink.Text(11.5f), pt.T.Sub, tx, cy + 9, row.Right - tx - 40, StringAlignment.Near);
                if (showTime) pt.TextRight(Fmt.Ago(item.Time), Ink.Small(11f), pt.T.Sub, row.Right - 12, cy - 9);
            }

            void DrawClearButton(float a, bool live)
            {
                var f = Ink.Small(12f);
                string label = Lang.T("Hapus semua");
                float w = p.Measure(label, f) + 24;
                var b = new RectangleF(W - Pad - w, 13, w, 26);
                float keep = p.Alpha;
                var st = g.Save();
                if (live) Hit(b, "clear");
                else
                {
                    float s = 0.90f + 0.10f * a;
                    g.TranslateTransform(b.X + w / 2, b.Y + 13);
                    g.ScaleTransform(s, s);
                    g.TranslateTransform(-(b.X + w / 2), -(b.Y + 13));
                    p.Alpha = keep * a;
                }
                bool down = live && Down("clear");
                if (down) b.Offset(0, 0.75f);
                p.FillRound(b, 8, down ? p.T.FillPressed : live && hotId == "clear" ? p.T.FillHover : p.T.Fill);
                p.TextCenter(label, f, p.T.Text, b.X + w / 2, b.Y + b.Height / 2);
                g.Restore(st);
                p.Alpha = keep;
            }

            // Fallback path when Draw() runs outside the cached-band fast path (e.g. during arrival pop or direct unit tests)
            void DrawGhost(Ghost gh, double now)
            {
                float t = (float)((now - gh.T0) / FlyDuration());
                if (t >= 1) return;
                t = Math.Max(0, t);
                float e = Ease.OutCubic(t);
                bool calmFx = Anim.JuiceScale <= 0f || Ink.HighContrast;
                var row = new RectangleF(Pad - 8, gh.Y, W - Pad * 2 + 16, RowH - 4);
                float dx = calmFx ? e * 18f : e * (W * 0.42f);
                float fade = (1f - e) * (1f - 0.25f * e);
                float keep = p.Alpha;
                row.Offset(dx, 0);
                p.Alpha = keep * fade;
                p.FillRound(row, 14, p.T.Fill);
                DrawRowFace(gh.Item, row, !gh.Lit);
                p.Alpha = keep;
            }

            static SKColor ToSk(Color c, float alpha)
            {
                byte a = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(c.A * alpha)));
                return new SKColor(c.R, c.G, c.B, a);
            }

            // All clear: crisp accent check + optional light ripple/sparks + label in one Skia pass
            void DrawCheerOnCanvas(SKCanvas c, double now, float baseAlpha)
            {
                float dur = CheerDuration();
                float t = (float)((now - cheerT0) / dur);
                if (t <= 0) return;
                t = Math.Min(1f, t);
                EnsureSkiaTools();

                string txt = Lang.T("Tidak ada notifikasi baru");
                float tw = skCheerFont.MeasureText(txt);
                const float R = 10.5f, Gap = 9f;
                float areaBottom = notifH - 8;
                float cy = 46 + (areaBottom - 46) / 2;
                float x0 = (W - (R * 2 + Gap + tw)) / 2, cx = x0 + R;
                bool rich = !Ink.HighContrast && Anim.JuiceScale > 0f;

                if (rich && t < 0.72f)
                {
                    float ru = Ease.Clamp01((t - 0.05f) / 0.55f);
                    if (ru > 0f && ru < 1f)
                    {
                        float rr = R + 13f * Ease.OutCubic(ru);
                        skStrokePaint.Color = ToSk(p.T.Accent, baseAlpha * (1f - ru) * 0.45f);
                        skStrokePaint.StrokeWidth = 1.4f * (1f - ru) + 0.4f;
                        c.DrawCircle(cx, cy, rr, skStrokePaint);
                    }
                    float su = Ease.Clamp01((t - 0.08f) / 0.50f);
                    if (su > 0f && su < 1f)
                    {
                        float sparkGain = Math.Min(1.25f, Anim.JuiceScale);
                        skFillPaint.Color = ToSk(p.T.Accent, baseAlpha * (1f - su * su) * 0.85f);
                        float easeSu = Ease.OutCubic(su);
                        for (int k = 0; k < 6; k++)
                        {
                            double ang = (k * 60 + 30) * Math.PI / 180;
                            float dist = R + 4f + (k % 2 == 0 ? 12f : 9f) * sparkGain * easeSu;
                            float sz = (k % 2 == 0 ? 1.8f : 1.3f) * (1f - su * 0.65f);
                            c.DrawCircle(cx + (float)Math.Cos(ang) * dist, cy + (float)Math.Sin(ang) * dist, sz, skFillPaint);
                        }
                    }
                }

                float pop = t >= 1f ? 1f : (rich ? Ease.OutBack(t / 0.45f) : Ease.OutCubic(t / 0.45f));
                if (pop > 0.01f)
                {
                    skFillPaint.Color = ToSk(p.T.Accent, baseAlpha);
                    c.DrawCircle(cx, cy, R * pop, skFillPaint);
                }

                float cu = t >= 1f ? 1f : Ease.OutCubic(Ease.Clamp01((t - 0.16f) / 0.40f));
                if (cu > 0f)
                {
                    var a = new SKPoint(cx - 4.4f, cy + 0.2f);
                    var b = new SKPoint(cx - 1.3f, cy + 3.2f);
                    var d = new SKPoint(cx + 4.6f, cy - 3.2f);
                    const float l1 = 0.34f;
                    skStrokePaint.Color = ToSk(p.T.OnAccent, baseAlpha);
                    skStrokePaint.StrokeWidth = 1.85f;
                    float u1 = Math.Min(1f, cu / l1);
                    c.DrawLine(a.X, a.Y, a.X + (b.X - a.X) * u1, a.Y + (b.Y - a.Y) * u1, skStrokePaint);
                    if (cu > l1)
                    {
                        float u2 = (cu - l1) / (1f - l1);
                        c.DrawLine(b.X, b.Y, b.X + (d.X - b.X) * u2, b.Y + (d.Y - b.Y) * u2, skStrokePaint);
                    }
                }

                float tu = t >= 1f ? 1f : Ease.OutCubic(Ease.Clamp01((t - 0.20f) / 0.48f));
                if (tu > 0f)
                {
                    float tx = x0 + R * 2 + Gap - (rich ? 5f * (1f - tu) : 0f);
                    var metrics = skCheerFont.Metrics;
                    float baseline = cy - (metrics.Ascent + metrics.Descent) * 0.5f;
                    if (p.Shadow && p.T.Sub.A > 60)
                    {
                        bool lightInk = p.T.Sub.R > 128;
                        byte sa = (byte)Math.Max(0, Math.Min(255, (int)((lightInk ? 165 : 140) * p.T.Sub.A / 255f * baseAlpha * tu)));
                        skFillPaint.Color = lightInk ? new SKColor(0, 0, 0, sa) : new SKColor(255, 255, 255, sa);
                        c.DrawText(txt, tx, baseline + 1f, SKTextAlign.Left, skCheerFont, skFillPaint);
                    }
                    skFillPaint.Color = ToSk(p.T.Sub, baseAlpha * tu);
                    c.DrawText(txt, tx, baseline, SKTextAlign.Left, skCheerFont, skFillPaint);
                }
            }

            void DrawCheer(double now)
            {
                float areaH = Math.Max(24f, notifH - 4 - 44);
                var bounds = new RectangleF(0, 44, W, areaH);
                float alpha = p.Alpha;
                SkiaKit.RenderLogical(g, bounds, (ctx, w, h) =>
                {
                    var c = (SKCanvas)ctx;
                    c.Save();
                    c.Translate(0, -44f);
                    DrawCheerOnCanvas(c, now, alpha);
                    c.Restore();
                });
            }

            void DrawNotifs()
            {
                if (isle.otherUnread > 0) isle.otherUnread = 0;
                var list = isle.otherNotifs;
                double now = Now;
                bool useFastOverlay = SheetSettled && CanvasBits != IntPtr.Zero && HasActiveNotifAnim(now);
                deferOverlay = useFastOverlay;
                Caption(Lang.T("Notifikasi"), Pad + 4, 26);
                if (list.Count > 0) { cheered = false; DrawClearButton(1, true); }
                else if (!useFastOverlay && now - clearBtnT0 < BtnDuration())
                    DrawClearButton(1 - Ease.OutCubic((float)((now - clearBtnT0) / BtnDuration())), false);
                var area = new RectangleF(0, 44, W, Math.Max(0, notifH - 4 - 44));
                if (!useFastOverlay && (ghosts.Count > 0 || list.Count == 0))
                {
                    var st = g.Save();
                    g.SetClip(area, CombineMode.Intersect);
                    foreach (var gh in ghosts) DrawGhost(gh, now);
                    g.Restore(st);
                }
                if (list.Count == 0)
                {
                    if (!useFastOverlay)
                    {
                        if (cheered) DrawCheer(now);
                        else p.Text(Lang.T("Tidak ada notifikasi baru"), Ink.Small(12f), p.T.Sub, Pad + 4, 68, W - Pad * 2, StringAlignment.Near);
                    }
                    return;
                }
                first = Math.Max(0, Math.Min(first, list.Count - rows));
                bool deferShiftedRows = useFastOverlay && shifts.Count > 0 && rowAtlas != null;
                var clip = g.Save();
                if (shifts.Count > 0 && !deferShiftedRows) g.SetClip(area, CombineMode.Intersect);
                for (int i = 0; i < rows && first + i < list.Count; i++)
                {
                    int idx = first + i;
                    var item = list[idx];
                    var row = new RectangleF(Pad - 8, 46 + i * RowH + ShiftOf(item.Id, now), W - Pad * 2 + 16, RowH - 4);
                    string id = NotifId(idx), del = DelId(idx);
                    bool hover = hotId == id || hotId == del;
                    Hit(row, id);
                    float cy = row.Y + row.Height / 2;
                    var x = new RectangleF(row.Right - 36, cy - 14, 28, 28);
                    if (hover) Hit(x, del);
                    if (deferShiftedRows) continue;
                    if (hover) p.FillRound(row, 14, pressId == id ? p.T.FillPressed : p.T.Fill);
                    DrawRowFace(item, row, !hover);
                    if (hover)
                    {
                        bool xdown = Down(del);
                        float xcy = x.Y + 14 + (xdown ? 0.75f : 0);
                        p.Circle(x.X + 14, xcy, 12, xdown ? p.T.FillPressed : hotId == del ? p.T.FillHover : p.T.Fill);
                        p.Cross(x.X + 14, xcy, 10, hotId == del ? p.T.Text : p.T.Sub);
                    }
                }
                g.Restore(clip);
                // More than fit: a thin scroll mark
                if (list.Count > rows)
                {
                    float track = rows * RowH - 8, thumb = Math.Max(20, track * rows / list.Count);
                    float y = 46 + (track - thumb) * first / Math.Max(1, list.Count - rows);
                    p.FillRound(new RectangleF(W - 7, y, 3, thumb), 1.5f, p.T.Line);
                }
                g.DrawLine(p.P(p.T.Line, 1f), Pad, notifH - 4, W - Pad, notifH - 4);
            }

            void DrawMonth(float top)
            {
                var ci = Fmt.Id;
                var today = DateTime.Today;
                var shown = new DateTime(today.Year, today.Month, 1).AddMonths(month);
                var dayOne = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
                bool langEn = Lang.English;
                if (cachedToday != today || cachedEn != langEn)
                {
                    cachedToday = today;
                    cachedTodayText = today.ToString("dddd, d MMMM", ci);
                    for (int c = 0; c < 7; c++)
                    {
                        var dow = (DayOfWeek)(((int)dayOne + c) % 7);
                        cachedDow[c] = ci.DateTimeFormat.GetShortestDayName(dow);
                    }
                }
                int monthKey = (shown.Year * 12 + shown.Month) * 8 + (int)dayOne;
                int lead = ((int)shown.DayOfWeek - (int)dayOne + 7) % 7;
                var day = shown.AddDays(-lead);
                if (cachedMonthKey != monthKey || cachedEn != langEn)
                {
                    cachedMonthKey = monthKey;
                    cachedEn = langEn;
                    cachedMonthText = shown.ToString("MMMM yyyy", ci);
                    var dIt = day;
                    for (int i = 0; i < 42; i++, dIt = dIt.AddDays(1))
                        cachedDayIds[i] = "d" + (dIt.Year * 10000 + dIt.Month * 100 + dIt.Day);
                }
                p.Text(cachedTodayText, Ink.Semi(15f), p.T.Text, Pad + 4, top + 24, W - Pad * 2, StringAlignment.Near);
                if (month != 0)
                {
                    string mText = cachedMonthText;
                    float mw = p.Measure(mText, Ink.Small(12.5f)) + 12;
                    var tb = new RectangleF(Pad, top + 42, mw, 24);
                    Hit(tb, "today");
                    bool tdown = Down("today");
                    if (tdown) tb.Offset(0, 0.75f);
                    if (hotId == "today") p.FillRound(tb, 6, tdown ? p.T.FillPressed : p.T.FillHover);
                    p.Text(mText, Ink.Small(12.5f), p.T.Accent, tb.X + 6, tb.Y + tb.Height / 2, mw, StringAlignment.Near);
                }
                else
                {
                    p.Text(cachedMonthText, Ink.Small(12.5f), p.T.Sub, Pad + 4, top + 54, 200, StringAlignment.Near);
                }
                Button(new RectangleF(W - Pad - 34, top + 38, 32, 32), "next", (char)0xE76C, Lang.T("Bulan berikutnya"));
                Button(new RectangleF(W - Pad - 70, top + 38, 32, 32), "prev", (char)0xE76B, Lang.T("Bulan sebelumnya"));
                float x0 = (W - 7 * Cell) / 2, y = top + 88;
                for (int c = 0; c < 7; c++)
                    p.TextCenter(cachedDow[c], Ink.Small(11f), p.T.Sub, x0 + c * Cell + Cell / 2, y);
                y += 16;
                int cellIdx = 0;
                for (int r = 0; r < 6; r++)
                    for (int c = 0; c < 7; c++, day = day.AddDays(1), cellIdx++)
                    {
                        float cx = x0 + c * Cell + Cell / 2, cy = y + r * CellH + CellH / 2;
                        bool inMonth = day.Month == shown.Month, isToday = day == today;
                        string did = cachedDayIds[cellIdx];
                        Hit(new RectangleF(cx - 16, cy - 16, 32, 32), did);
                        bool ddown = Down(did), dhot = hotId == did;
                        float dcy = ddown ? cy + 0.75f : cy;
                        if (isToday)
                        {
                            Color fill = ddown ? KitInk.Deepen(p.T.Accent, p.T.OnAccent, 0.22f) : dhot ? KitInk.Deepen(p.T.Accent, p.T.OnAccent, 0.1f) : p.T.Accent;
                            p.Circle(cx, dcy, 16, fill);
                        }
                        else if (ddown || dhot)
                        {
                            p.Circle(cx, dcy, 16, ddown ? p.T.FillPressed : p.T.FillHover);
                        }
                        else if (selectedDay.HasValue && day == selectedDay.Value)
                        {
                            g.DrawEllipse(p.P(p.T.Accent, 1.2f), cx - 16, dcy - 16, 32, 32);
                        }
                        p.TextCenter(DayNums[day.Day], isToday ? Ink.Semi(12.5f) : Ink.Small(12.5f),
                                     isToday ? p.T.OnAccent : inMonth ? p.T.Text : p.T.Sub, cx, dcy);
                        bool hasHoliday;
                        if (DayEventFlags(day, out hasHoliday))
                            p.Circle(cx, dcy + 11.5f, 1.75f, isToday ? p.T.OnAccent : (hasHoliday ? p.T.Negative : p.T.Accent));
                    }
            }

            void DrawDayEvents(float top)
            {
                g.DrawLine(p.P(p.T.Line, 1f), Pad, top, W - Pad, top);
                DateTime target = selectedDay ?? DateTime.Today;
                var dayEvents = EventsForDay(target);
                string countText = dayEvents.Count > 0 ? Lang.F("{0} acara", dayEvents.Count) : Lang.T("Tidak ada acara");
                string header = target.ToString("ddd, d MMM", Fmt.Id) + " · " + countText;
                float addReserve = 0;
                if (isle.GoogleCalendarConnected)
                {
                    string addLbl = Lang.T("+ Acara");
                    float addW = p.Measure(addLbl, Ink.Semi(11.5f)) + 20;
                    var addRect = new RectangleF(W - Pad - addW, top + 4, addW, 24);
                    Hit(addRect, "addEvent");
                    bool addDown = Down("addEvent");
                    if (addDown) addRect.Offset(0, 0.75f);
                    Color addFill = addDown ? KitInk.Deepen(p.T.Accent, p.T.OnAccent, 0.22f)
                                            : hotId == "addEvent" ? KitInk.Deepen(p.T.Accent, p.T.OnAccent, 0.1f)
                                            : p.T.Accent;
                    p.FillRound(addRect, 12, addFill);
                    p.TextCenter(addLbl, Ink.Semi(11.5f), p.T.OnAccent, addRect.X + addW / 2, addRect.Y + addRect.Height / 2);
                    addReserve = addW + 8;
                }
                p.Text(header, Ink.Semi(12f), p.T.Sub, Pad + 4, top + 16, W - Pad * 2 - addReserve, StringAlignment.Near);
                int maxShow = Math.Min(3, dayEvents.Count);
                for (int i = 0; i < maxShow; i++)
                {
                    var c = dayEvents[i];
                    var rowRect = new RectangleF(Pad - 4, top + 31 + i * 22, W - Pad * 2 + 8, 22);
                    float cy = rowRect.Y + rowRect.Height / 2;
                    string evId = "ev" + i;
                    bool isGoogle = c.Source == "google" && !string.IsNullOrEmpty(c.Id);
                    if (!string.IsNullOrEmpty(c.Url) || isGoogle)
                    {
                        Hit(rowRect, evId);
                        bool evDown = Down(evId);
                        if (!string.IsNullOrEmpty(c.Url) && (hotId == evId || evDown))
                            p.FillRound(rowRect, 6, evDown ? p.T.FillPressed : p.T.FillHover);
                    }
                    bool isHoliday = c.Source == "holiday" || c.Kind == "libur";
                    string timeStr = isHoliday ? Lang.T("Libur") : (c.AllDay ? Lang.T("Seharian") : Fmt.Hm(c.Start));
                    Color timeColor = c.Cancelled ? p.T.Faint : (isHoliday ? p.T.Negative : p.T.Accent);
                    p.Text(timeStr, Ink.Small(11f), timeColor, Pad + 4, cy, 52, StringAlignment.Near);
                    string roomPart = !string.IsNullOrEmpty(c.Room) ? " · " + c.Room : "";
                    string titleStr = (c.Title ?? "") + roomPart;
                    Color titleColor = c.Cancelled ? p.T.Faint : p.T.Text;
                    float titleX = Pad + 4 + 56;
                    p.Text(titleStr, Ink.Small(11.5f), titleColor, titleX, cy, W - Pad - titleX, StringAlignment.Near);
                }
            }

            void DrawFoot()
            {
                float cy = H - Foot / 2;
                bool quiet = isle.QuietSwitch;
                var f = Ink.Small(12f);
                string label = Lang.T("Senyap");
                var b = new RectangleF(Pad - 4, cy - 15, p.Measure(label, f) + 46, 30);
                Hit(b, "quiet");
                bool qdown = Down("quiet");
                if (qdown) b.Offset(0, 0.75f);
                Color qfill = quiet ? (qdown ? KitInk.Deepen(p.T.Accent, p.T.OnAccent, 0.22f) : hotId == "quiet" ? KitInk.Deepen(p.T.Accent, p.T.OnAccent, 0.1f) : p.T.Accent)
                                    : (qdown ? p.T.FillPressed : hotId == "quiet" ? p.T.FillHover : p.T.Fill);
                p.FillRound(b, 15, qfill);
                float bcy = b.Y + b.Height / 2;
                p.Icon(Ink.IcoQuiet, 13f, quiet ? p.T.OnAccent : p.T.Text, b.X + 17, bcy);
                p.Text(label, f, quiet ? p.T.OnAccent : p.T.Text, b.X + 32, bcy, b.Width - 36, StringAlignment.Near);
                Button(new RectangleF(W - Pad - 38, cy - 19, 38, 38), "gear", (char)0xE713, Lang.T("Tanggal dan waktu"));
            }

            static int IndexOf(string id, char tag)
            {
                int i;
                return id != null && id.Length > 1 && id[0] == tag && int.TryParse(id.Substring(1), out i) ? i : -1;
            }

            protected override void Wheel(string id, int delta)
            {
                if (IndexOf(id, 'n') >= 0 || IndexOf(id, 'x') >= 0) first -= Math.Sign(delta);
                else month -= Math.Sign(delta);
            }

            void ShowEventMenu(ClassSlot slot)
            {
                if (slot == null || string.IsNullOrEmpty(slot.Id)) return;
                var m = new ContextMenuStrip();
                m.Items.Add(new ToolStripMenuItem(slot.Title ?? "") { Enabled = false });
                m.Items.Add(new ToolStripSeparator());
                if (!string.IsNullOrEmpty(slot.Url))
                {
                    string evUrl = slot.Url;
                    m.Items.Add(Lang.T("Buka tautan"), null, delegate
                    {
                        Done();
                        Island.OpenUrl(evUrl);
                    });
                }
                var editSlot = slot;
                m.Items.Add(Lang.T("Edit acara…"), null, delegate
                {
                    Done();
                    isle.BeginInvoke(new Action(delegate { isle.OpenEditGoogleEvent(editSlot); }));
                });
                string eventId = slot.Id;
                string evTitle = slot.Title ?? "";
                m.Items.Add(Lang.T("Hapus acara"), null, delegate
                {
                    isle.DeleteGoogleEventAsync(eventId, evTitle);
                });
                ShowMenu(m);
            }

            protected override void Clicked(string id, MouseButtons button)
            {
                if (id != null && id.Length > 2 && id[0] == 'e' && id[1] == 'v')
                {
                    int ev;
                    if (int.TryParse(id.Substring(2), out ev))
                    {
                        var dayEvents = EventsForDay(selectedDay ?? DateTime.Today);
                        if (ev >= 0 && ev < dayEvents.Count)
                        {
                            var slot = dayEvents[ev];
                            bool isGoogle = slot.Source == "google" && !string.IsNullOrEmpty(slot.Id);
                            if (button == MouseButtons.Right)
                            {
                                if (isGoogle) ShowEventMenu(slot);
                                return;
                            }
                            if (button == MouseButtons.Left && !string.IsNullOrEmpty(slot.Url))
                            {
                                string evUrl = slot.Url;
                                Done();
                                Island.OpenUrl(evUrl);
                            }
                        }
                    }
                    return;
                }
                if (button != MouseButtons.Left) return;
                var list = isle.otherNotifs;
                int n = IndexOf(id, 'n'), x = IndexOf(id, 'x');
                if (n >= 0 && n < list.Count) { var item = list[n]; Done(); isle.OpenNotifApp(item); return; }
                if (x >= 0 && x < list.Count) { RemoveOneFx(x); return; }
                int d = IndexOf(id, 'd');
                if (d > 0)
                {
                    int dy = d / 10000, dm = (d / 100) % 100, dd = d % 100;
                    var clicked = new DateTime(dy, dm, dd);
                    selectedDay = clicked;
                    var currShown = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(month);
                    int mDiff = (clicked.Year - currShown.Year) * 12 + (clicked.Month - currShown.Month);
                    if (mDiff != 0) month += mDiff;
                    return;
                }
                switch (id)
                {
                    // Only what this panel lists; hidden or critical apps keep their toasts
                    case "clear": ClearAllFx(); isle.RemoveNotifs(new List<NotifItem>(list)); break;
                    case "prev": month--; break;
                    case "next": month++; break;
                    case "today": month = 0; break;
                    case "quiet": isle.actQuiet(); break;
                    case "gear": Open("ms-settings:dateandtime", null); Done(); break;
                    case "addEvent": { DateTime picked = selectedDay ?? DateTime.Today; Done(); isle.BeginInvoke(new Action(delegate { isle.OpenNewGoogleEvent(picked); })); break; }
                }
            }
        }
    }
}
