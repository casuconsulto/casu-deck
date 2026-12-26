# la.logia

the log viewer for [casu-deck](../../README.md). the log sink
and store live in the daemon; this module is the window over
them. unloading the viewer doesn't stop logging.

## what it does

- `logia.open` in the palette toggles the viewer window.
- clicking an error toast lands here filtered to the module
  that raised it.
- entries list with source, level, kind, and message as text;
  a substring filter matches across all of them. read-only.
  the list refreshes on open, on filter change, and from the
  refresh button.
- remote queries don't go through this window: diagnostics
  serves the same store by cursor (`log_since`).

## structure

```
LogiaModule.cs   entry: commands, snapshot
LogiaWindow.cs   viewer window (code-built, no xaml)
```

the command is declared in core (`LogiaCommands`) so it stays
bindable and palette-visible when this generation is down;
dispatch then fails by name.

## config

no ini knobs of its own. the store is the daemon's
(`cache/logia/` beside the daemon).

## lifecycle

hot-swappable generation: open state and filter ride the
snapshot. bundled artifact plus host last-good fallback; own
artifact, version, and `module-la.logia` update channel. see
[docs/hot-swap.md](../../docs/hot-swap.md).
