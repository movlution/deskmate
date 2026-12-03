using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;

namespace Deskmate
{
    // Ubah: drop into the box, pick a format
    partial class Island
    {
        const char IcoConvert = '', IcoAlert = '';
        const float ConvertW = 420, ConvPad = 18, ConvChipH = 34, ConvGap = 8, ConvHead = 72, ConvMissH = 44;
        const float ConvOptH = 28, ConvOptGap = 6, ConvOptLabelW = 104;
        const int ConvCols = 4;
        List<ShelfItem> convItems;
        List<ConvTarget> convTargets;
        // Chip cells, laid out once per box; long labels take two
        RectangleF[] convChipRects = new RectangleF[0];
        int convChipRowCount = 1;
        // Option rows that matter for these files
        List<ConvOptRow> convOptRows = new List<ConvOptRow>();

        class ConvOptRow
        {
            public string Key, Label;
            public string[] Choices;
            public int Default;
        }
        ConvJob convJob;
        DateTime convSeenUtc, convDoneUtc;
        // Worked out once per box, not per frame
        string convKind = "", convMissing = "", convInstallUrl = "";
        long convBytes;
        volatile int convIndexSeen = -1;
        volatile bool convKnownSeen;
        RectangleF convTrack;
        Action<DateTime> convTrackPaint;
        Func<int> convTrackSig;

        bool ConvertSetting { get { return settings.GetBool("convert", true); } }
        bool ConvertOn { get { return convItems != null; } }
        bool ConvRunning { get { return convJob != null && !convJob.Finished; } }

        List<string> ConvPaths()
        {
            var l = new List<string>();
            if (convItems != null) foreach (var i in convItems) l.Add(i.Path);
            return l;
        }

        void OpenConvert(string[] files)
        {
            if (ConvRunning) { ShowInfo(IcoConvert, Lang.T("Masih mengubah berkas lain"), "", true); return; }
            var list = new List<ShelfItem>();
            foreach (var raw in files)
            {
                if (!ShelfSafe(raw)) continue;
                string full;
                try { full = Path.GetFullPath(raw); } catch (Exception) { continue; }
                if (list.Exists(i => string.Equals(i.Path, full, StringComparison.OrdinalIgnoreCase))) continue;
                list.Add(new ShelfItem { Path = full, Name = Path.GetFileName(full.TrimEnd('\\')), Id = ++shelfIds, AddedUtc = DateTime.UtcNow });
            }
            if (list.Count == 0) { ShowInfo(IcoConvert, Lang.T("Tidak ada yang bisa diubah"), "", true); return; }
            // Merged pages follow the names, page2 before page10
            list.Sort((a, b) => Converter.CompareNatural(a.Path, b.Path));
            DropConvertItems();
            convItems = list;
            for (int i = 0; i < Math.Min(2, list.Count); i++) LoadThumb(list[i]);
            convTargets = Converter.Targets(ConvPaths());
            foreach (var t in convTargets) t.Ok = t.Ready;
            LayoutConvChips();
            convOptRows = ConvOptionRows();
            convKind = Converter.KindName(ConvPaths());
            convMissing = ConvMissing();
            convInstallUrl = ConvInstallUrl();
            convBytes = ConvBytes();
            convJob = null;
            convSeenUtc = DateTime.UtcNow;
            expanded = false;
            Kick();
        }

        void DropConvertItems()
        {
            if (convItems == null) return;
            foreach (var i in convItems) if (i.Thumb != null) i.Thumb.Dispose();
            convItems = null;
        }

        void CloseConvert()
        {
            if (convItems == null) return;
            if (ConvRunning) CancelConvert();
            DropConvertItems();
            convJob = null;
            Kick();
        }

        void StartConvert(ConvTarget target)
        {
            if (ConvRunning || convItems == null) return;
            var job = new ConvJob { Files = ConvPaths(), Target = target, Opts = ConvOptsNow() };
            convIndexSeen = 0;
            convKnownSeen = job.Files.Count > 1;
            job.Changed += delegate { ConvChanged(job); };
            convJob = job;
            Converter.Start(job);
            Announce(Lang.F("Mengubah ke {0}", target.Label));
            Kick();
        }

        void CancelConvert()
        {
            var job = convJob;
            if (job == null || job.Finished) return;
            job.Cancelled = true;
            Kick();
            var proc = job.Proc;
            if (proc != null) System.Threading.ThreadPool.QueueUserWorkItem(delegate { Converter.Kill(proc); });
        }

        // Whole frame only when the text or bar kind changes
        void ConvChanged(ConvJob job)
        {
            if (job.Finished) { Post(delegate { ConvFinished(job); }); return; }
            bool known = job.Part >= 0 || job.Files.Count > 1;
            if (job.Index == convIndexSeen && known == convKnownSeen) return;
            convIndexSeen = job.Index;
            convKnownSeen = known;
            Post(Kick);
        }

        void ConvFinished(ConvJob job)
        {
            if (!ReferenceEquals(job, convJob)) return;
            convDoneUtc = DateTime.UtcNow;
            if (job.Cancelled) { convJob = null; Kick(); return; }
            if (job.Outputs.Count > 0) RememberConvert(job);
            if (job.Outputs.Count > 0 && ShelfOn) AddToShelf(job.Outputs);
            Announce(ConvTitle(job));
            Kick();
        }

        // Picking waits; a result goes after ~4 s, sooner once the pointer leaves
        void TickConvert()
        {
            if (convItems == null) return;
            var now = DateTime.UtcNow;
            if (pointerInside) { convSeenUtc = now; return; }
            if (ConvRunning) return;
            bool done = convJob != null && convJob.Finished;
            if (done) { if ((now - convDoneUtc).TotalSeconds > 4 && (now - convSeenUtc).TotalSeconds > 1.5) CloseConvert(); return; }
            if ((now - convSeenUtc).TotalSeconds > 90) CloseConvert();
        }

        // Size

        float ConvertHeight()
        {
            if (convJob == null) return ConvChipsBottom() + (convMissing.Length > 0 ? ConvMissH : 0) + ConvOptsHeight() + ConvPad;
            if (!convJob.Finished) return 100;
            return ConvHead + ConvChipH + ConvPad;
        }

        float ConvChipsBottom() { return ConvHead + convChipRowCount * (ConvChipH + ConvGap) - ConvGap; }

        // Label too long for one cell: it takes two
        static int ConvSpan(ConvTarget t) { return t.Label.Length > 10 ? 2 : 1; }

        // Rows fill in order; a later short chip fills a gap a wide one left
        void LayoutConvChips()
        {
            int n = convTargets.Count;
            var rects = new RectangleF[n];
            var left = new List<int>();
            for (int i = 0; i < n; i++) left.Add(i);
            float cell = (ConvertW - 2 * ConvPad - (ConvCols - 1) * ConvGap) / ConvCols;
            int row = 0;
            while (left.Count > 0)
            {
                int col = 0;
                for (int k = 0; k < left.Count && col < ConvCols;)
                {
                    int i = left[k], span = Math.Min(ConvCols, ConvSpan(convTargets[i]));
                    if (col + span > ConvCols) { k++; continue; }
                    rects[i] = new RectangleF(ConvPad + col * (cell + ConvGap), ConvHead + row * (ConvChipH + ConvGap), span * cell + (span - 1) * ConvGap, ConvChipH);
                    col += span;
                    left.RemoveAt(k);
                }
                row++;
            }
            convChipRects = rects;
            convChipRowCount = Math.Max(1, row);
        }

        // Options

        bool ConvOptsOpen { get { return settings.GetBool("convert.options", false); } }

        List<ConvOptRow> ConvOptionRows()
        {
            var rows = new List<ConvOptRow>();
            bool image = false, video = false, quality = false, toPdf = false;
            foreach (var i in convItems)
            {
                var k = Converter.KindOf(i.Path);
                if (k == ConvKind.Image) image = true;
                if (k == ConvKind.Video) video = true;
                if (k == ConvKind.Image || k == ConvKind.Video || k == ConvKind.Audio || k == ConvKind.Pdf || k == ConvKind.Doc || k == ConvKind.Slides) quality = true;
            }
            foreach (var t in convTargets) if (t.Id == "pdf" || t.Id == "pdf1") toPdf = true;
            if (quality) rows.Add(new ConvOptRow { Key = "quality", Label = Lang.T("Kualitas"), Choices = new[] { Lang.T("Terbaik"), Lang.T("Seimbang"), Lang.T("Kecil") }, Default = 1 });
            if (image) rows.Add(new ConvOptRow { Key = "scale", Label = Lang.T("Ukuran"), Choices = new[] { Lang.T("Asli"), "75%", "50%", "25%" } });
            if (image && toPdf) rows.Add(new ConvOptRow { Key = "page", Label = Lang.T("Halaman PDF"), Choices = new[] { "A4", "Letter", Lang.T("Pas gambar") } });
            if (video) rows.Add(new ConvOptRow { Key = "res", Label = Lang.T("Resolusi"), Choices = new[] { Lang.T("Asli"), "1080p", "720p", "480p" } });
            rows.Add(new ConvOptRow { Key = "out", Label = Lang.T("Simpan ke"), Choices = new[] { Lang.T("Samping asli"), Lang.T("Folder lain…") } });
            return rows;
        }

        string ConvOutDir { get { return settings.Get("convert.outdir", ""); } }

        int ConvOptValue(ConvOptRow row)
        {
            if (row.Key == "out") return ConvOutDir.Length > 0 ? 1 : 0;
            return Math.Max(0, Math.Min(row.Choices.Length - 1, settings.GetInt("convert." + row.Key, row.Default)));
        }

        string ConvOptChoice(ConvOptRow row, int i)
        {
            // The picked folder shows by name
            if (row.Key == "out" && i == 1 && ConvOutDir.Length > 0)
            {
                string name = Path.GetFileName(ConvOutDir.TrimEnd('\\'));
                return name.Length > 0 ? name : ConvOutDir;
            }
            return row.Choices[i];
        }

        void SetConvOpt(ConvOptRow row, int i)
        {
            if (row.Key == "out")
            {
                if (i == 0) settings.Remove("convert.outdir");
                else
                {
                    string start = ConvOutDir.Length > 0 ? ConvOutDir : convItems != null && convItems.Count > 0 ? Path.GetDirectoryName(convItems[0].Path.TrimEnd('\\')) : "";
                    string picked = FolderPicker.Show(Handle, Lang.T("Pilih folder hasil"), start);
                    if (string.IsNullOrEmpty(picked)) return;
                    settings.Set("convert.outdir", picked);
                }
            }
            else settings.Set("convert." + row.Key, i);
            settings.Save();
            convSeenUtc = DateTime.UtcNow;
            Kick();
        }

        ConvOpts ConvOptsNow()
        {
            string dir = ConvOutDir;
            return new ConvOpts
            {
                Quality = Math.Max(0, Math.Min(2, settings.GetInt("convert.quality", 1))),
                Scale = Math.Max(0, Math.Min(3, settings.GetInt("convert.scale", 0))),
                Page = Math.Max(0, Math.Min(2, settings.GetInt("convert.page", 0))),
                Res = Math.Max(0, Math.Min(3, settings.GetInt("convert.res", 0))),
                OutDir = dir.Length > 0 && Directory.Exists(dir) ? dir : ""
            };
        }

        float ConvOptsHeight()
        {
            if (convOptRows.Count == 0) return 0;
            return 10 + ConvOptH + (ConvOptsOpen ? ConvOptGap + convOptRows.Count * (ConvOptH + ConvOptGap) - ConvOptGap : 0);
        }

        // Closed: what differs from the defaults
        string ConvOptsSummary()
        {
            var parts = new List<string>();
            foreach (var row in convOptRows)
            {
                int v = ConvOptValue(row);
                if (v != row.Default) parts.Add(row.Label + " " + ConvOptChoice(row, v));
            }
            return parts.Count == 0 ? Lang.T("Bawaan") : string.Join(" · ", parts.ToArray());
        }

        void DrawConvOptions(float w, float y)
        {
            if (convOptRows.Count == 0) return;
            bool open = ConvOptsOpen;
            var bar = new RectangleF(ConvPad, y, w - 2 * ConvPad, ConvOptH);
            AddHit(bar, "convOpts", delegate { settings.Toggle("convert.options", false); convSeenUtc = DateTime.UtcNow; Kick(); });
            if (Hover("convOpts")) p.FillRound(bar, ConvOptH / 2, Pressed("convOpts") ? p.T.FillPressed : p.T.FillHover);
            float cy = bar.Y + bar.Height / 2, tx = bar.X + 12;
            string head = Lang.T("Opsi");
            p.Text(head, Ink.Semi(12.5f), p.T.Text, tx, cy, 120, StringAlignment.Near);
            float sx = tx + p.Measure(head, Ink.Semi(12.5f)) + 10;
            if (!open) p.Text(ConvOptsSummary(), Ink.Text(12f), p.T.Sub, sx, cy, bar.Right - 30 - sx, StringAlignment.Near);
            p.Symbol(open ? Sym.ChevronUp : Sym.ChevronDown, bar.Right - 16, cy, 8f, Hover("convOpts") ? p.T.Text : p.T.Sub);
            if (!open) return;
            float ry = bar.Bottom + ConvOptGap;
            foreach (var row in convOptRows)
            {
                p.Text(row.Label, Ink.Text(12.5f), p.T.Sub, ConvPad + 12, ry + ConvOptH / 2, ConvOptLabelW - 16, StringAlignment.Near);
                ConvSegment(new RectangleF(ConvPad + ConvOptLabelW, ry, w - 2 * ConvPad - ConvOptLabelW, ConvOptH), row);
                ry += ConvOptH + ConvOptGap;
            }
        }

        // One track, the chosen part a raised lifted thumb, like KitSegmented
        void ConvSegment(RectangleF track, ConvOptRow row)
        {
            int n = row.Choices.Length, on = ConvOptValue(row);
            float tr = Math.Min(track.Height * 0.35f, Ink.RadiusControl), ir = Math.Max(2f, tr - 2);
            p.Module(track, tr, p.T.Fill);
            float sw = track.Width / n;
            for (int i = 0; i < n; i++)
            {
                var r = new RectangleF(track.X + i * sw + 2, track.Y + 2, sw - 4, track.Height - 4);
                string id = "convopt_" + row.Key + i;
                int pick = i;
                var at = row;
                AddHit(r, id, delegate { SetConvOpt(at, pick); });
                bool sel = i == on;
                if (sel) SegThumb(r, ir);
                else if (Hover(id)) p.FillRound(r, ir, Pressed(id) ? p.T.FillPressed : p.T.FillHover);
                p.Text(ConvOptChoice(row, i), Ink.Semi(12f), sel || Hover(id) ? p.T.Text : p.T.Sub, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width - 10, StringAlignment.Center);
            }
        }

        // Tools behind the dimmed chips
        string ConvMissing()
        {
            var names = new List<string>();
            foreach (var t in convTargets)
                foreach (var n in t.Needs)
                    if (Converter.Tool(n) == null && !names.Contains(Converter.ToolName(n))) names.Add(Converter.ToolName(n));
            return string.Join(", ", names);
        }

        // Download page for the first missing tool that has one (the OCR language comes from Windows Settings)
        string ConvInstallUrl()
        {
            foreach (var t in convTargets)
                foreach (var n in t.Needs)
                {
                    if (n == "ocr" || Converter.Tool(n) != null) continue;
                    if (n == "soffice" || n == "pdfword") return "https://www.libreoffice.org/download/download-libreoffice/";
                    return n == "pandoc" ? "https://pandoc.org/installing.html" : "https://ffmpeg.org/download.html";
                }
            return "";
        }

        // Compress that saved nothing: the original stays
        static bool ConvSmall(ConvJob job) { return job.Outputs.Count == 0 && job.Errors.Count == 0 && job.Small > 0; }

        string ConvTitle(ConvJob job)
        {
            int ok = job.Outputs.Count, bad = job.Errors.Count;
            if (ConvSmall(job)) return Lang.T("Sudah sekecil mungkin");
            if (ok == 0) return Lang.T("Gagal mengubah");
            if (bad > 0) return Lang.F("{0} dari {1} berhasil", ok, ok + bad);
            if (ok == 1) return Path.GetFileName(job.Outputs[0]);
            return Lang.F("{0} berkas jadi {1}", ok, job.Target.Label);
        }

        // Draw

        void DrawConvert(float w, float h, DateTime now)
        {
            if (convItems == null) return;
            var job = convJob;
            if (job == null) DrawConvertPick(w);
            else if (!job.Finished) DrawConvertRun(w, job, now);
            else DrawConvertDone(w, job);
        }

        void ConvHeader(float w, string title, string detail)
        {
            float x = ConvPad + 40 + 14, right = w - ConvPad - 34;
            p.Text(title, Ink.Semi(14f), p.T.Text, x, 30, right - x, StringAlignment.Near);
            p.Text(detail, Ink.Text(12.5f), p.T.Sub, x, 50, right - x, StringAlignment.Near);
        }

        // Stacked thumbs say "more than one"
        void ConvThumbs(RectangleF r)
        {
            if (convItems.Count > 1)
            {
                var back = new RectangleF(r.X + 5, r.Y - 4, r.Width - 4, r.Height - 4);
                float keep = p.Alpha;
                p.Alpha = keep * 0.55f;
                DrawShelfThumb(convItems[1], back, 10);
                p.Alpha = keep;
            }
            DrawShelfThumb(convItems[0], r, 10);
        }

        void ConvClose(float w)
        {
            float cx = w - ConvPad - 10, cy = 38;
            AddHit(new RectangleF(cx - 14, cy - 14, 28, 28), "convClose", CloseConvert);
            if (Hover("convClose")) p.Circle(cx, cy, 14, Pressed("convClose") ? p.T.FillPressed : p.T.FillHover);
            p.Cross(cx, cy, 9, Hover("convClose") ? p.T.Text : p.T.Sub);
        }

        long ConvBytes()
        {
            long n = 0;
            foreach (var i in convItems)
                try { if (File.Exists(i.Path)) n += new FileInfo(i.Path).Length; }
                catch (Exception) { }
            return n;
        }

        void DrawConvertPick(float w)
        {
            ConvThumbs(new RectangleF(ConvPad, 18, 40, 40));
            string title = convItems.Count == 1 ? convItems[0].Name : Lang.F("{0} berkas", convItems.Count);
            ConvHeader(w, title, convBytes > 0 ? convKind + " · " + Fmt.Bytes(convBytes) : convKind);
            ConvClose(w);
            for (int i = 0; i < convTargets.Count && i < convChipRects.Length; i++)
            {
                var t = convTargets[i];
                Pill(convChipRects[i], "conv_" + t.Id, t.Label, PillKind.Secondary, delegate { StartConvert(t); }, t.Ok);
            }
            float y = ConvChipsBottom();
            string missing = convMissing;
            if (missing.Length > 0)
            {
                // The dimmed chips name what they need and where to get it
                float cy = y + ConvGap + ConvChipH / 2, textR = w - ConvPad;
                if (convInstallUrl.Length > 0)
                {
                    string how = Lang.T("Cara pasang");
                    float bw = p.Measure(how, Ink.Semi(13f)) + 28;
                    string url = convInstallUrl;
                    Pill(new RectangleF(w - ConvPad - bw, y + ConvGap, bw, ConvChipH), "convInstall", how, PillKind.Secondary, delegate { OpenUrl(url); });
                    textR = w - ConvPad - bw - 10;
                }
                p.Text(Lang.F("Yang redup perlu {0} terpasang", missing), Ink.Text(12f), p.T.Sub, ConvPad, cy, textR - ConvPad, StringAlignment.Near);
                y += ConvMissH;
            }
            DrawConvOptions(w, y + 10);
        }

        void DrawConvertRun(float w, ConvJob job, DateTime now)
        {
            ConvThumbs(new RectangleF(ConvPad, 18, 40, 40));
            int i = Math.Min(job.Index, job.Files.Count - 1);
            string detail = job.Files.Count > 1 ? Lang.F("{0} dari {1}", i + 1, job.Files.Count) + " · " + Path.GetFileName(job.Files[i].TrimEnd('\\')) : Path.GetFileName(job.Files[0].TrimEnd('\\'));
            if (job.Cancelled) detail = Lang.T("Membatalkan…");
            float x = ConvPad + 54, bx = w - ConvPad - 64;
            p.Text(Lang.F("Mengubah ke {0}", job.Target.Label), Ink.Semi(14f), p.T.Text, x, 30, bx - 8 - x, StringAlignment.Near);
            p.Text(detail, Ink.Text(12.5f), p.T.Sub, x, 50, bx - 8 - x, StringAlignment.Near);
            Pill(new RectangleF(bx, 23, 64, 30), "convCancel", Lang.T("Batal"), PillKind.Secondary, CancelConvert, !job.Cancelled);
            convTrack = new RectangleF(ConvPad, ConvHead + 6, w - 2 * ConvPad, 4);
            if (convTrackPaint == null)
            {
                convTrackPaint = PaintConvTrack;
                convTrackSig = () => { var j = convJob; return j == null ? -1 : (int)(j.Overall * convTrack.Width * scale); };
            }
            // Only the bar redraws: on change, or sliding when length is unknown
            var area = RectangleF.Inflate(convTrack, 2, 3);
            if (job.Part >= 0 || job.Files.Count > 1) LiveRect(area, 8, convTrackSig, convTrackPaint);
            else LiveRect(area, 15, convTrackPaint);
        }

        void PaintConvTrack(DateTime now)
        {
            var job = convJob;
            var track = convTrack;
            p.FillRound(track, 2, p.T.Line);
            if (job == null) return;
            if (job.Part >= 0 || job.Files.Count > 1)
            {
                p.FillRound(new RectangleF(track.X, track.Y, Math.Max(4, track.Width * job.Overall), track.Height), 2, p.T.Accent);
                return;
            }
            float phase = (float)(now.Ticks / 1e7 % 1.15 / 1.15);
            float seg = track.Width * 0.28f, at = (track.Width + seg) * phase - seg;
            var st = g.Save();
            g.IntersectClip(track);
            p.FillRound(new RectangleF(track.X + at, track.Y, seg, track.Height), 2, p.T.Accent);
            g.Restore(st);
        }

        void DrawConvertDone(float w, ConvJob job)
        {
            bool ok = job.Outputs.Count > 0;
            float cx = ConvPad + 20, cy = 38;
            ShelfItem made = null;
            if (ok) { var d = convHistory.Find(x => string.Equals(x.Item.Path, job.Outputs[0], StringComparison.OrdinalIgnoreCase)); if (d != null) made = d.Item; }
            if (made != null)
            {
                // Result thumb drags out like a Rak cell
                var r = new RectangleF(ConvPad, 18, 40, 40);
                AddHit(r, "convMade", delegate { OpenShelfItem(made); });
                if (Pressed("convMade")) ShelfMouseDown(made);
                DrawShelfThumb(made, r, 10);
                p.Circle(r.Right - 2, r.Bottom - 2, 8, p.T.Text);
                p.Check(r.Right - 2, r.Bottom - 2, 8, p.T.Bg, 1f);
            }
            else if (ok || ConvSmall(job))
            {
                p.Circle(cx, cy, 16, p.T.Text);
                p.Check(cx, cy, 14, p.T.Bg, 1f);
            }
            else
            {
                p.Circle(cx, cy, 18, p.T.Fill);
                p.Icon(IcoAlert, 15f, p.T.Negative, cx, cy);
            }
            string folder = job.Opts.OutDir.Length > 0 ? Path.GetFileName(job.Opts.OutDir.TrimEnd('\\')) : "";
            if (job.Opts.OutDir.Length > 0 && folder.Length == 0) folder = job.Opts.OutDir;
            string detail = job.Errors.Count > 0 ? ConvError(job)
                : ConvSmall(job) ? Lang.T("Berkas asli tetap dipakai")
                : job.BytesIn > 0 ? Lang.F("{0} jadi {1}", Fmt.Bytes(job.BytesIn), Fmt.Bytes(job.BytesOut))
                : folder.Length > 0 ? (ShelfOn ? Lang.F("Di folder {0}, juga di Rak", folder) : Lang.F("Di folder {0}", folder))
                : ShelfOn ? Lang.T("Di samping berkas asli, juga di Rak") : Lang.T("Di samping berkas asli");
            ConvHeader(w, ConvTitle(job), detail);
            ConvClose(w);
            float y = ConvHead, bw = 104;
            if (ok)
            {
                string first = job.Outputs[0];
                Pill(new RectangleF(ConvPad, y, bw, ConvChipH), "convOpen", Lang.T("Buka"), PillKind.Primary, delegate { OpenPath(first); });
                Pill(new RectangleF(ConvPad + bw + ConvGap, y, bw + 22, ConvChipH), "convReveal", Lang.T("Tampilkan di folder"), PillKind.Secondary, delegate { RevealPath(first); });
            }
            else if (!ConvSmall(job)) Pill(new RectangleF(ConvPad, y, bw, ConvChipH), "convRetry", Lang.T("Coba lagi"), PillKind.Primary, delegate { var t = job.Target; convJob = null; StartConvert(t); });
            Pill(new RectangleF(w - ConvPad - bw - 10, y, bw + 10, ConvChipH), "convAgain", Lang.T("Format lain"), PillKind.Tertiary, delegate { convJob = null; Kick(); });
        }

        // One file: its name is already the title
        string ConvError(ConvJob job)
        {
            string e = job.Errors[0];
            if (job.Files.Count != 1) return e;
            string prefix = Path.GetFileName(job.Files[0].TrimEnd('\\')) + ": ";
            return e.StartsWith(prefix) ? e.Substring(prefix.Length) : e;
        }

        void OpenPath(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write("convert open: " + ex.Message); ShowInfo(IcoAlert, Lang.T("Berkas tidak bisa dibuka"), Path.GetFileName(path), true); }
        }

        void RevealPath(string path)
        {
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); }
            catch (Exception ex) { Log.Write("convert reveal: " + ex.Message); }
        }

        string DescribeConvert()
        {
            if (convItems == null) return "";
            if (convJob == null) return Lang.T("Ubah format") + ". " + Lang.F("{0} berkas", convItems.Count);
            if (!convJob.Finished) return Lang.F("Mengubah ke {0}", convJob.Target.Label);
            return ConvTitle(convJob);
        }
    }
}
