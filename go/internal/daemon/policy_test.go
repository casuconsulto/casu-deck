package daemon

import (
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"laplaya/internal/config"
)

// approval policy (oz dec 16 2026): ask / veto:<secs> /
// always per daemon-assigned class, hub lifecycle default
// veto:120, invalid fails closed, veto lapse is honestly
// auto-approved via veto-window.

func TestPolicyParse(t *testing.T) {
	cases := []struct {
		raw  string
		kind string
		secs int
		ok   bool
	}{
		{"ask", policyAsk, 0, true},
		{"ask:30", policyAsk, 30, true},
		{"veto:120", policyVeto, 120, true},
		{"always", policyAlways, 0, true},
		{" VETO:5 ", policyVeto, 5, true},
		{"veto", "", 0, false},               // window is the point
		{"veto:0", "", 0, false},             // no instant lapse
		{"veto:-3", "", 0, false},            //
		{"veto:soon", "", 0, false},          //
		{"always:5", "", 0, false},           //
		{"sometimes", "", 0, false},          //
		{"", "", 0, false},                   //
		{"ask:99999", policyAsk, 3600, true}, // clamped
	}
	for _, c := range cases {
		kind, secs, ok := parsePolicyValue(c.raw)
		if kind != c.kind || secs != c.secs || ok != c.ok {
			t.Errorf("parsePolicyValue(%q) = %q,%d,%v want %q,%d,%v",
				c.raw, kind, secs, ok, c.kind, c.secs, c.ok)
		}
	}
}

func TestPolicyResolveDefaultsAndPrecedence(t *testing.T) {
	h := newDialogueHarness(t)
	// defaults: lifecycle veto:120, playback ask at timeout
	if p := h.rt.resolvePolicy("hub-update"); p.String() != "veto:120" ||
		p.Class != "hub.update" || p.Source != "default" {
		t.Fatalf("hub-update default: %+v", p)
	}
	if p := h.rt.resolvePolicy("hub-reload"); p.String() != "veto:120" {
		t.Fatalf("hub-reload default: %+v", p)
	}
	if p := h.rt.resolvePolicy("pause"); p.Kind != policyAsk ||
		p.Class != "player.transport" {
		t.Fatalf("pause default: %+v", p)
	}
	// class policy, exact beats class
	h.cfg.ApprovalPolicies = map[string]string{
		"hub.lifecycle": "ask:60",
		"hub-update":    "veto:30",
		"player":        "always",
		"player.queue":  "ask",
	}
	if p := h.rt.resolvePolicy("hub-update"); p.String() != "veto:30" ||
		p.Source != "policy.hub-update" {
		t.Fatalf("exact beats class: %+v", p)
	}
	if p := h.rt.resolvePolicy("hub-reload"); p.String() != "ask:60" ||
		p.Source != "policy.hub.lifecycle" {
		t.Fatalf("class policy: %+v", p)
	}
	if p := h.rt.resolvePolicy("pause"); p.Kind != policyAlways {
		t.Fatalf("player class always: %+v", p)
	}
	if p := h.rt.resolvePolicy("queue-add"); p.Kind != policyAsk {
		t.Fatalf("specific class beats general: %+v", p)
	}
	// explicit beats legacy; legacy still works without it
	h.cfg.ApprovalPolicies = map[string]string{"pause": "ask"}
	h.cfg.ApprovalAutoApprove = []string{"pause", "volume"}
	if p := h.rt.resolvePolicy("pause"); p.Kind != policyAsk {
		t.Fatalf("explicit ask beats auto_approve: %+v", p)
	}
	if p := h.rt.resolvePolicy("volume"); p.Kind != policyAlways ||
		p.Source != "auto_approve" {
		t.Fatalf("legacy csv: %+v", p)
	}
	// mode=auto: playback always, lifecycle untouched
	h.cfg.ApprovalPolicies = nil
	h.cfg.ApprovalAutoApprove = nil
	h.cfg.ApprovalMode = "auto"
	if p := h.rt.resolvePolicy("pause"); p.Kind != policyAlways {
		t.Fatalf("mode=auto playback: %+v", p)
	}
	if p := h.rt.resolvePolicy("hub-update"); p.String() != "veto:120" {
		t.Fatalf("mode=auto must not ungate lifecycle: %+v", p)
	}
}

func TestPolicyInvalidFailsClosed(t *testing.T) {
	h := newDialogueHarness(t)
	// invalid exact must not fall through to looser class
	h.cfg.ApprovalPolicies = map[string]string{
		"hub-update":    "alwayz",
		"hub.lifecycle": "always",
	}
	p := h.rt.resolvePolicy("hub-update")
	if p.Kind != policyAsk || p.Invalid == "" {
		t.Fatalf("invalid exact must fail closed to ask: %+v", p)
	}
	resp := h.mcp("__hub", "hub-inv", `{"action":"update"}`)
	if resp["pending"] != true || len(h.rt.st.hubActions) != 0 {
		t.Fatalf("invalid policy must queue an ask entry: %v", resp)
	}
	if got := h.rt.st.pendingDialogues[0].Policy; !strings.HasPrefix(got, "ask:") {
		t.Fatalf("pending policy must be ask: %q", got)
	}
}

func TestVetoLapseExecutesPlayback(t *testing.T) {
	h := newDialogueHarness(t)
	h.cfg.ApprovalPolicies = map[string]string{"pause": "veto:10"}
	resp := h.mcp("pause", "veto-1", `{}`)
	if resp["pending"] != true || resp["policy"] != "veto:10" ||
		!h.rt.st.playing {
		t.Fatalf("veto entry must hold first: %v playing=%v",
			resp, h.rt.st.playing)
	}
	p := h.rt.st.pendingDialogues[0]
	if p.Class != "player.transport" ||
		!strings.Contains(p.Body, "auto-approves in 10s") {
		t.Fatalf("veto entry shape: class=%q body=%q", p.Class, p.Body)
	}
	h.rt.expireDialogues(time.Now().Add(time.Minute))
	if h.rt.st.playing {
		t.Fatal("veto lapse must execute the held pause")
	}
	if len(h.rt.st.pendingDialogues) != 0 || len(h.results) != 1 {
		t.Fatalf("lapse must clear + post: pending=%d results=%v",
			len(h.rt.st.pendingDialogues), h.results)
	}
	r := h.results[0]
	if r["decision"] != "auto-approved" ||
		r["answered_via"] != "veto-window" || r["executed"] != true {
		t.Fatalf("lapse result must be honest auto-approved: %v", r)
	}
	events := h.auditEvents()
	for _, want := range []string{"requested", "auto-approved", "executed"} {
		if !hasEvent(events, want) {
			t.Fatalf("audit missing %s: %v", want, events)
		}
	}
}

func TestVetoByNoAndAskTimeoutDenies(t *testing.T) {
	h := newDialogueHarness(t)
	// default hub-reload is veto:120; no vetoes it
	resp := h.mcp("__hub", "veto-no", `{"action":"reload"}`)
	if resp["pending"] != true || resp["policy"] != "veto:120" {
		t.Fatalf("hub-reload default veto: %v", resp)
	}
	h.answer(`{"id":"veto-no","decision":"no","via":"keybind"}`)
	h.rt.expireDialogues(time.Now().Add(time.Hour))
	if len(h.rt.st.hubActions) != 0 {
		t.Fatal("vetoed reload must never queue")
	}
	if h.results[0]["decision"] != "no" {
		t.Fatalf("veto result: %v", h.results)
	}
	// ask still denies on timeout
	h.mcp("pause", "ask-1", `{}`)
	h.rt.expireDialogues(time.Now().Add(time.Hour))
	if !h.rt.st.playing {
		t.Fatal("ask timeout must not execute")
	}
	last := h.results[len(h.results)-1]
	if last["decision"] != "timeout" || last["executed"] != false {
		t.Fatalf("ask timeout result: %v", last)
	}
}

func TestVetoLapseQueuesHubActionHonestly(t *testing.T) {
	h := newDialogueHarness(t)
	h.mcp("__hub", "hub-veto", `{"action":"update","reason":"build shipped"}`)
	h.rt.expireDialogues(time.Now().Add(3 * time.Minute))
	if len(h.rt.st.hubActions) != 1 {
		t.Fatal("veto lapse must queue the hub action")
	}
	if len(h.results) != 0 {
		t.Fatalf("no result until hub-action-done: %v", h.results)
	}
	_, resp := h.rt.apply(Cmd{Cmd: "hub-action-done",
		Args: []byte(`{"id":"hub-veto","ok":true,"phase":"applying","detail":"restarting"}`)})
	if resp["ok"] != true {
		t.Fatalf("hub-action-done: %v", resp)
	}
	r := h.results[len(h.results)-1]
	if r["decision"] != "auto-approved" ||
		r["answered_via"] != "veto-window" || r["executed"] != true {
		t.Fatalf("hub final result must carry auto-approved/veto-window: %v", r)
	}
	events := h.auditEvents()
	for _, want := range []string{"requested", "auto-approved",
		"hub-queued", "executed"} {
		if !hasEvent(events, want) {
			t.Fatalf("audit missing %s: %v", want, events)
		}
	}
}

func TestAlwaysSkipsQueue(t *testing.T) {
	h := newDialogueHarness(t)
	h.cfg.ApprovalPolicies = map[string]string{
		"pause": "always", "hub-reload": "always"}
	resp := h.mcp("pause", "always-1", `{}`)
	if resp["pending"] == true || h.rt.st.playing ||
		len(h.rt.st.pendingDialogues) != 0 {
		t.Fatalf("always pause must execute now: %v", resp)
	}
	if h.results[0]["decision"] != "auto-approved" ||
		h.results[0]["answered_via"] != "always" {
		t.Fatalf("always result: %v", h.results[0])
	}
	resp = h.mcp("__hub", "always-2", `{"action":"reload"}`)
	if resp["queued"] != true || len(h.rt.st.hubActions) != 1 {
		t.Fatalf("always reload must queue now: %v", resp)
	}
	_, _ = h.rt.apply(Cmd{Cmd: "hub-action-done",
		Args: []byte(`{"id":"always-2","ok":true,"detail":"done"}`)})
	r := h.results[len(h.results)-1]
	if r["decision"] != "auto-approved" || r["answered_via"] != "always" {
		t.Fatalf("always hub result: %v", r)
	}
}

func TestPauseHoldsVetoTimer(t *testing.T) {
	h := newDialogueHarness(t)
	h.mcp("__hub", "hub-pause", `{"action":"update"}`)
	_, resp := h.rt.apply(Cmd{Cmd: "dialogue-pause",
		Args: []byte(`{"id":"hub-pause","paused":true}`)})
	if resp["ok"] != true || resp["paused"] != true {
		t.Fatalf("pause verb: %v", resp)
	}
	p := h.rt.st.pendingDialogues[0]
	if !p.Paused || p.RemainingSecs <= 0 || p.RemainingSecs > 120 {
		t.Fatalf("paused entry shape: %+v", p)
	}
	// deadline passes while paused: nothing happens
	h.rt.expireDialogues(time.Now().Add(time.Hour))
	if len(h.rt.st.pendingDialogues) != 1 ||
		len(h.rt.st.hubActions) != 0 {
		t.Fatal("paused veto must not lapse")
	}
	// resume with the frozen remainder, then lapse
	_, resp = h.rt.apply(Cmd{Cmd: "dialogue-pause",
		Args: []byte(`{"id":"hub-pause","paused":false}`)})
	if resp["paused"] != false {
		t.Fatalf("resume verb: %v", resp)
	}
	h.rt.expireDialogues(time.Now().Add(time.Hour))
	if len(h.rt.st.hubActions) != 1 {
		t.Fatal("resumed veto must lapse after its remainder")
	}
	// mcp can never pause its own entry
	resp = h.mcp("dialogue-pause", "hub-x",
		`{"id":"hub-pause","paused":true}`)
	if resp["ok"] != false {
		t.Fatalf("mcp dialogue-pause must refuse: %v", resp)
	}
}

func TestPolicyConfigINIAndEnv(t *testing.T) {
	dir := t.TempDir()
	ini := "[approval]\npolicy.hub.lifecycle=ask:60\n" +
		"policy.Pause=veto:15\ntimeout_secs=90\n"
	if err := os.WriteFile(filepath.Join(dir, "laplaya-remote.ini"),
		[]byte(ini), 0o600); err != nil {
		t.Fatal(err)
	}
	t.Setenv("LAPLAYA_DIR", dir)
	cfg := config.Load()
	if cfg.ApprovalPolicies["hub.lifecycle"] != "ask:60" ||
		cfg.ApprovalPolicies["pause"] != "veto:15" ||
		cfg.ApprovalTimeoutEffective() != 90 {
		t.Fatalf("ini policy config: %+v", cfg.ApprovalPolicies)
	}
	t.Setenv("LAPLAYA_APPROVAL_POLICY", "pause=always;hub-update=ask")
	cfg = config.Load()
	if cfg.ApprovalPolicies["pause"] != "always" ||
		cfg.ApprovalPolicies["hub-update"] != "ask" ||
		cfg.ApprovalPolicies["hub.lifecycle"] != "ask:60" {
		t.Fatalf("env policy overlay: %+v", cfg.ApprovalPolicies)
	}
	// zero-value default ask timeout is 180 (queue lifetime)
	if (&config.Config{}).ApprovalTimeoutEffective() != 180 {
		t.Fatal("default approval timeout must be 180")
	}
}

// module.update class (docs/module-feed.md): module
// component applies default to ask -- never the lifecycle
// veto, never a bus standing auto-yes -- and move only on
// explicit policy.module.update / policy.module config.
func TestPolicyModuleUpdateClass(t *testing.T) {
	h := newDialogueHarness(t)
	p := h.rt.resolvePolicy("hub-module-update")
	if p.Kind != policyAsk || p.Class != "module.update" ||
		p.Source != "default" {
		t.Fatalf("module-update default must ask: %+v", p)
	}
	// hub.lifecycle policy must not reach it
	h.cfg.ApprovalPolicies = map[string]string{
		"hub.lifecycle": "always",
	}
	if p := h.rt.resolvePolicy("hub-module-update"); p.Kind != policyAsk {
		t.Fatalf("hub.lifecycle must not ungate module.update: %+v", p)
	}
	// explicit class veto, exact beats class
	h.cfg.ApprovalPolicies = map[string]string{
		"module.update":     "veto:45",
		"hub-module-update": "ask:30",
	}
	if p := h.rt.resolvePolicy("hub-module-update"); p.String() != "ask:30" ||
		p.Source != "policy.hub-module-update" {
		t.Fatalf("exact beats module.update class: %+v", p)
	}
	delete(h.cfg.ApprovalPolicies, "hub-module-update")
	if p := h.rt.resolvePolicy("hub-module-update"); p.String() != "veto:45" ||
		p.Source != "policy.module.update" {
		t.Fatalf("policy.module.update=veto:45: %+v", p)
	}
	// broader module class applies when specific absent
	h.cfg.ApprovalPolicies = map[string]string{"module": "veto:60"}
	if p := h.rt.resolvePolicy("hub-module-update"); p.String() != "veto:60" {
		t.Fatalf("policy.module fallback: %+v", p)
	}
	// mode=auto never ungates it
	h.cfg.ApprovalPolicies = nil
	h.cfg.ApprovalMode = "auto"
	if p := h.rt.resolvePolicy("hub-module-update"); p.Kind != policyAsk {
		t.Fatalf("mode=auto must not ungate module.update: %+v", p)
	}
	// bus standing answers: no module.update auto-yes by
	// default; explicit veto config translates
	h.cfg.ApprovalMode = ""
	surface := h.rt.desktopSurfacePolicy()
	if _, ok := surface["module.update"]; ok {
		t.Fatalf("bus default must not standing-answer module.update: %v", surface)
	}
	h.cfg.ApprovalPolicies = map[string]string{
		"module.update": "veto:45",
	}
	if got := h.rt.desktopSurfacePolicy()["module.update"]; got != "auto-yes:45" {
		t.Fatalf("bus translation of policy.module.update: %q", got)
	}
	// presentation floor: module installs at least toast
	if floor := presentationFloor("hub-module-update",
		approvalClasses("hub-module-update")); floor != presentToast {
		t.Fatalf("module.update presentation floor: %q", floor)
	}
}

// hub module-update action: gated ask by default, approval
// queues the module-update hub action for the shell.
func TestModuleUpdateHubActionQueues(t *testing.T) {
	h := newDialogueHarness(t)
	resp := h.mcp("__hub", "mod-1",
		`{"action":"module-update","reason":"pet fix"}`)
	if resp["pending"] != true {
		t.Fatalf("module-update must park an ask card: %v", resp)
	}
	if len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("pending dialogues: %d",
			len(h.rt.st.pendingDialogues))
	}
	pending := h.rt.st.pendingDialogues[0]
	if pending.Cmd != "hub-module-update" ||
		pending.Class != "module.update" ||
		!strings.HasPrefix(pending.Policy, "ask:") {
		t.Fatalf("pending module-update card: %+v", pending)
	}
	// duplicate while pending coalesces (card identity):
	// same card, ask-count 2, still one pending entry
	resp = h.mcp("__hub", "mod-2",
		`{"action":"module-update"}`)
	if resp["coalesced"] != true ||
		len(h.rt.st.pendingDialogues) != 1 ||
		h.rt.st.pendingDialogues[0].AskCount != 2 {
		t.Fatalf("duplicate module-update must coalesce: %v", resp)
	}
}

// per-module component-scoped pull (oz dec 28 2026):
// module-update with a modules list names its scope on
// the card, queues exactly that scope for wpf, and a
// different scope is a different card (identity keeps
// modules; same set reordered/deduped coalesces).
func TestModuleUpdateScopedQueuesModules(t *testing.T) {
	h := newDialogueHarness(t)
	resp := h.mcp("__hub", "scope-1",
		`{"action":"module-update","reason":"pet fix",`+
			`"modules":["la.pet","la.irc","la.pet"]}`)
	if resp["pending"] != true ||
		len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("scoped module-update must park: %v", resp)
	}
	pending := h.rt.st.pendingDialogues[0]
	if !strings.Contains(pending.Body,
		"modules: la.pet, la.irc only") {
		t.Fatalf("card must name scope: %q", pending.Body)
	}
	// same set, reordered: same question, coalesces
	resp = h.mcp("__hub", "scope-2",
		`{"action":"module-update",`+
			`"modules":["la.irc","la.pet"]}`)
	if resp["coalesced"] != true ||
		len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("same scope reordered must coalesce: %v",
			resp)
	}
	// narrower scope: a different question, own card
	resp = h.mcp("__hub", "scope-3",
		`{"action":"module-update","modules":["la.pet"]}`)
	if resp["pending"] != true ||
		resp["coalesced"] == true ||
		len(h.rt.st.pendingDialogues) != 2 {
		t.Fatalf("different scope must be a new card: %v",
			resp)
	}
	// unscoped: also a different card, all-modules wording
	resp = h.mcp("__hub", "scope-4",
		`{"action":"module-update"}`)
	if resp["pending"] != true ||
		len(h.rt.st.pendingDialogues) != 3 {
		t.Fatalf("unscoped must be its own card: %v", resp)
	}
	unscoped := h.rt.st.pendingDialogues[2]
	if !strings.Contains(unscoped.Body,
		"modules: all modules") {
		t.Fatalf("unscoped card wording: %q", unscoped.Body)
	}
	// yes on the scoped card queues exactly its scope
	resp = h.answer(
		`{"id":"scope-1","decision":"yes","via":"wpf"}`)
	if resp["queued"] != true ||
		len(h.rt.st.hubActions) != 1 {
		t.Fatalf("yes must queue scoped action: %v", resp)
	}
	queued := h.rt.st.hubActions[0]
	if queued.Action != "module-update" ||
		len(queued.Modules) != 2 ||
		queued.Modules[0] != "la.pet" ||
		queued.Modules[1] != "la.irc" {
		t.Fatalf("queued scope wrong: %+v", queued)
	}
	status := statusSnapshot(h.cfg, h.rt.st)
	ha, _ := status["hub_actions"].([]map[string]any)
	mods, _ := ha[0]["modules"].([]string)
	if len(ha) != 1 || len(mods) != 2 ||
		mods[0] != "la.pet" || mods[1] != "la.irc" {
		t.Fatalf("status hub_actions modules: %v",
			status["hub_actions"])
	}
}

// malformed scope refuses named with no card and no
// queued action -- never a silent widen to all
// modules. modules on a non-module-update action
// refuses the same way, on both the __hub door and
// the direct hub-* door, mcp and local alike.
func TestModuleUpdateScopeValidation(t *testing.T) {
	many := make([]string, 33)
	for i := range many {
		many[i] = fmt.Sprintf(`"m%d"`, i)
	}
	cases := []struct {
		name string
		args string
	}{
		{"not-array",
			`{"action":"module-update","modules":"la.pet"}`},
		{"null",
			`{"action":"module-update","modules":null}`},
		{"empty",
			`{"action":"module-update","modules":[]}`},
		{"too-many", `{"action":"module-update","modules":[` +
			strings.Join(many, ",") + `]}`},
		{"non-string",
			`{"action":"module-update","modules":[7]}`},
		{"uppercase",
			`{"action":"module-update","modules":["La.Pet"]}`},
		{"leading-dash",
			`{"action":"module-update","modules":["-la.pet"]}`},
		{"slash",
			`{"action":"module-update","modules":["la/pet"]}`},
		{"empty-id",
			`{"action":"module-update","modules":[""]}`},
		{"too-long", `{"action":"module-update","modules":["` +
			strings.Repeat("a", 65) + `"]}`},
		{"on-update",
			`{"action":"update","modules":["la.pet"]}`},
		{"on-reload",
			`{"action":"reload","modules":["la.pet"]}`},
		{"on-config-set", `{"action":"config-set",` +
			`"modules":["la.pet"],"settings":[` +
			`{"section":"hub","key":"holder_enabled",` +
			`"value":"true"}]}`},
	}
	for _, tc := range cases {
		h := newDialogueHarness(t)
		resp := h.mcp("__hub", "bad-"+tc.name, tc.args)
		errText, _ := resp["error"].(string)
		if resp["ok"] != false ||
			!strings.Contains(errText, "modules") ||
			len(h.rt.st.pendingDialogues) != 0 ||
			len(h.rt.st.hubActions) != 0 {
			t.Fatalf("%s: must refuse named, no card: %v",
				tc.name, resp)
		}
		if len(h.results) != 1 ||
			h.results[0]["decision"] != "no" {
			t.Fatalf("%s: refusal result: %v",
				tc.name, h.results)
		}
	}
	// direct doors: mcp hub-module-update invalid scope
	// refuses; local scoped queues ungated with scope;
	// local invalid scope queues nothing.
	h := newDialogueHarness(t)
	resp := h.mcp("hub-module-update", "direct-1",
		`{"modules":["Bad Id"]}`)
	if resp["ok"] != false ||
		len(h.rt.st.pendingDialogues) != 0 {
		t.Fatalf("direct mcp bad scope must refuse: %v",
			resp)
	}
	_, resp = h.rt.apply(Cmd{Cmd: "hub-module-update",
		Args: []byte(`{"modules":["la.pet"]}`)})
	if resp["queued"] != true ||
		len(h.rt.st.hubActions) != 1 ||
		len(h.rt.st.hubActions[0].Modules) != 1 ||
		h.rt.st.hubActions[0].Modules[0] != "la.pet" {
		t.Fatalf("local scoped must queue with scope: %v",
			resp)
	}
	_, resp = h.rt.apply(Cmd{Cmd: "hub-update",
		Args: []byte(`{"modules":["la.pet"]}`)})
	if resp["ok"] != false ||
		len(h.rt.st.hubActions) != 1 {
		t.Fatalf("local modules on update must refuse: %v",
			resp)
	}
}
