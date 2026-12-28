//go:build !windows

package supervisor

// No tray off windows; lifecycle logic still runs and
// the CLI verbs drive desired state.

type trayHandle interface {
	Refresh()
	Close()
}

type nullTray struct{}

func (nullTray) Refresh() {}
func (nullTray) Close()   {}

func startTray(s *Supervisor) trayHandle {
	s.Log("supervisor: no tray on this platform")
	return nullTray{}
}
