# Deskmate 2.26.4

- **Pengaturan lebih hemat memori.** Cache ilustrasi kini dibatasi dan bitmap lama dilepas. Dalam pengujian yang membandingkan beberapa ukuran dan mode terang/gelap, retensi bitmap ilustrasi turun dari 42,5 ke 11,9 MiB.
- **Start dan Mini lebih ringan.** Pencarian melakukan lebih sedikit pekerjaan tanpa mengubah urutan hasil. Mode Mini tidak lagi memeriksa tombol mouse saat kursor jauh dari notch. Animasi dan penghapusan notifikasi juga dioptimalkan.
- **Pengaturan dan Island lebih selaras.** Jam Mini horizontal tetap tampil saat Mata dimatikan jika wajah Jam dipilih. Ikuti kursor hanya aktif saat Mata tampil. Pilihan ruang atas dan mengikuti pin taskbar kini ikut ekspor dan impor.
- **Dikte dan model AI.** Whisper lokal menghentikan proses yang melewati batas waktu. Preset Groq dan Gemini yang sudah dihentikan tidak lagi ditawarkan, tanpa mengganti pilihan tersimpan.

Untuk pemasangan baru atau upgrade manual, unduh `Deskmate-Setup.exe`. Installer menawarkan .NET 10 Desktop Runtime (x64) dari Microsoft jika belum tersedia. `Deskmate-app.exe` adalah aset pembaruan; checksum SHA-256 kedua file ada di `SHA256SUMS.txt`.

**Catatan:** Aset Windows pada rilis ini belum ditandatangani secara digital. Windows SmartScreen mungkin menampilkan peringatan.
