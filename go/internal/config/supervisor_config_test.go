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
