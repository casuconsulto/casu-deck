package daemon

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"laplaya/internal/config"
)

func TestFailureLogThrottlesAndRecovers(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir()}
	f := &failureLog{
		window:     time.Hour,
		lastLogged: map[string]time.Time{},
		suppressed: map[string]int{},
		failing:    map[string]bool{},
	}
	f.fail(cfg, "heartbeat", "heartbeat failed: timeout")
	f.fail(cfg, "heartbeat", "heartbeat failed: timeout")
	f.fail(cfg, "heartbeat", "heartbeat failed: timeout")
	f.ok(cfg, "heartbeat")
	f.ok(cfg, "heartbeat") // no double recovery line
	b, err := os.ReadFile(filepath.Join(cfg.CacheDir, "laplaya-daemon.log"))
	if err != nil {
		t.Fatal(err)
	}
	log := string(b)
	if n := strings.Count(log, "heartbeat failed"); n != 1 {
		t.Fatalf("expected 1 failure line, got %d:\n%s", n, log)
	}
	if !strings.Contains(log, "heartbeat recovered (+2 failures suppressed)") {
		t.Fatalf("missing recovery line:\n%s", log)
	}
}
