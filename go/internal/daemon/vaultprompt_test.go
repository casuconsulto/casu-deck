package daemon

import (
	"strings"
	"testing"
	"time"
)

// live relay fan-out shape (casu-mcp relay.py):
// __vault_fill_prompt {id,title,purpose,expires_at,
// node_id}, clear {id,resolution}. deck parks a
// metadata-only notice in status vault_prompts, never a
// pending dialogue the approvals queue could answer.
func TestVaultFillPromptFanoutClear(t *testing.T) {
	h := newDialogueHarness(t)
	resp := h.mcp("__vault_fill_prompt", "p1",
		`{"id":"p1","title":"porkbun","purpose":"dns writes",`+
			`"expires_at":"2999-01-01T00:00:00Z","node_id":"lenovo"}`)
	if resp["ok"] != true || resp["pending"] != true ||
		resp["label"] != "vault fill prompt: porkbun" {
		t.Fatalf("resp=%v", resp)
	}
	if len(h.rt.st.pendingDialogues) != 0 {
		t.Fatal("vault notice must not park as a dialogue")
	}
	snap := vaultPromptsSnapshot(h.rt.st)
	if len(snap) != 1 || snap[0]["title"] != "porkbun" ||
		snap[0]["source"] != "fanout" {
		t.Fatalf("snapshot=%v", snap)
	}
	lines, _ := snap[0]["dialog_lines"].([]string)
	joined := strings.Join(lines, "\n")
	for _, want := range []string{
		"purpose: dns writes", "prompt age: just now",
		"deck only notifies",
	} {
		if !strings.Contains(joined, want) {
			t.Fatalf("dialog missing %q:\n%s", want, joined)
		}
	}
	// repeat dedupes; dismiss hides but keeps it open;
	// open un-dismisses; clear closes + burns the id.
	resp = h.mcp("__vault_fill_prompt", "p1",
		`{"id":"p1","title":"porkbun","purpose":"dns writes",`+
			`"expires_at":"2999-01-01T00:00:00Z","node_id":"lenovo"}`)
	if resp["deduped"] != true {
		t.Fatalf("repeat resp=%v", resp)
	}
	_, r := h.rt.apply(Cmd{Cmd: "vault-prompt-dismiss",
		Args: []byte(`{"id":"p1"}`)})
	if r["ok"] != true ||
		vaultPromptsSnapshot(h.rt.st)[0]["dismissed"] != true {
		t.Fatalf("dismiss %v", r)
	}
	_, r = h.rt.apply(Cmd{Cmd: "vault-prompt-open",
		Args: []byte(`{"id":"p1"}`)})
	if r["ok"] != true ||
		vaultPromptsSnapshot(h.rt.st)[0]["dismissed"] != false {
		t.Fatalf("open %v", r)
	}
	resp = h.mcp("__vault_fill_prompt_clear", "p1",
		`{"id":"p1","resolution":"filled"}`)
	if resp["cleared"] != true ||
		len(vaultPromptsSnapshot(h.rt.st)) != 0 {
		t.Fatalf("clear %v", resp)
	}
	resp = h.mcp("__vault_fill_prompt", "p1",
		`{"id":"p1","title":"porkbun","purpose":"dns writes"}`)
	if resp["ok"] != false {
		t.Fatalf("filled prompt re-surfaced: %v", resp)
	}
}

func TestVaultFillPromptRefusals(t *testing.T) {
	h := newDialogueHarness(t)
	// local direct refused: fan-out only
	_, r := h.rt.apply(Cmd{Cmd: "__vault_fill_prompt",
		Origin: "local",
		Args:   []byte(`{"id":"p1","title":"x"}`)})
	if r["ok"] != false {
		t.Fatalf("local-direct accepted: %v", r)
	}
	// token-bearing fan-out refused by name, nothing parked
	resp := h.mcp("__vault_fill_prompt", "p1",
		`{"id":"p1","title":"x","fill_token":"nope"}`)
	if resp["ok"] != false ||
		!strings.Contains(resp["error"].(string), "fill_token") ||
		len(vaultPromptsSnapshot(h.rt.st)) != 0 {
		t.Fatalf("token fan-out: %v", resp)
	}
	// mcp cannot dismiss/open/check-in its own prompt
	for _, cmd := range []string{
		"vault-prompt-dismiss", "vault-prompt-open",
		"vault-checkin-item",
	} {
		if resp := h.mcp(cmd, "x", `{"id":"p1"}`); resp["ok"] != false {
			t.Fatalf("mcp %s accepted: %v", cmd, resp)
		}
	}
	// check-in door fail-closed while identity unpinned,
	// and status names the degradation
	_, r = h.rt.apply(Cmd{Cmd: "vault-checkin-item",
		Args: []byte(`{"item":{"type":"vault-prompt"},` +
			`"signature_b64":"AA==",` +
			`"alg":"ecdsa-p256-sha256-der"}`)})
	if r["ok"] != false ||
		!strings.Contains(r["error"].(string), "not pinned") {
		t.Fatalf("unpinned check-in: %v", r)
	}
	st := vaultNotifyStatus(h.cfg, h.rt.st)
	if st["identity_pinned"] != false ||
		!strings.Contains(st["degraded"].(string),
			"identity_pubkey_spki_b64") {
		t.Fatalf("degraded readout: %v", st)
	}
}

func TestVaultPromptRequestExpiryCloses(t *testing.T) {
	h := newDialogueHarness(t)
	h.mcp("__vault_fill_prompt", "p1",
		`{"id":"p1","title":"x","purpose":"y",`+
			`"expires_at":"`+
			time.Now().Add(time.Second).UTC().
				Format(time.RFC3339)+`"}`)
	h.rt.expireVaultPrompts(time.Now().Add(2 * time.Second))
	if len(vaultPromptsSnapshot(h.rt.st)) != 0 {
		t.Fatal("expired request notice still parked")
	}
	if !hasEvent(h.auditEvents(), "timeout") {
		t.Fatalf("audit events %v", h.auditEvents())
	}
}
