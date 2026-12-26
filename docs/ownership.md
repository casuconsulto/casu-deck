# file ownership: hub vs player vs shared contract

the deck is built so the media player and everything else can be
worked on at the same time without stepping on each other. adding
a button to the player should never mean waiting on a monolithic
file that happens to contain the player among everything else.

this map says which files belong to which lane. the rule: work
inside your lane freely. touching the shared contract means
contract tests, a note in the commit, and that change merges
first. the architecture behind the lanes is in [hub.md](hub.md).

## hub lane (casu-deck shell)

- `wpf/Hub/**` — palette, audit, cheat sheet, dialogue, view, logs,
  options windows, field controls
- `wpf/Laplaya.Core/Hub/**` — command registry, hub commands,
  dialogue/view catalog logic, anchor math, update, log lines
- `wpf/Services/Hub/**` — appbar, hotkeys, tray, update, window
  drag, log
- `go/internal/daemon/dialogue.go`, `lifecycle.go` —
  approvals/dialogues/views, boot/lock

## player lane (la.playa module)

- `wpf/Player/**` — eq, library, pond, search, visualizer windows
  (spectrum/scope/spectrogram/waveform/mixer/panel)
- `wpf/Laplaya.Core/Player/**` — player commands, eq, playlists,
  pond, queue slideout, gates, analysis frame parse + spectrum/meter
  ballistics
- `wpf/Services/Player/**` — library service, analysis poller
- `wpf/MainWindow.Queue.cs` — queue slideout surface
- `go/internal/{audio,eq,player}/**`,
  `go/internal/daemon/{queue,stream}.go`
- adding a player button/command: one line in
  `Player/PlayerCommands.cs` + surface code in player files + (only
  if a new action) one dispatch case

## shared contract (both lanes, merge first)

- `wpf/MainWindow.xaml(.cs)`, `MainWindow.Dialogues.cs` — shell
  hosting + action dispatch switch
- `wpf/Laplaya.Core/{Keybinds,Protocol,Models,Config,Ini}.cs`
- `wpf/Services/{AppServices,AuthService,DaemonService,IniStore,ProtocolClient}.cs`
- `wpf/App.xaml(.cs)`, `wpf/Themes/**`, csproj/sln,
  `.github/workflows/**`
- `go/internal/daemon/daemon.go`, `go/internal/config/**`,
  `go/main.go`,
  `docs/{hub,mcp-dialogues,local-protocol,ownership}.md`
- contract tests: `CommandRegistryTests` (registry ⇄ keybinds ⇄
  dispatch), dialogue/protocol/keybind suites. a contract change
  that doesn't move a test is suspect.

## parallel work discipline

- one worktree + branch per agent/lane: `hub-<thing>` /
  `player-<thing>`; never two agents in one checkout.
- contract changes land on main first, lanes rebase onto them;
  lane-only work merges whenever green.
- namespaces did not move with the folders: path ownership came
  first, and rename churn waits its turn.
