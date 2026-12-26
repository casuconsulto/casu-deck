package logia

import (
	"time"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func open(t *testing.T) *Store {
	t.Helper()
	s, err := Open(t.TempDir(), "boot-1")
	if err != nil {
		t.Fatal(err)
	}
	return s
}

// founding acceptance: module error toast shown on screen
// is returned by a diagnostics cursor poll.
func TestToastFounding(t *testing.T) {
	s := open(t)
	s.IngestLine("wpf", `[2026-12-26 00:02:00] toast shown kind=error route= title="la.logos" body="asr worker failed" origin=la.logos`)
	entries, next, resync, _ := s.Query(nil, true, 50)
	if resync || len(entries) != 1 {
		t.Fatalf("entries=%v resync=%v", entries, resync)
	}
	e := entries[0]
	if e.Kind != "toast" || e.Level != "error" ||
		e.Source.Module != "la.logos" {
		t.Fatalf("bad entry %+v", e)
	}
	// cursor delta: nothing newer
	entries, _, _, _ = s.Query(&next, true, 50)
	if len(entries) != 0 {
		t.Fatalf("delta not empty %v", entries)
	}
}

func TestProgressFloodCrashSurvives(t *testing.T) {
	s := open(t)
	s.IngestLine("wpf", "[2026-12-26 00:00:00] shell crash fatal")
	for i := 0; i < 500; i++ {
		s.IngestLine("update",
			fmt.Sprintf("[2026-12-26 00:01:%02d] download shell %d%%", i%60, i%100))
	}
	entries, _, _, _ := s.Query(nil, true, 50)
	if len(entries) != 1 || entries[0].Kind != "legacy" {
		t.Fatalf("crash evicted: %v", entries)
	}
	all, _, _, _ := s.Query(nil, false, 0)
	progress := 0
	for _, e := range all {
		if e.Kind == "progress" {
			progress++
		}
	}
	if progress != 1 {
		t.Fatalf("progress not collapsed: %d", progress)
	}
}

func TestTwinDedupeAndDeadBoot(t *testing.T) {
	s := open(t)
	line := "[2026-12-26T01:00:00.000Z] daemon error boom"
	if s.IngestLine("daemon", line) == nil {
		t.Fatal("first twin dropped")
	}
	if s.IngestLine("daemon_stderr", line) != nil {
		t.Fatal("twin not deduped")
	}
	if s.IngestLine("daemon", line) != nil {
		t.Fatal("re-tail not deduped")
	}
	_, _, resync, _ := s.Query(
		&Cursor{BootID: "dead-boot", Seq: 0}, false, 50)
	if !resync {
		t.Fatal("dead boot not named resync")
	}
}

func TestBlobAndReopen(t *testing.T) {
	dir := t.TempDir()
	s, _ := Open(dir, "b1")
	h := s.Blob([]byte("dump-bytes"))
	if len(h) != 64 {
		t.Fatalf("hash %s", h)
	}
	s.IngestLine("daemon", "[2026-12-26T01:00:00.000Z] hello")
	s2, err := Open(dir, "b2")
	if err != nil {
		t.Fatal(err)
	}
	entries, next, _, _ := s2.Query(nil, false, 50)
	if len(entries) != 1 || next.Seq != 1 {
		t.Fatalf("reopen lost entries %v next=%+v", entries, next)
	}
}

// dispatch acceptance: handled + unresolved resolutions
// are kind=dispatch entries returned by cursor poll;
// unresolved is error-level, handled is not.
func TestDispatchHandledUnresolvedCursor(t *testing.T) {
	s := open(t)
	s.IngestLine("wpf", `[2026-12-26 02:26:00] dispatch action=logos-hold owner=la.logos handler=la.logos/gen7 outcome=handled duration_ms=3 correlation_id=act-abc`)
	s.IngestLine("wpf", `[2026-12-26 02:26:01] dispatch action=nope-hold owner=none handler=none outcome=unresolved duration_ms=0 correlation_id=act-def`)
	entries, next, resync, _ := s.Query(nil, false, 50)
	if resync || len(entries) != 2 {
		t.Fatalf("entries=%v resync=%v", entries, resync)
	}
	h, u := entries[0], entries[1]
	if h.Kind != "dispatch" || h.Level != "info" ||
		h.Source.Module != "la.logos" ||
		h.CorrelationID != "act-abc" ||
		h.Fields["outcome"] != "handled" ||
		h.Fields["handler"] != "la.logos/gen7" {
		t.Fatalf("handled entry %+v", h)
	}
	if u.Kind != "dispatch" || u.Level != "error" ||
		u.Fields["outcome"] != "unresolved" ||
		u.Fields["action"] != "nope-hold" {
		t.Fatalf("unresolved entry %+v", u)
	}
	errs, _, _, _ := s.Query(nil, true, 50)
	if len(errs) != 1 || errs[0].Seq != u.Seq {
		t.Fatalf("errors-only %v", errs)
	}
	delta, _, _, _ := s.Query(&next, false, 50)
	if len(delta) != 0 {
		t.Fatalf("cursor delta not empty %v", delta)
	}
}

func TestSlice2LibraryRouting(t *testing.T) {
	s, _ := Open(t.TempDir(), "b1")
	routed := make(chan Entry, 10)
	s.OnRoute = func(e Entry) { routed <- e }
	lg := s.Logger(Source{Component: "daemon", Module: "la.x"})
	lg.Test("hello")
	lg.Error("x.fail", "boom", nil)
	lg.Error("x.fail", "boom", nil) // dedupe window
	lg.Info("toast", "shown", nil)
	e := s.IngestSidecarLine("la.y", "stdout", "plain line")
	if e.Kind != "stdout" || e.Source.Module != "la.y" {
		t.Fatalf("sidecar tag %+v", e)
	}
	// routeLocked dispatches OnRoute on its own
	// goroutine: wait bounded, never select-default
	// (that read "no route" whenever the scheduler
	// had not run it yet -- flaky ci, dec 26)
	select {
	case r := <-routed:
		if r.Message != "boom" {
			t.Fatalf("routed %+v", r)
		}
	case <-time.After(5 * time.Second):
		t.Fatal("no route")
	}
	select {
	case r := <-routed:
		t.Fatalf("dedupe failed %+v", r)
	default:
	}
	entries, _, _, _ := s.Query(nil, false, 0)
	foundTest := false
	for _, en := range entries {
		if en.Kind == "test" && en.Source.Module == "la.x" {
			foundTest = true
		}
	}
	if !foundTest {
		t.Fatal("kind:test not tagged")
	}
}

// slice 4: structured producer spool (shell) ingests with
// typed fields intact, dedupes on re-read, malformed
// lines store named instead of vanishing.
func TestSlice4StructuredSpool(t *testing.T) {
	s, _ := Open(t.TempDir(), "b1")
	line := `{"v":1,"ts":"2026-12-26T12:00:00.000Z",` +
		`"source":{"component":"shell","module":"la.logos",` +
		`"generation":7,"boot_id":"","pid":42},` +
		`"level":"error","kind":"toast",` +
		`"message":"toast shown kind=error",` +
		`"fields":{"toast_kind":"error","title":"la.logos"},` +
		`"correlation_id":"act-1","hash":"abc123"}`
	e := s.IngestStructured(line)
	if e == nil || e.Kind != "toast" ||
		e.Source.Module != "la.logos" ||
		e.Source.Generation != 7 ||
		e.Fields["toast_kind"] != "error" ||
		e.CorrelationID != "act-1" || e.Seq == 0 {
		t.Fatalf("structured entry %+v", e)
	}
	if s.IngestStructured(line) != nil {
		t.Fatal("spool re-read double-stored")
	}
	bad := s.IngestStructured("not json at all")
	if bad == nil || bad.Kind != "spool-malformed" ||
		bad.Level != "warn" {
		t.Fatalf("malformed %+v", bad)
	}
	if s.IngestStructured("not json at all") != nil {
		t.Fatal("malformed re-read double-stored")
	}
	errs, _, _, _ := s.Query(nil, true, 50)
	if len(errs) != 1 || errs[0].Kind != "toast" {
		t.Fatalf("errors-only %+v", errs)
	}
	if InferLevel("download 43% 12mb/") != "debug" ||
		InferLevel("api timeout") != "error" ||
		InferLevel("all quiet") != "info" {
		t.Fatal("infer level")
	}
}

// sqlite store: WAL on, indexes + FTS5 present, FTS
// search finds by message term and follows progress
// collapse updates, unknown extension keys survive
// raw round-trip through MarshalJSON.
func TestSqliteStoreShape(t *testing.T) {
	s := open(t)
	defer s.Close()
	var mode string
	if err := s.db.QueryRow(
		`PRAGMA journal_mode`).Scan(&mode); err != nil ||
		mode != "wal" {
		t.Fatalf("journal_mode=%q err=%v", mode, err)
	}
	for _, idx := range []string{"entries_ts",
		"entries_source", "entries_module",
		"entries_level", "entries_kind"} {
		var n int
		_ = s.db.QueryRow(`SELECT count(*) FROM
			sqlite_master WHERE type='index'
			AND name=?`, idx).Scan(&n)
		if n != 1 {
			t.Fatalf("index %s missing", idx)
		}
	}
	s.IngestStructured(`{"v":1,"source":{"component":"shell",` +
		`"module":"la.logos","version":"0.2.0+build.15"},` +
		`"level":"error","kind":"asr.take-failed",` +
		`"message":"transcription failed audio kept",` +
		`"objects":[{"type":"logos.take-record",` +
		`"schema_version":3,"summary":"take t-881"}],` +
		`"future_key":{"nested":true},"hash":"h-fts"}`)
	hits, err := s.Search("transcription", 10)
	if err != nil || len(hits) != 1 {
		t.Fatalf("fts hits=%v err=%v", hits, err)
	}
	raw := string(mustJSON(t, hits[0]))
	for _, want := range []string{`"future_key"`,
		`"logos.take-record"`, `"0.2.0+build.15"`} {
		if !strings.Contains(raw, want) {
			t.Fatalf("raw lost %s: %s", want, raw)
		}
	}
	// progress collapse updates the FTS row in place
	s.Put(Entry{Level: "debug", Kind: "progress",
		Message: "download alpha 10%",
		Source:  Source{Component: "update"}})
	s.Put(Entry{Level: "debug", Kind: "progress",
		Message: "download beta 90%",
		Source:  Source{Component: "update"}})
	if hits, _ := s.Search("alpha", 10); len(hits) != 0 {
		t.Fatalf("stale fts row %v", hits)
	}
	if hits, _ := s.Search("beta", 10); len(hits) != 1 {
		t.Fatalf("fts update lost %v", hits)
	}
}

func mustJSON(t *testing.T, e Entry) []byte {
	t.Helper()
	b, err := e.MarshalJSON()
	if err != nil {
		t.Fatal(err)
	}
	return b
}


// migration: entries.jsonl imports once (progress
// last-wins, malformed kept in the renamed file),
// renames aside, reopen does not double-store, and a
// seq collision with a different entry keeps both.
func TestMigrationFromJSONL(t *testing.T) {
	dir := t.TempDir()
	logiaDir := filepath.Join(dir, "logia")
	if err := os.MkdirAll(logiaDir, 0o755); err != nil {
		t.Fatal(err)
	}
	jsonl := strings.Join([]string{
		`{"v":1,"seq":1,"ts":"2026-12-26T00:00:00.000Z","ts_ingest":"2026-12-26T00:00:00.000Z","source":{"component":"daemon","boot_id":"old"},"level":"info","kind":"legacy","message":"first","hash":"aaa"}`,
		`{"v":1,"seq":2,"ts":"2026-12-26T00:01:00.000Z","ts_ingest":"2026-12-26T00:01:00.000Z","source":{"component":"update","boot_id":"old"},"level":"debug","kind":"progress","message":"download 10%"}`,
		`{"v":1,"seq":2,"ts":"2026-12-26T00:02:00.000Z","ts_ingest":"2026-12-26T00:02:00.000Z","source":{"component":"update","boot_id":"old"},"level":"debug","kind":"progress","message":"download 90%"}`,
		`not json at all`,
		`{"v":1,"seq":3,"ts":"2026-12-26T00:03:00.000Z","ts_ingest":"2026-12-26T00:03:00.000Z","source":{"component":"shell","module":"la.logos","boot_id":"old"},"level":"error","kind":"toast","message":"toast shown","hash":"bbb"}`,
	}, "\n") + "\n"
	if err := os.WriteFile(filepath.Join(logiaDir,
		"entries.jsonl"), []byte(jsonl), 0o644); err != nil {
		t.Fatal(err)
	}
	s, err := Open(dir, "boot-2")
	if err != nil {
		t.Fatal(err)
	}
	entries, next, _, _ := s.Query(nil, false, 0)
	// 3 imported + 1 migration note
	if len(entries) != 4 || next.Seq != 4 {
		t.Fatalf("migrated %d next=%+v", len(entries), next)
	}
	if entries[1].Message != "download 90%" {
		t.Fatalf("progress last-wins lost: %+v", entries[1])
	}
	if entries[3].Kind != "migration" {
		t.Fatalf("migration note missing: %+v", entries[3])
	}
	// dedupe hash survived migration
	if s.IngestStructured(
		`{"source":{"component":"shell"},"level":"error",`+
			`"kind":"toast","message":"toast shown",`+
			`"hash":"bbb"}`) != nil {
		t.Fatal("migrated hash not deduped")
	}
	if _, err := os.Stat(filepath.Join(logiaDir,
		"entries.jsonl")); !os.IsNotExist(err) {
		t.Fatal("entries.jsonl not renamed aside")
	}
	asides, _ := filepath.Glob(filepath.Join(logiaDir,
		"entries.jsonl.migrated-*"))
	if len(asides) != 1 {
		t.Fatalf("renamed aside %v", asides)
	}
	kept, _ := os.ReadFile(asides[0])
	if !strings.Contains(string(kept), "not json at all") {
		t.Fatal("malformed line dropped")
	}
	s.Close()

	// reopen: no re-import, no second migration note;
	// an old binary appending a colliding seq keeps
	// both entries.
	if err := os.WriteFile(filepath.Join(logiaDir,
		"entries.jsonl"), []byte(
		`{"v":1,"seq":1,"ts":"2026-12-26T01:00:00.000Z","ts_ingest":"2026-12-26T01:00:00.000Z","source":{"component":"daemon","boot_id":"old"},"level":"warn","kind":"legacy","message":"old binary still writing"}`+"\n"),
		0o644); err != nil {
		t.Fatal(err)
	}
	s2, err := Open(dir, "boot-3")
	if err != nil {
		t.Fatal(err)
	}
	defer s2.Close()
	entries, _, _, _ = s2.Query(nil, false, 0)
	found := 0
	for _, e := range entries {
		if e.Message == "old binary still writing" ||
			e.Message == "first" {
			found++
		}
	}
	if found != 2 {
		t.Fatalf("collision dropped an entry: %v", entries)
	}
}

// spool ingest reads only appended bytes; a partial
// trailing line waits for its newline.
func TestSpoolOffsetPartialLine(t *testing.T) {
	s := open(t)
	defer s.Close()
	path := filepath.Join(t.TempDir(), "spool.jsonl")
	line := `{"source":{"component":"shell"},"level":"info","kind":"legacy","message":"one","hash":"s1"}` + "\n"
	if err := os.WriteFile(path, []byte(line[:20]),
		0o644); err != nil {
		t.Fatal(err)
	}
	if n := s.IngestSpoolFile(path); n != 0 {
		t.Fatalf("partial line ingested %d", n)
	}
	f, _ := os.OpenFile(path, os.O_APPEND|os.O_WRONLY, 0)
	f.WriteString(line[20:])
	f.Close()
	if n := s.IngestSpoolFile(path); n != 1 {
		t.Fatalf("completed line n=%d", n)
	}
	if n := s.IngestSpoolFile(path); n != 0 {
		t.Fatalf("re-poll re-ingested %d", n)
	}
}
