package daemon

// Brain-child mode proofs (docs/hot-swap.md slice 3):
// holder verbs are local-only, health binds
// version/protocol/hash/schema, drain replies then takes
// the ordinary shutdown path, inline __holder-reload says
// not-enabled with the restart fallback, and a brain
// child's status block names role brain + generation.

import (
	"os"
	"path/filepath"
	"testing"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/holder"
)

func TestHolderHealthFieldsLocalOnly(t *testing.T) {
	rt := holderTestRuntime(t, false)
	exit, resp := rt.apply(Cmd{Cmd: "__holder-health"})
	if exit || resp["ok"] != true ||
		resp["version"] != "go-daemon" ||
		resp["protocol"] != holder.ProtocolVersion ||
		resp["state_schema"] != holder.StateSchemaVersion ||
		resp["config_hash"] != holder.ConfigHash(rt.cfg) {
		t.Fatalf("health: exit=%v resp=%v", exit, resp)
	}
	for _, origin := range []string{"remote", "mcp",
		"local-approved"} {
		for _, cmd := range []string{"__holder-health",
			"__holder-drain", "__holder-reload"} {
			_, resp := rt.apply(Cmd{Cmd: cmd, Origin: origin})
			if resp["ok"] != false {
				t.Fatalf("%s origin %s must refuse: %v",
					cmd, origin, resp)
			}
		}
	}
}

func TestHolderReloadInlineNotEnabledRestartFallback(t *testing.T) {
	rt := holderTestRuntime(t, false)
	exit, resp := rt.apply(Cmd{Cmd: "__holder-reload",
		Origin: "local"})
	if exit || resp["ok"] != false ||
		resp["error"] != "holder process split not enabled" ||
		resp["fallback"] != "restart" {
		t.Fatalf("inline reload: exit=%v resp=%v", exit, resp)
	}
}

func TestHolderDrainRepliesThenShutdown(t *testing.T) {
	old := holderDrainReplyGrace
	holderDrainReplyGrace = time.Millisecond
	defer func() { holderDrainReplyGrace = old }()
	rt := holderTestRuntime(t, false)
	exit, resp := rt.apply(Cmd{Cmd: "__holder-drain"})
	if exit || resp["ok"] != true || resp["draining"] != true {
		t.Fatalf("drain reply: exit=%v resp=%v", exit, resp)
	}
	if rt.st.exitReason != "holder-drain" {
		t.Fatalf("exitReason: %q", rt.st.exitReason)
	}
	select {
	case c := <-rt.cmds:
		if c.Cmd != "shutdown" {
			t.Fatalf("drain enqueued %q, want shutdown", c.Cmd)
		}
		// the enqueued shutdown takes the ordinary exit
		// path (flush snapshot in Run's loop)
		if exit, _ := rt.apply(c); !exit {
			t.Fatal("enqueued shutdown must exit")
		}
	case <-time.After(2 * time.Second):
		t.Fatal("drain never enqueued shutdown")
	}
}

func TestBrainChildEnvAndStatusBlock(t *testing.T) {
	if brainChild() {
		t.Fatal("test process is not a brain child")
	}
	t.Setenv("LAPLAYA_BRAIN_CHILD", "1")
	t.Setenv("LAPLAYA_HOLDER_GENERATION", "3")
	if !brainChild() || brainGeneration() != 3 {
		t.Fatalf("brainChild=%v gen=%d",
			brainChild(), brainGeneration())
	}
	t.Setenv("LAPLAYA_HOLDER_GENERATION", "junk")
	if brainGeneration() != 1 {
		t.Fatalf("invalid generation must default 1, got %d",
			brainGeneration())
	}
	cfg := &config.Config{CacheDir: t.TempDir()}
	st := &state{index: -1, holderGeneration: 3,
		holderConfigHash:   holder.ConfigHash(cfg),
		holderRole:         "brain",
		holderProcessSplit: true}
	block, ok := statusSnapshot(cfg, st)["holder"].(map[string]any)
	if !ok || block["enabled"] != true ||
		block["role"] != "brain" ||
		block["process_split"] != true ||
		block["generation"] != int64(3) ||
		block["protocol"] != holder.ProtocolVersion ||
		block["state_schema"] != holder.StateSchemaVersion ||
		block["config_hash"] != holder.ConfigHash(cfg) {
		t.Fatalf("brain status block: %v", block)
	}
}

// daemon exe rename (oz dec 26 2026): a configured legacy
// brain path follows to casu-daemon.exe once the legacy
// file is retired; a present legacy file stays.
func TestMigrateDaemonExePath(t *testing.T) {
	dir := t.TempDir()
	legacy := filepath.Join(dir, "laplaya.exe")
	renamed := filepath.Join(dir, "casu-daemon.exe")
	if got := migrateDaemonExePath(legacy); got != legacy {
		t.Fatalf("no sibling: %q", got)
	}
	if err := os.WriteFile(renamed, []byte("x"), 0o644); err != nil {
		t.Fatal(err)
	}
	if got := migrateDaemonExePath(legacy); got != renamed {
		t.Fatalf("retired legacy: %q", got)
	}
	if err := os.WriteFile(legacy, []byte("x"), 0o644); err != nil {
		t.Fatal(err)
	}
	if got := migrateDaemonExePath(legacy); got != legacy {
		t.Fatalf("legacy present: %q", got)
	}
	other := filepath.Join(dir, "custom.exe")
	if got := migrateDaemonExePath(other); got != other {
		t.Fatalf("custom name: %q", got)
	}
}
