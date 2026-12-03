using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Deskmate
{
    // Suggestions go to a Google Form
    static class Feedback
    {
        // Form's formResponse address and its field ids (unwired by default; feedback uses GitHub Issues)
        const string FormUrl = "";
        const string EntryKind = "", EntryText = "", EntryContact = "",
            EntryVersion = "", EntryWindows = "";

        public static bool Ready { get { return FormUrl.Length > 0 && EntryText.Length > 0; } }

        static string Windows()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k == null) return Environment.OSVersion.VersionString;
                    string name = Convert.ToString(k.GetValue("ProductName")), build = Convert.ToString(k.GetValue("CurrentBuild"));
                    int b;
                    // Registry still says 10 on 11
                    if (int.TryParse(build, out b) && b >= 22000) name = name.Replace("Windows 10", "Windows 11");
                    return name + " build " + build;
                }
            }
            catch (Exception) { return Environment.OSVersion.VersionString; }
        }

        // Worker: null when sent, else why not
        public static string Send(string kind, string text, string contact, bool withSystem)
        {
            var fields = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(EntryKind, kind),
                new KeyValuePair<string, string>(EntryText, text),
                new KeyValuePair<string, string>(EntryContact, contact),
                new KeyValuePair<string, string>(EntryVersion, withSystem ? Island.AppVersion + (Lang.English ? " · en" : " · id") : ""),
                new KeyValuePair<string, string>(EntryWindows, withSystem ? Windows() : ""),
            };
            var body = new StringBuilder();
            foreach (var f in fields)
            {
                if (f.Key.Length == 0 || f.Value.Length == 0) continue;
                if (body.Length > 0) body.Append('&');
                body.Append(Uri.EscapeDataString(f.Key)).Append('=').Append(Uri.EscapeDataString(f.Value));
            }
            var r = Web.Send("POST", FormUrl, new Dictionary<string, string> { { "Content-Type", "application/x-www-form-urlencoded" } }, body.ToString(), 20000);
            if (r.Ok) return null;
            Log.Write("saran: " + r.Status);
            return r.Status == 0 ? Lang.T("Gagal terkirim, cek internet") : Lang.F("Formulir menolak ({0})", r.Status);
        }
    }

    // Write a suggestion, send it once
    class FeedbackWindow : KitWindow
    {
        static readonly string[] Kinds = { "Saran fitur", "Ada masalah", "Lainnya" };
        readonly KitSegmented kind = new KitSegmented();
        readonly KitPopup kindMenu = new KitPopup();
        readonly Panel scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        readonly Panel content = new Panel();
        readonly KitText text = new KitText(), contact = new KitText();
        readonly KitSwitch system = new KitSwitch { Checked = true };
        readonly Label contactLabel = new Label(), systemLabel = new Label(), note = new Label(), sendHint = new Label();
        readonly KitButton send = new KitButton(), close = new KitButton();
        bool layingOut;
        RectangleF textWell, contactWell;

        public FeedbackWindow()
        {
            Text = Lang.T("Kirim saran");
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            var names = new string[Kinds.Length];
            for (int i = 0; i < names.Length; i++) names[i] = Lang.T(Kinds[i]);
            kind.Items = kindMenu.Items = names;
            kind.Selected = kindMenu.Selected = 0;
            kind.AccessibleName = kindMenu.AccessibleName = Lang.T("Jenis");
            kind.Changed += i => kindMenu.Selected = i;
            kindMenu.Changed += i => kind.Selected = i;
            text.Multiline = true;
            text.AcceptsReturn = true;
            text.ScrollBars = ScrollBars.Vertical;
            text.MaxLength = 2000;
            text.AccessibleName = Lang.T("Pesan");
            contact.MaxLength = 120;
            contact.AccessibleName = Lang.T("Kontak");
            foreach (var t in new TextBox[] { text, contact })
            {
                t.BorderStyle = BorderStyle.None;
                t.GotFocus += delegate { content.Invalidate(); };
                t.LostFocus += delegate { content.Invalidate(); };
            }
            text.TextChanged += delegate { UpdateSend(); };
            system.AccessibleName = Lang.T("Sertakan versi Deskmate dan Windows");
            foreach (var l in new[] { contactLabel, systemLabel, note, sendHint }) l.UseMnemonic = false;
            contactLabel.Text = Lang.T("Kontak untuk dibalas (opsional): email atau GitHub");
            sendHint.Text = Lang.T("Tulis pesan minimal 3 karakter untuk mengirim");
            send.Text = Lang.T("Kirim");
            send.Primary = true;
            send.Enabled = false;
            send.Click += delegate { Submit(); };
            close.Text = Lang.T("Tutup");
            close.Click += delegate { Close(); };
            content.Controls.AddRange(new Control[] { kind, kindMenu, text, contactLabel, contact, system, systemLabel, note, sendHint, close, send });
            content.Paint += PaintWells;
            scroller.Controls.Add(content);
            Controls.Add(scroller);
            UpdateSend();
        }

        // Kirim needs a message; the hint names what's missing while it's off
        void UpdateSend()
        {
            bool tooShort = text.Text.Trim().Length < 3;
            send.Enabled = !tooShort;
            sendHint.Visible = tooShort;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Relayout();
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); text.Focus(); }

        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (keys == (Keys.Control | Keys.Enter) && send.Enabled) { send.PerformClick(); return true; }
            return base.ProcessCmdKey(ref msg, keys);
        }

        public override void Relayout()
        {
            float s = Ui;
            BackColor = scroller.BackColor = content.BackColor = KitInk.Window;
            Native.DarkFrame(Handle, !Ink.Light);
            kind.Font = kindMenu.Font = Ink.Text(12.5f * s);
            text.Font = contact.Font = Ink.Text(13f * s);
            systemLabel.Font = Ink.Text(12.5f * s);
            contactLabel.Font = note.Font = sendHint.Font = Ink.Text(12f * s);
            systemLabel.Text = Lang.T("Sertakan versi Deskmate dan Windows");
            if (note.Text.Length == 0) note.Text = Lang.T("Dikirim lewat formulir saran Deskmate. Tanpa nama, tanpa isi layar.");
            foreach (var l in new[] { contactLabel, systemLabel, note, sendHint })
            {
                l.BackColor = KitInk.Window;
                l.ForeColor = l == systemLabel ? KitInk.Text : KitInk.Sub;
            }
            foreach (var t in new TextBox[] { text, contact }) { t.BackColor = KitInk.Group; t.ForeColor = KitInk.Text; }
            send.Font = close.Font = kind.Font;
            Native.ThemeScroll(scroller);
            Native.SetCue(contact.Handle, contactLabel.Text);
            var max = MaxClientArea();
            int width = Math.Min(max.Width, Math.Max((int)Math.Round(480 * s), CategoryWidth(s) + (int)Math.Round(48 * s)
                + (Ink.TextScale > 1f ? SystemInformation.VerticalScrollBarWidth : 0)));
            LayoutForm(width, max.Height, true);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (IsHandleCreated && !layingOut) LayoutForm(ClientSize.Width, ClientSize.Height, false);
        }

        int CategoryWidth(float s)
        {
            int widest = 0;
            var font = Ink.Semi(12.5f * s);
            foreach (var k in kind.Items) widest = Math.Max(widest, TextRenderer.MeasureText(k, font).Width);
            return Math.Max((int)Math.Round(330 * s), (widest + (int)Math.Ceiling(24 * s)) * kind.Items.Length);
        }

        void LayoutForm(int w, int room, bool natural)
        {
            if (w <= 0 || room <= 0) return;
            layingOut = true;
            scroller.SuspendLayout();
            int scrollY = -scroller.AutoScrollPosition.Y;
            scroller.AutoScrollPosition = Point.Empty;
            int h = Arrange(w);
            if (h > room)
            {
                w = Math.Max(1, w - SystemInformation.VerticalScrollBarWidth);
                h = Arrange(w);
            }
            content.SetBounds(0, 0, w, h);
            if (natural) ClientSize = new Size(w + (h > room ? SystemInformation.VerticalScrollBarWidth : 0), Math.Min(h, room));
            scroller.ResumeLayout();
            scroller.AutoScrollPosition = new Point(0, scrollY);
            layingOut = false;
            Invalidate(true);
        }

        int Arrange(int w)
        {
            float s = Ui;
            Func<float, int> u = v => (int)Math.Round(v * s);
            int m = u(24), inner = Math.Max(1, w - 2 * m);
            int categoryW = CategoryWidth(s);
            bool popup = categoryW > inner;
            kind.Visible = !popup;
            kindMenu.Visible = popup;
            int categoryH = KitInk.ControlH(kind.Font, u(36), s);
            if (popup) kindMenu.SetBounds(m, u(20), inner, categoryH);
            else kind.SetBounds(m, u(20), categoryW, categoryH);
            textWell = new RectangleF(m, u(20) + categoryH + u(14), inner, Math.Max(u(150), text.Font.Height * 3 + u(20)));
            text.SetBounds(m + u(14), (int)textWell.Y + u(12), Math.Max(1, inner - u(20)), (int)textWell.Height - u(20));
            Native.ThemeScroll(text);
            int contactY = (int)textWell.Bottom + u(10);
            bool showContactLabel = Ink.TextScale > 1f && TextRenderer.MeasureText(contactLabel.Text, contact.Font).Width > inner - u(28);
            contactLabel.Visible = showContactLabel;
            if (showContactLabel)
            {
                contactLabel.SetBounds(m + u(2), contactY, inner - u(2), KitInk.WrapH(contactLabel.Text, contactLabel.Font, inner - u(2)));
                contactY = contactLabel.Bottom + u(6);
            }
            int contactH = KitInk.ControlH(contact.Font, u(38), s);
            contactWell = new RectangleF(m, contactY, inner, contactH);
            contact.SetBounds((int)contactWell.X + u(14), (int)contactWell.Y + (contactH - contact.PreferredHeight) / 2, (int)contactWell.Width - u(28), contact.PreferredHeight);
            // Label wraps beside the switch; the row grows to fit it
            system.Size = new Size(u(46), u(26));
            int labelW = inner - system.Width - u(16);
            int rowY = (int)contactWell.Bottom + u(14), rowH = Math.Max(system.Height, KitInk.WrapH(systemLabel.Text, systemLabel.Font, labelW));
            system.Location = new Point(m + inner - system.Width, rowY + (rowH - system.Height) / 2);
            systemLabel.SetBounds(m + u(2), rowY, labelW, rowH);
            systemLabel.TextAlign = ContentAlignment.MiddleLeft;
            int noteW = inner - u(2);
            note.SetBounds(m + u(2), rowY + rowH + u(8), noteW, Math.Max(u(36), KitInk.WrapH(note.Text, note.Font, noteW)));
            int btnH = send.PreferredControlHeight(u(36), s), by = note.Bottom + u(12);
            foreach (var b in new[] { send, close }) b.Size = new Size(Math.Min(inner, TextRenderer.MeasureText(b.Text, b.Font).Width + u(32)), btnH);
            // Keep the reason near the disabled button; give it its own row before actions when narrow.
            bool stacked = send.Width + close.Width + u(8) > inner;
            int hintW = inner - u(2) - send.Width - close.Width - u(20);
            bool hintAbove = stacked || hintW < u(140);
            if (hintAbove) hintW = inner - u(2);
            int hintH = KitInk.WrapH(sendHint.Text, sendHint.Font, hintW);
            if (hintAbove) { sendHint.SetBounds(m + u(2), by, hintW, hintH); by += hintH + u(8); }
            int rowB = hintAbove ? btnH : Math.Max(btnH, hintH);
            sendHint.TextAlign = ContentAlignment.MiddleLeft;
            if (!hintAbove) sendHint.SetBounds(m + u(2), by, hintW, rowB);
            send.Location = new Point(m + inner - send.Width, by + (rowB - btnH) / 2 + (stacked ? btnH + u(8) : 0));
            close.Location = new Point(stacked ? m + inner - close.Width : send.Left - u(8) - close.Width,
                stacked ? by : send.Top);
            return send.Bottom + u(18);
        }

        // Wells match the quick note
        void PaintWells(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            KitInk.Smooth(g);
            PaintWell(g, textWell, text.Focused);
            PaintWell(g, contactWell, contact.Focused);
        }

        void PaintWell(Graphics g, RectangleF well, bool focused)
        {
            if (well.Width <= 0) return;
            float s = Ui;
            Color edge = focused ? KitInk.Focus : Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : KitInk.Line;
            SkiaKit.DrawSquircleBox(g, well, 12 * s, KitInk.Group, edge, (focused ? 1.6f : Ink.Tactile && !Ink.HighContrast ? 1.3f : 1.2f) * s);
        }

        void Submit()
        {
            string k = Kinds[Math.Max(0, kind.Selected)], t = text.Text.Trim(), c = contact.Text.Trim();
            bool sys = system.Checked;
            send.Enabled = close.Enabled = text.Enabled = contact.Enabled = false;
            send.Text = Lang.T("Mengirim…");
            Relayout();
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err;
                try { err = Feedback.Send(k, t, c, sys); }
                catch (Exception ex) { err = Lang.T("Gagal terkirim, cek internet"); Log.Write("saran: " + ex.Message); }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (IsDisposed) return;
                        if (err == null)
                        {
                            note.Text = Lang.T("Terkirim. Terima kasih sudah meluangkan waktu.");
                            send.Text = Lang.T("Terkirim");
                            close.Enabled = true;
                            close.Text = Lang.T("Tutup");
                            Relayout();
                            close.Focus();
                            return;
                        }
                        // Failed: the text stays for another try
                        note.Text = err;
                        send.Text = Lang.T("Coba lagi");
                        send.Enabled = close.Enabled = text.Enabled = contact.Enabled = true;
                        Relayout();
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }
    }
}
