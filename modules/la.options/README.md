# la.options

the settings window for [casu-deck](../../README.md). every
knob the deck has, in one place, editable live — ini-only
options are unfinished options.

## what it does

- tabbed by owner: each module describes its own settings
  (rows, kinds, ranges, help, ui shape) and la.options
  aggregates the declarations into a per-module/property tab,
  so changing one module's setting means opening that module's
  tab, not digging through everybody else's. external modules
  are included — their declared rows merge into the same
  registry the window renders and `hub_config_set` validates
  against.
- global search across all settings; clicking a result jumps
  to the setting in its tab, or edits inline from the result.
- rows render by kind — bool, int, double, enum, text, secret
  — with sliders whose travel is constrained to a sensible
  range, a value box that accepts the full range, spinner and
  arrow-key stepping, reset-to-default, and a badge saying
  where the current value came from. secrets are write-only:
  never shown, never in snapshots or logs.
- connection/auth presentation (api base, passcode → token,
  passkey), bar anchor/theme/accent/appbar, bar buttons
  enabled/disabled, fonts, audio eq/crossfade, updates,
  keybind double-tap timing, and a modules section (loaded
  generations, reload/rollback) behind the debug expander —
  debug stays hidden unless requested.
- settings areas with more than a few items are expandable
  sections; nested scrolling scrolls the innermost surface
  first.

la.options declares no settings rows of its own: it renders
the registry, and row meanings stay owned by the module or
shell surface that declared them.

## structure

```
OptionsModule.cs              entry: commands, registry snapshot
OptionsWindow.*               window: tabs, search, sections
OptionsWindow.AllSettings.cs  registry rendering
OptionsWindow.BarButtons.cs   bar button picker
OptionsWindow.Modules.cs      module generations, reload/rollback
SettingRow.cs                 one setting row (slider/box/badge)
PetActionWeightsEditor.cs     pet behavior weights editor
```

## config

the window edits `laplaya-remote.ini` (see
`laplaya-remote.ini.example`, the full key inventory) and
applies live where the row says live. its own restore state
is ini `[options] restore.json`.

## lifecycle

hot-swappable generation: open state, tab, search, expanded
sections, and scrolls ride the snapshot; secret fields are
blank across a swap by construction. bundled artifact plus
host last-good fallback; own artifact, version, and
`module-la.options` update channel. see
[docs/hot-swap.md](../../docs/hot-swap.md).
