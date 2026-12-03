using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace Deskmate
{
    public static class LyricsCheck
    {
        static void Assert(bool ok, string msg)
        {
            if (!ok) throw new Exception("LyricsCheck failed: " + msg);
        }

        static WebResult Ok(string body) { return new WebResult { Status = 200, Body = body }; }
        static WebResult NotFound() { return new WebResult { Status = 404, Body = "" }; }
        static WebResult Err(int status) { return new WebResult { Status = status, Body = "error " + status }; }

        static Lyrics WaitReady(LyricsService svc, Func<Lyrics> start, string label)
        {
            Lyrics got = null;
            using (var done = new ManualResetEventSlim(false))
            {
                Action<Lyrics> onReady = l => { got = l; done.Set(); };
                svc.Ready += onReady;
                try
                {
                    var initial = start();
                    Assert(initial != null && initial.State == LyricState.Loading, label + ": expected Loading initial state");
                    Assert(done.Wait(5000), label + ": timed out waiting for Ready");
                }
                finally
                {
                    svc.Ready -= onReady;
                }
            }
            return got;
        }

        static string CacheHash(string s)
        {
            unchecked
            {
                ulong h = 14695981039346656037UL;
                foreach (char c in s) h = (h ^ c) * 1099511628211UL;
                return h.ToString("x16");
            }
        }

        public static string Run()
        {
            TestCleanAndPrimaryArtist();
            TestParseOffsetAndSourceTag();

            string tempRoot = Path.Combine(Path.GetTempPath(), "Deskmate-LyricsCheck-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                TestWaterfallOrder(Path.Combine(tempRoot, "waterfall"));
                TestCacheUpgradeAndRefresh(Path.Combine(tempRoot, "cache"));
                TestDurationLessAndMismatch(Path.Combine(tempRoot, "durationless"));
                TestPartialAndTotalFailure(Path.Combine(tempRoot, "failures"));
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); }
                catch (Exception) { }
            }

            return "lyrics check passed: clean, offset, 4-source waterfall, cache upgrade/refresh, duration-less, resilience";
        }

        static void TestCleanAndPrimaryArtist()
        {
            string t, a;

            // Hyphenated words must stay intact
            LyricsService.Clean("Hati-Hati di Jalan", "Tulus", out t, out a);
            Assert(t == "Hati-Hati di Jalan" && a == "Tulus", "Hyphenated Indonesian title mangled: " + t + " / " + a);

            // Spaced-dash edition/noise suffixes
            LyricsService.Clean("Bohemian Rhapsody - Remastered 2011", "Queen", out t, out a);
            Assert(t == "Bohemian Rhapsody" && a == "Queen", "Remastered 2011 suffix not stripped: " + t);

            LyricsService.Clean("Yesterday - 2023 Remaster", "The Beatles", out t, out a);
            Assert(t == "Yesterday" && a == "The Beatles", "2023 Remaster suffix not stripped: " + t);

            LyricsService.Clean("Blinding Lights - Radio Edit", "The Weeknd", out t, out a);
            Assert(t == "Blinding Lights" && a == "The Weeknd", "Radio Edit suffix not stripped: " + t);

            LyricsService.Clean("Dreams - Single Version", "Fleetwood Mac", out t, out a);
            Assert(t == "Dreams", "Single Version suffix not stripped: " + t);

            LyricsService.Clean("Dreams - Album Version", "Fleetwood Mac", out t, out a);
            Assert(t == "Dreams", "Album Version suffix not stripped: " + t);

            LyricsService.Clean("Take On Me - Official Music Video", "a-ha", out t, out a);
            Assert(t == "Take On Me" && a == "a-ha", "Official Music Video suffix not stripped: " + t);

            LyricsService.Clean("Let It Go - From \"Frozen\"", "Idina Menzel", out t, out a);
            Assert(t == "Let It Go" && a == "Idina Menzel", "From movie suffix not stripped: " + t);

            LyricsService.Clean("Starboy - Explicit", "The Weeknd", out t, out a);
            Assert(t == "Starboy", "Explicit suffix not stripped: " + t);

            LyricsService.Clean("Starboy - Clean Version", "The Weeknd", out t, out a);
            Assert(t == "Starboy", "Clean Version suffix not stripped: " + t);

            LyricsService.Clean("Help! - Mono", "The Beatles", out t, out a);
            Assert(t == "Help!", "Mono suffix not stripped: " + t);

            LyricsService.Clean("Help! - Stereo", "The Beatles", out t, out a);
            Assert(t == "Help!", "Stereo suffix not stripped: " + t);

            // YouTube style Artist - Title (Official Video)
            LyricsService.Clean("No Doubt - Don't Speak (Official Video)", "NoDoubtVEVO", out t, out a);
            Assert(t == "Don't Speak" && a == "No Doubt", "YouTube VEVO split failed: " + a + " / " + t);

            LyricsService.Clean("Queen - Bohemian Rhapsody - Official Music Video", "Queen Official", out t, out a);
            Assert(t == "Bohemian Rhapsody" && a == "Queen", "YouTube channel + dash suffix failed: " + a + " / " + t);

            // PrimaryArtist extraction
            Assert(LyricsService.PrimaryArtist("Tulus") == "", "Single artist should return empty PrimaryArtist");
            Assert(LyricsService.PrimaryArtist("Lil Nas X") == "", "Trailing X in artist name should not split");
            Assert(LyricsService.PrimaryArtist("Lady Gaga, Bruno Mars") == "Lady Gaga", "Comma split failed");
            Assert(LyricsService.PrimaryArtist("Artist A; Artist B") == "Artist A", "Semicolon split failed");
            Assert(LyricsService.PrimaryArtist("Simon & Garfunkel") == "Simon", "Ampersand split failed");
            Assert(LyricsService.PrimaryArtist("Coldplay feat. Beyonce") == "Coldplay", "feat. split failed");
            Assert(LyricsService.PrimaryArtist("Daft Punk ft. Pharrell") == "Daft Punk", "ft. split failed");
            Assert(LyricsService.PrimaryArtist("SZA featuring Kendrick Lamar") == "SZA", "featuring split failed");
            Assert(LyricsService.PrimaryArtist("Selena Gomez with Marshmello") == "Selena Gomez", "with split failed");
            Assert(LyricsService.PrimaryArtist("Aimer x Vaundy") == "Aimer", "x split failed");
            Assert(LyricsService.PrimaryArtist("YOASOBI × Ayase") == "YOASOBI", "× split failed");

            // TitleMatches & ArtistMatches
            Assert(LyricsService.TitleMatches("Bohemian Rhapsody - Remastered 2011", "Bohemian Rhapsody"), "TitleMatches edition failed");
            Assert(LyricsService.TitleMatches("Don't Speak", "Dont Speak"), "TitleMatches punctuation failed");
            Assert(LyricsService.TitleMatches("Rock & Roll", "Rock and Roll"), "TitleMatches ampersand failed");
            Assert(!LyricsService.TitleMatches("Love Story", "Love"), "TitleMatches must reject unrelated longer title");
            Assert(!LyricsService.TitleMatches("Hello World", "Hello"), "TitleMatches must reject unrelated title");
            Assert(!LyricsService.TitleMatches("Song - Part 2", "Song - Part 1"), "TitleMatches must reject different numbered part");
            Assert(!LyricsService.TitleMatches("Bohemian Rhapsody (Instrumental)", "Bohemian Rhapsody"), "TitleMatches must reject instrumental");

            Assert(LyricsService.ArtistMatches("The Beatles", "Beatles", ""), "ArtistMatches leading The failed");
            Assert(LyricsService.ArtistMatches("Taylor Swift (泰勒·斯威夫特)", "Taylor Swift", ""), "ArtistMatches CJK alias failed");
            Assert(LyricsService.ArtistMatches("Bruno Mars", "Lady Gaga, Bruno Mars", "Lady Gaga"), "ArtistMatches multi-artist failed");
            Assert(!LyricsService.ArtistMatches("Asia", "Sia", ""), "ArtistMatches must reject short false substring");
            Assert(!LyricsService.ArtistMatches("Radiohead", "Coldplay", ""), "ArtistMatches must reject unrelated artist");
        }

        static void TestParseOffsetAndSourceTag()
        {
            // Positive offset (+500) makes lyrics appear 500 ms earlier, clamped >= 0
            string posLrc = "[x-deskmate-source:NetEase]\n[offset:+500]\n[00:00.20]Early\n[00:01.00]Second\n[00:05.50]Third\n";
            var pos = LyricsService.Parse(posLrc);
            Assert(pos.Count == 3, "Expected 3 parsed lines for positive offset");
            Assert(Math.Abs(pos[0].AtMs - 0) < 0.01 && pos[0].Text == "Early", "Positive offset should clamp to >= 0, got " + pos[0].AtMs);
            Assert(Math.Abs(pos[1].AtMs - 500) < 0.01 && pos[1].Text == "Second", "Positive +500 offset should shift 1000ms to 500ms, got " + pos[1].AtMs);
            Assert(Math.Abs(pos[2].AtMs - 5000) < 0.01 && pos[2].Text == "Third", "Positive +500 offset should shift 5500ms to 5000ms, got " + pos[2].AtMs);
            Assert(LyricsService.ExtractSourceTag(posLrc) == "NetEase", "ExtractSourceTag failed");

            // Negative offset (-500) makes lyrics appear 500 ms later
            string negLrc = "[offset:-500]\n[00:01.00]First\n[00:02.00]Second\n";
            var neg = LyricsService.Parse(negLrc);
            Assert(neg.Count == 2, "Expected 2 parsed lines for negative offset");
            Assert(Math.Abs(neg[0].AtMs - 1500) < 0.01, "Negative -500 offset should shift 1000ms to 1500ms, got " + neg[0].AtMs);
            Assert(Math.Abs(neg[1].AtMs - 2500) < 0.01, "Negative -500 offset should shift 2000ms to 2500ms, got " + neg[1].AtMs);

            // Clamping extreme offsets to [-30000, 30000]
            var clampedHigh = LyricsService.Parse("[offset:+99999]\n[00:35.00]Clamped\n");
            Assert(clampedHigh.Count == 1 && Math.Abs(clampedHigh[0].AtMs - 5000) < 0.01, "Offset > 30000 should clamp to 30000");
            var clampedLow = LyricsService.Parse("[offset:-99999]\n[00:01.00]Clamped\n");
            Assert(clampedLow.Count == 1 && Math.Abs(clampedLow[0].AtMs - 31000) < 0.01, "Offset < -30000 should clamp to -30000");

            // WithSourceTag must strip existing tag and never duplicate
            string retagged = LyricsService.WithSourceTag(posLrc, "KuGou");
            Assert(LyricsService.ExtractSourceTag(retagged) == "KuGou", "Retagged source mismatch");
            int firstIdx = retagged.IndexOf("[x-deskmate-source:", StringComparison.OrdinalIgnoreCase);
            int lastIdx = retagged.LastIndexOf("[x-deskmate-source:", StringComparison.OrdinalIgnoreCase);
            Assert(firstIdx == 0 && firstIdx == lastIdx, "Source tag duplicated: " + retagged);
        }

        static void TestWaterfallOrder(string dir)
        {
            // 1. LRCLIB exact with album_name
            {
                var urls = new List<string>();
                var svc = new LyricsService(Path.Combine(dir, "1"), (url, headers, timeout) =>
                {
                    urls.Add(url);
                    if (url.StartsWith("https://lrclib.net/api/get?", StringComparison.Ordinal) && url.Contains("album_name=Manusia"))
                        return Ok("{\"trackName\":\"Hati-Hati di Jalan\",\"artistName\":\"Tulus\",\"duration\":242,\"syncedLyrics\":\"[00:10.00]Line 1\\n[00:15.00]Line 2\\n[00:20.00]Line 3\"}");
                    return NotFound();
                }, _ => { });
                var res = svc.Fetch("k1", "Hati-Hati di Jalan", "Tulus", "Manusia", 242000, false);
                Assert(res.State == LyricState.Synced && res.Source == "LRCLIB" && res.Lines.Count == 3, "LRCLIB exact album match failed");
                Assert(urls.Count == 1 && urls[0].Contains("album_name=Manusia") && urls[0].Contains("duration=242"), "LRCLIB exact should hit only 1 URL with album_name & duration");
            }

            // 2. LyricsPlus fallback with transliterated Japanese artist ("トゥルス" for "Tulus")
            {
                var urls = new List<string>();
                var svc = new LyricsService(Path.Combine(dir, "2"), (url, headers, timeout) =>
                {
                    urls.Add(url);
                    if (url.StartsWith("https://lrclib.net/", StringComparison.Ordinal)) return url.Contains("/api/search") ? Ok("[]") : NotFound();
                    if (url.StartsWith("https://lyricsplus.binimum.org/v2/lyrics/get?", StringComparison.Ordinal))
                    {
                        Assert(timeout == 6000, "LyricsPlus timeout should be 6000 ms");
                        return Ok("{\"metadata\":{\"title\":\"Hati-Hati di Jalan\",\"artist\":\"トゥルス\"},\"lyrics\":[{\"time\":10000,\"text\":\"Perjalanan membawamu\"},{\"timeMs\":15000,\"text\":\"Bertemu denganku\"},{\"startTimeMs\":\"20000\",\"text\":\"Ku bertemu kamu\"}]}");
                    }
                    throw new Exception("Should not reach NetEase/KuGou when LyricsPlus succeeds: " + url);
                }, _ => { });
                var res = svc.Fetch("k2", "Hati-Hati di Jalan", "Tulus", "Manusia", 242000, false);
                Assert(res.State == LyricState.Synced && res.Source == "LyricsPlus" && res.Lines.Count == 3, "LyricsPlus fallback failed");
                Assert(Math.Abs(res.Lines[0].AtMs - 10000) < 15 && res.Lines[2].Text == "Ku bertemu kamu", "LyricsPlus line conversion mismatch");
            }

            // 3. NetEase fallback (credit stripping + [offset:] preservation)
            {
                var svc = new LyricsService(Path.Combine(dir, "3"), (url, headers, timeout) =>
                {
                    if (url.StartsWith("https://lrclib.net/", StringComparison.Ordinal)) return url.Contains("/api/search") ? Ok("[]") : NotFound();
                    if (url.StartsWith("https://lyricsplus.binimum.org/", StringComparison.Ordinal)) return NotFound();
                    if (url.StartsWith("https://music.163.com/api/search/get?", StringComparison.Ordinal))
                        return Ok("{\"result\":{\"songs\":[{\"id\":9001,\"name\":\"Sempurna\",\"duration\":268000,\"artists\":[{\"name\":\"Andra and The Backbone\"}]}]}}");
                    if (url.StartsWith("https://music.163.com/api/song/lyric?id=9001", StringComparison.Ordinal))
                        return Ok("{\"lrc\":{\"lyric\":\"[offset:+300]\\n[00:00.00]作词 : Stevi Item\\n[00:00.50]Written by: Stevi Item\\n[00:01.00]Kau begitu sempurna\\n[00:05.00]Dimataku kau begitu indah\\n[00:09.00]Kau membuat diriku\"}}");
                    throw new Exception("Should not reach KuGou when NetEase succeeds: " + url);
                }, _ => { });
                var res = svc.Fetch("k3", "Sempurna", "Andra and The Backbone", "", 268000, false);
                Assert(res.State == LyricState.Synced && res.Source == "NetEase", "NetEase fallback failed");
                Assert(res.Lines.Count == 3, "NetEase credits should be stripped, got " + res.Lines.Count);
                Assert(res.Lines[0].Text == "Kau begitu sempurna" && Math.Abs(res.Lines[0].AtMs - 700) < 0.01, "NetEase [offset:+300] not preserved/applied, got " + res.Lines[0].AtMs);
            }

            // 4. KuGou fallback (Base64 UTF-8 BOM decode + header & credit stripping + [offset:] preserved)
            {
                string rawKugouLrc = "\uFEFF[offset:-200]\r\n[00:00.20]Hati-Hati di Jalan - Tulus\r\n[00:00.50]Composed by: Tulus\r\n[00:10.00]Perjalanan membawamu\r\n[00:15.00]Bertemu denganku\r\n[00:20.00]Ku bertemu kamu\r\n";
                string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(rawKugouLrc));
                var svc = new LyricsService(Path.Combine(dir, "4"), (url, headers, timeout) =>
                {
                    if (url.StartsWith("https://lrclib.net/", StringComparison.Ordinal)) return url.Contains("/api/search") ? Ok("[]") : NotFound();
                    if (url.StartsWith("https://lyricsplus.binimum.org/", StringComparison.Ordinal)) return NotFound();
                    if (url.StartsWith("https://music.163.com/", StringComparison.Ordinal)) return Ok("{\"result\":{\"songs\":[]}}");
                    if (url.StartsWith("https://lyrics.kugou.com/search?", StringComparison.Ordinal))
                    {
                        Assert(url.Contains("duration=242000"), "KuGou search should send duration in ms");
                        return Ok("{\"candidates\":[{\"id\":\"kg1\",\"accesskey\":\"ak1\",\"song\":\"Hati-Hati di Jalan\",\"singer\":\"Tulus\",\"duration\":242000,\"score\":60}]}");
                    }
                    if (url.StartsWith("https://lyrics.kugou.com/download?", StringComparison.Ordinal))
                        return Ok("{\"content\":\"" + b64 + "\"}");
                    return NotFound();
                }, _ => { });
                var res = svc.Fetch("k4", "Hati-Hati di Jalan", "Tulus", "", 242000, false);
                Assert(res.State == LyricState.Synced && res.Source == "KuGou", "KuGou fallback failed");
                Assert(res.Lines.Count == 3, "KuGou header and credit lines should be stripped, got " + res.Lines.Count);
                Assert(res.Lines[0].Text == "Perjalanan membawamu" && Math.Abs(res.Lines[0].AtMs - 10200) < 0.01, "KuGou [offset:-200] not applied, got " + res.Lines[0].AtMs);
            }

            // 5. LRCLIB plain fallback when all 4 fail to find synced lyrics
            {
                string cdir = Path.Combine(dir, "5");
                var svc = new LyricsService(cdir, (url, headers, timeout) =>
                {
                    if (url.StartsWith("https://lrclib.net/api/get?", StringComparison.Ordinal))
                        return Ok("{\"trackName\":\"Quiet Song\",\"artistName\":\"Indie Band\",\"duration\":200,\"syncedLyrics\":null,\"plainLyrics\":\"First plain line\\nSecond plain line\"}");
                    if (url.StartsWith("https://lrclib.net/api/search?", StringComparison.Ordinal)) return Ok("[]");
                    if (url.StartsWith("https://lyricsplus.binimum.org/", StringComparison.Ordinal)) return NotFound();
                    if (url.StartsWith("https://music.163.com/", StringComparison.Ordinal)) return Ok("{\"result\":{\"songs\":[]}}");
                    if (url.StartsWith("https://lyrics.kugou.com/search?", StringComparison.Ordinal)) return Ok("{\"candidates\":[]}");
                    return NotFound();
                }, _ => { });
                var res = svc.Fetch("k5", "Quiet Song", "Indie Band", "", 200000, false);
                Assert(res.State == LyricState.Plain && res.Lines.Count == 2 && res.Lines[0].AtMs == -1, "LRCLIB plain fallback failed");
                string stem = Path.Combine(cdir, CacheHash("indie band|quiet song"));
                Assert(File.Exists(stem + ".plain") && !File.Exists(stem + ".txt"), "Plain cache must write .plain and not .txt");
            }
        }

        static void TestCacheUpgradeAndRefresh(string dir)
        {
            // Legacy .txt must trigger upgrade to synced .lrc and delete stale .txt
            {
                string cdir = Path.Combine(dir, "upgrade");
                Directory.CreateDirectory(cdir);
                string stem = Path.Combine(cdir, CacheHash("tulus|monokrom"));
                File.WriteAllText(stem + ".txt", "Old plain line 1\nOld plain line 2", new UTF8Encoding(false));

                var svc = new LyricsService(cdir, (url, headers, timeout) =>
                {
                    if (url.StartsWith("https://lrclib.net/", StringComparison.Ordinal)) return url.Contains("/api/search") ? Ok("[]") : NotFound();
                    if (url.StartsWith("https://lyricsplus.binimum.org/", StringComparison.Ordinal))
                        return Ok("{\"metadata\":{\"title\":\"Monokrom\"},\"lyrics\":[{\"time\":5000,\"text\":\"Lembaran foto hitam putih\"},{\"time\":10000,\"text\":\"Aku coba ingat lagi\"},{\"time\":15000,\"text\":\"Warna bajumu kala itu\"}]}");
                    return NotFound();
                }, _ => { });

                var res = svc.Fetch("k-up", "Monokrom", "Tulus", "", 215000, false);
                Assert(res.State == LyricState.Synced && res.Source == "LyricsPlus", "Legacy .txt should upgrade to synced LyricsPlus");
                Assert(File.Exists(stem + ".lrc") && !File.Exists(stem + ".txt") && !File.Exists(stem + ".plain"), "Upgrade must write .lrc and delete legacy .txt");

                // Reloading .lrc from disk restores Source without network
                int calls = 0;
                var svc2 = new LyricsService(cdir, (url, headers, timeout) => { calls++; return NotFound(); }, _ => { });
                var cached = svc2.Fetch("k-up", "Monokrom", "Tulus", "", 215000, false);
                Assert(calls == 0 && cached.State == LyricState.Synced && cached.Source == "LyricsPlus", "Cached .lrc must restore Source with 0 network calls");
            }

            // Refresh bypasses memory and disk cache, swaps extensions, preserves cache on total network failure
            {
                string cdir = Path.Combine(dir, "refresh");
                string stem = Path.Combine(cdir, CacheHash("queen|don't stop me now"));
                int phase = 0;
                int calls = 0;
                var svc = new LyricsService(cdir, (url, headers, timeout) =>
                {
                    calls++;
                    if (phase == 0)
                    {
                        if (url.StartsWith("https://lrclib.net/api/get?", StringComparison.Ordinal))
                            return Ok("{\"trackName\":\"Don't Stop Me Now\",\"artistName\":\"Queen\",\"duration\":209,\"syncedLyrics\":\"[00:10.00]Tonight I'm gonna have myself\\n[00:15.00]A real good time\\n[00:20.00]I feel alive\"}");
                        return NotFound();
                    }
                    if (phase == 1)
                    {
                        if (url.StartsWith("https://lrclib.net/", StringComparison.Ordinal)) return url.Contains("/api/search") ? Ok("[]") : NotFound();
                        if (url.StartsWith("https://lyricsplus.binimum.org/", StringComparison.Ordinal)) return NotFound();
                        if (url.StartsWith("https://music.163.com/api/search/get?", StringComparison.Ordinal))
                            return Ok("{\"result\":{\"songs\":[{\"id\":42,\"name\":\"Don't Stop Me Now\",\"duration\":209000,\"artists\":[{\"name\":\"Queen\"}]}]}}");
                        if (url.StartsWith("https://music.163.com/api/song/lyric?id=42", StringComparison.Ordinal))
                            return Ok("{\"lrc\":{\"lyric\":\"[00:10.00]Fresh NetEase line 1\\n[00:15.00]Fresh NetEase line 2\\n[00:20.00]Fresh NetEase line 3\"}}");
                        return NotFound();
                    }
                    if (phase == 2)
                    {
                        return Err(503);
                    }
                    // phase == 3: fresh plain lyrics only -> replaces .lrc with .plain
                    if (url.StartsWith("https://lrclib.net/api/get?", StringComparison.Ordinal))
                        return Ok("{\"trackName\":\"Don't Stop Me Now\",\"artistName\":\"Queen\",\"duration\":209,\"syncedLyrics\":null,\"plainLyrics\":\"Plain only line 1\\nPlain only line 2\"}");
                    if (url.StartsWith("https://lrclib.net/api/search?", StringComparison.Ordinal)) return Ok("[]");
                    if (url.StartsWith("https://lyricsplus.binimum.org/", StringComparison.Ordinal)) return NotFound();
                    if (url.StartsWith("https://music.163.com/", StringComparison.Ordinal)) return Ok("{\"result\":{\"songs\":[]}}");
                    if (url.StartsWith("https://lyrics.kugou.com/", StringComparison.Ordinal)) return Ok("{\"candidates\":[]}");
                    return NotFound();
                }, _ => { });

                var media = new MediaInfo { Present = true, Title = "Don't Stop Me Now", Artist = "Queen", Album = "Jazz", DurationMs = 209000, Key = "Don't Stop Me Now|Queen|Spotify" };

                // Initial Get caches LRCLIB
                var r0 = WaitReady(svc, () => svc.Get(media), "initial Get");
                Assert(r0.State == LyricState.Synced && r0.Source == "LRCLIB", "Phase 0 should cache LRCLIB");

                // Second Get hits memory cache
                int before = calls;
                var mem = svc.Get(media);
                Assert(mem.State == LyricState.Synced && mem.Source == "LRCLIB" && calls == before, "Memory cache hit expected");

                // Refresh bypasses cache and overwrites with NetEase
                phase = 1;
                var r1 = WaitReady(svc, () => svc.Refresh(media), "Refresh to NetEase");
                Assert(r1.State == LyricState.Synced && r1.Source == "NetEase" && r1.Lines[0].Text == "Fresh NetEase line 1", "Phase 1 Refresh should fetch NetEase");
                Assert(LyricsService.ExtractSourceTag(File.ReadAllText(stem + ".lrc", Encoding.UTF8)) == "NetEase", "Disk .lrc must be overwritten with NetEase tag");

                // Refresh on total network failure preserves existing .lrc on disk
                phase = 2;
                var r2 = WaitReady(svc, () => svc.Refresh(media), "Refresh total failure");
                Assert(r2.State == LyricState.Failed, "Phase 2 Refresh must report Failed");
                Assert(File.Exists(stem + ".lrc") && LyricsService.ExtractSourceTag(File.ReadAllText(stem + ".lrc", Encoding.UTF8)) == "NetEase", "Failed Refresh must preserve existing .lrc cache");

                // Refresh with fresh plain removes stale .lrc and writes .plain
                phase = 3;
                var r3 = WaitReady(svc, () => svc.Refresh(media), "Refresh to plain");
                Assert(r3.State == LyricState.Plain && r3.Lines[0].Text == "Plain only line 1", "Phase 3 Refresh should return Plain");
                Assert(File.Exists(stem + ".plain") && !File.Exists(stem + ".lrc"), "Refresh to plain must delete stale .lrc");
            }
        }

        static void TestDurationLessAndMismatch(string dir)
        {
            DateTime now = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
            var urls = new List<string>();
            var svc = new LyricsService(dir, (url, headers, timeout) =>
            {
                urls.Add(url);
                if (url.StartsWith("https://lrclib.net/api/get?", StringComparison.Ordinal)) return NotFound();
                if (url.StartsWith("https://lrclib.net/api/search?", StringComparison.Ordinal))
                {
                    // Return one mismatched track and one exact match; mismatched must be rejected
                    return Ok("[" +
                        "{\"trackName\":\"Love Story\",\"artistName\":\"Taylor Swift\",\"duration\":235,\"syncedLyrics\":\"[00:10.00]Wrong song\"}," +
                        "{\"trackName\":\"Love\",\"artistName\":\"Wrong Artist\",\"duration\":200,\"syncedLyrics\":\"[00:10.00]Wrong artist\"}," +
                        "{\"trackName\":\"Love\",\"artistName\":\"Kendrick Lamar\",\"duration\":213,\"syncedLyrics\":\"[00:10.00]Right line 1\\n[00:15.00]Right line 2\\n[00:20.00]Right line 3\"}" +
                        "]");
                }
                return NotFound();
            }, _ => { }, () => now);

            var media = new MediaInfo { Present = true, Title = "Love", Artist = "Kendrick Lamar", DurationMs = 0, Key = "Love|Kendrick Lamar|Browser" };

            // t = 0s: wait for player duration
            Assert(svc.Get(media) == null, "Duration-less track should wait on first sight");
            // t = 1s: still waiting
            now = now.AddSeconds(1);
            Assert(svc.Get(media) == null, "Duration-less track should still wait before 2s");
            // t = 2.1s: proceeds with dur = 0
            now = now.AddSeconds(1.1);
            var res = WaitReady(svc, () => svc.Get(media), "Duration-less after 2s");
            Assert(res.State == LyricState.Synced && res.Source == "LRCLIB" && res.Lines[0].Text == "Right line 1", "Duration-less lookup should reject mismatches and accept exact match");
            foreach (var u in urls) Assert(!u.Contains("duration="), "Duration-less URL must omit duration param: " + u);

            // Explicit Refresh on duration-less track should proceed immediately without 2s wait
            var media2 = new MediaInfo { Present = true, Title = "Love", Artist = "Kendrick Lamar", DurationMs = 0, Key = "Love|Kendrick Lamar|Browser2" };
            var refreshed = WaitReady(svc, () => svc.Refresh(media2), "Duration-less immediate Refresh");
            Assert(refreshed.State == LyricState.Synced && refreshed.Lines[0].Text == "Right line 1", "Explicit Refresh must not wait 2s on duration-less track");
        }

        static void TestPartialAndTotalFailure(string dir)
        {
            // Partial failure: LRCLIB 503 (1 retry -> 2 calls), LyricsPlus 502 (0 retries -> 1 call), NetEase 200 -> Synced
            {
                int lrclibCalls = 0, lpCalls = 0;
                var svc = new LyricsService(Path.Combine(dir, "partial"), (url, headers, timeout) =>
                {
                    if (url.StartsWith("https://lrclib.net/", StringComparison.Ordinal)) { lrclibCalls++; return Err(503); }
                    if (url.StartsWith("https://lyricsplus.binimum.org/", StringComparison.Ordinal)) { lpCalls++; return Err(502); }
                    if (url.StartsWith("https://music.163.com/api/search/get?", StringComparison.Ordinal))
                        return Ok("{\"result\":{\"songs\":[{\"id\":77,\"name\":\"Yellow\",\"duration\":267000,\"artists\":[{\"name\":\"Coldplay\"}]}]}}");
                    if (url.StartsWith("https://music.163.com/api/song/lyric?id=77", StringComparison.Ordinal))
                        return Ok("{\"lrc\":{\"lyric\":\"[00:10.00]Look at the stars\\n[00:15.00]Look how they shine for you\\n[00:20.00]And everything you do\"}}");
                    return NotFound();
                }, _ => { });
                var res = svc.Fetch("k-part", "Yellow", "Coldplay", "", 267000, false);
                Assert(res.State == LyricState.Synced && res.Source == "NetEase", "Partial failure should recover on NetEase");
                Assert(lrclibCalls == 2, "LRCLIB should make 1 initial + 1 retry call on 503, got " + lrclibCalls);
                Assert(lpCalls == 1, "LyricsPlus must make 0 retries on 502, got " + lpCalls);
            }

            // Total failure: all 4 return errors -> Failed
            {
                var svc = new LyricsService(Path.Combine(dir, "total"), (url, headers, timeout) => Err(503), _ => { });
                var res = svc.Fetch("k-fail", "Yellow", "Coldplay", "", 267000, false);
                Assert(res.State == LyricState.Failed && res.FailedUtc > DateTime.MinValue, "All providers failing must return Failed");
            }
        }
    }
}
