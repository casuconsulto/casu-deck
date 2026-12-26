package daemon

// la.logia four-way kill test, daemon legs (spec
// error-trapping acceptance): panic a daemon module
// boundary and native-crash spool ingest, proven
// in-process. sidecar kill + module command throw
// live in the wpf core tests (the supervisor and the
// module host are shell-side); the device legs are
// named in modules/la.logia/README.md.

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"laplaya/internal/config"
)

// panic a guarded daemon boundary: one fatal
// daemon.panic entry, correctly tagged, exit marked
// panic:<where>, and a neighbouring guarded boundary
// still runs after it (no neighbour damage).
func TestKillDaemonPanicEntryAndNeighbour(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir()}
	rt := &runtime{cfg: cfg, t0: time.Now(),
		st: &state{bootID: "kill-1"}}
	rt.recordBoot()

	if !rt.guardRun("killtest-module", func() {
		panic("killtest boom")
	}) {
		t.Fatal("guardRun must report the panic")
	}
	if rec := readBootRecord(cfg); rec == nil ||
		rec.ExitReason != "panic:killtest-module" {
		t.Fatalf("exit not marked panic: %+v", rec)
	}

	// neighbour boundary unharmed
	ran := false
	if rt.guardRun("killtest-neighbour", func() {
		ran = true
	}) || !ran {
		t.Fatal("neighbour boundary damaged by panic")
	}

	store := sink(cfg, "kill-1")
	if store == nil {
		t.Fatal("sink unavailable")
	}
	entries, _, _, _ := store.Query(nil, true, 0)
	var panicEntries int
	for _, e := range entries {
		if e.Kind != "daemon.panic" {
			continue
		}
		panicEntries++
		if e.Level != "fatal" ||
			e.Source.Component != "daemon" ||
			e.Fields["where"] != "killtest-module" ||
			!strings.Contains(e.Message,
				"killtest boom") {
			t.Fatalf("panic entry mistagged: %+v", e)
		}
		if stack, _ := e.Fields["stack"].(string); stack == "" {
			t.Fatal("panic entry carries no stack")
		}
	}
	if panicEntries != 1 {
		t.Fatalf("want exactly 1 daemon.panic entry, "+
			"got %d of %d error entries",
			panicEntries, len(entries))
	}
	// human text line survives beside the entry
	b, _ := os.ReadFile(filepath.Join(cfg.CacheDir,
		"laplaya-daemon.log"))
	if !strings.Contains(string(b),
		"PANIC in killtest-module: killtest boom") {
		t.Fatalf("daemon log missing panic line:\n%s", b)
	}
}

// a plain Log panic line (any trap site that still
// logs text) lands fatal, never info.
func TestKillDaemonPanicLogLineIsFatal(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir()}
	Log(cfg, "PANIC in somewhere: text-only boom")
	store := sink(cfg, "")
	entries, _, _, _ := store.Query(nil, true, 0)
	if len(entries) != 1 ||
		entries[0].Kind != "daemon.panic" ||
		entries[0].Level != "fatal" {
		t.Fatalf("panic log line not fatal entry: %+v",
			entries)
	}
}

// native-crash leg, sink half: the shell trap
// appends a fatal shell.native-crash entry to the
// spool synchronously before dying; the next daemon
// boot ingests it on sink open (no diagnostics poll
// needed), deduped by producer hash, so the crash
// banner has a store entry with the dump name.
func TestKillNativeCrashSpoolIngestsOnBoot(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir()}
	dir := filepath.Join(cfg.CacheDir, "logia")
	if err := os.MkdirAll(dir, 0o755); err != nil {
		t.Fatal(err)
	}
	spool := filepath.Join(dir, "spool-shell.jsonl")
	line := `{"v":1,"ts":"2026-12-26T07:00:00.000Z",` +
		`"source":{"component":"shell","boot_id":"",` +
		`"pid":4242},"level":"fatal",` +
		`"kind":"shell.native-crash",` +
		`"message":"native crash: exception ` +
		`0xC0000005 at 0x1234 minidump=` +
		`casu-deck-crash-4242-20261226-070000.dmp",` +
		`"fields":{"exception_code":"0xC0000005",` +
		`"minidump":"casu-deck-crash-4242-` +
		`20261226-070000.dmp"},` +
		`"hash":"killtestnativecrash1"}` + "\n"
	if err := os.WriteFile(spool, []byte(line),
		0o644); err != nil {
		t.Fatal(err)
	}
	// sink open = next boot ingest
	store := sink(cfg, "boot-after-crash")
	if store == nil {
		t.Fatal("sink unavailable")
	}
	entries, _, _, _ := store.Query(nil, true, 0)
	if len(entries) != 1 ||
		entries[0].Kind != "shell.native-crash" ||
		entries[0].Level != "fatal" ||
		entries[0].Source.Component != "shell" ||
		!strings.Contains(entries[0].Message,
			"casu-deck-crash-4242") {
		t.Fatalf("native crash entry wrong: %+v",
			entries)
	}
	// re-ingest (diagnostics poll) never doubles it
	if n := store.IngestSpoolFile(spool); n != 0 {
		t.Fatalf("spool re-ingest stored %d dupes", n)
	}
}
