package holder

// Holder-owned audit append: every request/decision and
// every generation change lands in one append-only jsonl
// the brain cannot rewrite by swapping. The in-memory tail
// is the live-log window; the file is the durable copy.

import (
	"encoding/json"
	"os"
	"strings"
	"sync"
)

// AuditSink is the holder's audit ownership seam.
type AuditSink interface {
	Append(entry map[string]any) error
	Tail(limit int) []map[string]any
	LoadTail(limit int) error
}

// FileAuditSink appends one json object per line to path
// and keeps the last tailCap entries in memory.
type FileAuditSink struct {
	path    string
	tailCap int
	mu      sync.Mutex
	tail    []map[string]any
}

func NewFileAuditSink(path string, tailCap int) *FileAuditSink {
	if tailCap <= 0 {
		tailCap = 500
	}
	return &FileAuditSink{path: path, tailCap: tailCap}
}

func (s *FileAuditSink) Append(entry map[string]any) error {
	b, err := json.Marshal(entry)
	if err != nil {
		return err
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.tail = append(s.tail, entry)
	if len(s.tail) > s.tailCap {
		s.tail = s.tail[len(s.tail)-s.tailCap:]
	}
	f, err := os.OpenFile(s.path,
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644)
	if err != nil {
		return err
	}
	_, werr := f.Write(append(b, '\n'))
	cerr := f.Close()
	if werr != nil {
		return werr
	}
	return cerr
}

// Tail returns the last limit entries, oldest-first.
func (s *FileAuditSink) Tail(limit int) []map[string]any {
	s.mu.Lock()
	defer s.mu.Unlock()
	tail := s.tail
	if limit > 0 && len(tail) > limit {
		tail = tail[len(tail)-limit:]
	}
	return append([]map[string]any(nil), tail...)
}

// LoadTail seeds the in-memory tail from the jsonl (boot:
// the audit window shows history across restarts/swaps).
// Missing file is not an error.
func (s *FileAuditSink) LoadTail(limit int) error {
	b, err := os.ReadFile(s.path)
	if err != nil {
		if os.IsNotExist(err) {
			return nil
		}
		return err
	}
	lines := strings.Split(strings.TrimSpace(string(b)), "\n")
	if limit > 0 && len(lines) > limit {
		lines = lines[len(lines)-limit:]
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	for _, line := range lines {
		var entry map[string]any
		if json.Unmarshal([]byte(line), &entry) == nil && entry != nil {
			s.tail = append(s.tail, entry)
		}
	}
	if len(s.tail) > s.tailCap {
		s.tail = s.tail[len(s.tail)-s.tailCap:]
	}
	return nil
}
