using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Deskmate
{
    // Quick note: one line, Ctrl+Alt+N
    partial class Island
    {
        const int NoteHotkey = 13;
        NoteBox noteBox;
        // Text left in the popup when it closed without saving; it comes back next time
        string noteDraft = "";

        static string NotesPath { get { return Path.Combine(Settings.Dir, "catatan.md"); } }

        void OpenNote()
        {
            if (noteBox != null && !noteBox.IsDisposed)
            {
                if (!noteBox.Visible) noteBox.Show();
                noteBox.Activate();
                return;
            }
            var targets = new List<string> { "rak" };
            if (sources != null && sources.Find("todoist") != null) targets.Add("todoist");
            if (sources != null && sources.Find("notion") != null) targets.Add("notion");
            var nb = new NoteBox(targets, settings.Get("note.to", "rak"), SaveNote, noteDraft);
            nb.FormClosed += delegate { noteDraft = nb.Draft; };
            noteBox = nb;
            // Just under the island
            var area = Screen.FromHandle(Handle).WorkingArea;
            noteBox.StartPosition = FormStartPosition.Manual;
            noteBox.Show();
            noteBox.Location = new Point(area.X + (area.Width - noteBox.Width) / 2, area.Y + (int)(70 * scale));
            Native.SetForegroundWindow(noteBox.Handle);
        }

        void SaveNote(string text, string to, Action<bool> done = null)
        {
            settings.Set("note.to", to);
            settings.Save();
            text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (text.Length == 0) { if (done != null) done(true); return; }
            if (to == "rak")
            {
                if (DriveNotesLoading)
                {
                    ShowInfo(IcoShelf, Lang.T("Memuat…"), "", true);
                    if (done != null) done(false);
                    return;
                }
                try
                {
                    if (workWin != null && !workWin.IsDisposed && !workWin.FlushQuickNoteDraft())
                    {
                        if (done != null) done(false);
                        return;
                    }
                    NoteFiles.AppendQuick("- " + DateTime.Now.ToString("yyyy-MM-dd HH.mm") + "  " + text + Environment.NewLine);
                }
                catch (Exception ex)
                {
                    Log.Write("note: " + ex.Message);
                    ShowInfo(IcoShelf, Lang.T("Catatan gagal disimpan"), "", true);
                    if (done != null) done(false);
                    return;
                }

                // The append is durable; a refresh failure must not make it retryable.
                try
                {
                    ScheduleDriveNotesUpload();
                    if (workWin != null && !workWin.IsDisposed) workWin.RefreshQuickNote();
                    if (settings.GetBool("shelf", true)) AddToShelf(new[] { NotesPath });
                    ShowInfo(IcoShelf, Lang.T("Disimpan ke catatan"), Preview(text, 40), true);
                }
                catch (Exception ex) { Log.Write("note refresh: " + ex.Message); }
                if (done != null) done(true);
                return;
            }
            string name = NoteTargetName(to);
            Action<string> finish = err =>
            {
                if (err == null) ShowInfo(Ink.IcoCalendar, Lang.F("Tugas baru di {0}", name), Preview(text, 40), true);
                else ShowInfo(Ink.IcoCalendar, err, "", true);
                if (done != null) done(err == null);
            };
            if (sources == null) finish(Lang.T("Sumbernya sudah dilepas"));
            else sources.Create(to, text, finish);
        }

        // Where a quick note can go; null for a target this box does not know
        static string NoteTargetName(string to)
        {
            return to == "rak" ? Lang.T("Rak") : to == "notion" ? "Notion" : to == "todoist" ? "Todoist" : null;
        }

        class NoteBox : KitWindow
        {
            readonly KitText box = new KitText();
            readonly KitSegmented seg = new KitSegmented();
            readonly KitButton save = new KitButton { Primary = true };
            readonly List<string> targets;
            readonly Action<string, string, Action<bool>> done;
            RectangleF well;
            bool committed;
            bool pending;

            // Unsaved text, or "" once it was saved
            public string Draft { get { return committed ? "" : box.Text; } }

            public NoteBox(List<string> targets, string last, Action<string, string, Action<bool>> done, string draft)
            {
                // Unknown destinations are dropped; the Rak is always there
                this.targets = targets.FindAll(t => NoteTargetName(t) != null);
                if (!this.targets.Contains("rak")) this.targets.Insert(0, "rak");
                this.done = done;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                Text = Lang.T("Catatan kilat");
                box.BorderStyle = BorderStyle.None;
                box.Multiline = false;
                box.Text = draft ?? "";
                seg.Items = this.targets.ConvertAll<string>(NoteTargetName).ToArray();
                seg.Selected = Math.Max(0, this.targets.IndexOf(last));
                seg.AccessibleName = Lang.T("Simpan ke");
                save.Text = Lang.T("Simpan");
                save.Click += delegate { Commit(); };
                box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Commit(); } };
                Controls.Add(box);
                Controls.Add(seg);
                Controls.Add(save);
                // Keep the same draft and submission alive when the pending popup loses focus.
                Deactivate += delegate
                {
                    if (!Visible || IsDisposed || Disposing || committed) return;
                    if (pending) Hide();
                    else Close();
                };
            }

            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                base.OnFormClosing(e);
                if (pending && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                }
            }

            // Shadow for a frameless popup
            protected override CreateParams CreateParams
            {
                get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; }
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                Relayout();
            }

            public override void Relayout()
            {
                float s = Ui;
                BackColor = KitInk.Window;
                int width = (int)(460 * s);
                // Cached fonts already carry the Windows text size; the well and row grow with them
                box.Font = Ink.Text(15f * s);
                box.BackColor = KitInk.Group;
                box.ForeColor = KitInk.Text;
                float boxH = box.PreferredHeight;
                well = new RectangleF(16 * s, 12 * s, width - 32 * s, Math.Max(44 * s, boxH + 20 * s));
                box.SetBounds((int)(30 * s), (int)(well.Y + (well.Height - boxH) / 2), width - (int)(60 * s), (int)boxH);
                Native.SetCue(box.Handle, Lang.T("Tulis catatan"));
                seg.Font = save.Font = Ink.Text(12.5f * s);
                var selectedFont = Ink.Semi(12.5f * s);
                int pad = (int)(16 * s), gap = (int)(10 * s), inner = width - 2 * pad;
                int rowY = (int)well.Bottom + gap;
                int rowH = Math.Max(save.PreferredControlHeight((int)(36 * s), s), KitInk.ControlH(selectedFont, (int)(36 * s), s));
                bool multiple = seg.Items.Length > 1;
                int destW = TextRenderer.MeasureText(Lang.T("Disimpan ke Rak"), seg.Font).Width + (int)(4 * s);
                if (multiple)
                {
                    int labelW = 0;
                    foreach (var it in seg.Items)
                        labelW = Math.Max(labelW, Math.Max(TextRenderer.MeasureText(it, seg.Font).Width, TextRenderer.MeasureText(it, selectedFont).Width));
                    destW = (labelW + (int)(30 * s)) * seg.Items.Length;
                }
                destW = Math.Min(destW, inner);
                int saveW = Math.Min(inner, TextRenderer.MeasureText(save.Text, save.Font).Width + (int)(32 * s));
                int saveY = destW + gap + saveW > inner ? rowY + rowH + gap : rowY;
                seg.SetBounds(pad, rowY, destW, rowH);
                seg.Visible = multiple;
                save.SetBounds(width - pad - saveW, saveY, saveW, rowH);
                ClientSize = new Size(width, save.Bottom + (int)(14 * s));
                Invalidate();
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                box.Focus();
                box.Select(box.Text.Length, 0);
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(KitInk.Window);
                KitInk.Smooth(g);
                float s = Ui;
                // Text well with a quiet focus ring
                SkiaKit.DrawSquircleBox(g, well, 12 * s, KitInk.Group, Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : KitInk.Faint, (Ink.Tactile && !Ink.HighContrast ? 1.3f : 1.2f) * s);
                // One destination: say where it goes
                if (seg.Items.Length == 1)
                    KitInk.Draw(g, Lang.T("Disimpan ke Rak"), seg.Font, KitInk.Sub,
                        new RectangleF(seg.Left + 4 * s, seg.Top, seg.Width - 4 * s, seg.Height), ContentAlignment.MiddleLeft);
            }

            void Commit()
            {
                if (pending || done == null) return;
                string to = targets[Math.Max(0, Math.Min(targets.Count - 1, seg.Selected))];
                SetPending(true);
                done(box.Text, to, succeeded =>
                {
                    if (IsDisposed || Disposing) return;
                    if (!succeeded) { SetPending(false); return; }
                    committed = true;
                    pending = false;
                    Close();
                });
            }

            void SetPending(bool value)
            {
                pending = value;
                box.ReadOnly = value;
                seg.Enabled = save.Enabled = !value;
                save.Text = Lang.T(value ? "Menyimpan…" : "Simpan");
                Relayout();
            }
        }
    }
}
