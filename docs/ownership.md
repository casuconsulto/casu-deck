# file ownership: hub vs player vs shared contract

oz, dec 15 2026 ~16:04 cst: "someone can work on the media
player part while someone else works on the other parts and
it doesn't produce conflict. i don't want you to have to
wait to add a button to the media player because there is
one monolithic file that implement all the things and the
media player happens to be in it."

this map is phase 1 of docs/hub.md. the rule: work inside
your lane freely; touching the shared contract means
contract tests + a note in the commit, and it merges first.

## hub lane (casu-deck shell)

- `wpf/Hub/**` — palette, audit, cheat sheet, dialogue,
  view, logs, options windows, field controls
- `wpf/Laplaya.Core/Hub/**` — command registry, hub
  commands, dialogue/view catalog logic, anchor math,
  update, log lines
- `wpf/Services/Hub/**` — appbar, hotkeys, tray, update,
  window drag, log
- `go/internal/daemon/dialogue.go`, `lifecycle.go` —
  approvals/dialogues/views, boot/lock

## player lane (la.playa module)

- `wpf/Player/**` — eq, library, pond, search, visualizer
  windows (spectrum/scope/spectrogram/waveform/mixer/panel)
- `wpf/Laplaya.Core/Player/**` — player commands, eq,
  playlists, pond, queue slideout, gates, analysis frame
  parse + spectrum/meter ballistics
- `wpf/Services/Player/**` — library service, analysis
  poller
- `wpf/MainWindow.Queue.cs` — queue slideout surface
- `go/internal/{audio,eq,player}/**`,
  `go/internal/daemon/{queue,stream}.go`
- adding a player button/command: one line in
  `Player/PlayerCommands.cs` + surface code in player
  files + (only if a new action) one dispatch case

## shared contract (both lanes, merge first)

- `wpf/MainWindow.xaml(.cs)`, `MainWindow.Dialogues.cs` —
  shell hosting + action dispatch switch
- `wpf/Laplaya.Core/{Keybinds,Protocol,Models,Config,Ini}.cs`
- `wpf/Services/{AppServices,AuthService,DaemonService,IniStore,ProtocolClient}.cs`
- `wpf/App.xaml(.cs)`, `wpf/Themes/**`, csproj/sln,
  `.github/workflows/**`
- `go/internal/daemon/daemon.go`, `go/internal/config/**`,
  `go/main.go`, `docs/{hub,mcp-dialogues,local-protocol,ownership}.md`
- contract tests: `CommandRegistryTests` (registry ⇄
  keybinds ⇄ dispatch), dialogue/protocol/keybind suites.
  a contract change that doesn't move a test is suspect.

## parallel work discipline

- one worktree + branch per agent/lane:
  `hub-<thing>` / `player-<thing>`; never two agents in
  one checkout.
- contract changes land on main first, lanes rebase onto
  them; lane-only work merges whenever green.
- namespaces did not move with folders in phase 1
  (path ownership first, rename churn later, phase 4).
