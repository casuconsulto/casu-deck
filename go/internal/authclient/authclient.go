// Package authclient: unified-auth device client for casu-deck
// (slice 3, fork 9). deck core holds device keys + refresh
// token (dpapi on windows, 0600 file elsewhere); modules get
// 15-minute scope-narrowed access tokens, never the refresh.
// transient network/401 preserves stored credential; only a
// definitive revoked state clears it. auth failure never
// kills the shell: callers degrade gated modules by name.
//
// the state file is shared by concurrent processes (daemon
// minting tunes tokens, deck-auth token-irc, pair-wait /
// status from the shell) and refresh rotation is
// reuse-revoking server-side, so load-modify-save is a
// cross-process critical section: a stale in-memory state
// must never overwrite a newer pairing or replay a rotated
// refresh token (oz jan 1 2027: paired full scopes in the
// auth window, daemon still saying tunes scopes missing --
// local scopes were a snapshot nobody converged).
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

// StateStamp identifies the on-disk state version (mtime +
// size) so callers caching an auth error can tell a re-pair
// landed and retry at once instead of serving the stale
// error until their cache expires.
func (c *Client) StateStamp() (time.Time, int64, bool) {
	fi, err := os.Stat(c.path())
	if err != nil {
		return time.Time{}, 0, false
	}
	return fi.ModTime(), fi.Size(), true
}

// withStateLock serializes state load-modify-save across
// processes via an O_EXCL lockfile. holders are short
// (save, or one refresh post bounded by the http timeout);
// a lock older than the stale bound is a crashed holder and
// is broken. waiters give up named, never silently proceed
// unlocked -- unlocked is how rotated refresh tokens replay.
func (c *Client) withStateLock(fn func() error) error {
	if err := os.MkdirAll(c.Dir, 0o700); err != nil {
		return err
	}
	lockPath := filepath.Join(c.Dir, "device-auth.lock")
	deadline := time.Now().Add(60 * time.Second)
	var f *os.File
	for {
		var err error
		f, err = os.OpenFile(lockPath,
			os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0o600)
		if err == nil {
			break
		}
		if !os.IsExist(err) {
			return err
		}
		if fi, serr := os.Stat(lockPath); serr == nil &&
			time.Since(fi.ModTime()) > 90*time.Second {
			_ = os.Remove(lockPath) // crashed holder
			continue
		}
		if time.Now().After(deadline) {
			return errors.New(
				"device auth state locked by another process")
		}
		time.Sleep(50 * time.Millisecond)
	}
	_, _ = fmt.Fprintf(f, "%d\n", os.Getpid())
	_ = f.Close()
	defer os.Remove(lockPath)
	return fn()
}

// adoptDiskLocked reloads the state file (lock held) and
// adopts it into s when disk is newer truth: a different
// device (re-pair landed while this process held the old
// one), or the same device with a refresh token this
// process does not hold (another minter rotated, or claimed
// the grant). a same-device disk state with no refresh
// never clobbers a credential held only in memory (grant
// claimed, save failed). reports whether s changed device.
func (c *Client) adoptDiskLocked(s *State) bool {
	disk, err := c.Load()
	if err != nil || disk.DeviceID == "" {
		return false
	}
	if disk.DeviceID != s.DeviceID {
		*s = *disk
		return true
	}
	if disk.RefreshToken != "" &&
		disk.RefreshToken != s.RefreshToken {
		*s = *disk
	}
	return false
}

func stateOf(s *State) string {
	switch {
	case s.Revoked:
		return "revoked"
	case s.Paired && s.RefreshToken != "":
		return "paired"
	case s.DeviceID != "":
		return "pending"
	default:
		return "unpaired"
	}
}

func stringSlice(v any) []string {
	arr, ok := v.([]any)
	if !ok {
		return nil
	}
	out := make([]string, 0, len(arr))
	for _, item := range arr {
		if str, ok := item.(string); ok && str != "" {
			out = append(out, str)
		}
	}
	return out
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
	return c.withStateLock(func() error {
		var first error
		for _, p := range []string{c.path(), c.path() + ".tmp"} {
			if err := os.Remove(p); err != nil &&
				!os.IsNotExist(err) && first == nil {
				first = err
			}
		}
		return first
	})
}

func (c *Client) Save(s *State) error {
	return c.withStateLock(func() error {
		return c.saveLocked(s)
	})
}

// saveLocked persists s; caller holds the state lock (or is
// Register, whose overwrite is the intentional re-pair).
func (c *Client) saveLocked(s *State) error {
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
	// the server is scope truth: checkin carries the device
	// grant's scopes, and the local copy is only a snapshot
	// from register/grant time. ignoring this stranded a
	// full-scope pairing behind a stale irc-only local list
	// (daemon: "device grant missing scopes tunes:...").
	serverScopes := stringSlice(out["scopes"])
	switch state {
	case "revoked":
		err := c.withStateLock(func() error {
			if c.adoptDiskLocked(s) {
				return nil // re-paired meanwhile; disk wins
			}
			s.RefreshToken = ""
			s.Paired = false
			s.Revoked = true
			return c.saveLocked(s)
		})
		if err != nil {
			return state, err
		}
		if stateOf(s) != "revoked" {
			return stateOf(s), nil
		}
		return state, ErrRevoked
	case "paired":
		if g, ok := out["grant"].(map[string]any); ok {
			next := *s
			if err := next.decryptGrant(g); err != nil {
				return state, err
			}
			if len(serverScopes) > 0 {
				next.Scopes = serverScopes
			}
			err := c.withStateLock(func() error {
				if c.adoptDiskLocked(s) {
					return nil // newer device on disk wins
				}
				*s = next
				return c.saveLocked(s)
			})
			if err != nil {
				return state, err
			}
			return stateOf(s), nil
		}
		// paired, no grant for us: another process may have
		// claimed it and saved the credential, and the
		// server scopes converge the local snapshot either
		// way. persist a scope change so every other reader
		// (daemon mint, identity gate) sees full scopes.
		err := c.withStateLock(func() error {
			if c.adoptDiskLocked(s) {
				return nil
			}
			changed := false
			if len(serverScopes) > 0 &&
				!equalStrings(s.Scopes, serverScopes) {
				s.Scopes = serverScopes
				changed = true
			}
			if s.Paired && s.RefreshToken != "" &&
				changed {
				return c.saveLocked(s)
			}
			return nil
		})
		if err != nil {
			return state, err
		}
		return stateOf(s), nil
	default:
		// pending/unknown for the device we asked about; if
		// a re-pair replaced it on disk meanwhile, follow
		// the disk device so pair-wait converges on it.
		_ = c.withStateLock(func() error {
			c.adoptDiskLocked(s)
			return nil
		})
		if stateOf(s) == "paired" {
			return "paired", nil
		}
	}
	return state, nil
}

func equalStrings(a, b []string) bool {
	if len(a) != len(b) {
		return false
	}
	for i := range a {
		if a[i] != b[i] {
			return false
		}
	}
	return true
}

// ModuleToken refreshes (rotating) and returns a 15-minute
// access token narrowed to scopes. Refresh token stays here.
// the whole reload-refresh-save runs under the state lock:
// daemon and deck-auth token-irc mint concurrently, and two
// refreshes of one token is reuse, which revokes the device
// server-side. disk state is re-read inside the lock, so a
// caller holding a stale snapshot (pre-rotation, or the
// pre-re-pair device) mints from current truth instead of
// replaying/clobbering it.
func (c *Client) ModuleToken(s *State, scopes []string) (string, int64, error) {
	var tok string
	var exp int64
	err := c.withStateLock(func() error {
		c.adoptDiskLocked(s)
		if s.RefreshToken == "" {
			return errors.New("not paired: la.irc unavailable until device pairing")
		}
		code, out, err := c.post("/api/device/refresh", map[string]any{
			"refresh_token": s.RefreshToken, "scopes": scopes})
		if err != nil {
			return err // transient, credential preserved
		}
		if code == 401 && out["state"] == "revoked" {
			s.RefreshToken = ""
			s.Paired = false
			s.Revoked = true
			_ = c.saveLocked(s)
			return ErrRevoked
		}
		if code != 200 {
			return fmt.Errorf("refresh %d: %v", code, out["error"])
		}
		next, _ := out["refresh_token"].(string)
		access, _ := out["access_token"].(string)
		expires, _ := out["expires_in"].(float64)
		if next == "" || access == "" {
			return errors.New("refresh: malformed response")
		}
		// note: out["scope"] is the narrowed request, never
		// written back over the grant scopes in s.Scopes.
		s.RefreshToken = next
		s.Paired = true
		if err := c.saveLocked(s); err != nil {
			return err
		}
		tok, exp = access, int64(expires)
		return nil
	})
	return tok, exp, err
}
