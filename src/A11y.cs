using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Deskmate
{
    // Screen reader announcements and capture visibility
    partial class Island
    {
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref bool value, uint ini);

        bool ShowInCapture { get { return settings.GetBool("capture.show", false); } }

        static bool ScreenReaderOn()
        {
            bool on = false;
            try { SystemParametersInfo(0x0046, 0, ref on, 0); } catch (Exception) { }
            return on;
        }

        // After the view settles, so toast text is filled
        void AnnounceView(View v)
        {
            if (!settings.GetBool("a11y.announce", true) || !ScreenReaderOn()) return;
            Post(() => Speak(Describe(v), v == View.Approve));
        }

        void Announce(string text)
        {
            if (!settings.GetBool("a11y.announce", true) || !ScreenReaderOn()) return;
            Speak(text, false);
        }

        void Speak(string text, bool important)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                AccessibilityObject.RaiseAutomationNotification(
                    System.Windows.Forms.Automation.AutomationNotificationKind.Other,
                    important ? System.Windows.Forms.Automation.AutomationNotificationProcessing.ImportantMostRecent
                              : System.Windows.Forms.Automation.AutomationNotificationProcessing.MostRecent,
                    text);
            }
            catch (Exception ex) { Log.Write("announce: " + ex.Message); }
        }

        // Keep a complete frame available during rendering and during the callbacks
        // Windows can make while a layered window is being presented.
        List<Hit> spareHits = new List<Hit>(), priorHits;
        List<Hit> PublishedHits { get { return priorHits ?? hits; } }
        View hitView;
        object hitViewOwner;
        int hitPage, hitSegment, hitLeft, hitTop, hitRevision;
        float hitScale = 1;
        bool observingHits, hitReorderPending;

        int HitSegment { get { return page == PageClass ? classSeg : page == PageShelf ? shelfSeg : -1; } }
        // A queued action on an approval or toast may not target the next one in the same view.
        object HitViewOwner
        {
            get { return current == View.Approve ? (approvals.Count == 0 ? null : (object)approvals[0])
                : toast != null && current == toast.View ? toast : null; }
        }
        bool CurrentHitView
        {
            get { return !IsDisposed && windowShown && !dormant && current == hitView
                && ReferenceEquals(HitViewOwner, hitViewOwner)
                && (current != View.Panel || (page == hitPage && HitSegment == hitSegment)); }
        }

        void BeginHitFrame()
        {
            priorHits = hits;
            hits = spareHits;
        }

        void AbortHitFrame()
        {
            if (priorHits == null) return;
            hits = priorHits;
            priorHits = null;
        }

        void PublishHits()
        {
            bool newView = !CurrentHitView;
            bool changed = false;
            if (observingHits)
            {
                changed = newView || hits.Count != priorHits.Count;
                for (int i = 0; !changed && i < hits.Count; i++)
                    changed = hits[i].Id != priorHits[i].Id || (hits[i].Act == null) != (priorHits[i].Act == null);
            }
            spareHits = priorHits;
            priorHits = null;
            hitView = current;
            hitViewOwner = HitViewOwner;
            if (newView) hitRevision++;
            hitPage = page;
            hitSegment = HitSegment;
            hitLeft = frameLeft;
            hitTop = frameTop;
            hitScale = scale;
            if (!changed || hitReorderPending || !IsHandleCreated) return;
            hitReorderPending = true;
            Post(delegate
            {
                hitReorderPending = false;
                if (!IsDisposed) AccessibilityNotifyClients(AccessibleEvents.Reorder, -1);
            });
        }

        int AccessibleHitIndex(string id)
        {
            if (id == null || !CurrentHitView) return -1;
            var children = PublishedHits;
            for (int i = children.Count - 1; i >= 0; i--)
                if (children[i].Id == id) return i;
            return -1;
        }

        Rectangle AccessibleHitBounds(Hit hit)
        {
            return Rectangle.Round(ToScreenBounds(hit.Rect, hitLeft, hitTop, hitScale));
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new IslandAccessible(this); }

        // Live hit regions as children: name from the keyboard labels, default action = the click
        sealed class IslandAccessible : ControlAccessibleObject
        {
            readonly Island isl;
            public IslandAccessible(Island owner) : base(owner) { isl = owner; }

            public override int GetChildCount()
            {
                isl.observingHits = true;
                return isl.CurrentHitView ? isl.PublishedHits.Count : 0;
            }

            public override AccessibleObject GetChild(int index)
            {
                return index >= 0 && index < GetChildCount()
                    ? new HitAccessible(isl, this, isl.PublishedHits[index].Id) : null;
            }

            public override AccessibleObject GetSelected()
            {
                isl.observingHits = true;
                return isl.hitView == View.Panel ? GetChild(isl.AccessibleHitIndex(PageTabHits[isl.hitPage])) : null;
            }

            public override AccessibleObject GetFocused()
            {
                isl.observingHits = true;
                return GetChild(isl.AccessibleHitIndex(isl.focusId));
            }

            public override AccessibleObject HitTest(int x, int y)
            {
                for (int i = GetChildCount() - 1; i >= 0; i--)
                    if (isl.AccessibleHitBounds(isl.PublishedHits[i]).Contains(x, y)) return GetChild(i);
                return base.HitTest(x, y);
            }
        }

        sealed class HitAccessible : AccessibleObject
        {
            readonly Island isl;
            readonly AccessibleObject parent;
            readonly string id;
            readonly int tab;
            readonly int revision;

            public HitAccessible(Island owner, AccessibleObject parent, string id)
            {
                isl = owner; this.parent = parent; this.id = id;
                revision = owner.hitRevision;
                tab = Array.IndexOf(PageTabHits, id);
            }

            int Index
            {
                get { return revision == isl.hitRevision ? isl.AccessibleHitIndex(id) : -1; }
            }

            Hit LiveHit { get { int i = Index; return i < 0 ? null : isl.PublishedHits[i]; } }
            bool IsTab { get { return tab >= 0; } }
            public override AccessibleObject Parent { get { return parent; } }
            public override string Name { get { string n = isl.Label(id); return n.Length > 0 ? n : id; } }
            public override AccessibleRole Role { get { return IsTab ? AccessibleRole.PageTab : AccessibleRole.PushButton; } }
            public override string DefaultAction
            {
                get { var hit = LiveHit; return hit == null || hit.Act == null ? null : Lang.T(IsTab ? "Buka" : "Tekan"); }
            }
            public override Rectangle Bounds
            {
                get { var hit = LiveHit; return hit == null ? Rectangle.Empty : isl.AccessibleHitBounds(hit); }
            }

            public override AccessibleStates State
            {
                get
                {
                    var hit = LiveHit;
                    if (hit == null) return AccessibleStates.Unavailable | AccessibleStates.Invisible;
                    var s = AccessibleStates.Focusable;
                    if (IsTab)
                    {
                        s |= AccessibleStates.Selectable;
                        if (tab == isl.hitPage) s |= AccessibleStates.Selected;
                    }
                    if (isl.focusId == id) s |= AccessibleStates.Focused;
                    if (hit.Act == null) s |= AccessibleStates.Unavailable;
                    return s;
                }
            }

            public override AccessibleObject Navigate(AccessibleNavigation navdir)
            {
                int i = Index;
                if (i < 0) return null;
                if (navdir == AccessibleNavigation.Next || navdir == AccessibleNavigation.Right) return parent.GetChild(i + 1);
                if (navdir == AccessibleNavigation.Previous || navdir == AccessibleNavigation.Left) return parent.GetChild(i - 1);
                return base.Navigate(navdir);
            }

            public override void DoDefaultAction()
            {
                isl.Post(delegate
                {
                    // Resolve the action in the current published view, not in a captured render closure.
                    var hit = LiveHit;
                    if (hit == null || hit.Act == null) return;
                    hit.Act();
                    isl.Kick();
                });
            }
        }

        string Describe(View v)
        {
            switch (v)
            {
                case View.Approve:
                    return Lang.T("Agen minta izin. Buka tab Agen atau jawab di terminal.");
                case View.Info:
                case View.Notif:
                case View.Done:
                case View.Deadline:
                case View.Power:
                case View.Network:
                case View.Privacy:
                    if (toast == null) return "";
                    return toast.Detail.Length > 0 ? toast.Title + ". " + toast.Detail : toast.Title;
                case View.Drive:
                    var dc = toast != null ? toast.Data as DriveCard : null;
                    return dc == null ? "" : DriveTitle(dc) + ". " + DriveDetail(dc);
                case View.Guard:
                    return DescribeGuard();
                case View.Mic:
                    return MicTitle();
                case View.Convert:
                    return DescribeConvert();
                case View.Dictate:
                    return DescribeDictate();
                case View.Record:
                    return rapatWriting ? Lang.T("Menulis transkrip…") : RapatTitle();
                case View.Combo:
                    return DescribeCombo();
                case View.Otp:
                    return Lang.F("Kode dari {0}", otpApp) + ". " + Lang.F("Berakhiran {0}", otpCode.Length > 2 ? otpCode.Substring(otpCode.Length - 2) : "");
                case View.Shot:
                    var sh = toast != null ? toast.Data as Shot : null;
                    return sh == null ? "" : (sh.Found != null ? Lang.T("Screenshot") : Lang.T("Gambar disalin")) + ". " + sh.W + " × " + sh.H;
                case View.Locks:
                    return toast == null ? "" : toast.Title + " " + LockState();
                case View.Class:
                    var c = ClassNow();
                    return c == null ? "" : Lang.F("Kelas berlangsung: {0}", c.Title);
                default:
                    return "";
            }
        }
    }
}
