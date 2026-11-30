using System;
using System.Collections.Generic;

namespace Deskmate
{
    partial class Island
    {
        // Settings pages Deskmate Start can find, by the words people type
        static class SettingsPages
        {
            const string SettingsApp = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
            public const string DeskmatePrefs = "deskmate:prefs";

            // Name, address, search words (Indonesian and English)
            static readonly string[][] Pages =
            {
                new[] { "Pengaturan Deskmate", DeskmatePrefs, "deskmate island dock pengaturan deskmate preferensi" },
                new[] { "Wi-Fi", "ms-settings:network-wifi", "wifi wi-fi jaringan network internet wlan nirkabel wireless" },
                new[] { "Bluetooth dan perangkat", "ms-settings:bluetooth", "bluetooth perangkat devices headset earbuds tws mouse keyboard pairing sambung" },
                new[] { "Layar", "ms-settings:display", "layar display monitor resolusi resolution kecerahan brightness skala scale hdr refresh" },
                new[] { "Lampu malam", "ms-settings:nightlight", "lampu malam night light cahaya biru blue light mata" },
                new[] { "Suara", "ms-settings:sound", "suara sound audio speaker mikrofon microphone volume headphone output input" },
                new[] { "Notifikasi", "ms-settings:notifications", "notifikasi notifications jangan ganggu do not disturb fokus focus" },
                new[] { "Daya dan baterai", "ms-settings:powersleep", "baterai battery daya power tidur sleep hemat saver layar mati screen off" },
                new[] { "Penyimpanan", "ms-settings:storagesense", "penyimpanan storage disk ruang space bersihkan cleanup" },
                new[] { "Latar belakang", "ms-settings:personalization-background", "latar wallpaper background personalisasi personalization" },
                new[] { "Warna dan mode gelap", "ms-settings:colors", "warna colors gelap dark mode terang light aksen accent tema" },
                new[] { "Tema", "ms-settings:themes", "tema themes kursor cursor ikon desktop" },
                new[] { "Taskbar", "ms-settings:taskbar", "taskbar bilah tugas tray" },
                new[] { "Aplikasi terpasang", "ms-settings:appsfeatures", "aplikasi apps terpasang installed uninstall hapus copot program" },
                new[] { "Aplikasi bawaan", "ms-settings:defaultapps", "bawaan default browser pdf buka dengan open with" },
                new[] { "Aplikasi saat startup", "ms-settings:startupapps", "startup mulai otomatis login masuk" },
                new[] { "Info akun", "ms-settings:yourinfo", "akun account profil profile foto picture microsoft" },
                new[] { "Opsi masuk", "ms-settings:signinoptions", "masuk sign in kata sandi password pin windows hello sidik jari fingerprint wajah face" },
                new[] { "Tanggal dan waktu", "ms-settings:dateandtime", "tanggal date waktu time jam clock zona waktu timezone" },
                new[] { "Bahasa dan wilayah", "ms-settings:regionlanguage", "bahasa language wilayah region format" },
                new[] { "Mengetik", "ms-settings:typing", "mengetik typing keyboard koreksi otomatis autocorrect" },
                new[] { "Mouse", "ms-settings:mousetouchpad", "mouse kursor pointer gulir scroll" },
                new[] { "Touchpad", "ms-settings:devices-touchpad", "touchpad gestur gesture ketuk tap" },
                new[] { "Printer dan pemindai", "ms-settings:printers", "printer pemindai scanner cetak print" },
                new[] { "Mode pesawat", "ms-settings:network-airplanemode", "pesawat airplane flight" },
                new[] { "Hotspot seluler", "ms-settings:network-mobilehotspot", "hotspot tethering berbagi internet share" },
                new[] { "VPN", "ms-settings:network-vpn", "vpn" },
                new[] { "Proxy", "ms-settings:network-proxy", "proxy proksi" },
                new[] { "Ethernet", "ms-settings:network-ethernet", "ethernet lan kabel cable" },
                new[] { "Windows Update", "ms-settings:windowsupdate", "update pembaruan perbarui upgrade" },
                new[] { "Privasi dan keamanan", "ms-settings:privacy", "privasi privacy keamanan security izin permission" },
                new[] { "Kamera", "ms-settings:camera", "kamera camera webcam" },
                new[] { "Lokasi", "ms-settings:privacy-location", "lokasi location gps" },
                new[] { "Clipboard", "ms-settings:clipboard", "clipboard papan klip salin copy riwayat history" },
                new[] { "Multitasking", "ms-settings:multitasking", "multitasking snap jendela window alt tab desktop virtual" },
                new[] { "Aksesibilitas", "ms-settings:easeofaccess", "aksesibilitas accessibility narator narrator perbesar magnifier teks text size" },
                new[] { "Font", "ms-settings:fonts", "font huruf" },
                new[] { "Mode game", "ms-settings:gaming-gamemode", "game gaming main" },
                new[] { "Pemulihan", "ms-settings:recovery", "pemulihan recovery reset ulang setel" },
                new[] { "Tentang perangkat", "ms-settings:about", "tentang about spesifikasi specs nama pc rename ram prosesor processor" },
                new[] { "Untuk pengembang", "ms-settings:developers", "pengembang developer dev" },
            };

            sealed class IndexedPage
            {
                public AppEntry Entry;
                public string LowerName;
                public string Words;
            }

            static IndexedPage[] cache;
            static bool cacheEn;

            public static void Prewarm() { EnsureCache(); }

            static IndexedPage[] EnsureCache()
            {
                if (cache != null && cacheEn == Lang.English) return cache;
                var built = new IndexedPage[Pages.Length];
                string ownExe = System.Windows.Forms.Application.ExecutablePath;
                string winTarget = ShellApp.AppsFolderOf(SettingsApp);
                string winSub = Lang.T("Pengaturan Windows");
                for (int i = 0; i < Pages.Length; i++)
                {
                    var page = Pages[i];
                    string name = Lang.T(page[0]);
                    bool own = page[1] == DeskmatePrefs;
                    var entry = new AppEntry
                    {
                        Name = name,
                        Uri = page[1],
                        Sub = own ? "Deskmate" : winSub,
                        Target = own ? ownExe : winTarget,
                    };
                    StartSearch.Index(entry);
                    built[i] = new IndexedPage
                    {
                        Entry = entry,
                        LowerName = name.ToLowerInvariant(),
                        Words = " " + page[2] + " " + page[0].ToLowerInvariant()
                    };
                }
                cache = built;
                cacheEn = Lang.English;
                return built;
            }

            public static List<AppEntry> Find(string query, int max)
            {
                string q = query.Trim().ToLowerInvariant();
                var list = new List<AppEntry>();
                if (q.Length == 0) return list;
                var pages = EnsureCache();
                var ranked = new List<KeyValuePair<int, AppEntry>>(max + 4);
                string spQ = " " + q;
                for (int i = 0; i < pages.Length; i++)
                {
                    var p = pages[i];
                    // Name prefix first, then a keyword/word that starts with it, then anywhere
                    int rank = p.LowerName.StartsWith(q, StringComparison.Ordinal) ? 0
                        : p.Words.IndexOf(spQ, StringComparison.Ordinal) >= 0 ? 1
                        : (p.LowerName.IndexOf(q, StringComparison.Ordinal) >= 0 || p.Words.IndexOf(q, StringComparison.Ordinal) >= 0) ? 2 : -1;
                    if (rank < 0) continue;
                    ranked.Add(new KeyValuePair<int, AppEntry>(rank, p.Entry));
                }
                ranked.Sort(delegate (KeyValuePair<int, AppEntry> a, KeyValuePair<int, AppEntry> b)
                {
                    return a.Key != b.Key ? a.Key.CompareTo(b.Key) : string.Compare(a.Value.Name, b.Value.Name, StringComparison.OrdinalIgnoreCase);
                });
                for (int i = 0; i < ranked.Count && list.Count < max; i++) list.Add(ranked[i].Value);
                return list;
            }
        }
    }
}
