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

## Performance & lightweight rendering rules (strict)

9. **Never re-introduce heavy rendering systems**:
   - **No CPU screen readback or software blur**: Do not add live `StretchBlt` / `CopyFromScreen` backdrop capture, background software-frost threads (such as the removed `FrostLoop` / `DockFrost`), or per-pixel CPU blur/fade passes (`BoxBlur`, `LockBits` pixel loops on live surfaces).
   - **GPU-first glass with lightweight fallback**: Live glass (`Clear`, `Liquid`, `Frost`, `Calm`) must run exclusively on the GPU via `Windows.UI.Composition` (`src/Glass/CompGlass.cs`), including when `wall.sync` is active (apply wallpaper tint through `Ink.VeilTint`, never disable GPU glass). When `CompGlass` is unavailable, fall back directly to a lightweight tinted fill without CPU capture or blur.
   - **Bounded GPU blur budget**: Keep GPU backdrop blur radius capped at `<= 28 px` (`GlassRecipe.Blur` and `CompGlass.cs`) to protect iGPUs, battery life, and 4K/multi-monitor performance.
   - **Zero per-frame allocations in paint/animation loops**: Reuse cached/thread-local `SKSurface`, `Bitmap`, `SKPaint`, and `SKTypeface` buffers (e.g. `SkiaKit` scratch buffer). Never allocate `new Bitmap(...)` or `SKSurface.Create(...)` per frame.
   - **Idle means 0 FPS**: Never add polling timers or continuous repaint loops for visual effects; wake frame pacers only during active transitions or real events.
10. **Mandatory performance warning before implementing**: If any future user request, feature, or refactor risks introducing a heavy rendering path (CPU blur, live screen readback, GPU blur > 28 px, stacked live backdrop windows, per-frame bitmap/surface allocation, or continuous background polling), **explicitly warn the user first**, name the resource impact (CPU/GPU/RAM/battery), propose the optimal lightweight alternative, and wait for confirmation before writing it.

### Proven WinForms, SkiaSharp, scrolling, and first-open standards

11. **DPI-safe 1:1 blitting & fast paper patterns (never resample cached bitmaps)**:
    - Always blit pre-rendered/cached bitmaps and Skia scratch buffers via `SkiaKit.BlitUnscaled` / `SkiaKit.BlitSlice` (`InterpolationMode.NearestNeighbor`, `PixelOffsetMode.None`, `SmoothingMode.None`, explicit `GraphicsUnit.Pixel` rects). Do not call `g.DrawImageUnscaled` or raw `g.DrawImage` on a `Graphics` where `KitInk.Smooth(g)` enabled `PixelOffsetMode.HighQuality` (that forces a 0.5 px subpixel shift, slow software bilinear resampling, and DPI scaling mismatch on 125%/150%/200% displays).
    - Draw opaque tiled paper patterns via `SkiaKit.DrawDeskPaperPattern(g, clip, s, originX, originY)` (which uses `CompositingMode.SourceCopy` + `NearestNeighbor`), passing container/scroll-aligned `(originX, originY)`. Skip redundant `g.FillRectangle(KitInk.Window)` underneath when `Ink.Tactile && Ink.PatternOn && !Ink.HighContrast`.
12. **Eliminate WinForms `PaintTransparentBackground` N×M cascades**:
    - Any control with `BackColor = Color.Transparent` whose `OnPaint` unconditionally fills/clears its entire client area (`KitControl`, `KitButton`, `KitSwitch`, `DeckCaption`, `PartBanner`, `SearchEmptyCard`, and any new custom control) must override `protected override void OnPaintBackground(PaintEventArgs e) { }`.
    - For child rows sitting on a rounded container card (`KitGroup` + `KitRow`), bake the container card once to a `Format32bppPArgb` cache and let the child's `OnPaintBackground` blit only its `e.ClipRectangle` slice through a direct parent helper (e.g., `KitGroup.PaintRowBackground`), falling back to `base.OnPaintBackground(e)` only when not parented in that container (preserving standalone `DrawToBitmap` tests).
13. **Cache static/heavy vector surfaces & preserve ClearType alpha**:
    - Cache expensive or static vector surfaces (hub cards, group cards, hero headers, theme/style/material preview pickers, static sheet chrome) in `Format32bppPArgb` bitmaps keyed by `(width, height, Ink.Tactile, Ink.Light, Ink.HighContrast, KitInk.Accent, Ink.Veil, Ink.TextScale, Ui, content)`. Always dispose caches in `Dispose(bool)` and clear on `OnSizeChanged`.
    - Never disable card caching in `Tactile` mode because of the dot-grid: bake onto a transparent `Format32bppPArgb` bitmap and call `KitInk.FixOpaqueAlpha(bmp, textRects)` once at bake time strictly on opaque interior text boxes so ClearType stays crisp while outer rounded corners and hard shadows remain cleanly transparent.
    - Keep `SkiaKit.RenderVector` bounds tight to the union bounding box of actually drawn primitives (as in `DrawRowChrome`), never clearing/blitting an entire wide row to paint a small icon well.
14. **Responsive, zero-lag scrolling & wheel routing**:
    - Apply precision touchpad deltas (`Math.Abs(delta) < 120`) and `Anim.Reduced` 1:1 immediately with zero artificial smoothing lag.
    - For discrete mouse wheel notches (`Math.Abs(delta) >= 120`), advance an immediate first fraction (~24-28%) on the input event itself for 0 ms latency, then settle with a snappy decay (`tau <= 0.045 s`) driven by `KitPulse`.
    - On scrollable windows with nested focusable controls (`PrefsWindow`), route `WM_MOUSEWHEEL` via a scoped `IMessageFilter` verified with `WindowFromPoint` + `GetAncestor(..., GA_ROOT) == Handle`, excluding popups (`CitySuggest`, `ListBox`, multiline `TextBoxBase`), and always register in `OnHandleCreated` and unregister in `OnHandleDestroyed`, `FormClosed`, and `Dispose(bool)`.
    - Wrap animated `AutoScrollPosition` updates with `SuspendLayout()` / `ResumeLayout(false)` to avoid per-frame layout passes across child controls.
15. **Smooth first-open & zero-stutter startup discipline**:
    - Pre-warm heavy one-time startup/first-open assets and JIT paths off-thread in `SheetWarm.Start()` (`src/Dock/DockWarm.cs`: `DockPacer.EnsureStarted()`, `SkiaKit.WarmTypefaces()`, thread-safe `SettingsArt.Warm()`, and pure side-effect-free `SheetWarm.Compile()`).
    - Pre-paint the first frame before fading in (`Opacity == 0` -> `Update()` -> VSync `KitPulse` reveal) so new windows, sheets, and popups appear cleanly on frame 1 without blank flashes or timer jitter.
    - Avoid O(N) scans or repeated `Lang.T(...)` lookups inside per-row UI builders; cache localized lookup tables keyed by `Lang.English` (e.g., `PrefsWindow.GlyphFor`).
16. **Verify performance & regressions empirically**:
    - For UI performance or smoothness tasks, measure before and after in Release `.NET 10` (keeping temporary benchmark scripts out of the repo), and always verify with `.\build.cmd`, `pwsh -NoProfile -STA -File ".\tests\run_feature_checks.ps1"`, and the affected tier tests before concluding.
