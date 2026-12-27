package daemon

import (
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

// remote diagnostics (oz dec 16 2026): __diagnostics from mcp
// executes read-only with no approval card, audited
// requested+executed, result posted kind=diagnostics;
// remote origin refused; local `diagnostics` returns the
// same payload directly. payload redacted + <=80KB.

func writeDiagFile(t *testing.T, dir, name, content string) string {
	t.Helper()
	path := filepath.Join(dir, name)
	if err := os.WriteFile(path, []byte(content), 0o644); err != nil {
		t.Fatal(err)
	}
	return path
}

func diagPayload(t *testing.T, resp map[string]any) map[string]any {
	t.Helper()
	p, ok := resp["diagnostics"].(map[string]any)
	if !ok {
		t.Fatalf("response has no diagnostics payload: %v", resp)
	}
	return p
}

func TestDiagnosticsMCPExecutesNoCardAudited(t *testing.T) {
	h := newDialogueHarness(t)
	h.cfg.API = "https://api.example.test/player?oztoken=sekrit"
	writeDiagFile(t, h.cfg.CacheDir, "laplaya-daemon.log",
		"[t] daemon up\n[t] command poll 401 token expired\n")
	writeDiagFile(t, h.cfg.CacheDir, "laplaya-daemon-boots.jsonl",
		`{"event":"boot","boot_id":"b1"}`+"\n")

	resp := h.mcp("__diagnostics", "diag-1", `{"log_lines":10}`)
	if len(h.rt.st.pendingDialogues) != 0 {
		t.Fatal("diagnostics must not raise an approval card")
	}
	p := diagPayload(t, resp)
	if p["schema"] != diagnosticsSchema || p["generated_at"] == "" {
		t.Fatalf("payload header wrong: %v", p)
	}
	daemon := p["daemon"].(map[string]any)
	if daemon["has_token"] != true || daemon["api_host"] != "api.example.test" {
		t.Fatalf("daemon section wrong: %v", daemon)
	}
	if daemon["playback_state"] != "playing" ||
		daemon["queue_total"] != 1 || daemon["queue_index"] != 0 {
		t.Fatalf("daemon playback wrong: %v", daemon)
	}
	shell := p["shell"].(map[string]any)
	if shell["present"] != false {
		t.Fatalf("missing shell file must be present:false: %v", shell)
	}
	approval := p["approval"].(map[string]any)
	if approval["mode_effective"] != "ask" ||
		approval["phone_push"] != true {
		t.Fatalf("approval section wrong: %v", approval)
	}
	if boots := p["boots"].([]any); len(boots) != 1 {
		t.Fatalf("boots tail wrong: %v", boots)
	}
	logs := p["logs"].(map[string]any)
	if got := logs["daemon"].([]string); len(got) != 2 {
		t.Fatalf("daemon log tail wrong: %v", got)
	}
	if got := logs["wpf"].([]string); len(got) != 0 {
		t.Fatalf("wpf log without shell state must be empty: %v", got)
	}
	recent := p["recent_errors"].([]map[string]any)
	if len(recent) != 1 || recent[0]["source"] != "daemon" ||
		!strings.Contains(recent[0]["line"].(string), "401") {
		t.Fatalf("recent_errors wrong: %v", recent)
	}
	// result posted in the answerResult shape + diagnostics
	if len(h.results) != 1 {
		t.Fatalf("expected one posted result, got %d", len(h.results))
	}
	r := h.results[0]
	if r["decision"] != "yes" || r["executed"] != true ||
		r["kind"] != "diagnostics" || r["answered_via"] != "auto" ||
		r["diagnostics"] == nil {
		t.Fatalf("result shape wrong: %v", r)
	}
	events := h.auditEvents()
	if !hasEvent(events, "requested") || !hasEvent(events, "executed") {
		t.Fatalf("audit must record requested+executed: %v", events)
	}
	for _, e := range h.rt.st.auditTail {
		if e["cmd"] == "__diagnostics" && e["kind"] != "diagnostics" {
			t.Fatalf("audit kind wrong: %v", e)
		}
	}
}

func TestDiagnosticsRemoteRefusedLocalDirect(t *testing.T) {
	h := newDialogueHarness(t)
	_, resp := h.rt.apply(Cmd{Cmd: "__diagnostics",
		Args: []byte(`{}`), Origin: "remote", ID: "diag-r"})
	if resp["ok"] != false || resp["diagnostics"] != nil {
		t.Fatalf("remote diagnostics must refuse: %v", resp)
	}
	if len(h.results) != 0 {
		t.Fatal("remote refusal posts no result (nothing waits on it)")
	}
	if !hasEvent(h.auditEvents(), "denied") {
		t.Fatalf("remote refusal must audit denied: %v", h.auditEvents())
	}
	// local verb returns the payload directly, no audit, no post
	before := len(h.rt.st.auditTail)
	_, resp = h.rt.apply(Cmd{Cmd: "diagnostics", Args: []byte(`{}`)})
	p := diagPayload(t, resp)
	if p["schema"] != diagnosticsSchema {
		t.Fatalf("local payload wrong: %v", p)
	}
	if len(h.rt.st.auditTail) != before || len(h.results) != 0 {
		t.Fatal("local diagnostics must not audit or post")
	}
	// mcp cannot use the local verb; local cannot use __diagnostics
	resp = h.mcp("diagnostics", "diag-2", `{}`)
	if resp["ok"] != false {
		t.Fatalf("mcp diagnostics verb must refuse: %v", resp)
	}
	_, resp = h.rt.apply(Cmd{Cmd: "__diagnostics", Args: []byte(`{}`)})
	if resp["ok"] != false {
		t.Fatalf("local __diagnostics must refuse: %v", resp)
	}
}

func TestDiagnosticsRedaction(t *testing.T) {
	token := "tok-live-abcdef123456"
	cases := []struct{ in, want, notWant string }{
		{"poll failed oztoken=" + token + " retry", "oztoken=<redacted>", token},
		{"bare token value " + token + " here", "<redacted>", token},
		{`{"token":"abc123","passcode":"9999"}`, `"token":"<redacted>"`, "abc123"},
		{"passcode: 424242 ok", "passcode: <redacted>", "424242"},
		{"Authorization: Bearer xyz.token-1", "Authorization: <redacted>", "xyz.token-1"},
		{"authorization=Basic dXNlcjpwYXNz", "authorization=<redacted>", "dXNlcjpwYXNz"},
		{"api_key=sk-live-123 x-api-key: sk-live-456", "api_key=<redacted>", "sk-live"},
		{"GET https://api.example.test/player/command?oztoken=zzz&sid=1 -> 401",
			"https://api.example.test/player/command?<redacted>", "sid=1"},
		{`open C:\Users\oz\laplaya\laplaya-wpf.log failed`,
			`open ~\laplaya\laplaya-wpf.log failed`, `Users\oz`},
		{"open C:/Users/oz/laplaya.log", "open ~/laplaya.log", "Users/oz"},
		{`open \\desktop\Users\oz\log.txt`, `open ~\log.txt`, "desktop"},
		// non-secrets survive: state words are the diagnostic
		{"auth: token expired (401), has_token=true", "token expired", ""},
	}
	for _, c := range cases {
		got := redactDiagString(c.in, token)
		if !strings.Contains(got, c.want) {
			t.Errorf("redact %q = %q, want contains %q", c.in, got, c.want)
		}
		if c.notWant != "" && strings.Contains(got, c.notWant) {
			t.Errorf("redact %q = %q, must not contain %q", c.in, got, c.notWant)
		}
	}
	// payload-level: a secret planted in every section leaves
	// nowhere in the marshaled payload
	h := newDialogueHarness(t)
	h.cfg.Token = token
	h.rt.st.apiError = "GET https://x.test/p?oztoken=" + token + " 401"
	writeDiagFile(t, h.cfg.CacheDir, "laplaya-daemon.log",
		"error at C:\\Users\\oz\\x token="+token+"\n")
	resp := h.mcp("__diagnostics", "diag-3", `{}`)
	b, _ := json.Marshal(diagPayload(t, resp))
	if strings.Contains(string(b), token) || strings.Contains(string(b), `Users\\oz`) {
		t.Fatalf("payload leaked secret/user: %s", b)
	}
}

func TestDiagnosticsBudgetTrim(t *testing.T) {
	h := newDialogueHarness(t)
	var sb strings.Builder
	for i := 0; i < 200; i++ {
		fmt.Fprintf(&sb, "[t] line %03d %s\n", i, strings.Repeat("x", 900))
	}
	writeDiagFile(t, h.cfg.CacheDir, "laplaya-daemon.log", sb.String())
	writeDiagFile(t, h.cfg.CacheDir, "laplaya-daemon-stderr.log", sb.String())
	resp := h.mcp("__diagnostics", "diag-4", `{"log_lines":200}`)
	p := diagPayload(t, resp)
	b, _ := json.Marshal(p)
	if len(b) > 80000 {
		t.Fatalf("payload over 80KB budget: %d bytes", len(b))
	}
	if p["truncated"] != true {
		t.Fatal("trimmed payload must note truncated:true")
	}
	logs := p["logs"].(map[string]any)
	got := logs["daemon"].([]string)
	if len(got) == 0 || len(got) >= 200 {
		t.Fatalf("log lines must trim progressively, kept %d", len(got))
	}
	// oldest dropped first: the newest line survives
	if !strings.Contains(got[len(got)-1], "line 199") {
		t.Fatalf("newest log line must survive trim: %q", got[len(got)-1])
	}
	// small payload: not truncated
	h2 := newDialogueHarness(t)
	resp = h2.mcp("__diagnostics", "diag-5", `{}`)
	if diagPayload(t, resp)["truncated"] != false {
		t.Fatal("small payload must not claim truncated")
	}
}

func TestDiagnosticsShellStateParseAndStale(t *testing.T) {
	h := newDialogueHarness(t)
	wpfLog := writeDiagFile(t, h.cfg.CacheDir, "wpf.log",
		"[t] wpf up\n[t] error: hotkey failed\n")
	updateLog := writeDiagFile(t, h.cfg.CacheDir, "update.log",
		"[t] update applied\n")
	shell := func(updated time.Time) {
		b, _ := json.Marshal(map[string]any{
			"version": "0.1.206+build.206.abc.snapshot.273",
			"build": 273, "snapshot": 273, "component_build": 206,
			"pid": 4242,
			"started_at":         "2026-12-16T05:00:00.000Z",
			"updated_at":         updated.UTC().Format(time.RFC3339),
			"hotkeys_registered": 20, "hotkeys_total": 21,
			"hotkey_failures": []string{"ctrl+alt+win+p could not register"},
			"binds": []map[string]any{{
				"slug": "sem-lay", "action": "lay-toggle",
				"display": "ctrl+alt+win+t",
			}},
			"wpf_log_path":    wpfLog, "update_log_path": updateLog,
			"windows_build": "26100", "windows_ubr": 6725,
			"webauthn_api":    7,
			"passkey_plugins": []string{"Bitwarden enabled=1"},
			"modules": []map[string]any{{
				"id": "la.pet",
				"version": "0.3.8+build.8.abc", "build": 8,
				"history_url": "https://example/commits/main/modules/la.pet",
				"generation": 3, "state": "active",
				"source": "bundled", "last_error": "",
				"zombie_generations": []int{1},
				"overlay_elements":   []string{"irc.full"},
				"dependencies": []map[string]any{{
					"id": "brain", "state": "running",
					"pid": 777, "restarts": 2,
					"last_exit_code": 0, "last_error": "",
				}},
			}},
		})
		writeDiagFile(t, h.cfg.CacheDir, shellStateFileName, string(b))
	}
	shell(time.Now())
	resp := h.mcp("__diagnostics", "diag-6", `{}`)
	p := diagPayload(t, resp)
	sh := p["shell"].(map[string]any)
	if sh["present"] != true || sh["stale"] != false ||
		sh["snapshot"] != 273 || sh["component_build"] != 206 ||
		sh["pid"] != 4242 ||
		sh["hotkeys_registered"] != 20 || sh["hotkeys_total"] != 21 {
		t.Fatalf("shell section wrong: %v", sh)
	}
	if age, ok := sh["age_secs"].(int64); !ok || age < 0 || age > 10 {
		t.Fatalf("shell age_secs wrong: %v", sh["age_secs"])
	}
	pk := sh["passkey"].(map[string]any)
	if pk["windows_build"] != "26100" || pk["windows_ubr"] != 6725 ||
		pk["webauthn_api"] != 7 ||
		len(pk["plugins"].([]string)) != 1 {
		t.Fatalf("passkey diagnostics wrong: %v", pk)
	}
	mods := sh["modules"].([]map[string]any)
	if len(mods) != 1 || mods[0]["id"] != "la.pet" ||
		mods[0]["build"] != 8 ||
		mods[0]["history_url"] !=
			"https://example/commits/main/modules/la.pet" ||
		mods[0]["generation"] != 3 ||
		mods[0]["state"] != "active" ||
		mods[0]["source"] != "bundled" ||
		len(mods[0]["zombie_generations"].([]int)) != 1 {
		t.Fatalf("module diagnostics wrong: %v", mods)
	}
	// binds + overlay_elements + dependencies passthrough
	// (oz dec 27 2026 la.lay: shell wrote them, daemon
	// dropped them, press-does-nothing undiagnosable)
	binds := sh["binds"].([]map[string]any)
	if len(binds) != 1 || binds[0]["slug"] != "sem-lay" ||
		binds[0]["display"] != "ctrl+alt+win+t" {
		t.Fatalf("binds passthrough wrong: %v", binds)
	}
	if ov := mods[0]["overlay_elements"].([]string); len(ov) != 1 ||
		ov[0] != "irc.full" {
		t.Fatalf("overlay_elements passthrough wrong: %v", ov)
	}
	deps := mods[0]["dependencies"].([]map[string]any)
	if len(deps) != 1 || deps[0]["state"] != "running" ||
		deps[0]["pid"] != 777 {
		t.Fatalf("dependencies passthrough wrong: %v", deps)
	}
	if failures := sh["hotkey_failures"].([]string); len(failures) != 1 {
		t.Fatalf("hotkey failures wrong: %v", failures)
	}
	logs := p["logs"].(map[string]any)
	if got := logs["wpf"].([]string); len(got) != 2 {
		t.Fatalf("wpf log tail from shell path wrong: %v", got)
	}
	if got := logs["update"].([]string); len(got) != 1 {
		t.Fatalf("update log tail from shell path wrong: %v", got)
	}
	// log paths themselves never echo into the payload
	b, _ := json.Marshal(p)
	if strings.Contains(string(b), "wpf.log") && strings.Contains(string(b), h.cfg.CacheDir) {
		t.Fatalf("payload leaked shell log paths: %s", b)
	}
	// stale: updated 10 minutes ago (>180s threshold)
	shell(time.Now().Add(-10 * time.Minute))
	resp = h.mcp("__diagnostics", "diag-7", `{}`)
	sh = diagPayload(t, resp)["shell"].(map[string]any)
	if sh["present"] != true || sh["stale"] != true {
		t.Fatalf("old shell state must be present+stale: %v", sh)
	}
	// unparseable: present:false + stale, never an error
	writeDiagFile(t, h.cfg.CacheDir, shellStateFileName, "{nope")
	resp = h.mcp("__diagnostics", "diag-8", `{}`)
	sh = diagPayload(t, resp)["shell"].(map[string]any)
	if sh["present"] != false || sh["stale"] != true || sh["note"] == nil {
		t.Fatalf("unparseable shell state wrong: %v", sh)
	}
}

func TestDiagnosticsRecentErrorsAndErrorsOnly(t *testing.T) {
	windows := map[string][]string{
		"daemon": {"up", "poll timeout", "ok", "stream refused"},
		"wpf":    {"error: NRE in slider", "fine", "exception thrown"},
		"update": {"sha256 mismatch failure"},
	}
	order := []string{"daemon", "wpf", "daemon_stderr", "update"}
	recent := recentErrorsFrom(windows, order)
	if len(recent) != 5 {
		t.Fatalf("recent_errors count wrong: %v", recent)
	}
	bySource := map[string]int{}
	for _, e := range recent {
		bySource[e["source"].(string)]++
	}
	if bySource["daemon"] != 2 || bySource["wpf"] != 2 ||
		bySource["update"] != 1 {
		t.Fatalf("recent_errors sources wrong: %v", recent)
	}
	// cap: 100 errors in one source -> 50, newest kept
	many := []string{}
	for i := 0; i < 100; i++ {
		many = append(many, fmt.Sprintf("error %d", i))
	}
	recent = recentErrorsFrom(map[string][]string{"daemon": many},
		[]string{"daemon"})
	if len(recent) != recentErrorsCap ||
		recent[len(recent)-1]["line"] != "error 99" ||
		recent[0]["line"] != "error 50" {
		t.Fatalf("recent_errors cap wrong: %v ... %v",
			recent[0], recent[len(recent)-1])
	}
	// errors_only filters the log tails themselves
	h := newDialogueHarness(t)
	writeDiagFile(t, h.cfg.CacheDir, "laplaya-daemon.log",
		"up\npoll 401\nok\nheartbeat timeout\n")
	resp := h.mcp("__diagnostics", "diag-9", `{"errors_only":true}`)
	logs := diagPayload(t, resp)["logs"].(map[string]any)
	got := logs["daemon"].([]string)
	if len(got) != 2 || !strings.Contains(got[0], "401") {
		t.Fatalf("errors_only log tail wrong: %v", got)
	}
	// caps: log_lines / audit_limit clamp, defaults apply
	args, err := parseDiagnosticsArgs([]byte(
		`{"log_lines":9999,"audit_limit":9999}`))
	if err != nil || args.logLines != diagnosticsLogCap ||
		args.auditLimit != diagnosticsAuditCap {
		t.Fatalf("arg caps wrong: %+v %v", args, err)
	}
	args, _ = parseDiagnosticsArgs(nil)
	if args.logLines != 60 || args.auditLimit != 30 {
		t.Fatalf("arg defaults wrong: %+v", args)
	}
	if _, err := parseDiagnosticsArgs([]byte(`{"log_lines":"x"}`)); err == nil {
		t.Fatal("malformed args must error")
	}
}
