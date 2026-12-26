# la.logia

the log viewer for [casu-deck](../../README.md). the log sink
and store live in the daemon; this module is the window over
them. unloading the viewer doesn't stop logging.

## what it does

- `logia.open` in the palette, or tray `logs (la.logia)`,
  toggles the viewer window.
- clicking an error toast lands here on that module's pane.
- source panes: all / shell / daemon / supervisor, plus one
  pane per module seen in the store.
- filter: level floor, kind, text or regex, errors-only.
  level shows as shape + label (`■ [error]`), never color
  alone.
- follow-tail: new entries land live; scrolling up pauses
  and the status line counts new errors while paused.
- selecting an entry shows fields, objects, and exception
  under the list. copy entry / copy filtered, export the
  filtered set as jsonl or text.
- crash banner across the top: native-crash, watchdog-
  relaunch, and unclean-boot entries with dump name and
  relaunch count. dismiss is per entry and persisted
  (`cache/logia/banner-dismissed.json`).
- remote queries don't go through this window: diagnostics
  serves the same store by cursor (`log_since`).

## structure

```
LogiaModule.cs   entry: commands, settings rows, snapshot
LogiaWindow.cs   viewer window (code-built, no xaml)
```

filter, crash-banner, export, and follow-tail rules live in
core (`Laplaya.Core/Hub/LogiaViewer.cs`), test-pinned; the
window is rendering plus the store tail. the command is
declared in core (`LogiaCommands`) so it stays bindable and
palette-visible when this generation is down; dispatch then
fails by name, and the tray falls back to the old logs
window.

## config

`[logia]` in the ini, also in options under la.logia:

- `retention_days` — viewer hides older entries; 0 = all.
- `progress_collapse` — hide `kind=progress` rows.
- `error_toast_floor` — `error` | `fatal` | `off`: lowest
  level that raises a toast. entries always land in the log.
- `error_toast_suppress_modules` — comma-separated module
  ids whose errors log without a toast.

the store is the daemon's (`cache/logia/` beside the daemon).

## lifecycle

hot-swappable generation: open state and filter ride the
snapshot. bundled artifact plus host last-good fallback; own
artifact, version, and `module-la.logia` update channel. see
[docs/hot-swap.md](../../docs/hot-swap.md).
