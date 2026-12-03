using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using Windows.Networking.Connectivity;

namespace Deskmate
{
    // One-click update: download, verify SHA-256, swap, restart
    partial class Island
    {
        const string ReleaseRoot = "https://github.com/movlution/deskmate/releases/";
        const string LatestApi = "https://api.github.com/repos/movlution/deskmate/releases/latest";
        const string ExeAsset = "Deskmate-app.exe";
        const long AssetMax = 1024L * 1024 * 1024;
        string newAsset, newDigest, stagedDigest;
        bool updating, appliedPendingRestart, staging, installAfterStage;
        bool UpdateReady => appliedPendingRestart || (stagedDigest != null && stagedDigest == newDigest);

        internal sealed class UpdateRelease
        {
            public Version Version;
            public string Url, Asset, Digest;
            public DateTime Uploaded;
        }

        static bool TryReleaseVersion(string tag, out Version version)
        {
            string number = tag.StartsWith("v", StringComparison.Ordinal) ? tag.Substring(1) : tag;
            return Version.TryParse(number, out version) && number == version.ToString();
        }

        static bool IsSha256(string hash)
        {
            return hash.Length == 64 && hash.All(Uri.IsHexDigit);
        }

        internal static UpdateRelease FindUpdateRelease(Version installed, Func<string, bool, WebResult> get)
        {
            string tag = "";
            Version latest = null;
            object metadata = null;
            var api = get(LatestApi, false);
            if (api.Ok)
            {
                try { metadata = Json.Parse(api.Body); }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                tag = Json.Str(metadata, "tag_name");
                if (!TryReleaseVersion(tag, out latest) || Json.Str(metadata, "html_url") != ReleaseRoot + "tag/" + tag)
                {
                    Log.Write("update: invalid release metadata from GitHub API");
                    metadata = null;
                }
            }
            else Log.Write("update: GitHub API status " + api.Status);

            if (metadata == null)
            {
                // Read GitHub's redirect without loading the release page or following untrusted URLs.
                string prefix = ReleaseRoot + "tag/";
                var page = get(ReleaseRoot + "latest", false);
                if (page.Status >= 300 && page.Status < 400 && page.Location != null &&
                    page.Location.StartsWith(prefix, StringComparison.Ordinal))
                {
                    tag = page.Location.Substring(prefix.Length);
                    if (!TryReleaseVersion(tag, out latest)) latest = null;
                }
                else latest = null;
                if (latest == null)
                {
                    Log.Write("update: latest release redirect unavailable (status " + page.Status + ")");
                    return null;
                }
            }

            var release = new UpdateRelease { Version = latest, Url = ReleaseRoot + "tag/" + tag };
            string download = ReleaseRoot + "download/" + tag + "/";
            var assets = Json.Arr(metadata, "assets");
            if (assets != null)
            {
                foreach (var asset in assets)
                {
                    if (Json.Str(asset, "name") != ExeAsset || Json.Str(asset, "browser_download_url") != download + ExeAsset) continue;
                    string digest = Json.Str(asset, "digest");
                    if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || !IsSha256(digest.Substring(7))) continue;
                    release.Asset = download + ExeAsset;
                    release.Digest = digest.Substring(7).ToLowerInvariant();
                    release.Uploaded = Json.Time(asset, "updated_at");
                    return release;
                }
            }
            // A redirect identifies newer versions. Same-version rebuilds need the API asset timestamp.
            if (latest <= installed) return release;
            var sums = get(download + "SHA256SUMS.txt", true);
            if (sums.Ok)
            {
                foreach (string line in sums.Body.Split('\n'))
                {
                    var columns = line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (columns.Length != 2 || (columns[1] != ExeAsset && columns[1] != "*" + ExeAsset) || !IsSha256(columns[0])) continue;
                    release.Asset = download + ExeAsset;
                    release.Digest = columns[0].ToLowerInvariant();
                    return release;
                }
            }
            Log.Write("update: no verified " + ExeAsset + " checksum (manifest status " + sums.Status + ")");
            return release;
        }

        static string ownDigest;

        static string FileDigest(string path)
        {
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        // SHA-256 of the running exe, once
        static string OwnDigest()
        {
            return ownDigest ?? (ownDigest = FileDigest(Application.ExecutablePath));
        }

        static bool OnMeteredLink()
        {
            try
            {
                var profile = NetworkInformation.GetInternetConnectionProfile();
                if (profile == null) return false;
                var cost = profile.GetConnectionCost();
                if (cost == null) return false;
                return cost.NetworkCostType == NetworkCostType.Fixed ||
                    cost.NetworkCostType == NetworkCostType.Variable ||
                    cost.Roaming ||
                    cost.OverDataLimit;
            }
            catch (Exception ex)
            {
                Log.Write("update metered: " + ex.Message);
                return false;
            }
        }

        void StageUpdate(bool notify)
        {
            if (updating || appliedPendingRestart || newAsset == null || newDigest == null || stagedDigest == newDigest)
            {
                if (notify && newVersion != null) UpdateToast();
                return;
            }
            string url = newAsset, digest = newDigest, version = newVersion;
            bool autoInstall = settings.GetBool("update.auto", false);
            updating = true;
            staging = true;
            if (UpdateChanged != null) UpdateChanged();
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error = null;
                bool applied = false;
                try
                {
                    if (OnMeteredLink()) error = Metered;
                    else
                    {
                        error = Stage(url, digest);
                        if (error == null && autoInstall)
                        {
                            error = Apply(digest, false);
                            applied = error == null;
                        }
                    }
                }
                catch (Exception ex) { error = ex.Message; }
                Post(() =>
                {
                    updating = false;
                    staging = false;
                    if (error == null)
                    {
                        if (applied)
                        {
                            appliedPendingRestart = true;
                            stagedDigest = null;
                            Log.Write("update: staged and applied " + version);
                        }
                        else
                        {
                            stagedDigest = digest;
                            Log.Write("update: staged " + version);
                        }
                    }
                    else if (error != Metered) Log.Write("update stage: " + error);
                    if (UpdateChanged != null) UpdateChanged();
                    if (installAfterStage)
                    {
                        installAfterStage = false;
                        InstallUpdate(this);
                    }
                    else if (notify) UpdateToast();
                });
            });
        }

        void UpdateToast()
        {
            if (newVersion == null) return;
            var t = ShowToast(View.Info, 8, 2, true, true);
            if (t == null) return;
            t.Glyph = Ink.IcoRefresh;
            t.Emblem = false;
            if (appliedPendingRestart)
            {
                t.Title = Lang.F("Deskmate {0} terpasang", newVersion);
                t.Detail = Lang.T("klik untuk buka ulang");
                t.Data = (Action)delegate { BeginInvoke(new Action(RestartForUpdate)); };
            }
            else if (stagedDigest != null && stagedDigest == newDigest)
            {
                t.Title = Lang.F("Deskmate {0} siap", newVersion);
                t.Detail = Lang.T("klik untuk buka ulang");
                t.Data = (Action)delegate { BeginInvoke(new Action(() => InstallUpdate(this))); };
            }
            else
            {
                t.Title = newRebuild ? Lang.T("Pembaruan Deskmate tersedia") : Lang.F("Deskmate {0} tersedia", newVersion);
                t.Detail = Lang.T(newAsset != null ? "klik untuk memperbarui" : "klik untuk membuka GitHub");
                t.Data = (Action)delegate { BeginInvoke(new Action(() => InstallUpdate(this))); };
            }
        }

        void CloseForUpdate()
        {
            // Open dialogs would keep this copy alive
            foreach (var f in new List<Form>(Application.OpenForms.Cast<Form>())) if (f != this) f.Close();
            Close();
        }

        void RestartForUpdate()
        {
            string exe = Application.ExecutablePath, dir = Path.GetDirectoryName(exe);
            try { Process.Start(new ProcessStartInfo(exe, "--after " + Process.GetCurrentProcess().Id) { UseShellExecute = false, WorkingDirectory = dir }); }
            catch (Exception ex)
            {
                Log.Write("update restart: " + ex.Message);
                ShowInfo(Ink.IcoRefresh, Lang.F("Deskmate {0} terpasang", newVersion), Lang.T("buka ulang Deskmate"), true);
                return;
            }
            CloseForUpdate();
        }

        void InstallUpdate(Form owner)
        {
            if (updating)
            {
                if (staging) installAfterStage = true;
                return;
            }
            if (appliedPendingRestart) { RestartForUpdate(); return; }
            if (newAsset == null || newDigest == null) { if (newUrl != null) OpenUrl(newUrl); return; }
            string url = newAsset, digest = newDigest, version = newVersion, releaseUrl = newUrl;
            bool staged = stagedDigest == digest;
            if (!staged && !KitAsk.Confirm(owner,
                Lang.F("Unduh dan pasang Deskmate {0} sekarang? Deskmate akan dibuka ulang setelah pemasangan.", version),
                "Pasang", "Nanti", Lang.T("Perbarui Deskmate"), danger: false)) return;

            updating = true;
            if (UpdateChanged != null) UpdateChanged();
            ShowInfo(Ink.IcoRefresh, Lang.F(staged ? "Memasang Deskmate {0}" : "Mengunduh Deskmate {0}", version), "", true);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error = null;
                try { error = (staged ? null : Stage(url, digest)) ?? Apply(digest, true); }
                catch (Exception ex) { error = ex.Message; }
                Post(() =>
                {
                    updating = false;
                    stagedDigest = null;
                    if (error == Restart) appliedPendingRestart = true;
                    if (UpdateChanged != null) UpdateChanged();
                    if (error == null)
                    {
                        Log.Write("update: installed " + version);
                        CloseForUpdate();
                        return;
                    }
                    if (error == Restart) { ShowInfo(Ink.IcoRefresh, Lang.F("Deskmate {0} terpasang", version), Lang.T("buka ulang Deskmate"), true); return; }
                    Log.Write("update failed: " + error);
                    ShowInfo(Ink.IcoRefresh, Lang.T("Pembaruan gagal"), Lang.T("halaman rilis dibuka"), true);
                    if (releaseUrl != null) OpenUrl(releaseUrl);
                });
            });
        }

        static string Stage(string url, string digest)
        {
            string exe = Application.ExecutablePath, dir = Path.GetDirectoryName(exe);
            string fresh = Path.Combine(dir, "Deskmate.new.exe");
            bool ok = false;
            try
            {
                string hash;
                // Stream the download so memory use stays bounded regardless of asset size.
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.TryAddWithoutValidation("User-Agent", "Deskmate/" + AppVersion);
                    using (var res = Web.SendMessage(req, 60000, true, HttpCompletionOption.ResponseHeadersRead))
                    {
                        res.EnsureSuccessStatusCode();
                        if (res.RequestMessage != null && res.RequestMessage.RequestUri != null && res.RequestMessage.RequestUri.Scheme != Uri.UriSchemeHttps) return "bukan https";
                        using (var stream = res.Content.ReadAsStream())
                        using (var file = File.Create(fresh))
                        using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                        {
                            var buf = new byte[1 << 20];
                            long total = 0;
                            int n;
                            while ((n = stream.Read(buf, 0, buf.Length)) > 0)
                            {
                                total += n;
                                if (total > AssetMax) return "berkas terlalu besar";
                                sha.AppendData(buf, 0, n);
                                file.Write(buf, 0, n);
                            }
                            hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                        }
                    }
                }
                if (hash != digest) return "SHA-256 tidak cocok";

                // Once releases are signed, the next one must be signed by the same publisher
                string mine = Signature.Signer(exe);
                if (mine != null && Signature.Signer(fresh) != mine) return "tanda tangan tidak cocok";
                ok = true;
                return null;
            }
            finally { if (!ok) TryDelete(fresh); }
        }

        static string Apply(string digest, bool restart)
        {
            string exe = Application.ExecutablePath, dir = Path.GetDirectoryName(exe);
            string fresh = Path.Combine(dir, "Deskmate.new.exe"), old = Path.Combine(dir, "Deskmate.old.exe");
            if (!File.Exists(fresh)) return "berkas pembaruan tidak ada";
            if (FileDigest(fresh) != digest) { TryDelete(fresh); return "SHA-256 tidak cocok"; }
            if (File.Exists(old)) File.Delete(old);
            // A running exe can be renamed, not overwritten
            MoveRetry(exe, old);
            try { MoveRetry(fresh, exe); }
            catch
            {
                // Restore the running copy, always
                try { MoveRetry(old, exe); }
                catch (Exception ex)
                {
                    Log.Write("update restore: " + ex.Message);
                    File.Copy(old, exe, true);
                }
                TryDelete(fresh);
                throw;
            }
            if (!restart) return null;
            try { Process.Start(new ProcessStartInfo(exe, "--after " + Process.GetCurrentProcess().Id) { UseShellExecute = false, WorkingDirectory = dir }); }
            catch (Exception ex) { Log.Write("update restart: " + ex.Message); return Restart; }
            return null;
        }

        const string Restart = "restart";
        const string Metered = "metered";

        // Antivirus may hold a fresh exe for a moment
        static void MoveRetry(string from, string to)
        {
            for (int i = 0; ; i++)
            {
                try { File.Move(from, to); return; }
                catch (IOException) { if (i >= 9) throw; }
                catch (UnauthorizedAccessException) { if (i >= 9) throw; }
                Thread.Sleep(300);
            }
        }

        // Leftovers from the previous version; updates overwrite, so no backups are kept
        static void CleanUpdate()
        {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            var leftovers = new List<string> { Path.Combine(dir, "Deskmate.old.exe"), Path.Combine(dir, "Deskmate.new.exe") };
            try { leftovers.AddRange(Directory.GetFiles(dir, "Deskmate.previous-*.exe")); }
            catch (Exception ex) { Log.Write("update cleanup: " + ex.Message); }
            foreach (var leftover in leftovers)
                try { if (File.Exists(leftover)) File.Delete(leftover); }
                catch (Exception ex) { Log.Write("update cleanup: " + ex.Message); }
        }
    }
}
