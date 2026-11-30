using System;
using System.Collections.Generic;
using System.Reflection;

namespace Deskmate
{
    // Compact mode and manual dock height: presets stay backward-compatible, custom heights clamp safely,
    // and every height in [32, 76] produces valid nested geometry and compact widget thresholds.
    public static class DockCompactCheck
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static void AssertNear(float actual, float expected, string label)
        {
            if (Math.Abs(actual - expected) > 0.01f)
                throw new Exception(label + ": expected " + expected + ", got " + actual);
        }

        public static string Run()
        {
            var dock = typeof(Island).GetNestedType("DockWindow", BindingFlags.NonPublic);
            Assert(dock != null, "DockWindow type should exist");

            Func<string, object[], object> call = (name, args) =>
            {
                var m = dock.GetMethod(name, Any);
                Assert(m != null, "DockWindow." + name + " should exist");
                return m.Invoke(null, args);
            };

            // Presets and backward compatibility
            Assert((int)call("PresetBarHeight", new object[] { "compact" }) == 36, "compact preset is 36 px");
            Assert((int)call("PresetBarHeight", new object[] { "s" }) == 50, "s preset stays 50 px");
            Assert((int)call("PresetBarHeight", new object[] { "m" }) == 58, "m preset stays 58 px");
            Assert((int)call("PresetBarHeight", new object[] { "l" }) == 66, "l preset stays 66 px");
            Assert((int)call("PresetBarHeight", new object[] { "" }) == 58, "default preset is 58 px");

            // Custom height overrides preset and clamps to [32, 76]
            Assert((int)call("ResolveBarHeight", new object[] { "compact", 0 }) == 36, "preset used when custom height is 0");
            Assert((int)call("ResolveBarHeight", new object[] { "m", 40 }) == 40, "custom height 40 overrides m");
            Assert((int)call("ResolveBarHeight", new object[] { "compact", 70 }) == 70, "custom height 70 overrides compact");
            Assert((int)call("ResolveBarHeight", new object[] { "m", 10 }) == 32, "too-small height clamps to 32");
            Assert((int)call("ResolveBarHeight", new object[] { "m", 120 }) == 76, "too-tall height clamps to 76");

            // Reverse preset lookup
            Assert((string)call("PresetForHeight", new object[] { 36 }) == "compact", "36 maps to compact");
            Assert((string)call("PresetForHeight", new object[] { 50 }) == "s", "50 maps to s");
            Assert((string)call("PresetForHeight", new object[] { 58 }) == "m", "58 maps to m");
            Assert((string)call("PresetForHeight", new object[] { 66 }) == "l", "66 maps to l");
            Assert((string)call("PresetForHeight", new object[] { 42 }) == "custom", "42 maps to custom");
            Assert((string)call("PresetForHeight", new object[] { 72 }) == "custom", "72 maps to custom");

            // Compact threshold
            Assert((bool)call("IsCompactHeight", new object[] { 32f }), "32 is compact");
            Assert((bool)call("IsCompactHeight", new object[] { 36f }), "36 is compact");
            Assert((bool)call("IsCompactHeight", new object[] { 46f }), "46 is compact");
            Assert(!(bool)call("IsCompactHeight", new object[] { 48f }), "48 uses standard two-line layout");
            Assert(!(bool)call("IsCompactHeight", new object[] { 50f }), "50 uses standard two-line layout");

            // Exact legacy metrics preserved for s/m/l
            foreach (var pair in new[] { Tuple.Create(50f, 34f), Tuple.Create(58f, 42f), Tuple.Create(66f, 50f) })
            {
                float h = pair.Item1, icon = pair.Item2;
                AssertNear((float)call("PadTopFor", new object[] { h }), 7f, "PadTop@" + h);
                AssertNear((float)call("PadBottomFor", new object[] { h }), 9f, "PadBottom@" + h);
                AssertNear((float)call("IconRestFor", new object[] { h }), icon, "IconRest@" + h);
                AssertNear((float)call("GlyphKFor", new object[] { h }), 0.62f, "GlyphK@" + h);
                AssertNear((float)call("WidgetInFor", new object[] { h }), 6f, "WidgetIn@" + h);
                AssertNear((float)call("GapXFor", new object[] { h }), 8f, "GapX@" + h);
                AssertNear((float)call("SegGapFor", new object[] { h }), 21f, "SegGap@" + h);
                AssertNear((float)call("EdgeFor", new object[] { h, false }), 6f, "Edge@" + h);
                AssertNear((float)call("EdgeFor", new object[] { h, true }), 0f, "FullEdge@" + h);
            }

            // Geometry invariants across the full manual height range [32, 76]
            for (int h = 32; h <= 76; h += 2)
            {
                float fh = h;
                float pt = (float)call("PadTopFor", new object[] { fh });
                float pb = (float)call("PadBottomFor", new object[] { fh });
                float icon = (float)call("IconRestFor", new object[] { fh });
                float gk = (float)call("GlyphKFor", new object[] { fh });
                float wi = (float)call("WidgetInFor", new object[] { fh });
                float sepIn = (float)call("SepInFor", new object[] { fh });
                float edge = (float)call("EdgeFor", new object[] { fh, false });

                AssertNear(pt + pb + icon, fh, "Vertical sum@" + h);
                Assert(icon >= 24f, "IconRest >= 24 at " + h + ", got " + icon);
                Assert(icon * gk >= 16f, "Glyph px >= 16 at " + h + ", got " + (icon * gk));
                Assert(wi >= 3f && fh - wi * 2 >= 24f, "Widget height >= 24 at " + h);
                Assert(sepIn > 0 && fh - sepIn * 2 >= 12f, "Separator height >= 12 at " + h);
                Assert(edge >= 4f && edge <= 6f, "Floating edge in [4, 6] at " + h);
                AssertNear((float)call("EdgeFor", new object[] { fh, true }), 0f, "Full edge 0 at " + h);
            }

            // Portable settings include dockbar.height
            var portable = typeof(Island).GetField("Portable", Any).GetValue(null) as HashSet<string>;
            Assert(portable != null && portable.Contains("dockbar.height"), "dockbar.height must be in Portable settings");

            // Translations load cleanly
            bool prevLang = Lang.English;
            try
            {
                Lang.English = true;
                Assert(Lang.T("Ringkas") == "Compact", "Ringkas translates to Compact");
                Assert(Lang.T("Tinggi dock") == "Dock height", "Tinggi dock translates to Dock height");
                Assert(Lang.T("Mode ringkas") == "Compact mode", "Mode ringkas translates to Compact mode");
            }
            finally
            {
                Lang.English = prevLang;
            }

            return "dock compact passed: presets, custom height clamp [32..76], compact threshold <48, geometry invariants, portability, translations";
        }
    }
}
