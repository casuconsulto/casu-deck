package daemon

// device bearer for the player api (unified auth slice 2/3
// seam): slice 2 removed passcode login + oztoken acceptance
// server-side, so the daemon's legacy ini token 401s forever
// ("token expired" with no re-login that can fix it). the
// paired device credential (deck-auth pair, dpapi state in
// ~/.casu-deck) is the replacement: core holds the refresh
// token, this provider mints/caches a 15m access token
// narrowed to the tunes scopes and apiCall sends it as
// Authorization: Bearer. refresh rotation is serialized by
// the provider mutex -- concurrent poll/heartbeat/result
// calls must never race two refreshes (reuse revokes).

import (
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"

	"laplaya/internal/authclient"
)

// PlayerScopes: what the daemon needs from the device grant.
// deck-auth registration must request these alongside the
// la.irc scopes; a device paired before they were added
// fails refresh with a named scope error until re-paired.
var PlayerScopes = []string{
	"tunes:command:send",
	"tunes:player:read",
	"tunes:player:write",
}

var errDeviceNotPaired = errors.New(
	"device not paired -- pair casu-deck in options (auth)")

type deviceAuth struct {
	mu     sync.Mutex
	client *authclient.Client
	// mint is the test seam; nil = real authclient flow.
	mint    func() (string, int64, error)
	token   string
	expires time.Time
	lastErr error
	errAt   time.Time
}

func newDeviceAuth() *deviceAuth {
	dir := os.Getenv("CASU_DECK_STATE_DIR")
	if dir == "" {
		home, _ := os.UserHomeDir()
		dir = filepath.Join(home, ".casu-deck")
	}
	base := os.Getenv("AUTH_ISSUER")
	if base == "" {
		base = "https://auth.casuconsulto.click"
	}
	return &deviceAuth{client: &authclient.Client{
		Base: base, Dir: dir}}
}

// accessToken returns a cached token while fresh, else
// mints. failures are cached briefly so a 5s poll loop does
// not hammer the IdP or the state file while unpaired.
func (d *deviceAuth) accessToken() (string, error) {
	d.mu.Lock()
	defer d.mu.Unlock()
	if d.token != "" && time.Until(d.expires) > time.Minute {
		return d.token, nil
	}
	if d.lastErr != nil && time.Since(d.errAt) < 30*time.Second {
		return "", d.lastErr
	}
	tok, exp, err := d.mintLocked()
	if err != nil {
		d.token = ""
		d.lastErr = err
		d.errAt = time.Now()
		return "", err
	}
	d.token = tok
	d.expires = time.Now().Add(time.Duration(exp) * time.Second)
	d.lastErr = nil
	return tok, nil
}

// invalidate drops the cached token after a 401 so the next
// call re-mints instead of replaying a dead access token.
func (d *deviceAuth) invalidate(tok string) {
	d.mu.Lock()
	defer d.mu.Unlock()
	if d.token == tok {
		d.token = ""
		d.expires = time.Time{}
	}
}

func (d *deviceAuth) mintLocked() (string, int64, error) {
	if d.mint != nil {
		return d.mint()
	}
	s, err := d.client.Load()
	if err != nil {
		return "", 0, errDeviceNotPaired
	}
	if !s.Paired || s.RefreshToken == "" {
		// converge: approval may have landed since pair ran.
		if _, err := d.client.Checkin(s); err != nil {
			if errors.Is(err, authclient.ErrRevoked) {
				return "", 0, fmt.Errorf(
					"device revoked -- re-pair casu-deck in options (auth)")
			}
			return "", 0, err
		}
	}
	if !s.Paired || s.RefreshToken == "" {
		return "", 0, errDeviceNotPaired
	}
	missing := missingScopes(s.Scopes, PlayerScopes)
	if len(missing) > 0 {
		return "", 0, fmt.Errorf(
			"device grant missing scopes %s -- re-pair casu-deck in options (auth)",
			strings.Join(missing, " "))
	}
	return d.client.ModuleToken(s, PlayerScopes)
}

func missingScopes(granted, want []string) []string {
	have := map[string]bool{}
	for _, g := range granted {
		have[g] = true
	}
	var missing []string
	for _, w := range want {
		if !have[w] {
			missing = append(missing, w)
		}
	}
	return missing
}
