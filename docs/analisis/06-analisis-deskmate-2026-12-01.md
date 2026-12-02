# Analisis menyeluruh Deskmate 2.26.0

> Tanggal: 1 Desember 2026. Objek: `D:\PROJECT\Other\Deskmate`, branch `develop`, commit `15d50fc` ("Keep panel list text steady as rows step in").
> Metode: baca kode `src/`, `docs/`, `tests/`, jalankan build, jalankan seluruh suite uji, ukur aplikasi yang berjalan dan build 2.26.0 dengan profil baru. Semua angka di bawah berasal dari eksekusi di mesin ini, bukan kutipan dokumen.
> Dokumen ini menggantikan analisis lama di folder yang sama. Berkas `00-brief.md` sampai `05-riset.md` masih membahas "Tepi" (144 berkas, .NET Framework 4.8, tanpa uji) dan tidak lagi menggambarkan kode saat ini.

---

## 1. Ringkasan eksekutif

**Deskmate adalah produk yang jauh lebih matang dari ukuran repo-nya, tetapi fondasi arsitekturnya menahan laju pengembangan.** Cakupan fiturnya luar biasa untuk aplikasi desktop tanpa tim: island, Dock pengganti taskbar, agen coding, dikte, memori aktivitas, konversi berkas, editor gambar, pet, dan integrasi Google. Kualitas eksekusi permukaan juga serius: build bersih tanpa peringatan, 712 pemeriksaan otomatis lulus, sistem desain dengan token dan uji kontras, serta dokumentasi pengguna yang panjang dan teliti.

Masalah utamanya bukan bug yang terlihat, melainkan **bentuk kode dan proses rilis**. Seluruh aplikasi hidup di dalam satu tipe `Island` yang dipecah ke 179 berkas partial, 70.023 baris, atau 54% dari seluruh kode. Tidak ada batas modul yang ditegakkan compiler, sehingga setiap berkas bisa menyentuh state, timer, dan field milik fitur lain. Di sisi rilis, versi 2.26.0 sudah dibangun dan didokumentasikan, tetapi belum diberi tag, belum di-push, dan `main` masih di 2.22.0.

Skor keseluruhan: **6,5 / 10**. Kekuatan produk 9, fondasi teknik 4.

| Dimensi | Skor | Alasan singkat |
|---|---|---|
| Cakupan fitur | 9 | 39 view island, 14 halaman Pengaturan, Dock, agen, dikte, memori, konversi, editor gambar |
| Arsitektur | 4 | `Island` 179 partial, 70 ribu baris, 224 field static, tanpa DI, tanpa batas modul |
| Kualitas kode | 6 | Build 0 peringatan, 0 TODO, tetapi 36 berkas > 800 baris dan 282 catch kosong |
| Pengujian | 8 | 712 pemeriksaan lulus, isolasi data baik, celah di Settings, Vault, dan Update |
| Keamanan | 7 | DPAPI, update HTTPS + SHA-256, hook lokal bertoken, tetapi exe tidak ditandatangani |
| Performa | 5 | Boot 1,9 sampai 4,0 detik, CPU diam 3,6 sampai 8,4% satu core, baseline 2.26 belum ada |
| Desain dan aksesibilitas | 8 | Token dipakai luas, uji kontras ketat, UIA tree dan pengumuman pembaca layar sudah ada |
| Dokumentasi | 6 | 54 berkas, 3.486 baris, tetapi beberapa angka dan satu perintah build sudah basi |
| Rilis dan operasi | 4 | 2.26.0 tanpa tag, `main` tertinggal 4 rilis, CI hanya jalan di `main` dan tag |

**Lima temuan teratas**

1. `Island` adalah god object: 179 berkas partial, 70.023 baris, 224 field static. Ini biaya struktural terbesar dan sumber utama risiko regresi.
2. Versi 2.26.0 belum dirilis: tag terbaru `v2.25.0`, `origin/develop` di 2.25.0, `origin/main` di 2.22.0, dan 10 commit lokal belum di-push. CI tidak pernah membangun 2.23.0 sampai 2.26.0 karena hanya dipicu `main` dan tag.
3. Berkas rilis tidak ditandatangani (`NotSigned` untuk exe, installer, dan hasil build hari ini), sementara updater mengandalkan HTTPS, SHA-256, dan kesinambungan tanda tangan yang hanya diperiksa bila build lama sudah ditandatangani.
4. Performa diam belum sesuai klaim: 3,6 sampai 8,4% satu core di profil baru 2.26.0, sedangkan `docs/performa.md` menyebut 0,2 sampai 1%. Dokumen itu sudah memberi catatan bahwa angkanya historis, tetapi belum ada baseline pengganti.
5. Riwayat crash render: 53 `ArgumentNullException` dari `List.InsertRange` di `Island.Render` pada 29 November, 4 pada 24 November, nol sejak build .NET 10 (30 November sampai 1 Desember). Belum ada uji regresi yang mengunci "satu frame tanpa exception".

---

## 2. Metode dan batas

Yang dijalankan:

- `build.cmd` ke folder staging, plus `dotnet build` bawaan, untuk memastikan kompilasi bersih.
- `tests/run_e2e.ps1` tier 1 sampai 4 terhadap `bin\Release\net10.0-windows10.0.19041.0\Deskmate.dll`.
- Empat suite adversarial dan lima skrip stress dengan `DESKMATE_DIR` terisolasi dan `DESKMATE_DOCK_DRY=1`.
- `tests/run_feature_checks.ps1` (24 check terkompilasi).
- `tests/smoke_test.ps1`.
- Pengukuran proses: aplikasi nyata PID 52332 (versi 2.25.0, profil pengguna) dan build 2.26.0 dari `release\Deskmate.exe` dengan profil baru terisolasi (Dock mati, pet mati), lalu dihentikan.
- Pembacaan log pengguna `%APPDATA%\Deskmate\deskmate.log` (7.160 baris) dan `settings.ini`.
- Inventaris statis: regex dan hitungan baris atas 330 berkas `src/`.

Batas yang perlu diketahui:

- Aplikasi yang berjalan saat analisis adalah **2.25.0** (root `Deskmate.exe` bertanggal 30 November, versi 2.25.0), bukan 2.26.0. Pengukuran 2.26.0 memakai profil baru tanpa Dock dan pet, jadi bukan perbandingan apel ke apel.
- Angka CPU diukur dengan `TotalProcessorTime` per jendela 5 atau 10 detik, dibagi jumlah detik. Task Manager akan menampilkan angka lebih kecil karena membagi ke seluruh core.
- Repo lokal terakhir di-fetch 29 November 2026. Status remote bisa sudah berubah.
- Tidak ada pengujian manual UI menyeluruh. Semua klaim perilaku berasal dari kode dan suite otomatis.

---

## 3. Fakta terverifikasi

### 3.1 Ukuran dan bentuk kode

| Aspek | Angka |
|---|---|
| Berkas C# di `src/` | 330 |
| Baris C# | 128.949 |
| Berkas yang memuat `partial class Island` | 179 |
| Baris di berkas-berkas itu | 70.023 (54,3%) |
| Berkas dengan `partial class` apa pun | 222 |
| Berkas > 800 baris | 36 |
| Berkas terbesar | `SkiaKit.cs` 2.663, `PrefsWindow.cs` 2.373, `DockStart.cs` 2.056, `IngatStore.cs` 1.438, `Pet.cs` 1.403 |
| `catch` | 872 |
| `catch` kosong | 282 (32,3%) |
| `DllImport` | 429 |
| Field static | 224 |
| `Lang.T` / `Lang.F` | 3.069 / 378 |
| Entri kamus Inggris | 2.949 |
| Kunci terverifikasi oleh `lang_en_check` | 2.338 |
| `Log.Write` | 463 |
| `new Thread` | 48 |
| `Process.Start` | 51 (27 dengan `UseShellExecute`) |
| Akses `Registry` | 31 |
| TODO/FIXME/HACK | 0 |

Sebaran 179 berkas `Island` per folder: Island 35, Dock 27, System 16, Pet 14, Prefs 14, Agents 11, Work 9, App 9, Suruh 8, Combo 6, Media 6, Notifications 6, sisanya tersebar.

### 3.2 Build dan artefak

| Aspek | Hasil |
|---|---|
| `build.cmd` | 0 warning, 0 error, sekitar 9 detik |
| Exe single-file | 219.829.935 byte (219,8 MB) |
| DLL build | 7.119.360 byte |
| Installer | 62.222.454 byte |
| Tanda tangan Authenticode | `NotSigned` pada exe root, exe 2.26.0, dan installer |
| Artefak rilis lokal | `release\Deskmate.exe`, `release\Deskmate-Setup.exe`, `release\SHA256SUMS.txt`, dibuat 1 Desember 09.04 |

### 3.3 Pengujian

| Kelompok | Suite | Tes | Durasi | Hasil |
|---|---|---|---|---|
| Tier 1 fitur | 41 | 334 | 131,8 s | 334 lulus |
| Tier 2 batas | 22 | 113 | 40,0 s | 113 lulus |
| Tier 3 interaksi | 8 | 36 | 17,4 s | 36 lulus |
| Tier 4 skenario | 13 | 23 | 45,6 s | 23 lulus |
| Adversarial | 4 | 46 | sekitar 60 s | 46 lulus |
| Stress | 5 | 117 | sekitar 2 menit | 117 lulus |
| Feature check terkompilasi | 24 | 24 | sekitar 8,5 menit | 24 lulus |
| Smoke | 1 | 19 | sekitar 10 s | 19 lulus |
| **Total** | **118** | **712** | | **712 lulus, 0 gagal** |

### 3.4 Runtime

| Aspek | 2.25.0 (profil nyata, Dock + pet) | 2.26.0 (profil baru, Dock + pet mati) |
|---|---|---|
| Boot | 3.250 sampai 4.003 ms, `dock+2.882` sampai `dock+3.347` | 1.861 ms, `dock+1.118` |
| CPU diam, satu core | 2,9 sampai 15,2%, rata-rata sekitar 7% | 1,9 sampai 17,2%, rata-rata 3,6% lalu 8,4% |
| Working set | 33,6 sampai 101,5 MB | 47,4 sampai 55,3 MB |
| Private / commit | 116 sampai 170 MB terukur (log aplikasi mencatat 108 sampai 220 MB) | 98 sampai 107 MB |
| Thread | 56 sampai 62 | 58 |
| Handle | 1.433 sampai 1.485 | 1.236 |

Catatan: lonjakan CPU 15 sampai 17% berulang tanpa entri log, jadi bukan sumber jaringan. Trim memori dan GC ikut terukur. Aplikasi mencatat sendiri "memory 98 MB private, trim scheduled" saat boot 2.26.0.

### 3.5 Log pengguna

- 7.160 baris, berkas 512 KB, rotasi satu berkas lama (`deskmate.log.1`), baris berulang diringkas per menit.
- 57 exception render, semuanya `ArgumentNullException` dari `List.InsertRange` di `Island.Render`: 4 pada 24 November, 53 pada 29 November, nol pada 30 November dan 1 Desember.
- 39 baris `Object reference not set to an instance of an object`.
- 4 `Failed to load Google Tasks`, 4 `A generic error occurred in GDI+`, 3 `WinRT Error 0x80070015`.
- `source google: ok 0/252` berulang berkala, artinya 252 event terbaca dan 0 dipakai. Perlu dipastikan ini filter yang disengaja, bukan kegagalan senyap.

---

## 4. Arsitektur

### 4.1 Satu tipe untuk seluruh aplikasi

Pola yang dipakai konsisten: `Island` adalah `Form` utama, dan setiap fitur menambahkan `partial class Island` di berkasnya sendiri. Hasilnya 179 berkas dan 70.023 baris. `DockWindow`, `PrefsWindow`, `WorkWindow`, dan `RedactWindow` mengikuti pola yang sama dengan skala lebih kecil.

Yang didapat: lokalitas. Fitur Dock bisa dibaca di folder `Dock/`, fitur pet di `Pet/`, tanpa lapisan abstraksi yang harus dilalui. Untuk aplikasi owner-drawn yang berbagi satu canvas, ini pragmatis dan konsisten.

Yang dibayar:

- **Tidak ada batas modul.** Semua partial berbagi field, properti, timer, dan method private. Tidak ada cara mekanis mencegah `Pet.cs` memanggil `ResetFrost()` atau mengubah `tabs`.
- **State global.** 224 deklarasi field static, plus `Ink` dan `KitInk` sebagai singleton implisit. Urutan inisialisasi dan thread menjadi tanggung jawab manusia.
- **Uji lewat refleksi.** Karena tidak ada seam, suite memanggil method private dengan `BindingFlags` dan `Invoke`. 104 berkas PowerShell, 22.342 baris, sebagian besar bekerja dengan cara ini. Uji menjadi rapuh terhadap rename dan tidak bisa memakai fake.
- **Konflik merge.** Dua orang yang menyentuh fitur berbeda tetap bisa bertabrakan di berkas yang sama bila menyentuh `Island.cs`, `Life.cs`, atau `Views.cs`.
- **Waktu kompilasi dan intellisense.** Satu tipe 70 ribu baris membebani IDE, walau `dotnet build` masih sekitar 9 detik.

Ini bukan alasan untuk menulis ulang. Ini alasan untuk menetapkan **batas yang bisa ditegakkan**: memindahkan state per fitur ke objek kecil (misalnya `DockState`, `PetState`, `AgentState`) yang dimiliki `Island`, lalu membatasi partial baru untuk hal yang benar-benar menyentuh permukaan island.

### 4.2 Lapisan rendering

Lapisan `Kit` sudah menjadi seam yang sehat: `Ink` (token warna dan tipografi), `KitInk` (token UI kit), `Painter` (helper GDI+), `SkiaKit` (jalur SkiaSharp), dan `KitWindow`/`KitButton`/`KitRow` sebagai kontrol. Bukti pemakaian: 1.512 referensi `KitInk`, 769 panggilan helper `Painter`, 323 referensi `SkiaKit`, 105 panggilan GDI+ langsung.

Sisa pekerjaan: `SkiaKit.cs` 2.663 baris adalah berkas terbesar dan mencampur beberapa tanggung jawab (bentuk, teks, ikon, efek). Memecahnya per kategori (shape, text, effect, icon) akan menurunkan biaya navigasi tanpa mengubah API.

### 4.3 Model threading

48 `new Thread`, 83 referensi `ThreadPool`, 106 `BeginInvoke`, dan satu `Timer` kustom berbasis window message. Log boot memperlihatkan fase `entry`, `form`, `ink`, `onload`, `dock`, `shelf`, `kick` yang dijalankan berurutan di UI thread, dengan pekerjaan jaringan di belakang.

Risikonya bukan deadlock yang terlihat (aplikasi berjalan berhari-hari), melainkan **state yang disentuh dari beberapa thread tanpa kontrak tertulis**. `Settings` sudah memakai lock dan swap atomik, `Log` memakai lock, tetapi field island lainnya tidak. Setiap penambahan fitur harus tahu aturan mainnya secara lisan. Rekomendasi: dokumentasikan aturan "UI thread memiliki semua field island kecuali yang ditandai", lalu tambahkan assert debug di properti yang sering dipakai lintas thread.

---

## 5. Kualitas kode

### 5.1 Yang baik

- **Build bersih**: 0 warning, 0 error, tanpa `#pragma warning disable` massal.
- **Tanpa utang yang ditandai**: 0 TODO/FIXME/HACK. Kebersihan disiplin ini jarang.
- **Komentar menjelaskan alasan**, bukan mengulang kode. Contoh: `// Compressed assemblies are unpacked into private memory at start (~60 MB more RAM)` di `build.cmd`.
- **Penamaan konsisten** dan bahasa kode Inggris, bahasa UI Indonesia, sesuai aturan repo.
- **Tidak ada em dash di string UI**. Sembilan kemunculan di `src/` semuanya di komentar, prompt AI, atau regex pemisah.

### 5.2 Yang perlu diperbaiki

**Catch kosong 282 dari 872 (32%).** Terkonsentrasi di kode perangkat dan jaringan: `PetHost` 18 dari 26, `BluetoothScanner` 15 dari 29, `IngatText` 13 dari 28, `ComboAudioBackend` 13 dari 17, `PetLink` 12 dari 20. Untuk operasi "coba saja, kalau gagal lewati" ini wajar, tetapi tanpa log sama sekali, kegagalan perangkat menjadi tidak bisa didiagnosis. Usul: ganti dengan `catch (Exception ex) { Log.Write("...: " + ex.Message); }` untuk jalur yang punya konsekuensi pengguna, dan pertahankan catch kosong hanya untuk pembersihan.

**P/Invoke terduplikasi.** 429 deklarasi, dengan entry point yang sama diulang: `CloseHandle` 9 kali, `OpenProcess` 7, `PostMessage` 7, `IsWindowVisible` 7, `IsWindow` 7, `GetForegroundWindow` 6, `QueryFullProcessImageName` 6. Tidak ada `SafeHandle`. Risiko: satu deklarasi salah tanda tangan, atau handle bocor pada jalur error. Usul: satu kelas `Native` berisi deklarasi kanonik, lalu hapus duplikat bertahap.

**Nullability tidak diaktifkan.** Proyek tidak memakai `<Nullable>enable</Nullable>`, dan log pengguna memuat 39 `NullReferenceException`. Mengaktifkan nullable per folder (mulai `Kit/`, `App/`, `Sources/`) akan menangkap banyak kasus saat kompilasi.

**Berkas besar.** 36 berkas di atas 800 baris. Selain `SkiaKit.cs`, `PrefsWindow.cs` 2.373 dan `DockStart.cs` 2.056 adalah kandidat pemecahan paling bernilai.

**Kegagalan render yang pernah terjadi.** 53 exception `Island.Render` pada 29 November menunjukkan satu frame bisa melempar dan, bila tidak ditangkap pemanggil, mematikan render. Saat ini nol sejak build .NET 10, tetapi tidak ada uji yang menjamin `Render` tidak melempar untuk kombinasi view dan data kosong. Tambahkan uji yang memanggil `Render` untuk setiap nilai `View` dengan data minimal dan memastikan tidak ada exception.

---

## 6. Keamanan dan privasi

### 6.1 Kekuatan

- **Rahasia terenkripsi DPAPI** untuk kunci AI (`groq.key`, `ai-<id>.key`), sesi Kulia, Google Calendar, Notion, Todoist, umpan ICS, dan kunci pasangan HP. `Vault` menulis lewat `AtomicFile`.
- **Update bertingkat**: hanya HTTPS, digest SHA-256, batas 1 GB, kesinambungan signer bila build lama ditandatangani, swap atomik dengan pemulihan bila gagal, dan pembersihan sisa.
- **Hook agen lokal**: server hanya `127.0.0.1`, port eksklusif per instalasi, token acak 48 karakter, request dari browser ditolak, token diperiksa sebelum isi dibaca, batas koneksi serentak, timeout 10 detik.
- **Kartu izin agen** menampilkan perintah utuh, tombol izinkan terkunci sampai isi panjang digulir, dan aksi berisiko tidak bisa "selalu".
- **Pasangan HP**: PBKDF2-SHA256 60.000 putaran, AES-256, HMAC-SHA256 dengan nonce dan waktu, tolak replay. Berkas dari HP ditandai sebagai unduhan.
- **Ekspor pengaturan memakai allowlist** (`Portable`), jadi token dan port tidak ikut. Reset mempertahankan `agent.token`, `phone`, `kulia.key`.
- **Privasi layar**: `capture.show` default mati, island tidak ikut screenshot.

### 6.2 Celah dan inkonsistensi

| Temuan | Bukti | Dampak |
|---|---|---|
| Exe dan installer tidak ditandatangani | `Get-AuthenticodeSignature` = `NotSigned` pada exe root, exe 2.26.0, installer | SmartScreen memperingatkan; tidak ada atribusi penerbit; kesinambungan signer tidak melindungi build tak bertanda |
| `agent.token` plaintext di `settings.ini` | `SettingsIO.KeepOnReset`, `settings.Get("agent.token")` | Token hook lokal bisa dibaca proses lain milik pengguna yang sama. Model ancaman dokumen mengakui hal ini, tetapi AI key memakai DPAPI sementara token hook tidak |
| `kulia.url` dan `kulia.key` plaintext | `Life.cs:80`, `KeepOnReset` | Bila memakai server Kulia kustom, kunci server tersimpan tanpa enkripsi |
| Kunci publik Supabase tertanam | `src/Sources/Kulia.cs:44` (`sb_publishable_...`) | Wajar untuk kunci publishable, tetapi perlu dipastikan RLS membatasi data |
| Tema paket tanpa lantai kontras | `Ink.SetPack` menerapkan warna apa adanya; uji adversarial mencatat aksen `#101010` di latar gelap = 1,08:1 | Paket tema buatan pengguna bisa membuat aksen, progress bar, atau focus ring tak terlihat (WCAG 1.4.11 butuh 3:1) |
| `AtomicFile` tanpa fsync dan tanpa cadangan | `WriteAllBytes` lalu `File.Replace(tmp, path, null)` | Mati listrik tepat setelah replace bisa menyisakan `settings.ini` kosong; tidak ada salinan `.bak` |
| Aplikasi menulis registry HKCU | Autostart (`Run`), `Personalize`, `NotifyIconSettings`, `PushNotifications` | Perubahan pada setelan notifikasi per aplikasi. Uninstall mengembalikan, dan ada uji untuk itu, tetapi tetap perlu transparansi |
| Parsing `Taskband` tidak terdokumentasi | `DockApps.cs:499`, `539` | Sinkronisasi pin bergantung format internal Explorer; bisa berubah pada Windows baru. Fallback ada, tetapi perlu uji pada build Windows mendatang |

Catatan: dokumen `docs/privasi-keamanan.md` sudah sangat spesifik dan jujur, termasuk menyebut bahwa program lain milik pengguna yang sama tetap bisa mengubah konfigurasi agen. Yang perlu diselaraskan hanyalah penyimpanan token hook dan kunci Kulia kustom.

---

## 7. Performa

### 7.1 Ukuran distribusi

Build 2.26.0 menghasilkan exe 219,8 MB, naik dari 91,3 MB (2.25.0) dan 1,7 MB (Tepi .NET Framework). Penyebabnya self-contained .NET 10 plus SkiaSharp, dengan kompresi sengaja dimatikan agar assembly di-map dari berkas, bukan di-unpack ke memori. Installer 62,2 MB karena dikompresi.

Konsekuensinya nyata dan sudah diakui di catatan rilis: pembaruan sekali klik dari 2.25.0 ke 2.26.0 tidak bisa, pengguna harus mengunduh installer. Setelah itu pembaruan kembali normal. Ini keputusan yang wajar, tetapi menaikkan biaya unduh, waktu build, dan ruang disk.

### 7.2 Waktu boot

| Profil | Total | Bagian Dock |
|---|---|---|
| 2.25.0, profil nyata | 3.250 sampai 4.003 ms | 2.882 sampai 3.347 ms (81 sampai 89%) |
| 2.26.0, profil baru | 1.861 ms | 1.118 ms (60%) |

Dock mendominasi boot bahkan saat Dock dimatikan (`dock=0`), yang menunjukkan inisialisasi atau pemanasan Dock berjalan tanpa syarat. Memindahkan fase itu ke belakang (`onload` atau saat Dock pertama dibuka) bisa memangkas sekitar 1 detik dari setiap start.

### 7.3 CPU dan memori saat diam

2.26.0 profil baru, Dock dan pet mati: 1,9 sampai 17,2% satu core, rata-rata 3,6% pada 30 detik pertama dan 8,4% setelah pemanasan. 2.25.0 dengan Dock dan pet: 2,9 sampai 15,2%, rata-rata sekitar 7%.

`docs/performa.md` menyebut 0,2 sampai 1% untuk island diam dan sekitar 22 MB memori, dengan catatan tanggal 18 November bahwa angka itu benchmark historis build 2.1 sampai 2.5 dan belum diulang. Jadi dokumen tidak berbohong, tetapi **belum ada baseline untuk 2.26.0**, sementara catatan rilis 2.26.0 mengklaim "CPU dan memori saat tidak dipakai turun" tanpa angka.

Yang perlu dilakukan: jalankan ulang protokol di `docs/performa.md` (4 detik tenang, 8 detik hitung, per tampilan) pada 2.26.0 dengan profil bersih, lalu ganti tabelnya. Bila hasilnya 3 sampai 8%, klaim "turun" perlu disertai konteks, misalnya "turun dibanding 2.25.0 pada konfigurasi yang sama", bukan dibanding 2.4.

### 7.4 Memori

Private/commit 98 sampai 107 MB pada 2.26.0 profil baru, 116 sampai 170 MB terukur pada 2.25.0 profil nyata (log aplikasi mencatat 108 sampai 220 MB). Working set 47 sampai 55 MB dan 33 sampai 101 MB. Aplikasi punya penjaga bocor sendiri: ambang 90 MB, pertumbuhan 60 MB, trim saat diam 3 detik, cooldown 300 detik. Mekanisme ini bekerja (working set turun 50 MB dalam 60 detik saat diukur), tetapi trim itu sendiri muncul sebagai lonjakan CPU.

Angka "22 MB" di dokumen lama kemungkinan working set build 2.4 tanpa SkiaSharp. Dengan .NET 10 dan SkiaSharp, 47 sampai 55 MB working set adalah angka yang wajar, tetapi dokumen perlu diperbarui agar tidak menyesatkan.

---

## 8. UI, aksesibilitas, dan design system

### 8.1 Kepatuhan token

| Token | Pemakaian |
|---|---|
| `KitInk.*` | 1.512 |
| `Ink.Sp*` | 73 |
| Radius (`Ink.Radius*`) | 88 |
| Tipografi (`Ink.Hero` dan kawan-kawan) | 90 |
| `InkEdge` (garis tinta Tactile) | 91 |
| `HardShadow` (bayangan offset Tactile) | 17 |
| `Anim.Reduced` | 205 |
| `AccessibleName` | 113 |
| `OnGlass` | 8 |

`Color.FromArgb` masih 235 kali, tetapi terkonsentrasi di tempat yang benar: `Ink.cs` 66, `SkiaKit.cs` 39, `RedactWindowModel.cs` 28, `RedactWindow.cs` 13. Hex literal 67: 51 di `Ink.cs` sebagai definisi token, 14 di `PrefsWindow.cs` untuk daftar warna latar dan teks pilihan pengguna, 2 di `GoogleCal.cs` untuk warna event. Ini jauh lebih disiplin daripada analisis lama yang menemukan 417 ukuran font ad-hoc.

### 8.2 Kontras

Suite mengunci lantai kontras secara numerik: teks 7,0:1, sub 4,5:1, faint 3,0:1, aksen 3,5:1, onAccent 4,5:1. Tujuh preset diuji di mode terang dan gelap, ditambah kustom, high contrast, dan kaca di atas wallpaper putih atau hitam. Contoh hasil adversarial: semua preset terang 4,71 sampai 5,22:1, gelap 7,38 sampai 10,54:1.

Celah yang tersisa: aksen dari paket tema tidak melewati lantai kontras. Uji adversarial mencatat `#101010` di latar `#1B1724` hanya 1,08:1. Aksen album sudah dijaga (`CoverAccent` menaikkan sampai 3:1), preset sudah dikalibrasi, tetapi `Ink.SetPack` menerapkan nilai mentah. Tambahkan normalisasi kontras di `SetPack` atau tolak paket yang gagal ambang.

### 8.3 Aksesibilitas

Kemajuan besar dibanding analisis lama yang menyebut island "praktis tak punya UIA tree". Sekarang `IslandAccessible` mengekspos setiap hit region sebagai child, dengan nama dari label keyboard dan aksi default berupa klik. Pengumuman pembaca layar dibatasi setelan `a11y.announce` dan deteksi pembaca layar aktif. Fokus keyboard punya nama pada 113 tempat.

Yang belum: belum ada uji otomatis yang memeriksa urutan fokus dan nama yang diucapkan untuk setiap view, dan `AccessibleName` belum tentu ada di semua kontrol kustom. Ini kandidat uji berikutnya, bukan perbaikan mendesak.

---

## 9. Internasionalisasi dan dokumentasi

### 9.1 i18n

- 18 berkas `Lang*.cs`, 2.949 entri, semua nilai tidak kosong.
- `lang_en_check` memverifikasi 2.338 kunci unik yang dipakai di `src/` dan array nama (`HomeNames`, `PageNames`, `PlaceNames`, `ChipNames`, `PrayTimes.Names`).
- Beberapa istilah identik antar bahasa diizinkan eksplisit (Timer, Model, Offline, dan seterusnya).
- 2.949 entri untuk 2.338 kunci berarti sekitar 600 entri tidak lagi dipakai, atau dipakai lewat jalur yang tidak terdeteksi (misalnya `WhatsNew`). Layak dibersihkan, tetapi bukan risiko.

### 9.2 Dokumentasi

54 berkas Markdown, 3.486 baris, ditambah README, DESIGN.md, TEST_INFRA.md, dan THIRD_PARTY_NOTICES. Isinya di atas rata-rata: `docs/privasi-keamanan.md` menyebut model ancaman, `docs/performa.md` menyebut keterbatasan angkanya, dan setiap rilis punya catatan sendiri.

Basi yang ditemukan:

| Klaim | Lokasi | Kenyataan |
|---|---|---|
| "13 halaman" | `docs/pengaturan.md:9` | 14 halaman (`PrefsWindow.Sections`: about + 14) |
| Tabel kelompok tanpa halaman Ingatan | `docs/pengaturan.md:13-17` | Ada halaman `ingat` di kelompok 3 |
| "39 suite fitur" | `README.md:260` | 41 suite |
| "23 regression check" | `README.md:260` | 24 check |
| "Tier 2 >= 130 tes" | `TEST_INFRA.md:307` | 113 tes dalam 22 suite |
| "Semua assertion berjalan terhadap executable hasil build.cmd" | `TEST_INFRA.md:21` | Suite berbasis refleksi butuh DLL; single-file exe gagal `Assembly.LoadFrom` dengan "Bad IL format" |
| Perintah staging memakai `-BinaryPath ...Deskmate.exe` | `TEST_INFRA.md:338-358` | Gagal untuk suite refleksi; harus DLL `bin\Release\net10.0-windows10.0.19041.0\Deskmate.dll` |
| "22 MB" memori | `docs/performa.md` | Sudah diberi catatan historis, tetapi belum ada angka 2.26.0 |

Selain itu, 31 kunci string bertitik yang muncul di kode Pengaturan tidak disebut di `docs/pengaturan.md` (di luar tiga nama berkas sistem seperti `explorer.exe` dan `user32.dll`). Sebagian besar state internal (`dictate.day`, `dockbar.height`, `focus.sessions_today`), tetapi beberapa preferensi pengguna juga tidak terdokumentasi: `sound.drink`, `sound.eyes`, `sound.pray`, `sound.stretch`, `pet.nag`, `dockbar.revealdelay`, `style.preset`, `look.pattern`.

---

## 10. Pengujian dan CI

### 10.1 Kekuatan

- **Breadth**: 118 suite, 712 pemeriksaan, semuanya lulus pada mesin ini.
- **Isolasi**: setiap suite berjalan di proses PowerShell baru dengan `DESKMATE_DIR` terpisah dan `DESKMATE_DOCK_DRY=1`, jadi tidak menyentuh data pengguna.
- **Uji yang mengukur, bukan sekadar memanggil**: kontras dihitung, piksel dirender, waktu boot dicatat, 1.014 aplikasi Start diuji dengan rata-rata 1,39 ms.
- **Uji keamanan nyata**: token hook, batas koneksi, replay HP, path traversal pada konversi, dan pemulihan notifikasi saat uninstall.
- **Feature check terkompilasi** memaksa setiap check membangun ulang proyek dan gagal bila ada warning compiler.

### 10.2 Celah

1. **Infrastruktur inti tidak diuji langsung.** Tidak ada suite untuk `Settings` (load rusak, save atomik, merge), `Vault` (DPAPI gagal, berkas hilang), `AtomicFile`, atau `Update` (unduh, verifikasi, swap, rollback). `update_release_check` hanya menguji resolusi rilis. Ini jalur paling berisiko karena menyentuh data dan kode yang berjalan.
2. **Render tanpa jaminan.** Tidak ada uji "setiap `View` dirender tanpa exception", padahal riwayat menunjukkan 57 exception di `Render`.
3. **Kebocoran diagnostik ke output uji.** Tier 1 mencetak `8,15 / 5,14 / 3,36 / 3,9` di tengah `test_f05_palette_floor` dan `True` di `test_f27_dock_app_menu`. Tidak menggagalkan uji, tetapi menandakan `Write-Output` debug yang tertinggal.
4. **Ketergantungan desktop.** Beberapa suite membuka jendela dan membaca perangkat nyata (Wi-Fi, Bluetooth). Ini wajar untuk aplikasi desktop, tetapi membuat CI rapuh pada runner tanpa perangkat tersebut.

### 10.3 CI dan rilis

Workflow `.github/workflows/build.yml`:

- Dipicu `push` ke `main`, tag `v*`, `pull_request` ke `main`, dan manual.
- Langkah: build, smoke, 24 feature check, 4 suite adversarial, 5 stress, seluruh tier 1-4, pasang Inno Setup, buat installer, cetak SHA-256, unggah artefak.
- Timeout 35 menit. Total langkah di mesin ini sekitar 15 sampai 18 menit, jadi masih ada ruang, tetapi tidak banyak.

Masalah proses:

- **Tidak ada trigger untuk `develop`.** Seluruh pekerjaan harian ada di `develop`, dan CI tidak berjalan sampai ada PR ke `main` atau tag. Regresi baru terdeteksi di akhir.
- **Tidak ada langkah membuat GitHub Release.** Tag hanya menghasilkan artefak CI. Publikasi rilis dilakukan manual.
- **Status rilis di checkout ini**: `origin/main` = 2.22.0, `origin/develop` = 2.25.0, lokal `develop` = 2.26.0 dengan 10 commit belum di-push. Tag terbaru `v2.25.0`; `v2.26.0` belum ada. Artifak 2.26.0 sudah dibangun di `release/` (09.04 hari ini) tetapi belum dipublikasikan.
- **Exe root basi**: `Deskmate.exe` di root adalah 2.25.0, sedangkan sumber 2.26.0. `build-installer.cmd` tanpa argumen membangun ulang, tetapi bila diberi argumen exe root, installer akan mengemas versi lama. Ini jebakan yang mudah terpicu.

---

## 11. Temuan berprioritas

### P1, perlu segera

| # | Temuan | Bukti | Dampak | Usul |
|---|---|---|---|---|
| 1 | `Island` god object | 179 berkas partial, 70.023 baris, 224 field static | Setiap perubahan berisiko menyentuh fitur lain; uji harus lewat refleksi | Pindahkan state per fitur ke objek kecil; batasi partial baru; mulai dari Dock dan Pet |
| 2 | 2.26.0 belum dirilis dan `main` tertinggal 4 rilis | `origin/main` 2.22.0, `origin/develop` 2.25.0, tanpa tag `v2.26.0`, 10 commit lokal | Pengguna tidak menerima perbaikan; CI tidak pernah membangun 2.23 sampai 2.26 | Push `develop`, buka PR ke `main`, tag `v2.26.0`, publikasikan |
| 3 | CI tidak memantau `develop` | `build.yml` hanya `main`, `v*`, PR ke `main` | Regresi terdeteksi terlambat | Tambahkan `develop` ke trigger push, minimal build + smoke + tier 1 |
| 4 | Exe dan installer tidak ditandatangani | `NotSigned` pada ketiga artefak | SmartScreen, kepercayaan pengguna, update tidak punya atribusi penerbit | Beli sertifikat code signing atau pakai Azure Trusted Signing; tandatangani exe dan installer di CI |
| 5 | Crash render historis tanpa uji regresi | 57 exception `Island.Render`, nol sejak .NET 10 | Bisa kembali tanpa terdeteksi | Uji render setiap `View` dengan data minimal, gagal bila ada exception |
| 6 | Infrastruktur inti tanpa uji | Tidak ada suite Settings, Vault, AtomicFile, Update | Kerusakan data atau update gagal tidak tertangkap | Tambah suite untuk load rusak, save atomik, DPAPI gagal, swap update |
| 7 | Performa diam belum punya baseline 2.26.0 | 3,6 sampai 8,4% CPU, klaim rilis "turun" tanpa angka | Klaim tidak bisa diverifikasi; risiko regresi performa | Jalankan ulang protokol `docs/performa.md`, ganti tabel, tambahkan ke CI malam |
| 8 | Token hook plaintext | `agent.token` di `settings.ini`, bukan DPAPI | Proses lokal lain bisa memakai hook | Simpan lewat `Vault`, atau jelaskan eksplisit di dokumen privasi |

### P2, penting

| # | Temuan | Bukti | Usul |
|---|---|---|---|
| 9 | Catch kosong 32% | 282 dari 872, terkonsentrasi di Pet dan Bluetooth | Log satu baris untuk jalur yang punya konsekuensi pengguna |
| 10 | P/Invoke terduplikasi | `CloseHandle` 9, `OpenProcess` 7, `PostMessage` 7 | Satu kelas `Native` kanonik, hapus duplikat bertahap |
| 11 | Dokumen Pengaturan basi | 13 vs 14 halaman, halaman Ingatan tidak ada di tabel | Perbarui tabel dan jumlah |
| 12 | Angka uji di README basi | 39 vs 41 suite, 23 vs 24 check | Perbarui atau hasilkan otomatis |
| 13 | Perintah staging di TEST_INFRA salah | Menyarankan `-BinaryPath ...Deskmate.exe` | Ganti dengan DLL dan jelaskan batas single-file |
| 14 | Aksen paket tema tanpa lantai kontras | `#101010` di latar gelap = 1,08:1 | Normalisasi atau tolak di `Ink.SetPack` |
| 15 | `AtomicFile` tanpa fsync dan cadangan | `WriteAllBytes` + `File.Replace` | `FileStream.Flush(true)` dan simpan `.bak` |
| 16 | Startup didominasi Dock | `dock+1.118` saat Dock mati, `dock+2.882` saat nyala | Tunda inisialisasi Dock sampai dibutuhkan |
| 17 | Berkas > 800 baris | 36 berkas, `SkiaKit.cs` 2.663 | Pecah `SkiaKit` per kategori dan `PrefsWindow` per halaman |
| 18 | Nullability mati | 39 NRE di log | Aktifkan per folder, mulai `Kit/` dan `App/` |
| 19 | Exe root basi | Root 2.25.0, sumber 2.26.0 | Hapus exe root dari kebiasaan build, atau cetak peringatan versi di `build-installer.cmd` |
| 20 | Debug print tertinggal di uji | `8,15 / ...` di f05, `True` di f27 | Hapus `Write-Output` debug |

### P3, kebersihan

- 600 entri kamus Inggris yang mungkin tidak terpakai.
- 31 kunci Pengaturan tidak terdokumentasi, beberapa di antaranya preferensi pengguna.
- `source google: ok 0/252` berulang, pastikan filter disengaja.
- Rotasi log hanya satu berkas 512 KB, cukup, tetapi tanpa stempel versi di setiap baris sehingga sulit menghubungkan error ke build.
- `docs/README.md` menautkan `analisis/analisis-uiux-fungsi.md` dan `analisis/uiux-improvements-2026-11-16.md` yang tidak ada di folder.
- Tidak ada `CONTRIBUTING.md` atau `SECURITY.md`, padahal proyek menerima PR dan menangani token.

---

## 12. Rekomendasi berurutan

**Minggu ini**

1. Push `develop`, buka PR ke `main`, tag `v2.26.0`, publikasikan rilis beserta SHA-256.
2. Tambahkan trigger `develop` ke CI (build, smoke, tier 1).
3. Perbaiki `TEST_INFRA.md` dan angka di README serta `docs/pengaturan.md`.

**30 hari**

4. Tulis suite untuk `Settings`, `Vault`, `AtomicFile`, dan `Update`.
5. Tambah uji render semua `View` tanpa exception.
6. Ukur ulang performa 2.26.0 dengan protokol resmi, perbarui `docs/performa.md`, dan lampirkan angka di catatan rilis.
7. Terapkan lantai kontras di `Ink.SetPack` dan simpan `agent.token` lewat `Vault`.

**60 sampai 90 hari**

8. Mulai pemecahan `Island`: ekstrak `DockState`, `PetState`, `AgentState`, `MediaState` sebagai objek yang dimiliki island, tanpa mengubah perilaku.
9. Satukan P/Invoke ke satu kelas `Native`.
10. Aktifkan nullable per folder dan bersihkan catch kosong pada jalur berisiko.
11. Tandatangani exe dan installer di CI.
12. Tunda inisialisasi Dock untuk memangkas sekitar 1 detik dari boot.

---

## 13. Lampiran: cara memverifikasi ulang

```powershell
# Build bersih ke staging, tanpa menimpa exe repo
cmd /c ".\build.cmd $env:TEMP\DeskmateAnalysis\Deskmate.exe"

# Suite refleksi butuh DLL, bukan exe single-file
pwsh -NoProfile -ExecutionPolicy Bypass -File .\tests\run_e2e.ps1 -Tier 1 `
  -BinaryPath .\bin\Release\net10.0-windows10.0.19041.0\Deskmate.dll

# Tier lain dan adversarial
pwsh -NoProfile -ExecutionPolicy Bypass -File .\tests\run_e2e.ps1 -Tier 2 -BinaryPath .\bin\Release\net10.0-windows10.0.19041.0\Deskmate.dll
pwsh -NoProfile -ExecutionPolicy Bypass -File .\tests\run_e2e.ps1 -Tier 3 -BinaryPath .\bin\Release\net10.0-windows10.0.19041.0\Deskmate.dll
pwsh -NoProfile -ExecutionPolicy Bypass -File .\tests\run_e2e.ps1 -Tier 4 -BinaryPath .\bin\Release\net10.0-windows10.0.19041.0\Deskmate.dll
pwsh -NoProfile -ExecutionPolicy Bypass -File .\tests\adversarial\run_adversarial.ps1

# 24 check terkompilasi (setiap check membangun ulang proyek, sekitar 8 menit)
pwsh -NoProfile -ExecutionPolicy Bypass -File .\tests\run_feature_checks.ps1

# Ukur CPU dan memori proses yang sedang berjalan
$p = Get-Process Deskmate | Select-Object -First 1
$c = $p.CPU; Start-Sleep 10; $p.Refresh()
"CPU satu core: {0:N2}%" -f ((($p.CPU - $c) / 10) * 100)
"Working set: {0:N1} MB" -f ($p.WorkingSet64 / 1MB)

# Status rilis
git log --oneline origin/main -3
git tag --sort=-creatordate | Select-Object -First 3
git status --short --branch
```

---

## 14. Penutup

Deskmate sudah melewati tahap "proyek hobi". Buktinya ada pada disiplin build, keluasan uji, dan ketelitian dokumen. Yang menahan langkah berikutnya bukan kekurangan fitur, melainkan **bentuk kode yang tidak memberi ruang untuk tumbuh** dan **proses rilis yang belum menjadi kebiasaan**.

Dua langkah pertama tidak memerlukan refactor apa pun: rilis 2.26.0 dengan benar, dan buat CI memantau `develop`. Setelah itu, pemecahan `Island` bisa dilakukan perlahan tanpa menghentikan fitur, karena suite yang ada sudah cukup kuat untuk menahan regresi.
