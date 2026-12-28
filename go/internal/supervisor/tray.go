package supervisor

// Rescue tray visibility, pure so the rule tests
// off windows. Icon source lives in tray_icon.go. The shell keeps its tray
// always; the supervisor icon exists only for the
// states where the shell tray cannot: shell not
// running, or running without reporting tray_present
// (pre-restore shell, tray down).

// TrayVisible: hidden exactly while the shell runs
// with its tray up. Every other shell state --
// stopped, starting, handoff, degraded, running
// tray-less -- shows the rescue icon.
func TrayVisible(shell Component) bool {
	return !(shell.Actual == "running" && shell.TrayPresent)
}
