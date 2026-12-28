// la.logia (oz dec 26 2026): daemon-side log sink.
// sqlite store under cache/logia (entries.db, WAL,
// one connection behind the store mutex; seq is
// allocated inside sqlite under an immediate
// transaction, so holder + brain may both open the
// store when the process split is on -- in-memory
// counters seeded from the same max(seq) collided
// on the primary key and spilled to the emergency
// file), typed columns + indexes on
// time/source/module/level/kind, FTS5 on message, raw
// entry json alongside so unknown extension keys
// survive round-trip, blob dir by hash. structured
// producer ingest (slice 4: daemon puts directly,
// shell spools entry json), legacy tail ingest only
// for sources not yet structured (staged updater),
// progress collapse, cursor query for diagnostics,
// tail/search query for the viewer through the daemon
// local protocol. nobody opens the db directly: the
// viewer and diagnostics query through this sink.
// the pre-sqlite entries.jsonl imports once on open
// and is renamed aside, never dropped.
package logia

import (
	"crypto/sha256"
	"database/sql"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net/url"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"strconv"
	"strings"
	"sync"
	"time"

	_ "modernc.org/sqlite"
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

	// rawJSON is the stored raw entry: producer json
	// with sink-assigned fields overlaid, so unknown
	// extension keys (objects, exception, future
	// envelope keys) survive the typed struct.
	rawJSON string
}

// MarshalJSON returns the stored raw entry when there
// is one, so egress (diagnostics, viewer verb) carries
// the same bytes the store holds.
func (e Entry) MarshalJSON() ([]byte, error) {
	if e.rawJSON != "" {
		return []byte(e.rawJSON), nil
	}
	type plain Entry
	return json.Marshal((*plain)(&e))
}

type Cursor struct {
	BootID string `json:"boot_id"`
	Seq    int64  `json:"seq"`
}

type Store struct {
	mu     sync.Mutex
	dir    string
	bootID string
	db     *sql.DB
	// nextSeq is only the emergency-file fallback
	// counter for when sqlite itself refuses; the
	// stored seq always comes from sqlite (storeTx),
	// so a second opener cannot collide with it.
	nextSeq  int64
	spoolOff map[string]int64 // spool path -> bytes consumed
	OnRoute  func(Entry)
	routed   map[string]time.Time
}

const schema = `
CREATE TABLE IF NOT EXISTS entries (
	seq INTEGER PRIMARY KEY,
	v INTEGER NOT NULL,
	ts TEXT NOT NULL,
	ts_ingest TEXT NOT NULL,
	component TEXT NOT NULL,
	module TEXT NOT NULL DEFAULT '',
	generation INTEGER NOT NULL DEFAULT 0,
	boot_id TEXT NOT NULL DEFAULT '',
	pid INTEGER NOT NULL DEFAULT 0,
	level TEXT NOT NULL,
	kind TEXT NOT NULL,
	message TEXT NOT NULL,
	correlation_id TEXT NOT NULL DEFAULT '',
	hash TEXT NOT NULL DEFAULT '',
	raw TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS entries_ts ON entries(ts);
CREATE INDEX IF NOT EXISTS entries_source
	ON entries(component, module);
CREATE INDEX IF NOT EXISTS entries_module
	ON entries(module);
CREATE INDEX IF NOT EXISTS entries_level
	ON entries(level);
CREATE INDEX IF NOT EXISTS entries_kind
	ON entries(kind);
CREATE INDEX IF NOT EXISTS entries_hash
	ON entries(hash) WHERE hash <> '';
CREATE VIRTUAL TABLE IF NOT EXISTS entries_fts
	USING fts5(message, content='entries',
		content_rowid='seq');
CREATE TRIGGER IF NOT EXISTS entries_ai
	AFTER INSERT ON entries BEGIN
	INSERT INTO entries_fts(rowid, message)
		VALUES (new.seq, new.message);
END;
CREATE TRIGGER IF NOT EXISTS entries_ad
	AFTER DELETE ON entries BEGIN
	INSERT INTO entries_fts(entries_fts, rowid, message)
		VALUES ('delete', old.seq, old.message);
END;
CREATE TRIGGER IF NOT EXISTS entries_au
	AFTER UPDATE ON entries BEGIN
	INSERT INTO entries_fts(entries_fts, rowid, message)
		VALUES ('delete', old.seq, old.message);
	INSERT INTO entries_fts(rowid, message)
		VALUES (new.seq, new.message);
END;
CREATE TABLE IF NOT EXISTS meta (
	key TEXT PRIMARY KEY,
	value TEXT NOT NULL
);
`

func Open(cacheDir, bootID string) (*Store, error) {
	dir := filepath.Join(cacheDir, "logia")
	if err := os.MkdirAll(filepath.Join(dir, "blobs"),
		0o755); err != nil {
		return nil, err
	}
	dsn := (&url.URL{Scheme: "file",
		Path: filepath.ToSlash(
			filepath.Join(dir, "entries.db"))}).String() +
		"?_pragma=journal_mode(WAL)" +
		"&_pragma=synchronous(NORMAL)" +
		"&_pragma=busy_timeout(5000)" +
		// every Begin takes the write lock up front:
		// seq allocation (max(seq)+1) and the insert
		// are atomic against a second opener
		// (holder + brain), which a deferred tx
		// would only discover at commit.
		"&_txlock=immediate"
	db, err := sql.Open("sqlite", dsn)
	if err != nil {
		return nil, err
	}
	// one connection, every access already
	// serialized by the store mutex; cross-process
	// writers serialize on the sqlite write lock.
	db.SetMaxOpenConns(1)
	s := &Store{dir: dir, bootID: bootID, db: db,
		spoolOff: map[string]int64{}, nextSeq: 1}
	if _, err := db.Exec(schema); err != nil {
		db.Close()
		return nil, err
	}
	// pre-sqlite store + emergency fallback import
	// once, then rename aside. a failed rename (an
	// old viewer generation still holding the file)
	// leaves it for the next open; import is
	// idempotent, so nothing double-stores and
	// nothing is dropped either way.
	for _, name := range []string{
		"entries.jsonl", "entries-emergency.jsonl"} {
		s.importJSONLLocked(filepath.Join(dir, name))
	}
	var maxSeq sql.NullInt64
	if err := db.QueryRow(
		`SELECT max(seq) FROM entries`).Scan(&maxSeq); err == nil &&
		maxSeq.Valid {
		s.nextSeq = maxSeq.Int64 + 1
	}
	return s, nil
}

func (s *Store) Close() error {
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.db == nil {
		return nil
	}
	err := s.db.Close()
	s.db = nil
	return err
}

// SetBootID binds the daemon boot epoch when it is
// known after the sink first opened (the daemon Log
// path can open the sink before its boot id exists).
// cursor resync compares against this, so an empty
// boot id would resync every poll.
func (s *Store) SetBootID(bootID string) {
	if bootID == "" {
		return
	}
	s.mu.Lock()
	s.bootID = bootID
	s.mu.Unlock()
}

func (s *Store) BootID() string {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.bootID
}

// importJSONLLocked folds a jsonl store file into
// sqlite, preserving seq and raw bytes (progress
// updates: last line per seq wins, as the jsonl
// reader did). a seq already in the db with
// identical raw is a re-import and skips; a seq
// taken by a different entry (an old binary kept
// appending after migration) lands under a fresh
// seq instead of being dropped. malformed lines
// stay in the renamed file, counted in a migration
// entry. caller holds no lock (Open only).
func (s *Store) importJSONLLocked(path string) {
	b, err := os.ReadFile(path)
	if err != nil {
		return
	}
	bySeq := map[int64]Entry{}
	order := []int64{}
	malformed := 0
	for _, line := range strings.Split(string(b), "\n") {
		if strings.TrimSpace(line) == "" {
			continue
		}
		var e Entry
		if json.Unmarshal([]byte(line), &e) != nil ||
			e.Seq == 0 {
			malformed++
			continue
		}
		e.rawJSON = strings.TrimSpace(line)
		if _, seen := bySeq[e.Seq]; !seen {
			order = append(order, e.Seq)
		}
		bySeq[e.Seq] = e
	}
	sort.Slice(order, func(i, j int) bool {
		return order[i] < order[j]
	})
	imported, skipped := 0, 0
	tx, err := s.db.Begin()
	if err != nil {
		return
	}
	for _, seq := range order {
		e := bySeq[seq]
		var raw string
		err := tx.QueryRow(`SELECT raw FROM entries
			WHERE seq=?`, seq).Scan(&raw)
		if err == nil && raw == e.rawJSON {
			skipped++
			continue
		}
		if err == nil {
			// seq collision with a different entry:
			// keep both, this one under a fresh seq.
			var maxSeq sql.NullInt64
			_ = tx.QueryRow(
				`SELECT max(seq) FROM entries`).
				Scan(&maxSeq)
			e.Seq = maxSeq.Int64 + 1
			e.rawJSON = overlayRaw(e)
		}
		if err := insertTx(tx, e); err != nil {
			skipped++
			continue
		}
		imported++
	}
	if err := tx.Commit(); err != nil {
		return
	}
	aside := path + ".migrated-" +
		time.Now().UTC().Format("20060102-150405")
	renamed := os.Rename(path, aside) == nil
	if imported+malformed > 0 {
		note := fmt.Sprintf(
			"imported %d entries from %s into sqlite "+
				"(%d already present, %d malformed lines "+
				"kept in the renamed file, renamed=%v)",
			imported, filepath.Base(path), skipped,
			malformed, renamed)
		s.Put(Entry{Level: "info", Kind: "migration",
			Message: note,
			Source: Source{Component: "daemon",
				Module: "la.logia"}})
	}
}

// overlayRaw renders the stored raw entry: producer
// json (unknown keys intact) with the sink-assigned
// and normalized envelope fields overlaid.
func overlayRaw(e Entry) string {
	m := map[string]any{}
	if e.rawJSON != "" {
		_ = json.Unmarshal([]byte(e.rawJSON), &m)
	}
	if m == nil {
		m = map[string]any{}
	}
	m["v"] = e.V
	m["seq"] = e.Seq
	m["ts"] = e.TS
	m["ts_ingest"] = e.TSIngest
	src := map[string]any{
		"component": e.Source.Component,
		"boot_id":   e.Source.BootID,
	}
	if e.Source.Module != "" {
		src["module"] = e.Source.Module
	}
	if e.Source.Generation != 0 {
		src["generation"] = e.Source.Generation
	}
	if e.Source.PID != 0 {
		src["pid"] = e.Source.PID
	}
	// producer source extras (version etc) survive
	if old, ok := m["source"].(map[string]any); ok {
		for k, v := range old {
			if _, set := src[k]; !set {
				src[k] = v
			}
		}
	}
	m["source"] = src
	m["level"] = e.Level
	m["kind"] = e.Kind
	m["message"] = e.Message
	if e.Fields != nil {
		m["fields"] = e.Fields
	}
	if e.CorrelationID != "" {
		m["correlation_id"] = e.CorrelationID
	}
	if e.Hash != "" {
		m["hash"] = e.Hash
	}
	b, err := json.Marshal(m)
	if err != nil {
		b, _ = json.Marshal(e)
	}
	return string(b)
}

func insertTx(tx *sql.Tx, e Entry) error {
	_, err := tx.Exec(`INSERT INTO entries
		(seq, v, ts, ts_ingest, component, module,
		 generation, boot_id, pid, level, kind,
		 message, correlation_id, hash, raw)
		VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)`,
		e.Seq, e.V, e.TS, e.TSIngest,
		e.Source.Component, e.Source.Module,
		e.Source.Generation, e.Source.BootID,
		e.Source.PID, e.Level, e.Kind, e.Message,
		e.CorrelationID, e.Hash, e.rawJSON)
	return err
}

// emergencyLocked is the fallback when sqlite itself
// fails: append the raw entry to the emergency file,
// imported on next open. the trap never throws and
// the entry is never silently dropped.
func (s *Store) emergencyLocked(e Entry) {
	f, err := os.OpenFile(filepath.Join(s.dir,
		"entries-emergency.jsonl"),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644)
	if err == nil {
		f.WriteString(e.rawJSON + "\n")
		f.Close()
	}
}

var errDeduped = errors.New("logia: deduped by hash")

// storeTx stores e in one immediate transaction:
// hash dedupe, progress-collapse lookup, seq
// allocation (max(seq)+1) and the insert/update
// are atomic against a second opener (holder +
// brain both run daemon Log when the process split
// is on). seq comes from sqlite, never from an
// in-memory counter two openers would both seed
// from the same max and collide on. sets e.Seq and
// e.rawJSON; *collapsed reports a progress update
// in place. caller holds s.mu.
func (s *Store) storeTx(e *Entry,
	collapsed *bool) error {
	tx, err := s.db.Begin()
	if err != nil {
		return err
	}
	defer tx.Rollback()
	if e.Hash != "" {
		var n int
		err := tx.QueryRow(`SELECT count(*) FROM
			entries WHERE hash=?`, e.Hash).Scan(&n)
		if err != nil {
			return err
		}
		if n > 0 {
			return errDeduped
		}
	}
	if e.Kind == "progress" {
		var seq sql.NullInt64
		err := tx.QueryRow(`SELECT max(seq) FROM
			entries WHERE kind='progress'
			AND component=? AND module=?`,
			e.Source.Component,
			e.Source.Module).Scan(&seq)
		if err != nil {
			return err
		}
		if seq.Valid {
			e.Seq = seq.Int64
			e.rawJSON = overlayRaw(*e)
			res, err := tx.Exec(`UPDATE entries SET
				v=?, ts=?, ts_ingest=?, component=?,
				module=?, generation=?, boot_id=?,
				pid=?, level=?, kind=?, message=?,
				correlation_id=?, hash=?, raw=?
				WHERE seq=?`,
				e.V, e.TS, e.TSIngest,
				e.Source.Component, e.Source.Module,
				e.Source.Generation, e.Source.BootID,
				e.Source.PID, e.Level, e.Kind,
				e.Message, e.CorrelationID, e.Hash,
				e.rawJSON, e.Seq)
			if err != nil {
				return err
			}
			if n, _ := res.RowsAffected(); n > 0 {
				*collapsed = true
				return tx.Commit()
			}
			// collapse target vanished (retention):
			// fall through and insert fresh rather
			// than reporting a store that stored
			// nothing.
			e.Seq = 0
		}
	}
	var maxSeq sql.NullInt64
	if err := tx.QueryRow(
		`SELECT max(seq) FROM entries`).
		Scan(&maxSeq); err != nil {
		return err
	}
	e.Seq = maxSeq.Int64 + 1
	e.rawJSON = overlayRaw(*e)
	if err := insertTx(tx, *e); err != nil {
		return err
	}
	return tx.Commit()
}

// put assigns seq/ts_ingest and stores. progress-kind
// entries collapse onto one seq per collapse key.
// dedupe by hash is decided in the store
// transaction, so concurrent identical producers --
// including a second opener ingesting the same
// spool -- store once. second return: false when
// deduped away.
func (s *Store) put(e Entry) (Entry, bool) {
	s.mu.Lock()
	now := time.Now().UTC().
		Format("2006-01-02T15:04:05.000Z")
	if e.TS == "" {
		e.TS = now
	}
	e.TSIngest = now
	e.V = 1
	if e.Source.BootID == "" {
		e.Source.BootID = s.bootID
	}
	collapsed := false
	err := s.storeTx(&e, &collapsed)
	if errors.Is(err, errDeduped) {
		s.mu.Unlock()
		return e, false
	}
	if err != nil {
		// sqlite itself refused: emergency file,
		// imported on next open (collision there
		// reassigns seq). seq may be unassigned if
		// the refusal came before allocation.
		if e.Seq == 0 {
			e.Seq = s.nextSeq
			s.nextSeq++
		}
		e.rawJSON = overlayRaw(e)
		s.emergencyLocked(e)
	} else if e.Seq >= s.nextSeq {
		s.nextSeq = e.Seq + 1
	}
	route := !collapsed && s.routeWantedLocked(e)
	s.mu.Unlock()
	// route outside the lock: the handler may log,
	// and a synchronous call keeps routing ordered
	// with the put that caused it.
	if route && s.OnRoute != nil {
		s.OnRoute(e)
	}
	return e, true
}

// Put assigns seq/ts_ingest and stores. progress-kind
// entries collapse onto one seq per collapse key.
func (s *Store) Put(e Entry) Entry {
	stored, _ := s.put(e)
	return stored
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
	stored, ok := s.put(e)
	if !ok {
		return nil
	}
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
		stored, ok := s.put(Entry{Level: "warn",
			Kind: "spool-malformed", Message: line,
			Hash:   hash,
			Source: Source{Component: "shell"}})
		if !ok {
			return nil
		}
		return &stored
	}
	e.Seq = 0
	e.TSIngest = ""
	e.rawJSON = line
	if e.Level == "" {
		e.Level = InferLevel(e.Message)
	}
	if e.Kind == "" {
		e.Kind = "legacy"
	}
	if e.Source.Component == "" {
		e.Source.Component = "shell"
	}
	stored, ok := s.put(e)
	if !ok {
		return nil
	}
	return &stored
}

// IngestSpoolFile ingests structured lines appended
// to a producer spool file since the last call (the
// viewer verb polls it; re-reading the whole spool
// every poll would stall the daemon main loop as the
// file grows). a partial trailing line waits for its
// newline. dedupe by hash makes the restart re-read
// idempotent; the spool is the shell's crash-safe
// queue while the daemon is down, not a second store.
func (s *Store) IngestSpoolFile(path string) int {
	f, err := os.Open(path)
	if err != nil {
		return 0
	}
	defer f.Close()
	st, err := f.Stat()
	if err != nil {
		return 0
	}
	s.mu.Lock()
	off := s.spoolOff[path]
	s.mu.Unlock()
	if st.Size() < off {
		off = 0 // rotated/truncated: start over
	}
	if st.Size() == off {
		return 0
	}
	if _, err := f.Seek(off, 0); err != nil {
		return 0
	}
	b := make([]byte, st.Size()-off)
	n, _ := f.Read(b)
	b = b[:n]
	last := strings.LastIndex(string(b), "\n")
	if last < 0 {
		return 0
	}
	chunk := string(b[:last+1])
	s.mu.Lock()
	s.spoolOff[path] = off + int64(last+1)
	s.mu.Unlock()
	count := 0
	for _, line := range strings.Split(chunk, "\n") {
		if s.IngestStructured(line) != nil {
			count++
		}
	}
	return count
}

// Query returns entries after cursor. dead-boot cursor
// (boot mismatch) is a named resync. budget trims oldest.
func (s *Store) Query(cur *Cursor, errorsOnly bool,
	limit int) (entries []Entry, next Cursor, resync, truncated bool) {
	s.mu.Lock()
	defer s.mu.Unlock()
	// high-water mark from sqlite, not this opener's
	// counter: a second opener's entries are newer
	// than anything this process allocated.
	var maxSeq sql.NullInt64
	_ = s.db.QueryRow(
		`SELECT max(seq) FROM entries`).Scan(&maxSeq)
	next = Cursor{BootID: s.bootID, Seq: maxSeq.Int64}
	var after int64
	if cur != nil {
		after = cur.Seq
		if cur.BootID != "" && cur.BootID != s.bootID {
			resync = true
		}
		if after > maxSeq.Int64 {
			resync = true
			after = 0
		}
	}
	where := `seq > ?`
	args := []any{after}
	if errorsOnly {
		where += ` AND level IN ('error','fatal')`
	}
	var total int
	_ = s.db.QueryRow(`SELECT count(*) FROM entries
		WHERE `+where, args...).Scan(&total)
	q := `SELECT raw FROM entries WHERE ` + where +
		` ORDER BY seq DESC`
	if limit > 0 {
		q += ` LIMIT ?`
		args = append(args, limit)
		if total > limit {
			truncated = true
		}
	}
	entries = s.scanRawLocked(q, args...)
	// newest-first fetch, oldest-first answer
	for i, j := 0, len(entries)-1; i < j; i, j = i+1, j-1 {
		entries[i], entries[j] = entries[j], entries[i]
	}
	if entries == nil {
		entries = []Entry{}
	}
	return entries, next, resync, truncated
}

// Search is the FTS5 message query through the sink:
// match syntax is sqlite's (terms, phrases, AND/OR/
// NOT, prefix*). newest limit entries, oldest first.
func (s *Store) Search(match string,
	limit int) ([]Entry, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if limit <= 0 {
		limit = 200
	}
	rows, err := s.db.Query(`SELECT e.raw FROM entries e
		JOIN entries_fts f ON f.rowid = e.seq
		WHERE entries_fts MATCH ?
		ORDER BY e.seq DESC LIMIT ?`, match, limit)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	entries := []Entry{}
	for rows.Next() {
		var raw string
		if rows.Scan(&raw) != nil {
			continue
		}
		var e Entry
		if json.Unmarshal([]byte(raw), &e) == nil {
			e.rawJSON = raw
			entries = append(entries, e)
		}
	}
	for i, j := 0, len(entries)-1; i < j; i, j = i+1, j-1 {
		entries[i], entries[j] = entries[j], entries[i]
	}
	return entries, rows.Err()
}

func (s *Store) scanRawLocked(q string,
	args ...any) []Entry {
	rows, err := s.db.Query(q, args...)
	if err != nil {
		return nil
	}
	defer rows.Close()
	var entries []Entry
	for rows.Next() {
		var raw string
		if rows.Scan(&raw) != nil {
			continue
		}
		var e Entry
		if json.Unmarshal([]byte(raw), &e) == nil {
			e.rawJSON = raw
			entries = append(entries, e)
		}
	}
	return entries
}
