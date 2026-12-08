using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Deskmate
{
    // Release highlights, shown once per version
    static class WhatsNew
    {
        public class Note
        {
            public string Version;
            // Title, detail, icon from Settings
            public string[][] Items;
        }

        // Newest first; Indonesian source, English in Lang
        public static readonly Note[] Notes =
        {
            new Note
            {
                Version = "2.26.4",
                Items = new[]
                {
                    new[] { "Pengaturan lebih hemat memori", "Ilustrasi Pengaturan tidak lagi menahan semua ukuran lama. Tampilan tetap sama, dan pilihan ruang atas serta pin taskbar ikut ekspor dan impor.", "" },
                    new[] { "Start lebih ringan", "Pencarian Start melakukan lebih sedikit pekerjaan tanpa mengubah urutan hasil.", "" }
                },
            },
            new Note
            {
                Version = "2.26.3",
                Items = new[]
                {
                    new[] { "Start bawaan Windows tidak ikut muncul", "Menekan tombol Windows dengan cepat atau berulang kini tetap membuka Start Deskmate tanpa Start bawaan Windows ikut muncul.", "" },
                    new[] { "Notifikasi pesan lebih ringan", "Membuka dan membersihkan pesan di island dan Dock kini lebih ringan. Pesan yang memuat karakter penyambung tak terlihat tidak lagi membuat island terus menggambar ulang.", "" },
                },
            },
            new Note
            {
                Version = "2.26.2",
                Items = new[]
                {
                    new[] { "Dock lebih responsif", "Pencarian di Start dan pembukaan panel Dock lebih ringan. Lirik lagu bisa dimuat ulang jika sumber pertama tidak menemukannya.", "" },
                    new[] { "Perbaikan notifikasi dan privasi", "Daftar notifikasi bisa dibersihkan dari Dock. Ingatan lokal dan alat otomasi mendapat perlindungan tambahan saat membaca atau menyimpan data.", "" },
                },
            },
            new Note
            {
                Version = "2.26.1",
                Items = new[]
                {
                    new[] { "Unduhan jauh lebih kecil", "Deskmate kini memakai .NET 10 Desktop Runtime yang terpasang di Windows, jadi installer dan pembaruan jauh lebih ringan. Installer menawarkan unduhan runtime dari Microsoft bila belum ada.", "" },
                },
            },
            new Note
            {
                Version = "2.26.0",
                Items = new[]
                {
                    new[] { "Pin Dock ikut taskbar Windows", "Sematkan, lepas, atau urutkan aplikasi di taskbar Windows dan Dock ikut berubah, termasuk aplikasi Store. Atur lewat Ikuti taskbar Windows.", "" },
                    new[] { "Atur urutan ikon Dock", "Seret ikon ke posisi baru, termasuk aplikasi yang sedang terbuka, klik kanan lalu Geser ke kiri atau Geser ke kanan, atau tekan Ctrl+panah saat memilih dengan Win+T.", "" },
                    new[] { "Teks tetap tenang saat dibuka", "Teks di island dan kartu Dock tidak lagi membesar, mengecil, atau bergetar saat halaman baru dibuka atau berpindah.", "" },
                    new[] { "Klik Dock tetap cepat", "Klik ikon Dock berkali-kali untuk membuka dan menutup aplikasi yang dimaksimalkan kini langsung direspons, sama seperti jendela biasa.", "" },
                    new[] { "Lebih ringan saat diam", "Deskmate kini berjalan di .NET 10 dengan SkiaSharp, sehingga memakai CPU dan memori lebih sedikit saat tidak dipakai. Efek kaca tetap sama.", "" },
                },
            },
            new Note
            {
                Version = "2.25.0",
                Items = new[]
                {
                    new[] { "Semua notifikasi lewat Deskmate", "Pilih Semua di Pengaturan › Pesan › Banner pesan untuk mematikan banner dan bunyi Windows semua aplikasi selain sistem Windows, dengan cadangan yang bisa dikembalikan kapan saja.", "" },
                    new[] { "Notifikasi tertunda tidak hilang", "Notifikasi yang masuk saat Mini, rapat, Senyap, atau sesi fokus tetap terhitung di pil dan sliver Mini, lalu muncul sebagai satu ringkasan saat island bisa tampil lagi.", "" },
                    new[] { "Ruang tepi bawah dan layar penuh di Dock", "Selalu tampil menyisakan ruang appbar agar jendela maksimal berhenti di atas dock dan diklaim ulang otomatis jika Windows melupakannya; aplikasi layar penuh menyembunyikan dock tanpa mengubah ukuran jendela lain.", "" },
                    new[] { "Mode ringkas, tinggi manual, dan bar menempel penuh", "Atur ukuran Dock Ringkas atau tinggi manual 32–76 px, bar selebar layar kini menempel rapat ke tepi layar, dan toast/flyout Windows tidak lagi muncul sebagai ikon di Dock.", "" },
                },
            },
            new Note
            {
                Version = "2.24.0",
                Items = new[]
                {
                    new[] { "Notifikasi lebih hidup", "Isi toast masuk bertahap, dan garis tipis di tepi bawah menunjukkan sisa waktunya serta berhenti sebentar saat kursor di atasnya.", "" },
                    new[] { "Pesan bergantian dengan halus", "Pesan berikutnya menggantikan yang tampil dengan halus, dan hitungannya bergulir. Toast info dan Wi-Fi punya ubin ikon.", "" },
                    new[] { "Tenang dan Kurangi gerak", "Toast tetap muncul seperti sebelumnya tanpa gerak tambahan.", "" },
                },
            },
            new Note
            {
                Version = "2.23.1",
                Items = new[]
                {
                    new[] { "Klik tembus di luar bentuk island", "Hanya pil, panel, dan gelembungnya yang menerima klik. Bayangan, sudut membulat, dan area di bawah pil meneruskan klik ke jendela di belakangnya.", "" },
                    new[] { "Mini dan area interaksi lebih tepat", "Zona yang membangunkan Mini kini hanya selebar sliver, dan area interaksi ikut mengecil saat island menyusut.", "" },
                },
            },
            new Note
            {
                Version = "2.23.0",
                Items = new[]
                {
                    new[] { "Intensitas gerak", "Pilih Tenang, Seimbang, atau Meriah di Pengaturan › Pintasan & Aksesibilitas. Dock, island, tombol, dan perayaan tugas kini bergerak lebih hidup.", "" },
                    new[] { "Kartu Dock yang datang dengan gerak", "Start, Quick, Cuaca, Kalender, menu aplikasi, dan kartu jendela muncul dengan pantulan, blok bertahap, dan kilau, serta terasa lebih ringan.", "" },
                    new[] { "Musik lebih berwarna", "Sampul bertukar halus saat lagu berganti, dan warnanya dipakai di bilah kemajuan serta visualizer panel musik.", "" },
                    new[] { "Pencapaian", "Delapan pencapaian di Pengaturan › Gamifikasi, dihitung dari statistikmu sendiri.", "" },
                },
            },
            new Note
            {
                Version = "2.22.0",
                Items = new[]
                {
                    new[] { "Ikon Dock khas Deskmate", "Tombol Start, Semua jendela, Tugas, Suruh, dan Rak di Dock kini memakai ikon bergambar sendiri yang serasi dengan gaya Deskmate.", "" },
                    new[] { "Tombol Suruh di Dock", "Satu tombol di Dock untuk membuka obrolan Suruh Deskmate. Atur di Pengaturan › Dock.", "" },
                    new[] { "Konversi lebih lengkap", "Gabungkan banyak gambar jadi satu PDF atau satu PDF per berkas, susun gambar dan GIF, serta gabungkan audio jadi satu MP3.", "" },
                    new[] { "Pengaturan bergambar", "Setiap kategori Pengaturan kini punya ilustrasi sendiri, dan kuota agen, cuaca, serta hook agen lebih andal.", "" },
                },
            },
            new Note
            {
                Version = "2.21.3",
                Items = new[]
                {
                    new[] { "Kirim saran lewat GitHub", "Kirim saran di Pengaturan › Tentang kini membuka GitHub Issues untuk laporan masalah dan ide fitur, dan panduan sambungan HP diperbarui.", "" },
                },
            },
            new Note
            {
                Version = "2.21.2",
                Items = new[]
                {
                    new[] { "Pengaturan lebih mulus", "Jendela Pengaturan dan kontrolnya kini beranimasi lebih halus, mengikuti pengaturan gerak, dan menggambar ulang lebih cepat berkat cache tampilan.", "" },
                },
            },
            new Note
            {
                Version = "2.21.1",
                Items = new[]
                {
                    new[] { "Pemeriksaan pembaruan lebih andal", "Jika API GitHub tidak merespons, Deskmate memeriksa rilis terbaru lewat halaman resmi GitHub. Pemasangan tetap memverifikasi SHA-256.", "" },
                },
            },
            new Note
            {
                Version = "2.21.0",
                Items = new[]
                {
                    new[] { "Ingatan lebih cerdas mencari & menghubungkan", "Pencarian kini memahami fakta & percakapan secara semantik, mendukung imbuhan Indonesia/Inggris lebih luas, mengambil potongan teks paling relevan, serta mengelompokkan aktivitas lintas aplikasi menjadi alur kerja (workstream) dan graf entitas.", "" },
                    new[] { "Konteks layar & embedding jauh lebih cepat", "Embedding episode, fakta, dan percakapan dikirim sekaligus dalam satu batch, pencarian vektor int8 lebih kencang, editor/terminal dibaca dengan jalur cepat, OCR fokus pada area isi utama, dan jendela split-screen pendamping ikut dikenali.", "" },
                },
            },
            new Note
            {
                Version = "2.20.1",
                Items = new[]
                {
                    new[] { "Ingatan lebih cepat & akurat", "Pembacaan konteks layar (UI Automation & OCR), pencarian memori hibrida, dan database SQLite lokal kini lebih cepat, lebih akurat membaca fokus/URL/error, dan jauh lebih hemat baca-tulis disk.", "" },
                    new[] { "Tampilan Pengaturan & kontrol lebih rapi", "Navigasi Pengaturan diperbarui dengan beranda & submenu yang lebih ringkas, plus penyempurnaan visual kontrol, notifikasi, dan sinkronisasi sumber.", "" },
                },
            },
            new Note
            {
                Version = "2.20.0",
                Items = new[]
                {
                    new[] { "Pet mengingatkan tugas & acara", "Sesekali pet menyebut tugas yang belum selesai, tenggat yang dekat, atau acara yang sebentar lagi mulai. Klik gelembungnya untuk membuka Tugas atau Jadwal.", "" },
                    new[] { "Aplikasi admin di Dock bisa dibuka", "Jendela aplikasi yang berjalan sebagai administrator kini muncul saat ikonnya di Dock diklik, juga saat sedang di-minimize.", "" },
                },
            },
            new Note
            {
                Version = "2.19.1",
                Items = new[]
                {
                    new[] { "Pilihan bahasa di installer", "Installer kini menampilkan Bahasa Indonesia dan English, dan memilih otomatis sesuai bahasa Windows.", "" },
                },
            },
            new Note
            {
                Version = "2.19.0",
                Items = new[]
                {
                    new[] { "Kuota AI langsung dari akun", "Kuota Claude, Codex, dan Antigravity dibaca dari akun yang sudah masuk setiap 5 menit, tanpa menunggu sesi agent berjalan.", "" },
                },
            },
            new Note
            {
                Version = "2.18.0",
                Items = new[]
                {
                    new[] { "Tugas lebih cepat diatur", "Tampilan Hari ini dan Terencana, pencarian Ctrl+F, tenggat langsung dari kolom tulis, dan Urungkan setelah menyelesaikan atau menghapus tugas.", "" },
                    new[] { "Panduan awal", "Pilih bahasa, dock, dan fitur seperti saat pertama dipasang. Buka lagi dari Pengaturan › Tentang.", "" },
                },
            },
            new Note
            {
                Version = "2.17.1",
                Items = new[]
                {
                    new[] { "Bingkai kartu di tiap jendela", "Efek kartu mengikuti bingkai saat jendela dibuka, dipulihkan, diminimalkan, atau ditutup. Ikon Dock ikut bergerak.", "" },
                },
            },
            new Note
            {
                Version = "2.17.0",
                Items = new[]
                {
                    new[] { "Jendela seperti tumpukan kartu", "Buka, pindah, pulihkan, atau tutup jendela lewat Dock dengan animasi kartu. Tombol minimize di jendela juga mengirim kartu ke Dock.", "" },
                    new[] { "Chat room pet lebih mudah dibaca", "Pesan tampil dalam gelembung. Tombol Pesan baru membawa kamu ke bagian terbaru saat sedang membaca riwayat.", "" },
                },
            },
            new Note
            {
                Version = "2.16.0",
                Items = new[]
                {
                    new[] { "Chat bersama teman", "Chat pet kini menjadi chat room dengan riwayat bersama, dan nama pemilik tampil di atas setiap pet.", "" },
                    new[] { "Rusuh lewat pet", "Klik kanan pet teman untuk membakar, meretakkan, melempar cat, atau membekukan layarnya sebentar. Bisa dimatikan di Pengaturan › Dock & Taskbar.", "" },
                    new[] { "Chao, pet ketiga", "Roh fantasi mungil berwarna pastel kini bisa dipilih di samping kucing dan anjing.", "" },
                    new[] { "Klik dock untuk meminimalkan", "Klik aplikasi yang sedang di depan untuk meminimalkannya, seperti taskbar Windows.", "" },
                },
            },
            new Note
            {
                Version = "2.15.0",
                Items = new[]
                {
                    new[] { "Rak di Dock", "Seret berkas, gambar, atau teks ke dock untuk menahannya, lalu seret ke aplikasi lain. Atur di Pengaturan › Dock.", "" },
                    new[] { "Lempar pet", "Lepas pet sambil menyeret untuk melemparnya: ia melayang, memantul, lalu kembali ke tempatnya.", "" },
                    new[] { "AI mengatur semua fitur", "Suruh dan pet kini bisa membaca dan mengubah tugas, catatan, kalender, pengingat, timer, media, rak, integrasi, dan pengaturan.", "" },
                },
            },
            new Note
            {
                Version = "2.14.2",
                Items = new[]
                {
                    new[] { "Ingatan lebih ringan", "Ingatan kini memakai jauh lebih sedikit CPU, memori, dan tulisan disk selagi layar tidak berubah. Apa yang dicatat tetap sama.", "" },
                },
            },
            new Note
            {
                Version = "2.14.1",
                Items = new[]
                {
                    new[] { "Penjaga beban", "Aplikasi di latar yang memakai banyak CPU atau RAM selama beberapa menit muncul di island, dengan pilihan Mode hemat, Tutup, atau Abaikan. Matikan di Pengaturan › Perangkat & HP.", "" },
                },
            },
            new Note
            {
                Version = "2.14.0",
                Items = new[]
                {
                    new[] { "AI tanpa kunci API", "Pakai Codex CLI atau Claude Code yang sudah masuk di laptop ini sebagai layanan AI, lengkap dengan alat Deskmate: pengingat, timer, tugas, dan Ingatan.", "" },
                    new[] { "Pilih model dari daftar", "Tombol Pilih di Pengaturan › AI mengambil daftar model dari layanannya, lengkap dengan pencarian.", "" },
                    new[] { "Ingatan lebih cepat dan tahan lama", "Pencarian menemukan lebih banyak, dan fakta jangka panjang berubah sedikit demi sedikit tanpa tertimpa jawaban AI yang keliru.", "" },
                },
            },
            new Note
            {
                Version = "2.13.1",
                Items = new[]
                {
                    new[] { "Incognito Chrome dilewati", "Ingatan kini mengenali jendela Incognito dan Tamu di Chrome, yang judulnya tidak menyebut mode itu, dan tidak mencatatnya.", "" },
                    new[] { "Lupakan benar-benar lupa", "Rapat yang dilupakan tidak muncul lagi, dan layar yang sedang terbuka ikut dilupakan bila masuk rentangnya.", "" },
                },
            },
            new Note
            {
                Version = "2.13.0",
                Items = new[]
                {
                    new[] { "Geser island dengan mouse", "Seret island ke mana pun di sepanjang tepi layar; posisinya tersimpan saat dilepas. Bisa dimatikan di Pengaturan › Island › Posisi.", "" },
                    new[] { "Ingatan lebih peka layar", "Ingatan membaca layar aktif dalam hitungan ratusan milidetik dan menyusunnya per bagian, jadi jawaban tentang yang sedang kamu lihat lebih tepat, bahkan tanpa AI.", "" },
                },
            },
            new Note
            {
                Version = "2.12.0",
                Items = new[]
                {
                    new[] { "Pet bisa dibawa ke mana saja", "Seret pet ke mana pun di layar; saat dilepas ia jatuh kembali. Pilih Area jalan › Bawah layar agar pet berjalan selebar layar dan melompat naik ke dock.", "" },
                    new[] { "Bar aksi pet", "Klik pet untuk membuka tombol besar: elus, lompat, kejar, tidur, tanya, chat, dan pengaturan.", "" },
                    new[] { "Pet yang bereaksi", "Pet kaget oleh notifikasi, senang saat pekerjaan selesai, bergoyang saat musik, tenang saat fokus, dan tidur saat kamu pergi.", "" },
                    new[] { "Teman pet online", "Sampai empat pet berbagi satu dock lewat internet, lengkap dengan chat, emote, dan pet buatan sendiri.", "" },
                    new[] { "Ingatan", "Deskmate bisa mengingat apa yang kamu kerjakan di laptop ini dan menjawab pertanyaan tentangnya. Mati secara bawaan; nyalakan di Pengaturan › Ingatan.", "" },
                    new[] { "Pemasang per pengguna", "Deskmate kini punya installer tanpa admin yang tercantum di Pengaturan › Aplikasi dan membersihkan dirinya saat dicopot.", "" },
                },
            },
            new Note
            {
                Version = "2.11.1",
                Items = new[]
                {
                    new[] { "Dock selalu di atas", "Dock, pet, dan notch di layar lain kembali ke atas dalam sedetik bila ada aplikasi yang menutupinya.", "" },
                    new[] { "Pengaturan pet tidak melompat", "Mengganti hewan, warna bulu, atau menyalakan pet tidak lagi menggulir halaman Pengaturan ke atas.", "" },
                },
            },
            new Note
            {
                Version = "2.11.0",
                Items = new[]
                {
                    new[] { "Pet di dock", "Kucing atau anjing piksel berjalan di atas dock, ikut naik turun saat dock bersembunyi, dan menoleh atau melompat saat disentuh kursor. Nyalakan di Pengaturan › Dock & Taskbar.", "" },
                    new[] { "Pet dari Aseprite", "Taruh sheet.png dan pet.json hasil Export Sprite Sheet di folder pet, lalu pilih di Hewan. Warna bulu, ukuran, dan kecepatan jalan juga bisa diatur.", "" },
                },
            },
            new Note
            {
                Version = "2.10.0",
                Items = new[]
                {
                    new[] { "Kaca Kalem", "Material kaca baru: warna mengikuti wallpaper, diredam, tanpa kilau, dengan garis tepi tipis yang rata.", "" },
                    new[] { "Jam di kepala panel", "Panel terbuka menampilkan jam dan tanggal di pojok kiri atas, dan tab kini berada dalam satu kapsul yang lebih mudah dibaca.", "" },
                    new[] { "Ikon notifikasi asli", "Notifikasi Phone Link menampilkan logo aplikasi Android-nya, dan notifikasi situs web menampilkan ikon browser.", "" },
                    new[] { "Editor tugas dua kolom", "Editor tugas dan catatan kini dua kolom, sakelar bergerak lebih halus, dan pencarian Pengaturan lebih cepat.", "" },
                    new[] { "Dock dan panel lebih andal", "Dock kini muncul di atas aplikasi maksimal ber-title bar kustom seperti ChatGPT, dan panel Clear tetap terbaca di atas jendela terang.", "" },
                },
            },
            new Note
            {
                Version = "2.9.0",
                Items = new[]
                {
                    new[] { "Notch di semua layar", "Pilih Semua layar di Ukuran dan layar › Layar. Monitor lain menampilkan notch ringkas, dan panel terbuka di layar yang kamu arahkan atau klik.", "" },
                    new[] { "Ikon tersembunyi dari setiap Dock", "Saat Dock menggantikan taskbar, tombol panah di setiap monitor membuka daftar ikon tersembunyi tepat di atas Dock itu.", "" },
                    new[] { "Pengaturan yang ditata ulang", "Pengaturan kini disusun seperti System Settings di macOS, dengan kunci settings.ini yang tetap sama.", "" },
                    new[] { "Lebih responsif", "Deskmate berjalan pada prioritas normal, animasi notch dan panel lebih ringan, dan Start langsung menampilkan aplikasi, ikon, serta Terbaru.", "" },
                    new[] { "Kaca dan tema", "Kaca wall.sync kini mewarnai mengikuti wallpaper, Dock naik lebih cepat dan tenang, dan tema mengikuti Windows.", "" },
                },
            },
            new Note
            {
                Version = "2.8.0",
                Items = new[]
                {
                    new[] { "Gambar di catatan tugas", "Pilih Tambah gambar atau tempel screenshot dengan Ctrl+V. Gambar disimpan sebagai PNG, ikut tersinkron ke Google Drive privat, dan tetap bisa dibuka dari cache saat offline.", "\uE8B9" },
                    new[] { "Emoji di notifikasi", "Judul dan isi notifikasi kini menampilkan emoji dengan benar, tetap rapi saat dipotong, dan tidak lagi merusak teks di sekitarnya.", "\uE8BD" },
                    new[] { "Mulai bersama Windows", "Sakelar autostart kini memakai scheduled task, mengikuti status sebenarnya, dan tetap punya jalur cadangan untuk Windows yang membatasi scheduled task.", "\uE7E8" },
                    new[] { "Keterbacaan dan kaca", "Teks sekunder dan kontrol nonaktif lebih mudah dibaca, kontras chip tenggat diperkuat, dan target cahaya Liquid Glass di mode terang dikalibrasi ulang.", "\uE790" },
                    new[] { "Stabilitas", "Suite E2E Tier 1–4 kini mencakup 385 pemeriksaan, termasuk skenario nyata untuk onboarding, tema, kaca, tugas, notifikasi, dock, dan indikator mini.", "\uE74C" },
                },
            },
            new Note
            {
                Version = "2.7.2",
                Items = new[]
                {
                    new[] { "Tugas dan catatan", "Editor catatan baru dengan Markdown, tabel, checklist, blok kode, dan menu blok.", "\uE73A" },
                    new[] { "Google Workspace", "Tugas tersinkron dua arah dengan Google Tasks, dan catatan Markdown tersimpan di folder Deskmate Catatan pada Google Drive.", "\uE8F1" },
                    new[] { "Dock", "Pindai dan sambungkan Wi-Fi serta Bluetooth langsung dari dock, dengan interaksi dan pratinjau yang lebih rapi.", "\uE90E" },
                    new[] { "Aturan notifikasi aplikasi", "Atur tiap aplikasi: ikuti pengaturan umum, tampilkan di Pesan saja, sembunyikan, atau jeda banner 1 atau 8 jam.", "\uE8BD" },
                    new[] { "Tampilan kaca", "Resep Liquid Glass kini seragam di island, dock, dan panel, dan sisa klip dari tampilan sebelumnya tidak lagi tertinggal.", "\uE790" },
                    new[] { "Deskmate", "Ikon, nama, dan aset visual baru; aplikasi Windows ini kini sepenuhnya memakai identitas Deskmate.", "\uE737" },
                    new[] { "Tur", "Dua langkah baru untuk dock dan ruang kerja, tombol lebih besar, dan kontrol yang lebih ramah pembaca layar.", "\uE7C1" },
                },
            },
            new Note
            {
                Version = "2.7.0",
                Items = new[]
                {
                    new[] { "Combo ketikan", "Combo, suara mekanikal/arcade, Fever Mode, penalti, XP, dan Sprint 30 detik", "\uE7FC" },
                    new[] { "3 prioritas hari ini", "Checklist 3 target utama hari ini di Ringkasan", "\uE73A" },
                    new[] { "Fokus & Progres", "Menit fokus, streak harian, dan grafik 7 hari", "\uE916" },
                    new[] { "Google Calendar", "Masuk lewat browser untuk sinkron & kelola acara", "\uE787" },
                    new[] { "Hari libur nasional (Indonesia)", "Menampilkan tanggal merah & cuti bersama Indonesia di kalender", "\uE787" },
                    new[] { "Dock di semua layar", "Setiap monitor punya dock sendiri, lengkap dengan pratinjau jendela dan widget.", "\uE90E" },
                    new[] { "Edit gambar", "Coret, potong, putar, balik, dan samarkan gambar sebelum dibagikan.", "\uE8B9" },
                },
            },
            new Note
            {
                Version = "2.6.1",
                Items = new[]
                {
                    new[] { "Island di mana saja", "Atas tengah, pojok atas, atau sisi kiri dan kanan layar dengan island berdiri tegak. Saat diam, island bisa menampilkan jam, tanggal, baterai, atau suhu di sampingnya.", "\uE759" },
                    new[] { "Dock", "Bar kaca di tepi bawah berisi aplikasi, pratinjau jendela, dan widget, yang bisa menggantikan taskbar Windows sepenuhnya. Nyalakan di Pengaturan › Dock.", "" },
                    new[] { "Ringkasan pilihanmu", "Pilih dan urutkan kartunya, termasuk cuaca, baterai, clipboard, dan sholat. Panel yang lebar memakai tiga kolom.", "\uE80F" },
                    new[] { "Ngobrol dengan Deskmate", "Suruh Deskmate punya jendela obrolan yang ingat percakapannya, dan bisa memakai Groq, OpenAI, Claude, Gemini, OpenRouter, DeepSeek, Mistral, AI lokal di laptop sendiri, atau server sendiri.", "\uE8F2" },
                    new[] { "Perbaiki dan terjemahkan teks", "Blok teks di aplikasi apa pun, tekan pintasannya, dan teks itu diganti versi yang sudah diperbaiki atau diterjemahkan.", "\uE8AC" },
                    new[] { "Ubah format lebih lengkap", "PDF ke Word dan teks, OCR untuk foto dan hasil scan, kompres PDF, gambar, video, dan audio, gabung PDF dan gambar jadi satu, serta slide ke gambar.", "\uE8AB" },
                    new[] { "Notifikasi lebih rapi", "Deskmate bisa jadi penerima utama banner chat, panggilan, dan screenshot. Pesan dari HP dan laptop tampil sekali, dan isinya disamarkan saat berbagi layar.", "\uE8BD" },
                    new[] { "Screenshot dan Downloads", "Screenshot bisa disamarkan, dipotong, diputar, dan dibalik. Berkas lepas di Downloads bisa dirapikan per jenis dan diurungkan selama satu jam.", "\uE7B3" },
                    new[] { "Agen lebih hati-hati", "Perintah berisiko selalu ditanya ulang, island merangkum hasil kerja agen, klik notifikasinya membuka sesinya di tab Agen, dan kuota semua agen kini satu sakelar.", "\uE756" },
                    new[] { "Pengaturan baru", "Dikelompokkan per kategori: pilih satu untuk melihat daftar halamannya. Aksesibilitas, Pintasan, dan Tentang langsung ada di samping.", "\uE713" },
                },
            },
            new Note
            {
                Version = "2.6.0.2",
                Items = new[]
                {
                    new[] { "Dikte", "Tahan Ctrl kanan di aplikasi apa pun, bicara, lalu lepas: teksnya ditempel di tempat kursor. Ada kamus istilah dan snippet, lewat layanan AI pilihanmu atau offline.", "\uE720" },
                    new[] { "Suruh Deskmate", "Ketik atau ucapkan \"ingetin minum 30 menit lagi\", \"timer 5:30\", \"15% dari 240.000\", atau \"5 km ke mil\". Pengingat, timer, catatan, hitungan, dan konversi satuan jalan tanpa internet.", "\uE765" },
                    new[] { "Transkrip rapat", "Rekam panggilan tanpa bot dengan Ctrl+Alt+T. Mic jadi Kamu, suara laptop jadi Lawan bicara, lengkap dengan ringkasan dan to-do.", "\uE7C8" },
                    new[] { "Tab Bicara", "Dikte, rekam rapat, Suruh Deskmate, pengingat yang menunggu, dan riwayatnya di satu tab.", "\uE8A9" },
                    new[] { "Ringkasan setelah fokus", "Selama sesi fokus, pesan biasa ditahan. Begitu selesai, island merangkum siapa saja yang mengirim pesan.", "\uE7E7" },
                    new[] { "Garis cahaya", "Progres timer, unduhan, dan cas baterai menyala di tepi island. Saat tugas hari ini habis, island ikut merayakan.", "\uE781" },
                    new[] { "Salin teks dari layar", "Pilih area mana pun, teksnya langsung tersalin. Ada di menu klik kanan, dan pintasannya bisa dipasang di Pengaturan.", "\uE8C8" },
                    new[] { "Samarkan", "Kartu screenshot punya tombol Samarkan: seret di atas data pribadi sebelum gambarnya dibagikan.", "\uE7B3" },
                    new[] { "Kirim saran", "Ide fitur atau laporan masalah bisa dikirim langsung dari Pengaturan, bagian Tentang.", "\uE939" },
                    new[] { "Tur dan Apa yang baru", "Pengguna baru dipandu lewat tur di bawah island, dan setiap pembaruan merangkum isinya di sini.", "\uE7C1" },
                    new[] { "Pengaturan lebih lega", "Jendelanya terbuka lebih besar, daftar di samping bisa digulir, dan ada opsi menyisakan ruang di tepi atas untuk jendela.", "\uE713" },
                    new[] { "Perbaikan kecil untuk agen", "Antigravity tidak lagi terblokir saat terhubung ke Deskmate, setiap sesi agen kini bertanda Claude, Codex, atau Antigravity, dan sesi Codex atau Antigravity yang sudah diam 30 menit hilang sendiri dari daftar.", "\uE756" },
                    new[] { "Kuota semua agen", "Tab Agen kini menampilkan kuota Claude, Codex, Antigravity, dan Copilot dalam satu daftar, dengan nama AI di depan tiap baris.", "\uEC4A" },
                    new[] { "Copilot CLI", "Copilot CLI bisa dihubungkan dari Pengaturan › Agen: sesinya tampil di island, bertanda Copilot, dan ditutup rapi saat selesai.", "\uE756" },
                },
            },
            new Note
            {
                Version = "2.5.2",
                Items = new[]
                {
                    new[] { "Ibadah sendiri", "Tambahkan doa, kebaktian, meditasi, atau waktu ibadah lain dengan jam, hari, dan suaranya sendiri, di samping jadwal sholat.", "" },
                    new[] { "Suara pengingat", "Minum, Istirahat mata, dan Peregangan kini berbunyi, dan tiap pengingat bisa diberi suara sendiri, misalnya berkas adzan untuk waktu sholat.", "" },
                    new[] { "Pengingat yang benar-benar terbaca", "Selama pengingat tampil, notifikasi lain menunggu dan musik dikecilkan sebentar.", "" },
                    new[] { "Mata saat diam", "Island yang diam menampilkan mata, jam tetap bisa dipilih.", "" },
                    new[] { "Mini lebih mudah dibuka", "Cukup diamkan kursor di dekat tepi atas, tidak harus tepat di piksel teratas.", "" },
                },
            },
        };

        static Version Parse(string v)
        {
            Version r;
            return Version.TryParse(v ?? "", out r) ? r : new Version(0, 0);
        }

        // Unseen notes up to now, newest first
        public static List<Note> Since(string seen, string current)
        {
            var list = new List<Note>();
            Version cur = Parse(current), last = Parse(seen);
            foreach (var n in Notes)
            {
                var v = Parse(n.Version);
                if (v <= cur && (string.IsNullOrEmpty(seen) ? v == cur : v > last)) list.Add(n);
            }
            return list;
        }

        public static Note For(string version)
        {
            foreach (var n in Notes) if (n.Version == version) return n;
            return null;
        }
    }

    partial class Island
    {
        // First Settings open after an update
        void OfferWhatsNew(Form owner)
        {
            string seen = settings.Get("whatsnew.seen", "");
            if (seen == AppVersion) return;
            settings.Set("whatsnew.seen", AppVersion);
            settings.Save();
            var notes = WhatsNew.Since(seen, AppVersion);
            if (notes.Count == 0) return;
            ShowWhatsNew(owner, notes);
        }

        void ShowWhatsNew(Form owner, List<WhatsNew.Note> notes)
        {
            using (var w = new WhatsNewWindow(notes)) w.ShowDialog(owner);
        }
    }

    class WhatsNewWindow : KitWindow
    {
        readonly List<WhatsNew.Note> notes;
        readonly Panel scroller = new Panel();
        readonly NoteList list = new NoteList();
        readonly KitButton done = new KitButton(), full = new KitButton();
        Rectangle headingBounds;
        string heading;
        const TextFormatFlags HeadingFlags = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;

        public WhatsNewWindow(List<WhatsNew.Note> notes)
        {
            this.notes = notes;
            list.Notes = notes;
            Text = Lang.T("Apa yang baru");
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            scroller.AutoScroll = true;
            scroller.Controls.Add(list);
            done.Text = Lang.T("Oke");
            done.Primary = true;
            done.Click += delegate { Close(); };
            full.Text = Lang.T("Catatan lengkap");
            full.AccessibleDescription = "GitHub";
            full.Click += delegate { Island.OpenUrl("https://github.com/movlution/deskmate/releases/tag/v" + notes[0].Version); };
            Controls.Add(scroller);
            Controls.Add(done);
            Controls.Add(full);
            AcceptButton = done;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Relayout();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            done.Focus();
        }

        // Heading in the Settings voice
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(KitInk.Window);
            TextRenderer.DrawText(e.Graphics, heading, Ink.Display(22f * Ui), headingBounds, KitInk.Text, HeadingFlags);
        }

        public override void Relayout()
        {
            float s = Ui;
            Func<float, int> u = v => (int)Math.Round(v * s);
            BackColor = KitInk.Window;
            Native.DarkFrame(Handle, !Ink.Light);
            // Settings page metrics: 28 margin, 520 group
            var area = MaxClientArea();
            int m = u(28), w = Math.Max(1, Math.Min(u(520), area.Width - 2 * m));
            heading = Lang.F("Baru di Deskmate {0}", notes[0].Version);
            var headingFont = Ink.Display(22f * s);
            int headingH = TextRenderer.MeasureText(heading, headingFont, new Size(w, 0), HeadingFlags).Height;
            headingBounds = new Rectangle(u(26), u(22), w, headingH);
            int top = Math.Max(u(78), headingBounds.Bottom + u(16));
            done.Font = full.Font = Ink.Text(12.5f * s);
            int btnH = done.PreferredControlHeight(u(36), s);
            int doneW = Math.Min(w, TextRenderer.MeasureText(done.Text, done.Font).Width + u(32));
            int fullW = Math.Min(w, TextRenderer.MeasureText(full.Text, full.Font).Width + u(32));
            bool stacked = fullW + u(8) + doneW > w;
            int actionsH = stacked ? 2 * btnH + u(8) : btnH;
            int room = Math.Max(1, area.Height - top - u(18) - actionsH - u(22));
            list.Width = w;
            list.Measure(s);
            // Reserve the scrollbar inside the viewport before measuring wrapped copy.
            int gutter = list.Height > room ? SystemInformation.VerticalScrollBarWidth + u(8) : 0;
            int scrollW = Math.Min(area.Width - 2 * m, w + gutter);
            int listW = Math.Max(1, scrollW - gutter);
            if (listW != w)
            {
                list.Width = listW;
                list.Measure(s);
            }
            int scrollY = -scroller.AutoScrollPosition.Y;
            scroller.AutoScrollPosition = Point.Empty;
            scroller.BackColor = KitInk.Window;
            Native.ThemeScroll(scroller);
            scroller.SetBounds(m, top, Math.Max(1, scrollW), Math.Min(list.Height, room));
            list.Location = Point.Empty;
            scroller.AutoScrollMinSize = list.Height > room ? new Size(0, list.Height) : Size.Empty;
            scroller.AutoScrollPosition = new Point(0, scrollY);
            int by = scroller.Bottom + u(18);
            done.SetBounds(m + w - doneW, by + (stacked ? btnH + u(8) : 0), doneW, btnH);
            full.SetBounds(m + w - fullW - (stacked ? 0 : doneW + u(8)), by, fullW, btnH);
            ClientSize = new Size(m + Math.Max(w, scrollW) + m, by + actionsH + u(22));
            Invalidate(true);
        }

        // Rows drawn like Settings groups
        class NoteList : Control
        {
            public List<WhatsNew.Note> Notes;
            float s = 1;
            readonly List<RectangleF> groups = new List<RectangleF>();
            readonly List<KeyValuePair<float, string[]>> rows = new List<KeyValuePair<float, string[]>>();
            readonly List<KeyValuePair<float, string>> captions = new List<KeyValuePair<float, string>>();

            public NoteList()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                TabStop = false;
                AccessibleRole = AccessibleRole.List;
            }

            const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

            float TextX { get { return 56 * s; } }
            int TextW { get { return (int)(Width - TextX - 18 * s); } }

            public void Measure(float scale)
            {
                s = scale;
                groups.Clear(); rows.Clear(); captions.Clear();
                var spoken = new System.Text.StringBuilder();
                float y = 0;
                Font title = TitleFont, detail = DetailFont;
                {
                    for (int k = 0; k < Notes.Count; k++)
                    {
                        // Older versions: a caption, like Settings
                        if (k > 0)
                        {
                            y += 22 * s;
                            captions.Add(new KeyValuePair<float, string>(y, Lang.F("Deskmate {0}", Notes[k].Version)));
                            y += Math.Max(24 * s, Ink.Small(12f * s).Height + 4 * s);
                        }
                        float top = y;
                        foreach (var it in Notes[k].Items)
                        {
                            string t = Lang.T(it[0]), d = Lang.T(it[1]);
                            int mw = it.Length > 2 && it[2].Length > 0 ? TextW : TextW + (int)(TextX - 14 * s);
                            float th = TextRenderer.MeasureText(t, title, new Size(mw, int.MaxValue), Wrap).Height;
                            float dh = TextRenderer.MeasureText(d, detail, new Size(mw, int.MaxValue), Wrap).Height;
                            rows.Add(new KeyValuePair<float, string[]>(y, new[] { t, d, it.Length > 2 ? it[2] : "", (th).ToString(System.Globalization.CultureInfo.InvariantCulture) }));
                            y += 13 * s + th + 3 * s + dh + 14 * s;
                            spoken.Append(t).Append(". ").Append(d).Append(' ');
                        }
                        groups.Add(new RectangleF(0, top, Width - 1, y - top));
                    }
                }
                Height = (int)Math.Ceiling(y) + 2;
                AccessibleName = spoken.ToString();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(KitInk.Window);
                SkiaKit.DrawDeskPaperPattern(g, e.ClipRectangle, s);
                KitInk.Smooth(g);
                foreach (var r in groups)
                {
                    if (!e.ClipRectangle.IntersectsWith(Rectangle.Round(r))) continue;
                    Color edge = Ink.Tactile && !Ink.HighContrast ? KitInk.InkEdge : Color.Empty;
                    SkiaKit.DrawSquircleBox(g, r, 12 * s, KitInk.Group, edge, 1.35f * s);
                }
                var cap = Ink.Small(12f * s);
                foreach (var c in captions) TextRenderer.DrawText(g, c.Value, cap, new Point((int)(14 * s), (int)c.Key), KitInk.Sub, TextFormatFlags.NoPrefix);
                Font title = TitleFont, detail = DetailFont, icons = Ink.Icons(15f * s);
                var line = KitInk.PenOf(KitInk.Line, 1f);
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        float y = rows[i].Key;
                        var row = rows[i].Value;
                        float th = float.Parse(row[3], System.Globalization.CultureInfo.InvariantCulture);
                        // A row without a glyph uses the icon gutter for text
                        bool hasGlyph = row[2].Length > 0;
                        float tx = hasGlyph ? TextX : 14 * s;
                        int tw = hasGlyph ? TextW : TextW + (int)(TextX - 14 * s);
                        // Divider unless a group starts here; it starts where the text starts
                        bool first = groups.Exists(gr => Math.Abs(gr.Y - y) < 0.5f);
                        if (!first) g.DrawLine(line, tx, y, Width - 16 * s, y);
                        if (hasGlyph)
                        {
                            var tile = new RectangleF(14 * s, y + 13 * s, 30 * s, 30 * s);
                            if (e.ClipRectangle.IntersectsWith(Rectangle.Round(tile)))
                            {
                                SkiaKit.DrawSquircleBox(g, tile, 8 * s, KitInk.Hover);
                                KitInk.Draw(g, row[2], icons, KitInk.Text, tile, ContentAlignment.MiddleCenter);
                            }
                        }
                        TextRenderer.DrawText(g, row[0], title, new Rectangle((int)tx, (int)(y + 13 * s), tw, (int)th + 2), KitInk.Text, Wrap);
                        TextRenderer.DrawText(g, row[1], detail, new Rectangle((int)tx, (int)(y + 16 * s + th), tw, Height), KitInk.Sub, Wrap);
                    }
                }
            }

            Font TitleFont { get { return Ink.Semi(13.5f * s); } }
            Font DetailFont { get { return Ink.Text(12f * s); } }
        }
    }
}
