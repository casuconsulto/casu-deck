# la.toys — little toys in casu-deck

la.toys is a shelf of little toys inside the deck: native, in the
deck theme, not webpages embedded in a trench coat. the first toy
is emojji-mural, which rebuilds an emoji out of smaller emoji —
as text you can paste, as a png, and as an endless zoom you can
dive into.

this is a planned module, not a built one. the web toy at
https://emojji-mural.toys.casuconsulto.click/ is the reference
implementation for behavior; this document is the contract for
the deck version, ui shape first.

## background

emojji-mural started as a web toy: hand-built emoji murals,
automated. source is `toys/emojji-mural/` in the shared toys repo.
the deck version is native — explicitly not the webpage embedded —
and generalizes: little toys under la.toys, each with its own ui
in the casu-deck theme, not a port of the web page's layout.

## the four surfaces

four surfaces, all of them, with roles:

1. **drawer (default container)** — right-edge slide-out in the
   la.irc grammar: chord summon, esc/click-outside dismiss,
   hide-not-close. toy shelf across the top, stage below, controls
   stacked under the stage.
2. **workbench (toggleable container mode)** — floating window, same
   toy views: left rail toy shelf, center stage with text/png/mimic
   view tabs, right rail inspector (mode, sliders, family, depth),
   copy/save pinned. drawer and workbench are two containers over
   one set of toy views; the toggle is per-user persistent, default
   drawer.
3. **palette-first entry** — `ctrl+alt+win+t` opens a palette-style
   input: type/pick an emoji, mode words complete inline
   (`🍕 mosaic family depth 2`), live mural preview under the input,
   enter copies the text mural, a chord saves the png. this is the
   front door.
4. **ambient strip** — a small living mural tile in the hub bar,
   regenerating as settings change; click expands into whichever
   container mode was last used.

always-on-top is a per-window toggle, default topmost. that and
click-outside dismiss are generic deck machinery
(`Windows.WindowPin` attach/toggle persisted per window in ini,
transient-surface deactivation dismiss on prompt/palette): the
drawer and workbench reuse them rather than rebuilding pin and
dismiss behavior per toy.

## architecture

compiled-in container module, following the player/la.irc shape. not
the ui-manifest dsl (catalog has no grid/canvas/picker; it stays for
prompt/dialogue/wizard surfaces), not programmatic module attach
(not settled spec), not webview2 (that is embedding the webpage in a
trench coat).

- lanes: `wpf/Toys/`, `wpf/Laplaya.Core/Toys/`, `wpf/Services/Toys/`
  — needs the ownership-map line in [ownership.md](ownership.md)
  and a module entry in [hub.md](hub.md), merged first per
  shared-contract discipline.
- toy registry in core (`ToyRegistry.cs`): id, title, description,
  keywords. commands generated from it (`ToysCommands.cs`):
  `toys.open` ("toys (la.toys)") plus `toys.<id>` per toy. first
  toy: `toys.emojji-mural`, title "emojji mural (la.toys)", action
  `toys:emojji-mural`.
- containers host toy `UserControl`s via a `ContentControl`; toys
  never own windows, keybinds, or lifecycle. view factory in the wpf
  layer (`ToyCatalog.cs`: registry id →
  `Func<AppServices, UserControl>`); core stays wpf-free.
- one-time shared-contract changes: `toys:` action-prefix dispatch
  in `MainWindow` (+ intent handling), `CodeCommands` concat in
  `CommandRegistry.cs`, `sem-toys` keybind def (`ctrl+alt+win+t` —
  verified free in `Keybinds.cs` ; semantic letters then taken: m f
  h p q l o r x g i s y n u a c v), dispatchable-set rule in
  `CommandRegistryTests`, where toys actions add their own entries
  when they land.
- after that, toy #2 costs: one folder `wpf/Toys/<Toy>/`, optional
  core logic + tests, one registry line, one catalog line. zero
  hub/player/shared files.

## the crux: color emoji in wpf

nothing in casu-deck renders emoji today, and wpf text renders Segoe
UI Emoji monochrome (no color glyph runs). naive text ports of the
picker/mural are dead on arrival; sampling needs real color pixels
regardless.

route: render each emoji once to a bitmap via DirectWrite/ Direct2D
color glyph runs, cache `WriteableBitmap`s keyed by grapheme+size
(`EmojiBitmapService` in `Services/Toys/`), stamp bitmaps everywhere
— sampling reads the bitmap's pixels (the web canvas analog),
picker/mural/png/fractal all draw cached bitmaps, text-view-mimic is
`Image` tiles with `RenderTransform` scale + `Opacity` (native,
easier than css). implementation via Vortice.Windows
(`Vortice.Direct2D1`/`DirectWrite`) is the recommendation;
hand-rolled COM interop is the no-dependency fallback; SkiaSharp is
second choice pending proof; win2d hosting in wpf is interop pain,
skip; pre-rendered twemoji/noto assets rejected.

gate: a spike first — color glyph to bitmap for 🍕/😀/🐸, a zwj
family, and a flag, eyeballed on hardware or from ci windows
runner artifacts. Vortice is a second nuget package where one
(webview2) was a deliberate choice, so the dependency addition
wants an explicit nod before it lands in the csproj.

## emojji-mural feature parity (web reference)

the deck toy matches the web toy's behavior, deck ui aside. deck
parity targets the contract below, not any single web build. one
gap is named plainly: the mobile mosaic-zoom diet (canvas cap,
lazy sub-mural data) still wants a phone retest.

- input: type/paste any grapheme (StringInfo text elements),
  presets, full picker (3,773 fully-qualified unicode 15.1 emoji,
  groups+subgroups, name search, category tabs; virtualize — people
  & body alone is 2,260 entries).
- sampling: coverage/brightness/average color per grid cell,
  resolution 8–32, edge-bite threshold.
- modes: detail (features carved: feature tiles in text,
  shrunken/faded tiles in image), silhouette (pure stamp), mosaic
  (per-cell emoji by average color; palette measured at runtime from
  the bitmap service, deduped by color bucket per family, cached
  under cache_dir; palette sources formalized — family = target's
  unicode group, close family = its subgroup, similar = top-72 by
  measured fingerprint (4x4 alpha shape signature + coverage +
  average color, shape-weighted); seeded variety sampling among
  color-nearby emoji so murals are stable, sampling temperature
  scales with the variety slider so high variety actually spreads).
- outputs: copy-paste text mural (primary; blank tiles are
  braille-blank U+2800 spacers that hold their cell, wide-blank
  U+3000 alternative; char count + 2000-char Discord warning), png
  export (resolution doubles per fractal depth, cap 6144), fractal
  depth 1–4 (murals as tiles, recursive sprites).
- endless zoom: procedural per-frame render, recursion computed from
  cell size — it ignores the fractal depth setting entirely (depth
  governs the still png only), no per-setting logic. base view reads
  as depth 2 (tiles are murals, recognizable at every scale); tiles
  crossfade glyph → sub-mural in place as they grow, break-apart
  starting early so there is no pop or blur-then-snap.

  starts at the still image's exact alignment and zooms immediately
  — no fade/dissolve (that violates the contract), offset from the
  still is a seam; one honest jump only when the still depth isn't
  2. focal point is a fixed point of the nesting map (same relative
  position inside every layer, most solid such cell near center) —
  zero drift, never wanders into background; no easing/nudge curves
  (they reversed and accelerated on the web).

  tap/click steers: focal point closes a constant fraction of
  remaining distance per second (constant rate in mural coordinates
  snaps at depth). dive wraps invisibly after multiple layers —
  never bottoms out into single-emoji pixels, never visibly resets
  to layer one. mosaic zoom recurses per tile into that tile emoji's
  own mural (family/close/similar resolve per tile), never back to
  the target emoji. single-emoji break-apart intro is an
  off-by-default checkbox, once per arming.
- text view mimics image view (transform scale/opacity per element)
  with a copy-view toggle showing literal tiles; copy always puts
  plain mural text on the clipboard.
- performance: cache sampling/matching/sprites against only the
  inputs they depend on, coalesce renders per frame. the web version
  dragged the mouse before this; don't reintroduce it. expensive
  prep (palette, glyph bitmaps, sub-mural data) runs in chunks
  behind a "hold on…" overlay before a dive starts, never mid-zoom
  on first sight of a tile; an adaptive recursion floor trades
  detail for frame rate instead of freezing.

  constrained devices get caps + lazy sub-mural data (web lesson: a
  6138px canvas or ~90 prebuilt sub-murals kills the ios tab
  outright — gray blank, not a slow frame). sub-mural builds are
  budgeted per frame with the parent mural as fallback until data
  lands, and caches evict oldest-entry, never clear wholesale — each
  dive layer multiplies distinct glyphs, and a wholesale clear
  rebuilds everything at once a layer or two in; that avalanche, not
  steady-state cost, is what killed the tab after the first
  iteration or two.
- emoji data: `emoji.json` embedded resource (generated from unicode
  emoji-test.txt by `tools/build-emoji-data.py` in the toys repo;
  duplicate with background header for v1, generator stays canonical
  there).

pure logic (`classifyCells`, `tileScale`, `muralText`,
`colorDistance`, `matchPalette`, `seededRandom`, `median`) ports 1:1
to `Laplaya.Core/Toys/EmojjiMural.cs` over a
`Cell { Coverage, Lum, R, G, B }` array; core tests mirror the web
node assertions (synthetic face classify, mosaic match
determinism/variety bounds, mural text with blank spacers).

## files

new files:

- `Laplaya.Core/Toys/{ToyRegistry,ToysCommands,EmojjiMural,EmojiData}.cs`
- `wpf/Toys/{ToysWindow.xaml(.cs),ToyCatalog.cs}`
- `wpf/Toys/EmojjiMural/{EmojjiMuralView,EmojiPicker}.xaml(.cs)`
- `Services/Toys/{EmojiBitmapService,PaletteService}.cs`
- `wpf/Toys/emoji.json` (embedded)
- tests: `EmojjiMuralTests`, `ToyRegistryTests`, `ToysWindowTests`
  (construction and no-network, like `IrcWindowTests`)

changed, as shared contract, merging first: `CommandRegistry.cs`,
`MainWindow.xaml.cs` dispatch, `Keybinds.cs`, `LaplayaWpf.csproj`
(embedded resource, plus vortice if the spike approves),
[ownership.md](ownership.md), [hub.md](hub.md), and
`CommandRegistryTests.cs`.

## verification

core tests and registry contract tests run anywhere; ci windows
does the wpf compile, construction tests, and publish. checking
on hardware means: the color glyph spike eyeballed, picker scroll
and search feel, a mural pasted into Discord, png save, endless
zoom smoothness, chord registration, drawer/workbench toggle,
ambient strip behavior, and the always-on-top toggle.

## open questions

- the palette-first chord above, `ctrl+alt+win+t`, is the chord
  la.lay uses now (`sem-lay` in `Keybinds.cs`). one of them needs
  a different letter before la.toys builds.
- open: vortice nod (above); ambient strip placement (hub bar real
  estate vs player bar); palette grammar details (mode words,
  completion source); whether the strip shows the last toy or a
  pinned toy.
- naming: la.toys container, la.toys/emojji-mural in prose, `toys.*`
  command ids.
