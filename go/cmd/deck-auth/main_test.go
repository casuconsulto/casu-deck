package main

import (
	"bytes"
	"crypto/aes"
	"crypto/cipher"
	"crypto/ecdh"
	"crypto/hkdf"
	"crypto/rand"
	"crypto/sha256"
	"crypto/x509"
	"encoding/base64"
	"encoding/json"
	"encoding/pem"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"

	"laplaya/internal/authclient"
)

// fakeIdP: register/checkin only, grant-encrypting like the
// real auth service. mode: pending | paired (grant) |
// paired-nogrant | revoked. pendingUntil: first N checkins
// answer pending regardless of mode (pair-wait claim test).
type fakeIdP struct {
	mu           sync.Mutex
	mode         string
	pendingUntil int
	registers    int
	regScopes    []string
	checkins     int
	waits        []float64
	encPub       string
}

func (f *fakeIdP) server(t *testing.T) *httptest.Server {
	t.Helper()
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			f.mu.Lock()
			defer f.mu.Unlock()
			switch r.URL.Path {
			case "/api/device/register":
				f.registers++
				f.regScopes = nil
				if raw, ok := body["scopes"].([]any); ok {
					for _, s := range raw {
						if str, ok := s.(string); ok {
							f.regScopes = append(
								f.regScopes, str)
						}
					}
				}
				f.encPub = body["enc_public_key"].(string)
				code := fmt.Sprintf("code_%d", f.registers)
				_ = json.NewEncoder(w).Encode(map[string]any{
					"device_id":    fmt.Sprintf("dev_%d", f.registers),
					"pairing_code": code,
					"pairing_path": "/account?pair=" + code})
			case "/api/device/checkin":
				f.checkins++
				if wait, ok := body["wait_s"].(float64); ok {
					f.waits = append(f.waits, wait)
				}
				if f.checkins <= f.pendingUntil {
					_ = json.NewEncoder(w).Encode(
						map[string]any{"state": "pending"})
					return
				}
				switch f.mode {
				case "revoked":
					_ = json.NewEncoder(w).Encode(
						map[string]any{"state": "revoked"})
				case "paired-nogrant":
					_ = json.NewEncoder(w).Encode(
						map[string]any{"state": "paired"})
				case "paired":
					_ = json.NewEncoder(w).Encode(map[string]any{
						"state": "paired", "grant": f.grant(t)})
				default:
					_ = json.NewEncoder(w).Encode(
						map[string]any{"state": "pending"})
				}
			}
		}))
	t.Cleanup(srv.Close)
	return srv
}

func (f *fakeIdP) grant(t *testing.T) map[string]any {
	t.Helper()
	block, _ := pem.Decode([]byte(f.encPub))
	pubAny, err := x509.ParsePKIXPublicKey(block.Bytes)
	if err != nil {
		t.Fatal(err)
	}
	eph, _ := ecdh.X25519().GenerateKey(rand.Reader)
	secret, _ := eph.ECDH(pubAny.(*ecdh.PublicKey))
	key, _ := hkdf.Key(sha256.New, secret,
		[]byte("casu-device-grant"), "refresh", 32)
	iv := make([]byte, 12)
	_, _ = rand.Read(iv)
	aead, _ := cipher.NewGCM(mustAES(key))
	sealed := aead.Seal(nil, iv, []byte(
		`{"refresh_token":"rt1","scopes":`+
			`["hardchats:irc:read","hardchats:irc:write",`+
			`"tunes:command:send","tunes:player:read",`+
			`"tunes:player:write"]}`), nil)
	ct, tag := sealed[:len(sealed)-16], sealed[len(sealed)-16:]
	der, _ := x509.MarshalPKIXPublicKey(eph.PublicKey())
	b64 := base64.RawURLEncoding.EncodeToString
	return map[string]any{"v": 1,
		"eph": string(pem.EncodeToMemory(
			&pem.Block{Type: "PUBLIC KEY", Bytes: der})),
		"iv": b64(iv), "ct": b64(ct), "tag": b64(tag)}
}

func mustAES(key []byte) cipher.Block {
	b, err := aes.NewCipher(key)
	if err != nil {
		panic(err)
	}
	return b
}

func newClient(srv *httptest.Server, dir string) *authclient.Client {
	return &authclient.Client{Base: srv.URL, Dir: dir}
}

func assertNoSecrets(t *testing.T, m map[string]any) {
	t.Helper()
	for _, k := range []string{"pairing_code", "refresh_token",
		"sign_key", "enc_key", "access_token"} {
		if _, ok := m[k]; ok {
			t.Fatalf("secret key %q in %v", k, m)
		}
	}
}

func TestMachineStatusUnpaired(t *testing.T) {
	c := &authclient.Client{
		Base: "https://auth.casuconsulto.click", Dir: t.TempDir()}
	m := machineStatus(c)
	if m["state"] != "unpaired" || m["paired"] != false ||
		m["account_url"] != "https://auth.casuconsulto.click/account" {
		t.Fatalf("unpaired status: %v", m)
	}
	for _, k := range []string{"device_id", "pairing_url", "error"} {
		if _, ok := m[k]; ok {
			t.Fatalf("unpaired status has %q: %v", k, m)
		}
	}
	// emit is single-line valid json
	var buf bytes.Buffer
	emitJSON(&buf, m)
	if strings.Count(strings.TrimRight(buf.String(), "\n"), "\n") != 0 {
		t.Fatalf("not single line: %q", buf.String())
	}
	var round map[string]any
	if err := json.Unmarshal(buf.Bytes(), &round); err != nil {
		t.Fatalf("emit not json: %v", err)
	}
	// pair-wait with no state: unpaired, no hang
	if m := machinePairWait(c); m["state"] != "unpaired" {
		t.Fatalf("pair-wait unpaired: %v", m)
	}
}

func TestMachinePairStartPendingReuse(t *testing.T) {
	f := &fakeIdP{mode: "pending"}
	c := newClient(f.server(t), t.TempDir())
	m := machinePairStart(c, "lenovo")
	assertNoSecrets(t, m)
	if m["state"] != "pending" || m["paired"] != false ||
		m["device_id"] != "dev_1" || m["name"] != "lenovo" {
		t.Fatalf("pair-start: %v", m)
	}
	url, _ := m["pairing_url"].(string)
	if !strings.HasSuffix(url, "/account?pair=code_1") {
		t.Fatalf("pairing_url: %q", url)
	}
	// in-deck registration requests the full device
	// scope set, tunes included -- not irc-only
	if scopes, _ := m["scopes"].([]string); len(scopes) != 5 ||
		!scopesCover(scopes, deviceScopes) {
		t.Fatalf("scopes: %v", m["scopes"])
	}
	if !scopesCover(f.regScopes, deviceScopes) {
		t.Fatalf("register scopes sent: %v", f.regScopes)
	}
	// second pair-start reuses the pending device, no orphan
	m2 := machinePairStart(c, "other-name")
	if f.registers != 1 || m2["device_id"] != "dev_1" ||
		m2["pairing_url"] != url || m2["name"] != "lenovo" {
		t.Fatalf("pair-start reuse: registers=%d %v", f.registers, m2)
	}
	// status is a quick probe: wait_s 0
	ms := machineStatus(c)
	if ms["state"] != "pending" || ms["pairing_url"] != url {
		t.Fatalf("status pending: %v", ms)
	}
	if len(f.waits) == 0 || f.waits[len(f.waits)-1] != 0 {
		t.Fatalf("status wait_s: %v", f.waits)
	}
}

func TestMachinePairStartPairedNoRegister(t *testing.T) {
	f := &fakeIdP{mode: "paired-nogrant"}
	c := newClient(f.server(t), t.TempDir())
	seed := &authclient.State{DeviceID: "dev_seed", Name: "lenovo",
		Scopes: deviceScopes, SignKey: make([]byte, 32),
		EncKey: make([]byte, 32), RefreshToken: "rt", Paired: true}
	if err := c.Save(seed); err != nil {
		t.Fatal(err)
	}
	m := machinePairStart(c, "lenovo")
	assertNoSecrets(t, m)
	if f.registers != 0 || m["state"] != "paired" ||
		m["paired"] != true || m["device_id"] != "dev_seed" {
		t.Fatalf("pair-start paired: registers=%d %v", f.registers, m)
	}
	if _, ok := m["pairing_url"]; ok {
		t.Fatalf("paired has pairing_url: %v", m)
	}
}

// the screenshot bug: paired (or pending) with the old
// irc-only grant, pair-start reused it and emitted no
// pairing_url, so the shell refused "missing". missing
// tunes scopes means re-register with the full set.
func TestMachinePairStartMissingScopesReRegisters(t *testing.T) {
	for _, seed := range []*authclient.State{
		{DeviceID: "dev_old", Name: "lenovo", Scopes: ircScopes,
			SignKey: make([]byte, 32), EncKey: make([]byte, 32),
			RefreshToken: "rt", Paired: true},
		{DeviceID: "dev_old", Name: "lenovo", Scopes: ircScopes,
			SignKey: make([]byte, 32), EncKey: make([]byte, 32),
			PairingCode: "oldcode"},
	} {
		f := &fakeIdP{mode: "pending"}
		c := newClient(f.server(t), t.TempDir())
		if err := c.Save(seed); err != nil {
			t.Fatal(err)
		}
		m := machinePairStart(c, "lenovo")
		assertNoSecrets(t, m)
		if f.registers != 1 || m["state"] != "pending" ||
			m["device_id"] != "dev_1" {
			t.Fatalf("missing-scopes pair-start: registers=%d %v",
				f.registers, m)
		}
		url, _ := m["pairing_url"].(string)
		if !strings.HasSuffix(url, "/account?pair=code_1") {
			t.Fatalf("pairing_url: %q", url)
		}
		if !scopesCover(f.regScopes, deviceScopes) {
			t.Fatalf("register scopes sent: %v", f.regScopes)
		}
	}
}

func TestMachineRevokedPaths(t *testing.T) {
	// locally revoked: status answers without network
	f := &fakeIdP{mode: "pending"}
	c := newClient(f.server(t), t.TempDir())
	seed := &authclient.State{DeviceID: "dev_old", Name: "lenovo",
		Scopes: ircScopes, SignKey: make([]byte, 32),
		EncKey: make([]byte, 32), Revoked: true}
	if err := c.Save(seed); err != nil {
		t.Fatal(err)
	}
	m := machineStatus(c)
	if m["state"] != "revoked" || m["revoked"] != true ||
		m["paired"] != false || f.checkins != 0 {
		t.Fatalf("status revoked: checkins=%d %v", f.checkins, m)
	}
	if _, ok := m["error"]; ok {
		t.Fatalf("revoked carries error: %v", m)
	}
	// pair-start from revoked re-registers
	m = machinePairStart(c, "lenovo")
	if f.registers != 1 || m["state"] != "pending" ||
		m["device_id"] != "dev_1" {
		t.Fatalf("pair-start after revoke: %v", m)
	}

	// server-side revoke discovered at pair-start also
	// re-registers instead of reusing the dead device
	f2 := &fakeIdP{mode: "revoked"}
	c2 := newClient(f2.server(t), t.TempDir())
	seed2 := &authclient.State{DeviceID: "dev_old", Name: "lenovo",
		Scopes: ircScopes, SignKey: make([]byte, 32),
		EncKey: make([]byte, 32), PairingCode: "oldcode"}
	if err := c2.Save(seed2); err != nil {
		t.Fatal(err)
	}
	// status surfaces revoked (not an error field)
	ms := machineStatus(c2)
	if ms["state"] != "revoked" || ms["revoked"] != true {
		t.Fatalf("status server-revoked: %v", ms)
	}
	if _, ok := ms["error"]; ok {
		t.Fatalf("server-revoked carries error: %v", ms)
	}
	if _, ok := ms["pairing_url"]; ok {
		t.Fatalf("revoked has pairing_url: %v", ms)
	}
	// checkin persisted the revoke, so pair-start registers
	m = machinePairStart(c2, "lenovo")
	if f2.registers != 1 || m["device_id"] != "dev_1" ||
		m["state"] != "pending" {
		t.Fatalf("pair-start server-revoked: %v", m)
	}
}

func TestMachinePairWaitClaimsGrant(t *testing.T) {
	f := &fakeIdP{mode: "paired", pendingUntil: 2}
	c := newClient(f.server(t), t.TempDir())
	if m := machinePairStart(c, "lenovo"); m["state"] != "pending" {
		t.Fatalf("pair-start: %v", m)
	}
	m := pairWait(c, 5*time.Second, time.Millisecond)
	assertNoSecrets(t, m)
	if m["state"] != "paired" || m["paired"] != true {
		t.Fatalf("pair-wait: %v", m)
	}
	if _, ok := m["pairing_url"]; ok {
		t.Fatalf("paired has pairing_url: %v", m)
	}
	for _, wait := range f.waits {
		if wait != 20 {
			t.Fatalf("pair-wait wait_s: %v", f.waits)
		}
	}
	loaded, err := c.Load()
	if err != nil || !loaded.Paired ||
		loaded.RefreshToken != "rt1" || loaded.PairingCode != "" {
		t.Fatalf("grant not persisted: %v %+v", err, loaded)
	}
}

func TestMachinePairWaitTimeoutPending(t *testing.T) {
	f := &fakeIdP{mode: "pending"}
	c := newClient(f.server(t), t.TempDir())
	machinePairStart(c, "lenovo")
	m := pairWait(c, 60*time.Millisecond, 5*time.Millisecond)
	if m["state"] != "pending" || m["paired"] != false {
		t.Fatalf("pair-wait timeout: %v", m)
	}
	if _, ok := m["pairing_url"]; !ok {
		t.Fatalf("timeout pending lost pairing_url: %v", m)
	}
	if _, ok := m["error"]; ok {
		t.Fatalf("timeout pending carries error: %v", m)
	}
	if f.checkins < 2 || f.checkins > 100 {
		t.Fatalf("pair-wait pacing: %d checkins", f.checkins)
	}
}

func TestMachineForgetAndCorruptRecovery(t *testing.T) {
	f := &fakeIdP{mode: "pending"}
	dir := t.TempDir()
	c := newClient(f.server(t), dir)
	machinePairStart(c, "lenovo")
	m := machineForget(c)
	if m["state"] != "unpaired" || m["paired"] != false ||
		m["forgotten"] != true || m["account_url"] == nil {
		t.Fatalf("forget: %v", m)
	}
	if _, err := c.Load(); !os.IsNotExist(err) {
		t.Fatalf("state after forget: %v", err)
	}
	if m := machineForget(c); m["forgotten"] != true {
		t.Fatalf("forget idempotent: %v", m)
	}

	// corrupt state: status/pair-start surface error and
	// refuse to overwrite; forget is the way past it
	if err := os.WriteFile(filepath.Join(dir, "device-auth.dpapi"),
		[]byte("not json"), 0o600); err != nil {
		t.Fatal(err)
	}
	if m := machineStatus(c); m["state"] != "unpaired" ||
		m["error"] == nil {
		t.Fatalf("status corrupt: %v", m)
	}
	before := f.registers
	if m := machinePairStart(c, "lenovo"); m["error"] == nil ||
		f.registers != before {
		t.Fatalf("pair-start corrupt overwrote: %v", m)
	}
	if m := machineForget(c); m["forgotten"] != true {
		t.Fatalf("forget corrupt: %v", m)
	}
	if m := machinePairStart(c, "lenovo"); m["state"] != "pending" {
		t.Fatalf("pair-start after forget: %v", m)
	}
}

func TestParseMachine(t *testing.T) {
	cases := []struct {
		args     []string
		pos      int
		jsonFlag bool
		ok       bool
	}{
		{[]string{"--json"}, 0, true, true},
		{[]string{"--json", "lenovo"}, 1, true, true},
		{[]string{"lenovo", "--json"}, 1, true, true},
		{[]string{}, 0, false, true},
		{[]string{"lenovo"}, 1, false, true},
		{[]string{"--bogus"}, 0, false, false},
		{[]string{"--json", "--bogus"}, 0, true, false},
	}
	for _, tc := range cases {
		pos, jsonFlag, ok := parseMachine(tc.args)
		if len(pos) != tc.pos || jsonFlag != tc.jsonFlag || ok != tc.ok {
			t.Fatalf("parseMachine(%v) = %v,%v,%v", tc.args, pos, jsonFlag, ok)
		}
	}
}
