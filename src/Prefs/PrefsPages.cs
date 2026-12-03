using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        partial class PrefsWindow
        {
            // Open on one tab while tuning it
            void Preview(int page)
            {
                island.PreviewPage(page);
                preview.Stop();
                preview.Start();
            }

            // Sections; search only fills the list
            void Build(string id, List<KitRow> rows, bool show)
            {
                var group = new List<KitRow>();
                Action flush = delegate { if (show) Group(group); group = new List<KitRow>(); };
                Action<string> cap = c => { if (show) { flush(); Caption(c); } };
                Action<string> note = c => { if (show) { flush(); Note(c); } };
                Action<KitRow> add = r => { rows.Add(r); group.Add(r); };
                switch (id)
                {
                    case "general":
                        cap(Lang.T("Bahasa dan jam"));
                        add(Row(Lang.T("Bahasa"), null, Seg(new[] { "Indonesia", "English" }, Lang.English ? 1 : 0, i => { island.SetLanguage(i == 1); Relayout(); })));
                        add(Row(Lang.T("Format jam"), null, Seg(new[] { "14.30", "2.30 pm" }, Fmt.H24 ? 0 : 1, i => island.SetClock24(i == 0))));
                        cap(Lang.T("Sistem"));
                        add(Row(Lang.T("Mulai bersama Windows"), null, StartupSwitch()));
                        add(Row(Lang.T("Cek versi baru"), Lang.T("Sekali sehari ke GitHub; versi baru diunduh di latar kecuali di koneksi berkuota"), Switch("update.check", true, on => { settings.Set("update.check", on); settings.Save(); })));
                        add(Row(Lang.T("Pasang otomatis"), Lang.T("Versi baru aktif saat Deskmate dibuka ulang"), Switch("update.auto", false, on => { settings.Set("update.auto", on); settings.Save(); })));
                        cap(Lang.T("Data"));
                        add(Row(Lang.T("Folder data"), Settings.Dir, Button(Lang.T("Buka"), false, delegate { try { Process.Start("explorer.exe", "\"" + Settings.Dir + "\""); } catch (Exception) { } })));
                        KitRow io = null;
                        io = Row(Lang.T("Ekspor pengaturan"), Lang.T("Tanpa token, port, dan pasangan HP"), Button(Lang.T("Simpan…"), false, delegate
                        {
                            using (var d = new SaveFileDialog { FileName = "deskmate-pengaturan.ini", Filter = "INI|*.ini", RestoreDirectory = true })
                            {
                                if (d.ShowDialog(this) != DialogResult.OK) return;
                                try { io.Detail = Lang.F("{0} pengaturan disimpan", island.ExportSettings(d.FileName)); }
                                catch (Exception ex) { io.Detail = Lang.T("Gagal menyimpan"); Log.Write("export: " + ex.Message); }
                                io.Invalidate();
                            }
                        }));
                        add(io);
                        KitRow inRow = null;
                        inRow = Row(Lang.T("Impor pengaturan"), Lang.T("Deskmate dibuka ulang sesudahnya"), Button(Lang.T("Buka…"), false, delegate
                        {
                            using (var d = new OpenFileDialog { Filter = "INI|*.ini|*.*|*.*", RestoreDirectory = true })
                            {
                                if (d.ShowDialog(this) != DialogResult.OK) return;
                                int n = 0;
                                try { n = island.ImportSettings(d.FileName); }
                                catch (Exception ex) { Log.Write("import: " + ex.Message); }
                                if (n == 0) { inRow.Detail = Lang.T("Tidak ada pengaturan Deskmate di berkas itu"); inRow.Invalidate(); return; }
                                island.RestartDeskmate();
                            }
                        }));
                        add(inRow);
                        var resetRow = Row(Lang.T("Setel ulang pengaturan"), Lang.T("Integrasi, agen, dan HP tetap tersambung"), Button(Lang.T("Setel ulang"), false, delegate
                        {
                            if (!KitAsk.Confirm(this, Lang.T("Setel ulang semua pengaturan? Deskmate dibuka ulang sesudahnya. Integrasi, agen, dan HP tetap tersambung."), Lang.T("Setel ulang"))) return;
                            island.ResetSettings();
                            island.RestartDeskmate();
                        }));
                        resetRow.Glyph = '\uE7A7';
                        add(resetRow);
                        break;
                    case "look":
                        cap(Lang.T("Gaya visual"));
                        string stylePreset = island.StylePreset;
                        int styleIdx = stylePreset == "calm" ? 1 : 0;
                        Func<int, string> styleNote = i => i == 0
                            ? Lang.T("Taktil: kertas hangat, outline tinta tegas, dan bayangan desk")
                            : Lang.T("Kalem: bidang netral tenang dan kaca spasial");
                        KitRow styleRow = null;
                        var styleCards = new StylePresetPicker
                        {
                            SelectedIndex = styleIdx,
                            Size = StylePresetPicker.SettingsSize(Ui)
                        };
                        ThemeCardPicker themeCards = null;
                        KitRow patternRow = null;
                        styleCards.Picked += i =>
                        {
                            island.SetStylePreset(i == 1 ? "calm" : "tactile");
                            BeginInvoke(new Action(Relayout));
                        };
                        styleRow = Row(Lang.T("Gaya"), styleNote(styleIdx), styleCards);
                        styleRow.Glyph = '\uE771';
                        styleRow.Height = (int)(100 * Ui);
                        add(styleRow);

                        string themeMode = island.ThemeMode();
                        int themeIdx = ThemeIndex(themeMode);
                        themeCards = new ThemeCardPicker
                        {
                            SelectedIndex = themeIdx,
                            Size = ThemeCardPicker.SettingsSize(Ui)
                        };
                        themeCards.Picked += i =>
                        {
                            island.SetThemeMode(i == 1 ? "terang" : i == 2 ? "gelap" : "sistem");
                            BeginInvoke(new Action(Relayout));
                        };
                        var themeRow = Row(Lang.T("Tema"), themeMode == "sistem" ? Lang.T("Mengikuti mode aplikasi Windows") : null, themeCards);
                        themeRow.Height = (int)(100 * Ui);
                        add(themeRow);

                        string accent = settings.Get("accent", Ink.DefaultAccent);
                        bool custom = island.CustomOn;
                        KitRow accentRow = null;
                        MaterialPicker matPicker = null;
                        var palette = new KitPalette
                        {
                            Presets = Ink.DarkAccents,
                            PresetsLight = Ink.LightAccents,
                            SelectedHex = accent,
                            Enabled = !custom,
                            Size = new Size((int)(252 * Ui), (int)(34 * Ui))
                        };
                        palette.Picked += (i, hex) =>
                        {
                            island.SetAccentHex(hex);
                            if (accentRow != null)
                            {
                                accentRow.Detail = Lang.T(Ink.DarkAccents[i][0]);
                                accentRow.Invalidate();
                            }
                            themeCards.Invalidate();
                            if (matPicker != null) matPicker.Invalidate();
                        };
                        string curAccentName = Lang.T("Grafit");
                        for (int i = 0; i < Ink.DarkAccents.Length; i++)
                        {
                            if (Ink.DarkAccents[i][1] == accent || Ink.LightAccents[i][1] == accent)
                            {
                                curAccentName = Lang.T(Ink.DarkAccents[i][0]);
                                break;
                            }
                        }
                        string accentDetail = custom ? Lang.T("Warna sendiri sedang dipakai") :
                                              settings.Get("theme.pack", "").Length > 0 ? Lang.T("Paket tema bisa menimpanya") :
                                              curAccentName;
                        accentRow = Row(Lang.T("Warna aksen"), accentDetail, palette);
                        add(accentRow);

                        // Detail follows the chosen material; capture mode overrides glass entirely
                        string mat = island.MaterialName;
                        string[] matNames = { "clear", "liquid", "frost", "calm", "solid" };
                        int matIdx = Math.Max(0, Array.IndexOf(matNames, mat));
                        Func<int, string> matNote = i => settings.GetBool("capture.show", false) ? Lang.T("Tidak berefek saat tampil di rekaman layar aktif") :
                                                         i == 0 ? Lang.T("Bening: blur paling kuat, warna latar paling terlihat") :
                                                         i == 2 ? Lang.T("Frost: buram netral dan padat, paling tenang") :
                                                         i == 3 ? Lang.T("Kalem: warna wallpaper diredam, tepi tipis, tanpa kilau") :
                                                         i == 4 ? Lang.T("Solid: pekat, tanpa kaca, mengikuti warna tema") :
                                                         Lang.T("Liquid: warna paling pekat dan hidup, kilau paling kuat");
                        KitRow matRow = null;
                        matPicker = new MaterialPicker
                        {
                            SelectedIndex = matIdx,
                            Notes = new[] { matNote(0), matNote(1), matNote(2), matNote(3), matNote(4) },
                            Size = MaterialPicker.SettingsSize(Ui)
                        };
                        matPicker.Picked += i =>
                        {
                            island.SetChoice("material", matNames[i]);
                            if (matRow == null) return;
                            matRow.Detail = matNote(i);
                            if (matRow.Field != null) matRow.Field.AccessibleDescription = matRow.Detail;
                            matRow.Invalidate();
                        };
                        matRow = Row(Lang.T("Material"), matNote(matIdx), matPicker);
                        matRow.Height = (int)(84 * Ui);
                        add(matRow);

                        add(Row(Lang.T("Sinkronkan wallpaper"), custom ? Lang.T("Warna sendiri sedang dipakai") : Lang.T("Kaca diwarnai wallpaper; gambar tidak ditampilkan"), Switch("wall.sync", false, null)));
                        var patSw = Switch("look.pattern", true, null);
                        patSw.Enabled = stylePreset == "tactile";
                        patternRow = Row(Lang.T("Tekstur kertas"), stylePreset == "tactile" ? Lang.T("Pola titik halus di latar jendela bergaya Taktil") : Lang.T("Hanya aktif pada gaya Taktil"), patSw);
                        patternRow.Glyph = '\uE80A';
                        patternRow.Enabled = stylePreset == "tactile";
                        add(patternRow);

                        cap(Lang.T("Kustomisasi"));
                        add(Row(Lang.T("Warna kustom"), Lang.T("Pilih warna latar, teks, dan aksen manual"), Switch("look.custom", false, on =>
                        {
                            island.SetCustom(on);
                            KitWindow.BroadcastThemeChange();
                            BeginInvoke(new Action(Relayout));
                        })));
                        if (custom)
                        {
                            add(ColorRow("bg", Lang.T("Latar"), Lang.T("Klik untuk memilih atau ambil dari layar")));
                            add(ColorRow("text", Lang.T("Teks"), ContrastNote()));
                            add(ColorRow("accent", Lang.T("Aksen"), Lang.T("Klik untuk memilih atau ambil dari layar")));
                            KitRow saved = null;
                            saved = Row(Lang.T("Simpan jadi paket"), Lang.T("Ke folder themes, lalu bisa ditambah gambar"), Button(Lang.T("Simpan"), false, delegate
                            {
                                try { saved.Detail = Lang.F("Tersimpan sebagai {0}", island.SaveCustomPack()); }
                                catch (Exception ex) { saved.Detail = Lang.T("Gagal menyimpan"); Log.Write("save pack: " + ex.Message); }
                                saved.Invalidate();
                            }));
                            add(saved);
                        }
                        cap(Lang.T("Paket tema"));
                        var packs = new List<string> { Lang.T("Tanpa") };
                        packs.AddRange(ThemePacks());
                        int packAt = Math.Max(0, packs.IndexOf(settings.Get("theme.pack", "")));
                        add(Row(Lang.T("Paket"), Lang.T("Folder di themes, berisi theme.ini dan gambar"), Popup(packs.ToArray(), packAt, i =>
                        {
                            settings.Set("theme.pack", i == 0 ? "" : packs[i]);
                            settings.Save();
                            island.ApplyPack();
                            Relayout();
                        })));
                        add(Row(Lang.T("Suara sapaan paket tema"), null, Switch("theme.voice", true, null)));
                        add(Row(Lang.T("Folder paket"), null, Button(Lang.T("Buka"), false, delegate
                        {
                            string dir = System.IO.Path.Combine(Settings.Dir, "themes");
                            try { System.IO.Directory.CreateDirectory(dir); Process.Start("explorer.exe", "\"" + dir + "\""); } catch (Exception) { }
                        })));
                        break;
                    case "island":
                        cap(Lang.T("Posisi"));
                        add(PlaceRow());
                        int place = island.placeMode;
                        if (place == PlaceTop)
                            add(Row(Lang.T("Geser"), null, Slider(-ShiftMax, ShiftMax, 5, settings.GetInt("position", 0), v => v == 0 ? Lang.T("tengah") : (v < 0 ? Lang.T("kiri") : Lang.T("kanan")) + " " + Math.Abs(v) + "%",
                                v => { island.SetLayout("position", v, true); Preview(); })));
                        else if (place == PlaceTopLeft || place == PlaceTopRight)
                            add(Row(Lang.T("Jarak dari pojok"), null, Slider(0, 320, 4, (int)island.placeInset, v => v + " px", v => island.SetPlaceValue("place.inset", v, true))));
                        else
                            add(Row(Lang.T("Tinggi"), Lang.T("Dari tepi atas layar"), Slider(0, 100, 2, (int)Math.Round(island.placeY * 100), v => v + "%", v => island.SetPlaceValue("place.y", v, true))));
                        add(Row(Lang.T("Geser dengan mouse"), Lang.T("Seret island untuk memindahkannya di sepanjang tepi layar"), Switch("place.drag", true, null)));
                        cap(Lang.T("Bentuk"));
                        add(Row(Lang.T("Menempel di tepi layar"), Lang.T("Bentuk island yang menyatu dengan tepi"), Switch("dock", true, null)));
                        add(Row(Lang.T("Garis cahaya"), Lang.T("Progres timer, unduhan, dan cas di tepi island; kilau saat pesan masuk"), Switch("edge.light", true, null)));
                        cap(Lang.T("Ukuran dan layar"));
                        add(Row(Lang.T("Lebar panel"), null, Slider(440, 640, 8, (int)island.PanelW, v => v + " px", v => { island.SetLayout("panel.width", v, true); Preview(); })));
                        var screens = Screen.AllScreens;
                        var labels = new string[screens.Length + 1];
                        labels[0] = Lang.T("Semua layar");
                        var chosen = island.ChosenScreen();
                        int screenAt = 1;
                        for (int i = 0; i < screens.Length; i++)
                        {
                            labels[i + 1] = Lang.F("Layar {0}", i + 1) + (screens[i].Primary ? " · " + Lang.T("utama") : "") +
                                " · " + screens[i].Bounds.Width + " × " + screens[i].Bounds.Height;
                            if (chosen != null && string.Equals(screens[i].DeviceName, chosen.DeviceName, StringComparison.OrdinalIgnoreCase)) screenAt = i + 1;
                        }
                        var mon = Popup(labels, island.AllIslandScreens ? 0 : screenAt, i =>
                        {
                            if (i == 0) island.UseAllIslandScreens();
                            else island.UseMonitor(screens[i - 1].DeviceName);
                        });
                        mon.Enabled = screens.Length > 0;
                        add(Row(Lang.T("Layar"), Lang.T("Tampilkan island di semua layar atau satu layar pilihan"), mon));
                        var reserve = Switch("reserve.top", false, on => { settings.Set("reserve.top", on); settings.Save(); island.ApplyReserve(); });
                        bool sideNow = place == PlaceLeft || place == PlaceRight;
                        reserve.Enabled = !sideNow;
                        add(Row(Lang.T("Sisakan ruang di tepi atas"), sideNow ? Lang.T("Hanya untuk letak di atas") : Lang.T("Jendela yang dimaksimalkan mulai di bawah island"), reserve));
                        cap(Lang.T("Perilaku & Fokus"));
                        string mode = settings.Get("mini", "auto");
                        add(Row(Lang.T("Mode"), Lang.T("Otomatis: mini saat tertutup atau diam"),
                            Seg(new[] { Lang.T("Normal"), Lang.T("Mini"), Lang.T("Otomatis") }, mode == "normal" ? 0 : mode == "mini" ? 1 : 2, i => island.SetMiniMode(i == 0 ? "normal" : i == 1 ? "mini" : "auto"))));
                        add(Row(Lang.T("Notifikasi saat mini"), null, Switch("mini.notif", true, null)));
                        cap(Lang.T("Panel"));
                        bool byClick = settings.Get("panel.open", "hover") == "click";
                        var delay = Slider(150, 800, 50, settings.GetInt("panel.delay", 330), v => v + " ms", v => { settings.Set("panel.delay", v); settings.SaveDeferred(); });
                        delay.Enabled = !byClick;
                        add(Row(Lang.T("Buka panel"), null, Seg(new[] { Lang.T("Arahkan kursor"), Lang.T("Klik") }, byClick ? 1 : 0, i =>
                        {
                            island.SetChoice("panel.open", i == 1 ? "click" : "hover");
                            delay.Enabled = i == 0;
                        })));
                        add(Row(Lang.T("Jeda buka"), Lang.T("Sebelum panel terbuka"), delay));
                        cap(Lang.T("Pengecualian aplikasi"));
                        var rules = island.ExceptRules();
                        foreach (var rule in rules)
                        {
                            var r = rule;
                            var modes = new[] { Lang.T("Sembunyikan island"), Lang.T("Tanpa notifikasi"), Lang.T("Jeda gamifikasi"), Lang.T("Hapus dari daftar") };
                            var appRow = Row(r.Name, r.Exe, Popup(modes, r.Mode == ExceptCombo ? 2 : r.Mode == ExceptQuiet ? 1 : 0, i =>
                            {
                                if (i == 3) rules.Remove(r);
                                else r.Mode = i == 2 ? ExceptCombo : i == 1 ? ExceptQuiet : ExceptHide;
                                island.SaveExceptRules(rules);
                                if (i == 3) BeginInvoke(new Action(Relayout));
                            }));
                            appRow.Glyph = '\uE71D';
                            add(appRow);
                        }
                        KitButton pick = null;
                        pick = Button(Lang.T("Pilih aplikasi"), false, delegate
                        {
                            var m = new ContextMenuStrip();
                            foreach (var app in island.OpenApps())
                            {
                                var a = app;
                                bool listed = rules.Exists(x => x.Exe == a.Exe);
                                m.Items.Add(new ToolStripMenuItem(a.Name, null, delegate
                                {
                                    rules.Add(a);
                                    island.SaveExceptRules(rules);
                                    BeginInvoke(new Action(Relayout));
                                }) { Enabled = !listed, ToolTipText = a.Exe });
                            }
                            if (m.Items.Count == 0) m.Items.Add(new ToolStripMenuItem(Lang.T("Tidak ada jendela aplikasi yang terbuka")) { Enabled = false });
                            MenuLook.Apply(m);
                            m.Closed += delegate { BeginInvoke(new Action(m.Dispose)); };
                            m.Show(pick, new Point(0, pick.Height));
                        });
                        add(Row(Lang.T("Tambah aplikasi"), Lang.T("Atur perilaku Island saat aplikasi di depan"), pick));
                        cap(Lang.T("Saat diam"));
                        KitSwitch follow = null;
                        KitRow followRow = null;
                        add(Row(Lang.T("Mata"), null, Switch("island.eyes", true, on =>
                        {
                            island.SetFlag("island.eyes", on);
                            if (follow != null && !follow.IsDisposed) follow.Enabled = on;
                            if (followRow != null && !followRow.IsDisposed)
                            {
                                followRow.Detail = on ? Lang.T("Mata melirik ke arah kursor") : Lang.T("Nyalakan Mata dulu");
                                followRow.Invalidate();
                            }
                        })));
                        // Only means something while eyes show
                        follow = Switch("island.follow", true, null);
                        follow.Enabled = settings.GetBool("island.eyes", true);
                        followRow = Row(Lang.T("Ikuti kursor"), follow.Enabled ? Lang.T("Mata melirik ke arah kursor") : Lang.T("Nyalakan Mata dulu"), follow);
                        add(followRow);
                        // The face also decides what the mini island shows, so it stays usable
                        var face = Seg(new[] { Lang.T("Mata"), Lang.T("Jam") }, settings.Get("idle.face", "eyes") == "clock" ? 1 : 0, i => island.SetChoice("idle.face", i == 1 ? "clock" : "eyes"));
                        face.Enabled = island.EyesAllowed;
                        add(Row(Lang.T("Saat diam"), face.Enabled ? Lang.T("Isi island saat tidak ada aktivitas, juga di mini") : Lang.T("Tema ini tidak memakai mata"), face));
                        cap(Lang.T("Isi samping"));
                        var slotNames = Array.ConvertAll(SlotNames, n => Lang.T(n));
                        foreach (var side in new[] { new[] { "idle.left", "Isi kiri" }, new[] { "idle.right", "Isi kanan" } })
                        {
                            string sk = side[0];
                            add(Row(Lang.T(side[1]), Lang.T("Di samping mata atau jam saat island diam"), Popup(slotNames, Math.Max(0, Array.IndexOf(SlotIds, settings.Get(sk, ""))), i => island.SetChoice(sk, SlotIds[i]))));
                        }
                        break;
                    case "tabs":
                        bool tabHoverOn = settings.Get("tabs.trigger", "click") == "hover";
                        add(Row(Lang.T("Pindah tab"), Lang.T("Gulir roda mouse selalu bisa"),
                            Seg(new[] { Lang.T("Klik"), Lang.T("Arahkan kursor") }, tabHoverOn ? 1 : 0, i => island.SetChoice("tabs.trigger", i == 1 ? "hover" : "click"))));
                        var openNames = new List<string> { Lang.T("Tab pertama") };
                        foreach (var n in PageNames) openNames.Add(Lang.T(n));
                        int openAt = Array.IndexOf(PageIds, settings.Get("panel.first", "")) + 1;
                        add(Row(Lang.T("Dibuka di"), null, Popup(openNames.ToArray(), Math.Max(0, openAt), i => island.SetLayout("panel.first", i > 0 ? PageIds[i - 1] : ""))));
                        cap(Lang.T("Tab yang tampil"));
                        // Shown in panel order, hidden after
                        var order = new List<int>(island.tabs);
                        for (int pg = 0; pg < PageNames.Length; pg++) if (!order.Contains(pg)) order.Add(pg);
                        tabFocus.Clear();
                        foreach (int pg in order) add(TabRow(pg));
                        cap(Lang.T("Kartu ringkasan"));
                        add(Row(Lang.T("Urutan kartu"), Lang.T("Otomatis: yang sedang berjalan naik ke atas"),
                            Seg(new[] { Lang.T("Otomatis"), Lang.T("Sesuai daftar") }, island.HomeAuto ? 0 : 1, i => { island.SetChoice("home.sort", i == 1 ? "list" : "auto"); Preview(PageHome); })));
                        cap(Lang.T("Kartu yang tampil"));
                        // Shown in order, hidden after
                        var cards = new List<HomeCard>(island.homeCards);
                        foreach (HomeCard c in Enum.GetValues(typeof(HomeCard))) if (!cards.Contains(c)) cards.Add(c);
                        foreach (var c in cards) add(CardRow(c));
                        break;
                    case "dock":
                        DockRows(cap, add);
                        break;
                    case "pet":
                        PetRows(cap, add);
                        break;
                    case "ingat":
                        IngatRows(cap, note, add);
                        break;
                    case "work":
                        add(Row(Lang.T("Tugas dan catatan"), Lang.T("Buka daftar tugas dan editor catatan lokal"),
                            Button(Lang.T("Buka"), true, delegate { island.OpenWork(); })));
                        cap(Lang.T("Fokus & Prioritas"));
                        add(Row(Lang.T("Tahan notifikasi saat fokus"), Lang.T("Notifikasi biasa ditunda sampai sesi fokus selesai"), Switch("focus.hold", true, null)));
                        add(Row(Lang.T("Istirahat fokus"), null, Slider(1, 30, 1, settings.GetInt("focus.break", 5), v => v + Lang.T(" menit"), v => { settings.Set("focus.break", v); settings.SaveDeferred(); })));
                        add(Row(Lang.T("3 prioritas hari ini"), Lang.F("{0}/{1} selesai hari ini", island.PriorityDoneCount, island.PriorityCount), Button(Lang.T("Tambah"), false, delegate { island.PromptAddPriority(); })));
                        string resetFocusNote = Lang.F("Hari ini {0} mnt · Minggu ini {1} mnt · Streak {2} hari · {3} tugas", island.FocusMinToday, island.FocusWeekTotalMin, island.FocusStreakDays, island.FocusTasksDone);
                        add(Row(Lang.T("Statistik fokus"), resetFocusNote, Button(Lang.T("Setel ulang"), false, delegate
                        {
                            if (!KitAsk.Confirm(this, Lang.T("Hapus semua statistik fokus? Ini tidak bisa dibatalkan."), Lang.T("Setel ulang"))) return;
                            island.ResetFocusStats();
                            Relayout();
                        })));
                        break;
                    case "messages":
                        cap(Lang.T("Aturan notifikasi aplikasi"));
                        var notifApps = island.NotifApps(selectedNotifAppId, selectedNotifAppName);
                        if (notifApps.Count == 0)
                            add(Row(Lang.T("Belum ada aplikasi"), Lang.T("Klik kanan pesan di Island untuk mengatur aplikasi pengirim."), null));
                        foreach (var app in notifApps)
                        {
                            KitButton ruleButton = null;
                            ruleButton = Button(Lang.T("Atur"), false, delegate
                            {
                                var popup = island.BuildNotifAppMenu(app.Key, app.Value, delegate { BeginInvoke(new Action(RefreshNotifApps)); }, false);
                                MenuLook.Apply(popup);
                                popup.Closed += delegate { BeginInvoke(new Action(popup.Dispose)); };
                                popup.Show(ruleButton, new Point(0, ruleButton.Height));
                            });
                            add(Row(app.Value, island.NotifAppRuleStatus(app.Key), ruleButton));
                        }
                        cap(Lang.T("Pengaturan umum"));
                        KitSwitch body = null;
                        KitRow bodyRow = null;
                        add(Row(Lang.T("Notifikasi pesan"), null, Switch("notif", true, on =>
                        {
                            island.SetFlag("notif", on);
                            if (body != null && !body.IsDisposed) body.Enabled = on;
                            if (bodyRow != null && !bodyRow.IsDisposed)
                            {
                                bodyRow.Detail = on ? "" : Lang.T("Ikut notifikasi pesan");
                                bodyRow.Invalidate();
                            }
                        })));
                        body = Switch("notif.content", true, null);
                        body.Enabled = settings.GetBool("notif", true);
                        bodyRow = Row(Lang.T("Tampilkan isi pesan"), body.Enabled ? null : Lang.T("Ikut notifikasi pesan"), body);
                        add(bodyRow);
                        string bannerMode = settings.Get("notif.banner", "auto");
                        bool deskmateBanner = bannerMode == "deskmate", allBanners = bannerMode == "semua";
                        add(Row(Lang.T("Banner pesan"), allBanners ? Lang.T("Banner dan bunyi Windows mati; pesan di notch, notifikasi lain di Dock") : deskmateBanner ? Lang.T("Deskmate selalu muncul; matikan banner Windows supaya tidak dobel") : Lang.T("Deskmate muncul hanya untuk aplikasi yang banner Windows-nya mati"),
                            Seg(new[] { Lang.T("Otomatis"), "Deskmate", Lang.T("Semua") }, allBanners ? 2 : deskmateBanner ? 1 : 0, i =>
                            {
                                string banner = i == 2 ? "semua" : i == 1 ? "deskmate" : "auto";
                                if (banner == "semua" && !KitAsk.Confirm(this, Lang.T("Matikan banner dan bunyi Windows untuk semua aplikasi? Notifikasi sistem Windows, seperti keamanan, pembaruan, dan alarm, tetap lewat Windows. Kamu bisa mengembalikannya kapan saja."), Lang.T("Matikan"), Lang.T("Batal"), null, false))
                                {
                                    RefreshContent();
                                    return;
                                }
                                int n = island.SetBannerMode(banner);
                                if (banner == "semua") island.ShowInfo('', n > 0 ? Lang.F("Banner Windows dimatikan untuk {0} aplikasi", n) : Lang.T("Banner Windows sudah mati"), Lang.T("Pesan di notch, notifikasi lain di Dock"), true);
                                RefreshContent();
                            })));
                        if (allBanners)
                        {
                            int managed = 0, kept = 0, system = 0;
                            bool readable = true;
                            if (!indexing) island.BannerStatus(out managed, out kept, out system, out readable);
                            add(Row(Lang.T("Aplikasi dikelola"), Lang.F("{0} aplikasi dimatikan banner dan bunyinya, {1} tetap di Windows", managed, system + kept),
                                Button(Lang.T("Kembalikan semua banner Windows"), false, delegate
                                {
                                    if (!KitAsk.Confirm(this, Lang.T("Kembalikan banner dan bunyi Windows untuk semua aplikasi ke keadaan semula?"), Lang.T("Kembalikan"), Lang.T("Batal"), null, false)) return;
                                    island.RestoreEveryBanner();
                                    island.ShowInfo('', Lang.T("Banner Windows dikembalikan"), "", true);
                                    RefreshContent();
                                })));
                            add(Row(Lang.T("Akses notifikasi Windows"), readable ? Lang.T("Notifikasi Windows terbaca") : Lang.T("Tidak terbaca. Buka Pengaturan Windows › Privasi › Notifikasi dan izinkan"),
                                readable ? null : Button(Lang.T("Buka pengaturan Windows"), false, delegate { try { Process.Start(new ProcessStartInfo("ms-settings:privacy-notifications") { UseShellExecute = true }); } catch (Exception ex) { Log.Write("ms-settings: " + ex.Message); } })));
                            add(Row(Lang.T("Tetap dari Windows"), Lang.T("Keamanan, pembaruan, alarm, dan pesan sistem. Aplikasi yang memutar bunyinya sendiri, seperti WhatsApp dan Discord, tetap berbunyi."), null));
                            add(Row(Lang.T("Bunyi notifikasi Deskmate"), Lang.T("Satu bunyi sistem Windows saat notifikasi benar-benar tampil"), Switch("notif.chime", false, null)));
                        }
                        // Deskmate first: one click turns Windows banners off, one click brings them back
                        int muted = settings.Get("notif.muted", "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Length;
                        if (!allBanners)
                        {
                            if (muted == 0)
                                add(Row(Lang.T("Deskmate penerima utama"), Lang.T("Matikan banner Windows untuk chat, panggilan, dan screenshot"),
                                    Button(Lang.T("Jadikan utama"), true, delegate
                                    {
                                        int n = island.MakeDeskmatePrimary();
                                        island.ShowInfo('', n > 0 ? Lang.F("Banner Windows dimatikan untuk {0} aplikasi", n) : Lang.T("Banner Windows sudah mati"), Lang.T("Semua notifikasi lewat Deskmate"), true);
                                        RefreshContent();
                                    })));
                            else
                                add(Row(Lang.T("Deskmate penerima utama"), Lang.F("Banner Windows dimatikan untuk {0} aplikasi", muted),
                                    Button(Lang.T("Kembalikan banner Windows"), false, delegate { island.RestoreWindowsBanners(); RefreshContent(); })));
                        }
                        var doubled = indexing || allBanners ? new List<string>() : island.DoubledApps();
                        if (deskmateBanner && doubled.Count > 0)
                            add(Row(Lang.T("Banner Windows masih nyala"), string.Join(", ", doubled.ToArray()), Button(Lang.T("Buka pengaturan Windows"), false, delegate { try { Process.Start(new ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true }); } catch (Exception ex) { Log.Write("ms-settings: " + ex.Message); } })));
                        add(ListRow(Lang.T("Aplikasi chat tambahan"), Lang.T("Nama aplikasi dipisah koma, Enter menyimpan"), "notif.apps", "Element, Zalo"));
                        string share = settings.Get("share.mode", "auto");
                        add(Row(Lang.T("Mode berbagi layar"), Lang.T("Zoom, Meet, Teams: isi pesan disamarkan saat berbagi layar"),
                            Seg(new[] { Lang.T("Otomatis"), Lang.T("Nyala"), Lang.T("Mati") }, share == "on" ? 1 : share == "off" ? 2 : 0, i => island.SetChoice("share.mode", i == 1 ? "on" : i == 2 ? "off" : "auto"))));
                        add(ListRow(Lang.T("Pengirim prioritas"), Lang.T("Tetap muncul saat Senyap, Enter menyimpan"), "notif.vip", Lang.T("Ibu, dosen")));
                        cap(Lang.T("Senyap"));
                        add(Row(Lang.T("Senyap"), Lang.T("Hanya izin, tenggat, sholat, dan timer yang muncul"), Switch("dnd", false, null)));
                        add(Row(Lang.T("Senyap ikut Windows"), Lang.T("Ikut menyala saat Jangan ganggu Windows aktif"), Switch("dnd.follow", false, null)));
                        break;
                    case "system":
                        cap(Lang.T("Keyboard"));
                        add(Row("Caps Lock", Lang.T("HUD saat ditekan, penanda selama nyala"), Switch("keys.caps", true, null)));
                        add(Row("Num Lock, Scroll Lock", Lang.T("HUD saat ditekan"), Switch("keys.num", false, null)));
                        add(Row(Lang.T("Bahasa input"), Lang.T("HUD saat layout keyboard berganti"), Switch("keys.lang", true, null)));
                        cap(Lang.T("Perangkat"));
                        int[] unplugAt = { 0, 80, 85, 90 };
                        add(Row(Lang.T("Ingatkan cabut charger"), Lang.T("Menjaga umur baterai"), Popup(new[] { Lang.T("Mati"), "80%", "85%", "90%" }, Math.Max(0, Array.IndexOf(unplugAt, settings.GetInt("battery.unplug", 0))), i => { settings.Set("battery.unplug", unplugAt[i]); settings.Save(); })));
                        add(Row(Lang.T("Flashdisk"), Lang.T("Saat dicolok, dengan tombol Buka dan Keluarkan"), Switch("drives", true, null)));
                        cap(Lang.T("Lainnya"));
                        add(Row(Lang.T("Kelas yang berlangsung"), null, Switch("class.island", true, null)));
                        add(Row(Lang.T("Progres unduhan"), null, Switch("downloads", true, null)));
                        add(Row(Lang.T("Penjaga beban"), Lang.T("Aplikasi di latar yang memakai banyak CPU atau RAM selama beberapa menit: mode hemat atau tutup"), Switch("guard", true, null)));
                        add(Row(Lang.T("Mode rapat"), Lang.T("Mikrofon dipakai lebih dari 20 detik: durasi tampil, notifikasi biasa ditahan"), Switch("meeting", true, null)));
                        break;
                    case "combo":
                        cap(Lang.T("Umum"));
                        add(Row(Lang.T("Combo ketikan"), Lang.T("Hitungan combo, peringkat, dan efek seru saat mengetik cepat"), Switch("keys.combo", false, on => { island.SetFlag("keys.combo", on); island.SyncComboHook(); })));
                        add(Row(Lang.T("Overdrive / Fever Mode"), Lang.T("Efek api, multiplier 2x/4x, dan pendaran tepi saat 100x+"), Switch("keys.combo.fever", true, on => { island.SetFlag("keys.combo.fever", on); island.ReloadComboSettings(); })));
                        add(Row(Lang.T("Finisher tombol Enter"), Lang.T("Gelombang kejut & partikel saat tekan Enter di 25x+"), Switch("keys.combo.enter", true, on => { island.SetFlag("keys.combo.enter", on); island.ReloadComboSettings(); })));
                        cap(Lang.T("Suara ketikan"));
                        add(Row(Lang.T("Efek suara combo"), Lang.T("Suara ketikan dinamis & fanfare rekor baru"), Switch("keys.combo.sound", false, on => { island.SetFlag("keys.combo.sound", on); island.ReloadComboSettings(); })));
                        string[] profileIds = { "arcade", "thocky", "clicky", "piano", "classic" };
                        string[] profileNames = { Lang.T("Arcade Pitch-Up"), Lang.T("Thocky Mechanical"), Lang.T("Clicky Mechanical"), Lang.T("Piano"), Lang.T("Klasik (Naik tier saja)") };
                        int profAt = Math.Max(0, Array.IndexOf(profileIds, settings.Get("keys.combo.sound.profile", "arcade")));
                        add(Row(Lang.T("Profil suara"), Lang.T("Karakter bunyi tiap ketikan dan kenaikan peringkat"), Popup(profileNames, profAt, i => { settings.Set("keys.combo.sound.profile", profileIds[i]); settings.Save(); island.ReloadComboSettings(); })));
                        add(Row(Lang.T("Tes suara"), Lang.T("Putar contoh bunyi combo saat ini"), Button(Lang.T("Putar"), false, delegate { island.PlayComboTestSound(); })));
                        cap(Lang.T("Penalti & Rantai"));
                        string[] penIds = { "shield", "drain", "off" };
                        string[] penNames = { Lang.T("Shield + Drain"), Lang.T("Drain saja"), Lang.T("Mati") };
                        int penAt = Math.Max(0, Array.IndexOf(penIds, settings.Get("keys.combo.penalty", "shield")));
                        add(Row(Lang.T("Mode penalti"), Lang.T("Perilaku tombol Backspace saat combo berjalan; 25 ketikan bersih memberi Perfect Chain"), Popup(penNames, penAt, i => { settings.Set("keys.combo.penalty", penIds[i]); settings.Save(); island.ReloadComboSettings(); })));
                        cap(Lang.T("Level, XP & Target Harian"));
                        add(Row(Lang.T("Level, XP & Achievement"), Lang.T("Catat XP, target harian, dan lencana pencapaian"), Switch("keys.combo.rpg", true, on => { island.SetFlag("keys.combo.rpg", on); island.ReloadComboSettings(); })));
                        int[] charGoals = { 2000, 5000, 10000, 20000 };
                        string[] charGoalLabels = { "2.000", "5.000", "10.000", "20.000" };
                        int charAt = Math.Max(0, Array.IndexOf(charGoals, settings.GetInt("keys.combo.quest.chars", 5000)));
                        add(Row(Lang.T("Target ketikan harian"), null, Popup(charGoalLabels, charAt, i => { settings.Set("keys.combo.quest.chars", charGoals[i]); settings.Save(); island.ReloadComboSettings(); })));
                        int[] comboGoals = { 1, 3, 5, 10 };
                        string[] comboGoalLabels = { "1x", "3x", "5x", "10x" };
                        int comboAt = Math.Max(0, Array.IndexOf(comboGoals, settings.GetInt("keys.combo.quest.combos", 3)));
                        add(Row(Lang.T("Target 100x combo harian"), null, Popup(comboGoalLabels, comboAt, i => { settings.Set("keys.combo.quest.combos", comboGoals[i]); settings.Save(); island.ReloadComboSettings(); })));
                        cap(Lang.T("Pencapaian"));
                        var milestones = island.MilestoneRows();
                        if (!milestones.Exists(x => x.Done)) note(Lang.T("Belum ada yang terbuka. Tandai satu tugas selesai untuk membuka yang pertama."));
                        foreach (var m in milestones)
                        {
                            string mTitle = Milestones.TitleOf(m.Def), mState = Milestones.StateOf(m);
                            Font mFont = Ink.Text(12.5f * Ui);
                            var mLabel = new Label { Text = mState, Font = mFont, ForeColor = m.Done ? KitInk.Text : KitInk.Sub, BackColor = Color.Transparent, AutoSize = false, TextAlign = ContentAlignment.MiddleRight,
                                Size = new Size(TextRenderer.MeasureText(mState, mFont).Width + (int)(8 * Ui), (int)Math.Ceiling(FitLine(24 * Ui, mFont, 2 * Ui))) };
                            var mRow = Row(mTitle, Milestones.DetailOf(m), mLabel);
                            mLabel.AccessibleName = mTitle + ", " + mState;
                            mRow.Glyph = m.Done ? '\uE73E' : '\uE72E';
                            add(mRow);
                        }
                        cap(Lang.T("Statistik & Mini-Game"));
                        string progText = Lang.F("Lv.{0} · {1} ({2} XP)", island.ComboLevel, island.ComboLevelTitle, island.ComboXp);
                        Font progFont = Ink.Text(12f * Ui);
                        int progW = TextRenderer.MeasureText(progText, progFont).Width + (int)(8 * Ui);
                        add(Row(Lang.T("Progres & rekor"),
                            Lang.F("Rekor {0}x · {1} WPM · Sprint {2} WPM · {3} hr ini", island.ComboAllTimeBest, island.ComboAllTimePeakWpm, island.ComboSprintBestWpm, island.ComboDailyChars),
                            new Label { Text = progText, Font = progFont, ForeColor = KitInk.Sub, BackColor = Color.Transparent, AutoSize = false, TextAlign = ContentAlignment.MiddleRight,
                                Size = new Size(progW, (int)Math.Ceiling(FitLine(24 * Ui, progFont, 2 * Ui))) }));
                        string badgeText = island.ComboBadgesCount + "/" + island.ComboBadgesTotal;
                        Font badgeFont = Ink.Text(12.5f * Ui);
                        int badgeW = TextRenderer.MeasureText(badgeText, badgeFont).Width + (int)(8 * Ui);
                        add(Row(Lang.T("Lencana"), island.ComboUnlockedBadgesSummary(),
                            new Label { Text = badgeText, Font = badgeFont, ForeColor = KitInk.Sub, BackColor = Color.Transparent, AutoSize = false, TextAlign = ContentAlignment.MiddleRight,
                                Size = new Size(badgeW, (int)Math.Ceiling(FitLine(24 * Ui, badgeFont, 2 * Ui))) }));
                        add(Row(Lang.T("Typing Sprint 30 detik"), Lang.T("Uji kecepatan WPM selama 30 detik di island"), Button(Lang.T("Mulai sprint"), true, delegate { island.StartTypingSprint(); })));
                        string resetComboNote = Lang.T("Hapus semua XP, level, rekor combo, WPM, dan lencana");
                        add(Row(Lang.T("Setel ulang statistik ketikan"), resetComboNote, Button(Lang.T("Setel ulang"), false, delegate
                        {
                            if (!KitAsk.Confirm(this, Lang.T("Hapus semua XP, level, rekor combo, WPM, dan lencana? Ini tidak bisa dibatalkan."), Lang.T("Setel ulang"))) return;
                            island.ResetComboStats();
                            Relayout();
                        })));
                        break;
                    case "files":
                        cap(Lang.T("Musik"));
                        add(Row(Lang.T("Lirik di island"), null, Switch("lyrics", true, null)));
                        add(Row(Lang.T("Cari lirik online"), Lang.T("Judul, artis, album, dan durasi ke LRCLIB, LyricsPlus, NetEase, dan KuGou"), Switch("lyrics.online", true, null)));
                        add(Row(Lang.T("Visualizer"), null, Switch("visualizer", true, null)));
                        cap(Lang.T("Rak"));
                        add(Row(Lang.T("Rak berkas"), Lang.T("Jalur berkas saja, hanya di memori"), Switch("shelf", true, null)));
                        add(Row(Lang.T("Simpan isi rak"), Lang.T("Jalur berkas tetap ada setelah Deskmate dibuka lagi"), Switch("shelf.keep", false, on => { settings.Set("shelf.keep", on); settings.Save(); island.SaveShelf(); })));
                        int[] expireAt = { 0, 24, 72 };
                        add(Row(Lang.T("Kosongkan rak otomatis"), null, Popup(new[] { Lang.T("Tidak"), Lang.T("Setelah 1 hari"), Lang.T("Setelah 3 hari") },
                            Math.Max(0, Array.IndexOf(expireAt, settings.GetInt("shelf.expire", 0))), i => { settings.Set("shelf.expire", expireAt[i]); settings.Save(); })));
                        cap(Lang.T("Berkas dan gambar"));
                        add(Row(Lang.T("Ubah format"), Lang.T("Kotak di samping Rak saat berkas diseret ke island"), Switch("convert", true, null)));
                        add(Row(Lang.T("Riwayat clipboard"), Lang.T("Hanya di memori"), Switch("clipboard", false, null)));
                        add(Row(Lang.T("Preview screenshot"), Lang.T("Gambar yang disalin tampil di island"), Switch("shots", true, null)));
                        cap(Lang.T("Downloads"));
                        add(Row(Lang.T("Rapikan Downloads"), Lang.T("Berkas lepas dipindah ke folder per jenis; bisa diurungkan 1 jam"), Switch("tidy", false, on => { island.SetFlag("tidy", on); })));
                        add(Row(Lang.T("Susunan folder"), Lang.T("Folder lama tidak diubah"), Seg(new[] { Lang.T("Per jenis"), Lang.T("Tahun, lalu jenis") }, settings.Get("tidy.layout", "type") == "year" ? 1 : 0, i => { settings.Set("tidy.layout", i == 1 ? "year" : "type"); settings.Save(); })));
                        int[] nudgeAt = { 0, 5, 15, 30 };
                        add(Row(Lang.T("Tawarkan saat"), Lang.T("Jumlah berkas lepas sebelum Deskmate bertanya"), Popup(new[] { Lang.T("Tidak pernah"), Lang.F("{0} berkas", 5), Lang.F("{0} berkas", 15), Lang.F("{0} berkas", 30) },
                            Math.Max(0, Array.IndexOf(nudgeAt, settings.GetInt("tidy.nudge", 15))), i => { settings.Set("tidy.nudge", nudgeAt[i]); settings.Save(); })));
                        add(Row(Lang.T("Rapikan sekarang"), Lang.T("Berkas yang masih diunduh atau dipakai dilewati"), Button(Lang.T("Rapikan"), false, delegate { island.RunTidy(); })));
                        int undoLeft = island.TidyUndoLeft();
                        if (undoLeft > 0) add(Row(Lang.T("Urungkan rapikan terakhir"), Lang.F("Masih bisa {0} menit lagi", undoLeft), Button(Lang.T("Urungkan"), false, delegate { island.UndoTidy(); Relayout(); })));
                        break;
                    case "agents":
                        if (!indexing) island.HooksInstalled();
                        add(Row("Claude Code", island.hookProfiles == 0 ? Lang.T("Tidak ditemukan · pasang dulu") : island.hooksOn ? Lang.F("Terhubung · {0} profil", island.hookProfiles) : Lang.T("Belum terhubung"),
                            AgentButton("claude", island.hookProfiles > 0, island.hooksOn, delegate { island.ToggleHooks(); RefreshContent(); })));
                        foreach (var agentId in AgentSetup.Ids)
                        {
                            string aid = agentId;
                            bool present = !indexing && AgentSetup.Present(aid), on = false;
                            try { on = present && AgentSetup.Installed(aid); } catch (Exception) { }
                            var agentRow = Row(AgentSetup.Label(aid), !present ? Lang.T("Tidak ditemukan · pasang dulu") : on ? Lang.T("Terhubung") : Lang.T("Belum terhubung"),
                                AgentButton(aid, present, on, delegate { island.ToggleAgent(aid); RefreshContent(); }));
                            agentRow.Glyph = '\uE756';
                            add(agentRow);
                        }
                        // One switch: every agent's quota
                        var quota = new KitSwitch { Checked = island.QuotaOn, Size = new Size((int)(38 * Ui), (int)(22 * Ui)) };
                        KitRow quotaRow = null;
                        quota.CheckedChanged += delegate
                        {
                            if (building) return;
                            island.SetQuota(quota.Checked);
                            if (quotaRow != null && !quotaRow.IsDisposed) { quotaRow.Detail = island.QuotaNote(); quotaRow.Invalidate(); }
                        };
                        quotaRow = Row(Lang.T("Kuota agen"), island.QuotaNote(), quota);
                        add(quotaRow);
                        cap(Lang.T("Pemberitahuan"));
                        add(Row(Lang.T("Suara"), Lang.T("Saat agen minta izin atau selesai, dan saat --run selesai"), Switch("sound.agent", false, null)));
                        cap(Lang.T("Server hook"));
                        int port = island.hub != null ? island.hub.Port : settings.GetInt("agent.port", 47821);
                        add(Row(Lang.F("Port {0}", port), port == 47821 ? Lang.T("Port bawaan lama; port acak lebih sulit ditebak") : Lang.T("Hanya bisa dijangkau dari laptop ini"),
                            Button(Lang.T("Ganti port acak"), false, delegate { island.MoveToRandomPort(); RefreshContent(); })));
                        add(Row(Lang.T("Menahan izin"), Lang.T("Lewat batas ini, izin dijawab di terminal"), Slider(AgentHub.MinWaitSeconds, AgentHub.MaxWaitSeconds, 10, AgentHub.ClampWait(settings.GetInt("agent.wait", AgentHub.DefaultWaitSeconds)), v => v + Lang.T(" dtk"), v => { island.SetPermissionWait(v); })));
                        break;
                    case "dikte":
                        DictateRows(add, cap);
                        break;
                    case "ai":
                        AiRows(add, cap);
                        break;
                    case "phone":
                        var phoneSw = Switch("phone", false, on =>
                        {
                            // Saved so it starts with Deskmate
                            settings.Set("phone", on);
                            settings.Save();
                            if (on) island.StartPhone(); else island.StopPhone();
                            BeginInvoke(new Action(Relayout));
                        });
                        if (island.phone != null) phoneSw.Checked = true;
                        add(Row(Lang.T("Hubungkan HP"), Lang.T("Tepi di Android, lewat Wi-Fi yang sama"), phoneSw));
                        if (island.phone != null)
                        {
                            if (island.phone.Error != null) add(Row(island.phone.Error, null, null));
                            string pc = PhoneLink.Address() + ":" + island.phone.Port;
                            string pair = island.phone.Code;
                            add(Row(pair != null ? pair : island.phone.IsPaired ? Lang.F("Tersambung ke {0}", island.phone.Device) : Lang.T("Belum ada HP"),
                                pair != null ? Lang.F("Alamat {0} · berlaku 5 menit", pc) : Lang.F("Alamat {0}", pc),
                                Button(island.phone.IsPaired ? Lang.T("Ganti HP") : Lang.T("Buat kode"), false, delegate { island.phone.Forget(); island.phone.NewCode(); Relayout(); })));
                            if (pair != null)
                            {
                                var link = island.phone;
                                var qr = new KitQr(PhoneLink.PairLink(link.Port, pair)) { Size = new Size((int)(168 * Ui), (int)(168 * Ui)), AccessibleName = Lang.T("Kode QR pasangan") };
                                // Paired, expired, or replaced: rebuild
                                qr.StillValid = () => link.Code == pair;
                                qr.Expired += () => BeginInvoke(new Action(Relayout));
                                var qrRow = Row(Lang.T("Pindai dari HP"), Lang.T("Di HP: Integrasi › Laptop › Pindai QR"), qr);
                                qrRow.Height = (int)(188 * Ui);
                                add(qrRow);
                            }
                        }
                        cap(Lang.T("Dari HP"));
                        // Meaningless until a phone is linked
                        bool linked = island.phone != null;
                        var fromNotifs = Switch("phone.notifs", true, null);
                        var fromOtp = Switch("phone.otp", true, null);
                        fromNotifs.Enabled = fromOtp.Enabled = linked;
                        add(Row(Lang.T("Notifikasi HP"), linked ? Lang.T("Pesan dari HP ikut masuk ke Pesan") : Lang.T("Nyalakan Hubungkan HP dulu"), fromNotifs));
                        add(Row(Lang.T("Kode OTP"), linked ? Lang.T("Di island; hilang dari clipboard 1 menit kemudian") : Lang.T("Nyalakan Hubungkan HP dulu"), fromOtp));
                        break;
                    case "integrasi":
                        Integrations(add, cap, show);
                        break;
                    case "remind":
                        var cities = Cities.Names();
                        string cityRaw = settings.Get("pray.city", "");
                        cap(Lang.T("Lokasi & Cuaca"));
                        add(CityRow());
                        var weatherSw = Switch("weather", false, null);
                        weatherSw.Enabled = island.PrayCity() != null;
                        add(Row(Lang.T("Cuaca dan hujan"), weatherSw.Enabled ? Lang.T("Suhu di Ringkasan dan peringatan hujan, dari Open-Meteo") : Lang.T("Pilih kota dulu"), weatherSw));
                        cap(Lang.T("Ibadah"));
                        add(Row(Lang.T("Sholat"), PrayerMethodDetail(cityRaw.Length > 0), Switch("pray", false, on =>
                        {
                            // Saved packed, so the default carries its province like any other pick
                            if (on && cityRaw.Length == 0) settings.Set("pray.city", Cities.PackOf(Cities.Find(cities[0])));
                            settings.Set("pray", on);
                            settings.Save();
                            island.prayToday = null;
                            island.Kick();
                            BeginInvoke(new Action(Relayout));
                        })));
                        // Depends on Sholat; the switch relayouts, so build-time state is enough
                        var beforeRow = Row(Lang.T("Ingatkan sebelum"), null, Slider(0, 30, 5, settings.GetInt("pray.before", 10), v => v == 0 ? Lang.T("tidak") : v + Lang.T(" menit"), v => { settings.Set("pray.before", v); settings.SaveDeferred(); }));
                        beforeRow.Enabled = settings.GetBool("pray", false);
                        add(beforeRow);
                        // Adzan rows only once Sholat is on
                        if (settings.GetBool("pray", false))
                        {
                            add(Row(Lang.T("Suara adzan"), null, SoundSetting("sound.pray", Lang.T("Bawaan"))));
                            add(Row(Lang.T("Suara sebelum waktu"), null, SoundSetting("sound.pray.before", Lang.T("Bawaan"))));
                        }
                        IbadahRows(add, cap);
                        cap(Lang.T("Kesehatan"));
                        add(Row(Lang.T("Minum air"), null, Switch("drink", false, null)));
                        add(Row(Lang.T("Selang minum"), null, Slider(30, 120, 15, settings.GetInt("drink.every", 60), v => v + Lang.T(" menit"), v => { settings.Set("drink.every", v); settings.SaveDeferred(); })));
                        add(Row(Lang.T("Target harian"), null, Slider(4, 12, 1, island.DrinkGoal, v => v + Lang.T(" gelas"), v => { settings.Set("drink.goal", v); settings.SaveDeferred(); })));
                        add(Row(Lang.T("Suara minum"), null, SoundSetting("sound.drink", Lang.T("Bawaan"))));
                        add(Row(Lang.T("Istirahat mata 20-20-20"), Lang.T("Tiap 20 menit di layar, pandang jauh 20 detik"), Switch("eyes", false, null)));
                        add(Row(Lang.T("Suara istirahat mata"), null, SoundSetting("sound.eyes", Lang.T("Bawaan"))));
                        add(Row(Lang.T("Peregangan"), null, Switch("stretch", false, null)));
                        add(Row(Lang.T("Selang peregangan"), null, Slider(30, 120, 15, settings.GetInt("stretch.every", 60), v => v + Lang.T(" menit"), v => { settings.Set("stretch.every", v); settings.SaveDeferred(); })));
                        add(Row(Lang.T("Suara peregangan"), null, SoundSetting("sound.stretch", Lang.T("Bawaan"))));
                        // Focus & Timer live in Tugas & Fokus
                        break;
                    case "keys":
                        cap(Lang.T("Aksesibilitas"));
                        add(Row(Lang.T("Tampil di rekaman layar"), Lang.T("Ikut screenshot dan screen share, tanpa efek kaca"), Switch("capture.show", false, null)));
                        add(Row(Lang.T("Umumkan ke pembaca layar"), null, Switch("a11y.announce", true, null)));
                        string motion = settings.Get("motion.reduce", "auto");
                        add(Row(Lang.T("Kurangi gerak"), Lang.T("Tanpa pantulan dan efek terbang"),
                            Seg(new[] { Lang.T("Otomatis"), Lang.T("Nyala"), Lang.T("Mati") }, motion == "1" ? 1 : motion == "0" ? 2 : 0, i => island.SetChoice("motion.reduce", i == 1 ? "1" : i == 2 ? "0" : "auto"))));
                        string feel = settings.Get("motion.feel", "bawaan");
                        add(Row(Lang.T("Gerak"), Lang.T("Kecepatan dan pantulan island"),
                            Seg(new[] { Lang.T("Tenang"), Lang.T("Bawaan"), Lang.T("Lincah") }, feel == "tenang" ? 0 : feel == "lincah" ? 2 : 1, i => island.SetChoice("motion.feel", i == 0 ? "tenang" : i == 2 ? "lincah" : "bawaan"))));
                        string juice = settings.Get("motion.juice", "seimbang");
                        add(Row(Lang.T("Intensitas gerak"), Lang.T("Seberapa hidup tombol, island, dan dock saat dipakai"),
                            Seg(new[] { Lang.T("Tenang"), Lang.T("Seimbang"), Lang.T("Meriah") }, juice == "tenang" ? 0 : juice == "meriah" ? 2 : 1, i => island.SetChoice("motion.juice", i == 0 ? "tenang" : i == 2 ? "meriah" : "seimbang"))));
                        cap(Lang.T("Pintasan keyboard"));
                        // How to change, said once up top
                        note(Lang.T("Klik pintasan, lalu tekan kombinasi baru. Backspace mengosongkan, Esc batal."));
                        bool prompterCap = false;
                        foreach (var d in Hotkeys)
                        {
                            if (d.Prompter && !prompterCap) { cap(Lang.T("Teleprompter, hanya selama berjalan")); prompterCap = true; }
                            add(HotkeyRow(d));
                        }
                        flush();
                        add(Row(Lang.T("Pintasan bawaan"), null, Button(Lang.T("Kembalikan"), false, delegate { island.ResetHotkeys(); Relayout(); })));
                        break;
                    case "about":
                        add(VersionRow(Button("GitHub", false, delegate { OpenUrl("https://github.com/movlution/deskmate"); })));
                        add(UpdateRow());
                        var notes = WhatsNew.For(AppVersion);
                        if (notes != null) add(Row(Lang.T("Apa yang baru"), Lang.F("Ringkasan Deskmate {0}", AppVersion), Button(Lang.T("Lihat"), false, delegate { island.ShowWhatsNew(this, new List<WhatsNew.Note> { notes }); })));
                        add(Row(Lang.T("Panduan awal"), Lang.T("Pilih bahasa, dock, dan fitur seperti saat pertama dipasang"), Button(Lang.T("Buka"), false, delegate { Close(); island.StartSetup(); })));
                        add(Row(Lang.T("Tur Deskmate"), Lang.T("Kenalan lagi dengan fitur utama Deskmate"), Button(Lang.T("Mulai tur"), false, delegate { Close(); island.StartTour(); })));
                        add(Row(Lang.T("Layanan luar"), Lang.T("Lirik, Kulia, GitHub, cuaca, integrasi, dan layanan AI; semua bisa dimatikan"), null));
                        add(Row(Lang.T("Kirim saran"), Lang.T("Laporkan masalah atau ajukan ide fitur di GitHub Issues"), Button(Lang.T("Buka"), false, delegate { OpenUrl("https://github.com/movlution/deskmate/issues"); })));
                        cap(Lang.T("Pembuat"));
                        var maker = Row("movlution", Lang.T("Membuat dan merawat Deskmate"), null);
                        maker.Glyph = '';
                        add(maker);
                        add(Row("GitHub", "@movlution · " + Lang.T("kode Deskmate dan proyek lainnya"), Button(Lang.T("Buka profil"), false, delegate { OpenUrl("https://github.com/movlution"); })));
                        break;
                }
                flush();
            }

        }
    }
}
