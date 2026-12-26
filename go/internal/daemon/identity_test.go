package daemon

import (
	"encoding/json"
	"strings"
	"testing"
)

// approval card identity (spec approval-card-identity
// slice 1): same question three times while pending =
// one card, ask-count 3, one resolution answers all
// three waiters. widened scope = new card. consequence
// line on every card kind. ledger carries key + count.

func TestCardIdentityCoalescesTripleAsk(t *testing.T) {
	h := newDialogueHarness(t)
	r1 := h.mcp("pause", "cmd-a", `{}`)
	r2 := h.mcp("pause", "cmd-b", `{"reason":"retry"}`)
	r3 := h.mcp("pause", "cmd-c", `{}`)
	if r1["coalesced"] == true || r2["coalesced"] != true ||
		r3["coalesced"] != true {
		t.Fatalf("coalesce flags: %v %v %v", r1, r2, r3)
	}
	if len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("one card expected, got %d",
			len(h.rt.st.pendingDialogues))
	}
	p := h.rt.st.pendingDialogues[0]
	if p.AskCount != 3 || p.DedupeKey == "" ||
		p.LastAskedAt == "" || len(p.waiters) != 2 {
		t.Fatalf("identity wrong: %+v waiters=%v", p, p.waiters)
	}
	if r3["ask_count"] != 3 ||
		r3["dedupe_key"] != p.DedupeKey ||
		r2["id"] != "cmd-a" {
		t.Fatalf("coalesced resp wrong: %v %v", r2, r3)
	}
	// consequence opens the body, raw description below
	if !strings.HasPrefix(p.Body, "yes:") ||
		!strings.Contains(p.Body, "no:") ||
		!strings.Contains(p.Body, "silence:") ||
		!strings.Contains(p.Body, "pause playback") ||
		p.Consequence == "" {
		t.Fatalf("consequence missing: %q", p.Body)
	}
	// status carries identity for surfaces
	status := statusSnapshot(h.cfg, h.rt.st)
	pd, _ := status["pending_dialogues"].([]map[string]any)
	if len(pd) != 1 || pd[0]["ask_count"] != float64(3) ||
		pd[0]["dedupe_key"] != p.DedupeKey {
		t.Fatalf("status identity: %v", pd)
	}
	// one resolution answers all three waiters, once
	resp := h.answer(`{"id":"cmd-a","decision":"yes","via":"wpf"}`)
	if resp["executed"] != true || h.rt.st.playing {
		t.Fatalf("yes must execute once: %v", resp)
	}
	if len(h.results) != 3 {
		t.Fatalf("three waiter results expected: %v",
			h.results)
	}
	ids := map[string]bool{}
	for _, r := range h.results {
		ids[r["id"].(string)] = true
		if r["decision"] != "yes" || r["executed"] != true {
			t.Fatalf("waiter result wrong: %v", r)
		}
	}
	if !ids["cmd-a"] || !ids["cmd-b"] || !ids["cmd-c"] {
		t.Fatalf("waiter ids: %v", ids)
	}
	// ledger: key + ask-count on the resolved entry
	entries := h.rt.localAuditHistory()
	if len(entries) != 1 || entries[0].DedupeKey != p.DedupeKey ||
		entries[0].AskCount != 3 ||
		entries[0].Resolution != "approved" {
		t.Fatalf("ledger identity: %+v", entries)
	}
	if !hasEvent(h.auditEvents(), "asked-again") {
		t.Fatalf("audit must record re-asks: %v",
			h.auditEvents())
	}
}

func TestCardIdentityWidenedScopeNewCard(t *testing.T) {
	h := newDialogueHarness(t)
	h.mcp("volume", "vol-1", `{"level":40}`)
	// same command, different action bytes: new question
	r := h.mcp("volume", "vol-2", `{"level":90}`)
	if r["coalesced"] == true ||
		len(h.rt.st.pendingDialogues) != 2 {
		t.Fatalf("widened scope must park its own card: %v pending=%d",
			r, len(h.rt.st.pendingDialogues))
	}
	// key order / narration do not widen scope
	r = h.mcp("volume", "vol-3",
		`{"reason":"again","level":40}`)
	if r["coalesced"] != true ||
		len(h.rt.st.pendingDialogues) != 2 {
		t.Fatalf("same action must coalesce: %v", r)
	}
	// canonical bytes: key order irrelevant, numbers kept
	a := canonicalActionBytes(
		json.RawMessage(`{"b":1,"a":2}`))
	b := canonicalActionBytes(
		json.RawMessage(`{"a":2,"b":1,"presentation":"card"}`))
	if string(a) != string(b) {
		t.Fatalf("canonical mismatch: %s vs %s", a, b)
	}
}

func TestCardIdentityDialogueCoalescesAndExpires(t *testing.T) {
	h := newDialogueHarness(t)
	args := `{"title":"pick","body":"which?","fields":[{"id":"x","label":"x","type":"text"}]}`
	h.mcp("__dialogue", "dlg-a", args)
	r := h.mcp("__dialogue", "dlg-b", args)
	if r["coalesced"] != true ||
		len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("dialogue must coalesce: %v", r)
	}
	p := h.rt.st.pendingDialogues[0]
	if !strings.Contains(p.Body, "nothing runs") ||
		!strings.Contains(p.Body, "which?") {
		t.Fatalf("dialogue consequence: %q", p.Body)
	}
	h.rt.expireDialogues(p.expires.Add(1))
	if len(h.results) != 2 {
		t.Fatalf("expiry answers both waiters: %v",
			h.results)
	}
	for _, res := range h.results {
		if res["decision"] != "timeout" {
			t.Fatalf("timeout result: %v", res)
		}
	}
}

func TestCardIdentityHubWaitersAnsweredOnDone(t *testing.T) {
	h := newDialogueHarness(t)
	h.mcp("__hub", "hub-a", `{"action":"reload"}`)
	r := h.mcp("__hub", "hub-b",
		`{"action":"reload","reason":"retry"}`)
	if r["coalesced"] != true ||
		len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("hub repeat must coalesce: %v pending=%d",
			r, len(h.rt.st.pendingDialogues))
	}
	h.answer(`{"id":"hub-a","decision":"yes","via":"wpf"}`)
	if len(h.rt.st.hubActions) != 1 ||
		len(h.rt.st.hubActions[0].waiters) != 1 {
		t.Fatalf("hub action waiters: %+v",
			h.rt.st.hubActions)
	}
	if len(h.results) != 0 {
		t.Fatal("no result before hub-action-done")
	}
	_, resp := h.rt.apply(Cmd{Cmd: "hub-action-done",
		Args: []byte(`{"id":"hub-a","ok":true,"detail":"reloaded"}`)})
	if resp["ok"] != true || len(h.results) != 2 {
		t.Fatalf("done must answer both waiters: %v %v",
			resp, h.results)
	}
}

func TestConsequenceLinePerKind(t *testing.T) {
	ask := consequenceLine("approval", "pause",
		approvalPolicy{Kind: policyAsk}, 180)
	veto := consequenceLine("approval", "hub-update",
		approvalPolicy{Kind: policyVeto}, 120)
	dlg := consequenceLine("dialogue", "",
		approvalPolicy{Kind: policyAsk}, 300)
	prop := consequenceLine("proposal", "",
		approvalPolicy{Kind: policyAsk}, 0)
	for name, line := range map[string]string{
		"ask": ask, "veto": veto, "dialogue": dlg,
		"proposal": prop} {
		if line == "" {
			t.Fatalf("%s consequence empty", name)
		}
	}
	if !strings.Contains(ask, "expires in 180s as a no") ||
		!strings.Contains(veto, "veto window lapses") ||
		!strings.Contains(veto, "one-time consent") ||
		!strings.Contains(dlg, "nothing runs") ||
		!strings.Contains(prop, "exactly as scoped") {
		t.Fatalf("consequence lines: %q %q %q %q",
			ask, veto, dlg, prop)
	}
}
