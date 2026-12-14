package daemon

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"laplaya/internal/config"
)

func lifecycleCfg(t *testing.T) *config.Config {
	t.Helper()
	return &config.Config{CacheDir: t.TempDir(), ControlPort: 47831}
}

func TestBootRecordCleanVsUnclean(t *testing.T) {
	cfg := lifecycleCfg(t)
	if previousBootVerdict(readBootRecord(cfg)) != "none" {
		t.Fatal("no record = none")
	}
	// open record (daemon vanished): unclean
	writeBootRecord(cfg, &bootRecord{BootID: "1-1", PID: 1,
		Reason: "wpf-autolaunch", StartedAt: "2026-12-14T18:00:00.000Z",
		LastSeenAt: "2026-12-14T18:05:00.000Z"})
	if previousBootVerdict(readBootRecord(cfg)) != "unclean" {
		t.Fatal("open record must read unclean (crash/kill/power)")
	}
	rt := &runtime{cfg: cfg, t0: time.Now().Add(-90 * time.Second),
		st: &state{bootID: "2-2"}}
	rt.recordBoot()
	if rt.boot.Reason == "" || readBootRecord(cfg).BootID != "2-2" {
		t.Fatal("recordBoot must stamp new boot")
	}
	rt.recordExit("protocol-shutdown:wpf-stop")
	rec := readBootRecord(cfg)
	if previousBootVerdict(rec) != "clean" ||
		rec.ExitReason != "protocol-shutdown:wpf-stop" ||
		rec.UptimeSecs < 89 {
		t.Fatalf("exit record wrong: %+v", rec)
	}
	// idempotent: second recordExit must not rewrite
	rt.recordExit("panic:main-loop")
	if readBootRecord(cfg).ExitReason != "protocol-shutdown:wpf-stop" {
		t.Fatal("recordExit must land exactly once")
	}
	hist, _ := os.ReadFile(filepath.Join(cfg.CacheDir,
		"laplaya-daemon-boots.jsonl"))
	for _, want := range []string{`"event":"previous-unclean"`,
		`"event":"boot"`, `"event":"exit"`, `"uptime_secs":90`} {
		if !strings.Contains(string(hist), want) {
			t.Fatalf("history missing %s:\n%s", want, hist)
		}
	}
}

func TestDuplicateSpawnDoesNotClobberBootRecord(t *testing.T) {
	cfg := lifecycleCfg(t)
	writeBootRecord(cfg, &bootRecord{BootID: "live-1", PID: 42,
		Reason: "wpf-autolaunch"})
	recordDuplicateSpawn(cfg, "dup-9", 47831,
		os.ErrExist)
	if readBootRecord(cfg).BootID != "live-1" {
		t.Fatal("duplicate spawn overwrote the live daemon's record")
	}
	hist, _ := os.ReadFile(bootHistoryPath(cfg))
	if !strings.Contains(string(hist), `"event":"duplicate-spawn"`) {
		t.Fatalf("duplicate event missing:\n%s", hist)
	}
}

func TestBootReasonEnv(t *testing.T) {
	t.Setenv("LAPLAYA_BOOT_REASON", "wpf-restart")
	t.Setenv("LAPLAYA_SPAWNED_BY", "wpf")
	if r, by := bootReason(); r != "wpf-restart" || by != "wpf" {
		t.Fatalf("env reason lost: %s %s", r, by)
	}
	t.Setenv("LAPLAYA_BOOT_REASON", "")
	t.Setenv("LAPLAYA_SPAWNED_BY", "")
	if r, by := bootReason(); r != "manual" || by != "manual" {
		t.Fatalf("bare launch must read manual: %s %s", r, by)
	}
}
