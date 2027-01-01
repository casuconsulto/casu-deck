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
