// Package vaultnotify: deck side of vault fill prompts
// (spec vault-fill-deck-dialog, oz dec 31 2026). the prompt
// is agent-owned; the deck notifies only. this package is
// the metadata-only model + ingress verification + the
// notification state machine. no plaintext input, no
// ciphertext, no fill token, no recipient key ever enters
// the deck: any payload carrying those keys is refused by
// name at parse, before anything is shown.
//
// two ingress doors, one notice model:
//
//   - fan-out door (live): casu-mcp relay publishes
//     __vault_fill_prompt {id,title,purpose,expires_at,
//     node_id} and __vault_fill_prompt_clear
//     {id,resolution} on the deck command channel, origin
//     mcp only (the __local_proposal precedent). unsigned:
//     the channel is the trust, and the agent prompt does
//     the vault-signature verification before any input
//     exists. fan-out metadata is therefore display-only
//     and deliberately thin -- recipient/scope/field kinds
//     are NOT accepted unsigned.
//   - check-in door (unified-auth slice 3): discriminated
//     items device-grant | vault-prompt | revoke | cancel,
//     signed and (by the auth core, before this package
//     sees them) encrypted to the device key. a
//     vault-prompt/cancel item is verified here against
//     the pinned vault identity key (ecdsa p-256 sha-256
//     der over canonical json, the vault manifest
//     discipline), fail closed: unpinned, bad signature,
//     unknown alg/type, or a metadata-only violation all
//     refuse and nothing is shown. device-grant/revoke
//     items belong to the auth core; this package names
//     the discriminator and hands them back uninterpreted.
//
// no expiry on the deck's own timer: a notice leaves only
// on clear (filled/cancelled/expired/refused from the
// requesting side) or when the underlying request's own
// expires_at passes. dismiss hides, never cancels. the
// single-use nonce (check-in) and the prompt id (both
// doors) burn at terminal state: a filled or cancelled
// prompt never collects a second notification.
package vaultnotify

import (
	"bytes"
	"crypto/ecdsa"
	"crypto/sha256"
	"crypto/x509"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"sort"
	"strings"
	"time"
)

// Notice is the metadata the deck may hold and show.
// there is deliberately no field for a value, token, key,
// or ciphertext; adding one is a spec change, not a patch.
type Notice struct {
	ID         string         `json:"id"`
	Title      string         `json:"title"`
	Purpose    string         `json:"purpose"`
	Recipient  string         `json:"recipient,omitempty"`
	NodeID     string         `json:"node_id,omitempty"`
	Scope      map[string]any `json:"scope,omitempty"`
	FieldKinds []string       `json:"field_kinds,omitempty"`
	IssuedAt   time.Time      `json:"issued_at"`
	ExpiresAt  time.Time      `json:"expires_at,omitempty"`
	Nonce      string         `json:"nonce,omitempty"`
	Source     string         `json:"source"` // fanout | checkin
}

// forbiddenKeys never ride a deck payload, on either door.
var forbiddenKeys = map[string]bool{
	"fill_token": true, "token": true, "value": true,
	"values": true, "fields": true, "ciphertext": true,
	"recipient_pubkey": true, "recipient_pubkey_spki_b64": true,
	"manifest": true, "manifest_envelope": true,
	"private_key": true, "secret": true, "password": true,
}

var fieldKinds = map[string]string{
	"password": "password", "api-key": "api-key",
	"api_key": "api-key", "totp-seed": "totp-seed",
	"totp_seed": "totp-seed",
}

var resolutions = map[string]bool{
	"filled": true, "cancelled": true,
	"expired": true, "refused": true,
}

func strictObject(raw []byte, allowed map[string]bool,
	what string) (map[string]json.RawMessage, error) {
	var obj map[string]json.RawMessage
	dec := json.NewDecoder(bytes.NewReader(raw))
	if err := dec.Decode(&obj); err != nil {
		return nil, fmt.Errorf("%s: bad json", what)
	}
	if obj == nil {
		return nil, fmt.Errorf("%s: object required", what)
	}
	for k := range obj {
		if forbiddenKeys[k] {
			return nil, fmt.Errorf(
				"%s: %s must never reach the deck "+
					"(metadata only)", what, k)
		}
		if !allowed[k] {
			return nil, fmt.Errorf(
				"%s: unknown key %q refused", what, k)
		}
	}
	return obj, nil
}

func strField(obj map[string]json.RawMessage, key string,
	max int) (string, error) {
	raw, ok := obj[key]
	if !ok {
		return "", nil
	}
	var s string
	if err := json.Unmarshal(raw, &s); err != nil {
		return "", fmt.Errorf("%s must be a string", key)
	}
	if len(s) > max {
		return "", fmt.Errorf("%s too long (max %d)", key, max)
	}
	return strings.TrimSpace(s), nil
}

func timeField(obj map[string]json.RawMessage,
	key string) (time.Time, error) {
	s, err := strField(obj, key, 64)
	if err != nil || s == "" {
		return time.Time{}, err
	}
	t, err := time.Parse(time.RFC3339, s)
	if err != nil {
		return time.Time{}, fmt.Errorf(
			"%s must be rfc3339", key)
	}
	return t.UTC(), nil
}

// ParseFanout parses the live relay fan-out args:
// {id,title,purpose,expires_at,node_id}. anything richer
// is refused -- unsigned recipient/scope/kinds would be
// spoofable display metadata; those arrive signed on the
// check-in door or not at all.
func ParseFanout(raw []byte, now time.Time) (Notice, error) {
	obj, err := strictObject(raw, map[string]bool{
		"id": true, "title": true, "purpose": true,
		"expires_at": true, "node_id": true,
	}, "vault fill prompt fan-out")
	if err != nil {
		return Notice{}, err
	}
	n := Notice{Source: "fanout", IssuedAt: now.UTC()}
	if n.ID, err = strField(obj, "id", 128); err != nil {
		return Notice{}, err
	}
	if n.Title, err = strField(obj, "title", 512); err != nil {
		return Notice{}, err
	}
	if n.Purpose, err = strField(obj, "purpose", 2000); err != nil {
		return Notice{}, err
	}
	if n.NodeID, err = strField(obj, "node_id", 128); err != nil {
		return Notice{}, err
	}
	if n.ExpiresAt, err = timeField(obj, "expires_at"); err != nil {
		return Notice{}, err
	}
	if n.ID == "" || n.Title == "" {
		return Notice{}, fmt.Errorf(
			"vault fill prompt fan-out: id/title required")
	}
	return n, nil
}

// ParseClear parses __vault_fill_prompt_clear
// {id,resolution}; resolution is the terminal outcome
// the requesting side reached.
func ParseClear(raw []byte) (id, resolution string, err error) {
	obj, err := strictObject(raw, map[string]bool{
		"id": true, "resolution": true,
	}, "vault fill prompt clear")
	if err != nil {
		return "", "", err
	}
	if id, err = strField(obj, "id", 128); err != nil {
		return "", "", err
	}
	if resolution, err = strField(obj, "resolution", 32); err != nil {
		return "", "", err
	}
	if id == "" {
		return "", "", fmt.Errorf(
			"vault fill prompt clear: id required")
	}
	if !resolutions[resolution] {
		return "", "", fmt.Errorf(
			"vault fill prompt clear: unknown "+
				"resolution %q refused", resolution)
	}
	return id, resolution, nil
}

// Item is one verified check-in item. exactly one of
// Notice / ClearID is set for vault types; device-grant
// and revoke come back as bare discriminators for the
// auth core that owns them.
type Item struct {
	Type       string
	Notice     *Notice
	ClearID    string
	Resolution string
	Nonce      string
}

const SigAlg = "ecdsa-p256-sha256-der"

// canonicalJSON: recursive sorted keys, compact
// separators, numbers preserved -- the vault manifest
// signing discipline, so one canonical form serves both.
func canonicalJSON(raw json.RawMessage) ([]byte, error) {
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.UseNumber()
	var v any
	if err := dec.Decode(&v); err != nil {
		return nil, err
	}
	return json.Marshal(v) // map keys sort in encoding/json
}

// VerifyCheckinItem verifies a signed check-in envelope
// {item, signature_b64, alg, identity_pubkey_spki_b64?}
// against the pinned vault identity public key (spki
// base64). fail closed on every doubt: unpinned identity,
// envelope naming a different identity, unknown alg,
// bad signature, unknown item type, metadata violation.
func VerifyCheckinItem(raw []byte,
	pinnedPubB64 string) (Item, error) {
	if strings.TrimSpace(pinnedPubB64) == "" {
		return Item{}, fmt.Errorf(
			"vault identity not pinned: signed " +
				"check-in prompts refused (fail closed)")
	}
	var env struct {
		Item       json.RawMessage `json:"item"`
		Signature  string          `json:"signature_b64"`
		Alg        string          `json:"alg"`
		IdentityPK string          `json:"identity_pubkey_spki_b64"`
	}
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	if err := dec.Decode(&env); err != nil {
		return Item{}, fmt.Errorf(
			"check-in item: bad envelope")
	}
	if env.Alg != SigAlg {
		return Item{}, fmt.Errorf(
			"check-in item: unknown alg %q refused", env.Alg)
	}
	if env.IdentityPK != "" && env.IdentityPK != pinnedPubB64 {
		return Item{}, fmt.Errorf(
			"check-in item: identity key does not " +
				"match the pinned vault identity")
	}
	der, err := base64.StdEncoding.DecodeString(pinnedPubB64)
	if err != nil {
		return Item{}, fmt.Errorf(
			"pinned vault identity is not base64 spki")
	}
	pubAny, err := x509.ParsePKIXPublicKey(der)
	if err != nil {
		return Item{}, fmt.Errorf(
			"pinned vault identity does not parse")
	}
	pub, ok := pubAny.(*ecdsa.PublicKey)
	if !ok {
		return Item{}, fmt.Errorf(
			"pinned vault identity is not ecdsa p-256")
	}
	canon, err := canonicalJSON(env.Item)
	if err != nil {
		return Item{}, fmt.Errorf("check-in item: bad item json")
	}
	sig, err := base64.StdEncoding.DecodeString(env.Signature)
	if err != nil || len(sig) == 0 {
		return Item{}, fmt.Errorf(
			"check-in item: signature missing/bad base64")
	}
	digest := sha256.Sum256(canon)
	if !ecdsa.VerifyASN1(pub, digest[:], sig) {
		return Item{}, fmt.Errorf(
			"check-in item: signature verification " +
				"failed, nothing shown")
	}
	return parseItem(env.Item)
}

func parseItem(raw json.RawMessage) (Item, error) {
	var head struct {
		Type string `json:"type"`
	}
	if err := json.Unmarshal(raw, &head); err != nil {
		return Item{}, fmt.Errorf("check-in item: bad item")
	}
	switch head.Type {
	case "device-grant", "revoke":
		// auth core owns these; the discriminator is
		// verified, the payload is not ours to read.
		return Item{Type: head.Type}, nil
	case "vault-prompt":
		return parsePromptItem(raw)
	case "cancel":
		return parseCancelItem(raw)
	default:
		return Item{}, fmt.Errorf(
			"check-in item: unknown type %q refused",
			head.Type)
	}
}

func parsePromptItem(raw json.RawMessage) (Item, error) {
	obj, err := strictObject(raw, map[string]bool{
		"type": true, "request_id": true, "name": true,
		"purpose": true, "recipient": true, "scope": true,
		"field_kinds": true, "issued_at": true,
		"expires_at": true, "nonce": true, "node_id": true,
	}, "vault-prompt item")
	if err != nil {
		return Item{}, err
	}
	n := Notice{Source: "checkin"}
	if n.ID, err = strField(obj, "request_id", 128); err != nil {
		return Item{}, err
	}
	if n.Title, err = strField(obj, "name", 512); err != nil {
		return Item{}, err
	}
	if n.Purpose, err = strField(obj, "purpose", 2000); err != nil {
		return Item{}, err
	}
	if n.Recipient, err = strField(obj, "recipient", 512); err != nil {
		return Item{}, err
	}
	if n.NodeID, err = strField(obj, "node_id", 128); err != nil {
		return Item{}, err
	}
	if n.Nonce, err = strField(obj, "nonce", 256); err != nil {
		return Item{}, err
	}
	if n.IssuedAt, err = timeField(obj, "issued_at"); err != nil {
		return Item{}, err
	}
	if n.ExpiresAt, err = timeField(obj, "expires_at"); err != nil {
		return Item{}, err
	}
	if rawScope, ok := obj["scope"]; ok {
		if err := json.Unmarshal(rawScope, &n.Scope); err != nil {
			return Item{}, fmt.Errorf(
				"vault-prompt item: scope must be an object")
		}
		for k := range n.Scope {
			if forbiddenKeys[k] {
				return Item{}, fmt.Errorf(
					"vault-prompt item: scope key %s "+
						"must never reach the deck", k)
			}
		}
	}
	if rawKinds, ok := obj["field_kinds"]; ok {
		var kinds []string
		if err := json.Unmarshal(rawKinds, &kinds); err != nil {
			return Item{}, fmt.Errorf(
				"vault-prompt item: field_kinds must " +
					"be a string list")
		}
		if len(kinds) == 0 || len(kinds) > 16 {
			return Item{}, fmt.Errorf(
				"vault-prompt item: field_kinds "+
					"count %d refused", len(kinds))
		}
		seen := map[string]bool{}
		for _, k := range kinds {
			norm, ok := fieldKinds[k]
			if !ok {
				return Item{}, fmt.Errorf(
					"vault-prompt item: unknown "+
						"field kind %q refused", k)
			}
			if seen[norm] {
				return Item{}, fmt.Errorf(
					"vault-prompt item: duplicate "+
						"field kind %q refused", k)
			}
			seen[norm] = true
			n.FieldKinds = append(n.FieldKinds, norm)
		}
	}
	if n.ID == "" || n.Title == "" || n.Nonce == "" ||
		n.IssuedAt.IsZero() {
		return Item{}, fmt.Errorf(
			"vault-prompt item: request_id/name/" +
				"nonce/issued_at required")
	}
	return Item{Type: "vault-prompt", Notice: &n,
		Nonce: n.Nonce}, nil
}

func parseCancelItem(raw json.RawMessage) (Item, error) {
	obj, err := strictObject(raw, map[string]bool{
		"type": true, "request_id": true, "nonce": true,
		"resolution": true,
	}, "cancel item")
	if err != nil {
		return Item{}, err
	}
	id, err := strField(obj, "request_id", 128)
	if err != nil {
		return Item{}, err
	}
	nonce, err := strField(obj, "nonce", 256)
	if err != nil {
		return Item{}, err
	}
	resolution, err := strField(obj, "resolution", 32)
	if err != nil {
		return Item{}, err
	}
	if resolution == "" {
		resolution = "cancelled"
	}
	if id == "" || !resolutions[resolution] {
		return Item{}, fmt.Errorf(
			"cancel item: request_id + known " +
				"resolution required")
	}
	return Item{Type: "cancel", ClearID: id,
		Resolution: resolution, Nonce: nonce}, nil
}

// Entry is one live notification.
type Entry struct {
	Notice     Notice    `json:"notice"`
	Dismissed  bool      `json:"dismissed"`
	SurfaceSeq int       `json:"surface_seq"`
	SurfacedAt time.Time `json:"surfaced_at"`
}

// Store is the notification state machine. burned ids and
// nonces are kept for the daemon's lifetime so a terminal
// prompt cannot re-surface on a replayed delivery; the
// agent's own persisted seen-set is the durable replay
// guard for the fill itself.
type Store struct {
	active map[string]*Entry
	order  []string
	burned map[string]string // id or "nonce:<n>" -> resolution
}

func NewStore() *Store {
	return &Store{active: map[string]*Entry{},
		burned: map[string]string{}}
}

// Apply parks or refreshes a notice. a repeat delivery of
// a live prompt dedupes (check-in convergence replays);
// a repeat after dismiss re-surfaces (seq bump = the
// shell re-toasts). a burned id/nonce refuses by name.
func (s *Store) Apply(n Notice, now time.Time) (
	entry *Entry, deduped bool, err error) {
	if res, ok := s.burned[n.ID]; ok {
		return nil, false, fmt.Errorf(
			"vault prompt %s already %s: "+
				"single-use, not shown again", n.ID, res)
	}
	if n.Nonce != "" {
		if res, ok := s.burned["nonce:"+n.Nonce]; ok {
			return nil, false, fmt.Errorf(
				"vault prompt nonce already %s: "+
					"single-use, not shown again", res)
		}
	}
	if e, ok := s.active[n.ID]; ok {
		if e.Notice.Nonce != "" && n.Nonce != "" &&
			e.Notice.Nonce != n.Nonce {
			return nil, false, fmt.Errorf(
				"vault prompt %s redelivered with a "+
					"different nonce: refused", n.ID)
		}
		// refresh display metadata, keep first-seen age
		issued := e.Notice.IssuedAt
		e.Notice = n
		if !issued.IsZero() {
			e.Notice.IssuedAt = issued
		}
		if e.Dismissed {
			e.Dismissed = false
			e.SurfaceSeq++
			e.SurfacedAt = now.UTC()
			return e, false, nil
		}
		return e, true, nil
	}
	e := &Entry{Notice: n, SurfaceSeq: 1,
		SurfacedAt: now.UTC()}
	s.active[n.ID] = e
	s.order = append(s.order, n.ID)
	return e, false, nil
}

// Clear closes a notice at terminal resolution and burns
// its id + nonce. unknown id clears nothing (the clear
// may race a deck that never saw the prompt); the burn
// still lands so a late delivery cannot surface it.
func (s *Store) Clear(id, resolution string) bool {
	s.burned[id] = resolution
	e, ok := s.active[id]
	if !ok {
		return false
	}
	if e.Notice.Nonce != "" {
		s.burned["nonce:"+e.Notice.Nonce] = resolution
	}
	delete(s.active, id)
	for i, oid := range s.order {
		if oid == id {
			s.order = append(s.order[:i], s.order[i+1:]...)
			break
		}
	}
	return true
}

// Dismiss hides a notice; the request stays open.
// dismiss is not cancel.
func (s *Store) Dismiss(id string) bool {
	e, ok := s.active[id]
	if !ok {
		return false
	}
	e.Dismissed = true
	return true
}

// Open un-dismisses (the dialog's open/focus act and the
// vault.open command land here).
func (s *Store) Open(id string) (*Entry, bool) {
	e, ok := s.active[id]
	if !ok {
		return nil, false
	}
	e.Dismissed = false
	return e, true
}

// Expire closes notices whose underlying request expiry
// has passed. notices with no expires_at never lapse on
// a deck timer -- the requesting side cancels.
func (s *Store) Expire(now time.Time) []*Entry {
	var out []*Entry
	for _, id := range append([]string{}, s.order...) {
		e := s.active[id]
		if e != nil && !e.Notice.ExpiresAt.IsZero() &&
			!now.Before(e.Notice.ExpiresAt) {
			out = append(out, e)
			s.Clear(id, "expired")
		}
	}
	return out
}

// List returns live notices, oldest first.
func (s *Store) List() []*Entry {
	out := make([]*Entry, 0, len(s.order))
	for _, id := range s.order {
		if e := s.active[id]; e != nil {
			out = append(out, e)
		}
	}
	return out
}

// AgeText renders prompt age plainly: a stale prompt must
// not silently collect a fill, so age is always shown.
func AgeText(issued, now time.Time) string {
	if issued.IsZero() {
		return "age unknown"
	}
	d := now.Sub(issued)
	if d < 0 {
		return "issued in the future (clock skew?)"
	}
	switch {
	case d < time.Minute:
		return "just now"
	case d < time.Hour:
		return fmt.Sprintf("%dm old", int(d.Minutes()))
	case d < 24*time.Hour:
		return fmt.Sprintf("%dh %dm old",
			int(d.Hours()), int(d.Minutes())%60)
	default:
		return fmt.Sprintf("%dd %dh old",
			int(d.Hours())/24, int(d.Hours())%24)
	}
}

// Consequence is the plain-words line shown before any
// action: what filling does, and what the deck is not.
func Consequence(n Notice) string {
	who := n.Recipient
	if who == "" {
		who = "the recipient named in the agent prompt"
	}
	return "filling seals the values on this machine to " +
		who + "; only " + who + " can open them. " +
		"the deck only notifies -- it never sees values, " +
		"tokens, or ciphertext. input happens in the " +
		"agent prompt; dismissing here cancels nothing."
}

// DialogLines is the notification dialog body, metadata
// only, in display order.
func DialogLines(e *Entry, now time.Time) []string {
	n := e.Notice
	lines := []string{Consequence(n)}
	if n.Purpose != "" {
		lines = append(lines, "purpose: "+n.Purpose)
	}
	if n.Recipient != "" {
		lines = append(lines, "recipient: "+n.Recipient)
	} else {
		lines = append(lines,
			"recipient: shown in the agent prompt "+
				"(fan-out carries title/purpose only)")
	}
	if len(n.Scope) > 0 {
		keys := make([]string, 0, len(n.Scope))
		for k := range n.Scope {
			keys = append(keys, k)
		}
		sort.Strings(keys)
		parts := make([]string, 0, len(keys))
		for _, k := range keys {
			parts = append(parts,
				fmt.Sprintf("%s=%v", k, n.Scope[k]))
		}
		lines = append(lines,
			"scope: "+strings.Join(parts, " "))
	}
	if len(n.FieldKinds) > 0 {
		lines = append(lines, "fields asked: "+
			strings.Join(n.FieldKinds, ", ")+
			" (entered in the agent prompt)")
	}
	lines = append(lines,
		"prompt age: "+AgeText(n.IssuedAt, now))
	if !n.ExpiresAt.IsZero() {
		lines = append(lines, "request expires: "+
			n.ExpiresAt.Format("2006-01-02 15:04 MST"))
	} else {
		lines = append(lines,
			"no deck expiry: stays until filled "+
				"or cancelled by the requesting side")
	}
	return lines
}

// Degraded names why the notification surface is degraded
// for a device auth state; "" means paired/healthy. auth
// expiry never kills the shell -- the surface degrades by
// name and local deck keeps working.
func Degraded(authState string) string {
	switch authState {
	case "paired", "ok":
		return ""
	case "unpaired", "none":
		return "deck not paired: vault notifications " +
			"arrive by fan-out only until pairing"
	case "expired":
		return "device auth expired: vault " +
			"notifications degraded until re-pairing"
	case "revoked":
		return "device revoked: vault notifications " +
			"off until re-pairing"
	default:
		return "device auth state unknown (" +
			authState + "): vault notifications " +
			"may be degraded"
	}
}
