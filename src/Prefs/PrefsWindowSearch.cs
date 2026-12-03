using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        // Settings search: the row-text index, ranking, and the results page it builds
        partial class PrefsWindow
        {
            readonly TextBox search = new KitText();
            readonly Timer searchTimer = new Timer { Interval = 140 };
            string appliedSearch = "";
            // Row text per part, built once: typing filters this, and only matching parts build controls
            readonly Dictionary<string, List<string>> searchIndex = new Dictionary<string, List<string>>();

            void EnsureSearchIndex()
            {
                bool wasIndexing = indexing;
                indexing = true;
                try
                {
                    foreach (var s in Sections)
                        foreach (var part in PartsOf(s[0]))
                        {
                            if (searchIndex.ContainsKey(part)) continue;
                            var rows = new List<KitRow>();
                            Build(part, rows, false);
                            var text = new List<string>();
                            foreach (var r in rows) { text.Add(r.Title + "\n" + r.Detail); r.Dispose(); }
                            searchIndex[part] = text;
                        }
                }
                finally { indexing = wasIndexing; }
            }

            bool PartMatches(string part, string q)
            {
                List<string> text;
                if (!searchIndex.TryGetValue(part, out text)) return true;
                foreach (var t in text) if (t.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0) return true;
                return false;
            }

            void FillSearch(string query)
            {
                var head = new PageHeader
                {
                    Glyph = '\uE721',
                    Title = Lang.F("Hasil untuk \"{0}\"", query),
                    Note = Lang.T("Menampilkan pengaturan yang cocok di semua kategori"),
                    Tile = KitInk.Accent,
                };

                EnsureSearchIndex();
                const StringComparison comparison = StringComparison.CurrentCultureIgnoreCase;
                var groups = new SortedList<int, List<KitRow>>();
                var categories = new List<string[]>();
                var rows = new List<KitRow>();
                int found = 0;
                for (int i = 0; i < Sections.Length; i++)
                {
                    var sec = Sections[i];
                    string keywords;
                    if (Lang.T(sec[1]).IndexOf(query, comparison) >= 0 ||
                        (SectionKeywords.TryGetValue(sec[0], out keywords) && keywords.IndexOf(query, comparison) >= 0))
                        categories.Add(sec);

                    foreach (var part in PartsOf(sec[0]))
                        if (PartMatches(part, query)) Build(part, rows, false);
                    foreach (var row in rows)
                    {
                        int rank = string.Equals(row.Title, query, comparison) ? 0 :
                            row.Title.IndexOf(query, comparison) >= 0 ? 1 :
                            row.Detail.IndexOf(query, comparison) >= 0 ? 2 : -1;
                        if (rank < 0) { row.Dispose(); continue; }
                        // Rank first; category and builder order break ties.
                        int key = rank * Sections.Length + i;
                        List<KitRow> group;
                        if (!groups.TryGetValue(key, out group)) groups.Add(key, group = new List<KitRow>());
                        group.Add(row);
                        found++;
                    }
                    rows.Clear();
                }
                head.Status = found == 1 ? Lang.T("1 hasil") : Lang.F("{0} hasil", found);
                AddHeader(head);
                foreach (var entry in groups)
                {
                    var sec = Sections[entry.Key % Sections.Length];
                    activeGroupTile = SectionTileColor(sec[0]);
                    Caption(Lang.T(sec[1]));
                    Group(entry.Value);
                }

                head.AccessibleDescription = head.Status + ". " + head.Note;
                if (categories.Count > 0)
                {
                    Caption(Lang.T("Kategori yang cocok"));
                    foreach (var sec in categories)
                    {
                        var link = Button(Lang.T(sec[1]), false, () => EnterSection(sec[0], null, true));
                        link.AccessibleName = link.Text;
                        link.AccessibleRole = AccessibleRole.Link;
                        link.Location = new Point(left, (int)y);
                        content.Controls.Add(link);
                        y += link.Height + Ink.Sp8 * Ui;
                    }
                }
                else if (found == 0)
                {
                    var empty = new SearchEmptyCard(Lang.T("Tidak ada yang cocok"),
                        Lang.T("Coba kata kunci lain seperti tema, dock, sholat, atau dikte"), Ui);
                    empty.SetBounds(left, (int)y, rowW, empty.Height);
                    content.Controls.Add(empty);
                    y += empty.Height + Ink.Sp20 * Ui;
                }
            }

            static readonly Dictionary<string, string> SectionKeywords = new Dictionary<string, string>
            {
                { "about", "tentang versi github tur pembuat" },
                { "general", "bahasa jam startup windows update data ekspor impor reset" },
                { "look", "tema sistem gelap terang otomatis aksen warna wallpaper paket material kaca" },
                { "island", "notch dynamic island letak posisi ukuran mata jam diam tab kartu ringkasan home urutan" },
                { "dock", "dock taskbar widget aplikasi suruh ask deskmate obrolan" },
                { "messages", "pesan notifikasi chat banner vip senyap dnd" },
                { "work", "tugas fokus prioritas catatan timer kulia notion todoist ical google kalender jadwal integrasi" },
                { "remind", "cuaca hujan kota sholat adzan minum mata peregangan pengingat" },
                { "ai", "ai openai gemini groq claude dikte suara mikrofon teleprompter rapat" },
                { "agents", "agen coding claude code codex kuota port" },
                { "ingat", "ingatan memori aktivitas riwayat pieces recall timeline cari tanya mcp ocr rapat transkrip privasi" },
                { "files", "musik lirik visualizer rak berkas clipboard screenshot downloads" },
                { "system", "sistem keyboard caps num baterai flashdisk usb bluetooth wifi hp android qr otp" },
                { "game", "gamifikasi game combo ketikan typing suara mekanikal fever xp sprint pet kucing anjing hewan aseprite teman" },
                { "keys", "pintasan hotkey shortcut aksesibilitas gerak pembaca layar" },
            };

            // Older ids and builder parts, resolved to the part they name

            void ApplySearch()
            {
                searchTimer.Stop();
                if (building || IsDisposed) return;
                string query = search.Text.Trim();
                if (query == appliedSearch) return;
                appliedSearch = query;
                if (query.Length > 0)
                {
                    if (section != "search") { beforeSearch = section; beforeSearchInHub = inHub; }
                    inHub = false;
                    section = "search";
                    hub.Visible = false;
                    content.Visible = true;
                    PlaceSearchBox();
                    Invalidate(TopBarRect());
                    Fill();
                }
                else if (section == "search")
                {
                    section = beforeSearch;
                    if (beforeSearchInHub) ShowHub(true);
                    else
                    {
                        inHub = false;
                        hub.Visible = false;
                        content.Visible = true;
                        PlaceSearchBox();
                        Invalidate(TopBarRect());
                        Fill();
                    }
                }
            }
        }
    }
}
