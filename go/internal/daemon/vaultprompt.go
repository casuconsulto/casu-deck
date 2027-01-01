package daemon

import (
	"encoding/json"
	"fmt"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/vaultnotify"
)

// vault fill prompt notification (oz dec 31 2026, spec
// vault-fill-deck-dialog): the prompt is agent-owned, the
// deck notifies only. ingress is the live casu-mcp relay
// fan-out (__vault_fill_prompt / _clear, origin mcp only,
// metadata allowlisted in vaultnotify) plus the signed
// check-in item door (vault-checkin-item, local only --
// the deck-core check-in loop is its caller once wired;
// until then the verb is the seam and fan-out carries
// delivery). notices park in status vault_prompts for
// the la.vault module; they are never pending dialogues,
// so the approvals queue can never answer one. no
// plaintext, token, key, or ciphertext enters here --
// vaultnotify refuses those keys by name.

func (st *state) vaultStore() *vaultnotify.Store {
	if st.vaultPrompts == nil {
		st.vaultPrompts = vaultnotify.NewStore()
	}
	return st.vaultPrompts
}

func (rt *runtime) vaultStore() *vaultnotify.Store {
	return rt.st.vaultStore()
}

func vaultLabel(title string) string {
	if title == "" {
		return "vault fill prompt"
	}
	return "vault fill prompt: " + title
}

func (rt *runtime) applyVaultFillPrompt(c Cmd) map[string]any {
	if c.Cmd == "__vault_fill_prompt_clear" {
		id, resolution, err := vaultnotify.ParseClear(c.Args)
		if err != nil {
			return map[string]any{"ok": false,
				"error": err.Error(),
				"label": vaultLabel("")}
		}
		cleared := rt.vaultStore().Clear(id, resolution)
		rt.audit("resolved", id, "local-agent",
			"vault-prompt", c.Cmd, "",
			map[string]any{"decision": resolution,
				"via": "fanout", "cleared": cleared})
		writeStatus(rt.cfg, rt.st)
		return map[string]any{"ok": true, "id": id,
			"cleared": cleared, "resolution": resolution,
			"label": vaultLabel("")}
	}
	now := time.Now()
	n, err := vaultnotify.ParseFanout(c.Args, now)
	if err != nil {
		rt.audit("refused", "", "local-agent",
			"vault-prompt", c.Cmd, "",
			map[string]any{"decision": err.Error()})
		return map[string]any{"ok": false,
			"error": err.Error(), "label": vaultLabel("")}
	}
	return rt.parkVaultNotice(n, now, c.Cmd)
}

func (rt *runtime) parkVaultNotice(n vaultnotify.Notice,
	now time.Time, via string) map[string]any {
	e, deduped, err := rt.vaultStore().Apply(n, now)
	if err != nil {
		rt.audit("refused", n.ID, "local-agent",
			"vault-prompt", via, n.Title,
			map[string]any{"decision": err.Error()})
		return map[string]any{"ok": false,
			"error": err.Error(),
			"label": vaultLabel(n.Title)}
	}
	if !deduped {
		rt.audit("requested", n.ID, "local-agent",
			"vault-prompt", via, n.Title,
			map[string]any{"presentation": "dialog",
				"source":      n.Source,
				"surface_seq": e.SurfaceSeq})
		Log(rt.cfg, fmt.Sprintf(
			"vault fill prompt pending: %s (%s) -- "+
				"input in the agent prompt, deck "+
				"notifies only", n.Title, n.ID))
	}
	writeStatus(rt.cfg, rt.st)
	return map[string]any{"ok": true, "pending": true,
		"id": n.ID, "kind": "vault-prompt",
		"deduped": deduped, "surface_seq": e.SurfaceSeq,
		"label": vaultLabel(n.Title)}
}

// applyVaultCheckinItem is the signed check-in door:
// local only (the deck-core loop), verified against the
// pinned vault identity, fail closed. device-grant and
// revoke items are the auth core's; named, not swallowed.
func (rt *runtime) applyVaultCheckinItem(c Cmd) map[string]any {
	item, err := vaultnotify.VerifyCheckinItem(
		c.Args, rt.cfg.VaultIdentityPubkeyB64)
	if err != nil {
		rt.audit("refused", "", "checkin",
			"vault-prompt", c.Cmd, "",
			map[string]any{"decision": err.Error()})
		return map[string]any{"ok": false,
			"error": err.Error(), "label": vaultLabel("")}
	}
	switch item.Type {
	case "vault-prompt":
		return rt.parkVaultNotice(*item.Notice,
			time.Now(), c.Cmd)
	case "cancel":
		cleared := rt.vaultStore().Clear(
			item.ClearID, item.Resolution)
		rt.audit("resolved", item.ClearID, "checkin",
			"vault-prompt", c.Cmd, "",
			map[string]any{"decision": item.Resolution,
				"via": "checkin", "cleared": cleared})
		writeStatus(rt.cfg, rt.st)
		return map[string]any{"ok": true,
			"id": item.ClearID, "cleared": cleared,
			"resolution": item.Resolution,
			"label":      vaultLabel("")}
	default: // device-grant | revoke: auth core owns them
		return map[string]any{"ok": false,
			"error": "check-in item " + item.Type +
				" belongs to the auth core, not " +
				"la.vault",
			"label": vaultLabel("")}
	}
}

// applyVaultPromptVerb: local dialog acts. dismiss hides
// (request stays open); open un-dismisses and audits the
// intent -- focusing the helper window itself is the
// la.vault module's win32 act, the daemon holds no ui.
func (rt *runtime) applyVaultPromptVerb(c Cmd) map[string]any {
	var args struct {
		ID string `json:"id"`
	}
	_ = json.Unmarshal(c.Args, &args)
	if args.ID == "" {
		return map[string]any{"ok": false,
			"error": "id required", "label": vaultLabel("")}
	}
	switch c.Cmd {
	case "vault-prompt-dismiss":
		ok := rt.vaultStore().Dismiss(args.ID)
		if ok {
			rt.audit("dismissed", args.ID, "local",
				"vault-prompt", c.Cmd, "",
				map[string]any{"via": "deck-dialog"})
			writeStatus(rt.cfg, rt.st)
		}
		return map[string]any{"ok": ok, "id": args.ID,
			"dismissed": ok, "label": vaultLabel("")}
	case "vault-prompt-open":
		e, ok := rt.vaultStore().Open(args.ID)
		if !ok {
			return map[string]any{"ok": false,
				"error": "no such vault prompt: " +
					args.ID + " (filled, cancelled, " +
					"or never delivered)",
				"label": vaultLabel("")}
		}
		rt.audit("opened", args.ID, "local",
			"vault-prompt", c.Cmd, e.Notice.Title,
			map[string]any{"via": "deck-dialog"})
		writeStatus(rt.cfg, rt.st)
		return map[string]any{"ok": true, "id": args.ID,
			"label": vaultLabel(e.Notice.Title)}
	}
	return map[string]any{"ok": false,
		"error": "unknown vault verb " + c.Cmd,
		"label": vaultLabel("")}
}

// expireVaultPrompts closes notices whose underlying
// request expiry passed; no-expiry notices stay until
// clear. called from tick beside expireDialogues.
func (rt *runtime) expireVaultPrompts(now time.Time) {
	expired := rt.vaultStore().Expire(now)
	for _, e := range expired {
		rt.audit("timeout", e.Notice.ID, "local-agent",
			"vault-prompt", "__vault_fill_prompt",
			e.Notice.Title,
			map[string]any{"decision": "expired",
				"via": "request-expiry"})
		Log(rt.cfg, fmt.Sprintf(
			"vault fill prompt expired: %s (%s) -- cleared",
			e.Notice.Title, e.Notice.ID))
	}
	if len(expired) > 0 {
		writeStatus(rt.cfg, rt.st)
	}
}

// vaultPromptsSnapshot: status vault_prompts, oldest
// first, metadata only. dialog_lines are computed at
// write time; the module recomputes age live from
// issued_at (core VaultPrompt.AgeText mirrors go).
func vaultPromptsSnapshot(st *state) []map[string]any {
	out := []map[string]any{}
	now := time.Now()
	for _, e := range st.vaultStore().List() {
		n := e.Notice
		m := map[string]any{
			"id": n.ID, "title": n.Title,
			"purpose": n.Purpose, "source": n.Source,
			"dismissed":   e.Dismissed,
			"surface_seq": e.SurfaceSeq,
			"issued_at": n.IssuedAt.UTC().Format(
				"2006-01-02T15:04:05.000Z"),
			"consequence":  vaultnotify.Consequence(n),
			"dialog_lines": vaultnotify.DialogLines(e, now),
			"age":          vaultnotify.AgeText(n.IssuedAt, now),
		}
		if n.Recipient != "" {
			m["recipient"] = n.Recipient
		}
		if n.NodeID != "" {
			m["node_id"] = n.NodeID
		}
		if len(n.Scope) > 0 {
			m["scope"] = n.Scope
		}
		if len(n.FieldKinds) > 0 {
			m["field_kinds"] = n.FieldKinds
		}
		if !n.ExpiresAt.IsZero() {
			m["expires_at"] = n.ExpiresAt.UTC().Format(
				"2006-01-02T15:04:05.000Z")
		}
		out = append(out, m)
	}
	return out
}

// vaultNotifyStatus: the degraded-by-name readout. an
// unpinned identity closes the signed door only; fan-out
// notification keeps working and the shell never dies
// for auth state.
func vaultNotifyStatus(cfg *config.Config, st *state) map[string]any {
	pinned := cfg.VaultIdentityPubkeyB64 != ""
	degraded := ""
	if !pinned {
		degraded = "vault identity not pinned " +
			"([vault] identity_pubkey_spki_b64): " +
			"signed check-in prompts refused; " +
			"fan-out notification only"
	}
	return map[string]any{
		"identity_pinned": pinned,
		"degraded":        degraded,
		"pending":         len(st.vaultStore().List()),
	}
}
