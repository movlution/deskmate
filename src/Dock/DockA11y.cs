using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        sealed partial class DockWindow
        {
            // Screen readers see each Dock item (apps, Start, Kerja, Suruh, Rak, tray) as a button
            protected override AccessibleObject CreateAccessibilityInstance() { return new DockAccessible(this); }

            sealed class DockAccessible : ControlAccessibleObject
            {
                readonly DockWindow dock;
                public DockAccessible(DockWindow owner) : base(owner) { dock = owner; }

                public override int GetChildCount() { return dock.hits.Count; }

                public override AccessibleObject GetChild(int index)
                {
                    if (index < 0 || index >= dock.hits.Count) return null;
                    var kv = dock.hits[index];
                    return new DockItemAccessible(dock, this, kv.Value, kv.Key);
                }
            }

            sealed class DockItemAccessible : AccessibleObject
            {
                readonly DockWindow dock;
                readonly AccessibleObject parent;
                readonly string id;
                readonly RectangleF rect;

                public DockItemAccessible(DockWindow owner, AccessibleObject parent, string id, RectangleF rect)
                {
                    dock = owner; this.parent = parent; this.id = id; this.rect = rect;
                }

                Action Act { get { Action a; return id != null && dock.acts.TryGetValue(id, out a) ? a : null; } }

                public override AccessibleObject Parent { get { return parent; } }
                public override AccessibleRole Role { get { return AccessibleRole.PushButton; } }
                public override Rectangle Bounds { get { return dock.IsDisposed ? Rectangle.Empty : dock.ToScreen(rect); } }
                public override string DefaultAction { get { return Act == null ? null : Lang.T("Tekan"); } }

                public override string Name
                {
                    get
                    {
                        RectangleF anchor;
                        string n = dock.LabelFor(id, out anchor);
                        if (n.Length > 0) return n;
                        var ic = dock.TrayById(id);
                        if (ic != null && !string.IsNullOrEmpty(ic.Tip)) return FirstLine(ic.Tip);
                        return id;
                    }
                }

                public override AccessibleStates State { get { return Act == null ? AccessibleStates.Unavailable : AccessibleStates.Focusable; } }

                public override void DoDefaultAction()
                {
                    var a = Act;
                    if (a == null || dock.IsDisposed) return;
                    dock.BeginInvoke(new Action(delegate { Run(a, id); }));
                }
            }
        }
    }
}
