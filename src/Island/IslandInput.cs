using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using WinTimer = Deskmate.Timer;

namespace Deskmate
{
    partial class Island
    {
        void AddHit(RectangleF local, string id, Action act) { AddHit(local, id, act, null, null); }

        void AddHit(RectangleF local, string id, Action act, Action<float> drag, Action menu) { AddHit(local, id, act, drag, menu, null); }

        void AddHit(RectangleF local, string id, Action act, Action<float> drag, Action menu, Action dragEnd)
        {
            if (inSlot && fpsLog) Log.Write("live: hit " + id + " inside a live area is lost");
            // Retain hit regions from the painted frame even when no pointer is nearby.
            if (!hitsOn) return;
            local.Offset(originX, originY + hitDy);
            Hit h;
            if (hitPool.Count > 0) { h = hitPool[hitPool.Count - 1]; hitPool.RemoveAt(hitPool.Count - 1); }
            else h = new Hit();
            h.Rect = local;
            h.Id = id;
            h.Act = act;
            h.Drag = drag;
            h.Menu = menu;
            h.DragEnd = dragEnd;
            hits.Add(h);
        }

        // Hits are reused frame to frame
        readonly List<Hit> hitPool = new List<Hit>();

        void ClearHits()
        {
            hitPool.AddRange(hits);
            hits.Clear();
        }

        Hit HitById(string id)
        {
            if (id == null) return null;
            for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Id == id) return hits[i];
            return null;
        }

        static float Fraction(Hit h, PointF pt) { return Ease.Clamp01((pt.X - h.Rect.X) / Math.Max(1, h.Rect.Width)); }

        // Dragged slider; survives hit rebuilds
        string dragId;
        PointF dragDownAt;

        bool Hover(string id) { return hoverId == id; }

        // Held down under the pointer
        bool Pressed(string id) { return pressedId == id && hoverId == id; }

        // Input

        bool InShape(PointF pt)
        {
            var s = shell;
            s.Inflate(2, 2);
            return s.Contains(pt) || (!bubbleRect.IsEmpty && bubbleRect.Contains(pt));
        }

        GraphicsPath ownPath;
        RectangleF ownShell;
        float ownRadius;
        int ownPlace = -1;

        // The window is larger than what it draws, and its shadow and margin carry alpha, so the system hands those pixels to it.
        // Only the drawn shapes answer to the pointer: the shell with its rounded corners, the side bubble and the strip joining them.
        bool OwnsPixel(Point screen)
        {
            if (IsDisposed || shell.IsEmpty || scale <= 0f) return true;
            var pt = new PointF((screen.X - frameLeft) / scale, (screen.Y - frameTop) / scale);
            if (!bubbleRect.IsEmpty)
            {
                float br = bubbleRect.Width / 2 + 1f, cx = bubbleRect.X + br - 1f, cy = bubbleRect.Y + br - 1f;
                if ((pt.X - cx) * (pt.X - cx) + (pt.Y - cy) * (pt.Y - cy) <= br * br) return true;
                if (bridgeOn && pt.Y >= bubbleRect.Y && pt.Y <= bubbleRect.Bottom && pt.X >= cx && pt.X <= shell.Left) return true;
            }
            var r = shell;
            r.Inflate(1f, 1f);
            float radius = (lastRadius > 0f ? lastRadius : sr.Value) + 1f;
            if (ownPath == null || r != ownShell || radius != ownRadius || ownPlace != PlaceNow)
            {
                if (ownPath != null) ownPath.Dispose();
                ownPath = ShellPath(r, radius);
                ownShell = r;
                ownRadius = radius;
                ownPlace = PlaceNow;
            }
            return ownPath.IsVisible(pt);
        }

        bool OverHoverTarget(PointF pt)
        {
            if (shell.IsEmpty || bubbleRect.Contains(pt)) return false;
            var target = shell;
            target.Inflate(2, 2);
            // Include the strip between a top-mounted island and the monitor edge.
            if (!OnSide && frameTop == monitorPx.Top)
                target = RectangleF.FromLTRB(target.Left, 0, target.Right, target.Bottom);
            return target.Contains(pt);
        }

        bool CanStartHover() { return HoverAllowed() && OverHoverTarget(CursorInIsland()); }

        // Everything but the pointer position
        bool HoverAllowed()
        {
            return !IsDisposed && !Disposing && windowShown && !fullscreen && opacity.Value > 0.5f &&
                !expanded && islandMenu == null && !keyboardMode && !Capture && MouseButtons == MouseButtons.None &&
                pressedCompactBounds.IsEmpty && pressedId == null && dragId == null && !draggingOut &&
                settings.Get("panel.open", "hover") != "click" && CanExpand();
        }

        Point lastHoverCursor = new Point(int.MinValue, int.MinValue);
        int hoverIdleTicks;

        void SetHoverWatchInterval(int ms)
        {
            if (hoverWatch.Interval != ms) hoverWatch.Interval = ms;
        }

        void WatchHover()
        {
            if (dormant) { SetHoverWatchInterval(500); return; }
            if (HoverIslandReplica()) { SetHoverWatchInterval(50); return; }
            if (compactHoverExitPending && !HoldCompactHoverAtEdge(CursorInIsland())) PointerLeave();
            if (messagesCardClick.HasValue)
            {
                SetHoverWatchInterval(50);
                if (!expanded || page != PageMessages)
                    messagesCardClick = null;
                else
                {
                    if (!sw.Settled || !sh.Settled ||
                        (!Anim.Reduced && (DateTime.UtcNow - pageSwitchUtc).TotalSeconds < PageTransitionSeconds)) return;
                    var pt = CursorInIsland();
                    bool inside = InShape(pt) || (openedByHover && OverHoverTarget(pt));
                    // A resize can move the panel away from a stationary cursor.
                    if (!inside && Cursor.Position == messagesCardClick.Value) return;
                    messagesCardClick = null;
                    if (inside)
                    {
                        pointerInside = true;
                        leaveTimer.Stop();
                    }
                    else PointerLeave();
                }
            }
            if (expanded)
            {
                SetHoverWatchInterval(50);
                if (!openedByHover || islandMenu != null || WifiPassOpen() || dragId != null || draggingOut || prompterSizing != 0) return;
                var pt = CursorInIsland();
                if (InShape(pt) || OverHoverTarget(pt)) return;
                if (pointerInside) PointerLeave();
                else if (!leaveTimer.Enabled) leaveTimer.Start();
                return;
            }
            // One cursor read per tick; an idle pointer elsewhere skips the settings and state checks
            Point cur = Cursor.Position;
            bool over = OverHoverTarget(ToIsland(cur));
            if (!over || !HoverAllowed())
            {
                hoverTimer.Stop();
                if (!over)
                {
                    openedByHover = false;
                    if (!pointerInside && !compactHoverExitPending && cur == lastHoverCursor)
                    {
                        hoverIdleTicks++;
                        SetHoverWatchInterval(hoverIdleTicks >= 10 ? 300 : hoverIdleTicks >= 3 ? 150 : 50);
                    }
                    else
                    {
                        lastHoverCursor = cur;
                        hoverIdleTicks = 0;
                        SetHoverWatchInterval(50);
                    }
                }
                else
                {
                    hoverIdleTicks = 0;
                    SetHoverWatchInterval(50);
                }
                return;
            }
            hoverIdleTicks = 0;
            SetHoverWatchInterval(50);
            if (openedByHover || hoverTimer.Enabled) return;
            hoverTimer.Interval = Math.Max(150, Math.Min(800, settings.GetInt("panel.delay", 330)));
            hoverTimer.Start();
            PrefetchFrost();
        }

        PointF CursorInIsland() { return ToIsland(Cursor.Position); }

        PointF ToIsland(Point at) { return new PointF((at.X - frameLeft) / scale, (at.Y - frameTop) / scale); }

        RectangleF ToScreenBounds(RectangleF local)
        {
            return ToScreenBounds(local, frameLeft, frameTop, scale);
        }

        static RectangleF ToScreenBounds(RectangleF local, int left, int top, float dpi)
        {
            return new RectangleF(left + local.X * dpi, top + local.Y * dpi, local.Width * dpi, local.Height * dpi);
        }

        bool CanExpand() { return !hiddenByUser && !PrompterOn && !ConvertOn && !sprintActive && approvals.Count == 0 && (toast == null || !toast.Interactive); }

        // A toast opens where its story continues
        int ToastPage(bool hover)
        {
            if (toast == null) return DefaultPage(hover);
            if (toast.Page >= 0) return toast.Page;
            switch (toast.View)
            {
                case View.Track: return PageMusic;
                case View.Done: return PageAgents;
                case View.Notif: return PageMessages;
                case View.Deadline: return PageClass;
                case View.Volume:
                case View.Brightness:
                case View.AudioDevice:
                case View.Power:
                case View.Network:
                case View.Mic: return PageControl;
                case View.Pray:
                case View.Remind: return PageRemind;
                case View.Shot:
                case View.ShelfDrop: return PageShelf;
                case View.Otp: return PagePhone;
            }
            return DefaultPage(hover);
        }

        void Expand(int pg)
        {
            if (!CanExpand()) return;
            messagesCardClick = null;
            toast = null;
            toastTimer.Stop();
            // A detached compact bubble would otherwise bridge into the growing panel.
            bubble.Snap(0);
            expanded = true;
            homeScroll.Snap(0);
            PickDecor();
            StartBubbles(12);
            SetPage(pg, true);
            Kick();
        }

        string HitAt(PointF pt)
        {
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].Rect.Contains(pt)) return hits[i].Id;
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool wasOnBubble = bubbleRect.Contains(mouse);
            mouse = new PointF(e.X / scale, e.Y / scale);
            if (current == View.Mini && MiniClickEnabled) return;
            if (prompterSizing != 0) { SizePrompterTo(Control.MousePosition); return; }
            if (dragId == null && pressedId != null && e.Button == MouseButtons.Left && Math.Abs(mouse.X - dragDownAt.X) >= 4f)
            {
                string sliderId = pressedId == "ctlMute" ? "ctlVol"
                    : pressedId.StartsWith("mixMute", StringComparison.Ordinal) ? "mix" + pressedId.Substring(7)
                    : null;
                var sh = HitById(sliderId);
                if (sh != null && sh.Drag != null)
                {
                    dragId = sliderId;
                    pressedId = sliderId;
                    Capture = true;
                }
            }
            if (dragId != null)
            {
                var dh = HitById(dragId);
                if (dh != null && dh.Drag != null) dh.Drag(Fraction(dh, mouse));
                Kick();
                return;
            }
            if (StepMove()) return;
            if (ShelfDragCheck()) return;
            bool inside = InShape(mouse);
            if (current == View.Prompter) PrompterHover(mouse, inside);
            bool onBubble = bubbleRect.Contains(mouse);
            if (onBubble) hoverTimer.Stop();
            if (inside && (!pointerInside || (wasOnBubble && !onBubble)))
            {
                pointerInside = true;
                Kick();
                leaveTimer.Stop();
                if (!expanded && !onBubble && settings.Get("panel.open", "hover") == "click") PrefetchFrost();
            }
            else if (!inside && pointerInside)
            {
                if (!HoldCompactHoverAtEdge(mouse)) { PointerLeave(); return; }
                compactHoverExitPending = true;
            }
            if (inside) compactHoverExitPending = false;
            string id = inside ? HitAt(mouse) : null;
            // Redraw only when the hovered control changes
            if (id != hoverId) { hoverId = id; Kick(); if (expanded) TabHoverCheck(id); }
        }

        void PointerLeave()
        {
            compactHoverExitPending = false;
            // Dragging slider, file or island: stay open
            if (dragId != null || draggingOut || moving) return;
            if (prompterSizing != 0) return;
            pointerInside = false;
            shellDown = false;
            leaveTimer.Stop();
            if (!messagesCardClick.HasValue && islandMenu == null) leaveTimer.Start();
            hoverId = null;
            Kick();
            PrompterHover(mouse, false);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!pointerInside) return;
            if (HoldCompactHoverAtEdge(CursorInIsland())) compactHoverExitPending = true;
            else PointerLeave();
        }

        bool HoldCompactHoverAtEdge(PointF pt)
        {
            if (!windowShown || fullscreen || dormant || !Swells() || bubbleRect.Contains(pt)) return false;
            var outer = RectangleF.Inflate(shell, 6, 6);
            var inner = RectangleF.Inflate(shell, -6, -6);
            return outer.Contains(pt) && !inner.Contains(pt);
        }

        // Capture lost mid-resize: keep what's there
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (prompterSizing != 0 && !Capture) EndPrompterSize();
            if (!Capture && moving) EndMove();
            if (!Capture)
            {
                pressedBubble = View.Idle;
                pressedCompactBounds = RectangleF.Empty;
                pressedId = null;
                dragId = null;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                var pt = new PointF(e.X / scale, e.Y / scale);
                if (current == View.Prompter && PrompterGrab(pt, Control.MousePosition)) return;
                pressedCompactBounds = RectangleF.Empty;
                bool onBubble = bubbleRect.Contains(pt);
                pressedBubble = !expanded && onBubble ? BubbleKind() : View.Idle;
                if (pressedBubble != View.Idle)
                {
                    pointerInside = true;
                    shellDown = false;
                    hoverTimer.Stop();
                    leaveTimer.Stop();
                    pressedId = null;
                    pressedCompactBounds = ToScreenBounds(bubbleRect);
                    return;
                }
                if (current == View.Mini && MiniClickEnabled && shell.Contains(pt) && CanExpand())
                {
                    hoverTimer.Stop();
                    leaveTimer.Stop();
                    pressedId = null;
                    pressedCompactBounds = ToScreenBounds(shell);
                    return;
                }
                if (InShape(pt))
                {
                    if (!pointerInside) pointerInside = true;
                    if (!expanded) { hoverTimer.Stop(); leaveTimer.Stop(); }
                    if (hits.Count == 0 && g != null && !dormant)
                    {
                        // Render publishes through the hit frame, so it needs the same begin and abort as Frame
                        BeginHitFrame();
                        try { Render(DateTime.UtcNow); } catch (Exception) { } finally { AbortHitFrame(); }
                    }
                }
                dragDownAt = pt;
                pressedId = HitAt(pt);
                var h = HitById(pressedId);
                if (h != null && h.Drag != null) { dragId = pressedId; Capture = true; h.Drag(Fraction(h, pt)); }
                ArmMove(pt, h);
                if (!expanded && !onBubble && h == null && shell.Contains(pt) && CanExpand())
                    pressedCompactBounds = ToScreenBounds(shell);
                // Bare pill or a pill-wide hit
                shellDown = InShape(pt) && (h == null || h.Rect.Width >= shell.Width * 0.9f);
                Kick();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            View bubbleClick = pressedBubble;
            RectangleF compactBounds = pressedCompactBounds;
            if (e.Button == MouseButtons.Left)
            {
                pressedBubble = View.Idle;
                pressedCompactBounds = RectangleF.Empty;
            }
            base.OnMouseUp(e);
            shellDown = false;
            var pt = new PointF(e.X / scale, e.Y / scale);
            if (e.Button == MouseButtons.Left && EndMove())
            {
                Capture = false;
                pressedId = null;
                return;
            }
            if (prompterSizing != 0)
            {
                EndPrompterSize();
                Capture = false;
                if (!InShape(pt)) PointerLeave();
                return;
            }
            if (dragId != null)
            {
                var dh = HitById(dragId);
                if (dh != null && dh.DragEnd != null) dh.DragEnd();
                dragId = null;
                Capture = false;
                pressedId = null;
                Kick();
                return;
            }
            if (e.Button == MouseButtons.Right)
            {
                var mh = HitById(HitAt(pt));
                if (mh != null && mh.Menu != null) { mh.Menu(); return; }
                ShowIslandMenu(menu);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            bool releasedOnPress = compactBounds.Contains(frameLeft + e.X, frameTop + e.Y);
            if (bubbleClick != View.Idle)
            {
                if (!expanded && CanExpand() &&
                    (releasedOnPress || bubbleRect.Contains(pt)))
                {
                    if (bubbleClick == View.Task) ShowTasks();
                    else if (bubbleClick == View.Timer) ExpandPomodoro();
                    else Expand(bubbleClick == View.Agent ? PageAgents : ToastPage(false));
                }
                return;
            }
            string id = HitAt(pt);
            if (id != null && id == pressedId)
            {
                foreach (var h in hits)
                {
                    if (h.Id != id) continue;
                    try { h.Act(); } catch (Exception ex) { Log.Write("action " + id + ": " + ex.Message); }
                    break;
                }
            }
            else if (id == null && current == View.Prompter && InShape(pt)) TogglePrompter();
            else if (releasedOnPress && !expanded && CanExpand())
            {
                hoverTimer.Stop();
                if (current == View.Mini) pointerInside = InShape(pt);
                Expand(ToastPage(false));
            }
            pressedId = null;
            Kick();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (current == View.Prompter) { ScrollPrompter(e.Delta); return; }
            if (current == View.Approve && ScrollApproval(e.Delta)) return;
            // Open panel: wheel changes tabs, lists scroll
            if (expanded)
            {
                bool overTabs = mouse.Y - shell.Y < PanelTop - 2;
                if (overTabs || !ScrollPanel(e.Delta)) WheelTab(-e.Delta);
                return;
            }
            if (current == View.Approve) return;
            if (muted && e.Delta > 0) { muted = false; volume.SetMute(false); }
            vol = Ease.Clamp01(vol + e.Delta / 120f * 0.04f);
            volBar.Target = vol;
            volume.Set(vol);
        }

        bool Docked { get { return settings.GetBool("dock", true); } }

        // Hide on demand; permission cards still show
        const int HideHotkey = 1;
        bool hiddenByUser;

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

        bool hideTipShown;

        void ToggleHidden()
        {
            hiddenByUser = !hiddenByUser;
            if (hiddenByUser) expanded = false;
            // Hidden island can't say how to return, so the tray does
            if (hiddenByUser && !hideTipShown && tray != null)
            {
                hideTipShown = true;
                tray.ShowBalloonTip(5000, Lang.T("Island disembunyikan"), HotkeyText(HideHotkey).Length > 0 ? Lang.F("Klik ikon Deskmate di tray atau tekan {0} untuk memunculkannya lagi.", HotkeyText(HideHotkey)) : Lang.T("Klik ikon Deskmate di tray untuk memunculkannya lagi."), ToolTipIcon.None);
            }
            Kick();
        }
    }
}
