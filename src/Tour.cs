using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Deskmate
{
    // First run: guided tour under island
    partial class Island
    {
        TourCard tour;

        // Step: text, optional done check
        class TourStep
        {
            public string Title, Body;
            public Func<bool> Done;
            public Action OpenSettings;
        }

        public void StartTour()
        {
            if (tour != null && !tour.IsDisposed) { tour.Activate(); return; }
            hiddenByUser = false;
            expanded = false;
            Kick();
            tour = new TourCard(this, TourSteps());
            tour.FormClosed += delegate
            {
                settings.Set("tour.done", true);
                settings.Save();
                tour = null;
            };
            tour.Show();
            PlaceTour();
            Native.SetForegroundWindow(tour.Handle);
        }

        // The steps for this user's setup; the render harness draws these too
        TourStep[] TourSteps()
        {
            int startPage = -1;
            bool hover = settings.Get("panel.open", "hover") != "click";
            string dictKey = settings.Get("dictate.key", "rctrl") == "ralt" ? Lang.T("Alt kanan") : Lang.T("Ctrl kanan");
            string rapatKey = HotkeyText(RapatHotkey), navKey = HotkeyText(KeysHotkey), workKey = HotkeyText(WorkHotkey), suruhKey = HotkeyText(SuruhHotkey);
            // Only the tabs this user shows
            var tabNames = new List<string>();
            foreach (int pg in tabs) tabNames.Add(TabLabel(pg));
            string voice = Lang.F("Tahan {0}, bicara, lalu lepas: teksnya ditempel di aplikasi aktif.", dictKey) + " "
                + (rapatKey.Length > 0 ? Lang.F("{0} merekam rapat tanpa bot.", rapatKey)
                    : Lang.T("Rekam rapat tanpa bot lewat ikon Deskmate di tray."))
                + (DictOn ? "" : " " + Lang.T("Siapkan dulu di Pengaturan › AI & Dikte."));
            string ask = (DictOn ? Lang.F("Tahan Shift+{0} lalu ucapkan perintah.", dictKey)
                    : suruhKey.Length > 0 ? Lang.F("Tekan {0} lalu ketik perintah.", suruhKey)
                    : Lang.T("Ketik perintah di Suruh Deskmate dari dock atau tray."))
                + " " + Lang.T("Misalnya \"timer 25 menit\" atau \"catat beli galon\", tanpa internet.");
            string menu = Lang.T("Ikon Deskmate di tray membuka timer, teleprompter, catatan kilat, cermin kamera, dan Pengaturan.")
                + (navKey.Length > 0 ? " " + Lang.F("{0} memakai island dengan keyboard.", navKey) : "");
            // Follows what setup chose for the dock
            string dock = !DockBarOn
                ? Lang.T("Dock sedang mati. Nyalakan di Pengaturan › Dock & Taskbar.")
                : settings.GetBool("dockbar.replace", false)
                    ? Lang.T("Dock menggantikan taskbar Windows: klik ikon untuk membuka, klik kanan untuk menyematkan. Atur di Pengaturan › Dock & Taskbar.")
                    : Lang.T("Dock di tepi bawah menampung aplikasi, jendela terbuka, dan widget. Atur di Pengaturan › Dock & Taskbar.");
            return new[]
            {
                new TourStep { Title = Lang.T("Ini Deskmate"), Body = Lang.T("Island di tepi atas membesar saat ada yang terjadi: lagu, pesan, izin agen, unduhan, atau flashdisk.") },
                new TourStep { Title = Lang.T("Dock dan taskbar"), Body = dock },
                new TourStep { Title = Lang.T("Tugas dan catatan"), Body = workKey.Length > 0 ? Lang.F("Tekan {0} untuk membuka Tugas dan catatan: daftar tugas dan catatan dalam satu jendela.", workKey) : Lang.T("Buka Tugas dan catatan dari dock atau ikon tray: daftar tugas dan catatan dalam satu jendela.") },
                new TourStep
                {
                    Title = Lang.T("Buka panel"),
                    Body = hover ? Lang.T("Arahkan kursor ke island di atas. Panelnya terbuka sendiri.") : Lang.T("Klik island di atas untuk membuka panelnya."),
                    Done = () => expanded,
                },
                new TourStep
                {
                    Title = Lang.T("Pindah tab"),
                    Body = Lang.F("Scroll di atas panel atau klik ikon di atasnya untuk pindah tab: {0}.", string.Join(", ", tabNames.ToArray())),
                    Done = () => { if (!expanded) return false; if (startPage < 0) startPage = page; return page != startPage; },
                },
                new TourStep
                {
                    Title = Lang.T("Agen coding"),
                    Body = Lang.T("Sambungkan Claude Code, Codex, Antigravity, atau Copilot CLI di Pengaturan › Agen Coding. Belum terpasang? Pilih Cara pasang."),
                    OpenSettings = OpenAgentSettings,
                },
                new TourStep { Title = Lang.T("Tugas dan pesan"), Body = Lang.T("Tugas dari Kulia, Notion, Todoist, atau iCal masuk ke tab Kerja; pesan dikelompokkan per pengirim. Sambungkan di Pengaturan › Tugas & Kalender.") },
                new TourStep { Title = Lang.T("Rak dan ubah format"), Body = Lang.T("Seret berkas ke island, lalu lepas di Taruh di rak untuk menyimpan, atau di Ubah format untuk mengonversi.") },
                new TourStep { Title = Lang.T("Dikte dan rapat"), Body = voice },
                new TourStep { Title = Lang.T("Suruh Deskmate"), Body = ask },
                new TourStep { Title = Lang.T("Menu dan Pengaturan"), Body = menu },
            };
        }

        // Just under the island, following its size
        void PlaceTour()
        {
            if (tour == null || tour.IsDisposed || tour.Pinned) return;
            int cx = lastShellPx.Width > 0 ? lastLeft + lastShellPx.X + lastShellPx.Width / 2 : monitorPx.Left + monitorPx.Width / 2;
            int y = lastTop + (int)((shell.Y + Math.Max(sh.Target, 30) + 14) * scale);
            y = Math.Max(monitorPx.Top + 12, Math.Min(y, monitorPx.Bottom - tour.Height - 60));
            int x = Math.Max(monitorPx.Left + 12, Math.Min(monitorPx.Right - tour.Width - 12, cx - tour.Width / 2));
            tour.Glide(new Point(x, y));
        }

        class TourCard : KitWindow
        {
            readonly Island isle;
            readonly TourStep[] steps;
            readonly Panel scroller = new Panel { AutoScroll = true };
            readonly Label count = new Label(), title = new Label(), body = new Label();
            readonly KitButton next = new KitButton(), back = new KitButton(), skip = new KitButton();
            readonly KitButton openSettings = new KitButton();
            readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 200 };
            readonly System.Windows.Forms.Timer glide = new System.Windows.Forms.Timer { Interval = 15 };
            readonly Icon brandIcon = KitWindow.LoadAppIcon(new Size(256, 256));
            int at;
            DateTime doneSince = DateTime.MinValue;
            Point target;
            bool placed, layingOut;
            int progressY;

            // Dragged by hand: stays put
            public bool Pinned;

            [DllImport("user32.dll")] static extern bool ReleaseCapture();
            [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

            public TourCard(Island isle, TourStep[] steps)
            {
                this.isle = isle;
                this.steps = steps;
                Text = Lang.T("Tur Deskmate");
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                foreach (var l in new[] { count, title, body })
                {
                    l.UseMnemonic = false;
                    l.MouseDown += (s, e) => Drag(e);
                    l.DoubleClick += delegate { Unpin(); };
                    scroller.Controls.Add(l);
                }
                next.Primary = true;
                next.Click += delegate { Go(at + 1); };
                back.Click += delegate { Go(at - 1); };
                skip.Click += delegate { Close(); };
                openSettings.Click += delegate { if (steps[at].OpenSettings != null) steps[at].OpenSettings(); };
                scroller.Controls.AddRange(new Control[] { openSettings, skip, back, next });
                scroller.MouseDown += (s, e) => Drag(e);
                scroller.DoubleClick += delegate { Unpin(); };
                scroller.Paint += PaintStep;
                Controls.Add(scroller);
                AcceptButton = next;
                // Doable steps advance once done
                watch.Tick += delegate
                {
                    isle.PlaceTour();
                    var d = steps[at].Done;
                    if (d == null || !d()) { doneSince = DateTime.MinValue; return; }
                    if (doneSince == DateTime.MinValue) doneSince = DateTime.UtcNow;
                    // Let the change be seen first
                    else if ((DateTime.UtcNow - doneSince).TotalSeconds > 1.2) Go(at + 1);
                };
                glide.Tick += delegate { Step(); };
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { watch.Dispose(); glide.Dispose(); brandIcon.Dispose(); }
                base.Dispose(disposing);
            }

            // Frameless popup with the system shadow
            protected override CreateParams CreateParams
            {
                get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; }
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                Go(0);
                watch.Start();
            }

            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Drag(e); }

            protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); Unpin(); }

            void Drag(MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left || e.Clicks > 1) return;
                ReleaseCapture();
                SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
            }

            void Unpin()
            {
                Pinned = false;
                isle.PlaceTour();
            }

            protected override void WndProc(ref Message m)
            {
                // WM_ENTERSIZEMOVE: the user took it
                if (m.Msg == 0x0231) { Pinned = true; glide.Stop(); }
                base.WndProc(ref m);
            }

            public void Glide(Point to)
            {
                target = to;
                if (!placed || Anim.Reduced) { placed = true; Location = to; return; }
                if (Location != to && !glide.Enabled) glide.Start();
            }

            // Eases toward the island's new edge
            void Step()
            {
                if (Pinned) { glide.Stop(); return; }
                var p = Location;
                int dx = target.X - p.X, dy = target.Y - p.Y;
                if (Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1) { Location = target; glide.Stop(); return; }
                // Always advance at least one pixel; rounding used to stall 2px away forever.
                Location = new Point(p.X + GlideDelta(dx), p.Y + GlideDelta(dy));
            }

            static int GlideDelta(int delta)
            {
                return delta == 0 ? 0 : Math.Sign(delta) * Math.Max(1, (int)Math.Round(Math.Abs(delta) * 0.22));
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keys)
            {
                if (keys == Keys.Left && at > 0) { Go(at - 1); return true; }
                if (keys == Keys.Right) { Go(at + 1); return true; }
                return base.ProcessCmdKey(ref msg, keys);
            }

            void Go(int i)
            {
                if (i >= steps.Length) { Close(); return; }
                at = Math.Max(0, i);
                doneSince = DateTime.MinValue;
                scroller.AutoScrollPosition = Point.Empty;
                Relayout();
                // Keep the start of a long step in view; Enter still follows AcceptButton.
                if (IsHandleCreated && next.Bottom <= scroller.ClientSize.Height) next.Focus();
                AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
                // Screen readers hear each step
                body.AccessibleName = title.Text + ". " + body.Text;
                // The island waves hello
                if (at == 0) isle.ShowInfo('\0', Lang.T("Ini Deskmate"), "", true);
            }

            public override void Relayout()
            {
                float s = Ui;
                Func<float, int> u = v => (int)Math.Round(v * s);
                BackColor = scroller.BackColor = KitInk.Window;
                Native.DarkFrame(Handle, !Ink.Light);
                Native.ThemeScroll(scroller);
                var max = MaxClientArea();
                int w = Math.Min(u(420 * Math.Min(Ink.TextScale, 1.5f)), max.Width - u(24));
                LayoutCard(w, Math.Max(1, max.Height - u(60)), true);
                isle.PlaceTour();
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                if (IsHandleCreated && !layingOut) LayoutCard(ClientSize.Width, ClientSize.Height, false);
            }

            void LayoutCard(int w, int height, bool natural)
            {
                if (w <= 0 || height <= 0) return;
                layingOut = true;
                int top = (int)Math.Round(16 * Ui);
                int room = Math.Max(1, height - top);
                scroller.SuspendLayout();
                int scrollY = -scroller.AutoScrollPosition.Y;
                scroller.AutoScrollPosition = Point.Empty;
                int h = Arrange(w);
                if (h > room) h = Arrange(w - SystemInformation.VerticalScrollBarWidth);
                scroller.SetBounds(0, top, w, Math.Min(h, room));
                scroller.AutoScrollMinSize = h > room ? new Size(0, h) : Size.Empty;
                if (natural) ClientSize = new Size(w, scroller.Bottom);
                scroller.ResumeLayout();
                scroller.AutoScrollPosition = new Point(0, scrollY);
                layingOut = false;
                Invalidate(true);
            }

            int Arrange(int w)
            {
                float s = Ui;
                Func<float, int> u = v => (int)Math.Round(v * s);
                int pad = u(24), edge = u(16), gap = u(8), inner = w - pad * 2;
                var step = steps[at];
                count.Text = Lang.F("{0} dari {1}", at + 1, steps.Length);
                count.Font = Ink.Text(12f * s);
                count.ForeColor = KitInk.Sub;
                title.Text = step.Title;
                title.Font = Ink.Display(22f * s);
                title.ForeColor = KitInk.Text;
                body.Text = step.Body;
                body.Font = Ink.Text(13f * s);
                body.ForeColor = KitInk.Sub;
                foreach (var l in new[] { count, title, body }) l.BackColor = KitInk.Window;
                Size counter = TextRenderer.MeasureText(count.Text, count.Font);
                count.SetBounds(pad, u(6), Math.Min(inner, counter.Width), counter.Height);
                bool separateProgress = count.Right + u(8 + steps.Length * 12) > w - pad;
                progressY = separateProgress ? count.Height + u(12) : count.Height / 2;
                int titleInset = at == 0 ? u(68) : 0;
                int titleW = inner - titleInset;
                title.SetBounds(pad + titleInset, count.Bottom + u(separateProgress ? 34 : 18),
                    titleW, KitInk.WrapH(title.Text, title.Font, titleW));
                int bodyY = Math.Max(title.Bottom, at == 0 ? title.Top + u(52) : title.Bottom) + u(14);
                body.SetBounds(pad, bodyY, inner, KitInk.WrapH(body.Text, body.Font, inner));
                // Doable steps say so instead of Lanjut
                bool doable = step.Done != null;
                next.Text = at == steps.Length - 1 ? Lang.T("Selesai") : doable ? Lang.T("Lewati langkah") : Lang.T("Lanjut");
                next.Primary = !doable;
                back.Text = Lang.T("Kembali");
                bool showBack = at > 0, showSkip = at < steps.Length - 1;
                back.Visible = showBack;
                skip.Text = Lang.T("Tutup tur");
                skip.Visible = showSkip;
                int btnH = u(36), by = body.Bottom + u(24);
                var buttonFont = Ink.Text(12.5f * s);
                openSettings.Visible = step.OpenSettings != null;
                if (step.OpenSettings != null)
                {
                    openSettings.Text = Lang.T("Atur agen");
                    openSettings.Font = buttonFont;
                    openSettings.SetBounds(pad, by, Math.Min(inner, TextRenderer.MeasureText(openSettings.Text, openSettings.Font).Width + u(32)), openSettings.PreferredControlHeight(btnH, s));
                    by = openSettings.Bottom + u(12);
                }
                foreach (var b in new[] { next, back, skip })
                {
                    b.Font = buttonFont;
                    b.Size = new Size(Math.Min(w - edge * 2, TextRenderer.MeasureText(b.Text, b.Font).Width + u(32)), b.PreferredControlHeight(btnH, s));
                    b.Top = by;
                }
                // One row: Tutup tur left, Kembali and Lanjut right
                int navW = next.Width + (showBack ? back.Width + gap : 0);
                bool stacked = showSkip && skip.Width + u(12) + navW > w - edge * 2;
                int x0 = stacked ? pad : edge;
                skip.Left = x0;
                // Doesn't fit: Tutup tur gets its own row above, aligned with Atur agen
                if (stacked) by += skip.Height + gap;
                next.SetBounds(w - x0 - next.Width, by, next.Width, next.Height);
                // Still too narrow: Kembali above Lanjut, both right-aligned
                bool split = showBack && navW > w - x0 * 2;
                back.SetBounds(split ? w - x0 - back.Width : next.Left - gap - back.Width, by, back.Width, back.Height);
                if (split) next.Top = back.Bottom + gap;
                return next.Bottom + u(20);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g = e.Graphics;
                KitInk.Smooth(g);
                float s = Ui;
                // Grabber stays in place when the card scrolls.
                KitInk.FillRound(g, new RectangleF(ClientSize.Width / 2f - 18 * s, 8 * s, 36 * s, 4 * s), 2 * s, KitInk.Line);
            }

            void PaintStep(object sender, PaintEventArgs e)
            {
                var g = e.Graphics;
                float s = Ui;
                KitInk.Smooth(g);
                if (at == 0)
                    g.DrawIcon(brandIcon, new Rectangle((int)(24 * s), title.Top, (int)(52 * s), (int)(52 * s)));
                // Progress: one dot per step
                float r = 3f * s, gap = 6f * s, x = scroller.ClientSize.Width - 24 * s, y = count.Top + progressY;
                for (int i = steps.Length - 1; i >= 0; i--)
                {
                    float wDot = i == at ? 14 * s : r * 2;
                    x -= wDot;
                    KitInk.FillRound(g, new RectangleF(x, y - r, wDot, r * 2), r, i == at ? KitInk.Accent : i < at ? KitInk.Sub : KitInk.Line);
                    x -= gap;
                }
            }
        }
    }
}
