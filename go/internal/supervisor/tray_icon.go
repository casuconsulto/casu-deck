package supervisor

// TrayIconSources are the exes beside the supervisor
// that carry the casu-deck icon resource, in preference
// order. The shell exe wears wpf/casu-deck.ico via
// ApplicationIcon; laplaya-wpf.exe is its pre-rename
// name on older installs.
//
// casu-deck.exe is deliberately absent: it is the go
// bootstrapper and carries no icon resource, so
// extracting from it yields the generic stock icon
// (dec 28 2026: supervisor tray showed the stock icon
// after cutover while the shell tray it replaced had
// the proper one). Same for casu-supervisor.exe and
// casu-daemon.exe -- go binaries, no icon resource.
var TrayIconSources = []string{
	"casu-deck-shell.exe",
	"laplaya-wpf.exe",
}
