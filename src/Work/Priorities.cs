using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace Deskmate
{
    public sealed class PriorityItem
    {
        public string Title;
        public bool Done;
    }

    partial class Island
    {
        readonly List<PriorityItem> priorities = new List<PriorityItem>();
        string prioritiesDate = "";
        bool prioritiesLoaded;

        static string SanitizePriorityTitle(string title)
        {
            if (string.IsNullOrEmpty(title)) return "";
            return title.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
        }

        static string EscapePriorityField(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("|", "\\|").Replace(";", "\\;");
        }

        static List<string> SplitEscaped(string input, char sep)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(input)) return result;
            var sb = new StringBuilder();
            bool esc = false;
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];
                if (esc)
                {
                    sb.Append(c);
                    esc = false;
                }
                else if (c == '\\')
                {
                    sb.Append(c);
                    esc = true;
                }
                else if (c == sep)
                {
                    result.Add(sb.ToString());
                    sb.Length = 0;
                }
                else
                {
                    sb.Append(c);
                }
            }
            result.Add(sb.ToString());
            return result;
        }

        static string UnescapePriorityField(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            bool esc = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (esc)
                {
                    sb.Append(c);
                    esc = false;
                }
                else if (c == '\\')
                {
                    esc = true;
                }
                else
                {
                    sb.Append(c);
                }
            }
            if (esc) sb.Append('\\');
            return sb.ToString();
        }

        void EnsurePrioritiesLoaded()
        {
            if (prioritiesLoaded) return;
            prioritiesLoaded = true;
            priorities.Clear();
            if (settings == null) return;

            prioritiesDate = settings.Get("priorities.date", "") ?? "";
            string raw = settings.Get("priorities.items", "") ?? "";
            if (raw.Length > 0)
            {
                var entries = SplitEscaped(raw, ';');
                for (int i = 0; i < entries.Count && priorities.Count < 3; i++)
                {
                    string entry = entries[i];
                    if (string.IsNullOrEmpty(entry)) continue;
                    var parts = SplitEscaped(entry, '|');
                    if (parts.Count < 2) continue;
                    bool done = parts[0] == "1";
                    string title = SanitizePriorityTitle(UnescapePriorityField(parts[1]));
                    if (title.Length > 0)
                        priorities.Add(new PriorityItem { Title = title, Done = done });
                }
            }

            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (prioritiesDate != today)
            {
                var carried = new List<PriorityItem>();
                for (int i = 0; i < priorities.Count && carried.Count < 3; i++)
                {
                    if (!priorities[i].Done)
                        carried.Add(priorities[i]);
                }
                priorities.Clear();
                priorities.AddRange(carried);
                prioritiesDate = today;
                SavePriorities();
            }
        }

        void SavePriorities()
        {
            if (settings == null) return;
            var encoded = new List<string>(priorities.Count);
            for (int i = 0; i < priorities.Count; i++)
            {
                var item = priorities[i];
                string t = EscapePriorityField(SanitizePriorityTitle(item.Title));
                if (t.Length == 0) continue;
                encoded.Add((item.Done ? "1" : "0") + "|" + t);
            }
            settings.Set("priorities.date", prioritiesDate ?? DateTime.Now.ToString("yyyy-MM-dd"));
            settings.Set("priorities.items", string.Join(";", encoded.ToArray()));
            settings.Save();
        }

        public int PriorityCount
        {
            get { EnsurePrioritiesLoaded(); return priorities.Count; }
        }

        public int PriorityDoneCount
        {
            get
            {
                EnsurePrioritiesLoaded();
                int c = 0;
                for (int i = 0; i < priorities.Count; i++)
                    if (priorities[i].Done) c++;
                return c;
            }
        }

        public bool PrioritiesAllDone
        {
            get { return PriorityCount > 0 && PriorityDoneCount == PriorityCount; }
        }

        public bool GetPriority(int index, out string title, out bool done)
        {
            EnsurePrioritiesLoaded();
            if (index < 0 || index >= priorities.Count)
            {
                title = "";
                done = false;
                return false;
            }
            title = priorities[index].Title;
            done = priorities[index].Done;
            return true;
        }

        public bool AddPriority(string title)
        {
            EnsurePrioritiesLoaded();
            string clean = SanitizePriorityTitle(title);
            if (clean.Length == 0 || priorities.Count >= 3) return false;
            priorities.Add(new PriorityItem { Title = clean, Done = false });
            SavePriorities();
            Kick();
            return true;
        }

        public bool TogglePriority(int index)
        {
            EnsurePrioritiesLoaded();
            if (index < 0 || index >= priorities.Count) return false;
            bool wasDone = priorities[index].Done;
            priorities[index].Done = !wasDone;
            if (!wasDone && priorities[index].Done)
            {
                RecordTaskDoneXp(35);
                PriorityTick(index);
                if (PrioritiesAllDone)
                {
                    if (!Anim.Reduced) celebrateUtc = DateTime.UtcNow;
                    GrantProductivityXp(50);
                    UnlockComboBadge("priority_sweep");
                    ShowInfo('\uE73E', Lang.T("Prioritas hari ini tuntas!"), "+50 XP", true);
                }
            }
            SavePriorities();
            Kick();
            return true;
        }

        public void RemovePriority(int index)
        {
            EnsurePrioritiesLoaded();
            if (index < 0 || index >= priorities.Count) return;
            priorities.RemoveAt(index);
            SavePriorities();
            Kick();
        }

        public void StartFocusOnPriority(int index)
        {
            EnsurePrioritiesLoaded();
            if (index < 0 || index >= priorities.Count) return;
            SetFocusTask(priorities[index].Title);
            StartFocus(25);
        }

        public void PromptAddPriority()
        {
            EnsurePrioritiesLoaded();
            if (priorities.Count >= 3)
            {
                ShowInfo('\0', Lang.T("Maksimal 3 prioritas aktif"), "", true);
                return;
            }

            if (todos == null) todos = TodoFile.Load();
            var suggestions = new List<string>();
            if (todos != null)
            {
                for (int i = 0; i < todos.Count && suggestions.Count < 4; i++)
                {
                    if (!todos[i].Done && !string.IsNullOrEmpty(todos[i].Title))
                        suggestions.Add(todos[i].Title);
                }
            }
            if (tasks != null && suggestions.Count < 4)
            {
                for (int i = 0; i < tasks.Count && suggestions.Count < 4; i++)
                {
                    if (!string.IsNullOrEmpty(tasks[i].Title) && !suggestions.Contains(tasks[i].Title))
                        suggestions.Add(tasks[i].Title);
                }
            }

            using (var dlg = new PriorityPromptDialog(suggestions))
            {
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    AddPriority(dlg.EnteredTitle);
                }
            }
        }

        public void PickFocusTaskMenu()
        {
            EnsurePrioritiesLoaded();
            if (todos == null) todos = TodoFile.Load();

            var menu = new ContextMenuStrip();
            bool any = false;

            for (int i = 0; i < priorities.Count; i++)
            {
                if (priorities[i].Done) continue;
                string title = priorities[i].Title;
                var item = new ToolStripMenuItem(title);
                item.Click += delegate { SetFocusTask(title); };
                menu.Items.Add(item);
                any = true;
            }

            if (todos != null)
            {
                for (int i = 0; i < todos.Count; i++)
                {
                    if (todos[i].Done || string.IsNullOrEmpty(todos[i].Title)) continue;
                    string title = todos[i].Title;
                    var item = new ToolStripMenuItem(title);
                    item.Click += delegate { SetFocusTask(title); };
                    menu.Items.Add(item);
                    any = true;
                }
            }

            if (tasks != null)
            {
                for (int i = 0; i < tasks.Count; i++)
                {
                    if (string.IsNullOrEmpty(tasks[i].Title)) continue;
                    string title = tasks[i].Title;
                    var item = new ToolStripMenuItem(title);
                    item.Click += delegate { SetFocusTask(title); };
                    menu.Items.Add(item);
                    any = true;
                }
            }

            if (any) menu.Items.Add(new ToolStripSeparator());
            var addItem = new ToolStripMenuItem("+ " + Lang.T("Tambah Prioritas"));
            addItem.Click += delegate { BeginInvoke(new Action(PromptAddPriority)); };
            menu.Items.Add(addItem);
            var clearItem = new ToolStripMenuItem(Lang.T("Tanpa tugas"));
            clearItem.Click += delegate { ClearFocusTask(); };
            menu.Items.Add(clearItem);

            ShowIslandMenu(menu);
        }

        sealed class PriorityPromptDialog : KitWindow
        {
            readonly Label lbl = new Label { AutoSize = false, UseMnemonic = false };
            readonly KitText input = new KitText { BorderStyle = BorderStyle.None };
            readonly Panel inputWell = new Panel();
            readonly KitButton addBtn = new KitButton { Primary = true };
            readonly KitButton cancelBtn = new KitButton();
            readonly List<KitButton> chips = new List<KitButton>();
            bool layingOut;
            public string EnteredTitle { get { return input.Text; } }

            public PriorityPromptDialog(List<string> suggestions)
            {
                Text = Lang.T("Tambah Prioritas");
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                StartPosition = FormStartPosition.CenterScreen;
                ShowInTaskbar = false;
                TopMost = true;
                AutoScroll = true;

                lbl.Text = Lang.T("Fokus utama hari ini:");
                Controls.Add(lbl);
                input.AccessibleName = lbl.Text;
                inputWell.Controls.Add(input);
                inputWell.Paint += delegate(object sender, PaintEventArgs e)
                {
                    KitInk.Smooth(e.Graphics);
                    var r = new RectangleF(0.75f, 0.75f, inputWell.Width - 1.5f, inputWell.Height - 1.5f);
                    float rad = Math.Min(Ink.RadiusControl * Ui, r.Height / 2f);
                    Color edge = input.Focused ? KitInk.Focus : Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : KitInk.Line;
                    float ew = (input.Focused ? 1.6f : Ink.Tactile && !Ink.HighContrast ? 1.3f : 1f) * Ui;
                    SkiaKit.DrawSquircleBox(e.Graphics, r, rad, KitInk.Group, edge, ew);
                };
                input.GotFocus += delegate { inputWell.Invalidate(); };
                input.LostFocus += delegate { inputWell.Invalidate(); };
                Controls.Add(inputWell);

                if (suggestions != null)
                {
                    foreach (string s in suggestions)
                    {
                        string title = s;
                        var chip = new KitButton { Text = s.Length > 24 ? s.Substring(0, 22) + "…" : s, AccessibleName = s };
                        chip.Click += delegate
                        {
                            input.Text = title;
                            DialogResult = DialogResult.OK;
                            Close();
                        };
                        chips.Add(chip);
                        Controls.Add(chip);
                    }
                }

                addBtn.Text = Lang.T("Tambah");
                addBtn.Click += delegate
                {
                    if (input.Text.Trim().Length == 0) return;
                    DialogResult = DialogResult.OK;
                    Close();
                };
                cancelBtn.Text = Lang.T("Batal");
                cancelBtn.Click += delegate
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                };
                // Dismiss left, confirm right
                Controls.Add(cancelBtn);
                Controls.Add(addBtn);
                AcceptButton = addBtn;
                CancelButton = cancelBtn;
                Shown += delegate { input.Focus(); };
            }

            protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Relayout(); }

            public override void Relayout()
            {
                if (!IsHandleCreated) return;
                float s = Ui;
                var max = MaxClientArea();
                BackColor = KitInk.Window;
                ForeColor = KitInk.Text;

                lbl.Font = input.Font = Ink.Text(13f * s);
                lbl.ForeColor = input.ForeColor = KitInk.Text;
                lbl.BackColor = KitInk.Window;
                input.BackColor = KitInk.Group;
                inputWell.BackColor = KitInk.Window;
                foreach (var c in chips)
                {
                    c.Font = Ink.Text(12.5f * s);
                    string title = c.AccessibleName;
                    c.Text = Ink.TextScale <= 1f && title.Length > 24 ? title.Substring(0, 22) + "…" : title;
                }
                addBtn.Font = cancelBtn.Font = input.Font;
                Native.ThemeScroll(this);
                LayoutForm(Math.Min((int)Math.Round(400 * Math.Min(Ink.TextScale, 1.3f) * s), max.Width), max.Height, true);
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                if (IsHandleCreated && !layingOut) LayoutForm(ClientSize.Width, ClientSize.Height, false);
            }

            void LayoutForm(int width, int room, bool natural)
            {
                if (width <= 0 || room <= 0) return;
                layingOut = true;
                SuspendLayout();
                int scrollY = -AutoScrollPosition.Y;
                AutoScrollPosition = Point.Empty;
                int h = Arrange(width);
                if (h > room) h = Arrange(Math.Max(1, width - SystemInformation.VerticalScrollBarWidth));
                AutoScrollMinSize = h > room ? new Size(0, h) : Size.Empty;
                if (natural) ClientSize = new Size(width, Math.Min(h, room));
                ResumeLayout();
                AutoScrollPosition = new Point(0, scrollY);
                layingOut = false;
                Invalidate(true);
            }

            int Arrange(int w)
            {
                float s = Ui;
                int pad = (int)(20 * s), inner = Math.Max(1, w - 2 * pad);
                int y = pad;
                int lblH = Math.Max((int)(20 * s), KitInk.WrapH(lbl.Text, lbl.Font, inner));
                lbl.SetBounds(pad, y, inner, lblH);
                y += lblH + (int)(8 * s);

                int inset = (int)Math.Round(10 * s);
                int wellH = KitInk.ControlH(input.Font, Math.Max(input.PreferredHeight + 2, (int)(24 * s)), s);
                inputWell.SetBounds(pad, y, inner, wellH);
                input.SetBounds(inset, (wellH - input.PreferredHeight) / 2, Math.Max(1, inner - inset * 2), input.PreferredHeight);
                y += wellH + (int)(16 * s);

                // Suggestions: two columns of 36 px buttons, one column once a title doesn't fit half the width
                int gap = (int)(8 * s), chipW = (inner - gap) / 2, cols = 2;
                foreach (var c in chips)
                {
                    if (TextRenderer.MeasureText(c.Text, c.Font).Width + (int)(24 * s) > chipW) cols = 1;
                }
                if (cols == 1) chipW = inner;
                int h = chips.Count > 0 ? chips[0].PreferredControlHeight((int)(36 * s), s) : 0;
                for (int i = 0; i < chips.Count; i++)
                    chips[i].SetBounds(pad + (i % cols) * (chipW + gap), y + (i / cols) * (h + gap), chipW, h);
                if (chips.Count > 0) y += (chips.Count + cols - 1) / cols * (h + gap) + (int)(8 * s);

                // Dismiss left, confirm right; stacked (dismiss first) when they can't share the row
                int right = w - pad, bgap = (int)(12 * s), bh = addBtn.PreferredControlHeight((int)(36 * s), s);
                int addW = Math.Min(inner, Math.Max((int)(96 * s), TextRenderer.MeasureText(addBtn.Text, addBtn.Font).Width + (int)(24 * s)));
                int cancelW = Math.Min(inner, Math.Max((int)(96 * s), TextRenderer.MeasureText(cancelBtn.Text, cancelBtn.Font).Width + (int)(24 * s)));
                bool stacked = cancelW + bgap + addW > inner;
                cancelBtn.SetBounds(right - cancelW - (stacked ? 0 : addW + bgap), y, cancelW, bh);
                addBtn.SetBounds(right - addW, stacked ? y + bh + bgap : y, addW, bh);
                return addBtn.Bottom + pad;
            }
        }
    }
}
