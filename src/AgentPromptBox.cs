using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        // Composer for one agent session
        class AgentPromptBox : KitWindow
        {
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);

            class Sent { public string Text; public DateTime Utc; }

            // Sent prompts per project, memory only
            static readonly Dictionary<string, List<Sent>> history = new Dictionary<string, List<Sent>>(StringComparer.OrdinalIgnoreCase);
            const int HistoryMax = 20, ProjectsMax = 12, TemplateMax = 30, DesignW = 560;

            readonly Island isle;
            readonly AgentSession session;
            readonly bool shared;
            readonly Panel body = new Panel { AutoScroll = true, Dock = DockStyle.Fill, TabStop = false };
            readonly ChatHeader header = new ChatHeader();
            readonly ScriptWell well = new ScriptWell();
            readonly Label target = new Label(), caution = new Label(), note = new Label();
            readonly Cue cue;
            readonly KitButton send = new KitButton(), keep = new KitButton();
            readonly KitSegmented tabs = new KitSegmented();
            readonly PromptList list = new PromptList();
            readonly KeyHints hints = new KeyHints();
            readonly List<string> templates = new List<string>();
            readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 1000 };
            string termApp = "", termTitle = "", draft = "";
            int recall = -1, sig;

            TextBox field { get { return well.Box; } }
            public string Prompt { get { return field.Text; } }

            static string TemplatesFile { get { return Path.Combine(Settings.Dir, "templat-chat.txt"); } }

            public AgentPromptBox(Island isle, AgentSession s)
            {
                this.isle = isle;
                session = s;
                shared = isle.SharesWindow(s);
                Text = Lang.T("Chat dengan agen");
                FormBorderStyle = FormBorderStyle.FixedSingle;
                MaximizeBox = MinimizeBox = false;
                StartPosition = FormStartPosition.Manual;
                TopMost = true;

                header.Isle = isle;
                header.S = s;
                field.AccessibleName = Lang.T("Isi pesan");
                field.MaxLength = PromptMax;
                field.TextChanged += delegate { Typed(); well.FitBars(); };
                field.KeyDown += FieldKey;
                cue = new Cue(field) { Text = Lang.F("Pesan untuk {0}", AgentKind(s)) };
                field.AccessibleDescription = cue.Text;

                foreach (var l in new[] { target, caution, note })
                {
                    l.UseMnemonic = false;
                    l.AutoSize = false;
                    l.AutoEllipsis = l == target;
                    l.TextAlign = ContentAlignment.MiddleLeft;
                }
                note.TextAlign = ContentAlignment.MiddleRight;
                caution.Text = Lang.T("Jendela ini punya beberapa sesi. Teks masuk ke tab yang sedang aktif.");
                caution.Visible = shared;

                send.Text = Lang.T("Kirim");
                send.Primary = true;
                send.Click += delegate { Submit(); };
                keep.Text = Lang.T("Simpan templat");
                keep.Click += delegate { SaveTemplate(); };
                tabs.Items = new[] { Lang.T("Riwayat"), Lang.T("Templat") };
                tabs.AccessibleName = Lang.T("Riwayat dan templat");
                tabs.Changed += i => FillList();
                list.AccessibleName = Lang.T("Pesan tersimpan");
                list.Picked += Use;
                list.Removed += RemoveTemplate;

                hints.Pairs = new[] { new[] { "Enter", Lang.T("Kirim") }, new[] { "Shift Enter", Lang.T("Baris baru") } };
                hints.AccessibleName = "Enter: " + Lang.T("Kirim") + ". Shift+Enter: " + Lang.T("Baris baru") + ". Esc: " + Lang.T("Tutup") + ".";
                well.Controls.AddRange(new Control[] { hints, keep, send });
                field.TabIndex = 0;
                send.TabIndex = 1;
                keep.TabIndex = 2;
                body.Controls.AddRange(new Control[] { header, well, target, caution, tabs, note, list });
                Controls.Add(body);
                header.TabStop = false;
                well.TabIndex = 0;
                tabs.TabIndex = 1;
                list.TabIndex = 2;
                LoadTemplates();
                FillList();
                Typed();
                termApp = TerminalApp(s.Window);
                Target();
                sig = Signature();
                tick.Tick += delegate { Tick(); };
                ActiveControl = field;
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                Relayout();
                var area = Screen.FromPoint(Cursor.Position).WorkingArea;
                Location = new Point(area.X + (area.Width - Width) / 2, area.Y + Math.Max(0, (int)((area.Height - Height) * 0.42f)));
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                Activate();
                field.Focus();
                tick.Start();
            }

            protected override void OnFormClosed(FormClosedEventArgs e)
            {
                tick.Stop();
                base.OnFormClosed(e);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) tick.Dispose();
                base.Dispose(disposing);
            }

            public override void Relayout()
            {
                if (!IsHandleCreated) return;
                BackColor = KitInk.Window;
                ForeColor = KitInk.Text;
                Native.DarkFrame(Handle, !Ink.Light);
                Native.ThemeScroll(body);
                var limit = MaxClientArea();
                int w = Math.Min((int)Math.Round(DesignW * Ui), limit.Width);
                int scrollY = -body.AutoScrollPosition.Y;
                body.SuspendLayout();
                body.AutoScrollPosition = Point.Empty;
                body.AutoScrollMinSize = Size.Empty;
                int need = LayoutBody(w, limit.Height);
                if (need > limit.Height)
                    need = LayoutBody(Math.Max(1, w - SystemInformation.VerticalScrollBarWidth), limit.Height);
                ClientSize = new Size(w, Math.Min(need, limit.Height));
                body.AutoScrollMinSize = need > limit.Height ? new Size(0, need) : Size.Empty;
                body.ResumeLayout();
                body.AutoScrollPosition = new Point(0, scrollY);
                if (Visible)
                {
                    var area = Screen.FromHandle(Handle).WorkingArea;
                    Location = new Point(Math.Max(area.Left, Math.Min(Left, area.Right - Width)), Math.Max(area.Top, Math.Min(Top, area.Bottom - Height)));
                }
                Invalidate(true);
            }

            int LayoutBody(int w, int room)
            {
                float s = Ui;
                Func<float, int> u = v => (int)Math.Round(v * s);
                int m = u(24);

                header.Width = w;
                header.Measure();
                header.SetBounds(0, 0, w, (int)Math.Ceiling(header.DesignH * s));
                body.BackColor = KitInk.Window;
                well.BackColor = KitInk.Group;
                send.Font = Ink.Text(13f * s);
                keep.Font = Ink.Text(12.5f * s);
                // Bottom strip: key hints, actions; all grow with Windows text size
                int bh = Math.Max(send.PreferredControlHeight(u(30), s), keep.PreferredControlHeight(u(30), s));
                int actionW = Math.Max(1, w - 2 * m - u(20));
                int sw = Math.Min(actionW, Math.Max(u(80), TextRenderer.MeasureText(send.Text, send.Font).Width + u(36)));
                int kw = Math.Min(actionW, TextRenderer.MeasureText(keep.Text, keep.Font).Width + u(28));
                int wellW = w - 2 * m;
                // Hints share the buttons' line while they fit on it, else get their own lines above
                bool stack = sw + u(6) + kw > actionW;
                int sideW = wellW - u(10) - sw - u(6) - kw - u(28);
                bool beside = !stack && hints.FitsInline(sideW, s);
                int hintW = beside ? sideW : Math.Max(1, wellW - u(32));
                int hintsH = hints.HeightFor(hintW, s);
                int actionH = stack ? 2 * bh + u(6) : bh;
                int strip = (beside ? Math.Max(actionH, hintsH) : hintsH + u(8) + actionH) + u(18);
                int fieldH = Math.Max(u(76), 3 * Ink.Text(14f * s).Height);
                well.SetBounds(m, header.Bottom, wellW, u(12) + fieldH + strip);
                well.Place(s);
                field.SetBounds(u(16), u(12), wellW - u(22), fieldH);
                well.FitBars();
                int by = well.Height - u(10) - bh;
                send.SetBounds(well.Width - u(10) - sw, by, sw, bh);
                keep.SetBounds((stack ? well.Width - u(10) : send.Left - u(6)) - kw, by - (stack ? bh + u(6) : 0), kw, bh);
                int hintY = beside ? by + (bh - hintsH) / 2 : well.Height - u(10) - actionH - u(8) - hintsH;
                hints.SetBounds(u(16), hintY, hintW, hintsH);

                // Which terminal receives it
                var lf = Ink.Text(12f * s);
                foreach (var l in new[] { target, caution, note })
                {
                    l.Font = lf;
                    l.ForeColor = KitInk.Sub;
                    l.BackColor = KitInk.Window;
                }
                int y = well.Bottom + u(8), lw = Math.Max(1, w - 2 * m - u(4)), lineH = (int)Math.Ceiling(KitInk.LineH(lf, u(20), s));
                target.SetBounds(m + u(4), y, lw, lineH);
                y += lineH;
                if (shared)
                {
                    // A sentence: wraps rather than trailing off
                    int ch = Math.Max(lineH, KitInk.WrapH(caution.Text, lf, lw));
                    caution.SetBounds(m + u(4), y, lw, ch);
                    y += ch;
                }
                y += u(20);

                // History and templates: segments as wide as their labels
                var tf = Ink.Semi(12.5f * s);
                int seg = 0;
                foreach (var t in tabs.Items) seg = Math.Max(seg, TextRenderer.MeasureText(t, tf).Width + u(28));
                int tabH = KitInk.ControlH(Ink.Text(12.5f * s), u(28), s);
                tabs.SetBounds(m, y, Math.Min(w - 2 * m, Math.Max(u(200), seg * tabs.Items.Length)), tabH);
                // The note sits beside the tabs when both versions fit there, else under them, wrapped
                int noteX = tabs.Right + u(12), noteW = w - m - u(4) - noteX;
                if (Math.Max(TextRenderer.MeasureText(NoteFor(0), lf).Width, TextRenderer.MeasureText(NoteFor(1), lf).Width) <= noteW)
                {
                    note.TextAlign = ContentAlignment.MiddleRight;
                    note.SetBounds(noteX, y, noteW, tabH);
                    y += tabH + u(10);
                }
                else
                {
                    y += tabH + u(6);
                    int nh = Math.Max(lineH, Math.Max(KitInk.WrapH(NoteFor(0), lf, lw), KitInk.WrapH(NoteFor(1), lf, lw)));
                    note.TextAlign = ContentAlignment.MiddleLeft;
                    note.SetBounds(m + u(4), y, lw, nh);
                    y += nh + u(10);
                }
                // Four rows, fewer when the screen can't hold them; the list scrolls
                int rows = 4;
                while (rows > 1 && y + PromptList.HeightFor(s, rows) + u(24) > room) rows--;
                int listH = PromptList.HeightFor(s, rows);
                if (Ink.TextScale > 1f) listH = Math.Max(listH, list.EmptyHeightFor(w - 2 * m, s));
                list.SetBounds(m, y, w - 2 * m, listH);
                return list.Bottom + u(24);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                // Ctrl+Enter sends from anywhere
                if (e.KeyCode == Keys.Enter && e.Control) { e.SuppressKeyPress = true; Submit(); }
            }

            void FieldKey(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && !e.Shift)
                {
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                    Submit();
                    return;
                }
                if (e.KeyCode == Keys.A && e.Control) { e.SuppressKeyPress = true; field.SelectAll(); return; }
                if ((e.KeyCode != Keys.Up && e.KeyCode != Keys.Down) || e.Modifiers != Keys.None) return;
                var mine = Mine();
                if (mine == null || mine.Count == 0) return;
                bool up = e.KeyCode == Keys.Up;
                // Recall only from first or last line
                int line = field.GetLineFromCharIndex(field.SelectionStart);
                if (up ? line > 0 : line < field.GetLineFromCharIndex(field.TextLength)) return;
                if (recall < 0)
                {
                    if (!up) return;
                    draft = field.Text;
                    recall = mine.Count;
                }
                e.SuppressKeyPress = true;
                e.Handled = true;
                recall = Math.Max(0, Math.Min(mine.Count, recall + (up ? -1 : 1)));
                field.Text = recall < mine.Count ? mine[recall].Text : draft;
                field.SelectionStart = field.TextLength;
                if (recall == mine.Count) recall = -1;
            }

            void Typed()
            {
                bool any = !string.IsNullOrWhiteSpace(field.Text);
                send.Enabled = any;
                keep.Enabled = any;
            }

            void Submit()
            {
                string text = CleanPrompt(field.Text);
                if (text.Length == 0) { field.Focus(); return; }
                Remember(session.Project, text, DateTime.UtcNow);
                DialogResult = DialogResult.OK;
                Close();
            }

            static void Remember(string project, string text, DateTime utc)
            {
                List<Sent> mine;
                if (!history.TryGetValue(project, out mine))
                {
                    // Few projects; the stalest goes
                    if (history.Count >= ProjectsMax)
                    {
                        string stale = null;
                        DateTime at = DateTime.MaxValue;
                        foreach (var kv in history)
                            if (kv.Value.Count == 0 || kv.Value[kv.Value.Count - 1].Utc < at) { stale = kv.Key; at = kv.Value.Count == 0 ? DateTime.MinValue : kv.Value[kv.Value.Count - 1].Utc; }
                        if (stale != null) history.Remove(stale);
                    }
                    mine = new List<Sent>();
                    history[project] = mine;
                }
                mine.RemoveAll(x => x.Text == text);
                mine.Add(new Sent { Text = text, Utc = utc });
                if (mine.Count > HistoryMax) mine.RemoveAt(0);
            }

            List<Sent> Mine()
            {
                List<Sent> mine;
                return history.TryGetValue(session.Project, out mine) ? mine : null;
            }

            // Where the list's prompts live, per tab
            static string NoteFor(int tab) { return tab == 0 ? Lang.T("Hanya di memori sampai Deskmate ditutup") : Lang.T("Hanya yang kamu simpan, di perangkat ini"); }

            void FillList()
            {
                list.Items.Clear();
                list.Trail.Clear();
                list.Removable = tabs.Selected == 1;
                if (tabs.Selected == 0)
                {
                    var mine = Mine();
                    if (mine != null)
                        for (int i = mine.Count - 1; i >= 0; i--) { list.Items.Add(mine[i].Text); list.Trail.Add(Fmt.AgoShort(mine[i].Utc)); }
                    list.Empty = Lang.T("Belum ada pesan untuk proyek ini");
                    note.Text = NoteFor(0);
                }
                else
                {
                    foreach (var t in templates) { list.Items.Add(t); list.Trail.Add(""); }
                    list.Empty = Lang.T("Belum ada templat");
                    note.Text = NoteFor(1);
                }
                list.AccessibleDescription = note.Text + (list.Removable ? ". " + Lang.T("Delete menghapus templat") : "");
                list.Reset();
            }

            void Use(int i)
            {
                if (i < 0 || i >= list.Items.Count) return;
                recall = -1;
                field.Text = list.Items[i];
                field.SelectionStart = field.TextLength;
                field.Focus();
            }

            // Saved only when the user asks
            void SaveTemplate()
            {
                string t = CleanPrompt(field.Text);
                if (t.Length == 0) { field.Focus(); return; }
                templates.Remove(t);
                templates.Insert(0, t);
                while (templates.Count > TemplateMax) templates.RemoveAt(templates.Count - 1);
                StoreTemplates();
                tabs.Selected = 1;
                FillList();
                field.Focus();
            }

            void RemoveTemplate(int i)
            {
                if (tabs.Selected != 1 || i < 0 || i >= templates.Count) return;
                templates.RemoveAt(i);
                StoreTemplates();
                FillList();
                if (list.Focused) list.Pick(Math.Min(i, templates.Count - 1));
            }

            void LoadTemplates()
            {
                templates.Clear();
                try
                {
                    var info = new FileInfo(TemplatesFile);
                    if (!info.Exists || info.Length > 512 * 1024) return;
                    foreach (var line in File.ReadAllLines(info.FullName, Encoding.UTF8))
                    {
                        string t = CleanPrompt(line);
                        if (t.Length > 0 && !templates.Contains(t)) templates.Add(t);
                        if (templates.Count >= TemplateMax) break;
                    }
                }
                catch (Exception ex) { Log.Write("chat templates: " + ex.Message); }
            }

            void StoreTemplates()
            {
                try
                {
                    Directory.CreateDirectory(Settings.Dir);
                    File.WriteAllLines(TemplatesFile, templates, new UTF8Encoding(false));
                }
                catch (Exception ex) { Log.Write("chat templates save: " + ex.Message); }
            }

            // Friendly name of the terminal app
            static string TerminalApp(IntPtr h)
            {
                if (h == IntPtr.Zero) return "";
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == 0) return "";
                string name;
                try { using (var p = Process.GetProcessById((int)pid)) name = p.ProcessName; }
                catch (Exception) { return ""; }
                switch (name.ToLowerInvariant())
                {
                    case "windowsterminal": return "Windows Terminal";
                    case "code": return "VS Code";
                    case "cursor": return "Cursor";
                    case "windsurf": return "Windsurf";
                    case "cmd": case "conhost": case "openconsole": return "Command Prompt";
                    case "powershell": case "pwsh": return "PowerShell";
                    case "wezterm-gui": return "WezTerm";
                    case "alacritty": return "Alacritty";
                    case "mintty": return "Git Bash";
                    case "tabby": return "Tabby";
                    case "warp": return "Warp";
                }
                return name;
            }

            // Which window and tab receives it
            void Target()
            {
                string title = "";
                if (session.Window != IntPtr.Zero)
                {
                    var sb = new StringBuilder(256);
                    if (GetWindowText(session.Window, sb, sb.Capacity) > 0) title = Fmt.Visible(Fmt.OneLine(sb.ToString(), 80));
                }
                if (title == termTitle && target.Text.Length > 0) return;
                termTitle = title;
                ShowTarget();
            }

            void ShowTarget()
            {
                string where = termApp.Length > 0 ? Lang.F("Dikirim ke {0}", termApp) : Lang.T("Dikirim ke terminal sesi ini");
                target.Text = termTitle.Length > 0 && termTitle != termApp ? where + " · " + termTitle : where;
                target.AccessibleName = target.Text;
            }

            int Signature()
            {
                var s = session;
                int h = (int)s.State * 31 + (s.Failed ? 7 : 0);
                h = h * 31 + s.Files.Count;
                h = h * 31 + s.Commands;
                h = h * 31 + (s.Plan == null ? -1 : s.Plan.Count * 64 + PlanDone(s));
                h = h * 31 + PlanNow(s).GetHashCode();
                h = h * 31 + s.Tool.GetHashCode() + s.Activity.GetHashCode() + s.LastMessage.GetHashCode();
                h = h * 31 + isle.quotaVersion;
                h = h * 31 + (int)(DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute);
                return h;
            }

            // Once a second while open
            void Tick()
            {
                int now = Signature();
                if (now != sig)
                {
                    sig = now;
                    float before = header.DesignH;
                    header.Measure();
                    if (header.DesignH != before) Relayout();
                    else header.Invalidate();
                }
                else if (session.State == AgentState.Working) header.Invalidate(Rectangle.Round(header.Clock));
                Target();
            }
        }
    }
}
