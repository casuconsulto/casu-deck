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
