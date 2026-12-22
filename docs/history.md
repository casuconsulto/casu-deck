# casu-deck — history / design notes

history relocated from the readme in the newcomer readme pass. the
readme describes the current shape; this file keeps how it got there.

## form history

casu-deck (originally laplaya-remote) has had several forms, all still
in the tree:

- `laplaya-*.ps1` — the retired PowerShell form, kept for
  reference/migration only. its named pipe (`pipe_name`), `layout=big`,
  and first-run prompt are ps1-era; the go daemon + wpf shell do not
  read them.
- `rust/` — the retired egui bar.
- `old/` — the ahk era, including the archived go win32 gui bar
  (`old/go-gui/`), which froze repeatedly.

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
