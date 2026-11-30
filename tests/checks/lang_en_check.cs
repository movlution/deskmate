using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace Deskmate
{
    // Regression check: every Lang.T / Lang.F key under src/ has a Lang.en translation
    // except explicit lexically identical EN/ID terms.
    public static class LangEnCheck
    {
        static readonly HashSet<string> IdenticalTerms = new HashSet<string>(StringComparer.Ordinal)
        {
            "Timer", "Stopwatch", "Model", "Offline", "Material",
            "Visualizer", "Edit", "Downloads", "Screenshot", "Spreadsheet", "m"
        };

        static void Assert(bool ok, string msg)
        {
            if (!ok) throw new Exception("Assertion failed: " + msg);
        }

        static string FindRepoRoot()
        {
            string envRoot = Environment.GetEnvironmentVariable("DESKMATE_ROOT");
            if (!string.IsNullOrEmpty(envRoot) && File.Exists(Path.Combine(envRoot, "Deskmate.csproj")))
                return envRoot;

            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Deskmate.csproj")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new Exception("Could not locate Deskmate repository root from " + Directory.GetCurrentDirectory());
        }

        static List<string> ExtractFirstArgLiterals(string src)
        {
            var results = new List<string>();
            int n = src.Length;
            for (int i = 0; i < n - 7; i++)
            {
                if (src[i] == '/' && i + 1 < n && src[i + 1] == '/')
                {
                    while (i < n && src[i] != '\n') i++;
                    continue;
                }
                if (src[i] == '/' && i + 1 < n && src[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < n && !(src[i] == '*' && src[i + 1] == '/')) i++;
                    i += 1;
                    continue;
                }
                if (src[i] == '@' && i + 1 < n && src[i + 1] == '"')
                {
                    i += 2;
                    while (i < n)
                    {
                        if (src[i] == '"')
                        {
                            if (i + 1 < n && src[i + 1] == '"') { i += 2; continue; }
                            break;
                        }
                        i++;
                    }
                    continue;
                }
                if (src[i] == '"')
                {
                    i++;
                    while (i < n)
                    {
                        if (src[i] == '\\' && i + 1 < n) { i += 2; continue; }
                        if (src[i] == '"') break;
                        i++;
                    }
                    continue;
                }

                bool isIdentPrev = i > 0 && (char.IsLetterOrDigit(src[i - 1]) || src[i - 1] == '_');
                if (isIdentPrev) continue;

                int callIdx = -1;
                if (string.CompareOrdinal(src, i, "Lang.T", 0, 6) == 0) callIdx = i + 6;
                else if (string.CompareOrdinal(src, i, "Lang.F", 0, 6) == 0) callIdx = i + 6;
                if (callIdx < 0) continue;

                int j = callIdx;
                while (j < n && char.IsWhiteSpace(src[j])) j++;
                if (j >= n || src[j] != '(') continue;
                j++;

                int depth = 1;
                int argStart = j;
                int argEnd = -1;
                while (j < n && depth > 0)
                {
                    if (src[j] == '@' && j + 1 < n && src[j + 1] == '"')
                    {
                        int litStart = j;
                        j += 2;
                        var sb = new StringBuilder();
                        while (j < n)
                        {
                            if (src[j] == '"')
                            {
                                if (j + 1 < n && src[j + 1] == '"') { sb.Append('"'); j += 2; continue; }
                                break;
                            }
                            sb.Append(src[j]);
                            j++;
                        }
                        if (depth == 1 && argEnd < 0) results.Add(sb.ToString());
                        j++;
                        continue;
                    }
                    if (src[j] == '"')
                    {
                        j++;
                        var sb = new StringBuilder();
                        while (j < n)
                        {
                            if (src[j] == '\\' && j + 1 < n)
                            {
                                char esc = src[j + 1];
                                if (esc == 'n') sb.Append('\n');
                                else if (esc == 'r') sb.Append('\r');
                                else if (esc == 't') sb.Append('\t');
                                else if (esc == '\\') sb.Append('\\');
                                else if (esc == '"') sb.Append('"');
                                else if (esc == '\'') sb.Append('\'');
                                else if (esc == 'u' && j + 5 < n)
                                {
                                    sb.Append((char)Convert.ToInt32(src.Substring(j + 2, 4), 16));
                                    j += 4;
                                }
                                else sb.Append(esc);
                                j += 2;
                                continue;
                            }
                            if (src[j] == '"') break;
                            sb.Append(src[j]);
                            j++;
                        }
                        if (depth == 1 && argEnd < 0) results.Add(sb.ToString());
                        j++;
                        continue;
                    }
                    if (src[j] == '(') depth++;
                    else if (src[j] == ')') { depth--; if (depth == 0) { argEnd = j; break; } }
                    else if (src[j] == ',' && depth == 1) { argEnd = j; break; }
                    j++;
                }
            }
            return results;
        }

        static void AssertArrayKeys(Dictionary<string, string> en, Type type, string fieldName)
        {
            var field = type.GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            Assert(field != null, "Missing field " + type.Name + "." + fieldName);
            var arr = (string[])field.GetValue(null);
            Assert(arr != null && arr.Length > 0, "Empty array " + type.Name + "." + fieldName);
            foreach (var key in arr)
            {
                if (IdenticalTerms.Contains(key)) continue;
                Assert(en.ContainsKey(key), "Missing Lang.en entry for " + type.Name + "." + fieldName + ": " + key);
            }
        }

        public static string Run()
        {
            var enField = typeof(Lang).GetField("en", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(enField != null, "Lang.en field not found");
            var en = (Dictionary<string, string>)enField.GetValue(null);
            Assert(en != null && en.Count > 2900, "Unexpected Lang.en entry count: " + (en == null ? 0 : en.Count));

            foreach (var kv in en)
                Assert(!string.IsNullOrWhiteSpace(kv.Value), "Empty English translation for key: " + kv.Key);

            string root = FindRepoRoot();
            var files = Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories);
            var checkedKeys = new HashSet<string>(StringComparer.Ordinal);
            var missing = new List<string>();

            foreach (var file in files)
            {
                string name = Path.GetFileName(file);
                if (name.StartsWith("Lang", StringComparison.OrdinalIgnoreCase)) continue;
                string txt = File.ReadAllText(file, Encoding.UTF8);
                foreach (var key in ExtractFirstArgLiterals(txt))
                {
                    if (!checkedKeys.Add(key)) continue;
                    if (IdenticalTerms.Contains(key)) continue;
                    if (!en.ContainsKey(key)) missing.Add(name + ": " + key);
                }
            }

            Assert(missing.Count == 0, "Missing Lang.en translations (" + missing.Count + "): " + string.Join(" | ", missing.ToArray()));

            AssertArrayKeys(en, typeof(Island), "HomeNames");
            AssertArrayKeys(en, typeof(Island), "HomeNotes");
            AssertArrayKeys(en, typeof(Island), "DockWidgetNames");
            AssertArrayKeys(en, typeof(Island), "PageNames");
            AssertArrayKeys(en, typeof(Island), "PlaceNames");
            AssertArrayKeys(en, typeof(Island), "ChipNames");
            AssertArrayKeys(en, typeof(PrayTimes), "Names");

            bool prev = Lang.English;
            try
            {
                Lang.English = true;
                Assert(Lang.T("Konfirmasi") == "Confirm", "Konfirmasi -> Confirm");
                Assert(Lang.T("Ya") == "Yes", "Ya -> Yes");
                Assert(Lang.T("Belum ada tugas") == "No tasks yet", "Belum ada tugas -> No tasks yet");
                Assert(Lang.T("Tambah tugas") == "Add task", "Tambah tugas -> Add task");
                Assert(Lang.T("Tombol tugas dan catatan") == "Tasks and notes button", "Tombol tugas dan catatan");
                Assert(Lang.T("Google Calendar dilepas") == "Google Calendar disconnected", "Google Calendar dilepas");
                Assert(Lang.F("Acara dibuat: {0}", "Standup") == "Event created: Standup", "SuruhActions format key");
                foreach (var term in IdenticalTerms)
                    Assert(Lang.T(term) == term, "Identical term mismatch: " + term);
            }
            finally
            {
                Lang.English = prev;
            }

            return "lang.en check passed: " + checkedKeys.Count + " keys verified across src/ (" + en.Count + " dictionary entries)";
        }
    }
}
