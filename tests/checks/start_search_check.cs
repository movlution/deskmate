using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Deskmate
{
    partial class Island
    {
        // Search ranking, acronym, fuzzy, multi-token, alias, frecency, and performance check for StartSearch
        public static class StartSearchCheck
        {
            static void Assert(bool cond, string msg)
            {
                if (!cond) throw new Exception(msg);
            }

            static AppEntry App(string name, string id = "", string target = "")
            {
                var e = new AppEntry
                {
                    Name = name,
                    Id = id,
                    Target = target.Length > 0 ? target : @"shell:AppsFolder\" + (id.Length > 0 ? id : name.Replace(" ", ""))
                };
                StartSearch.Index(e);
                return e;
            }

            public static string Run()
            {
                var cat = new List<AppEntry>
                {
                    App("Visual Studio Code", "Microsoft.VSCode"),
                    App("Visual Studio 2022", "Microsoft.VisualStudio"),
                    App("Google Chrome", "Chrome"),
                    App("Microsoft Edge", "MSEdge"),
                    App("WhatsApp", "5319275A.WhatsAppDesktop!App"),
                    App("Windows Terminal", "Microsoft.WindowsTerminal!App"),
                    App("Notepad", "Microsoft.WindowsNotepad!App"),
                    App("Calculator", "Microsoft.WindowsCalculator!App"),
                    App("Adobe Photoshop 2026", "Photoshop"),
                    App("Discord", "Discord"),
                    App("Spotify", "Spotify"),
                    App("Blender", "Blender"),
                    App("File Explorer", "Microsoft.Windows.Explorer"),
                    App("Code Helper", "CodeHelper"),
                };
                var pins = new List<AppEntry> { cat[0], cat[2] };
                var usage = new Dictionary<string, StartUsageStat>(StringComparer.OrdinalIgnoreCase);
                var hits = new List<StartSearchHit>();

                // 1. Acronym match: "vsc" -> Visual Studio Code
                StartSearch.Search(cat, pins, usage, "vsc", hits, 10);
                Assert(hits.Count > 0 && hits[0].Entry.Name == "Visual Studio Code", "Acronym 'vsc' should rank Visual Studio Code first, got: " + (hits.Count > 0 ? hits[0].Entry.Name : "none"));
                Assert(hits[0].Kind == StartMatchKind.Acronym, "Expected Acronym kind for 'vsc'");
                Assert(hits[0].MatchMask != 0, "Expected non-zero match mask for 'vsc'");

                // 2. CamelCase acronym: "wa" -> WhatsApp
                StartSearch.Search(cat, pins, usage, "wa", hits, 10);
                Assert(hits.Count > 0 && hits[0].Entry.Name == "WhatsApp", "Acronym 'wa' should rank WhatsApp first, got: " + (hits.Count > 0 ? hits[0].Entry.Name : "none"));

                // 3. Fuzzy subsequence: "chrm" -> Google Chrome, "ntpd" -> Notepad
                StartSearch.Search(cat, pins, usage, "chrm", hits, 10);
                Assert(hits.Count > 0 && hits[0].Entry.Name == "Google Chrome", "Fuzzy 'chrm' should find Google Chrome");
                StartSearch.Search(cat, pins, usage, "ntpd", hits, 10);
                Assert(hits.Count > 0 && hits[0].Entry.Name == "Notepad", "Fuzzy 'ntpd' should find Notepad");

                // 4. Multi-word out-of-order: "code studio" -> Visual Studio Code
                StartSearch.Search(cat, pins, usage, "code studio", hits, 10);
                Assert(hits.Count > 0 && hits[0].Entry.Name == "Visual Studio Code", "Multi-token 'code studio' should find Visual Studio Code");

                // 5. Bilingual alias: "kalkulator" -> Calculator, "cmd" -> Windows Terminal
                StartSearch.Search(cat, pins, usage, "kalkulator", hits, 10);
                Assert(hits.Count > 0 && hits[0].Entry.Name == "Calculator", "Alias 'kalkulator' should find Calculator");
                StartSearch.Search(cat, pins, usage, "cmd", hits, 10);
                Assert(hits.Count > 0 && hits[0].Entry.Name == "Windows Terminal", "Alias 'cmd' should find Windows Terminal");

                // 6. Frecency boost & persistence round-trip
                StartSearch.RecordLaunch(usage, StartSearch.UsageKey(cat[10])); // Spotify
                StartSearch.RecordLaunch(usage, StartSearch.UsageKey(cat[10]));
                StartSearch.RecordLaunch(usage, StartSearch.UsageKey(cat[10]));
                StartSearch.RecordLaunch(usage, StartSearch.UsageKey(cat[10]));
                string serialized = StartSearch.SaveUsage(usage);
                var reloaded = StartSearch.LoadUsage(serialized);
                Assert(reloaded.Count == 1 && reloaded[StartSearch.UsageKey(cat[10])].Count == 4, "Usage serialization round-trip failed");

                // 7. SettingsPages pre-indexed cache check
                var s1 = SettingsPages.Find("wifi", 6);
                var s2 = SettingsPages.Find("wifi", 6);
                Assert(s1.Count > 0 && s2.Count > 0 && ReferenceEquals(s1[0], s2[0]), "SettingsPages should reuse cached AppEntry instances");

                var renamed = App("Tools");
                var international = new List<AppEntry> { App("Éditeur Ñuage"), renamed, App("Paint") };
                StartSearch.Search(international, null, null, "éñg", hits, 10);
                Assert(hits.Count == 1 && hits[0].Kind == StartMatchKind.Fuzzy && hits[0].MatchMask == 0x901,
                    "Unicode fuzzy match must retain its highlight");
                renamed.Name = "Quartz Tools";
                StartSearch.Search(international, null, null, "qrz", hits, 10);
                Assert(hits.Count == 1 && hits[0].Entry == renamed && hits[0].Kind == StartMatchKind.Fuzzy,
                    "Renaming an entry must refresh fuzzy search metadata");
                StartSearch.Search(international, null, null, "mspaint", hits, 10);
                Assert(hits.Count == 1 && hits[0].Kind == StartMatchKind.Alias,
                    "Fuzzy rejection must not skip aliases");

                // 8. Speed benchmark: 1014 apps, 1000 queries
                var big = new List<AppEntry>(1000);
                for (int i = 0; i < 1000; i++) big.Add(App("Application Studio Module " + i, "App." + i));
                big.AddRange(cat);
                StartSearch.Search(big, pins, usage, "vsc", hits, 36); // warm JIT
                var sw = Stopwatch.StartNew();
                string[] queries = { "v", "vs", "vsc", "chrm", "code studio", "calc", "ntpd", "disc", "spot", "photoshop" };
                for (int r = 0; r < 100; r++)
                    for (int q = 0; q < queries.Length; q++)
                        StartSearch.Search(big, pins, usage, queries[q], hits, 36);
                sw.Stop();
                double avgMs = sw.Elapsed.TotalMilliseconds / 1000.0;
                Assert(avgMs < 5.0, "Search too slow on 1014 apps: " + avgMs.ToString("0.000") + " ms/query");

                return "start search check passed: acronym, fuzzy, multi-token, alias, frecency, cache OK; avg " + avgMs.ToString("0.000") + " ms over 1014 apps";
            }
        }
    }
}
