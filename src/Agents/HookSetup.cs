using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Deskmate
{
    // Deskmate hooks in every Claude profile
    static class HookSetup
    {
        static readonly string[] Events = { "UserPromptSubmit", "PreToolUse", "PostToolUse", "PostToolUseFailure", "PermissionRequest", "Notification", "Stop", "StopFailure", "SessionEnd" };
        const string RelayArgs = " --relay claude";
        static readonly string RelayCommand = "'" + AgentSetup.Exe().Trim('"').Replace('\\', '/').Replace("'", "'\\''") + "'" + RelayArgs;

        static string Url(int port) { return "http://127.0.0.1:" + port + "/hook"; }

        public static List<string> Profiles()
        {
            var home = Settings.Home;
            var list = new List<string>();
            if (!Directory.Exists(home)) return list;
            foreach (var dir in Directory.GetDirectories(home, ".claude*"))
            {
                string name = Path.GetFileName(dir);
                if (name != ".claude" && !name.StartsWith(".claude-")) continue;
                if (File.Exists(Path.Combine(dir, "settings.json")) || Directory.Exists(Path.Combine(dir, "projects"))) list.Add(dir);
            }
            return list;
        }

        public static bool Installed(int port)
        {
            var profiles = Profiles();
            if (profiles.Count == 0) return false;
            foreach (var dir in profiles)
            {
                var root = Load(Path.Combine(dir, "settings.json"));
                if (root == null || !HasOurs(root, port)) return false;
            }
            return true;
        }

        public static string Install(int port, string token)
        {
            int done = 0;
            foreach (var dir in Profiles())
            {
                string file = Path.Combine(dir, "settings.json");
                var root = File.Exists(file) ? Load(file) : new Dictionary<string, object>();
                if (root == null) return Lang.T("settings.json di ") + Path.GetFileName(dir) + Lang.T(" tidak terbaca");
                Backup(file);
                var hooks = Hooks(root, true);
                foreach (var ev in Events)
                {
                    var groups = Strip(hooks, ev, port);
                    groups.Add(new Dictionary<string, object> { { "hooks", new List<object> { Handler(ev, port, token) } } });
                    hooks[ev] = groups;
                }
                Save(file, root);
                done++;
            }
            return done == 0 ? Lang.T("Profil Claude Code tidak ditemukan") : null;
        }

        public static void Remove(int port)
        {
            foreach (var dir in Profiles())
            {
                string file = Path.Combine(dir, "settings.json");
                var root = Load(file);
                if (root == null || !HasAnyOurs(root, port)) continue;
                Backup(file);
                var hooks = Hooks(root, false);
                foreach (var ev in Events)
                {
                    if (!hooks.ContainsKey(ev)) continue;
                    var groups = Strip(hooks, ev, port);
                    if (groups.Count == 0) hooks.Remove(ev);
                    else hooks[ev] = groups;
                }
                if (hooks.Count == 0) root.Remove("hooks");
                Save(file, root);
            }
        }

        // Migrate legacy curl commands and upgrade stale HTTP hooks.
        public static void Refresh(int port, string token)
        {
            if (string.IsNullOrEmpty(token)) return;
            foreach (var dir in Profiles())
            {
                var root = Load(Path.Combine(dir, "settings.json"));
                if (root != null && NeedsRefresh(root, port, token))
                {
                    Install(port, token);
                    return;
                }
            }
        }

        static bool UsesRelay(string ev) { return ev == "Stop" || ev == "StopFailure" || ev == "SessionEnd"; }

        static Dictionary<string, object> Handler(string ev, int port, string token)
        {
            if (UsesRelay(ev))
                return new Dictionary<string, object>
                {
                    { "type", "command" },
                    { "shell", "bash" },
                    { "command", RelayCommand },
                    { "timeout", 5 },
                };
            return new Dictionary<string, object>
            {
                { "type", "http" },
                { "url", Url(port) },
                { "headers", new Dictionary<string, object> { { "X-Deskmate-Token", token } } },
                { "timeout", ev == "PermissionRequest" ? AgentHub.HookReplyTimeoutSeconds : 5 },
            };
        }

        static bool IsLoopbackHookUrl(string url)
        {
            const string prefix = "http://127.0.0.1:";
            const string suffix = "/hook";
            if (string.IsNullOrEmpty(url) || !url.StartsWith(prefix, StringComparison.Ordinal) || !url.EndsWith(suffix, StringComparison.Ordinal))
                return false;
            int len = url.Length - prefix.Length - suffix.Length;
            if (len < 1 || len > 5) return false;
            int p = 0;
            for (int i = 0; i < len; i++)
            {
                char c = url[prefix.Length + i];
                if (c < '0' || c > '9') return false;
                p = p * 10 + (c - '0');
            }
            return p >= 1 && p <= 65535;
        }

        static bool IsLegacyCommand(string cmd, int? port = null)
        {
            if (!cmd.StartsWith("curl ", StringComparison.OrdinalIgnoreCase) ||
                !cmd.Contains("X-Deskmate-Token:", StringComparison.Ordinal)) return false;
            const string prefix = " http://127.0.0.1:";
            int i = 0;
            while ((i = cmd.IndexOf(prefix, i, StringComparison.Ordinal)) >= 0)
            {
                int start = i + 1;
                int end = cmd.IndexOf("/hook", start, StringComparison.Ordinal);
                if (end > start)
                {
                    int after = end + 5;
                    if (after == cmd.Length || cmd[after] == ';' || cmd[after] == ' ' || cmd[after] == '"' || cmd[after] == '\'')
                    {
                        string url = cmd.Substring(start, after - start);
                        if (port.HasValue ? url == Url(port.Value) : IsLoopbackHookUrl(url)) return true;
                    }
                }
                i = start;
            }
            return false;
        }

        static bool IsRelay(string cmd)
        {
            if (cmd == RelayCommand) return true;
            if (!cmd.EndsWith(RelayArgs, StringComparison.OrdinalIgnoreCase)) return false;
            string exe = cmd.Substring(0, cmd.Length - RelayArgs.Length);
            if (exe.Length > 1 && (exe[0] == '\'' || exe[0] == '"') && exe[^1] == exe[0])
                exe = exe.Substring(1, exe.Length - 2);
            else if (exe.IndexOfAny([' ', '\t', '\r', '\n', '\'', '"', ';', '&', '|', '<', '>']) >= 0)
                return false;
            return string.Equals(Path.GetFileName(exe), "Deskmate.exe", StringComparison.OrdinalIgnoreCase);
        }

        static bool IsOurs(object handler, int port)
        {
            string cmd = Json.Str(handler, "command");
            return IsHttpAtPort(handler, port) || IsRelay(cmd) || IsLegacyCommand(cmd, port);
        }

        static bool HasTokenHeader(object handler) { return Get(Get(handler, "headers"), "X-Deskmate-Token") != null; }

        static bool IsHttpAtPort(object handler, int port) { return Json.Str(handler, "url") == Url(port) && HasTokenHeader(handler); }

        static bool IsAnyOurs(object handler, int port)
        {
            if (IsOurs(handler, port)) return true;
            string url = Json.Str(handler, "url");
            if (IsLoopbackHookUrl(url) && HasTokenHeader(handler)) return true;
            return IsLegacyCommand(Json.Str(handler, "command"));
        }

        static bool HasAnyOurs(Dictionary<string, object> root, int port)
        {
            var hooks = Hooks(root, false);
            foreach (var ev in Events)
            {
                object groups;
                if (!hooks.TryGetValue(ev, out groups)) continue;
                foreach (var gr in AsList(groups))
                    foreach (var h in AsList(Get(gr, "hooks")))
                        if (IsAnyOurs(h, port)) return true;
            }
            return false;
        }

        static bool NeedsRefresh(Dictionary<string, object> root, int port, string token)
        {
            var hooks = Hooks(root, false);
            foreach (var ev in Events)
            {
                object groups;
                if (!hooks.TryGetValue(ev, out groups)) continue;
                foreach (var gr in AsList(groups))
                    foreach (var h in AsList(Get(gr, "hooks")))
                    {
                        if (!IsAnyOurs(h, port)) continue;
                        if (UsesRelay(ev))
                        {
                            if (Json.Str(h, "command") != RelayCommand) return true;
                            continue;
                        }
                        if (Json.Str(h, "url") != Url(port) || Json.Str(Get(h, "headers"), "X-Deskmate-Token") != token ||
                            (ev == "PermissionRequest" && Json.Num(h, "timeout", 0) < AgentHub.HookReplyTimeoutSeconds))
                            return true;
                    }
            }
            return false;
        }

        static bool HasOurs(Dictionary<string, object> root, int port)
        {
            var hooks = Hooks(root, false);
            foreach (var ev in Events)
            {
                object groups;
                if (!hooks.TryGetValue(ev, out groups)) return false;
                bool found = false;
                foreach (var gr in AsList(groups))
                    foreach (var h in AsList(Get(gr, "hooks")))
                        if (UsesRelay(ev) ? IsOurs(h, port) : IsHttpAtPort(h, port)) found = true;
                if (!found) return false;
            }
            return true;
        }

        // Event groups minus Deskmate's own (including stale ports)
        static List<object> Strip(Dictionary<string, object> hooks, string ev, int port)
        {
            var kept = new List<object>();
            object groups;
            if (!hooks.TryGetValue(ev, out groups)) return kept;
            foreach (var gr in AsList(groups))
            {
                var handlers = new List<object>();
                bool stripped = false;
                foreach (var h in AsList(Get(gr, "hooks")))
                {
                    if (IsAnyOurs(h, port)) stripped = true;
                    else handlers.Add(h);
                }
                if (!stripped) kept.Add(gr);
                else if (handlers.Count > 0 && gr is Dictionary<string, object> group)
                    kept.Add(new Dictionary<string, object>(group) { ["hooks"] = handlers });
            }
            return kept;
        }

        static Dictionary<string, object> Hooks(Dictionary<string, object> root, bool create)
        {
            object h;
            var hooks = root.TryGetValue("hooks", out h) ? h as Dictionary<string, object> : null;
            if (hooks == null)
            {
                hooks = new Dictionary<string, object>();
                if (create) root["hooks"] = hooks;
            }
            return hooks;
        }

        internal static object Get(object o, string key)
        {
            var d = o as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        internal static IEnumerable<object> AsList(object o)
        {
            var e = o as IEnumerable;
            if (e == null || o is string || o is IDictionary) yield break;
            foreach (var x in e) yield return x;
        }

        internal static Dictionary<string, object> Load(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                return Json.Parse(File.ReadAllText(file, Encoding.UTF8)) as Dictionary<string, object>;
            }
            catch (Exception ex) { Log.Write("hook setup read: " + ex.Message); return null; }
        }

        internal static void Backup(string file)
        {
            string bak = file + ".bak-deskmate";
            if (File.Exists(file) && !File.Exists(bak)) File.Copy(file, bak);
        }

        internal static void Save(string file, Dictionary<string, object> root)
        {
            var sb = new StringBuilder();
            Write(sb, root, 0);
            sb.Append('\n');
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(tmp, file, null);
            else File.Move(tmp, file);
        }

        // Two-space JSON like Claude Code writes
        static void Write(StringBuilder sb, object v, int depth)
        {
            string pad = new string(' ', depth * 2), inner = new string(' ', depth * 2 + 2);
            var dict = v as IDictionary;
            if (dict != null)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                int i = 0;
                foreach (DictionaryEntry kv in dict)
                {
                    sb.Append(inner);
                    Str(sb, kv.Key.ToString());
                    sb.Append(": ");
                    Write(sb, kv.Value, depth + 1);
                    sb.Append(++i < dict.Count ? ",\n" : "\n");
                }
                sb.Append(pad).Append('}');
                return;
            }
            if (v is string) { Str(sb, (string)v); return; }
            if (v == null) { sb.Append("null"); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            var list = v as IEnumerable;
            if (list != null)
            {
                var items = new List<object>();
                foreach (var x in list) items.Add(x);
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    sb.Append(inner);
                    Write(sb, items[i], depth + 1);
                    sb.Append(i + 1 < items.Count ? ",\n" : "\n");
                }
                sb.Append(pad).Append(']');
                return;
            }
            sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
        }

        static void Str(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
