package daemon

import (
	"os"
	"path/filepath"
	"testing"

	"laplaya/internal/config"
)

// viewer verb: local query returns the tail window
// (shell spool ingested first), cursor delta + dead
// boot resync ride the same contract, mcp refused.
func TestLogiaQueryVerb(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir()}
	rt := testRuntime(cfg)
	rt.st.bootID = "boot-1"
	dir := filepath.Join(cfg.CacheDir, "logia")
	if err := os.MkdirAll(dir, 0o755); err != nil {
		t.Fatal(err)
	}
	spool := `{"v":1,"source":{"component":"shell","module":"la.logos"},"level":"error","kind":"toast","message":"toast shown asr failed","hash":"vq1"}` + "\n"
	if err := os.WriteFile(filepath.Join(dir,
		"spool-shell.jsonl"), []byte(spool), 0o644); err != nil {
		t.Fatal(err)
	}
	_, resp := rt.apply(Cmd{Cmd: "logia-query",
		Args: []byte(`{"limit":10}`)})
	entries, _ := resp["entries"].([]any)
	if resp["ok"] != true || len(entries) != 1 {
		t.Fatalf("resp %v", resp)
	}
	e, _ := entries[0].(map[string]any)
	if e["kind"] != "toast" {
		t.Fatalf("entry %v", e)
	}
	next, _ := resp["next_cursor"].(map[string]any)
	if next["boot_id"] != "boot-1" || next["seq"] != int64(1) {
		t.Fatalf("next_cursor %v", next)
	}
	// cursor delta: nothing newer
	_, resp = rt.apply(Cmd{Cmd: "logia-query",
		Args: []byte(`{"cursor":{"boot_id":"boot-1","seq":1}}`)})
	if entries, _ := resp["entries"].([]any); len(entries) != 0 {
		t.Fatalf("delta %v", resp)
	}
	// dead boot: named resync, entries still served
	_, resp = rt.apply(Cmd{Cmd: "logia-query",
		Args: []byte(`{"cursor":{"boot_id":"dead","seq":0}}`)})
	if resp["resync"] != true {
		t.Fatalf("resync %v", resp)
	}
	// fts q
	_, resp = rt.apply(Cmd{Cmd: "logia-query",
		Args: []byte(`{"q":"asr"}`)})
	if entries, _ := resp["entries"].([]any); len(entries) != 1 {
		t.Fatalf("fts %v", resp)
	}
	// mcp refused by name
	_, resp = rt.apply(Cmd{Cmd: "logia-query",
		Origin: "mcp", Args: []byte(`{}`)})
	if resp["ok"] != false {
		t.Fatalf("mcp not refused %v", resp)
	}
}
