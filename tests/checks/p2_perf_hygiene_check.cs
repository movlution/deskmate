using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace Deskmate
{
    partial class Island
    {
        // Regression checks for Sprint 3 P2:
        // Zero-alloc SkiaKit spare reuse & TrimScratch, Ink.fonts thread-safety/cap, MenuLook TextScale,
        // KitInk thread-local GlyphFormat, CompWindowOutline semantic StrokeColor, NotifWatcher IDisposable,
        // and static guards for DPI-safe blitting, Memory, SourcesIsland, LibreOffice profiles, CI & docs.
        public static class P2PerfHygieneCheck
        {
            static void Assert(bool cond, string msg)
            {
                if (!cond) throw new Exception(msg);
            }

            static void CheckInkFontsAndMenus()
            {
                // 1. Font cache cap + eviction keeps previously held Font usable (not disposed) + parallel safety
                Font held = Ink.Text(12.25f);
                var errs = new List<Exception>();
                var t1 = new Thread(delegate ()
                {
                    try
                    {
                        for (int i = 0; i < 160; i++)
                        {
                            var f = Ink.Text(10f + i * 0.1f);
                            Assert(f != null && f.Size > 0, "Font from thread 1 invalid");
                        }
                    }
                    catch (Exception ex) { lock (errs) errs.Add(ex); }
                });
                var t2 = new Thread(delegate ()
                {
                    try
                    {
                        for (int i = 160; i < 320; i++)
                        {
                            var f = Ink.Text(10f + i * 0.1f);
                            Assert(f != null && f.Size > 0, "Font from thread 2 invalid");
                        }
                    }
                    catch (Exception ex) { lock (errs) errs.Add(ex); }
                });
                t1.Start(); t2.Start();
                t1.Join(); t2.Join();
                Assert(errs.Count == 0, "Parallel Ink.Text failed: " + (errs.Count > 0 ? errs[0].ToString() : ""));

                // Held font must still be usable for drawing after cache eviction (>256 entries)
                using (var bmp = new Bitmap(64, 32))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.DrawString("OK", held, Brushes.White, 2, 2);
                }

                // 2. MenuLook.MenuFont scales dynamically with Ink.TextScale and caches per scale
                float prevScale = Ink.TextScale;
                try
                {
                    Ink.TextScale = 1.5f;
                    Font m1 = MenuLook.MenuFont;
                    Font m2 = MenuLook.MenuFont;
                    Assert(ReferenceEquals(m1, m2), "MenuLook.MenuFont should return cached Font instance");
                    Assert(Math.Abs(m1.Size - 14.25f) < 0.1f, "MenuFont at TextScale=1.5 should be ~14.25pt, got " + m1.Size);

                    Ink.TextScale = 1.0f;
                    Font m3 = MenuLook.MenuFont;
                    Assert(Math.Abs(m3.Size - 9.5f) < 0.05f, "MenuFont at TextScale=1.0 should be ~9.5pt, got " + m3.Size);
                }
                finally
                {
                    Ink.TextScale = prevScale;
                }
            }

            static void CheckThreadLocalGlyphFormat()
            {
                var prop = typeof(KitInk).GetProperty("GlyphFormat", BindingFlags.NonPublic | BindingFlags.Static);
                Assert(prop != null, "KitInk.GlyphFormat property should exist");
                var mainSf = (StringFormat)prop.GetValue(null, null);
                Assert(mainSf != null, "Main thread GlyphFormat should not be null");
                StringFormat workerSf = null;
                var t = new Thread(delegate () { workerSf = (StringFormat)prop.GetValue(null, null); });
                t.Start();
                t.Join();
                Assert(workerSf != null, "Worker thread GlyphFormat should not be null");
                Assert(!ReferenceEquals(mainSf, workerSf), "GlyphFormat must be distinct per thread ([ThreadStatic])");
            }

            static void CheckSkiaSpareAndTrim()
            {
                var spareField = typeof(SkiaKit).GetField("spare", BindingFlags.NonPublic | BindingFlags.Static);
                var scratchField = typeof(SkiaKit).GetField("scratch", BindingFlags.NonPublic | BindingFlags.Static);
                Assert(spareField != null && scratchField != null, "SkiaKit scratch & spare fields should exist");

                SkiaKit.TrimScratch();
                Assert(scratchField.GetValue(null) == null && spareField.GetValue(null) == null, "TrimScratch must release idle buffers");

                using (var bmp = new Bitmap(2200, 1320))
                using (var g = Graphics.FromImage(bmp))
                {
                    // Oversized (>2048x1280) render should use spare and reuse the exact same instance on second call
                    SkiaKit.RenderVector(g, new RectangleF(0, 0, 2100, 1300), (c, pw, ph) => ((SkiaSharp.SKCanvas)c).Clear(SkiaSharp.SKColors.Transparent));
                    object firstSpare = spareField.GetValue(null);
                    Assert(firstSpare != null, "Oversized RenderVector should allocate spare scratch");
                    SkiaKit.RenderVector(g, new RectangleF(0, 0, 2100, 1300), (c, pw, ph) => ((SkiaSharp.SKCanvas)c).Clear(SkiaSharp.SKColors.Transparent));
                    object secondSpare = spareField.GetValue(null);
                    Assert(ReferenceEquals(firstSpare, secondSpare), "Second oversized RenderVector must reuse cached spare buffer");

                    // Nested RenderVector: outer holds scratch, inner uses spare without crashing
                    bool innerRan = false;
                    SkiaKit.RenderVector(g, new RectangleF(0, 0, 100, 100), (c, pw, ph) =>
                    {
                        SkiaKit.RenderVector(g, new RectangleF(0, 0, 40, 40), (c2, pw2, ph2) => { innerRan = true; ((SkiaSharp.SKCanvas)c2).Clear(SkiaSharp.SKColors.Transparent); });
                    });
                    Assert(innerRan, "Nested RenderVector should succeed using spare");
                }

                SkiaKit.TrimScratch();
                Assert(scratchField.GetValue(null) == null && spareField.GetValue(null) == null, "TrimScratch must clear scratch and spare after use");
            }

            static void CheckOutlineTokenColors()
            {
                var outlineType = typeof(CompGlass).GetNestedType("WindowOutline", BindingFlags.Public | BindingFlags.NonPublic);
                Assert(outlineType != null, "CompGlass.WindowOutline type should exist");
                var strokeM = outlineType.GetMethod("StrokeColor", BindingFlags.NonPublic | BindingFlags.Static);
                Assert(strokeM != null, "WindowOutline.StrokeColor should exist");

                bool prevLight = Ink.Light, prevHc = Ink.HighContrast;
                VisualStyle prevStyle = Ink.Style;
                try
                {
                    foreach (bool hc in new[] { false, true })
                    {
                        foreach (bool tactile in new[] { true, false })
                        {
                            Ink.Style = tactile ? VisualStyle.Tactile : VisualStyle.Calm;
                            foreach (bool light in new[] { false, true })
                            {
                                Ink.Apply(light);
                                Ink.HighContrast = hc;
                                var c0 = (Windows.UI.Color)strokeM.Invoke(null, new object[] { 0 });
                                var c1 = (Windows.UI.Color)strokeM.Invoke(null, new object[] { 1 });
                                Assert(c0.A == 255 && c1.A == 255, "Outline stroke colors must be opaque");
                                if (hc)
                                {
                                    Assert(c0.R == SystemColors.Highlight.R && c0.G == SystemColors.Highlight.G && c0.B == SystemColors.Highlight.B,
                                        "High Contrast layer 0 must match SystemColors.Highlight");
                                    Assert(c1.R == SystemColors.HighlightText.R && c1.G == SystemColors.HighlightText.G && c1.B == SystemColors.HighlightText.B,
                                        "High Contrast layer 1 must match SystemColors.HighlightText");
                                }
                                else
                                {
                                    Assert(!(c0.R == 151 && c0.G == 112 && c0.B == 182), "Hardcoded lavender must be replaced by theme tokens");
                                }
                            }
                        }
                    }
                }
                finally
                {
                    Ink.HighContrast = prevHc;
                    Ink.Style = prevStyle;
                    Ink.Apply(prevLight);
                }
            }

            static void CheckNotifWatcherDisposable()
            {
                Assert(typeof(IDisposable).IsAssignableFrom(typeof(NotifWatcher)), "NotifWatcher must implement IDisposable");
                using (var w = new NotifWatcher())
                {
                    w.Enabled = false;
                    w.Start();
                    Thread.Sleep(50);
                }

                // KuliaClient.BuildInFilter filters blanks and quotes/URL-escapes PostgREST delimiters
                Assert(KuliaClient.BuildInFilter(new[] { "", "  ", "abc-1", "a,b)c" }) == "in.(abc-1,%22a%2Cb%29c%22)",
                    "Unexpected KuliaClient.BuildInFilter output: " + KuliaClient.BuildInFilter(new[] { "", "  ", "abc-1", "a,b)c" }));
                Assert(KuliaClient.BuildInFilter(new[] { " ", "" }) == "in.()", "Empty IDs must produce in.()");

                // CitySuggest.Dispose() unhooks IMessageFilter even if disposed while visible
                var filterField = typeof(CitySuggest).GetField("filtering", BindingFlags.NonPublic | BindingFlags.Instance);
                Assert(filterField != null, "CitySuggest.filtering field should exist");
                using (var host = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(200, 160), ClientSize = new Size(320, 240), ShowInTaskbar = false, Opacity = 0 })
                using (var box = new TextBox { Location = new Point(16, 16), Size = new Size(160, 24) })
                {
                    var suggest = new CitySuggest(1f);
                    host.Controls.Add(box);
                    host.Controls.Add(suggest);
                    host.Show();
                    try
                    {
                        suggest.Bind(new[] { "Jakarta" });
                        suggest.ShowUnder(box, null);
                        Assert((bool)filterField.GetValue(suggest), "CitySuggest should hook message filter when visible");
                        suggest.Dispose();
                        Assert(!(bool)filterField.GetValue(suggest), "CitySuggest.Dispose must unhook message filter");
                    }
                    finally
                    {
                        if (!suggest.IsDisposed) suggest.Dispose();
                        host.Close();
                    }
                }
            }

            static void CheckStaticGuards()
            {
                string root = Environment.GetEnvironmentVariable("DESKMATE_ROOT");
                if (string.IsNullOrEmpty(root)) return;

                // DPI-safe blitting: no DrawImageUnscaled left in PrefsHub or SettingsArt
                Assert(!File.ReadAllText(Path.Combine(root, "src", "Prefs", "PrefsHub.cs")).Contains("DrawImageUnscaled"),
                    "PrefsHub.cs must use SkiaKit.BlitUnscaled instead of DrawImageUnscaled");
                Assert(!File.ReadAllText(Path.Combine(root, "src", "Prefs", "SettingsArt.cs")).Contains("DrawImageUnscaled"),
                    "SettingsArt.cs must use SkiaKit.BlitUnscaled instead of DrawImageUnscaled");

                // Memory.cs: non-blocking GC without WaitForPendingFinalizers
                string memSrc = File.ReadAllText(Path.Combine(root, "src", "App", "Memory.cs"));
                Assert(!memSrc.Contains("WaitForPendingFinalizers"), "Memory.cs must not block on WaitForPendingFinalizers");
                Assert(memSrc.Contains("GCCollectionMode.Optimized"), "Memory.cs must use GCCollectionMode.Optimized");

                // SourcesIsland.cs: no duplicate 180000ms periodic timer creation
                string srcIsl = File.ReadAllText(Path.Combine(root, "src", "Sources", "SourcesIsland.cs"));
                Assert(!srcIsl.Contains("180000, 180000"), "SourcesIsland.cs must not create duplicate 180000ms timer");

                // ConverterTools.cs: no static deskmate-lo-profile directory
                string convTools = File.ReadAllText(Path.Combine(root, "src", "Convert", "ConverterTools.cs"));
                Assert(!convTools.Contains("deskmate-lo-profile"), "ConverterTools.cs must use unique per-job LibreOffice profiles");

                // IslandMotion.cs: dead branch removed
                string motionSrc = File.ReadAllText(Path.Combine(root, "src", "Island", "IslandMotion.cs"));
                Assert(!motionSrc.Contains("if (GlassOn && current != View.Prompter) { }"), "Dead GlassOn branch should be removed");

                // ConverterCompress WordSave tracks COM HWND->PID, never guessing arbitrary WINWORD PIDs
                string convComp = File.ReadAllText(Path.Combine(root, "src", "Convert", "ConverterCompress.cs"));
                Assert(convComp.Contains("GetWindowThreadProcessId") && !convComp.Contains("if (mine == null && !before.Contains(p.Id))"),
                    "ConverterCompress.WordSave must track exact COM HWND->PID instead of guessing WINWORD PIDs");

                // Tokenized colors in Clips, PetNameTag, and RedactWindow
                Assert(!File.ReadAllText(Path.Combine(root, "src", "System", "Clips.cs")).Contains("Color.FromArgb(212, 184, 143)"),
                    "Clips.cs should derive pin color from theme tokens");
                Assert(!File.ReadAllText(Path.Combine(root, "src", "Pet", "PetNameTag.cs")).Contains("Color.FromArgb(205, 22, 22, 26)"),
                    "PetNameTag.cs should derive pill colors from theme tokens");

                // CI workflow includes develop
                string yml = File.ReadAllText(Path.Combine(root, ".github", "workflows", "build.yml"));
                Assert(yml.Contains("develop"), "CI build.yml must trigger on develop branch");

                // README.md & TEST_INFRA.md contain 0 em dashes (U+2014)
                Assert(!File.ReadAllText(Path.Combine(root, "README.md")).Contains("\u2014"), "README.md must contain 0 em dashes");
                Assert(!File.ReadAllText(Path.Combine(root, "TEST_INFRA.md")).Contains("\u2014"), "TEST_INFRA.md must contain 0 em dashes");
            }

            static void CheckSettingsArtCache()
            {
                var type = typeof(SettingsArt).GetNestedType("ScaledCache", BindingFlags.NonPublic);
                Assert(type != null, "Settings artwork needs a bounded bitmap cache");
                object cache = Activator.CreateInstance(type, new object[] { 800L });
                var keep = type.GetMethod("Keep");
                var find = type.GetMethod("Find");
                var bytes = type.GetProperty("Bytes");
                using (var a = new Bitmap(10, 10))
                using (var b = new Bitmap(10, 10))
                using (var c = new Bitmap(10, 10))
                using (var costly = new Bitmap(20, 20))
                {
                    Assert((bool)keep.Invoke(cache, new object[] { 1L, a }), "First tile is retained");
                    Assert((bool)keep.Invoke(cache, new object[] { 2L, b }), "Second tile is retained");
                    Assert(ReferenceEquals(a, find.Invoke(cache, new object[] { 1L })), "Cache hits reuse the exact bitmap");
                    Assert((bool)keep.Invoke(cache, new object[] { 3L, c }), "A new tile can replace a cold tile");
                    Assert(find.Invoke(cache, new object[] { 2L }) == null && ReferenceEquals(a, find.Invoke(cache, new object[] { 1L })),
                        "The least recently used bitmap must be evicted first");
                    bool disposed = false;
                    try { _ = b.Width; } catch (ArgumentException) { disposed = true; }
                    Assert(disposed, "Evicting a bitmap must release its native backing");
                    Assert(!(bool)keep.Invoke(cache, new object[] { 4L, costly }), "An oversized bitmap must not be retained");
                    Assert((long)bytes.GetValue(cache) == 800L, "Cache must remain within its byte budget");
                }
            }

            public static string Run()
            {
                CheckInkFontsAndMenus();
                CheckThreadLocalGlyphFormat();
                CheckSkiaSpareAndTrim();
                CheckSettingsArtCache();
                CheckOutlineTokenColors();
                CheckNotifWatcherDisposable();
                CheckStaticGuards();
                return "P2 perf & hygiene check passed: Ink.fonts/MenuLook, GlyphFormat TLS, SkiaKit spare/TrimScratch, CompWindowOutline tokens, NotifWatcher IDisposable, and static guards OK";
            }
        }
    }
}
