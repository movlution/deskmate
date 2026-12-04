using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Deskmate
{
    // Drawing helpers: global alpha, active tone
    class Painter : IDisposable
    {
        public Graphics G;
        // Text and glyphs snap to whole pixels; shapes sit half a pixel off
        public float HalfPx;
        public float Alpha = 1f;
        public Tone T = Ink.Base;
        public bool Shadow; // legibility on see-through glass
        readonly SolidBrush brush = new SolidBrush(Color.White);
        readonly Pen pen = new Pen(Color.White, 1f);
        readonly StringFormat line, wrap, emojiLine;
        readonly ImageAttributes imageAttr = new ImageAttributes();
        readonly ColorMatrix matrix = new ColorMatrix();
        readonly PointF[] imagePts = new PointF[3];
        // Widths per font, cleared when G changes
        readonly Dictionary<Font, Dictionary<string, float>> widths = new Dictionary<Font, Dictionary<string, float>>(new Ink.SameFont());
        readonly Dictionary<long, Font> emojiFonts = new Dictionary<long, Font>();
        readonly Dictionary<NotifKey, NotifLayout> notifLayouts = new Dictionary<NotifKey, NotifLayout>();
        Graphics widthsFor, notifLayoutFor;
        int widthCount;
        const int MaxNotifLayouts = 512;

        readonly struct NotifKey : IEquatable<NotifKey>
        {
            public readonly string Text;
            public readonly Font Font;
            public readonly float MaxWidth;
            public readonly StringAlignment Align;

            public NotifKey(string text, Font font, float maxWidth, StringAlignment align)
            {
                Text = text;
                Font = font;
                MaxWidth = maxWidth;
                Align = align;
            }

            public bool Equals(NotifKey other)
            {
                return MaxWidth == other.MaxWidth && Align == other.Align && ReferenceEquals(Font, other.Font) && string.Equals(Text, other.Text, StringComparison.Ordinal);
            }

            public override bool Equals(object obj) { return obj is NotifKey k && Equals(k); }

            public override int GetHashCode()
            {
                int h = StringComparer.Ordinal.GetHashCode(Text);
                h = (h * 397) ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Font);
                h = (h * 397) ^ MaxWidth.GetHashCode();
                h = (h * 397) ^ (int)Align;
                return h;
            }
        }

        sealed class NotifLayout
        {
            public static readonly NotifLayout Plain = new NotifLayout { HasEmoji = false };
            public bool HasEmoji;
            // Plain line drawn instead of the original once GDI+ refused the original
            public string Bare;
            public string[] Runs;
            public Font[] Faces;
            public float[] Widths;
            public float Total;
        }

        public void Dispose()
        {
            brush.Dispose();
            pen.Dispose();
            line.Dispose();
            wrap.Dispose();
            emojiLine.Dispose();
            foreach (var ef in emojiFonts.Values) ef.Dispose();
            emojiFonts.Clear();
            notifLayouts.Clear();
            widths.Clear();
            imageAttr.Dispose();
        }

        public Painter()
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            line = (StringFormat)StringFormat.GenericTypographic.Clone();
            line.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            line.Trimming = StringTrimming.EllipsisCharacter;
            line.LineAlignment = StringAlignment.Center;
            emojiLine = (StringFormat)line.Clone();
            emojiLine.Alignment = StringAlignment.Near;
            emojiLine.Trimming = StringTrimming.None;
            wrap = (StringFormat)StringFormat.GenericTypographic.Clone();
            wrap.FormatFlags |= StringFormatFlags.LineLimit;
            wrap.Trimming = StringTrimming.EllipsisCharacter;
        }

        public Brush B(Color c) { brush.Color = Ink.A(c, Alpha); return brush; }

        public Pen P(Color c, float width)
        {
            pen.Color = Ink.A(c, Alpha);
            pen.Width = width;
            return pen;
        }

        public void FillRound(RectangleF r, float radius, Color c)
        {
            SkiaKit.DrawSquircleBox(G, r, radius, Ink.A(c, Alpha));
        }

        public void FillRoundSplit(RectangleF r, float radius, float at, Color left, Color right)
        {
            SkiaKit.DrawSquircleSplit(G, r, radius, at, Ink.A(left, Alpha), Ink.A(right, Alpha));
        }

        public void FillRoundLinear(RectangleF r, float radius, PointF p0, PointF p1, Color[] colors, float[] positions = null)
        {
            var scaled = new Color[colors.Length];
            for (int i = 0; i < colors.Length; i++) scaled[i] = Ink.A(colors[i], Alpha);
            SkiaKit.DrawLinearGradientRect(G, r, p0, p1, scaled, positions, radius);
        }

        public void StrokeRound(RectangleF r, float radius, Color c, float width)
        {
            SkiaKit.DrawSquircleBox(G, r, radius, Color.Empty, Ink.A(c, Alpha), width);
        }

        public void FillStrokeRound(RectangleF r, float radius, Color fill, Color stroke, float width)
        {
            SkiaKit.DrawSquircleBox(G, r, radius, Ink.A(fill, Alpha), Ink.A(stroke, Alpha), width);
        }

        public void StrokeRoundLinear(RectangleF r, float radius, PointF p0, PointF p1, Color[] colors, float[] positions, float width)
        {
            using (var gp = Ink.Round(r, radius))
            {
                var scaled = new Color[colors.Length];
                for (int i = 0; i < colors.Length; i++) scaled[i] = Ink.A(colors[i], Alpha);
                SkiaKit.DrawLinearStrokePath(G, gp, p0, p1, scaled, positions, width);
            }
        }

        public void Circle(float cx, float cy, float r, Color c)
        {
            SkiaKit.DrawEllipseBox(G, new RectangleF(cx - r, cy - r, r * 2, r * 2), Ink.A(c, Alpha));
        }

        public void DrawLine(Color c, float width, float x1, float y1, float x2, float y2)
        {
            SkiaKit.DrawLine(G, Ink.A(c, Alpha), width, x1, y1, x2, y2);
        }

        public void DrawLines(Color c, float width, PointF[] pts, bool closed = false)
        {
            SkiaKit.DrawLines(G, Ink.A(c, Alpha), width, pts, closed);
        }

        public void FillPolygon(Color c, PointF[] pts)
        {
            SkiaKit.DrawLines(G, Color.Empty, 0f, pts, true, Ink.A(c, Alpha));
        }

        public void DrawArcRing(RectangleF rect, Color trackColor, float trackW, Color arcColor, float arcW, float startDeg, float sweepDeg)
        {
            SkiaKit.DrawArcRing(G, rect, Ink.A(trackColor, Alpha), trackW, Ink.A(arcColor, Alpha), arcW, startDeg, sweepDeg);
        }

        // Module: fill, top inner light, faint lip via SkiaSharp
        public void Module(RectangleF r, float radius, Color fill)
        {
            SkiaKit.DrawModuleCard(G, r, radius, fill, T.IsDark, T.Highlight, T.Lip, Ink.Tactile && !Ink.HighContrast, KitInk.InkEdge, Alpha);
        }

        public void SplitText(string s, Font f, float at, Color left, Color right, float x, float cy, float maxWidth, StringAlignment align)
        {
            if (string.IsNullOrEmpty(s) || maxWidth < 4) return;
            var box = LineBox(f, x, cy, maxWidth, align);
            if (at > box.X)
            {
                var st = G.Save();
                G.SetClip(new RectangleF(box.X - 4, box.Y - 4, at - box.X + 4, box.Height + 8), CombineMode.Intersect);
                Text(s, f, left, x, cy, maxWidth, align);
                G.Restore(st);
            }
            if (at < box.Right)
            {
                var st = G.Save();
                G.SetClip(new RectangleF(at, box.Y - 4, box.Right - at + 4, box.Height + 8), CombineMode.Intersect);
                Text(s, f, right, x, cy, maxWidth, align);
                G.Restore(st);
            }
        }

        public void SplitIcon(char glyph, float px, float at, Color left, Color right, float cx, float cy)
        {
            var box = new RectangleF(cx - px - 4, cy - px - 4, px * 2 + 8, px * 2 + 8);
            if (at > box.X)
            {
                var st = G.Save();
                G.SetClip(new RectangleF(box.X, box.Y, at - box.X, box.Height), CombineMode.Intersect);
                Icon(glyph, px, left, cx, cy);
                G.Restore(st);
            }
            if (at < box.Right)
            {
                var st = G.Save();
                G.SetClip(new RectangleF(at, box.Y, box.Right - at, box.Height), CombineMode.Intersect);
                Icon(glyph, px, right, cx, cy);
                G.Restore(st);
            }
        }

        public float Measure(string s, Font f)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            if (G == null || f == null) return s.Length * (f != null ? f.Size * 0.6f : 7.5f);
            if (!ReferenceEquals(widthsFor, G) || widthCount > 4096) { widths.Clear(); widthsFor = G; widthCount = 0; }
            Dictionary<string, float> byText;
            if (!widths.TryGetValue(f, out byText)) widths[f] = byText = new Dictionary<string, float>();
            float w;
            if (byText.TryGetValue(s, out w)) return w;
            try { w = G.MeasureString(s, f, PointF.Empty, line).Width; }
            catch (Exception ex) when (ex is ArgumentException || ex is ExternalException) { return s.Length * (f.Size * 0.6f); }
            byText[s] = w;
            widthCount++;
            return w;
        }

        // Capital height centred on cy
        RectangleF LineBox(Font f, float x, float cy, float maxWidth, StringAlignment align)
        {
            float h = f.Size * 2f;
            float left = align == StringAlignment.Near ? x : align == StringAlignment.Far ? x - maxWidth : x - maxWidth / 2;
            return new RectangleF(left + HalfPx, cy - h / 2 + Ink.CapShift(f) + HalfPx, maxWidth, h);
        }

        // One line, centred on cy, ellipsized
        public void Text(string s, Font f, Color c, float x, float cy, float maxWidth, StringAlignment align)
        {
            if (string.IsNullOrEmpty(s) || maxWidth < 4) return;
            line.Alignment = align;
            var box = LineBox(f, x, cy, maxWidth, align);
            if (Shadow && c.A > 60)
            {
                G.DrawString(s, f, B(ShadowOf(c, 1f)), new RectangleF(box.X, box.Y + 1f, box.Width, box.Height), line);
                G.DrawString(s, f, B(ShadowOf(c, 0.45f)), new RectangleF(box.X + 1f, box.Y + 2f, box.Width, box.Height), line);
            }
            G.DrawString(s, f, B(c), box, line);
        }

        // Light ink gets a dark shadow; dark ink on Clear glass gets a light one.
        Color ShadowOf(Color c, float amount)
        {
            bool lightInk = c.R > 128;
            int a = (int)((lightInk ? 165 : 140) * amount * c.A / 255f);
            return lightInk ? Color.FromArgb(a, 0, 0, 0) : Color.FromArgb(a, 255, 255, 255);
        }

        // Notification-only font fallback; the general UI text renderer stays unchanged.
        internal static bool NotifEmoji(string s, int i)
        {
            int c = char.IsSurrogatePair(s, i) ? char.ConvertToUtf32(s, i) : s[i];
            return (c >= 0x1F000 && c <= 0x1FAFF) || (c >= 0x2600 && c <= 0x27BF) ||
                   (c >= 0x2300 && c <= 0x23FF) || (c >= 0x2B00 && c <= 0x2BFF) ||
                   c == 0x00A9 || c == 0x00AE || c == 0x203C || c == 0x2049 ||
                   c == 0x2122 || c == 0x2139 || c == 0x3030 || c == 0x303D ||
                   c == 0x3297 || c == 0x3299 ||
                   (i + 1 < s.Length && (s[i + 1] == '\uFE0F' || s[i + 1] == '\u20E3'));
        }

        internal static int NotifElementLength(string s, int start)
        {
            int end = start + System.Globalization.StringInfo.GetNextTextElement(s, start).Length;
            int first = char.IsSurrogatePair(s, start) ? char.ConvertToUtf32(s, start) : s[start];
            while (end < s.Length)
            {
                int c = char.IsSurrogatePair(s, end) ? char.ConvertToUtf32(s, end) : s[end];
                if (c == 0x200D && end + 1 < s.Length)
                {
                    end++;
                    end += System.Globalization.StringInfo.GetNextTextElement(s, end).Length;
                }
                else if (c == 0xFE0F || c == 0xFE0E || c == 0x20E3 ||
                         (c >= 0x1F3FB && c <= 0x1F3FF) || (c >= 0xE0020 && c <= 0xE007F))
                    end += c > 0xFFFF ? 2 : 1;
                else if (first >= 0x1F1E6 && first <= 0x1F1FF && end == start + 2 &&
                         c >= 0x1F1E6 && c <= 0x1F1FF)
                    end += 2;
                else break;
            }
            return end - start;
        }

        Font EmojiFontFor(Font f)
        {
            long key = ((long)BitConverter.SingleToInt32Bits(f.Size) << 8) | (uint)f.Unit;
            Font cached;
            if (!emojiFonts.TryGetValue(key, out cached))
            {
                cached = new Font("Segoe UI Emoji", f.Size, FontStyle.Regular, f.Unit);
                emojiFonts[key] = cached;
            }
            return cached;
        }

        static bool ContainsNotifEmoji(string s)
        {
            for (int i = 0; i < s.Length;)
            {
                char ch = s[i];
                // Fast skip for ordinary Latin/BMP chars with no trailing joiners or variation selectors
                if (ch < 0x0300 && ch != 0x00A9 && ch != 0x00AE && (i + 1 >= s.Length || s[i + 1] < 0x0300))
                {
                    i++;
                    continue;
                }
                if (NotifEmoji(s, i)) return true;
                i += NotifElementLength(s, i);
            }
            return false;
        }

        static string StripJoiners(string s)
        {
            if (s.IndexOf('\u200C') < 0 && s.IndexOf('\u200D') < 0) return s;
            var sb = new System.Text.StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch != '\u200C' && ch != '\u200D') sb.Append(ch);
            }
            return sb.ToString();
        }

        bool TryText(string s, Font f, Color c, float x, float cy, float maxWidth, StringAlignment align)
        {
            try { Text(s, f, c, x, cy, maxWidth, align); return true; }
            catch (Exception ex) when (ex is ExternalException || ex is ArgumentException) { return false; }
        }

        void SafePlainTextFallback(string s, Font f, Color c, float x, float cy, float maxWidth, StringAlignment align)
        {
            if (TryText(s, f, c, x, cy, maxWidth, align)) return;
            string cleaned = StripJoiners(s);
            if (!ReferenceEquals(cleaned, s)) TryText(cleaned, f, c, x, cy, maxWidth, align);
        }

        // bare: GDI+ refuses some ZWNJ/ZWJ sequences in the text fonts, so text runs drop their joiners; emoji runs keep them
        NotifLayout ComputeNotifLayout(string s, Font f, float maxWidth, bool bare)
        {
            if (!ContainsNotifEmoji(s)) return bare ? new NotifLayout { Bare = StripJoiners(s) } : NotifLayout.Plain;

            var emoji = EmojiFontFor(f);
            var fmt = emojiLine;
            var runs = new List<string>();
            var faces = new List<Font>();
            for (int i = 0; i < s.Length;)
            {
                int len = NotifElementLength(s, i);
                Font face = NotifEmoji(s, i) ? emoji : f;
                string part = s.Substring(i, len);
                i += len;
                if (bare && !ReferenceEquals(face, emoji))
                {
                    part = StripJoiners(part);
                    if (part.Length == 0) continue;
                }
                int last = runs.Count - 1;
                if (last >= 0 && ReferenceEquals(faces[last], face)) runs[last] += part;
                else { runs.Add(part); faces.Add(face); }
            }
            var runWidths = new List<float>(runs.Count);
            float total = 0;
            for (int i = 0; i < runs.Count; i++)
            {
                float width = G.MeasureString(runs[i], faces[i], PointF.Empty, fmt).Width;
                runWidths.Add(width);
                total += width;
            }
            float dots = G.MeasureString("\u2026", f, PointF.Empty, fmt).Width;
            bool trim = total > maxWidth;
            // ponytail: bounded notification lines; trim by whole emoji, not UTF-16 code units.
            while (trim && runs.Count > 0 && total + dots > maxWidth)
            {
                int last = runs.Count - 1, cut = 0;
                for (int i = 0; i < runs[last].Length; i += NotifElementLength(runs[last], i)) cut = i;
                total -= runWidths[last];
                runs[last] = runs[last].Substring(0, cut);
                if (cut == 0) { runs.RemoveAt(last); faces.RemoveAt(last); runWidths.RemoveAt(last); }
                else
                {
                    runWidths[last] = G.MeasureString(runs[last], faces[last], PointF.Empty, fmt).Width;
                    total += runWidths[last];
                }
            }
            if (trim && dots <= maxWidth) { runs.Add("\u2026"); faces.Add(f); runWidths.Add(dots); total += dots; }
            return new NotifLayout
            {
                HasEmoji = true,
                Runs = runs.ToArray(),
                Faces = faces.ToArray(),
                Widths = runWidths.ToArray(),
                Total = total
            };
        }

        public void NotifText(string s, Font f, Color c, float x, float cy, float maxWidth, StringAlignment align)
        {
            if (G == null || f == null || string.IsNullOrEmpty(s) || maxWidth < 4) return;
            if (!ReferenceEquals(notifLayoutFor, G) || notifLayouts.Count >= MaxNotifLayouts)
            {
                notifLayouts.Clear();
                notifLayoutFor = G;
            }
            var key = new NotifKey(s, f, maxWidth, align);
            NotifLayout layout;
            if (!notifLayouts.TryGetValue(key, out layout))
            {
                // A refused line is laid out once more without joiners and remembered, so no later frame throws
                try { layout = ComputeNotifLayout(s, f, maxWidth, false); }
                catch (Exception ex) when (ex is ExternalException || ex is ArgumentException)
                {
                    try { layout = ComputeNotifLayout(s, f, maxWidth, true); }
                    catch (Exception ex2) when (ex2 is ExternalException || ex2 is ArgumentException) { layout = new NotifLayout { Bare = StripJoiners(s) }; }
                }
                notifLayouts[key] = layout;
            }
            if (!layout.HasEmoji)
            {
                if (TryText(layout.Bare ?? s, f, c, x, cy, maxWidth, align) || layout.Bare != null) return;
                // Measuring never ran for a plain line, so a refusal shows up here first
                var bareLine = new NotifLayout { Bare = StripJoiners(s) };
                notifLayouts[key] = bareLine;
                TryText(bareLine.Bare, f, c, x, cy, maxWidth, align);
                return;
            }

            var fmt = emojiLine;
            float left = align == StringAlignment.Near ? x : align == StringAlignment.Far ? x - layout.Total : x - layout.Total / 2;
            var clip = LineBox(f, x, cy, maxWidth, align);
            GraphicsState state = null;
            try
            {
                state = G.Save();
                G.IntersectClip(clip);
                for (int i = 0; i < layout.Runs.Length; i++)
                {
                    var box = LineBox(layout.Faces[i], left, cy, Math.Max(layout.Widths[i] + 4, maxWidth), StringAlignment.Near);
                    if (Shadow && c.A > 60)
                    {
                        G.DrawString(layout.Runs[i], layout.Faces[i], B(ShadowOf(c, 1f)),
                            new RectangleF(box.X, box.Y + 1, box.Width, box.Height), fmt);
                        G.DrawString(layout.Runs[i], layout.Faces[i], B(ShadowOf(c, 0.45f)),
                            new RectangleF(box.X + 1, box.Y + 2, box.Width, box.Height), fmt);
                    }
                    G.DrawString(layout.Runs[i], layout.Faces[i], B(c), box, fmt);
                    left += layout.Widths[i];
                }
            }
            catch (Exception ex) when (ex is ExternalException || ex is ArgumentException)
            {
                SafePlainTextFallback(s, f, c, x, cy, maxWidth, align);
            }
            finally
            {
                if (state != null)
                {
                    try { G.Restore(state); }
                    catch (ArgumentException) { }
                }
            }
        }

        // Same line with any brush, like Split
        public void Text(string s, Font f, Brush b, float x, float cy, float maxWidth, StringAlignment align)
        {
            if (string.IsNullOrEmpty(s) || maxWidth < 4) return;
            line.Alignment = align;
            G.DrawString(s, f, b, LineBox(f, x, cy, maxWidth, align), line);
        }

        public void Text(string s, Font f, Color c, float x, float cy) { Text(s, f, c, x, cy, 2000, StringAlignment.Near); }
        public void TextRight(string s, Font f, Color c, float right, float cy) { Text(s, f, c, right, cy, 2000, StringAlignment.Far); }
        public void TextCenter(string s, Font f, Color c, float cx, float cy) { Text(s, f, c, cx, cy, 2000, StringAlignment.Center); }

        public void TextBox(string s, Font f, Color c, RectangleF r) { TextBox(s, f, c, r, StringAlignment.Near); }

        // Height of s wrapped to width
        public float WrapHeight(string s, Font f, float width)
        {
            if (string.IsNullOrEmpty(s) || G == null) return 0;
            wrap.Alignment = StringAlignment.Near;
            return G.MeasureString(s, f, new SizeF(Math.Max(10, width), 100000), wrap).Height;
        }

        public void TextBox(string s, Font f, Color c, RectangleF r, StringAlignment align)
        {
            if (string.IsNullOrEmpty(s)) return;
            wrap.Alignment = align;
            G.DrawString(s, f, B(c), r, wrap);
        }

        // Wrapped text centred both ways in r
        public void TextBoxCenter(string s, Font f, Color c, RectangleF r)
        {
            if (string.IsNullOrEmpty(s)) return;
            wrap.Alignment = StringAlignment.Center;
            wrap.LineAlignment = StringAlignment.Center;
            G.DrawString(s, f, B(c), new RectangleF(r.X, r.Y - f.Size * Ink.CapLift, r.Width, r.Height), wrap);
            wrap.LineAlignment = StringAlignment.Near;
        }

        public void Icon(char glyph, float px, Color c, float cx, float cy)
        {
            line.Alignment = StringAlignment.Center;
            var n = Ink.IconNudge(glyph, px);
            G.DrawString(Ink.Str(glyph), Ink.Icons(px), B(c), new RectangleF(cx - px + n.X + HalfPx, cy - px + n.Y + HalfPx, px * 2, px * 2), line);
        }

        // Cached vector symbol at cx, cy via SkiaSharp
        public void Symbol(Sym kind, float cx, float cy, float size, Color c)
        {
            float stroke;
            var path = Ink.SymbolPath(kind, size, out stroke);
            var st = G.Save();
            G.TranslateTransform(cx, cy);
            SkiaKit.DrawPathFillStroke(G, path, stroke > 0 ? Color.Empty : Ink.A(c, Alpha), stroke > 0 ? Ink.A(c, Alpha) : Color.Empty, stroke);
            G.Restore(st);
        }

        // A 1:1 blit in device coordinates with the same opacity as vector ink.
        internal void ImagePixels(Image img, Rectangle dst)
        {
            if (Alpha >= 1f) G.DrawImage(img, dst, 0, 0, dst.Width, dst.Height, GraphicsUnit.Pixel);
            else
            {
                matrix.Matrix33 = Alpha;
                imageAttr.SetColorMatrix(matrix);
                G.DrawImage(img, dst, 0, 0, dst.Width, dst.Height, GraphicsUnit.Pixel, imageAttr);
            }
        }

        // Draws img into r with current Alpha without per-call ImageAttributes/ColorMatrix/PointF[] allocations.
        internal void DrawImageAlpha(Image img, RectangleF r)
        {
            if (Alpha >= 0.995f) { G.DrawImage(img, r); return; }
            matrix.Matrix33 = Alpha;
            imageAttr.SetColorMatrix(matrix);
            imagePts[0] = new PointF(r.X, r.Y);
            imagePts[1] = new PointF(r.Right, r.Y);
            imagePts[2] = new PointF(r.X, r.Bottom);
            G.DrawImage(img, imagePts, new RectangleF(0, 0, img.Width, img.Height), GraphicsUnit.Pixel, imageAttr);
        }

        public void Image(Image img, RectangleF r, float radius)
        {
            SkiaKit.DrawSquircleImage(G, img, r, radius, Alpha, true);
        }

        public void Image(Image img, RectangleF r, float radius, bool cache)
        {
            SkiaKit.DrawSquircleImage(G, img, r, radius, Alpha, cache);
        }

        // Orbit: track plus comet-tail arc via SkiaSharp
        public void Orbit(float cx, float cy, float r, float phase, Color c)
        {
            SkiaKit.DrawOrbit(G, cx, cy, r, phase, c, Alpha);
        }

        public void Check(float cx, float cy, float s, Color c, float progress)
        {
            SkiaKit.DrawCheckStroke(G, cx, cy, s, Ink.A(c, Alpha), progress);
        }

        public void Cross(float cx, float cy, float s, Color c)
        {
            SkiaKit.DrawCrossStroke(G, cx, cy, s, Ink.A(c, Alpha));
        }

        // Legacy sizes mapped onto the symbols
        public void Play(float cx, float cy, float s, Color c) { Symbol(Sym.Play, cx, cy, 1.22f * s, c); }

        public void Pause(float cx, float cy, float s, Color c) { Symbol(Sym.Pause, cx, cy, 1.19f * s, c); }

        public void Skip(float cx, float cy, float s, Color c, bool forward) { Symbol(forward ? Sym.Next : Sym.Prev, cx, cy, 1.1f * s, c); }

        public void Battery(float x, float cy, float level, Color c, bool charging)
        {
            SkiaKit.DrawBatteryBody(G, x, cy, level, c, Alpha);
            if (charging) Icon(Ink.IcoBolt, 10f, T.Bg, x + 14f, cy);
        }
    }

    // Odometer digits that roll on change
    class Roller
    {
        string shown = "", prev = "";
        DateTime changedUtc = DateTime.MinValue;
        readonly double Duration;
        // Glance numbers use a plain ease-out; the clock and timer keep the small overshoot
        readonly bool settle;

        public Roller(double seconds = 0.42, bool settle = true) { Duration = seconds; this.settle = settle; }

        public void Set(string s)
        {
            if (s == shown) return;
            prev = shown;
            shown = s;
            changedUtc = DateTime.UtcNow;
        }

        // First value shows without rolling
        public void Snap(string s)
        {
            prev = shown = s;
            changedUtc = DateTime.MinValue;
        }

        public string Value { get { return shown; } }

        public bool Moving(DateTime now) { return (now - changedUtc).TotalSeconds < Duration; }

        public float Width(Painter p, Font f) { return CharsWidth(p, f, shown); }

        static float CharW(Painter p, Font f, char c)
        {
            return char.IsDigit(c) ? p.Measure("0", f) : p.Measure(Ink.Str(c), f);
        }

        static float CharsWidth(Painter p, Font f, string s)
        {
            float w = 0;
            foreach (char c in s) w += CharW(p, f, c);
            return w;
        }

        public void Draw(Painter p, Font f, Color c, float x, float cy, StringAlignment align, DateTime now)
        {
            float total = CharsWidth(p, f, shown);
            float left = align == StringAlignment.Near ? x : align == StringAlignment.Far ? x - total : x - total / 2;
            float raw = (float)((now - changedUtc).TotalSeconds / Duration);
            float t = Anim.Reduced || !settle ? Ease.OutCubic(raw) : Ease.OutBack(raw);
            float lineH = f.Size * 1.05f;
            int offset = prev.Length - shown.Length;
            float cx = left;
            bool rolling = raw < 1;
            var state = rolling ? p.G.Save() : null;
            if (rolling) p.G.IntersectClip(new RectangleF(left - 2, cy - lineH * 0.62f, total + 4, lineH * 1.24f));
            float alpha = p.Alpha;
            for (int i = 0; i < shown.Length; i++)
            {
                char now_c = shown[i];
                int j = i + offset;
                char old_c = j >= 0 && j < prev.Length ? prev[j] : ' ';
                float cw = CharW(p, f, now_c);
                string s = Ink.Str(now_c);
                if (old_c != now_c && t < 1f)
                {
                    float px = p.HalfPx > 0 ? 2f * p.HalfPx : 1f;
                    float dyIn = (float)Math.Round((1 - t) * lineH / px) * px;
                    float dyOut = (float)Math.Round(-t * lineH / px) * px;
                    p.Alpha = alpha * Ease.Clamp01(t * 1.4f);
                    p.Text(s, f, c, cx, cy + dyIn, cw + 6, StringAlignment.Near);
                    p.Alpha = alpha * Ease.Clamp01(1 - t * 1.6f);
                    p.Text(Ink.Str(old_c), f, c, cx, cy + dyOut, cw + 6, StringAlignment.Near);
                    p.Alpha = alpha;
                }
                else p.Text(s, f, c, cx, cy, cw + 6, StringAlignment.Near);
                cx += cw;
            }
            if (rolling) p.G.Restore(state);
        }
    }
}
