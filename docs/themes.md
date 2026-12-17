# casu-deck themes — site catalogue port

status: spec only, no build. oz dec 16 2026 22:51 cst: "can we
bring all the themes from the site to casu-deck too eventually".
"eventually" is oz's word — sequencing below, build on his go.
provenance: oz direction = that sentence; everything else
tacitus framing, unratified.

## source of truth

the site catalogue already exists as data, not css: 24 themes,
one json each in `~/workspace/themes/themes/<id>.json`
(bbs, c64, classic, deflemask, famitracker, fasttracker2,
gameboy, helm, hub, impulse, lsdj, midnight, milky, nanoloop,
paper, phosphor, playa, protracker, renoise, studio, sunvox,
synthwave, terminal, vhs), schema + validator in that repo,
v2 bundle/manifest shape specced in specs `themes-v2.md`
(oz-approved dec 15). deck consumes the same definitions —
never a hand-copied second catalogue (dec 14 lesson: vendored
copies drifted 24→14 silently).

per theme: 20 color tokens (background, surface, surfaceRaised,
separator, border, borderStrong, dim, text, muted, positive,
warning, attention, highlight, info, danger, tint, tintActive,
onPositive, onInfo, onHighlight; classic adds colorsDark,
scheme auto), structure (border width/styles, shadow kind,
overlay kind, typography case/spacing/headingShadow, markers,
selection, focus, density, chrome, radius, texture, motion),
animation slots (theme-enter, hover, press, open, ambient,
focus — name/duration/easing/intensity), font preferred slug,
palettes (sub-themes: terminal 34, bbs 8, phosphor 3, rest 0 —
palette picker inert where absent, by design).

identity anchors: hub theme = halftone resting texture, living
texture effects (pockets/ripples/matrix/scan/vhs), glyph-settle
enter. deck's current look (near-black, halftone dots, neon
green, `wpf/Themes/Theme.xaml`) is already hub-adjacent — it
becomes the `hub`/`playa` rendering, not a 25th theme.

## deck today

one hardcoded theme: 9 brushes (Bg/Panel/Panel2/Ink/Muted/
Accent/AccentInk/Pink/Line), FontMono consolas stack, halftone
DrawingBrushes, implicit scrollbar styles (build 111). only
config surface: ini `[ui] accent` swapped at runtime via
DynamicResource. config set 5 (theme palette/font ini) was
sequenced, not built — this spec supersedes set 5's shape:
palette/font ini become overrides on top of a named theme,
not the theme system itself.

## mapping

token → brush, generated not hand-written: a build step (or
runtime loader) reads theme json → ResourceDictionary entries.
20 tokens map onto deck brushes; deck-only brushes (Pink,
AccentInk, halftone tile color) derive from tokens
(highlight/onPositive/tint) with per-theme override allowed in
the definition, never in deck code. styles referencing brushes
must use DynamicResource so a swap re-skins live windows
without restart — audit Theme.xaml StaticResource brush refs
as slice 1 groundwork.

structure → wpf: radius/border-width/density become resource
values templates bind to; shadow kinds (hard/glow/soft/none)
map to DropShadowEffect presets or offset borders (hard shadow
= offset border, cheaper); overlay/texture kinds (halftone,
scanlines, tracking, paper, living) become tiled DrawingBrush
/ shader-free overlays per window class — living/engine
material is the expensive tier, css-kind textures first.
typography: case transforms + letter-spacing on headings/
buttons, headingShadow chroma = offset text layers.
markers: section prefix + cursor style in palette/prompt/irc.
selection/focus tokens wire to text selection + focus visuals.

animation slots → storyboards keyed by slot name: theme-enter
on window open/theme swap, hover/press/open on controls,
ambient loop where declared, focus blink. reduced-motion /
`[ui] motion=off` = stillness, mandatory (contract rule).
intensity scales, never invents motion a theme didn't declare.

fonts: preferred slug per theme, 14 catalogue faces. deck
bundles subsetted faces (themes-v2 tier 1 pattern) or reads
installed; font lock override in ini wins over theme
preference (cookie fontLock parity). no google fonts, ever.

palettes: sub-theme = color-token override set on the active
theme; picker row only where palettes exist. state shape
mirrors cookie v1 {theme, palettes, font, fontLock, random}
so deck and site can eventually share one preference via
casu-mcp/card-bus — sync is a later slice, ini is v1 store:
`[ui] theme=hub palette= font= font_lock= accent=` (accent
override retained, wins over tokens, documented as such).

## theme = reskin, not palette+font

standing rule (dec 13): a theme must feel like itself beyond
palette-plus-font; vhs-not-really-vhs was the failure. deck
acceptance per theme: structure + texture + animation slots
rendered, not just colors swapped. a theme whose material
can't render yet ships marked partial in the picker (honest
label), never silently as palette-only. light themes
(gameboy, lsdj, paper) and classic-auto are in scope — deck
windows, ansi viewer, and tray badge must survive light
grounds; ansi art keeps black ground regardless (art is art).

under-development pill: web-only rule (fixed bottom-right on
sites). checked — no deck equivalent needed; deck has badge/
toast surfaces. partial-theme label above is the deck honesty
mechanism instead.

## sequencing

1. groundwork: DynamicResource audit, token→brush generator,
   `[ui] theme/palette/font/font_lock` ini + palette command
   `hub.theme`, hub theme rendered from definition at parity
   with today's look (proof: screenshot diff eyeball oz).
2. all 24 color+structure+typography, picker window (swatches
   from tokens, groups by origin, palette row where present),
   live swap no restart, state restore carries theme.
3. texture/overlay kinds + animation slots; living material
   last (hub first), motion-off honored.
4. fonts bundled subsetted + font lock; light-theme pass
   (ansi/tray/badge contrast).
5. preference sync with site cookie via casu-mcp (optional,
   oz call), random mode.

each slice: contrast gate ≥4.5 on gated pairs runs against
deck brush pairs too; ci log counts; edge auto-trigger;
oz eyeball per theme batch — feel is the acceptance test,
not token equality.
