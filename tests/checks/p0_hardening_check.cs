using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        // Regression checks for Sprint 1 P0 hardening: Suruh confirmation + keys, PDF DoS caps,
        // Cloudflared signature enforcement, Combo privacy guard, CitySuggest coords, Dock/Notif fixes, and .NET 10 Process.Start.
        public static class P0HardeningCheck
        {
            static void Assert(bool cond, string msg)
            {
                if (!cond) throw new Exception(msg);
            }

            static byte[] DeflateZlib(int rawLen)
            {
                var ms = new MemoryStream();
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);
                using (var z = new DeflateStream(ms, CompressionLevel.Fastest, true))
                {
                    var chunk = new byte[65536];
                    int left = rawLen;
                    while (left > 0)
                    {
                        int n = Math.Min(chunk.Length, left);
                        z.Write(chunk, 0, n);
                        left -= n;
                    }
                }
                return ms.ToArray();
            }

            static void CheckSuruhConfirm()
            {
                // Destructive, sensitive, external-open, recording, sync, and audio device changes must require confirmation
                var mustConfirm = new[]
                {
                    new[] { "manage_system", "lock" },
                    new[] { "manage_settings", "clipboard" },
                    new[] { "manage_task", "delete" },
                    new[] { "manage_task", "delete_list" },
                    new[] { "manage_task", "clear" },
                    new[] { "manage_note", "delete" },
                    new[] { "manage_calendar", "cancel" },
                    new[] { "manage_calendar", "open_link" },
                    new[] { "manage_reminder", "remove_ibadah" },
                    new[] { "manage_reminder", "set_wellness" },
                    new[] { "manage_shelf_clipboard", "clear_clips" },
                    new[] { "manage_shelf_clipboard", "clear_shelf" },
                    new[] { "manage_shelf_clipboard", "remove_shelf" },
                    new[] { "manage_shelf_clipboard", "open_shelf" },
                    new[] { "manage_tools", "start_rapat" },
                    new[] { "manage_tools", "stop_rapat" },
                    new[] { "manage_tools", "tidy_downloads" },
                    new[] { "manage_tools", "undo_tidy" },
                    new[] { "manage_integrations", "sync_all" },
                    new[] { "manage_integrations", "sync_google" },
                    new[] { "manage_integrations", "refresh_tasks" },
                    new[] { "manage_media", "toggle_mic" },
                    new[] { "manage_media", "set_mic_mute" },
                    new[] { "manage_media", "switch_output" },
                };
                foreach (var pair in mustConfirm)
                    Assert(NeedsConfirmAction(pair[0], pair[1]), "Expected confirmation for " + pair[0] + ":" + pair[1]);

                // Safe routine actions stay direct
                var mustAllow = new[]
                {
                    new[] { "manage_task", "add" },
                    new[] { "manage_task", "complete" },
                    new[] { "manage_timer", "start" },
                    new[] { "manage_media", "play_pause" },
                    new[] { "open_deskmate", "open" },
                };
                foreach (var pair in mustAllow)
                    Assert(!NeedsConfirmAction(pair[0], pair[1]), "Did not expect confirmation for " + pair[0] + ":" + pair[1]);

                // Argument-dependent update/edit checks on NeedsConfirm
                var stub = (Island)RuntimeHelpers.GetUninitializedObject(typeof(Island));
                Assert(stub.NeedsConfirm("manage_note", new Dictionary<string, object> { { "action", "update" }, { "content", "overwritten" } }),
                    "Note content replacement must require confirmation");
                Assert(!stub.NeedsConfirm("manage_note", new Dictionary<string, object> { { "action", "update" }, { "title", "renamed" } }),
                    "Title-only note update should not require confirmation");
                Assert(stub.NeedsConfirm("manage_task", new Dictionary<string, object> { { "action", "update" }, { "clear_due", true } }),
                    "Clearing task due date must require confirmation");
                Assert(stub.NeedsConfirm("manage_task", new Dictionary<string, object> { { "action", "update" }, { "notes", "new body" } }),
                    "Overwriting task notes must require confirmation");
                Assert(stub.NeedsConfirm("manage_calendar", new Dictionary<string, object> { { "action", "edit" }, { "location", "" } }),
                    "Clearing calendar location must require confirmation");
            }

            static void CheckPdfLimits()
            {
                // Nesting depth: 64 nested arrays ok, 65 throws InvalidDataException
                string ok64 = new string('[', 64) + new string(']', 64);
                var lex64 = new PdfLexer(Encoding.ASCII.GetBytes(ok64), 0);
                Assert(lex64.Value() != null, "64 nested arrays should parse");

                string bad65 = new string('[', 65) + new string(']', 65);
                bool threwArr = false;
                try { new PdfLexer(Encoding.ASCII.GetBytes(bad65), 0).Value(); }
                catch (InvalidDataException) { threwArr = true; }
                Assert(threwArr, "65 nested arrays must throw InvalidDataException");

                var dictSb = new StringBuilder();
                for (int i = 0; i < 65; i++) dictSb.Append("<</A ");
                dictSb.Append("1");
                for (int i = 0; i < 65; i++) dictSb.Append(">>");
                bool threwDict = false;
                try { new PdfLexer(Encoding.ASCII.GetBytes(dictSb.ToString()), 0).Value(); }
                catch (InvalidDataException) { threwDict = true; }
                Assert(threwDict, "65 nested dicts must throw InvalidDataException");

                // Inflate cap: small ok, >64 MiB returns null
                var small = PdfLite.Inflate(DeflateZlib(4096));
                Assert(small != null && small.Length == 4096, "Small zlib inflate should succeed");
                var bomb = PdfLite.Inflate(DeflateZlib(64 * 1024 * 1024 + 1));
                Assert(bomb == null, "Flate stream above 64 MiB must return null");

                // File size cap: 128 MiB + 1 byte sparse temp file throws InvalidDataException
                string tmp = Path.Combine(Path.GetTempPath(), "deskmate-bigpdf-" + Guid.NewGuid().ToString("N") + ".pdf");
                try
                {
                    using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        fs.SetLength(128L * 1024 * 1024 + 1);
                    bool threwBig = false;
                    try { PdfFile.Open(tmp); }
                    catch (InvalidDataException) { threwBig = true; }
                    Assert(threwBig, "PdfFile.Open must reject files larger than 128 MiB");
                }
                finally
                {
                    try { File.Delete(tmp); } catch (Exception) { }
                }
            }

            static void CheckCloudflaredSignature()
            {
                string tmp = Path.Combine(Path.GetTempPath(), "deskmate-fake-cf-" + Guid.NewGuid().ToString("N") + ".exe");
                try
                {
                    File.WriteAllBytes(tmp, Encoding.ASCII.GetBytes("MZ-not-a-signed-cloudflared"));
                    string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    string rejected;
                    string picked = CloudflaredTunnel.SelectSignedExecutable(new[] { tmp, explorer }, out rejected);
                    Assert(picked == null, "Unsigned dummy and Microsoft-signed explorer.exe must both be rejected");
                    Assert(string.Equals(rejected, Path.GetFullPath(tmp), StringComparison.OrdinalIgnoreCase),
                        "First rejected candidate path must be reported");
                }
                finally
                {
                    try { File.Delete(tmp); } catch (Exception) { }
                }
            }

            static void CheckComboPrivacy()
            {
                Assert(IsComboSensitiveWindow("1password.exe", "Vault"), "1Password must be treated as sensitive");
                Assert(IsComboSensitiveWindow("keepassxc.exe", "Main"), "KeePassXC must be treated as sensitive");
                Assert(IsComboSensitiveWindow("bitwarden.exe", "Bitwarden"), "Bitwarden must be treated as sensitive");
                Assert(IsComboSensitiveWindow("chrome.exe", "Sign in - GitHub"), "Sign-in window title must be treated as sensitive");
                Assert(IsComboSensitiveWindow("msedge.exe", "InPrivate"), "InPrivate window title must be treated as sensitive");
                Assert(!IsComboSensitiveWindow("notepad.exe", "notes.txt"), "Normal notepad window should not be treated as sensitive");

                // Live Island secret focus guard: clears HUD + last keycap and blocks strokes while active
                using (var isle = new Island())
                {
                    isle.settings.Set("keys.combo", "1");
                    isle.ResetCombo();
                    Assert(isle.RegisterComboKeystroke(0x41), "1st keystroke should register");
                    isle.ReleaseComboKey(0x41);
                    Assert(isle.RegisterComboKeystroke(0x42), "2nd keystroke should register");
                    isle.ReleaseComboKey(0x42);
                    Assert(isle.RegisterComboKeystroke(0x43), "3rd keystroke should register");
                    isle.ReleaseComboKey(0x43);
                    Assert(isle.ComboShowing, "ComboShowing should be active after 3 hits");
                    Assert(!string.IsNullOrEmpty(isle.comboLastKey), "comboLastKey should be populated before secret focus");

                    isle.SetComboSecretFocus(true);
                    Assert(!isle.ComboShowing, "ComboShowing must immediately turn false on password focus");
                    Assert(isle.comboLastKey == "", "comboLastKey must be cleared on password focus");
                    Assert(!isle.RegisterComboKeystroke(0x50), "Keystrokes must be rejected during password focus");
                    Assert(isle.comboLastKey == "", "comboLastKey must remain empty after rejected stroke");

                    isle.SetComboSecretFocus(false);
                    Assert(isle.RegisterComboKeystroke(0x50), "Keystrokes must resume after leaving password focus");
                    isle.ReleaseComboKey(0x50);
                    isle.ResetCombo();
                }
            }

            static void CheckCitySuggestCoords()
            {
                using (var host = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(220, 180), ClientSize = new Size(420, 320), ShowInTaskbar = false, Opacity = 0 })
                using (var box = new TextBox { Location = new Point(24, 24), Size = new Size(180, 26) })
                using (var suggest = new CitySuggest(1f))
                {
                    host.Controls.Add(box);
                    host.Controls.Add(suggest);
                    host.Show();
                    try
                    {
                        suggest.Bind(new[] { "Jakarta", "Bandung" });
                        suggest.ShowUnder(box, null);
                        Assert(suggest.Visible, "CitySuggest should be visible after ShowUnder");

                        // Click inside box (client 8,8) must keep suggest open even though form is at (220,180)
                        var inBox = Message.Create(box.Handle, 0x0201, IntPtr.Zero, (IntPtr)((8 << 16) | 8));
                        suggest.PreFilterMessage(ref inBox);
                        Assert(suggest.Visible, "Click inside anchor box must not close CitySuggest");

                        // Click inside suggest list (client 10,10) must keep suggest open
                        var inList = Message.Create(suggest.Handle, 0x0201, IntPtr.Zero, (IntPtr)((10 << 16) | 10));
                        suggest.PreFilterMessage(ref inList);
                        Assert(suggest.Visible, "Click inside CitySuggest list must not close it");

                        // Click on host form away from both box and suggest must close suggest
                        var outside = Message.Create(host.Handle, 0x0201, IntPtr.Zero, (IntPtr)((280 << 16) | 380));
                        suggest.PreFilterMessage(ref outside);
                        Assert(!suggest.Visible, "Click outside box and list must close CitySuggest");
                    }
                    finally
                    {
                        host.Close();
                    }
                }
            }

            static void CheckStaticGuards()
            {
                string root = Environment.GetEnvironmentVariable("DESKMATE_ROOT");
                if (string.IsNullOrEmpty(root)) return;
                string srcDir = Path.Combine(root, "src");
                Assert(Directory.Exists(srcDir), "src directory not found at " + srcDir);

                // No single-arg string Process.Start(...) remaining anywhere in src/
                var badStart = new Regex(@"Process\.Start\s*\(\s*(?!new\s+(?:System\.Diagnostics\.)?ProcessStartInfo\b|psi\b)[^,)]+\)", RegexOptions.Compiled);
                foreach (var file in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
                {
                    string content = File.ReadAllText(file);
                    var m = badStart.Match(content);
                    Assert(!m.Success, "Single-arg Process.Start without ProcessStartInfo found in " + file + ": " + m.Value);
                }

                // DockCal must not call NotifSource.ClearAll(false)
                string dockCal = File.ReadAllText(Path.Combine(srcDir, "Dock", "DockCal.cs"));
                Assert(!dockCal.Contains("NotifSource.ClearAll(false)"), "DockCal.cs must not call NotifSource.ClearAll(false)");

                // DockSheet and DockCard backdrops must pass input through transparent corners
                string dockSheet = File.ReadAllText(Path.Combine(srcDir, "Dock", "DockSheet.cs"));
                Assert(dockSheet.Contains("new CompGlass.CompBackdrop { PassInput = true }"), "DockSheet backdrop must set PassInput = true");
                string dockCard = File.ReadAllText(Path.Combine(srcDir, "Dock", "DockCard.cs"));
                Assert(dockCard.Contains("new CompGlass.CompBackdrop { PassInput = true }"), "DockCard backdrop must set PassInput = true");

                // Suruh settings keys aligned
                string suruhAccess = File.ReadAllText(Path.Combine(srcDir, "Suruh", "SuruhAccess.cs"));
                Assert(!suruhAccess.Contains("\"google.notes\""), "SuruhAccess.cs still references stale key google.notes");
                Assert(!suruhAccess.Contains("\"clips\""), "SuruhAccess.cs still references stale key clips");
                string suruhActions = File.ReadAllText(Path.Combine(srcDir, "Suruh", "SuruhActions.cs"));
                Assert(!suruhActions.Contains("settings.Set(\"clips\""), "SuruhActions.cs still writes stale key clips");

                // NotifSource clearQueue exists (thread-safe ClearAll queue)
                var qField = typeof(NotifSource).GetField("clearQueue", BindingFlags.NonPublic | BindingFlags.Static);
                Assert(qField != null, "NotifSource.clearQueue should exist for thread-safe ClearAll");
            }

            public static string Run()
            {
                CheckSuruhConfirm();
                CheckPdfLimits();
                CheckCloudflaredSignature();
                CheckComboPrivacy();
                CheckCitySuggestCoords();
                CheckStaticGuards();
                return "P0 hardening check passed: Suruh confirm/keys, PDF DoS caps, Cloudflared signature, Combo privacy, CitySuggest coords, Dock/Notif & Process.Start guards OK";
            }
        }
    }
}
