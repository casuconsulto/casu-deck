package daemon

// card bus, daemon side (docs/card-bus.md phases 1-2):
// bus_url set + bus connected = daemon is desktop surface +
// executor, queue renders bus state, desktop answers post to
// the bus, resolutions execute only after hash/structure/
// class re-verification. bus_url empty or bus down = build-91
// fallback per card. Fixtures only; no card reaches oz.

import (
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"laplaya/internal/config"
)

type busHarness struct {
	*dialogueHarness
	posts []phonePost
}

func newBusHarness(t *testing.T) *busHarness {
	t.Helper()
	h := &busHarness{dialogueHarness: newDialogueHarness(t)}
	h.cfg.ApprovalBusURL = "https://mcp.example.test/cards/v1"
	h.rt.bus = &busClient{rt: h.rt, token: "bus_test",
		connected: true, lastOK: time.Now(),
		cards:    map[string]map[string]any{},
		executed: map[string]bool{}}
	h.rt.busPoster = func(path string, body map[string]any) {
		h.posts = append(h.posts, phonePost{path, body})
	}
	return h
}

func (h *busHarness) postsTo(suffix string) []phonePost {
	var out []phonePost
	for _, p := range h.posts {
		if strings.HasSuffix(p.path, suffix) {
			out = append(out, p)
		}
	}
	return out
}

// busCardView builds the bus card view casu-mcp would send
// for a parked entry, hash computed the bus way.
func busCardView(p *pendingDialogue, state string) map[string]any {
	class := p.Class
	if class == "" {
		class = "dialogue"
	}
	var fields any
	_ = json.Unmarshal(canonicalJSON(p.Fields), &fields)
	card := map[string]any{
		"id": p.ID, "kind": p.Kind, "class": class,
		"title": p.Title, "body": p.Body, "fields": fields,
		"origin": "casu-mcp", "executor": "desktop",
		"state": state, "expires_at": p.ExpiresAt,
		"paused": false,
	}
	card["card_hash"] = canonicalHash(map[string]any{
		"id": card["id"], "kind": card["kind"],
		"class": card["class"], "title": card["title"],
		"body": card["body"], "fields": fields,
		"origin": "casu-mcp", "executor": "desktop",
	})
	return card
}

func resolveView(card map[string]any, decision, via string) map[string]any {
	card["state"] = "resolved"
	card["resolution"] = map[string]any{
		"decision": decision, "answered_via": via,
		"at": time.Now().UTC().Format(time.RFC3339),
		"signed_answer": map[string]any{
			"card_id": card["id"], "card_hash": card["card_hash"],
			"decision": decision, "surface": "phone",
			"auth_method": "passcode-session", "signature": nil,
		},
	}
	return card
}

func TestBusParkActivatesAndDesktopAnswerPostsToBus(t *testing.T) {
	h := newBusHarness(t)
	resp := h.mcp("pause", "cmd-1", `{}`)
	if resp["pending"] != true || !h.rt.st.playing {
		t.Fatalf("bus pause must park, not execute: %v", resp)
	}
	p := h.rt.st.pendingDialogues[0]
	if !p.Bus {
		t.Fatal("card must be a bus card when bus connected")
	}
	activations := h.postsTo("/activate")
	if len(activations) != 1 ||
		activations[0].body["class"] != "player.transport" {
		t.Fatalf("activation post wrong: %v", h.posts)
	}
	// activation sync brings the hash; queue renders bus state
	card := busCardView(p, "pending")
	card["scheduled"] = map[string]any{
		"surface": "desktop", "decision": "yes",
		"at": time.Now().Add(120 * time.Second).UTC().
			Format(time.RFC3339),
		"answered_via": "auto:desktop",
	}
	card["present_surfaces"] = []any{"desktop", "phone"}
	h.rt.handleBusEvent(map[string]any{"type": "card.activated",
		"card": card})
	if p.BusHash == "" || p.BusScheduledVia != "auto:desktop" ||
		len(p.BusPresent) != 2 {
		t.Fatalf("queue must render bus state: %+v", p)
	}
	if !strings.HasPrefix(p.Policy, "veto:") {
		t.Fatalf("scheduled auto-yes renders veto countdown: %q",
			p.Policy)
	}
	// desktop answer posts to bus, does not resolve locally
	answer := h.answer(`{"id":"cmd-1","decision":"yes","via":"keybind"}`)
	if answer["bus"] != true || !h.rt.st.playing {
		t.Fatalf("desktop bus answer must post, not execute: %v",
			answer)
	}
	answers := h.postsTo("/answer")
	if len(answers) != 1 || answers[0].body["via_detail"] != "keybind" {
		t.Fatalf("bus answer post wrong: %v", h.posts)
	}
	signed, _ := answers[0].body["signed_answer"].(map[string]any)
	if signed["card_hash"] != p.BusHash ||
		signed["signature"] != nil ||
		signed["auth_method"] != "device-token" {
		t.Fatalf("signed-answer structure wrong: %v", signed)
	}
	// resolution event executes, via_detail preserved
	resolved := resolveView(busCardView(p, "pending"), "yes", "desktop")
	resolution := resolved["resolution"].(map[string]any)
	resolution["via_detail"] = "keybind"
	h.rt.handleBusEvent(map[string]any{"type": "card.resolved",
		"card": resolved})
	if h.rt.st.playing {
		t.Fatal("bus resolution yes must execute pause")
	}
	if len(h.results) != 1 ||
		h.results[0]["answered_via"] != "keybind" ||
		h.results[0]["decision"] != "yes" {
		t.Fatalf("result wrong: %v", h.results)
	}
	outcomes := h.postsTo("/executor-outcome")
	if len(outcomes) != 1 || outcomes[0].body["outcome"] != "executed" {
		t.Fatalf("executor outcome not reported: %v", h.posts)
	}
}

func TestBusAutoAndGlobalResolutionHonestVia(t *testing.T) {
	h := newBusHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	p := h.rt.st.pendingDialogues[0]
	h.rt.handleBusEvent(map[string]any{"card": busCardView(p, "pending")})
	resolved := resolveView(busCardView(p, "pending"), "yes",
		"auto:desktop")
	h.rt.handleBusEvent(map[string]any{"card": resolved})
	if h.rt.st.playing {
		t.Fatal("auto:desktop yes must execute")
	}
	if h.results[0]["decision"] != "auto-approved" ||
		h.results[0]["answered_via"] != "auto:desktop" {
		t.Fatalf("auto resolution must not fake a human yes: %v",
			h.results)
	}
}

func TestBusResolutionVerificationRefuses(t *testing.T) {
	for name, mutate := range map[string]func(map[string]any){
		"hash tampered": func(card map[string]any) {
			card["body"] = "tampered body"
		},
		"class smuggled": func(card map[string]any) {
			card["class"] = "hub.update"
			card["card_hash"] = canonicalHash(map[string]any{
				"id": card["id"], "kind": card["kind"],
				"class": "hub.update", "title": card["title"],
				"body": card["body"], "fields": card["fields"],
				"origin": "casu-mcp", "executor": "desktop",
			})
		},
		"signed structure missing": func(card map[string]any) {
			delete(card["resolution"].(map[string]any),
				"signed_answer")
		},
	} {
		t.Run(name, func(t *testing.T) {
			h := newBusHarness(t)
			h.mcp("pause", "cmd-1", `{}`)
			p := h.rt.st.pendingDialogues[0]
			h.rt.handleBusEvent(map[string]any{
				"card": busCardView(p, "pending")})
			resolved := resolveView(busCardView(p, "pending"),
				"yes", "phone")
			mutate(resolved)
			// keep signed structure consistent where the
			// mutation is not about it, so each case isolates
			if signed, ok := resolved["resolution"].(map[string]any)["signed_answer"].(map[string]any); ok {
				signed["card_hash"] = resolved["card_hash"]
			}
			h.rt.handleBusEvent(map[string]any{"card": resolved})
			if !h.rt.st.playing {
				t.Fatal("unverified resolution must not execute")
			}
			if len(h.results) != 1 ||
				h.results[0]["answered_via"] != "bus-refused" {
				t.Fatalf("refusal result wrong: %v", h.results)
			}
			outcomes := h.postsTo("/executor-outcome")
			if len(outcomes) != 1 ||
				outcomes[0].body["outcome"] != "refused" {
				t.Fatalf("refused outcome not reported: %v", h.posts)
			}
		})
	}
}

func TestBusReplayRefused(t *testing.T) {
	h := newBusHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	p := h.rt.st.pendingDialogues[0]
	h.rt.handleBusEvent(map[string]any{"card": busCardView(p, "pending")})
	resolved := resolveView(busCardView(p, "pending"), "yes", "phone")
	h.rt.handleBusEvent(map[string]any{"card": resolved})
	if h.rt.st.playing {
		t.Fatal("first resolution executes")
	}
	// replay: no pending card, nothing re-executes; a second
	// card with the same id is refused by the executed set
	h.rt.st.playing = true
	h.mcp("pause", "cmd-1", `{}`)
	p2 := h.rt.st.pendingDialogues[0]
	resolved2 := resolveView(busCardView(p2, "pending"), "yes", "phone")
	h.rt.handleBusEvent(map[string]any{"card": resolved2})
	if !h.rt.st.playing {
		t.Fatal("replayed resolution must not execute again")
	}
}

func TestBusDownFallsBackToBuild91(t *testing.T) {
	h := newBusHarness(t)
	h.rt.bus.connected = false
	var phonePosts []phonePost
	h.rt.phonePoster = func(path string, body map[string]any) {
		phonePosts = append(phonePosts, phonePost{path, body})
	}
	h.mcp("pause", "cmd-1", `{}`)
	p := h.rt.st.pendingDialogues[0]
	if p.Bus {
		t.Fatal("bus down: card must fall back to build-91")
	}
	if len(phonePosts) != 1 ||
		!strings.HasSuffix(phonePosts[0].path, "/live") {
		t.Fatalf("fallback must post relay live: %v", phonePosts)
	}
	// desktop answer resolves locally as build-91
	h.answer(`{"id":"cmd-1","decision":"yes"}`)
	if h.rt.st.playing {
		t.Fatal("fallback desktop yes must execute")
	}
}

func TestBusEmptyURLIsBuild91(t *testing.T) {
	h := newDialogueHarness(t) // no bus_url
	if h.rt.busEnabled() || h.rt.busActive() {
		t.Fatal("empty bus_url must be build-91")
	}
	h.mcp("pause", "cmd-1", `{}`)
	if h.rt.st.pendingDialogues[0].Bus {
		t.Fatal("empty bus_url parks a relay card, not bus")
	}
}

func TestBusDialogueResolutionAnswers(t *testing.T) {
	h := newBusHarness(t)
	h.mcp("__dialogue", "dlg-1",
		`{"title":"q?","body":"b","fields":[{"id":"note","label":"note?","type":"text"}]}`)
	p := h.rt.st.pendingDialogues[0]
	if !p.Bus {
		t.Fatal("dialogue must park on bus when connected")
	}
	activations := h.postsTo("/activate")
	if activations[0].body["class"] != "dialogue" {
		t.Fatalf("dialogue activation class: %v", activations)
	}
	h.rt.handleBusEvent(map[string]any{"card": busCardView(p, "pending")})
	resolved := resolveView(busCardView(p, "pending"), "yes", "phone")
	resolved["resolution"].(map[string]any)["answers"] =
		map[string]any{"note": "from phone"}
	h.rt.handleBusEvent(map[string]any{"card": resolved})
	if len(h.results) != 1 ||
		h.results[0]["answered_via"] != "phone" {
		t.Fatalf("dialogue result wrong: %v", h.results)
	}
	answers, _ := h.results[0]["answers"].(map[string]any)
	if answers["note"] != "from phone" {
		t.Fatalf("dialogue answers lost: %v", h.results)
	}
}

func TestBusTimeoutResolution(t *testing.T) {
	h := newBusHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	p := h.rt.st.pendingDialogues[0]
	h.rt.handleBusEvent(map[string]any{"card": busCardView(p, "pending")})
	resolved := resolveView(busCardView(p, "pending"),
		"timeout", "timeout")
	h.rt.handleBusEvent(map[string]any{"card": resolved})
	if !h.rt.st.playing {
		t.Fatal("timeout must not execute")
	}
	if h.results[0]["decision"] != "timeout" ||
		h.results[0]["answered_via"] != "timeout" {
		t.Fatalf("timeout result wrong: %v", h.results)
	}
}

func TestBusPausePostsObject(t *testing.T) {
	h := newBusHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	p := h.rt.st.pendingDialogues[0]
	h.rt.handleBusEvent(map[string]any{"card": busCardView(p, "pending")})
	_, resp := h.rt.apply(Cmd{Cmd: "dialogue-pause",
		Args: []byte(`{"id":"cmd-1","paused":true}`)})
	if resp["ok"] != true {
		t.Fatalf("bus pause verb: %v", resp)
	}
	objects := h.postsTo("/object")
	if len(objects) != 1 || objects[0].body["action"] != "pause" {
		t.Fatalf("pause must post bus object: %v", h.posts)
	}
}

func TestBusEnrollStoresTokenMcpOnly(t *testing.T) {
	h := newBusHarness(t)
	_, resp := h.rt.apply(Cmd{Cmd: "__bus_enroll",
		Args:   []byte(`{"bus_token":"bus_secret-token-value"}`),
		Origin: "remote", ID: "e1"})
	if resp["ok"] == true {
		t.Fatal("enroll must be mcp-only")
	}
	_, resp = h.rt.apply(Cmd{Cmd: "__bus_enroll",
		Args:   []byte(`{"bus_token":"bus_secret-token-value"}`),
		Origin: "mcp", ID: "e2"})
	if resp["ok"] != true {
		t.Fatalf("enroll: %v", resp)
	}
	raw, err := os.ReadFile(filepath.Join(h.cfg.CacheDir,
		"laplaya-bus-token"))
	if err != nil || !strings.Contains(string(raw),
		"bus_secret-token-value") {
		t.Fatalf("token file: %v %q", err, raw)
	}
	info, _ := os.Stat(filepath.Join(h.cfg.CacheDir,
		"laplaya-bus-token"))
	if info.Mode().Perm() != 0o600 {
		t.Fatalf("token file mode %v, want 0600", info.Mode())
	}
}

func TestDesktopSurfacePolicyTranslation(t *testing.T) {
	h := newBusHarness(t)
	policy := h.rt.desktopSurfacePolicy()
	if policy["hub.lifecycle"] != "auto-yes:120" ||
		policy["default"] != "ask" {
		t.Fatalf("migration default wrong: %v", policy)
	}
	h.cfg.ApprovalPolicies = map[string]string{
		"pause": "always", "hub-update": "veto:60",
		"player.queue": "ask",
	}
	policy = h.rt.desktopSurfacePolicy()
	if policy["player.transport"] != "auto-yes:0" ||
		policy["hub.update"] != "auto-yes:60" ||
		policy["player.queue"] != "ask" {
		t.Fatalf("legacy translation wrong: %v", policy)
	}
	h.cfg.ApprovalSurfacePolicies = map[string]string{
		"player.playback": "auto-yes:30",
	}
	policy = h.rt.desktopSurfacePolicy()
	if policy["player.playback"] != "auto-yes:30" ||
		policy["default"] != "ask" ||
		policy["hub.lifecycle"] != "" {
		t.Fatalf("explicit surface_policy must win whole: %v", policy)
	}
}

func TestBusConfigParsing(t *testing.T) {
	ini := config.ParseINI("[approval]\n" +
		"bus_url=https://mcp.example.test/cards/v1/\n" +
		"surface_policy.hub.lifecycle=auto-yes:120\n" +
		"surface_policy.default=ask\n" +
		"bus_idle_secs=240\n")
	policies := config.ParseSurfacePolicies(ini, "")
	if policies["hub.lifecycle"] != "auto-yes:120" ||
		policies["default"] != "ask" {
		t.Fatalf("surface_policy parse: %v", policies)
	}
	cfg := &config.Config{ApprovalBusURL: "https://x.test/cards/v1/"}
	if cfg.ApprovalBusURLEffective() != "https://x.test/cards/v1" {
		t.Fatal("bus url trailing slash must trim")
	}
	if cfg.ApprovalBusIdleSecsEffective() != 300 {
		t.Fatal("bus idle default must be 300")
	}
}
