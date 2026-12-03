using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace Deskmate
{
    // The task list itself: owner-drawn rows, no child controls. Only rows in view are painted,
    // so 500+ tasks cost the same as ten. Hover, completion and scrolling animate on one timer
    sealed class TaskView : KitControl, IWheelTarget
    {
        const int KTask = 0, KDoneHead = 1, KEmpty = 2;
        public const int CNone = 0, CCheck = 1, CStar = 2, CEdit = 3, CDelete = 4, CChevron = 5;

        sealed class Rw
        {
            public int Kind;
            public TodoItem Item;
            public TaskRow Info;
            public string Detail;
            public float InlineWidth, MetaExtra;
            public int Y, H;
        }

        struct Geo
        {
            public RectangleF Chevron, Circle, Star, Edit, Del;
            public float TitleLeft, Right;
        }

        readonly List<Rw> rows = new List<Rw>();
        int doneCount;
        bool doneOpen, showList, plainEmpty;
        string emptyTitle = "", emptySub = "";
        float total, scroll, scrollTarget;
        int rowWidth;
        string selId, hoverId;
        bool selHead;
        int hoverRow = -1, hoverCell;
        readonly Dictionary<string, float> hot = new Dictionary<string, float>();
        readonly Dictionary<string, float> check = new Dictionary<string, float>();
        readonly Timer anim = new Timer { Interval = 15 };
        DateTime lastStep;
        bool dragBar;
        // Row under a held left button: one tint deeper than hover until release
        string pressId;
        float dragGrab;
        Font strike, strikeBase;
        // Motion: rows glide from where they were (FLIP), new rows fade up, completions linger
        readonly Dictionary<string, float> offs = new Dictionary<string, float>();
        readonly Dictionary<string, float> appear = new Dictionary<string, float>();
        readonly Dictionary<string, float> pop = new Dictionary<string, float>();
        readonly HashSet<string> completing = new HashSet<string>();
        // Completion ritual (Anim.JuiceScale > 0): tick, then a strike sweep, then the row dissolves before the window commits
        readonly Dictionary<string, DateTime> completeUtc = new Dictionary<string, DateTime>();
        readonly RitualBurst burst = new RitualBurst();
        string burstId;
        const double CompleteStrikeAt = 0.22, CompleteFadeAt = 0.5, CompleteSecs = 0.74;
        const string HeadKey = "\u0001done", EmptyKey = "\u0001empty";

        public event Action<TodoItem> ToggleDone, ToggleStar, EditItem, DeleteItem, ToggleCollapse;
        public event Action<TodoItem, Point> ItemMenu;
        public event Action ToggleDoneSection;
        // true = up
        public event Action<TodoItem, bool> MoveItem;
        public event Action SelectionChanged;

        public TaskView()
        {
            AccessibleRole = AccessibleRole.List;
            anim.Tick += delegate { Step(); };
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                anim.Dispose();
                if (strike != null) strike.Dispose();
            }
            base.Dispose(disposing);
        }

        // ---------- data ----------

        public TodoItem Selected
        {
            get
            {
                if (selHead || selId == null) return null;
                foreach (var r in rows) if (r.Kind == KTask && r.Item.Id == selId) return r.Item;
                return null;
            }
        }

        public void Select(string id)
        {
            selId = id; selHead = false;
            Invalidate();
        }

        public int RowCount { get { return rows.Count; } }

        static string KeyOf(Rw r) { return r.Kind == KTask ? r.Item.Id : r.Kind == KDoneHead ? HeadKey : EmptyKey; }

        float Off(string key) { float v; return offs.TryGetValue(key, out v) ? v : 0f; }

        // 0 = not yet in, 1 = settled. Negative values are a stagger delay
        float Appear(string key) { float v; return appear.TryGetValue(key, out v) ? Ease.OutCubic(Math.Max(0f, v)) : 1f; }

        public void SetData(List<TaskRow> open, List<TodoItem> done, bool doneOpen, bool showList, string emptyTitle, string emptySub)
        {
            this.doneOpen = doneOpen; this.showList = showList; this.emptyTitle = emptyTitle; this.emptySub = emptySub;
            doneCount = done.Count;
            var was = new Dictionary<string, float>();
            foreach (var r in rows) was[KeyOf(r)] = r.Y + Off(KeyOf(r));
            bool first = rows.Count == 0 && !plainEmpty && !filled;
            filled = true;
            rows.Clear();
            foreach (var tr in open)
                rows.Add(new Rw { Kind = KTask, Item = tr.Item, Info = tr, Detail = tr.Item.Done ? "" : TaskInk.FirstLine(tr.Item.Notes) });
            plainEmpty = open.Count == 0 && done.Count == 0;
            if (open.Count == 0 && done.Count > 0)
                rows.Add(new Rw { Kind = KEmpty });
            if (done.Count > 0)
            {
                rows.Add(new Rw { Kind = KDoneHead });
                if (doneOpen)
                    foreach (var t in done)
                        rows.Add(new Rw { Kind = KTask, Item = t, Detail = "" });
            }
            LayoutRows(true);
            Settle(was, first);
            if (selId != null && !selHead && Find(selId) < 0) selId = null;
            if (selHead && doneCount == 0) selHead = false;
            ClampScroll();
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.Reorder, 0);
        }

        // A row's growth past its 100 % title (26) and detail (22) line boxes at a larger Windows text size
        static float TitleGrow(float s) { return KitInk.LineH(Ink.Text(14.5f * s), 26 * s, s) - 26 * s; }
        static float SubGrow(float s) { return KitInk.LineH(Ink.Text(12.5f * s), 22 * s, s) - 22 * s; }

        void LayoutRows(bool measure)
        {
            float s = Ui, y = 6 * s;
            rowWidth = Width;
            float titleGrow = TitleGrow(s), subGrow = SubGrow(s);
            bool reflow = Ink.TextScale > 1f;
            var titleFont = reflow && measure ? Ink.Text(14.5f * s) : null;
            var metaFont = reflow ? Ink.Small(11.5f * s) : null;
            float metaExtra = reflow ? KitInk.LineH(metaFont, 22 * s, s) + Ink.Sp4 * s : 0;
            foreach (var r in rows)
            {
                float h;
                if (r.Kind == KTask)
                {
                    if (titleFont != null) r.InlineWidth = MeasureInlineWidth(r, titleFont, metaFont, s);
                    r.MetaExtra = reflow && Width < r.InlineWidth ? metaExtra : 0;
                    h = (int)((r.Detail.Length == 0 ? 50 * s : 62 * s + subGrow) + titleGrow + r.MetaExtra);
                }
                else if (r.Kind == KDoneHead)
                {
                    y += 8 * s;
                    h = KitInk.ControlH(Ink.Semi(13f * s), (int)(40 * s), s);
                }
                else h = 120 * s + TaskInk.EmptyGrow(Ink.Semi(13.5f * s), "", 0, s);
                r.Y = (int)y;
                r.H = (int)h;
                y += h;
            }
            total = y + 12 * s;
        }

        static string ListLabel(TodoItem t)
        {
            string name = TaskLists.NameOf(t);
            return TaskLists.IsDefault(name) ? Lang.T(TaskLists.Default) : name;
        }

        static float DueWidth(string text, Font font, float s) { return KitInk.MeasureWidth(text, font) + 12 * s; }
        static float ListWidth(string text, Font font, float s)
        {
            return Math.Min(128 * s * Ink.TextScale, KitInk.MeasureWidth(text, font) + 4 * s);
        }

        float MeasureInlineWidth(Rw r, Font titleFont, Font metaFont, float s)
        {
            var t = r.Item;
            if (!t.Due.HasValue && !showList) return 0;
            var g = Geometry(r, 0);
            float width = KitInk.MeasureWidth(t.Title, titleFont);
            if (t.Due.HasValue) width += DueWidth(TaskInk.DueText(t.Due.Value), metaFont, s) + Ink.Sp8 * s;
            if (showList) width += ListWidth(ListLabel(t), metaFont, s) + 10 * s;
            return Width - g.Right + g.TitleLeft + width;
        }

        int Find(string id)
        {
            for (int i = 0; i < rows.Count; i++) if (rows[i].Kind == KTask && rows[i].Item.Id == id) return i;
            return -1;
        }

        int SelIndex()
        {
            if (selHead) { for (int i = 0; i < rows.Count; i++) if (rows[i].Kind == KDoneHead) return i; return -1; }
            return selId == null ? -1 : Find(selId);
        }

        // ---------- animation ----------

        bool filled;
        bool Animating { get { return !Anim.Reduced && IsHandleCreated && Visible; } }

        void Settle(Dictionary<string, float> was, bool first)
        {
            var live = new HashSet<string>();
            foreach (var r in rows) live.Add(KeyOf(r));
            foreach (var k in new List<string>(offs.Keys)) if (!live.Contains(k)) offs.Remove(k);
            foreach (var k in new List<string>(appear.Keys)) if (!live.Contains(k)) appear.Remove(k);
            completing.IntersectWith(live);
            if (!Animating) { offs.Clear(); appear.Clear(); return; }
            int fresh = 0;
            foreach (var r in rows)
            {
                string k = KeyOf(r);
                float old;
                if (was.TryGetValue(k, out old))
                {
                    float d = old - r.Y;
                    if (Math.Abs(d) > 0.5f) offs[k] = d; else offs.Remove(k);
                }
                else
                {
                    // On the first fill the rows cascade in; later, only the new ones fade up
                    appear[k] = first ? -Math.Min(0.6f, fresh * 0.07f) : 0f;
                    fresh++;
                }
            }
            if (offs.Count > 0 || appear.Count > 0) Kick();
        }

        // A fresh view: rows cascade in from the top instead of gliding from the last view
        public void PlayEnter()
        {
            offs.Clear();
            scroll = scrollTarget = 0;
            if (!Animating) { appear.Clear(); Invalidate(); return; }
            int n = 0;
            foreach (var r in rows)
            {
                if (r.Y > Height) break;
                appear[KeyOf(r)] = -Math.Min(0.6f, n++ * 0.06f);
            }
            Kick();
            Invalidate();
        }

        // The row stays put with its check filled until the window commits the change
        public void MarkCompleting(string id, bool on)
        {
            if (id == null) return;
            if (on)
            {
                completing.Add(id);
                if (Animating && !check.ContainsKey(id)) check[id] = 0f;
                if (Animating && Anim.JuiceScale > 0f)
                {
                    completeUtc[id] = DateTime.UtcNow;
                    burstId = id;
                    burst.Start(0.16, 0.5);
                }
                Kick();
            }
            else
            {
                completing.Remove(id);
                completeUtc.Remove(id);
                if (burstId == id) burst.Stop();
            }
            Invalidate();
        }

        public bool IsCompleting(string id) { return id != null && completing.Contains(id); }

        public void PopStar(string id)
        {
            if (id == null || !Animating) return;
            pop[id] = 0f;
            Kick();
        }

        // The check fill runs from the old state to the new one
        public void StartCheck(TodoItem t, bool wasDone)
        {
            if (Anim.Reduced) { check.Remove(t.Id); Invalidate(); return; }
            check[t.Id] = wasDone ? 1f : 0f;
            Kick();
        }

        float CheckAmt(TodoItem t)
        {
            float v;
            return check.TryGetValue(t.Id, out v) ? v : (t.Done ? 1f : 0f);
        }

        void Kick()
        {
            if (Anim.Reduced) return;
            lastStep = DateTime.UtcNow;
            if (!anim.Enabled) anim.Start();
        }

        void Step()
        {
            var now = DateTime.UtcNow;
            float dt = (float)Math.Min(60, (now - lastStep).TotalMilliseconds);
            lastStep = now;
            bool busy = false;
            foreach (var k in new List<string>(hot.Keys))
            {
                float target = (k == hoverId || (k == selId && !selHead)) ? 1f : 0f;
                float v = hot[k];
                v += Math.Sign(target - v) * dt / 130f;
                if ((target > v && hot[k] > target) || (target < v && hot[k] < target) || Math.Abs(target - v) < 0.001f) v = target;
                if (v <= 0f && target == 0f) hot.Remove(k); else { hot[k] = v; if (v != target) busy = true; }
            }
            foreach (var k in new List<string>(check.Keys))
            {
                int i = Find(k);
                float target = i >= 0 ? (rows[i].Item.Done || completing.Contains(k) ? 1f : 0f) : 1f;
                float v = check[k];
                v += Math.Sign(target - v) * dt / 240f;
                if (Math.Abs(target - v) < 0.001f || (target > check[k] && v > target) || (target < check[k] && v < target)) { check.Remove(k); }
                else { check[k] = v; busy = true; }
            }
            if (Math.Abs(scrollTarget - scroll) > 0.4f)
            {
                scroll += (scrollTarget - scroll) * (1f - (float)Math.Exp(-dt / 55f));
                if (Math.Abs(scrollTarget - scroll) <= 0.4f) scroll = scrollTarget; else busy = true;
            }
            float glide = 1f - (float)Math.Exp(-dt / (1000f * Anim.Response(0.07f)));
            foreach (var k in new List<string>(offs.Keys))
            {
                float v = offs[k] * (1f - glide);
                if (Math.Abs(v) < 0.5f) offs.Remove(k); else { offs[k] = v; busy = true; }
            }
            float fade = dt / (1000f * Anim.Response(0.22f));
            foreach (var k in new List<string>(appear.Keys))
            {
                float v = appear[k] + fade;
                if (v >= 1f) appear.Remove(k); else { appear[k] = v; busy = true; }
            }
            float popStep = dt / (1000f * Anim.Response(0.32f));
            foreach (var k in new List<string>(pop.Keys))
            {
                float v = pop[k] + popStep;
                if (v >= 1f) pop.Remove(k); else { pop[k] = v; busy = true; }
            }
            foreach (var kv in completeUtc) if ((now - kv.Value).TotalSeconds < CompleteSecs * Anim.Pace) busy = true;
            if (burst.Running(now)) busy = true;
            Invalidate();
            if (!busy) anim.Stop();
        }

        float HotAmt(string id)
        {
            float v;
            if (hot.TryGetValue(id, out v)) return v;
            return (id == hoverId || (id == selId && !selHead)) ? 1f : 0f;
        }

        void SetHover(string id, int row, int cell)
        {
            if (id != hoverId)
            {
                if (hoverId != null && !hot.ContainsKey(hoverId)) hot[hoverId] = 1f;
                if (id != null && !hot.ContainsKey(id)) hot[id] = 0f;
                hoverId = id;
                Kick();
                if (Anim.Reduced) { hot.Clear(); }
            }
            if (row != hoverRow || cell != hoverCell) { hoverRow = row; hoverCell = cell; Invalidate(); }
        }

        // ---------- scrolling ----------

        void ClampScroll()
        {
            float max = Math.Max(0, total - Height);
            scrollTarget = Math.Max(0, Math.Min(max, scrollTarget));
            scroll = Math.Max(0, Math.Min(max, scroll));
        }

        public void Wheel(int delta)
        {
            scrollTarget -= delta / 120f * 64 * Ui;
            ClampScroll();
            if (Anim.Reduced) scroll = scrollTarget; else Kick();
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e) { Wheel(e.Delta); }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (total > 0 && Width != rowWidth && Ink.TextScale > 1f)
            {
                LayoutRows(false);
                offs.Clear();
            }
            ClampScroll();
        }

        RectangleF Bar()
        {
            float s = Ui, max = total - Height;
            if (max <= 1 || Height <= 0) return RectangleF.Empty;
            float th = Math.Max(32 * s, Height * Height / total);
            float y = scroll / max * (Height - th - 8 * s) + 4 * s;
            float w = (dragBar || (Hovered && PointToClient(Cursor.Position).X > Width - 18 * s)) ? 7 * s : 4 * s;
            return new RectangleF(Width - w - 4 * s, y, w, th);
        }

        void Reveal(int i)
        {
            if (i < 0 || i >= rows.Count) return;
            var r = rows[i];
            float s = Ui;
            if (r.Y < scrollTarget + 4 * s) scrollTarget = r.Y - 4 * s;
            else if (r.Y + r.H > scrollTarget + Height - 4 * s) scrollTarget = r.Y + r.H - Height + 8 * s;
            ClampScroll();
            if (Anim.Reduced) scroll = scrollTarget; else Kick();
            Invalidate();
        }

        // ---------- geometry ----------

        Geo Geometry(Rw r, float top)
        {
            float s = Ui;
            var g = new Geo();
            float indent = r.Info != null ? r.Info.Depth * 32 * s : 0;
            float first = top + (r.Detail.Length > 0 ? 22 * s + TitleGrow(s) / 2 : (r.H - r.MetaExtra) / 2f);
            float d = 22 * s;
            g.Chevron = new RectangleF(8 * s + indent, first - 11 * s, 20 * s, 22 * s);
            g.Circle = new RectangleF(32 * s + indent, first - d / 2, d, d);
            g.TitleLeft = g.Circle.Right + 12 * s;
            float right = Width - 16 * s;
            float slot = 28 * s;
            g.Del = new RectangleF(right - slot, first - 14 * s, slot, 28 * s);
            g.Edit = new RectangleF(g.Del.Left - slot, g.Del.Top, slot, 28 * s);
            g.Star = new RectangleF(g.Edit.Left - slot, g.Del.Top, slot, 28 * s);
            g.Right = g.Star.Left - 8 * s;
            return g;
        }

        int RowAt(float y)
        {
            float c = y + scroll;
            int lo = 0, hi = rows.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                var r = rows[mid];
                if (c < r.Y) hi = mid - 1;
                else if (c >= r.Y + r.H) lo = mid + 1;
                else return mid;
            }
            return -1;
        }

        int CellAt(int index, Point p)
        {
            if (index < 0 || rows[index].Kind != KTask) return CNone;
            var r = rows[index];
            var g = Geometry(r, r.Y - scroll);
            if (r.Info != null && r.Info.HasChildren && g.Chevron.Contains(p)) return CChevron;
            var hit = RectangleF.Inflate(g.Circle, 6 * Ui, 6 * Ui);
            if (hit.Contains(p)) return CCheck;
            float amt = HotAmt(r.Item.Id);
            if (g.Del.Contains(p)) return CDelete;
            if (g.Edit.Contains(p)) return CEdit;
            if (g.Star.Contains(p)) return CStar;
            return CNone;
        }

        // ---------- painting ----------

        Font Strike(Font f)
        {
            if (strike == null || !ReferenceEquals(strikeBase, f))
            {
                if (strike != null) strike.Dispose();
                strike = new Font(f, FontStyle.Strikeout);
                strikeBase = f;
            }
            return strike;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            KitInk.Smooth(g);
            g.Clear(KitInk.Window);
            float s = Ui;
            SkiaKit.DrawDeskPaperPattern(g, e.ClipRectangle, s);
            // In Calm: Group one tone step off the canvas. In Tactile: stationery pad with ink edge and desk shadow.
            bool tactile = Ink.Tactile && !Ink.HighContrast;
            var card = tactile ? new RectangleF(0.75f * s, 0.75f * s, Width - 3f * s, Height - 3.5f * s) : new RectangleF(0, 0, Width, Height);
            SkiaKit.DrawPlateBox(g, card, Ink.RadiusCard * s, TaskInk.Card, shadow: tactile, offX: 1.5f * s, offY: 2.2f * s);
            var outerState = g.Save();
            g.SetClip(KitInk.Shape(card, Ink.RadiusCard * s));
            if (plainEmpty)
            {
                DrawEmpty(g, card, true);
                g.Restore(outerState);
                if (tactile) SkiaKit.DrawSquircleBox(g, card, Ink.RadiusCard * s, Color.Empty, KitInk.InkEdge, 1.5f * s);
                return;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                string key = KeyOf(r);
                float a = Appear(key);
                float top = r.Y - scroll + Off(key) + (1f - a) * 10 * s;
                if (top + r.H < e.ClipRectangle.Top) continue;
                // Gliding rows can sit out of order for a moment, so no early break
                if (top > e.ClipRectangle.Bottom) continue;
                if (r.Kind == KEmpty) DrawEmpty(g, new RectangleF(0, top, Width, r.H), false);
                else if (r.Kind == KDoneHead) DrawDoneHead(g, r, top, i);
                else DrawTask(g, r, top, i);
                // Fading in is a veil of the card over the row: the card is one flat tone
                if (a < 1f) g.FillRectangle(KitInk.BrushOf(Color.FromArgb((int)(255 * (1f - a)), TaskInk.Card)), 0, top, Width, r.H);
            }
            var bar = Bar();
            if (!bar.IsEmpty) SkiaKit.DrawSquircleBox(g, bar, bar.Width / 2f, TaskInk.Fade(TaskInk.Card, KitInk.Text, dragBar ? 0.4f : 0.22f));
            int at = SelIndex();
            if (at >= 0)
            {
                var r = rows[at];
                Ring(g, RowRect(r.Y - scroll + Off(KeyOf(r)), r.H), TaskInk.RowRadius(RowInset, s));
            }
            g.Restore(outerState);
            if (tactile) SkiaKit.DrawSquircleBox(g, card, Ink.RadiusCard * s, Color.Empty, KitInk.InkEdge, 1.5f * s);
        }

        // Row highlights sit inside the card by this much, so their corners nest in the card's
        float RowInset { get { return 6 * Ui; } }
        RectangleF RowRect(float top, float h) { float i = RowInset; return new RectangleF(i, top + 2 * Ui, Width - 2 * i, h - 4 * Ui); }

        void DrawEmpty(Graphics g, RectangleF area, bool big)
        {
            float s = Ui;
            float box = (big ? 44 : 32) * s;
            float cx = area.X + area.Width / 2f;
            var ft = Ink.Semi((big ? 15f : 13.5f) * s);
            float cy = area.Y + (area.Height - (big ? 54 : 30) * s - (big ? TaskInk.EmptyGrow(ft, emptySub, area.Width - Ink.Sp32 * s, s) : 0)) / 2f;
            var tile = TaskInk.EmptyTile(g, cx, cy, box, TaskInk.Card, null, s);
            float d = box * 0.46f;
            var ring = new RectangleF(cx - d / 2, cy - d / 2, d, d);
            float stroke = Math.Max(1.6f, box * 0.045f);
            SkiaKit.DrawCircleCheck(g, ring, stroke, KitInk.Accent, 0f, Color.Empty, 1f, stroke, KitInk.Accent);
            float ty = tile.Bottom + Ink.Sp12 * s;
            float tx = area.X + Ink.Sp16 * s, tw = area.Width - Ink.Sp32 * s;
            TaskInk.EmptyText(g, emptyTitle, ft, big ? emptySub : "", tx, tw, ty, s);
        }

        void DrawDoneHead(Graphics g, Rw r, float top, int index)
        {
            float s = Ui;
            bool sel = selHead, hov = hoverRow == index;
            var pill = RowRect(top, r.H);
            Color bg = sel ? TaskInk.RowSelected : hov ? TaskInk.RowHover : TaskInk.Card;
            if (bg != TaskInk.Card || (sel && Ink.HighContrast))
                SkiaKit.DrawSquircleBox(g, pill, TaskInk.RowRadius(RowInset, s), bg != TaskInk.Card ? bg : Color.Empty, sel && Ink.HighContrast ? KitInk.Focus : Color.Empty, 1.5f);
            KitInk.Draw(g, doneOpen ? "\uE70D" : "\uE76C", Ink.Icons(12f * s), KitInk.Sub, new RectangleF(10 * s, top, 24 * s, r.H), ContentAlignment.MiddleCenter);
            KitInk.Draw(g, Lang.T("Selesai") + " (" + doneCount.ToString(CultureInfo.InvariantCulture) + ")", Ink.Semi(13f * s), KitInk.Sub, new RectangleF(40 * s, top, Width - 60 * s, r.H), ContentAlignment.MiddleLeft);
        }

        void DrawTask(Graphics g, Rw r, float top, int index)
        {
            float s = Ui;
            var t = r.Item;
            bool sel = !selHead && t.Id == selId;
            float amt = HotAmt(t.Id);
            var pill = RowRect(top, r.H);
            Color bg = pressId == t.Id ? TaskInk.RowPressed : sel ? TaskInk.RowSelected : TaskInk.Fade(TaskInk.Card, TaskInk.RowHover, amt);
            if (bg != TaskInk.Card || ((sel || pressId == t.Id) && Ink.HighContrast))
                SkiaKit.DrawSquircleBox(g, pill, TaskInk.RowRadius(RowInset, s), bg != TaskInk.Card ? bg : Color.Empty, (sel || pressId == t.Id) && Ink.HighContrast ? KitInk.Focus : Color.Empty, 1.5f);
            var geo = Geometry(r, top);
            float first = geo.Circle.Y + geo.Circle.Height / 2f;
            bool cellHere = hoverRow == index;

            // Subtask chevron
            if (r.Info != null && r.Info.HasChildren)
            {
                bool open = !collapsedLookup(t.Id);
                KitInk.Draw(g, open ? "\uE70D" : "\uE76C", Ink.Icons(11f * s), cellHere && hoverCell == CChevron ? KitInk.Text : KitInk.Sub, geo.Chevron, ContentAlignment.MiddleCenter);
            }

            // Circle with a fill that grows from the middle
            float raw = CheckAmt(t);
            bool closing = completing.Contains(t.Id);
            if (closing && !check.ContainsKey(t.Id)) raw = 1f;
            double since = -1;
            DateTime began;
            if (closing && Anim.JuiceScale > 0f && completeUtc.TryGetValue(t.Id, out began)) since = (DateTime.UtcNow - began).TotalSeconds / Anim.Pace;
            float p = Ease.OutCubic(raw);
            bool onCircle = cellHere && hoverCell == CCheck;
            var circle = geo.Circle;
            // A small pop while the check fills
            if (raw > 0f && raw < 1f)
            {
                float grow = circle.Width * 0.09f * (float)Math.Sin(Math.PI * raw);
                circle = RectangleF.Inflate(circle, grow, grow);
            }
            Color ring = TaskInk.Fade(onCircle ? KitInk.Sub : KitInk.Faint, KitInk.Accent, p);
            float stroke = 1.8f * s;
            float checkFrac = p > 0f ? Math.Max(0f, (p - 0.35f) / 0.65f) : (onCircle ? 1f : 0f);
            SkiaKit.DrawCircleCheck(g, circle, stroke, ring, p, KitInk.Accent, checkFrac, p > 0f ? 2f * s : 1.8f * s, p > 0f ? KitInk.OnAccent : KitInk.Faint);
            var burstNow = DateTime.UtcNow;
            if (burstId == t.Id && burst.Running(burstNow))
            {
                for (int i = 0; i < burst.Count; i++)
                {
                    BurstDot d;
                    if (!burst.Dot(burstNow, i, out d)) continue;
                    float dist = circle.Width / 2f + 16f * s * burst.Amp * d.Reach, dr = d.Radius * s;
                    g.FillEllipse(KitInk.BrushOf(Ink.A(burst.Tint(i), d.Alpha)), circle.X + circle.Width / 2f + (float)Math.Cos(d.Angle) * dist - dr, circle.Y + circle.Height / 2f + (float)Math.Sin(d.Angle) * dist - dr, dr * 2, dr * 2);
                }
            }

            // Right edge: star, edit, delete. Hover squircles nest inside the row (control radius minus the inset)
            float slotRadius = Ink.RadiusControl * s - 3 * s;
            Color slotHover = Ink.Mix(bg, KitInk.Text, 0.10f);
            bool shown = amt > 0.02f;
            Color fg = TaskInk.Fade(bg, KitInk.Sub, amt);
            if (shown || t.Star)
            {
                bool hs = cellHere && hoverCell == CStar;
                if (hs) SkiaKit.DrawSquircleBox(g, RectangleF.Inflate(geo.Star, -1 * s, -1 * s), slotRadius, slotHover);
                Color sc = t.Star ? KitInk.Accent : (hs ? KitInk.Text : fg);
                float pv;
                if (pop.TryGetValue(t.Id, out pv))
                {
                    // The star swells and settles when it is toggled
                    float k = 1f + 0.38f * (float)Math.Sin(Math.PI * Ease.OutCubic(pv));
                    var keep = g.Transform;
                    float cx = geo.Star.X + geo.Star.Width / 2f, cy = geo.Star.Y + geo.Star.Height / 2f;
                    g.TranslateTransform(cx, cy);
                    g.ScaleTransform(k, k);
                    g.TranslateTransform(-cx, -cy);
                    KitInk.Draw(g, t.Star ? "\uE735" : "\uE734", Ink.Icons(15f * s), sc, geo.Star, ContentAlignment.MiddleCenter);
                    g.Transform = keep;
                    keep.Dispose();
                }
                else KitInk.Draw(g, t.Star ? "\uE735" : "\uE734", Ink.Icons(15f * s), sc, geo.Star, ContentAlignment.MiddleCenter);
            }
            if (shown)
            {
                bool he = cellHere && hoverCell == CEdit, hd = cellHere && hoverCell == CDelete;
                if (he) SkiaKit.DrawSquircleBox(g, RectangleF.Inflate(geo.Edit, -1 * s, -1 * s), slotRadius, slotHover);
                if (hd) SkiaKit.DrawSquircleBox(g, RectangleF.Inflate(geo.Del, -1 * s, -1 * s), slotRadius, Ink.Mix(bg, Ink.Base.Negative, 0.14f));
                KitInk.Draw(g, "\uE70F", Ink.Icons(15f * s), he ? KitInk.Text : fg, geo.Edit, ContentAlignment.MiddleCenter);
                KitInk.Draw(g, "\uE74D", Ink.Icons(15f * s), hd ? Ink.Base.Negative : fg, geo.Del, ContentAlignment.MiddleCenter);
            }

            // Due chip, then the list label when several lists share the view
            bool stacked = r.MetaExtra > 0;
            float titleGrow = TitleGrow(s), th = 26 * s + titleGrow;
            float detailTop = first + 8 * s + titleGrow / 2;
            float detailH = r.Detail.Length == 0 ? 0 : 22 * s + SubGrow(s);
            float right = stacked ? Width - 24 * s : geo.Right;
            var fChip = Ink.Small(11.5f * s);
            float chipH = KitInk.LineH(fChip, 22 * s, s);
            float metaY = stacked ? (detailH > 0 ? detailTop + detailH : first + th / 2) + Ink.Sp4 * s : first - chipH / 2;
            if (t.Due.HasValue && (!stacked || right > geo.TitleLeft))
            {
                bool late = TaskInk.Overdue(t);
                string ds = TaskInk.DueText(t.Due.Value);
                float w = DueWidth(ds, fChip, s);
                if (stacked) w = Math.Min(w, right - geo.TitleLeft);
                var chip = new RectangleF(right - w, metaY, w, chipH);
                // Calm chips: overdue in soft coral, today in the accent, later neutral, done faded
                Color fill, ink;
                if (t.Done) { fill = Ink.Mix(bg, KitInk.Text, 0.05f); ink = KitInk.Faint; }
                else if (late) { fill = Ink.Mix(bg, Ink.Base.Negative, 0.14f); ink = Ink.Base.Negative; }
                else if (t.Due.Value.Date == DateTime.Today) { fill = TaskInk.Wash(bg, 0.16f); ink = KitInk.Accent; }
                else { fill = Ink.Mix(bg, KitInk.Text, 0.07f); ink = KitInk.Sub; }
                SkiaKit.DrawSquircleBox(g, chip, chip.Height / 2f, fill, Ink.Tactile && !Ink.HighContrast ? (late ? Ink.Base.Negative : KitInk.InkEdge) : Color.Empty, 1f * s);
                KitInk.Draw(g, ds, fChip, ink, chip, ContentAlignment.MiddleCenter);
                right = chip.Left - Ink.Sp8 * s;
            }
            if (showList)
            {
                string ln = ListLabel(t);
                float w = ListWidth(ln, fChip, s);
                if (stacked) w = Math.Min(w, right - geo.TitleLeft);
                if (stacked ? w > 0 : right - w > geo.TitleLeft + 80 * s)
                {
                    KitInk.Draw(g, ln, fChip, t.Done ? KitInk.Faint : KitInk.Sub, new RectangleF(right - w, metaY, w, chipH), ContentAlignment.MiddleRight);
                    right -= w + 10 * s;
                }
            }

            // Title and the first line of the details
            var fTitle = Ink.Text(14.5f * s);
            float tw = Math.Max(20, (stacked ? geo.Right : right) - geo.TitleLeft);
            bool struck = t.Done || (closing && p > 0.5f && since < 0);
            Color titleInk = t.Done ? KitInk.Faint : closing ? TaskInk.Fade(KitInk.Text, KitInk.Faint, p) : KitInk.Text;
            KitInk.Draw(g, t.Title, struck ? Strike(fTitle) : fTitle, titleInk, new RectangleF(geo.TitleLeft, first - th / 2, tw, th), ContentAlignment.MiddleLeft);
            if (since > CompleteStrikeAt && !t.Done)
            {
                float textW = TextRenderer.MeasureText(t.Title, fTitle, new Size(int.MaxValue, 1000), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
                float reach = Math.Min(tw, textW) * Ease.OutCubic((float)((since - CompleteStrikeAt) / 0.22));
                g.DrawLine(KitInk.PenOf(titleInk, 1.5f * s), geo.TitleLeft, first, geo.TitleLeft + reach, first);
            }
            if (detailH > 0)
                KitInk.Draw(g, r.Detail, Ink.Text(12.5f * s), KitInk.Sub, new RectangleF(geo.TitleLeft, detailTop, Math.Max(20, Width - geo.TitleLeft - 24 * s), detailH), ContentAlignment.MiddleLeft);
            if (since > CompleteFadeAt)
                TaskInk.Pill(g, pill, TaskInk.RowRadius(RowInset, s), Ink.A(Color.FromArgb(255, bg), Ease.InOutCubic((float)((since - CompleteFadeAt) / 0.22))));
        }

        // Window owns the collapsed set; the view asks it
        public Func<string, bool> IsCollapsed;
        bool collapsedLookup(string id) { return IsCollapsed != null && IsCollapsed(id); }

        // ---------- mouse ----------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragBar)
            {
                float max = total - Height, s = Ui, th = Bar().Height;
                float frac = (e.Y - dragGrab - 4 * s) / Math.Max(1, Height - th - 8 * s);
                scrollTarget = scroll = Math.Max(0, Math.Min(max, frac * max));
                Invalidate();
                return;
            }
            int i = RowAt(e.Y);
            int cell = CellAt(i, e.Location);
            string id = i >= 0 && rows[i].Kind == KTask ? rows[i].Item.Id : null;
            SetHover(id, i, cell);
            bool onBar = !Bar().IsEmpty && e.X > Width - 18 * Ui;
            Cursor = onBar ? Cursors.Default : (cell != CNone || (i >= 0 && rows[i].Kind == KDoneHead)) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            SetHover(null, -1, CNone);
            if (pressId != null) { pressId = null; Invalidate(); }
            Cursor = Cursors.Default;
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            var bar = Bar();
            if (e.Button == MouseButtons.Left && !bar.IsEmpty && e.X > Width - 18 * Ui)
            {
                if (!bar.Contains(e.Location)) { dragGrab = bar.Height / 2; }
                else dragGrab = e.Y - bar.Y;
                dragBar = true;
                Capture = true;
                OnMouseMove(e);
                return;
            }
            int i = RowAt(e.Y);
            if (i < 0) return;
            var r = rows[i];
            if (r.Kind == KDoneHead)
            {
                SelectRow(i);
                if (e.Button == MouseButtons.Left && ToggleDoneSection != null) ToggleDoneSection();
                return;
            }
            if (r.Kind != KTask) return;
            var t = r.Item;
            SelectRow(i);
            if (e.Button == MouseButtons.Right)
            {
                if (ItemMenu != null) ItemMenu(t, PointToScreen(e.Location));
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            int cell = CellAt(i, e.Location);
            if (cell == CNone && e.Clicks == 1) { pressId = t.Id; Invalidate(); }
            if (e.Clicks > 1 && cell == CNone) { if (EditItem != null) EditItem(t); return; }
            if (cell == CCheck && ToggleDone != null) ToggleDone(t);
            else if (cell == CStar && ToggleStar != null) ToggleStar(t);
            else if (cell == CEdit && EditItem != null) EditItem(t);
            else if (cell == CDelete && DeleteItem != null) DeleteItem(t);
            else if (cell == CChevron && ToggleCollapse != null) ToggleCollapse(t);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragBar) { dragBar = false; Capture = false; Invalidate(); }
            if (pressId != null) { pressId = null; Invalidate(); }
            base.OnMouseUp(e);
        }

        void SelectRow(int i)
        {
            var r = rows[i];
            bool head = r.Kind == KDoneHead;
            string id = r.Kind == KTask ? r.Item.Id : null;
            if (head == selHead && id == selId) return;
            if (selId != null && !hot.ContainsKey(selId)) hot[selId] = 1f;
            selHead = head; selId = id;
            Kick();
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.Focus, i);
            AccessibilityNotifyClients(AccessibleEvents.Selection, i);
            if (SelectionChanged != null) SelectionChanged();
        }

        // ---------- keyboard ----------

        protected override bool IsInputKey(Keys key)
        {
            switch (key & Keys.KeyCode)
            {
                case Keys.Up: case Keys.Down: case Keys.Left: case Keys.Right: case Keys.PageUp: case Keys.PageDown:
                case Keys.Home: case Keys.End: case Keys.Enter: case Keys.Delete: case Keys.Space: case Keys.F2:
                    return true;
            }
            return base.IsInputKey(key);
        }

        // From the add box: first row gets the selection
        public void FocusFirst()
        {
            Focus();
            if (SelIndex() < 0) for (int i = 0; i < rows.Count; i++) if (rows[i].Kind != KEmpty) { SelectRow(i); Reveal(i); break; }
        }

        int Step(int from, int dir)
        {
            for (int i = from + dir; i >= 0 && i < rows.Count; i += dir) if (rows[i].Kind != KEmpty) return i;
            return from;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int at = SelIndex();
            var cur = at >= 0 ? rows[at] : null;
            var t = cur != null && cur.Kind == KTask ? cur.Item : null;
            int to = -2;
            if (e.Alt && (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down))
            {
                if (t != null && MoveItem != null) MoveItem(t, e.KeyCode == Keys.Up);
                e.Handled = true; e.SuppressKeyPress = true;
                return;
            }
            switch (e.KeyCode)
            {
                case Keys.Down: to = at < 0 ? Step(-1, 1) : Step(at, 1); break;
                case Keys.Up: to = at < 0 ? Step(rows.Count, -1) : Step(at, -1); break;
                case Keys.PageDown: to = at < 0 ? 0 : Math.Min(rows.Count - 1, at + 6); break;
                case Keys.PageUp: to = at < 0 ? 0 : Math.Max(0, at - 6); break;
                case Keys.Home: to = Step(-1, 1); break;
                case Keys.End: to = Step(rows.Count, -1); break;
                case Keys.Left:
                    if (t != null && cur.Info != null && cur.Info.HasChildren && !collapsedLookup(t.Id)) { if (ToggleCollapse != null) ToggleCollapse(t); }
                    else if (t != null && cur.Info != null && cur.Info.Depth > 0) for (int i = at - 1; i >= 0; i--) if (rows[i].Info != null && rows[i].Info.Depth == 0) { to = i; break; }
                    break;
                case Keys.Right:
                    if (t != null && cur.Info != null && cur.Info.HasChildren && collapsedLookup(t.Id) && ToggleCollapse != null) ToggleCollapse(t);
                    break;
                case Keys.Space:
                    if (t != null && ToggleDone != null) ToggleDone(t);
                    else if (cur != null && cur.Kind == KDoneHead && ToggleDoneSection != null) ToggleDoneSection();
                    break;
                case Keys.Enter:
                case Keys.F2:
                    if (t != null && EditItem != null) EditItem(t);
                    else if (cur != null && cur.Kind == KDoneHead && ToggleDoneSection != null) ToggleDoneSection();
                    break;
                case Keys.Delete:
                    if (t != null && DeleteItem != null) DeleteItem(t);
                    break;
                case Keys.Apps:
                    if (t != null && ItemMenu != null) ItemMenu(t, PointToScreen(new Point((int)(60 * Ui), (int)(cur.Y - scroll + cur.H))));
                    break;
                case Keys.F10:
                    if (e.Shift && t != null && ItemMenu != null) ItemMenu(t, PointToScreen(new Point((int)(60 * Ui), (int)(cur.Y - scroll + cur.H))));
                    break;
            }
            if (to >= 0 && to < rows.Count) { SelectRow(to); Reveal(to); }
            if (e.KeyCode != Keys.Tab) { e.Handled = true; e.SuppressKeyPress = true; }
        }

        // ---------- accessibility ----------

        protected override AccessibleObject CreateAccessibilityInstance() { return new Access(this); }

        class Access : ControlAccessibleObject
        {
            readonly TaskView owner;
            public Access(TaskView owner) : base(owner) { this.owner = owner; }
            public override AccessibleRole Role { get { return AccessibleRole.List; } }
            public override int GetChildCount() { return owner.rows.Count; }
            public override AccessibleObject GetChild(int i) { return i >= 0 && i < owner.rows.Count ? new Item(owner, i) : null; }
            public override AccessibleObject GetFocused() { int i = owner.SelIndex(); return owner.Focused && i >= 0 ? GetChild(i) : null; }
            public override AccessibleObject GetSelected() { int i = owner.SelIndex(); return i >= 0 ? GetChild(i) : null; }
        }

        class Item : AccessibleObject
        {
            readonly TaskView owner;
            readonly int index;
            public Item(TaskView owner, int index) { this.owner = owner; this.index = index; }
            Rw R { get { return owner.rows[index]; } }
            public override string Name
            {
                get
                {
                    var r = R;
                    if (r.Kind == KDoneHead) return Lang.T("Selesai") + " (" + owner.doneCount + ")";
                    if (r.Kind == KEmpty) return owner.emptyTitle;
                    string n = r.Item.Title;
                    if (r.Item.Due.HasValue) n += ", " + TaskInk.DueText(r.Item.Due.Value);
                    if (r.Item.Star) n += ", " + Lang.T("berbintang");
                    return n;
                }
            }
            public override AccessibleRole Role { get { return R.Kind == KTask ? AccessibleRole.CheckButton : R.Kind == KDoneHead ? AccessibleRole.ButtonDropDown : AccessibleRole.StaticText; } }
            public override AccessibleObject Parent { get { return owner.AccessibilityObject; } }
            public override AccessibleStates State
            {
                get
                {
                    var r = R;
                    var st = AccessibleStates.Selectable | AccessibleStates.Focusable;
                    if (index == owner.SelIndex()) st |= AccessibleStates.Selected;
                    if (r.Kind == KTask && r.Item.Done) st |= AccessibleStates.Checked;
                    if (r.Kind == KDoneHead) st |= owner.doneOpen ? AccessibleStates.Expanded : AccessibleStates.Collapsed;
                    return st;
                }
            }
            public override Rectangle Bounds { get { var r = R; return owner.RectangleToScreen(new Rectangle(0, (int)(r.Y - owner.scroll), owner.Width, r.H)); } }
            public override string DefaultAction { get { return R.Kind == KTask ? Lang.T("Tandai selesai") : Lang.T("Buka"); } }
            public override void DoDefaultAction()
            {
                var r = R;
                if (r.Kind == KTask && owner.ToggleDone != null) owner.ToggleDone(r.Item);
                else if (r.Kind == KDoneHead && owner.ToggleDoneSection != null) owner.ToggleDoneSection();
            }
        }
    }
}
