// deck-auth: unified-auth device pairing for casu-deck.
//
//	deck-auth pair     register + print clickable pairing
//	                   link (code prefilled; step-up there)
//	deck-auth status   check in, print state (never tokens)
//	deck-auth token-irc <ini>  mint 15m la.irc access token
//	                   into ini [bouncer] token/token_exp —
//	                   the existing bearer-override seam;
//	                   la.irc never sees the refresh token.
package main

import (
	"fmt"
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
		s, err := c.Register(name, []string{
			"hardchats:irc:read", "hardchats:irc:write",
			"tunes:command:send", "tunes:player:read",
			"tunes:player:write"})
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
	case "status":
		s, err := c.Load()
		if err != nil {
			fatal(fmt.Errorf("no device state: %w", err))
		}
		state, err := c.Checkin(s)
		fmt.Printf("device %s state=%s paired=%v scopes=%v err=%v\n",
			s.DeviceID, state, s.Paired, s.Scopes, err)
		if !s.Paired && s.PairingCode != "" {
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
		fmt.Println("usage: deck-auth pair|status|token-irc <ini>")
		os.Exit(2)
	}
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
