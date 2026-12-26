package daemon

// card bus, daemon side (docs/card-bus.md phases 1-2, oz go
// dec 16 2026 18:17 cst): with [approval] bus_url set, the
// daemon is one surface (desktop) plus the single executor
// (v1) on the bus at /cards/v1 — not the center, router, or
// authority. casu-mcp publishes the card when it posts the
// command; the daemon parks the held command, activates the
// bus card with its rendered title/body (expected cards are
// invisible and never push until the executor confirms it
// parked), renders the approvals queue from bus state
// (scheduled standing answer, present surfaces, pause), and
// executes only on a bus resolution whose card_hash and
// signed-answer structure re-verify against the held command.
// Desktop answers/pauses post to the bus; the resolution
// event — whoever answered — is what executes, first answer
// wins bus-side.
//
// bus_url empty = build-91 exactly (park + phone relay +
// __phone_answer). bus_url set but bus unreachable/not yet
// registered = build-91 fallback per card, logged: migration
// is no-break and reversible until the bus is proven. A bus
// card whose bus dies mid-flight resolves timeout locally
// after expiry+grace, never executes late, never hangs.
//
// credential: an enrolled device token, delivered over the
// existing command channel as __bus_enroll (origin mcp only)
// and stored in cache_dir/laplaya-bus-token (0600). No new
// credential for oz to copy; a 401 rotates via re-enroll.
// signing v1 is session/device-token auth with a hash-bound
// signed-answer structure — signature null, named gap, never
// faked (see spec amendment).

import (
	"bytes"
	"crypto/sha256"
	"crypto/subtle"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"
)

type busClient struct {
	rt *runtime

	mu        sync.Mutex
	token     string
	connected bool
	lastOK    time.Time
	seq       int64
	cards     map[string]map[string]any // latest bus card views
	executed  map[string]bool           // replay guard
}

func (rt *runtime) busEnabled() bool {
	return rt.cfg.ApprovalBusURLEffective() != ""
}

// busActive: bus mode governs this card only when the bus
// client is registered and recently reachable; otherwise the
// card falls back to build-91 (see header).
func (rt *runtime) busActive() bool {
	if !rt.busEnabled() || rt.bus == nil {
		return false
	}
	rt.bus.mu.Lock()
	defer rt.bus.mu.Unlock()
	return rt.bus.connected &&
		time.Since(rt.bus.lastOK) < 90*time.Second
}

func (rt *runtime) busTokenPath() string {
	return filepath.Join(rt.cfg.CacheDir, "laplaya-bus-token")
}

func (rt *runtime) loadBusToken() string {
	b, err := os.ReadFile(rt.busTokenPath())
	if err != nil {
		return ""
	}
	return strings.TrimSpace(string(b))
}

// applyBusEnroll: __bus_enroll carries the desktop device
// token from casu-mcp over the command channel. origin mcp
// only (casu-mcp posts it server-side holding the command
// key); the token is stored, never logged, never echoed in
// a result.
func (rt *runtime) applyBusEnroll(c Cmd) map[string]any {
	if c.Origin != "mcp" {
		return map[string]any{"ok": false,
			"error": "__bus_enroll is mcp-only"}
	}
	if !rt.busEnabled() {
		return map[string]any{"ok": false,
			"error": "card bus is off ([approval] bus_url empty)"}
	}
	var a struct {
		BusToken string `json:"bus_token"`
	}
	if err := json.Unmarshal(c.Args, &a); err != nil ||
		len(a.BusToken) < 16 || len(a.BusToken) > 256 {
		return map[string]any{"ok": false,
			"error": "bus enroll token missing or malformed"}
	}
	if err := os.WriteFile(rt.busTokenPath(),
		[]byte(a.BusToken+"\n"), 0o600); err != nil {
		Log(rt.cfg, "card bus token store failed: "+err.Error())
		return map[string]any{"ok": false, "error": err.Error()}
	}
	if rt.bus != nil {
		rt.bus.mu.Lock()
		rt.bus.token = a.BusToken
		rt.bus.connected = false // re-register with the new token
		rt.bus.mu.Unlock()
	}
	rt.audit("bus-enrolled", "", c.Origin, "", c.Cmd,
		"card bus desktop token enrolled", nil)
	Log(rt.cfg, "card bus: desktop token enrolled via command channel")
	return map[string]any{"ok": true}
}

// desktopSurfacePolicy: the standing answers registered with
// the bus. Explicit surface_policy.* wins; absent that, the
// legacy [approval] policy.* translates (always ->
// auto-yes:0, veto:<s> -> auto-yes:<s>, ask -> ask) over the
// built-in migration default hub.lifecycle
// auto-yes:<default_veto_secs> + default ask — so enabling
// bus_url alone preserves veto:120 semantics as a desktop
// standing answer with phone ask.
func (rt *runtime) desktopSurfacePolicy() map[string]string {
	if len(rt.cfg.ApprovalSurfacePolicies) > 0 {
		out := map[string]string{}
		for k, v := range rt.cfg.ApprovalSurfacePolicies {
			out[k] = v
		}
		if _, ok := out["default"]; !ok {
			out["default"] = "ask"
		}
		return out
	}
	out := map[string]string{
		"hub.lifecycle": fmt.Sprintf("auto-yes:%d",
			rt.cfg.ApprovalDefaultVetoEffective()),
		"default": "ask",
	}
	for name, raw := range rt.cfg.ApprovalPolicies {
		kind, secs, ok := parsePolicyValue(raw)
		if !ok {
			continue // invalid legacy policy fails closed: ask
		}
		class := name
		if classes := approvalClasses(name); len(classes) > 0 {
			class = classes[0] // exact-command entry -> its class
		}
		switch kind {
		case policyAlways:
			out[class] = "auto-yes:0"
		case policyVeto:
			out[class] = fmt.Sprintf("auto-yes:%d", secs)
		case policyAsk:
			out[class] = "ask"
		}
	}
	return out
}

func (rt *runtime) busPresence() map[string]any {
	idle := idleSecs()
	return map[string]any{
		"present":   idle < rt.cfg.ApprovalBusIdleSecsEffective(),
		"idle_secs": idle,
	}
}

// busCall: one bus HTTP call. token may be "" only for the
// enroll trigger. Returns status, decoded body, error.
func (rt *runtime) busCall(method, path string, body any,
	timeout time.Duration) (int, map[string]any, error) {
	cfg := rt.cfg
	var reader io.Reader
	if body != nil {
		b, _ := json.Marshal(body)
		reader = bytes.NewReader(b)
	}
	req, err := http.NewRequest(method,
		cfg.ApprovalBusURLEffective()+path, reader)
	if err != nil {
		return 0, nil, err
	}
	req.Header.Set("Content-Type", "application/json")
	if rt.bus != nil {
		rt.bus.mu.Lock()
		token := rt.bus.token
		rt.bus.mu.Unlock()
		if token != "" {
			req.Header.Set("Authorization", "Bearer "+token)
		}
	}
	resp, err := httpClient(timeout).Do(req)
	if err != nil {
		return 0, nil, err
	}
	defer resp.Body.Close()
	raw, _ := io.ReadAll(io.LimitReader(resp.Body, 1<<20))
	var data map[string]any
	_ = json.Unmarshal(raw, &data)
	return resp.StatusCode, data, nil
}

func (rt *runtime) busMarkOK() {
	if rt.bus == nil {
		return
	}
	rt.bus.mu.Lock()
	rt.bus.connected = true
	rt.bus.lastOK = time.Now()
	rt.bus.mu.Unlock()
}

func (rt *runtime) busMarkDown() {
	if rt.bus == nil {
		return
	}
	rt.bus.mu.Lock()
	rt.bus.connected = false
	rt.bus.mu.Unlock()
}

// startBus runs the surface loop: enroll if needed, register
// (capabilities + standing policy + presence), then heartbeat
// + long-poll stream, dispatching events onto the main loop.
// Backoff on failure; a 401 clears the token and re-enrolls.
func (rt *runtime) startBus() {
	if !rt.busEnabled() {
		return
	}
	rt.bus = &busClient{rt: rt, token: rt.loadBusToken(),
		cards:    map[string]map[string]any{},
		executed: map[string]bool{}}
	rt.guard("card-bus", rt.busLoop)
}

func (rt *runtime) busLoop() {
	cfg := rt.cfg
	backoff := time.Second
	for {
		select {
		case <-rt.done:
			return
		default:
		}
		if rt.busToken() == "" {
			// ask casu-mcp to deliver a token over the
			// command channel; __bus_enroll lands on the
			// main loop and sets it. Enroll is rate-limited
			// bus-side; wait between triggers.
			status, _, err := rt.busCall("POST",
				"/surfaces/desktop/enroll", map[string]any{},
				apiTimeoutFor(cfg))
			if err != nil || status >= 300 {
				Log(cfg, fmt.Sprintf(
					"card bus enroll trigger failed (status %d, err %v); retrying",
					status, err))
			} else {
				Log(cfg, "card bus: enrollment requested; "+
					"token arrives over the command channel")
			}
			if !rt.busSleep(15 * time.Second) {
				return
			}
			continue
		}
		status, _, err := rt.busCall("POST", "/surfaces",
			map[string]any{
				"surface_id": "desktop",
				"kind":       "desktop",
				"capabilities": []string{"render", "answer",
					"execute", "notify"},
				"policy":   rt.desktopSurfacePolicy(),
				"presence": rt.busPresence(),
			}, apiTimeoutFor(cfg))
		if err != nil || status >= 300 {
			rt.busMarkDown()
			if status == 401 {
				rt.busClearToken("register 401")
			}
			Log(cfg, fmt.Sprintf(
				"card bus register failed (status %d, err %v); "+
					"build-91 fallback meanwhile", status, err))
			if !rt.busSleep(backoff) {
				return
			}
			backoff = min(backoff*2, 60*time.Second)
			continue
		}
		rt.busMarkOK()
		backoff = time.Second
		Log(cfg, "card bus: registered as desktop surface+executor at "+
			cfg.ApprovalBusURLEffective())
		rt.events <- event{kind: "bus-state", bus: map[string]any{
			"connected": true}}
		// heartbeat + long-poll until failure, then re-register
		for {
			rt.busCall("POST", "/surfaces/desktop/presence",
				rt.busPresence(), apiTimeoutFor(cfg))
			rt.bus.mu.Lock()
			seq := rt.bus.seq
			rt.bus.mu.Unlock()
			status, data, err := rt.busCall("GET",
				fmt.Sprintf("/stream?since=%d&wait=25", seq),
				nil, 40*time.Second)
			if err != nil || status >= 300 {
				rt.busMarkDown()
				if status == 401 {
					rt.busClearToken("stream 401")
				}
				Log(cfg, fmt.Sprintf(
					"card bus stream failed (status %d, err %v); "+
						"re-registering", status, err))
				rt.events <- event{kind: "bus-state",
					bus: map[string]any{"connected": false}}
				break
			}
			rt.busMarkOK()
			if s, ok := data["seq"].(float64); ok {
				rt.bus.mu.Lock()
				rt.bus.seq = int64(s)
				rt.bus.mu.Unlock()
			}
			events, _ := data["events"].([]any)
			for _, raw := range events {
				ev, _ := raw.(map[string]any)
				if ev == nil {
					continue
				}
				if card, _ := ev["card"].(map[string]any); card != nil {
					rt.busCacheCard(card)
				}
				select {
				case rt.events <- event{kind: "bus", bus: ev}:
				case <-rt.done:
					return
				}
			}
		}
		if !rt.busSleep(backoff) {
			return
		}
	}
}

func (rt *runtime) busSleep(d time.Duration) bool {
	select {
	case <-time.After(d):
		return true
	case <-rt.done:
		return false
	}
}

func (rt *runtime) busToken() string {
	if rt.bus == nil {
		return ""
	}
	rt.bus.mu.Lock()
	defer rt.bus.mu.Unlock()
	// the enroll verb may have landed a token in the file
	// before this client existed / after a clear
	if rt.bus.token == "" {
		rt.bus.token = rt.loadBusToken()
	}
	return rt.bus.token
}

func (rt *runtime) busClearToken(why string) {
	if rt.bus != nil {
		rt.bus.mu.Lock()
		rt.bus.token = ""
		rt.bus.mu.Unlock()
	}
	_ = os.Remove(rt.busTokenPath())
	Log(rt.cfg, "card bus token cleared ("+why+"); re-enrolling")
}

func (rt *runtime) busCacheCard(card map[string]any) {
	id, _ := card["id"].(string)
	if id == "" || rt.bus == nil {
		return
	}
	rt.bus.mu.Lock()
	rt.bus.cards[id] = card
	rt.bus.mu.Unlock()
}

func (rt *runtime) busCachedCard(id string) map[string]any {
	if rt.bus == nil {
		return nil
	}
	rt.bus.mu.Lock()
	defer rt.bus.mu.Unlock()
	return rt.bus.cards[id]
}

// busPostAsync: fire-and-forget bus post off the main loop
// (activate/answer/object/outcome). The response card, when
// present, re-enters as a bus event so state syncs through
// the one path. Failure logs; the stream/heartbeat is the
// recovery path, and expiry+grace is the fail-closed floor.
func (rt *runtime) busPostAsync(path string, body map[string]any,
	label string) {
	if rt.busPoster != nil { // test hook
		rt.busPoster(path, body)
		return
	}
	snap := rt.snap.Load()
	if snap == nil {
		snap = rt.cfg
	}
	rt.guard("bus-post", func() {
		status, data, err := rt.busCall("POST", path, body,
			apiTimeoutFor(snap))
		if err != nil || status >= 300 {
			Log(snap, fmt.Sprintf(
				"card bus %s failed (status %d, err %v)",
				label, status, err))
			if status == 401 {
				rt.busClearToken(label + " 401")
			}
			// activation 404 = publish lost (bus restart):
			// tell the main loop so the card can fall back
			// to build-91 instead of hanging.
			if label == "activate" && status == 404 {
				rt.events <- event{kind: "bus-activate-missing",
					bus: body}
			}
			return
		}
		rt.busMarkOK()
		if card, _ := data["card"].(map[string]any); card != nil {
			rt.busCacheCard(card)
			rt.events <- event{kind: "bus", bus: map[string]any{
				"type": "card.sync", "card": card}}
		}
	})
}

// busPark activates the bus card for a just-parked pending
// entry with the daemon-rendered title/body/class/expiry.
// A resolution already cached (global-allow at publish) is
// handled synchronously on the main loop.
func (rt *runtime) busPark(p *pendingDialogue) {
	p.Bus = true
	class := p.Class
	if class == "" {
		class = "dialogue"
	}
	rt.busPostAsync("/cards/"+p.ID+"/activate", map[string]any{
		"title": p.Title, "body": p.Body, "class": class,
		"expires_at": p.ExpiresAt,
		"presentation": p.Presentation,
	}, "activate")
	if card := rt.busCachedCard(p.ID); card != nil {
		rt.syncBusCard(p, card)
		if card["state"] == "resolved" {
			rt.executeBusResolution(p, card)
		}
	}
}

// syncBusCard mirrors bus state into the queue entry the
// shell renders: hash, scheduled standing answer, present
// surfaces, pause, expiry.
func (rt *runtime) syncBusCard(p *pendingDialogue,
	card map[string]any) {
	if hash, _ := card["card_hash"].(string); hash != "" {
		p.BusHash = hash
	}
	if exp, _ := card["expires_at"].(string); exp != "" {
		if t, err := time.Parse(time.RFC3339, exp); err == nil {
			p.expires = t
			p.ExpiresAt = t.UTC().Format(
				"2006-01-02T15:04:05.000Z")
		}
	}
	if paused, ok := card["paused"].(bool); ok {
		p.paused, p.Paused = paused, paused
		if paused {
			p.pausedRemaining = time.Until(p.expires)
			if p.pausedRemaining < 0 {
				p.pausedRemaining = 0
			}
			p.RemainingSecs = int(p.pausedRemaining.Seconds() + 0.999)
		} else {
			p.RemainingSecs = 0
		}
	}
	p.BusScheduledAt, p.BusScheduledVia = "", ""
	if sched, _ := card["scheduled"].(map[string]any); sched != nil {
		p.BusScheduledAt, _ = sched["at"].(string)
		p.BusScheduledVia, _ = sched["answered_via"].(string)
		// queue countdown renders veto-shaped while a standing
		// auto-yes is scheduled; ask-shaped otherwise.
		if decision, _ := sched["decision"].(string); decision == "yes" {
			if at, err := time.Parse(time.RFC3339,
				p.BusScheduledAt); err == nil {
				secs := int(time.Until(at).Seconds() + 0.999)
				if secs < 1 {
					secs = 1
				}
				p.Policy = fmt.Sprintf("veto:%d", secs)
			}
		}
	}
	p.BusPresent = nil
	if present, _ := card["present_surfaces"].([]any); present != nil {
		for _, s := range present {
			if name, ok := s.(string); ok {
				p.BusPresent = append(p.BusPresent, name)
			}
		}
	}
}

// handleBusEvent: one stream/sync event on the main loop.
func (rt *runtime) handleBusEvent(ev map[string]any) {
	card, _ := ev["card"].(map[string]any)
	if card == nil {
		return
	}
	id, _ := card["id"].(string)
	for _, p := range rt.st.pendingDialogues {
		if p.ID == id && p.Bus {
			rt.syncBusCard(p, card)
			if card["state"] == "resolved" {
				rt.executeBusResolution(p, card)
				return
			}
			writeStatus(rt.cfg, rt.st)
			return
		}
	}
	// card for a command not yet parked (or already settled):
	// the cache holds it; busPark checks on park.
}

// handleBusActivateMissing: publish lost (bus restart between
// casu-mcp publish and daemon park). Fall back to build-91
// for this card: local policy timer + phone relay.
func (rt *runtime) handleBusActivateMissing(body map[string]any) {
	// body carries no id (activate payload); find bus cards
	// with no hash yet — the ones still waiting on activation.
	for _, p := range rt.st.pendingDialogues {
		if p.Bus && p.BusHash == "" {
			Log(rt.cfg, "card bus activation missing for "+p.ID+
				"; falling back to build-91 for this card")
			p.Bus = false
			p.Policy = p.legacyPolicy.String()
			p.policyKind = p.legacyPolicy.Kind
			rt.parkPhoneCard(p)
			writeStatus(rt.cfg, rt.st)
		}
	}
}

// verifyBusResolution re-verifies a bus resolution before
// execution: card_hash recomputes from the card bytes,
// signed-answer structure binds id/hash/decision, class is
// consistent with the held command (origin-assigned class
// cannot smuggle a command into another class), resolution
// landed by expiry, and the card was not already executed.
// Returns "" when verified, else the refusal reason.
func (rt *runtime) verifyBusResolution(p *pendingDialogue,
	card map[string]any) string {
	resolution, _ := card["resolution"].(map[string]any)
	if resolution == nil {
		return "bus resolution missing"
	}
	decision, _ := resolution["decision"].(string)
	hash, _ := card["card_hash"].(string)
	fields := card["fields"]
	if fields == nil {
		fields = []any{}
	}
	recomputed := canonicalHash(map[string]any{
		"id": card["id"], "kind": card["kind"],
		"class": card["class"], "title": card["title"],
		"body": card["body"], "fields": fields,
		"origin": card["origin"], "executor": card["executor"],
	})
	if hash == "" || subtle.ConstantTimeCompare(
		[]byte(recomputed), []byte(hash)) != 1 {
		return "card_hash does not recompute from bus card bytes"
	}
	if p.BusHash != "" && subtle.ConstantTimeCompare(
		[]byte(p.BusHash), []byte(hash)) != 1 {
		return "card_hash changed since activation"
	}
	signed, _ := resolution["signed_answer"].(map[string]any)
	if signed == nil {
		return "signed-answer structure missing"
	}
	if signed["card_id"] != p.ID ||
		signed["card_hash"] != hash ||
		signed["decision"] != decision {
		return "signed-answer structure does not bind this card/decision"
	}
	if p.Kind == "approval" {
		class, _ := card["class"].(string)
		consistent := false
		for _, allowed := range approvalClasses(p.Cmd) {
			if class == allowed {
				consistent = true
			}
		}
		if !consistent {
			return fmt.Sprintf(
				"bus class %q inconsistent with held command %q",
				class, p.Cmd)
		}
	}
	if atRaw, _ := resolution["at"].(string); atRaw != "" {
		if at, err := time.Parse(time.RFC3339, atRaw); err == nil {
			if expRaw, _ := card["expires_at"].(string); expRaw != "" {
				if exp, err := time.Parse(
					time.RFC3339, expRaw); err == nil &&
					at.After(exp.Add(5*time.Second)) {
					return "resolution landed after card expiry; " +
						"never execute late"
				}
			}
		}
	}
	if rt.bus != nil {
		rt.bus.mu.Lock()
		already := rt.bus.executed[p.ID]
		rt.bus.mu.Unlock()
		if already {
			return "replay: card already executed"
		}
	}
	return ""
}

// canonicalHash mirrors casu-mcp card_bus.canonical_hash:
// sha256 hex over compact sorted-key json.
func canonicalHash(payload map[string]any) string {
	sum := sha256.Sum256(canonicalJSON(payload))
	return hex.EncodeToString(sum[:])
}

// executeBusResolution settles a pending bus card from its
// resolution event, through the same answer core desktop and
// phone answers use, with answered_via honest from the bus
// (phone / desktop / auto:<surface> / global-allow /
// veto:<surface> / timeout). Verification failure refuses:
// audited, outcome reported, result is a plain no — nothing
// executes on a resolution that does not verify.
func (rt *runtime) executeBusResolution(p *pendingDialogue,
	card map[string]any) {
	resolution, _ := card["resolution"].(map[string]any)
	if resolution == nil {
		return
	}
	if problem := rt.verifyBusResolution(p, card); problem != "" {
		Log(rt.cfg, "card bus resolution refused for "+p.ID+
			": "+problem)
		rt.audit("denied", p.ID, p.Origin, p.Kind, p.Cmd, p.Title,
			mergeExtra(map[string]any{"decision": "no",
				"via": "bus-refused",
				"text": problem}, identityAuditExtra(p)))
		rt.removePending(p.ID)
		rt.postResultWaiters(p, answerResult(p.ID, p.Kind,
			"no", "", "bus resolution refused: "+problem,
			nil, false, "bus-refused"))
		rt.busPostAsync("/cards/"+p.ID+"/executor-outcome",
			map[string]any{"outcome": "refused",
				"detail": problem}, "executor-outcome")
		writeStatus(rt.cfg, rt.st)
		return
	}
	if rt.bus != nil {
		rt.bus.mu.Lock()
		rt.bus.executed[p.ID] = true
		rt.bus.mu.Unlock()
	}
	decision, _ := resolution["decision"].(string)
	via, _ := resolution["answered_via"].(string)
	if via == "desktop" {
		if detail, _ := resolution["via_detail"].(string); detail != "" {
			via = detail // wpf / keybind, as answered locally
		}
	}
	otherKind, _ := resolution["other_kind"].(string)
	text, _ := resolution["text"].(string)
	answers, _ := resolution["answers"].(map[string]any)

	if decision == "timeout" {
		rt.removePending(p.ID)
		cmd := p.Cmd
		if cmd == "" {
			cmd = "__dialogue"
		}
		rt.audit("timeout", p.ID, p.Origin, p.Kind, cmd, p.Title,
			mergeExtra(map[string]any{"decision": "timeout",
				"via": "timeout",
				"class": p.Class, "policy": "bus"},
				identityAuditExtra(p)))
		rt.postResultWaiters(p, answerResult(p.ID, p.Kind,
			"timeout", "", "", nil, false, "timeout"))
		Log(rt.cfg, fmt.Sprintf(
			"card bus %s timed out: %s (%s) -- not executed",
			p.Kind, p.Title, p.ID))
		writeStatus(rt.cfg, rt.st)
		return
	}

	// standing/global yes is auto-approved, never a fake
	// human yes; explicit answers keep their decision.
	resultDecision := decision
	if decision == "yes" && p.Kind == "approval" &&
		(strings.HasPrefix(via, "auto:") || via == "global-allow") {
		resultDecision = "auto-approved"
	}
	args := map[string]any{
		"id": p.ID, "decision": decision,
		"other_kind": otherKind, "text": text,
		"_bus_resolution": true, "_result_decision": resultDecision,
	}
	if answers != nil {
		args["answers"] = answers
	}
	resp := rt.answerDialogueVia(args, via)
	executes := decision == "yes" ||
		(decision == "other" && otherKind == "yes-and")
	if executes {
		outcome := "executed"
		if queued, _ := resp["queued"].(bool); queued {
			outcome = "queued"
		}
		rt.busPostAsync("/cards/"+p.ID+"/executor-outcome",
			map[string]any{"outcome": outcome}, "executor-outcome")
	}
}

func (rt *runtime) removePending(id string) {
	for i, p := range rt.st.pendingDialogues {
		if p.ID == id {
			rt.st.pendingDialogues = append(
				rt.st.pendingDialogues[:i],
				rt.st.pendingDialogues[i+1:]...)
			return
		}
	}
}

// busAnswer posts a desktop answer to the bus; the resolution
// event executes. The signed-answer structure is hash-bound
// with signature null (v1 device-token auth, named gap).
func (rt *runtime) busAnswer(p *pendingDialogue,
	a map[string]any, via string) map[string]any {
	if p.BusHash == "" {
		return map[string]any{"ok": false, "error": "bus card not yet activated; retry in a moment"}
	}
	decision, _ := a["decision"].(string)
	otherKind, _ := a["other_kind"].(string)
	text, _ := a["text"].(string)
	answers, _ := a["answers"].(map[string]any)
	body := map[string]any{
		"decision": decision, "other_kind": nilOr(otherKind),
		"text": nilOr(text), "card_hash": p.BusHash,
		"via_detail": via,
		"signed_answer": map[string]any{
			"card_id": p.ID, "card_hash": p.BusHash,
			"decision": decision, "surface": "desktop",
			"auth_method": "device-token", "signature": nil,
		},
	}
	if answers != nil {
		body["answers"] = answers
	}
	rt.busPostAsync("/cards/"+p.ID+"/answer", body, "answer")
	return map[string]any{"ok": true, "id": p.ID, "kind": p.Kind,
		"pending": true, "bus": true}
}

// busObject posts veto/escalate/pause/resume for the desktop
// surface (queue interactions).
func (rt *runtime) busObject(p *pendingDialogue, action string) {
	rt.busPostAsync("/cards/"+p.ID+"/object",
		map[string]any{"action": action}, "object")
}
