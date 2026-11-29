# Deskmate design system

Deskmate sits on your desktop all day. It should feel quiet: soft squircle shapes, tinted neutrals, and one calm accent. Nothing glows, nothing is neon, and no surface is a flat Windows gray. The brand comes from the icon: deep plum, ivory, and mint. The UI turns these into a violet-charcoal night, ivory paper, a dusty lavender accent, and mint for positive states.

Mode: **Operate**. Scanability and native expectations come before expression. The brand shows in small details: the tint of the canvas, the accent, the icon tiles in settings rows, and soft depth on thumbs and knobs.

Source of truth: `src/Ink.cs` (`Tone`, accent presets, radii, type), `src/Kit.cs` (`KitInk` window surfaces and shared drawing helpers). Theme packs (`theme.ini`, see `docs/paket-tema.md`) override the same keys; nothing here renames or removes a pack key.

## Palette

### Canvas and ink (`Tone`)

| Token | Night (dark) | Paper (light) | Notes |
|---|---|---|---|
| `Bg` | `#1C1A22` | `#F5F2EC` | violet charcoal / warm ivory paper; also the glass veil |
| `Text` | `#F5F2EC` | `#211C2A` | ivory / plum ink. On dark glass, `OnGlass()` lifts it 60 % toward white |
| `Sub` | `Text` @ 158 α | `Text` @ 170 α | `OnGlass()` raises α to ≥ 240 |
| `Faint` | `Text` @ 148 α | `Text` @ 158 α | still ≥ 4.5:1, safe for 11 px text |
| `Fill` / `FillHover` / `Line` | ivory @ 18 / 28 / 23 α | plum @ 14 / 24 / 24 α | tinted, not gray |
| `Positive` | `#80D0A8` mint | `#2B7552` deep mint | |
| `Negative` | `#F0A090` soft coral | `#AE4639` brick coral | |
| `Warning` | `#E5C070` amber | `#7F5F14` deep amber | 9.92 / 5.30 on canvas; pack key `warning` |
| `Accent` | `#AE9DEB` | `#6650B8` | default brand violet; Grafit = `Text` |
| `OnAccent` | `#17141D` | `#FBF9F5` | whichever of night/ivory wins on WCAG, pushed to ≥ 4.5:1 |

### Window surfaces (`KitInk`, opaque)

| Surface | Night | Paper | Use |
|---|---|---|---|
| `Window` | `#1C1A22` | `#F5F2EC` | canvas |
| `Side` | `#1A1820` | `#ECE9E3` | navigation rail |
| `Group` | `#2B2930` | `#FDFDFC` | cards of rows |
| `Line` | `#36333A` | `#DCD9D4` | resting control fill, hairlines, tracks |
| `Hover` | `#2F2D34` | `#E6E3DD` | row hover |
| `Raised` | `#4B494E` | `#FFFFFF` | segmented thumb |
| `Disabled` | `#5D5A5E` | `#B5B1B1` | disabled knobs, fills |
| `Knob` | `Text` | `#FFFFFF` | slider thumb |
| `Focus` | accent, or `Text` when the accent is under 3:1 on `Window` | | keyboard ring |
| `Tint(k)` | `Bg` mixed toward `Text` by k | | control states: rest `Line`, hover 0.17, pressed 0.22 |

### Accent presets (`Ink.DarkAccents` / `Ink.LightAccents`)

Each slot keeps the same name in both themes, and `Ink.Apply` swaps it to its twin. Saved settings from older versions with the saturated presets move to the matching calm slot once at startup (`Ink.UpgradeAccent`). New installs with no saved `accent` use `Ink.DefaultAccent` (Ungu). A saved choice, Grafit included, always wins. While `accent` is unset or Grafit, wallpaper sync can still take the accent from the wallpaper, but only as a dusty tone (saturation 0.28–0.5).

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

### Labels (`Ink.Labels`, `Ink.Label(key)`)

Categorical colors for tags the user picks, such as note labels. Rows are `{ key, name, night, paper }`. The key is what gets stored; the name is a `Lang` key. `Ink.Label(key)` returns the twin for the current theme, and `Color.Empty` for `""` or an unknown key. They come from the same dusty family as the accents, and every twin is ≥ 4.98:1 on `Window` and `Group`.

| Key | Name | Night | Paper |
|---|---|---|---|
| amber | Amber | `#E6BF6E` | `#86621A` |
| emerald | Zamrud | `#7ECDA5` | `#2C7552` |
| sky | Biru | `#8CC4E0` | `#2D6C8C` |
| violet | Ungu | `#AE9DEB` | `#6650B8` |
| rose | Mawar | `#E59CBC` | `#A3456E` |
| coral | Merah | `#EC9488` | `#AE4639` |
| slate | Grafit | `#ABA8BC` | `#5B5770` |

### Markers (`Ink.Markers`)

Strokes drawn **onto user images** (Redact). These are deliberately not the calm pastels: a pastel stroke disappears on a white document, and a deep twin disappears in a dark app. Markers are theme-independent, vivid but not neon. Rows are `{ name, hex }`: Merah `#E5484D`, Kuning `#F5C451`, Hijau `#3FB27F`, Biru `#3E7BDB`, Oranye `#F0883E`, Ungu `#8C6CE0`, Putih `#FFFFFF`, Hitam `#17141D`. Contrast depends on the image underneath, so these colors make no WCAG claim. On black they range from 5.1:1 to 12.9:1; on white, Merah, Biru and Ungu reach about 3.9–4.2:1, Hijau and Oranye about 2.5–2.7:1, and Kuning only 1.6:1, so it suits highlighter use.

### Scrim and sheen (`Ink.Scrim(int alpha)`, `Ink.Sheen(int alpha)`)

These replace `FromArgb(a, 0, 0, 0)` and `FromArgb(a, 255, 255, 255)`. Scrim shades content with night black `#0B0A0E` on the dark theme and plum `#211C2A` on paper. Sheen lights content with ivory `#FBF9F5` on the dark theme and white on paper. Alpha is clamped to 0–255.

### Celebration effects (`Ink.Fx*`, `Ink.FxConfetti`)

Combo and edge-light effects stay joyful but sit beside the calm palette: no pure-saturation neon. `FxSky #6EC6EA`, `FxMint #6BD69C`, `FxGold #F4CD5C`, `FxApricot #F4A361`, `FxRose #F07A98`, `FxCoral #F0807F`, `FxLavender #B595EC`, `FxCream #FBF3DE`. Each is ≥ 6.5:1 on the night canvas. `FxConfetti` runs cool to warm: sky, mint, gold, apricot, rose, lavender, cream.

## Contrast (WCAG 2.x, computed from the built binary)

Measured with `Get-DeskmateContrast` against `Deskmate.ds.exe`. Floors: text and secondary ink ≥ 4.5, tertiary ink ≥ 4.5 (11 px+), accent on surface ≥ 3, ink on accent ≥ 4.5.

| Pair | Night | Paper |
|---|---|---|
| Text / Window | 15.40 | 14.87 |
| Sub / Window · Group · Line | 8.44 · 7.04 · 6.09 | 6.70 · 7.35 · 5.32 |
| Faint / Window · Group · Line | 7.29 · 6.08 · 5.26 | 5.67 · 6.23 · 4.50 |
| Tone Sub / Bg · Faint / Bg (alpha over canvas) | 6.61 · 5.94 | 5.24 · 4.52 |
| Accent (Ungu) / Window · Group | 7.23 · 6.03 | 5.52 · 6.06 |
| OnAccent / Accent (Ungu) | 7.64 | 5.87 |
| Positive / Bg · Negative / Bg | 9.43 · 8.31 | 4.99 · 5.03 |
| Weakest preset: accent / Window | Ungu 7.23 | Hijau 4.98 |
| Weakest preset: OnAccent / accent | Ungu 7.64 | Hijau 5.29 |
| Glass: Sub over a white-backed veil, `OnGlass` | ≥ 4.60 | — |

## Shape

Corners are squircles (`Ink.AddRound`, smoothing 0.6). Radii nest: an inner radius equals the outer radius minus the inset.

| Token | px @1x | Use |
|---|---|---|
| `RadiusShell` | 32 | island shell |
| `RadiusModule` | 20 | island modules, dock sheets |
| dock bar | 0.36 × bar height (18 · 20.9 · 23.8 for s · m · l) | floating dock capsule (`DockWindow.Curve`). Plates nest in it: icon, tray, status and clock plates get curve − their edge inset (7 + 7 % of the icon); two-line widget plates sit 6 from the edge and get curve − 6. Each end plate is as far from the side as from the top. |
| `RadiusCard` | 16 | cards outside Settings (task board, notes) |
| `RadiusList` | 14 | Settings groups (`KitGroup`) and the page hero card; under the hero tile's nest limit of 11 + 14 inset |
| `RadiusControl` | 12 | buttons, check rows, segmented track, slider focus; capped at 0.35 × height, so 30 px Settings controls get 10 |
| category tile | 5 (20 px) · 11 (44 px) | sidebar tiles and the hero tile |
| inner thumb | 12 − 3 = 9 | segmented thumb; settings icon tiles |
| tick box | 5 | `KitCheck` box |
| pill | h / 2 | switches, chips, progress tracks only |

Pills are for switches, chips and tracks only. Buttons are soft squircles, not capsules, in Kit and on the island (`Pill` in `Parts.cs` uses the same 0.35 × h cap); the island's segmented options use the Kit look, a raised lifted thumb in a squircle track.

## Spacing and size

- Scale: `Ink.Sp4 … Sp32` (4, 8, 12, 16, 20, 24, 32). Groups are tight (8–12) and sections are well separated (24–32).
- Module grid: inset 12, gap 10, padding 16.
- Hit targets: buttons, segmented controls, popups, swatches, hotkey fields and dialog actions are **36 px** high outside Settings. Settings is denser: controls are **30 px** high and switches 38 × 22, still above the 24 px WCAG 2.2 minimum target.
- Settings rows: 44 px for one line, 54 px for title plus detail, with both lines centred as one block. Taller custom rows (theme, material, place, QR) top-align their text beside the glyph.
- Settings page rhythm: the content column is at most 720 px wide and centred. 20 to the hero card (72 high), then 24 to the content. A section heading sits 8 above its group; groups are 20 apart. A merged page starts each later part with a part title (Title2) 12 below the last group. A guidance note under a heading uses the body weight.
- All Kit geometry scales by `KitWindow.Ui` (per-monitor DPI).

## Type

Segoe UI Variable (with Segoe UI fallback), from `Ink`:

| Role | Face | px |
|---|---|---|
| Hero | Display Semibold | 40 |
| Hero / search results title (Settings) | Text Semibold | 15 / Display Semibold 20 |
| Title1 | Display Semibold | 22 |
| Title2 / part title | Text Semibold | 17 |
| Headline | Text Semibold | 14.5 |
| Body | Text | 13.5 |
| Settings row title | Text | 13 |
| Callout / control label | Text | 12.5 |
| Row detail | Text | 11.5 |
| Section heading (Settings) | Text Semibold | 13, `Text` |
| Caption | Small | 11 (smallest reading size; 9.5 only for the version suffix) |

The selected segment uses Text Semibold. Weight carries emphasis, never color or gradient text.

Nothing that carries reading text in Settings goes below 11 px (hints, status pills, version and key chips); only the version suffix on a row title may use 9.5.

### Windows text size

The Windows **Text size** setting (Accessibility; `HKCU\Software\Microsoft\Accessibility` `TextScaleFactor`, 100–225 %) multiplies reading fonts on top of per-monitor DPI. Settings rows and dialogs measure their fonts and permit wrapping, stacking or scrolling before they overlap; their icon glyphs stay DPI-sized. The Island applies text zoom once to its complete logical layout, keeping drawing and hit coordinates aligned. Its effective device scale is the smaller of DPI × text size and the monitor working area's fit on both axes, including room for shadows and edge placement. `Ink.TextScale` is read at startup and on `WM_SETTINGCHANGE`; changes bump `Ink.Epoch`, relayout Kit windows, and redraw the Island.

- Line boxes use `KitInk.LineH(font, min, s)` and controls `KitInk.ControlH` / `KitButton.PreferredControlHeight`; both return the 100 % design height at 100 %, so default layouts are unchanged.
- Reading text that can run long (notes, hints, empty-state help, row details) wraps with `KitInk.DrawWrap` / `WrapH`; ellipsis stays for single-line chrome (tabs, list rows) whose full text remains in the tooltip or accessible name. When a label and its control, or two buttons, no longer fit side by side they stack (dismiss first).
- Fonts come from the cached `Ink.*(px)` inside `Relayout`, never a font cached once at construction, so a live text-size change refreshes. `Ink.Body/Callout/Caption` already include the text size: never pass their `Size` to `UiFont`.
- Lists (tasks, notes, board) refill their rows when DPI or text size changes; the Work rail, notes column and board lanes widen with the text before labels ellipsize.
- In the Work task list at larger text sizes, due dates and list names move below the task's text if they would crowd the title.
- On compact Settings detail pages, keep the back control and search; omit the duplicate breadcrumb if it would truncate. Section headings and hero text wrap, the scene gives way when it crowds the text, and the page scrolls vertically to the last actions.
- Dock bar labels grow only as far as their plates can hold them. Floating Dock sheets and cards zoom their layout and hit targets together, limited by the space above the dock and the monitor width. Start shortens its scrolling viewport before reducing zoom for height, keeping its search, footer, and at least one app row in view.
- The full-width Dock bar sits flush on the monitor's bottom edge. A strip of up to 3 px that Windows leaves under the work area (an auto-hidden taskbar's reveal strip) is covered by the bar, never shown as a gap; a real taskbar's height is left alone, and the floating capsule keeps its 6 px margin.
- Always shown reserves the Dock's strip as an app bar, so maximized windows stop above it and nothing is covered; Auto and When covered release it and the bar overlays windows. The switch takes effect at once in both directions, and the claim is renewed if Windows drops it. A real fullscreen app hides the Dock in every mode while the strip stays reserved, so other windows are not resized when it comes and goes.

### High Contrast

In Windows High Contrast, `Tone` and `KitInk` come from Windows `SystemColors` (accent = `Highlight`), so every surface follows the user's contrast theme.

- `Faint` is `WindowText` there, because live tertiary text must stay readable. Labels drawn because a control is disabled use `KitInk.DisabledText`: `Faint` normally, `GrayText` in High Contrast, so a disabled row never reads as enabled. Keep `Faint` for tertiary text that is live.
- `Line` stays a separator, not a high-contrast control fill. Resting buttons use `ButtonFace` / `ControlText`, disabled buttons use `ButtonFace` / `GrayText`, and highlighted controls and selected segments use `Highlight` / `HighlightText`. Borders keep control and selection edges visible even when fills are the same as the surrounding surface.
- `Ink.Label` returns `Highlight` for every key and `Ink.On` returns `HighlightText` on it, so category tiles and tags use only system colours.
- Illustrated art is skipped: `SettingsArt.DrawTile` returns false (callers draw the flat glyph tile), `DrawScene` paints nothing and `SceneReserve` is 0, and `DockArt` reports no art so the Dock draws its glyphs.

## Settings (macOS System Settings pattern, Deskmate palette)

Color is for navigation only: every category owns a tile color, and rows inside a page stay monochrome. One exception, an on-state cue: a row whose control is a switch that is on tints its glyph well with the category color (`KitRow.DrawGlyph`); off, disabled or non-switch rows keep the neutral `Hover` well and `Text` glyph.

### Category tiles

Tiles reuse the paper twins of `Ink.Labels` in both themes (`Ink.Label(key, true)`), so no new literal exists. The glyph is `Ink.On(tile)`, which is ivory on every twin (≥ 4.9:1). The same color fills the 20 px breadcrumb tile and the 44 px hero tile of that page.

Every category page has an illustrated tile (`SettingsArt.DrawTile`, art in `assets/settings`): the same paper twin as a soft gradient squircle with one bold ivory motif and at most two calm accent spots. It replaces the flat glyph tile wherever a category appears (hub card, page hero, breadcrumb, prev/next footer). The flat glyph tile stays as the fallback, and part banners inside a page keep glyph tiles.

### Scenes

Hub hero and wide cards and every page hero carry a banner scene along their right edge (`SettingsArt.DrawScene`): the category tile enlarged and tilted, a small ghost tile low on its left, one faint ring and two small dots. The top-right corner stays clear for the status pill and palette dots. The art fades out across its left half, is clipped to the card, and is drawn under the border. Text stops `SettingsArt.SceneReserve` before the right edge, so it never sits on the art. On paper the scene is drawn at 92 % opacity.

### Dock icons

The Dock's own buttons (Start, Task view, Work, Suruh, Rak) use illustrated tiles in the same language (`DockArt`, art in `assets/dock`): Start is the brand plum with a launcher grid ending in the mint pill, Task view slate, Work amber, Suruh violet, Rak emerald. Motifs are two or three heavy shapes so they read at 24 px. They sit on the usual plate at the app-icon size (`GlyphK`), so hover, press and the running dot behave like apps. Rak keeps its file thumbnail while it holds files; the glyphs stay as the fallback when the atlas is missing.

### Hub

- Settings opens on a hub of category cards (`PrefsHub`) in four decks: Dasar & tampilan (Tampilan, Island heroes; Dock, Umum, Pintasan & Aksesibilitas), Harian (Notifikasi, Tugas, Cuaca & Pengingat, Musik & Berkas, Perangkat & HP), AI & agen (AI featured 2/3, Agen 1/3, Ingatan), Bermain & info (Gamifikasi, Deskmate). Deck labels are sentence case, never uppercased. Hero cards carry the category scene. Cards are `Group` with a hairline that takes the category tint on hover or focus; no left accent stripes.
- A card's note is one short line (about 40 characters, so it fits a 3-column card at 1040 px). Its pill shows live state only ("Mati", "Dikte aktif", "Gelap · Solid", "Indonesia · 24 jam", the city); a card with no single state has no pill, never a topic tag. At larger Windows text sizes the hub uses fewer columns when needed.
- There is no side rail. Search sits in the top bar; a page has a breadcrumb back to the hub and prev / next in its footer.

### Page

- A hero card (`Group`, `RadiusList`, 72 px) opens every page: the category scene, 44 px category tile, title (Text Semibold 15), a one-line note in `Sub`, and the live status pill. The surface is plain `Group`: no tint wash, accent border or accent bar.
- Section headings are Text Semibold 13 in `Text` with a trailing hairline rule and no accent pill; row titles are regular Text 13, so weight alone separates the two.
- Groups (`KitGroup`) are a tone step only, no outer border; hairlines between rows start where the text starts.
- Rows lead with a 14 px glyph in a 28 px well (radius 8) only when the title maps to a meaningful one (`GlyphFor`); there is no generic gear fallback. A glyphless row in a group with glyphs keeps the shared text column.
- At larger Windows text sizes, row line boxes and field heights use measured fonts. If the label and control cannot share a row, the control goes below the label.
- A row whose setting depends on a master switch (Dock, Sholat › Ingatkan sebelum) is disabled as a whole while the switch is off: title and detail go `DisabledText`, the control is disabled.
- An agent that is not installed says "Tidak ditemukan · pasang dulu" and offers "Cara pasang" (its install docs) instead of a disabled Hubungkan.
- Pages that merge older ones (Island + tab, Tugas + integrasi, AI + dikte, Perangkat + HP) keep each part's own headings and add a part title before every later part. Old ids still open the right page and scroll to their part.

### Dialogs

- Two-button dialogs put dismiss on the left and the confirm on the right (`KitAsk`, priority prompt, list name, Google event, words, feedback, redact).
- `KitAsk.Confirm` is destructive by default: the confirm is a Danger button and the dialog opens focused on the dismiss, so Enter never deletes; Esc and the close box always mean no. Safe go-aheads pass `danger: false` for a focused Primary confirm.
- Irreversible resets in Settings ask through `KitAsk.Confirm`, never a timed "click again".

### Empty states

An empty state on the island has at most one primary action (`PillKind.Primary`: "Hubungkan agen", "Hubungkan", "Coba lagi", "Nyalakan"). A second, lesser action is Secondary (Rak: Pilih berkas + Tempel). Island toasts follow the same rule: one Primary at most, every other action a Secondary button, never bare text (Guard: Mode hemat, then Tutup aplikasi and Abaikan).

A dimmed choice says why and offers the way out. The convert box names the missing tool ("Yang redup perlu LibreOffice terpasang") next to a Secondary "Cara pasang" that opens the tool's download page. A Kontrol tile whose hardware is missing shows "Tidak tersedia" under its name, so it never reads as simply off.

### Toasts

An island toast is one shell that grows out of the pill and shrinks back into it; there is never a second card. Its parts, left to right: a source tile (the app's own icon for messages, otherwise a neutral `Fill` squircle of 24 with the glyph in `Text`, radius 8), the title in Semibold, the detail in `Sub`, and at most one Primary action. Tint belongs to state that carries meaning, such as the charging battery, never to the tile. Text truncates with an ellipsis. HUD feedback (volume, brightness, Caps Lock, microphone) is a single line with its own level glyph and no extra chrome. Privacy is unchanged: a message reads "Pesan baru" with no sender while the screen is shared or message content is off.

A toast that times out on its own (3 seconds or more, not a reminder, not HUD feedback) draws one hairline along its base edge in `Sub`. It shows the real time left, so it is not decoration, and it never loops. An interactive toast under the pointer holds its clock and the hairline for the 1.5 seconds of grace it always had; no toast outlives its time plus that grace. A message that arrives while another is showing reuses the shell: the old words rise out, the new ones rise in, the count rolls, and the lifetime starts again. Calm, Reduced motion and High Contrast draw no hairline.

What waits is shown, never dropped. A notification the island cannot show now (Mini, a meeting, Senyap, a focus session) stays in the message list and in the unread count. The count is an inverted chip on the pill (a 17 circle) and, in Mini, a 16 by 12 squircle chip at the end of the sliver that widens the shell by 24 and lifts a bar-height sliver to 16, so the hit area is the visible shape. The digits roll in 250 ms when the count changes (first sight, Calm and Reduced motion show it as is). When the island can show again, one summary toast says how many came and from how many senders, with the wording the focus summary uses; the held messages are never replayed one by one. The upright side sliver has no room for a chip and shows none.

## Elevation

Each element declares elevation once, either by tone step or by shadow. Never use both a border and a shadow.

- **0, canvas:** `Window`.
- **1, card:** `Group` is one tone step off the canvas, with no border and no shadow. A selected sidebar row is the only filled navigation surface.
- **2, raised thumb or knob:** `KitInk.Lift`, a contact shadow at 0.75 px below plus a falloff at 1.5 px below. Paper uses plum `#2A2038` at α 26/13; night uses black at α 90/45. It always has an offset and is never a halo. On paper, the white slider knob also gets a 1 px `Line` edge so it reads on ivory.
- **3, floating:** island glass and menus. These use the glass materials (`Glass.cs`) and the window shadow, not Kit.

### Calm material (`material=calm`)

The quietest glass: the pane is the wallpaper in shade, not a coloured sheet over it.

- Pane: the veil's hue at 0.85 saturation, mixed 22 % toward black (night) or 18 % toward white (paper) (`GlassRecipe.CalmTint`). No accent in the pane, no sheen, almost no top wash.
- Edge: one even hairline. The top rim is only slightly brighter than the sides (night 58 / 42, paper 104 / 80).
- Software glass (`CalmVeil`, shared by island and dock) blurs twice, mutes the backdrop, and lays an even veil that thickens only where text would drop under its contrast floor.
- Kit windows (Settings, editors) take `KitInk.Canvas`: the wallpaper hue at low chroma, held at the theme tone's luminance (paper + 0.02 headroom), so every ink mix keeps the floors above. Calm reads the wallpaper hue even with `wall.sync` off; theme packs override it. Verified ≥ 4.5:1 for Text, Sub, and Faint on every Kit surface across 12 hues in both themes (`test_b06`).

## States

| State | Treatment |
|---|---|
| Hover, secondary | `Tint(0.17)` |
| Pressed, secondary | `Tint(0.22)`, body shifts 0.75 px down |
| Hover / pressed, primary | `Deepen(accent, OnAccent, 0.10 / 0.20)` moves the fill away from its label ink, so contrast only grows |
| Danger (destructive confirm) | `Negative` fill; label is the canvas ink pushed to ≥ 4.5:1 on it (`Island.EnforceContrast`). Hover / pressed deepen 0.10 / 0.20 like primary |
| Selected segment | `Raised` thumb with Lift and a 3 px inset. The thumb glides between segments |
| Unselected segment hover | label goes `Sub` → `Text` |
| Switch | off: `Line` track with a `Sub` knob (hover lifts the knob toward `Text`). On: accent track with an `OnAccent` knob. Disabled: `Line` track keeps 30 % of the accent when on, with a `Disabled` knob |
| Check | off: 1.5 px `Sub` outline. On: accent box with an `OnAccent` tick |
| Disabled | `Line` fill, `DisabledText` label (`Faint`, still ≥ 4.5:1; `GrayText` in High Contrast), `Disabled` knobs and marks, palette swatches 55 % toward the canvas |

## Focus ring

Keyboard only (`KitInk.ByMouse` hides it after pointer use). `KitInk.FocusRing` draws a 2 px ring in `Focus`, with a 1.25 px hairline of the surrounding surface just inside it. The ring meets ≥ 3:1 against the canvas, and the hairline separates it from any fill, including an accent-filled primary button. Buttons and check rows shrink their body by 3.5 px while focused so the ring sits outside. Other controls draw it 2.5 px outside their shape, clamped to bounds. The palette rings the swatch that the arrow keys move.

## Island pager

The panel's tab strip always shows one icon cell per enabled tab inside a quiet `Fill` capsule; there is no dot mode and no first-run intro. The current tab is an accent pill with an `OnAccent` glyph; hover fills `FillHover`. There is no title row: the lit tab (or the chip) already names the page. Hovering or keyboard-focusing a tab, the current one included, shows its name in a small tip just under the strip, floating over the page until the pointer or focus moves on.

- New installs enable six tabs (`home, music, class, messages, shelf, control`). A saved `panel.tabs` list is never changed, and a 2.x install that never saved one keeps the ten tabs it showed (settings version 3).
- Cells are 36 px apart and shrink only when the panel is too narrow for every tab; selection never moves them. Pills are 28 px high; each cell's and the chip's hit row extends 4 px above and below the pill, to the 36 px target.
- On open, the shell grows and reveals the pager at its final horizontal position; the glyphs fade in on the same device pixels they use at rest. The panel still follows its edge vertically. The strip only nudges when the wheel pushes past an end.
- The clock fills the corner left of the strip (except on the quiet Overview, whose hero already shows it). When the corner narrows, the date goes first and the time stays; the clock is dropped only when the time itself no longer fits.
- A page that is not an enabled tab (opened from a shortcut, the Overview, or HP) appears as a temporary labeled chip after the strip: accent pill, glyph and name. It goes away when an enabled tab is chosen. The strip keeps its place unless the chip would not fit, and then only moves left; the chip label ellipsizes before it drops to the glyph alone.
- Every cell and the chip are `"tab" + page` hit regions, so screen readers get them as `PageTab` with the page name.
- Choosing a tab glides the accent pill to the new cell in 180 ms (scaled by the motion pace) over cells that never move. The leading edge runs ahead of the trailing one, so the pill stretches slightly in transit and is exact at rest, and each glyph cross-fades between its idle ink and `OnAccent` by how much of its cell the pill covers. A new choice mid-glide redirects from the displayed edges. The page slides 14 px in the direction of travel by tab index (22 px on Meriah) while it cross-fades. Under Tenang, Reduced motion and High Contrast the pill jumps and the page keeps its base slide; going to or from a chip never glides.

## Motion

- Switches (150 ms) and segmented choices (180 ms) use elapsed-time cubic ease-out scaled by the motion pace. A new choice redirects the thumb from its displayed position. The switch knob stretches slightly in transit and is round at rest. Window arrival is a 160 ms ease-out-quad fade.
- Every animation snaps to its end state when `Anim.Reduced` is set (the Windows "animation effects" setting).
- Nothing loops or pulses inside Kit.
- Motion intensity (`motion.juice`: Tenang, Seimbang default, Meriah) adds one-shot "juice" effects. Tenang is the behavior without them. Juice effects never loop, scale by `Anim.JuiceScale` (0, 1, 1.6) and are skipped at 0; `Anim.Reduced` snaps them all. Kit surfaces stay quiet (only the button press scale); juice belongs mainly to the Island, the Dock and celebrations.
- Tab pill glide: see Island pager. Dock sheets (Start, Quick, Calendar, Weather, app menu) pop in from 0.94 with a springy overshoot and one sheen sweeps the card once in under 450 ms, tinted by the app icon where there is one. Start, Quick, Weather and the app menu also step their blocks in 35 ms apart (the first six; later ones share the sixth's timing). The window preview and tray card keep their size and get the stagger and sheen. All of it ends within 500 ms, is skipped at JuiceScale 0 or in High Contrast, and leaves the card exactly as before at rest. The pop is drawn, not scaled: each frame repaints the card at its scale into a canvas with a transparent margin (no bitmap resampling, which cost 4 to 13 ms a frame), and the arrival clock starts at the first visible frame. Software glass (wall.sync or no GPU glass) arrives without the scale, because its backdrop plate is drawn in device pixels.
- Completion rituals, one reward moment per action and no glow: a task tick draws as a stroke (about 200 ms), then the title gets a strike sweep, then the row dissolves before it leaves the list, with at most 8 `Ink.FxConfetti` dots from the check (the Undo toast and Ctrl+Z are unchanged; the last-task confetti stays the bigger moment). The Overview priorities tick the same way. The XP bar fills with a spring, and a level-up fills it, then restarts from empty under one "Naik ke level N" card with a single sheen pass (the shared `DockArrival` sheen). The focus timer ring fills to 100 percent and widens one ring with at most 8 dots in the ring colour in under 700 ms. The focus streak count rolls in 250 ms. All of it is skipped at JuiceScale 0.
- Music atmosphere, one-shot and never beat-driven: on a track change the cover crossfades in 350 ms (the old cover stays under the new one) and the new one settles from 1 + 0.03 x `JuiceScale` to 1; the cover colour already eases in 500 ms (`CoverInk`). On music surfaces (the progress bar and its knob, the album-layout bars, the shuffle and repeat buttons, the pill's progress hairline) the cover colour stands in for the accent, so the page shows one accent at a time; a grey cover keeps the app accent. Text colours are never tinted and the blurred cover backdrop is unchanged. Calm, Reduced motion and High Contrast keep today's rendering.
- Toast arrival: after the shell starts to grow, the icon, the title, the detail and the actions step in 35 ms apart (the dock reveal step: fade and a short rise, each done in 180 ms), so the content is whole well inside half a second. The shell, the snapshot crossfade and the arrival dip are unchanged, and the exit is the existing shrink back into the pill. A replacing message crossfades in 220 ms inside the same shell. Skipped at `JuiceScale` 0 (Calm, Reduced motion) and in High Contrast, where a toast arrives as before.
- Rolling numbers: a glance number (battery percent, agent quota percent, plan counter, task and due-today counts) rolls in 250 ms with a plain ease-out when its value changes: only the changed digits move, the old one up and out, the new one in from below. The first sight, Calm and Reduced motion show it as is, and at rest the line is drawn as one plain string. The per-second timer, stopwatch and clock never roll.
- File drop landing: files dropped on "Taruh di rak" or "Ubah format" send up to three icons, stacked with a small offset, along a slight arc from the drop point to the slot in 320 ms plus 40 ms per icon, then one hairline accent ripple (no glow). The shelf or convert state updates at once; the landing is cosmetic, ends if the view changes or the island hides, and is skipped at JuiceScale 0.
- Panel cover wash never blinks: the previous baked backdrop stays up until the next bake lands, the wash eases in and out over 180 ms (panel open, page switch to and from Music) instead of cutting, and a Media-service delivery of the same artwork bytes keeps the existing cover instance. Reduced motion cuts as before.

## Drawing rules (GDI+)

- `KitInk.Smooth(g)`: AntiAlias, ClearTypeGridFit, PixelOffsetMode.HighQuality.
- Kit paints allocate nothing. Use `KitInk.BrushOf` / `PenOf` / `Shape` (per-thread, reused), `FillRound` / `StrokeRound`, and cached fonts (`Ink.Text/Semi/Icons(px)`). Never `new Font` or `new SolidBrush` in `OnPaint`.
- Read colors from `Ink.Base` / `KitInk`. A literal color is allowed only as an identity value inside `Ink.cs` or `KitInk`.

## Copy

Indonesian is the source text (`Lang.T` keys); English lives in `Lang*.cs` `en.Add`. Renaming an Indonesian string renames its `en.Add` key in the same change.

- Register: "kamu", never "Anda".
- Glossary: agen (not agent), Setel ulang (not Reset), Papan (not Board), Ingatkan (not Ingetin), Hubungkan, Cara pasang. Proper nouns keep their case (Deskmate, Island, Dock, Google Tasks, Fever Mode, Bluetooth).
- Sentence case for titles, buttons, deck labels and pills: "Buka integrasi", "3 prioritas hari ini", "Statistik fokus". English follows the same rule.
- A row detail starts uppercase: "Tidak ditemukan", "Belum terhubung", "Terhubung · 2 profil". Inline unit fragments ("tidak", " menit") stay lowercase.
- Dates and times go through `Fmt` (`Fmt.Hm`, `Fmt.Clock`, `Fmt.Id` culture): the user's 24 / 12 hour choice and the dot separator ("15.33"). Never `ToString("HH:mm")` or `CurrentCulture` in UI.
- A dead end names the next step: a missing dependency gets a hint and an action ("Tidak ditemukan · pasang dulu" + Cara pasang).
