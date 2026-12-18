package daemon

import (
	"testing"
	"time"
)

func TestLocalProposalFanoutExpiryClear(t *testing.T) {
	h := newDialogueHarness(t)
	resp := h.mcp("__local_proposal", "p1", `{"id":"p1","proposal_kind":"exec","title":"exec proposal","scope_summary":"run X","approve_url":"https://approve.example/p1","timeout_secs":300}`)
	if resp["pending"] != true || len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("resp=%v pending=%d", resp, len(h.rt.st.pendingDialogues))
	}
	p := h.rt.st.pendingDialogues[0]
	if p.Kind != "proposal" || p.Presentation != "toast" || p.ApproveURL == "" {
		t.Fatalf("shape %+v", p)
	}
	if r := h.answer(`{"id":"p1","decision":"yes"}`); r["ok"] != false {
		t.Fatalf("deck must not answer proposal: %v", r)
	}
	// local direct refused
	_, r2 := h.rt.apply(Cmd{Cmd: "__local_proposal", Origin: "local", Args: []byte(`{"id":"p2","title":"x","scope_summary":"y","approve_url":"https://a.example"}`)})
	if r2["ok"] != false {
		t.Fatalf("agent-direct must refuse: %v", r2)
	}
	// clear on resolve
	resp = h.mcp("__local_proposal_clear", "p1", `{"id":"p1","resolution":"approved"}`)
	if resp["cleared"] != true || len(h.rt.st.pendingDialogues) != 0 {
		t.Fatalf("clear %v", resp)
	}
	// expiry clears, no result post
	h.mcp("__local_proposal", "p3", `{"id":"p3","title":"x","scope_summary":"y","approve_url":"https://a.example","timeout_secs":1}`)
	h.rt.expireDialogues(time.Now().Add(2 * time.Second))
	if len(h.rt.st.pendingDialogues) != 0 || len(h.results) != 0 {
		t.Fatalf("expiry pending=%d results=%v", len(h.rt.st.pendingDialogues), h.results)
	}
}

// dedupe/escalate (oz dec 18 2026): same-id repeats inside
// 60s dedupe (no surface_seq bump), at/after 60s escalate
// (bump = wpf re-toast), clear ends the window so the next
// publish surfaces fresh. every response, errors included,
// carries a label field.
func TestLocalProposalDedupeEscalateClearLabel(t *testing.T) {
	h := newDialogueHarness(t)
	args := `{"id":"p1","proposal_kind":"ssh","title":"ssh proposal","scope_summary":"open ssh","approve_url":"https://approve.example/p1","timeout_secs":600}`
	resp := h.mcp("__local_proposal", "p1", args)
	if resp["surface_seq"] != 1 || resp["label"] != "local-agent ssh proposal: ssh proposal" {
		t.Fatalf("first resp=%v", resp)
	}
	// repeat inside window: deduped, same seq, still one entry
	resp = h.mcp("__local_proposal", "p1", args)
	if resp["deduped"] != true || resp["surface_seq"] != 1 ||
		len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("dedupe resp=%v pending=%d", resp,
			len(h.rt.st.pendingDialogues))
	}
	// age the surface past the window: repeat escalates
	h.rt.st.pendingDialogues[0].surfacedAt =
		time.Now().Add(-61 * time.Second)
	resp = h.mcp("__local_proposal", "p1", args)
	if resp["escalated"] != true || resp["surface_seq"] != 2 ||
		len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("escalate resp=%v pending=%d", resp,
			len(h.rt.st.pendingDialogues))
	}
	// immediate repeat after escalation dedupes again
	resp = h.mcp("__local_proposal", "p1", args)
	if resp["deduped"] != true || resp["surface_seq"] != 2 {
		t.Fatalf("post-escalate dedupe resp=%v", resp)
	}
	// clear ends it: same id surfaces fresh at seq 1
	resp = h.mcp("__local_proposal_clear", "p1",
		`{"id":"p1","resolution":"denied"}`)
	if resp["cleared"] != true || resp["label"] == nil ||
		resp["label"] == "" {
		t.Fatalf("clear resp=%v", resp)
	}
	resp = h.mcp("__local_proposal", "p1", args)
	if resp["deduped"] == true || resp["surface_seq"] != 1 {
		t.Fatalf("fresh-after-clear resp=%v", resp)
	}
	// errors carry label too
	resp = h.mcp("__local_proposal", "bad",
		`{"id":"bad","proposal_kind":"exec","title":"x"}`)
	if resp["ok"] != false ||
		resp["label"] != "local-agent exec proposal: x" {
		t.Fatalf("error resp=%v", resp)
	}
}
