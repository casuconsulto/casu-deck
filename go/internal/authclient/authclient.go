// Package authclient: unified-auth device client for casu-deck
// (slice 3, fork 9). deck core holds device keys + refresh
// token (dpapi on windows, 0600 file elsewhere); modules get
// 15-minute scope-narrowed access tokens, never the refresh.
// transient network/401 preserves stored credential; only a
// definitive revoked state clears it. auth failure never
// kills the shell: callers degrade gated modules by name.
package authclient

import (
	"bytes"
	"crypto/aes"
	"crypto/cipher"
	"crypto/ecdh"
	"crypto/ed25519"
	"crypto/hkdf"
	"crypto/rand"
	"crypto/sha256"
	"crypto/x509"
	"encoding/base64"
	"encoding/json"
	"encoding/pem"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"os"
	"path/filepath"
	"time"
)

type State struct {
	DeviceID     string   `json:"device_id"`
	Name         string   `json:"name"`
	Scopes       []string `json:"scopes"`
	SignKey      []byte   `json:"sign_key"` // ed25519 seed
	EncKey       []byte   `json:"enc_key"`  // x25519 private bytes
	RefreshToken string   `json:"refresh_token,omitempty"`
	PairingCode  string   `json:"pairing_code,omitempty"`
	PairingPath  string   `json:"pairing_path,omitempty"`
	Paired       bool     `json:"paired"`
	Revoked      bool     `json:"revoked,omitempty"`
}

type Client struct {
	Base string // https://auth.casuconsulto.click
	Dir  string // state dir
	HTTP *http.Client
}

func (c *Client) http() *http.Client {
	if c.HTTP != nil {
		return c.HTTP
	}
	return &http.Client{Timeout: 40 * time.Second}
}
func (c *Client) path() string {
	return filepath.Join(c.Dir, "device-auth.dpapi")
}
func (c *Client) Load() (*State, error) {
	raw, err := os.ReadFile(c.path())
	if err != nil {
		return nil, err
	}
	plain, err := unprotect(raw)
	if err != nil {
		return nil, err
	}
	var s State
	return &s, json.Unmarshal(plain, &s)
}

// Forget deletes the local device state (keys + refresh
// token) from this machine. Local only: it does not revoke
// the device server-side — that is the /account step-up
// (AccountURL). Idempotent: no state file is not an error.
func (c *Client) Forget() error {
	var first error
	for _, p := range []string{c.path(), c.path() + ".tmp"} {
		if err := os.Remove(p); err != nil &&
			!os.IsNotExist(err) && first == nil {
			first = err
		}
	}
	return first
}

func (c *Client) Save(s *State) error {
	if err := os.MkdirAll(c.Dir, 0o700); err != nil {
		return err
	}
	plain, _ := json.Marshal(s)
	sealed, err := protect(plain)
	if err != nil {
		return err
	}
	tmp := c.path() + ".tmp"
	if err := os.WriteFile(tmp, sealed, 0o600); err != nil {
		return err
	}
	return os.Rename(tmp, c.path())
}

func pemPub(der []byte) string {
	return string(pem.EncodeToMemory(
		&pem.Block{Type: "PUBLIC KEY", Bytes: der}))
}

func (c *Client) post(path string, body any) (int, map[string]any, error) {
	b, _ := json.Marshal(body)
	resp, err := c.http().Post(c.Base+path, "application/json",
		bytes.NewReader(b))
	if err != nil {
		return 0, nil, err // transient: caller preserves state
	}
	defer resp.Body.Close()
	raw, _ := io.ReadAll(io.LimitReader(resp.Body, 1<<20))
	var out map[string]any
	_ = json.Unmarshal(raw, &out)
	return resp.StatusCode, out, nil
}

// Register creates keys + pending device; returns pairing code
// for oz to approve in /account (step-up, name+scopes shown).
func (c *Client) Register(name string, scopes []string) (*State, error) {
	_, signPriv, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		return nil, err
	}
	encPriv, err := ecdh.X25519().GenerateKey(rand.Reader)
	if err != nil {
		return nil, err
	}
	signDER, _ := x509.MarshalPKIXPublicKey(signPriv.Public())
	encDER, _ := x509.MarshalPKIXPublicKey(encPriv.PublicKey())
	code, out, err := c.post("/api/device/register", map[string]any{
		"name": name, "scopes": scopes,
		"sign_public_key": pemPub(signDER),
		"enc_public_key":  pemPub(encDER)})
	if err != nil {
		return nil, err
	}
	if code != 200 {
		return nil, fmt.Errorf("register: %v", out["error"])
	}
	deviceID, _ := out["device_id"].(string)
	pairingCode, _ := out["pairing_code"].(string)
	if deviceID == "" || pairingCode == "" {
		return nil, errors.New("register: malformed response")
	}
	s := &State{DeviceID: deviceID, Name: name,
		Scopes: scopes, SignKey: signPriv.Seed(),
		EncKey:      encPriv.Bytes(),
		PairingCode: pairingCode}
	if p, ok := out["pairing_path"].(string); ok {
		s.PairingPath = p
	}
	return s, c.Save(s)
}

// PairingURL is the clickable approval link: auth prefills the
// code, oz still reviews name+scopes and steps up there — the
// link alone approves nothing. Server-supplied path is only
// trusted same-origin on /account carrying this state's code;
// anything else falls back to constructing it from the code.
func (c *Client) base() string {
	base := c.Base
	for len(base) > 0 && base[len(base)-1] == '/' {
		base = base[:len(base)-1]
	}
	return base
}

// AccountURL is the /account page: pairing approval and
// server-side device revoke both happen there, step-up
// required. The link alone changes nothing.
func (c *Client) AccountURL() string {
	return c.base() + "/account"
}

func (c *Client) PairingURL(s *State) string {
	base := c.base()
	// server path trusted only same-origin on /account;
	// its code also serves as fallback when the stored
	// code was lost but the path survived
	if u, err := url.Parse(s.PairingPath); err == nil &&
		u.Scheme == "" && u.Host == "" && u.Path == "/account" {
		if pair := u.Query().Get("pair"); pair != "" &&
			(s.PairingCode == "" || pair == s.PairingCode) {
			return base + "/account?pair=" +
				url.QueryEscape(pair)
		}
	}
	if s.PairingCode != "" {
		return base + "/account?pair=" +
			url.QueryEscape(s.PairingCode)
	}
	// no code anywhere: account page is the fallback,
	// never a pairing url with an empty code
	return c.AccountURL()
}

// HasPairingCode reports whether a pairing link with a
// code can be constructed for this state.
func (s *State) HasPairingCode() bool {
	if s.PairingCode != "" {
		return true
	}
	u, err := url.Parse(s.PairingPath)
	return err == nil && u.Scheme == "" && u.Host == "" &&
		u.Path == "/account" && u.Query().Get("pair") != ""
}

func (s *State) signed(waitS int) map[string]any {
	ts := time.Now().Unix()
	sig := ed25519.Sign(ed25519.NewKeyFromSeed(s.SignKey),
		[]byte(fmt.Sprintf("%s.%d", s.DeviceID, ts)))
	return map[string]any{"device_id": s.DeviceID, "ts": ts,
		"sig":    base64.RawURLEncoding.EncodeToString(sig),
		"wait_s": waitS}
}

func (s *State) decryptGrant(g map[string]any) error {
	ephPEM, _ := g["eph"].(string)
	block, _ := pem.Decode([]byte(ephPEM))
	if block == nil {
		return errors.New("grant: malformed eph key")
	}
	ephPubAny, err := x509.ParsePKIXPublicKey(block.Bytes)
	if err != nil {
		return err
	}
	ephPub, ok := ephPubAny.(*ecdh.PublicKey)
	if !ok {
		return errors.New("grant: eph key is not x25519")
	}
	encPriv, err := ecdh.X25519().NewPrivateKey(s.EncKey)
	if err != nil {
		return err
	}
	secret, err := encPriv.ECDH(ephPub)
	if err != nil {
		return err
	}
	key, err := hkdf.Key(sha256.New, secret,
		[]byte("casu-device-grant"), "refresh", 32)
	if err != nil {
		return err
	}
	dec := func(k string) ([]byte, error) {
		v, _ := g[k].(string)
		return base64.RawURLEncoding.DecodeString(v)
	}
	iv, err := dec("iv")
	if err != nil {
		return err
	}
	ct, err := dec("ct")
	if err != nil {
		return err
	}
	tag, err := dec("tag")
	if err != nil {
		return err
	}
	aead, err := cipher.NewGCM(mustAES(key))
	if err != nil {
		return err
	}
	plain, err := aead.Open(nil, iv, append(ct, tag...), nil)
	if err != nil {
		return err
	}
	var payload struct {
		RefreshToken string   `json:"refresh_token"`
		Scopes       []string `json:"scopes"`
	}
	if err := json.Unmarshal(plain, &payload); err != nil {
		return err
	}
	s.RefreshToken = payload.RefreshToken
	s.Scopes = payload.Scopes
	s.Paired = true
	s.PairingCode = ""
	s.PairingPath = ""
	return nil
}
func mustAES(key []byte) cipher.Block {
	b, err := aes.NewCipher(key)
	if err != nil {
		panic(err)
	}
	return b
}

var ErrRevoked = errors.New("device revoked")

// Checkin converges with IdP state, long-polling up to 20s
// for a pending approval. Network failure returns error and
// leaves stored credential untouched.
func (c *Client) Checkin(s *State) (string, error) {
	return c.CheckinWait(s, 20)
}

// CheckinWait is Checkin with an explicit server wait:
// waitS 0 is a quick non-blocking status probe, larger
// values long-poll. Negative waits clamp to 0.
func (c *Client) CheckinWait(s *State, waitS int) (string, error) {
	if waitS < 0 {
		waitS = 0
	}
	if len(s.SignKey) != ed25519.SeedSize {
		return "", errors.New("checkin: stored sign key malformed")
	}
	code, out, err := c.post("/api/device/checkin", s.signed(waitS))
	if err != nil {
		return "", err
	}
	if code != 200 {
		return "", fmt.Errorf("checkin %d: %v", code, out["error"])
	}
	state, _ := out["state"].(string)
	switch state {
	case "revoked":
		s.RefreshToken = ""
		s.Paired = false
		s.Revoked = true
		_ = c.Save(s)
		return state, ErrRevoked
	case "paired":
		if g, ok := out["grant"].(map[string]any); ok {
			if err := s.decryptGrant(g); err != nil {
				return state, err
			}
			return state, c.Save(s)
		}
	}
	return state, nil
}

// ModuleToken refreshes (rotating) and returns a 15-minute
// access token narrowed to scopes. Refresh token stays here.
func (c *Client) ModuleToken(s *State, scopes []string) (string, int64, error) {
	if s.RefreshToken == "" {
		return "", 0, errors.New("not paired: la.irc unavailable until device pairing")
	}
	code, out, err := c.post("/api/device/refresh", map[string]any{
		"refresh_token": s.RefreshToken, "scopes": scopes})
	if err != nil {
		return "", 0, err // transient, credential preserved
	}
	if code == 401 && out["state"] == "revoked" {
		s.RefreshToken = ""
		s.Paired = false
		s.Revoked = true
		_ = c.Save(s)
		return "", 0, ErrRevoked
	}
	if code != 200 {
		return "", 0, fmt.Errorf("refresh %d: %v", code, out["error"])
	}
	s.RefreshToken = out["refresh_token"].(string)
	if err := c.Save(s); err != nil {
		return "", 0, err
	}
	return out["access_token"].(string),
		int64(out["expires_in"].(float64)), nil
}
