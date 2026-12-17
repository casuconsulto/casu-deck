package daemon

// phone approvals, daemon side (docs/phone-approvals.md, oz
// dec 16 2026): every parked card -- approval ask/veto and
// dialogue -- also posts to the casu-mcp deck-cards relay
// ([approval] phone_relay_url) so the approve pwa can show
// it and ring the phone; a phone answer returns over the
// command channel as __phone_answer (origin mcp only,
// casu-mcp server-side; no mcp tool exposes it) and resolves
// through the exact answerDialogue core desktop uses, via
// "phone". first answer wins by main-loop atomicity: apply
// runs on the single loop, so a second answer -- either
// surface -- finds no pending card. neither phone verb
// posts a result of its own; the card's result posts as
// today with answered_via "phone".
//
// the relay is a mailbox, never an authority: live/resolved
// posts are fire-and-forget (async via guard, bounded retry
// like postResult, failure logs only -- the desktop card is
// unaffected), and a phone answer is accepted only for a
// still-pending, unexpired card whose card_hash matches the
// hash pinned when the card was rendered. the hash is
// pinned at park time, not recomputed at answer time,
// because pause/resume legitimately moves expires_at (part
// of the hashed content): recomputing then would refuse
// every phone answer that followed an interaction-pause,
// including the phone's own other-text focus. pinned, the
// hash binds the answer to the exact card the phone was
// shown, which is the spec's intent.

import (
	"bytes"
	"crypto/sha256"
	"crypto/subtle"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"strings"
	"time"

	"laplaya/internal/config"
)

// canonicalJSON: compact, sorted-key (map marshal), no html
// escaping -- the byte form card_hash is taken over, kept
// identical to a plain sorted-key compact json in any
// language so the hash means the same thing everywhere.
func canonicalJSON(v any) []byte {
	var buf bytes.Buffer
	enc := json.NewEncoder(&buf)
	enc.SetEscapeHTML(false)
	_ = enc.Encode(v)
	return bytes.TrimRight(buf.Bytes(), "\n")
}

// cardHash is sha256 hex over the compact sorted-key json
// of {id, kind, title, body, fields, policy, expires_at}
// exactly as rendered (fields as pendingDialogue.Fields
// json; policy "" for dialogue). the relay stores it
// opaque; the phone echoes it; the daemon compares it
// against the value pinned at park time.
func cardHash(p *pendingDialogue) string {
	// fields round-trip through any so their keys sort too:
	// sorted-key means recursively, matching a plain
	// sort_keys compact dump in any language, not go
	// struct field order.
	var fields any
	_ = json.Unmarshal(canonicalJSON(p.Fields), &fields)
	payload := map[string]any{
		"id":         p.ID,
		"kind":       p.Kind,
		"title":      p.Title,
		"body":       p.Body,
		"fields":     fields,
		"policy":     p.Policy,
		"expires_at": p.ExpiresAt,
	}
	sum := sha256.Sum256(canonicalJSON(payload))
	return hex.EncodeToString(sum[:])
}

// parkPhoneCard pins the card hash and, when phone_push is
// on, posts the card live to the relay (which marks it
// live and sends the push doorbell; first live post rings,
// re-posts do not). called by holdApproval/requestDialogue
// right after the card parks.
func (rt *runtime) parkPhoneCard(p *pendingDialogue) {
	p.phoneHash = cardHash(p)
	rt.holderPark(p) // holder mirror at pin time (holder.go)
	rt.postPhone("/cards/"+url.PathEscape(p.ID)+"/live",
		map[string]any{
			"kind":           p.Kind,
			"title":          p.Title,
			"body":           p.Body,
			"fields":         p.Fields,
			"policy":         p.Policy,
			"approval_class": p.Class,
			"expires_at":     p.ExpiresAt,
			"card_hash":      p.phoneHash,
			// the relay composes the push deep link from
			// this; daemon config stays the one source.
			"approve_url": rt.cfg.ApprovalPhoneApproveURLEffective(),
		})
}

// postPhoneResolved tells the relay the card resolved, on
// every resolution path (desktop/phone answer, veto lapse,
// timeout), so the phone list can show answered-elsewhere
// honestly. first resolved post wins relay-side.
func (rt *runtime) postPhoneResolved(id, via, decision string) {
	rt.holderSettle(id) // holder mirror follows resolution
	rt.postPhone("/cards/"+url.PathEscape(id)+"/resolved",
		map[string]any{"via": via, "decision": decision})
}

// postPhone: async off the main loop via guard, bounded
// retry like postResult, failure logs only. phone_push off
// posts nothing at all.
func (rt *runtime) postPhone(path string, body map[string]any) {
	if !rt.cfg.ApprovalPhonePushEffective() {
		return
	}
	if rt.phonePoster != nil { // test hook
		rt.phonePoster(path, body)
		return
	}
	snap := rt.snap.Load()
	if snap == nil {
		snap = rt.cfg
	}
	u := snap.ApprovalPhoneRelayURLEffective() + path
	rt.guard("phone-post", func() {
		for attempt := 0; attempt < 4; attempt++ {
			if attempt > 0 {
				time.Sleep(time.Duration(attempt*attempt) *
					2 * time.Second)
			}
			status, err := phonePostHTTP(snap, u, body)
			switch {
			case err == nil && status < 300:
				return
			case err == nil && status < 500:
				// 4xx is permanent (unknown/unregistered
				// card id, already resolved): no retry.
				Log(snap, fmt.Sprintf(
					"phone card post rejected (%s): http %d",
					path, status))
				return
			case attempt == 3 && err != nil:
				Log(snap, "phone card post failed ("+path+
					"): "+err.Error())
			case attempt == 3:
				Log(snap, fmt.Sprintf(
					"phone card post rejected (%s): http %d",
					path, status))
			}
		}
	})
}

func phonePostHTTP(cfg *config.Config, u string,
	body map[string]any) (int, error) {
	b, _ := json.Marshal(body)
	req, err := http.NewRequest("POST", u, bytes.NewReader(b))
	if err != nil {
		return 0, err
	}
	req.Header.Set("Content-Type", "application/json")
	resp, err := httpClient(apiTimeoutFor(cfg)).Do(req)
	if err != nil {
		return 0, err
	}
	defer resp.Body.Close()
	_, _ = io.Copy(io.Discard, io.LimitReader(resp.Body, 64<<10))
	return resp.StatusCode, nil
}

// applyPhoneVerb is the __phone_answer / __phone_pause
// gate. origin mcp only (casu-mcp posts them server-side
// holding the command key): remote/local are refused, so
// no other surface can answer as the phone. phone_push off
// refuses both -- no card hash was ever published, so no
// phone answer can be bound to a rendered card.
func (rt *runtime) applyPhoneVerb(c Cmd) map[string]any {
	var a map[string]any
	_ = json.Unmarshal(c.Args, &a)
	cardID, _ := a["card_id"].(string)
	if c.Origin != "mcp" {
		return rt.phoneRefuse(c, cardID, "",
			c.Cmd+" is mcp-only")
	}
	if !rt.cfg.ApprovalPhonePushEffective() {
		return rt.phoneRefuse(c, cardID, "",
			"phone approvals are off ([approval] phone_push)")
	}
	switch c.Cmd {
	case "__phone_answer":
		return rt.phoneAnswer(c)
	case "__phone_pause":
		return rt.phonePause(c)
	}
	return map[string]any{"ok": false, "error": "unknown phone verb"}
}

// phoneRefuse: audited denial, no result post (the card,
// if any, is still pending for its real resolution).
func (rt *runtime) phoneRefuse(c Cmd, cardID, kind,
	reason string) map[string]any {
	extra := map[string]any{"decision": "no", "text": reason}
	if c.Origin == "mcp" {
		extra["via"] = "phone"
	}
	rt.audit("denied", cardID, c.Origin, kind, c.Cmd,
		"phone answer refused", extra)
	Log(rt.cfg, "phone verb refused: "+c.Cmd+" ("+reason+")")
	return map[string]any{"ok": false, "error": reason}
}

type phoneAnswerArgs struct {
	CardID    string         `json:"card_id"`
	CardHash  string         `json:"card_hash"`
	Decision  string         `json:"decision"`
	OtherKind string         `json:"other_kind"`
	Text      string         `json:"text"`
	Answers   map[string]any `json:"answers"`
}

// phoneAnswer resolves a pending card from the phone,
// through the same core as a desktop answer (via forced to
// "phone", never taken from args). refused -- card left
// pending, nothing executed -- when the card is gone
// (already answered either surface, replay), expired, or
// the echoed hash does not match the rendered card.
func (rt *runtime) phoneAnswer(c Cmd) map[string]any {
	var a phoneAnswerArgs
	if err := json.Unmarshal(c.Args, &a); err != nil {
		return rt.phoneRefuse(c, "", "",
			"phone answer args are not valid json: "+err.Error())
	}
	var p *pendingDialogue
	for _, cand := range rt.st.pendingDialogues {
		if cand.ID == a.CardID {
			p = cand
			break
		}
	}
	if p == nil {
		return rt.phoneRefuse(c, a.CardID, "",
			"no such pending card: "+a.CardID)
	}
	if !p.paused && time.Now().After(p.expires) {
		// deadline passed but tick has not resolved it yet;
		// an expired card refuses answers on both sides.
		// tick still owns the timeout/lapse resolution.
		return rt.phoneRefuse(c, a.CardID, p.Kind,
			"card expired: "+a.CardID)
	}
	want := p.phoneHash
	if want == "" {
		want = cardHash(p)
	}
	if subtle.ConstantTimeCompare(
		[]byte(strings.ToLower(strings.TrimSpace(a.CardHash))),
		[]byte(want)) != 1 {
		return rt.phoneRefuse(c, a.CardID, p.Kind,
			"card_hash mismatch for "+a.CardID+
				"; answer not bound to the rendered card")
	}
	args := map[string]any{
		"id": a.CardID, "decision": a.Decision,
		"other_kind": a.OtherKind, "text": a.Text,
	}
	if a.Answers != nil {
		args["answers"] = a.Answers
	}
	return rt.answerDialogueVia(args, "phone")
}

// phonePause carries the interaction-pause from the phone
// (other-text focus/typing) through the same logic desktop
// uses: approvals only, a dialogue pause is an honest
// ok:false from pauseDialogue.
func (rt *runtime) phonePause(c Cmd) map[string]any {
	var a struct {
		CardID string `json:"card_id"`
		Paused bool   `json:"paused"`
	}
	if err := json.Unmarshal(c.Args, &a); err != nil {
		return rt.phoneRefuse(c, "", "",
			"phone pause args are not valid json: "+err.Error())
	}
	resp := rt.pauseDialogue(map[string]any{
		"id": a.CardID, "paused": a.Paused})
	if resp["ok"] != true {
		reason, _ := resp["error"].(string)
		return rt.phoneRefuse(c, a.CardID, "", reason)
	}
	return resp
}
