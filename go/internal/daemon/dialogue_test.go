package daemon

import (
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/player"
)

// mcp dialogues/approvals/views (docs/mcp-dialogues.md):
// mcp-origin playback gates behind a yes/no/other card,
// local/remote never gate, views present without executing.

type dialogueHarness struct {
	rt      *runtime
	cfg     *config.Config
	results []map[string]any
}

func newDialogueHarness(t *testing.T) *dialogueHarness {
	t.Helper()
	cfg := &config.Config{CacheDir: t.TempDir(), Token: "tok",
		ApprovalMode: "ask", ApprovalTimeoutSecs: 45, DialogueTimeoutSecs: 300}
	rt := testRuntime(cfg)
	h := &dialogueHarness{rt: rt, cfg: cfg}
	rt.resultPoster = func(result map[string]any) {
		h.results = append(h.results, result)
	}
	rt.st.queue = []player.Track{{ID: "a", Title: "Arms Dealer", Artist: "0xdade"}}
	rt.st.index = 0
	rt.st.playing = true
	rt.st.library["b"] = player.Track{ID: "b", Title: "Second Song", Artist: "Someone"}
	return h
}

func (h *dialogueHarness) mcp(cmd, id, args string) map[string]any {
	_, resp := h.rt.apply(Cmd{Cmd: cmd, Args: []byte(args), Origin: "mcp", ID: id})
	return resp
}

func (h *dialogueHarness) answer(args string) map[string]any {
	_, resp := h.rt.apply(Cmd{Cmd: "dialogue-answer", Args: []byte(args)})
	return resp
}

func (h *dialogueHarness) auditEvents() []string {
	var events []string
	for _, e := range h.rt.st.auditTail {
		events = append(events, e["event"].(string))
	}
	return events
}

func hasEvent(events []string, want string) bool {
	for _, e := range events {
		if e == want {
			return true
		}
	}
	return false
}

func TestMCPGateHoldsAndYesExecutes(t *testing.T) {
	h := newDialogueHarness(t)
	resp := h.mcp("pause", "cmd-1", `{}`)
	if resp["pending"] != true || !h.rt.st.playing {
		t.Fatalf("mcp pause must hold, not execute: resp=%v playing=%v", resp, h.rt.st.playing)
	}
	if len(h.rt.st.pendingDialogues) != 1 {
		t.Fatal("expected one pending dialogue")
	}
	p := h.rt.st.pendingDialogues[0]
	if p.Kind != "approval" || p.Title != "mcp request: pause" ||
		len(p.Fields) != 1 || p.Fields[0].ID != "decision" ||
		p.Fields[0].Type != "yes-no-other" {
		t.Fatalf("approval card shape wrong: %+v", p)
	}
	if !strings.Contains(p.Body, "pause playback") ||
		!strings.Contains(p.Body, "Arms Dealer") {
		t.Fatalf("card body must summarize plainly: %q", p.Body)
	}
	// status carries the card for wpf
	status := statusSnapshot(h.cfg, h.rt.st)
	if pd, _ := status["pending_dialogues"].([]map[string]any); len(pd) != 1 {
		t.Fatalf("status pending_dialogues: %v", status["pending_dialogues"])
	}
	if len(h.results) != 0 {
		t.Fatal("no result before answer")
	}
	resp = h.answer(`{"id":"cmd-1","decision":"yes","via":"wpf"}`)
	if resp["executed"] != true || h.rt.st.playing {
		t.Fatalf("yes must execute held pause: resp=%v playing=%v", resp, h.rt.st.playing)
	}
	if len(h.rt.st.pendingDialogues) != 0 {
		t.Fatal("card must clear after answer")
	}
	if len(h.results) != 1 || h.results[0]["decision"] != "yes" ||
		h.results[0]["executed"] != true || h.results[0]["kind"] != "approval" {
		t.Fatalf("result wrong: %v", h.results)
	}
	events := h.auditEvents()
	if !hasEvent(events, "requested") || !hasEvent(events, "approved") ||
		!hasEvent(events, "executed") {
		t.Fatalf("audit events: %v", events)
	}
}

func TestMCPGateNoDrops(t *testing.T) {
	h := newDialogueHarness(t)
	h.rt.st.playing = false
	h.mcp("play", "cmd-2", `{}`)
	resp := h.answer(`{"id":"cmd-2","decision":"no","via":"keybind"}`)
	if resp["executed"] != false || h.rt.st.playing {
		t.Fatalf("no must drop held play: resp=%v playing=%v", resp, h.rt.st.playing)
	}
	if h.results[0]["decision"] != "no" || h.results[0]["executed"] != false ||
		h.results[0]["answered_via"] != "keybind" {
		t.Fatalf("result wrong: %v", h.results[0])
	}
	if !hasEvent(h.auditEvents(), "denied") {
		t.Fatalf("audit must record denied: %v", h.auditEvents())
	}
}

func TestMCPGateOtherBothKinds(t *testing.T) {
	h := newDialogueHarness(t)
	// other / yes-and executes and carries the text back
	h.mcp("pause", "cmd-3", `{}`)
	resp := h.answer(`{"id":"cmd-3","decision":"other","other_kind":"yes-and","text":"then queue something quiet","via":"wpf"}`)
	if resp["executed"] != true || h.rt.st.playing {
		t.Fatalf("other/yes-and must execute: %v", resp)
	}
	r := h.results[0]
	if r["decision"] != "other" || r["other_kind"] != "yes-and" ||
		r["text"] != "then queue something quiet" || r["executed"] != true {
		t.Fatalf("result wrong: %v", r)
	}
	// other / no-instead drops and carries the counter-instruction
	h.mcp("play", "cmd-4", `{}`)
	resp = h.answer(`{"id":"cmd-4","decision":"other","other_kind":"no-instead","text":"play the second song instead","via":"wpf"}`)
	if resp["executed"] != false || h.rt.st.playing {
		t.Fatalf("other/no-instead must not execute: %v", resp)
	}
	r = h.results[1]
	if r["other_kind"] != "no-instead" || r["text"] != "play the second song instead" ||
		r["executed"] != false {
		t.Fatalf("result wrong: %v", r)
	}
	if !hasEvent(h.auditEvents(), "other") {
		t.Fatalf("audit must record other: %v", h.auditEvents())
	}
}

func TestMCPAutoApproveListAndModeAuto(t *testing.T) {
	h := newDialogueHarness(t)
	h.cfg.ApprovalAutoApprove = []string{"pause"}
	h.mcp("pause", "cmd-5", `{}`)
	if h.rt.st.playing || len(h.rt.st.pendingDialogues) != 0 {
		t.Fatal("auto_approve cmd must execute without a card")
	}
	if h.results[0]["decision"] != "auto-approved" || h.results[0]["executed"] != true {
		t.Fatalf("result wrong: %v", h.results[0])
	}
	if !hasEvent(h.auditEvents(), "auto-approved") {
		t.Fatalf("audit: %v", h.auditEvents())
	}
	// non-listed cmd still gates
	h.mcp("play", "cmd-6", `{}`)
	if len(h.rt.st.pendingDialogues) != 1 {
		t.Fatal("non-listed cmd must still gate")
	}
	h.answer(`{"id":"cmd-6","decision":"no"}`)

	h2 := newDialogueHarness(t)
	h2.cfg.ApprovalMode = "auto"
	h2.mcp("pause", "cmd-7", `{}`)
	if h2.rt.st.playing || len(h2.rt.st.pendingDialogues) != 0 {
		t.Fatal("mode=auto must execute immediately")
	}
	if h2.results[0]["decision"] != "auto-approved" ||
		!hasEvent(h2.auditEvents(), "auto-approved") {
		t.Fatalf("mode=auto still audits + posts: %v %v", h2.results, h2.auditEvents())
	}
}

func TestLocalAndRemoteOriginUngated(t *testing.T) {
	h := newDialogueHarness(t)
	for _, origin := range []string{"", "local", "remote", "local-approved"} {
		h.rt.st.playing = true
		h.rt.apply(Cmd{Cmd: "pause", Origin: origin})
		if h.rt.st.playing {
			t.Fatalf("origin %q must never gate", origin)
		}
		if len(h.rt.st.pendingDialogues) != 0 {
			t.Fatalf("origin %q created a card", origin)
		}
	}
	if len(h.results) != 0 {
		t.Fatal("local/remote commands post no mcp results")
	}
}

func TestMCPForbiddenAndReadOnly(t *testing.T) {
	h := newDialogueHarness(t)
	for _, cmd := range []string{"shutdown", "set-token", "reload-config",
		"dialogue-answer", "view-action", "bogus-verb"} {
		resp := h.mcp(cmd, "cmd-x-"+cmd, `{"id":"cmd-1","decision":"yes"}`)
		if resp["ok"] != false {
			t.Fatalf("mcp %s must be refused: %v", cmd, resp)
		}
	}
	if len(h.rt.st.pendingDialogues) != 0 {
		t.Fatal("refused commands must not card")
	}
	// read-only executes and answers with the payload
	resp := h.mcp("status", "cmd-8", `{}`)
	if resp["title"] != "Arms Dealer" {
		t.Fatalf("mcp status: %v", resp)
	}
	last := h.results[len(h.results)-1]
	if last["decision"] != "auto-approved" || last["response"] == nil {
		t.Fatalf("read-only result must carry response: %v", last)
	}
}

func TestDialogueValidateAndAnswer(t *testing.T) {
	h := newDialogueHarness(t)
	resp := h.mcp("__dialogue", "dlg-1", `{
		"title":"which pressing?","body":"two copies exist",
		"fields":[
			{"id":"pick","label":"which one?","type":"choice","options":["a","b"],"required":true},
			{"id":"note","label":"note","type":"text"},
			{"id":"go","label":"proceed?","type":"yes-no-other"}],
		"timeout_secs":120}`)
	if resp["pending"] != true || len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("valid dialogue must pend: %v", resp)
	}
	p := h.rt.st.pendingDialogues[0]
	if p.Kind != "dialogue" || p.TimeoutSecs != 120 || len(p.Fields) != 3 {
		t.Fatalf("dialogue shape: %+v", p)
	}
	resp = h.answer(`{"id":"dlg-1","decision":"yes","answers":{"pick":"b","note":"the loud one"},"via":"wpf"}`)
	if resp["executed"] != false || len(h.rt.st.pendingDialogues) != 0 {
		t.Fatalf("dialogue answer executes nothing: %v", resp)
	}
	r := h.results[0]
	answers, _ := r["answers"].(map[string]any)
	if r["kind"] != "dialogue" || answers["pick"] != "b" ||
		answers["note"] != "the loud one" {
		t.Fatalf("answers must round-trip: %v", r)
	}
	if !hasEvent(h.auditEvents(), "answered") {
		t.Fatalf("audit: %v", h.auditEvents())
	}

	// malformed dialogues are refused, never carded
	bad := []string{
		`{"title":"","fields":[{"id":"a","label":"x","type":"text"}]}`,
		`{"title":"` + strings.Repeat("x", 201) + `","fields":[{"id":"a","label":"x","type":"text"}]}`,
		`{"title":"t","body":"` + strings.Repeat("x", 4001) + `","fields":[{"id":"a","label":"x","type":"text"}]}`,
		`{"title":"t","fields":[]}`,
		`{"title":"t","fields":[{"id":"Bad ID","label":"x","type":"text"}]}`,
		`{"title":"t","fields":[{"id":"a","label":"x","type":"text"},{"id":"a","label":"y","type":"text"}]}`,
		`{"title":"t","fields":[{"id":"a","label":"x","type":"choice"}]}`,
		`{"title":"t","fields":[{"id":"a","label":"x","type":"slider"}]}`,
	}
	// 13 fields
	fields := make([]string, 13)
	for i := range fields {
		fields[i] = `{"id":"f` + string(rune('a'+i)) + `","label":"x","type":"text"}`
	}
	bad = append(bad, `{"title":"t","fields":[`+strings.Join(fields, ",")+`]}`)
	for i, args := range bad {
		resp := h.mcp("__dialogue", "dlg-bad", args)
		if resp["ok"] != false || len(h.rt.st.pendingDialogues) != 0 {
			t.Fatalf("bad dialogue %d must refuse: %v", i, resp)
		}
		last := h.results[len(h.results)-1]
		if last["decision"] != "invalid" {
			t.Fatalf("bad dialogue %d result: %v", i, last)
		}
	}
}

func TestDialogueTimeoutExpiry(t *testing.T) {
	h := newDialogueHarness(t)
	h.mcp("pause", "cmd-9", `{}`)
	h.mcp("__dialogue", "dlg-2",
		`{"title":"t","fields":[{"id":"a","label":"x","type":"text"}]}`)
	for _, p := range h.rt.st.pendingDialogues {
		p.expires = time.Now().Add(-time.Second)
	}
	h.rt.expireDialogues(time.Now())
	if len(h.rt.st.pendingDialogues) != 0 {
		t.Fatal("expired cards must clear")
	}
	if !h.rt.st.playing {
		t.Fatal("approval timeout is a denial: pause must not execute")
	}
	if len(h.results) != 2 {
		t.Fatalf("both timeouts post results: %v", h.results)
	}
	for _, r := range h.results {
		if r["decision"] != "timeout" || r["executed"] != false ||
			r["answered_via"] != "timeout" {
			t.Fatalf("timeout result: %v", r)
		}
	}
	if !hasEvent(h.auditEvents(), "timeout") {
		t.Fatalf("audit: %v", h.auditEvents())
	}
	// answering an expired card is an error, not a resurrection
	if resp := h.answer(`{"id":"cmd-9","decision":"yes"}`); resp["ok"] != false {
		t.Fatalf("expired card answer: %v", resp)
	}
}

func TestAuditJSONLLinesAndVerbs(t *testing.T) {
	h := newDialogueHarness(t)
	h.mcp("play-track", "cmd-10", `{"track_id":"b"}`)
	// card body names the track, not just the id
	if body := h.rt.st.pendingDialogues[0].Body; !strings.Contains(body, "Second Song") {
		t.Fatalf("body must include track title: %q", body)
	}
	h.answer(`{"id":"cmd-10","decision":"yes","via":"wpf"}`)

	b, err := os.ReadFile(filepath.Join(h.cfg.CacheDir, "laplaya-mcp-audit.jsonl"))
	if err != nil {
		t.Fatal(err)
	}
	lines := strings.Split(strings.TrimSpace(string(b)), "\n")
	if len(lines) != 3 { // requested, approved, executed
		t.Fatalf("audit lines: %d\n%s", len(lines), b)
	}
	for _, line := range lines {
		var entry map[string]any
		if json.Unmarshal([]byte(line), &entry) != nil {
			t.Fatalf("audit line not json: %s", line)
		}
		if entry["id"] != "cmd-10" || entry["origin"] != "mcp" ||
			entry["cmd"] != "play-track" || entry["ts"] == "" ||
			entry["title"] != "mcp request: play-track" {
			t.Fatalf("audit entry fields: %v", entry)
		}
	}
	// local verbs: dialogue-list / audit-list
	_, resp := h.rt.apply(Cmd{Cmd: "dialogue-list"})
	if pd, _ := resp["pending_dialogues"].([]map[string]any); len(pd) != 0 {
		t.Fatalf("dialogue-list: %v", resp)
	}
	_, resp = h.rt.apply(Cmd{Cmd: "audit-list", Args: []byte(`{"limit":2}`)})
	if audit, _ := resp["audit"].([]map[string]any); len(audit) != 2 {
		t.Fatalf("audit-list limit: %v", resp)
	}
	// status audit_tail caps at 20, chronological
	status := statusSnapshot(h.cfg, h.rt.st)
	if tail, _ := status["audit_tail"].([]map[string]any); len(tail) != 3 {
		t.Fatalf("status audit_tail: %v", status["audit_tail"])
	}
}

func TestResultPostHTTP(t *testing.T) {
	// real async path: POST {id,result} + bearer header to
	// /api/player/command/result via apiCall in guard goroutine
	got := make(chan map[string]any, 1)
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path != "/player/command/result" {
			t.Errorf("path %s", r.URL.Path)
		}
		var body map[string]any
		_ = json.NewDecoder(r.Body).Decode(&body)
		got <- body
		w.Write([]byte(`{"ok":true}`))
	}))
	defer srv.Close()
	cfg := &config.Config{API: srv.URL + "/player", CacheDir: t.TempDir(),
		Token: "sekrit", ApprovalMode: "auto"}
	rt := testRuntime(cfg) // no resultPoster hook: real post
	rt.apply(Cmd{Cmd: "pause", Origin: "mcp", ID: "cmd-11"})
	select {
	case body := <-got:
		if _, has := body["token"]; has || body["id"] != "cmd-11" {
			t.Fatalf("post body: %v", body)
		}
		result, _ := body["result"].(map[string]any)
		if result["decision"] != "auto-approved" {
			t.Fatalf("post result: %v", result)
		}
	case <-time.After(5 * time.Second):
		t.Fatal("result post never arrived")
	}
}

func TestApprovalConfigINIAndEnv(t *testing.T) {
	dir := t.TempDir()
	ini := "[approval]\nmode=auto\nauto_approve=pause, Volume\ntimeout_secs=10\ndialogue_timeout_secs=60\n"
	if err := os.WriteFile(filepath.Join(dir, "laplaya-remote.ini"),
		[]byte(ini), 0o600); err != nil {
		t.Fatal(err)
	}
	t.Setenv("LAPLAYA_DIR", dir)
	cfg := config.Load()
	if cfg.ApprovalModeEffective() != "auto" || !cfg.AutoApproves("pause") ||
		!cfg.AutoApproves("volume") || cfg.ApprovalTimeoutEffective() != 10 ||
		cfg.DialogueTimeoutEffective() != 60 {
		t.Fatalf("ini approval config: %+v", cfg)
	}
	// env wins over ini; a typo'd mode fails closed to ask
	t.Setenv("LAPLAYA_APPROVAL_MODE", "aks")
	t.Setenv("LAPLAYA_APPROVAL_TIMEOUT_SECS", "5")
	cfg = config.Load()
	if cfg.ApprovalModeEffective() != "ask" || cfg.ApprovalTimeoutEffective() != 5 {
		t.Fatalf("env override / fail-closed: %+v", cfg)
	}
	// zero-value config (test literals) defaults like production
	zero := &config.Config{}
	if zero.ApprovalModeEffective() != "ask" ||
		zero.ApprovalTimeoutEffective() != 180 ||
		zero.DialogueTimeoutEffective() != 300 {
		t.Fatal("zero-value approval defaults wrong")
	}
}

// --- agent-presented views ---

func TestViewPresentReplaceCloseExpire(t *testing.T) {
	h := newDialogueHarness(t)
	resp := h.mcp("__view", "view-cmd-1", `{
		"view_id":"ingest-progress","title":"pond ingest","present":true,
		"blocks":[
			{"type":"text","text":"downloading 12/40"},
			{"type":"progress","label":"tracks","value":12,"max":40},
			{"type":"table","columns":["track","state"],"rows":[["a","done"],["b","fetching"]]},
			{"type":"buttons","buttons":[{"id":"pause","label":"pause ingest"},
				{"id":"cancel","label":"cancel","danger":true}]},
			{"type":"field","field":{"id":"note","label":"note","type":"text"}}],
		"ttl_secs":3600}`)
	if resp["ok"] != true || len(h.rt.st.views) != 1 {
		t.Fatalf("view must store: %v", resp)
	}
	if len(h.rt.st.pendingDialogues) != 0 || !h.rt.st.playing {
		t.Fatal("presentation never gates or executes")
	}
	status := statusSnapshot(h.cfg, h.rt.st)
	views, _ := status["views"].([]map[string]any)
	if len(views) != 1 || views[0]["view_id"] != "ingest-progress" ||
		views[0]["present"] != true || views[0]["expires_at"] == "" {
		t.Fatalf("status views: %v", status["views"])
	}
	// re-post same view_id replaces in place, fresh cmd id
	resp = h.mcp("__view", "view-cmd-2", `{
		"view_id":"ingest-progress","title":"pond ingest",
		"blocks":[{"type":"progress","label":"tracks","value":40,"max":40},
			{"type":"buttons","buttons":[{"id":"ok","label":"ok"}]}]}`)
	if resp["updated"] != true || len(h.rt.st.views) != 1 ||
		len(h.rt.st.views[0].Blocks) != 2 {
		t.Fatalf("replace in place: %v views=%d", resp, len(h.rt.st.views))
	}
	// view-action posts result kind view against latest cmd id
	_, resp = h.rt.apply(Cmd{Cmd: "view-action",
		Args: []byte(`{"view_id":"ingest-progress","button":"ok","answers":{"note":"done"}}`)})
	if resp["ok"] != true || len(h.results) != 1 {
		t.Fatalf("view-action: %v results=%v", resp, h.results)
	}
	r := h.results[0]
	if r["kind"] != "view" || r["id"] != "view-cmd-2" ||
		r["view_id"] != "ingest-progress" || r["button"] != "ok" {
		t.Fatalf("view result: %v", r)
	}
	if answers, _ := r["answers"].(map[string]any); answers["note"] != "done" {
		t.Fatalf("view answers: %v", r)
	}
	// unknown button / unknown view refused; view stays up
	_, resp = h.rt.apply(Cmd{Cmd: "view-action",
		Args: []byte(`{"view_id":"ingest-progress","button":"nope"}`)})
	if resp["ok"] != false || len(h.rt.st.views) != 1 {
		t.Fatalf("unknown button: %v", resp)
	}
	// close removes; closing again is idempotent
	resp = h.mcp("__view", "view-cmd-3", `{"view_id":"ingest-progress","close":true}`)
	if resp["closed"] != true || len(h.rt.st.views) != 0 {
		t.Fatalf("close: %v", resp)
	}
	resp = h.mcp("__view", "view-cmd-4", `{"view_id":"ingest-progress","close":true}`)
	if resp["ok"] != true || resp["closed"] != false {
		t.Fatalf("idempotent close: %v", resp)
	}
	events := h.auditEvents()
	for _, want := range []string{"view-presented", "view-updated",
		"view-action", "view-closed"} {
		if !hasEvent(events, want) {
			t.Fatalf("audit missing %s: %v", want, events)
		}
	}
	// ttl expiry
	h.mcp("__view", "view-cmd-5",
		`{"view_id":"ephemeral","title":"t","blocks":[{"type":"text","text":"hi"}],"ttl_secs":10}`)
	h.rt.st.views[0].expires = time.Now().Add(-time.Second)
	h.rt.expireViews(time.Now())
	if len(h.rt.st.views) != 0 || !hasEvent(h.auditEvents(), "view-expired") {
		t.Fatalf("ttl expiry: views=%d audit=%v", len(h.rt.st.views), h.auditEvents())
	}
}

func TestViewValidation(t *testing.T) {
	h := newDialogueHarness(t)
	bad := []string{
		`{"view_id":"Bad ID","title":"t","blocks":[{"type":"text","text":"x"}]}`,
		`{"view_id":"v","title":"","blocks":[{"type":"text","text":"x"}]}`,
		`{"view_id":"v","title":"t","blocks":[]}`,
		`{"view_id":"v","title":"t","blocks":[{"type":"html","text":"<b>x</b>"}]}`,
		`{"view_id":"v","title":"t","blocks":[{"type":"progress","percent":140}]}`,
		`{"view_id":"v","title":"t","blocks":[{"type":"table","columns":["a"],"rows":[["x","y"]]}]}`,
		`{"view_id":"v","title":"t","blocks":[{"type":"buttons","buttons":[{"id":"a","label":"x"},{"id":"a","label":"y"}]}]}`,
		`{"view_id":"v","title":"t","blocks":[{"type":"field","field":{"id":"a","label":"x","type":"choice"}}]}`,
	}
	rows := make([]string, 101)
	for i := range rows {
		rows[i] = `["x"]`
	}
	bad = append(bad, `{"view_id":"v","title":"t","blocks":[{"type":"table","columns":["a"],"rows":[`+
		strings.Join(rows, ",")+`]}]}`)
	for i, args := range bad {
		resp := h.mcp("__view", "view-bad", args)
		if resp["ok"] != false || len(h.rt.st.views) != 0 {
			t.Fatalf("bad view %d must refuse: %v", i, resp)
		}
		last := h.results[len(h.results)-1]
		if last["kind"] != "view" || last["error"] == nil {
			t.Fatalf("bad view %d result: %v", i, last)
		}
	}
	if !hasEvent(h.auditEvents(), "view-refused") {
		t.Fatalf("audit: %v", h.auditEvents())
	}
	// __view is mcp-only; local presentation refused
	_, resp := h.rt.apply(Cmd{Cmd: "__view",
		Args: []byte(`{"view_id":"v","title":"t","blocks":[{"type":"text","text":"x"}]}`)})
	if resp["ok"] != false || len(h.rt.st.views) != 0 {
		t.Fatalf("local __view must refuse: %v", resp)
	}
}

// immediate-mode composition (oz ~14:17): mode append adds
// blocks to the existing surface under the 24 cap.
func TestViewAppendMode(t *testing.T) {
	h := newDialogueHarness(t)
	texts := func(prefix string, n int) string {
		parts := make([]string, n)
		for i := range parts {
			parts[i] = fmt.Sprintf(
				`{"type":"text","text":"%s%d"}`, prefix, i)
		}
		return strings.Join(parts, ",")
	}
	view := func(id string) *agentView {
		for _, v := range h.rt.st.views {
			if v.ViewID == id {
				return v
			}
		}
		return nil
	}

	// append creates a missing surface (first emitted element),
	// title required for the create
	resp := h.mcp("__view", "app-0", `{"view_id":"log","mode":"append",
		"blocks":[{"type":"text","text":"orphan"}]}`)
	if resp["ok"] != false || view("log") != nil {
		t.Fatalf("append-create without title must refuse: %v", resp)
	}
	resp = h.mcp("__view", "app-1", `{"view_id":"log","mode":"append",
		"title":"build log","present":true,"ttl_secs":7200,
		"blocks":[{"type":"text","text":"start"},
			{"type":"buttons","buttons":[{"id":"stop","label":"stop"}]}]}`)
	if resp["ok"] != true || resp["updated"] != false ||
		resp["mode"] != "append" || len(view("log").Blocks) != 2 {
		t.Fatalf("append-create: %v", resp)
	}
	// append without title/present/ttl: blocks composite,
	// title + present + ttl survive, expiry refreshes
	resp = h.mcp("__view", "app-2", `{"view_id":"log","mode":"append",
		"blocks":[{"type":"text","text":"compiling"},
			{"type":"progress","percent":50}]}`)
	v := view("log")
	if resp["ok"] != true || resp["updated"] != true ||
		resp["blocks"] != 4 || resp["dropped"] != 0 ||
		len(v.Blocks) != 4 || v.Blocks[2].Text != "compiling" ||
		v.Title != "build log" || !v.Present || v.TTLSecs != 7200 {
		t.Fatalf("append composite: %v view=%+v", resp, v)
	}
	// explicit present/title on append do update
	resp = h.mcp("__view", "app-3", `{"view_id":"log","mode":"append",
		"title":"build log 2","present":false,
		"blocks":[{"type":"text","text":"linking"}]}`)
	if v.Title != "build log 2" || v.Present || len(v.Blocks) != 5 {
		t.Fatalf("append title/present: %v view=%+v", resp, v)
	}
	// duplicate protected id across append refuses whole
	before := len(h.results)
	resp = h.mcp("__view", "app-4", `{"view_id":"log","mode":"append",
		"blocks":[{"type":"buttons","buttons":[{"id":"stop","label":"again"}]}]}`)
	if resp["ok"] != false || len(v.Blocks) != 5 ||
		len(h.results) != before+1 ||
		h.results[before]["error"] == nil ||
		!hasEvent(h.auditEvents(), "view-refused") {
		t.Fatalf("append dup button: %v results=%v", resp, h.results)
	}

	// over cap: oldest existing text drops first, protected stay
	h.mcp("__view", "app-5", `{"view_id":"feed","title":"feed","blocks":[`+
		texts("t", 20)+`,
		{"type":"buttons","buttons":[{"id":"ack","label":"ack"}]},
		{"type":"field","field":{"id":"note","label":"note","type":"text"}}]}`)
	resp = h.mcp("__view", "app-6", `{"view_id":"feed","mode":"append",
		"blocks":[`+texts("n", 5)+`]}`)
	f := view("feed")
	if resp["ok"] != true || resp["dropped"] != 3 ||
		len(f.Blocks) != 24 || f.Blocks[0].Text != "t3" ||
		f.Blocks[17].Type != "buttons" || f.Blocks[18].Type != "field" ||
		f.Blocks[23].Text != "n4" {
		t.Fatalf("append drop oldest text: %v first=%+v", resp, f.Blocks[0])
	}
	// audit carries the append + drop count
	found := false
	for _, e := range h.rt.st.auditTail {
		if e["event"] == "view-updated" && e["mode"] == "append" &&
			e["dropped"] == 3 {
			found = true
		}
	}
	if !found {
		t.Fatalf("audit append/dropped: %v", h.rt.st.auditTail)
	}

	// protected over cap refuses: 24 buttons blocks, append a
	// text line -- nothing droppable, view untouched, result
	// error + audit view-refused
	btns := make([]string, 24)
	for i := range btns {
		btns[i] = fmt.Sprintf(
			`{"type":"buttons","buttons":[{"id":"b%d","label":"b"}]}`, i)
	}
	h.mcp("__view", "app-7", `{"view_id":"full","title":"full","blocks":[`+
		strings.Join(btns, ",")+`]}`)
	before = len(h.results)
	resp = h.mcp("__view", "app-8", `{"view_id":"full","mode":"append",
		"blocks":[{"type":"text","text":"one more"}]}`)
	if resp["ok"] != false || len(view("full").Blocks) != 24 ||
		len(h.results) != before+1 ||
		h.results[before]["kind"] != "view" ||
		h.results[before]["error"] == nil {
		t.Fatalf("protected over cap: %v results=%v", resp, h.results)
	}
	// appended blocks themselves never drop to make room:
	// 23 protected + 1 text, append 2 buttons -> drop the
	// text, still one over -> refuse
	h.mcp("__view", "app-9", `{"view_id":"tight","title":"tight","blocks":[`+
		strings.Join(btns[:23], ",")+
		`,{"type":"text","text":"only"}]}`)
	resp = h.mcp("__view", "app-10", `{"view_id":"tight","mode":"append",
		"blocks":[{"type":"buttons","buttons":[{"id":"x1","label":"x"}]},
			{"type":"buttons","buttons":[{"id":"x2","label":"x"}]}]}`)
	if resp["ok"] != false || len(view("tight").Blocks) != 24 {
		t.Fatalf("append must not drop its own blocks: %v", resp)
	}

	// bad mode refuses; explicit replace still redraws whole
	resp = h.mcp("__view", "app-11", `{"view_id":"log","mode":"prepend",
		"title":"t","blocks":[{"type":"text","text":"x"}]}`)
	if resp["ok"] != false || len(view("log").Blocks) != 5 {
		t.Fatalf("bad mode: %v", resp)
	}
	resp = h.mcp("__view", "app-12", `{"view_id":"log","mode":"replace",
		"title":"fresh","blocks":[{"type":"text","text":"only"}]}`)
	if resp["ok"] != true || resp["mode"] != "replace" ||
		len(view("log").Blocks) != 1 || view("log").Title != "fresh" {
		t.Fatalf("explicit replace: %v", resp)
	}
}

// hub lifecycle (oz dec 15 2026 ~17:07 cst; policy oz
// dec 16): __hub resolves through approval policy --
// mode=auto alone never ungates it, default veto:120,
// explicit policy can ask. yes queues for wpf instead of
// executing, result posts only on hub-action-done,
// pending duplicates coalesce (card identity), queued
// duplicates refused, unclaimed expires.
func TestHubUpdateGatesAndQueues(t *testing.T) {
	h := newDialogueHarness(t)
	h.cfg.ApprovalMode = "auto"
	h.cfg.ApprovalPolicies = map[string]string{"hub-update": "ask"}
	resp := h.mcp("__hub", "hub-1", `{"action":"update","reason":"new build shipped"}`)
	if resp["pending"] != true || len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("hub update must hold an entry even in auto mode: %v", resp)
	}
	p := h.rt.st.pendingDialogues[0]
	if p.Cmd != "hub-update" || !strings.Contains(p.Body, "update casu-deck") ||
		!strings.Contains(p.Body, "new build shipped") ||
		!strings.Contains(p.Body, "nothing runs until you answer") {
		t.Fatalf("hub entry wrong: cmd=%s body=%q", p.Cmd, p.Body)
	}
	// duplicate while pending: coalesces onto the card
	// (card identity), no second card, no result yet
	resp = h.mcp("__hub", "hub-2", `{"action":"update"}`)
	if resp["coalesced"] != true ||
		len(h.rt.st.pendingDialogues) != 1 ||
		len(h.results) != 0 {
		t.Fatalf("duplicate hub update must coalesce: resp=%v results=%v", resp, h.results)
	}
	// yes queues for wpf; no result yet, not executed
	resp = h.answer(`{"id":"hub-1","decision":"yes","via":"wpf"}`)
	if resp["queued"] != true || resp["executed"] != false {
		t.Fatalf("yes must queue, not execute: %v", resp)
	}
	if len(h.results) != 0 {
		t.Fatalf("no result before hub-action-done: %v", h.results)
	}
	status := statusSnapshot(h.cfg, h.rt.st)
	ha, _ := status["hub_actions"].([]map[string]any)
	if len(ha) != 1 || ha[0]["id"] != "hub-1" || ha[0]["action"] != "update" {
		t.Fatalf("status hub_actions wrong: %v", status["hub_actions"])
	}
	// duplicate while queued: refused
	resp = h.mcp("__hub", "hub-3", `{"action":"update"}`)
	if resp["ok"] != false {
		t.Fatalf("queued duplicate must refuse: %v", resp)
	}
	// wpf reports applying -> result posts with detail/phase
	_, resp = h.rt.apply(Cmd{Cmd: "hub-action-done",
		Args: []byte(`{"id":"hub-1","ok":true,"phase":"applying","detail":"restarting into build 99"}`)})
	if resp["ok"] != true || len(h.rt.st.hubActions) != 0 {
		t.Fatalf("hub-action-done wrong: %v", resp)
	}
	last := h.results[len(h.results)-1]
	if last["decision"] != "yes" || last["executed"] != true ||
		last["action"] != "update" || last["phase"] != "applying" ||
		last["detail"] != "restarting into build 99" {
		t.Fatalf("hub result wrong: %v", last)
	}
	events := h.auditEvents()
	for _, want := range []string{"requested", "approved", "hub-queued", "executed"} {
		if !hasEvent(events, want) {
			t.Fatalf("audit missing %s: %v", want, events)
		}
	}
}

func TestHubReloadNoAndBadActionAndExpiry(t *testing.T) {
	h := newDialogueHarness(t)
	resp := h.mcp("__hub", "hub-bad", `{"action":"explode"}`)
	if resp["ok"] != false || len(h.rt.st.pendingDialogues) != 0 {
		t.Fatalf("bad hub action must refuse without a card: %v", resp)
	}
	h.mcp("__hub", "hub-r1", `{"action":"reload"}`)
	resp = h.answer(`{"id":"hub-r1","decision":"other","other_kind":"no-instead","text":"after this track","via":"wpf"}`)
	if resp["queued"] == true || len(h.rt.st.hubActions) != 0 {
		t.Fatalf("no-instead must not queue: %v", resp)
	}
	last := h.results[len(h.results)-1]
	if last["decision"] != "other" || last["executed"] != false ||
		last["text"] != "after this track" {
		t.Fatalf("veto result wrong: %v", last)
	}
	// approved but wpf never claims: expiry posts timeout
	h.mcp("__hub", "hub-r2", `{"action":"reload"}`)
	h.answer(`{"id":"hub-r2","decision":"yes","via":"wpf"}`)
	if len(h.rt.st.hubActions) != 1 {
		t.Fatal("expected queued reload")
	}
	h.rt.expireHubActions(time.Now().Add(2 * time.Hour))
	if len(h.rt.st.hubActions) != 0 {
		t.Fatal("expired action must clear")
	}
	last = h.results[len(h.results)-1]
	if last["decision"] != "timeout" || last["executed"] != false ||
		last["action"] != "reload" {
		t.Fatalf("expiry result wrong: %v", last)
	}
	// mcp can never report its own action done
	resp = h.mcp("hub-action-done", "hub-x", `{"id":"hub-r2","ok":true}`)
	if resp["ok"] != false {
		t.Fatalf("mcp hub-action-done must refuse: %v", resp)
	}
	// local hub-reload queues without a card (local never gates)
	_, resp = h.rt.apply(Cmd{Cmd: "hub-reload", Args: []byte(`{}`)})
	if resp["queued"] != true || len(h.rt.st.hubActions) != 1 {
		t.Fatalf("local hub-reload must queue ungated: %v", resp)
	}
}

// remote config-set (oz dec 17 2026): gated like lifecycle,
// settings ride hub_actions to wpf, secrets refused no card.
func TestHubConfigSetGatesAndQueues(t *testing.T) {
	h := newDialogueHarness(t)
	resp := h.mcp("__hub", "cfg-1", `{"action":"config-set","reason":"holder on","settings":[{"section":"hub","key":"holder_enabled","value":"true"},{"section":"hub","key":"holder_process_split","value":"true"}]}`)
	if resp["pending"] != true || len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("config-set must hold: %v", resp)
	}
	p := h.rt.st.pendingDialogues[0]
	if p.Cmd != "hub-config-set" ||
		!strings.Contains(p.Body, "holder_enabled=true") {
		t.Fatalf("config-set entry wrong: %s %q", p.Cmd, p.Body)
	}
	h.answer(`{"id":"cfg-1","decision":"yes","via":"wpf"}`)
	if len(h.rt.st.hubActions) != 1 ||
		h.rt.st.hubActions[0].Action != "config-set" ||
		!strings.Contains(string(h.rt.st.hubActions[0].Settings),
			"holder_process_split") {
		t.Fatalf("config-set not queued with settings: %+v",
			h.rt.st.hubActions)
	}
	resp = h.mcp("__hub", "cfg-2", `{"action":"config-set","settings":[{"section":"auth","key":"token","value":"x"}]}`)
	if resp["ok"] != false || len(h.rt.st.pendingDialogues) != 0 {
		t.Fatalf("secret config-set must refuse no card: %v", resp)
	}
}
