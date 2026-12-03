using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Deskmate
{
    // Paste the script, pick speed and size
    class PrompterSetup : KitWindow
    {
        readonly KitPopup library = new KitPopup();
        readonly KitButton import = new KitButton(), keep = new KitButton(), remove = new KitButton(), cancel = new KitButton(), start = new KitButton();
        readonly ScriptWell well = new ScriptWell();
        readonly KitGroup group = new KitGroup();
        readonly KitRow speedRow = new KitRow(), sizeRow = new KitRow(), shadeRow = new KitRow(), mirrorRow = new KitRow();
        readonly KitSlider speed = new KitSlider(), size = new KitSlider(), shade = new KitSlider();
        readonly KitSwitch mirror = new KitSwitch();
        readonly Label title = new Label(), markHint = new Label(), count = new Label(), keysCap = new Label(), sizeHint = new Label();
        readonly KeyList keys = new KeyList();
        // Everything above the footer; scrolls when large text outgrows the window
        readonly Panel body = new Panel { AutoScroll = true };
        readonly List<string> names = new List<string>();
        readonly string lastText;
        readonly bool live;
        bool layingOut;
        bool picking, ready;

        public event Action Changed;

        static string Folder { get { return Path.Combine(Settings.Dir, "naskah"); } }

        TextBox script { get { return well.Box; } }
        public string Script { get { return script.Text; } }
        public int Wpm { get { return speed.Value; } }
        public int Px { get { return size.Value; } }
        public bool Mirror { get { return mirror.Checked; } }
        public int Bg { get { return shade.Value; } }

        public PrompterSetup(string text, int wpm, int px, bool mirrored, int bgPct, bool live)
        {
            this.live = live;
            lastText = text;
            Text = Lang.T("Teleprompter");
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;

            title.Text = Lang.T("Teleprompter");
            title.UseMnemonic = false;

            library.AccessibleName = Lang.T("Daftar naskah");
            library.Changed += i => Pick();
            Action<KitButton, string, Action> button = (b, label, act) => { b.Text = label; b.Click += delegate { act(); }; };
            button(import, Lang.T("Impor"), Import);
            button(keep, Lang.T("Simpan naskah"), Save);
            button(remove, Lang.T("Hapus"), Delete);
            button(cancel, Lang.T("Batal"), Close);
            button(start, Lang.T(live ? "Simpan" : "Mulai"), Submit);
            start.Primary = true;

            script.AccessibleName = Lang.T("Naskah");
            script.MaxLength = 200000;
            script.Text = Crlf(text);
            script.TextChanged += delegate { Count(); well.FitBars(); };
            foreach (var l in new[] { markHint, count, keysCap, sizeHint }) { l.UseMnemonic = false; l.AutoSize = false; }
            markHint.Text = Lang.T("Tulis [jeda] untuk berhenti otomatis.");
            count.TextAlign = ContentAlignment.MiddleRight;
            markHint.TextAlign = sizeHint.TextAlign = ContentAlignment.MiddleLeft;
            sizeHint.Text = Lang.T("Saat jeda, tarik tepi island untuk mengubah ukurannya.");

            Slider(speedRow, speed, Lang.T("Kecepatan"), 60, 400, 20, wpm, v => Lang.F("{0} kata/menit", v));
            Slider(sizeRow, size, Lang.T("Ukuran huruf"), 15, 26, 1, px, v => v + " px");
            Slider(shadeRow, shade, Lang.T("Latar"), 15, 100, 5, bgPct, v => v + "%");
            mirror.Checked = mirrored;
            mirror.AccessibleName = mirrorRow.Title = Lang.T("Cermin");
            mirror.AccessibleDescription = mirrorRow.Detail = Lang.T("Untuk teleprompter kaca");
            mirrorRow.Field = mirror;
            mirror.CheckedChanged += delegate { Notify(); };
            foreach (var r in new[] { speedRow, sizeRow, shadeRow, mirrorRow }) { r.Controls.Add(r.Field); group.Controls.Add(r); }

            body.Controls.AddRange(new Control[] { title, library, import, keep, remove, well, markHint, count, group, keysCap, keys });
            Controls.AddRange(new Control[] { body, sizeHint, cancel, start });
            int tab = 0;
            foreach (Control c in body.Controls) c.TabIndex = tab++;
            foreach (Control c in Controls) c.TabIndex = tab++;
            Fill(null);
            Count();
            ActiveControl = script;
            ready = true;
        }

        public void SetKeys(string caption, string prefix, string[][] rows)
        {
            keysCap.Text = caption;
            keys.Prefix = prefix;
            keys.Rows = rows;
            keys.AccessibleName = caption;
            keys.AccessibleDescription = keys.Spoken();
            keys.Invalidate();
        }

        void Slider(KitRow row, KitSlider s, string name, int min, int max, int step, int value, Func<int, string> fmt)
        {
            s.Minimum = min;
            s.Maximum = max;
            s.Step = step;
            s.Value = Math.Max(min, Math.Min(max, (int)Math.Round((double)(value - min) / step) * step + min));
            s.Format = fmt;
            s.AccessibleName = row.Title = name;
            row.Detail = fmt(s.Value);
            row.Field = s;
            s.Changed += v =>
            {
                row.Detail = fmt(v);
                row.Invalidate();
                if (s == speed) Count();
                Notify();
            };
        }

        void Notify()
        {
            if (!ready) return;
            var h = Changed;
            if (h != null) h();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = area.Location;
            Relayout();
            Location = new Point(area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);
        }

        const int DesignW = 820, DesignH = 632;

        public override void Relayout()
        {
            float s = Ui;
            BackColor = body.BackColor = KitInk.Window;
            ForeColor = KitInk.Text;
            Native.DarkFrame(Handle, !Ink.Light);
            Native.ThemeScroll(body);
            title.Font = Ink.Text(24f * s);
            title.ForeColor = KitInk.Text;
            title.BackColor = KitInk.Window;
            foreach (var l in new[] { markHint, count, keysCap, sizeHint }) { l.Font = Ink.Text(12f * s); l.ForeColor = KitInk.Sub; l.BackColor = KitInk.Window; }
            foreach (var b in new KitButton[] { library, import, keep, remove }) b.Font = Ink.Text(12.5f * s);
            start.Font = cancel.Font = Ink.Text(13f * s);
            group.BackColor = KitInk.Group;
            var max = MaxClientArea();
            layingOut = true;
            ClientSize = new Size(Math.Min((int)Math.Round(DesignW * s), max.Width), Math.Min((int)Math.Round(DesignH * s), max.Height));
            int lack = Place();
            if (lack > 0 && ClientSize.Height < max.Height)
            {
                ClientSize = new Size(ClientSize.Width, Math.Min(max.Height, ClientSize.Height + lack));
                Place();
            }
            layingOut = false;
            Invalidate(true);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); if (IsHandleCreated && !layingOut) Place(); }

        // Lays out to the client size; returns the height the body still lacks (it scrolls meanwhile)
        int Place()
        {
            float s = Ui;
            Func<float, int> u = v => (int)Math.Round(v * s);
            int W = ClientSize.Width, H = ClientSize.Height, m = u(28);

            // Footer: resize hint beside the actions, above them once it can't share the row
            int bh = start.PreferredControlHeight(u(32), s);
            int inner = Math.Max(1, W - 2 * m);
            int sw = Math.Min(inner, Math.Max(u(96), TextRenderer.MeasureText(start.Text, start.Font).Width + u(36)));
            int cw = Math.Min(inner, Math.Max(u(84), TextRenderer.MeasureText(cancel.Text, cancel.Font).Width + u(36)));
            bool stackActions = sw + cw + u(8) > inner;
            int hintW = inner - sw - cw - u(28);
            bool hintAbove = stackActions || hintW < u(160);
            if (hintAbove) hintW = Math.Max(1, inner - u(4));
            int hintH = KitInk.WrapH(sizeHint.Text, sizeHint.Font, hintW);
            int rowH = stackActions ? 2 * bh + u(8) : hintAbove ? bh : Math.Max(bh, hintH);
            int by = H - u(22) - rowH;
            start.SetBounds(W - m - sw, stackActions ? by + bh + u(8) : by + (rowH - bh) / 2, sw, bh);
            cancel.SetBounds(stackActions ? W - m - cw : start.Left - u(8) - cw, stackActions ? by : start.Top, cw, bh);
            int hy = hintAbove ? by - u(8) - hintH : by;
            sizeHint.SetBounds(m + u(4), hy, hintW, hintAbove ? hintH : rowH);

            body.SuspendLayout();
            int scrollY = -body.AutoScrollPosition.Y;
            body.AutoScrollPosition = Point.Empty;
            body.SetBounds(0, 0, W, Math.Max(1, hy));
            int need = Arrange(W, body.Height);
            if (need > body.Height) need = Arrange(Math.Max(1, W - SystemInformation.VerticalScrollBarWidth), body.Height);
            body.AutoScrollMinSize = need > body.Height ? new Size(0, need) : Size.Empty;
            body.ResumeLayout();
            body.AutoScrollPosition = new Point(0, scrollY);
            return Math.Max(0, need - body.Height);
        }

        // Two panels across width w; the script well and key list fill height h. Returns the height used.
        int Arrange(int w, int h)
        {
            float s = Ui;
            Func<float, int> u = v => (int)Math.Round(v * s);
            int m = u(28), gap = u(24);
            int inner = Math.Max(1, w - 2 * m);
            bool oneColumn = inner < u(520);
            int rightW = oneColumn ? inner : Math.Min(u(312), (inner - gap) / 2);
            int leftW = oneColumn ? inner : inner - gap - rightW;
            int right = oneColumn ? m : m + leftW + gap;
            title.SetBounds(m, u(20), inner, KitInk.WrapH(title.Text, title.Font, inner));
            int top = Math.Max(u(74), title.Bottom + u(8));

            // Left: library and its actions on one row, or the actions wrap below the library
            int ch = KitInk.ControlH(library.Font, u(30), s), y = top, x = m + leftW, toolsW = -u(8);
            var tools = new KitButton[] { import, keep, remove };
            foreach (var b in tools)
            {
                b.Size = new Size(Math.Min(leftW, TextRenderer.MeasureText(b.Text, b.Font).Width + u(32)), ch);
                toolsW += b.Width + u(8);
            }
            int libMin = Math.Max(u(120), TextRenderer.MeasureText(Lang.T("Naskah terakhir"), library.Font).Width + u(40));
            if (libMin + u(8) + toolsW <= leftW)
            {
                for (int i = tools.Length - 1; i >= 0; i--) { x -= tools[i].Width; tools[i].Location = new Point(x, y); x -= u(8); }
                library.SetBounds(m, y, x - m, ch);
            }
            else
            {
                library.SetBounds(m, y, leftW, ch);
                y += ch + u(8);
                x = m;
                foreach (var b in tools)
                {
                    if (x > m && x + b.Width > m + leftW) { x = m; y += ch + u(8); }
                    b.Location = new Point(x, y);
                    x += b.Width + u(8);
                }
            }
            int wellTop = y + ch + u(12);
            int usable = Math.Max(1, leftW - u(8));
            int countW = Math.Min(usable, Math.Max(u(160), TextRenderer.MeasureText(Lang.F("{0} kata · {1}", 99999, "999:59"), count.Font).Width));
            int inlineMarkW = usable - countW - u(8);
            // Use the reserved count width, not the changing text, so typing cannot shift the layout.
            bool markAbove = inlineMarkW < u(80)
                || (Ink.TextScale > 1f && TextRenderer.MeasureText(markHint.Text, markHint.Font).Width > inlineMarkW);
            int markW = markAbove ? usable : inlineMarkW;
            int markH = Math.Max(u(20), KitInk.WrapH(markHint.Text, markHint.Font, markW));
            int countH = (int)KitInk.LineH(count.Font, u(20), s);
            int hintRow = markAbove ? markH + u(4) + countH : Math.Max(markH, countH);
            int minWell = Math.Max(u(120), Ink.Text(14f * s).Height * 3 + u(24));
            int leftMin = wellTop + minWell + u(6) + hintRow + u(2) + u(22);
            // An overflowing settings column must not stretch the script below the viewport.
            int leftBottom = Math.Max(oneColumn ? 0 : h, leftMin) - u(22);
            well.SetBounds(m, wellTop, leftW, leftBottom - u(2) - hintRow - u(6) - wellTop);
            well.Place(s);
            int markY = well.Bottom + u(6);
            markHint.SetBounds(m + u(4), markY, markW, markAbove ? markH : hintRow);
            count.SetBounds(m + leftW - countW - u(4), markAbove ? markHint.Bottom + u(4) : markY, countW, markAbove ? countH : hintRow);

            // Right: look rows keep the control beside the text while both fit, else it goes below
            int ry = 0;
            Font titleFont = Ink.Text(13f * s), detailFont = Ink.Text(11.5f * s);
            foreach (Control c in group.Controls)
            {
                var r = (KitRow)c;
                var slider = r.Field as KitSlider;
                var fs = slider != null ? new Size(u(136), u(30)) : new Size(u(46), u(26));
                int tx = (int)r.TextX(s), textW = rightW - fs.Width - u(28) - tx;
                string detail = slider != null ? slider.Format(slider.Maximum) : r.Detail;
                r.StackField = TextRenderer.MeasureText(r.Title, titleFont).Width > textW || TextRenderer.MeasureText(detail, detailFont).Width > textW;
                int rh;
                if (r.StackField)
                {
                    int block = r.TextBlockHeight(s, rightW - tx - u(16));
                    r.Field.Bounds = new Rectangle(tx, u(8) + block + u(6), slider != null ? rightW - tx - u(16) : fs.Width, fs.Height);
                    rh = r.Field.Bottom + u(12);
                }
                else
                {
                    rh = Math.Max(u(60), r.TextBlockHeight(s, textW) + u(16));
                    r.Field.Bounds = new Rectangle(rightW - fs.Width - u(16), (rh - fs.Height) / 2, fs.Width, fs.Height);
                }
                r.SetBounds(0, ry, rightW, rh);
                r.Invalidate();
                ry += rh;
            }
            group.SetBounds(right, oneColumn ? count.Bottom + gap : top, rightW, ry);
            int capW = rightW - u(12);
            keysCap.SetBounds(right + u(12), group.Bottom + u(18), capW, Math.Max(u(20), KitInk.WrapH(keysCap.Text, keysCap.Font, capW)));
            int keysTop = keysCap.Bottom + u(6);
            int rightMin = keysTop + keys.MinHeight(rightW, s) + u(22);

            int used = Math.Max(h, Math.Max(leftMin, rightMin)), bottom = used - u(22);
            keys.SetBounds(right, keysTop, rightW, bottom - keysTop);
            keys.Invalidate();
            return used;
        }

        void Submit()
        {
            if (string.IsNullOrWhiteSpace(script.Text)) { script.Focus(); return; }
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            // Ctrl+Enter starts from anywhere
            if (e.KeyCode == Keys.Enter && e.Control) { e.SuppressKeyPress = true; Submit(); }
        }

        // Word count and reading time
        void Count()
        {
            string s = script.Text;
            int words = 0, i = 0, n = s.Length;
            while (i < n)
            {
                while (i < n && char.IsWhiteSpace(s[i])) i++;
                int b = i;
                while (i < n && !char.IsWhiteSpace(s[i])) i++;
                int len = i - b;
                if (len == 0) break;
                bool mark = (len == 6 && string.Compare(s, b, "[jeda]", 0, 6, StringComparison.OrdinalIgnoreCase) == 0) ||
                            (len == 7 && string.Compare(s, b, "[pause]", 0, 7, StringComparison.OrdinalIgnoreCase) == 0);
                if (!mark) words++;
            }
            if (words == 0) { count.Text = ""; return; }
            int secs = (int)Math.Round(words * 60.0 / Math.Max(1, Wpm));
            count.Text = Lang.F("{0} kata · {1}", words, (secs / 60) + ":" + (secs % 60).ToString("00"));
        }

        // Saved scripts: pick, import, save, delete
        void Fill(string select)
        {
            picking = true;
            names.Clear();
            try
            {
                if (Directory.Exists(Folder))
                {
                    foreach (var f in Directory.GetFiles(Folder, "*.txt")) names.Add(Path.GetFileNameWithoutExtension(f));
                    names.Sort(StringComparer.CurrentCultureIgnoreCase);
                }
            }
            catch (Exception ex) { Log.Write("scripts list: " + ex.Message); }
            var items = new List<string> { Lang.T("Naskah terakhir") };
            items.AddRange(names);
            library.Items = items.ToArray();
            int at = select == null ? 0 : names.IndexOf(select) + 1;
            library.Selected = Math.Max(0, at);
            remove.Enabled = library.Selected > 0;
            picking = false;
        }

        void Pick()
        {
            remove.Enabled = library.Selected > 0;
            if (picking) return;
            if (library.Selected <= 0) { script.Text = Crlf(lastText); return; }
            try { script.Text = Crlf(File.ReadAllText(Path.Combine(Folder, names[library.Selected - 1] + ".txt"))); }
            catch (Exception ex) { Log.Write("script read: " + ex.Message); }
        }

        static string Crlf(string s) { return (s ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n"); }

        // Name from the first line, safe for a file name
        static string NameFor(string text)
        {
            string first = text.Trim();
            int nl = first.IndexOfAny(new[] { '\r', '\n' });
            if (nl > 0) first = first.Substring(0, nl);
            foreach (char bad in Path.GetInvalidFileNameChars()) first = first.Replace(bad, ' ');
            first = first.Trim().TrimEnd('.');
            if (first.Length > 40) first = first.Substring(0, 40).Trim();
            return first.Length > 0 ? first : Lang.T("Naskah");
        }

        void Save()
        {
            if (string.IsNullOrWhiteSpace(script.Text)) { script.Focus(); return; }
            string name = library.Selected > 0 ? names[library.Selected - 1] : NameFor(script.Text);
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, name + ".txt"), script.Text);
            }
            catch (Exception ex) { Log.Write("script save: " + ex.Message); return; }
            Fill(name);
        }

        void Delete()
        {
            if (library.Selected <= 0) return;
            try { File.Delete(Path.Combine(Folder, names[library.Selected - 1] + ".txt")); }
            catch (Exception ex) { Log.Write("script delete: " + ex.Message); }
            Fill(null);
            script.Text = Crlf(lastText);
            script.Focus();
        }

        void Import()
        {
            using (var open = new OpenFileDialog { Filter = Lang.T("Teks atau Markdown") + " (*.txt;*.md)|*.txt;*.md", Title = Lang.T("Impor naskah") })
            {
                if (open.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var info = new FileInfo(open.FileName);
                    if (info.Length > 400000) { script.Text = ""; return; }
                    string text = File.ReadAllText(open.FileName);
                    if (open.FileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) text = PlainMarkdown(text);
                    picking = true;
                    library.Selected = 0;
                    remove.Enabled = false;
                    picking = false;
                    script.Text = Crlf(text.Trim());
                }
                catch (Exception ex) { Log.Write("script import: " + ex.Message); }
            }
        }

        // Read-aloud text: drop Markdown syntax, keep the words
        static string PlainMarkdown(string md)
        {
            var sb = new StringBuilder();
            bool fence = false;
            foreach (var raw in md.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.TrimEnd();
                if (line.TrimStart().StartsWith("```")) { fence = !fence; continue; }
                if (fence) continue;
                line = System.Text.RegularExpressions.Regex.Replace(line, @"^\s{0,3}#{1,6}\s+", "");
                line = System.Text.RegularExpressions.Regex.Replace(line, @"^\s*([-*+]|\d+[.)])\s+", "");
                line = System.Text.RegularExpressions.Regex.Replace(line, @"^\s*>\s?", "");
                line = System.Text.RegularExpressions.Regex.Replace(line, @"!\[[^\]]*\]\([^)]*\)", "");
                line = System.Text.RegularExpressions.Regex.Replace(line, @"\[([^\]]*)\]\([^)]*\)", "$1");
                line = System.Text.RegularExpressions.Regex.Replace(line, @"(\*\*|__|\*|_|`|~~)(.+?)\1", "$2");
                line = System.Text.RegularExpressions.Regex.Replace(line, @"<[^>]+>", "");
                if (System.Text.RegularExpressions.Regex.IsMatch(line, @"^\s*([-*_]\s*){3,}$")) line = "";
                sb.Append(line).Append('\n');
            }
            return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\n{3,}", "\n\n");
        }
    }
}
