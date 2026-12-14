package daemon

// oz dec 14 2026 flicker round 3 + 401 spam: a retired ps1
// daemon was still running beside the go daemon, writing
// empty laplaya-status.json ~1/s and polling the api with a
// dead token every 2s. defenses pinned here: protocol status
// verb (socket read, uncontested), auth_state surfaced,
// empty queue loads never replace a live queue, daemon lock
// marker for the ps1 retirement guard.

import (
	"os"
	"path/filepath"
	"testing"

	"laplaya/internal/audio"
	"laplaya/internal/config"
	"laplaya/internal/eq"
	"laplaya/internal/player"
)

func foreignTestRuntime(cfg *config.Config) *runtime {
	st := &state{index: 0, playing: true, repeat: "off",
		phase: "running", library: map[string]player.Track{},
		queue: []player.Track{
			{ID: "1", Title: "one", Artist: "a"},
			{ID: "2", Title: "two", Artist: "b"},
		}}
	return &runtime{cfg: cfg, st: st,
		mixer: audio.NewHeadless(eq.Default())}
}

func TestStatusVerbAndAuthState(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir()}
	rt := foreignTestRuntime(cfg)
	_, resp := rt.apply(Cmd{Cmd: "status"})
	if resp["title"] != "one" || resp["state"] != "playing" {
		t.Fatalf("status verb wrong: %v", resp)
	}
	if resp["auth_state"] != "none" {
		t.Fatalf("no token should be auth_state=none: %v", resp)
	}
	if resp["engine"] != "go" || resp["boot_id"] == "" ||
		resp["boot_id"] == nil {
		t.Fatalf("status must stamp engine/boot_id: %v", resp)
	}
	cfg.Token = "tok"
	if got := authStateOf(cfg, rt.st); got != "unknown" {
		t.Fatalf("fresh token auth_state=%q want unknown", got)
	}
	rt.handleEvent(event{kind: "auth", status: 401})
	if got := authStateOf(cfg, rt.st); got != "expired" {
		t.Fatalf("401 auth_state=%q want expired", got)
	}
	// heartbeat is quiet while expired
	rt.requestHeartbeat()
	if rt.st.heartbeatPending {
		t.Fatal("heartbeat must not fire while auth expired")
	}
	// set-token resets to unknown (poll resumes immediately:
	// pollLoop keys its 5m 401 backoff to the old token)
	rt.apply(Cmd{Cmd: "set-token",
		Args: []byte(`{"token":"fresh"}`)})
	if got := authStateOf(cfg, rt.st); got != "unknown" {
		t.Fatalf("set-token auth_state=%q want unknown", got)
	}
	if auth401Backoff < 60*1000000000 {
		t.Fatal("401 backoff must be minutes, not seconds")
	}
}

func TestEmptyQueueLoadKeepsLiveQueue(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir()}
	rt := foreignTestRuntime(cfg)
	rt.replaceQueue(nil, "ghost playlist", true, 0)
	if len(rt.st.queue) != 2 || rt.st.current() == nil ||
		rt.st.current().Title != "one" {
		t.Fatalf("empty load clobbered live queue: %+v", rt.st.queue)
	}
	// empty load on an empty queue is still empty, honestly
	rt.st.queue = nil
	rt.st.index = -1
	rt.replaceQueue(nil, "ghost", true, 0)
	if len(rt.st.queue) != 0 || rt.st.index != -1 {
		t.Fatalf("empty-on-empty wrong: %+v", rt.st.queue)
	}
}

func TestDaemonLockMarker(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir()}
	rt := foreignTestRuntime(cfg)
	rt.st.bootID = "boot-test"
	writeDaemonLock(cfg, rt.st)
	if _, err := os.Stat(filepath.Join(cfg.CacheDir,
		"laplaya-daemon.lock")); err != nil {
		t.Fatal("lock marker missing:", err)
	}
	removeDaemonLock(cfg, rt.st)
	if _, err := os.Stat(daemonLockPath(cfg)); !os.IsNotExist(err) {
		t.Fatal("lock marker not removed on clean exit")
	}
	// another boot's lock is not ours to remove
	writeDaemonLock(cfg, rt.st)
	other := &state{bootID: "boot-other"}
	removeDaemonLock(cfg, other)
	if _, err := os.Stat(daemonLockPath(cfg)); err != nil {
		t.Fatal("removed another daemon's lock")
	}
}
