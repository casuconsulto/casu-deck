package authclient

import (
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
	"net/http"
	"net/http/httptest"
	"os"
	"strings"
	"testing"
)

func fakeIdP(t *testing.T, mode *string) *httptest.Server {
	return httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			switch r.URL.Path {
			case "/api/device/register":
				// stash enc pub for grant encryption
				*mode = body["enc_public_key"].(string)
				_ = json.NewEncoder(w).Encode(map[string]any{
					"device_id": "dev_test", "pairing_code": "code123",
					"pairing_path": "/account?pair=code123"})
			case "/api/device/checkin":
				if strings.HasPrefix(*mode, "revoked") {
					_ = json.NewEncoder(w).Encode(
						map[string]any{"state": "revoked"})
					return
				}
				block, _ := pem.Decode([]byte(*mode))
				pubAny, _ := x509.ParsePKIXPublicKey(block.Bytes)
				eph, _ := ecdh.X25519().GenerateKey(rand.Reader)
				secret, _ := eph.ECDH(pubAny.(*ecdh.PublicKey))
				key, _ := hkdf.Key(sha256.New, secret,
					[]byte("casu-device-grant"), "refresh", 32)
				iv := make([]byte, 12)
				_, _ = rand.Read(iv)
				aead, _ := cipher.NewGCM(mustAES(key))
				_ = aes.BlockSize
				sealed := aead.Seal(nil, iv, []byte(
					`{"refresh_token":"rt1","scopes":["hardchats:irc:read"]}`), nil)
				ct, tag := sealed[:len(sealed)-16], sealed[len(sealed)-16:]
				der, _ := x509.MarshalPKIXPublicKey(eph.PublicKey())
				b64 := base64.RawURLEncoding.EncodeToString
				_ = json.NewEncoder(w).Encode(map[string]any{
					"state": "paired",
					"grant": map[string]any{"v": 1,
						"eph": pemPub(der), "iv": b64(iv),
						"ct": b64(ct), "tag": b64(tag)}})
			case "/api/device/refresh":
				_ = json.NewEncoder(w).Encode(map[string]any{
					"access_token": "at1", "expires_in": 900,
					"refresh_token": "rt2"})
			}
		}))
}

func TestPairCheckinRefreshRevoke(t *testing.T) {
	mode := ""
	srv := fakeIdP(t, &mode)
	defer srv.Close()
	c := &Client{Base: srv.URL, Dir: t.TempDir()}
	s, err := c.Register("lenovo", []string{"hardchats:irc:read"})
	if err != nil || s.PairingCode != "code123" {
		t.Fatalf("register: %v %+v", err, s)
	}
	if got := c.PairingURL(s); got != srv.URL+"/account?pair=code123" {
		t.Fatalf("pairing url: %s", got)
	}
	state, err := c.Checkin(s)
	if err != nil || state != "paired" || s.RefreshToken != "rt1" {
		t.Fatalf("checkin: %v %s %+v", err, state, s)
	}
	tok, exp, err := c.ModuleToken(s, []string{"hardchats:irc:read"})
	if err != nil || tok != "at1" || exp != 900 || s.RefreshToken != "rt2" {
		t.Fatalf("module token: %v %s %d", err, tok, exp)
	}
	// transient failure preserves credential
	dead := &Client{Base: "http://127.0.0.1:1", Dir: c.Dir}
	if _, err := dead.Checkin(s); err == nil {
		t.Fatal("expected network error")
	}
	if s.RefreshToken != "rt2" {
		t.Fatal("transient failure cleared credential")
	}
	// definitive revoke clears
	mode = "revoked"
	if _, err := c.Checkin(s); err != ErrRevoked {
		t.Fatalf("revoke: %v", err)
	}
	loaded, _ := c.Load()
	if loaded.RefreshToken != "" || !loaded.Revoked {
		t.Fatal("revoked state not persisted cleared")
	}
}

func TestPairingURLFallbackAndHostilePath(t *testing.T) {
	c := &Client{Base: "https://auth.casuconsulto.click/"}
	// no server path (older auth / pre-existing pending state):
	// construct from code, escaped
	s := &State{PairingCode: "a b+c"}
	if got := c.PairingURL(s); got !=
		"https://auth.casuconsulto.click/account?pair=a+b%2Bc" {
		t.Fatalf("fallback: %s", got)
	}
	// code lost, server path survived: construct from path
	s = &State{PairingPath: "/account?pair=code123"}
	if got := c.PairingURL(s); got !=
		"https://auth.casuconsulto.click/account?pair=code123" {
		t.Fatalf("path-only fallback: %s", got)
	}
	if !s.HasPairingCode() {
		t.Fatal("path-only state should report a pairing code")
	}
	// no code anywhere: account page, never ?pair=
	s = &State{}
	if got := c.PairingURL(s); got !=
		"https://auth.casuconsulto.click/account" {
		t.Fatalf("no-code fallback: %s", got)
	}
	if s.HasPairingCode() {
		t.Fatal("empty state should not report a pairing code")
	}
	s = &State{PairingCode: "a b+c"}
	// hostile / mismatched server paths never leave the origin
	for _, p := range []string{
		"https://evil.example/account?pair=a b+c",
		"//evil.example/account?pair=a b+c",
		"/account?pair=other",
		"/elsewhere?pair=a b+c",
	} {
		s.PairingPath = p
		if got := c.PairingURL(s); got !=
			"https://auth.casuconsulto.click/account?pair=a+b%2Bc" {
			t.Fatalf("hostile %q -> %s", p, got)
		}
	}
}

func TestAccountURLAndForget(t *testing.T) {
	for base, want := range map[string]string{
		"https://auth.casuconsulto.click":  "https://auth.casuconsulto.click/account",
		"https://auth.casuconsulto.click/": "https://auth.casuconsulto.click/account",
	} {
		if got := (&Client{Base: base}).AccountURL(); got != want {
			t.Fatalf("AccountURL(%q) = %q, want %q", base, got, want)
		}
	}
	c := &Client{Base: "https://auth.casuconsulto.click", Dir: t.TempDir()}
	// forget with no state is not an error
	if err := c.Forget(); err != nil {
		t.Fatalf("forget empty: %v", err)
	}
	s := &State{DeviceID: "dev_test", Name: "lenovo",
		SignKey: make([]byte, 32), EncKey: make([]byte, 32),
		RefreshToken: "rt", Paired: true}
	if err := c.Save(s); err != nil {
		t.Fatal(err)
	}
	// leftover tmp from an interrupted save goes too
	if err := os.WriteFile(c.path()+".tmp", []byte("x"), 0o600); err != nil {
		t.Fatal(err)
	}
	if err := c.Forget(); err != nil {
		t.Fatalf("forget: %v", err)
	}
	if _, err := c.Load(); !os.IsNotExist(err) {
		t.Fatalf("load after forget: %v", err)
	}
	if _, err := os.Stat(c.path() + ".tmp"); !os.IsNotExist(err) {
		t.Fatalf("tmp after forget: %v", err)
	}
	if err := c.Forget(); err != nil {
		t.Fatalf("forget again: %v", err)
	}
}

func TestCheckinWaitParam(t *testing.T) {
	var waits []float64
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			waits = append(waits, body["wait_s"].(float64))
			_ = json.NewEncoder(w).Encode(
				map[string]any{"state": "pending"})
		}))
	defer srv.Close()
	c := &Client{Base: srv.URL, Dir: t.TempDir()}
	s := &State{DeviceID: "dev_test", SignKey: make([]byte, 32)}
	if state, err := c.CheckinWait(s, 0); err != nil || state != "pending" {
		t.Fatalf("quick checkin: %v %q", err, state)
	}
	if _, err := c.Checkin(s); err != nil {
		t.Fatalf("checkin: %v", err)
	}
	if _, err := c.CheckinWait(s, -5); err != nil {
		t.Fatalf("negative wait: %v", err)
	}
	if len(waits) != 3 || waits[0] != 0 || waits[1] != 20 || waits[2] != 0 {
		t.Fatalf("wait_s captured: %v, want [0 20 0]", waits)
	}
	// malformed stored sign key errors, never panics
	bad := &State{DeviceID: "dev_test", SignKey: []byte{1, 2, 3}}
	if _, err := c.CheckinWait(bad, 0); err == nil {
		t.Fatal("expected malformed sign key error")
	}
}

func TestRegisterMalformedResponse(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			_ = json.NewEncoder(w).Encode(map[string]any{})
		}))
	defer srv.Close()
	c := &Client{Base: srv.URL, Dir: t.TempDir()}
	if _, err := c.Register("lenovo", []string{"hardchats:irc:read"}); err == nil {
		t.Fatal("expected malformed register error")
	}
	if _, err := c.Load(); !os.IsNotExist(err) {
		t.Fatalf("malformed register persisted state: %v", err)
	}
}

// oz jan 1 2027 regression: paired full scopes server-side,
// local snapshot irc-only, daemon naming tunes scopes
// missing. checkin carries server scopes; client must
// adopt + persist them, not keep trusting the snapshot.
func TestCheckinAdoptsServerScopes(t *testing.T) {
	full := []string{"hardchats:irc:read", "hardchats:irc:write",
		"tunes:command:send", "tunes:player:read",
		"tunes:player:write"}
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"state": "paired", "scopes": full})
		}))
	defer srv.Close()
	c := &Client{Base: srv.URL, Dir: t.TempDir()}
	s := &State{DeviceID: "dev_test", Name: "lenovo",
		Scopes:  []string{"hardchats:irc:read", "hardchats:irc:write"},
		SignKey: make([]byte, 32), EncKey: make([]byte, 32),
		RefreshToken: "rt1", Paired: true}
	if err := c.Save(s); err != nil {
		t.Fatal(err)
	}
	state, err := c.CheckinWait(s, 0)
	if err != nil || state != "paired" {
		t.Fatalf("checkin: %v %q", err, state)
	}
	if len(s.Scopes) != len(full) {
		t.Fatalf("scopes not adopted: %v", s.Scopes)
	}
	loaded, err := c.Load()
	if err != nil || len(loaded.Scopes) != len(full) {
		t.Fatalf("adopted scopes not persisted: %v %v",
			err, loaded.Scopes)
	}
}

// grant claimed by another process (pair-wait vs daemon
// checkin race): paired with no grant for us must reload
// the credential the other process saved, not report
// paired-with-nothing or clobber it.
func TestCheckinPairedNoGrantAdoptsDiskCredential(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"state":  "paired",
				"scopes": []string{"tunes:player:read"}})
		}))
	defer srv.Close()
	c := &Client{Base: srv.URL, Dir: t.TempDir()}
	claimed := &State{DeviceID: "dev_test", Name: "lenovo",
		Scopes:  []string{"tunes:player:read"},
		SignKey: make([]byte, 32), EncKey: make([]byte, 32),
		RefreshToken: "rt-claimed", Paired: true}
	if err := c.Save(claimed); err != nil {
		t.Fatal(err)
	}
	s := &State{DeviceID: "dev_test", Name: "lenovo",
		Scopes:  []string{"tunes:player:read"},
		SignKey: make([]byte, 32), EncKey: make([]byte, 32),
		PairingCode: "code123"}
	state, err := c.CheckinWait(s, 0)
	if err != nil || state != "paired" || !s.Paired ||
		s.RefreshToken != "rt-claimed" {
		t.Fatalf("checkin: %v %q %+v", err, state, s)
	}
}

// stale in-memory state must never replay a rotated refresh
// token (reuse revokes server-side) or overwrite a newer
// pairing: ModuleToken re-reads disk under the lock.
func TestModuleTokenAdoptsDiskTruth(t *testing.T) {
	var gotRefresh []string
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			gotRefresh = append(gotRefresh,
				body["refresh_token"].(string))
			_ = json.NewEncoder(w).Encode(map[string]any{
				"access_token": "at", "expires_in": 900,
				"refresh_token": "rt-next"})
		}))
	defer srv.Close()
	c := &Client{Base: srv.URL, Dir: t.TempDir()}
	disk := &State{DeviceID: "dev_new", Name: "lenovo",
		Scopes:  []string{"tunes:player:read"},
		SignKey: make([]byte, 32), EncKey: make([]byte, 32),
		RefreshToken: "rt-disk", Paired: true}
	if err := c.Save(disk); err != nil {
		t.Fatal(err)
	}
	stale := &State{DeviceID: "dev_old", Name: "lenovo",
		Scopes:  []string{"hardchats:irc:read"},
		SignKey: make([]byte, 32), EncKey: make([]byte, 32),
		RefreshToken: "rt-stale", Paired: true}
	tok, _, err := c.ModuleToken(stale,
		[]string{"tunes:player:read"})
	if err != nil || tok != "at" {
		t.Fatalf("module token: %v %q", err, tok)
	}
	if len(gotRefresh) != 1 || gotRefresh[0] != "rt-disk" {
		t.Fatalf("refresh replayed stale token: %v", gotRefresh)
	}
	if stale.DeviceID != "dev_new" ||
		stale.RefreshToken != "rt-next" {
		t.Fatalf("disk truth not adopted: %+v", stale)
	}
	loaded, _ := c.Load()
	if loaded.DeviceID != "dev_new" ||
		loaded.RefreshToken != "rt-next" {
		t.Fatalf("newer pairing clobbered: %+v", loaded)
	}
}

// concurrent minters (daemon tunes + token-irc) serialize:
// the second refresh uses the rotated token, never replays.
func TestModuleTokenConcurrentNoReuse(t *testing.T) {
	valid := "rt1"
	rotations := 0
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			if body["refresh_token"] != valid {
				w.WriteHeader(401)
				_ = json.NewEncoder(w).Encode(map[string]any{
					"error": "reuse", "state": "revoked"})
				return
			}
			rotations++
			valid = "rt-next-" + string(rune(48+rotations))
			_ = json.NewEncoder(w).Encode(map[string]any{
				"access_token": "at", "expires_in": 900,
				"refresh_token": valid})
		}))
	defer srv.Close()
	dir := t.TempDir()
	seed := &Client{Base: srv.URL, Dir: dir}
	s0 := &State{DeviceID: "dev_test", Name: "lenovo",
		Scopes:  []string{"tunes:player:read"},
		SignKey: make([]byte, 32), EncKey: make([]byte, 32),
		RefreshToken: "rt1", Paired: true}
	if err := seed.Save(s0); err != nil {
		t.Fatal(err)
	}
	errs := make(chan error, 2)
	for i := 0; i < 2; i++ {
		go func() {
			c := &Client{Base: srv.URL, Dir: dir}
			s, err := c.Load()
			if err == nil {
				_, _, err = c.ModuleToken(s,
					[]string{"tunes:player:read"})
			}
			errs <- err
		}()
	}
	for i := 0; i < 2; i++ {
		if err := <-errs; err != nil {
			t.Fatalf("concurrent mint: %v", err)
		}
	}
	if rotations != 2 {
		t.Fatalf("rotations = %d, want 2", rotations)
	}
}
