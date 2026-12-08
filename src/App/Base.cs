using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32;

namespace Deskmate
{
    static class Log
    {
        static readonly object sync = new object();

        public static string FilePath { get { return Path.Combine(Settings.Dir, "deskmate.log"); } }

        static string lastMessage;
        static DateTime lastUtc;
        static int repeats;

        public static void Write(string message)
        {
            try
            {
                lock (sync)
                {
                    // Repeated lines log once a minute
                    var now = DateTime.UtcNow;
                    if (message == lastMessage && (now - lastUtc).TotalSeconds < 60) { repeats++; return; }
                    Directory.CreateDirectory(Settings.Dir);
                    var info = new FileInfo(FilePath);
                    // Keep one older log file
                    if (info.Exists && info.Length > 512 * 1024)
                    {
                        string old = FilePath + ".1";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(FilePath, old);
                    }
                    var sb = new StringBuilder();
                    if (repeats > 0) sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ")).Append("(previous line ").Append(repeats).Append(" more times)").Append(Environment.NewLine);
                    sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ")).Append(message).Append(Environment.NewLine);
                    File.AppendAllText(FilePath, sb.ToString());
                    lastMessage = message;
                    lastUtc = now;
                    repeats = 0;
                }
            }
            catch { }
        }
    }

    // key=value store in %APPDATA%\Deskmate\settings.ini
    class Settings
    {
        // DESKMATE_DIR: isolated copy for test runs
        static readonly string testDir = Environment.GetEnvironmentVariable("DESKMATE_DIR");
        public static bool TestMode { get { return !string.IsNullOrEmpty(testDir); } }

        static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        public static readonly string Dir = TestMode ? Path.GetFullPath(testDir) : Path.Combine(AppData, "Deskmate");

        internal static void MigrateLegacyDirectory()
        {
            if (TestMode) return;
            string legacy = Path.Combine(AppData, "Tepi");
            if (!Directory.Exists(Dir) && Directory.Exists(legacy))
            {
                bool created;
                using (var oldInstance = new System.Threading.Mutex(true, @"Local\TepiIsland", out created))
                {
                    if (!created) throw new IOException("Close the previous app before opening Deskmate.");
                    Directory.Move(legacy, Dir);
                }
            }
            string oldLog = Path.Combine(Dir, "tepi.log");
            string log = Path.Combine(Dir, "deskmate.log");
            if (File.Exists(oldLog) && !File.Exists(log)) File.Move(oldLog, log);
        }

        // Agent config home; tests get a fake
        public static string Home
        {
            get
            {
                string home = Environment.GetEnvironmentVariable("DESKMATE_HOME");
                if (!string.IsNullOrEmpty(home)) return home;
                return TestMode ? Path.Combine(Dir, "home") : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }
        }

        public static bool FakeHome { get { return TestMode || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DESKMATE_HOME")); } }

        static int StableHash32(string s)
        {
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < s.Length; i++) h = (h ^ s[i]) * 16777619u;
                return (int)(h & 0x7fffffff);
            }
        }

        // Test copies run beside the real island; deterministic across .NET 8 processes
        public static string MutexName
        {
            get { return TestMode ? @"Local\DeskmateIsland-" + StableHash32(Dir.ToLowerInvariant()) : @"Local\DeskmateIsland"; }
        }

        readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly string FilePath = Path.Combine(Dir, "settings.ini");
        readonly object saveLock = new object();
        readonly object writeLock = new object();
        System.Threading.Timer deferredSave;
        bool savePending;

        // No settings file yet: a first run
        public readonly bool Fresh;

        // The island's live instance; background writers use it so their keys are not overwritten by its next save
        internal static Settings Shared;

        public Settings() { Fresh = !File.Exists(FilePath); Load(); }

        public void Load()
        {
            // Parse outside the lock into a scratch map, then swap in atomically: concurrent readers never see a half-loaded or cleared state, and a failed read keeps the old values
            var fresh = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!ParseInto(fresh)) return;
            string banner;
            if (fresh.TryGetValue("notif.banner", out banner) && banner == "tepi") fresh["notif.banner"] = "deskmate";
            lock (values)
            {
                values.Clear();
                foreach (var kv in fresh) values[kv.Key] = kv.Value;
            }
        }

        bool ParseInto(Dictionary<string, string> values)
        {
            try
            {
                if (!File.Exists(FilePath)) return true;
                // Shared read; saves may replace it
                using (var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                {
                    string raw;
                    while ((raw = sr.ReadLine()) != null)
                    {
                        var line = raw.Trim().TrimStart('﻿');
                        if (line.Length == 0 || line[0] == '#') continue;
                        int eq = line.IndexOf('=');
                        if (eq > 0) values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                }
            }
            catch (Exception ex) { Log.Write("settings load: " + ex.Message); return false; }
            return true;
        }

        public void Save()
        {
            lock (saveLock)
            {
                savePending = false;
                if (deferredSave != null) deferredSave.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
            }
            WriteNow();
        }

        // Coalesces rapid continuous edits (e.g. slider drags) into one atomic disk write
        public void SaveDeferred(int delayMs = 180)
        {
            lock (saveLock)
            {
                savePending = true;
                if (deferredSave == null)
                    deferredSave = new System.Threading.Timer(delegate { FlushSave(); }, null, delayMs, System.Threading.Timeout.Infinite);
                else
                    deferredSave.Change(delayMs, System.Threading.Timeout.Infinite);
            }
        }

        public void FlushSave()
        {
            bool run;
            lock (saveLock)
            {
                run = savePending;
                savePending = false;
                if (deferredSave != null) deferredSave.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
            }
            if (run) WriteNow();
        }

        void WriteNow()
        {
            lock (writeLock)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    var sb = new StringBuilder();
                    lock (values)
                    {
                        var keys = new List<string>(values.Keys);
                        keys.Sort(StringComparer.OrdinalIgnoreCase);
                        foreach (var k in keys) sb.Append(k).Append('=').Append(values[k]).Append("\r\n");
                    }
                    AtomicFile.Write(FilePath, new UTF8Encoding(false).GetBytes(sb.ToString()));
                }
                catch (Exception ex) { Log.Write("settings save: " + ex.Message); }
            }
        }

        public bool Has(string key) { string v; lock (values) return values.TryGetValue(key, out v) && v.Length > 0; }

        public string Get(string key, string fallback)
        {
            string v;
            lock (values) return values.TryGetValue(key, out v) ? v : fallback;
        }

        public int GetInt(string key, int fallback)
        {
            int v;
            return int.TryParse(Get(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        public bool GetBool(string key, bool fallback)
        {
            string v = Get(key, "");
            if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        public void Set(string key, object value)
        {
            // One key=value per line: a line break or '=' in the key, or a line break in the value, would write a second key
            if (string.IsNullOrWhiteSpace(key) || key.IndexOfAny(BadKeyChars) >= 0) { Log.Write("settings: rejected key"); return; }
            if (value is bool) value = (bool)value ? "1" : "0";
            string s = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            if (s.IndexOfAny(BadValueChars) >= 0) s = s.Replace("\0", "").Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
            lock (values) values[key] = s;
        }

        static readonly char[] BadKeyChars = { '\r', '\n', '=', '\0' };
        static readonly char[] BadValueChars = { '\r', '\n', '\0' };

        public void Remove(string key) { lock (values) values.Remove(key); }

        public List<string> Keys() { lock (values) return new List<string>(values.Keys); }

        public void Toggle(string key, bool fallback)
        {
            Set(key, !GetBool(key, fallback));
            Save();
        }
    }

    static class AppExe
    {
        // Safe for .NET 10 PublishSingleFile where Assembly.Location is empty.
        public static string Path
        {
            get
            {
                string p = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(p)) return p;
                return System.Windows.Forms.Application.ExecutablePath;
            }
        }
    }

    // One startup path: a per-user logon task starts without the Run-key startup delay and needs no elevation.
    // Legacy Run values are only read as a fallback and are removed whenever the switch is changed.
    static class AutoStart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string TaskName = "Deskmate-AtLogon";

        public static bool Enabled
        {
            get
            {
                string xml, err;
                if (Schtasks("/Query /TN " + TaskName + " /XML", out xml, out err) == 0
                    && (xml ?? "").IndexOf("<Enabled>false</Enabled>", StringComparison.OrdinalIgnoreCase) < 0)
                    return true;
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && (k.GetValue("Deskmate") != null || k.GetValue("Tepi") != null);
            }
            set
            {
                if (Settings.TestMode) { Log.Write("test mode: autostart untouched"); return; }
                string output, err;
                if (value)
                {
                    string file = Path.Combine(Path.GetTempPath(), "deskmate-task-" + Guid.NewGuid().ToString("N") + ".xml");
                    try
                    {
                        File.WriteAllText(file, TaskXml(), Encoding.Unicode);
                        if (Schtasks("/Create /TN " + TaskName + " /XML \"" + file + "\" /F", out output, out err) != 0)
                            throw new InvalidOperationException("task create failed: " + err.Trim());
                    }
                    finally { try { File.Delete(file); } catch (Exception) { } }
                }
                else if (Schtasks("/Query /TN " + TaskName, out output, out err) == 0
                    && Schtasks("/Delete /TN " + TaskName + " /F", out output, out err) != 0)
                    throw new InvalidOperationException("task delete failed: " + err.Trim());
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    k.DeleteValue("Deskmate", false);
                    k.DeleteValue("Tepi", false);
                }
            }
        }

        static string TaskXml()
        {
            var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            string exe = System.Windows.Forms.Application.ExecutablePath;
            Func<string, string> x = System.Security.SecurityElement.Escape;
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n"
                + "<Task version=\"1.3\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n"
                + "  <RegistrationInfo><Description>Start Deskmate at sign-in without delay for this user.</Description></RegistrationInfo>\r\n"
                + "  <Principals><Principal id=\"Author\"><UserId>" + x(id.User.Value) + "</UserId><LogonType>InteractiveToken</LogonType></Principal></Principals>\r\n"
                + "  <Settings><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>"
                + "<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><Priority>4</Priority></Settings>\r\n"
                + "  <Triggers><LogonTrigger><UserId>" + x(id.Name) + "</UserId></LogonTrigger></Triggers>\r\n"
                + "  <Actions Context=\"Author\"><Exec><Command>" + x(exe) + "</Command><WorkingDirectory>" + x(Path.GetDirectoryName(exe)) + "</WorkingDirectory></Exec></Actions>\r\n"
                + "</Task>\r\n";
        }

        static int Schtasks(string args, out string output, out string error)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(10000))
                {
                    try { p.Kill(); } catch (Exception) { }
                    try { p.WaitForExit(2000); } catch (Exception) { }
                    output = "";
                    error = "schtasks timed out";
                    return -1;
                }
                output = stdout.Result;
                error = stderr.Result;
                return p.ExitCode;
            }
        }
    }

    // Damped spring; K/D retuned for jelly
    class Spring
    {
        public float Value, Velocity, Target, K, D;
        readonly float epsilon;

        public Spring(float value, float k, float d, float epsilon)
        {
            Value = Target = value;
            K = k;
            D = d;
            this.epsilon = epsilon;
        }

        public void Step(float dt)
        {
            if (Settled) { Value = Target; Velocity = 0; return; }
            int steps = Math.Max(1, (int)Math.Ceiling(dt / 0.002f));
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                Velocity += (-K * (Value - Target) - D * Velocity) * h;
                Value += Velocity * h;
            }
        }

        public bool Settled { get { return Math.Abs(Value - Target) < epsilon && Math.Abs(Velocity) < epsilon * 6; } }

        public void Snap(float v) { Value = Target = v; Velocity = 0; }
    }

    enum JuiceLevel { Calm = 0, Balanced = 1, Lively = 2 }

    // Reduced motion: Windows setting or Deskmate's
    static class Anim
    {
        public static bool Reduced;
        // motion.feel: tenang, bawaan, lincah
        public static float Pace = 1, Bounce = 1;
        // motion.juice: tenang, seimbang, meriah
        public static JuiceLevel Juice { get; private set; }
        // Amplitude for one-shot effects; 0 means skip the effect
        public static float JuiceScale { get { return Reduced || Juice == JuiceLevel.Calm ? 0f : Juice == JuiceLevel.Lively ? 1.6f : 1f; } }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SystemParametersInfo(uint action, uint param, out bool value, uint winIni);

        // motion.reduce: auto, 1, 0
        public static void Read(Settings settings)
        {
            string feel = settings.Get("motion.feel", "bawaan");
            string juice = settings.Get("motion.juice", "seimbang");
            Juice = juice == "tenang" ? JuiceLevel.Calm : juice == "meriah" ? JuiceLevel.Lively : JuiceLevel.Balanced;
            Pace = feel == "tenang" ? 1.15f : feel == "lincah" ? 0.88f : 1;
            Bounce = feel == "tenang" ? 0 : feel == "lincah" ? 0.85f : 1;
            string v = settings.Get("motion.reduce", "auto");
            if (v == "1") { Reduced = true; return; }
            if (v == "0") { Reduced = false; return; }
            bool on;
            Reduced = SystemParametersInfo(0x1042, 0, out on, 0) && !on;
        }

        public static float Response(float seconds) { return seconds * Pace; }

        // Calm never overshoots
        public static float Damping(float zeta)
        {
            if (Reduced || Bounce == 0) return Math.Max(1f, zeta);
            return zeta >= 1 ? zeta : Math.Max(0.45f, zeta * Bounce);
        }
    }

    static class Ease
    {
        public static float Clamp01(float t) { return t < 0 ? 0 : t > 1 ? 1 : t; }
        public static float OutCubic(float t) { t = Clamp01(t); float u = 1 - t; return 1 - u * u * u; }
        public static float OutQuart(float t) { t = Clamp01(t); float u = 1 - t; float u2 = u * u; return 1 - u2 * u2; }
        public static float InOutCubic(float t) { t = Clamp01(t); return t < 0.5f ? 4 * t * t * t : 1 - (float)Math.Pow(-2 * t + 2, 3) / 2; }
        public static float OutBack(float t)
        {
            t = Clamp01(t);
            const float c1 = 1.5f, c3 = c1 + 1;
            float u = t - 1;
            return 1 + c3 * u * u * u + c1 * u * u;
        }

        public static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
    }

    // Loose JSON access over System.Text.Json
    static class Json
    {
        static readonly JsonSerializerOptions StjOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, IncludeFields = true };

        public static object Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            try { using (var doc = JsonDocument.Parse(text)) return Unpack(doc.RootElement); }
            catch (JsonException ex) { throw new ArgumentException(ex.Message, ex); }
        }

        public static string Encode(object value)
        {
            return JsonSerializer.Serialize(value, StjOpts);
        }

        public static T Decode<T>(string text)
        {
            if (string.IsNullOrEmpty(text)) return default(T);
            return JsonSerializer.Deserialize<T>(text, StjOpts);
        }

        static object Unpack(JsonElement el)
        {
            switch (el.ValueKind)
            {
                case JsonValueKind.Object:
                    var dict = new Dictionary<string, object>();
                    foreach (var p in el.EnumerateObject()) dict[p.Name] = Unpack(p.Value);
                    return dict;
                case JsonValueKind.Array:
                    var list = new List<object>();
                    foreach (var item in el.EnumerateArray()) list.Add(Unpack(item));
                    return list.ToArray();
                case JsonValueKind.String:
                    return el.GetString();
                case JsonValueKind.Number:
                    if (el.TryGetInt32(out int i32)) return i32;
                    if (el.TryGetInt64(out long i64)) return i64;
                    return el.GetDouble();
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                default:
                    return null;
            }
        }

        // Sorted keys: same request, same text
        public static string Canonical(object value)
        {
            var sb = new StringBuilder();
            Canon(value, sb);
            return sb.ToString();
        }

        static void Canon(object o, StringBuilder sb)
        {
            var d = o as Dictionary<string, object>;
            if (d != null)
            {
                var keys = new List<string>(d.Keys);
                keys.Sort(StringComparer.Ordinal);
                sb.Append('{');
                for (int i = 0; i < keys.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(Encode(keys[i])).Append(':');
                    Canon(d[keys[i]], sb);
                }
                sb.Append('}');
                return;
            }
            var list = o as ArrayList;
            var arr = o as object[] ?? (list != null ? list.ToArray() : null);
            if (arr != null)
            {
                sb.Append('[');
                for (int i = 0; i < arr.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    Canon(arr[i], sb);
                }
                sb.Append(']');
                return;
            }
            sb.Append(Encode(o));
        }

        public static string Sha256(string text)
        {
            using (var h = SHA256.Create())
            {
                var bytes = h.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
                var sb = new StringBuilder(64);
                foreach (var b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static Dictionary<string, object> Obj(object o, string key)
        {
            var d = o as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        public static object[] Arr(object o, string key)
        {
            var d = o as Dictionary<string, object>;
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return new object[0];
            var a = v as object[];
            if (a != null) return a;
            var list = v as ArrayList;
            return list != null ? list.ToArray() : new object[0];
        }

        public static string Str(object o, string key)
        {
            var d = o as Dictionary<string, object>;
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return "";
            // Objects and arrays: no type names
            if (v is ICollection) return "";
            return v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static double Num(object o, string key, double fallback)
        {
            var d = o as Dictionary<string, object>;
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
            catch (Exception) { return fallback; }
        }

        public static DateTime Time(object o, string key)
        {
            DateTime t;
            string s = Str(o, key);
            if (s.Length > 0 && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t))
                return DateTime.SpecifyKind(t, DateTimeKind.Utc);
            return DateTime.MinValue;
        }
    }

    class WebResult
    {
        public int Status;
        public string Body = "";
        public string Location;
        public bool Ok { get { return Status >= 200 && Status < 300; } }
    }

    static class Web
    {
        static readonly HttpClient FollowClient = NewClient(true);
        static readonly HttpClient RawClient = NewClient(false);

        static HttpClient NewClient(bool autoRedirect)
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = autoRedirect,
                // Gzip only: zlib deflate headers vary across servers
                AutomaticDecompression = DecompressionMethods.GZip,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                SslOptions = new System.Net.Security.SslClientAuthenticationOptions
                {
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
                }
            };
            return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        }

        internal static HttpResponseMessage SendMessage(HttpRequestMessage req, int timeoutMs, bool followRedirects = true, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
        {
            if (!req.Headers.Contains("User-Agent"))
                req.Headers.TryAddWithoutValidation("User-Agent", "Deskmate/" + Island.AppVersion + " (+https://github.com/movlution/deskmate)");
            var client = followRedirects ? FollowClient : RawClient;
            using (var cts = timeoutMs > 0 ? new CancellationTokenSource(timeoutMs) : null)
            {
                CancellationToken token = cts != null ? cts.Token : CancellationToken.None;
                return client.Send(req, completion, token);
            }
        }

        // Status 0: no response at all
        public static WebResult Send(string method, string url, Dictionary<string, string> headers, string body, int timeoutMs, bool followRedirects = true)
        {
            var result = new WebResult();
            try
            {
                using (var req = new HttpRequestMessage(new HttpMethod(method), url))
                {
                    string contentType = null;
                    if (headers != null)
                    {
                        foreach (var h in headers)
                        {
                            if (string.Equals(h.Key, "Content-Type", StringComparison.OrdinalIgnoreCase)) contentType = h.Value;
                            else req.Headers.TryAddWithoutValidation(h.Key, h.Value);
                        }
                    }
                    if (body != null)
                    {
                        var bytes = Encoding.UTF8.GetBytes(body);
                        req.Content = new ByteArrayContent(bytes);
                        req.Content.Headers.TryAddWithoutValidation("Content-Type", contentType ?? "application/json");
                    }
                    using (var resp = SendMessage(req, timeoutMs, followRedirects, HttpCompletionOption.ResponseContentRead))
                    {
                        result.Status = (int)resp.StatusCode;
                        if (resp.Headers.Location != null) result.Location = resp.Headers.Location.OriginalString;
                        result.Body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    }
                }
            }
            // Dropped mid-body, timeout, or unreachable: treat as no response
            catch (Exception ex) { result.Status = 0; result.Body = ex.Message; }
            return result;
        }
    }

    // Temp file then swap: no half-written files
    static class AtomicFile
    {
        static readonly object WriteGate = new object();

        public static void Write(string path, byte[] data)
        {
            // Own temp file per write: parallel writers in other threads or processes never share or delete it
            string tmp = path + "." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "." + Guid.NewGuid().ToString("N") + ".tmp";
            lock (WriteGate)
            {
                try
                {
                    File.WriteAllBytes(tmp, data);
                    for (int i = 0; ; i++)
                    {
                        try { File.Move(tmp, path, true); return; }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                        {
                            if (i >= 5) break;
                            System.Threading.Thread.Sleep(15);
                        }
                    }
                    // Overwrite rename refused (odd file system or transient reader lock): plain copy fallback
                    File.Copy(tmp, path, true);
                }
                finally
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); }
                    catch (Exception) { }
                }
            }
        }
    }

    // DPAPI, bound to the current Windows user
    static class Vault
    {
        public static void Save(string path, string secret)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser);
            AtomicFile.Write(path, data);
        }

        public static string Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
            }
            catch (Exception ex) { Log.Write("vault: " + ex.Message); return null; }
        }

        public static void Delete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                // A crashed swap leaves its copy
                if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
            }
            catch (Exception ex) { Log.Write("vault delete: " + ex.Message); }
        }
    }

    // DESKMATE_FPS=1: per-section frame cost
    static class Prof
    {
        public static readonly bool On = Environment.GetEnvironmentVariable("DESKMATE_FPS") == "1";
        static readonly Dictionary<string, double> sums = new Dictionary<string, double>();
        static readonly System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();

        public static double T() { return On ? watch.Elapsed.TotalMilliseconds : 0; }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern int GetCurrentThreadId();

        // OS thread id to name
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> Threads = new System.Collections.Concurrent.ConcurrentDictionary<int, string>();

        public static System.Threading.ThreadStart Wrap(System.Threading.ThreadStart run)
        {
            if (!On) return run;
            return delegate { Threads[GetCurrentThreadId()] = System.Threading.Thread.CurrentThread.Name ?? "?"; run(); };
        }

        static readonly Dictionary<string, double> frame = new Dictionary<string, double>();

        public static void Add(string key, double since)
        {
            if (!On) return;
            double took = watch.Elapsed.TotalMilliseconds - since, v;
            sums.TryGetValue(key, out v);
            sums[key] = v + took;
            frame.TryGetValue(key, out v);
            frame[key] = v + took;
        }

        // One frame's breakdown, if slow
        public static string EndFrame(double ms)
        {
            string slow = null;
            if (On && ms > 12)
            {
                var sb = new StringBuilder();
                foreach (var kv in frame) sb.Append(kv.Key).Append('=').Append(kv.Value.ToString("0.0")).Append(' ');
                slow = sb.ToString();
            }
            frame.Clear();
            return slow;
        }

        public static string Dump(int frames)
        {
            var sb = new StringBuilder();
            foreach (var kv in sums) sb.Append(kv.Key).Append('=').Append((kv.Value / Math.Max(1, frames)).ToString("0.00")).Append(' ');
            sums.Clear();
            return sb.ToString();
        }
    }

    // Startup timeline, always on and log-only: one line when the first frame is up.
    // Marks are cheap enough to leave in place; the log line replaces guesswork.
    static class Boot
    {
        static readonly System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        static readonly List<string> marks = new List<string>();
        static readonly object gate = new object();
        // Frame reads this without the lock to skip the call; Ready re-checks inside it
        public static volatile bool Logged;

        // Marks are relative to the previous one, so they read as a step budget
        public static void Mark(string name)
        {
            // Once the line is out, later marks would only pile up for the life of the process
            if (Logged) return;
            lock (gate)
            {
                if (Logged) return;
                marks.Add(name + "=" + watch.Elapsed.TotalMilliseconds.ToString("0"));
            }
        }

        // Once, first painted frame: the number that matters is the last one
        public static void Ready()
        {
            lock (gate)
            {
                if (Logged) return;
                Logged = true;
                var sb = new StringBuilder("boot ").Append(watch.Elapsed.TotalMilliseconds.ToString("0")).Append("ms");
                double prev = 0;
                foreach (var m in marks)
                {
                    int eq = m.IndexOf('=');
                    double at = double.Parse(m.Substring(eq + 1), CultureInfo.InvariantCulture);
                    sb.Append(' ').Append(m.Substring(0, eq)).Append('+').Append((at - prev).ToString("0"));
                    prev = at;
                }
                Log.Write(sb.ToString());
            }
        }
    }

    static class Fmt
    {
        static readonly CultureInfo idCulture = new CultureInfo("id-ID"), enCulture = new CultureInfo("en-US");
        // Dates follow the UI language
        public static CultureInfo Id { get { return Lang.English ? enCulture : idCulture; } }

        public static string Bytes(long n)
        {
            if (n < 1024) return n + " B";
            if (n < 1024 * 1024) return (n / 1024.0).ToString("0", Id) + " KB";
            if (n < 1024L * 1024 * 1024) return (n / 1048576.0).ToString(n < 100L * 1048576 ? "0.0" : "0", Id) + " MB";
            return (n / 1073741824.0).ToString("0.00", Id) + " GB";
        }

        // clock.24: 24-hour, or 12-hour with am/pm
        public static bool H24 = true;

        public static string Hm(DateTime local)
        {
            if (H24) return local.ToString("HH.mm", CultureInfo.InvariantCulture);
            return local.ToString("h.mm", CultureInfo.InvariantCulture) + (local.Hour < 12 ? " am" : " pm");
        }

        // Big clocks drop am/pm, like a phone
        public static string Clock(DateTime local) { return local.ToString(H24 ? "HH.mm" : "h.mm", CultureInfo.InvariantCulture); }

        static readonly string[] agoMinsEn = new string[60], agoMinsId = new string[60];
        static readonly string[] agoHoursEn = new string[24], agoHoursId = new string[24];
        static readonly string[] agoDaysEn = new string[32], agoDaysId = new string[32];

        public static string Ago(DateTime utc)
        {
            var d = DateTime.UtcNow - utc;
            if (d.TotalSeconds < 45) return Lang.T("baru saja");
            bool en = Lang.English;
            if (d.TotalMinutes < 60)
            {
                int m = Math.Max(0, (int)d.TotalMinutes);
                var arr = en ? agoMinsEn : agoMinsId;
                return arr[m] ?? (arr[m] = m + Lang.T(" mnt lalu"));
            }
            if (d.TotalHours < 24)
            {
                int h = Math.Max(0, (int)d.TotalHours);
                var arr = en ? agoHoursEn : agoHoursId;
                return arr[h] ?? (arr[h] = h + Lang.T(" jam lalu"));
            }
            int days = Math.Max(0, (int)d.TotalDays);
            if (days < agoDaysEn.Length)
            {
                var arr = en ? agoDaysEn : agoDaysId;
                return arr[days] ?? (arr[days] = days + Lang.T(" hari lalu"));
            }
            return days + Lang.T(" hari lalu");
        }

        // Age without "ago": 5 min, 3 h
        public static string AgoShort(DateTime utc)
        {
            var d = DateTime.UtcNow - utc;
            if (d.TotalSeconds < 45) return Lang.T("baru saja");
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + Lang.T(" mnt");
            if (d.TotalHours < 24) return (int)d.TotalHours + Lang.T(" jam");
            return (int)d.TotalDays + Lang.T(" hari");
        }

        public static string Clock(double ms)
        {
            int s = (int)Math.Max(0, ms / 1000);
            return (s / 60) + ":" + (s % 60).ToString("00");
        }

        // Compact countdown: 2j 14m, 48m, 3h
        public static string Left(TimeSpan t)
        {
            if (t.TotalMinutes < 1) return "<1m";
            if (t.TotalHours < 1) return (int)t.TotalMinutes + "m";
            if (t.TotalHours < 24) return (int)t.TotalHours + (Lang.English ? "h " : "j ") + t.Minutes + "m";
            return (int)t.TotalDays + (Lang.English ? "d" : "h");
        }

        // Bidi, zero-width, control: shown, never obeyed
        public static string Visible(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            StringBuilder sb = null;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool hidden = Hidden(c);
                if (!hidden && c != '\r') { if (sb != null) sb.Append(c); continue; }
                if (sb == null) sb = new StringBuilder(s, 0, i, s.Length + 16);
                if (hidden) sb.Append("<U+").Append(((int)c).ToString("X4")).Append('>');
            }
            return sb == null ? s : sb.ToString();
        }

        // Same set, dropped silently
        public static string StripHidden(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) if (!Hidden(c)) sb.Append(c);
            return sb.ToString();
        }

        static bool Hidden(char c)
        {
            return (c < 0x20 && c != '\n' && c != '\t' && c != '\r') || (c >= 0x7F && c <= 0x9F) || c == 0x00AD || c == 0x061C || c == 0x180E ||
                   (c >= 0x200B && c <= 0x200F) || (c >= 0x202A && c <= 0x202E) || (c >= 0x2060 && c <= 0x2069) || c == 0xFEFF;
        }

        public static string OneLine(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
            var clean = new StringBuilder(s.Length);
            // Keep joiners used by emoji sequences and connected scripts.
            foreach (char c in s) if (!Hidden(c) || c == '\u200C' || c == '\u200D') clean.Append(c);
            s = clean.ToString();
            s = s.Trim();
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            if (max <= 0) return "";
            if (s.Length <= max) return s;
            int cut = max;
            if (cut > 0 && char.IsHighSurrogate(s[cut - 1]) && char.IsLowSurrogate(s[cut])) cut--;
            // Stop on a whole text element; a bare surrogate or trailing joiner renders as garbage.
            int end = 0;
            var elements = System.Globalization.StringInfo.GetTextElementEnumerator(s);
            while (elements.MoveNext())
            {
                int next = elements.ElementIndex + elements.GetTextElement().Length;
                if (next > cut) break;
                end = next;
            }
            if (end == 0) end = cut;
            while (end > 0 && (s[end - 1] == '\u200C' || s[end - 1] == '\u200D')) end--;
            return s.Substring(0, end);
        }
    }
}
