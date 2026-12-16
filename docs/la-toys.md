# la.toys — little toys in casu-deck

status: spec, 2026-12-16. oz ruled the ui shape (below) and chose
spec + relay to the casu-deck chat before any build. no
implementation until oz says go after that discussion. this file
is the contract; the web toy is the reference implementation.

## provenance

emojji-mural started as a web toy the same day (Nik's hand-built
emoji murals, automated): https://emojji-mural.toys.casuconsulto.click/,
source `toys/emojji-mural/` in the shared ozmos343/toys repo.
oz: embed it in casu-deck as a toy, native — explicitly not by
embedding the webpage — and generalize: "the notion of having
little toys in casu-deck under la.toys would be cool." the deck
version gets its own ui in the casu-deck theme, not a port of the
web page's layout.

## oz's ui rulings (2026-12-16)

four surfaces, all of them, with roles:

1. **drawer (default container)** — right-edge slide-out in the
   la.irc grammar: chord summon, esc/click-outside dismiss,
   hide-not-close. toy shelf across the top, stage below,
   controls stacked under the stage.
2. **workbench (toggleable container mode)** — floating window,
   same toy views: left rail toy shelf, center stage with
   text/png/mimic view tabs, right rail inspector (mode, sliders,
   family, depth), copy/save pinned. drawer and workbench are
   two containers over one set of toy views; the toggle is
   per-user persistent, default drawer.
3. **palette-first entry** — `ctrl+alt+win+t` opens a
   palette-style input: type/pick an emoji, mode words complete
   inline (`🍕 mosaic family depth 2`), live mural preview under
   the input, enter copies the text mural, a chord saves the png.
   oz: "3 is awesome." this is the front door.
4. **ambient strip** — a small living mural tile in the hub bar,
   regenerating as settings change; click expands into whichever
   container mode was last used. oz: "4 is something that should
   be done as well."

always-on-top: per-window toggle, default topmost (oz ruling
2026-12-16 for deck windows generally; applies here).

## architecture (research 2026-12-16, tacitus proposal)

compiled-in container module, following the player/la.irc shape.
not the ui-manifest dsl (catalog has no grid/canvas/picker; it
stays for prompt/dialogue/wizard surfaces), not programmatic
module attach (unratified spec), not webview2 (that is embedding
the webpage in a trench coat; oz ruled it out).

- lanes: `wpf/Toys/`, `wpf/Laplaya.Core/Toys/`,
  `wpf/Services/Toys/` — needs the ownership-map line in
  `docs/ownership.md` + module entry in `docs/hub.md`, merged
  first per shared-contract discipline.
- toy registry in core (`ToyRegistry.cs`): id, title,
  description, keywords. commands generated from it
  (`ToysCommands.cs`): `toys.open` ("toys (la.toys)") plus
  `toys.<id>` per toy. first toy: `toys.emojji-mural`, title
  "emojji mural (la.toys)", action `toys:emojji-mural`.
- containers host toy `UserControl`s via a `ContentControl`;
  toys never own windows, keybinds, or lifecycle. view factory
  in the wpf layer (`ToyCatalog.cs`: registry id →
  `Func<AppServices, UserControl>`); core stays wpf-free.
- one-time shared-contract changes: `toys:` action-prefix
  dispatch in `MainWindow` (+ intent handling), `CodeCommands`
  concat in `CommandRegistry.cs`, `sem-toys` keybind def
  (`ctrl+alt+win+t`, free in the current map), dispatchable-set
  rule in `CommandRegistryTests` (note: `"irc"` was observed
  missing from that set after the la.irc landing — check/fix).
- after that, toy #2 costs: one folder `wpf/Toys/<Toy>/`,
  optional core logic + tests, one registry line, one catalog
  line. zero hub/player/shared files.

## the crux: color emoji in wpf

nothing in casu-deck renders emoji today, and wpf text renders
Segoe UI Emoji monochrome (no color glyph runs). naive text
ports of the picker/mural are dead on arrival; sampling needs
real color pixels regardless.

route: render each emoji once to a bitmap via DirectWrite/
Direct2D color glyph runs, cache `WriteableBitmap`s keyed by
grapheme+size (`EmojiBitmapService` in `Services/Toys/`), stamp
bitmaps everywhere — sampling reads the bitmap's pixels (the web
canvas analog), picker/mural/png/fractal all draw cached
bitmaps, text-view-mimic is `Image` tiles with `RenderTransform`
scale + `Opacity` (native, easier than css). implementation via
Vortice.Windows (`Vortice.Direct2D1`/`DirectWrite`) is the
recommendation; hand-rolled COM interop is the no-dependency
fallback; SkiaSharp is second choice pending proof; win2d
hosting in wpf is interop pain, skip; pre-rendered twemoji/noto
assets rejected (style divergence from what oz pastes).

gate: a spike first — color glyph → bitmap for 🍕/😀/🐸, a zwj
family, and a flag, eyeballed by oz (ci windows runner artifacts
or his machine). Vortice is a second nuget package where one
(webview2) was a deliberate choice; the dependency addition
wants oz's explicit nod before it lands in the csproj.

## emojji-mural feature parity (web reference)

the deck toy matches the web toy's behavior, deck ui aside:

- input: type/paste any grapheme (StringInfo text elements),
  presets, full picker (3,773 fully-qualified unicode 15.1
  emoji, groups+subgroups, name search, category tabs;
  virtualize — people & body alone is 2,260 entries).
- sampling: coverage/brightness/average color per grid cell,
  resolution 8–32, edge-bite threshold.
- modes: detail (features carved: feature tiles in text,
  shrunken/faded tiles in image), silhouette (pure stamp),
  mosaic (per-cell emoji by average color; palette measured at
  runtime from the bitmap service, deduped by color bucket per
  family, cached under cache_dir; palette source all / target's
  family / close family; seeded variety sampling among
  color-nearby emoji so murals are stable).
- outputs: copy-paste text mural (primary; blank tiles are
  braille-blank U+2800 spacers that hold their cell, wide-blank
  U+3000 alternative; char count + 2000-char Discord warning),
  png export (resolution doubles per fractal depth, cap 6144),
  fractal depth 1–4 (murals as tiles, recursive sprites),
  endless-zoom droste animation into a focal tile.
- text view mimics image view (transform scale/opacity per
  element) with a copy-view toggle showing literal tiles; copy
  always puts plain mural text on the clipboard.
- performance: cache sampling/matching/sprites against only the
  inputs they depend on, coalesce renders per frame. the web
  version dragged the mouse before this; don't reintroduce it.
- emoji data: `emoji.json` embedded resource (generated from
  unicode emoji-test.txt by `tools/build-emoji-data.py` in the
  toys repo; duplicate with provenance header for v1, generator
  stays canonical there).

pure logic (`classifyCells`, `tileScale`, `muralText`,
`colorDistance`, `matchPalette`, `seededRandom`, `median`)
ports 1:1 to `Laplaya.Core/Toys/EmojjiMural.cs` over a
`Cell { Coverage, Lum, R, G, B }` array; core tests mirror the
web node assertions (synthetic face classify, mosaic match
determinism/variety bounds, mural text with blank spacers).

## files

add: `Laplaya.Core/Toys/{ToyRegistry,ToysCommands,EmojjiMural,EmojiData}.cs`,
`wpf/Toys/{ToysWindow.xaml(.cs),ToyCatalog.cs}`,
`wpf/Toys/EmojjiMural/{EmojjiMuralView,EmojiPicker}.xaml(.cs)`,
`Services/Toys/{EmojiBitmapService,PaletteService}.cs`,
`wpf/Toys/emoji.json` (embedded), tests
(`EmojjiMuralTests`, `ToyRegistryTests`, `ToysWindowTests`
construction/no-network like `IrcWindowTests`).

change (shared contract, merge first): `CommandRegistry.cs`,
`MainWindow.xaml.cs` dispatch, `Keybinds.cs`,
`LaplayaWpf.csproj` (embedded resource + vortice if spike
approves), `docs/ownership.md`, `docs/hub.md`,
`CommandRegistryTests.cs`.

## verification

vm: core tests on linux, registry contract tests. ci windows:
wpf compile, construction tests, publish. owed on oz's lenovo:
color glyph spike eyeball, picker scroll/search feel, mural
paste into Discord, png save, endless zoom smoothness, chord
registration, drawer/workbench toggle, ambient strip behavior,
always-on-top toggle. then edge release → tray/`hub_update` →
oz proof, same as every deck surface.

## sequencing and open calls

- sequence after the la.irc parity build settles; shared files
  (`MainWindow`, `Keybinds`, csproj, docs) are hot right now.
- open: vortice nod (above); ambient strip placement (hub bar
  real estate vs player bar); palette grammar details (mode
  words, completion source); whether the strip shows the last
  toy or a pinned toy.
- naming: la.toys container, la.toys/emojji-mural in prose,
  `toys.*` command ids — settled by convention unless oz says
  otherwise.
