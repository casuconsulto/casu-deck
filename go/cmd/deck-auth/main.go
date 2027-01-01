// deck-auth: unified-auth device pairing for casu-deck.
//
//	deck-auth pair     register + print clickable pairing
//	                   link (code prefilled; step-up there)
//	deck-auth status   check in, print state (never tokens)
//	deck-auth token-irc <ini>  mint 15m la.irc access token
//	                   into ini [bouncer] token/token_exp —
//	                   the existing bearer-override seam;
//	                   la.irc never sees the refresh token.
//
// machine verbs for the in-deck auth ui (single-line json on
// stdout, errors in the error field, exit 0; nonzero is
// usage only; never tokens/keys/raw pairing code):
//
//	deck-auth status --json          quick status probe
//	deck-auth pair-start --json [name]  reuse or register
//	deck-auth pair-wait --json       long-poll till paired
//	deck-auth forget --json          delete local state only
//	                                 (server revoke is the
//	                                 /account step-up)
package main

import (
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strings"
	"time"

	"laplaya/internal/authclient"
)

func client() *authclient.Client {
	dir := os.Getenv("CASU_DECK_STATE_DIR")
	if dir == "" {
		home, _ := os.UserHomeDir()
		dir = filepath.Join(home, ".casu-deck")
	}
	base := os.Getenv("AUTH_ISSUER")
	if base == "" {
		base = "https://auth.casuconsulto.click"
	}
	return &authclient.Client{Base: base, Dir: dir}
}

func main() {
	c := client()
	cmd := ""
	if len(os.Args) > 1 {
		cmd = os.Args[1]
	}
	switch cmd {
	case "pair":
		name := "lenovo"
		if len(os.Args) > 2 {
			name = os.Args[2]
		}
		s, err := c.Register(name, deviceScopes)
		if err != nil {
			fatal(err)
		}
		fmt.Printf("device %s registered (pending)\n", s.DeviceID)
		fmt.Printf("approve: %s\n", c.PairingURL(s))
		fmt.Printf("or enter pairing code manually: %s\n", s.PairingCode)
		fmt.Println("step-up required; name+scopes shown there")
		for i := 0; i < 30; i++ {
			state, err := c.Checkin(s)
			if err == nil && state == "paired" {
				fmt.Println("paired: grant claimed, refresh held by deck core")
				return
			}
			if err != nil {
				fmt.Println("checkin:", err)
			}
		}
		fmt.Println("still pending; run deck-auth status later")
	case "pair-start", "pair-wait", "forget":
		pos, jsonFlag, ok := parseMachine(os.Args[2:])
		if !ok || !jsonFlag || len(pos) > 1 ||
			(cmd != "pair-start" && len(pos) > 0) {
			usageMachine()
		}
		switch cmd {
		case "pair-start":
			name := "lenovo"
			if len(pos) == 1 && pos[0] != "" {
				name = pos[0]
			}
			emitJSON(os.Stdout, machinePairStart(c, name))
		case "pair-wait":
			emitJSON(os.Stdout, machinePairWait(c))
		case "forget":
			emitJSON(os.Stdout, machineForget(c))
		}
	case "status":
		pos, jsonFlag, ok := parseMachine(os.Args[2:])
		if jsonFlag || !ok {
			if !ok || len(pos) > 0 {
				usageMachine()
			}
			emitJSON(os.Stdout, machineStatus(c))
			return
		}
		s, err := c.Load()
		if err != nil {
			fatal(fmt.Errorf("no device state: %w", err))
		}
		state, err := c.Checkin(s)
		fmt.Printf("device %s state=%s paired=%v scopes=%v err=%v\n",
			s.DeviceID, state, s.Paired, s.Scopes, err)
		if !s.Paired && s.HasPairingCode() {
			fmt.Printf("approve: %s\n", c.PairingURL(s))
		}
	case "token-irc":
		if len(os.Args) < 3 {
			fatal(fmt.Errorf("usage: deck-auth token-irc <ini path>"))
		}
		s, err := c.Load()
		if err != nil {
			fatal(err)
		}
		if _, err := c.Checkin(s); err != nil {
			fatal(err)
		}
		tok, exp, err := c.ModuleToken(s, []string{
			"hardchats:irc:read", "hardchats:irc:write"})
		if err != nil {
			fatal(err)
		}
		if err := writeIni(os.Args[2], tok,
			time.Now().Unix()+exp); err != nil {
			fatal(err)
		}
		fmt.Println("la.irc module token written (15m, irc read/write)")
	default:
		fmt.Println("usage: deck-auth pair|status|token-irc <ini>|" +
			"status --json|pair-start --json [name]|" +
			"pair-wait --json|forget --json")
		os.Exit(2)
	}
}

// --- machine verbs (--json) ---

var ircScopes = []string{"hardchats:irc:read", "hardchats:irc:write"}

// deviceScopes is the one registration scope set, human
// pair and in-deck pair-start alike: irc for la.irc,
// tunes for the daemon command/player poll. registering
// irc-only (the old machine list) strands identity-gated
// content behind a grant that can never mint for it.
var deviceScopes = []string{
	"hardchats:irc:read", "hardchats:irc:write",
	"tunes:command:send", "tunes:player:read",
	"tunes:player:write"}

func scopesCover(have, want []string) bool {
	set := make(map[string]bool, len(have))
	for _, s := range have {
		set[s] = true
	}
	for _, s := range want {
		if !set[s] {
			return false
		}
	}
	return true
}

// parseMachine splits --json from positionals; any other
// flag-shaped arg is a usage error.
func parseMachine(args []string) (pos []string, jsonFlag, ok bool) {
	ok = true
	for _, a := range args {
		switch {
		case a == "--json":
			jsonFlag = true
		case strings.HasPrefix(a, "-"):
			ok = false
		default:
			pos = append(pos, a)
		}
	}
	return pos, jsonFlag, ok
}

func usageMachine() {
	fmt.Fprintln(os.Stderr, "usage: deck-auth status --json | "+
		"pair-start --json [name] | pair-wait --json | forget --json")
	os.Exit(2)
}

func emitJSON(w io.Writer, v map[string]any) {
	b, _ := json.Marshal(v)
	fmt.Fprintln(w, string(b))
}

func unpairedJSON(c *authclient.Client, err error) map[string]any {
	m := map[string]any{"state": "unpaired", "paired": false,
		"account_url": c.AccountURL()}
	if err != nil {
		m["error"] = err.Error()
	}
	return m
}

// statusMap is the one status shape. pairing_url only when
// pending with a code held; error only when something
// actually failed (revoked is a state, not an error).
// paired means a refresh credential is held locally and the
// server does not say otherwise.
func statusMap(c *authclient.Client, s *authclient.State,
	serverState string, err error) map[string]any {
	state := serverState
	if state == "" {
		switch {
		case s.Revoked:
			state = "revoked"
		case s.Paired:
			state = "paired"
		case s.DeviceID != "" || s.PairingCode != "":
			state = "pending"
		default:
			state = "unpaired"
		}
	}
	paired := s.Paired
	if serverState != "" && serverState != "paired" {
		paired = false
	}
	scopes := s.Scopes
	if scopes == nil {
		scopes = []string{}
	}
	m := map[string]any{
		"state": state, "paired": paired,
		"revoked":     s.Revoked || state == "revoked",
		"device_id":   s.DeviceID,
		"name":        s.Name,
		"scopes":      scopes,
		"account_url": c.AccountURL(),
	}
	if state == "pending" && s.HasPairingCode() {
		m["pairing_url"] = c.PairingURL(s)
	}
	if err != nil && !errors.Is(err, authclient.ErrRevoked) {
		m["error"] = err.Error()
	}
	return m
}

type loadOutcome int

const (
	loadOK   loadOutcome = iota
	loadNone             // no state file: genuinely unpaired
	loadBad              // state exists but unreadable: preserve it
)

func loadMachine(c *authclient.Client) (*authclient.State, loadOutcome, error) {
	s, err := c.Load()
	if err == nil {
		return s, loadOK, nil
	}
	if os.IsNotExist(err) {
		return nil, loadNone, nil
	}
	return nil, loadBad, err
}

func machineStatus(c *authclient.Client) map[string]any {
	s, outcome, err := loadMachine(c)
	switch outcome {
	case loadNone:
		return unpairedJSON(c, nil)
	case loadBad:
		return unpairedJSON(c, err)
	}
	if s.Revoked {
		// definitive already; no network probe needed
		return statusMap(c, s, "revoked", nil)
	}
	state, err := c.CheckinWait(s, 0)
	return statusMap(c, s, state, err)
}

func machinePairStart(c *authclient.Client, name string) map[string]any {
	s, outcome, err := loadMachine(c)
	if outcome == loadBad {
		// never overwrite unreadable state: forget is the
		// explicit way past it
		return unpairedJSON(c, err)
	}
	// an existing live device stands: paired stays paired,
	// pending keeps its device + pairing link (no orphans),
	// transient checkin failure preserves both — but only
	// when its grant covers deviceScopes. an irc-only
	// grant (registered by the old machine scope list)
	// can never mint tunes tokens, so pair-start is the
	// re-pair: fall through and register fresh instead of
	// returning paired with no pairing_url to open.
	if outcome == loadOK && !s.Revoked &&
		!(s.DeviceID == "" && s.RefreshToken == "") &&
		scopesCover(s.Scopes, deviceScopes) {
		state, err := c.CheckinWait(s, 0)
		if !errors.Is(err, authclient.ErrRevoked) {
			return statusMap(c, s, state, err)
		}
		// revoked server-side: fall through and re-register
	}
	ns, err := c.Register(name, deviceScopes)
	if err != nil {
		// ns may hold an unpersisted registration (save
		// failed); its pairing link is not emitted — the
		// keys to claim it are not on disk. the prior
		// device is still on disk, so report it as-is
		// (paired/pending/revoked), never relabelled.
		if outcome == loadOK && s.DeviceID != "" {
			return statusMap(c, s, "", err)
		}
		return unpairedJSON(c, err)
	}
	return statusMap(c, ns, "pending", nil)
}

func machinePairWait(c *authclient.Client) map[string]any {
	return pairWait(c, 10*time.Minute, 2*time.Second)
}

func pairWait(c *authclient.Client, timeout, pace time.Duration) map[string]any {
	s, outcome, err := loadMachine(c)
	switch outcome {
	case loadNone:
		return unpairedJSON(c, nil)
	case loadBad:
		return unpairedJSON(c, err)
	}
	if s.Revoked {
		return statusMap(c, s, "revoked", nil)
	}
	if s.Paired {
		// already claimed: converge once, don't long-poll.
		// server saying pending anyway falls into the loop.
		state, err := c.CheckinWait(s, 0)
		if err != nil || state != "pending" {
			return statusMap(c, s, state, err)
		}
	}
	deadline := time.Now().Add(timeout)
	var lastState string
	var lastErr error
	for {
		start := time.Now()
		state, err := c.CheckinWait(s, 20)
		lastState, lastErr = state, err
		if state == "paired" || state == "revoked" {
			return statusMap(c, s, state, err)
		}
		if err == nil && state != "" && state != "pending" {
			return statusMap(c, s, state, nil) // terminal unknown
		}
		if err == nil && state == "" {
			lastErr = errors.New("checkin: empty state")
		}
		remaining := time.Until(deadline)
		if remaining <= 0 {
			break
		}
		// pace retries: a server ignoring wait_s must not
		// turn this into a hammer loop
		if wait := pace - time.Since(start); wait > 0 {
			if wait > remaining {
				wait = remaining
			}
			time.Sleep(wait)
		}
		if time.Until(deadline) <= 0 {
			break
		}
	}
	return statusMap(c, s, lastState, lastErr)
}

func machineForget(c *authclient.Client) map[string]any {
	// local only: deletes keys + refresh from this machine.
	// server-side revoke is the /account step-up; the
	// account_url in the payload is where that happens.
	if err := c.Forget(); err != nil {
		m := unpairedJSON(c, err)
		m["forgotten"] = false
		return m
	}
	return map[string]any{"state": "unpaired", "paired": false,
		"forgotten": true, "account_url": c.AccountURL()}
}

func writeIni(path, token string, exp int64) error {
	raw, _ := os.ReadFile(path)
	lines := strings.Split(string(raw), "\n")
	section := ""
	seen := map[string]bool{}
	for i, line := range lines {
		t := strings.TrimSpace(line)
		if strings.HasPrefix(t, "[") {
			section = t
			continue
		}
		if section == "[bouncer]" {
			if strings.HasPrefix(t, "token=") {
				lines[i] = "token=" + token
				seen["token"] = true
			}
			if strings.HasPrefix(t, "token_exp=") {
				lines[i] = fmt.Sprintf("token_exp=%d", exp)
				seen["token_exp"] = true
			}
		}
	}
	if !seen["token"] || !seen["token_exp"] {
		lines = append(lines, "[bouncer]")
		if !seen["token"] {
			lines = append(lines, "token="+token)
		}
		if !seen["token_exp"] {
			lines = append(lines, fmt.Sprintf("token_exp=%d", exp))
		}
	}
	return os.WriteFile(path, []byte(strings.Join(lines, "\n")), 0o600)
}
func fatal(err error) { fmt.Fprintln(os.Stderr, err); os.Exit(1) }
