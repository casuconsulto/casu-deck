# casu-deck — history / design notes

history relocated from the readme in the newcomer readme pass. the
readme describes the current shape; this file keeps how it got there.

## form history

casu-deck (originally laplaya-remote) has had several forms. the
retired ones were removed from the tree on dec 26, 2026; git history
is the archive:

- `laplaya-*.ps1` — the PowerShell form. its named pipe
  (`pipe_name`), `layout=big`, and first-run prompt were ps1-era;
  the go daemon + wpf shell never read them.
- `rust/` — the egui bar.
- `old/` — the ahk era, including the go win32 gui bar
  (`old/go-gui/`), which froze repeatedly.
- `ahk/laplaya-keys.ahk` — an AutoHotkey keybind router speaking
  the local protocol; la.keys is the hotkey engine now.

## go daemon + wpf shell (dec 13, 2026)

the daemon was rebuilt in go (`go/`): same ini/env config, api default
https://api.casuconsulto.click/player, same local protocol, status,
eq, and crossfade, plus a bubbletea tui and driver cli. artifact
`laplaya-go` comes from the github actions build-go workflow (windows +
linux). go is daemon only; the interface is the c# wpf client in `wpf/`
(artifact `casu-deck`: anchored bar, search/eq/cheat popups, tray,
options dialogue with re-auth/reset). the ahk driver and tui remain
protocol clients. migration notes: [go-daemon.md](go-daemon.md). the
protocol did not change — swap the binary, keep the ini.

## one-click updates (dec 14, 2026)

ci publishes a rolling `edge` github release (zip + version.json +
sha256) on every main build; options > updates or tray > check for
updates downloads it, verifies the hash, stops the daemon, swaps
exe+daemon (ini/token preserved, .bak rollback if the new build dies),
and relaunches. first install is manual from the edge release zip;
after that the updater owns it.
