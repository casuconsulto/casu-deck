package daemon

// approval card identity (docs/mcp-dialogues.md; spec
// approval-card-identity, slice 1 dedupe + consequence
// line): every parked card carries a dedupe key -- hash
// of (requester lane, action kind, canonical action
// bytes, scope) -- and an ask-count. a repeat request
// with the same key while the card is pending attaches
// to that card as another waiter instead of stacking a
// second card asking the same question; one resolution
// answers every waiter. widened scope (different action
// bytes, different policy) hashes differently and is a
// new question with its own card, never covered by the
// pending one. the ledger (audit jsonl -> history)
// records key + ask-count per card.
//
// consequence: each card body opens with a plain-words
// line naming what yes does, what no does, and what
// expiry/silence does, generated from the card kind and
// policy here -- never free text from the requester.
// the raw description/args stay below it.

import (
	"bytes"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"sort"
	"strings"
	"time"
)

// canonicalActionBytes normalizes request args for
// identity: json re-marshaled with sorted keys and
// numbers preserved, narration/presentation keys
// (reason, presentation) stripped -- they describe the
// ask, they are not the action, so re-asking with a
// different reason is still the same question. the
// modules scope (per-module pull, oz dec 28 2026) is
// action, not narration: it stays, sorted + deduped
// so the same module set in any order is the same
// question and a different scope is a different card.
// invalid or empty args canonicalize to their raw form
// so two identical malformed asks still match.
func canonicalActionBytes(raw json.RawMessage) []byte {
	if len(raw) == 0 {
		return []byte("{}")
	}
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.UseNumber()
	var v any
	if dec.Decode(&v) != nil {
		return raw
	}
	if m, ok := v.(map[string]any); ok {
		delete(m, "reason")
		delete(m, "presentation")
		if arr, ok := m["modules"].([]any); ok {
			ids := []string{}
			allStrings := true
			for _, item := range arr {
				id, ok := item.(string)
				if !ok {
					allStrings = false
					break
				}
				ids = append(ids, id)
			}
			if allStrings {
				sort.Strings(ids)
				deduped := ids[:0]
				for _, id := range ids {
					if len(deduped) == 0 ||
						deduped[len(deduped)-1] != id {
						deduped = append(deduped, id)
					}
				}
				m["modules"] = deduped
			}
		}
	}
	out, err := json.Marshal(v)
	if err != nil {
		return raw
	}
	return out
}

// dedupeKeyFor hashes the identity tuple. scope is the
// consent scope as shown on the card (policy wire form
// for approvals, timeout for dialogues, once for
// proposals): a wider scope is a different key.
func dedupeKeyFor(lane, kind string, canonical []byte,
	scope string) string {
	h := sha256.New()
	for _, part := range []string{lane, kind, scope} {
		h.Write([]byte(part))
		h.Write([]byte{0})
	}
	h.Write(canonical)
	return hex.EncodeToString(h.Sum(nil))[:32]
}

// approvalIdentity: identity for a gated command card.
func approvalIdentity(c Cmd, pol approvalPolicy) string {
	return dedupeKeyFor(c.Origin, "approval:"+c.Cmd,
		canonicalActionBytes(c.Args),
		"once:"+pol.Class+":"+pol.String())
}

// dialogueIdentity: identity for an arbitrary dialogue.
// the form itself (title/body/fields) is the action;
// timeout is the scope because it sets what silence
// does and when.
func dialogueIdentity(c Cmd, req dialogueRequest,
	timeout int) string {
	canonical, _ := json.Marshal(struct {
		Title  string          `json:"title"`
		Body   string          `json:"body"`
		Fields []dialogueField `json:"fields"`
	}{req.Title, req.Body, req.Fields})
	return dedupeKeyFor(c.Origin, "dialogue", canonical,
		fmt.Sprintf("once:ask:%d", timeout))
}

// proposalIdentity: identity for a local-agent proposal.
// the proposal id is part of the canonical bytes -- a
// different proposal is a different question even with
// the same scope summary.
func proposalIdentity(r localProposalRequest,
	kind string) string {
	canonical, _ := json.Marshal(struct {
		ID           string `json:"id"`
		ScopeSummary string `json:"scope_summary"`
		ApproveURL   string `json:"approve_url"`
	}{r.ID, r.ScopeSummary, r.ApproveURL})
	return dedupeKeyFor("local-agent", "proposal:"+kind,
		canonical, "once:ask")
}

// findPendingByKey returns the pending card with this
// dedupe key, or nil. bus cards coalesce too: the bus
// already holds the one card every surface sees, a
// repeat ask must not park a second one beside it.
func (rt *runtime) findPendingByKey(key string) *pendingDialogue {
	if key == "" {
		return nil
	}
	for _, p := range rt.st.pendingDialogues {
		if p.DedupeKey == key {
			return p
		}
	}
	return nil
}

// attachAsk coalesces a repeat request onto the pending
// card: ask-count and last-asked move, the request id
// joins the waiters the one resolution will answer, and
// the ledger records the re-ask against the card. the
// card itself -- expiry, policy, presentation -- does
// not move: re-asking never extends a veto window or
// re-toasts.
func (rt *runtime) attachAsk(p *pendingDialogue,
	waiterID string) {
	now := time.Now()
	p.AskCount++
	p.LastAskedAt = now.UTC().Format(
		"2006-01-02T15:04:05.000Z")
	if waiterID != "" && waiterID != p.ID {
		seen := false
		for _, w := range p.waiters {
			if w == waiterID {
				seen = true
			}
		}
		if !seen {
			p.waiters = append(p.waiters, waiterID)
		}
	}
	rt.audit("asked-again", p.ID, p.Origin, p.Kind, p.Cmd,
		p.Title, map[string]any{
			"dedupe_key": p.DedupeKey,
			"ask_count":  p.AskCount,
			"waiter_id":  waiterID,
		})
	Log(rt.cfg, fmt.Sprintf(
		"approval asked again, coalesced: %s (%s) ask #%d",
		p.Title, p.ID, p.AskCount))
	writeStatus(rt.cfg, rt.st)
}

// identityAuditExtra is the identity pair every
// requested/resolution audit line for a card carries,
// so the ledger can answer "how many times did we ask
// this" without reconstructing it.
func identityAuditExtra(p *pendingDialogue) map[string]any {
	if p == nil || p.DedupeKey == "" {
		return nil
	}
	return map[string]any{
		"dedupe_key": p.DedupeKey,
		"ask_count":  p.AskCount,
	}
}

func mergeExtra(dst, src map[string]any) map[string]any {
	if dst == nil {
		dst = map[string]any{}
	}
	for k, v := range src {
		dst[k] = v
	}
	return dst
}

// postResultWaiters posts one resolution to the card's
// own request id and to every coalesced waiter, each
// under its own id: one answer, every asker answered.
func (rt *runtime) postResultWaiters(p *pendingDialogue,
	result map[string]any) {
	rt.postResult(p.ID, p.Origin, result)
	for _, w := range p.waiters {
		r := make(map[string]any, len(result))
		for k, v := range result {
			r[k] = v
		}
		r["id"] = w
		rt.postResult(w, p.Origin, r)
	}
}

// attachHubWaiters carries a coalesced card's waiters
// onto the queued hub action, so hub-action-done (or
// unclaimed expiry) answers every asker, not just the
// first. identity rides along for the ledger.
func (rt *runtime) attachHubWaiters(actionID string,
	p *pendingDialogue) {
	for _, h := range rt.st.hubActions {
		if h.ID == actionID {
			h.waiters = append(h.waiters, p.waiters...)
			h.dedupeKey = p.DedupeKey
			h.askCount = p.AskCount
			return
		}
	}
}

// postHubResultWaiters is postResultWaiters for a hub
// action: primary id + every coalesced waiter.
func (rt *runtime) postHubResultWaiters(h *hubAction,
	result map[string]any) {
	rt.postResult(h.ID, h.Origin, result)
	for _, w := range h.waiters {
		r := make(map[string]any, len(result))
		for k, v := range result {
			r[k] = v
		}
		r["id"] = w
		rt.postResult(w, h.Origin, r)
	}
}

func hubIdentityExtra(h *hubAction) map[string]any {
	if h == nil || h.dedupeKey == "" {
		return nil
	}
	return map[string]any{"dedupe_key": h.dedupeKey,
		"ask_count": h.askCount}
}

// consequenceLine states, in plain words, what yes, no,
// and silence/expiry do for this card. generated from
// kind + policy only. scope shown = scope consented:
// every estate card here is a one-time consent, and the
// line says so.
func consequenceLine(kind, cmd string,
	pol approvalPolicy, timeoutSecs int) string {
	switch kind {
	case "dialogue":
		return fmt.Sprintf(
			"yes: your answers go back to the agent; "+
				"nothing runs. no: the agent is told no. "+
				"silence: this expires in %ds and the "+
				"agent is told it timed out. one-time "+
				"question, no standing grant.", timeoutSecs)
	case "proposal":
		return "signing approves this proposal exactly " +
			"as scoped below, once. ignoring it lets it " +
			"expire unapproved. this card only notifies; " +
			"signing happens on the approve page."
	}
	// approval
	action := "the held command runs once"
	if isHubCmd(cmd) {
		action = "the shell carries it out once"
	}
	if pol.Kind == policyVeto {
		return fmt.Sprintf(
			"yes: %s. no: it is dropped. silence: "+
				"it runs anyway when the %ds veto "+
				"window lapses. one-time consent, "+
				"no standing grant.", action, timeoutSecs)
	}
	return fmt.Sprintf(
		"yes: %s. no: it is dropped. silence: "+
			"nothing runs; this expires in %ds as a "+
			"no. one-time consent, no standing grant.",
		action, timeoutSecs)
}

// withConsequence opens a card body with its consequence
// line; the description and raw args follow below it,
// never instead of it. an "asked again" note rides the
// body too so every surface (deck, phone, bus) shows
// the count without new rendering.
func withConsequence(consequence, body string) string {
	if strings.TrimSpace(body) == "" {
		return consequence
	}
	return consequence + "\n\n" + body
}
