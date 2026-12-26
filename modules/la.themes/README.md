# la.themes

themes for [casu-deck](../../README.md) — reskins, not just
palettes: color, texture, font, corner radius, and border
width move together, live, across every deck window.

## what it does

- picker window with a themes tab and a pet-settings tab.
  each theme shows swatches, its scheme, and its palettes;
  the selected one is marked with a check, bold, and a border
  — never color alone. themes whose chrome is transparent say
  so in the picker; transparency is a theme move, never a
  surprise.
- `hub.theme` opens the picker; `hub.theme.set.<id>` commands
  apply a theme straight from the palette. a pick persists to
  ini, toasts, and plays the theme-enter material animation;
  boot and generation swap re-apply the configured theme
  silently.
- material: texture tile plus ambient drift behind the chrome,
  rendered from the theme definition. pet, toy, and particle
  windows are exempt — the pet keeps its own palette.
- font chain: the theme's font follows the theme unless you
  lock a manual font pick in options; the lock sticks across
  theme changes.

definitions are generated from one shared catalogue
(`deploy/sync-themes.py` produces the embedded json; a drift
gate fails ci if they disagree) — the deck consumes the same
definitions as the web properties instead of hand-copying
them. the shell lends the application brush dictionary every
window consumes; this module owns catalogue interpretation,
the picker, and the apply decisions.

## structure

```
ThemesModule.cs           entry: commands, apply, snapshot
ThemePickerWindow.cs      picker + pet settings tabs
ThemeMaterialRenderer.cs  texture/ambient material
```

catalogue and material logic live in core (`ThemeCatalogue`,
`ThemeMaterial`) with contrast tests (≥4.5) there.

## config

ini `[ui]`: `theme`, `palette`, per-theme palette memory,
`font` / `font_emphasis`, `font_lock`, `accent`. see
`laplaya-remote.ini.example` and
[docs/themes.md](../../docs/themes.md).

## lifecycle

hot-swappable generation: picker open state and current
theme/palette ride the snapshot; the theme itself persists in
ini and re-applies on activate. bundled artifact plus host
last-good fallback; own artifact, version, and
`module-la.themes` update channel. see
[docs/hot-swap.md](../../docs/hot-swap.md).
