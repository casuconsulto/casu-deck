package supervisor

import "testing"

// rescue tray: hidden only while the shell runs with
// its tray reported up; visible in every state where
// the shell tray cannot serve (incl. a pre-restore
// shell that never reports tray_present).
func TestTrayVisible(t *testing.T) {
	cases := []struct {
		name  string
		shell Component
		want  bool
	}{
		{"running with tray hides rescue",
			Component{Actual: "running", TrayPresent: true},
			false},
		{"running without tray (pre-restore shell)",
			Component{Actual: "running"}, true},
		{"stopped", Component{Actual: "stopped"}, true},
		{"starting", Component{Actual: "starting"}, true},
		{"handoff", Component{Actual: "handoff"}, true},
		{"degraded", Component{Actual: "degraded"}, true},
		{"wedged", Component{Actual: "wedged"}, true},
		// stale tray_present must not hide the rescue
		// icon once the shell leaves running.
		{"stopped with stale tray_present",
			Component{Actual: "stopped", TrayPresent: true},
			true},
		{"handoff with stale tray_present",
			Component{Actual: "handoff", TrayPresent: true},
			true},
	}
	for _, c := range cases {
		if got := TrayVisible(c.shell); got != c.want {
			t.Errorf("%s: TrayVisible = %v, want %v",
				c.name, got, c.want)
		}
	}
}
