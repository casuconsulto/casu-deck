# la.themes

la.themes provides the themes for
[casu-deck](../../README.md). a theme here is a reskin, not just
a palette. a palette is a set of colors, while a reskin moves
color, texture, font, corner radius, and border width together.
applying one changes every deck window, live. no restart, no
half-themed stragglers.

## what it does

the picker window has two tabs: a themes tab and a pet-settings
tab. each theme in the picker shows its swatches, its scheme,
and its palettes. the selected theme is marked with a check, in
bold, and with a border, never by color alone. themes whose
chrome is transparent are labeled as such in the picker.

the `hub.theme` command opens the picker. a
`hub.theme.set.<id>` command applies a theme straight from the
command palette. picking a theme persists it to the ini, raises
a toast, and plays the theme-enter material animation. at boot,
and again after a generation swap, the configured theme
re-applies silently. a generation is one loaded copy of a
module's code, and the host can replace it while the deck keeps
running.

the material is a texture tile with an ambient drift behind the
window chrome, rendered from the theme definition. the pet, toy,
and particle windows are exempt from it, because the pet keeps
its own palette.

fonts follow a chain. the theme's font follows the theme,
unless you lock a manual font pick in options. that lock sticks
across theme changes.

theme definitions are generated from one shared catalogue. the
`deploy/sync-themes.py` script produces the embedded json, and a
drift gate fails ci if the catalogue and the json disagree. the
same catalogue is shared with the web properties. the shell
lends the application brush dictionary that every window
consumes. this module owns the catalogue interpretation, the
picker, and the apply decisions.

## structure

```
ThemesModule.cs           entry: commands, apply, snapshot
Themes.cs                 catalogue (generated definitions)
ThemeMaterial.cs          texture/motion/font-chain logic
ThemeTokens.cs            accent token decisions
ThemesSettings.cs         [ui] partial claim + resolution
ThemesBrokerProvider.cs   themes.catalogue capability
ThemePickerWindow.cs      picker + pet settings tabs
ThemeMaterialRenderer.cs  texture/ambient material
themes.generated.json     embedded catalogue (generated)
```

the catalogue and material logic live in this module since
core-extraction step 6 (contract v25), with contrast tests
that hold every pairing to at least 4.5. shell options/accent/
font consumers and la.pet's palette feature reach the
catalogue through the `themes.catalogue` broker capability;
the shell seam fallback covers accent decisions module-down.

## config

settings live in the ini under `[ui]`. la.themes claims
`theme`, `palette`, `palettes`, `font_lock`, `motion`, and
`accent` by name inside the shared section (contract v25
partial claim); `font` and `font_emphasis` stay shell rows. see
`laplaya-remote.ini.example` and
[docs/themes.md](../../docs/themes.md).

## lifecycle

the module is hot-swappable. the outgoing generation hands its
state over as a snapshot, a serialized bundle that the incoming
generation restores from. for la.themes that snapshot carries
the picker open state and the current theme and palette. the
theme itself persists in the ini and re-applies when the new
generation activates.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one
fails. the module has its own artifact, its own version, and
its own update channel, `module-la.themes`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
