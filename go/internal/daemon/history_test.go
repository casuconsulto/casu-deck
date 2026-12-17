package daemon

import (
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"
)

func TestHistoryMergeFilterPaginate(t *testing.T) {
	h := newDialogueHarness(t)
	rt := h.rt
	// local audit: one resolved, one pending-only
	audit := ""
	for _, e := range []map[string]any{
		{"ts": "2026-12-17T01:00:00Z", "event": "requested", "id": "loc1", "kind": "approval", "class": "hub.update", "title": "update", "cmd": "hub-update"},
		{"ts": "2026-12-17T01:02:00Z", "event": "auto-approved", "id": "loc1", "via": "veto-window"},
		{"ts": "2026-12-17T01:03:00Z", "event": "requested", "id": "pend1", "kind": "approval", "title": "waiting"},
		{"ts": "2026-12-17T01:04:00Z", "event": "requested", "id": "dup1", "kind": "proposal", "title": "local dup"},
		{"ts": "2026-12-17T01:05:00Z", "event": "denied", "id": "dup1"},
	} {
		b, _ := json.Marshal(e)
		audit += string(b) + "\n"
	}
	if err := os.WriteFile(filepath.Join(rt.cfg.CacheDir,
		"laplaya-mcp-audit.jsonl"), []byte(audit), 0o644); err != nil {
		t.Fatal(err)
	}
	rt.appendHistoryEntries([]historyEntry{
		{Seq: 2, ID: "dup1", Kind: "exec", Title: "api dup",
			Resolution: "refused", ResolvedAt: "2026-12-17T01:06:00Z"},
		{Seq: 1, ID: "api1", Kind: "grant", Title: "grant",
			Resolution: "approved", ResolvedAt: "2026-12-17T00:30:00Z"},
	})
	resp := rt.approvalHistoryVerb(map[string]any{"limit": float64(2)})
	entries := resp["entries"].([]historyEntry)
	if len(entries) != 2 || entries[0].ID != "dup1" ||
		entries[0].Source != "api" || entries[1].ID != "loc1" {
		t.Fatalf("page1: %+v", entries)
	}
	next := resp["next_before"].(string)
	if next == "" {
		t.Fatal("next_before empty")
	}
	resp = rt.approvalHistoryVerb(map[string]any{
		"limit": float64(2), "before": next})
	entries = resp["entries"].([]historyEntry)
	if len(entries) != 1 || entries[0].ID != "api1" {
		t.Fatalf("page2: %+v", entries)
	}
	resp = rt.approvalHistoryVerb(map[string]any{
		"resolution": "auto-approved"})
	entries = resp["entries"].([]historyEntry)
	if len(entries) != 1 || entries[0].AnsweredVia != "veto-window" {
		t.Fatalf("filter: %+v", entries)
	}
}

func TestHistorySyncPagesAndDedupes(t *testing.T) {
	h := newDialogueHarness(t)
	rt := h.rt
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			after := r.URL.Query().Get("after")
			if after == "0" {
				fmt.Fprint(w, `{"entries":[{"seq":1,"id":"a","kind":"exec","resolution":"approved","resolved_at":"2026-12-17T01:00:00Z"}]}`)
			} else {
				fmt.Fprint(w, `{"entries":[]}`)
			}
		}))
	defer srv.Close()
	rt.cfg.ApprovalHistoryURL = srv.URL
	rt.syncHistory()
	rt.syncHistory() // dedupe by seq, no growth
	resp := rt.approvalHistoryVerb(map[string]any{})
	if got := len(resp["entries"].([]historyEntry)); got != 1 {
		t.Fatalf("entries=%d resp=%v", got, resp)
	}
	if resp["sync"].(map[string]any)["last_error"] != "" {
		t.Fatalf("sync error: %v", resp["sync"])
	}
}
