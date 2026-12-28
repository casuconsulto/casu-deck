package config

import "testing"

// Supervisor slice 1 gate: default off everywhere,
// ini/env opt-in, invalid falls back to off.
func TestSupervisorConfigDefaultOffIniEnvInvalid(t *testing.T) {
	dir := t.TempDir()
	t.Setenv("LAPLAYA_DIR", dir)
	if Load().SupervisorEnabledEffective() {
		t.Fatal("supervisor must default off")
	}
	if (&Config{}).SupervisorEnabledEffective() {
		t.Fatal("zero-value config must default supervisor off")
	}
	if err := writeTestINI(dir,
		"[hub]\nsupervisor_enabled=true\n"); err != nil {
		t.Fatal(err)
	}
	if !Load().SupervisorEnabledEffective() {
		t.Fatal("ini supervisor_enabled=true must enable")
	}
	t.Setenv("LAPLAYA_SUPERVISOR_ENABLED", "false")
	if Load().SupervisorEnabledEffective() {
		t.Fatal("env false must win over ini")
	}
	t.Setenv("LAPLAYA_SUPERVISOR_ENABLED", "banana")
	cfg := Load()
	if cfg.SupervisorEnabledEffective() {
		t.Fatal("invalid value must fall back to off")
	}
	if len(cfg.Warnings) == 0 {
		t.Fatal("invalid value must warn")
	}
}

// cutover: supervisor_enabled dominates the daemon
// shell watchdog -- supervision moves, never doubles,
// including the daemon the shell restarted for the
// flip before the supervisor first ran.
func TestSupervisorEnabledDisablesDaemonWatchdog(t *testing.T) {
	if !(&Config{}).ShellWatchdogEffective() {
		t.Fatal("zero-value config watchdog must default on")
	}
	on := &Config{SupervisorEnabled: true}
	if on.ShellWatchdogEffective() {
		t.Fatal("supervisor on: daemon watchdog must be off")
	}
	explicit := &Config{
		SupervisorEnabled: true,
		ShellWatchdog:     true,
		ShellWatchdogSet:  true,
	}
	if explicit.ShellWatchdogEffective() {
		t.Fatal("supervisor dominates explicit shell_watchdog=true")
	}
	dir := t.TempDir()
	t.Setenv("LAPLAYA_DIR", dir)
	if err := writeTestINI(dir,
		"[hub]\nsupervisor_enabled=true\n"+
			"shell_watchdog=true\n"); err != nil {
		t.Fatal(err)
	}
	if Load().ShellWatchdogEffective() {
		t.Fatal("ini flip: daemon watchdog must be off")
	}
	// rollback: flag off restores the watchdog.
	if err := writeTestINI(dir,
		"[hub]\nsupervisor_enabled=false\n"); err != nil {
		t.Fatal(err)
	}
	if !Load().ShellWatchdogEffective() {
		t.Fatal("flag off: daemon watchdog must return")
	}
}
