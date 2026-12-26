# la.options

la.options is the settings window for [casu-deck](../../README.md).
every knob the deck has lives here, in one place, and most of
them can be edited live while the deck is running.

## what it does

the window is a page rail on the left and one page in the main
pane. the first page is the deck's own options. after it, one
page per settings group. each module describes its own
settings — the rows, their kinds, their ranges, their help text,
and the shape of their controls — and la.options gathers those
declarations into that module's page. modules that live outside
this repo are included on the same terms. their declared rows
merge into the same registry that the window renders and that
the `hub_config_set` command validates against. there is no
all-options section; a setting lives on its page, or you find
it through search.

search sits at the top of the rail and runs across every page
at once, because nobody remembers which page a knob lives on.
results group under their page heading, which jumps to that
page, and a result can also be edited inline, without leaving
the search.

each row renders according to its kind: bool, int, double, enum,
text, or secret. numeric rows get a slider whose travel is
constrained to a sensible range, alongside a value box that
accepts the full range. they also support spinner and arrow-key
stepping, a reset-to-default control, and a badge that says where
the current value came from. secret values are write-only. they
are never shown, and they never appear in snapshots or logs.

the window also carries the deck's own surfaces. there is the
connection and auth presentation, covering the api base, the
passcode-to-token exchange, and passkeys. there are the bar's
anchor, theme, accent, and appbar settings, and a picker for
which bar buttons are enabled. fonts, audio eq and crossfade,
updates, and keybind double-tap timing all live here too. a
modules section lists the loaded generations — a generation is
one loaded copy of a module's code — with reload and rollback
controls. that section sits behind the debug expander, and debug
stays hidden unless it is requested.

settings areas with more than a few items are expandable
sections. when surfaces nest, scrolling moves the innermost
surface first.

la.options declares no settings rows of its own. it renders the
registry, and the meaning of each row stays with the module or
shell surface that declared it.

## structure

```
OptionsModule.cs              entry: commands, registry snapshot
OptionsWindow.*               window: rail, search, pages
OptionsWindow.SettingsPages.cs registry rendering
OptionsWindow.BarButtons.cs   bar button picker
OptionsWindow.Modules.cs      module generations, reload/rollback
SettingRow.cs                 one setting row (slider/box/badge)
PetActionWeightsEditor.cs     pet behavior weights editor
```

## config

the window edits `laplaya-remote.ini`, and it applies changes
live wherever a row says it does. `laplaya-remote.ini.example`
is the full inventory of keys. the window's own restore state is
stored in the ini under `[options] restore.json`.

## lifecycle

the module is hot-swappable, which means the host can replace
its loaded generation with a newer one while the deck keeps
running. the outgoing generation hands its state over as a
snapshot, a serialized bundle that the incoming generation
restores from. for la.options that snapshot carries the open
state, the current tab, the search, the expanded sections, and
the scroll positions. secret fields are blank across a swap by
construction.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one
fails. the module has its own artifact, its own version, and
its own update channel, `module-la.options`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
