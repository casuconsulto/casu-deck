package daemon

// approval history (docs/approval-history.md, oz dec 17
// 2026 01:01 cst): casu-mcp api owns an append-only
// approval ledger; the daemon syncs it into a local cache
// (cache_dir/casu-approval-history.jsonl) and merges it
// with the daemon's own audit jsonl so the deck history
// tab covers api-routed approvals AND deck-local cards
// (hub update/reload veto lapses etc.), and keeps working
// offline from cache. read-only everywhere: no answer
// controls, no mutation, no signing material stored.

import (
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"sort"
	"strconv"
	"strings"
	"sync"
	"time"
)

type historyEntry struct {
	Seq          int64  `json:"seq,omitempty"`
	ID           string `json:"id"`
	Kind         string `json:"kind,omitempty"`
	Class        string `json:"class,omitempty"`
	Title        string `json:"title,omitempty"`
	ScopeSummary string `json:"scope_summary,omitempty"`
	Origin       string `json:"origin,omitempty"`
	RequestedAt  string `json:"requested_at,omitempty"`
	ResolvedAt   string `json:"resolved_at,omitempty"`
	Resolution   string `json:"resolution,omitempty"`
	AnsweredVia  string `json:"answered_via,omitempty"`
	ExpiresAt    string `json:"expires_at,omitempty"`
	// card identity (identity.go): dedupe key + how many
	// times the question was asked before it resolved.
	DedupeKey string `json:"dedupe_key,omitempty"`
	AskCount  int    `json:"ask_count,omitempty"`
	Source    string `json:"source"` // api | local
}

func (e historyEntry) sortTime() string {
	if e.ResolvedAt != "" {
		return e.ResolvedAt
	}
	return e.RequestedAt
}

// cursor: sortTime|id, newest-first pagination
func (e historyEntry) cursor() string {
	return e.sortTime() + "|" + e.ID
}

type historyStore struct {
	mu        sync.Mutex
	loaded    bool
	entries   []historyEntry // api cache only
	maxSeq    int64
	lastSync  time.Time
	lastError string
	syncing   bool
}

func (rt *runtime) historyCachePath() string {
	return filepath.Join(rt.cfg.CacheDir,
		"casu-approval-history.jsonl")
}

func (rt *runtime) loadHistoryCache() {
	h := &rt.history
	h.mu.Lock()
	defer h.mu.Unlock()
	if h.loaded {
		return
	}
	h.loaded = true
	b, err := os.ReadFile(rt.historyCachePath())
	if err != nil {
		return
	}
	seen := map[int64]bool{}
	for _, line := range strings.Split(
		strings.TrimSpace(string(b)), "\n") {
		var e historyEntry
		if json.Unmarshal([]byte(line), &e) != nil ||
			e.ID == "" {
			continue
		}
		if e.Seq > 0 {
			if seen[e.Seq] {
				continue
			}
			seen[e.Seq] = true
			if e.Seq > h.maxSeq {
				h.maxSeq = e.Seq
			}
		}
		e.Source = "api"
		h.entries = append(h.entries, e)
	}
}

// syncHistory pulls ledger pages after maxSeq until a
// short page. bearer = enrolled bus device token when
// present. failure keeps cache + records lastError; never
// blocks approvals (callers run it async or on refresh).
func (rt *runtime) syncHistory() {
	urlBase := rt.cfg.ApprovalHistoryURLEffective()
	h := &rt.history
	h.mu.Lock()
	if h.syncing {
		h.mu.Unlock()
		return
	}
	h.syncing = true
	h.mu.Unlock()
	defer func() {
		h.mu.Lock()
		h.syncing = false
		h.mu.Unlock()
	}()
	if urlBase == "" {
		h.mu.Lock()
		h.lastError = "sync disabled ([approval] history_url empty)"
		h.mu.Unlock()
		return
	}
	rt.loadHistoryCache()
	client := &http.Client{Timeout: 15 * time.Second}
	for page := 0; page < 50; page++ {
		h.mu.Lock()
		after := h.maxSeq
		h.mu.Unlock()
		u := urlBase + "?after=" + strconv.FormatInt(after, 10) +
			"&limit=200"
		req, err := http.NewRequest(http.MethodGet, u, nil)
		if err != nil {
			rt.historySyncError(err)
			return
		}
		if tok := rt.loadBusToken(); tok != "" {
			req.Header.Set("Authorization", "Bearer "+tok)
		}
		resp, err := client.Do(req)
		if err != nil {
			rt.historySyncError(err)
			return
		}
		body, _ := io.ReadAll(io.LimitReader(resp.Body, 4<<20))
		resp.Body.Close()
		if resp.StatusCode != http.StatusOK {
			rt.historySyncError(fmt.Errorf(
				"ledger http %d", resp.StatusCode))
			return
		}
		entries, err := parseLedgerPage(body)
		if err != nil {
			rt.historySyncError(err)
			return
		}
		added := rt.appendHistoryEntries(entries)
		h.mu.Lock()
		h.lastSync = time.Now()
		h.lastError = ""
		h.mu.Unlock()
		if len(entries) < 200 || added == 0 {
			return
		}
	}
}

func (rt *runtime) historySyncError(err error) {
	h := &rt.history
	h.mu.Lock()
	h.lastError = err.Error()
	h.mu.Unlock()
	Log(rt.cfg, "approval history sync: "+err.Error())
}

// parseLedgerPage tolerates {entries:[...]} or bare array.
func parseLedgerPage(body []byte) ([]historyEntry, error) {
	var wrapped struct {
		Entries []historyEntry `json:"entries"`
	}
	if json.Unmarshal(body, &wrapped) == nil &&
		wrapped.Entries != nil {
		return wrapped.Entries, nil
	}
	var bare []historyEntry
	if err := json.Unmarshal(body, &bare); err != nil {
		return nil, fmt.Errorf("ledger page parse: %w", err)
	}
	return bare, nil
}

func (rt *runtime) appendHistoryEntries(
	entries []historyEntry) int {
	h := &rt.history
	h.mu.Lock()
	h.loaded = true // in-memory is authoritative now;
	// loadHistoryCache must not re-read what we wrote
	defer h.mu.Unlock()
	seen := map[int64]bool{}
	for _, e := range h.entries {
		if e.Seq > 0 {
			seen[e.Seq] = true
		}
	}
	var fresh []historyEntry
	for _, e := range entries {
		if e.ID == "" || (e.Seq > 0 && seen[e.Seq]) {
			continue
		}
		e.Source = "api"
		fresh = append(fresh, e)
		if e.Seq > h.maxSeq {
			h.maxSeq = e.Seq
		}
	}
	if len(fresh) == 0 {
		return 0
	}
	h.entries = append(h.entries, fresh...)
	if f, err := os.OpenFile(rt.historyCachePath(),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644); err == nil {
		for _, e := range fresh {
			b, _ := json.Marshal(e)
			_, _ = f.Write(append(b, '\n'))
		}
		_ = f.Close()
	}
	return len(fresh)
}

// localAuditHistory derives resolved entries from the
// daemon audit jsonl: requested seeds title/class/kind,
// terminal events set resolution. pending-only ids (no
// terminal event) are not history yet.
func (rt *runtime) localAuditHistory() []historyEntry {
	b, err := os.ReadFile(filepath.Join(rt.cfg.CacheDir,
		"laplaya-mcp-audit.jsonl"))
	if err != nil {
		return nil
	}
	byID := map[string]*historyEntry{}
	var order []string
	get := func(id string) *historyEntry {
		e, ok := byID[id]
		if !ok {
			e = &historyEntry{ID: id, Source: "local"}
			byID[id] = e
			order = append(order, id)
		}
		return e
	}
	for _, line := range strings.Split(
		strings.TrimSpace(string(b)), "\n") {
		var a map[string]any
		if json.Unmarshal([]byte(line), &a) != nil {
			continue
		}
		id, _ := a["id"].(string)
		if id == "" {
			continue
		}
		event, _ := a["event"].(string)
		ts, _ := a["ts"].(string)
		e := get(id)
		if v, _ := a["title"].(string); v != "" {
			e.Title = v
		}
		if v, _ := a["kind"].(string); v != "" {
			e.Kind = v
		}
		if v, _ := a["class"].(string); v != "" {
			e.Class = v
		}
		if v, _ := a["origin"].(string); v != "" &&
			e.Origin == "" {
			e.Origin = v
		}
		if v, _ := a["cmd"].(string); v != "" &&
			e.ScopeSummary == "" {
			e.ScopeSummary = v
		}
		if v, _ := a["dedupe_key"].(string); v != "" {
			e.DedupeKey = v
		}
		if v, ok := a["ask_count"].(float64); ok &&
			int(v) > e.AskCount {
			e.AskCount = int(v)
		}
		switch event {
		case "requested":
			if e.RequestedAt == "" {
				e.RequestedAt = ts
			}
		case "approved", "denied", "auto-approved",
			"timeout", "refused", "expired":
			e.Resolution = event
			e.ResolvedAt = ts
			if v, _ := a["via"].(string); v != "" {
				e.AnsweredVia = v
			}
			if v, _ := a["decision"].(string); v == "other" {
				e.Resolution = "other"
			}
		}
	}
	var out []historyEntry
	for _, id := range order {
		if byID[id].Resolution != "" {
			out = append(out, *byID[id])
		}
	}
	return out
}

// mergedHistory: api entries win on id collision (richer
// scope), local fills the rest. newest first.
func (rt *runtime) mergedHistory() []historyEntry {
	rt.loadHistoryCache()
	h := &rt.history
	h.mu.Lock()
	api := append([]historyEntry{}, h.entries...)
	h.mu.Unlock()
	seen := map[string]bool{}
	out := []historyEntry{}
	for _, e := range api {
		seen[e.ID] = true
		out = append(out, e)
	}
	for _, e := range rt.localAuditHistory() {
		if !seen[e.ID] {
			out = append(out, e)
		}
	}
	sort.SliceStable(out, func(i, j int) bool {
		if out[i].sortTime() != out[j].sortTime() {
			return out[i].sortTime() > out[j].sortTime()
		}
		return out[i].ID > out[j].ID
	})
	return out
}

// approvalHistoryVerb: local-only lookback. refresh kicks
// an async sync and returns current cache immediately;
// the ui re-reads after a beat (sync state in response).
func (rt *runtime) approvalHistoryVerb(
	a map[string]any) map[string]any {
	if refresh, _ := a["refresh"].(bool); refresh {
		go rt.syncHistory()
	}
	limit := 50
	if n, ok := a["limit"].(float64); ok && n > 0 {
		limit = int(n)
	}
	if limit > 200 {
		limit = 200
	}
	before, _ := a["before"].(string)
	kind, _ := a["kind"].(string)
	resolution, _ := a["resolution"].(string)
	var page []historyEntry
	next := ""
	for _, e := range rt.mergedHistory() {
		if kind != "" && !strings.EqualFold(e.Kind, kind) {
			continue
		}
		if resolution != "" &&
			!strings.EqualFold(e.Resolution, resolution) {
			continue
		}
		if before != "" && e.cursor() >= before {
			continue
		}
		if len(page) == limit {
			next = page[len(page)-1].cursor()
			break
		}
		page = append(page, e)
	}
	if page == nil {
		page = []historyEntry{}
	}
	h := &rt.history
	h.mu.Lock()
	syncState := map[string]any{
		"cached":     len(h.entries),
		"syncing":    h.syncing,
		"last_error": h.lastError,
	}
	if !h.lastSync.IsZero() {
		syncState["last_sync"] =
			h.lastSync.UTC().Format(time.RFC3339)
	}
	h.mu.Unlock()
	return map[string]any{
		"ok": true, "entries": page,
		"next_before": next, "sync": syncState,
	}
}
