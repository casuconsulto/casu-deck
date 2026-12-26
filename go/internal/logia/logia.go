// la.logia (oz dec 26 2026): daemon-side log sink.
// append-only jsonl store under cache/logia, blob dir by
// hash, structured producer ingest (slice 4: daemon puts
// directly, shell spools entry json), legacy tail ingest
// only for sources not yet structured (staged updater),
// progress collapse, cursor query for diagnostics. sqlite
// is the spec store; jsonl is the substrate behind the
// same entry/cursor contract (cgo is off, no pure-go
// sqlite dep vendored yet) -- swap is internal.
package logia

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"strconv"
	"strings"
	"sync"
	"time"
)

type Source struct {
	Component  string `json:"component"`
	Module     string `json:"module,omitempty"`
	Generation int    `json:"generation,omitempty"`
	BootID     string `json:"boot_id"`
	PID        int    `json:"pid,omitempty"`
}

type Entry struct {
	V             int            `json:"v"`
	Seq           int64          `json:"seq"`
	TS            string         `json:"ts"`
	TSIngest      string         `json:"ts_ingest"`
	Source        Source         `json:"source"`
	Level         string         `json:"level"`
	Kind          string         `json:"kind"`
	Message       string         `json:"message"`
	Fields        map[string]any `json:"fields,omitempty"`
	CorrelationID string         `json:"correlation_id,omitempty"`
	Hash          string         `json:"hash,omitempty"`
}

type Cursor struct {
	BootID string `json:"boot_id"`
	Seq    int64  `json:"seq"`
}

type Store struct {
	mu       sync.Mutex
	dir      string
	bootID   string
	entries  []Entry
	byHash   map[string]bool
	progress map[string]int64 // collapse key -> seq
	nextSeq  int64
	OnRoute  func(Entry)
	routed   map[string]time.Time
}

func Open(cacheDir, bootID string) (*Store, error) {
	dir := filepath.Join(cacheDir, "logia")
	if err := os.MkdirAll(filepath.Join(dir, "blobs"), 0o755); err != nil {
		return nil, err
	}
	s := &Store{dir: dir, bootID: bootID,
		byHash: map[string]bool{}, progress: map[string]int64{},
		nextSeq: 1}
	b, err := os.ReadFile(filepath.Join(dir, "entries.jsonl"))
	if err == nil {
		bySeq := map[int64]Entry{}
		for _, line := range strings.Split(string(b), "\n") {
			if strings.TrimSpace(line) == "" {
				continue
			}
			var e Entry
			if json.Unmarshal([]byte(line), &e) != nil || e.Seq == 0 {
				continue
			}
			bySeq[e.Seq] = e // progress updates: last wins
			if e.Hash != "" {
				s.byHash[e.Hash] = true
			}
			if e.Seq >= s.nextSeq {
				s.nextSeq = e.Seq + 1
			}
		}
		for _, e := range bySeq {
			s.entries = append(s.entries, e)
		}
		sort.Slice(s.entries, func(i, j int) bool {
			return s.entries[i].Seq < s.entries[j].Seq
		})
	}
	return s, nil
}

func (s *Store) appendLocked(e Entry) {
	b, _ := json.Marshal(e)
	f, err := os.OpenFile(filepath.Join(s.dir, "entries.jsonl"),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644)
	if err == nil {
		f.Write(append(b, '\n'))
		f.Close()
	}
}

// Put assigns seq/ts_ingest and stores. progress-kind
// entries collapse onto one seq per collapse key.
func (s *Store) Put(e Entry) Entry {
	s.mu.Lock()
	defer s.mu.Unlock()
	now := time.Now().UTC().Format("2006-01-02T15:04:05.000Z")
	if e.TS == "" {
		e.TS = now
	}
	e.TSIngest = now
	e.V = 1
	if e.Source.BootID == "" {
		e.Source.BootID = s.bootID
	}
	if e.Kind == "progress" {
		key := e.Source.Component + "|" + e.Source.Module
		if seq, ok := s.progress[key]; ok {
			e.Seq = seq
			for i := range s.entries {
				if s.entries[i].Seq == seq {
					s.entries[i] = e
				}
			}
			s.appendLocked(e)
			return e
		}
		e.Seq = s.nextSeq
		s.nextSeq++
		s.progress[key] = e.Seq
	} else {
		e.Seq = s.nextSeq
		s.nextSeq++
	}
	s.entries = append(s.entries, e)
	s.routeLocked(e)
	if e.Hash != "" {
		s.byHash[e.Hash] = true
	}
	s.appendLocked(e)
	return e
}

// Blob stores bytes by hash, returns sha256 hex.
func (s *Store) Blob(b []byte) string {
	h := sha256.Sum256(b)
	hexh := hex.EncodeToString(h[:])
	_ = os.WriteFile(filepath.Join(s.dir, "blobs", hexh), b, 0o644)
	return hexh
}

var (
	tsRe       = regexp.MustCompile(`^\[([0-9]{4}-[0-9]{2}-[0-9]{2}[ T][0-9:]{8}(?:\.[0-9]+)?Z?)\]\s*(.*)$`)
	errRe      = regexp.MustCompile(`(?i)error|fail|exception|timeout|refused|crash|fatal`)
	progressRe = regexp.MustCompile(`(?i)download.*\d+%|progress.*\d+%|\d+(\.\d+)?\s*(mb|kb)/`)
	toastRe    = regexp.MustCompile(`^toast shown kind=(\S*) route=(\S*) title="(.*)" body="(.*)" origin=(\S*)$`)
	dispatchRe = regexp.MustCompile(`^dispatch action=(\S+) owner=(\S+) handler=(\S+) outcome=(handled|unresolved|refused|error) duration_ms=(\d+) correlation_id=(\S+)$`)
)

// IngestLine parses one legacy log line. dedupe: same
// normalized line from daemon/daemon_stderr twins (or a
// re-tail) stores once. returns stored entry or nil.
func (s *Store) IngestLine(component, line string) *Entry {
	line = strings.TrimSpace(line)
	if line == "" {
		return nil
	}
	ts, msg := "", line
	if m := tsRe.FindStringSubmatch(line); m != nil {
		ts, msg = m[1], m[2]
	}
	// twin dedupe key ignores which twin carried it
	twin := component
	if twin == "daemon_stderr" {
		twin = "daemon"
	}
	h := sha256.Sum256([]byte(twin + "|" + ts + "|" + msg))
	hash := hex.EncodeToString(h[:16])
	s.mu.Lock()
	seen := s.byHash[hash]
	s.mu.Unlock()
	if seen {
		return nil
	}
	e := Entry{TS: ts, Level: "info", Kind: "legacy",
		Message: msg, Hash: hash,
		Source: Source{Component: component}}
	if m := dispatchRe.FindStringSubmatch(msg); m != nil {
		dur, _ := strconv.ParseInt(m[5], 10, 64)
		e.Kind = "dispatch"
		if m[2] != "none" {
			e.Source.Module = m[2]
		}
		e.CorrelationID = m[6]
		e.Fields = map[string]any{"action": m[1],
			"owner": m[2], "handler": m[3],
			"outcome": m[4], "duration_ms": dur}
		e.Message = "dispatch " + m[1] + " " + m[4]
		switch m[4] {
		case "unresolved", "error":
			e.Level = "error"
		case "refused":
			e.Level = "warn"
		}
	} else if m := toastRe.FindStringSubmatch(msg); m != nil {
		e.Kind = "toast"
		e.Source.Module = m[5]
		e.Fields = map[string]any{"toast_kind": m[1],
			"route": m[2], "title": m[3], "body": m[4]}
		e.Message = strings.TrimSpace(m[3] + " " + m[4])
		if m[1] == "error" {
			e.Level = "error"
		}
	} else if progressRe.MatchString(msg) {
		e.Kind = "progress"
		e.Level = "debug"
	} else if errRe.MatchString(msg) {
		e.Level = "error"
	}
	stored := s.Put(e)
	return &stored
}

// InferLevel is the producer-side level guess for plain
// message writes (daemon Log, shell legacy kind): the
// same words the legacy tail parser used, now applied at
// the producer instead of at ingest.
func InferLevel(msg string) string {
	if progressRe.MatchString(msg) {
		return "debug"
	}
	if errRe.MatchString(msg) {
		return "error"
	}
	return "info"
}

// IngestStructured stores one producer-written entry json
// line (shell spool). seq/ts_ingest are sink-assigned;
// producer ts/source/level/kind/fields/correlation ride
// through. dedupe by producer hash (unique per write), so
// re-reading the spool never double-stores. malformed
// lines store as kind spool-malformed, never dropped
// silently and never rejected.
func (s *Store) IngestStructured(line string) *Entry {
	line = strings.TrimSpace(line)
	if line == "" {
		return nil
	}
	var e Entry
	if json.Unmarshal([]byte(line), &e) != nil ||
		e.Message == "" && e.Kind == "" {
		h := sha256.Sum256([]byte("spool|" + line))
		hash := hex.EncodeToString(h[:16])
		s.mu.Lock()
		seen := s.byHash[hash]
		s.mu.Unlock()
		if seen {
			return nil
		}
		stored := s.Put(Entry{Level: "warn",
			Kind: "spool-malformed", Message: line,
			Hash:   hash,
			Source: Source{Component: "shell"}})
		return &stored
	}
	e.Seq = 0
	e.TSIngest = ""
	if e.Hash != "" {
		s.mu.Lock()
		seen := s.byHash[e.Hash]
		s.mu.Unlock()
		if seen {
			return nil
		}
	}
	if e.Level == "" {
		e.Level = InferLevel(e.Message)
	}
	if e.Kind == "" {
		e.Kind = "legacy"
	}
	if e.Source.Component == "" {
		e.Source.Component = "shell"
	}
	stored := s.Put(e)
	return &stored
}

// IngestSpoolFile ingests every structured line in a
// producer spool file. dedupe makes re-reads idempotent;
// the spool is the shell's crash-safe queue while the
// daemon is down, not a second store.
func (s *Store) IngestSpoolFile(path string) int {
	b, err := os.ReadFile(path)
	if err != nil {
		return 0
	}
	n := 0
	for _, line := range strings.Split(string(b), "\n") {
		if s.IngestStructured(line) != nil {
			n++
		}
	}
	return n
}

// Query returns entries after cursor. dead-boot cursor
// (boot mismatch) is a named resync. budget trims oldest.
func (s *Store) Query(cur *Cursor, errorsOnly bool,
	limit int) (entries []Entry, next Cursor, resync, truncated bool) {
	s.mu.Lock()
	defer s.mu.Unlock()
	next = Cursor{BootID: s.bootID, Seq: s.nextSeq - 1}
	var after int64
	if cur != nil {
		after = cur.Seq
		if cur.BootID != "" && cur.BootID != s.bootID {
			resync = true
		}
		if after > s.nextSeq-1 {
			resync = true
			after = 0
		}
	}
	for _, e := range s.entries {
		if e.Seq <= after {
			continue
		}
		if errorsOnly && e.Level != "error" && e.Level != "fatal" {
			continue
		}
		entries = append(entries, e)
	}
	if limit > 0 && len(entries) > limit {
		entries = entries[len(entries)-limit:]
		truncated = true
	}
	if entries == nil {
		entries = []Entry{}
	}
	return entries, next, resync, truncated
}
