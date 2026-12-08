using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Deskmate
{
    partial class Island
    {
        // An app, a pin, a recent file, or a settings page on Deskmate Start
        sealed class AppEntry
        {
            public string Name = "", Id = "", Target = "", Sub = "";
            // Settings pages open by address; Target is only their icon
            public string Uri = "";
            public bool File, Asked;
            public DateTime When;
            public System.Drawing.Bitmap Icon;

            // Precomputed search index metadata (lazily synced when Name changes)
            internal string IndexedName;
            internal string SearchLower = "";
            internal string SearchAcronym = "";
            internal byte[] AcronymPos;
            internal string SearchTokens = "";
            internal ulong WordMask;
            internal ulong SearchCharMask;
            internal string Monogram = "";
            internal int MonogramHue;
        }

        enum StartMatchKind
        {
            None,
            Exact,
            Prefix,
            Acronym,
            WordPrefix,
            Substring,
            MultiToken,
            Fuzzy,
            Alias
        }

        struct StartSearchHit
        {
            public AppEntry Entry;
            public int Score;
            public ulong MatchMask;
            public StartMatchKind Kind;
            public bool Pinned;
            public int Launches;
        }

        struct StartUsageStat
        {
            public int Count;
            public int LastDay;
        }

        // Pre-indexed, zero-lag scored app search engine (exact, prefix, acronym, word-start, multi-token, fuzzy, aliases, frecency)
        static class StartSearch
        {
            static readonly string[][] AliasTable =
            {
                new[] { "chrome", "browser web google internet" },
                new[] { "edge", "browser web microsoft internet msedge" },
                new[] { "firefox", "browser web mozilla internet" },
                new[] { "brave", "browser web internet" },
                new[] { "opera", "browser web internet" },
                new[] { "visual studio code", "vscode code editor ide dev" },
                new[] { "visual studio", "vs ide dev" },
                new[] { "terminal", "cmd wt console shell cli command prompt" },
                new[] { "command prompt", "cmd terminal console cli" },
                new[] { "powershell", "ps pwsh terminal shell cli" },
                new[] { "notepad", "catatan teks text editor memo" },
                new[] { "calculator", "calc kalkulator hitung math" },
                new[] { "kalkulator", "calc calculator hitung math" },
                new[] { "paint", "mspaint gambar draw sketsa" },
                new[] { "file explorer", "explorer berkas folder files" },
                new[] { "task manager", "taskmgr proses cpu ram kinerja" },
                new[] { "snipping", "screenshot tangkap layar snip" },
                new[] { "settings", "pengaturan config kontrol" },
                new[] { "pengaturan", "settings config kontrol" },
                new[] { "control panel", "panel kontrol pengaturan" },
                new[] { "word", "winword dokumen doc tulis office" },
                new[] { "excel", "spreadsheet tabel lembar kerja xls office" },
                new[] { "powerpoint", "ppt slide presentasi office" },
                new[] { "whatsapp", "wa chat pesan" },
                new[] { "telegram", "tg chat pesan" },
                new[] { "discord", "dc chat voice game" },
                new[] { "spotify", "musik music lagu audio" },
                new[] { "steam", "game permainan launcher" },
                new[] { "epic games", "game permainan launcher" },
                new[] { "obs", "rekam stream record video" },
                new[] { "photoshop", "ps foto edit gambar adobe" },
                new[] { "illustrator", "ai vektor desain adobe" },
                new[] { "premiere", "pr video edit adobe" },
                new[] { "blender", "3d model render" },
                new[] { "figma", "desain ui ux" },
                new[] { "clock", "jam alarm timer stopwatch" },
                new[] { "calendar", "kalender jadwal tanggal" },
                new[] { "kalender", "calendar jadwal tanggal" },
                new[] { "camera", "kamera foto webcam" },
                new[] { "photos", "foto gambar galeri" },
                new[] { "store", "toko aplikasi microsoft" },
                new[] { "deskmate", "island dock asisten" }
            };

            public static void EnsureIndexed(AppEntry e)
            {
                if (e == null) return;
                string name = e.Name ?? "";
                if (ReferenceEquals(e.IndexedName, name)) return;
                Index(e);
            }

            public static void IndexAll(List<AppEntry> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++) EnsureIndexed(list[i]);
            }

            public static void Index(AppEntry e)
            {
                if (e == null) return;
                string name = e.Name ?? "";
                e.IndexedName = name;
                string lower = name.ToLowerInvariant();
                e.SearchLower = lower;
                e.SearchCharMask = CharMask(lower);

                ulong wordMask = 0;
                var acro = new StringBuilder(8);
                var acroPos = new List<byte>(8);
                bool prevSep = true;
                bool prevLower = false;
                for (int i = 0; i < name.Length; i++)
                {
                    char c = name[i];
                    bool isAlnum = char.IsLetterOrDigit(c);
                    bool isUpper = char.IsUpper(c);
                    bool isWordStart = isAlnum && (prevSep || (prevLower && isUpper));
                    if (isWordStart)
                    {
                        if (i < 64) wordMask |= (1UL << i);
                        if (acro.Length < 16)
                        {
                            acro.Append(char.ToLowerInvariant(c));
                            acroPos.Add((byte)Math.Min(255, i));
                        }
                    }
                    prevSep = !isAlnum;
                    prevLower = char.IsLower(c);
                }
                e.WordMask = wordMask;
                e.SearchAcronym = acro.ToString();
                e.AcronymPos = acroPos.ToArray();

                // Monogram: up to 2 crisp uppercase letters for instant icon fallback
                if (acro.Length >= 2)
                    e.Monogram = (char.ToUpperInvariant(acro[0]).ToString() + char.ToUpperInvariant(acro[1]).ToString());
                else
                {
                    var mono = new StringBuilder(2);
                    for (int i = 0; i < name.Length && mono.Length < 2; i++)
                        if (char.IsLetterOrDigit(name[i])) mono.Append(char.ToUpperInvariant(name[i]));
                    e.Monogram = mono.Length > 0 ? mono.ToString() : "?";
                }

                // Deterministic label hue (0..6) so each app keeps a consistent monogram tint
                uint hash = 2166136261u;
                for (int i = 0; i < lower.Length; i++)
                {
                    hash ^= lower[i];
                    hash *= 16777619u;
                }
                e.MonogramHue = (int)(hash % 7u);

                // Executable / AUMID stem + curated alias tokens
                var tok = new StringBuilder(48);
                if (!string.IsNullOrEmpty(e.Id))
                {
                    string idLow = e.Id.ToLowerInvariant();
                    int bang = idLow.LastIndexOf('!');
                    if (bang >= 0 && bang + 1 < idLow.Length) AppendToken(tok, idLow.Substring(bang + 1));
                    int dot = idLow.IndexOf('.');
                    if (dot >= 0) AppendToken(tok, idLow.Replace('.', ' ').Replace('_', ' '));
                }
                else if (!string.IsNullOrEmpty(e.Target))
                {
                    try
                    {
                        string stem = Path.GetFileNameWithoutExtension(e.Target);
                        if (!string.IsNullOrEmpty(stem)) AppendToken(tok, stem.ToLowerInvariant());
                    }
                    catch (Exception) { }
                }
                for (int i = 0; i < AliasTable.Length; i++)
                {
                    if (lower.IndexOf(AliasTable[i][0], StringComparison.Ordinal) >= 0)
                        AppendToken(tok, AliasTable[i][1]);
                }
                e.SearchTokens = tok.ToString();
            }

            static void AppendToken(StringBuilder sb, string s)
            {
                if (string.IsNullOrEmpty(s)) return;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(s);
            }

            static ulong CharMask(string text)
            {
                ulong mask = 0;
                for (int i = 0; i < text.Length; i++) mask |= 1UL << (text[i] & 63);
                return mask;
            }

            public static int TodayDay()
            {
                return (int)(DateTime.UtcNow - new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalDays;
            }

            public static Dictionary<string, StartUsageStat> LoadUsage(string raw)
            {
                var map = new Dictionary<string, StartUsageStat>(StringComparer.OrdinalIgnoreCase);
                if (string.IsNullOrEmpty(raw)) return map;
                string[] items = raw.Split('|');
                for (int i = 0; i < items.Length; i++)
                {
                    string part = items[i];
                    int eq = part.LastIndexOf('=');
                    if (eq <= 0 || eq + 1 >= part.Length) continue;
                    string key = part.Substring(0, eq);
                    string val = part.Substring(eq + 1);
                    int comma = val.IndexOf(',');
                    int count, day = 0;
                    if (comma > 0)
                    {
                        if (!int.TryParse(val.Substring(0, comma), out count)) continue;
                        int.TryParse(val.Substring(comma + 1), out day);
                    }
                    else if (!int.TryParse(val, out count)) continue;
                    if (count > 0) map[key] = new StartUsageStat { Count = count, LastDay = day };
                }
                return map;
            }

            public static string SaveUsage(Dictionary<string, StartUsageStat> map)
            {
                if (map == null || map.Count == 0) return "";
                // Keep top 96 most relevant entries so settings.ini stays compact
                var list = new List<KeyValuePair<string, StartUsageStat>>(map);
                int today = TodayDay();
                list.Sort(delegate (KeyValuePair<string, StartUsageStat> a, KeyValuePair<string, StartUsageStat> b)
                {
                    int sa = FrecencyBonus(a.Value, today), sb = FrecencyBonus(b.Value, today);
                    return sa != sb ? sb.CompareTo(sa) : b.Value.Count.CompareTo(a.Value.Count);
                });
                var outSb = new StringBuilder(Math.Min(list.Count, 96) * 40);
                int max = Math.Min(list.Count, 96);
                for (int i = 0; i < max; i++)
                {
                    string k = list[i].Key;
                    if (string.IsNullOrEmpty(k) || k.IndexOf('|') >= 0 || k.IndexOf('=') >= 0) continue;
                    if (outSb.Length > 0) outSb.Append('|');
                    outSb.Append(k).Append('=').Append(list[i].Value.Count).Append(',').Append(list[i].Value.LastDay);
                }
                return outSb.ToString();
            }

            public static void RecordLaunch(Dictionary<string, StartUsageStat> map, string key)
            {
                if (map == null || string.IsNullOrEmpty(key)) return;
                StartUsageStat st;
                map.TryGetValue(key, out st);
                st.Count = Math.Min(9999, st.Count + 1);
                st.LastDay = TodayDay();
                map[key] = st;
            }

            public static int FrecencyBonus(StartUsageStat st, int today)
            {
                if (st.Count <= 0) return 0;
                int age = Math.Max(0, today - st.LastDay);
                float decay = age <= 1 ? 1.0f : age <= 7 ? 0.85f : age <= 30 ? 0.65f : 0.45f;
                int bonus = (int)(Math.Log(st.Count + 1.0) * 62.0 * decay);
                return Math.Min(185, bonus);
            }

            public static string UsageKey(AppEntry e)
            {
                if (e == null) return "";
                if (!string.IsNullOrEmpty(e.Target)) return e.Target;
                if (!string.IsNullOrEmpty(e.Uri)) return e.Uri;
                return e.Name ?? "";
            }

            public static void Search(
                List<AppEntry> catalog,
                List<AppEntry> pins,
                Dictionary<string, StartUsageStat> usage,
                string rawQuery,
                List<StartSearchHit> output,
                int maxResults)
            {
                output.Clear();
                if (catalog == null || string.IsNullOrEmpty(rawQuery)) return;
                string q = rawQuery.Trim().ToLowerInvariant();
                if (q.Length == 0) return;

                bool hasSpaces = q.Contains(' ');
                string[] qTokens = hasSpaces ? SplitTokens(q) : null;
                ulong fuzzyMask = !hasSpaces && q.Length >= 2 ? CharMask(q) : 0;
                HashSet<string> pinSet = null;
                if (pins != null && pins.Count > 0)
                {
                    pinSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < pins.Count; i++)
                    {
                        string k = UsageKey(pins[i]);
                        if (k.Length > 0) pinSet.Add(k);
                    }
                }

                int today = TodayDay();
                for (int i = 0; i < catalog.Count; i++)
                {
                    var e = catalog[i];
                    EnsureIndexed(e);
                    string key = UsageKey(e);
                    bool pinned = pinSet != null && key.Length > 0 && pinSet.Contains(key);
                    StartUsageStat st = default(StartUsageStat);
                    if (usage != null && key.Length > 0) usage.TryGetValue(key, out st);
                    int frec = FrecencyBonus(st, today);

                    ulong mask;
                    StartMatchKind kind;
                    int score = ScoreEntry(e, q, qTokens, fuzzyMask, pinned, frec, out mask, out kind);
                    if (score <= 0) continue;

                    output.Add(new StartSearchHit
                    {
                        Entry = e,
                        Score = score,
                        MatchMask = mask,
                        Kind = kind,
                        Pinned = pinned,
                        Launches = st.Count
                    });
                }

                output.Sort(delegate (StartSearchHit a, StartSearchHit b)
                {
                    if (a.Score != b.Score) return b.Score.CompareTo(a.Score);
                    return string.Compare(a.Entry.Name, b.Entry.Name, StringComparison.OrdinalIgnoreCase);
                });

                if (maxResults > 0 && output.Count > maxResults)
                    output.RemoveRange(maxResults, output.Count - maxResults);
            }

            static string[] SplitTokens(string q)
            {
                var list = new List<string>(4);
                int start = 0;
                for (int i = 0; i <= q.Length; i++)
                {
                    if (i == q.Length || q[i] == ' ')
                    {
                        if (i > start) list.Add(q.Substring(start, i - start));
                        start = i + 1;
                    }
                }
                return list.Count > 1 ? list.ToArray() : null;
            }

            static int ScoreEntry(
                AppEntry e,
                string q,
                string[] qTokens,
                ulong fuzzyMask,
                bool pinned,
                int frecencyBonus,
                out ulong mask,
                out StartMatchKind kind)
            {
                mask = 0;
                kind = StartMatchKind.None;
                string lower = e.SearchLower;
                int nLen = lower.Length;
                int qLen = q.Length;
                if (nLen == 0 || qLen == 0) return 0;

                int baseScore = 0;
                int lenPenalty = Math.Min(90, nLen * 2);

                // 1. Exact name match
                if (nLen == qLen && string.Equals(lower, q, StringComparison.Ordinal))
                {
                    baseScore = 1000;
                    mask = RangeMask(0, qLen);
                    kind = StartMatchKind.Exact;
                }
                // 2. Prefix match
                else if (lower.StartsWith(q, StringComparison.Ordinal))
                {
                    baseScore = 860 - lenPenalty;
                    mask = RangeMask(0, qLen);
                    kind = StartMatchKind.Prefix;
                }
                else
                {
                    // 3. Acronym match (e.g. "vsc" -> "Visual Studio Code", "wa" -> "WhatsApp")
                    string acro = e.SearchAcronym;
                    if (qLen >= 2 && acro.Length >= qLen && e.AcronymPos != null)
                    {
                        int ai = acro.IndexOf(q, StringComparison.Ordinal);
                        if (ai == 0)
                        {
                            baseScore = (acro.Length == qLen ? 810 : 760) - Math.Min(50, nLen);
                            mask = AcronymMask(e.AcronymPos, 0, qLen);
                            kind = StartMatchKind.Acronym;
                        }
                        else if (ai > 0)
                        {
                            baseScore = 690 - ai * 12 - Math.Min(50, nLen);
                            mask = AcronymMask(e.AcronymPos, ai, qLen);
                            kind = StartMatchKind.Acronym;
                        }
                    }

                    // 4. Word-boundary prefix & contiguous substring match
                    int at = lower.IndexOf(q, StringComparison.Ordinal);
                    if (at >= 0)
                    {
                        bool wordStart = at < 64 && (e.WordMask & (1UL << at)) != 0;
                        int cand = wordStart
                            ? 720 - Math.Min(70, at * 2) - Math.Min(50, nLen)
                            : 560 - Math.Min(90, at * 3) - Math.Min(50, nLen);
                        if (cand > baseScore)
                        {
                            baseScore = cand;
                            mask = RangeMask(at, qLen);
                            kind = wordStart ? StartMatchKind.WordPrefix : StartMatchKind.Substring;
                        }
                    }

                    // 5. Multi-word token match (out-of-order words, e.g. "code vs" or "studio vis")
                    if (baseScore == 0 && qTokens != null && qTokens.Length > 1)
                    {
                        ulong tokMask = 0;
                        int tokScore = 0;
                        bool allOk = true;
                        for (int t = 0; t < qTokens.Length; t++)
                        {
                            string tk = qTokens[t];
                            int ti = lower.IndexOf(tk, StringComparison.Ordinal);
                            if (ti >= 0)
                            {
                                bool ws = ti < 64 && (e.WordMask & (1UL << ti)) != 0;
                                tokScore += ws ? 170 : 120;
                                tokMask |= RangeMask(ti, tk.Length);
                            }
                            else if (e.SearchTokens.IndexOf(tk, StringComparison.Ordinal) >= 0)
                            {
                                tokScore += 95;
                            }
                            else
                            {
                                allOk = false;
                                break;
                            }
                        }
                        if (allOk)
                        {
                            baseScore = Math.Min(650, 320 + tokScore - Math.Min(50, nLen));
                            mask = tokMask;
                            kind = StartMatchKind.MultiToken;
                        }
                    }

                    // 6. Smart fuzzy subsequence match (e.g. "chrm" -> "Google Chrome", "ntpd" -> "Notepad")
                    if (baseScore == 0 && fuzzyMask != 0 && (e.SearchCharMask & fuzzyMask) == fuzzyMask)
                    {
                        ulong fMask;
                        int fScore = FuzzyScore(lower, e.WordMask, q, out fMask);
                        if (fScore > baseScore)
                        {
                            baseScore = fScore;
                            mask = fMask;
                            kind = StartMatchKind.Fuzzy;
                        }
                    }

                    // 7. Executable / AUMID / bilingual alias match (e.g. "calc", "browser", "terminal")
                    if (baseScore == 0 && e.SearchTokens.Length > 0)
                    {
                        int ti = e.SearchTokens.IndexOf(q, StringComparison.Ordinal);
                        if (ti >= 0)
                        {
                            bool ws = ti == 0 || e.SearchTokens[ti - 1] == ' ';
                            baseScore = (ws ? 490 : 410) - Math.Min(40, nLen);
                            mask = 0;
                            kind = StartMatchKind.Alias;
                        }
                    }
                }

                if (baseScore <= 0) return 0;

                int total = baseScore + frecencyBonus + (pinned ? 35 : 0) - (e.File ? 15 : 0);
                return Math.Max(1, total);
            }

            // Fast word-aware subsequence matcher; rejects noisy scattered hits
            static int FuzzyScore(string text, ulong wordMask, string query, out ulong mask)
            {
                mask = 0;
                int tLen = text.Length, qLen = query.Length;
                if (qLen > tLen) return 0;

                // Quick linear scan reject before scoring
                int qi = 0;
                for (int ti = 0; ti < tLen && qi < qLen; ti++)
                    if (text[ti] == query[qi]) qi++;
                if (qi < qLen) return 0;

                // Try starting from each occurrence of query[0] (prioritizing word starts) and pick the highest-scoring alignment
                int best = 0;
                ulong bestMask = 0;
                int tries = 0;
                for (int start = 0; start <= tLen - qLen && tries < 6; start++)
                {
                    if (text[start] != query[0]) continue;
                    tries++;
                    int score = 260;
                    ulong m = 0;
                    int prev = -2;
                    int streak = 0;
                    int wordHits = 0;
                    int gaps = 0;
                    int idx = start;
                    bool ok = true;

                    for (int k = 0; k < qLen; k++)
                    {
                        char want = query[k];
                        if (k > 0)
                        {
                            // Prefer next consecutive char or next word-start match
                            int found = -1;
                            if (idx < tLen && text[idx] == want) found = idx;
                            else
                            {
                                int firstAny = -1;
                                for (int s = idx; s < tLen; s++)
                                {
                                    if (text[s] != want) continue;
                                    if (firstAny < 0) firstAny = s;
                                    if (s < 64 && (wordMask & (1UL << s)) != 0)
                                    {
                                        // Use word start if not too far past firstAny
                                        if (s - firstAny <= 8) { found = s; break; }
                                    }
                                }
                                if (found < 0) found = firstAny;
                            }
                            if (found < 0) { ok = false; break; }
                            idx = found;
                        }

                        if (idx < 64) m |= (1UL << idx);
                        bool ws = idx < 64 && (wordMask & (1UL << idx)) != 0;
                        if (ws) { score += 32; wordHits++; }
                        if (idx == prev + 1)
                        {
                            streak++;
                            score += 18 + Math.Min(16, streak * 4);
                        }
                        else
                        {
                            streak = 0;
                            if (prev >= 0)
                            {
                                int gap = idx - prev - 1;
                                gaps += gap;
                                score -= Math.Min(40, gap * 5);
                            }
                        }
                        prev = idx;
                        idx++;
                    }

                    if (!ok) continue;
                    // Early-start bonus and tightness check
                    if (start == 0) score += 28;
                    else if (start < 64 && (wordMask & (1UL << start)) != 0) score += 18;
                    else score -= Math.Min(36, start * 2);

                    // Reject ultra-scattered accidental matches (e.g. 2 letters spread across 30 chars with no word hits)
                    if (wordHits == 0 && gaps > qLen * 2 + 2) continue;
                    if (score > best) { best = score; bestMask = m; }
                }

                if (best < 240) return 0;
                mask = bestMask;
                return Math.Min(540, best);
            }

            static ulong RangeMask(int start, int length)
            {
                if (start < 0 || start >= 64 || length <= 0) return 0;
                int end = Math.Min(64, start + length);
                ulong m = 0;
                for (int i = start; i < end; i++) m |= (1UL << i);
                return m;
            }

            static ulong AcronymMask(byte[] pos, int offset, int count)
            {
                if (pos == null) return 0;
                ulong m = 0;
                int end = Math.Min(pos.Length, offset + count);
                for (int i = offset; i < end; i++)
                    if (pos[i] < 64) m |= (1UL << pos[i]);
                return m;
            }

            public static string MatchBadge(StartMatchKind kind)
            {
                switch (kind)
                {
                    case StartMatchKind.Exact: return Lang.T("Persis");
                    case StartMatchKind.Prefix: return Lang.T("Awalan");
                    case StartMatchKind.Acronym: return Lang.T("Akronim");
                    case StartMatchKind.WordPrefix: return Lang.T("Kata");
                    case StartMatchKind.Fuzzy: return Lang.T("Cepat");
                    case StartMatchKind.Alias: return Lang.T("Alias");
                    case StartMatchKind.MultiToken: return Lang.T("Cocok");
                    default: return Lang.T("Cocok");
                }
            }
        }
    }
}
