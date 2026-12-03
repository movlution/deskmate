using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Deskmate
{
    class LyricLine
    {
        public double AtMs;
        public string Text;
    }

    enum LyricState { Loading, Synced, Plain, Missing, Failed }

    class Lyrics
    {
        public string Key;
        public string Source = "";
        public LyricState State;
        public List<LyricLine> Lines = new List<LyricLine>();
        public DateTime FailedUtc;
        public int Fails;
        // User shift already added to AtMs
        public double Shift;

        // Line sung at posMs, or -1
        public int IndexAt(double posMs)
        {
            int lo = 0, hi = Lines.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (Lines[mid].AtMs <= posMs) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return found;
        }

        // LRC lacks end times; estimate from text
        public double SungUntil(int i)
        {
            double start = Lines[i].AtMs;
            double next = i + 1 < Lines.Count ? Lines[i + 1].AtMs : start + 6000;
            double estimate = Math.Max(1400, Lines[i].Text.Length * 115 + 800);
            return start + Math.Min(next - start, estimate);
        }

        public double NextAt(int i) { return i + 1 < Lines.Count ? Lines[i + 1].AtMs : double.MaxValue; }
    }

    // LRCLIB -> LyricsPlus -> NetEase -> KuGou; title, artist, album, duration only
    class LyricsService
    {
        public event Action<Lyrics> Ready;

        readonly Dictionary<string, Lyrics> memory = new Dictionary<string, Lyrics>();
        readonly Dictionary<string, DateTime> firstSeen = new Dictionary<string, DateTime>();
        readonly Dictionary<string, long> activeSeq = new Dictionary<string, long>();
        long nextSeq;

        static readonly string CacheDir = Path.Combine(Settings.Dir, "lyrics");
        readonly string cacheDir;
        readonly Func<string, Dictionary<string, string>, int, WebResult> transport;
        readonly Action<int> sleep;
        readonly Func<DateTime> utcNow;

        const int DefaultTimeoutMs = 7000;
        const int LyricsPlusTimeoutMs = 6000;
        static readonly int[] StandardRetryMs = { 800 };

        public LyricsService() : this(null, null, null, null) { }

        internal LyricsService(
            string cacheDir,
            Func<string, Dictionary<string, string>, int, WebResult> transport = null,
            Action<int> sleep = null,
            Func<DateTime> utcNow = null)
        {
            this.cacheDir = string.IsNullOrEmpty(cacheDir) ? CacheDir : cacheDir;
            this.transport = transport ?? DefaultTransport;
            this.sleep = sleep ?? Thread.Sleep;
            this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        static WebResult DefaultTransport(string url, Dictionary<string, string> headers, int timeoutMs)
        {
            return Web.Send("GET", url, headers, null, timeoutMs);
        }

        long NextSeq(string key)
        {
            if (activeSeq.Count > 64) activeSeq.Clear();
            long seq = ++nextSeq;
            activeSeq[key] = seq;
            return seq;
        }

        public Lyrics Get(MediaInfo m)
        {
            if (m == null || !m.Present || string.IsNullOrEmpty(m.Title)) return null;
            Lyrics l;
            int fails;
            long reqSeq;
            lock (memory)
            {
                var now = utcNow();
                if (memory.TryGetValue(m.Key, out l))
                {
                    // Busy server: 10, 20, 40 s, up to 2 min
                    double wait = Math.Min(120, 10 * Math.Pow(2, Math.Max(0, l.Fails - 1)));
                    bool retry = l.State == LyricState.Failed && (now - l.FailedUtc).TotalSeconds > wait;
                    if (!retry) return l;
                }
                // Ads and podcasts: no point asking
                if (m.DurationMs > 0 && (m.DurationMs < 31000 || m.DurationMs > 15 * 60000))
                {
                    firstSeen.Remove(m.Key);
                    l = new Lyrics { Key = m.Key, State = LyricState.Missing };
                    memory[m.Key] = l;
                    return l;
                }
                if (m.DurationMs <= 0)
                {
                    // Wait up to 2s on first sight so players emitting duration slightly late still get exact-duration lookup
                    if (l == null)
                    {
                        DateTime seenAt;
                        if (!firstSeen.TryGetValue(m.Key, out seenAt))
                        {
                            if (firstSeen.Count > 64) firstSeen.Clear();
                            firstSeen[m.Key] = now;
                            return null;
                        }
                        if ((now - seenAt).TotalSeconds < 2) return null;
                    }
                    firstSeen.Remove(m.Key);
                }
                else
                {
                    firstSeen.Remove(m.Key);
                }
                fails = l != null && l.State == LyricState.Failed ? l.Fails : 0;
                if (memory.Count > 24) memory.Clear(); // disk cache keeps the rest
                l = new Lyrics { Key = m.Key, State = LyricState.Loading };
                memory[m.Key] = l;
                reqSeq = NextSeq(m.Key);
            }
            QueueFetch(m, fails, reqSeq, false);
            return l;
        }

        public Lyrics Refresh(MediaInfo m)
        {
            if (m == null || !m.Present || string.IsNullOrEmpty(m.Title)) return null;
            Lyrics l;
            long reqSeq;
            lock (memory)
            {
                firstSeen.Remove(m.Key);
                if (m.DurationMs > 0 && (m.DurationMs < 31000 || m.DurationMs > 15 * 60000))
                {
                    l = new Lyrics { Key = m.Key, State = LyricState.Missing };
                    memory[m.Key] = l;
                    return l;
                }
                if (memory.Count > 24) memory.Clear();
                l = new Lyrics { Key = m.Key, State = LyricState.Loading };
                memory[m.Key] = l;
                reqSeq = NextSeq(m.Key);
            }
            QueueFetch(m, 0, reqSeq, true);
            return l;
        }

        void QueueFetch(MediaInfo m, int prevFails, long reqSeq, bool bypassCache)
        {
            string key = m.Key, title = m.Title ?? "", artist = m.Artist ?? "", album = m.Album ?? "";
            double duration = m.DurationMs;
            ThreadPool.QueueUserWorkItem(delegate
            {
                var result = Fetch(key, title, artist, album, duration, bypassCache);
                if (result.State == LyricState.Failed) result.Fails = prevFails + 1;
                bool current;
                lock (memory)
                {
                    long active;
                    current = !activeSeq.TryGetValue(key, out active) || active == reqSeq;
                    if (current)
                    {
                        activeSeq.Remove(key);
                        memory[key] = result;
                    }
                }
                if (current)
                {
                    var h = Ready;
                    if (h != null) h(result);
                }
            });
        }

        internal Lyrics Fetch(string key, string rawTitle, string rawArtist, string rawAlbum, double durationMs, bool bypassCache)
        {
            var result = new Lyrics { Key = key, State = LyricState.Missing };
            string title, artist;
            Clean(rawTitle, rawArtist, out title, out artist);
            // No artist: a clip or recording, not a song
            if (artist.Length == 0 || title.Length == 0) return result;

            string album = (rawAlbum ?? "").Trim();
            string primaryArtist = PrimaryArtist(artist);
            string stem = Path.Combine(cacheDir, Hash((artist + "|" + title).ToLowerInvariant()));
            string lrcFile = stem + ".lrc", plainFile = stem + ".plain", legacyPlainFile = stem + ".txt";

            try
            {
                string cachedPlain = null;
                if (!bypassCache)
                {
                    if (File.Exists(lrcFile))
                    {
                        string cachedLrc = File.ReadAllText(lrcFile, Encoding.UTF8);
                        var parsed = Parse(cachedLrc);
                        if (parsed.Count > 0)
                        {
                            result.Lines = parsed;
                            result.Source = ExtractSourceTag(cachedLrc);
                            result.State = LyricState.Synced;
                            return result;
                        }
                    }
                    if (File.Exists(plainFile))
                    {
                        string text = File.ReadAllText(plainFile, Encoding.UTF8);
                        if (text.Trim().Length > 0)
                        {
                            if ((utcNow() - File.GetLastWriteTimeUtc(plainFile)).TotalDays < 7)
                            {
                                FillPlain(result, text, "");
                                return result;
                            }
                            cachedPlain = text;
                        }
                    }
                    if (cachedPlain == null && File.Exists(legacyPlainFile))
                    {
                        string text = File.ReadAllText(legacyPlainFile, Encoding.UTF8);
                        if (text.Trim().Length > 0) cachedPlain = text;
                    }
                }

                int dur = durationMs > 0 ? (int)Math.Round(durationMs / 1000.0) : 0;
                string lrc = null, source = "", plain = null, plainSource = "";
                List<string> errors = null;

                // 1. LRCLIB
                try
                {
                    QueryLrclib(title, artist, primaryArtist, album, dur, ref lrc, ref plain);
                    if (lrc != null) source = "LRCLIB";
                    if (plain != null) plainSource = "LRCLIB";
                }
                catch (Exception ex) { AddError(ref errors, ex); }

                // 2. LyricsPlus / KPOE
                if (lrc == null)
                {
                    try
                    {
                        lrc = QueryLyricsPlus(title, artist, primaryArtist, album, dur);
                        if (lrc != null) source = "LyricsPlus";
                    }
                    catch (Exception ex) { AddError(ref errors, ex); }
                }

                // 3. NetEase Cloud Music
                if (lrc == null)
                {
                    try
                    {
                        lrc = QueryNetEase(title, artist, primaryArtist, dur);
                        if (lrc != null) source = "NetEase";
                    }
                    catch (Exception ex) { AddError(ref errors, ex); }
                }

                // 4. KuGou
                if (lrc == null)
                {
                    try
                    {
                        lrc = QueryKuGou(title, artist, primaryArtist, dur);
                        if (lrc != null) source = "KuGou";
                    }
                    catch (Exception ex) { AddError(ref errors, ex); }
                }

                if (lrc != null)
                {
                    var parsed = Parse(lrc);
                    if (parsed.Count > 0)
                    {
                        if (errors != null && errors.Count > 0)
                            Log.Write("lyrics '" + artist + " - " + title + "': " + string.Join("; ", errors.ToArray()) + " · " + source);
                        Directory.CreateDirectory(cacheDir);
                        File.WriteAllText(lrcFile, WithSourceTag(lrc, source), new UTF8Encoding(false));
                        TryDelete(plainFile);
                        TryDelete(legacyPlainFile);
                        result.Lines = parsed;
                        result.Source = source;
                        result.State = LyricState.Synced;
                        return result;
                    }
                }

                if (plain != null)
                {
                    if (errors != null && errors.Count > 0)
                        Log.Write("lyrics '" + artist + " - " + title + "': " + string.Join("; ", errors.ToArray()) + " · plain");
                    Directory.CreateDirectory(cacheDir);
                    File.WriteAllText(plainFile, plain, new UTF8Encoding(false));
                    TryDelete(legacyPlainFile);
                    if (bypassCache) TryDelete(lrcFile);
                    FillPlain(result, plain, plainSource);
                    return result;
                }

                if (!bypassCache && cachedPlain != null)
                {
                    if (errors != null && errors.Count > 0)
                        Log.Write("lyrics '" + artist + " - " + title + "': " + string.Join("; ", errors.ToArray()) + " · cached plain");
                    Directory.CreateDirectory(cacheDir);
                    File.WriteAllText(plainFile, cachedPlain, new UTF8Encoding(false));
                    TryDelete(legacyPlainFile);
                    FillPlain(result, cachedPlain, "");
                    return result;
                }

                if (errors != null && errors.Count > 0)
                {
                    Log.Write("lyrics '" + artist + " - " + title + "': " + string.Join("; ", errors.ToArray()));
                    result.State = LyricState.Failed;
                    result.FailedUtc = utcNow();
                }
            }
            catch (Exception ex)
            {
                Log.Write("lyrics '" + artist + " - " + title + "': " + ex.Message);
                result.State = LyricState.Failed;
                result.FailedUtc = utcNow();
            }
            return result;
        }

        static void AddError(ref List<string> errors, Exception ex)
        {
            if (errors == null) errors = new List<string>();
            errors.Add(ex.Message);
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception) { }
        }

        static void FillPlain(Lyrics result, string plain, string source)
        {
            // Untimed: panel only, no karaoke
            result.Lines.Clear();
            foreach (var line in plain.Replace("\r", "").Split('\n'))
                result.Lines.Add(new LyricLine { AtMs = -1, Text = line.Trim() });
            if (result.Lines.Count > 0)
            {
                result.Source = source ?? "";
                result.State = LyricState.Plain;
            }
        }

        WebResult HttpGet(string url, int timeoutMs, int[] retryMs, Dictionary<string, string> headers = null)
        {
            var r = transport(url, headers, timeoutMs);
            if (retryMs != null)
            {
                for (int i = 0; i < retryMs.Length && (r.Status == 0 || r.Status == 429 || r.Status >= 500); i++)
                {
                    sleep(retryMs[i]);
                    r = transport(url, headers, timeoutMs);
                }
            }
            return r;
        }

        // Provider 1: LRCLIB

        object AskLrclib(string url)
        {
            var r = HttpGet(url, DefaultTimeoutMs, StandardRetryMs);
            if (r.Status == 404 || r.Status == 400) return null;
            if (!r.Ok) throw new Exception("LRCLIB " + r.Status + " " + Fmt.OneLine(r.Body, 80));
            return Json.Parse(r.Body);
        }

        static string LrclibGetUrl(string title, string artist, string album, int dur)
        {
            var sb = new StringBuilder("https://lrclib.net/api/get?track_name=");
            sb.Append(Uri.EscapeDataString(title));
            sb.Append("&artist_name=").Append(Uri.EscapeDataString(artist));
            if (album.Length > 0) sb.Append("&album_name=").Append(Uri.EscapeDataString(album));
            if (dur > 0) sb.Append("&duration=").Append(dur.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        void QueryLrclib(string title, string artist, string primaryArtist, string album, int dur, ref string lrc, ref string plain)
        {
            object exact = AskLrclib(LrclibGetUrl(title, artist, album, dur));
            if (exact == null && album.Length > 0)
                exact = AskLrclib(LrclibGetUrl(title, artist, "", dur));
            if (exact == null && primaryArtist.Length > 0)
                exact = AskLrclib(LrclibGetUrl(title, primaryArtist, "", dur));

            if (exact != null && !IsInstrumental(exact) && LrclibExactMatches(exact, title, artist, primaryArtist, dur))
            {
                string s = Synced(exact);
                if (s != null && Parse(s).Count > 0) lrc = s;
                if (plain == null) plain = Plain(exact);
            }

            if (lrc != null) return;

            var urls = new List<string>(3);
            urls.Add("https://lrclib.net/api/search?track_name=" + Uri.EscapeDataString(title) + "&artist_name=" + Uri.EscapeDataString(artist));
            if (primaryArtist.Length > 0)
                urls.Add("https://lrclib.net/api/search?track_name=" + Uri.EscapeDataString(title) + "&artist_name=" + Uri.EscapeDataString(primaryArtist));
            string qArtist = primaryArtist.Length > 0 ? primaryArtist : artist;
            urls.Add("https://lrclib.net/api/search?q=" + Uri.EscapeDataString((qArtist + " " + title).Trim()));

            foreach (var url in urls)
            {
                if (lrc != null) break;
                var items = AskLrclib(url) as object[];
                lrc = BestLrclib(items, title, artist, primaryArtist, dur, true);
                if (plain == null) plain = BestLrclib(items, title, artist, primaryArtist, dur, false);
            }
        }

        static bool IsInstrumental(object item)
        {
            var d = item as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue("instrumental", out v) && v is bool && (bool)v;
        }

        static bool LrclibExactMatches(object item, string title, string artist, string primaryArtist, int dur)
        {
            string itemTitle = Json.Str(item, "trackName");
            if (itemTitle.Length == 0) itemTitle = Json.Str(item, "name");
            string itemArtist = Json.Str(item, "artistName");
            if (itemTitle.Length > 0 && !TitleMatches(itemTitle, title)) return false;
            if (itemArtist.Length > 0 && !ArtistMatches(itemArtist, artist, primaryArtist)) return false;
            if (dur > 0)
            {
                double itemDur = Json.Num(item, "duration", 0);
                if (itemDur > 0 && Math.Abs(itemDur - dur) > 15) return false;
            }
            return true;
        }

        static string Synced(object item)
        {
            string s = Json.Str(item, "syncedLyrics");
            return s.Trim().Length > 0 ? s : null;
        }

        static string Plain(object item)
        {
            string s = Json.Str(item, "plainLyrics");
            return s.Trim().Length > 0 ? s : null;
        }

        // Tight duration + title/artist match wins; other edits drift
        static string BestLrclib(object[] items, string title, string artist, string primaryArtist, int durationSec, bool synced)
        {
            if (items == null || items.Length == 0) return null;
            string wantBare = Bare(title);
            string bestTight = null, bestRelaxed = null;
            double bestTightGap = double.MaxValue, bestRelaxedGap = double.MaxValue;
            bool bestTightStrong = false;

            foreach (var item in items)
            {
                if (IsInstrumental(item)) continue;
                string text = synced ? Synced(item) : Plain(item);
                if (text == null) continue;
                if (synced && Parse(text).Count == 0) continue;

                string itemTitle = Json.Str(item, "trackName");
                if (itemTitle.Length == 0) itemTitle = Json.Str(item, "name");
                string itemArtist = Json.Str(item, "artistName");
                if (!TitleMatches(itemTitle, title) || !ArtistMatches(itemArtist, artist, primaryArtist)) continue;

                bool strong = wantBare.Length > 0 && Bare(itemTitle) == wantBare;

                if (durationSec > 0)
                {
                    double itemDur = Json.Num(item, "duration", -1);
                    double gap = itemDur > 0 ? Math.Abs(itemDur - durationSec) : 9;
                    if (gap <= 8)
                    {
                        if (bestTight == null || gap < bestTightGap - 0.001 || (Math.Abs(gap - bestTightGap) <= 0.001 && strong && !bestTightStrong))
                        {
                            bestTight = text;
                            bestTightGap = gap;
                            bestTightStrong = strong;
                        }
                    }
                    else if (gap <= 15 && strong)
                    {
                        if (bestRelaxed == null || gap < bestRelaxedGap)
                        {
                            bestRelaxed = text;
                            bestRelaxedGap = gap;
                        }
                    }
                }
                else
                {
                    if (strong)
                    {
                        if (bestTight == null) bestTight = text;
                    }
                    else
                    {
                        if (bestRelaxed == null) bestRelaxed = text;
                    }
                }
            }
            return bestTight ?? bestRelaxed;
        }

        // Provider 2: LyricsPlus / KPOE

        string QueryLyricsPlus(string title, string artist, string primaryArtist, string album, int dur)
        {
            string lrc = FetchLyricsPlus(title, artist, album, dur);
            if (lrc == null && primaryArtist.Length > 0)
                lrc = FetchLyricsPlus(title, primaryArtist, album, dur);
            return lrc;
        }

        string FetchLyricsPlus(string title, string artistArg, string album, int dur)
        {
            var sb = new StringBuilder("https://lyricsplus.binimum.org/v2/lyrics/get?title=");
            sb.Append(Uri.EscapeDataString(title));
            sb.Append("&artist=").Append(Uri.EscapeDataString(artistArg));
            if (album.Length > 0) sb.Append("&album=").Append(Uri.EscapeDataString(album));
            if (dur > 0) sb.Append("&duration=").Append(dur.ToString(CultureInfo.InvariantCulture));
            var r = HttpGet(sb.ToString(), LyricsPlusTimeoutMs, null);
            if (r.Status == 404 || r.Status == 400) return null;
            if (!r.Ok) throw new Exception("LyricsPlus " + r.Status + " " + Fmt.OneLine(r.Body, 80));
            return ParseLyricsPlus(Json.Parse(r.Body), title);
        }

        internal static string ParseLyricsPlus(object root, string title)
        {
            if (root == null) return null;
            var meta = Json.Obj(root, "metadata");
            if (meta != null)
            {
                string metaTitle = Json.Str(meta, "title");
                if (metaTitle.Length > 0 && !TitleMatches(metaTitle, title)) return null;
            }
            var items = Json.Arr(root, "lyrics");
            if (items == null || items.Length == 0) return null;
            var lrc = new StringBuilder();
            int nonEmpty = 0;
            double maxMs = 0;
            foreach (var item in items)
            {
                double ms = Json.Num(item, "time", -1);
                if (ms < 0) ms = Json.Num(item, "timeMs", -1);
                if (ms < 0) ms = Json.Num(item, "startTimeMs", -1);
                if (ms < 0) continue;
                string text = Json.Str(item, "text").Replace("\r", " ").Replace("\n", " ").Trim();
                if (text.Length > 0) nonEmpty++;
                if (ms > maxMs) maxMs = ms;
                lrc.Append(FormatStamp(ms)).Append(text).Append('\n');
            }
            if (nonEmpty < 3 || maxMs <= 0) return null;
            return lrc.ToString();
        }

        static string FormatStamp(double ms)
        {
            if (ms < 0) ms = 0;
            int totalCs = (int)Math.Round(ms / 10.0);
            int min = totalCs / 6000;
            int rem = totalCs % 6000;
            int sec = rem / 100;
            int cs = rem % 100;
            return string.Format(CultureInfo.InvariantCulture, "[{0:00}:{1:00}.{2:00}]", min, sec, cs);
        }

        // Provider 3: NetEase Cloud Music

        string QueryNetEase(string title, string artist, string primaryArtist, int dur)
        {
            if (artist.Length == 0) return null;
            long id = FindNetEaseSong(title, artist, artist, primaryArtist, dur);
            if (id <= 0 && primaryArtist.Length > 0)
                id = FindNetEaseSong(title, primaryArtist, artist, primaryArtist, dur);
            if (id <= 0) return null;

            var r = HttpGet("https://music.163.com/api/song/lyric?id=" + id.ToString(CultureInfo.InvariantCulture) + "&lv=1", DefaultTimeoutMs, StandardRetryMs);
            if (!r.Ok) throw new Exception("NetEase " + r.Status);
            string lrc = Json.Str(Json.Obj(Json.Parse(r.Body), "lrc"), "lyric");
            if (lrc.Length == 0 || lrc.IndexOf("纯音乐", StringComparison.Ordinal) >= 0) return null;
            string cleaned = CleanLrcLines(lrc, false, title, artist, primaryArtist);
            return Parse(cleaned).Count > 0 ? cleaned : null;
        }

        long FindNetEaseSong(string title, string queryArtist, string targetArtist, string primaryArtist, int dur)
        {
            var r = HttpGet("https://music.163.com/api/search/get?s=" + Uri.EscapeDataString(queryArtist + " " + title) + "&type=1&limit=10", DefaultTimeoutMs, StandardRetryMs);
            if (!r.Ok) throw new Exception("NetEase " + r.Status);
            var songs = Json.Arr(Json.Obj(Json.Parse(r.Body), "result"), "songs");
            if (songs == null || songs.Length == 0) return 0;

            string wantBare = Bare(title);
            bool bestExact = false;
            double bestGap = double.MaxValue;
            long bestId = 0;
            foreach (var s in songs)
            {
                long id = (long)Json.Num(s, "id", 0);
                if (id <= 0) continue;
                string name = Json.Str(s, "name");
                if (!TitleMatches(name, title)) continue;

                bool artistOk = false;
                var artists = Json.Arr(s, "artists");
                if (artists != null)
                {
                    foreach (var a in artists)
                    {
                        if (ArtistMatches(Json.Str(a, "name"), targetArtist, primaryArtist))
                        {
                            artistOk = true;
                            break;
                        }
                    }
                }
                if (!artistOk) continue;

                double gap = 0;
                if (dur > 0)
                {
                    double songDur = Json.Num(s, "duration", 0) / 1000.0;
                    if (songDur <= 0) continue;
                    gap = Math.Abs(songDur - dur);
                    if (gap > 12) continue;
                }

                bool exact = wantBare.Length > 0 && Bare(name) == wantBare;
                if (bestId == 0 || (exact && !bestExact) || (exact == bestExact && gap < bestGap))
                {
                    bestId = id;
                    bestExact = exact;
                    bestGap = gap;
                }
            }
            return bestId;
        }

        // Provider 4: KuGou

        string QueryKuGou(string title, string artist, string primaryArtist, int dur)
        {
            if (artist.Length == 0) return null;
            string id, accesskey;
            if (!FindKuGouCandidate(title, artist, artist, primaryArtist, dur, out id, out accesskey) && primaryArtist.Length > 0)
                FindKuGouCandidate(title, primaryArtist, artist, primaryArtist, dur, out id, out accesskey);
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(accesskey)) return null;

            string dlUrl = "https://lyrics.kugou.com/download?ver=1&client=pc&id=" + Uri.EscapeDataString(id) +
                           "&accesskey=" + Uri.EscapeDataString(accesskey) + "&fmt=lrc&charset=utf8";
            var r = HttpGet(dlUrl, DefaultTimeoutMs, StandardRetryMs);
            if (!r.Ok) throw new Exception("KuGou " + r.Status);
            string b64 = Json.Str(Json.Parse(r.Body), "content");
            if (b64.Length == 0) return null;

            byte[] bytes;
            try { bytes = Convert.FromBase64String(b64); }
            catch (FormatException) { return null; }
            string lrc = Encoding.UTF8.GetString(bytes);
            if (lrc.Length > 0 && lrc[0] == '\uFEFF') lrc = lrc.Substring(1);
            string cleaned = CleanLrcLines(lrc, true, title, artist, primaryArtist);
            var parsed = Parse(cleaned);
            if (parsed.Count < 3) return null;
            int nonEmpty = 0;
            foreach (var line in parsed) if (line.Text.Length > 0) nonEmpty++;
            return nonEmpty > 0 ? cleaned : null;
        }

        bool FindKuGouCandidate(string title, string queryArtist, string targetArtist, string primaryArtist, int dur, out string bestId, out string bestKey)
        {
            bestId = null;
            bestKey = null;
            string url = "https://lyrics.kugou.com/search?ver=1&man=yes&client=pc&keyword=" + Uri.EscapeDataString(queryArtist + " - " + title) +
                         (dur > 0 ? "&duration=" + (dur * 1000L).ToString(CultureInfo.InvariantCulture) : "");
            var r = HttpGet(url, DefaultTimeoutMs, StandardRetryMs);
            if (!r.Ok) throw new Exception("KuGou " + r.Status);
            var candidates = Json.Arr(Json.Parse(r.Body), "candidates");
            if (candidates == null || candidates.Length == 0) return false;

            string wantBare = Bare(title);
            double bestGap = double.MaxValue;
            double bestScore = double.MinValue;

            foreach (var c in candidates)
            {
                string id = Json.Str(c, "id");
                string key = Json.Str(c, "accesskey");
                if (id.Length == 0 || key.Length == 0) continue;

                string song = Json.Str(c, "song");
                string singer = Json.Str(c, "singer").Trim();
                double gap = 0;
                if (dur > 0)
                {
                    double candDurMs = Json.Num(c, "duration", 0);
                    if (candDurMs <= 0) continue;
                    gap = Math.Abs(candDurMs / 1000.0 - dur);
                    if (gap > 10) continue;
                }

                if (singer.Length == 0)
                {
                    if (dur <= 0 || gap > 5 || wantBare.Length == 0 || Bare(song) != wantBare) continue;
                }
                else
                {
                    if (!TitleMatches(song, title) || !ArtistMatches(singer, targetArtist, primaryArtist)) continue;
                }

                double score = Json.Num(c, "score", 0);
                if (bestId == null || gap < bestGap - 0.001 || (Math.Abs(gap - bestGap) <= 0.001 && score > bestScore))
                {
                    bestId = id;
                    bestKey = key;
                    bestGap = gap;
                    bestScore = score;
                }
            }
            return bestId != null;
        }

        // LRC cleaning, source tag, and parsing

        static readonly Regex Stamp = new Regex(@"\[(\d+):(\d+(?:[.:]\d+)?)\]");
        static readonly Regex OffsetTag = new Regex(@"\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase);
        static readonly Regex SourceTag = new Regex(@"^\s*\[x-deskmate-source:\s*([^\]]+?)\s*\]\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        static readonly Regex Credit = new Regex(
            @"^(?:(?:作词|作曲|编曲|制作人|监制|混音|母带|录音|和声|吉他|贝斯|鼓|键盘|弦乐|出品|发行|词|曲)|(?:lyrics|composed|written|arranged|produced|mixed|mastered)\s+by)\s*[:：]",
            RegexOptions.IgnoreCase);

        static string CleanLrcLines(string lrc, bool stripHeader, string title, string artist, string primaryArtist)
        {
            var sb = new StringBuilder();
            bool sawLyric = false;
            foreach (var raw in lrc.Replace("\r", "").Split('\n'))
            {
                string trimmed = raw.Trim();
                if (trimmed.Length == 0) continue;
                var ms = Stamp.Matches(raw);
                if (ms.Count == 0)
                {
                    if (OffsetTag.IsMatch(trimmed)) sb.Append(trimmed).Append('\n');
                    continue;
                }
                var last = ms[ms.Count - 1];
                string text = raw.Substring(last.Index + last.Length).Trim();
                if (Credit.IsMatch(text))
                {
                    var om = OffsetTag.Match(raw);
                    if (om.Success) sb.Append(om.Value).Append('\n');
                    continue;
                }
                if (stripHeader && !sawLyric && MinStampMs(ms) <= 1000 && IsTitleArtistHeader(text, title, artist, primaryArtist))
                {
                    var om = OffsetTag.Match(raw);
                    if (om.Success) sb.Append(om.Value).Append('\n');
                    continue;
                }
                if (text.Length > 0) sawLyric = true;
                sb.Append(raw).Append('\n');
            }
            return sb.ToString();
        }

        static double MinStampMs(MatchCollection ms)
        {
            double best = double.MaxValue;
            foreach (Match m in ms)
            {
                double min = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                double sec = double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
                double at = (min * 60 + sec) * 1000;
                if (at < best) best = at;
            }
            return best;
        }

        static bool IsTitleArtistHeader(string text, string title, string artist, string primaryArtist)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (Match m in Regex.Matches(text, @"\s+[-–—]\s+"))
            {
                string left = text.Substring(0, m.Index).Trim();
                string right = text.Substring(m.Index + m.Length).Trim();
                if ((TitleMatches(left, title) && ArtistMatches(right, artist, primaryArtist)) ||
                    (ArtistMatches(left, artist, primaryArtist) && TitleMatches(right, title)))
                    return true;
            }
            foreach (Match m in Regex.Matches(text, @"[-–—]"))
            {
                string left = text.Substring(0, m.Index).Trim();
                string right = text.Substring(m.Index + m.Length).Trim();
                if (left.Length == 0 || right.Length == 0) continue;
                if ((TitleMatches(left, title) && ArtistMatches(right, artist, primaryArtist)) ||
                    (ArtistMatches(left, artist, primaryArtist) && TitleMatches(right, title)))
                    return true;
            }
            return false;
        }

        internal static string ExtractSourceTag(string lrc)
        {
            if (string.IsNullOrEmpty(lrc)) return "";
            var m = SourceTag.Match(lrc);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        internal static string WithSourceTag(string lrc, string source)
        {
            string body = lrc ?? "";
            var sb = new StringBuilder(body.Length + 32);
            if (!string.IsNullOrEmpty(source))
                sb.Append("[x-deskmate-source:").Append(source.Trim()).Append("]\n");
            foreach (var raw in body.Replace("\r", "").Split('\n'))
            {
                if (SourceTag.IsMatch(raw)) continue;
                sb.Append(raw).Append('\n');
            }
            while (sb.Length > 1 && sb[sb.Length - 1] == '\n' && sb[sb.Length - 2] == '\n') sb.Length--;
            return sb.ToString();
        }

        internal static List<LyricLine> Parse(string lrc)
        {
            var lines = new List<LyricLine>();
            if (string.IsNullOrEmpty(lrc)) return lines;
            double offsetMs = 0;
            var om = OffsetTag.Match(lrc);
            if (om.Success)
            {
                long parsed;
                if (long.TryParse(om.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    offsetMs = Math.Max(-30000L, Math.Min(30000L, parsed));
            }
            foreach (var raw in lrc.Replace("\r", "").Split('\n'))
            {
                var ms = Stamp.Matches(raw);
                if (ms.Count == 0) continue;
                var last = ms[ms.Count - 1];
                string text = raw.Substring(last.Index + last.Length).Trim();
                foreach (Match m in ms)
                {
                    double min = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    double sec = double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
                    double rawAtMs = (min * 60 + sec) * 1000;
                    // Standard LRC offset: positive shifts lyrics earlier, negative shifts later
                    lines.Add(new LyricLine { AtMs = Math.Max(0, rawAtMs - offsetMs), Text = text });
                }
            }
            lines.Sort((a, b) => a.AtMs.CompareTo(b.AtMs));
            return lines;
        }

        // Title and artist cleaning + matching

        static readonly Regex Noise = new Regex(
            @"official|video|audio|lyric|lirik|\bmv\b|m/v|\bhd\b|\b4k\b|visuali[sz]er|remaster|explicit|live session|radio\s+edit|(?:single|album|clean)\s+version|^(?:mono|stereo)(?:\s+(?:mix|version))?$|^from\s+[""'“]",
            RegexOptions.IgnoreCase);
        static readonly Regex DashSuffix = new Regex(
            @"\s+[-–—]\s+(?:" +
            @"(?:\d{4}\s+)?(?:digital\s+)?remaster(?:ed)?(?:\s+(?:\d{4}|version|mix|mono|stereo))*|" +
            @"radio\s+edit|" +
            @"(?:single|album|clean|explicit)\s+version|" +
            @"official\s+(?:music\s+|lyric\s+)?(?:audio|video)|" +
            @"lyric\s+video|" +
            @"music\s+video|" +
            @"explicit|clean|" +
            @"(?:mono|stereo)(?:\s+(?:mix|version|remaster(?:ed)?))?|" +
            @"from\s+[""'“].*" +
            @")$",
            RegexOptions.IgnoreCase);
        static readonly Regex ArtistSplit = new Regex(@"(?:[,;]\s*|\s+(?:&|feat\.?|ft\.?|featuring|with|x|×)\s+)", RegexOptions.IgnoreCase);
        static readonly Regex BareBrackets = new Regex(@"\s*[\(\[【][^\)\]】]*[\)\]】]");
        static readonly Regex BareFeat = new Regex(@"(?i)\s+(?:ft\.?|feat\.?|featuring)\s+.*$");
        static readonly Regex TitleSep = new Regex(@"\s+[-–—:/]\s+");
        static readonly Regex EditionTail = new Regex(
            @"^(?:\d{4}\s+)?(?:digital\s+)?(?:remaster|remix|radio|single|album|clean|explicit|mono|stereo|deluxe|bonus|extended|original|soundtrack|ost|theme|live|acoustic|unplugged|version|ver\.?|edit|mix|from\s+[""'“])",
            RegexOptions.IgnoreCase);
        static readonly Regex NumberedPart = new Regex(@"^(?:pt\.?|part|vol\.?|chapter|ch\.?|act)\s*\d+", RegexOptions.IgnoreCase);
        static readonly Regex InstrumentalHint = new Regex(@"\b(?:instrumental|karaoke|off\s*vocal)\b|纯音乐|伴奏", RegexOptions.IgnoreCase);
        static readonly Regex ArtistPartSplit = new Regex(@"(?:[,;/、／\(\)\[\]（）]\s*|\s+(?:&|and|feat\.?|ft\.?|featuring|with|x|×)\s+)", RegexOptions.IgnoreCase);
        static readonly Regex LeadingThe = new Regex(@"^the\s+", RegexOptions.IgnoreCase);

        static string StripDashNoise(string s)
        {
            string t = (s ?? "").Trim();
            while (true)
            {
                string next = DashSuffix.Replace(t, "").Trim();
                if (next == t || next.Length == 0) break;
                t = next;
            }
            return t;
        }

        // YouTube-style titles into artist + title, plus edition/noise cleanup
        internal static void Clean(string rawTitle, string rawArtist, out string title, out string artist)
        {
            string t = rawTitle ?? "", a = (rawArtist ?? "").Trim();
            t = Regex.Replace(t, @"\s*[\(\[【]([^\)\]】]*)[\)\]】]", m => Noise.IsMatch(m.Groups[1].Value) ? "" : m.Value);
            t = Regex.Replace(t, @"\s+\|.*$", "");
            t = StripDashNoise(t);
            bool channel = a.Length == 0 || Regex.IsMatch(a, @"(?i)(vevo|\s-\s*topic|official|records|music|channel|\btv)$|^official");
            var dash = Regex.Match(t, @"^(.+?)\s+[-–—]\s+(.+)$");
            // "NoDoubt" channel, "No Doubt - ..." title
            string na = Norm(Regex.Replace(a, @"(?i)vevo$|\s*-\s*topic$", "")), nd = dash.Success ? Norm(dash.Groups[1].Value) : "";
            if (dash.Success && (channel || (na.Length > 0 && nd.Length > 0 && (nd.Contains(na) || na.Contains(nd)))))
            {
                a = dash.Groups[1].Value.Trim();
                t = dash.Groups[2].Value.Trim();
            }
            a = Regex.Replace(a, @"(?i)\s*-\s*topic$|vevo$|^official\s*", "");
            t = Regex.Replace(t, @"(?i)\s*[\(\[](ft\.?|feat\.?|featuring)\s[^\)\]]*[\)\]]", "");
            t = Regex.Replace(t, @"(?i)\s+(ft\.?|feat\.?|featuring)\s+.*$", "");
            t = StripDashNoise(t);
            title = t.Trim().Trim('"', '\'', '-', ' ');
            artist = a.Trim();
        }

        internal static string PrimaryArtist(string artist)
        {
            string a = (artist ?? "").Trim();
            if (a.Length == 0) return "";
            var m = ArtistSplit.Match(a);
            if (!m.Success) return "";
            string first = a.Substring(0, m.Index).Trim();
            string rest = a.Substring(m.Index + m.Length).Trim();
            if (first.Length == 0 || rest.Length == 0 || string.Equals(first, a, StringComparison.OrdinalIgnoreCase)) return "";
            return first;
        }

        // Title without (feat.), [Remastered], trailing edition suffixes, etc.
        internal static string Bare(string s)
        {
            string raw = s ?? "";
            string t = BareBrackets.Replace(raw, "");
            t = StripDashNoise(t);
            t = BareFeat.Replace(t, "");
            t = Regex.Replace(t, @"\s+&\s+", " and ");
            string n = Norm(t);
            if (n.Length > 0) return n;
            return Norm(Regex.Replace(raw, @"\s+&\s+", " and "));
        }

        internal static bool TitleMatches(string candidate, string target)
        {
            if (InstrumentalHint.IsMatch(candidate ?? "") && !InstrumentalHint.IsMatch(target ?? "")) return false;
            string bc = Bare(candidate), bt = Bare(target);
            if (bc.Length == 0 || bt.Length == 0) return false;
            if (bc == bt) return true;
            string nc = Norm(candidate), nt = Norm(target);
            if (nc.Length > 0 && nc == nt) return true;
            return MatchesBeforeSep(candidate, bt) || MatchesBeforeSep(target, bc);
        }

        static bool MatchesBeforeSep(string full, string otherBare)
        {
            if (string.IsNullOrEmpty(full) || string.IsNullOrEmpty(otherBare)) return false;
            foreach (Match m in TitleSep.Matches(full))
            {
                string head = full.Substring(0, m.Index).Trim();
                string tail = full.Substring(m.Index + m.Length).Trim();
                if (tail.Length == 0 || NumberedPart.IsMatch(tail)) continue;
                if (Bare(head) == otherBare && EditionTail.IsMatch(tail)) return true;
            }
            return false;
        }

        static List<string> ArtistTokens(string s)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(s)) return list;
            string trimmed = s.Trim();
            AddArtistToken(list, trimmed);
            foreach (var part in ArtistPartSplit.Split(trimmed))
                AddArtistToken(list, part.Trim());
            return list;
        }

        static void AddArtistToken(List<string> list, string raw)
        {
            if (raw.Length == 0) return;
            string n = Norm(raw);
            if (n.Length > 0 && !list.Contains(n)) list.Add(n);
            if (LeadingThe.IsMatch(raw))
            {
                string noThe = Norm(LeadingThe.Replace(raw, ""));
                if (noThe.Length > 0 && !list.Contains(noThe)) list.Add(noThe);
            }
        }

        internal static bool ArtistMatches(string candidate, string target, string primaryArtist = "")
        {
            string nc = Norm(candidate);
            string nt = Norm(target);
            string np = Norm(primaryArtist);
            if (nc.Length == 0 || (nt.Length == 0 && np.Length == 0)) return false;

            var cTokens = ArtistTokens(candidate);
            var tTokens = ArtistTokens(target);
            if (primaryArtist != null && primaryArtist.Trim().Length > 0)
                AddArtistToken(tTokens, primaryArtist.Trim());

            foreach (var ct in cTokens)
            {
                foreach (var tt in tTokens)
                {
                    if (ct == tt) return true;
                    if (ct.Length >= 4 && tt.Length >= 4 && (ct.Contains(tt) || tt.Contains(ct))) return true;
                }
            }
            return false;
        }

        // Case, accents, punctuation aside
        static string Norm(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in (s ?? "").Normalize(NormalizationForm.FormD))
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        static string Hash(string s)
        {
            unchecked
            {
                ulong h = 14695981039346656037UL;
                foreach (char c in s) h = (h ^ c) * 1099511628211UL;
                return h.ToString("x16");
            }
        }
    }
}
