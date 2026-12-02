using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Deskmate
{
    partial class Island
    {
        sealed partial class DockWindow
        {
            readonly List<KeyValuePair<RectangleF, string>> hits = new List<KeyValuePair<RectangleF, string>>();
            readonly Dictionary<string, Action> acts = new Dictionary<string, Action>(), menus = new Dictionary<string, Action>();
            readonly Dictionary<string, Bitmap> restIcons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
            int restPx;
            readonly Spring labelShow = new Spring(0, 1, 1, 0.002f);
            string labelText = "";
            readonly CompGlass.PillSpec[] gpuBarPills = new CompGlass.PillSpec[1];
            readonly PointF[] deckPip = new PointF[4];
            int gpuBarCount;

            static RectangleF Inset(RectangleF r, float d) { return new RectangleF(r.X + d, r.Y + d, r.Width - d * 2, r.Height - d * 2); }
            static RectangleF Inset(RectangleF r, float dx, float dy) { return new RectangleF(r.X + dx, r.Y + dy, r.Width - dx * 2, r.Height - dy * 2); }

            void Render() { RenderFrame(captureSignature: true); }

            void RenderFrame(bool captureSignature)
            {
                if (!shown || closing) return;
                Place();
                if (g == null) return;
                if (captureSignature) drawnSig = Signature();
                hits.Clear();
                acts.Clear();
                menus.Clear();
                gpuBarCount = 0;
                p.T = Glass ? Ink.Base.OnGlass() : Ink.Base;
                GlassKind kind = isle != null ? isle.Kind : GlassKind.Frost;
                p.Shadow = Glass && (GlassRecipe.NeedsShadow(kind) || (kind != GlassKind.Liquid && p.T.Bg.R < 128));
                p.Alpha = 1;
                p.HalfPx = 0.5f / scale;
                g.ResetTransform();
                g.SetClip(new Rectangle(0, 0, cw, ch));
                g.Clear(Color.Transparent);
                g.ResetClip();
                g.ScaleTransform(scale, scale);
                Compose();
                bool atEdge = reveal.Value < 0.02f && reveal.Target == 0;
                if (atEdge) DrawSensor();
                else
                {
                    Hit(centerPill, "pill", null, null);
                    if (Full)
                    {
                        // Snap the top edge to the reserved pixel row so fractional DPI leaves no seam above the bar
                        float fullTop = (float)Math.Floor(barTop * scale) / scale;
                        DrawBar(new RectangleF(-1, fullTop, cw / scale + 2, Math.Max(BarH, ch / scale - fullTop) + 2), 0);
                    }
                    else DrawBar(centerPill, Radius);
                    Dividers();
                    DrawSpan(leftPill, true);
                    DrawSpan(rightPill, false);
                    DrawCenter();
                    DrawTop();
                }
                // Keep the transparent strip below a floating bar in the hover target.
                // Otherwise the bar rises, the pointer is no longer over an opaque
                // pixel, and auto-hide pulls it down while the pointer has not moved.
                if (!atEdge && HideMode != "never") DrawEdgeHit();
                Present();
            }

            void Present()
            {
                g.Flush(FlushIntention.Sync);
                var at = WindowOrigin();
                var dst = new Native.POINT(at.X, at.Y);
                var size = new Native.SIZE(cw, ch);
                var src = new Native.POINT(0, 0);
                var blend = new Native.BLENDFUNCTION { SourceConstantAlpha = 255, AlphaFormat = 1 };
                Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, memDC, ref src, 0, ref blend, Native.ULW_ALPHA);
                Bounds = new Rectangle(at.X, at.Y, cw, ch);
                SyncDockBackdrop(at.X, at.Y);
                if (isle != null) isle.PetFollow(this);
                if (dumpDir != null) DumpDock();
            }

            void SyncDockBackdrop(int winX, int winY)
            {
                if (!GpuGlass || !shown || closing || gpuBarCount == 0)
                {
                    if (dockBackdrop != null) dockBackdrop.HideBackdrop();
                    return;
                }
                if (dockBackdrop == null) dockBackdrop = new CompGlass.CompBackdrop { PassInput = true };
                GlassKind kind = isle != null ? isle.Kind : GlassKind.Frost;
                // Match the island's compact pill backdrop (Glass.cs SyncIslandBackdrop).
                var spec = CompGlass.Spec(kind, false, scale, 1f);
                dockBackdrop.Sync(Handle, new Rectangle(winX, winY, cw, ch), true, spec, gpuBarPills, gpuBarCount, null, null, scale, "");
            }

            // DESKMATE_DUMP: the dock skips screenshots too
            void DumpDock()
            {
                try
                {
                    Directory.CreateDirectory(dumpDir);
                    using (var copy = canvas.Clone(new Rectangle(0, 0, cw, ch), PixelFormat.Format32bppArgb)) copy.Save(Path.Combine(dumpDir, "dock.png"), ImageFormat.Png);
                }
                catch (Exception ex) { Log.Write("dock dump: " + ex.Message); }
            }

            // Hidden: a 2 px edge the pointer can still find
            void DrawSensor()
            {
                float h = 2 / scale;
                g.FillRectangle(p.B(Color.FromArgb(1, 0, 0, 0)), 0, ch / scale - h, cw / scale, h);
                Hit(new RectangleF(0, ch / scale - h, cw / scale, h), "sensor", null, null);
            }

            // Shown: the gap under the bar points at the desktop, but it is still
            // dock. A 1-alpha strip keeps it hit-testable without being visible.
            void DrawEdgeHit()
            {
                float h = EdgeHitH;
                g.FillRectangle(p.B(Color.FromArgb(1, 0, 0, 0)), 0, ch / scale - h, cw / scale, h);
                Hit(new RectangleF(0, ch / scale - h, cw / scale, h), "sensor", null, null);
            }

            void DrawBar(RectangleF r, float radius)
            {
                if (r.IsEmpty) return;
                using (var path = radius > 0 ? Ink.Round(r, radius) : Box(r))
                {
                    GlassKind kind = isle != null ? isle.Kind : GlassKind.Frost;
                    if (!Glass)
                    {
                        var solidState = g.Save();
                        g.SetClip(path, CombineMode.Intersect);
                        g.FillPath(p.B(Ink.A(Ink.Veil, 0.9f)), path);
                        Sheen(r, kind);
                        g.Restore(solidState);
                        if (Ink.Tactile && !Ink.HighContrast)
                        {
                            if (radius > 0)
                            {
                                var ir = RectangleF.Inflate(r, -0.75f, -0.75f);
                                p.StrokeRound(ir, Math.Max(1f, radius - 0.75f), KitInk.InkEdge, 1.5f);
                            }
                            else p.DrawLine(KitInk.InkEdge, 1.5f, r.X, r.Y + 0.75f, r.Right, r.Y + 0.75f);
                        }
                        if (!Ink.Tactile) SolidRimLight(r, path, kind);
                        return;
                    }

                    bool gpu = GpuGlass;
                    if (gpu)
                    {
                        gpuBarPills[0] = new CompGlass.PillSpec(r.X * scale, r.Y * scale, r.Width * scale, r.Height * scale, radius * scale);
                        gpuBarCount = 1;
                    }
                    bool light = Ink.Base.Bg.R > 128;
                    var st = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    // Per-pixel alpha keeps any non-zero veil clickable, so the lighter island veil stays hit-testable.
                    if (gpu)
                    {
                        g.FillPath(p.B(Ink.A(Ink.Veil, GlassRecipe.Overlay(kind, false, false))), path);
                    }
                    else
                    {
                        var fbVeil = GlassRecipe.TintBase(kind, Ink.Veil, Ink.Light);
                        float fbAlpha = Math.Max(0.84f, GlassRecipe.TintAlpha(kind, Ink.Light, false, false) / 255f);
                        g.FillPath(p.B(Ink.A(fbVeil, fbAlpha)), path);
                    }
                    int lightA = Math.Max(0, Math.Min(255, (int)(GlassRecipe.InnerLight(kind, light) * p.Alpha)));
                    SkiaKit.DrawVerticalLight(g, r.X, r.Y, r.Width, r.Height * 0.35f, Color.FromArgb(lightA, p.T.Highlight));
                    g.DrawPath(p.P(Ink.Scrim(GlassRecipe.InnerLine(kind, light)), 3f), path);
                    g.Restore(st);
                    RimLight(r, path, kind);
                }
            }

            // Island compact glass rim: bright top, thin sides, soft bottom lip.
            void RimLight(RectangleF r, GraphicsPath path, GlassKind kind)
            {
                bool light = Ink.Base.Bg.R > 128;
                int top = GlassRecipe.RimTop(kind, light), side = GlassRecipe.RimSide(kind, light), lip = GlassRecipe.RimLip(kind, light);
                float topPos = Math.Min(26f, r.Height * 0.4f) / (r.Height + 2f);
                SkiaKit.DrawGlassRim(g, path, r, false, false, KitInk.InkEdge,
                    light ? Ink.Scrim(30) : Color.Empty, RimColor(top), RimColor(side), RimColor(lip), topPos);
            }

            Color RimColor(int alpha)
            {
                return Color.FromArgb(Math.Max(0, Math.Min(255, (int)(alpha * p.Alpha))), p.T.Highlight);
            }

            // One specular line for the no-glass bar (Solid material or capture mode) when Tactile is off.
            void SolidRimLight(RectangleF r, GraphicsPath path, GlassKind kind)
            {
                SkiaKit.DrawLinearStrokePath(g, path,
                    new PointF(r.X, r.Y), new PointF(r.X, r.Y + Math.Max(1f, r.Height)),
                    new[] { Color.FromArgb(GlassRecipe.DockRimTop(kind, Ink.Light), p.T.Highlight), Color.FromArgb(GlassRecipe.DockRimBottom(kind, Ink.Light), p.T.Highlight) },
                    new[] { 0f, 1f }, 1f);
            }

            static GraphicsPath Box(RectangleF r)
            {
                var gp = new GraphicsPath();
                gp.AddRectangle(r);
                return gp;
            }

            // A single wash of light from above, spread over the whole height so it never ends in a visible line.
            // There is deliberately no glow tracking the pointer: that lobe was centred on the bar's waist with a
            // radius taller than the bar, so it painted a pale seam across the dock wherever the cursor sat. The
            // per-icon plate already marks the pointer, which is what a dock is supposed to do.
            void Sheen(RectangleF r, GlassKind kind)
            {
                SkiaKit.DrawLinearGradientRect(g, r,
                    new PointF(r.X, r.Y - 1f), new PointF(r.X, r.Bottom + 1f),
                    new[] { Color.FromArgb(GlassRecipe.Sheen(kind, Ink.Light), p.T.Highlight), Color.FromArgb(0, p.T.Highlight) });
            }

            void Hit(RectangleF r, string id, Action act, Action menu)
            {
                hits.Add(new KeyValuePair<RectangleF, string>(r, id));
                if (act != null) acts[id] = act;
                if (menu != null) menus[id] = menu;
            }

            void DrawCenter()
            {
                foreach (var s in slots)
                {
                    if (s.Show < 0.01f || s.Id == "gap") continue;
                    if (s.Sep)
                    {
                        float cx = s.Icon.X + s.Icon.Width / 2;
                        p.DrawLine(Ink.A(p.T.Line, s.Show * 1.6f), 1f, cx, s.Icon.Top, cx, s.Icon.Bottom);
                        continue;
                    }
                    if (s.App == null) DrawSys(s);
                    else DrawApp(s);
                }
            }

            void DrawSys(Slot s)
            {
                string id = "sys:" + s.Id;
                bool hot = hoverId == id;
                float press = SysPressValue(s.Id);
                var r = s.Icon;
                if (press > 0.001f) r = Inset(r, r.Width * (0.055f * press));
                Action act = null, menu = null;
                switch (s.Id)
                {
                    case "start": act = delegate { ToggleSheet("start"); }; menu = QuickMenu; break;
                    case "taskview": act = delegate { ShellVerb("WindowSwitcher"); }; break;
                    case "work": act = delegate { isle.OpenWork(); }; menu = WorkMenu; break;
                    case "suruh": act = OpenSuruhFromDock; menu = SuruhMenu; break;
                    case "shelf": act = OpenHeld; menu = ShelfMenu; break;
                }
                Hit(s.Hit, id, act, menu);
                hot |= keyMode && keySel == id;
                bool startOpen = s.Id == "start" && sheet != null && sheet.Kind == "start";
                var plateRect = OnBar(s.Icon, 0, press);
                bool dropOn = s.Id == "shelf" && fileOver && hot;
                Color baseFill = dropOn ? Ink.Mix(p.T.FillHover, Ink.A(p.T.Accent, 0.4f), 0.6f) : startOpen ? Ink.Mix(p.T.FillHover, Ink.A(p.T.Accent, 0.32f), 0.4f) : hot ? p.T.FillHover : p.T.Fill;
                Color tileFill = press > 0.001f ? Ink.Mix(baseFill, p.T.FillPressed, press) : baseFill;
                p.FillRound(plateRect, Math.Min(plateRect.Width, plateRect.Height) * PlateK, tileFill);
                if (Ink.Tactile && !Ink.HighContrast)
                    p.StrokeRound(plateRect, Math.Min(plateRect.Width, plateRect.Height) * PlateK, hot || startOpen ? KitInk.InkEdge : Ink.A(KitInk.InkEdge, 0.45f), 1.15f);
                if (keyMode && keySel == id) FocusRing(s.Icon);
                if (s.Id == "start" && !Anim.Reduced && startPulseUtc > DateTime.MinValue)
                {
                    double pt = (DateTime.UtcNow - startPulseUtc).TotalSeconds;
                    if (pt >= 0 && pt < 0.38)
                    {
                        float pu = (float)(pt / 0.38), eu = Ease.OutCubic(pu);
                        float grow = r.Width * (0.08f + 0.36f * eu);
                        var halo = new RectangleF(r.X - grow / 2, r.Y - grow / 2, r.Width + grow, r.Height + grow);
                        p.StrokeRound(halo, halo.Width * 0.30f, Ink.A(p.T.Text, 0.28f * (1 - pu)), 1.8f * (1 - pu * 0.5f));
                    }
                }
                float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, u = r.Width / 42f;
                IntPtr fg = GetForegroundWindow();
                bool active = (s.Id == "work" && isle.WorkOpen && fg == isle.WorkHwnd)
                    || (s.Id == "suruh" && isle.SuruhOpen && fg == isle.SuruhHwnd)
                    || startOpen;
                Color ink = hot || active ? p.T.Text : Ink.Mix(p.T.Sub, p.T.Text, 0.55f);
                // Deskmate's own illustrated tiles; glyphs stay as the fallback
                bool art = !(s.Id == "shelf" && Held.Count > 0) && DockArt.Has(s.Id);
                if (art)
                {
                    if (s.Id == "work") DrawWindowStack(workSlotApp, Glyph(r), DateTime.UtcNow, s.Show);
                    if (s.Id == "suruh") DrawWindowStack(suruhSlotApp, Glyph(r), DateTime.UtcNow, s.Show);
                    DrawArtTile(s.Id, Glyph(r));
                    if (s.Id == "work") Indicator(workDot.Value, false, s.Icon);
                    if (s.Id == "suruh") Indicator(suruhDot.Value, isle.suruhBusy, s.Icon);
                    return;
                }
                switch (s.Id)
                {
                    case "start":
                        float q = 6.6f * u, gap = 1.7f * u;
                        for (int i = 0; i < 4; i++)
                            p.FillRound(new RectangleF(cx - q - gap / 2 + (i % 2) * (q + gap), cy - q - gap / 2 + (i / 2) * (q + gap), q, q), 1.4f * u, ink);
                        break;
                    case "taskview": p.Icon('\uE7C4', 16 * u, ink, cx, cy); break;
                    case "work":
                        DrawWindowStack(workSlotApp, Glyph(r), DateTime.UtcNow, s.Show);
                        p.Icon('\uE73A', 21 * u, ink, cx, cy);
                        Indicator(workDot.Value, false, s.Icon);
                        break;
                    case "suruh":
                        DrawWindowStack(suruhSlotApp, Glyph(r), DateTime.UtcNow, s.Show);
                        p.Icon('\uE8F2', 20 * u, ink, cx, cy);
                        Indicator(suruhDot.Value, isle.suruhBusy, s.Icon);
                        break;
                    case "shelf": DrawShelfGlyph(s, r, ink, hot); break;
                }
            }

            void DrawArtTile(string id, RectangleF r)
            {
                var bmp = DockArt.Get(id, Math.Max(8, (int)Math.Round(r.Width * scale)));
                if (bmp == null) return;
                // At rest: an exact pixel copy, crisp at any scale
                if (Math.Abs(r.Width - iconSize * GlyphK) < 0.02f) { DrawExact(bmp, r); return; }
                var keep = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(bmp, r);
                g.InterpolationMode = keep;
            }

            void DrawApp(Slot s)
            {
                var a = s.App;
                if (a == dragApp) return;
                var app = a;
                Hit(s.Hit, s.Id, delegate { OpenApp(app, false, true); }, delegate { AppMenu(app); });
                bool focus = keyMode && keySel == s.Id;
                bool hot = hoverId == s.Id && dragApp == null, down = pressId == s.Id && dragApp == null;
                var now = DateTime.UtcNow;
                Plate(OnBar(s.Icon, HopLift(a, now), down), hot, down, s.Show);
                if (focus) FocusRing(s.Icon);
                var r = Glyph(down ? Inset(s.Icon, s.Icon.Width * 0.05f) : s.Icon);
                DrawWindowStack(a, r, now, s.Show);
                float sx, sy;
                HopScale(a, now, out sx, out sy);
                float rw = r.Width * sx, rh = r.Height * sy;
                r = new RectangleF(r.X + (r.Width - rw) / 2, r.Bottom - rh, rw, rh);
                if (!Anim.Reduced && DockWindowMotion.Progress(a, now) >= 1)
                {
                    double lt = a.LaunchUtc > DateTime.MinValue ? (now - a.LaunchUtc).TotalSeconds : 9;
                    double pt = a.PulseUtc > DateTime.MinValue ? (now - a.PulseUtc).TotalSeconds : 9;
                    if (a.Hop >= 0 && lt >= 0 && lt < 0.62)
                    {
                        float u = (float)(lt / 0.62), eu = Ease.OutCubic(u);
                        float grow = r.Width * (0.14f + 0.52f * eu);
                        var halo = new RectangleF(r.X - grow / 2, r.Y - grow / 2, r.Width + grow, r.Height + grow);
                        p.StrokeRound(halo, halo.Width * 0.30f, Ink.A(p.T.Text, 0.34f * (1 - u)), 2.2f * (1 - u * 0.5f));
                    }
                    else if (pt >= 0 && pt < 0.38)
                    {
                        float u = (float)(pt / 0.38), eu = Ease.OutCubic(u);
                        float grow = r.Width * (0.08f + 0.36f * eu);
                        var halo = new RectangleF(r.X - grow / 2, r.Y - grow / 2, r.Width + grow, r.Height + grow);
                        p.StrokeRound(halo, halo.Width * 0.30f, Ink.A(p.T.Text, 0.28f * (1 - u)), 1.8f * (1 - u * 0.5f));
                    }
                }
                DrawIconImage(a, r, s.Show);
                Indicator(a, s.Icon);
                if (a.Badge > 0 && s.Show > 0.5f) Badge(s.Icon, a.Badge);
            }

            void DrawWindowStack(DockApp app, RectangleF icon, DateTime now, float visibility)
            {
                float t = DockWindowMotion.Progress(app, now);
                if (t < 0 || t >= 1) return;
                var pose = DockWindowMotion.Sample(app, t);
                float unit = icon.Width, cx = icon.Left + unit * 0.5f, cy = icon.Top + icon.Height * 0.5f;
                DrawPlayingCard(pose.Back, cx, cy, unit, visibility, 0);
                DrawPlayingCard(pose.Middle, cx, cy, unit, visibility, 1);
                DrawPlayingCard(pose.Front, cx, cy, unit, visibility, 2);
            }

            void DrawPlayingCard(DockPlayingCard card, float cx, float cy, float unit, float visibility, int depth)
            {
                float alpha = visibility * card.Opacity;
                if (alpha <= 0.001f) return;
                // Keep a narrow visible edge through the turnover instead of hiding the card.
                float turn = 1 - 0.64f * (float)Math.Sin(Math.PI * card.Facing);
                float width = unit * 0.74f * card.Scale, height = unit * 1.04f * card.Scale;
                var state = g.Save();
                try
                {
                    g.TranslateTransform(cx + card.X * unit, cy + card.Y * unit);
                    g.RotateTransform(card.Angle);
                    g.ScaleTransform(turn, 1);
                    var face = new RectangleF(-width * 0.5f, -height * 0.5f, width, height);
                    float radius = width * 0.15f;
                    var shadow = face;
                    shadow.Offset(0, unit * 0.047f);
                    p.FillRound(shadow, radius, Ink.Scrim((int)(alpha * 54)));
                    var back = Ink.Mix(p.T.Accent, p.T.OnAccent, (2 - depth) * 0.12f);
                    var fill = Ink.Mix(back, Ink.Sheen(255), card.Facing);
                    p.FillRound(face, radius, Ink.A(fill, alpha));
                    var mark = Ink.Mix(p.T.OnAccent, Ink.Mix(Ink.Scrim(255), p.T.Accent, 0.37f), card.Facing);
                    float hiddenFace = 1 - card.Facing;
                    if (hiddenFace > 0.001f)
                    {
                        float inset = width * 0.13f;
                        p.StrokeRound(Inset(face, inset), Math.Max(1, radius - inset),
                            Ink.A(mark, alpha * hiddenFace * 0.43f), Math.Max(0.75f, unit * 0.025f));
                    }
                    DrawDeckDiamond(0, 0, width * 0.16f, height * 0.16f, Ink.A(mark, alpha * 0.87f));
                    var pip = Ink.A(mark, alpha * card.Facing * 0.83f);
                    DrawDeckDiamond(-width * 0.30f, -height * 0.31f, width * 0.057f, height * 0.051f, pip);
                    DrawDeckDiamond(width * 0.30f, height * 0.31f, width * 0.057f, height * 0.051f, pip);
                }
                finally { g.Restore(state); }
            }

            void DrawDeckDiamond(float x, float y, float rx, float ry, Color color)
            {
                deckPip[0] = new PointF(x, y - ry);
                deckPip[1] = new PointF(x + rx, y);
                deckPip[2] = new PointF(x, y + ry);
                deckPip[3] = new PointF(x - rx, y);
                p.FillPolygon(color, deckPip);
            }

            // Apps and system buttons sit on one tile shape
            void Tile(RectangleF slot, bool hot, bool down, float alpha)
            {
                Plate(Inset(slot, slot.Width * (down ? 0.1f : 0.07f)), hot, down, alpha);
            }

            void Plate(RectangleF plate, bool hot, bool down, float alpha)
            {
                p.Alpha = Ease.Clamp01(alpha);
                float pr = Math.Min(plate.Width, plate.Height) * PlateK;
                p.FillRound(plate, pr, down ? p.T.FillPressed : hot ? p.T.FillHover : p.T.Fill);
                if (Ink.Tactile && !Ink.HighContrast)
                    p.StrokeRound(plate, pr, hot || down ? KitInk.InkEdge : Ink.A(KitInk.InkEdge, 0.42f), 1.1f);
                p.Alpha = 1;
            }

            // Icon may rise; plate stays put
            RectangleF OnBar(RectangleF slot, float lift, bool down)
            {
                return OnBar(slot, lift, down ? 1f : 0f);
            }

            RectangleF OnBar(RectangleF slot, float lift, float press)
            {
                var plate = Inset(new RectangleF(slot.X, slot.Y + lift, slot.Width, slot.Height), slot.Width * (0.07f + 0.03f * press));
                float top = Math.Max(plate.Y, barTop + Math.Min(4f, PadTop));
                return RectangleF.FromLTRB(plate.Left, Math.Min(top, plate.Bottom - 8), plate.Right, plate.Bottom);
            }

            // Keyboard focus: a ring the eye finds at once
            void FocusRing(RectangleF slot)
            {
                var ring = Inset(slot, slot.Width * 0.02f);
                p.StrokeRound(ring, ring.Width * 0.32f, p.T.Text, 2f);
            }

            RectangleF Glyph(RectangleF slot)
            {
                float s = slot.Width * GlyphK;
                return new RectangleF(slot.X + (slot.Width - s) / 2, slot.Y + (slot.Height - s) / 2, s, s);
            }

            void DrawIconImage(DockApp a, RectangleF r, float alpha)
            {
                Bitmap ic = IconFor(a.Key);
                if (ic == null)
                {
                    // No icon: the name's first letter on a tile, icon-sized rather than text-scaled
                    p.Alpha = alpha;
                    p.TextCenter(a.Name.Length > 0 ? a.Name.Substring(0, 1).ToUpperInvariant() : "?", Ink.Semi(r.Width * 0.62f / Ink.TextScale), p.T.Text, r.X + r.Width / 2, r.Y + r.Height / 2);
                    p.Alpha = 1;
                    return;
                }
                // At rest: an exact pixel copy, crisp at any scale
                if (alpha > 0.995f && Math.Abs(r.Width - iconSize * GlyphK) < 0.02f)
                {
                    var rest = RestIcon(a.Key, ic);
                    if (rest != null) { DrawExact(rest, r); return; }
                }
                if (alpha > 0.995f)
                {
                    // Magnified: from a copy near the drawn size, cheap to scale
                    var big = BigIcon(a.Key, ic);
                    var keep = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.DrawImage(big ?? ic, r);
                    g.InterpolationMode = keep;
                    return;
                }
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(new ColorMatrix { Matrix33 = Ease.Clamp01(alpha) });
                    var dst = new Rectangle((int)Math.Round(r.X * scale) - offX, (int)Math.Round(r.Y * scale) - offY, Math.Max(1, (int)Math.Round(r.Width * scale)), Math.Max(1, (int)Math.Round(r.Height * scale)));
                    var st = g.Save();
                    g.ResetTransform();
                    g.DrawImage(ic, dst, 0, 0, ic.Width, ic.Height, GraphicsUnit.Pixel, ia);
                    g.Restore(st);
                }
            }

            Bitmap RestIcon(string key, Bitmap src)
            {
                int px = Math.Max(8, (int)Math.Round(iconSize * GlyphK * scale));
                if (px != restPx)
                {
                    foreach (var b in restIcons.Values) if (b != null) b.Dispose();
                    restIcons.Clear();
                    restPx = px;
                }
                Bitmap bmp;
                if (restIcons.TryGetValue(key, out bmp)) return bmp;
                bmp = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
                using (var bg = Graphics.FromImage(bmp))
                {
                    bg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    bg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    bg.DrawImage(src, new Rectangle(0, 0, px, px));
                }
                restIcons[key] = bmp;
                return bmp;
            }

            readonly Dictionary<string, Bitmap> bigIcons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
            int bigPx;

            Bitmap BigIcon(string key, Bitmap src)
            {
                int px = Math.Max(8, (int)Math.Ceiling(iconSize * GlyphK * Math.Max(1, Mag) * scale));
                if (px >= src.Width) return null;
                if (px != bigPx)
                {
                    foreach (var b in bigIcons.Values) if (b != null) b.Dispose();
                    bigIcons.Clear();
                    bigPx = px;
                }
                Bitmap bmp;
                if (bigIcons.TryGetValue(key, out bmp)) return bmp;
                bmp = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
                using (var bg = Graphics.FromImage(bmp))
                {
                    bg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    bg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    bg.DrawImage(src, new Rectangle(0, 0, px, px));
                }
                bigIcons[key] = bmp;
                return bmp;
            }

        }
    }
}
