using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Deskmate
{
    // Window: theme colours, dark caption, manual DPI
    class KitWindow : Form
    {
        public float Ui = 1f;
        Timer fadeTimer;
        KitPulse fadePulse;
        double fadeStart;

        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);

        static readonly List<WeakReference> openWindows = new List<WeakReference>();

        public KitWindow()
        {
            AutoScaleMode = AutoScaleMode.None;
            BackColor = KitInk.Window;
            ForeColor = KitInk.Text;
            KeyPreview = true;
            ShowInTaskbar = true;
            Icon = AppIcon;
            lock (openWindows) openWindows.Add(new WeakReference(this));
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            StopFade();
            base.OnFormClosed(e);
            lock (openWindows)
            {
                for (int i = openWindows.Count - 1; i >= 0; i--)
                {
                    if (openWindows[i].Target == this) openWindows.RemoveAt(i);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopFade();
                lock (openWindows)
                {
                    for (int i = openWindows.Count - 1; i >= 0; i--)
                    {
                        if (openWindows[i].Target == this) openWindows.RemoveAt(i);
                    }
                }
            }
            base.Dispose(disposing);
        }

        public static void BroadcastThemeChange()
        {
            var targets = new List<KitWindow>();
            lock (openWindows)
            {
                for (int i = openWindows.Count - 1; i >= 0; i--)
                {
                    var target = openWindows[i].Target as KitWindow;
                    if (target == null || target.IsDisposed)
                        openWindows.RemoveAt(i);
                    else if (!targets.Contains(target))
                        targets.Add(target);
                }
            }
            foreach (Form f in Application.OpenForms)
            {
                var kw = f as KitWindow;
                if (kw != null && !kw.IsDisposed && !targets.Contains(kw))
                    targets.Add(kw);
            }
            foreach (var w in targets)
            {
                if (w.IsDisposed) continue;
                Action act = () =>
                {
                    if (w.IsDisposed) return;
                    if (w.IsHandleCreated) Native.DarkFrame(w.Handle, !Ink.Light);
                    w.BackColor = KitInk.Window;
                    w.ForeColor = KitInk.Text;
                    w.Relayout();
                    RefreshTree(w);
                    w.Invalidate(true);
                };
                if (w.InvokeRequired) w.BeginInvoke(act);
                else act();
            }
        }

        static void RefreshTree(Control parent)
        {
            if (parent is KitGroup) parent.BackColor = KitInk.Group;
            foreach (Control c in parent.Controls)
            {
                if (c is KitGroup) c.BackColor = KitInk.Group;
                c.Invalidate();
                RefreshTree(c);
            }
        }

        internal static readonly Icon AppIcon = LoadAppIcon(SystemInformation.IconSize);

        internal static Icon LoadAppIcon(Size size)
        {
            try
            {
                using (var stream = typeof(KitWindow).Assembly.GetManifestResourceStream("Deskmate.ico"))
                    if (stream != null) return new Icon(stream, size);
            }
            catch (Exception ex) { Log.Write("app icon: " + ex.Message); }
            return (Icon)SystemIcons.Application.Clone();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { Ui = GetDpiForWindow(Handle) / 96f; } catch (EntryPointNotFoundException) { }
            Native.DarkFrame(Handle, !Ink.Light);
            Native.RoundCorners(Handle);
        }

        // Soft arrival unless motion is reduced
        protected override void OnLoad(EventArgs e)
        {
            if (!Anim.Reduced) Opacity = 0;
            base.OnLoad(e);
        }

        void StopFade()
        {
            if (fadePulse != null)
            {
                fadePulse.Dispose();
                fadePulse = null;
            }
            if (fadeTimer != null)
            {
                fadeTimer.Stop();
                fadeTimer.Dispose();
                fadeTimer = null;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (Opacity >= 1) return;
            // Paint the first frame (including cached card surfaces) while invisible so the reveal starts on time.
            Update();
            StopFade();
            fadeStart = KitAnim.Now;
            fadePulse = new KitPulse(dt =>
            {
                if (IsDisposed || Disposing || !IsHandleCreated) { StopFade(); return false; }
                float dur = Math.Max(0.04f, Anim.Response(0.125f));
                float k = Ease.Clamp01((float)((KitAnim.Now - fadeStart) / dur));
                Opacity = Ease.OutCubic(k);
                if (k >= 1f) { Opacity = 1; StopFade(); return false; }
                return true;
            });
            fadePulse.Start();
        }

        protected override bool ProcessDialogKey(Keys key)
        {
            if (key == Keys.Escape) { Close(); return true; }
            return base.ProcessDialogKey(key);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_DPICHANGED)
            {
                Ui = ((int)m.WParam & 0xFFFF) / 96f;
                var r = (Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                Bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                Relayout();
                return;
            }
            base.WndProc(ref m);
        }

        // Rebuild on scale, language, theme change
        public virtual void Relayout() { }

        // Reading text follows the Windows text size on top of the window DPI
        public Font UiFont(float px) { return Ink.MakeUiFont(px * Ui * Ink.TextScale, FontStyle.Regular, GraphicsUnit.Pixel); }

        protected Size MaxClientArea()
        {
            var work = Screen.FromHandle(Handle).WorkingArea;
            return new Size(Math.Max(1, work.Width - (Width - ClientSize.Width)),
                Math.Max(1, work.Height - (Height - ClientSize.Height)));
        }
    }

    // Confirmation or notice in the app's own colours, never a native MessageBox
    sealed class KitAsk : KitWindow
    {
        readonly Label text = new Label { AutoSize = false };
        readonly Panel messageScroll = new Panel { AutoScroll = true };
        readonly KitButton yes = new KitButton();
        readonly KitButton no = new KitButton { Text = "Batal" };
        readonly KitButton ok = new KitButton { Text = "Tutup", Visible = false };
        bool two, danger;
        int fullMessageHeight;

        // Esc and the close box mean no; only an explicit confirm proceeds.
        // Destructive confirms paint Danger and open on the dismiss so Enter never deletes;
        // pass danger:false for a safe go-ahead (Primary, focused).
        public static bool Confirm(Form owner, string message, string confirm = "Hapus", string dismiss = "Batal", string title = null, bool danger = true)
        {
            using (var d = new KitAsk(message, true, confirm, dismiss, title))
            {
                d.SetDanger(danger);
                return d.ShowDialog(owner ?? Form.ActiveForm) == DialogResult.Yes;
            }
        }

        void SetDanger(bool on)
        {
            danger = on;
            yes.Primary = !on;
            yes.Danger = on;
        }

        public static void Notice(Form owner, string message, string title = null, string close = "Tutup")
        {
            using (var d = new KitAsk(message, false, "", "", title, close))
                d.ShowDialog(owner ?? Form.ActiveForm);
        }

        KitAsk(string message, bool question, string confirm, string dismiss)
            : this(message, question, confirm, dismiss, null, "Tutup")
        {
        }

        KitAsk(string message, bool question, string confirm, string dismiss, string title, string close = "Tutup")
        {
            two = question;
            // Questions default to destructive; Confirm(danger: false) switches to Primary
            SetDanger(question);
            Text = string.IsNullOrEmpty(title) ? Lang.T(question ? "Konfirmasi" : "Pemberitahuan") : title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            text.Text = message;
            text.AccessibleName = message;
            yes.Text = Lang.T(string.IsNullOrEmpty(confirm) ? "Ya" : confirm);
            no.Text = Lang.T(string.IsNullOrEmpty(dismiss) ? "Batal" : dismiss);
            ok.Text = Lang.T(string.IsNullOrEmpty(close) ? "Tutup" : close);
            yes.Click += delegate { DialogResult = DialogResult.Yes; Close(); };
            no.Click += delegate { DialogResult = DialogResult.No; Close(); };
            ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            messageScroll.Controls.Add(text);
            Controls.AddRange(new Control[] { messageScroll, no, yes, ok });
            // Visibility is a post-parenting property; set it once the buttons are in the tree
            yes.Visible = two;
            no.Visible = two;
            ok.Visible = !two;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Relayout(); }

        public override void Relayout()
        {
            if (!IsHandleCreated) return;
            float s = Ui;
            text.Font = Font = Ink.Text(14f * s);
            yes.Font = no.Font = ok.Font = Ink.Text(13f * s);
            messageScroll.BackColor = BackColor = KitInk.Window;
            text.ForeColor = ForeColor = KitInk.Text;
            Native.ThemeScroll(messageScroll);
            var max = MaxClientArea();
            int pad = (int)(20 * s), top = (int)(22 * s), gap = (int)(12 * s);
            int w = Math.Min((int)(420 * s), max.Width);
            int textW = Math.Max(1, w - pad * 2);
            int firstW = ActionWidth(no, textW, s), lastW = ActionWidth(two ? yes : ok, textW, s);
            int btnH = yes.PreferredControlHeight((int)(36 * s), s);
            bool stacked = two && firstW + gap + lastW > textW;
            int actionH = stacked ? btnH * 2 + gap : btnH;
            int messageGap = (int)(36 * s);
            int room = Math.Max(1, max.Height - top - actionH - pad - messageGap);
            fullMessageHeight = MessageHeight(textW, s);
            int scrollY = -messageScroll.AutoScrollPosition.Y;
            messageScroll.AutoScrollPosition = Point.Empty;
            messageScroll.SetBounds(pad, top, textW, Math.Min(room, fullMessageHeight));
            if (fullMessageHeight > room)
            {
                textW = Math.Max(1, textW - SystemInformation.VerticalScrollBarWidth);
                fullMessageHeight = MessageHeight(textW, s);
            }
            text.SetBounds(0, 0, textW, fullMessageHeight);
            messageScroll.AutoScrollPosition = new Point(0, scrollY);
            int rowY = messageScroll.Bottom + messageGap;
            int right = w - pad;
            // Dismiss left, confirm right; on a narrow screen keep dismiss first.
            yes.SetBounds(right - lastW, rowY + (stacked ? btnH + gap : 0), lastW, btnH);
            no.SetBounds(right - firstW - (stacked ? 0 : lastW + gap), rowY, firstW, btnH);
            ok.SetBounds(right - lastW, rowY, lastW, btnH);
            ClientSize = new Size(w, rowY + actionH + pad);
            if (ActiveControl == null) ActiveControl = !two ? ok : danger ? (Control)no : yes;
        }

        static int ActionWidth(KitButton action, int room, float s)
        {
            return Math.Min(room, Math.Max((int)(96 * s), TextRenderer.MeasureText(action.Text, action.Font).Width + (int)(12 * s)));
        }

        int MessageHeight(int width, float s)
        {
            return Math.Max((int)(24 * s), TextRenderer.MeasureText(text.Text, text.Font, new Size(width, 0),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height);
        }

        protected override bool ProcessDialogKey(Keys key)
        {
            if (fullMessageHeight > messageScroll.Height && (key == Keys.PageUp || key == Keys.PageDown))
            {
                int at = -messageScroll.AutoScrollPosition.Y;
                messageScroll.AutoScrollPosition = new Point(0, Math.Max(0, at + (key == Keys.PageDown ? 1 : -1) * messageScroll.Height));
                return true;
            }
            return base.ProcessDialogKey(key);
        }
    }
}
