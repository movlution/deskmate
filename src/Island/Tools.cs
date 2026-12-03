using System;
using System.Drawing;

namespace Deskmate
{
    // Alat tab: the small utilities that used to crowd the right-click menu
    partial class Island
    {
        const int PageTools = 11;
        const float ToolCardH = 56, ToolStripH = 40, ToolWell = 32, ToolRadius = Ink.RadiusCard, ToolWellRadius = 10;
        readonly Spring toolsScroll = new Spring(0, 300, 34, 0.2f);
        // Created once; a frame only reads them
        Action toolPickAct, toolMirrorAct, toolOcrAct, toolPrompterAct, toolNoteAct, toolComboAct, toolRapatAct, toolSuruhAct;
        Action toolPrompterPauseAct, toolPrompterRestartAct, toolPrompterSetupAct, toolPrompterStopAct;
        Action<DateTime> toolRapatClock;
        RectangleF toolRapatHint;

        // A running teleprompter gets its controls under the row it sits in
        bool ToolsStrip { get { return PrompterOn; } }

        float ToolsContentH()
        {
            float h = 4 * ToolCardH + 3 * Ink.ModuleGap;
            if (ToolsStrip) h += ToolStripH + Ink.ModuleGap;
            return h;
        }

        float ToolsView(float h) { return h - (PanelTop + 4) - Ink.ModuleInset; }

        float ToolsHeight() { return Math.Min(MaxH, PanelTop + 4 + ToolsContentH() + Ink.ModuleInset); }

        // Closes the panel first so the notch never covers what the tool reads or picks
        Action ToolAway(Action open)
        {
            return delegate
            {
                expanded = false;
                Kick();
                BeginInvoke(open);
            };
        }

        void ToolActs()
        {
            if (toolPickAct != null) return;
            toolPickAct = ToolAway(new Action(OpenPicker));
            toolMirrorAct = ToggleMirror;
            toolOcrAct = delegate { if (!ocrBusy) ToolAway(new Action(ReadScreenText))(); };
            toolPrompterAct = delegate { if (PrompterOn) BeginInvoke(new Action(OpenPrompter)); else ToolAway(new Action(OpenPrompter))(); };
            toolNoteAct = ToolAway(new Action(OpenNote));
            toolComboAct = ToggleCombo;
            toolRapatAct = delegate { if (!rapatWriting) ToggleRapat(); };
            toolSuruhAct = ToolAway(new Action(OpenSuruh));
            toolPrompterPauseAct = delegate { if (PrompterOn) TogglePrompter(); };
            toolPrompterRestartAct = delegate { if (PrompterOn) RestartPrompter(); };
            toolPrompterSetupAct = delegate { BeginInvoke(new Action(OpenPrompter)); };
            toolPrompterStopAct = delegate { if (PrompterOn) StopPrompter(); };
            toolRapatClock = t => p.Text(Lang.F("Merekam {0}", Clock((DateTime.UtcNow - rapatStartUtc).TotalSeconds)), Ink.Small(11f), p.T.Text,
                toolRapatHint.X, toolRapatHint.Y + toolRapatHint.Height / 2, toolRapatHint.Width, StringAlignment.Near);
        }

        // Hotkey when one is set, else a plain hint
        string ToolHint(int hotkey, string fallback)
        {
            string k = HotkeyText(hotkey);
            return k.Length > 0 ? k : Lang.T(fallback);
        }

        void DrawToolsPage(float w, float h, DateTime now)
        {
            ToolActs();
            float x0 = Ink.ModuleInset, full = w - 2 * x0, gap = Ink.ModuleGap;
            float col = SnapPx((full - gap) / 2), x1 = x0 + col + gap, colR = full - col - gap;
            float top = PanelTop + 4, view = ToolsView(h);
            float max = Math.Max(0, ToolsContentH() - view);
            float y = top - SnapPx(Clamp(toolsScroll.Value, 0, max));
            var st = g.Save();
            g.IntersectClip(new RectangleF(0, top - 4, w, view + 8));
            float keep = p.Alpha, dy;
            int row = 0;

            p.Alpha = keep * RowIn(row++, now, out dy);
            ToolCard(new RectangleF(x0, y + dy, col, ToolCardH), "toolPicker", '', Lang.T("Ambil warna"),
                ToolHint(PickerHotkey, "Salin kode warna"), false, false, toolPickAct);
            ToolCard(new RectangleF(x1, y + dy, colR, ToolCardH), "toolMirror", Ink.IcoCam, Lang.T("Cermin kamera"),
                MirrorOn ? Lang.T("Aktif") : ToolHint(MirrorHotkey, "Cek tampilan kamu"), MirrorOn, false, toolMirrorAct);
            y += ToolCardH + gap;

            p.Alpha = keep * RowIn(row++, now, out dy);
            bool ocrLive = ocrBusy || ScreenTextArmed;
            ToolCard(new RectangleF(x0, y + dy, col, ToolCardH), "toolOcr", '', Lang.T("Teks dari layar"),
                ocrBusy ? Lang.T("Membaca teks…") : ScreenTextArmed ? Lang.T("Pilih area…") : ToolHint(ScreenTextHotkey, "Salin dari area layar"), ocrLive, false, toolOcrAct);
            ToolCard(new RectangleF(x1, y + dy, colR, ToolCardH), "toolPrompter", '', Lang.T("Teleprompter"),
                PrompterOn ? Lang.T(prompterPaused ? "Dijeda" : "Berjalan") : Lang.T("Atur naskah"), PrompterOn, false, toolPrompterAct);
            y += ToolCardH + gap;

            if (ToolsStrip)
            {
                p.Alpha = keep * RowIn(row++, now, out dy);
                DrawPrompterStrip(new RectangleF(x0, y + dy, full, ToolStripH));
                y += ToolStripH + gap;
            }

            p.Alpha = keep * RowIn(row++, now, out dy);
            ToolCard(new RectangleF(x0, y + dy, col, ToolCardH), "toolNote", '', Lang.T("Catatan kilat"),
                ToolHint(NoteHotkey, "Tulis cepat"), false, false, toolNoteAct);
            ToolCard(new RectangleF(x1, y + dy, colR, ToolCardH), "toolCombo", '', Lang.T("Combo ketikan"),
                Lang.T(ComboOn ? "Aktif" : "Mati"), ComboOn, false, toolComboAct);
            y += ToolCardH + gap;

            p.Alpha = keep * RowIn(row++, now, out dy);
            string rec = rapatWriting ? Lang.T("Menulis transkrip") : ToolHint(RapatHotkey, "Mulai rekam");
            ToolCard(new RectangleF(x0, y + dy, col, ToolCardH), "toolRapat", '', Lang.T("Rekam rapat"),
                RapatOn ? null : rec, false, rapatWriting, toolRapatAct);
            ToolCard(new RectangleF(x1, y + dy, colR, ToolCardH), "toolSuruh", '', Lang.T("Suruh Deskmate"),
                ToolHint(SuruhHotkey, "Tanya atau beri perintah"), false, false, toolSuruhAct);

            p.Alpha = keep;
            g.Restore(st);
        }

        // Card: icon well, name, one line of state. live lights the well; off dims the card
        void ToolCard(RectangleF r, string id, char glyph, string title, string hint, bool live, bool off, Action act)
        {
            AddHit(r, id, act);
            bool rec = id == "toolRapat" && RapatOn;
            var plate = ToolPlate(r, ToolRadius, id, !off);
            float cy = SnapPx(plate.Y + plate.Height / 2);
            var well = new RectangleF(SnapPx(plate.X + 12), cy - ToolWell / 2, ToolWell, ToolWell);
            bool hc = Ink.HighContrast;
            if (live)
            {
                p.FillRound(well, ToolWellRadius, p.T.Accent);
                if (hc) p.StrokeRound(well, ToolWellRadius, p.T.Text, 1f);
                p.Icon(glyph, 15f, p.T.OnAccent, well.X + ToolWell / 2, cy);
            }
            else
            {
                p.FillRound(well, ToolWellRadius, p.T.Fill);
                // Recording: the red dot the Suara tile and the island use
                if (rec) p.FillRound(new RectangleF(well.X + ToolWell / 2 - 6, cy - 6, 12, 12), 6, p.T.Negative);
                else p.Icon(glyph, 15f, off ? p.T.Faint : p.T.Text, well.X + ToolWell / 2, cy);
            }
            float tx = well.Right + 12, tw = plate.Right - 12 - tx;
            p.Text(title, Ink.Semi(13f), off ? p.T.Sub : p.T.Text, tx, cy - 8, tw, StringAlignment.Near);
            var hintBox = new RectangleF(tx, cy + 1, tw, 16);
            if (rec)
            {
                toolRapatHint = hintBox;
                LiveRect(hintBox, TickFps, toolRapatClock);
            }
            else p.Text(hint, Ink.Small(11f), live ? p.T.Text : p.T.Sub, tx, cy + 9, tw, StringAlignment.Near);
        }

        // Tactile: ink edge over a hard shadow that the plate sinks into. Calm: tone steps and a small sink.
        // Returns where the content sits this frame.
        RectangleF ToolPlate(RectangleF r, float radius, string id, bool enabled)
        {
            bool hover = enabled && Hover(id), down = enabled && Pressed(id);
            if (Ink.HighContrast)
            {
                p.FillRound(r, radius, down ? p.T.FillPressed : hover ? p.T.FillHover : p.T.Fill);
                p.StrokeRound(r, radius, p.T.Text, 1f);
                return r;
            }
            if (Ink.Tactile)
            {
                var plate = r;
                if (down) plate.Offset(1.2f, 1.6f);
                else { var sh = r; sh.Offset(1.2f, 1.6f); p.FillRound(sh, radius, KitInk.HardShadow); }
                p.FillRound(plate, radius, Ink.Over(down ? p.T.FillPressed : hover ? p.T.FillHover : p.T.Fill, p.T.Bg));
                p.StrokeRound(plate, radius, KitInk.InkEdge, 1.2f);
                return plate;
            }
            if (down) r.Offset(0, 0.75f);
            p.FillRound(r, radius, down ? p.T.FillPressed : hover ? p.T.FillHover : p.T.Fill);
            return r;
        }

        // A running teleprompter, operated from here
        void DrawPrompterStrip(RectangleF r)
        {
            float gap = 6, bw = (r.Width - 3 * gap) / 4;
            bool paused = prompterPaused;
            ToolButton(new RectangleF(r.X, r.Y, bw, r.Height), "toolPrompterPause", paused ? '' : '', Lang.T(paused ? "Lanjutkan" : "Jeda"), toolPrompterPauseAct);
            ToolButton(new RectangleF(r.X + (bw + gap), r.Y, bw, r.Height), "toolPrompterRestart", Ink.IcoRefresh, Lang.T("Ulang"), toolPrompterRestartAct);
            ToolButton(new RectangleF(r.X + 2 * (bw + gap), r.Y, bw, r.Height), "toolPrompterSetup", '', Lang.T("Atur"), toolPrompterSetupAct);
            ToolButton(new RectangleF(r.X + 3 * (bw + gap), r.Y, r.Right - (r.X + 3 * (bw + gap)), r.Height), "toolPrompterStop", '', Lang.T("Hentikan"), toolPrompterStopAct);
        }

        void ToolButton(RectangleF r, string id, char glyph, string label, Action act)
        {
            AddHit(r, id, act);
            var plate = ToolPlate(r, Math.Min(Ink.RadiusControl, r.Height * 0.35f), id, true);
            var font = Ink.Semi(12f);
            float cy = SnapPx(plate.Y + plate.Height / 2);
            float lw = Math.Min(p.Measure(label, font), plate.Width - 40);
            float x = SnapPx(plate.X + (plate.Width - lw - 20) / 2);
            p.Icon(glyph, 12f, p.T.Text, x + 6, cy);
            p.Text(label, font, p.T.Text, x + 20, cy, plate.Right - 8 - (x + 20), StringAlignment.Near);
        }

        // Spoken names; the cards change with what they would do
        string ToolLabel(string id)
        {
            switch (id)
            {
                case "toolPicker": return Lang.T("Ambil warna");
                case "toolMirror": return Lang.T(MirrorOn ? "Tutup cermin kamera" : "Cermin kamera");
                case "toolOcr": return Lang.T("Salin teks dari layar");
                case "toolPrompter": return Lang.T(PrompterOn ? "Atur teleprompter" : "Teleprompter");
                case "toolNote": return Lang.T("Catatan kilat");
                case "toolCombo": return Lang.T(ComboOn ? "Matikan combo ketikan" : "Nyalakan combo ketikan");
                case "toolRapat": return Lang.T(RapatOn ? "Hentikan rekaman rapat" : rapatWriting ? "Menulis transkrip" : "Rekam rapat");
                case "toolSuruh": return Lang.T("Suruh Deskmate");
                case "toolPrompterPause": return Lang.T(prompterPaused ? "Lanjutkan" : "Jeda");
                case "toolPrompterRestart": return Lang.T("Ulang dari awal");
                case "toolPrompterSetup": return Lang.T("Atur teleprompter");
                case "toolPrompterStop": return Lang.T("Hentikan teleprompter");
            }
            return null;
        }

        // Tab glyph about the origin, same 1.7 stroke as its neighbours: a ring head open to the upper right, handle to the lower left
        void DrawWrench(Color c)
        {
            const float hx = 3f, hy = -3f, hr = 4.5f;
            p.DrawArcRing(new RectangleF(hx - hr, hy - hr, hr * 2, hr * 2), Color.Empty, 0f, c, 1.7f, -5f, 280f);
            float k = hr * 0.7071f;
            p.DrawLine(c, 1.7f, hx - k, hy + k, -7f, 7f);
        }

        // Pages after 2.26 join existing layouts once; turning it off in Settings sticks
        void AddToolsTab()
        {
            if (settings.GetBool("tabs.tools", false)) return;
            string list = settings.Get("panel.tabs", "");
            if (list.Length > 0 && Array.IndexOf(list.Split(','), "tools") < 0) settings.Set("panel.tabs", list + ",tools");
            settings.Set("tabs.tools", true);
            settings.Save();
        }

        // Tray and right-click: the island tab, then each tool for when the island is hidden
        void OpenToolsTab()
        {
            if (hiddenByUser) ToggleHidden();
            Show(PageTools);
        }
    }
}
