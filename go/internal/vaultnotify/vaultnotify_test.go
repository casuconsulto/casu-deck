package vaultnotify

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/sha256"
	"crypto/x509"
	"encoding/base64"
	"encoding/json"
	"strings"
	"testing"
	"time"
)

var t0 = time.Date(2026, 12, 31, 19, 0, 0, 0, time.UTC)

func TestFanoutLiveShape(t *testing.T) {
	n, err := ParseFanout([]byte(`{"id":"p1","title":"porkbun",`+
		`"purpose":"dns writes","expires_at":"2027-01-03T19:00:00Z",`+
		`"node_id":"lenovo"}`), t0)
	if err != nil {
		t.Fatal(err)
	}
	if n.ID != "p1" || n.Source != "fanout" ||
		n.Recipient != "" || len(n.FieldKinds) != 0 {
		t.Fatalf("shape %+v", n)
	}
}

func TestMetadataOnlyPin(t *testing.T) {
	// token/key/value/fields/ciphertext never reach the
	// deck, on either door, refused by name.
	for _, key := range []string{
		"fill_token", "token", "value", "values",
		"fields", "ciphertext", "recipient_pubkey",
		"manifest_envelope", "secret",
	} {
		raw := `{"id":"p1","title":"x","` + key + `":"nope"}`
		if _, err := ParseFanout([]byte(raw), t0); err == nil ||
			!strings.Contains(err.Error(), key) {
			t.Fatalf("fanout %s: err=%v", key, err)
		}
	}
	// unsigned richer metadata is spoofable display:
	// recipient/scope/kinds refuse on the fan-out door.
	for _, raw := range []string{
		`{"id":"p1","title":"x","recipient":"evil"}`,
		`{"id":"p1","title":"x","scope":{"ops":["write"]}}`,
		`{"id":"p1","title":"x","field_kinds":["password"]}`,
		`{"id":"p1","title":"x","nonce":"n1"}`,
	} {
		if _, err := ParseFanout([]byte(raw), t0); err == nil {
			t.Fatalf("fanout accepted %s", raw)
		}
	}
}

func signEnvelope(t *testing.T, priv *ecdsa.PrivateKey,
	item string) []byte {
	t.Helper()
	canon, err := canonicalJSON(json.RawMessage(item))
	if err != nil {
		t.Fatal(err)
	}
	digest := sha256.Sum256(canon)
	sig, err := ecdsa.SignASN1(rand.Reader, priv, digest[:])
	if err != nil {
		t.Fatal(err)
	}
	env, _ := json.Marshal(map[string]any{
		"item":          json.RawMessage(item),
		"signature_b64": base64.StdEncoding.EncodeToString(sig),
		"alg":           SigAlg,
	})
	return env
}

func testIdentity(t *testing.T) (*ecdsa.PrivateKey, string) {
	t.Helper()
	priv, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	der, err := x509.MarshalPKIXPublicKey(&priv.PublicKey)
	if err != nil {
		t.Fatal(err)
	}
	return priv, base64.StdEncoding.EncodeToString(der)
}

const promptItem = `{"type":"vault-prompt","request_id":"r1",` +
	`"name":"porkbun","purpose":"dns writes",` +
	`"recipient":"casu-dns","scope":{"service":"casu-dns",` +
	`"ops":["dns-write"]},"field_kinds":["password","api_key",` +
	`"totp-seed"],"issued_at":"2026-12-31T18:00:00Z",` +
	`"nonce":"n-1"}`

func TestCheckinSignedPrompt(t *testing.T) {
	priv, pin := testIdentity(t)
	item, err := VerifyCheckinItem(
		signEnvelope(t, priv, promptItem), pin)
	if err != nil {
		t.Fatal(err)
	}
	n := item.Notice
	if n == nil || n.Recipient != "casu-dns" ||
		n.Nonce != "n-1" || n.Source != "checkin" ||
		strings.Join(n.FieldKinds, ",") !=
			"password,api-key,totp-seed" {
		t.Fatalf("notice %+v", n)
	}
	lines := strings.Join(DialogLines(
		&Entry{Notice: *n}, t0), "\n")
	for _, want := range []string{
		"purpose: dns writes", "recipient: casu-dns",
		"scope: ops=[dns-write] service=casu-dns",
		"fields asked: password, api-key, totp-seed",
		"prompt age: 1h 0m old",
		"no deck expiry",
	} {
		if !strings.Contains(lines, want) {
			t.Fatalf("dialog missing %q:\n%s", want, lines)
		}
	}
}

func TestCheckinSignatureRefusalFailClosed(t *testing.T) {
	priv, pin := testIdentity(t)
	other, _ := testIdentity(t)
	good := signEnvelope(t, priv, promptItem)

	// unpinned identity refuses everything
	if _, err := VerifyCheckinItem(good, ""); err == nil {
		t.Fatal("unpinned accepted")
	}
	// wrong signer refuses
	if _, err := VerifyCheckinItem(
		signEnvelope(t, other, promptItem), pin); err == nil {
		t.Fatal("wrong signer accepted")
	}
	// tampered item (recipient swapped after signing)
	tampered := strings.Replace(string(good),
		"casu-dns", "attacker", 1)
	if _, err := VerifyCheckinItem(
		[]byte(tampered), pin); err == nil {
		t.Fatal("tampered item accepted")
	}
	// unknown alg / unknown type refuse even signed
	badAlg := strings.Replace(string(good),
		SigAlg, "none", 1)
	if _, err := VerifyCheckinItem(
		[]byte(badAlg), pin); err == nil {
		t.Fatal("alg none accepted")
	}
	if _, err := VerifyCheckinItem(signEnvelope(t, priv,
		`{"type":"reveal","request_id":"r1"}`), pin); err == nil {
		t.Fatal("reveal item accepted on fill surface")
	}
	// metadata violation inside a validly signed item
	// still refuses: signing does not launder a token.
	if _, err := VerifyCheckinItem(signEnvelope(t, priv,
		`{"type":"vault-prompt","request_id":"r1",`+
			`"name":"x","nonce":"n","fill_token":"t",`+
			`"issued_at":"2026-12-31T18:00:00Z"}`),
		pin); err == nil ||
		!strings.Contains(err.Error(), "fill_token") {
		t.Fatalf("signed token item: err=%v", err)
	}
	// unknown field kind refuses
	if _, err := VerifyCheckinItem(signEnvelope(t, priv,
		strings.Replace(promptItem, `"password"`,
			`"private-key"`, 1)), pin); err == nil {
		t.Fatal("unknown field kind accepted")
	}
}

func TestCheckinDiscriminatedItems(t *testing.T) {
	priv, pin := testIdentity(t)
	for _, typ := range []string{"device-grant", "revoke"} {
		item, err := VerifyCheckinItem(signEnvelope(t, priv,
			`{"type":"`+typ+`"}`), pin)
		if err != nil || item.Type != typ ||
			item.Notice != nil {
			t.Fatalf("%s: %+v err=%v", typ, item, err)
		}
	}
	item, err := VerifyCheckinItem(signEnvelope(t, priv,
		`{"type":"cancel","request_id":"r1","nonce":"n-1",`+
			`"resolution":"filled"}`), pin)
	if err != nil || item.ClearID != "r1" ||
		item.Resolution != "filled" {
		t.Fatalf("cancel: %+v err=%v", item, err)
	}
}

func TestNonceSingleUseCancelDismissAge(t *testing.T) {
	s := NewStore()
	n := Notice{ID: "r1", Title: "x", Nonce: "n-1",
		IssuedAt: t0.Add(-2 * time.Hour), Source: "checkin"}
	e, deduped, err := s.Apply(n, t0)
	if err != nil || deduped || e.SurfaceSeq != 1 {
		t.Fatalf("apply %+v deduped=%v err=%v", e, deduped, err)
	}
	// convergence replay dedupes, age keeps first-seen
	e, deduped, err = s.Apply(n, t0.Add(time.Hour))
	if err != nil || !deduped || e.SurfaceSeq != 1 ||
		!e.Notice.IssuedAt.Equal(n.IssuedAt) {
		t.Fatalf("replay %+v deduped=%v err=%v", e, deduped, err)
	}
	// dismiss hides, request stays open; redelivery
	// re-surfaces with a seq bump
	if !s.Dismiss("r1") || len(s.List()) != 1 {
		t.Fatal("dismiss must keep the notice")
	}
	e, deduped, _ = s.Apply(n, t0.Add(2*time.Hour))
	if deduped || e.Dismissed || e.SurfaceSeq != 2 {
		t.Fatalf("re-surface %+v deduped=%v", e, deduped)
	}
	// cancel closes + burns id and nonce
	if !s.Clear("r1", "cancelled") || len(s.List()) != 0 {
		t.Fatal("cancel must close")
	}
	if _, _, err := s.Apply(n, t0); err == nil {
		t.Fatal("cancelled prompt re-surfaced")
	}
	n2 := n
	n2.ID = "r2" // same nonce, new id: still burned
	if _, _, err := s.Apply(n2, t0); err == nil {
		t.Fatal("burned nonce reused")
	}
	// clear racing ahead of delivery burns the id too
	s.Clear("r3", "filled")
	n3 := Notice{ID: "r3", Title: "x", IssuedAt: t0}
	if _, _, err := s.Apply(n3, t0); err == nil {
		t.Fatal("filled-elsewhere prompt surfaced late")
	}
}

func TestNoDeckExpiryButRequestExpiryCloses(t *testing.T) {
	s := NewStore()
	// no expires_at: never lapses on a deck timer
	_, _, _ = s.Apply(Notice{ID: "a", Title: "x",
		IssuedAt: t0}, t0)
	if got := s.Expire(t0.Add(30 * 24 * time.Hour)); len(got) != 0 ||
		len(s.List()) != 1 {
		t.Fatalf("no-expiry notice lapsed: %v", got)
	}
	// underlying request expiry closes by name
	_, _, _ = s.Apply(Notice{ID: "b", Title: "y",
		IssuedAt:  t0,
		ExpiresAt: t0.Add(time.Hour)}, t0)
	got := s.Expire(t0.Add(2 * time.Hour))
	if len(got) != 1 || got[0].Notice.ID != "b" ||
		len(s.List()) != 1 {
		t.Fatalf("expiry close: %v list=%d", got, len(s.List()))
	}
}

func TestAgeTextAndDegraded(t *testing.T) {
	cases := []struct {
		issued time.Time
		want   string
	}{
		{t0.Add(-30 * time.Second), "just now"},
		{t0.Add(-5 * time.Minute), "5m old"},
		{t0.Add(-125 * time.Minute), "2h 5m old"},
		{t0.Add(-50 * time.Hour), "2d 2h old"},
		{time.Time{}, "age unknown"},
		{t0.Add(time.Hour), "issued in the future (clock skew?)"},
	}
	for _, c := range cases {
		if got := AgeText(c.issued, t0); got != c.want {
			t.Fatalf("age %v = %q want %q", c.issued, got, c.want)
		}
	}
	if Degraded("paired") != "" || Degraded("ok") != "" {
		t.Fatal("paired must not degrade")
	}
	for _, st := range []string{"unpaired", "expired", "revoked"} {
		if !strings.Contains(Degraded(st), st) &&
			st != "unpaired" {
			t.Fatalf("degraded %s unnamed: %q", st, Degraded(st))
		}
		if Degraded(st) == "" {
			t.Fatalf("degraded %s empty", st)
		}
	}
}

func TestParseClear(t *testing.T) {
	id, res, err := ParseClear(
		[]byte(`{"id":"p1","resolution":"filled"}`))
	if err != nil || id != "p1" || res != "filled" {
		t.Fatalf("%s %s %v", id, res, err)
	}
	if _, _, err := ParseClear(
		[]byte(`{"id":"p1","resolution":"whatever"}`)); err == nil {
		t.Fatal("unknown resolution accepted")
	}
	if _, _, err := ParseClear(
		[]byte(`{"id":"p1","resolution":"filled",` +
			`"ciphertext":"x"}`)); err == nil {
		t.Fatal("clear carrying ciphertext accepted")
	}
}
