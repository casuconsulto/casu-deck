# la.logia (viewer module)

shell-side viewer for the la.logia log sink
(spec: `specs/la-logia.md` in the specs repo).
the sink/store is daemon-scoped and survives
this module; unloading the viewer never blinds
the log.

## what it does

- palette command `logia.open` ("logia log
  viewer") toggles the viewer window.
- error-toast click (route `logia:<module>`)
  lands here filtered to that module, via
  action `logia-open:<module>`.
- window tails the sink store
  (`cache/logia/entries.jsonl`, slice-1
  substrate behind the entry/cursor contract),
  substring filter across module/kind/level/
  message, level as text. read-only.
- generation swap carries open/filter in the
  snapshot handoff.

## shape

- entry `CasuDeck.LaLogia.LogiaModule`,
  contract v18 pinned, contracts + core only,
  code-built window, no xaml.
- manifest `module.json` is generated at
  publish by the csproj target (schema
  `casu-deck-module/v1`, dll sha256).
- channel: ci discovers `modules/la.logia/
  *.csproj`, publishes the `module-la.logia`
  channel + bundled fallback; module-only
  changes publish channel-only, no snapshot
  bump (docs/module-feed.md). own 0.1 epoch.
- declared command lives in core
  `LogiaCommands` so the id stays reserved
  and bindable while the generation is down;
  dispatch then names the dead module.

## not yet

- live tail subscription (broker replay) and
  sqlite store are later slices; refresh is
  on open / button / filter change.
- remote query stays the diagnostics cursor
  (`log_since`), not this window.
