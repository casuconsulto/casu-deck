package logia

import (
	"fmt"
	"os"
	"path/filepath"
	"sync"
	"testing"
)

// holder + brain both open the sink when
// holder_process_split is on (both run daemon Log).
// seq allocation must come from sqlite, not each
// opener's in-memory counter: two counters seeded
// from the same max(seq) collide on the primary
// key and entries spill to the emergency file.
func TestTwoOpenersSeqUnique(t *testing.T) {
	dir := t.TempDir()
	holder, err := Open(dir, "holder-boot")
	if err != nil {
		t.Fatal(err)
	}
	defer holder.Close()
	brain, err := Open(dir, "brain-boot")
	if err != nil {
		t.Fatal(err)
	}
	defer brain.Close()

	const per = 100
	var wg sync.WaitGroup
	for _, s := range []*Store{holder, brain} {
		wg.Add(1)
		go func(s *Store) {
			defer wg.Done()
			for i := 0; i < per; i++ {
				s.Put(Entry{Level: "info",
					Kind: "daemon",
					Message: fmt.Sprintf(
						"entry %s %d", s.bootID, i),
					Source: Source{
						Component: "daemon"}})
			}
		}(s)
	}
	wg.Wait()

	// progress collapse is one row across openers,
	// not one per opener
	holder.Put(Entry{Level: "debug", Kind: "progress",
		Message: "download 10%",
		Source:  Source{Component: "update"}})
	brain.Put(Entry{Level: "debug", Kind: "progress",
		Message: "download 90%",
		Source:  Source{Component: "update"}})

	// hash dedupe holds across openers (both ingest
	// the shell spool)
	line := `{"source":{"component":"shell"},` +
		`"level":"info","kind":"legacy",` +
		`"message":"spooled once","hash":"two-opener"}`
	if holder.IngestStructured(line) == nil {
		t.Fatal("first spool ingest dropped")
	}
	if brain.IngestStructured(line) != nil {
		t.Fatal("spool double-stored across openers")
	}

	for _, s := range []*Store{holder, brain} {
		entries, next, resync, _ :=
			s.Query(nil, false, 0)
		if resync {
			t.Fatalf("resync from %s", s.bootID)
		}
		// 2*per + 1 progress + 1 spooled
		if len(entries) != 2*per+2 {
			t.Fatalf("%s sees %d entries, want %d",
				s.bootID, len(entries), 2*per+2)
		}
		seen := map[int64]bool{}
		progress := 0
		for _, e := range entries {
			if seen[e.Seq] {
				t.Fatalf("duplicate seq %d", e.Seq)
			}
			seen[e.Seq] = true
			if e.Kind == "progress" {
				progress++
				if e.Message != "download 90%" {
					t.Fatalf("progress last-wins "+
						"lost: %q", e.Message)
				}
			}
		}
		if progress != 1 {
			t.Fatalf("progress rows %d, want 1",
				progress)
		}
		if next.Seq != int64(2*per+2) {
			t.Fatalf("%s next seq %d, want %d",
				s.bootID, next.Seq, 2*per+2)
		}
		// cursor delta from the other opener's
		// high-water mark is empty, not a resync
		delta, _, resync, _ := s.Query(&next, false, 0)
		if resync || len(delta) != 0 {
			t.Fatalf("%s delta %d resync=%v",
				s.bootID, len(delta), resync)
		}
	}

	if _, err := os.Stat(filepath.Join(dir, "logia",
		"entries-emergency.jsonl")); !os.IsNotExist(err) {
		t.Fatal("entries spilled to emergency file")
	}
}
