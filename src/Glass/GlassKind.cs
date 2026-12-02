using System;
using System.Drawing;

namespace Deskmate
{
    // One material vocabulary shared by the island, dock, cards, and sheets.
    // Calm: the wallpaper's own hue, muted and a little deeper, under a thin
    // even rim. No sheen and no accent in the pane; colour lives in indicators.
    enum GlassKind { Clear, Liquid, Frost, Solid, Calm }

    // Every surface takes its tint, blur, and chrome from this single GPU-first
    // recipe. When CompGlass is unavailable, surfaces fall back to a lightweight
    // tinted fill without CPU screen capture or software blur.
    static class GlassRecipe
    {
        public static GlassKind FromName(string name, bool glass)
        {
            if (name == "clear") return GlassKind.Clear;
            if (name == "liquid") return GlassKind.Liquid;
            if (name == "frost") return GlassKind.Frost;
            if (name == "solid") return GlassKind.Solid;
            if (name == "calm") return GlassKind.Calm;
            return glass ? GlassKind.Liquid : GlassKind.Solid;
        }

        public static GlassKind FromFlags(bool liquid, bool clear)
        {
            return clear ? GlassKind.Clear : liquid ? GlassKind.Liquid : GlassKind.Frost;
        }

        public static bool IsGlass(GlassKind kind) { return kind != GlassKind.Solid; }

        // Denser frost, thinner liquid, and a very thin clear pane. The Dock bar
        // shares the island's compact recipe; the bar variant is no longer used by the Dock.
        public static int TintAlpha(GlassKind kind, bool light, bool panelOrSheet, bool bar)
        {
            if (kind == GlassKind.Solid) return 255;
            if (kind == GlassKind.Calm)
                return light ? (bar ? 196 : panelOrSheet ? 182 : 170)
                             : (bar ? 184 : panelOrSheet ? 166 : 150);
            if (kind == GlassKind.Clear)
                return light ? (bar ? 72 : panelOrSheet ? 64 : 46)
                             : (bar ? 96 : panelOrSheet ? 82 : 58);
            if (kind == GlassKind.Liquid)
                return light ? (bar ? 212 : panelOrSheet ? 184 : 168)
                             : (bar ? 212 : panelOrSheet ? 184 : 164);
            // Frost
            return light ? (bar ? 232 : panelOrSheet ? 224 : 218)
                         : (bar ? 236 : panelOrSheet ? 224 : 214);
        }

        public static Color Tint(GlassKind kind, Color veil, bool light, bool panelOrSheet, bool bar)
        {
            Color c = TintBase(kind, veil, light);
            return Color.FromArgb(TintAlpha(kind, light, panelOrSheet, bar), c.R, c.G, c.B);
        }

        // A tint colour without its alpha. Clear lets the backdrop set the hue;
        // Liquid pushes that hue away from grey; Frost pulls it into a neutral
        // smoked or milky pane.
        public static Color TintBase(GlassKind kind, Color veil, bool light)
        {
            if (kind == GlassKind.Clear) return veil;
            if (kind == GlassKind.Calm) return CalmTint(veil, light);
            if (kind == GlassKind.Liquid)
            {
                // Live GPU glass has no wallpaper hue, so the veil is the theme's
                // neutral base. A little accent keeps Liquid visibly coloured
                // without turning every material into the same smoked pane.
                Color vivid = Saturate(veil, 1.32f);
                Color mixed = Saturate(Ink.Mix(vivid, Ink.Base.Accent, light ? 0.22f : 0.24f), 1.10f);
                // A pale accent must still leave white text readable over a bright
                // window; deep Liquid takes a little black so the veil is not
                // washed out by its own saturation.
                return light ? mixed : Ink.Mix(mixed, Color.Black, 0.26f);
            }
            if (kind == GlassKind.Frost) return FrostTint(veil, light);
            return Ink.Base.Bg;
        }

        // The veil's hue, slightly muted; dark goes a step deeper so the pane
        // reads as the wallpaper in shade rather than a grey sheet over it.
        public static Color CalmTint(Color veil, bool light)
        {
            Color muted = Saturate(veil, 0.85f);
            return light ? Ink.Mix(muted, Color.White, 0.18f) : Ink.Mix(muted, Color.Black, 0.22f);
        }

        public static Color FrostTint(Color veil, bool light)
        {
            // Mid-neutral, not near-black: Frost should read as a smoky, milky
            // pane and stay clearly lighter than the deep Liquid surface.
            Color neutral = light ? Color.FromArgb(255, 226, 230, 236)
                                  : Color.FromArgb(255, 88, 94, 102);
            return Ink.Mix(Saturate(veil, 0.34f), neutral, light ? 0.66f : 0.62f);
        }

        public static float Blur(GlassKind kind, bool panelOrSheet, bool bar, float scale)
        {
            float px;
            if (kind == GlassKind.Clear) px = bar ? 28f : panelOrSheet ? 24f : 20f;
            else if (kind == GlassKind.Liquid) px = bar ? 18f : panelOrSheet ? 14f : 10f;
            else if (kind == GlassKind.Frost) px = bar ? 26f : panelOrSheet ? 22f : 18f;
            else if (kind == GlassKind.Calm) px = bar ? 24f : panelOrSheet ? 20f : 16f;
            else px = 0f;
            return Math.Min(28f, px * scale);
        }

        public static float Saturation(GlassKind kind)
        {
            if (kind == GlassKind.Clear) return 1.30f;
            if (kind == GlassKind.Liquid) return 1.62f;
            if (kind == GlassKind.Frost) return 0.58f;
            if (kind == GlassKind.Calm) return 0.85f;
            return 1f;
        }

        // Light veil painted by the WinForms layer over the GPU glass.
        public static float Overlay(GlassKind kind, bool panelOrSheet, bool bar)
        {
            if (kind == GlassKind.Clear) return panelOrSheet ? 0.025f : bar ? 0.020f : 0.012f;
            if (kind == GlassKind.Liquid) return panelOrSheet ? 0.055f : bar ? 0.050f : 0.028f;
            if (kind == GlassKind.Calm) return panelOrSheet ? 0.030f : bar ? 0.030f : 0.018f;
            return panelOrSheet ? 0.085f : bar ? 0.075f : 0.045f;
        }

        // Reading floor for the open Clear panel. The compact pill stays
        // see-through, but a page of text needs a guaranteed backdrop: sized so
        // body ink keeps roughly 4.5:1 even with a white (dark theme) or black
        // (light theme) window behind the glass.
        public static float PanelScrim(GlassKind kind, bool light, bool gpu)
        {
            if (kind != GlassKind.Clear) return 0f;
            return gpu ? (light ? 0.48f : 0.42f) : (light ? 0.60f : 0.56f);
        }

        public static int InnerLight(GlassKind kind, bool light)
        {
            if (kind == GlassKind.Clear) return light ? 58 : 26;
            if (kind == GlassKind.Liquid) return light ? 50 : 20;
            if (kind == GlassKind.Frost) return light ? 68 : 34;
            if (kind == GlassKind.Calm) return light ? 36 : 12;
            return 0;
        }

        public static int InnerLine(GlassKind kind, bool light)
        {
            if (kind == GlassKind.Clear) return light ? 12 : 28;
            if (kind == GlassKind.Liquid) return light ? 20 : 38;
            if (kind == GlassKind.Frost) return light ? 10 : 16;
            if (kind == GlassKind.Calm) return light ? 12 : 22;
            return 0;
        }

        public static int RimTop(GlassKind kind, bool light)
        {
            if (kind == GlassKind.Clear) return light ? 224 : 176;
            if (kind == GlassKind.Liquid) return light ? 206 : 132;
            if (kind == GlassKind.Frost) return light ? 150 : 64;
            // Calm: one even hairline, top barely brighter than the sides
            if (kind == GlassKind.Calm) return light ? 104 : 58;
            return 46;
        }

        public static int RimSide(GlassKind kind, bool light)
        {
            if (kind == GlassKind.Clear) return light ? 72 : 34;
            if (kind == GlassKind.Liquid) return light ? 60 : 24;
            if (kind == GlassKind.Frost) return light ? 38 : 14;
            if (kind == GlassKind.Calm) return light ? 80 : 42;
            return 10;
        }

        public static int RimLip(GlassKind kind, bool light)
        {
            if (kind == GlassKind.Clear) return light ? 140 : 68;
            if (kind == GlassKind.Liquid) return light ? 126 : 52;
            if (kind == GlassKind.Frost) return light ? 92 : 30;
            if (kind == GlassKind.Calm) return light ? 64 : 30;
            return 22;
        }

        // No-glass Dock bar rim (Solid material or dockbar.capture enabled);
        // the glass Dock bar uses the island's RimTop/RimSide/RimLip recipe.
        public static int DockRimTop(GlassKind kind, bool light)
        {
            if (kind == GlassKind.Clear) return light ? 168 : 122;
            if (kind == GlassKind.Liquid) return light ? 190 : 118;
            if (kind == GlassKind.Frost) return light ? 146 : 78;
            if (kind == GlassKind.Calm) return light ? 110 : 60;
            return 0;
        }

        public static int DockRimBottom(GlassKind kind, bool light)
        {
            if (kind == GlassKind.Clear) return light ? 44 : 36;
            if (kind == GlassKind.Liquid) return light ? 54 : 40;
            if (kind == GlassKind.Frost) return light ? 32 : 22;
            if (kind == GlassKind.Calm) return light ? 48 : 34;
            return 0;
        }

        public static int Sheen(GlassKind kind, bool light)
        {
            if (kind == GlassKind.Clear) return light ? 24 : 8;
            if (kind == GlassKind.Liquid) return light ? 78 : 28;
            if (kind == GlassKind.Frost) return light ? 42 : 14;
            return 0;
        }

        // Top wash for cards and sheets.
        public static int TopWash(GlassKind kind, bool light)
        {
            if (kind == GlassKind.Clear) return light ? 50 : 12;
            if (kind == GlassKind.Liquid) return light ? 82 : 28;
            if (kind == GlassKind.Frost) return light ? 62 : 18;
            if (kind == GlassKind.Calm) return light ? 22 : 6;
            return 0;
        }

        public static int Border(GlassKind kind, bool light)
        {
            if (kind == GlassKind.Clear) return light ? 62 : 32;
            if (kind == GlassKind.Liquid) return light ? 80 : 48;
            if (kind == GlassKind.Frost) return light ? 54 : 26;
            if (kind == GlassKind.Calm) return light ? 64 : 40;
            return light ? 30 : 20;
        }

        public static float Shelf(GlassKind kind)
        {
            if (kind == GlassKind.Clear) return 0.18f;
            if (kind == GlassKind.Liquid) return 0.30f;
            if (kind == GlassKind.Frost) return 0.42f;
            if (kind == GlassKind.Calm) return 0.22f;
            return 0.35f;
        }

        // Clear glass can sit over a bright window even in the dark theme. Its
        // text gets a contrasting shadow instead of a denser veil.
        public static bool NeedsShadow(GlassKind kind) { return kind == GlassKind.Clear; }

        public static Color Saturate(Color c, float amount)
        {
            float grey = 0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B;
            return Color.FromArgb(c.A,
                Clamp(grey + (c.R - grey) * amount),
                Clamp(grey + (c.G - grey) * amount),
                Clamp(grey + (c.B - grey) * amount));
        }

        static int Clamp(float v)
        {
            return v < 0f ? 0 : v > 255f ? 255 : (int)(v + 0.5f);
        }
    }
}
