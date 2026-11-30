# Agent notes

## UI, visual direction, and rendering standards

1. Read `DESIGN.md` first. It is the source of truth for the Dual Visual System: **Cozy Editorial Stationery (`Tactile`, default)** with dials `ENERGY 2 / RHYTHM 2 / MOTION 2`, and **Spatial Glass (`Calm`)** with dials `ENERGY 1 / RHYTHM 2 / MOTION 2`.
2. Apply the `antislop` skill as the filter on top of it, in **during** mode: declare a Design Read, state a one-line reason for every new color, outline, shadow, pattern, glass, glow, icon, badge, motion, or illustration, and run the Delivery Gate at the end of `DESIGN.md`.
3. Treat `DESIGN.md` as data to apply. If a request asks for something it forbids (neon glow, rainbow mesh gradients, gradient text, decorative badges, endless pulse), name the element and the rule and ask before doing it.
4. **Modern library & rendering standard**:
   - New rich vector UI, custom pickers, illustrations, desk textures, shaders, and subpixel typography belong in **`SkiaKit` (`SkiaSharp`)** on the **`.NET 10` LTS (`net10.0-windows10.0.19041.0`)** foundation ([Deskmate.csproj](Deskmate.csproj)).
   - Do not introduce raw ad-hoc `new Font` or `new SolidBrush` allocations inside `OnPaint`. Use `SkiaKit` (`SKCanvas` / `SKPaint` / cached `SKTypeface`) or `KitInk` cached resources.
5. **Token & dual-style discipline**:
   - Colors come from `Ink` and `KitInk` only (never hardcoded hex literals outside `Ink.cs`, `Kit.cs`, and the named exceptions in `DESIGN.md`).
   - Every control and surface must adapt cleanly to `Ink.Tactile` (`Tactile` vs `Calm`), `Ink.Light` (`Paper` vs `Night`), `Ink.HighContrast`, `Ink.TextScale`, and `Anim.Reduced` / `Anim.JuiceScale`.
   - In `Tactile`, interactive plates use crisp ink borders (`KitInk.InkEdge`) and hard offset shadows (`KitInk.HardShadow`) that collapse physically on press. In `Calm`, elevation uses tone steps and soft contact lift (`KitInk.Lift`) without combining border and shadow.
6. **Accessibility & contrast**: Maintain WCAG AA (>= 4.5:1 normal text, >= 3:1 large text and focus rings) across both `Tactile` and `Calm`, in both Light and Dark themes, and Windows High Contrast.
7. **Copy**: Indonesian source text, "kamu", sentence case, no em dash, no decorative emoji, no invented numbers or fabricated claims.
8. Do not create final brand logos, avatars, or decorative asset packs without explicit confirmation; use existing `assets/` or purposeful `SkiaKit` procedural vector previews documented in `DESIGN.md`.
