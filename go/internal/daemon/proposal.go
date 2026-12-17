package daemon

import (
	"encoding/json"
	"fmt"
	"net/url"
	"strings"
	"time"
)

// local-agent proposal surfacing (oz dec 16 23:22 cst):
// notification/deep-link only. signing stays phone passkey
// on approve origin; deck queue/toast never answers.
type localProposalRequest struct {
	ID           string `json:"id"`
	ProposalKind string `json:"proposal_kind"`
	Title        string `json:"title"`
	ScopeSummary string `json:"scope_summary"`
	ApproveURL   string `json:"approve_url"`
	ExpiresAt    string `json:"expires_at"`
	TimeoutSecs  int    `json:"timeout_secs"`
	Resolution   string `json:"resolution"`
}

func (rt *runtime) applyLocalProposal(c Cmd) map[string]any {
	var r localProposalRequest
	if err := json.Unmarshal(c.Args, &r); err != nil {
		return map[string]any{"ok": false, "error": "bad proposal args"}
	}
	if c.Cmd == "__local_proposal_clear" {
		if r.ID == "" {
			return map[string]any{"ok": false, "error": "id required"}
		}
		for i, p := range rt.st.pendingDialogues {
			if p.ID == r.ID && p.Kind == "proposal" {
				rt.st.pendingDialogues = append(rt.st.pendingDialogues[:i], rt.st.pendingDialogues[i+1:]...)
				rt.audit("resolved", p.ID, p.Origin, p.Kind, "__local_proposal", p.Title, map[string]any{"decision": r.Resolution, "via": "local-agent"})
				writeStatus(rt.cfg, rt.st)
				return map[string]any{"ok": true, "id": r.ID, "cleared": true}
			}
		}
		return map[string]any{"ok": true, "id": r.ID, "cleared": false}
	}
	if r.ID == "" || r.Title == "" || r.ScopeSummary == "" || r.ApproveURL == "" {
		return map[string]any{"ok": false, "error": "id/title/scope_summary/approve_url required"}
	}
	u, err := url.Parse(r.ApproveURL)
	if err != nil || u.Scheme != "https" || u.Host == "" {
		return map[string]any{"ok": false, "error": "approve_url must be https"}
	}
	expires := time.Now().Add(5 * time.Minute)
	if r.ExpiresAt != "" {
		t, err := time.Parse(time.RFC3339, r.ExpiresAt)
		if err != nil {
			return map[string]any{"ok": false, "error": "expires_at must be rfc3339"}
		}
		expires = t
	} else if r.TimeoutSecs > 0 {
		expires = time.Now().Add(time.Duration(r.TimeoutSecs) * time.Second)
	}
	if !expires.After(time.Now()) {
		return map[string]any{"ok": false, "error": "proposal already expired"}
	}
	// one pending local-agent proposal: replace same id, clear others (agent invariant)
	kept := rt.st.pendingDialogues[:0]
	for _, p := range rt.st.pendingDialogues {
		if p.Kind != "proposal" {
			kept = append(kept, p)
		}
	}
	rt.st.pendingDialogues = kept
	kind := strings.TrimSpace(r.ProposalKind)
	if kind == "" {
		kind = "grant"
	}
	p := &pendingDialogue{ID: r.ID, Kind: "proposal", Title: r.Title, Body: r.ScopeSummary, Origin: "local-agent", RequestedAt: isoNow(), ExpiresAt: expires.UTC().Format("2006-01-02T15:04:05.000Z"), TimeoutSecs: int(time.Until(expires).Seconds()), Class: "local-agent." + kind, Policy: "ask:" + fmt.Sprint(int(time.Until(expires).Seconds())), Presentation: "toast", ApproveURL: r.ApproveURL, ProposalKind: kind, expires: expires, policyKind: policyAsk}
	rt.st.pendingDialogues = append(rt.st.pendingDialogues, p)
	rt.audit("requested", p.ID, p.Origin, p.Kind, "__local_proposal", p.Title, map[string]any{"presentation": "toast", "proposal_kind": kind})
	Log(rt.cfg, fmt.Sprintf("local-agent proposal pending: %s (%s) -- sign on phone", p.Title, p.ID))
	writeStatus(rt.cfg, rt.st)
	return map[string]any{"ok": true, "pending": true, "id": p.ID, "kind": "proposal", "presentation": "toast"}
}
