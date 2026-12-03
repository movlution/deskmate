using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        sealed partial class GoogleEventDialog : KitWindow
        {
            readonly Island island;
            readonly bool isEdit;
            readonly string eventId;
            readonly DateTime initialDay;
            readonly string accountEmail;

            readonly Label headerLabel = new Label { AutoSize = false };
            readonly Label emailLabel = new Label { AutoSize = false };
            readonly RoundedField titleField = new RoundedField();
            readonly RoundedField locationField = new RoundedField();

            readonly EventPillButton chipToday = new EventPillButton { Subtle = true };
            readonly EventPillButton chipTomorrow = new EventPillButton { Subtle = true };
            readonly EventPillButton chipWeek = new EventPillButton { Subtle = true };

            readonly EventPillButton prevDayBtn = new EventPillButton { Text = "‹", Radius = 9f };
            readonly EventPillButton dateBtn = new EventPillButton { Radius = 9f };
            readonly EventPillButton nextDayBtn = new EventPillButton { Text = "›", Radius = 9f };

            readonly KitCheck allDay = new KitCheck();
            readonly EventPillButton dur30 = new EventPillButton { Subtle = true };
            readonly EventPillButton dur60 = new EventPillButton { Subtle = true };
            readonly EventPillButton dur120 = new EventPillButton { Subtle = true };

            readonly EventPillButton startBtn = new EventPillButton { Radius = 9f };
            readonly Label timeSep = new Label { AutoSize = false, Text = "→", TextAlign = ContentAlignment.MiddleCenter };
            readonly EventPillButton endBtn = new EventPillButton { Radius = 9f };

            readonly Label warning = new Label { AutoSize = false };
            readonly EventPillButton deleteBtn = new EventPillButton { Negative = true };
            readonly KitButton cancel = new KitButton();
            readonly KitButton save = new KitButton { Primary = true };

            DateTime chosen;
            int startMinutes;
            int endMinutes;
            bool busy, layingOut;

            public bool IsEdit { get { return isEdit; } }
            public string EventId { get { return eventId; } }
            public DateTime InitialDay { get { return initialDay; } }

            public GoogleEventDialog(Island island, DateTime initialDay)
                : this(island, initialDay, null)
            {
            }

            public GoogleEventDialog(Island island, ClassSlot existing)
                : this(island, existing != null && existing.Start != DateTime.MinValue ? existing.Start.Date : DateTime.Today, existing)
            {
            }

            GoogleEventDialog(Island island, DateTime day, ClassSlot existing)
            {
                this.island = island;
                isEdit = existing != null && !string.IsNullOrEmpty(existing.Id);
                eventId = isEdit ? existing.Id : "";
                initialDay = day.Date;
                chosen = initialDay;
                accountEmail = island != null ? (island.GoogleCalendarEmail ?? "").Trim() : "";

                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = MinimizeBox = false;
                StartPosition = FormStartPosition.CenterScreen;
                ShowInTaskbar = false;
                TopMost = true;
                AutoScroll = true;

                if (isEdit)
                {
                    titleField.Box.Text = existing.Title ?? "";
                    locationField.Box.Text = existing.Room ?? "";
                    allDay.Checked = existing.AllDay;
                    if (existing.AllDay)
                    {
                        startMinutes = 9 * 60;
                        endMinutes = 10 * 60;
                    }
                    else
                    {
                        startMinutes = existing.Start.Hour * 60 + existing.Start.Minute;
                        int rawEnd = (int)Math.Round((existing.End - existing.Start.Date).TotalMinutes);
                        if (rawEnd <= startMinutes) rawEnd = Math.Min(1439, startMinutes + 60);
                        if (rawEnd > 1439) rawEnd = 1439;
                        endMinutes = rawEnd;
                    }
                }
                else
                {
                    if (chosen == DateTime.Today)
                    {
                        var now = DateTime.Now;
                        int nowMins = now.Hour * 60 + now.Minute;
                        int nextSlot = ((nowMins / 30) + 1) * 30;
                        if (nextSlot >= 23 * 60 + 30)
                        {
                            startMinutes = 23 * 60 + 30;
                            endMinutes = 23 * 60 + 59;
                        }
                        else
                        {
                            startMinutes = nextSlot;
                            endMinutes = Math.Min(23 * 60 + 59, startMinutes + 60);
                        }
                    }
                    else
                    {
                        startMinutes = 9 * 60;
                        endMinutes = 10 * 60;
                    }
                }

                chipToday.Click += delegate { SetDate(DateTime.Today); };
                chipTomorrow.Click += delegate { SetDate(DateTime.Today.AddDays(1)); };
                chipWeek.Click += delegate { SetDate(DateTime.Today.AddDays(7)); };
                prevDayBtn.Click += delegate { SetDate(chosen.AddDays(-1)); };
                nextDayBtn.Click += delegate { SetDate(chosen.AddDays(1)); };
                dateBtn.Click += delegate { ShowCalendarPopup(); };

                allDay.CheckedChanged += delegate { UpdateTimeState(); };
                dur30.Click += delegate { ApplyDuration(30); };
                dur60.Click += delegate { ApplyDuration(60); };
                dur120.Click += delegate { ApplyDuration(120); };
                startBtn.Click += delegate { ShowTimePopup(true); };
                endBtn.Click += delegate { ShowTimePopup(false); };

                titleField.Box.TextChanged += delegate
                {
                    if (titleField.Invalid) titleField.Invalid = false;
                    if (warning.Text.Length > 0) warning.Text = "";
                };
                warning.TextChanged += delegate
                {
                    if (!IsHandleCreated || layingOut) return;
                    LayoutForm(ClientSize.Width, ClientSize.Height, false);
                    if (Visible && warning.Text.Length > 0) ScrollControlIntoView(warning);
                };
                titleField.Box.KeyDown += HandleSingleLineEnter;
                locationField.Box.KeyDown += HandleSingleLineEnter;

                deleteBtn.Click += delegate { DeleteCurrent(); };
                save.Click += delegate { Submit(); };
                cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

                Controls.AddRange(new Control[]
                {
                    headerLabel, emailLabel,
                    titleField, locationField,
                    chipToday, chipTomorrow, chipWeek,
                    prevDayBtn, dateBtn, nextDayBtn,
                    allDay, dur30, dur60, dur120,
                    startBtn, timeSep, endBtn,
                    warning, deleteBtn, cancel, save
                });

                Shown += delegate
                {
                    titleField.Box.Focus();
                    if (isEdit) titleField.Box.SelectAll();
                };

                ApplyTexts();
                UpdateDateControls();
                UpdateTimeState();
            }

            void HandleSingleLineEnter(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && !e.Shift)
                {
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                    Submit();
                }
            }

            void ApplyTexts()
            {
                Text = isEdit ? Lang.T("Edit acara") : Lang.T("Acara baru");
                headerLabel.Text = Text;
                emailLabel.Text = accountEmail;
                emailLabel.Visible = accountEmail.Length > 0;
                titleField.Box.AccessibleName = Lang.T("Judul acara");
                locationField.Box.AccessibleName = Lang.T("Lokasi (opsional)");
                chipToday.Text = Lang.T("Hari ini");
                chipTomorrow.Text = Lang.T("Besok");
                chipWeek.Text = Lang.T("+1 Minggu");
                allDay.Text = Lang.T("Sepanjang hari");
                dur30.Text = Lang.T("30 mnt");
                dur60.Text = Lang.T("1 jam");
                dur120.Text = Lang.T("2 jam");
                deleteBtn.Text = Lang.T("Hapus");
                deleteBtn.Visible = isEdit;
                cancel.Text = Lang.T("Batal");
                if (!busy) save.Text = Lang.T("Simpan");
            }

            void SetDate(DateTime day)
            {
                chosen = day.Date;
                if (warning.Text.Length > 0) warning.Text = "";
                UpdateDateControls();
            }

            void UpdateDateControls()
            {
                var today = DateTime.Today;
                chipToday.Active = chosen == today;
                chipTomorrow.Active = chosen == today.AddDays(1);
                chipWeek.Active = chosen == today.AddDays(7);
                dateBtn.Text = chosen.ToString("ddd, d MMM yyyy", Fmt.Id) + "  ▾";
                chipToday.Invalidate();
                chipTomorrow.Invalidate();
                chipWeek.Invalidate();
            }

            void ApplyDuration(int minutes)
            {
                if (allDay.Checked) return;
                endMinutes = Math.Min(1439, startMinutes + minutes);
                if (endMinutes <= startMinutes) endMinutes = Math.Min(1439, startMinutes + 15);
                if (warning.Text.Length > 0) warning.Text = "";
                UpdateTimeState();
            }

            void SetStartMinutes(int newStart)
            {
                int dur = endMinutes - startMinutes;
                if (dur <= 0) dur = 60;
                startMinutes = Math.Max(0, Math.Min(1438, newStart));
                endMinutes = Math.Min(1439, startMinutes + dur);
                if (endMinutes <= startMinutes) endMinutes = Math.Min(1439, startMinutes + 15);
                if (warning.Text.Length > 0) warning.Text = "";
                UpdateTimeState();
            }

            void SetEndMinutes(int newEnd)
            {
                endMinutes = Math.Max(0, Math.Min(1439, newEnd));
                if (warning.Text.Length > 0) warning.Text = "";
                UpdateTimeState();
            }

            // The user's 12/24 h choice and dot separator
            static string FormatHm(int mins)
            {
                return Fmt.Hm(DateTime.Today.AddMinutes(mins));
            }

            void UpdateTimeState()
            {
                bool timed = !allDay.Checked;
                startBtn.Enabled = timed;
                endBtn.Enabled = timed;
                dur30.Enabled = timed;
                dur60.Enabled = timed;
                dur120.Enabled = timed;
                timeSep.ForeColor = timed ? KitInk.Sub : KitInk.Faint;

                startBtn.Text = FormatHm(startMinutes) + "  ▾";
                endBtn.Text = FormatHm(endMinutes) + "  ▾";
                int dur = endMinutes - startMinutes;
                dur30.Active = timed && dur == 30;
                dur60.Active = timed && dur == 60;
                dur120.Active = timed && dur == 120;
                dur30.Invalidate();
                dur60.Invalidate();
                dur120.Invalidate();
            }

            void ShowCalendarPopup()
            {
                var drop = new ToolStripDropDown
                {
                    Padding = Padding.Empty,
                    Margin = Padding.Empty,
                    BackColor = KitInk.Window,
                    AutoClose = true,
                    DropShadowEnabled = true
                };
                var cal = new CalendarPopupControl(chosen, Ui, delegate(DateTime picked)
                {
                    SetDate(picked);
                    drop.Close();
                });
                var host = new ToolStripControlHost(cal)
                {
                    Padding = Padding.Empty,
                    Margin = Padding.Empty,
                    AutoSize = false,
                    Size = cal.Size
                };
                drop.Items.Add(host);
                drop.HandleCreated += delegate { Native.RoundCorners(drop.Handle); };
                drop.Closed += delegate
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke(new Action(delegate { cal.Dispose(); drop.Dispose(); }));
                    else
                    {
                        cal.Dispose();
                        drop.Dispose();
                    }
                };
                drop.Show(dateBtn, new Point(0, dateBtn.Height + (int)Math.Round(4 * Ui)));
            }

            void ShowTimePopup(bool isStart)
            {
                if (allDay.Checked) return;
                var drop = new ToolStripDropDown
                {
                    Padding = Padding.Empty,
                    Margin = Padding.Empty,
                    BackColor = KitInk.Window,
                    AutoClose = true,
                    DropShadowEnabled = true
                };
                int current = isStart ? startMinutes : endMinutes;
                int after = isStart ? -1 : startMinutes;
                string hdr = isStart ? Lang.T("Mulai") : Lang.T("Waktu selesai");
                var picker = new TimePopupControl(current, after, hdr, Ui, delegate(int mins)
                {
                    if (isStart) SetStartMinutes(mins);
                    else SetEndMinutes(mins);
                    drop.Close();
                });
                var host = new ToolStripControlHost(picker)
                {
                    Padding = Padding.Empty,
                    Margin = Padding.Empty,
                    AutoSize = false,
                    Size = picker.Size
                };
                drop.Items.Add(host);
                drop.HandleCreated += delegate { Native.RoundCorners(drop.Handle); };
                drop.Closed += delegate
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke(new Action(delegate { picker.Dispose(); drop.Dispose(); }));
                    else
                    {
                        picker.Dispose();
                        drop.Dispose();
                    }
                };
                var anchor = isStart ? startBtn : endBtn;
                drop.Show(anchor, new Point(0, anchor.Height + (int)Math.Round(4 * Ui)));
            }

            void SetBusy(bool on, string saveLabel)
            {
                busy = on;
                save.Enabled = !on;
                deleteBtn.Enabled = !on;
                cancel.Enabled = !on;
                save.Text = saveLabel;
                if (IsHandleCreated) LayoutForm(ClientSize.Width, ClientSize.Height, false);
            }

            void Submit()
            {
                if (busy) return;
                string evTitle = titleField.Box.Text.Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (evTitle.Length == 0)
                {
                    titleField.Invalid = true;
                    titleField.Box.Focus();
                    warning.Text = Lang.T("Judul wajib diisi");
                    return;
                }
                string evLoc = locationField.Box.Text.Replace('\r', ' ').Replace('\n', ' ').Trim();
                bool isAllDay = allDay.Checked;
                DateTime startLocal;
                DateTime endLocal;
                if (isAllDay)
                {
                    startLocal = chosen.Date;
                    endLocal = chosen.Date.AddDays(1);
                }
                else
                {
                    startLocal = chosen.Date + TimeSpan.FromMinutes(startMinutes);
                    endLocal = chosen.Date + TimeSpan.FromMinutes(endMinutes);
                    if (endLocal <= startLocal)
                    {
                        warning.Text = Lang.T("Waktu selesai harus setelah mulai");
                        return;
                    }
                }

                warning.Text = "";
                SetBusy(true, Lang.T("Menyimpan…"));
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string err;
                    bool ok = isEdit
                        ? island.UpdateGoogleCalendarEvent(eventId, evTitle, startLocal, endLocal, evLoc, isAllDay, out err)
                        : island.CreateGoogleCalendarEvent(evTitle, startLocal, endLocal, evLoc, isAllDay, out err);
                    if (IsDisposed) return;
                    try
                    {
                        BeginInvoke(new Action(delegate
                        {
                            if (IsDisposed) return;
                            if (ok)
                            {
                                DialogResult = DialogResult.OK;
                                Close();
                                return;
                            }
                            SetBusy(false, Lang.T("Simpan"));
                            warning.Text = err ?? Lang.T("Gagal");
                        }));
                    }
                    catch (InvalidOperationException) { }
                });
            }

            void DeleteCurrent()
            {
                if (!isEdit || busy) return;
                string evTitle = titleField.Box.Text.Replace('\r', ' ').Replace('\n', ' ').Trim();
                warning.Text = "";
                SetBusy(true, Lang.T("Menghapus…"));
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string err;
                    bool ok = island.DeleteGoogleCalendarEvent(eventId, out err);
                    if (IsDisposed) return;
                    try
                    {
                        BeginInvoke(new Action(delegate
                        {
                            if (IsDisposed) return;
                            if (ok)
                            {
                                DialogResult = DialogResult.OK;
                                Close();
                                return;
                            }
                            SetBusy(false, Lang.T("Simpan"));
                            warning.Text = err ?? Lang.T("Gagal");
                        }));
                    }
                    catch (InvalidOperationException) { }
                });
            }

            protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Relayout(); }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                if (IsHandleCreated && !layingOut) LayoutForm(ClientSize.Width, ClientSize.Height, false);
            }

            static int MeasureChip(string text, Font f, int padX)
            {
                return TextRenderer.MeasureText(text, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + padX;
            }

            // Lays chips left to right from x, wrapping at right; returns the bottom of the last row
            static int Flow(Control[] chips, int[] widths, int left, int x, int right, int y, int h, int gap)
            {
                for (int i = 0; i < chips.Length; i++)
                {
                    if (x > left && x + widths[i] > right) { x = left; y += h + gap; }
                    chips[i].SetBounds(x, y, Math.Min(widths[i], right - x), h);
                    x += widths[i] + gap;
                }
                return y + h;
            }

            public override void Relayout()
            {
                if (!IsHandleCreated) return;
                float s = Ui;
                Font = Ink.Text(13f * s);
                BackColor = KitInk.Window;
                ForeColor = KitInk.Text;
                Native.ThemeScroll(this);
                ApplyTexts();
                UpdateDateControls();
                UpdateTimeState();
                var max = MaxClientArea();
                LayoutForm(Math.Min((int)Math.Round(460 * s), max.Width), max.Height, true);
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
                Font fHead = Ink.Display(18f * s), fBody = Font, fField = Ink.Text(14f * s);
                Font fSmall = Ink.Text(12f * s), fChip = Ink.Text(11.5f * s);
                Func<float, int> u = v => (int)Math.Round(v * s);

                int m = u(22);
                int cw = w - 2 * m;
                int gap = u(6);
                int y = u(18);

                headerLabel.Font = fHead;
                headerLabel.BackColor = KitInk.Window;
                headerLabel.ForeColor = KitInk.Text;
                int headH = Math.Max(u(26), KitInk.WrapH(headerLabel.Text, fHead, cw));
                headerLabel.SetBounds(m, y, cw, headH);
                y += headH;

                if (accountEmail.Length > 0)
                {
                    emailLabel.Font = fSmall;
                    emailLabel.BackColor = KitInk.Window;
                    emailLabel.ForeColor = KitInk.Sub;
                    int emailH = Math.Max(u(18), KitInk.WrapH(emailLabel.Text, fSmall, cw));
                    emailLabel.SetBounds(m, y, cw, emailH);
                    y += emailH + u(8);
                }
                else
                {
                    y += u(10);
                }

                int titleH = KitInk.ControlH(fField, u(40), s);
                titleField.SetBounds(m, y, cw, titleH);
                titleField.Place(s, fField, Lang.T("Judul acara…"));
                y += titleH + u(10);

                int locH = KitInk.ControlH(fBody, u(38), s);
                locationField.SetBounds(m, y, cw, locH);
                locationField.Place(s, fBody, Lang.T("Lokasi atau tautan rapat…"));
                y += locH + u(16);

                // Quick date chips
                int chipH = KitInk.ControlH(fChip, u(26), s);
                int chipPad = u(20);
                var dayChips = new Control[] { chipToday, chipTomorrow, chipWeek };
                var dayW = new int[dayChips.Length];
                for (int i = 0; i < dayChips.Length; i++) { dayChips[i].Font = fChip; dayW[i] = MeasureChip(dayChips[i].Text, fChip, chipPad); }
                y = Flow(dayChips, dayW, m, m, w - m, y, chipH, gap) + u(8);

                // Date stepper row
                int rowH = KitInk.ControlH(fBody, u(34), s);
                int stepW = Math.Max(u(34), rowH);
                prevDayBtn.Font = nextDayBtn.Font = fField;
                dateBtn.Font = fBody;
                prevDayBtn.SetBounds(m, y, stepW, rowH);
                dateBtn.SetBounds(m + stepW + gap, y, cw - 2 * stepW - 2 * gap, rowH);
                nextDayBtn.SetBounds(w - m - stepW, y, stepW, rowH);
                y += rowH + u(16);

                // All-day toggle, duration chips right of it while they fit, else on the next row
                allDay.Font = fSmall;
                int allW = Math.Min(cw, MeasureChip(allDay.Text, fSmall, u(60)));
                int checkH = allDay.PreferredControlHeight(u(26), s);
                var durChips = new Control[] { dur30, dur60, dur120 };
                var durW = new int[durChips.Length];
                int durAll = -gap;
                for (int i = 0; i < durChips.Length; i++) { durChips[i].Font = fChip; durW[i] = MeasureChip(durChips[i].Text, fChip, chipPad); durAll += durW[i] + gap; }
                int dayRowH = Math.Max(checkH, chipH);
                allDay.SetBounds(m, y, allW, dayRowH);
                if (allW + u(12) + durAll <= cw) y = Flow(durChips, durW, m, w - m - durAll, w - m, y, dayRowH, gap);
                else y = Flow(durChips, durW, m, m, w - m, y + dayRowH + u(8), chipH, gap);
                y += u(8);

                // Start -> End time row
                int sepW = Math.Max(u(24), TextRenderer.MeasureText(timeSep.Text, fBody).Width);
                int timeW = (cw - sepW) / 2;
                startBtn.Font = endBtn.Font = fBody;
                timeSep.Font = fBody;
                timeSep.BackColor = KitInk.Window;
                timeSep.ForeColor = allDay.Checked ? KitInk.Faint : KitInk.Sub;
                // Measure the longest formatted time, so changing the range never shifts the row.
                int neededTimeW = MeasureChip(FormatHm(11 * 60 + 59) + "  ▾", fBody, u(16));
                if (timeW >= neededTimeW)
                {
                    startBtn.SetBounds(m, y, timeW, rowH);
                    timeSep.SetBounds(m + timeW, y, sepW, rowH);
                    endBtn.SetBounds(w - m - timeW, y, timeW, rowH);
                    y += rowH + u(10);
                }
                else
                {
                    startBtn.SetBounds(m, y, cw - sepW, rowH);
                    timeSep.SetBounds(m, y + rowH + gap, sepW, rowH);
                    endBtn.SetBounds(m + sepW, timeSep.Top, cw - sepW, rowH);
                    y = endBtn.Bottom + u(10);
                }

                // Inline warning grows for the actual message.
                warning.Font = fSmall;
                warning.BackColor = KitInk.Window;
                warning.ForeColor = Ink.Base.Negative;
                int warnH = Math.Max(u(34), KitInk.WrapH(warning.Text, fSmall, cw));
                warning.SetBounds(m, y, cw, warnH);
                y += warnH + u(6);

                // Footer actions; Hapus takes its own row when all three can't share one
                deleteBtn.Font = cancel.Font = save.Font = fBody;
                int footH = save.PreferredControlHeight(u(36), s), pad = u(24);
                int saveW = Math.Min(cw, Math.Max(u(116), MeasureChip(save.Text, fBody, pad)));
                int cancelW = Math.Min(cw, Math.Max(u(96), MeasureChip(cancel.Text, fBody, pad)));
                int delW = Math.Min(cw, Math.Max(u(92), MeasureChip(deleteBtn.Text, fBody, pad)));
                bool stacked = cancelW + saveW + u(10) > cw;
                if (isEdit && (stacked || delW + cancelW + saveW + u(20) > cw))
                {
                    deleteBtn.SetBounds(m, y, delW, footH);
                    y += footH + u(10);
                }
                else deleteBtn.SetBounds(m, y, delW, footH);
                save.SetBounds(w - m - saveW, y + (stacked ? footH + u(10) : 0), saveW, footH);
                cancel.SetBounds(w - m - cancelW - (stacked ? 0 : saveW + u(10)), y, cancelW, footH);
                return save.Bottom + u(20);
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keys)
            {
                if (keys == (Keys.Control | Keys.Enter)) { save.PerformClick(); return true; }
                if (keys == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
                return base.ProcessCmdKey(ref msg, keys);
            }

        }
    }
}
