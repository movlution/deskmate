<img src="src/Resources/Deskmate.png" alt="Ikon Deskmate" width="96">

# Deskmate

Dynamic island dan dock untuk Windows. Lihat musik, notifikasi, jadwal, dan tugas dari desktop.

[**Unduh installer**](https://github.com/movlution/deskmate/releases/latest/download/Deskmate-Setup.exe) · [EXE portable](https://github.com/movlution/deskmate/releases/latest/download/Deskmate-app.exe) · [Catatan rilis](https://github.com/movlution/deskmate/releases/latest)

Jalankan installer, lalu arahkan kursor ke island di tepi atas layar. Mendukung Windows 10 versi 2004 ke atas dan Windows 11 (64-bit).

Installer memasang Deskmate untuk akun kamu di `%LOCALAPPDATA%\Programs\Deskmate`. Jika .NET 10 Desktop Runtime (x64) belum tersedia, installer menawarkan unduhan dari Microsoft dan Windows meminta izin admin untuk memasang runtime. Versi portable juga membutuhkan runtime yang sama. Untuk pindah dari Deskmate 2.26.0 atau lebih lama, jalankan installer dari halaman rilis.

Copot lewat **Settings → Apps** agar Deskmate juga membersihkan hook agent, statusline, dan autostart. Kamu bisa memilih menyimpan atau menghapus data di `%APPDATA%\Deskmate`. Untuk versi portable, simpan unduhan sebagai `Deskmate.exe`. Tutup Deskmate dan jalankan `Deskmate.exe --uninstall` sebelum menghapus EXE.

## Fitur utama

- **Island dan dock** untuk musik dan lirik, notifikasi, kontrol cepat, dan akses aplikasi.
- **Ruang kerja** untuk kalender, papan tugas, catatan, dan riwayat clipboard.
- **Asisten AI** untuk bertanya, mendikte teks, dan merangkum rapat.

## Panduan

- [Fitur dan cara pakai](docs/fitur.md) · [Pengaturan](docs/pengaturan.md) · [Integrasi](docs/integrasi.md)
- [Sambungkan HP](docs/hp.md) · [Privasi dan keamanan](docs/privasi-keamanan.md)

## Build sendiri

Butuh Windows 10/11 64-bit dan .NET 10 SDK. Jalankan `build.cmd` untuk menghasilkan `Deskmate.exe` (`.NET 10 LTS + SkiaSharp`). Untuk installer, pasang Inno Setup 6 (`winget install JRSoftware.InnoSetup`) lalu jalankan `build-installer.cmd`. Hasilnya ada di `release\Deskmate-Setup.exe`. Gunakan `build-installer.cmd "path\Deskmate.exe" "path\kandidat"` untuk mengemas EXE yang sudah dibangun tanpa menimpa hasil rilis lokal.

Untuk rilis publik, jalankan `build-signed-release.ps1` dengan sertifikat code signing di `CurrentUser\My`, path SignTool dan Inno Setup, serta URL timestamp RFC 3161 dari penerbit sertifikat. Skrip memverifikasi tanda tangan sebelum menyalin aplikasi, installer, dan checksum ke `release\signed`. Installer lokal biasa tetap tidak ditandatangani. Uji instalasi dan upgrade di Windows bersih sebelum publikasi.

Untuk rilis pertama yang memakai runtime sistem, gunakan versi yang lebih baru dari 2.26.0. Unggah `Deskmate-Setup.exe` dan salinan EXE dengan nama `Deskmate-app.exe`. Pakai nama aset yang sama di `SHA256SUMS.txt`. Saat pengguna versi 2.26.0 atau sebelumnya memilih **Perbarui**, Deskmate membuka halaman rilis agar pengguna bisa memasang runtime lewat installer.

## Struktur

- `src/`: kode aplikasi WinForms/WPF interop dan SkiaSharp dengan UI owner-drawn, dikelompokkan per fitur. Semua file tetap memakai namespace `Deskmate`, jadi partial class boleh tersebar di beberapa folder.
  - `App/`: titik masuk, pengaturan, log, timer, pembaruan, setup, dan tur.
  - `Kit/`: toolkit UI (token `Ink`, `KitInk`, `SkiaKit`, tombol, picker, dan jendela).
  - `Island/`, `Glass/`: island, panel, view, motion, dan material kaca.
  - `Dock/`: Dock, Start, tray, dan reservasi taskbar.
  - `Work/`: Catatan, Tugas, jadwal, pengingat, dan timer.
  - `Sources/`, `Notifications/`: kalender, integrasi, cuaca, dan notifikasi.
  - `Agents/`, `Ai/`, `Voice/`, `Ingat/`, `Suruh/`: agen coding, AI, dikte, Ingatan, dan Suruh.
  - `Pet/`, `Combo/`, `Media/`, `System/`, `Phone/`, `Ibadah/`: fitur pendamping dan kontrol sistem.
  - `Convert/`, `Redact/`, `Prompter/`: alat konversi, sensor, dan teleprompter.
  - `Prefs/`, `Lang/`: jendela pengaturan dan terjemahan.
  - `Resources/`: ikon, atlas gambar, manifest, dan font yang di-embed.
- `tests/`: harness E2E PowerShell 7 (`pwsh`), suite tier 1–4, `checks/` (regression check terkompilasi), `stress/`, dan `render/`.
- `docs/`: panduan fitur, pengaturan, integrasi, dan privasi; catatan rilis ada di `docs/rilis/`.
- `Deskmate.csproj`, `build.cmd` menghasilkan EXE single-file framework-dependent dengan `.NET 10 LTS` (`net10.0-windows10.0.19041.0`) dan `SkiaSharp`.
- `installer/Deskmate.iss`, `build-installer.cmd`: installer per-user (Inno Setup 6); `src/App/Lifecycle.cs` berisi `--quit`, `--adopt`, dan `--uninstall` yang dipanggil installer; uninstall juga mengembalikan banner dan bunyi notifikasi Windows yang dimatikan Deskmate.
- `TEST_INFRA.md`: spesifikasi harness pengujian.

Inti island dipecah menjadi beberapa partial class:

- `src/Island/Island.cs`: field, konstruktor, lifecycle window, dan pemilihan monitor.
- `src/Island/IslandMotion.cs`: spring, ukuran canvas, frame scheduler, dan animasi.
- `src/Island/IslandRender.cs`: render shell, snapshot, bayangan, bubble, dan konten view.
- `src/Island/IslandInput.cs`: hit-testing, hover, pointer, mouse, dan hotkey.
- `src/Island/IslandSystem.cs`: toast, notifikasi sistem, daya baterai, tray, dan timer.

Jendela Catatan/Tugas juga dipecah berdasarkan tanggung jawab:

- `src/Work/WorkWindow.cs`: konstruktor, layout, tab, dan state bersama.
- `src/Work/WorkWindowTasks.cs`: rel tugas, papan, sinkronisasi, dan aksi tugas.
- `src/Work/WorkWindowNotes.cs`: daftar catatan, editor Markdown, filter, pin, dan aksi catatan.

Editor gambar dipecah menjadi:

- `src/Redact/Redact.cs`: entry point `OpenRedact` dan enum `ToolMode`.
- `src/Redact/RedactToolStrip.cs`: tool strip SkiaKit dan aksesibilitas.
- `src/Redact/RedactWindow.cs`: core jendela, layout, paint, kanvas, dan zoom.
- `src/Redact/RedactWindowInput.cs`: mouse, hit test, dan helper geometri editor redaksi.
- `src/Redact/RedactWindowCrop.cs`: handler crop dan penerapan hasil crop.
- `src/Redact/RedactWindowSelect.cs`: handler seleksi, resize, dan hit test anotasi.
- `src/Redact/RedactWindowText.cs`: editor teks inline, hapus, dan shortcut keyboard.
- `src/Redact/RedactWindowModel.cs`: geometri, undo/redo/reset, apply, dan export.

Fitur combo ketikan dipecah menjadi:

- `src/Combo/Combo.cs`: state, setelan, statistik, XP, quest, sprint, dan toggle.
- `src/Combo/ComboInput.cs`: hook keyboard, registrasi tombol, dan pemutusan combo.
- `src/Combo/ComboFx.cs`: partikel, tier, animasi, dan render combo.

Audio combo dipecah menjadi:

- `src/Combo/ComboAudio.cs`: voice state, startup, dan lifecycle mixer.
- `src/Combo/ComboAudioBackend.cs`: resampling, WASAPI, fallback waveOut, dan loop mixer.
- `src/Combo/ComboSynth.cs`: efek suara dan sintesis waveform.
- `src/App/Achievements.cs`: evaluator pencapaian dari statistik tersimpan, penyimpanan tanggal, dan kartu island saat terbuka.

Jadwal kelas dan dialog kalender dipecah menjadi:

- `src/Work/Schedule.cs`: model jadwal, tab, pengingat, dan aksi event Google Calendar.
- `src/Work/ScheduleDialog.cs`: field, konstruktor, aksi, dan layout `GoogleEventDialog`.
- `src/Work/ScheduleDialogFields.cs`: `RoundedField` dan `EventPillButton`.
- `src/Work/ScheduleDialogPickers.cs`: popup kalender dan pemilih waktu.

Sumber Google Calendar dipecah menjadi:

- `src/Sources/GoogleCal.cs`: vault OAuth dan alur login loopback.
- `src/Sources/GoogleCalendarSource.cs`: fetch, pull, pembuatan, update, dan hapus event.
- `src/Sources/GoogleCalParse.cs`: refresh token, parsing event, dan tautan meeting.

Tab Kontrol dipecah menjadi:

- `src/System/Control.cs`: lifecycle, state, layout halaman, mode perangkat, dan header/notice bersama.
- `src/System/ControlWifi.cs`: tampilan inline Wi-Fi, pemindaian, join, dan disconnect.
- `src/System/ControlBluetooth.cs`: pemindaian, aksi, dan menu perangkat Bluetooth.
- `src/System/ControlWidgets.cs`: slider, chip/daftar perangkat, toggle, timer, switch, dan HUD.
- `src/System/ControlWifiPass.cs`: dialog password Wi-Fi (`WifiPassBox`).

Chat Suruh Deskmate dipecah menjadi:

- `src/Suruh/SuruhChat.cs`: model pesan, penyimpanan riwayat, dan logika percakapan.
- `src/Suruh/SuruhChatInput.cs`: kotak input multiline (`ChatInput`).
- `src/Suruh/SuruhChatWell.cs`: bingkai input (`ChatWell`).
- `src/Suruh/SuruhChatWindow.cs`: jendela chat, header, dan pengiriman pesan.
- `src/Suruh/SuruhChatList.cs`: daftar pesan, chip aksi, typing indicator, dan scroll.

Mesin konversi file dipecah menjadi:

- `src/Convert/Converter.cs`: registry format, target, orkestrasi job, nama file, dan helper WinRT.
- `src/Convert/ConverterImage.cs`: gambar, PDF, dan arsip.
- `src/Convert/ConverterTools.cs`: ffmpeg, LibreOffice, pandoc, proses, dan merge PDF.
- `src/Convert/ConverterCompress.cs`: kompres, PDF ke Word, OCR, dan Word COM.

Parser iCalendar dipecah menjadi:

- `src/Sources/Ics.cs`: tipe hasil, `Parse`, pembaca komponen, dan helper baris/properti.
- `src/Sources/IcsModel.cs`: konteks feed, zona waktu, dan model aturan rekurensi.
- `src/Sources/IcsRecurrence.cs`: perhitungan rekurensi, event, dan to-do.

Pembaca/penulis PDF dipecah menjadi:

- `src/Convert/PdfLite.cs`: tipe nilai PDF (`PdfName`, `PdfRef`, `PdfRaw`, `PdfDict`, `PdfStream`).
- `src/Convert/PdfFile.cs`: xref, objek, halaman, dan filter.
- `src/Convert/PdfLexer.cs`: lexer token PDF.
- `src/Convert/PdfLiteWriter.cs`: rewrite, kompres, merge, dan writer objek/xref.

Pengingat dipecah menjadi:

- `src/Work/Reminders.cs`: UI dan logika pengingat di `Island`.
- `src/Ibadah/PrayTimes.cs`: perhitungan waktu sholat.
- `src/Ibadah/PrayCities.cs`: preset kota, pencarian, dan penyimpanan lokasi.

Render dock dipecah menjadi:

- `src/Dock/DockPaint.cs`: render utama, bar, glass, icon, dan cache ikon.
- `src/Dock/DockPaintSpan.cs`: span kapsul samping, cache, indikator, dan badge.
- `src/Dock/DockPaintFlyer.cs`: animasi flyer dan shatter.
- `src/Dock/DockPaintChrome.cs`: label atas, tray, status, jam, dan shell.
- `src/Dock/DockPaintLeft.cs`: widget kiri, ghost, media, AI, dan meter.
- `src/Dock/DockA11y.cs`: setiap item Dock (aplikasi, Start, Kerja, Suruh, Rak, tray) terbaca sebagai tombol oleh pembaca layar.
- `src/Dock/DockArrival.cs`: kedatangan kartu dock sekali jalan, berupa blok bertahap, kilau, dan garis tepi bertint ikon aplikasi.
- `src/Dock/DockWarm.cs`: kompilasi JIT jalur gambar kartu dock sekali saat idle, di luar thread UI, supaya kartu pertama tidak tersendat.
- `src/Island/Ritual.cs`, `src/Island/RitualIsland.cs`: ritual selesai sekali jalan, berupa percikan centang, cincin timer, bar XP dengan pegas, dan kilau kartu naik level.
- `src/Island/RollDigits.cs`, `src/Island/ShelfDropFx.cs`: angka yang bergulir saat berubah, dan pendaratan berkas yang dilepas ke Rak atau Ubah format.
- `src/Island/ToastFx.cs`: notifikasi island yang masuk bertahap, garis sisa waktu yang berhenti saat kursor menahan kartu interaktif, dan pesan baru yang bertukar dengan halus.

Input dock dipecah menjadi:

- `src/Dock/DockInput.cs`: field, hover, mouse, buka app, dan card.
- `src/Dock/DockInputKeys.cs`: hold open, StartKey, dan navigasi keyboard.
- `src/Dock/DockInputMenu.cs`: menu cepat, menu Start, posisi bar, dan reorder.
- `src/Dock/DockInputTray.cs`: tray, drag/drop file, dan pin.
- `src/Dock/DockReserve.cs`: ruang yang disisakan dock di tepi bawah (appbar), dipasang saat Selalu tampil, dilepas di mode lain, dan diklaim ulang kalau Windows melupakannya.

Kuota agen dipecah menjadi:

- `src/Agents/Quota.cs`: tampilan kuota di `Island`, peringatan, dan teks.
- `src/Agents/QuotaStatusLine.cs`: status line, parsing input, dan rantai perintah.
- `src/Agents/QuotaJson.cs`: pembaca/penulis JSON ringan.
- `src/Agents/QuotaSetup.cs`: pemasangan dan penghapusan status line Claude/Antigravity.
- `src/Agents/QuotaLogs.cs`: pembacaan kuota dari log Codex dan Copilot.
- `src/Agents/QuotaModel.cs`: model `QuotaWindow` dan `QuotaInfo`.

Teleprompter dipecah menjadi:

- `src/Prompter/Prompter.cs`: state, scroll, pengukuran kata, render, dan resize di `Island`.
- `src/Prompter/PrompterSetup.cs`: dialog pengaturan script, kecepatan, ukuran, dan perpustakaan.
- `src/Prompter/PrompterControls.cs`: `ScriptWell` dan `KeyList`.

Kontrol dialog Kit dipecah menjadi:

- `src/Kit/Kit.cs`: warna `KitInk`, `KitText`, `KitControl`, `KitSwitch`, dan `KitSegmented`.
- `src/Kit/KitPickers.cs`: `KitPalette` dan `KitSlider`.
- `src/Kit/KitButtons.cs`: `KitButton`, `KitCheck`, `KitPopup`, `KitGroup`, dan `KitRow`.
- `src/Kit/KitWindow.cs`: `KitWindow` dan `KitAsk`.

Composer prompt agen dipecah menjadi:

- `src/Agents/AgentPrompt.cs`: input keyboard, helper prompt, dan pengiriman ke terminal.
- `src/Agents/AgentPromptBox.cs`: jendela composer dan riwayat prompt.
- `src/Agents/AgentPromptHeader.cs`: header proyek, status, plan, dan kuota.
- `src/Agents/AgentPromptUi.cs`: placeholder edit, key hints, dan daftar prompt.

Siklus hidup feed dipecah menjadi:

- `src/Island/Life.cs`: state feed, update check, media, dan lirik.
- `src/Notifications/LifeNotify.cs`: volume, jaringan, privasi, dan notifikasi.
- `src/Notifications/NotifBanners.cs`: mode "Semua notifikasi": nilai notifikasi Windows per aplikasi, catatan nilai asli, pengembalian, dan daftar sumber sistem yang tidak disentuh.
- `src/Notifications/NotifBannerMode.cs`: mode itu di sisi island: ganti mode, cek aplikasi baru, pemulihan saat start, dan status di Pengaturan.
- `src/Notifications/NotifPending.cs`: notifikasi yang belum bisa tampil: hitungan, satu ringkasan sesudahnya, dan bunyi sistem opsional.
- `src/Agents/LifeAgents.cs`: agen, phone listener, hub, hook, dan sesi.
- `src/Agents/LifeApprovals.cs`: detail approval, keputusan, dan ringkasan sesi.
- `src/Sources/LifeKulia.cs`: tugas Kulia, deadline, dan tautan.

Bluetooth dipecah menjadi:

- `src/System/Bluetooth.cs`: baterai perangkat dan hook Bluetooth di `Island`.
- `src/System/BluetoothScanner.cs`: model perangkat, watcher, pemindaian, pairing, dan koneksi.

Pengaturan dipecah menjadi:

- `src/Prefs/Prefs.cs`: aksi preferensi di `Island`, tema, flag, pilihan, dan pratinjau layout.
- `src/Prefs/PrefsWindow.cs`: state, konstruktor, layout, page builder, dan `PageHeader`.
- `src/Prefs/PrefsPages.cs`: isi halaman pengaturan per kategori.
- `src/Prefs/PrefsLayout.cs`: baris update, tab, `TabGrip`, urutan kartu, dan kontrol tampilan.
- `src/Prefs/PrefsThemePicker.cs`: pemilih kartu tema.
- `src/Prefs/PrefsCitySuggest.cs`: saran nama kota.

Terjemahan dipecah menjadi:

- `src/Lang/Lang.cs`: flag bahasa, pembangunan kamus, `T`, dan `F`.
- `src/Lang/LangCore.cs`: teks UI inti.
- `src/Lang/LangIntegrations.cs`: teks integrasi.
- `src/Lang/Lang20.cs`: teks fitur 2.0.
- `src/Lang/LangCardsAndPlacement.cs`: kartu ringkasan, letak, riwayat Bicara, dan prioritas notifikasi.
- `src/Lang/LangDockAndSettings.cs`: dock dan judul bagian pengaturan.
- `src/Lang/LangPictureAndReadability.cs`: editor gambar, keterbacaan, izin, dan rekaman.
- `src/Lang/LangCombo.cs`: combo ketikan.
- `src/Lang/LangWhatsNew.cs`: catatan rilis terbaru.

Sumber data dipecah menjadi:

- `src/Sources/Sources.cs`: model fetch, hasil sumber, dan `Source`.
- `src/Sources/SourceHoliday.cs`: sumber hari libur nasional.
- `src/Sources/SourceHub.cs`: sinkronisasi dan penggabungan sumber.
- `src/Sources/SourceIcsFeed.cs`: sumber feed iCalendar.
- `src/Sources/SourcesIsland.cs`: penggabungan sumber ke daftar UI `Island`.

Google Workspace dipecah menjadi:

- `src/Sources/GoogleWorkspace.cs`: helper HTTP dan klien Google Tasks.
- `src/Sources/GoogleTasksSource.cs`: adaptor sumber tugas Google Tasks.
- `src/Sources/GoogleDriveNotes.cs`: klien catatan Markdown di Google Drive.

Token visual dan painter dipecah menjadi:

- `src/Kit/Ink.cs`: `Tone` dan token desain `Ink`.
- `src/Kit/Springs.cs`: preset spring.
- `src/Kit/SkiaKit.cs`: renderer vektor, gradasi, blur, dan permukaan berbasis SkiaSharp (`SkiaSharp 4.158.0`).
- `src/Kit/Painter.cs`: helper teks, layout, dan delegasi gambar ke `SkiaKit`.

Sisanya adalah partial `Island` per fitur (`Dock*`, `Prefs*`, `Work*`, `Notes*`, dan seterusnya).

## Tes

```powershell
.\build.cmd
pwsh -NoProfile -ExecutionPolicy Bypass -File .\tests\run_e2e.ps1 -TestFile .\tests\smoke_test.ps1
pwsh -NoProfile -ExecutionPolicy Bypass -File .\tests\run_feature_checks.ps1
```

Untuk iterasi cepat, pilih tes tertentu dengan -CheckName (contoh: -CheckName 'Tools tab'). Runner membangun satu executable tes, lalu menjalankan setiap cek dalam proses STA dan direktori data terpisah. Executable dan mode tes tidak masuk ke installer.

Suite tier 1–4 dijalankan dengan `pwsh -NoProfile -ExecutionPolicy Bypass -File .\tests\run_e2e.ps1 -Tier 1` sampai `-Tier 4` (atau tanpa `-Tier` untuk semua). Beberapa suite membuka jendela dan berinteraksi dengan desktop, jadi jalankan di sesi desktop. Tier 1–4 mencakup 41 suite fitur (`tests/tier1_features/`), 22 suite batas (`tests/tier2_boundaries/`), 8 suite interaksi (`tests/tier3_interactions/`), dan 13 skenario (`tests/tier4_scenarios/`, `S01`–`S13`), dilengkapi suite adversarial (`tests/adversarial/`), skrip stress (`tests/stress/`), dan regression check terkompilasi di `tests/run_feature_checks.ps1`.

Lisensi [MIT](LICENSE). Dibuat oleh [R. Revaldo Vabiansyah](https://github.com/odlaver), dikelola oleh [movlution](https://github.com/movlution).
