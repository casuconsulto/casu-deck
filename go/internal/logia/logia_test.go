package logia

import (
	"fmt"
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
