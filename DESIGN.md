# Deskmate design system

Deskmate sits on your desktop all day as a companion you actually enjoy looking at. It ships a **Dual Visual System** powered by a unified token and rendering engine:

1. **Tactile (Cozy Editorial Stationery, default)**: Warm stationery paper and cocoa-plum night surfaces, crisp ink outlines (`KitInk.InkEdge`), hard offset desk-plate shadows (`KitInk.HardShadow`) that depress physically on press, calibrated pastel stationery accents, optional subtle dot-grid desk texture, and handcrafted vector previews rendered with **SkiaSharp** (`SkiaKit`).
2. **Calm (Spatial Glass & Tinted Neutrals)**: Quiet squircle surfaces, tinted neutrals (`#1C1A22` night, `#F5F2EC` paper), `GlassRecipe` backdrop blur (`Clear`, `Liquid`, `Frost`, `Calm`, `Solid`), and tone-step depth without borders.

Both styles share one token pipeline (`src/Kit/Ink.cs`, `src/Kit/Kit.cs`), one vector rendering layer (`src/Kit/SkiaKit.cs`), one accessibility contract (WCAG AA, keyboard focus rings, High Contrast, Windows Text Size scaling), and one theme-pack override system (`theme.ini`, see `docs/paket-tema.md`).

## Architecture & library standard

- **Target runtime & rendering**: `.NET 10` LTS (`net10.0-windows10.0.19041.0`, `Deskmate.csproj`) + **SkiaSharp** (`SkiaKit`) for GPU-quality anti-aliased squircles, vector illustrations, gradients, drop shadows, dot-grid shaders, and subpixel typography, paired with `Windows.UI.Composition` (`CompGlass.cs`) for live OS backdrop blur on floating surfaces (Island, Dock).
- **Single modern pipeline**: All surfaces compile against `.NET 10` LTS (`build.cmd` / `Deskmate.csproj`) with `SkiaKit` (`src/Kit/SkiaKit.cs`) active unconditionally across tests and releases.

## Feel & dials

| Visual Style | ENERGY | RHYTHM | MOTION | Identity motif |
|---|---|---|---|---|
| **Tactile** (default) | 2 | 2 | 2 | **The desk-plate press**: a crisp ink-outlined squircle over a hard offset shadow that physically sinks into its shadow when pressed and springs cleanly back to rest. |
| **Calm** | 1 | 2 | 2 | **The settle**: a quiet tinted squircle that glides with ease-out or soft spring and lands pixel-exact at rest. |

### Principles

1. **Juice answers a trigger.** Every motion is caused by a user action or real event (button press, toggle, task done, track change, file drop). Nothing idles, loops, or pulses.
2. **One focal point per screen.** The hero preview or active control leads; supporting rows stay quiet and readable.
3. **One accent at a time.** The active accent marks the selected choice and primary action. Category tiles and stationery card tints carry organization, never competing neon.
4. **Style-aware elevation.**
   - In **Tactile**: surfaces declare hierarchy through crisp plum-ink borders (`1.5 px`) and hard offset shadows (`0 px` blur, `2 px` Y / `1.5 px` X) on interactive/lifted plates (buttons, hub cards, style/theme/material cards, slider thumbs, switch knobs).
   - In **Calm**: depth comes from tone steps (`Window` -> `Group` -> `Raised`), with soft contact lift (`KitInk.Lift`) reserved for thumbs, knobs, and floating glass. Never combine a border and soft shadow in `Calm`.
5. **Things feel handled.** In `Tactile`, a pressed plate shifts toward its offset shadow and collapses the shadow gap. In `Calm`, a pressed control sinks `0.75 px`. Switches stretch in transit and settle round.
6. **Whitespace is structure.** Rows stay compact (`8` to `12 px` internal padding), sections breathe (`20` to `28 px` apart), and hero cards hold the primary illustration.
7. **Real data and honest states.** Every UI surface supports empty, loading, error, disabled, hover, pressed, and keyboard-focused states.

### Juice vocabulary & timing

`Anim.JuiceScale` multiplies strength (`Tenang 0`, `Seimbang 1`, `Meriah 1.6`); every effect skips at `0` and snaps under `Anim.Reduced`.

| Moment | Feel | Budget | Where |
|---|---|---|---|
| Press | Tactile: plate sinks into hard shadow (`+1.5 px`); Calm: sinks `0.75 px` or subtle squash | instant while down | every button, card, thumb |
| Settle | knob or thumb glides with spring physics (`Springs.Tune`) and lands exact | switch 150 ms, segment 180 ms, tab pill 180 ms | Kit controls, island pager |
| Arrival | ease-out quad / quart fade or pop from 0.94 with single sheen pass | under 500 ms | dock sheets, toasts, hub cards |
| Reward | stroke draw, strike sweep, dissolve, max 8 `Ink.FxConfetti` dots | under 700 ms | task tick, focus ring, level up |
| Roll | changed digits roll out/in | 250 ms | counts, battery, quota |
| Handoff | old rises out, new rises in inside same shell | 220 ms | toast replace, cover crossfade 350 ms |

### Never (slop for this app)

- Neon glow, rainbow mesh or aurora gradients, gradient text, blurred ambient orbs (the only glow allowed is the existing event-bound celebration light in `ComboFx` and `EdgeLight`).
- Capsule-only everything: pills belong only to switches, status chips, and progress tracks; cards and buttons are nested squircles.
- Decorative emoji in UI strings or docs. Use Deskmate's icons and `SkiaKit` vector motifs.
- Em dash (`—`) in any UI string or app doc (use comma, period, colon, or parentheses).
- Fake stats, fake streaks, or non-functional placeholder buttons.

## Palette

### Tactile (Cozy Editorial Stationery)

Inspired by tactile paper planners and cozy desk companions: soft lilac-cream desk paper in Light and deep plum-cocoa in Dark, anchored by high-contrast plum ink (`#211B30`) and warm ivory (`#F6F2EC`).

| Token | Tactile Night (Dark) | Tactile Paper (Light) | Notes |
|---|---|---|---|
| `Window` (`Bg`) | `#1B1724` | `#EFEAF6` | cozy plum-cocoa / soft lavender stationery desk |
| `Side` | `#15121D` | `#E5DDF0` | top bar / navigation rail |
| `Group` | `#262133` | `#FFFDF8` | warm plum card / ivory stationery sheet |
| `Line` | `#362F48` | `#DED5EB` | resting secondary control fill, hairlines |
| `Hover` | `#2F2940` | `#F6F0FF` | hover tint |
| `Raised` | `#433B59` | `#FFFFFF` | selected segmented thumb |
| `InkEdge` | `#52486E` | `#211B30` | crisp `1.5 px` ink outline on plates and cards |
| `HardShadow` | `#0E0B14` | `#211B30` | hard offset shadow (`0 px` blur) under interactive plates |
| `Text` | `#F6F2EC` | `#211B30` | warm ivory / deep plum ink (contrast > 11:1) |
| `Sub` | `#C7C0D6` | `#544B6E` | secondary reading ink (>= 6.5:1) |
| `Faint` | `#ABA3BE` | `#62587D` | tertiary ink (>= 4.5:1) |
| `Positive` | `#74D4A6` | `#236E4B` | sage mint |
| `Negative` | `#F0948C` | `#A83A32` | tomato coral |
| `Warning` | `#EBC76E` | `#7A5B12` | butter amber |
| `Accent` (Ungu) | `#A994EC` | `#644BB8` | default stationery lavender |

### Calm (Spatial Glass & Tinted Neutrals)

| Token | Calm Night (Dark) | Calm Paper (Light) | Notes |
|---|---|---|---|
| `Window` (`Bg`) | `#1C1A22` | `#F5F2EC` | violet charcoal / warm ivory paper |
| `Side` | `#1A1820` | `#ECE9E3` | navigation rail / top bar |
| `Group` | `#2B2930` | `#FDFDFC` | cards of rows |
| `Line` | `#36333A` | `#DCD9D4` | resting control fill, hairlines, tracks |
| `Hover` | `#2F2D34` | `#E6E3DD` | row hover |
| `Raised` | `#4B494E` | `#FFFFFF` | segmented thumb |
| `Text` | `#F5F2EC` | `#211C2A` | ivory / plum ink |
| `Positive` | `#80D0A8` | `#2B7552` | mint / deep mint |
| `Negative` | `#F0A090` | `#AE4639` | soft coral / brick coral |
| `Warning` | `#E5C070` | `#7F5F14` | amber / deep amber |
| `Accent` (Ungu) | `#AE9DEB` | `#6650B8` | dusty lavender |

### Accent presets (`Ink.DarkAccents` / `Ink.LightAccents`)

Each slot keeps the same name in both themes and styles, and swaps automatically between Light and Dark twins. Every Light preset meets >= 3.5:1 against canvas, and `OnAccent` is enforced to >= 4.5:1.

| Name | Night | Paper |
|---|---|---|
| Biru | `#8FB1E6` | `#3B66AD` |
| **Ungu** (default) | `#AE9DEB` | `#6650B8` |
| Merah muda | `#E59CBC` | `#A3456E` |
| Merah | `#EC9488` | `#AE4639` |
| Oranye | `#E8A877` | `#975323` |
| Kuning | `#E2C67A` | `#78601A` |
| Hijau | `#7ECDA5` | `#2C7552` |
| Grafit | text ink | text ink |

### Desk texture (`look.pattern`)

In `Tactile`, the canvas optionally draws a subtle `16 px` dot-grid (`alpha 20` on Light, `alpha 18` on Night) using `SkiaKit` / `KitInk`, giving the visual character of a real dot-grid stationery notebook without distracting from text. It is disabled automatically in `Calm`, `HighContrast`, or when `look.pattern` is off.

## Shape & spacing

- Corners are squircles (`Ink.AddRound` / `SkiaKit.SquirclePath`, smoothing `0.6`). Radii nest: inner radius equals outer radius minus inset.
- Core tokens (immutable contract):
  - `RadiusShell`: `32` (island shell)
  - `RadiusModule`: `20` (island modules, dock sheets)
  - `RadiusCard`: `16` (cards outside Settings)
  - `RadiusList`: `14` (Settings groups `KitGroup`, page hero cards)
  - `RadiusControl`: `12` (buttons, check rows, segmented track, pickers; capped at `0.35 * height`)
  - `Sp4 .. Sp32`: `4, 8, 12, 16, 20, 24, 32`
- Pills (`h / 2`) are strictly for switches, status chips, and progress tracks.

## Type

Bundled **Inter** static TTFs (`Regular`, `Medium`, `SemiBold`, `Bold`, `Italic`, `BoldItalic`), loaded via `PrivateFontCollection` / `AddFontMemResourceEx` and cached as `SKTypeface` in `SkiaKit`:

| Role | Face | px |
|---|---|---|
| `Hero` | Inter SemiBold | 40 |
| `Title1` | Inter SemiBold | 22 |
| `Title2` | Inter SemiBold | 17 |
| `Headline` | Inter SemiBold | 14.5 |
| `Body` | Inter Regular | 13.5 |
| `Callout` | Inter Regular | 12.5 |
| `Caption` | Inter Medium | 11 |

All text respects Windows `TextScale` (`100` to `225 %`) and `HighContrast`.

## Copy

Indonesian is the source text (`Lang.T` keys); English lives in `Lang*.cs`. Use "kamu", sentence case, no em dash, no decorative emoji, and clear next-step guidance on empty/error states.

## Decision log & antislop filter

`DESIGN.md` sets the direction; `antislop` checks intentionality, liveliness, and craft.

| Decision | Reason |
|---|---|
| Dual Visual System (`Tactile` + `Calm`) | Gives users expressive Cozy Stationery craft as the default while preserving quiet Spatial Glass for focus. |
| Plum ink `#211B30` + Lavender paper `#EFEAF6` | Unifies the cozy stationery aesthetic with Deskmate's plum/ivory/mint brand heritage at > 11:1 contrast. |
| Hard offset desk shadow + press collapse (`Tactile`) | Creates tactile physical feedback without blurry AI glow or floating-everything shadows. |
| Subtle 16 px dot-grid canvas (`look.pattern`) | Grounds the `Tactile` workspace like real stationery dot paper at ultra-low contrast (`<= 20 alpha`). |
| `SkiaKit` (`SkiaSharp`) vector & shader engine | Replaces flat GDI+ primitives with crisp anti-aliased squircles, shaders, subpixel type, and vector artwork on `.NET 10`. |
| Bundled Inter | Crisp legibility at 11 to 17 px across both SkiaSharp and ClearType surfaces. |

### Delivery gate

- [ ] Design Read declared and dials (`Tactile` 2/2/2 or `Calm` 1/2/2) honored.
- [ ] Reason written for any new color, outline, shadow, pattern, glass, glow, icon, badge, motion, or illustration.
- [ ] Colors come from `Ink` / `KitInk` tokens (no ad-hoc literals outside named exceptions).
- [ ] Every control works, is keyboard navigable (`Tab`, arrows, `Enter`/`Space`, `Esc`), and has hover, pressed, disabled, and focus-ring states.
- [ ] Contrast meets WCAG AA (>= 4.5:1 normal, >= 3:1 large/UI) in both `Tactile` and `Calm`, Light and Dark, and High Contrast.
- [ ] Motion respects `Anim.JuiceScale`, `Anim.Reduced`, and High Contrast.
- [ ] No em dash, no decorative emoji, no fabricated stats or claims.
- [ ] Built and verified (smoke/token/render checks) in both themes and both visual styles before delivery.
