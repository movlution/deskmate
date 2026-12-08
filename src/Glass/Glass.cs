using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Deskmate
{
    // GPU-first glass and lightweight solid/translucent fallback for the island
    partial class Island
    {
        volatile bool inMotion, dormant;
        bool excluded, backdropInSurface;

        // clear, liquid, frost, calm, or solid; glass=0 means solid
        string MaterialName
        {
            get
            {
                string m = settings.Get("material", "");
                if (m == "clear" || m == "liquid" || m == "frost" || m == "calm" || m == "solid") return m;
                return settings.GetBool("glass", true) ? "liquid" : "solid";
            }
        }

        GlassKind Kind { get { return ShowInCapture ? GlassKind.Solid : GlassRecipe.FromName(MaterialName, true); } }

        bool GlassOn { get { return Kind != GlassKind.Solid; } }
        bool LiquidOn { get { return GlassOn && Kind == GlassKind.Liquid; } }
        bool ClearOn { get { return GlassOn && Kind == GlassKind.Clear; } }
        bool FrostOn { get { return GlassOn && Kind == GlassKind.Frost; } }
        bool CalmOn { get { return GlassOn && Kind == GlassKind.Calm; } }
        bool GpuGlassOn { get { return GlassOn && CompGlass.Available; } }

        // Island centre; shift is percent of free half-width
        volatile int shiftPct;
        int CenterX(Rectangle mon)
        {
            float free = Math.Max(0, mon.Width / 2f - (BaseHalf + Pad) * scale);
            return mon.Left + mon.Width / 2 + (int)Math.Round(shiftPct / 100f * free);
        }

        // Window left edge, clamped to monitor
        int WindowLeft(int pxW)
        {
            var mon = monitorPx;
            int left = CenterX(mon) - pxW / 2;
            return Math.Max(mon.Left, Math.Min(mon.Right - pxW, left));
        }

        void StartGlass() { ApplyGlass(); }

        void ApplyGlass()
        {
            bool gpu = GpuGlassOn;
            bool hide = PrompterOn || Sharing;
            if (hide != excluded)
            {
                if (Native.SetWindowDisplayAffinity(Handle, hide ? Native.WDA_EXCLUDEFROMCAPTURE : 0)) excluded = hide;
                else Log.Write("display affinity failed: " + Marshal.GetLastWin32Error());
            }
            if (!gpu && islandBackdrop != null) islandBackdrop.HideBackdrop();
            Kick();
        }

        DateTime prefetchUntilUtc;

        // Hover: warm tab data and grow canvas before the panel opens
        void PrefetchFrost()
        {
            WarmTabs();
            if (!GlassOn) return;
            prefetchUntilUtc = DateTime.UtcNow.AddSeconds(2);
            if (GrowCanvas()) Kick();
        }

        // Glass or solid; rim on every material
        void FillSurface(GraphicsPath path, RectangleF bounds, Tone tone, float tint, int pxW)
        {
            bool light = tone.Bg.R > 128;
            // No rim across the bubble's join
            bool joined = bridgeOn && bounds == shell;
            if (joined) bridgeOn = false;
            if (!GlassOn)
            {
                g.FillPath(p.B(tone.Bg), path);
                RimOutside(path, bounds, light, true, joined);
                return;
            }
            var st = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            bool baseTone = tone.Bg.R < 128 == Ink.Base.Bg.R < 128;
            if (GpuGlassOn)
            {
                var veil = baseTone ? Ink.Veil : tone.Bg;
                float veilA = !baseTone ? 0.85f : GlassRecipe.Overlay(Kind, current == View.Panel, false);
                if (baseTone && current == View.Panel) veilA = Math.Max(veilA, GlassRecipe.PanelScrim(Kind, Ink.Light, true));
                g.FillPath(p.B(Ink.A(veil, veilA)), path);
                if (baseTone && current == View.Panel && page == PageMusic && mediaInfo.Present && BackdropShown(DateTime.UtcNow))
                {
                    var wash = FadedWash(BackdropFor());
                    if (wash != null)
                    {
                        g.DrawImage(wash, Rectangle.Round(bounds), 0, 0, wash.Width, wash.Height, GraphicsUnit.Pixel);
                        backdropInSurface = true;
                    }
                }
                InnerLight(bounds, light);
                if (joined) g.SetClip(bridge, CombineMode.Exclude);
                int lineA = GlassRecipe.InnerLine(Kind, light);
                g.DrawPath(p.P(Color.FromArgb(lineA, 0, 0, 0), 3f), path);
                g.Restore(st);
                RimOutside(path, bounds, light, false, joined);
                return;
            }
            // Lightweight fallback when GPU composition is unavailable: tinted fill without CPU blur/readback
            var fbVeil = baseTone ? GlassRecipe.TintBase(Kind, Ink.Veil, Ink.Light) : tone.Bg;
            float fbAlpha = !baseTone ? 0.92f : Math.Max(0.84f, GlassRecipe.TintAlpha(Kind, Ink.Light, current == View.Panel, false) / 255f);
            g.FillPath(p.B(Ink.A(fbVeil, fbAlpha)), path);
            InnerLight(bounds, light);
            if (joined) g.SetClip(bridge, CombineMode.Exclude);
            int softLineA = GlassRecipe.InnerLine(Kind, light);
            g.DrawPath(p.P(Color.FromArgb(softLineA, 0, 0, 0), 3f), path);
            g.Restore(st);
            RimOutside(path, bounds, light, false, joined);
        }

        // Per-frame ColorMatrix draws were the slow path; fade the cover once per backdrop instead
        Bitmap fadedWash, fadedFrom;

        Bitmap FadedWash(Bitmap wash)
        {
            if (wash == null) return null;
            if (ReferenceEquals(wash, fadedFrom) && fadedWash != null) return fadedWash;
            var faded = SkiaKit.CreateFadedBitmap(wash, 0.28f);
            if (fadedWash != null) fadedWash.Dispose();
            fadedWash = faded;
            fadedFrom = wash;
            return faded;
        }

        void RimOutside(GraphicsPath path, RectangleF bounds, bool light, bool solid, bool joined)
        {
            if (!joined) { DrawRim(path, bounds, light, solid); return; }
            var st = g.Save();
            g.SetClip(bridge, CombineMode.Exclude);
            DrawRim(path, bounds, light, solid);
            g.Restore(st);
        }

        static int InnerLightAlpha(bool light, GlassKind kind) { return GlassRecipe.InnerLight(kind, light); }

        // Soft light over the top third
        void InnerLight(RectangleF b, bool light)
        {
            // Stops above the panel's first row
            float hl = Math.Min(b.Height * 0.35f, PanelTop - 8);
            Color topColor = Color.FromArgb((int)(InnerLightAlpha(light, Kind) * p.Alpha), 255, 255, 255);
            SkiaKit.DrawVerticalLight(g, b.X, b.Y, b.Width, hl, topColor);
        }

        // Rim: bright top, thin sides, lip
        void DrawRim(GraphicsPath path, RectangleF bounds, bool light, bool solid)
        {
            bool tactileSolid = solid && Ink.Tactile && !Ink.HighContrast;
            int top = GlassRecipe.RimTop(Kind, light), side = GlassRecipe.RimSide(Kind, light), lip = GlassRecipe.RimLip(Kind, light);
            float h = bounds.Height + 2f;
            float topPos = Math.Min(26f, bounds.Height * 0.4f) / h;
            SkiaKit.DrawGlassRim(g, path, bounds, solid, tactileSolid, KitInk.InkEdge,
                light ? Ink.Scrim(30) : Color.Empty, Rim(top), Rim(side), Rim(lip), topPos);
        }

        Color Rim(int alpha) { return Color.FromArgb(Math.Max(0, Math.Min(255, (int)(alpha * p.Alpha))), 255, 255, 255); }

        // Cached surface mask is valid only once shell dimensions settle; keep cheap GPU pills while morphing
        bool SurfaceSteady()
        {
            return flip < 0.001f && sw.Settled && sh.Settled && sr.Settled && topGap.Settled &&
                   (DateTime.UtcNow - switchedUtc).TotalSeconds > 0.5;
        }

        // DESKMATE_DUMP: frames, since glass skips screenshots
        CompGlass.CompBackdrop islandBackdrop;
        readonly CompGlass.PillSpec[] islandPills = new CompGlass.PillSpec[2];
        GraphicsPath cachedBackdropPath;
        string cachedBackdropKey = "";
        bool cachedBackdropDocked, cachedBackdropBridge;
        int cachedBackdropPlace;
        RectangleF cachedBackdropShell, cachedBackdropBubble;
        float cachedBackdropRad, cachedBackdropScale;

        void SyncIslandBackdrop(int frameX, int frameY, int pxW, int pxH, float rad, bool hasBridge)
        {
            if (!GpuGlassOn || !windowShown || dormant || current == View.Prompter || opacity.Value <= 0.01f)
            {
                if (islandBackdrop != null) islandBackdrop.HideBackdrop();
                return;
            }
            if (islandBackdrop == null) islandBackdrop = new CompGlass.CompBackdrop { PassInput = true };
            bool panel = current == View.Panel;
            var spec = CompGlass.Spec(Kind, panel, scale, Ease.Clamp01(opacity.Value));
            var bounds = new Rectangle(frameX, frameY, pxW, pxH);
            // Mask with the real shell path once the shape settles; keep cheap pills while it morphs.
            if (Docked || hasBridge || SurfaceSteady())
            {
                bool sameGeom = cachedBackdropPath != null
                    && cachedBackdropDocked == Docked
                    && cachedBackdropPlace == PlaceNow
                    && cachedBackdropBridge == hasBridge
                    && Math.Abs(cachedBackdropShell.X - shell.X) < 0.05f
                    && Math.Abs(cachedBackdropShell.Y - shell.Y) < 0.05f
                    && Math.Abs(cachedBackdropShell.Width - shell.Width) < 0.05f
                    && Math.Abs(cachedBackdropShell.Height - shell.Height) < 0.05f
                    && Math.Abs(cachedBackdropRad - rad) < 0.05f
                    && Math.Abs(cachedBackdropBubble.X - bubbleRect.X) < 0.05f
                    && Math.Abs(cachedBackdropBubble.Y - bubbleRect.Y) < 0.05f
                    && Math.Abs(cachedBackdropBubble.Width - bubbleRect.Width) < 0.05f
                    && Math.Abs(cachedBackdropBubble.Height - bubbleRect.Height) < 0.05f
                    && Math.Abs(cachedBackdropScale - scale) < 0.001f;
                if (!sameGeom)
                {
                    if (cachedBackdropPath != null) cachedBackdropPath.Dispose();
                    cachedBackdropPath = ShellPath(shell, rad);
                    cachedBackdropDocked = Docked;
                    cachedBackdropPlace = PlaceNow;
                    cachedBackdropBridge = hasBridge;
                    cachedBackdropShell = shell;
                    cachedBackdropBubble = bubbleRect;
                    cachedBackdropRad = rad;
                    cachedBackdropScale = scale;
                    cachedBackdropKey = string.Format("{0}|{1}|{2:F1},{3:F1},{4:F1},{5:F1}|{6:F1}|{7:F1},{8:F1},{9:F1},{10:F1}|{11}|{12:F2}",
                        Docked, PlaceNow, shell.X, shell.Y, shell.Width, shell.Height, rad,
                        bubbleRect.X, bubbleRect.Y, bubbleRect.Width, bubbleRect.Height, hasBridge, scale);
                }
                islandBackdrop.Sync(Handle, bounds, true, spec, null, 0, cachedBackdropPath, hasBridge ? bridge : null, scale, cachedBackdropKey);
                return;
            }
            int count = 1;
            islandPills[0] = new CompGlass.PillSpec(shell.X * scale, shell.Y * scale, shell.Width * scale, shell.Height * scale, rad * scale);
            if (!bubbleRect.IsEmpty)
            {
                islandPills[1] = new CompGlass.PillSpec(bubbleRect.X * scale, bubbleRect.Y * scale, bubbleRect.Width * scale, bubbleRect.Height * scale, bubbleRect.Height * 0.5f * scale);
                count = 2;
            }
            islandBackdrop.Sync(Handle, bounds, true, spec, islandPills, count, null, null, scale, "");
        }

        static readonly string dumpDir = Environment.GetEnvironmentVariable("DESKMATE_DUMP");
        DateTime nextDumpUtc;
        Rectangle dumpAt;
        int dumpBusy;

        // Outside frame timing; PNG encoding off-thread
        void DumpFrame()
        {
            if (dumpDir == null || dumpAt.Width <= 0 || DateTime.UtcNow < nextDumpUtc) return;
            if (Interlocked.CompareExchange(ref dumpBusy, 1, 0) != 0) return;
            nextDumpUtc = DateTime.UtcNow.AddMilliseconds(250);
            Bitmap bmp = null;
            try
            {
                var r = dumpAt;
                bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
                using (var dg = Graphics.FromImage(bmp))
                {
                    dg.CopyFromScreen(r.X, r.Y, 0, 0, r.Size);
                    dg.DrawImage(canvas, new Rectangle(0, 0, r.Width, r.Height), new Rectangle(0, 0, r.Width, r.Height), GraphicsUnit.Pixel);
                }
            }
            catch (Exception ex)
            {
                Log.Write("dump: " + ex.Message);
                if (bmp != null) bmp.Dispose();
                dumpBusy = 0;
                return;
            }
            string name = current == View.Panel ? "panel-" + PageNames[page] : current.ToString();
            var shot = bmp;
            // The island alone, alpha kept
            var raw = canvas.Clone(new Rectangle(0, 0, dumpAt.Width, dumpAt.Height), PixelFormat.Format32bppArgb);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Directory.CreateDirectory(dumpDir);
                    shot.Save(Path.Combine(dumpDir, "latest.png"), ImageFormat.Png);
                    shot.Save(Path.Combine(dumpDir, name + ".png"), ImageFormat.Png);
                    raw.Save(Path.Combine(dumpDir, "raw-" + name + ".png"), ImageFormat.Png);
                }
                catch (Exception ex) { Log.Write("dump: " + ex.Message); }
                finally { shot.Dispose(); raw.Dispose(); dumpBusy = 0; }
            });
        }
    }
}
