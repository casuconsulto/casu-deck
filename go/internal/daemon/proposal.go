package daemon

import (
	"encoding/json"
	"fmt"
	"net/url"
	"strings"
	"time"
)

// local-agent proposal surfacing (oz dec 16 23:22 cst):
// queue + toast; signing is passkey (phone page or native
// deck, docs/local-agent-proposals.md), never a plain
// deck answer.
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

// proposalDedupeWindow: same-id __local_proposal repeats
// inside this window dedupe (update in place, no re-toast,
// no re-audit); a repeat at/after it escalates (surface_seq
// bump, wpf re-toasts). __local_proposal_clear (or expiry,
// or a different proposal replacing it) ends the window:
// the next publish of that id surfaces fresh. (oz dec 18
// 2026, deck-side seam; casu-mcp lane told separately.)
const proposalDedupeWindow = 60 * time.Second

// proposalLabel is the human label riding every
// __local_proposal response, errors included, so callers
// and logs never have to reconstruct what failed.
func proposalLabel(kind, title string) string {
	if kind == "" {
		kind = "grant"
	}
	label := "local-agent " + kind + " proposal"
	if title != "" {
		label += ": " + title
	}
	return label
}

func proposalError(kind, title, msg string) map[string]any {
	return map[string]any{"ok": false, "error": msg,
		"label": proposalLabel(kind, title)}
}

func (rt *runtime) applyLocalProposal(c Cmd) map[string]any {
	var r localProposalRequest
	if err := json.Unmarshal(c.Args, &r); err != nil {
		return proposalError("", "", "bad proposal args")
	}
	kind := strings.TrimSpace(r.ProposalKind)
	if c.Cmd == "__local_proposal_clear" {
		if r.ID == "" {
			return proposalError(kind, r.Title, "id required")
		}
		for i, p := range rt.st.pendingDialogues {
			if p.ID == r.ID && p.Kind == "proposal" {
				rt.st.pendingDialogues = append(rt.st.pendingDialogues[:i], rt.st.pendingDialogues[i+1:]...)
				rt.audit("resolved", p.ID, p.Origin, p.Kind, "__local_proposal", p.Title, map[string]any{"decision": r.Resolution, "via": "local-agent"})
				writeStatus(rt.cfg, rt.st)
				return map[string]any{"ok": true, "id": r.ID, "cleared": true,
					"label": proposalLabel(p.ProposalKind, p.Title)}
			}
		}
		return map[string]any{"ok": true, "id": r.ID, "cleared": false,
			"label": proposalLabel(kind, r.Title)}
	}
	if r.ID == "" || r.Title == "" || r.ScopeSummary == "" || r.ApproveURL == "" {
		return proposalError(kind, r.Title,
			"id/title/scope_summary/approve_url required")
	}
	u, err := url.Parse(r.ApproveURL)
	if err != nil || u.Scheme != "https" || u.Host == "" {
		return proposalError(kind, r.Title,
			"approve_url must be https")
	}
	now := time.Now()
	expires := now.Add(5 * time.Minute)
	if r.ExpiresAt != "" {
		t, err := time.Parse(time.RFC3339, r.ExpiresAt)
		if err != nil {
			return proposalError(kind, r.Title,
				"expires_at must be rfc3339")
		}
		expires = t
	} else if r.TimeoutSecs > 0 {
		expires = now.Add(time.Duration(r.TimeoutSecs) * time.Second)
	}
	if !expires.After(now) {
		return proposalError(kind, r.Title,
			"proposal already expired")
	}
	if kind == "" {
		kind = "grant"
	}
	label := proposalLabel(kind, r.Title)
	// same-id repeat: dedupe inside the window, escalate
	// at/after it. fields refresh either way (expiry may
	// have moved); requested_at + surface_seq only move
	// on escalation, so wpf stays silent while deduped.
	for _, p := range rt.st.pendingDialogues {
		if p.Kind != "proposal" || p.ID != r.ID {
			continue
		}
		surfaced := p.surfacedAt
		if surfaced.IsZero() {
			surfaced, _ = time.Parse(
				"2006-01-02T15:04:05.000Z", p.RequestedAt)
		}
		p.AskCount++
		p.LastAskedAt = now.UTC().Format(
			"2006-01-02T15:04:05.000Z")
		p.DedupeKey = proposalIdentity(r, kind)
		p.Title = r.Title
		p.Consequence = consequenceLine("proposal", "",
			approvalPolicy{Kind: policyAsk}, 0)
		p.Body = withConsequence(p.Consequence,
			r.ScopeSummary)
		p.ApproveURL, p.ProposalKind = r.ApproveURL, kind
		p.Class = "local-agent." + kind
		p.ExpiresAt = expires.UTC().Format("2006-01-02T15:04:05.000Z")
		p.TimeoutSecs = int(time.Until(expires).Seconds())
		p.Policy = "ask:" + fmt.Sprint(p.TimeoutSecs)
		p.expires = expires
		if now.Sub(surfaced) < proposalDedupeWindow {
			rt.audit("asked-again", p.ID, p.Origin, p.Kind,
				"__local_proposal", p.Title,
				mergeExtra(map[string]any{
					"presentation": "toast",
					"proposal_kind": kind,
					"deduped": true},
					identityAuditExtra(p)))
			writeStatus(rt.cfg, rt.st)
			return map[string]any{"ok": true, "pending": true,
				"id": p.ID, "kind": "proposal",
				"presentation": "toast", "deduped": true,
				"surface_seq": p.SurfaceSeq, "label": label,
				"dedupe_key": p.DedupeKey,
				"ask_count":  p.AskCount}
		}
		p.SurfaceSeq++
		p.surfacedAt = now
		rt.audit("requested", p.ID, p.Origin, p.Kind, "__local_proposal", p.Title, mergeExtra(map[string]any{"presentation": "toast", "proposal_kind": kind, "escalated": true, "surface_seq": p.SurfaceSeq}, identityAuditExtra(p)))
		Log(rt.cfg, fmt.Sprintf("local-agent proposal re-surfaced (%s) -- sign on phone or deck (%s)", label, p.ID))
		writeStatus(rt.cfg, rt.st)
		return map[string]any{"ok": true, "pending": true,
			"id": p.ID, "kind": "proposal",
			"presentation": "toast", "escalated": true,
			"surface_seq": p.SurfaceSeq, "label": label,
			"dedupe_key": p.DedupeKey,
			"ask_count":  p.AskCount}
	}
	// one pending local-agent proposal: replace same id, clear others (agent invariant)
	kept := rt.st.pendingDialogues[:0]
	for _, p := range rt.st.pendingDialogues {
		if p.Kind != "proposal" {
			kept = append(kept, p)
		}
	}
	rt.st.pendingDialogues = kept
	consequence := consequenceLine("proposal", "",
		approvalPolicy{Kind: policyAsk}, 0)
	p := &pendingDialogue{
		ID: r.ID, Kind: "proposal", Title: r.Title,
		Body:         withConsequence(consequence, r.ScopeSummary),
		Consequence:  consequence,
		DedupeKey:    proposalIdentity(r, kind),
		AskCount:     1,
		LastAskedAt:  now.UTC().Format("2006-01-02T15:04:05.000Z"),
		Origin:       "local-agent", RequestedAt: isoNow(),
		ExpiresAt:    expires.UTC().Format("2006-01-02T15:04:05.000Z"),
		TimeoutSecs:  int(time.Until(expires).Seconds()),
		Class:        "local-agent." + kind,
		Policy:       "ask:" + fmt.Sprint(int(time.Until(expires).Seconds())),
		Presentation: "toast", ApproveURL: r.ApproveURL,
		ProposalKind: kind, SurfaceSeq: 1,
		expires: expires, policyKind: policyAsk,
		surfacedAt: now}
	rt.st.pendingDialogues = append(rt.st.pendingDialogues, p)
	rt.audit("requested", p.ID, p.Origin, p.Kind, "__local_proposal", p.Title, mergeExtra(map[string]any{"presentation": "toast", "proposal_kind": kind}, identityAuditExtra(p)))
	Log(rt.cfg, fmt.Sprintf("local-agent proposal pending: %s (%s) -- sign on phone", p.Title, p.ID))
	writeStatus(rt.cfg, rt.st)
	return map[string]any{"ok": true, "pending": true, "id": p.ID, "kind": "proposal", "presentation": "toast", "surface_seq": p.SurfaceSeq, "label": label, "dedupe_key": p.DedupeKey, "ask_count": 1}
}
