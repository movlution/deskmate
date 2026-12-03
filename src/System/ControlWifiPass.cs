using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;
using WinTimer = Deskmate.Timer;

namespace Deskmate
{
    partial class Island
    {
        sealed class WifiPassBox : KitWindow
        {
            readonly Wifi.Net net;
            readonly Action<Wifi.Net, string> done;
            readonly KitText box = new KitText();
            readonly Panel eyeHost = new Panel();
            readonly KitButton eye = new KitButton();
            readonly KitButton join = new KitButton { Primary = true };
            readonly KitButton cancel = new KitButton();
            bool revealed;
            RectangleF well, head;

            public WifiPassBox(Wifi.Net net, Action<Wifi.Net, string> done)
            {
                this.net = net;
                this.done = done;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                KeyPreview = true;
                Text = net.Ssid;
                box.BorderStyle = BorderStyle.None;
                box.Multiline = false;
                box.UseSystemPasswordChar = true;
                box.AccessibleName = Lang.T("Kata sandi");
                join.Text = Lang.T("Sambungkan");
                cancel.Text = Lang.T("Batal");
                cancel.Click += delegate { Close(); };
                join.Enabled = false;
                UpdateEye();
                eye.Click += delegate
                {
                    revealed = !revealed;
                    box.UseSystemPasswordChar = !revealed;
                    UpdateEye();
                    box.Focus();
                };
                box.TextChanged += delegate { join.Enabled = box.Text.Length > 0; };
                join.Click += delegate { Commit(); };
                box.KeyDown += delegate (object sender, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Commit(); }
                    else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Close(); }
                };
                KeyDown += delegate (object sender, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Close(); }
                };
                Controls.Add(box);
                eyeHost.Controls.Add(eye);
                Controls.Add(eyeHost);
                Controls.Add(cancel);
                Controls.Add(join);
                Deactivate += delegate { if (!IsDisposed) Close(); };
            }

            void UpdateEye()
            {
                eye.Text = revealed ? "\uED1A" : "\uE7B3";
                eye.AccessibleName = Lang.T(revealed ? "Sembunyikan kata sandi" : "Tampilkan kata sandi");
            }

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
                int width = (int)(360 * s);
                // Cached fonts carry the Windows text size; every box below is sized from them
                box.Font = Ink.Text(14f * s);
                join.Font = cancel.Font = Ink.Text(12.5f * s);
                head = new RectangleF(16 * s, 12 * s, width - 32 * s, Math.Max(20 * s, Ink.Text(13f * s).Height));
                float boxH = box.PreferredHeight;
                well = new RectangleF(16 * s, head.Bottom + 6 * s, width - 32 * s, Math.Max(42 * s, boxH + 18 * s));
                box.BackColor = KitInk.Group;
                box.ForeColor = KitInk.Text;
                int eyeD = (int)(30 * s);
                box.SetBounds((int)(28 * s), (int)(well.Y + (well.Height - boxH) / 2), width - (int)(86 * s), (int)boxH);
                Native.SetCue(box.Handle, Lang.T("Kata sandi"));
                eye.Font = Ink.Icons(14f * s);
                eyeHost.BackColor = KitInk.Group;
                eyeHost.SetBounds((int)(well.Right - 4 * s) - eyeD, (int)(well.Y + (well.Height - eyeD) / 2), eyeD, eyeD);
                eye.SetBounds(0, 0, eyeD, eyeD);
                // Dismiss left, confirm right, both on the field's edges
                int rowY = (int)(well.Bottom + 12 * s), rowH = join.PreferredControlHeight((int)(36 * s), s);
                int jw = Math.Max((int)(104 * s), TextRenderer.MeasureText(join.Text, join.Font).Width + (int)(32 * s));
                int cw = Math.Max((int)(82 * s), TextRenderer.MeasureText(cancel.Text, cancel.Font).Width + (int)(32 * s));
                join.SetBounds((int)well.Right - jw, rowY, jw, rowH);
                cancel.SetBounds((int)well.X, rowY, cw, rowH);
                ClientSize = new Size(width, rowY + rowH + (int)(16 * s));
                Invalidate();
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                box.Focus();
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(KitInk.Window);
                KitInk.Smooth(g);
                float s = Ui;
                KitInk.Draw(g, Ink.Str(Ink.IcoLock), Ink.Icons(12.5f * s), KitInk.Sub, new RectangleF(head.X, head.Y, 18 * s, head.Height), ContentAlignment.MiddleCenter);
                KitInk.Draw(g, net.Ssid, Ink.Text(13f * s), KitInk.Text, new RectangleF(head.X + 22 * s, head.Y, head.Width - 22 * s, head.Height), ContentAlignment.MiddleLeft);
                SkiaKit.DrawSquircleBox(g, well, 12 * s, KitInk.Group, Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : KitInk.Faint, 1.3f * s);
            }

            void Commit()
            {
                if (box.Text.Length == 0) return;
                string pass = box.Text;
                Close();
                done(net, pass);
            }
        }
    }
}
