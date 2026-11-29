using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        // Project, state, plan and quota
        class ChatHeader : Control
        {
            public Island Isle;
            public AgentSession S;
            public float DesignH = 90;
            public RectangleF Clock;
            const float Head = 22, Tile = 48, QuotaH = 62;
            const TextFormatFlags Flat = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            // Stats take their own line once they would squeeze the project name
            bool statsBelow;

            public ChatHeader()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                TabStop = false;
                AccessibleRole = AccessibleRole.StaticText;
            }

            float Ui { get { var w = FindForm() as KitWindow; return w != null ? w.Ui : 1f; } }

            bool HasPlan { get { return S.Plan != null && S.Plan.Count > 0; } }

            public void Measure()
            {
                float s = Ui;
                statsBelow = StatsBelow(s);
                float y = HeadBottom(s);
                string line = NowLine(S);
                bool now = line.Length > 0;
                float nowH = now ? NowHeight(line, s) : 0;
                if (HasPlan) y += 20 * s + KitInk.LineH(Ink.Semi(12f * s), 5 * s, s) + (now ? 8 * s + nowH : 0);
                else if (now) y += 14 * s + nowH;
                var q = Isle.QuotaFor(S);
                if (q != null) { Isle.QuotaTexts(); y += 18 * s + QuotaRows(q, s) * QuotaRowH(s); }
                DesignH = y / s + 20;
                AccessibleName = S.Project;
                AccessibleDescription = Spoken();
            }

            // Line boxes beside the tile: 28 and 20 at 100 %, measured at a larger Windows text size
            static float TitleH(float s) { return KitInk.LineH(Ink.Text(24f * s), 28 * s, s); }
            static float SubH(float s) { return KitInk.LineH(Ink.Text(12.5f * s), 20 * s, s); }

            float HeadBottom(float s)
            {
                float grow = TitleH(s) - 28 * s + SubH(s) - 20 * s;
                return Head * s + Math.Max(Tile * s, 47 * s + grow + (statsBelow ? SubH(s) : 0));
            }

            float NowHeight(string line, float s)
            {
                var font = Ink.Text(13f * s);
                return Ink.TextScale > 1f ? Math.Max(KitInk.LineH(font, 18 * s, s), KitInk.WrapH(line, font, (int)(Width - 48 * s))) : 18 * s;
            }

            void DrawNow(Graphics g, string line, Font font, float x, float y, float width, float height)
            {
                if (Ink.TextScale > 1f)
                    KitInk.DrawWrap(g, line, font, KitInk.Sub, new RectangleF(x, y, width, height), ContentAlignment.MiddleLeft);
                else Put(g, line, font, KitInk.Sub, x, y + height / 2, width);
            }

            bool StatsBelow(float s)
            {
                if (Width <= 0) return false;
                float tx = 24 * s + Tile * s + 14 * s, room = Width - 24 * s - Wide(Stats(S), Ink.Text(12.5f * s)) - 16 * s - tx;
                float titleW = Wide(S.Project, Ink.Text(24f * s));
                return room < (Ink.TextScale > 1f ? titleW : Math.Min(titleW, 160 * s));
            }

            // One ring window: ring, label and percent over the reset time; caps grow with text size
            static float QuotaW(QuotaWindow w, float s)
            {
                float t = Ink.TextScale;
                float first = Math.Min(120 * s * t, Wide(w.Label, Ink.Text(13f * s))) + (w.Stale ? 0 : 6 * s + Math.Min(60 * s * t, Wide(w.PctText, Ink.Semi(13f * s))));
                return 22 * s + 12 * s + Math.Max(first, Math.Min(160 * s * t, Wide(w.ResetText, Ink.Text(11.5f * s)))) + 28 * s;
            }

            static float QuotaRowH(float s) { return Math.Max(QuotaH * s, KitInk.LineH(Ink.Text(13f * s), 19 * s, s) + KitInk.LineH(Ink.Text(11.5f * s), 19 * s, s) + 24 * s); }

            // Ring windows wrap to another row instead of running off the card
            int QuotaRows(QuotaInfo q, float s)
            {
                if (Width <= 0) return 1;
                float start = 42 * s, edge = Width - 42 * s, x = start;
                int rows = 1;
                for (int i = 0; i < 3; i++)
                {
                    if (!q.W[i].Has) continue;
                    float ww = QuotaW(q.W[i], s);
                    if (x > start && x + ww - 28 * s > edge) { rows++; x = start; }
                    x += ww;
                }
                return rows;
            }

            static string NowLine(AgentSession s)
            {
                if ((s.State == AgentState.Done || s.State == AgentState.Ended) && s.LastMessage.Length > 0) return s.LastMessage;
                string now = PlanNow(s);
                if (now.Length > 0) return now;
                return s.State == AgentState.Working || s.State == AgentState.Waiting ? AgentLine(s) ?? "" : "";
            }

            static string StateName(AgentSession s)
            {
                switch (s.State)
                {
                    case AgentState.Working: return Lang.T("Bekerja");
                    case AgentState.Waiting: return Lang.T("Menunggu izin");
                    case AgentState.Done: return s.Failed ? Lang.T("Gagal") : Lang.T("Selesai");
                    case AgentState.Ready: return Lang.T("Siap");
                }
                return Lang.T("Ditutup");
            }

            // Turn timer while working, else age
            static string StateTime(AgentSession s)
            {
                if (s.State == AgentState.Working)
                {
                    var t = DateTime.UtcNow - (s.TurnStartedUtc > DateTime.MinValue ? s.TurnStartedUtc : s.StartedUtc);
                    if (t < TimeSpan.Zero) t = TimeSpan.Zero;
                    return t.TotalHours >= 1 ? (int)t.TotalHours + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : (int)t.TotalMinutes + ":" + t.Seconds.ToString("00");
                }
                if (s.State == AgentState.Done || s.State == AgentState.Ended) return Fmt.Ago(s.LastUtc);
                return "";
            }

            static string Stats(AgentSession s)
            {
                var parts = new List<string> { Lang.F("Sesi {0}", Duration(DateTime.UtcNow - s.StartedUtc)) };
                if (s.Files.Count > 0) parts.Add(s.Files.Count + Lang.T(" berkas"));
                if (s.Commands > 0) parts.Add(s.Commands + Lang.T(" perintah"));
                return string.Join(" · ", parts.ToArray());
            }

            // Whole header as one sentence for readers
            string Spoken()
            {
                var parts = new List<string> { AgentTag(S), StateName(S) + (StateTime(S).Length > 0 ? " " + StateTime(S) : ""), Stats(S) };
                if (HasPlan) parts.Add(Lang.F("Rencana {0}", PlanCount(S)));
                string now = NowLine(S);
                if (now.Length > 0) parts.Add(now);
                var q = Isle.QuotaFor(S);
                if (q != null)
                {
                    Isle.QuotaTexts();
                    for (int i = 0; i < 3; i++)
                        if (q.W[i].Has) parts.Add(q.W[i].Label + " " + (q.W[i].Stale ? q.W[i].ResetText : q.W[i].PctText + ", " + q.W[i].ResetText));
                }
                return string.Join(". ", parts.ToArray());
            }

            static float Wide(Graphics g, string t, Font f)
            {
                return t.Length == 0 ? 0 : TextRenderer.MeasureText(g, t, f, new Size(int.MaxValue, int.MaxValue), Flat).Width;
            }

            static float Wide(string t, Font f)
            {
                return t.Length == 0 ? 0 : TextRenderer.MeasureText(t, f, new Size(int.MaxValue, int.MaxValue), Flat).Width;
            }

            // Left-aligned text on a centre line
            static float Put(Graphics g, string t, Font f, Color c, float x, float cy, float max)
            {
                if (t.Length == 0 || max <= 0) return x;
                float w = Math.Min(max, Wide(g, t, f));
                var r = new Rectangle((int)Math.Round(x), (int)Math.Round(cy - f.Height), (int)Math.Ceiling(w) + 1, f.Height * 2);
                TextRenderer.DrawText(g, t, f, r, c, Flat | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                return x + w;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                KitInk.Smooth(g);
                g.Clear(KitInk.Window);
                float s = Ui, m = 24 * s, right = Width - m;

                // Agent tile, project, stats
                var tile = new RectangleF(m, Head * s, Tile * s, Tile * s);
                KitInk.FillRound(g, tile, 13 * s, KitInk.Group);
                KitInk.Draw(g, Ink.Str(Ink.IcoTerminal), Ink.Icons(20 * s), KitInk.Text, tile, ContentAlignment.MiddleCenter);
                // Title and agent lines stack in measured boxes (centres 14 / 37 at 100 %)
                float titleH = TitleH(s), subH = SubH(s);
                float tx = tile.Right + 14 * s, titleCy = tile.Y + 14 * s + (titleH - 28 * s) / 2, lineCy = tile.Y + 37 * s + (titleH - 28 * s) + (subH - 20 * s) / 2;
                var small = Ink.Text(12.5f * s);
                string stats = Stats(S);
                if (statsBelow)
                {
                    Put(g, stats, small, KitInk.Sub, tx, lineCy + subH, right - tx);
                    Put(g, S.Project, Ink.Text(24f * s), KitInk.Text, tx, titleCy, right - tx);
                }
                else
                {
                    float statsW = Wide(g, stats, small);
                    Put(g, stats, small, KitInk.Sub, right - statsW, titleCy + 1 * s, statsW);
                    Put(g, S.Project, Ink.Text(24f * s), KitInk.Text, tx, titleCy, right - statsW - 16 * s - tx);
                }

                // Keep room for the live state and time even with a long agent profile.
                string state = StateName(S), time = StateTime(S);
                var stateFont = Ink.Semi(12.5f * s);
                if (time.Length > 0) time = " · " + time;
                float statusW = Wide(g, state, stateFont) + Wide(g, time, small);
                float tagRoom = Math.Min(200 * s * Ink.TextScale, Math.Max(0, right - tx - 26 * s - statusW));
                float x = Put(g, AgentTag(S), small, KitInk.Sub, tx, lineCy, tagRoom) + 12 * s;
                Dot(g, x + 4 * s, lineCy, s);
                x = Put(g, state, stateFont, KitInk.Text, x + 14 * s, lineCy, right - x - 14 * s);
                Put(g, time, small, KitInk.Sub, x, lineCy, right - x);
                Clock = new RectangleF(tx, lineCy - subH / 2, right - tx, subH);

                float y = HeadBottom(s);
                string line = NowLine(S);
                var lf = Ink.Text(13f * s);
                float nowH = NowHeight(line, s);
                if (HasPlan)
                {
                    y += 20 * s;
                    var cf = Ink.Semi(12f * s);
                    // The count's line box holds the bar at its centre
                    float rowH = KitInk.LineH(cf, 5 * s, s), barY = y + (rowH - 5 * s) / 2;
                    string count = PlanCount(S);
                    float cw = Wide(g, count, cf);
                    float barW = right - m - cw - 12 * s;
                    if (barW > 5 * s) PlanBar(g, new RectangleF(m, barY, barW, 5 * s), s);
                    Put(g, count, cf, KitInk.Sub, right - cw, barY + 2.5f * s, cw);
                    y += rowH;
                    if (line.Length > 0) { y += 8 * s; DrawNow(g, line, lf, m, y, right - m, nowH); y += nowH; }
                }
                else if (line.Length > 0) { y += 14 * s; DrawNow(g, line, lf, m, y, right - m, nowH); y += nowH; }

                var q = Isle.QuotaFor(S);
                if (q != null) QuotaCard(g, q, m, y + 18 * s, right - m, s);
            }

            void Dot(Graphics g, float cx, float cy, float s)
            {
                Color c;
                switch (S.State)
                {
                    case AgentState.Working: c = KitInk.Accent; break;
                    case AgentState.Waiting: c = KitInk.Text; break;
                    case AgentState.Done: c = KitInk.Sub; break;
                    case AgentState.Ready:
                        g.DrawEllipse(KitInk.PenOf(KitInk.Sub, 1.5f * s), cx - 3.5f * s, cy - 3.5f * s, 7 * s, 7 * s);
                        return;
                    default: c = KitInk.Faint; break;
                }
                // Live states get a soft halo
                if (S.State == AgentState.Working || S.State == AgentState.Waiting)
                    g.FillEllipse(KitInk.BrushOf(Color.FromArgb(56, c)), cx - 7 * s, cy - 7 * s, 14 * s, 14 * s);
                g.FillEllipse(KitInk.BrushOf(c), cx - 4 * s, cy - 4 * s, 8 * s, 8 * s);
            }

            // Segment per step, like the Agen page
            void PlanBar(Graphics g, RectangleF r, float s)
            {
                int n = S.Plan.Count;
                var rest = Ink.Mix(KitInk.Window, KitInk.Text, Ink.Light ? 0.12f : 0.16f);
                var live = Ink.Mix(rest, KitInk.Accent, 0.5f);
                if (n > 14 || r.Width < (4 * n - 3) * s)
                {
                    KitInk.FillRound(g, r, r.Height / 2, rest);
                    KitInk.FillRound(g, new RectangleF(r.X, r.Y, Math.Max(r.Height, r.Width * PlanDone(S) / n), r.Height), r.Height / 2, KitInk.Accent);
                    return;
                }
                float gap = 3 * s, w = (r.Width - gap * (n - 1)) / n;
                for (int i = 0; i < n; i++)
                {
                    int st = S.Plan[i].Status;
                    KitInk.FillRound(g, new RectangleF(r.X + i * (w + gap), r.Y, w, r.Height), r.Height / 2, st == 2 ? KitInk.Accent : st == 1 ? live : rest);
                }
            }

            // Rings per window, wrapping to rows; model and freshness right of the last
            void QuotaCard(Graphics g, QuotaInfo q, float cardX, float cardY, float cardW, float s)
            {
                Isle.QuotaTexts();
                float rowH = QuotaRowH(s);
                var card = new RectangleF(cardX, cardY, cardW, QuotaRows(q, s) * rowH);
                KitInk.FillRound(g, card, 12 * s, KitInk.Group);
                var lf = Ink.Text(13f * s);
                var pf = Ink.Semi(13f * s);
                var rf = Ink.Text(11.5f * s);
                // Two text lines centred as one block (cy - 9 / cy + 10 at 100 %)
                float h1 = KitInk.LineH(lf, 19 * s, s), h2 = KitInk.LineH(rf, 19 * s, s), t = Ink.TextScale;
                float start = card.X + 18 * s, edge = card.Right - 18 * s, x = start, rowY = card.Y;
                float cy = rowY + rowH / 2, top = cy - h2 / 2 + 0.5f * s, low = top + (h1 + h2) / 2;
                var track = Ink.Mix(KitInk.Group, KitInk.Text, Ink.Light ? 0.12f : 0.16f);
                for (int i = 0; i < 3; i++)
                {
                    var w = q.W[i];
                    if (!w.Has) continue;
                    float ww = QuotaW(w, s);
                    if (x > start && x + ww - 28 * s > edge)
                    {
                        x = start;
                        rowY += rowH;
                        cy = rowY + rowH / 2;
                        top = cy - h2 / 2 + 0.5f * s;
                        low = top + (h1 + h2) / 2;
                    }
                    float r = 11 * s, rx = x + r;
                    g.DrawEllipse(KitInk.PenOf(track, 3 * s), rx - r, cy - r, r * 2, r * 2);
                    if (!w.Stale && w.Pct > 0)
                        g.DrawArc(KitInk.PenOf(KitInk.Accent, 3 * s), rx - r, cy - r, r * 2, r * 2, -90, Math.Max(2f, 360f * Math.Min(1f, w.Pct / 100f)));
                    bool hot = !w.Stale && w.Pct >= 80;
                    float lx = x + 2 * r + 12 * s;
                    float available = Math.Max(0, edge - lx);
                    float pct = w.Stale ? 0 : Math.Min(60 * s * t, Wide(g, w.PctText, pf));
                    float ex = Put(g, w.Label, lf, hot ? KitInk.Text : KitInk.Sub, lx, top, Math.Min(120 * s * t, available - (w.Stale ? 0 : 6 * s + pct)));
                    if (!w.Stale) Put(g, w.PctText, pf, KitInk.Text, ex + 6 * s, top, Math.Min(pct, edge - ex - 6 * s));
                    Put(g, w.ResetText, rf, KitInk.Faint, lx, low, Math.Min(160 * s * t, available));
                    x += ww;
                }
                float room = edge - x;
                var mf = Ink.Text(12f * s);
                float mw = Wide(g, q.Model, mf), tw = Wide(g, q.Tail, rf);
                if (q.Model.Length > 0 && mw <= room) Put(g, q.Model, mf, KitInk.Sub, edge - mw, top, mw);
                if (tw <= room) Put(g, q.Tail, rf, KitInk.Faint, edge - tw, low, tw);
            }
        }
    }
}
