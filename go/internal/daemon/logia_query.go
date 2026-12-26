package daemon

// la.logia viewer query (oz dec 26 2026): the viewer
// queries through the sink, never the store file.
// local protocol verb `logia-query`, local origin
// only -- mcp/remote read the log through diagnostics
// (cursor, redacted, budgeted), not this. args:
// {limit, errors_only, q, cursor:{boot_id,seq}}.
// no cursor: newest limit entries, oldest first (the
// viewer tail window). cursor: the diagnostics Query
// contract (delta after seq, named resync on a dead
// boot, truncated when the limit trims oldest). q is
// an FTS5 match over message. the shell spool ingests
// first, so a toast the shell just spooled is in the
// answer the viewer polls for.

import (
	"encoding/json"
	"path/filepath"

	"laplaya/internal/logia"
)

type logiaQueryArgs struct {
	Limit      int           `json:"limit"`
	ErrorsOnly bool          `json:"errors_only"`
	Q          string        `json:"q"`
	Cursor     *logia.Cursor `json:"cursor"`
}

func (rt *runtime) applyLogiaQuery(c Cmd) map[string]any {
	if c.Origin == "mcp" || c.Origin == "remote" {
		return map[string]any{"ok": false,
			"error": "logia-query is local-only; " +
				"remote reads use diagnostics log_since"}
	}
	var a logiaQueryArgs
	if len(c.Args) > 0 {
		if err := json.Unmarshal(c.Args, &a); err != nil {
			return map[string]any{"ok": false,
				"error": "bad logia-query args: " + err.Error()}
		}
	}
	if a.Limit <= 0 {
		a.Limit = 2000
	}
	if a.Limit > 5000 {
		a.Limit = 5000
	}
	store := sink(rt.cfg, rt.st.bootID)
	if store == nil {
		return map[string]any{"ok": false,
			"error": "log sink unavailable"}
	}
	store.IngestSpoolFile(filepath.Join(
		rt.cfg.CacheDir, "logia", "spool-shell.jsonl"))
	if a.Q != "" {
		entries, err := store.Search(a.Q, a.Limit)
		if err != nil {
			return map[string]any{"ok": false,
				"error": "logia search: " + err.Error()}
		}
		return logiaQueryResponse(entries,
			logia.Cursor{BootID: store.BootID()},
			false, false)
	}
	entries, next, resync, truncated := store.Query(
		a.Cursor, a.ErrorsOnly, a.Limit)
	return logiaQueryResponse(entries, next, resync,
		truncated)
}

func logiaQueryResponse(entries []logia.Entry,
	next logia.Cursor, resync, truncated bool) map[string]any {
	// generic maps so the entries marshal as the raw
	// stored json (unknown keys intact), same shape
	// diagnostics serves.
	raw, _ := json.Marshal(entries)
	var generic []any
	_ = json.Unmarshal(raw, &generic)
	if generic == nil {
		generic = []any{}
	}
	return map[string]any{
		"ok": true, "entries": generic,
		"next_cursor": map[string]any{
			"boot_id": next.BootID, "seq": next.Seq},
		"resync": resync, "truncated": truncated,
	}
}
