package config

import (
	"os"
	"path/filepath"
	"testing"
)

func writeTestINI(dir, text string) error {
	return os.WriteFile(filepath.Join(dir,
		"laplaya-remote.ini"), []byte(text), 0o644)
}

func TestDeriveBasesAllForms(t *testing.T) {
	cases := []struct{ apiIn, webIn, web, api string }{
		{"", "", "https://tunes.casuconsulto.click", "https://api.casuconsulto.click/player"},
		{"", "https://x.example/", "https://x.example", "https://x.example/api/player"},
		{"https://api.example", "", "https://api.example", "https://api.example/api/player"},
		{"https://api.example/api", "", "https://api.example", "https://api.example/api/player"},
		{"https://api.example/api/player/", "", "https://api.example", "https://api.example/api/player"},
		{"https://api.casuconsulto.click/player", "", "https://api.casuconsulto.click", "https://api.casuconsulto.click/player"},
		{"https://api.example/player", "https://x.example", "https://x.example", "https://api.example/player"},
		{"https://api.example", "https://x.example", "https://x.example", "https://api.example/api/player"},
	}
	for _, c := range cases {
		web, api := DeriveBases(c.apiIn, c.webIn)
		if web != c.web || api != c.api {
			t.Errorf("DeriveBases(%q,%q)=(%q,%q) want (%q,%q)", c.apiIn, c.webIn, web, api, c.web, c.api)
		}
		// health url must never double-path
		if api+"/health" == "https://api.casuconsulto.click/player/player/health" {
			t.Errorf("double path for %q", c.apiIn)
		}
	}
}

func TestINIParse(t *testing.T) {
	m := ParseINI("[config]\napi_base_url=https://api.example/player\n; c\n[auth]\ntoken=abc\n")
	if m[[2]string{"config", "api_base_url"}] != "https://api.example/player" {
		t.Fatal(m)
	}
	if m[[2]string{"auth", "token"}] != "abc" {
		t.Fatal(m)
	}
}

func TestKnobsDefaultsIniEnvInvalid(t *testing.T) {
	dir := t.TempDir()
	t.Setenv("LAPLAYA_DIR", dir)
	cfg := Load()
	if cfg.ApprovalDefaultVetoEffective() != 120 ||
		cfg.APITimeoutSecsEffective() != 15 ||
		cfg.StreamTimeoutSecsEffective() != 10 ||
		cfg.VolumeEffective() != 0.8 ||
		cfg.CrossfadeSecsEffective() != 4 ||
		len(cfg.Warnings) != 0 {
		t.Fatalf("defaults: %+v warnings=%v", cfg, cfg.Warnings)
	}
	ini := "[approval]\ndefault_veto_secs=45\n" +
		"[config]\napi_timeout_secs=3\nstream_timeout_secs=4\n" +
		"[state]\nvolume=0.35\n" +
		"[audio]\ncrossfade_on=1\ncrossfade_secs=6.5\n"
	if err := writeTestINI(dir, ini); err != nil {
		t.Fatal(err)
	}
	cfg = Load()
	if cfg.ApprovalDefaultVetoEffective() != 45 ||
		cfg.APITimeoutSecsEffective() != 3 ||
		cfg.StreamTimeoutSecsEffective() != 4 ||
		cfg.VolumeEffective() != 0.35 ||
		!cfg.CrossfadeOn || cfg.CrossfadeSecsEffective() != 6.5 {
		t.Fatalf("ini knobs: %+v", cfg)
	}
	t.Setenv("LAPLAYA_VOLUME", "0.5")
	if got := Load().VolumeEffective(); got != 0.5 {
		t.Fatalf("env volume %v", got)
	}
	t.Setenv("LAPLAYA_VOLUME", "")
	if err := writeTestINI(dir,
		"[approval]\ndefault_veto_secs=-5\n[state]\nvolume=2\n"); err != nil {
		t.Fatal(err)
	}
	cfg = Load()
	if cfg.ApprovalDefaultVetoEffective() != 120 ||
		cfg.VolumeEffective() != 0.8 ||
		len(cfg.Warnings) != 2 {
		t.Fatalf("invalid fallback: %+v warnings=%v",
			cfg, cfg.Warnings)
	}
}

func TestPhoneApprovalConfig(t *testing.T) {
	dir := t.TempDir()
	t.Setenv("LAPLAYA_DIR", dir)
	// defaults: push on, documented relay/approve urls.
	// zero-value Config literal behaves the same.
	cfg := Load()
	if !cfg.ApprovalPhonePushEffective() ||
		cfg.ApprovalPhoneRelayURLEffective() != DefaultPhoneRelayURL ||
		cfg.ApprovalPhoneApproveURLEffective() != DefaultPhoneApproveURL ||
		DefaultPhoneRelayURL != "https://mcp.casuconsulto.click/deck-cards/v1" ||
		DefaultPhoneApproveURL != "https://approve.casuconsulto.click" {
		t.Fatalf("phone defaults: %+v", cfg)
	}
	if !(&Config{}).ApprovalPhonePushEffective() {
		t.Fatal("zero-value config must default phone_push on")
	}
	ini := "[approval]\nphone_push=false\n" +
		"phone_relay_url=https://relay.example/deck/v1/\n" +
		"phone_approve_url=https://approve.example/\n"
	if err := writeTestINI(dir, ini); err != nil {
		t.Fatal(err)
	}
	cfg = Load()
	if cfg.ApprovalPhonePushEffective() ||
		cfg.ApprovalPhoneRelayURLEffective() != "https://relay.example/deck/v1" ||
		cfg.ApprovalPhoneApproveURLEffective() != "https://approve.example" {
		t.Fatalf("phone ini: %+v", cfg)
	}
	// env wins over ini
	t.Setenv("LAPLAYA_APPROVAL_PHONE_PUSH", "true")
	t.Setenv("LAPLAYA_APPROVAL_PHONE_RELAY_URL",
		"https://env.example/deck")
	t.Setenv("LAPLAYA_APPROVAL_PHONE_APPROVE_URL",
		"https://env-approve.example")
	cfg = Load()
	if !cfg.ApprovalPhonePushEffective() ||
		cfg.ApprovalPhoneRelayURLEffective() != "https://env.example/deck" ||
		cfg.ApprovalPhoneApproveURLEffective() != "https://env-approve.example" {
		t.Fatalf("phone env overlay: %+v", cfg)
	}
	// invalid bool falls back to default true, with warning
	t.Setenv("LAPLAYA_APPROVAL_PHONE_PUSH", "maybe")
	cfg = Load()
	if !cfg.ApprovalPhonePushEffective() ||
		len(cfg.Warnings) != 1 {
		t.Fatalf("invalid phone_push: %+v warnings=%v",
			cfg, cfg.Warnings)
	}
}

func TestCastConfig(t *testing.T) {
	dir := t.TempDir()
	t.Setenv("LAPLAYA_DIR", dir)
	// defaults: enabled, discovery (no ip/device),
	// media assistant channel-store id. zero-value
	// Config literal behaves the same.
	cfg := Load()
	if !cfg.CastEnabledEffective() || cfg.CastIP != "" ||
		cfg.CastDevice != "" ||
		cfg.CastMediaAssistantIDEffective() != "782875" {
		t.Fatalf("cast defaults: %+v", cfg)
	}
	if !(&Config{}).CastEnabledEffective() {
		t.Fatal("zero-value config must default cast on")
	}
	ini := "[cast]\nenabled=false\ndevice=TESTSERIAL\n" +
		"ip=192.168.1.50\nmedia_assistant_id=dev\n"
	if err := writeTestINI(dir, ini); err != nil {
		t.Fatal(err)
	}
	cfg = Load()
	if cfg.CastEnabledEffective() ||
		cfg.CastDevice != "TESTSERIAL" ||
		cfg.CastIP != "192.168.1.50" ||
		cfg.CastMediaAssistantIDEffective() != "dev" {
		t.Fatalf("cast ini: %+v", cfg)
	}
	// env wins over ini
	t.Setenv("LAPLAYA_CAST_ENABLED", "true")
	t.Setenv("LAPLAYA_CAST_IP", "10.0.0.9")
	cfg = Load()
	if !cfg.CastEnabledEffective() ||
		cfg.CastIP != "10.0.0.9" {
		t.Fatalf("cast env overlay: %+v", cfg)
	}
}
