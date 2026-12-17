package config

import "testing"

// Holder/brain seam enablement (docs/hot-swap.md slice 2):
// default off everywhere, ini/env opt-in, invalid falls
// back to off with a warning -- never into a half-holder.
func TestHolderConfigDefaultOffIniEnvInvalid(t *testing.T) {
	dir := t.TempDir()
	t.Setenv("LAPLAYA_DIR", dir)
	cfg := Load()
	if cfg.HolderEnabledEffective() ||
		cfg.HolderHandshakeTimeoutEffective() != 5 ||
		cfg.HolderDrainTimeoutEffective() != 10 ||
		len(cfg.Warnings) != 0 {
		t.Fatalf("holder defaults: %+v warnings=%v", cfg, cfg.Warnings)
	}
	if (&Config{}).HolderEnabledEffective() {
		t.Fatal("zero-value config must default holder off")
	}
	ini := "[hub]\nholder_enabled=true\n" +
		"holder_handshake_timeout_secs=7\n" +
		"holder_drain_timeout_secs=30\n"
	if err := writeTestINI(dir, ini); err != nil {
		t.Fatal(err)
	}
	cfg = Load()
	if !cfg.HolderEnabledEffective() ||
		cfg.HolderHandshakeTimeoutEffective() != 7 ||
		cfg.HolderDrainTimeoutEffective() != 30 {
		t.Fatalf("holder ini: %+v", cfg)
	}
	// env wins over ini, both ways
	t.Setenv("LAPLAYA_HOLDER_ENABLED", "false")
	if Load().HolderEnabledEffective() {
		t.Fatal("env holder_enabled=false must win over ini")
	}
	t.Setenv("LAPLAYA_HOLDER_ENABLED", "true")
	t.Setenv("LAPLAYA_HOLDER_DRAIN_TIMEOUT_SECS", "3")
	cfg = Load()
	if !cfg.HolderEnabledEffective() ||
		cfg.HolderDrainTimeoutEffective() != 3 {
		t.Fatalf("holder env: %+v", cfg)
	}
	// invalid bool = off + warning; invalid timeout = default
	t.Setenv("LAPLAYA_HOLDER_ENABLED", "maybe")
	t.Setenv("LAPLAYA_HOLDER_DRAIN_TIMEOUT_SECS", "-1")
	cfg = Load()
	if cfg.HolderEnabledEffective() ||
		cfg.HolderDrainTimeoutEffective() != 10 ||
		len(cfg.Warnings) != 2 {
		t.Fatalf("holder invalid fallback: %+v warnings=%v",
			cfg, cfg.Warnings)
	}
}

// Process split (docs/hot-swap.md slice 3): same shape --
// default off, ini/env opt-in, invalid = off + warning;
// brain path empty = own exe.
func TestHolderProcessSplitConfig(t *testing.T) {
	dir := t.TempDir()
	t.Setenv("LAPLAYA_DIR", dir)
	cfg := Load()
	if cfg.HolderProcessSplitEffective() ||
		cfg.HolderBrainPathEffective() != "" ||
		len(cfg.Warnings) != 0 {
		t.Fatalf("split defaults: %+v warnings=%v",
			cfg, cfg.Warnings)
	}
	if (&Config{}).HolderProcessSplitEffective() ||
		(&Config{}).HolderBrainPathEffective() != "" {
		t.Fatal("zero-value config must default split off, own exe")
	}
	ini := "[hub]\nholder_enabled=true\n" +
		"holder_process_split=true\n" +
		"holder_brain_path=C:\\staged\\laplaya-next.exe\n"
	if err := writeTestINI(dir, ini); err != nil {
		t.Fatal(err)
	}
	cfg = Load()
	if !cfg.HolderProcessSplitEffective() ||
		cfg.HolderBrainPathEffective() !=
			`C:\staged\laplaya-next.exe` {
		t.Fatalf("split ini: %+v", cfg)
	}
	// env wins over ini, both ways
	t.Setenv("LAPLAYA_HOLDER_PROCESS_SPLIT", "false")
	t.Setenv("LAPLAYA_HOLDER_BRAIN_PATH", "/tmp/brain-next")
	cfg = Load()
	if cfg.HolderProcessSplitEffective() ||
		cfg.HolderBrainPathEffective() != "/tmp/brain-next" {
		t.Fatalf("split env: %+v", cfg)
	}
	t.Setenv("LAPLAYA_HOLDER_PROCESS_SPLIT", "true")
	if !Load().HolderProcessSplitEffective() {
		t.Fatal("env holder_process_split=true must win")
	}
	// invalid bool = off + warning, never a half-split
	t.Setenv("LAPLAYA_HOLDER_PROCESS_SPLIT", "maybe")
	cfg = Load()
	if cfg.HolderProcessSplitEffective() ||
		len(cfg.Warnings) != 1 {
		t.Fatalf("split invalid fallback: %+v warnings=%v",
			cfg, cfg.Warnings)
	}
}
